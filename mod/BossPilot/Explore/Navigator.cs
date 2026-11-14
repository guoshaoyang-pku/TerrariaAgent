using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Explore;

/// <summary>
/// Lower-layer navigation to a goal: plans with the windowed A* (amortised over ticks), follows the
/// path with native controls, and turns jump/fall edges into short-horizon MPC: candidate control
/// policies are rolled out through the kinematic model (the game's collision code on the live map)
/// and the one landing furthest along the path is committed, re-searched whenever the real body
/// deviates from the prediction. Dig edges become pickaxe work, pillar/bridge edges block placement.
/// Called from ModPlayer.SetControls once per tick.
/// </summary>
internal sealed class Navigator
{
    public IGoal Goal { get; private set; }
    public bool Arrived { get; private set; }
    public string Failure { get; private set; }
    public string Mode { get; private set; } = "idle";
    public Action<string> Log;
    /// <summary>Predicted hostiles (from the combat layer): MPC rollouts avoid contact, plans price danger.</summary>
    public ThreatSet Threats;

    /// <summary>Executing a committed jump/fall rollout (its inputs must not be interrupted).</summary>
    public bool Committed => committed;

    /// <summary>The navigator holds or is about to take the item channel (mining, bridging, pillaring).</summary>
    public bool ItemBusy => act != Act.None || path != null && idx >= 0 && idx + 1 < path.Count
        && path[idx + 1].Move is Planner.Move.DigWalk or Planner.Move.DigStepUp or Planner.Move.DigDown or Planner.Move.DigUp
            or Planner.Move.Pillar or Planner.Move.Bridge;

    /// <summary>On a walking stretch of a path: no work edge and not arrived (RoadMpc may take the feet).</summary>
    public bool Walking => path != null && act == Act.None && !Arrived && Failure == null && !ItemBusy;

    /// <summary>The ticks of path left from a rollout's end node: the nearest of the next nodes, what lies past it, and the way back onto it.</summary>
    public float PathLeft(Point end)
    {
        if (path == null) return 0f;
        int from = Math.Max(0, idx), last = Math.Min(from + 60, path.Count - 1);
        float best = float.MaxValue;
        for (int j = from; j <= last; j++)
            best = Math.Min(best, (last - j + (Math.Abs(path[j].X - end.X) + Math.Abs(path[j].Y - end.Y)) * 1.5f) * Planner.WalkCost);
        return best;
    }

    // Metrics.
    public int Replans, Searches, Deviations, Placed, PlanFails;
    public double PlanMs, SearchMs;

    private const int LookAhead = 40, PlanBudget = 6000;
    private Planner planner;
    private List<Planner.Step> path;
    /// <summary>Steps in the current plan, -1 before the first one (a caller's "is this worth the trip" check).</summary>
    public int PathSteps => path?.Count ?? -1;
    /// <summary>The last plan's cost in ticks when it reaches the goal, else -1.</summary>
    public float PlanCost = -1f;
    /// <summary>The last plan's travel ticks (Planner.PathTicks), -1 when it did not reach the goal.</summary>
    public float PlanTicks = -1f;

    /// <summary>Every tile mined (Act.Mine): count, ticks taken and the kernel's estimate (Miner.Ticks), by tile type.</summary>
    public static readonly Dictionary<int, (int n, long ticks, long expect)> MineStats = [];
    private int mineType = -1, mineExpect;
    private bool pathToGoal;
    private int idx, bestIdx, lastProgressTick, offPathTicks, stuckCount, tick, planFailStreak, searchHold, jumpFails;
    private Point stuckNode = new(-1, -1);

    private readonly Dictionary<(long, long), int> attempts = [];
    private int offPathCount;
    private readonly Dictionary<(long, long), int> searchFails = [];
    private bool committed;
    private PolicyRun run;
    private Vector2[] pred = new Vector2[250], predBest = new Vector2[250], predTmp = new Vector2[250];
    private int predLen, runT;
    private Point committedLanding;

    private enum Act { None, Mine, Bridge, Pillar }
    private Act act;
    private readonly List<Point> work = [];
    private Point lastMineFail = new(-1, -1);
    private int mineFails, plugTicks;
    private int workTicks, workLimit, pillarPhase, pillarTries, phaseTicks;
    private bool issued;
    private Point workCell;

    public void SetGoal(IGoal goal)
    {
        Goal = goal;
        Arrived = false;
        Failure = null;
        path = null;
        planner = null;
        committed = false;
        act = Act.None;
        stuckCount = 0;
        planFailStreak = 0;
        lastProgressTick = tick;
        trail.Clear();
        tried.Clear();
        stallLevel = 0;
        fallbackTicks = 0;
        lastStall = new Point(-1000, -1000);
    }

    public void Replan(string why)
    {
        Log?.Invoke($"replan: {why}");
        path = null;
        planner = null;
        committed = false;
        act = Act.None;
    }

    public static void ClearControls(Player p)
    {
        p.controlLeft = p.controlRight = p.controlUp = p.controlDown = p.controlJump = false;
        p.controlUseItem = p.controlUseTile = p.controlHook = p.controlMount = p.controlThrow = false;
        p.controlQuickHeal = p.controlQuickMana = p.controlInv = p.controlSmart = p.controlTorch = false;
    }

    public static void Aim(Point tile)
    {
        Main.mouseX = (int)(tile.X * 16 + 8 - Main.screenPosition.X);
        Main.mouseY = (int)(tile.Y * 16 + 8 - Main.screenPosition.Y);
    }

    public static void AimWorld(Vector2 world)
    {
        Main.mouseX = (int)(world.X - Main.screenPosition.X);
        Main.mouseY = (int)(world.Y - Main.screenPosition.Y);
    }

    public static Point NodeOf(Player p) => Kinematics.NodeOf(p.position, p.width, p.height);

    /// <summary>In still water and hardly moving up or down: standing in the shallows or floating, never Grounded.</summary>
    public static bool Wading(Player p) => p.wet && !p.lavaWet && !p.honeyWet && Math.Abs(p.velocity.Y) < 1f;

    /// <summary>
    /// Standing: no vertical speed, or the small speeds of walking down slopes with floor right below, or of bobbing
    /// in the shallows over a floor (seed 3: at a lake's edge every move waited for a landing that never came).
    /// </summary>
    public static bool Grounded(Player p) =>
        p.velocity.Y == 0f || p.velocity.Y > 0f && p.velocity.Y <= 1f && p.jump == 0
        && Collision.SolidCollision(new Vector2(p.position.X, p.position.Y + p.height), p.width, 3, true)
        || Wading(p) && p.jump == 0 && Collision.SolidCollision(new Vector2(p.position.X, p.position.Y + p.height), p.width, 6, true);

    public static bool SolidTile(int x, int y)
    {
        Tile t = Main.tile[x, y];
        return t.HasTile && !t.IsActuated && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
    }

    public static bool SupportTile(int x, int y)
    {
        Tile t = Main.tile[x, y];
        return SolidTile(x, y) || NavGrid.TopTile(t);
    }

    private int doorTicks, doorOpens;

    private bool OpenNearDoor(Player p)
    {
        int cx = (int)(p.Center.X / 16f), feet = (int)((p.position.Y + p.height - 1) / 16f);
        // Not in the underworld: the hell box's doors keep the Guide in (out, he dies in the lava: a stray Wall).
        if (feet >= Main.UnderworldLayer) return false;
        for (int d = 1; d <= 12; d++)
            foreach (int x in new[] { cx - d, cx + d })
                for (int y = feet; y >= feet - 2; y--)
                {
                    Tile t = Main.tile[x, y];
                    if (!t.HasTile || t.TileType != TileID.ClosedDoor) continue;
                    int top = y - t.TileFrameY / 18 % 3, dir = x > cx ? 1 : -1;
                    bool ok = WorldGen.OpenDoor(x, top, dir) || WorldGen.OpenDoor(x, top, -dir);
                    Log?.Invoke($"no plan: door at {x},{top} {(ok ? "opened" : "would not open")}");
                    if (ok) return true;
                }
        return false;
    }

    /// <summary>
    /// A shut door the body walks into, opened as a player does (the right click: headless the interaction path does not
    /// fire, so WorldGen.OpenDoor, the call it makes), after half a second against it (f15 seed 55: 9 of 10 x_grenades
    /// "timeout", the pilot in the NPC house's east room pressed against its shut inner door for the 600 s).
    /// </summary>
    private void OpenDoorAhead(Player p)
    {
        int dir = p.controlRight ? 1 : p.controlLeft ? -1 : 0;
        if (dir == 0 || Math.Abs(p.velocity.X) > 0.5f || p.Bottom.Y / 16f >= Main.UnderworldLayer) { doorTicks = 0; return; }
        int x = dir > 0 ? (int)((p.position.X + p.width + 2) / 16f) : (int)((p.position.X - 2) / 16f);
        int feet = (int)((p.position.Y + p.height - 1) / 16f);
        for (int y = feet; y >= feet - 2; y--)
        {
            Tile t = Main.tile[x, y];
            if (!t.HasTile || t.TileType != TileID.ClosedDoor) continue;
            if (++doorTicks < 30) return;
            int top = y - t.TileFrameY / 18 % 3;
            if (!WorldGen.OpenDoor(x, top, dir)) WorldGen.OpenDoor(x, top, -dir);
            Log?.Invoke($"door opened at {x},{top} (walking {(dir > 0 ? "right" : "left")})");
            doorTicks = 0;
            return;
        }
        doorTicks = 0;
    }

