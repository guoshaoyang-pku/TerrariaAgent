using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Explore;

/// <summary>
/// Guard layer over every route step (job flag "guard"; the runner owns one per segment next to its <see cref="Combat"/>).
/// The combat layer already interrupts any step for an imminent hit or an engaged attacker (it skips the step's tick, so
/// the step's timers and plan hold, and digging or building resumes where it was) and hands the controls back when it is
/// over. The guard adds:
/// <list type="bullet">
/// <item>Grenades at worms; rooted biters (Man Eaters) fought from outside their reach, up to 40 tiles
/// (<see cref="Combat.Guarded"/>), with the reach modelled as the game moves the head (<see cref="Reach"/>, ~30 tiles for a
/// Man Eater) for the navigator's pricing too (<see cref="NavGrid.RootReach"/>).</item>
/// <item>Terrain (<see cref="Veto"/>): every tick, the step's or the fight's move is rolled 40 ticks ahead; one that ends
/// in lava, in a fall the pilot's life cannot take, off a ledge onto spikes, or (under 60 life) on spikes is dropped when
/// letting go is safer.</item>
/// <item>Kiting (<see cref="Kite"/>, not in the underworld): a walker closing from one side is backed away from at a run
/// while the bow fires.</item>
/// <item>Idle stance (<see cref="Idle"/> from a waiting step, <see cref="Release"/> when the wait ends): in the underworld
/// and the dungeon a pillbox near where it stopped: two cells of floor walled both sides and roofed, a one-row window at
/// chest height in each wall, blocks from the bag or dug from under the floor. What comes through walls (a worm; in the
/// dungeon a Dark Caster's spheres or a Cursed Skull) opens the wall toward it and the roof (in the dungeon the pilot
/// steps four columns out), and the box shuts again after. Elsewhere: out of every rooted biter's reach.</item>
/// </list>
/// GuardBench (scripts/guard_bench.py on pro5k, 145 s of waves every 20 s, the wait ended and walked off at 110 s;
/// scripts/guard_pool.py; 48 trials a scenario an arm), box off: deaths hell 26% -> 12% (Bone Serpent 50% -> 0, Hellbats
/// 33% -> 17%, mix 21% -> 33%, noise-level), jungle 40% -> 6% (Man Eaters waiting 48% -> 0, walking past 73% -> 17%),
/// dungeon 6% -> 6%. With the box (guard_box) hell waits are near-safe while they last (Hellbats 0, serpent 15%) but the
/// exit into what gathered loses (hell mix 73%). Tried and dropped: a nook with an open front, venting the box at full life
/// (hell 58%), a refuge beside the pilot (57%), a roofless barricade (Angry Bones jump taller walls), opening the box for
/// Fire Imps, casters first in the target order, a spike veto at any life (froze k_bones).
/// </summary>
internal sealed class Guard
{
    public readonly Combat Combat;
    public Action<string> Log;

    /// <summary>
    /// The box at waits (job flag "guard_box"). Off by default: a shut box gathers what it cannot shoot, and the pilot meets
    /// all of it when the wait ends (GuardBench with an exit, 48 trials: hell mix 73% deaths vs 21% standing; campaign
    /// w_guide replays worse); waits then stand, out of every rooted biter's reach, as elsewhere.
    /// </summary>
    public bool Boxes;

    public Guard(Combat combat)
    {
        Combat = combat;
        combat.Guarded = true;
        NavGrid.RootReach = Reach;
    }

    private enum Phase { Find, Go, Build, Hold, Open }
    private Phase phase;
    private Point anchor = new(-1, -1), spot = new(-1, -1);
    private int phaseTicks, picks, checkTicks;
    private readonly HashSet<Point> bad = [];
    private readonly List<Point> placed = [];

    /// <summary>Reach of an anchored biter (AI_013 Man Eater: its vine stretches ~ 9 tiles from the anchor) plus a margin.</summary>
    private const float TurretReach = 15f * 16f;

    /// <summary>
    /// The guard's own move outranks the fight this tick (the runner then skips Combat.Fight and calls <see cref="Idle"/>
    /// through the step): building the box, which the fight's weapon swaps and dodges would never let finish.
    /// </summary>
    public bool Urgent => phase == Phase.Build && Combat.Threats.Contact > 40;

