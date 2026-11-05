using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Picks up what lies around after a fight (boss drops, segment drops): every item within `radius` tiles
/// of `around`, nearest first, until nothing reachable is left. Drops in the air get a moment to land.
/// </summary>
internal sealed class LootTask(Vector2 around, float radius) : Step
{
    private int wait;

    public override void Start(Player p) { }

    public override void Control(Player p)
    {
        Tick++;
        if (++wait < 120)
        {
            Brake(p);
            return;
        }
        var types = new HashSet<int>();
        for (int i = 0; i < Main.maxItems; i++)
        {
            Item it = Main.item[i];
            // No blocks or torches left about the arena: not worth a walk (vid_debug_s308 k_loot: 129 s of pillars after them).
            if (it.active && !it.IsAir && it.createTile < 0 && Vector2.Distance(it.Center, around) < radius * 16f) types.Add(it.type);
        }
        if (types.Count == 0 || !Collect(p, types, around, radius)) Result = "success";
    }

    public override object Detail => new { around = new[] { (int)(around.X / 16), (int)(around.Y / 16) }, radius };
}

/// <summary>
/// Cuts plants that drop an item (Vile / Vicious Mushrooms on corrupt / crimson grass, surface Mushrooms) with the pickaxe swing
/// and picks the drop up, nearest reachable first, until `count` are held.
/// `mow`: cuts `count` plants of the item's plant tile whatever they are, so the grass under them grows new ones
/// (WorldGen.UpdateWorld_GrassGrowth: a surface tile is updated about every 140 s, a plant takes one in two times,
/// and 1 in 50, else 1 in 40, of the new evil plants are the mushroom, PlaceTile): a fresh world can have one
/// Vicious Mushroom in all its crimson (cr2_boc: 0/8 branches found six).
/// </summary>
internal sealed class PlantTask(int item, int count, bool mow = false) : Step
{
    /// <summary>Plant tiles that drop the item when cut (WorldGen.KillTile_GetItemDrops): tile type and frameX.</summary>
    private static readonly Dictionary<int, (int tile, int frameX)[]> Sources = new()
    {
        [ItemID.VileMushroom] = [(TileID.CorruptPlants, 144)],
        [ItemID.ViciousMushroom] = [(TileID.CrimsonPlants, 270)],
        [ItemID.Mushroom] = [(TileID.Plants, 144), (TileID.HallowedPlants, 144)],
        // Herbs: mature or blooming, the frame column is the herb (WorldGen.KillTile_GetItemDrops, 313 + style).
        [ItemID.Daybloom] = [(TileID.MatureHerbs, 0), (TileID.BloomingHerbs, 0)],
        [ItemID.Blinkroot] = [(TileID.MatureHerbs, 36), (TileID.BloomingHerbs, 36)],
        [ItemID.Waterleaf] = [(TileID.MatureHerbs, 72), (TileID.BloomingHerbs, 72)],
        [ItemID.Fireblossom] = [(TileID.MatureHerbs, 90), (TileID.BloomingHerbs, 90)],
        // A grown pumpkin (2x2 tile 254, frameX 36 * stage, stage 4 = 144 and its right half 162) drops 5-10
        // Pumpkins to a pickaxe (WorldGen.KillTile_GetItemDrops); stage 3 only 2-5. The pumpkin set takes 90.
        [ItemID.Pumpkin] = [(TileID.Pumpkins, 144), (TileID.Pumpkins, 162)],
        // Cobwebs (tileCut, any frame; -1 = every frame) for Silk (7 at a Loom): the hell house's bed takes 5 Silk.
        [ItemID.Cobweb] = [(TileID.Cobweb, -1)],
    };

    private enum Phase { Select, Approach, Cut, Collect }
    private Phase phase;
    private Point plant;
    private int phaseTicks, cut, seen;
    private readonly HashSet<Point> skip = [];

    public override void Start(Player p)
    {
        if (!Sources.ContainsKey(item)) Result = $"fail: no plant source known for {Bag.Name(item)}";
        // Fireblossoms grow in the underworld: a pilot up top goes down the hellevator first.
        else if (item == ItemID.Fireblossom && Bag.Count(p, item) < count && p.position.Y / 16f < Main.UnderworldLayer - 40) Result = "fail: not in the underworld";
    }

    private bool IsPlant(int x, int y)
    {
        Tile t = Main.tile[x, y];
        return t.HasTile && Sources[item].Any(s => s.tile == t.TileType && (mow || s.frameX < 0 || s.frameX == t.TileFrameX));
    }