    public void Control(Player p)
    {
        NavGrid.LavaImmune = p.lavaImmune || p.HasBuff(BuffID.ObsidianSkin);
        NavGrid.FireWalk = p.fireWalk || p.HasBuff(BuffID.ObsidianSkin);
        tick++;
        if (tick % 30 == 0 && p.HasBuff(BuffID.Burning))
        {
            Collision.HurtTile h = Collision.HurtTiles(p.position, p.width, p.height, p);
            Log?.Invoke($"burning: {(h.type >= 0 ? TileID.Search.GetName(h.type) + $" at {h.x},{h.y}" : "no hot tile touched")} feet {NodeOf(p)}");
        }
        if (Goal == null || Failure != null) return;
        // Walking starts out of the cart (a rail task leaves the pilot in it when stopped on a bridge).
        if (Common.Movement.Cart.Riding(p))
        {
            p.mount.Dismount(p);
            return;
        }
        OpenDoorAhead(p);
        Point node = NodeOf(p);
        bool grounded = Grounded(p);
        // Wading at the goal counts too (seed 3: bobbing at a pool's edge beside the iron, "end without arrival"
        // for 60 s); the steps that need footing (placing, crafting) check Grounded themselves.
        bool wading = Wading(p);
        // Out of breath at a goal under water: air first (tf_vabcd_B_s1088_3/4: "arrived" at a submerged chest, wading counts,
        // so the reflex below never ran and the pilot drowned three times over standing at it).
        // Only once the breath is down to a fifth: opening the chest first and leaving is faster, and an early reflex pulled the
        // pilot off the submerged chest at 1363,543 (seed 1088) to bob under air it could not reach (tf_vcc_C_s1088_1-4, a death each).
        if (Common.Fixes.On('c') && p.breath <= p.breathMax / 5 && DrownReflex(p))
        {
            Arrived = false;
            return;
        }
        if ((grounded || wading) && Goal.Contains(node.X, node.Y))
        {
            Arrived = true;
            Mode = "arrived";
            Brake(p);
            return;
        }
        Arrived = false;

        if (FallReflex(p, grounded)) return;
        if (SuffocationReflex(p)) return;
        if (DrownReflex(p)) return;
        if (WebReflex(p)) return;
        if (PlateReflex(p)) return;
        if (Watchdog(p, node, grounded) || Failure != null) return;

        if (act != Act.None)
        {
            if (Math.Abs(p.velocity.X) > 2.5f || p.velocity.Y > (act == Act.Pillar ? 9f : 6f))
            {
                // A hit's knockback says nothing about the edge (immunity is 40 ticks from the hit).
                bool hit = p.immune && p.immuneTime > 25;
                Log?.Invoke($"{act} aborted: {(hit ? "knocked by a hit" : "knocked/falling")} v {p.velocity}");
                if (act is Act.Pillar or Act.Bridge && !hit) BanNextEdge(node);
                act = Act.None;
                committed = false;
                path = null;
                Replans++;
                return;
            }
            DoAct(p, node, grounded);
            return;
        }

        if (committed)
        {
            // Landed; or wading, where Grounded never holds; or a second past the prediction (seed 3: "air" for 60 s
            // in a lake's shallows).
            if ((grounded || wading) && runT >= 2 || runT > predLen + 60)
                committed = false;
            else if (runT < predLen && Vector2.Distance(p.position, pred[runT]) > 6f)
            {
                Deviations++;
                Log?.Invoke($"deviation t{runT} pos {p.position} pred {pred[runT]}");
                committed = false;
            }
            else
            {
                SimState s = SimState.From(p);
                ApplyInput(p, run.Next(runT, s));
                runT++;
                Mode = "air";
                return;
            }
        }

        if (path == null)
        {
            Mode = "plan";
            Brake(p);
            if (grounded || p.wet) Plan(p, node);
            return;
        }

        SyncIndex(node, grounded);
        if (idx < 0)
        {
            if (++offPathTicks > 12 && (grounded || p.wet))
            {
                offPathTicks = 0;
                if (++offPathCount % 20 == 1)
                    Log?.Invoke($"off path at {node} pos {p.position} v {p.velocity}; path {string.Join(" ", path.Skip(Math.Max(0, bestIdx - 1)).Take(5))}\n{Dump(node.X, node.Y)}");
                Replan("off path");
                return;
            }
            idx = Math.Max(0, bestIdx);
        }
        else offPathTicks = 0;
        if (idx + 1 < path.Count)
            tried[(NavGrid.Key(path[idx].X, path[idx].Y), NavGrid.Key(path[idx + 1].X, path[idx + 1].Y))] = tick;

        // No progress for a while: replan from here; repeated at one spot is a failure.
        if (tick - lastProgressTick > 360)
        {
            lastProgressTick = tick;
            if (node == stuckNode) stuckCount++;
            else stuckCount = 1;
            stuckNode = node;
            if (stuckCount >= 6)
            {
                Failure = "stuck";
                return;
            }
            // The same plan would fail the same way: ban the edge being attempted, then replan.
            if (idx >= 0 && idx + 1 < path.Count)
            {
                Log?.Invoke($"no progress on {path[idx]}->{path[idx + 1]}; banning edge\n{Dump(node.X, node.Y)}");
                Planner.BannedEdges.Add((NavGrid.Key(path[idx].X, path[idx].Y), NavGrid.Key(path[idx + 1].X, path[idx + 1].Y)));
            }
            Replan("no progress");
            return;
        }

        if (!grounded)
        {
            if (!SearchAndCommit(p, node, airborne: true)) HoldToward(p, path[Math.Min(idx + 1, path.Count - 1)].X, node);
            return;
        }

        if (idx >= path.Count - 1)
        {
            Replan(pathToGoal ? "end without arrival" : "horizon reached");
            return;
        }


        Planner.Step next = path[idx + 1];
        Planner.Step cur = path[idx];
        int dir = Math.Sign(next.X - cur.X);
        Mode = next.Move.ToString();
        // Terrain edits act on the body where it actually stands (half blocks and slopes shift it a row
        // from the planner's node); further off than one tile, replan.
        if (next.Move is Planner.Move.Bridge or Planner.Move.Pillar or Planner.Move.DigUp or Planner.Move.DigDown
                or Planner.Move.DigWalk or Planner.Move.DigStepUp
            && (node.X != cur.X || node.Y != cur.Y))
        {
            if (Math.Abs(node.X - cur.X) > 1 || Math.Abs(node.Y - cur.Y) > 1)
            {
                Replan("misaligned for " + next.Move);
                return;
            }
            cur = new Planner.Step { X = node.X, Y = node.Y, Move = cur.Move };
            next = new Planner.Step { X = node.X + dir, Y = next.Y - path[idx].Y + node.Y, Move = next.Move };
        }
        switch (next.Move)
        {
            case Planner.Move.Walk:
            case Planner.Move.StepUp:
                Steer(p, node, next, dir, SpeedCap());
                break;
            case Planner.Move.Fall:
                Steer(p, node, next, dir, 2.2f);
                break;
            case Planner.Move.Jump:
                if (p.wet && !p.lavaWet)
                {
                    // Water physics (half speed, 30-tick jumps) are outside the dry templates: swim toward it.
                    HoldToward(p, next.X, node);
                    p.controlJump = next.Y <= node.Y + 1 && (tick & 15) < 13;
                    Mode = "swim";
                    break;
                }
                if (node.X != cur.X || Math.Abs(node.Y - cur.Y) > 1)
                {
                    Walk(p, node, cur.X, Math.Sign(cur.X - node.X), 2f);
                    break;
                }
                if (tick < searchHold)
                {
                    Align(p, cur.X);
                    break;
                }
                if (!SearchAndCommit(p, node, airborne: false))
                {
                    // From speed the jump did not work out: settle on the take-off node and retry from rest.
                    // Slopes can keep the body from ever settling, so failures are also counted per edge.
                    var edge = (NavGrid.Key(cur.X, cur.Y), NavGrid.Key(next.X, next.Y));
                    int fails = searchFails.GetValueOrDefault(edge) + 1;
                    searchFails[edge] = fails;
                    bool atRest = Math.Abs(p.velocity.X) <= 0.3f && Centered(p, cur.X);
                    if (atRest && ++jumpFails >= 2 || fails >= 6)
                    {
                        Log?.Invoke($"jump {cur}->{next} infeasible ({fails} searches); banning edge\n{Dump(cur.X, cur.Y)}");
                        Planner.BannedEdges.Add(edge);
                        jumpFails = 0;
                        Replan("jump infeasible");
                        break;
                    }
                    searchHold = tick + (atRest ? 2 : 8);
                    Align(p, cur.X);
                }
                else jumpFails = 0;
                break;
            case Planner.Move.Drop:
                if (!Centered(p, cur.X) || Math.Abs(p.velocity.X) > 0.5f) Align(p, cur.X);
                else p.controlDown = true;
                break;
            case Planner.Move.DigWalk:
            case Planner.Move.DigStepUp:
            case Planner.Move.DigDown:
            case Planner.Move.DigUp:
            {
                List<Point> cells = DigCells(cur, next);
                cells.RemoveAll(c => !SolidTile(c.X, c.Y));
                bool vertical = next.Move is Planner.Move.DigDown or Planner.Move.DigUp;
                if (cells.Count == 0)
                {
                    if (next.Move == Planner.Move.DigUp) StartPillar(p, cur);
                    else if (vertical) Walk(p, node, cur.X, 0, 0.5f);
                    else Walk(p, node, next.X, dir, 2f);
                    break;
                }
                if (vertical && !Centered(p, cur.X) || Math.Abs(p.velocity.X) > 0.6f)
                {
                    Align(p, cur.X);
                    break;
                }
                if (next.Move == Planner.Move.DigDown && CapShaft(p, new Point(cur.X, cur.Y))) break;
                StartMine(cells);
                DoAct(p, node, grounded);
                break;
            }
            case Planner.Move.Pillar:
                if (!Centered(p, cur.X) || Math.Abs(p.velocity.X) > 0.5f) Align(p, cur.X);
                else StartPillar(p, cur);
                break;
            case Planner.Move.Bridge:
            {
                Point cell = dir > 0 ? new Point(cur.X + 1, cur.Y + 1) : new Point(cur.X, cur.Y + 1);
                if (SupportTile(cell.X, cell.Y)) Walk(p, node, next.X, dir, 2f); // placed (or already there): step on
                else if (Math.Abs(p.velocity.X) > 0.5f) Brake(p);
                else
                {
                    act = Act.Bridge;
                    workCell = cell;
                    workTicks = 0;
                    issued = false;
                }
                break;
            }
        }
    }