    /// <summary>
    /// A waiting step's tick, in place of standing still where it stopped (the step's navigator walks to the spot). The
    /// pilot waits in a pillbox: two cells of floor walled on both sides and roofed (2x3 inside), with a one-row window
    /// at chest height in each wall. Nothing wider or taller than a tile gets in (Hellbats, Lava Slimes, walkers; a
    /// Man Eater's spot is never picked), while the bow still shoots out of the windows; what flies through blocks
    /// (Demon sickles, Bone Serpents) is all that reaches it.
    /// </summary>
    public void Idle(Player p, TaskExec step)
    {
        // Only in the underworld: its killers (Hellbats, Lava Slimes, Demons' bodies) keep to tiles, while the dungeon's
        // Cursed Skulls and Water Spheres pass walls (gb5: casters 9/12 deaths in the box, 0/12 standing), and a jungle
        // Man Eater's reach leaves no box spot (gb4/gb5: 8-12/12 against 5/12 standing). Elsewhere it stands as before.
        if ((!Boxes || !p.ZoneUnderworldHeight && !InDungeon(p)) && phase is Phase.Find)
        {
            Combat.Hold = false;
            OutOfReach(p, step);
            return;
        }
        if (phase is Phase.Find) dungeon = !p.ZoneUnderworldHeight;
        phaseTicks++;
        Navigator nav = step.Nav;
        Point me = Navigator.NodeOf(p);
        if (anchor.X < 0) anchor = me;
        // A Man Eater within reach of the spot: another one.
        if (phase != Phase.Find && ++checkTicks % 30 == 0 && !Good(spot.X, spot.Y, true))
        {
            Log?.Invoke($"guard: a turret reaches {spot}; moving");
            bad.Add(spot);
            Set(Phase.Find);
        }
        switch (phase)
        {
            case Phase.Find:
                if (!Pick())
                {
                    Combat.Hold = false;
                    Brake(p);
                    return;
                }
                Set(Phase.Go);
                return;
            case Phase.Go:
                Combat.Hold = false;
                if (me == spot && Navigator.Grounded(p)) { Set(Phase.Build); return; }
                if (nav.Goal is not BoxGoal b || b.X0 != spot.X || b.Y0 != spot.Y) nav.SetGoal(new BoxGoal(spot.X, spot.Y, spot.X, spot.Y));
                nav.Control(p);
                if (nav.Failure != null || phaseTicks > 900)
                {
                    Log?.Invoke($"guard: cannot reach the spot {spot} ({nav.Failure ?? "15 s"})");
                    bad.Add(spot);
                    Set(Phase.Find);
                }
                return;
            case Phase.Build:
            {
                if (me != spot && phaseTicks > 30) { Set(Phase.Go); return; }
                if (open)
                {
                    Log?.Invoke($"guard: standing at {spot} (no box spot out of reach)");
                    Set(Phase.Hold);
                    return;
                }
                Point? next = NextCell(out bool mine);
                // Short of blocks: any in the bag into the block slot, else dig them from under the floor (the bag's are
                // often spent on the row by now).
                if (next != null && !mine && Kit.Blocks(p) <= 0 && p.itemAnimation == 0)
                    for (int i = 10; i < 50; i++)
                        if (Kit.IsBuildBlock(p.inventory[i]))
                        {
                            Utils.Swap(ref p.inventory[i], ref p.inventory[Kit.BlockSlot]);
                            break;
                        }
                if (next != null && !mine && Kit.Blocks(p) <= 0 && Source(p) is Point src && phaseTicks <= 900)
                {
                    Swing(p, src);
                    return;
                }
                if (next == null || phaseTicks > 900 || !mine && Kit.Blocks(p) <= 0)
                {
                    Log?.Invoke($"guard: in the box at {spot}{(next == null ? "" : " (unfinished)")}");
                    Set(Phase.Hold);
                    return;
                }
                // The body (20 px) centered between the walls first: a node's center wanders 8 px, and a wall block
                // will not go into a cell the body overlaps (gq2: the right wall's foot refused for 15 s).
                float off = p.Center.X - (spot.X + 1) * 16f;
                if (!mine && Math.Abs(off) > 3f)
                {
                    p.controlLeft = p.controlLeft || off > 3f && p.velocity.X > -0.5f;
                    p.controlRight = p.controlRight || off < -3f && p.velocity.X < 0.5f;
                    if (p.controlLeft && p.controlRight) p.controlLeft = p.controlRight = false;
                    return;
                }
                Brake(p);
                if (mine) Swing(p, next.Value);
                else Place(p, next.Value);
                return;
            }
            case Phase.Open:
            {
                // A caster's spells come through the walls: one wall down (toward it) and the fight dodges in the open.
                Combat.Hold = false;
                // The roof too: a worm is dodged by jumping (gr1: 135 serpent hits in 24 trials under the roof).
                int wx = side < 0 ? L : R;
                Point[] cut = [new(wx, spot.Y), new(wx, spot.Y - 1), new(wx, spot.Y - 2), new(spot.X, spot.Y - 3), new(spot.X + 1, spot.Y - 3)];
                foreach (Point cell in cut)
                    if (Navigator.SolidTile(cell.X, cell.Y) && phaseTicks < 400 && Navigator.InReach(p, cell, Navigator.PickBoost(p)))
                    {
                        Brake(p);
                        Swing(p, cell);
                        return;
                    }
                // In the dungeon out of the half-box too, four columns through the open side: Angry Bones walked into it
                // while Water Spheres and Skulls hit the pilot standing there (gr9/gr10 casters: 52/72 deaths, 328 Bones hits;
                // standing in the open 0/96). It comes back 10 s after the last of them.
                if (dungeon)
                {
                    int ox = spot.X + side * 4;
                    if (Math.Abs(me.X - ox) > 1 && phaseTicks < 600)
                    {
                        if (nav.Goal is not BoxGoal ob || ob.X0 != ox - 1) nav.SetGoal(new BoxGoal(ox - 1, spot.Y - 2, ox + 1, spot.Y + 2));
                        nav.Control(p);
                        if (Caster(p) != null) casterGone = 0;
                        return;
                    }
                }
                if (Caster(p) != null) { casterGone = 0; Brake(p); return; }
                if (++casterGone < (dungeon ? 600 : 300)) { Brake(p); return; }
                Log?.Invoke("guard: casters gone; closing the box");
                Set(Phase.Go);
                return;
            }
            case Phase.Hold:
                Combat.Hold = !open && me == spot && NextCell(out _) == null;
                if (!open && Caster(p) is NPC c)
                {
                    side = c.Center.X < p.Center.X ? -1 : 1;
                    Log?.Invoke($"guard: {Lang.GetNPCNameValue(c.type)} comes through the walls; opening the {(side < 0 ? "left" : "right")} one");
                    casterGone = 0;
                    Set(Phase.Open);
                    return;
                }
                if (Math.Abs(me.X - spot.X) > 1 || Math.Abs(me.Y - spot.Y) > 1) { Set(Phase.Go); return; }
                Brake(p);
                if (!open && NextCell(out _) != null && phaseTicks % 120 == 0) Set(Phase.Build);
                return;
        }
    }