    private Point? Nearest(Player p)
    {
        Point at = Navigator.NodeOf(p);
        Point? best = null;
        float bestD = float.MaxValue;
        seen = 0;
        // Fireblossom grows in the underworld: the whole map for it, else the surface.
        // Cobwebs hang in the caves (cabins, spider nests): down into the cavern layer.
        int y1 = item == ItemID.Fireblossom ? Main.maxTilesY - 20 : item == ItemID.Cobweb ? (int)Main.rockLayer + 150 : (int)Main.worldSurface + 20;
        for (int x = 45; x < Main.maxTilesX - 45; x++)
        for (int y = 40; y < y1; y++)
        {
            if (!IsPlant(x, y)) continue;
            seen++;
            if (skip.Contains(new Point(x, y))) continue;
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
        if (mow ? cut >= count : Bag.Count(p, item) >= count)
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
                    Result = mow && cut > 0 ? "success" : $"fail: no reachable {Bag.Name(item)} ({(mow ? cut : Bag.Count(p, item))}/{count})";
                    return;
                }
                plant = t.Value;
                Nav.SetGoal(new ReachGoal([plant], Navigator.PickBoost(p)));
                Set(Phase.Approach);
                break;
            }
            case Phase.Approach:
                if (!IsPlant(plant.X, plant.Y))
                {
                    Set(Phase.Select);
                    break;
                }
                if (Nav.Arrived || Navigator.Grounded(p) && Navigator.InReach(p, plant, Navigator.PickBoost(p)))
                {
                    Set(Phase.Cut);
                    break;
                }
                Nav.Control(p);
                if (Nav.Failure != null || phaseTicks > 3600)
                {
                    skip.Add(plant);
                    Set(Phase.Select);
                }
                break;
            case Phase.Cut:
                if (!IsPlant(plant.X, plant.Y))
                {
                    cut++;
                    // Mowing: only a mushroom among them is worth the walk to its drop.
                    bool drop = !mow || Main.item.Any(it => it.active && it.type == item && Vector2.Distance(it.Center, new Vector2(plant.X * 16 + 8, plant.Y * 16 + 8)) < 48f);
                    Set(drop ? Phase.Collect : Phase.Select);
                    break;
                }
                if (phaseTicks > 300 || !Navigator.InReach(p, plant, Navigator.PickBoost(p)))
                {
                    skip.Add(plant);
                    Set(Phase.Select);
                    break;
                }
                Brake(p);
                UseAt(p, Kit.PickSlot, plant);
                break;
            case Phase.Collect:
                if (phaseTicks < 20) break;
                // The herb and, from a blooming one, its 1-3 seeds (WorldGen.KillTile_GetItemDrops).
                int seed = SeedOf(item);
                if (!Collect(p, seed > 0 ? [item, seed] : [item], new Vector2(plant.X * 16 + 8, plant.Y * 16 + 8), 8f) || phaseTicks > 600) Set(Phase.Select);
                break;
        }
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
    }

    public override bool UsesItem => phase == Phase.Cut;
    public override object Detail => new { item = Bag.Name(item), mow, cut, skipped = skip.Count, in_world = seen };

    /// <summary>Seeds of a herb (Daybloom 313 -> 307 ... Fireblossom 318 -> 312, Shiverthorn), else -1.</summary>
    public static int SeedOf(int herb) => herb >= ItemID.Daybloom && herb <= ItemID.Fireblossom ? herb - 6
        : herb == ItemID.Shiverthorn ? ItemID.ShiverthornSeeds : -1;
}

/// <summary>
/// Smashes Shadow Orbs / Crimson Hearts with a hammer (any hammer: tile 31 is Main.tileHammer and takes the
/// hammer's power, Player.ItemCheck_UseMiningTools), nearest reachable first, and picks up what each drops
/// (WorldGen.CheckOrb: The Undertaker with musket balls, the Crimson Rod, the Panic Necklace...). Every third one
/// smashed in the world summons the evil boss on the nearest player (WorldGen.shadowOrbCount, kept in the world
/// file): the step ends when the boss is there, and the fight segment follows where the pilot stands. Before the
/// blow that brings it, the pilot rests to most of its life (two minutes at most). The Bloody Spine's six Vicious
/// Mushrooms can take hours on a world with little crimson grass (cr2_boc: one in the whole world at the start).
/// </summary>
internal sealed class OrbTask(int count) : Step
{
    private enum Phase { Select, Approach, Smash, Collect }
    private Phase phase;
    private Point orb;
    private int phaseTicks, smashed, rested;
    private readonly HashSet<Point> skip = [];
    private readonly HashSet<int> drops = [];

