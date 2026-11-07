using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Campaign steps on top of the exploration tasks. Like them, a step runs in ModPlayer.SetControls (controls
/// already cleared, the combat layer around it) and ends by setting Result. Every effect goes through the
/// player's controls (item use at the cursor, movement) or the inventory UI's own operations (crafting,
/// moving stacks); nothing is written into the world or the player directly.
/// </summary>
internal abstract class Step : TaskExec
{
    /// <summary>The runner's combat layer for this segment (set before Start).</summary>
    public Combat Combat;

    /// <summary>The runner's guard layer (null unless the job's "guard" flag is on): waiting steps stand through <see cref="Guard.Idle"/>.</summary>
    public Guard Guard;

    /// <summary>Crafted items (type, stack) the runner adds to the campaign's crafting log.</summary>
    public readonly List<(int type, int stack, string station)> Crafted = [];

    protected static void Brake(Player p)
    {
        if (p.velocity.X > 0.3f) p.controlLeft = true;
        else if (p.velocity.X < -0.3f) p.controlRight = true;
    }

    /// <summary>Uses the item in `slot` at a tile (press on the first free tick; held items auto-reuse).</summary>
    protected static void UseAt(Player p, int slot, Point tile)
    {
        if (p.itemAnimation > 0 && p.selectedItem != slot) return;
        Bag.Hold(p, slot);
        Navigator.Aim(tile);
        p.controlUseItem = p.selectedItem == slot && (p.inventory[slot].autoReuse || p.itemAnimation == 0 && p.releaseUseItem);
    }

    // ---- drop collection shared by gathering steps

    private int collectItem = -1, collectTicks;
    private readonly HashSet<int> skippedDrops = [];

    /// <summary>
    /// Walks to the nearest dropped item of the given types within `radius` tiles of `around`. Returns
    /// false when there is none left to fetch (the caller then does its own work).
    /// </summary>
    protected bool Collect(Player p, ICollection<int> types, Vector2 around, float radius, Func<Item, bool> reachable = null)
    {
        Item it = collectItem >= 0 ? Main.item[collectItem] : null;
        if (it == null || !it.active || !types.Contains(it.type) || ++collectTicks > 900)
        {
            if (it != null && it.active && collectTicks > 900) skippedDrops.Add(collectItem);
            collectItem = -1;
            float best = radius * 16f;
            for (int i = 0; i < Main.maxItems; i++)
            {
                Item c = Main.item[i];
                if (!c.active || !types.Contains(c.type) || skippedDrops.Contains(i) || c.playerIndexTheItemIsReservedFor != p.whoAmI && c.playerIndexTheItemIsReservedFor != 255 && Main.netMode != 0) continue;
                if (reachable != null && !reachable(c)) continue;
                float d = Vector2.Distance(c.Center, around);
                if (d < best)
                {
                    best = d;
                    collectItem = i;
                }
            }
            if (collectItem < 0) return false;
            Item t = Main.item[collectItem];
            Point n = Kinematics.NodeOf(t.position, t.width, t.height);
            Nav.SetGoal(new BoxGoal(n.X - 2, n.Y - 2, n.X + 1, n.Y + 2));
            collectTicks = 0;
        }
        Nav.Control(p);
        if (Nav.Failure != null || Nav.Arrived && collectTicks > 120)
        {
            skippedDrops.Add(collectItem);
            collectItem = -1;
        }
        return true;
    }
}

/// <summary>Fells trees with the axe (the bottom trunk tile, so the whole tree drops) until `count` wood is held.</summary>
internal sealed class ChopTask(int count) : Step
{
    private enum Phase { Select, Approach, Chop, Collect }
    private Phase phase;
    private Point tree;
    private Vector2 treeAt;
    private int phaseTicks, felled;
    private readonly HashSet<Point> skip = [];
    private static readonly int[] Drops = [ItemID.Wood, ItemID.Acorn];

    public override void Start(Player p)
    {
        if (Bag.Find(p, it => it.axe > 0) < 0) Result = "fail: no axe";
    }

    public static bool IsTrunk(int x, int y)
    {
        if (!WorldGen.InWorld(x, y, 10)) return false;
        Tile t = Main.tile[x, y], below = Main.tile[x, y + 1];
        if (!t.HasTile || t.TileType != TileID.Trees || below.HasTile && below.TileType == TileID.Trees) return false;
        if (!Navigator.SolidTile(x, y + 1)) return false;
        // Trunk, not a root: the tree continues upwards.
        for (int k = 1; k <= 3; k++)
            if (!Main.tile[x, y - k].HasTile || Main.tile[x, y - k].TileType != TileID.Trees) return false;
        return true;
    }

    /// <summary>The nearest tree within 160 columns, else (the near forest felled) within 900.</summary>
    private Point? Nearest(Player p) => Nearest(p, 160) ?? Nearest(p, 900);

    /// <summary>
    /// A tree on a floating island: 20 rows of open air under its ground within 40 rows (cr3a_wof: the pilot
    /// pillared 100 rows up to one, a harpy knocked it off, and it fell to death twice).
    /// </summary>
    private static bool Floating(int x, int y)
    {
        for (int cx = x - 1; cx <= x + 1; cx++)
        {
            int run = 0, best = 0;
            for (int k = 1; k <= 60 && best < 20; k++)
            {
                run = Navigator.SolidTile(cx, y + k) ? 0 : run + 1;
                best = Math.Max(best, k <= 40 + run ? run : 0);
            }
            if (best < 20) return false;
        }
        return true;
    }

    private Point? Nearest(Player p, int reach)
    {
        Point at = Navigator.NodeOf(p);
        Point? best = null;
        float bestD = float.MaxValue;
        int top = (int)(Main.worldSurface * 0.3);
        for (int x = Math.Max(45, at.X - reach); x < Math.Min(Main.maxTilesX - 45, at.X + reach); x++)
        // Trees grow on the surface: search it from wherever the pilot is (a stone dig can end deep down).
        for (int y = top; y < (int)Main.worldSurface + 30; y++)
        {
            if (!IsTrunk(x, y) || skip.Contains(new Point(x, y)) || Floating(x, y)) continue;
            float d = Resources.TravelEstimate(at, new Point(x, y)) + Math.Abs(y - at.Y) * 20f;
            if (d < bestD)
            {
                bestD = d;
                best = new Point(x, y);
            }
        }
        return best;
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        if (Bag.Count(p, ItemID.Wood) >= count)
        {
            Result = "success";
            return;
        }
        switch (phase)
        {
            case Phase.Select:
            {
                Point? t = Nearest(p);
                if (t == null)
                {
                    Result = "fail: no reachable tree";
                    return;
                }
                tree = t.Value;
                treeAt = new Vector2(tree.X * 16 + 8, tree.Y * 16);
                Nav.SetGoal(new ReachGoal([tree], AxeBoost(p)));
                Set(Phase.Approach);
                break;
            }
            case Phase.Approach:
                if (Nav.Arrived || Navigator.Grounded(p) && Navigator.InReach(p, tree, AxeBoost(p)))
                {
                    Set(Phase.Chop);
                    break;
                }
                Nav.Control(p);
                if (Nav.Failure != null || phaseTicks > 3600)
                {
                    skip.Add(tree);
                    Set(Phase.Select);
                }
                break;
            case Phase.Chop:
                if (!Main.tile[tree.X, tree.Y].HasTile || Main.tile[tree.X, tree.Y].TileType != TileID.Trees)
                {
                    felled++;
                    Set(Phase.Collect);
                    break;
                }
                if (phaseTicks > 900 || !Navigator.InReach(p, tree, AxeBoost(p)))
                {
                    skip.Add(tree);
                    Set(Phase.Select);
                    break;
                }
                Brake(p);
                UseAt(p, Bag.Find(p, it => it.axe > 0), tree);
                break;
            case Phase.Collect:
                // Wood rains down along the trunk for a moment; then fetch what is within 12 tiles.
                if (phaseTicks < 45) break;
                if (!Collect(p, Drops, treeAt, 14f) || phaseTicks > 1500) Set(Phase.Select);
                break;
        }
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
    }

    /// <summary>The axe's reach adjustment (copper and tin axes: -1).</summary>
    private static int AxeBoost(Player p)
    {
        int slot = Bag.Find(p, it => it.axe > 0);
        return slot < 0 ? 0 : p.inventory[slot].tileBoost;
    }

    public override bool UsesItem => phase == Phase.Chop;
    public override object Detail => new { trees = felled, skipped = skip.Count };
}

/// <summary>
/// Crafts `count` of an item through the game's recipe list. Plans the crafts (CraftPlan), places the
/// stations it needs from the inventory next to the player, opens the inventory (Player.AdjTiles then
/// sees the stations), and for each craft does what a click on the recipe does: Recipe.FindRecipes, then
/// Main.CraftItem (Recipe.Create consumes the materials) and the result goes from the cursor into the
/// inventory. Placed stations are mined back afterwards when `carry` is set.
/// </summary>
internal sealed class CraftTask(int[] alternatives, int count, bool carry, Dictionary<int, int> reserve = null, bool partial = false) : Step
{
    /// <summary>The bag's counts less what the route keeps back for a later step (a Bottle for the Vile Powder station).</summary>
    private Dictionary<int, int> Available(Player p)
    {
        var d = Bag.Counts(p);
        if (reserve != null)
            foreach (var kv in reserve)
                if (d.TryGetValue(kv.Key, out int n)) d[kv.Key] = Math.Max(0, n - kv.Value);
        return d;
    }

    private int item = alternatives[0];
    private enum Phase { Plan, Site, Place, Craft, Pickup, Done, Walk }
    private Phase phase;
    private CraftPlan plan;
    private int stepIndex, craftedInStep, phaseTicks, failures, placeTries;
    private readonly List<(Point topLeft, int tile, int item, int w, int h)> placed = [];
    private readonly List<object> log = [];
    private string why;

    public override void Start(Player p)
    {
        Bag.MakeRoom(p, 5);
        // Alternatives ("IronBow|LeadBow"): done if one is held, else the first the materials allow.
        foreach (int alt in alternatives)
            if (Bag.Owned(p, alt) >= count)
            {
                item = alt;
                Result = "success";
                return;
            }
        bool found = false;
        foreach (int alt in alternatives)
        {
            if (!CraftPlan.Make(Available(p), Nearby(p), alt, count).Ok) continue;
            item = alt;
            found = true;
            break;
        }
        // None makeable: report the one the materials come closest to (the world's tier of an ore pair), and
        // log what each one lacks.
        if (!found && alternatives.Length > 1)
        {
            foreach (int alt in alternatives) log.Add(new { alternative = Bag.Name(alt), plan = CraftPlan.Make(Available(p), Nearby(p), alt, count).ToString() });
            item = alternatives.OrderBy(alt => CraftPlan.Make(Available(p), Nearby(p), alt, count).Missing.Count).First();
        }
        // `partial`: as many as the materials make (herbs are scarce), down to one more than held.
        if (partial)
        {
            int held = Bag.Count(p, item), n = count;
            // Counted with the stations a short walk away too (the anvil on the house's other floor).
            var stations = new HashSet<int>(Nearby(p).Concat(FarStations(p).Keys));
            while (n > held + 1 && !CraftPlan.Make(Available(p), stations, item, n).Ok) n--;
            count = n;
        }
        if (WalkToStation(p)) return;
        Replan(p);
    }

    /// <summary>
    /// Short of a station here but one stands within 40 tiles (the anvil on the house's other floor):
    /// walk over to it; the plan is made there.
    /// </summary>
    private int stationWalks;

    private bool WalkToStation(Player p)
    {
        if (walked || CraftPlan.Make(Available(p), Nearby(p), item, count).Ok) return false;
        var near = Nearby(p);
        var far = FarStations(p);
        var with = new HashSet<int>(near.Concat(far.Keys));
        CraftPlan wide = CraftPlan.Make(Available(p), with, item, count);
        if (!wide.Ok) return false;
        int need = wide.Steps.SelectMany(st => st.recipe.requiredTile).FirstOrDefault(t => t >= 0 && far.ContainsKey(t), -1);
        if (need < 0) return false;
        Point stn = far[need];
        walked = true;
        log.Add(new { walk = CraftPlan.TileName(need), at = new[] { stn.X, stn.Y } });
        Nav.SetGoal(new BoxGoal(stn.X - 4, stn.Y - 3, stn.X + 1, stn.Y + 1));
        Set(Phase.Walk);
        return true;
    }

    private bool walked;

    /// <summary>The nearest of each station within 40 tiles that is not already in the crafting box.</summary>
    private Dictionary<int, Point> FarStations(Player p)
    {
        var near = Nearby(p);
        Point n = Navigator.NodeOf(p);
        var far = new Dictionary<int, Point>();
        for (int x = n.X - 40; x <= n.X + 40; x++)
        for (int y = n.Y - 25; y <= n.Y + 25; y++)
        {
            if (!WorldGen.InWorld(x, y, 2) || !Main.tile[x, y].HasTile) continue;
            int t = Main.tile[x, y].TileType;
            if (near.Contains(t) || !CraftPlan.IsStation(t)) continue;
            if (!far.TryGetValue(t, out Point at) || Math.Abs(x - n.X) + Math.Abs(y - n.Y) < Math.Abs(at.X - n.X) + Math.Abs(at.Y - n.Y)) far[t] = new Point(x, y);
        }
        return far;
    }

    private HashSet<int> Nearby(Player p)
    {
        // Stations already standing within the crafting box of the current spot.
        var s = new HashSet<int>();
        Point n = Navigator.NodeOf(p);
        for (int x = n.X - 3; x <= n.X + 5; x++)
        for (int y = n.Y - 2; y <= n.Y + 2; y++)
            if (Main.tile[x, y].HasTile) s.Add(Main.tile[x, y].TileType);
        return s;
    }

    private void Replan(Player p)
    {
        plan = CraftPlan.Make(Available(p), Nearby(p), item, count);
        stepIndex = craftedInStep = 0;
        log.Add(new { plan = plan.ToString() });
        if (!plan.Ok)
        {
            Result = "fail: " + plan;
            return;
        }
        Set(Phase.Place);
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        switch (phase)
        {
            case Phase.Walk:
                if (Nav.Arrived && Navigator.Grounded(p) || Nav.Failure != null || phaseTicks > 1800)
                {
                    Brake(p);
                    Replan(p);
                    break;
                }
                Nav.Control(p);
                break;
            case Phase.Place:
            {
                Brake(p);
                if (!Navigator.Grounded(p)) break;
                if (stepIndex >= plan.Steps.Count)
                {
                    Set(Phase.Pickup);
                    break;
                }
                Recipe r = plan.Steps[stepIndex].recipe;
                int missing = r.requiredTile.FirstOrDefault(t => t >= 0 && !StationInBox(p, t), -1);
                if (missing < 0)
                {
                    Set(Phase.Craft);
                    break;
                }
                int slot = Bag.Find(p, it => it.createTile == missing);
                if (slot < 0)
                {
                    // Placed for an earlier step where there was room and left out of this box (wrn12 seeds 34/55:
                    // the Sawmill for the Loom, then again for the Bed): back over to it.
                    walked = false;
                    if (stationWalks++ < 3 && WalkToStation(p)) break;
                    Fail(p, $"no station {CraftPlan.TileName(missing)} to place");
                    break;
                }
                Item st = p.inventory[slot];
                var taken = new HashSet<Point>(placed.SelectMany(q => Cells(q.topLeft, q.w, q.h)));
                // A bottle stands on a table, bench or platform: put a carried work bench (else a platform) down first.
                Point? onTable = Placing.TableOnly(st) ? Placing.TableSpot(p, taken) : null;
                if (Placing.TableOnly(st) && onTable == null)
                {
                    slot = Bag.Find(p, it => it.createTile == TileID.WorkBenches);
                    if (slot < 0) slot = Bag.Find(p, it => it.createTile >= 0 && TileID.Sets.Platforms[it.createTile]);
                    if (slot < 0)
                    {
                        Fail(p, $"no table, bench or platform for {Bag.Name(st.type)}");
                        break;
                    }
                    st = p.inventory[slot];
                }
                (int w, int h) = Placing.Size(st);
                List<Point> carve = [];
                Point? spot = onTable ?? Placing.Spot(p, w, h, taken, null, out carve);
                spot ??= Placing.Spot(p, w, h, taken, new Miner(p, p.inventory[Kit.PickSlot]), out carve);
                if (spot != null && carve.Count > 0)
                {
                    // Cramped (a dug tunnel): mine the niche out first.
                    UseAt(p, Kit.PickSlot, carve[0]);
                    if (phaseTicks > 900) Fail(p, "carving a niche took too long");
                    break;
                }
                if (spot == null)
                {
                    // No room here: walk to a flat spot within 30 tiles and try again.
                    if (!MoveToFlat(p, w + 6))
                    {
                        Point n = Navigator.NodeOf(p);
                        log.Add(new { no_room = Navigator.Dump(n.X, n.Y, 20, 8) });
                        Fail(p, "no flat ground for " + Bag.Name(st.type));
                    }
                    break;
                }
                Point aim = Placing.AimTile(st, spot.Value);
                int type = st.type, tile = st.createTile;
                UseAt(p, slot, aim);
                if (Main.tile[aim.X, aim.Y].HasTile && Main.tile[aim.X, aim.Y].TileType == tile)
                {
                    placed.Add((spot.Value, tile, type, w, h));
                    log.Add(new { placed = Bag.Name(type), at = new[] { spot.Value.X, spot.Value.Y } });
                    placeTries = 0;
                }
                else if (++placeTries > 120)
                {
                    var cells = new List<string>();
                    for (int x = spot.Value.X - 1; x <= spot.Value.X + w; x++)
                    for (int y = spot.Value.Y - 1; y <= spot.Value.Y + h; y++)
                    {
                        Tile c = Main.tile[x, y];
                        if (c.HasTile || c.LiquidAmount > 0) cells.Add($"{x},{y}:{(c.HasTile ? TileID.Search.GetName(c.TileType) : "-")}/f{c.TileFrameX},{c.TileFrameY}/l{c.LiquidAmount}");
                    }
                    log.Add(new { place_failed = Bag.Name(type), aim = new[] { aim.X, aim.Y }, player = new[] { p.position.X / 16f, p.position.Y / 16f },
                        held = Bag.Name(p.HeldItem.type), target = new[] { Player.tileTargetX, Player.tileTargetY }, cells,
                        map = Navigator.Dump(aim.X, aim.Y, 8, 5) });
                    Fail(p, $"placing {Bag.Name(type)} at {aim} did not take");
                }
                break;
            }
            case Phase.Craft:
            {
                Brake(p);
                // The inventory must be open for AdjTiles; give it a tick to see the stations.
                if (!Main.playerInventory)
                {
                    Main.playerInventory = true;
                    break;
                }
                if (p.itemAnimation > 0 || !p.ItemTimeIsZero || phaseTicks % 3 != 0) break;
                Bag.StowMouseItem(p);
                if (!Main.mouseItem.IsAir)
                {
                    // Room for what was just made: trash the least useful stack and try again.
                    Bag.MakeRoom(p, 2);
                    Bag.StowMouseItem(p);
                }
                if (!Main.mouseItem.IsAir)
                {
                    Fail(p, $"inventory full ({Bag.Name(Main.mouseItem.type)} on the cursor, {Bag.FreeSlots(p)} free)");
                    break;
                }
                (Recipe r, int times) = plan.Steps[stepIndex];
                if (craftedInStep >= times)
                {
                    stepIndex++;
                    craftedInStep = 0;
                    Main.playerInventory = false;
                    Set(Phase.Place);
                    break;
                }
                Recipe.FindRecipes();
                int index = Array.IndexOf(Main.recipe, r);
                bool available = false;
                for (int i = 0; i < Main.numAvailableRecipes; i++)
                    available |= Main.availableRecipe[i] == index;
                if (!available)
                {
                    Main.playerInventory = false;
                    if (++failures > 3) Fail(p, $"recipe {Bag.Name(r.createItem.type)} not available ({Stations(r)})");
                    else Replan(p);
                    break;
                }
                int before = Bag.Count(p, r.createItem.type);
                Main.CraftItem(r);
                Bag.StowMouseItem(p);
                int made = Bag.Count(p, r.createItem.type) - before + Main.mouseItem.stack;
                craftedInStep++;
                Crafted.Add((r.createItem.type, Math.Max(made, r.createItem.stack), Stations(r)));
                if (Bag.Count(p, item) >= count && stepIndex == plan.Steps.Count - 1 && craftedInStep >= times)
                {
                    Main.playerInventory = false;
                    Set(Phase.Pickup);
                }
                break;
            }
            case Phase.Pickup:
            {
                Main.playerInventory = false;
                // Where each station stands now (the game may seat a multi-tile station a tile off the spot).
                var left = placed.Select(q => (q, at: StationTile(q.topLeft, q.w, q.h, q.tile))).Where(e => e.at != null).ToList();
                if (!carry || left.Count == 0)
                {
                    Set(Phase.Done);
                    break;
                }
                var q0 = left[^1].q;
                Point t = left[^1].at.Value;
                Brake(p);
                if (phaseTicks > 600)
                {
                    log.Add(new { left_behind = Bag.Name(q0.item) });
                    placed.Remove(q0);
                    phaseTicks = 0;
                    break;
                }
                UseAt(p, Kit.PickSlot, t);
                break;
            }
            case Phase.Done:
            {
                // Stations dropped as items when mined: pick them up before finishing.
                var types = placed.Select(q => q.item).ToHashSet();
                if (carry && types.Count > 0 && phaseTicks < 600 && Collect(p, types, p.Center, 8f)) break;
                Result = Bag.Count(p, item) >= count ? "success" : $"fail: crafted short ({Bag.Count(p, item)}/{count})";
                break;
            }
        }
    }

    /// <summary>A tile of the station's type in or around its footprint, or null when it is gone.</summary>
    private static Point? StationTile(Point tl, int w, int h, int tile)
    {
        for (int y = tl.Y + h + 1; y >= tl.Y - 2; y--)
        for (int x = tl.X - 2; x <= tl.X + w + 1; x++)
            if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == tile) return new Point(x, y);
        return null;
    }

    private static IEnumerable<Point> Cells(Point tl, int w, int h)
    {
        for (int x = tl.X; x < tl.X + w; x++)
        for (int y = tl.Y; y < tl.Y + h; y++)
            yield return new Point(x, y);
    }

    private static string Stations(Recipe r) => string.Join("+", r.requiredTile.Where(t => t >= 0).Select(CraftPlan.TileName));

    private static bool StationInBox(Player p, int tile)
    {
        Point n = Navigator.NodeOf(p);
        for (int x = n.X - 3; x <= n.X + 5; x++)
        for (int y = n.Y - 2; y <= n.Y + 2; y++)
            if (Main.tile[x, y].HasTile && (Main.tile[x, y].TileType == tile || tile == TileID.Furnaces && Main.tile[x, y].TileType is TileID.Hellforge
                    || tile == TileID.Anvils && Main.tile[x, y].TileType == TileID.MythrilAnvil || tile == TileID.WorkBenches && false))
                return true;
        return false;
    }

    private int flatTries;

    private bool MoveToFlat(Player p, int width)
    {
        if (!Nav.Arrived && Nav.Goal != null && Nav.Failure == null && phaseTicks < 1800)
        {
            Nav.Control(p);
            return true;
        }
        if (++flatTries > 4) return false;
        Point n = Navigator.NodeOf(p);
        for (int r = 4; r < 40; r += 3)
        foreach (int dx in new[] { r, -r })
        {
            int x = n.X + dx;
            int g = Arena.Ground(x, n.Y - 20, n.Y + 20);
            if (g >= 0 && Arena.Flat(x - width / 2, x + width / 2, g, 3)
                || (g = Floor(x, n.Y - 10, n.Y + 20)) >= 0 && FlatFloor(x - width / 2, x + width / 2, g))
            {
                Nav.SetGoal(new BoxGoal(x - 1, g - 1, x + 1, g - 1));
                phaseTicks = 0;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// A block with three clear rows over it, searched down from y0; also under a rock ceiling, where Arena.Ground
    /// (which starts in the open air) finds nothing (seed 7: the anvil crafted in a tunnel dug for iron).
    /// </summary>
    private static int Floor(int x, int y0, int y1)
    {
        for (int y = Math.Max(y0, 13); y < y1; y++)
        {
            if (!Navigator.SolidTile(x, y)) continue;
            bool clear = true;
            for (int k = 1; k <= 3 && clear; k++)
            {
                Tile a = Main.tile[x, y - k];
                clear = a.LiquidAmount == 0 && !(a.HasTile && Main.tileSolid[a.TileType]);
            }
            if (clear) return y;
        }
        return -1;
    }

    private static bool FlatFloor(int x0, int x1, int g)
    {
        for (int x = x0; x <= x1; x++)
            if (Floor(x, g - 1, g + 2) is int gy && (gy < 0 || Math.Abs(gy - g) > 1)) return false;
        return true;
    }

    private void Fail(Player p, string reason)
    {
        why = reason;
        Main.playerInventory = false;
        if (placed.Count > 0 && carry && phase != Phase.Pickup && phase != Phase.Done)
        {
            // Take the stations along even when the craft fails.
            log.Add(new { fail = reason });
            Set(Phase.Pickup);
            failedAfterPickup = true;
            return;
        }
        Result = "fail: " + reason;
    }

    private bool failedAfterPickup;

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
        if (ph == Phase.Done && failedAfterPickup) Result = null;
    }

    public override bool UsesItem => phase is Phase.Place or Phase.Craft or Phase.Pickup;

    public override object Detail => new { item = Bag.Name(item), count, why, log };
}

/// <summary>
/// Holds a spot while the combat layer fights whatever comes, and fetches the wanted drops (gel from
/// slimes, lenses from demon eyes). Ends when the counts are held, or with `until`, when the clock gets
/// there (wait steps).
/// </summary>
internal sealed class HuntTask(Dictionary<int, int> want, string until, string at) : Step
{
    private Vector2 home;
    private bool active;
    private int idleThreatTicks, chaseTicks, chases, moves, quietTicks, lastKills, lastHeld;

    private bool onRow, sky;
    private int rowY, rowL, rowR;

    /// <summary>Keeps to the spot: drops within 14 tiles only, no chasing and no moving the spot (the dungeon: a chase or a fetch walks into its traps and pits).</summary>
    public bool Tether;

    public override void Start(Player p)
    {
        home = p.Center;
        int x = (int)(p.Center.X / 16f);
        rowY = (int)((p.position.Y + p.height + 2f) / 16f);
        Tile under = Main.tile[x, rowY];
        bool platform = under.HasTile && TileID.Sets.Platforms[under.TileType];
        // A platform row over the underworld, or a sky bridge (nothing to land on for 20 rows): never off it.
        sky = platform && rowY < Main.worldSurface && Enumerable.Range(rowY + 1, 20).All(y => !Navigator.SolidTile(x, y));
        onRow = platform && (p.position.Y / 16f > Main.UnderworldLayer || sky);
        rowL = rowR = x;
        while (rowL > 45 && IsRow(rowL - 1)) rowL--;
        while (rowR < Main.maxTilesX - 45 && IsRow(rowR + 1)) rowR++;
    }

    private bool IsRow(int x) => Main.tile[x, rowY].HasTile && TileID.Sets.Platforms[Main.tile[x, rowY].TileType];

    /// <summary>On a sky bridge: drops over the row, at most 10 rows above it (a jump and the grab range).</summary>
    private bool OnBridge(Item it)
    {
        float tx = it.Center.X / 16f, ty = it.Center.Y / 16f;
        return tx > rowL + 1 && tx < rowR && ty <= rowY && ty > rowY - 10;
    }

    /// <summary>Moves the hunting spot along the row (kept 6 tiles in from a sky bridge's ends).</summary>
    private void MoveHome(float dx)
    {
        home.X += dx;
        if (sky) home.X = Math.Clamp(home.X, (rowL + 6) * 16f, (rowR - 5) * 16f);
    }

    public static bool TimeReached(string until) => until switch
    {
        "night" => !Main.dayTime,
        "day" => Main.dayTime,
        "dusk" => Main.dayTime && Main.time > 48600.0,
        "midnight" => !Main.dayTime && Main.time > 16200.0,
        // A whole night ahead for a slow mech fight (yd1: the Destroyer left at dawn with 30% of its life).
        "early_night" => !Main.dayTime && Main.time < 8000.0,
        // Four minutes of night left (a night is 32400 ticks): Skeletron turns 1000-damage at dawn (Main.IsItDay),
        // and a slow kill is 150-250 s (wr6_s3: summoned late, hit for 876 at 196 s).
        "night_4min" => !Main.dayTime && Main.time < 32400.0 - 4 * 3600.0,
        // No solar eclipse or blood moon; a Plantera's Bulb has grown somewhere.
        "calm" => !Main.eclipse && !Main.bloodMoon,
        "bulb" => HallTask.AnyBulb(),
        // The Cultist's ritual has appeared at the dungeon door (CultistRitual.TrySpawning).
        "ritual" => NPC.AnyNPCs(NPCID.CultistTablet) || NPC.AnyNPCs(NPCID.CultistBoss),
        // Moon Lord has come (60 s after the last celestial pillar, WorldGen.StartImpendingDoom).
        "moonlord" => NPC.AnyNPCs(NPCID.MoonLordCore),
        // The Old Man is back at the dungeon door: after a lost Skeletron he returns only on a daytime
        // town-NPC check (Main.UpdateTime_SpawnTownNPCs, every 7200 ticks), so "day" alone is up to 2 minutes early.
        "old_man" => NPC.AnyNPCs(NPCID.OldMan),
        _ => false,
    };

    public override void Control(Player p)
    {
        Tick++;
        if (want.Count > 0 && want.All(kv => Bag.Count(p, kv.Key) >= kv.Value))
        {
            Result = "success";
            return;
        }
        // `at`: only hunts once the clock gets there (demon eyes come out at night); waits until then.
        active |= at == null || TimeReached(at);
        if (active && until != null && TimeReached(until))
        {
            if (Guard != null && Guard.Release(p, this)) return;
            Result = want.Count == 0 ? "success" : "fail: time up";
            return;
        }
        var types = want.Keys.Where(t => Bag.Count(p, t) < want[t]).ToList();
        // A spot where nothing comes for 4 minutes (a cramped tunnel: few spawn cells, nothing to kill): give
        // it up; the route's on_fail goes to another one.
        int held = want.Keys.Sum(t => Bag.Count(p, t)), kills = Combat?.Kills ?? 0;
        if (held != lastHeld || kills != lastKills) quietTicks = 0;
        lastHeld = held;
        lastKills = kills;
        if (active && want.Count > 0 && until == null && ++quietTicks > 14400)
        {
            Result = "fail: quiet spot";
            return;
        }
        if (types.Count > 0 && Collect(p, types, p.Center, Tether ? 14f : 40f, sky ? OnBridge : null)) return;
        // Hostiles nearby that never come into line of fire (stuck behind terrain) fill the spawn cap, so
        // nothing new spawns: go after the nearest one, and when that fails move the spot.
        if (Combat != null && active && !Tether)
        {
            bool idle = Combat.Threats.All.Any(t => t.Npc >= 0) && !Combat.HasTarget;
            idleThreatTicks = idle ? idleThreatTicks + 1 : 0;
            if (chaseTicks > 0)
            {
                chaseTicks--;
                Nav.Control(p);
                if (Nav.Arrived || Nav.Failure != null || chaseTicks == 0)
                {
                    if ((Nav.Failure != null || chaseTicks == 0) && ++chases % 2 == 0)
                    {
                        MoveHome((++moves % 2 == 1 ? 50 : -100) * 16f);
                        Nav.Log?.Invoke($"hunt: moving the spot to {home / 16f}");
                    }
                    chaseTicks = 0;
                }
                return;
            }
            if (idleThreatTicks > 600)
            {
                idleThreatTicks = 0;
                NPC n = Main.npc[Combat.Threats.All.Where(t => t.Npc >= 0).OrderBy(t => Vector2.Distance(Main.npc[t.Npc].Center, p.Center)).First().Npc];
                Point g = Kinematics.NodeOf(n.position, n.width, n.height);
                // Hunting on a platform row over the underworld: never after something below it (the way
                // there is a drop into the lava) or high above it; move the spot along the row instead.
                int homeRow = (int)((home.Y + 21f) / 16f);
                if (onRow && (g.Y > homeRow - 1 || g.Y < homeRow - 12 || sky && (g.X < rowL + 4 || g.X > rowR - 4)))
                {
                    MoveHome((++moves % 2 == 1 ? 50 : -100) * 16f);
                    Nav.Log?.Invoke($"hunt: {Lang.GetNPCNameValue(n.type)} at {g} is under the row; moving the spot to {home / 16f}");
                    return;
                }
                Nav.SetGoal(new BoxGoal(g.X - 4, g.Y - 3, g.X + 4, g.Y + 2));
                Nav.Log?.Invoke($"hunt: chasing {Lang.GetNPCNameValue(n.type)} at {g} (out of reach for 10 s)");
                chaseTicks = 900;
                return;
            }
        }
        // Back to the spot when a fetch or a fight moved us far.
        if (Vector2.Distance(p.Center, home) > 30 * 16f)
        {
            if (Nav.Goal is not BoxGoal || Nav.Arrived)
            {
                Point n = Kinematics.NodeOf(home - new Vector2(10, 21), 20, 42);
                Nav.SetGoal(new BoxGoal(n.X - 2, n.Y - 3, n.X + 2, n.Y + 1));
            }
            Nav.Control(p);
            return;
        }
        // A pure wait (no drops wanted) stands through the guard (in the underworld, its box).
        if (want.Count == 0 && Guard != null) Guard.Idle(p, this);
        else Brake(p);
    }

    public override object Detail => new { want = want.ToDictionary(kv => Bag.Name(kv.Key), kv => kv.Value), until, at, chases, moves };
}

/// <summary>Mines the solid ones of the given cells with the pickaxe, from wherever the navigator stands in reach.</summary>
internal sealed class ClearTask(List<Point> cells) : Step
{
    private int swings, cleared, cellTicks;
    private Point current = new(-1, -1);
    private readonly HashSet<Point> skipped = [];

    public override void Start(Player p) { }

    public override void Control(Player p)
    {
        Tick++;
        // The nearest cell left (a window cut through a sky bridge is mined from the deck on either side of
        // it); one that cannot be reached in 30 s is left for the others.
        if (current.X < 0 || !Navigator.SolidTile(current.X, current.Y))
        {
            Vector2 at = p.Center / 16f;
            current = cells.Where(t => Navigator.SolidTile(t.X, t.Y) && !skipped.Contains(t))
                .OrderBy(t => Vector2.DistanceSquared(at, new Vector2(t.X, t.Y))).FirstOrDefault(new Point(-1, -1));
            cellTicks = 0;
            swings = 0;
        }
        Point c = current;
        if (c.X < 0)
        {
            Result = skipped.Count == 0 ? "success" : $"fail: {skipped.Count} cells out of reach";
            return;
        }
        if (++cellTicks > 1800)
        {
            skipped.Add(c);
            current = new Point(-1, -1);
            return;
        }
        int boost = p.inventory[Kit.PickSlot].tileBoost;
        if (Navigator.Grounded(p) && Navigator.InReach(p, c, boost))
        {
            Brake(p);
            UseAt(p, Kit.PickSlot, c);
            if (++swings > 600) Result = $"fail: {c} does not break";
            if (!Navigator.SolidTile(c.X, c.Y)) cleared++;
            return;
        }
        // Node (x, y): center column x + 1, floor row y + 1; anywhere a few tiles around the cell.
        if (Nav.Goal is not BoxGoal box || box.X0 != c.X - 4 || box.Y0 != c.Y - 3 || Nav.Failure != null) Nav.SetGoal(new BoxGoal(c.X - 4, c.Y - 3, c.X + 3, c.Y + 4));
        Nav.Control(p);
    }

    public override bool UsesItem => true;
    public override object Detail => new { cells = cells.Count, cleared, skipped = skipped.Count };
}

/// <summary>Uses a consumable (life crystal...) up to `count` times; it is the item's own use code that applies it.</summary>
internal sealed class UseTask(int item, int count) : Step
{
    private int used, last = -1, idle;

    public override void Start(Player p)
    {
        if (Bag.Count(p, item) == 0) Result = "fail: none held";
    }

    public override void Control(Player p)
    {
        Tick++;
        int n = Bag.Count(p, item);
        if (last >= 0 && n < last) used += last - n;
        last = n;
        if (used >= count || n == 0)
        {
            Result = used > 0 ? "success" : "fail: not used";
            return;
        }
        if (++idle > 1200)
        {
            Result = used > 0 ? "success" : "fail: item use had no effect";
            return;
        }
        Brake(p);
        int slot = Bag.Find(p, it => it.type == item);
        Bag.Hold(p, slot);
        p.controlUseItem = p.itemAnimation == 0 && p.releaseUseItem;
    }

    public override bool UsesItem => true;
    public override object Detail => new { item = Bag.Name(item), used };
}

/// <summary>
/// Drinks the combat buff potions carried (one of each, skipping buffs already active) before a fight;
/// the potion's own use applies the buff. Potions that raise spawns (Battle, Hunter's sight is harmless) are left.
/// </summary>
internal sealed class BuffTask : Step
{
    internal static readonly int[] Potions =
    [
        ItemID.IronskinPotion, ItemID.RegenerationPotion, ItemID.SwiftnessPotion, ItemID.ArcheryPotion, ItemID.EndurancePotion,
        ItemID.LifeforcePotion, ItemID.HeartreachPotion, ItemID.WrathPotion, ItemID.RagePotion, ItemID.ThornsPotion, ItemID.ObsidianSkinPotion,
    ];
    private readonly List<string> drunk = [];
    private int wait;

    public override void Start(Player p) { }

    public override void Control(Player p)
    {
        Tick++;
        if (p.itemAnimation > 0 || ++wait < 4) return;
        foreach (int type in Potions)
        {
            int slot = Bag.Find(p, it => it.type == type);
            if (slot < 0) continue;
            Item it = p.inventory[slot];
            if (it.buffType > 0 && p.HasBuff(it.buffType)) continue;
            if (drunk.Contains(Bag.Name(type)) && Tick < 600) return; // wait for the buff to show up
            Brake(p);
            Bag.Hold(p, slot);
            p.controlUseItem = p.releaseUseItem;
            if (!drunk.Contains(Bag.Name(type))) drunk.Add(Bag.Name(type));
            wait = 0;
            return;
        }
        // Into the fight with most of the life: the H key whenever potion sickness allows, else rest (the
        // climb can cost 300 of 400; tw2 summoned the Twins at 106), for up to two minutes.
        if (p.statLife < p.statLifeMax2 * 0.85f && ++rested < 7200)
        {
            Brake(p);
            if (p.potionDelay <= 0 && p.itemAnimation == 0)
            {
                int before = p.statLife;
                p.QuickHeal();
                if (p.statLife > before) healed = true;
            }
            return;
        }
        Result = "success";
    }

    private bool healed;
    private int rested;

    public override bool UsesItem => true;
    public override object Detail => new { drunk, healed, rested_s = rested / 60 };
}

internal sealed class EquipTask : Step
{
    private List<string> equipped = [];

    public override void Start(Player p)
    {
        equipped = Bag.Equip(p);
        Result = "success";
    }

    public override void Control(Player p) { }
    public override object Detail => new { equipped };
}

/// <summary>Walks into crafting range of the nearest reachable demon/crimson altar (a 3x2 tile that cannot be carried).</summary>
internal sealed class AltarTask(int smash = 0) : Step
{
    private readonly List<List<Point>> altars = [];
    private readonly HashSet<int> skipped = [];
    private int current = -1, phaseTicks, smashed, hammerTicks;

    public override void Start(Player p)
    {
        // `smash`: the world's total of smashed altars to reach (WorldGen.altarCount), so a retry after a
        // death does not smash more than the ore tiers need.
        if (smash > 0 && WorldGen.altarCount >= smash)
        {
            Result = "success";
            return;
        }
        var seen = new HashSet<Point>();
        for (int x = 45; x < Main.maxTilesX - 45; x++)
        for (int y = (int)Main.worldSurface - 40; y < Main.UnderworldLayer; y++)
        {
            Tile t = Main.tile[x, y];
            if (!t.HasTile || t.TileType != TileID.DemonAltar || seen.Contains(new Point(x, y))) continue;
            // Top-left of a 3x2 altar.
            int x0 = x - t.TileFrameX % 54 / 18, y0 = y - t.TileFrameY % 36 / 18;
            var tiles = new List<Point>();
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 2; j++)
            {
                tiles.Add(new Point(x0 + i, y0 + j));
                seen.Add(new Point(x0 + i, y0 + j));
            }
            altars.Add(tiles);
        }
        Next(p);
    }

    private void Next(Player p)
    {
        Point at = Navigator.NodeOf(p);
        // Altars in the corruption/crimson sit in ebonstone/crimstone (65 pick power) caves reached by falling
        // down chasms, among its flyers: last resort (a pilot that gets there may not climb back out).
        current = Enumerable.Range(0, altars.Count).Where(i => !skipped.Contains(i))
            .OrderBy(i => Resources.TravelEstimate(at, altars[i][0]) + (Evil(altars[i][0]) ? 1e6f : 0f)).DefaultIfEmpty(-1).First();
        if (current < 0)
        {
            Result = $"fail: no reachable altar ({altars.Count} in world)";
            return;
        }
        Nav.SetGoal(new StationGoal(altars[current]));
        phaseTicks = 0;
    }

    private static bool Evil(Point t) => Arena.UnderDesert(t) || EvilBiome(t) || Sandy(t);

    /// <summary>In the underground desert (deeper than UnderDesert looks): sand all around (basilisks, sand poachers).</summary>
    private static bool Sandy(Point t)
    {
        int n = 0;
        for (int x = t.X - 15; x <= t.X + 15; x += 2)
        for (int y = t.Y - 10; y <= t.Y + 10; y += 2)
        {
            Tile c = Main.tile[x, y];
            if (c.HasTile && c.TileType is TileID.Sand or TileID.HardenedSand or TileID.Sandstone or TileID.Pearlsand
                    or TileID.Ebonsand or TileID.Crimsand or TileID.HallowHardenedSand or TileID.CorruptHardenedSand
                || c.WallType is WallID.Sandstone or WallID.HardenedSand) n++;
        }
        return n > 25;
    }

    private static bool EvilBiome(Point t)
    {
        foreach (Landmarks.Span s in Landmarks.Spans())
            if (s.Biome is "corruption" or "crimson" && t.X >= s.X0 - 20 && t.X <= s.X1 + 20) return true;
        for (int x = t.X - 6; x <= t.X + 8; x++)
        for (int y = t.Y - 6; y <= t.Y + 6; y++)
            if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType is TileID.Ebonstone or TileID.Crimstone) return true;
        return false;
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        if (current < 0) return;
        Point n = Navigator.NodeOf(p);
        if (Navigator.Grounded(p) && altars[current].Any(t => StationGoal.InBox(n.X, n.Y, t)))
        {
            if (smash <= 0)
            {
                Result = "success";
                return;
            }
            // `smash`: break it with a hammer of 80+ power (the Pwnhammer after the Wall of Flesh): each one
            // smashed in hardmode seeds the next tier of hardmode ore (WorldGen.SmashAltar) and lets out wraiths.
            Point a = altars[current][0];
            if (!Main.tile[a.X, a.Y].HasTile || Main.tile[a.X, a.Y].TileType != TileID.DemonAltar)
            {
                smashed++;
                skipped.Add(current);
                if (WorldGen.altarCount >= smash)
                {
                    Result = "success";
                    return;
                }
                Next(p);
                return;
            }
            int hammer = Bag.Find(p, it => it.hammer >= 80);
            if (hammer < 0)
            {
                Result = "fail: no hammer of 80 power";
                return;
            }
            if (++hammerTicks > 1800)
            {
                skipped.Add(current);
                hammerTicks = 0;
                Next(p);
                return;
            }
            Brake(p);
            UseAt(p, hammer, altars[current].OrderBy(t => Vector2.Distance(p.Center, t.ToVector2() * 16f)).First());
            return;
        }
        Nav.Control(p);
        if (Nav.Failure != null || phaseTicks > 9000 || Nav.Arrived && phaseTicks > 300)
        {
            skipped.Add(current);
            Next(p);
        }
    }

    public override bool UsesItem => smash > 0;
    public override object Detail => new { altars = altars.Count, skipped = skipped.Count, smashed, at = current >= 0 ? new[] { altars[current][0].X, altars[current][0].Y } : null };
}