    private int side, casterGone;

    /// <summary>
    /// The nearest worm within 40 tiles (a Bone Serpent): it bores through the walls, and only grenades out of an open side
    /// and dodges kill or escape it (gb6: 12/12 deaths in a shut box, 0/12 with a side open). Spells are not a reason to
    /// open: a Fire Imp's Burning Sphere that comes through is popped by the sword, while an open side lets the Hellbats in
    /// (gb6 hell_mix: 73 bat hits after opening for imps, 4 sphere hits).
    /// </summary>
    private NPC Caster(Player p)
    {
        NPC best = null;
        float bd = 40f * 16f;
        foreach (NPC n in Main.npc)
        {
            // In the dungeon's barricade also what flies through walls: a Dark Caster's Water Spheres, Cursed Skulls.
            bool through = n.aiStyle == NPCAIStyleID.Worm || dungeon && (n.aiStyle == 9 || n.type is NPCID.DarkCaster or NPCID.CursedSkull);
            if (!n.active || n.friendly || !through || n.damage <= 0 && n.aiStyle != 9) continue;
            float d = Vector2.Distance(n.Center, p.Center);
            if (d < bd) { bd = d; best = n; }
        }
        return best;
    }

    /// <summary>
    /// In the dungeon (gr7/gr8: 310-344 Angry Bones hits a 48-trial wait, standing and dodging): the same box, opened (wall
    /// and roof) for what comes through walls there too, Dark Casters' spheres and Cursed Skulls. A roofless barricade
    /// five rows high lost: AI_003 walkers jump higher the taller the wall, and dropped in beside the pilot (gq7).
    /// </summary>
    private bool dungeon;

    /// <summary>The dungeon zone, or a dungeon wall behind the pilot (ZoneDungeon needs the brick count and depth).</summary>
    private static bool InDungeon(Player p)
    {
        Point c = p.Center.ToTileCoordinates();
        return p.ZoneDungeon || WorldGen.InWorld(c.X, c.Y) && Main.wallDungeon[Main.tile[c.X, c.Y].WallType];
    }

    private int L => spot.X - 1;
    private int R => spot.X + 2;

    /// <summary>
    /// The next cell to fill (each wall bottom up, then the roof from the left wall over) or, once all stand, a window to
    /// open (`mine`). Each wall's chest cell goes in only as the scaffold the roof cell over it hangs from (no background
    /// walls in the underworld to place against), and is mined again for the window.
    /// </summary>
    private Point? NextCell(out bool mine)
    {
        mine = false;
        int y = spot.Y;
        Point[] fill = [new(L, y), new(L, y - 1), new(L, y - 2), new(R, y), new(R, y - 1), new(R, y - 2),
            new(L, y - 3), new(spot.X, y - 3), new(spot.X + 1, y - 3), new(R, y - 3)];
        bool roofed = Navigator.SolidTile(L, y - 3) && Navigator.SolidTile(R, y - 3) && Navigator.SolidTile(spot.X, y - 3) && Navigator.SolidTile(spot.X + 1, y - 3);
        foreach (Point c in fill)
        {
            if (roofed && c.Y == y - 1) continue;
            if (!Navigator.SolidTile(c.X, c.Y)) return c;
        }
        mine = true;
        foreach (int x in new[] { L, R })
            if (Navigator.SolidTile(x, y - 1)) return new Point(x, y - 1);
        return null;
    }

    private void Place(Player p, Point cell)
    {
        if (Main.tile[cell.X, cell.Y].HasTile && !Navigator.SolidTile(cell.X, cell.Y))
        {
            Swing(p, cell); // a torch, pot or plant in the way
            return;
        }
        if (!placed.Contains(cell)) placed.Add(cell);
        if (p.itemAnimation == 0) p.selectedItem = Kit.BlockSlot;
        Navigator.Aim(cell);
        p.controlUseItem = p.selectedItem == Kit.BlockSlot;
    }