    private static int HammerSlot(Player p)
    {
        int best = -1;
        for (int i = 0; i < 50; i++)
            if (p.inventory[i].hammer > 0 && (best < 0 || p.inventory[i].hammer > p.inventory[best].hammer)) best = i;
        return best;
    }

    private static bool IsOrb(Point o) => Main.tile[o.X, o.Y].HasTile && Main.tile[o.X, o.Y].TileType == TileID.ShadowOrbs;

    private static bool BossHere() => NPC.AnyNPCs(NPCID.BrainofCthulhu) || NPC.AnyNPCs(NPCID.EaterofWorldsHead);

    public override void Start(Player p)
    {
        if (HammerSlot(p) < 0) Result = "fail: no hammer";
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        if (BossHere())
        {
            Result = "success";
            return;
        }
        switch (phase)
        {
            case Phase.Select:
            {
                if (smashed >= count)
                {
                    Result = $"fail: {smashed} smashed, no boss";
                    return;
                }
                Point at = Navigator.NodeOf(p);
                Point? best = null;
                float bestD = float.MaxValue;
                foreach (Point o in ProbeTask.OrbTiles())
                {
                    if (skip.Contains(o)) continue;
                    float d = Resources.TravelEstimate(at, o);
                    if (d < bestD) { bestD = d; best = o; }
                }
                if (best == null)
                {
                    Result = $"fail: no reachable orb ({smashed} smashed)";
                    return;
                }
                orb = best.Value;
                Nav.SetGoal(new ReachGoal([orb, new Point(orb.X + 1, orb.Y), new Point(orb.X, orb.Y + 1), new Point(orb.X + 1, orb.Y + 1)]));
                Set(Phase.Approach);
                break;
            }
            case Phase.Approach:
                if (!IsOrb(orb))
                {
                    Set(Phase.Select);
                    break;
                }
                if (Nav.Arrived || Navigator.Grounded(p) && Navigator.InReach(p, orb))
                {
                    Set(Phase.Smash);
                    break;
                }
                Nav.Control(p);
                // Hearts are 200-350 rows down the chasm: ten minutes before giving one up for the next.
                if (Nav.Failure != null || phaseTicks > 36000)
                {
                    skip.Add(orb);
                    Set(Phase.Select);
                }
                break;
            case Phase.Smash:
            {
                if (!IsOrb(orb))
                {
                    smashed++;
                    drops.Clear();
                    Set(Phase.Collect);
                    break;
                }
                if (phaseTicks > 900 + rested || !Navigator.InReach(p, orb))
                {
                    skip.Add(orb);
                    Set(Phase.Select);
                    break;
                }
                Brake(p);
                // The boss comes with this one: into it with most of the life.
                if (WorldGen.shadowOrbCount == 2 && p.statLife < p.statLifeMax2 * 0.85f && rested < 7200)
                {
                    rested++;
                    if (p.potionDelay <= 0 && p.itemAnimation == 0) p.QuickHeal();
                    break;
                }
                int slot = HammerSlot(p);
                if (slot < 0)
                {
                    Result = "fail: hammer gone";
                    return;
                }
                UseAt(p, slot, orb);
                break;
            }
            case Phase.Collect:
            {
                Vector2 c = new(orb.X * 16 + 16, orb.Y * 16 + 16);
                if (phaseTicks < 10)
                {
                    foreach (Item it in Main.item)
                        if (it.active && Vector2.Distance(it.Center, c) < 64f) drops.Add(it.type);
                    break;
                }
                if (drops.Count == 0 || !Collect(p, drops, c, 8f) || phaseTicks > 600) Set(Phase.Select);
                break;
            }
        }
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
    }

    public override bool UsesItem => phase == Phase.Smash;
    public override object Detail => new { smashed, skipped = skip.Count, world_count = WorldGen.shadowOrbCount, rested_s = rested / 60, at = new[] { orb.X, orb.Y } };
}

/// <summary>
/// Plants the carried seeds on open grass within `radius` tiles of the start (the item's own placement code
/// decides what takes): an immature herb matures in a few days of random tile updates (WorldGen.GrowAlch,
/// 1 in 50), and the herb step harvests it later.
/// </summary>
internal sealed class SowTask(int seed, int radius) : Step
{
    private readonly List<Point> spots = [];
    private readonly HashSet<Point> skip = [];
    private Point target = new(-1, -1);
    private int planted, tries;