/// <summary>
/// Builds a fight arena from the inventory on flat surface ground: a dirt pillar as the anchor, then a row
/// of wooden platforms `height` tiles above the floor across `width` columns, and a campfire in the middle if
/// one is carried. Every tile is placed by the player with the item in hand, in reach, like a click.
/// The site is at least `away` tiles from the spawn point: town NPCs (the Guide) within NPC.townRange of
/// the player halve hostile spawns, and the arena is also where the lenses are hunted.
/// </summary>
internal sealed class ArenaTask(int width, int height, int away) : Step
{
    public Point Site { get; private set; }
    private enum Phase { Find, Go, Pillar, Platforms, Campfire, Done }
    private Phase phase;
    private int x0, ground, nextX, phaseTicks, placedPlatforms, pillar, shifts;
    private string note;

    public override void Start(Player p)
    {
        int need = width + 1;
        if (Bag.Count(p, ItemID.WoodPlatform) < need) note = $"only {Bag.Count(p, ItemID.WoodPlatform)} platforms for {need}";
        if (Bag.BuildBlocks(p) < height - 1) note = $"need {height - 1} blocks for the anchor";
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        int row = ground - height;
        switch (phase)
        {
            case Phase.Find:
            {
                int? best = null;
                // Flattest first: ground within 1 row across the width, else 2, else 3; nearest to spawn beyond `away`.
                for (int tol = 1; tol <= 3 && best == null; tol++)
                for (int r = 0; r < 260 && best == null; r += 2)
                foreach (int dx in new[] { away + r, -away - r - width })
                {
                    int x = Main.spawnTileX + dx;
                    // The real ground (Landmarks.GroundY skips clouds and floating islands), checked on the live map.
                    int g0 = Landmarks.GroundY(x);
                    if (g0 >= Main.worldSurface) continue;
                    int g = Arena.Ground(x, g0 - 8, g0 + 8);
                    if (g < 0 || Arena.NearHostileBiome(x, x + width) || !Arena.Flat(x, x + width, g, tol) || !Arena.Clear(x, x + width, g - height - 4, g - 1 - tol)) continue;
                    best = x;
                    ground = g;
                    break;
                }
                if (best == null)
                {
                    Result = $"fail: no flat site {away}-{away + 260} tiles from spawn";
                    return;
                }
                x0 = best.Value;
                Site = new Point(x0 + width / 2, ground);
                // Stand clear of the pillar column (a node's body can reach 2 px into the column left of it).
                Nav.SetGoal(new BoxGoal(x0 + 2, ground - 1, x0 + 3, ground - 1));
                Set(Phase.Go);
                break;
            }
            case Phase.Go:
                if (Nav.Arrived)
                {
                    pillar = 1;
                    Set(Phase.Pillar);
                    break;
                }
                Nav.Control(p);
                if (Nav.Failure != null || phaseTicks > 4000) Result = "fail: cannot reach site: " + Nav.Failure;
                break;
            case Phase.Pillar:
            {
                Brake(p);
                if (pillar >= height)
                {
                    nextX = x0;
                    Set(Phase.Platforms);
                    break;
                }
                var cell = new Point(x0, ground - pillar);
                if (Navigator.SolidTile(cell.X, cell.Y))
                {
                    pillar++;
                    phaseTicks = 0;
                    break;
                }
                Tile occ = Main.tile[cell.X, cell.Y];
                if (occ.HasTile && !Main.tileCut[occ.TileType])
                {
                    // Rubble, a sapling, a pot: break it first (plants are replaced by the block itself).
                    UseAt(p, Kit.PickSlot, cell);
                    if (phaseTicks <= 300) break;
                }
                int slot = Bag.FindBlock(p);
                if (phaseTicks % 60 == 59)
                {
                    Tile c = Main.tile[cell.X, cell.Y];
                    Nav.Log?.Invoke($"pillar {cell}: tile {c.HasTile}/{c.TileType} below {Main.tile[cell.X, cell.Y + 1].HasTile}/{Main.tile[cell.X, cell.Y + 1].TileType} "
                        + $"held {p.selectedItem}:{Bag.Name(p.HeldItem.type)} anim {p.itemAnimation} time {p.itemTime} use {p.controlUseItem} reach {Navigator.InReach(p, cell)} "
                        + $"target {Player.tileTargetX},{Player.tileTargetY} body {p.position.X / 16f:F2}..{(p.position.X + p.width) / 16f:F2} v {p.velocity.X:F2},{p.velocity.Y:F2}\n{Navigator.Dump(cell.X, cell.Y, 8, 5)}");
                }
                if (slot < 0 || phaseTicks > 300)
                {
                    // Try another anchor column (a plant, sapling or uneven floor can refuse the block).
                    if (slot >= 0 && ++shifts <= 3)
                    {
                        x0 -= 2;
                        Site = new Point(x0 + width / 2, ground);
                        Nav.SetGoal(new BoxGoal(x0 + 2, ground - 1, x0 + 3, ground - 1));
                        Set(Phase.Go);
                        break;
                    }
                    Result = "fail: anchor pillar: " + (slot < 0 ? "no dirt" : "placement did not take");
                    return;
                }
                UseAt(p, slot, cell);
                break;
            }
            case Phase.Platforms:
            {
                if (nextX > x0 + width)
                {
                    Set(Phase.Campfire);
                    break;
                }
                var cell = new Point(nextX, row);
                if (Main.tile[cell.X, cell.Y].HasTile)
                {
                    if (TileID.Sets.Platforms[Main.tile[cell.X, cell.Y].TileType]) placedPlatforms++;
                    nextX++;
                    phaseTicks = 0;
                    break;
                }
                int slot = Bag.Find(p, it => it.type == ItemID.WoodPlatform);
                if (slot < 0)
                {
                    note = $"platforms ran out at x {nextX}";
                    Set(Phase.Campfire);
                    break;
                }
                // Walk along under the row; place when the cell is in reach.
                if (!Navigator.InReach(p, cell) || !Navigator.Grounded(p))
                {
                    if (Nav.Goal is not BoxGoal b || b.X0 != nextX)
                        Nav.SetGoal(new BoxGoal(nextX, ground - 1, nextX + 1, ground - 1));
                    Nav.Control(p);
                    if (Nav.Failure != null || phaseTicks > 1200)
                    {
                        note = $"row stopped at x {nextX}: {Nav.Failure ?? "timeout"}";
                        Set(Phase.Campfire);
                    }
                    break;
                }
                Brake(p);
                UseAt(p, slot, cell);
                if (phaseTicks > 240)
                {
                    note = $"platform at x {nextX} did not take";
                    Set(Phase.Campfire);
                }
                break;
            }
            case Phase.Campfire:
            {
                int slot = Bag.Find(p, it => it.type == ItemID.Campfire);
                if (slot < 0 || phaseTicks > 1800)
                {
                    Set(Phase.Done);
                    break;
                }
                int cx = Site.X;
                if (Main.tile[cx, ground - 1].HasTile && Main.tile[cx, ground - 1].TileType == TileID.Campfire)
                {
                    Set(Phase.Done);
                    break;
                }
                Point n = Navigator.NodeOf(p);
                if (Math.Abs(n.X + 1 - cx) > 3 || !Navigator.Grounded(p))
                {
                    if (Nav.Goal is not BoxGoal b || b.X0 != cx + 3)
                        Nav.SetGoal(new BoxGoal(cx + 3, ground - 1, cx + 4, ground - 1));
                    Nav.Control(p);
                    break;
                }
                Brake(p);
                // Campfire: 3x2, origin (1, 1): aim at the bottom-middle cell.
                UseAt(p, slot, new Point(cx, ground - 1));
                break;
            }
            case Phase.Done:
                Result = "success";
                break;
        }
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
    }