    private static void Swing(Player p, Point cell)
    {
        if (p.itemAnimation == 0) p.selectedItem = Kit.PickSlot;
        Navigator.Aim(cell);
        p.controlUseItem = p.selectedItem == Kit.PickSlot;
    }

    /// <summary>
    /// The wait is over: true while the blocks the guard placed still stand (mined from inside, walking back in reach if
    /// a fight moved the pilot off: a box left on the hell row would wall in the Wall of Flesh fight), then false.
    /// </summary>
    public bool Release(Player p, TaskExec step)
    {
        Combat.Hold = false;
        placed.RemoveAll(c => !Navigator.SolidTile(c.X, c.Y));
        if (placed.Count == 0 || ++releaseTicks > 1200)
        {
            if (placed.Count > 0) Log?.Invoke($"guard: left {placed.Count} blocks standing (20 s)");
            placed.Clear();
            Set(Phase.Find);
            anchor = spot = escape = new Point(-1, -1);
            bad.Clear();
            badEscape.Clear();
            releaseTicks = 0;
            return false;
        }
        Point c = placed[^1];
        if (!Navigator.InReach(p, c, Navigator.PickBoost(p)))
        {
            if (step.Nav.Goal is not BoxGoal b || b.X0 != spot.X || b.Y0 != spot.Y) step.Nav.SetGoal(new BoxGoal(spot.X, spot.Y, spot.X, spot.Y));
            step.Nav.Control(p);
            return true;
        }
        Brake(p);
        Swing(p, c);
        return true;
    }

    private int releaseTicks;

    // ---------------------------------------------------------------- rooted biters

    /// <summary>
    /// A rooted lunger's reach in world px around its root tile. NPC.AI aiStyle 13 steers the head's top-left toward the
    /// player's direction clamped to a radius (Man Eater 250, Snatcher 150, Angry Trapper 500, others 175; x1.3 for 150
    /// ticks of every 450) with bang-bang acceleration (0.035 a tick, 0.05 the Trapper) up to a speed cap (3, 4, 2), so it
    /// overshoots by up to cap^2/(2 acc) (Man Eater ~130 px): measured 457-491 px root to head (gq5), against the
    /// 22 tiles the navigator priced. Plus the head's and the pilot's half widths.
    /// </summary>
    public static float Reach(NPC n)
    {
        (float r, float acc, float cap) = n.type switch
        {
            NPCID.ManEater => (250f, 0.035f, 3f),
            NPCID.AngryTrapper => (500f, 0.05f, 4f),
            NPCID.Snatcher => (150f, 0.035f, 2f),
            _ => (175f, 0.035f, 2f),
        };
        return r * 1.3f + cap * cap / (2f * acc) + n.width * 0.5f + 12f;
    }

    public static Vector2 Root(NPC n) => new(n.ai[0] * 16f + 8f, n.ai[1] * 16f + 8f);

    /// <summary>`at` lies within the reach of `only`, or of any live rooted lunger.</summary>
    public static bool InRootReach(Vector2 at, NPC only = null)
    {
        if (only != null) return Vector2.Distance(Root(only), at) < Reach(only);
        foreach (NPC n in Main.npc)
            if (n.active && !n.friendly && n.aiStyle == NPCAIStyleID.ManEater && Vector2.Distance(Root(n), at) < Reach(n)) return true;
        return false;
    }

    private Point escape = new(-1, -1);
    private int escapeTicks;
    private readonly HashSet<Point> badEscape = [];

    /// <summary>
    /// Waiting outside the underworld: inside a rooted lunger's reach (gr1/gr4: a wait 9-10 tiles from two Man Eaters,
    /// 9-17/24 deaths standing in their reach and dodging), walk to the nearest standing node out of every reach (the
    /// navigator prices the reaches as walls, so the way out keeps clear of the others) and wait there; the fight shoots
    /// the plant from outside (Combat.Guarded engages turrets out of their reach). Out of every reach it stands as before.
    /// </summary>
    private void OutOfReach(Player p, TaskExec step)
    {
        if (!InRootReach(p.Center))
        {
            escape = new Point(-1, -1);
            Brake(p);
            return;
        }
        if (escape.X < 0 || ++escapeTicks > 1200 || step.Nav.Failure != null)
        {
            if (escape.X >= 0)
            {
                badEscape.Add(escape);
                Log?.Invoke($"guard: no way out of reach to {escape} ({step.Nav.Failure ?? "20 s"})");
            }
            escape = PickEscape(p);
            escapeTicks = 0;
            if (escape.X < 0) { Brake(p); return; }
            Log?.Invoke($"guard: in a rooted biter's reach at {Navigator.NodeOf(p)}; out to {escape}");
            step.Nav.SetGoal(new BoxGoal(escape.X - 1, escape.Y, escape.X + 1, escape.Y));
        }
        step.Nav.Control(p);
    }