    public override void Start(Player p)
    {
        Point at = Navigator.NodeOf(p);
        for (int x = at.X - radius; x <= at.X + radius; x++)
        for (int y = at.Y - 20; y <= at.Y + 20; y++)
        {
            if (!WorldGen.InWorld(x, y, 10)) continue;
            Tile t = Main.tile[x, y], under = Main.tile[x, y + 1];
            if (t.HasTile || t.LiquidAmount > 0 || t.WallType > 0) continue;
            if (!under.HasTile || under.TileType is not (TileID.Grass or TileID.HallowedGrass) || under.Slope != SlopeType.Solid || under.IsHalfBlock) continue;
            if (Main.tile[x, y - 1].HasTile) continue;
            spots.Add(new Point(x, y));
        }
        spots.Sort((a, b) => (Math.Abs(a.X - at.X) + Math.Abs(a.Y - at.Y)).CompareTo(Math.Abs(b.X - at.X) + Math.Abs(b.Y - at.Y)));
        if (Bag.Count(p, seed) == 0) Result = "fail: no seeds";
        else if (spots.Count == 0) Result = "fail: no open grass";
    }

    public override void Control(Player p)
    {
        Tick++;
        int slot = Bag.Find(p, it => it.type == seed);
        if (slot < 0)
        {
            Result = planted > 0 ? "success" : "fail: seeds gone";
            return;
        }
        if (target.X < 0 || skip.Contains(target) || Main.tile[target.X, target.Y].HasTile)
        {
            if (target.X >= 0 && Main.tile[target.X, target.Y].HasTile && Main.tile[target.X, target.Y].TileType == TileID.ImmatureHerbs) planted++;
            target = spots.FirstOrDefault(c => !skip.Contains(c) && !Main.tile[c.X, c.Y].HasTile, new Point(-1, -1));
            tries = 0;
            if (target.X < 0)
            {
                Result = planted > 0 ? "success" : "fail: nothing took";
                return;
            }
            Nav.SetGoal(new BoxGoal(target.X - 3, target.Y - 4, target.X + 2, target.Y));
        }
        if (Navigator.Grounded(p) && Navigator.InReach(p, target))
        {
            Brake(p);
            UseAt(p, slot, target);
            if (++tries > 60) skip.Add(target);
            return;
        }
        Nav.Control(p);
        if (Nav.Failure != null || ++tries > 1200) skip.Add(target);
    }

    public override bool UsesItem => true;
    public override object Detail => new { seed = Bag.Name(seed), planted, spots = spots.Count, skipped = skip.Count };
}

/// <summary>
/// Digs plain blocks out of the ground near the pilot until `count` of the item are held: dirt (from dirt
/// or grass, within 15 rows) or stone (down to 90 rows: caves, or under the dirt layer), exposed tiles
/// first (open air beside them, no liquid), each mined from where the pickaxe reaches it, drops picked up.
/// </summary>
internal sealed class DigTask(int item, int count) : Step
{
    private enum Phase { Select, Approach, Mine, Collect }
    private Phase phase;
    private Point tile;
    private int phaseTicks, mined;
    private readonly HashSet<Point> skip = [];

    private bool Wanted(int x, int y)
    {
        Tile t = Main.tile[x, y];
        if (!t.HasTile || t.IsActuated) return false;
        // The tile the item places (Sand for SandBlock: until f4b every item but stone dug dirt, so x_sand and d_sand
        // timed out on every run with no sand and the potions' Sand was granted); dirt also from grass.
        int tileType = ContentSamples.ItemsByType[item].createTile;
        bool ok = item == ItemID.DirtBlock ? t.TileType is TileID.Dirt or TileID.Grass : tileType >= 0 && t.TileType == tileType;
        if (!ok) return false;
        // Exposed: open air on a side (no liquid next to it), so mining it never opens a pocket of water
        // onto the pilot; not holding up furniture or a tree.
        Tile a = Main.tile[x, y - 1];
        if (a.HasTile && (Main.tileFrameImportant[a.TileType] || Main.tileAxe[a.TileType])) return false;
        bool open = false;
        foreach ((int dx, int dy) in new[] { (0, -1), (1, 0), (-1, 0), (0, 1) })
        {
            Tile n = Main.tile[x + dx, y + dy];
            if (n.LiquidAmount > 0) return false;
            open |= !Navigator.SolidTile(x + dx, y + dy);
        }
        return open;
    }