    public override bool UsesItem => phase is Phase.Pillar or Phase.Platforms or Phase.Campfire;
    public override object Detail => new { site = new[] { Site.X, Site.Y }, width, height, platforms = placedPlatforms, note };
}

/// <summary>
/// Goes back to the spawn point: a Recall Potion or Magic Mirror if one is carried (the item's own use
/// teleports), else on foot. Also the runner's rescue when a navigation segment is stuck.
/// </summary>
internal sealed class HomeTask : Step
{
    private TaskExec walk;
    private Vector2 start;
    private int ticks;

    public static int RecallSlot(Player p) => Bag.Find(p, it => it.type is ItemID.MagicMirror or ItemID.IceMirror or ItemID.CellPhone or ItemID.RecallPotion);

    /// <summary>Recall Potions held back for the trip home from hell (flag no_bed, set by the runner while hl_home is ahead): g7_s1266_5 spent its 3 on j_back, x_home and
    /// x_kit_home and hl_home ended "no recall item".</summary>
    public static int Reserve;

    /// <summary>A recall this home trip may spend: a mirror, or a potion past the reserve.</summary>
    private static int SpareRecall(Player p)
    {
        int slot = RecallSlot(p);
        if (slot < 0 || p.inventory[slot].type != ItemID.RecallPotion || Reserve == 0) return slot;
        return Bag.Count(p, ItemID.RecallPotion) > Reserve ? slot : -1;
    }