    private Point PickEscape(Player p)
    {
        Point me = Navigator.NodeOf(p);
        float best = float.MaxValue;
        Point pick = new(-1, -1);
        for (int dx = -50; dx <= 50; dx++)
        for (int dy = -15; dy <= 15; dy++)
        {
            int x = me.X + dx, y = me.Y + dy;
            if (!WorldGen.InWorld(x, y, 25) || badEscape.Contains(new Point(x, y)) || !Stand(x, y) || LavaNear(x, y)) continue;
            if (InRootReach(new Vector2(x * 16 + 16, y * 16 - 5))) continue;
            float score = Math.Abs(dx) + Math.Abs(dy) * 2f;
            if (score < best)
            {
                best = score;
                pick = new Point(x, y);
            }
        }
        return pick;
    }

    /// <summary>The spot nearest the anchor (12 columns, 4 rows) that <see cref="Good"/> accepts, fewest blocks first.</summary>
    private bool Pick()
    {
        float best = float.MaxValue;
        Point pick = default;
        for (int dx = -12; dx <= 12; dx++)
        for (int dy = -4; dy <= 4; dy++)
        {
            int x = anchor.X + dx, y = anchor.Y + dy;
            if (bad.Contains(new Point(x, y)) || !Good(x, y, false)) continue;
            float score = Math.Abs(dx) + Math.Abs(dy) * 3f;
            if (score < best)
            {
                best = score;
                pick = new Point(x, y);
            }
        }
        open = false;
        if (best == float.MaxValue)
        {
            // No box spot: any standing node out of every turret's reach (a Man Eater's mud bank), up to 16 columns off (further, the way passes the turrets: gb4).
            for (int dx = -16; dx <= 16; dx++)
            for (int dy = -6; dy <= 6; dy++)
            {
                int x = anchor.X + dx, y = anchor.Y + dy;
                if (bad.Contains(new Point(x, y)) || !Stand(x, y) || LavaNear(x, y) || !Good(x, y, true)) continue;
                float score = Math.Abs(dx) + Math.Abs(dy) * 3f;
                if (score < best)
                {
                    best = score;
                    pick = new Point(x, y);
                }
            }
            if (best == float.MaxValue)
            {
                if (picks++ % 20 == 0) Log?.Invoke($"guard: no spot near {anchor}; standing");
                return false;
            }
            open = true;
        }
        spot = pick;
        Log?.Invoke($"guard: {(open ? "open spot" : "box")} at {spot} (from {anchor})");
        return true;
    }

    /// <summary>The spot has no box (no room for one out of a turret's reach): the pilot stands and dodges there.</summary>
    private bool open;

    /// <summary>A block to dig for the box: ash, dirt, stone, mud or silt in the two rows under the floor, under the box.</summary>
    private Point? Source(Player p)
    {
        for (int r = 2; r <= 3; r++)
        for (int dx = 0; dx <= 3; dx++)
        foreach (int x in new[] { spot.X + dx, spot.X - dx + 1 })
        {
            int y = spot.Y + r;
            Tile t = Main.tile[x, y];
            if (!t.HasTile || t.TileType is not (TileID.Ash or TileID.Dirt or TileID.Stone or TileID.Mud or TileID.Silt) || LavaNear(x, y - 3)) continue;
            if (Navigator.InReach(p, new Point(x, y), Navigator.PickBoost(p))) return new Point(x, y);
        }
        return null;
    }

    /// <summary>
    /// A standing node (two cells of floor, three rows of air) whose wall columns stand on solid floor, with every cell
    /// of the box free of liquid, no lava within 6 columns and 4 rows under, and no anchored biter within reach.
    /// `held`: the spot already chosen (only the hazards that move are checked again).
    /// </summary>
    private bool Good(int x, int y, bool held)
    {
        if (!WorldGen.InWorld(x, y, 25)) return false;
        foreach (Threat t in Combat.Threats.All)
            if (t.Turret && t.Npc >= 0 && Vector2.Distance(Main.npc[t.Npc].Center, new Vector2(x * 16 + 16, y * 16)) < TurretReach) return false;
        if (held) return true;
        if (!Stand(x, y) || LavaNear(x, y)) return false;
        foreach (int c in new[] { x - 1, x + 2 })
        {
            if (!Navigator.SolidTile(c, y + 1)) return false;
            for (int r = 0; r <= 3; r++)
                if (Main.tile[c, y - r].LiquidAmount > 0 || Main.tile[c, y - r].HasTile && !Navigator.SolidTile(c, y - r) && !Main.tileCut[Main.tile[c, y - r].TileType]) return false;
        }
        return true;
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
    }

    private static bool Stand(int x, int y)
    {
        for (int c = 0; c <= 1; c++)
        {
            if (!Navigator.SolidTile(x + c, y + 1) && !(Main.tile[x + c, y + 1].HasTile && TileID.Sets.Platforms[Main.tile[x + c, y + 1].TileType])) return false;
            for (int r = 0; r <= 2; r++)
                if (Navigator.SolidTile(x + c, y - r) || Main.tile[x + c, y - r].LiquidAmount > 0) return false;
        }
        return Collision.HurtTiles(new Vector2(x * 16, (y - 2) * 16), 32, 48, null).type < 0;
    }