    private int reflexHold;

    /// <summary>
    /// Safety reflex below the planner: a long fall that no committed rollout is handling fires the
    /// Cloud in a Bottle (or any double jump) before the 25-tile fall-damage threshold (any upward speed resets fallStart).
    /// </summary>
    private bool FallReflex(Player p, bool grounded)
    {
        if (reflexHold > 0)
        {
            reflexHold--;
            p.controlJump = true;
            return true;
        }
        if (grounded || p.velocity.Y <= 1f || committed && run.P.CloudDelay != Policy.Never) return false;
        int fell = (int)(p.position.Y / 16f) - p.fallStart;
        // Any double jump will do (Player.Update resets fallStart while jump > 0): the WR's Sandstorm in a Bottle too
        // (f2_s55_2: 140 fall damage 39 rows down a jungle shaft with the Sandstorm unused).
        // No jump left: the Umbrella in hand (no fall damage) before it is too late (f25_s55_5: 25 respawns at world spawn down the
        // hellevator's mouth, dead of the fall 13 s later, "k_go started more than 30 times").
        if (fell >= 12 && !p.AnyExtraJumpUsable() && !p.mount.Active)
        {
            for (int i = 0; i < 50; i++)
                if (p.inventory[i].type == ItemID.Umbrella)
                {
                    Campaign.Bag.Hold(p, i);
                    return false;
                }
        }
        if (fell < 19 || !p.AnyExtraJumpUsable()) return false;
        if (!p.releaseJump) return true; // release this tick so next tick's press registers
        Log?.Invoke($"fall reflex: double jump after {fell} tiles");
        p.controlJump = true;
        reflexHold = 11;
        committed = false;
        return true;
    }

    private int frozenTicks, digOuts;

    /// <summary>A full block in one of the body's cells.</summary>
    private static bool BodyFilled(Player p)
    {
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        int y0 = (int)(p.position.Y / 16f), y1 = (int)((p.position.Y + p.height - 1) / 16f);
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            if (SolidTile(x, y) && !Main.tile[x, y].IsHalfBlock && Main.tile[x, y].Slope == Terraria.ID.SlopeType.Solid) return true;
        return false;
    }

    /// <summary>
    /// Buried by falling sand (Suffocation drains life without a hit), or wedged a few pixels into a wall for a
    /// second without moving (wr8a_s3 at 1577,231: half the body over a one-cell pool beside a slope, 3 px into the
    /// column at 1578, every planned move "no progress" for the rest of the run): mine out the tiles in the body.
    /// </summary>
    private bool SuffocationReflex(Player p)
    {
        frozenTicks = p.position == p.oldPosition ? frozenTicks + 1 : 0;
        bool buried = p.HasBuff(BuffID.Suffocation);
        if (!buried && frozenTicks < 60) return false;
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        int y0 = (int)(p.position.Y / 16f), y1 = (int)((p.position.Y + p.height - 1) / 16f);
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            // Wedged: full blocks only (feet standing on a half block or a slope share its cell).
            if (SolidTile(x, y) && (buried || !Main.tile[x, y].IsHalfBlock && Main.tile[x, y].Slope == Terraria.ID.SlopeType.Solid))
            {
                if (path != null) Replan(p.HasBuff(BuffID.Suffocation) ? "suffocating" : $"wedged in {x},{y}");
                if (p.itemAnimation == 0) p.selectedItem = Kit.PickSlot;
                Aim(new Point(x, y));
                p.controlUseItem = p.selectedItem == Kit.PickSlot;
                Mode = "unbury";
                return true;
            }
        return false;
    }

    private int drownTicks, drownDir, drownBreath, drownNearTicks;
    private Point? drownAir;
    /// <summary>Air cells the pilot reached without getting breath back (a pocket the head cannot rise into): not aimed at again.</summary>
    private readonly HashSet<Point> badAir = [];