    public override void Start(Player p)
    {
        start = p.Center;
        // On the surface walking is cheap; recall items are kept for getting out of caves. Not at night: the walk back
        // from the jungle met zombies on the surface (jd1_s7, jd3_s7: four deaths, each half the purse).
        if (SpareRecall(p) >= 0 && !(p.Center.Y / 16f < Main.worldSurface - 10 && Main.dayTime)) return;
        // At night with no recall and a long walk over the surface: a pocket dug 6 rows into the ground (the
        // navigator caps a night shaft over the head) until dawn, then the walk. Night walks home from the jungle and
        // the desert met Zombies and Demon Eyes in the open (f4-f15/p1-p7: x_home 1 death in every 6-8 runs; wrn8: 22
        // of 140 deaths on walks); dying there is a 100-life pilot's most likely way home.
        nightWalk = !Main.dayTime && SpareRecall(p) < 0;
        if (!TryPocket(p)) StartWalk(p);
    }

    private bool nightWalk;

    /// <summary>
    /// At night with no recall item, more than 80 tiles out on the surface, out of the jungle, the evil and the desert
    /// (q1: x_home pockets dug in the jungle died to a Zombie and a Snatcher beside them, one flooded), with no hostile
    /// within 30 tiles: a pocket 6 rows down (the navigator caps a night shaft over the head) until dawn. Checked again
    /// every second of the walk until one of those holds.
    /// </summary>
    private bool TryPocket(Player p)
    {
        int fromSpawn = (int)Math.Abs(p.Center.X / 16f - Main.spawnTileX);
        if (!nightWalk || Main.dayTime || fromSpawn <= 80 || p.Center.Y / 16f >= Main.worldSurface || !Navigator.Grounded(p) || p.wet
            || p.ZoneJungle || p.ZoneCrimson || p.ZoneCorrupt || p.ZoneDesert
            || Main.npc.Any(n => n.active && !n.friendly && n.damage > 0 && n.lifeMax > 5 && Vector2.Distance(n.Center, p.Center) < 30 * 16))
            return false;
        Point at = Navigator.NodeOf(p);
        // Six rows: the shaft cap goes 4 rows over the feet on the last dig down, i.e. into the ground row.
        pocket = new Point(at.X, at.Y + 6);
        walk = null;
        Nav.SetGoal(new BoxGoal(pocket.X, pocket.Y, pocket.X + 1, pocket.Y));
        Nav.Log?.Invoke($"night, {fromSpawn} tiles from home: pocket at {pocket.X},{pocket.Y} until dawn");
        return true;
    }