    private static bool LavaNear(int x, int y)
    {
        for (int i = x - 6; i <= x + 7; i++)
        for (int j = y - 2; j <= y + 4; j++)
            if (WorldGen.InWorld(i, j) && Main.tile[i, j].LiquidAmount > 0 && Main.tile[i, j].LiquidType == LiquidID.Lava) return true;
        return false;
    }

    // ---------------------------------------------------------------- kiting walkers

    private int kiteTicks, kiteCool;

    /// <summary>
    /// Before the fight's and the step's own controls: a ground walker (AI_003: Angry Bones, zombies, skeletons) closing
    /// within 3-9 tiles on the pilot's row from one side, with four standing nodes free behind the pilot and nothing
    /// walking in from that side: back off from it at a run while the bow keeps firing (the caller then runs only
    /// Combat.Overlay). Walkers top out under the pilot's run speed, so the gap holds; at most 4 s at a time, then 2 s of
    /// whatever else. gr13/gr14 bones_walk: 309 Angry Bones hits in 48 walks, mostly a hit every 40 ticks in melee.
    /// </summary>
    public bool Kite(Player p)
    {
        if (kiteCool > 0) { kiteCool--; return false; }
        if (p.ZoneUnderworldHeight) return false; // no walkers there; the box handles the rest
        if (!Navigator.Grounded(p) || p.wet || Combat.Hold) { kiteTicks = 0; return false; }
        NPC near = null;
        float nd = 9f * 16f;
        int left = 0, right = 0;
        foreach (Threat t in Combat.Threats.All)
        {
            if (t.Npc < 0 || !t.Ground) continue;
            NPC n = Main.npc[t.Npc];
            if (n.aiStyle != NPCAIStyleID.Fighter || Math.Abs(n.Bottom.Y - p.Bottom.Y) > 40f) continue;
            float dx = n.Center.X - p.Center.X;
            if (Math.Abs(dx) < 12f * 16f) { if (dx < 0) left++; else right++; }
            float d = Math.Abs(dx);
            if (d > 3f * 16f && d < nd && Math.Sign(n.velocity.X) == -Math.Sign(dx))
            {
                nd = d;
                near = n;
            }
        }
        if (near == null || left > 0 && right > 0) { kiteTicks = 0; return false; }
        int away = near.Center.X < p.Center.X ? 1 : -1;
        Point me = Navigator.NodeOf(p);
        for (int k = 1; k <= 4; k++)
            if (!Stand(me.X + away * k, me.Y) && !Stand(me.X + away * k, me.Y - 1) && !Stand(me.X + away * k, me.Y + 1))
            {
                kiteTicks = 0;
                return false;
            }
        if (++kiteTicks > 240)
        {
            kiteTicks = 0;
            kiteCool = 120;
            return false;
        }
        if (kiteTicks == 1) Log?.Invoke($"guard: kiting {(away > 0 ? "right" : "left")} from {Lang.GetNPCNameValue(near.type)} at {nd / 16f:F1} tiles");
        p.controlLeft = away < 0;
        p.controlRight = away > 0;
        return true;
    }

    // ---------------------------------------------------------------- terrain guard

    private int vetoes;

    public int Vetoes => vetoes;

    /// <summary>
    /// In lava, out before anything else (hb0 w_row bench: 12 of 50 deaths, every one from 140-160 life ten seconds
    /// earlier: a Burning Sphere's knock or a fall put the pilot in a lava pool and the fight kept it there, 78 a touch
    /// every 40 ticks). Toward the nearest cell it can stand on dry (ground under, two rows of air, no liquid) within 14
    /// tiles, preferring up and the side it is already moving; the jump key pressed every other tick (a fresh press each
    /// time the game allows one, liquid or ground); a healing potion when one is ready. True while it holds the controls.
    /// </summary>
    public bool LavaEscape(Player p)
    {
        if (!p.lavaWet || p.lavaImmune || p.dead) { dryGoal = null; inLava = 0; return false; }
        if (inLava++ == 0) Log?.Invoke($"guard: in lava at {Navigator.NodeOf(p)}, life {p.statLife}");
        if (dryGoal == null || inLava % 20 == 0) dryGoal = DryCell(p);
        Point me = Navigator.NodeOf(p);
        float tx = dryGoal is Point t ? t.X + 0.5f : me.X + (p.velocity.X >= 0f ? 3 : -3);
        float dx = tx - p.Center.X / 16f;
        p.controlLeft = dx < -0.3f;
        p.controlRight = dx > 0.3f;
        p.controlDown = false;
        p.controlJump = inLava % 2 == 0 || p.jump > 0;
        if (p.statLife < p.statLifeMax2 * 0.6f && p.potionDelay == 0 && !p.HasBuff(BuffID.PotionSickness)) p.QuickHeal();
        return true;
    }