    /// <summary>
    /// Under water with half the breath gone (a pond the path dug down from, a flooded pit): swim
    /// for the surface. Each fresh jump press in water is a swim stroke, so the key is pulsed, and
    /// the pilot swims toward the nearest cell of open air the water connects to (else the way it
    /// faces). The plan is dropped: it led here. Held in place for a second (a flooded jungle pocket
    /// under a solid ceiling: wrn5_s34/s47, three drownings bobbing at one spot for 15-20 s), the
    /// pickaxe opens the way: the tile over the head (water does not rise into it), or the one
    /// toward the air.
    /// </summary>
    private bool DrownReflex(Player p)
    {
        if (!p.wet || p.lavaWet || p.breath > p.breathMax / 2) { drownTicks = 0; drownNearTicks = 0; return false; }
        Point head = new((int)(p.Center.X / 16f), (int)((p.position.Y + 6f) / 16f));
        // At the air cell (within a tile and a half of the head) for a second with no breath back: it is not air the body can
        // use (tour3_C_s2345_4: the reflex aimed at 1346,632, the pilot swam a flooded loop 612-638 for 20 s past it and drowned
        // the same way on five reloads).
        if (Common.Fixes.On('c') && drownAir is Point na && Math.Abs(na.X * 16f + 8f - p.Center.X) < 24f && Math.Abs(na.Y * 16f + 8f - p.position.Y) < 24f)
        {
            if (++drownNearTicks > 60 && p.breath <= drownBreath)
            {
                badAir.Add(na);
                Log?.Invoke($"drown reflex: no breath at {na}, looking elsewhere");
                drownTicks = drownTicks / 90 * 90 + 90;
                drownNearTicks = 0;
            }
        }
        else drownNearTicks = 0;
        if (drownTicks % 90 == 0)
        {
            drownAir = NearestAir(head, 14, badAir);
            drownBreath = p.breath;
            if (!Common.Fixes.On('c')) drownDir = drownAir is Point a0 ? Math.Sign(a0.X - head.X) : p.direction;
        }
        // Steered every tick (a sign set once a second-and-a-half swam past the pocket): toward the air cell's column, held there.
        if (Common.Fixes.On('c')) drownDir = drownAir is Point a ? (Math.Abs(a.X * 16f + 8f - p.Center.X) < 4f ? 0 : Math.Sign(a.X * 16f + 8f - p.Center.X)) : p.direction;
        if (drownTicks++ == 0)
        {
            Log?.Invoke($"drown reflex at {NodeOf(p)} breath {p.breath}/{p.breathMax}{(drownAir is Point air ? $", air at {air}" : ", no air near")}");
            if (path != null) Replan("drowning");
        }
        Mode = "swim";
        bool up = drownAir is not Point g || g.Y < head.Y;
        // Stuck: no breath back a second after the last search (bobbing up and down under a ceiling counts:
        // f9_s34_1 drowned 3 rows under the roof of the web cave at 2207,344).
        if (drownTicks % 90 > 60 && p.breath <= drownBreath)
        {
            // The body is two columns wide: both cells over it, or the column beside it at head and chest height.
            int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f), top = (int)(p.position.Y / 16f);
            // Up to 4 rows: bobbing under a cave roof, the pilot spends the check at the bottom of the bob with water over
            // its head (p5_s34_1: three rows of bobbing at 2207,344-347 and not one swing at the roof).
            var over = Enumerable.Range(1, 4).SelectMany(dy => Enumerable.Range(x0, x1 - x0 + 1).Select(x => new Point(x, top - dy)));
            var side = drownDir == 0 ? [] : Enumerable.Range(top, 2).Select(y => new Point(drownDir < 0 ? x0 - 1 : x1 + 1, y));
            var cells = up ? over.Concat(side) : side.Concat(over);
            // Cobwebs too: the dry cell over the web cave's pool was a web the body could not rise into (seed 34 at
            // 2207,345, four drownings bobbing under it).
            if (cells.Where(c => SolidTile(c.X, c.Y) || Main.tile[c.X, c.Y].HasTile && Main.tile[c.X, c.Y].TileType == TileID.Cobweb)
                .Cast<Point?>().FirstOrDefault() is Point dig)
            {
                if (p.itemAnimation == 0) p.selectedItem = Kit.PickSlot;
                Aim(dig);
                p.controlUseItem = p.selectedItem == Kit.PickSlot;
                Mode = "swim dig";
            }
        }
        p.controlJump = up && drownTicks % 4 < 2;
        p.controlLeft = drownDir < 0;
        p.controlRight = drownDir > 0;
        return true;
    }

    /// <summary>Closest open-air cell (no tile, no liquid) at or over head height the water around the head connects to, within `radius`.</summary>
    private static Point? NearestAir(Point head, int radius, HashSet<Point> bad = null)
    {
        var seen = new HashSet<Point> { head };
        var queue = new Queue<Point>();
        queue.Enqueue(head);
        while (queue.Count > 0)
        {
            Point c = queue.Dequeue();
            foreach (Point d in new Point[] { new(0, -1), new(-1, 0), new(1, 0), new(0, 1) })
            {
                Point n = new(c.X + d.X, c.Y + d.Y);
                if (Math.Abs(n.X - head.X) > radius || Math.Abs(n.Y - head.Y) > radius || !WorldGen.InWorld(n.X, n.Y, 2)
                    || SolidTile(n.X, n.Y) || !seen.Add(n)) continue;
                // Breathing needs the head out: a dry cell under the water line (f7_s55_1 at 2099,542) is no air.
                if (Main.tile[n.X, n.Y].LiquidAmount == 0 && n.Y <= head.Y && (bad == null || !bad.Contains(n))) return n;
                queue.Enqueue(n);
            }
        }
        return null;
    }

    private int webTicks;
    private Point plate = new(-1, -1);
    private int plateTicks;
    private readonly HashSet<Point> platesGiven = [];

    /// <summary>
    /// A pressure plate within the pickaxe's reach is mined (breaking one does not fire it; the temple walk does the
    /// same). Routing round them was not enough: a hit's knockback or a dodge put the body on one two columns off the
    /// path (seed 15: the boulder over the plate at 2069,539 killed the pilot in 5 of 9 batches, 146-160 damage).
    /// </summary>
    private bool PlateReflex(Player p)
    {
        if (plate.X >= 0)
        {
            Tile t = Main.tile[plate.X, plate.Y];
            if (!t.HasTile || t.TileType != TileID.PressurePlates || ++plateTicks > 120 || !InReach(p, plate, PickBoost(p)))
            {
                if (t.HasTile && t.TileType == TileID.PressurePlates) platesGiven.Add(plate);
                else Log?.Invoke($"plate at {plate} mined");
                plate = new Point(-1, -1);
                return false;
            }
            if (p.itemAnimation == 0) p.selectedItem = Kit.PickSlot;
            Aim(plate);
            p.controlUseItem = p.selectedItem == Kit.PickSlot;
            // In the air (a fall down a shaft onto one: f14_s15_1) the swing rides along and the move goes on.
            if (!Grounded(p) || committed) return false;
            Brake(p);
            Mode = "plate";
            return true;
        }
        // Every tick: a fight that ended beside one handed back to a jump onto it before a slower scan saw it
        // (p6_s34_1: the plate over Explosives at 2133,403).
        int px = (int)(p.Center.X / 16f), py = (int)(p.Center.Y / 16f);
        for (int x = px - 6; x <= px + 6; x++)
        for (int y = py - 5; y <= py + 6; y++)
        {
            var c = new Point(x, y);
            if (!WorldGen.InWorld(x, y, 2) || !Main.tile[x, y].HasTile || Main.tile[x, y].TileType != TileID.PressurePlates
                || platesGiven.Contains(c) || !InReach(p, c, PickBoost(p))) continue;
            plate = c;
            plateTicks = 0;
            return PlateReflex(p);
        }
        return false;
    }

    /// <summary>
    /// A cobweb holding the body (Player.StickyMovement: speed capped at 1 px/tick and damped every tick, no
    /// jump) breaks only after 20-100 ticks of the body moving through it; a pilot whose planned step needs it
    /// to fall or walk out gets no velocity to break it with (wr3_s3: "air" in a web at 1577,231 for 2000+ s,
    /// every later step stuck). A web is tileCut: a pickaxe swing at it cuts it, as at a mushroom.
    /// </summary>
    private bool WebReflex(Player p)
    {
        if (WebOnBody(p) is not Point w)
        {
            webTicks = 0;
            return false;
        }
        if (webTicks++ == 0) Log?.Invoke($"web at {w}: cutting it");
        // Moving through it breaks it too; a minute of cutting without that is a web out of reach: leave it to the planner.
        if (webTicks > 3600) return false;
        Mode = "web";
        if (p.itemAnimation == 0) p.selectedItem = Kit.PickSlot;
        Aim(w);
        p.controlUseItem = p.selectedItem == Kit.PickSlot;
        return true;
    }

    /// <summary>A cobweb the body overlaps, by Collision.StickyTiles' own test (which also rolls dust, so not called here).</summary>
    private static Point? WebOnBody(Player p)
    {
        for (int i = (int)(p.position.X / 16f); i <= (int)((p.position.X + p.width) / 16f); i++)
        for (int j = (int)(p.position.Y / 16f); j <= (int)((p.position.Y + p.height) / 16f); j++)
        {
            if (!WorldGen.InWorld(i, j)) continue;
            Tile t = Main.tile[i, j];
            if (!t.HasTile || t.IsActuated || t.TileType != TileID.Cobweb) continue;
            if (p.position.X + p.width > i * 16 && p.position.X < i * 16 + 16f && p.position.Y + p.height > j * 16 && p.position.Y < j * 16 + 16.01f)
                return new Point(i, j);
        }
        return null;
    }

    // ---------------------------------------------------------------- stall watchdog

    /// <summary>A stall: every body sample of the last StallTicks fits in a StallBox x StallBox tile box.</summary>
    private const int StallTicks = 20 * 60, StallSample = 30, StallBox = 6, FallbackTicks = 15 * 60;
    public int Stalls;
    private readonly Queue<Vector2> trail = new();
    private readonly Dictionary<(long, long), int> tried = [];
    private int stallLevel, fallbackTicks;
    private Point lastStall = new(-1000, -1000), fallbackFrom;

    /// <summary>
    /// Watchdog over the edge-level progress check: the body is sampled every half second, and 20 s
    /// of samples inside a 6-tile box while navigating is a stall: the planner keeps choosing moves the
    /// world does not allow (a fall through a floor it misread, a jump that never lands), each one
    /// banned in turn and replaced by a near copy. Stalls at the same place escalate:
    /// 1. ban every edge tried from inside the box at once, and replan;
    /// 2. leave the planner: drop or dig straight toward the goal for up to 15 s;
    /// 3. give the goal up, so the task moves on instead of spending its budget here.
    /// </summary>
    private bool Watchdog(Player p, Point node, bool grounded)
    {
        if (fallbackTicks > 0)
        {
            Fallback(p, node, grounded);
            return true;
        }
        if (tick % StallSample != 0) return false;
        trail.Enqueue(p.Center / 16f);
        if (trail.Count <= StallTicks / StallSample) return false;
        trail.Dequeue();
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        foreach (Vector2 v in trail)
        {
            x0 = Math.Min(x0, v.X);
            y0 = Math.Min(y0, v.Y);
            x1 = Math.Max(x1, v.X);
            y1 = Math.Max(y1, v.Y);
        }
        if (x1 - x0 >= StallBox || y1 - y0 >= StallBox) return false;

        trail.Clear();
        Stalls++;
        var at = new Point((int)((x0 + x1) / 2), (int)((y0 + y1) / 2));
        stallLevel = Math.Abs(at.X - lastStall.X) + Math.Abs(at.Y - lastStall.Y) > 30 ? 1 : stallLevel + 1;
        lastStall = at;
        int banned = 0;
        if (stallLevel == 1)
        {
            foreach (((long from, long to) e, int t) in tried)
            {
                int ex = (int)(e.from >> 32), ey = (int)(uint)e.from;
                if (tick - t > StallTicks || ex < x0 - 2 || ex > x1 + 2 || ey < y0 - 2 || ey > y1 + 4) continue;
                Planner.BannedEdges.Add(e);
                banned++;
            }
            if (banned == 0) stallLevel = 2; // nothing planned here to ban (mining, re-planning): straight to the fallback
        }
        tried.Clear();
        string response = stallLevel switch { 1 => $"banned {banned} edges", 2 => "drop/dig fallback", _ => "goal given up" };
        Log?.Invoke($"STALL {stallLevel} at {at} box {x1 - x0:F1}x{y1 - y0:F1} for {StallTicks / 60} s, mode {Mode}: {response}\n{Dump(node.X, node.Y)}");
        if (stallLevel >= 3)
        {
            Failure = $"stall at {at.X},{at.Y}";
            return true;
        }
        Replan("stall");
        if (stallLevel == 2)
        {
            fallbackTicks = FallbackTicks;
            fallbackFrom = node;
        }
        return true;
    }

    /// <summary>
    /// Planner-free way out of a stall: toward the goal's nearest point, press down through platforms
    /// and dig the floor when the goal is below, else dig the next column and walk. Ends after 12 tiles
    /// of movement or 15 s and hands back to the planner; a cell it cannot dig (pick power, lava next
    /// to it, a blacklisted tile, the goal above) gives the goal up.
    /// </summary>
    private void Fallback(Player p, Point node, bool grounded)
    {
        Mode = "fallback";
        fallbackTicks--;
        Point g = Goal.Nearest(node);
        int dx = g.X - node.X, dy = g.Y - node.Y;
        bool moved = Math.Abs(node.X - fallbackFrom.X) + Math.Abs(node.Y - fallbackFrom.Y) >= 12;
        if (fallbackTicks == 0 || moved || Math.Abs(dx) + Math.Abs(dy) <= 2)
        {
            fallbackTicks = 0;
            Log?.Invoke($"fallback {(moved ? "moved" : "ended")} at {node} from {fallbackFrom}");
            Replan("fallback over");
            return;
        }
        if (act == Act.Mine)
        {
            DoAct(p, node, grounded);
            return;
        }
        // Not grounded but not moving either: resting on a slope at a pool's edge, which Grounded misses (seed 3,
        // 2205,356: "air" for 60 s, then given up). Standing still counts as standing.
        if (!grounded && !Wading(p) && p.position != p.oldPosition) return;
        bool down = dy > 1 && dy * 2 >= Math.Abs(dx);
        int dir = Math.Sign(dx);
        if (!down && dir == 0)
        {
            GiveUp(node, "goal straight above");
            return;
        }
        List<Point> cells = down
            ? [new(node.X, node.Y + 1), new(node.X + 1, node.Y + 1)]
            : [new(dir > 0 ? node.X + 2 : node.X - 1, node.Y - 2), new(dir > 0 ? node.X + 2 : node.X - 1, node.Y - 1), new(dir > 0 ? node.X + 2 : node.X - 1, node.Y)];
        cells.RemoveAll(c => !SolidTile(c.X, c.Y));
        if (down && (!Centered(p, node.X) || Math.Abs(p.velocity.X) > 0.5f))
        {
            Align(p, node.X);
            return;
        }
        if (cells.Count == 0)
        {
            if (down) p.controlDown = true; // platform or nothing under the feet: drop through
            else Walk(p, node, node.X + dir, dir, 2f);
            return;
        }
        var miner = new Miner(p, p.inventory[Kit.PickSlot]);
        // Lava beside a cell to dig (a pocket the shaft meets over the underworld: f3 batch, 6 hellevators given up
        // "cannot dig" next to one): blocks into the lava cells first, as a runner plugs it, for up to 3 s.
        if (cells.All(c => miner.Ticks(c.X, c.Y) >= 0 && !NavGrid.Blacklist.Contains(NavGrid.Key(c.X, c.Y))) && Kit.Blocks(p) > 0 && lavaPlugTicks < 180)
            foreach (Point c in cells)
                for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    Point q = new(c.X + i, c.Y + j);
                    Tile t = Main.tile[q.X, q.Y];
                    if (SolidTile(q.X, q.Y) || t.LiquidAmount == 0 || t.LiquidType != LiquidID.Lava || !InReach(p, q)) continue;
                    lavaPlugTicks++;
                    if (lavaPlugTicks % 60 == 1) Log?.Invoke($"lava plug at {q} before digging {c}");
                    Brake(p);
                    if (p.itemAnimation == 0) p.selectedItem = Kit.BlockSlot;
                    Aim(q);
                    p.controlUseItem = p.selectedItem == Kit.BlockSlot;
                    return;
                }
        foreach (Point c in cells)
            if (miner.Ticks(c.X, c.Y) < 0 || NavGrid.Blacklist.Contains(NavGrid.Key(c.X, c.Y)) || LavaNear(c))
            {
                GiveUp(node, $"cannot dig {c}");
                return;
            }
        lavaPlugTicks = 0;
        StartMine(cells);
        DoAct(p, node, grounded);
    }

    private int lavaPlugTicks;

    private void GiveUp(Point node, string why)
    {
        lavaPlugTicks = 0;
        fallbackTicks = 0;
        act = Act.None;
        Log?.Invoke($"fallback at {node}: {why}; goal given up");
        Failure = $"stall at {lastStall.X},{lastStall.Y} ({why})";
    }

    /// <summary>
    /// A bridge or thin ledge over a lava lake: under any of the pilot's columns (±2), at most 2 solid rows (the bridge)
    /// and then open air down to lava within 30 rows. Lava under solid ground (the underworld's floor) does not count.
    /// </summary>
    public static bool OverLava(Player p)
    {
        int cx = (int)(p.Center.X / 16f), fy = (int)((p.Bottom.Y + 2f) / 16f);
        for (int x = cx - 2; x <= cx + 2; x++)
        {
            int y = fy, solid = 0;
            while (solid < 3 && WorldGen.InWorld(x, y) && SolidTile(x, y)) { y++; solid++; }
            if (solid >= 3) continue;
            for (; y <= fy + 30 && WorldGen.InWorld(x, y); y++)
            {
                Tile t = Main.tile[x, y];
                if (t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava) return true;
                if (SolidTile(x, y)) break;
            }
        }
        return false;
    }

    private static bool LavaNear(Point c)
    {
        for (int i = -1; i <= 1; i++)
        for (int j = -1; j <= 1; j++)
        {
            Tile t = Main.tile[c.X + i, c.Y + j];
            if (t.LiquidAmount > 0 && t.LiquidType is LiquidID.Lava or LiquidID.Shimmer) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- planning

    private void Plan(Player p, Point node)
    {
        if (planner == null)
        {
            JumpTemplates.Use(MoveStats.From(p));
            var miner = new Miner(p, p.inventory[Kit.PickSlot]);
            (int x0, int y0, int w, int h) = Window(node, Goal.Nearest(node), 1f + 0.6f * planFailStreak);
            var grid = new NavGrid(x0, y0, w, h, miner, Threats);
            // The 20 px body can stand on the last pixels of a ledge, where the rounded node has no floor:
            // start from the nearest node that is standable (else just free), preferring the same row.
            Point start = node;
            Point[] around = [new(0, 0), new(-1, 0), new(1, 0), new(0, -1), new(0, 1), new(-1, -1), new(1, -1), new(-1, 1), new(1, 1)];
            Point? pick = null;
            foreach (Point o in around)
                if (grid.Standable(node.X + o.X, node.Y + o.Y)) { pick = new Point(node.X + o.X, node.Y + o.Y); break; }
            if (pick == null)
                foreach (Point o in around)
                    if (grid.BodyFree(node.X + o.X, node.Y + o.Y)) { pick = new Point(node.X + o.X, node.Y + o.Y); break; }
            if (pick != null) start = pick.Value;
            int blocks = Kit.Blocks(p);
            planner = new Planner(grid, Goal, start.X, start.Y, blocks) { FrontierSlack = planFailStreak == 0 ? -20f : 60f * planFailStreak };
            if (planFailStreak > 0) planner.Escape();
            Replans++;
        }
        planner.Run(PlanBudget);
        if (!planner.Done) return;
        PlanMs += planner.Ms;
        Log?.Invoke($"plan {planner.Note}: {planner.Path?.Count ?? 0} steps, {planner.Expanded} expanded, {planner.Ms:F1} ms, window {planner.Grid.X0},{planner.Grid.Y0} {planner.Grid.W}x{planner.Grid.H}");
        if (planner.Path == null || planner.Path.Count < 2 && !planner.ReachedGoal)
        {
            // Boxed in by this attempt's bans (edges that failed once, e.g. while enemies knocked the pilot
            // around): forget the bans around the start and plan again before counting a failure.
            if (planner.Expanded < 50 && UnbanAround(node, 6))
            {
                planner = null;
                return;
            }
            // No plan because sand has filled the body's own cells (seed 221: tunnelling into the dune heaped on the
            // pyramid's side, the slope fell in, no start node, three "no path" in a row and the step failed on every
            // attempt): mine the body out first (SuffocationReflex's way), then plan again.
            if (BodyFilled(p) && ++digOuts <= 40)
            {
                frozenTicks = Math.Max(frozenTicks, 60);
                planner = null;
                return;
            }
            // Shut in a room (a shut door is solid to the planner): the nearest shut door in the body's rows within 12
            // columns opened, as a player's right click does, and the plan again (f15 seed 55: x_grenades' shelter left the
            // pilot in the NPC house's last room with its outer door shut, x_hellevator "no path: exhausted" at 0 s on 4 of 6).
            if (planner.Expanded < 400 && OpenNearDoor(p) && ++doorOpens <= 6)
            {
                planner = null;
                return;
            }
            PlanFails++;
            if (++planFailStreak >= 3) Failure = "no path: " + planner.Note;
            planner = null;
            return;
        }
        planFailStreak = 0;
        path = planner.Path;
        PlanCost = planner.ReachedGoal ? planner.PathCost : -1f;
        PlanTicks = planner.ReachedGoal ? planner.PathTicks : -1f;
        pathToGoal = planner.ReachedGoal;
        planner = null;
        idx = 0;
        bestIdx = 0;
        lastProgressTick = tick;
    }

    /// <summary>
    /// Planning window: the pilot sits near the trailing edge and the window extends toward the goal's
    /// nearest point — 300 x 180 for lateral goals, 160 x 340 for depth goals — grown after failed plans.
    /// </summary>
    private static (int, int, int, int) Window(Point n, Point a, float grow)
    {
        bool vertical = Math.Abs(a.Y - n.Y) > Math.Abs(a.X - n.X);
        int w = (int)((vertical ? 160 : 300) * grow), h = (int)((vertical ? 340 : 180) * grow);
        static (int, int) Span(int from, int to, int size, int lead)
        {
            int lo = Math.Min(from, to), hi = Math.Max(from, to);
            if (hi - lo + 2 * lead <= size)
            {
                int pad = (size - (hi - lo)) / 2;
                return (lo - pad, lo - pad + size);
            }
            return to >= from ? (from - lead, from - lead + size) : (from + lead - size, from + lead);
        }
        (int x0, int x1) = Span(n.X, a.X, w, 40);
        (int y0, int y1) = Span(n.Y, a.Y, h, 45);
        return (x0, y0, x1 - x0, y1 - y0);
    }

    private void SyncIndex(Point node, bool grounded)
    {
        int found = -1;
        int lo = Math.Max(0, idx - 3), hi = Math.Min(path.Count - 1, idx + LookAhead);
        for (int i = lo; i <= hi; i++)
            if (path[i].X == node.X && path[i].Y == node.Y)
            {
                found = i;
                if (i >= idx) break;
            }
        if (found < 0 && grounded)
        {
            // Half blocks and slopes shift the feet by a row; accept a neighbour at or after the cursor.
            for (int i = Math.Max(idx, 0); i <= hi; i++)
                if (Math.Abs(path[i].X - node.X) <= 1 && Math.Abs(path[i].Y - node.Y) <= 1)
                {
                    found = i;
                    break;
                }
        }
        // Fresh plan whose start was shifted a tile (body overlapped a slope): we are at its start.
        if (found < 0 && bestIdx == 0 && idx <= 0 && Math.Abs(path[0].X - node.X) <= 1 && Math.Abs(path[0].Y - node.Y) <= 1) found = 0;
        idx = found;
        if (found > bestIdx)
        {
            bestIdx = found;
            lastProgressTick = tick;
        }
    }

    private float SpeedCap()
    {
        for (int k = 1; k <= 6 && idx + k < path.Count; k++)
        {
            Planner.Move m = path[idx + k].Move;
            bool reverse = idx + k >= 2 && Math.Sign(path[idx + k].X - path[idx + k - 1].X) * Math.Sign(path[idx + 1].X - path[idx].X) < 0;
            if (m is Planner.Move.Walk or Planner.Move.StepUp && !reverse) continue;
            if (m == Planner.Move.Jump && !reverse) return k <= 1 ? 4f : 6.5f;
            return k <= 1 ? 1.2f : k <= 3 ? 2.2f : 3.5f;
        }
        return 6.5f;
    }

    // ---------------------------------------------------------------- low-level motion

    private static void ApplyInput(Player p, Input c)
    {
        p.controlLeft = c.Left;
        p.controlRight = c.Right;
        p.controlJump = c.Jump;
        p.controlDown = c.Down;
    }

    private static void Brake(Player p)
    {
        if (p.velocity.X > 0.3f) p.controlLeft = true;
        else if (p.velocity.X < -0.3f) p.controlRight = true;
    }

    private static bool Centered(Player p, int nodeX) => Math.Abs(p.Center.X - (nodeX + 1) * 16f) <= 3f;

    private static void Align(Player p, int nodeX)
    {
        float dx = (nodeX + 1) * 16f - p.Center.X;
        float vx = p.velocity.X;
        // Approach at a speed that friction (0.2/tick) can kill within the remaining distance.
        float want = Math.Sign(dx) * Math.Min(2.5f, MathF.Sqrt(Math.Abs(dx) * 0.3f));
        if (Math.Abs(dx) <= 3f) want = 0f;
        if (vx < want - 0.25f) p.controlRight = true;
        else if (vx > want + 0.25f) p.controlLeft = true;
    }

    private void Walk(Player p, Point node, int targetX, int dir, float cap)
    {
        if (dir == 0)
        {
            Align(p, targetX);
            return;
        }
        float vx = p.velocity.X * dir;
        if (vx > cap) return; // let friction bleed speed
        if (dir > 0) p.controlRight = true;
        else p.controlLeft = true;
    }

    /// <summary>
    /// Walk by the body's continuous position, not the rounded node: head for the next node's centre
    /// (keeping the edge direction once there), so a body matched to a neighbouring column still converges.
    /// </summary>
    private void Steer(Player p, Point node, Planner.Step next, int dir, float cap)
    {
        float dx = (next.X + 1) * 16f - p.Center.X;
        int d = Math.Abs(dx) < 4f ? dir : Math.Sign(dx);
        Walk(p, node, next.X, d, d == dir ? cap : 1.5f);
    }

    private static void HoldToward(Player p, int targetX, Point node)
    {
        int d = Math.Sign(targetX - node.X);
        if (d > 0) p.controlRight = true;
        else if (d < 0) p.controlLeft = true;
    }

    // ---------------------------------------------------------------- MPC

    private struct Rollout
    {
        public Policy P;
        public float Score;
        public int Len, Matched, FallDamage;
        public Point Land;
    }

    private bool SearchAndCommit(Player p, Point node, bool airborne)
    {
        Searches++;
        var sw = Stopwatch.StartNew();
        immuneLeft = p.immune ? p.immuneTime : 0;
        MoveStats m = MoveStats.From(p);
        SimState s0 = SimState.From(p);
        s0.Airborne = airborne;
        int target = Math.Min(idx + 1, path.Count - 1);
        int dir = Math.Sign(path[target].X - node.X);
        if (dir == 0) dir = Math.Sign(path[Math.Min(idx + 2, path.Count - 1)].X - node.X);
        if (dir == 0) dir = p.direction;
        bool holding = airborne && p.jump > 0 && !p.releaseJump;
        // A ground jump refreshes the Cloud in a Bottle (Player.RefreshDoubleJumps) later this tick.
        bool cloud = airborne ? s0.CloudAvail : m.Cloud;

        var best = new Rollout { Score = float.MinValue };
        void Try(Policy pol)
        {
            Rollout r = Evaluate(pol, s0, m, airborne, predTmp, out int len);
            if (r.Score > best.Score)
            {
                best = r;
                (predBest, predTmp) = (predTmp, predBest);
                best.Len = len;
            }
        }

        // The planner's own primitive for this edge first (it was validated on the same map from rest).
        if (!airborne && path[target].Move == Planner.Move.Jump) Try(JumpTemplates.All[path[target].Tpl].P);
        var holds = airborne ? (holding ? new byte[] { 0, 15 } : new byte[] { 0 }) : new byte[] { 3, 8, 15 };
        sbyte[] clouds = cloud ? [Policy.Never, 0, Policy.FallSafety] : [Policy.Never];
        foreach (byte jh in holds)
        foreach (sbyte cd in clouds)
        {
            Try(new Policy { Dir = 0, DirTo = 0, JumpHold = jh, CloudDelay = cd });
            Try(new Policy { Dir = (sbyte)dir, DirTo = short.MaxValue, JumpHold = jh, CloudDelay = cd });
            foreach (short to in airborne ? new short[] { 3, 6, 10, 16, 24 } : new short[] { 6, 12, 20, 30 })
                Try(new Policy { Dir = (sbyte)dir, DirTo = to, Brake = true, JumpHold = jh, CloudDelay = cd });
            if (!airborne) Try(new Policy { Dir = (sbyte)dir, DirFrom = 8, DirTo = short.MaxValue, JumpHold = jh, CloudDelay = cd });
            else
            {
                Try(new Policy { Dir = (sbyte)-dir, DirTo = short.MaxValue, JumpHold = jh, CloudDelay = cd });
                Try(new Policy { Dir = (sbyte)-dir, DirTo = 6, Brake = true, JumpHold = jh, CloudDelay = cd });
            }
        }
        // Local refinement around the best rollout.
        for (int round = 0; round < 2 && best.Score > float.MinValue; round++)
        {
            Policy b = best.P;
            if (!airborne)
                foreach (int dh in new[] { -2, -1, 1, 2 })
                {
                    int h = b.JumpHold + dh;
                    if (h >= 1 && h <= 15) Try(b with { JumpHold = (byte)h });
                }
            if (b.DirTo is > 0 and < short.MaxValue)
                foreach (int dt in new[] { -3, -1, 1, 3, 6 })
                {
                    int to = b.DirTo + dt;
                    if (to > b.DirFrom) Try(b with { DirTo = (short)to });
                }
            Try(b with { Brake = !b.Brake });
            if (cloud)
                foreach (sbyte cd in new sbyte[] { Policy.Never, 0, 4, 8, Policy.FallSafety })
                    if (cd != b.CloudDelay) Try(b with { CloudDelay = cd });
        }
        SearchMs += sw.Elapsed.TotalMilliseconds;

        bool progress = best.Matched > idx;
        // From the ground a jump whose fall would all but kill (a long drop the planner meant to break with the
        // cloud) is not taken: the edge fails, gets banned and the planner routes around it. Smaller falls are
        // accepted (refusing them leaves the pilot dithering on ledges, next to lava near the underworld). In the
        // air the body has to land somewhere, so the least bad landing stands.
        bool hurts = !airborne && best.FallDamage > 0 && best.FallDamage >= p.statLife - 30;
        if (best.Score == float.MinValue || !progress && !airborne || hurts)
        {
            Log?.Invoke($"search {(airborne ? "air" : "ground")} at {node} pos {p.position} v {p.velocity} idx {idx}: {(hurts ? $"best falls for {best.FallDamage} HP" : "no progress")} (best {best.P} -> {best.Land} m{best.Matched}); next {string.Join(" ", path.Skip(idx).Take(4))}");
            return false;
        }
        if (!airborne && idx + 1 < path.Count)
        {
            var edge = (NavGrid.Key(path[idx].X, path[idx].Y), NavGrid.Key(path[idx + 1].X, path[idx + 1].Y));
            int n = attempts.GetValueOrDefault(edge) + 1;
            attempts[edge] = n;
            if (n > 3)
            {
                Log?.Invoke($"jump {path[idx]}->{path[idx + 1]} tried {n - 1} times; banning edge\n{Dump(node.X, node.Y)}");
                Planner.BannedEdges.Add(edge);
                Replan("jump keeps failing");
                return false;
            }
        }
        Log?.Invoke($"search {(airborne ? "air" : "ground")} at {node} idx {idx}->{best.Matched} {best.P} land {best.Land} in {best.Len}t score {best.Score:F1}");
        (pred, predBest) = (predBest, pred);
        predLen = best.Len;
        run = new PolicyRun(best.P);
        committedLanding = best.Land;
        committed = true;
        runT = 0;
        ApplyInput(p, run.Next(0, SimState.From(p)));
        runT = 1;
        return true;
    }

    private int immuneLeft;

    private Rollout Evaluate(Policy pol, SimState s, MoveStats m, bool airborne, Vector2[] traj, out int len)
    {
        var run = new PolicyRun(pol);
        int t = 0, hurtTicks = 0, contact = 0;
        bool threats = Threats != null && Threats.All.Count > 0;
        const int maxT = 240;
        bool startedAir = airborne;
        for (; t < maxT && t < traj.Length - 1; t++)
        {
            traj[t] = s.Pos;
            Kinematics.Step(ref s, m, run.Next(t, s));
            if (s.Lava && !NavGrid.LavaImmune) break;
            if (Collision.HurtTiles(s.Pos, m.Width, m.Height, null).type >= 0) hurtTicks++;
            // First predicted touch of a hostile after the immunity window (one hit per 40-tick window).
            if (threats && contact == 0 && t + 1 > immuneLeft && Threats.Hits(HitBox.Of(s.Pos, m.Width, m.Height), t + 1, out int dmg))
                contact = dmg;
            if (s.Airborne && (t > 0 || startedAir) && (s.Vel.Y == 0f || s.Vel.Y > 0f && s.Vel.Y <= 1f && s.Jump == 0
                && Collision.SolidCollision(new Vector2(s.Pos.X, s.Pos.Y + m.Height), m.Width, 3, true))) { t++; break; }
            if (!s.Airborne && t > 40) { t++; break; }
        }
        traj[t] = s.Pos;
        len = t;
        Point land = s.Node(m.Width, m.Height);
        var r = new Rollout { P = pol, Land = land, Matched = -1, Score = float.MinValue };
        if (s.Lava && !NavGrid.LavaImmune) return r;
        int matched = -1;
        bool near = false;
        int hi = Math.Min(path.Count - 1, idx + LookAhead);
        for (int i = idx; i <= hi; i++)
            if (path[i].X == land.X && path[i].Y == land.Y) matched = i;
        if (matched < 0)
            for (int i = idx; i <= hi; i++)
                if (Math.Abs(path[i].X - land.X) <= 1 && Math.Abs(path[i].Y - land.Y) <= 1)
                {
                    matched = i;
                    near = true;
                }
        // No-hit is the objective: 10 HP of fall damage outweighs 25 nodes of progress.
        // A rollout still falling at the horizon is charged the fall damage it has already accrued, and more.
        int pending = s.Vel.Y != 0f && !s.WasWet ? Math.Max(0, (int)(s.Pos.Y / 16f) - s.FallStart - 25) * 10 : 0;
        r.FallDamage = s.Damage + pending;
        float pen = (near ? 6f : 0f) + t * 0.05f + (s.Damage + pending + contact) * 25f + hurtTicks * 150f + (s.WasWet ? 3f : 0f) + (s.Vel.Y == 0f ? 0f : 40f);
        if (matched >= 0)
        {
            r.Matched = matched;
            r.Score = matched * 10f - pen;
        }
        else if (airborne)
        {
            // Nothing lands on the path: land somewhere safe and close to the goal, then replan.
            r.Score = -10000f - Goal.H(land.X, land.Y) - pen * 10f;
        }
        return r;
    }

    // ---------------------------------------------------------------- terrain work

    private static List<Point> DigCells(Planner.Step cur, Planner.Step next)
    {
        int x = cur.X, y = cur.Y;
        int d = Math.Sign(next.X - cur.X);
        var cells = new List<Point>();
        switch (next.Move)
        {
            case Planner.Move.DigWalk:
            {
                int col = d > 0 ? x + 2 : x - 1;
                for (int j = y - 2; j <= y; j++) cells.Add(new Point(col, j));
                break;
            }
            case Planner.Move.DigStepUp:
            {
                int col = d > 0 ? x + 2 : x - 1;
                cells.Add(new Point(x, y - 3));
                cells.Add(new Point(x + 1, y - 3));
                for (int j = y - 3; j <= y - 1; j++) cells.Add(new Point(col, j));
                break;
            }
            case Planner.Move.DigDown:
                cells.Add(new Point(x, y + 1));
                cells.Add(new Point(x + 1, y + 1));
                break;
            case Planner.Move.DigUp:
                cells.Add(new Point(x, y - 3));
                cells.Add(new Point(x + 1, y - 3));
                break;
        }
        return cells;
    }

    /// <summary>
    /// Digging straight down at night: a block two cells over the head once the pilot is in a walled shaft, unless
    /// something already closes it within 12 rows. Zombies walking over the opening fell in onto the pilot with no
    /// time for a shot (f4/dbg seed 34: five deaths in shafts by the house, every target first seen at contact 9).
    /// </summary>
    private bool CapShaft(Player p, Point cur)
    {
        if (Main.dayTime || Kit.Blocks(p) <= 0) return false;
        int x = cur.X, y = cur.Y - 4;
        for (int j = y; j >= y - 12; j--)
            if (SolidTile(x, j) || SolidTile(x + 1, j)) return false;
        if (!SolidTile(x - 1, y) || !SolidTile(x + 2, y)) return false;
        // One block leaves a one-cell gap: no Zombie (18 px wide) falls through that.
        Point cell = new(x, y);
        Tile t = Main.tile[x, y];
        if (t.HasTile || t.LiquidAmount > 0 || NavGrid.NoPlace.Contains(NavGrid.Key(x, y))) return false;
        if (p.itemAnimation == 0) p.selectedItem = Kit.BlockSlot;
        Aim(cell);
        p.controlUseItem = p.selectedItem == Kit.BlockSlot;
        Mode = "cap";
        return true;
    }

    private bool UnbanAround(Point node, int r)
    {
        int n = Planner.BannedEdges.RemoveWhere(e =>
        {
            int fx = (int)(e.Item1 >> 32), fy = (int)(uint)e.Item1;
            return Math.Abs(fx - node.X) <= r && Math.Abs(fy - node.Y) <= r;
        });
        if (n > 0) Log?.Invoke($"plan boxed in at {node}: lifted {n} edge bans nearby");
        return n > 0;
    }

    private void BanNextEdge(Point node)
    {
        if (path != null && idx >= 0 && idx + 1 < path.Count)
            Planner.BannedEdges.Add((NavGrid.Key(path[idx].X, path[idx].Y), NavGrid.Key(path[idx + 1].X, path[idx + 1].Y)));
    }

    private void StartMine(List<Point> cells)
    {
        work.Clear();
        work.AddRange(cells);
        act = Act.Mine;
        workTicks = 0;
        workLimit = 0;
    }

    /// <summary>
    /// Digging down, a block over the head when a walker comes from above: in the shaft it hits the pilot's head where
    /// the sword cannot reach (jg2_s47: 13 g_gate deaths, each a Face Monster dropping into the shaft on top of the pilot
    /// mining down). Runners plug the shaft the same way. Placed over at most 60 ticks, then mining goes on.
    /// </summary>
    private bool Plug(Player p, Point c)
    {
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f), row = (int)(p.position.Y / 16f) - 2;
        if (c.Y * 16 < p.position.Y + p.height || Threats == null || Kit.Blocks(p) == 0 || row < 1)
        {
            plugTicks = 0;
            return false;
        }
        if (!SolidTile(x0 - 1, row) || !SolidTile(x1 + 1, row)) return false;
        bool above = false;
        foreach (Threat t in Threats.All)
            if (t.Npc >= 0 && !t.Flyer && t.Track[0].Y < row * 16 && Math.Abs(t.Track[0].X - p.Center.X) < 8 * 16 && p.Center.Y - t.Track[0].Y < 24 * 16)
                above = true;
        if (!above) plugTicks = 0;
        if (!above || plugTicks > 60) return false;
        for (int x = x0; x <= x1; x++)
        {
            if (SolidTile(x, row)) continue;
            plugTicks++;
            Brake(p);
            if (p.itemAnimation == 0) p.selectedItem = Kit.BlockSlot;
            Aim(new Point(x, row));
            p.controlUseItem = p.selectedItem == Kit.BlockSlot;
            return true;
        }
        return false;
    }

    private void StartPillar(Player p, Planner.Step cur)
    {
        act = Act.Pillar;
        pillarPhase = 0;
        pillarTries = 0;
        workTicks = 0;
        // The column with a solid block under it and nothing in the cell itself (furniture blocks placement).
        bool Free(int x) => !Main.tile[x, cur.Y].HasTile || Main.tileCut[Main.tile[x, cur.Y].TileType];
        int col = SolidTile(cur.X, cur.Y + 1) && Free(cur.X) ? cur.X : cur.X + 1;
        if (!SolidTile(col, cur.Y + 1) && SolidTile(cur.X, cur.Y + 1)) col = cur.X;
        workCell = new Point(col, cur.Y);
    }

    private void DoAct(Player p, Point node, bool grounded)
    {
        workTicks++;
        switch (act)
        {
            case Act.Mine:
            {
                Mode = "mine";
                while (work.Count > 0 && !SolidTile(work[0].X, work[0].Y))
                {
                    if (workLimit > 0 && mineType >= 0)
                    {
                        var m = MineStats.GetValueOrDefault(mineType);
                        MineStats[mineType] = (m.n + 1, m.ticks + workTicks, m.expect + mineExpect);
                        mineType = -1;
                    }
                    work.RemoveAt(0);
                    workTicks = 0;
                    workLimit = 0;
                }
                if (work.Count == 0)
                {
                    act = Act.None;
                    return;
                }
                Point c = work[0];
                if (Plug(p, c))
                {
                    Mode = "plug";
                    return;
                }
                if (workLimit == 0)
                {
                    int ticks = new Miner(p, p.inventory[Kit.PickSlot]).Ticks(c.X, c.Y);
                    workLimit = ticks < 0 ? 1 : ticks * 2 + 90;
                    (mineType, mineExpect) = (Main.tile[c.X, c.Y].TileType, ticks);
                }
                if (!InReach(p, c, PickBoost(p)) || workTicks > workLimit)
                {
                    Log?.Invoke($"mine {c} failed ({(InReach(p, c, PickBoost(p)) ? "timeout" : "out of reach")})");
                    if (InReach(p, c, PickBoost(p))) NavGrid.Blacklist.Add(NavGrid.Key(c.X, c.Y));
                    // The plan can come back to the same cell (cr3_wof: 120 replans digging one tile under an
                    // underground cabin for 20 minutes): ban the step too, and give up after five.
                    BanNextEdge(node);
                    if (c == lastMineFail && ++mineFails >= 5)
                    {
                        Failure = $"cannot dig {c}";
                        return;
                    }
                    if (c != lastMineFail) mineFails = 1;
                    lastMineFail = c;
                    Replan("mining failed");
                    return;
                }
                Brake(p);
                if (p.itemAnimation == 0) p.selectedItem = Kit.PickSlot;
                Aim(c);
                p.controlUseItem = p.selectedItem == Kit.PickSlot;
                return;
            }
            case Act.Bridge:
            {
                Mode = "bridge";
                if (SupportTile(workCell.X, workCell.Y))
                {
                    if (issued) Placed++;
                    act = Act.None;
                    return;
                }
                if (workTicks > 60 || Kit.Blocks(p) == 0)
                {
                    Log?.Invoke($"bridge at {workCell} failed\n{Dump(node.X, node.Y)}");
                    BanNextEdge(node);
                    Replan("bridge failed");
                    return;
                }
                Brake(p);
                if (p.itemAnimation == 0) p.selectedItem = Kit.BlockSlot;
                Aim(workCell);
                p.controlUseItem = p.selectedItem == Kit.BlockSlot;
                issued |= p.controlUseItem;
                return;
            }
            case Act.Pillar:
            {
                Mode = "pillar";
                if (workTicks > 200 || pillarTries > 3 || Kit.Blocks(p) == 0)
                {
                    Log?.Invoke($"pillar at {workCell} failed\n{Dump(node.X, node.Y)}");
                    BanNextEdge(node);
                    Replan("pillar failed");
                    return;
                }
                if (pillarPhase == 0)
                {
                    if (p.itemAnimation == 0) p.selectedItem = Kit.BlockSlot;
                    if (!grounded || Math.Abs(p.velocity.X) > 0.4f)
                    {
                        Brake(p);
                        return;
                    }
                    p.controlJump = true;
                    pillarPhase = 1;
                    phaseTicks = 0;
                    pillarTries++;
                    return;
                }
                if (pillarPhase == 1)
                {
                    phaseTicks++;
                    p.controlJump = p.velocity.Y < 0f && p.jump > 8;
                    if (SupportTile(workCell.X, workCell.Y))
                    {
                        Placed++;
                        pillarPhase = 2;
                        return;
                    }
                    if (p.position.Y + p.height <= workCell.Y * 16 - 1)
                    {
                        Aim(workCell);
                        p.controlUseItem = p.selectedItem == Kit.BlockSlot;
                    }
                    if (grounded && phaseTicks > 3) pillarPhase = 0;
                    return;
                }
                if (grounded)
                {
                    act = Act.None;
                    return;
                }
                return;
            }
        }
    }

    /// <summary>ASCII map around a node for logs: # solid, = platform, ~ water, L lava, @ body.</summary>
    public static string Dump(int x, int y, int rx = 14, int ry = 8)
    {
        var sb = new System.Text.StringBuilder();
        for (int j = y - ry; j <= y + 3; j++)
        {
            sb.Append($"{j,5} ");
            for (int i = x - rx; i <= x + rx; i++)
            {
                Tile t = Main.tile[i, j];
                char c = '.';
                if (t.LiquidAmount > 0) c = t.LiquidType == LiquidID.Lava ? 'L' : '~';
                if (t.HasTile && !t.IsActuated && Main.tileSolid[t.TileType]) c = Main.tileSolidTop[t.TileType] ? '=' : t.IsHalfBlock ? 'h' : t.Slope != Terraria.ID.SlopeType.Solid ? '/' : '#';
                else if (t.HasTile) c = ',';
                if (i >= x && i <= x + 1 && j >= y - 2 && j <= y) c = '@';
                sb.Append(c);
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>The kit pickaxe's own reach adjustment (copper and tin pickaxes: -1).</summary>
    public static int PickBoost(Player p) => p.inventory[Kit.PickSlot].tileBoost;

    /// <summary>Player.IsTargetTileInItemRange for the held pickaxe/block (tileBoost 0 unless given).</summary>
    public static bool InReach(Player p, Point t, int boost = 0) =>
        p.position.X / 16f - Player.tileRangeX - boost <= t.X && (p.position.X + p.width) / 16f + Player.tileRangeX + boost - 1f >= t.X
        && p.position.Y / 16f - Player.tileRangeY - boost <= t.Y && (p.position.Y + p.height) / 16f + Player.tileRangeY + boost - 2f >= t.Y;
}