    private Point pocket = new(-1, -1);
    private bool pocketUsed;
    private int pocketTicks;

    private void StartWalk(Player p)
    {
        walk = TaskExec.Create(new ExploreTask { Type = "landmark", Target = "spawn", Start = "continue" });
        walk.Nav.Threats = Nav.Threats;
        walk.Nav.Log = Nav.Log;
        walk.Start(p);
    }

    public override void Control(Player p)
    {
        Tick++;
        if (climbing)
        {
            Climb(p);
            return;
        }
        if (pocket.X >= 0)
        {
            // Dawn, a failed dig (a cave under it), water in it (nh_s34_1 drowned in a pocket in jungle mud: arrived, the
            // navigator's drown reflex does not run) or 12 game minutes: walk.
            if (Main.dayTime || Nav.Failure != null || p.wet || ++pocketTicks > 43200)
            {
                Nav.Log?.Invoke($"pocket left after {pocketTicks / 60} s ({(Main.dayTime ? "dawn" : p.wet ? "water" : Nav.Failure ?? "time")})");
                pocket = new Point(-1, -1);
                pocketUsed = true;
                StartWalk(p);
                return;
            }
            if (!Nav.Arrived) Nav.Control(p);
            else Brake(p);
            return;
        }
        if (walk != null && pocket.X < 0 && !pocketUsed && Tick % 60 == 0 && TryPocket(p)) return;
        if (walk != null)
        {
            walk.Control(p);
            // Walking out failed underground: dig up to the surface (once), then walk again.
            if (walk.Result != null && walk.Result != "success" && !climbed && p.position.Y / 16f > Main.worldSurface - 5)
            {
                climbed = climbing = true;
                climbTicks = 0;
                return;
            }
            Result = walk.Result;
            return;
        }
        if (Landmarks.Arrived("spawn", p) && Vector2.Distance(p.Center, start) > 64f || Landmarks.Arrived("spawn", p) && Tick == 1)
        {
            Result = "success";
            return;
        }
        int slot = SpareRecall(p);
        if (slot < 0 || ++ticks > 600)
        {
            StartWalk(p);
            return;
        }
        Brake(p);
        if (p.itemAnimation > 0) return;
        Bag.Hold(p, slot);
        p.controlUseItem = p.releaseUseItem;
    }