    /// <summary>
    /// Falling onto lava, before anything else: the Umbrella held (slow fall), steering for the nearest column whose
    /// drop ends on solid ground, the double jump spent near the surface. wk0 (the WR's kit in hl_house): half of 89
    /// lava deaths were drops of 10-30 rows onto a lava lake, knocked off a bridge's head or out of the shaft's foot, with
    /// no reflex (the navigator's runs only on its own plan, not in a fight). `hold` selects a bag slot. True while it
    /// holds the controls.
    /// </summary>
    public bool LavaFall(Player p, Func<int, int> hold)
    {
        if (p.lavaImmune || p.velocity.Y <= 1f || Navigator.Grounded(p) || p.lavaWet || p.mount.Active) { falling = 0; return false; }
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f), fy = (int)(p.Bottom.Y / 16f);
        int below = int.MaxValue;
        for (int x = x0; x <= x1; x++) below = Math.Min(below, Landing(x, fy, out bool lava) is int r && lava ? r : int.MaxValue);
        if (below == int.MaxValue) { falling = 0; return false; }
        // The nearest column that lands on ground, every 10 ticks (the drift needs no more).
        if (falling++ % 10 == 0)
        {
            fallGoal = null;
            // Not past a wall the body cannot drift through (bx0 s55_2: ground 2 columns east behind a shaft wall, 24
            // entries): a column solid anywhere from the head to the feet ends that side.
            bool openL = true, openR = true;
            for (int d = 1; d <= 30 && fallGoal == null && (openL || openR); d++)
            foreach (int side in new[] { -1, 1 })
            {
                int x = side < 0 ? x0 - d : x1 + d;
                if (side < 0 ? !openL : !openR) continue;
                bool wall = false;
                for (int y = fy - 3; y < fy && !wall; y++) wall = Navigator.SolidTile(x, y);
                if (wall) { if (side < 0) openL = false; else openR = false; continue; }
                if (Landing(x, fy, out bool lava) is int r && !lava && r > 0) { fallGoal = x; break; }
            }
            if (falling == 1) Log?.Invoke($"guard: falling onto lava {below} rows down at {Navigator.NodeOf(p)}, ground at column {(fallGoal?.ToString() ?? "none")}");
        }
        int umbrella = -1;
        for (int i = 0; i < 50 && umbrella < 0; i++)
            if (p.inventory[i].type == ItemID.Umbrella) umbrella = i;
        if (umbrella >= 0 && p.itemAnimation == 0 && p.inventory[p.selectedItem].type != ItemID.Umbrella) hold(umbrella);
        p.controlUseItem = false;
        float dx = fallGoal is int g ? g + 0.5f - p.Center.X / 16f : 0f;
        p.controlLeft = dx < -0.3f;
        p.controlRight = dx > 0.3f;
        p.controlDown = false;
        // The double jump close over the lava (height to drift on), a fresh press.
        p.controlJump = below <= 6 && p.AnyExtraJumpUsable() && p.releaseJump;
        return true;
    }

    private int falling;
    private int? fallGoal;

    /// <summary>Rows down from `fy` to the first solid tile or lava in column x (up to 60), and whether it is lava.</summary>
    private static int? Landing(int x, int fy, out bool lava)
    {
        lava = false;
        for (int y = fy; y < fy + 60; y++)
        {
            if (!WorldGen.InWorld(x, y, 10)) return null;
            Tile t = Main.tile[x, y];
            if (t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava) { lava = true; return y - fy; }
            if (Navigator.SolidTile(x, y) || t.HasTile && TileID.Sets.Platforms[t.TileType]) return y - fy;
        }
        return null;
    }

    private Point? dryGoal;
    private int inLava;

    /// <summary>
    /// A rail on the lava side in a fight (hb0/hb1 w_row bench: 19 of 24 lava deaths began with a hit's knock while the
    /// pilot stood on ground beside a pool; the fight's OverLava stand-off keeps footing but not the knock): with lava
    /// within 3 columns and 8 rows under foot level on one side (hc0: s47_10's ledge stands 4+ rows over its pool), up to three bag blocks in the column just past the pilot on
    /// that side: under it when that is open (the anchor), then at the feet and the chest. True while it places one
    /// (the fight's attack waits a tick or so; dodges stay off over lava anyway).
    /// </summary>
    public bool Rail(Player p)
    {
        // Common blocks only (dirt, stone, ash...): Kit.IsBuildBlock counts Wood, and f6's rails spent the hell house's
        // wood (hl_house "missing Wood" on 5 of 10 s55 runs).
        if (p.lavaImmune || p.velocity.Y != 0f || Kit.Blocks(p) <= 0 || p.inventory[Kit.BlockSlot].type is ItemID.Wood or ItemID.BorealWood
            or ItemID.RichMahogany or ItemID.Ebonwood or ItemID.Shadewood or ItemID.PalmWood or ItemID.Pearlwood or ItemID.AshWood) return false;
        Point me = Navigator.NodeOf(p);
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        foreach (int side in new[] { -1, 1 })
        {
            bool lava = false;
            for (int k = 1; k <= 3 && !lava; k++)
            for (int y = me.Y; y <= me.Y + 8 && !lava; y++)
            {
                Tile t = Main.tile[(side > 0 ? x1 : x0) + side * k, y];
                lava = t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava;
            }
            if (!lava) continue;
            int rc = side > 0 ? x1 + 1 : x0 - 1;
            foreach (int y in new[] { me.Y + 1, me.Y, me.Y - 1 })
            {
                if (Navigator.SolidTile(rc, y) || railTried.Contains(new Point(rc, y))) continue;
                if (++railTicks > 30) { railTried.Add(new Point(rc, y)); railTicks = 0; return false; }
                if (railTicks == 1) Log?.Invoke($"guard: rail at {rc},{y} (lava on the {(side > 0 ? "right" : "left")})");
                if (p.itemAnimation == 0) p.selectedItem = Kit.BlockSlot;
                Navigator.Aim(new Point(rc, y));
                p.controlUseItem = p.selectedItem == Kit.BlockSlot;
                p.controlLeft = p.controlRight = p.controlJump = false;
                return true;
            }
        }
        railTicks = 0;
        return false;
    }

    private int railTicks;
    private readonly HashSet<Point> railTried = [];

    /// <summary>The nearest dry standing cell (see <see cref="LavaEscape"/>), up weighted lighter than down.</summary>
    private static Point? DryCell(Player p)
    {
        Point me = Navigator.NodeOf(p);
        Point? best = null;
        float bestCost = float.MaxValue;
        for (int x = me.X - 14; x <= me.X + 14; x++)
        for (int y = me.Y - 14; y <= me.Y + 6; y++)
        {
            if (!WorldGen.InWorld(x, y, 10) || !Navigator.SolidTile(x, y + 1) || Navigator.SolidTile(x, y) || Navigator.SolidTile(x, y - 1)) continue;
            if (Main.tile[x, y].LiquidAmount > 0 || Main.tile[x, y - 1].LiquidAmount > 0) continue;
            float cost = Math.Abs(x - me.X) + (y < me.Y ? 0.7f : 1.5f) * Math.Abs(y - me.Y) - (Math.Sign(x - me.X) == Math.Sign(p.velocity.X) ? 1f : 0f);
            if (cost < bestCost) { bestCost = cost; best = new Point(x, y); }
        }
        return best;
    }

    /// <summary>
    /// After the step's (or the fight's) controls are set, before the game reads them: rolls the next 40 ticks with the
    /// controls held, and with them let go (no left, right or jump), through the kinematic model on the live map. When
    /// holding them ends in lava, on hurt tiles, or in a fall that would leave under 10 life, and letting go is safer,
    /// the move is vetoed (left, right and jump cleared, braking). Motion already under way is rolled the same way: a
    /// jump on its way into lava is no worse for being let go.
    /// </summary>
    public void Veto(Player p)
    {
        if (p.dead || p.mount.Active || p.lavaImmune || p.HasBuff(BuffID.ObsidianSkin) && p.statLife > 40) return;
        if (!(p.controlLeft || p.controlRight || p.controlJump)) return;
        var m = MoveStats.From(p);
        Input held = new() { Left = p.controlLeft, Right = p.controlRight, Jump = p.controlJump };
        int danger = Danger(p, m, held);
        // Spikes only when low: the navigator prices them and crosses them on purpose (rp1 k_bones: 10000 spike vetoes
        // froze the pilot in the dungeon's halls and Crimson thorns, 14 deaths in 15 attempts against none).
        if (danger == 0 || danger == 1 && p.statLife >= 60) return;
        if (Danger(p, m, default) >= danger) return;
        if (vetoes++ % 30 == 0)
            Log?.Invoke($"guard: veto {(held.Left ? "left" : held.Right ? "right" : "")}{(held.Jump ? " jump" : "")} at {Navigator.NodeOf(p)} ({(danger == 3 ? "lava" : danger == 2 ? "fall" : "spikes")})");
        p.controlLeft = p.controlRight = p.controlJump = false;
        Brake(p);
    }

    /// <summary>0 safe, 1 hurt tiles, 2 a fall that leaves under 10 life or lands on hurt tiles, 3 lava, within 40 ticks of holding `c`.</summary>
    private static int Danger(Player p, MoveStats m, Input c)
    {
        SimState s = SimState.From(p);
        float top = s.Pos.Y;
        int worst = 0;
        for (int t = 0; t < 40; t++)
        {
            Kinematics.Step(ref s, m, c);
            if (s.Lava) return 3;
            if (s.Damage >= p.statLife - 10) worst = Math.Max(worst, 2);
            top = Math.Min(top, s.Pos.Y);
            // Off a ledge onto spikes or thorns (two rows or more down): vetoed under half life (at any life it froze the
            // navigator, which crosses priced spike pits on purpose: rp4 k_bones, 16000 vetoes, 1.6-2x slower).
            if (Collision.HurtTiles(s.Pos, m.Width, m.Height, null).type >= 0)
                worst = Math.Max(worst, s.Pos.Y - top >= 32f && p.statLife < p.statLifeMax2 / 2 ? 2 : 1);
        }
        return worst;
    }

    private static void Brake(Player p)
    {
        if (p.velocity.X > 0.3f) p.controlLeft = true;
        else if (p.velocity.X < -0.3f) p.controlRight = true;
    }
}