    private Point? Nearest(Player p)
    {
        Point at = Navigator.NodeOf(p);
        Point? best = null;
        float bestD = float.MaxValue;
        // Dirt lies at hand; stone may be down a cave or the first layer under the dirt.
        int down = item == ItemID.StoneBlock ? 90 : 15;
        for (int x = Math.Max(45, at.X - 150); x < Math.Min(Main.maxTilesX - 45, at.X + 150); x++)
        for (int y = Math.Max(40, at.Y - 15); y < Math.Min(Main.UnderworldLayer, at.Y + down); y++)
        {
            if (!Wanted(x, y) || skip.Contains(new Point(x, y))) continue;
            // Not the floor the pilot stands on (columns under the body).
            if (y == at.Y + 2 && x >= at.X && x <= at.X + 1) continue;
            float d = Math.Abs(x - at.X - 1) * 2f + Math.Abs(y - at.Y) * 6f;
            if (d < bestD)
            {
                bestD = d;
                best = new Point(x, y);
            }
        }
        return best;
    }

    public override void Start(Player p) { }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        if (Bag.Count(p, item) >= count)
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
                    Result = $"fail: no {Bag.Name(item)} to dig ({Bag.Count(p, item)}/{count})";
                    return;
                }
                tile = t.Value;
                if (Navigator.Grounded(p) && Navigator.InReach(p, tile, Navigator.PickBoost(p))) Set(Phase.Mine);
                else
                {
                    Nav.SetGoal(new ReachGoal([tile], Navigator.PickBoost(p)));
                    Set(Phase.Approach);
                }
                break;
            }
            case Phase.Approach:
                if (Nav.Arrived || Navigator.Grounded(p) && Navigator.InReach(p, tile, Navigator.PickBoost(p)))
                {
                    Set(Phase.Mine);
                    break;
                }
                Nav.Control(p);
                if (Nav.Failure != null || phaseTicks > 1200)
                {
                    skip.Add(tile);
                    Set(Phase.Select);
                }
                break;
            case Phase.Mine:
                if (!Main.tile[tile.X, tile.Y].HasTile)
                {
                    mined++;
                    Set(Phase.Collect);
                    break;
                }
                if (phaseTicks > 300 || !Navigator.InReach(p, tile, Navigator.PickBoost(p)))
                {
                    skip.Add(tile);
                    Set(Phase.Select);
                    break;
                }
                Brake(p);
                UseAt(p, Kit.PickSlot, tile);
                break;
            case Phase.Collect:
                // Blocks fly to the pilot when near; fetch the ones that fell away.
                if (phaseTicks < 10) break;
                if (!Collect(p, [item], new Vector2(tile.X * 16 + 8, tile.Y * 16 + 8), 6f) || phaseTicks > 240) Set(Phase.Select);
                break;
        }
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
    }

    public override bool UsesItem => phase == Phase.Mine;
    public override object Detail => new { item = Bag.Name(item), mined, skipped = skip.Count };
}

/// <summary>
/// To the edge of the nearest pond or lake (water within the player's crafting reach, Player.AdjTiles sets
/// adjWater), for recipes that need water at hand (Bottled Water).
/// </summary>
internal sealed class WaterTask : Step
{
    private Point water;

    public override void Start(Player p)
    {
        Point at = Navigator.NodeOf(p);
        Point? best = null;
        float bestD = float.MaxValue;
        for (int x = Math.Max(45, at.X - 500); x < Math.Min(Main.maxTilesX - 45, at.X + 500); x++)
        for (int y = 60; y < (int)Main.rockLayer; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.LiquidAmount < 200 || t.LiquidType != LiquidID.Water || t.HasTile && Main.tileSolid[t.TileType]) continue;
            // The surface of a body of water with ground beside it.
            if (Main.tile[x, y - 1].LiquidAmount > 0) continue;
            float d = Resources.TravelEstimate(at, new Point(x, y));
            if (d < bestD)
            {
                bestD = d;
                best = new Point(x, y);
            }
        }
        if (best == null) Result = "fail: no water within 500 tiles";
        else
        {
            water = best.Value;
            Nav.SetGoal(new BoxGoal(water.X - 4, water.Y - 4, water.X + 2, water.Y));
        }
    }

    private static bool NearWater(Player p)
    {
        int cx = (int)(p.Center.X / 16f), cy = (int)(p.Center.Y / 16f);
        for (int x = cx - 4; x <= cx + 4; x++)
        for (int y = cy - 3; y <= cy + 3; y++)
            if (Main.tile[x, y].LiquidAmount > 0 && Main.tile[x, y].LiquidType == LiquidID.Water) return true;
        return false;
    }

    public override void Control(Player p)
    {
        Tick++;
        if (Navigator.Grounded(p) && NearWater(p) && !p.wet)
        {
            Result = "success";
            return;
        }
        Nav.Control(p);
        if (Nav.Failure != null || Tick > 7200) Result = "fail: cannot get to the water at " + water + ": " + (Nav.Failure ?? "timeout");
    }

    public override object Detail => new { water = new[] { water.X, water.Y } };
}