    private bool climbing, climbed;
    private int climbTicks, climbPhase;
    private Point climbCell;

    /// <summary>
    /// Last-resort way up without a hook or double jump: mine the roof above the body, then jump and place
    /// a dirt block under the feet (pillar), repeated until above the surface layer.
    /// </summary>
    private void Climb(Player p)
    {
        if (p.position.Y / 16f < Main.worldSurface - 5 || ++climbTicks > 6000 || Bag.BuildBlocks(p) == 0)
        {
            climbing = false;
            StartWalk(p);
            return;
        }
        int top = (int)(p.position.Y / 16f);
        int c0 = (int)(p.position.X / 16f), c1 = (int)((p.position.X + p.width - 1) / 16f);
        if (climbPhase == 0)
        {
            for (int x = c0; x <= c1; x++)
            for (int y = top - 2; y < top; y++)
                if (Navigator.SolidTile(x, y))
                {
                    Brake(p);
                    UseAt(p, Kit.PickSlot, new Point(x, y));
                    return;
                }
            if (!Navigator.Grounded(p))
            {
                Brake(p);
                return;
            }
            Point n = Navigator.NodeOf(p);
            climbCell = new Point((int)(p.Center.X / 16f), n.Y);
            p.controlJump = true;
            climbPhase = 1;
            return;
        }
        // Rising: once the body is clear of the cell, fill it and land on it.
        p.controlJump = p.velocity.Y < 0f;
        if (Navigator.SolidTile(climbCell.X, climbCell.Y) || Navigator.Grounded(p) && p.velocity.Y == 0f && climbTicks % 30 == 0)
        {
            climbPhase = 0;
            return;
        }
        if (p.position.Y + p.height <= climbCell.Y * 16 - 1)
            UseAt(p, Bag.FindBlock(p), climbCell);
    }

    public override bool UsesItem => walk == null && pocket.X < 0 || climbing;
    public override object Detail => new { walked = walk != null, climbed, pocket_s = pocketTicks / 60 };
}

/// <summary>Uses a boss summon (at night for the Eye); the item's own use spawns the boss (NPC.SpawnOnPlayer from Player.ItemCheck).</summary>
internal sealed class SummonTask(int item, int boss) : Step
{
    private int held = -1, waitAfter;

    public override void Start(Player p)
    {
        if (Bag.Count(p, item) == 0) Result = "fail: no summon item";
    }

    public override void Control(Player p)
    {
        Tick++;
        if (NPC.AnyNPCs(boss))
        {
            Result = "success";
            return;
        }
        int n = Bag.Count(p, item);
        if (held >= 0 && n < held)
        {
            // Consumed: the boss appears this tick or the next.
            if (++waitAfter > 120) Result = "fail: summon used but no boss";
            return;
        }
        held = n;
        if (n == 0)
        {
            Result = "fail: no summon item";
            return;
        }
        Brake(p);
        // The Eye is refused by day and flees at dawn: summon only early in a night (the whole night for the fight).
        if (item == ItemID.SuspiciousLookingEye && (Main.dayTime || Main.time > 5400.0)) return;
        int slot = Bag.Find(p, it => it.type == item);
        Bag.Hold(p, slot);
        p.controlUseItem = p.itemAnimation == 0 && p.releaseUseItem && Navigator.Grounded(p);
    }

    public override bool UsesItem => true;
}

/// <summary>
/// A boss fight on the held gear: TrialRunner adopts the boss that is already in the world (no arena,
/// loadout, buffs or spawn of its own) and the boss plan's Control drives the pilot until the fight ends.
/// The campaign runner does not touch the controls meanwhile.
/// </summary>
internal sealed class FightTask(string boss, Func<Point> site, double maxSeconds, string arena = "natural", string until = null, string tactic = "") : Step
{
    public string Outcome;
    private bool adopted;
    private string wings;
    private int[] parts = [];
    /// <summary>Where the boss (any of its parts) was last seen: its drops lie around there.</summary>
    public Vector2? LastBossAt;

    public override void Start(Player p)
    {
        if (!BossCatalog.TryGet(boss, out BossCatalog.BossEntry e))
        {
            Result = "fail: unknown boss " + boss;
            return;
        }
        if (!NPC.AnyNPCs(e.NpcId))
        {
            Result = "fail: no boss in the world";
            return;
        }
        // The plan reads the held weapon: hold the best ranged weapon (else the melee one), the best
        // arrows first.
        Bag.BossAmmo = true;
        Bag.Organize(p);
        Bag.SortArrows(p);
        // Skeletron's pilot (BeeSkelWof) models a wingless body: a held jump would turn into flight.
        wings = boss == "skeletron" ? null : Bag.WearWings(p);
        int slot = !p.inventory[Kit.BowSlot].IsAir ? Kit.BowSlot : Kit.WeaponSlot;
        p.selectedItem = slot;
        var s = new ScenarioConfig { Name = "campaign_" + boss, Boss = boss, Arena = arena, Time = Main.dayTime ? "day" : "night", MaxDurationSeconds = (int)maxSeconds, Until = until, Tactic = tactic ?? "" };
        parts = [e.NpcId, .. e.ExtraPartIds];
        Point at = site();
        // What the fight starts with (a lost fight's first question: wh_s47_10 lost every time from its checkpoint).
        Nav.Log?.Invoke($"fight start: life {p.statLife}/{p.statLifeMax2} def {p.statDefense} potions {Enumerable.Range(0, 58).Where(i => p.inventory[i].healLife > 0 && p.inventory[i].potion).Sum(i => p.inventory[i].stack)} "
            + $"arrows {Enumerable.Range(0, 58).Where(i => p.inventory[i].ammo == AmmoID.Arrow).Sum(i => p.inventory[i].stack)} bow {p.inventory[Kit.BowSlot].Name} weapon {p.inventory[Kit.WeaponSlot].Name} "
            + $"buffs [{string.Join(",", Enumerable.Range(0, Player.MaxBuffs).Where(i => p.buffType[i] > 0).Select(i => Lang.GetBuffName(p.buffType[i])))}] at {Navigator.NodeOf(p)} site {at} time {(Main.dayTime ? "day" : "night")} {Main.time:F0}");
        // A fight site away from where the summon left the pilot (Skeletron's "dungeon" ground, up to 160 tiles from
        // the Old Man's door): the plan's controller only steps and jumps, so the navigator walks there first
        // (wr9b_s11: summoned 95 tiles off, the pilot spent the fight at the foot of a 5-row step on the way).
        if (arena is "dungeon" or "door" && Math.Abs(at.X - Navigator.NodeOf(p).X) > 16 && (PlanWalks || (tactic ?? "").StartsWith("sk:") && tactic.Contains("walk")) && TrialRunner.Instance.Adopt(s, at) is string m && m.StartsWith("adopted"))
        {
            // The plan's own dodging on the way (BossPlan.Detour = the site), no walk under the generic combat layer.
            adopted = true;
            if (TrialRunner.Instance.Plan is BossPlan bp) bp.Detour = new Vector2(at.X * 16f + 8f, at.Y * 16f - 24f);
            detourSite = at;
            Nav.Log?.Invoke($"fight: the plan walks to the site {at}");
            return;
        }
        if (arena is "dungeon" or "door" && Math.Abs(at.X - Navigator.NodeOf(p).X) > 16)
        {
            pending = s;
            pendingSite = at;
            Nav.SetGoal(new BoxGoal(at.X - 4, at.Y - 1, at.X + 4, at.Y - 1));
            return;
        }
        Adopt(s, at);
    }

    /// <summary>A far dungeon site is walked to under the plan (its Detour) instead of the navigator first.</summary>
    public static bool PlanWalks;

    private Point? detourSite;

    private ScenarioConfig pending;
    private Point pendingSite;
    private int walkTicks;

    private void Adopt(ScenarioConfig s, Point at)
    {
        pending = null;
        string msg = TrialRunner.Instance.Adopt(s, at);
        adopted = msg.StartsWith("adopted");
        if (!adopted) Result = "fail: " + msg;
    }

    public override void Control(Player p)
    {
        if (pending == null) return;
        Nav.Control(p);
        // Arrived or lost: the fight starts wherever the pilot is (Poll caps the walk at half a minute).
        if (Nav.Arrived || Nav.Failure != null) Adopt(pending, pendingSite);
    }

    /// <summary>Called after every tick: the fight's own end (victory, death, despawn, timeout).</summary>
    public void Poll()
    {
        if (pending != null && Result == null)
        {
            // Walking to the site (the combat layer may hold the controls meanwhile): the runner marks no death
            // for a fight step, so this one does; half a minute at most, then the fight starts where the pilot is.
            if (Main.LocalPlayer.dead) Result = "fail: death before the fight";
            else if (!parts.Any(NPC.AnyNPCs)) Result = "fail: the boss left before the fight";
            else if (++walkTicks > 1800) Adopt(pending, pendingSite);
            return;
        }
        if (!adopted || Result != null) return;
        if (detourSite is Point ds && TrialRunner.Instance.Plan is BossPlan dp && (Math.Abs(Main.LocalPlayer.Center.X / 16f - ds.X) < 6f || ++walkTicks > 2400))
        {
            dp.Detour = null;
            detourSite = null;
        }
        foreach (NPC n in Main.npc)
            if (n.active && parts.Contains(n.type))
            {
                LastBossAt = n.Center;
                break;
            }
        TrialRunner t = TrialRunner.Instance;
        if (t.Current != TrialRunner.Phase.Finished) return;
        Outcome = t.Result;
        Bag.BossAmmo = false;
        Hits = t.Hits;
        Damage = t.DamageTaken;
        Seconds = t.FightTicks / 60.0;
        BossHp = t.BossHpFraction;
        t.Abort();
        Result = Outcome is "victory" or "shield_down" ? "success" : "fail: " + Outcome;
    }

    public int Hits, Damage;
    public double Seconds;
    public float BossHp;
    public override object Detail => new { boss, outcome = Outcome, killed_by = TrialMetricsNPC.KilledBy, damage_by = new Dictionary<string, int>(TrialMetricsNPC.BossDamageBy), seconds = Math.Round(Seconds, 1), hits = Hits, damage = Damage, boss_hp_frac = Math.Round(BossHp, 3), plan = TrialRunner.Instance.Plan?.GetType().Name, wings };
}

/// <summary>Terrain queries for siting arenas and crafting spots.</summary>
internal static class Arena
{
    /// <summary>First standable floor row in column x between y0 and y1 (solid with two free rows above), or -1.</summary>
    public static int Ground(int x, int y0, int y1)
    {
        if (x < 45 || x >= Main.maxTilesX - 45) return -1;
        for (int y = Math.Max(y0, 10); y < y1; y++)
        {
            if (!Navigator.SolidTile(x, y)) continue;
            Tile a = Main.tile[x, y - 1];
            if (a.LiquidAmount > 0 || Main.tile[x, y - 1].HasTile && Main.tileSolid[Main.tile[x, y - 1].TileType]) return -1;
            return y;
        }
        return -1;
    }

    /// <summary>
    /// Within 140 tiles of the corruption/crimson (Eaters of Souls/Crimeras come with the biome's tiles on
    /// screen) or 30 of a desert/jungle/snow surface span: a poor place to hunt Demon Eyes and fight.
    /// </summary>
    public static bool NearHostileBiome(int x0, int x1)
    {
        foreach (Landmarks.Span s in Landmarks.Spans())
        {
            int margin = s.Biome is "corruption" or "crimson" ? 140 : s.Biome is "desert" or "jungle" or "snow" ? 30 : 0;
            if (margin > 0 && x1 >= s.X0 - margin && x0 <= s.X1 + margin) return true;
        }
        return false;
    }

    /// <summary>
    /// Under a desert span (30 columns either side, down to 150 rows below the cavern line): antlion
    /// chargers and swarmers, falling sand and rolling cactus killed the pilot there more than anywhere.
    /// </summary>
    public static bool UnderDesert(Point t)
    {
        if (t.Y > Main.rockLayer + 150) return false;
        foreach (Landmarks.Span s in Landmarks.Spans())
            if (s.Biome == "desert" && t.X >= s.X0 - 30 && t.X <= s.X1 + 30) return true;
        return false;
    }

    /// <summary>Ground within `tol` rows of g across [x0, x1].</summary>
    public static bool Flat(int x0, int x1, int g, int tol)
    {
        for (int x = x0; x <= x1; x++)
        {
            int gy = Ground(x, g - tol - 3, g + tol + 1);
            if (gy < 0 || Math.Abs(gy - g) > tol) return false;
        }
        return true;
    }

    /// <summary>No solid tiles and no liquid in the rectangle.</summary>
    public static bool Clear(int x0, int x1, int y0, int y1)
    {
        for (int x = x0; x <= x1; x++)
        for (int y = y0; y <= y1; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.LiquidAmount > 0 || t.HasTile && (Main.tileSolid[t.TileType] || TileID.Sets.Platforms[t.TileType])) return false;
        }
        return true;
    }
}
