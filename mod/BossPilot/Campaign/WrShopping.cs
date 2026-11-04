using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.UI;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>Coins held, the way the shop counts them (Utils.CoinsCount over the inventory, coin and ammo slots).</summary>
internal static class Purse
{
    public static long Copper(Player p) => Utils.CoinsCount(out _, p.inventory);

    public static string Text(long copper) =>
        copper < 0 ? "-" + Text(-copper) : $"{copper / 10000}g {copper / 100 % 100}s {copper % 100}c";

    /// <summary>
    /// What the bag would fetch at a shop (Item.value / 5 per item: Player.SellItem) for the items <see cref="Junk"/>
    /// names; the biggest stacks by value.
    /// </summary>
    public static (long total, List<object> top) Sellable(Player p)
    {
        HashSet<int> junk = Junk(p);
        var rows = new List<(string name, long value)>();
        for (int i = 0; i < 50; i++)
        {
            Item it = p.inventory[i];
            if (it.IsAir || !junk.Contains(it.type)) continue;
            rows.Add((Bag.Name(it.type) + (it.stack > 1 ? " x" + it.stack : ""), (long)it.value / 5 * it.stack));
        }
        return (rows.Sum(r => r.value), rows.OrderByDescending(r => r.value).Take(8).Select(r => (object)new { item = r.name, sells_for = Text(r.value) }).ToList());
    }

    /// <summary>What an item stack fetches at a shop (Player.SellItem: Item.value / 5; coins at face value).</summary>
    public static long Value(Item it) => it == null || it.IsAir ? 0 : (long)it.value / 5 * it.stack;

    /// <summary>The whole bag at shop prices, coins included (the audit's running total).</summary>
    public static long BagValue(Player p) => p.inventory.Take(58).Sum(Value);

    /// <summary>The metals of the ore bow and helmet (k_bow, k_helmet), best first, with their bar and ore.</summary>
    private static readonly (int bar, int ore, int bow, int helmet)[] Metals =
    [
        (ItemID.PlatinumBar, ItemID.PlatinumOre, ItemID.PlatinumBow, ItemID.PlatinumHelmet), (ItemID.GoldBar, ItemID.GoldOre, ItemID.GoldBow, ItemID.GoldHelmet),
        (ItemID.TungstenBar, ItemID.TungstenOre, ItemID.TungstenBow, ItemID.TungstenHelmet), (ItemID.SilverBar, ItemID.SilverOre, ItemID.SilverBow, ItemID.SilverHelmet),
        (ItemID.LeadBar, ItemID.LeadOre, ItemID.LeadBow, ItemID.LeadHelmet), (ItemID.IronBar, ItemID.IronOre, ItemID.IronBow, ItemID.IronHelmet),
    ];

    private static readonly HashSet<int> MetalItems = [.. Metals.SelectMany(m => new[] { m.bar, m.ore }),
        ItemID.CopperBar, ItemID.TinBar, ItemID.CopperOre, ItemID.TinOre];

    /// <summary>
    /// Bars and ores with a route use: Iron/Lead bars and ores (the hell house's anvil and bucket, hl_ore; the ore bow's
    /// fallback, k_bow_ore), and the best metal the bag holds enough bars of for the bow and the helmet still to craft
    /// (bars and its ore). Every other bar and ore sells (the whole stack).
    /// </summary>
    private static HashSet<int> MetalsKept(Player p)
    {
        var keep = new HashSet<int> { ItemID.IronBar, ItemID.LeadBar, ItemID.IronOre, ItemID.LeadOre };
        foreach (var m in Metals)
        {
            int need = 0;
            foreach (int item in new[] { m.bow, m.helmet })
                if (Bag.Owned(p, item) == 0)
                    need += CraftPlan.RecipesFor(item).Select(r => r.requiredItem.Where(i => i.type == m.bar).Sum(i => i.stack)).DefaultIfEmpty(0).Min();
            if (Bag.Owned(p, m.bar) >= need && need > 0)
            {
                keep.Add(m.bar);
                keep.Add(m.ore);
                break;
            }
        }
        return keep;
    }

    /// <summary>
    /// Item types a runner sells before the dynamite: everything in the bag without a route use (value 50 c and up;
    /// the whole stack). Kept, with the use:
    ///   coins; the kit's sword, bow, pickaxe and axe and any pickaxe/axe/hammer (digging, chopping);
    ///   the route's named items and their ingredients (Bag.RouteItems: crafts, hunts, the house's furniture, Cobweb, Gel,
    ///   Mushrooms, Sand, Wood, Stone) except bars and ores, which go by MetalsKept;
    ///   explosives (the Demolitionist's spawn, the hellevator, Skeletron and the Wall of Flesh);
    ///   grappling hooks (the navigator's hook); healing potions (Combat.Drink) and the buff potions BuffTask drinks before
    ///   Skeletron; Recall Potions and mirrors (HomeTask.RecallSlot); arrows (the bow);
    ///   blocks, platforms, torches and rope (bridges, pillars, light; Bag.RefillBlocks).
    /// Sold: accessories still in the bag after the equip steps (Bag.Equip wears the useful ones: a spare Sand Boots or
    /// Cloud in a Bottle is not worn, so it goes), armor in the bag, other weapons, tools such as the Mystic Coil Snake and
    /// Magic Conch, the Encumbering Stone, other potions, bullets, statues and other furniture, spare bars and ores,
    /// gems, fishing gear, goodie bags and other loot.
    /// </summary>
    public static HashSet<int> Junk(Player p)
    {
        var keep = new HashSet<int> { p.inventory[Kit.WeaponSlot].type, p.inventory[Kit.BowSlot].type, p.inventory[Kit.PickSlot].type, p.inventory[Bag.AxeSlot].type,
            ItemID.RecallPotion, ItemID.MagicMirror, ItemID.IceMirror, ItemID.CellPhone };
        keep.UnionWith(BuffTask.Potions);
        // The hell house's pieces made on the surface (flag hell_kit_surface): x_grenades sold the Bed and the Chair on most
        // f13 runs, and the bed was crafted again in hell (Cobweb short).
        if (HellHouseTask.KitOnSurface) keep.UnionWith([ItemID.Bed, ItemID.WoodenChair, ItemID.WorkBench, ItemID.WoodenDoor, ItemID.DirtWall]);
        HashSet<int> metals = MetalsKept(p);
        // The best bow wherever it sits (wh_s47_2: a k_grenades re-buy after a lost Skeletron sold the Lead Bow, out of
        // its slot then, for 2 s; every later fight there started without a bow and lost).
        if (Enumerable.Range(0, 50).Select(i => p.inventory[i]).Where(it => !it.IsAir && it.useAmmo == AmmoID.Arrow).MaxBy(it => it.damage) is Item bow)
            keep.Add(bow.type);
        var junk = new HashSet<int>();
        for (int i = 0; i < 50; i++)
        {
            Item it = p.inventory[i];
            if (it.IsAir || it.IsACoin || it.value < 50 || it.favorited || keep.Contains(it.type)) continue;
            if (MetalItems.Contains(it.type))
            {
                if (!metals.Contains(it.type)) junk.Add(it.type);
                continue;
            }
            if (Bag.RouteItems.Contains(it.type) || ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn[it.type] || it.pick > 0 || it.axe > 0 || it.hammer > 0) continue;
            if (it.shoot > 0 && Main.projHook[it.shoot] || it.healLife > 0 || it.ammo == AmmoID.Arrow) continue;
            if (it.createTile >= 0 && (Main.tileSolid[it.createTile] || TileID.Sets.Platforms[it.createTile] || it.createTile is TileID.Torches or TileID.Rope)) continue;
            junk.Add(it.type);
        }
        return junk;
    }
}

/// <summary>
/// Opens chests one after another with the owner's navigator (ChestTask's walk-reach-open-Loot All), the
/// nearest first by travel estimate times a per-chest weight; `pick` filters and weights (null = skip).
/// </summary>
internal sealed class ChestCrawl(Navigator nav, Func<int, Chest, float?> pick, bool unlock = false)
{
    private static readonly System.Reflection.MethodInfo TileUse = typeof(Player).GetMethod("TileInteractionsUse",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, [typeof(int), typeof(int)], null);

    /// <summary>The right click on a tile as the game runs it (headless the click does not reach TileInteractionsUse).</summary>
    private static bool Interact(Player p, int x, int y)
    {
        if (TileUse == null) return false;
        // Its first check (f24_s47_4/6: 2700 s standing at the chest, the call returning at once): SetControls-time flag of a real click.
        p.tileInteractAttempted = true;
        TileUse.Invoke(p, [x, y]);
        return true;
    }

    /// <summary>A locked Gold Chest the bag holds a Golden Key for (dungeon_loot): unlocked as the right click does.</summary>
    public static bool KeyOpens(Player p, int x, int y) =>
        Main.tile[x, y].TileType == TileID.Containers && Main.tile[x, y].TileFrameX / 36 == 2 && Bag.Count(p, ItemID.GoldenKey) > 0;

    public readonly List<object> Log = [];
    public readonly List<string> Accessories = [];
    public int Opened, Skipped;
    /// <summary>Chests the filter takes that are empty already: looted before a reload's checkpoint.</summary>
    public int Looted;
    public int Chest = -1;
    /// <summary>Shop value (Purse.Value) of everything looted so far.</summary>
    public long Value;
    private readonly HashSet<int> done = [];
    private int openTicks, reachTicks, stuckTicks;
    private float bestDist;

    /// <summary>Picks the next chest; false when none is left.</summary>
    public bool Next(Player p)
    {
        Point at = Navigator.NodeOf(p);
        Chest = -1;
        float best = float.MaxValue;
        int all = 0, tried = 0, shut = 0, empty = 0, unpicked = 0;
        for (int i = 0; i < Main.maxChests; i++)
        {
            Chest c = Main.chest[i];
            if (c == null) continue;
            all++;
            if (done.Contains(i))
            {
                tried++;
                continue;
            }
            Tile t = Main.tile[c.x, c.y];
            if (!t.HasTile || !TileID.Sets.BasicChest[t.TileType] || Terraria.Chest.IsLocked(c.x, c.y) && !(unlock && KeyOpens(p, c.x, c.y)))
            {
                shut++;
                continue;
            }
            if (pick(i, c) is not float w)
            {
                unpicked++;
                continue;
            }
            if (!c.item.Any(it => it != null && !it.IsAir))
            {
                empty++;
                continue;
            }
            float d = Resources.TravelEstimate(at, new Point(c.x, c.y)) * w;
            if (d < best)
            {
                best = d;
                Chest = i;
            }
        }
        Looted = empty;
        if (Chest < 0)
        {
            nav.Log?.Invoke($"no chest: {all} chests, {tried} tried, {shut} locked or not a chest, {empty} empty, {unpicked} filtered out");
            return false;
        }
        Chest ch = Main.chest[Chest];
        nav.Log?.Invoke($"chest {Chest} at {ch.x},{ch.y}: target (weighted estimate {best:F0})");
        nav.SetGoal(new SurfaceFirst(new ReachGoal([new Point(ch.x, ch.y), new Point(ch.x + 1, ch.y), new Point(ch.x, ch.y + 1), new Point(ch.x + 1, ch.y + 1)]), ch.x - 4, ch.x + 5));
        openTicks = reachTicks = stuckTicks = 0;
        bestDist = float.MaxValue;
        return true;
    }

    /// <summary>The chests given up so far count as untried again (the start was the problem, not the chests).</summary>
    public void Forgive()
    {
        done.ExceptWith(given);
        given.Clear();
        Skipped = 0;
    }

    private readonly HashSet<int> given = [];

    /// <summary>Back onto the current chest after a detour (its timers keep running).</summary>
    public void Resume()
    {
        if (Chest < 0) return;
        Chest ch = Main.chest[Chest];
        nav.SetGoal(new SurfaceFirst(new ReachGoal([new Point(ch.x, ch.y), new Point(ch.x + 1, ch.y), new Point(ch.x, ch.y + 1), new Point(ch.x + 1, ch.y + 1)]), ch.x - 4, ch.x + 5));
    }

    /// <summary>Ticks with no gain of 3 tiles toward the chest before it is given up (wrn6/wrn7_s55: a fixed 130 s per
    /// chest ran out on the 1000-tile walk to the first one, then on the digs to the next ones).</summary>
    public const int NoProgress = 30 * 60;

    /// <summary>One tick toward the current chest; true when it was looted or given up this tick.</summary>
    public bool Step(Player p, int reachBudget, double t)
    {
        Chest c = Main.chest[Chest];
        if (!nav.Arrived)
        {
            nav.Control(p);
            reachTicks++;
            float d = Vector2.Distance(p.Center / 16f, new Vector2(c.x + 1, c.y + 1));
            if (d < bestDist - 3f)
            {
                bestDist = d;
                stuckTicks = 0;
            }
            if (nav.Failure != null || ++stuckTicks > NoProgress || reachTicks > reachBudget)
            {
                string why = nav.Failure != null ? "unreachable: " + nav.Failure : stuckTicks > NoProgress ? $"no progress for {NoProgress / 60} s at {d:F0} tiles"
                    : $"not reached in {reachBudget / 60} s";
                Log.Add(new { chest = Chest, at = new[] { c.x, c.y }, t = Math.Round(t, 1), result = why });
                nav.Log?.Invoke($"chest {Chest}: skipped, {why}");
                done.Add(Chest);
                given.Add(Chest);
                Skipped++;
                return true;
            }
            return false;
        }
        // In reach: a right click (TileInteractionsUse), else the same state change directly.
        openTicks++;
        // Locked (dungeon_loot): the Golden Key's use (Player.TileInteractionsUse: Chest.Unlock, then one key spent).
        if (unlock && Terraria.Chest.IsLocked(c.x, c.y))
        {
            Navigator.Aim(new Point(c.x, c.y));
            int key = Bag.Find(p, it => it.type == ItemID.GoldenKey);
            // The game's own right click (Player.TileInteractionsUse: Chest.Unlock, then the key consumed by the game: f23_s47_9's
            // cheat audit counted the key spent here by hand, "Item.stack @ ChestCrawl.Step").
            if (openTicks > 20 && key >= 0 && Interact(p, c.x, c.y) && !Terraria.Chest.IsLocked(c.x, c.y))
            {
                nav.Log?.Invoke($"chest {Chest} at {c.x},{c.y}: unlocked, {Bag.Count(p, ItemID.GoldenKey)} keys left");
                openTicks = 0;
            }
            else if (key < 0 || openTicks > 300)
            {
                if (key >= 0) Log.Add(new { chest = Chest, at = new[] { c.x, c.y }, t = Math.Round(t, 1), result = "the key would not turn" });
                done.Add(Chest);
                return true;
            }
            return false;
        }
        if (p.chest != Chest)
        {
            if (p.velocity.X > 0.3f) p.controlLeft = true;
            else if (p.velocity.X < -0.3f) p.controlRight = true;
            Navigator.Aim(new Point(c.x, c.y));
            p.controlUseTile = openTicks % 2 == 1;
            if (openTicks > 30) p.OpenChest(c.x, c.y, Chest);
            return false;
        }
        long before = Purse.Copper(p), value = c.item.Sum(Purse.Value);
        Value += value;
        var items = c.item.Where(it => it != null && !it.IsAir).Select(it => it.stack > 1 ? $"{Bag.Name(it.type)} x{it.stack}" : Bag.Name(it.type)).ToList();
        foreach (Item it in c.item)
            if (it != null && !it.IsAir && it.accessory) Accessories.Add(Bag.Name(it.type));
        Tile tile = Main.tile[c.x, c.y];
        ChestUI.LootAll();
        p.chest = -1;
        Main.playerInventory = false;
        done.Add(Chest);
        Opened++;
        Log.Add(new
        {
            chest = Chest, at = new[] { c.x, c.y }, style = tile.TileFrameX / 36, t = Math.Round(t, 1), coins = Purse.Text(Purse.Copper(p) - before), items,
            sells = Purse.Text(value),
            // For the money curve: the purse and what the bag would sell for (Purse.Junk) after this chest, in copper.
            purse = Purse.Copper(p), sellable = Purse.Sellable(p).total,
        });
        nav.Log?.Invoke($"chest {Chest} at {c.x},{c.y}: {string.Join(", ", items)}");
        return true;
    }
}

/// <summary>
/// The WR's jungle leg (video 3:30-5:30): from home into the jungle, opening chests (surface and underground
/// jungle; Ivy and Rich Mahogany chests, shrines included, weighted nearer since they hold the jungle's
/// accessories) until the time budget runs out, `count` chests are open or every `target` item is held; then
/// the accessories go on, mobility first. Coins and everything else in the chests come along (Loot All).
/// </summary>
internal sealed class JungleAccessoriesTask(double budgetSeconds, int maxChests, Dictionary<int, int> target, int maxDepth = 40, bool anyBiome = false, bool gate = false, long valueTarget = 0) : Step
{
    // The evil jungle grasses too: the crimson spreads over the jungle's edge as the run goes on, and a border chest
    // dropped under the one-in-five share between attempts (jg6_s34_1: chest 128 the target at 288 s, filtered out after
    // a reload at 366 s, "fail: no jungle chest" twice).
    private static readonly int[] JungleTiles = [TileID.JungleGrass, TileID.CrimsonJungleGrass, TileID.CorruptJungleGrass, TileID.Mud, TileID.Hive,
        TileID.RichMahogany, TileID.LivingMahogany, TileID.LivingMahoganyLeaves];
    private ChestCrawl crawl;
    /// <summary>The chest the crawl is walking to (a chest detour leaves it alone).</summary>
    public int TargetChest => crawl?.Chest ?? -1;
    private long coins0;
    private string why;
    private readonly Arrivals arrivals = new();
    private List<string> equipped = [], bagOnly = [];

    /// <summary>
    /// Mobility accessories in the order they go on (Bag.Equip's order otherwise): running, then extra jumps,
    /// then no fall damage. Climbing gear stays in the bag (Bag.Unmodeled: the navigator does not model it).
    /// </summary>
    private static readonly int[] Mobility =
    [
        ItemID.HermesBoots, ItemID.FlurryBoots, ItemID.SailfishBoots, ItemID.SandBoots, ItemID.AnkletoftheWind,
        ItemID.SandstorminaBottle, ItemID.CloudinaBottle, ItemID.BlizzardinaBottle, ItemID.TsunamiInABottle, ItemID.FartinaJar,
        ItemID.LuckyHorseshoe, ItemID.Aglet, ItemID.ShinyRedBalloon,
    ];

    private static readonly int[] EvilTiles = [TileID.Crimstone, TileID.CrimsonGrass, TileID.Crimsand, TileID.CrimsonHardenedSand, TileID.CrimsonSandstone,
        TileID.Ebonstone, TileID.CorruptGrass, TileID.Ebonsand, TileID.CorruptHardenedSand, TileID.CorruptSandstone];

    private static bool InJungle(int x, int y) => Share(x, y, JungleTiles);

    /// <summary>
    /// The straight line from the pilot to the chest passes evil ground (sampled every 8 tiles): the walk there goes
    /// through it (cg1/cg2_s47: eight reloads to Face Monsters on the way from home to chests behind the crimson).
    /// </summary>
    private static bool CrossesEvil(Player p, int x, int y)
    {
        Vector2 a = p.Center / 16f, b = new(x, y);
        int n = (int)(Vector2.Distance(a, b) / 8f);
        for (int k = 1; k < n; k++)
        {
            Vector2 q = Vector2.Lerp(a, b, k / (float)n);
            // Any noticeable evil ground (1 block in 20) near the line (cg3_s47: the drop from spawn to a chest under the
            // crimson's edge passed the 1-in-5 test and met Face Monsters six times).
            if (Share((int)q.X, (int)q.Y, EvilTiles, 20)) return true;
        }
        return false;
    }

    /// <summary>A fifth or more of the blocks within 15 tiles are of these types (ChestTask's biome test).</summary>
    private static bool Share(int x, int y, int[] types, int fraction = 5)
    {
        if (y > Main.UnderworldLayer) return false;
        int hit = 0, solid = 0;
        for (int i = x - 15; i <= x + 15; i++)
        for (int j = y - 15; j <= y + 15; j++)
        {
            if (!WorldGen.InWorld(i, j, 2)) continue;
            Tile t = Main.tile[i, j];
            if (!t.HasTile) continue;
            solid++;
            if (Array.IndexOf(types, (int)t.TileType) >= 0) hit++;
        }
        return solid > 0 && hit * fraction >= solid;
    }

    private uint start;
    /// <summary>Game seconds since Start (Control is not called on every tick: fights and rescues take some).</summary>
    private double Seconds => (Main.GameUpdateCount - start) / 60.0;

    public override void Start(Player p)
    {
        start = Main.GameUpdateCount;
        coins0 = Purse.Copper(p);
        value0 = lastValue = Purse.BagValue(p);
        // Containers style 8 Rich Mahogany, 10 Ivy: the jungle's own chests count as 60% of their distance.
        crawl = new ChestCrawl(Nav, (_, c) =>
        {
            Tile t = Main.tile[c.x, c.y];
            // Deep chests cost the most deaths (je3/jl1: Man Eaters, hornets, dart traps, Granite Golems and a Skeleton
            // under the cavern line): only chests down to maxDepth rows under Main.rockLayer.
            // anyBiome (target "any"): the money crawl, every unlocked chest near home counts the same.
            if (t.TileType == TileID.Containers2 || c.y > Main.rockLayer + maxDepth || !anyBiome && !InJungle(c.x, c.y)) return null;
            // At night only chests under the surface line: zombies and Demon Eyes spawn on the surface (jm3b_s15: two
            // Zombie deaths walking to surface chests after dark).
            // Money crawl only: the jungle's own chests are mostly on its surface (jr3: a jungle leg pushed past dusk by
            // the gate crawl kept none and opened 0 chests in 8 runs).
            if (anyBiome && !Main.dayTime && c.y < Main.worldSurface) return null;
            // The money crawl keeps out of the crimson/corruption: jm2, six of ten deaths to Face Monsters and Blood Crawlers.
            if (anyBiome) return Share(c.x, c.y, EvilTiles) || CrossesEvil(Main.LocalPlayer, c.x, c.y) ? null : 1f;
            int style = t.TileFrameX / 36;
            // A value crawl (until "value:N"): wooden chests sell for a third of the others (wrn/cg runs, 73 chests: wood
            // 0.8 gold, gold 2.1, Ivy 2.3, Rich Mahogany 2.2), so they count as 1.6 times as far.
            return style is 8 or 10 ? 0.6f : valueTarget > 0 && style == 0 ? 1.6f : 1f;
        });
    }

    private bool Targets(Player p) => target.Count > 0 && target.All(kv => Bag.Count(p, kv.Key) + p.armor.Count(a => a.type == kv.Key) >= kv.Value);

    private readonly HouseDoor door = new();
    private bool outside;
    private int exit;

    public override void Control(Player p)
    {
        Tick++;
        double t = Seconds;
        arrivals.Update(t);
        Audit(p);
        if (explosiveAt == null && !NeedExplosive(p)) explosiveAt = Math.Round(t, 1);
        if (gate && GateMet(p) && detour.X < 0 && (crawl.Chest < 0 || !Nav.Arrived))
        {
            Finish(p, "success", "gate: the Merchant (or 80 silver) and an explosive");
            return;
        }
        if (!outside)
        {
            // Out of the house first (the step starts where HouseTask left the pilot: inside it, doors shut).
            bool done = exit < 0 ? door.To(p, Nav, -1) : door.Pass(p, Nav, inward: false);
            if (!done && t < 45) return;
            outside = true;
            if (!crawl.Next(p))
            {
                // Every chest it takes looted already: a reload from a rolling checkpoint saved after them (jg5_s34_3:
                // the one jungle chest in reach opened, then "fail" on both attempts). The gate's own test decides.
                if (crawl.Looted > 0) Finish(p, gate && !GateMet(p) ? "fail: jungle chests looted, gate not met" : "success", "the jungle chests were looted before the checkpoint");
                else Finish(p, "fail: no jungle chest");
                return;
            }
        }
        if (t >= budgetSeconds)
        {
            Finish(p, "success", "time budget");
            return;
        }
        // A chest is given up when the walk to it stops gaining (ChestCrawl.NoProgress), or with the budget.
        if (detour.X >= 0)
        {
            Detour(p);
            return;
        }
        // Every plan failing within seconds of leaving the house: the right door opened onto ground the planner cannot
        // leave (jr1a_s15: 22 chests "no path" in 2 s); out by the left door instead, once.
        if (crawl.Skipped >= 3 && crawl.Opened == 0 && t < 15 && exit == 0 && HouseDoor.Find(out int hx, out _, out _) && Math.Abs(p.Center.X / 16f - hx) < 40)
        {
            exit = -1;
            outside = false;
            crawl.Forgive();
            Nav.Log?.Invoke("no path from the right door: out by the left one");
            return;
        }
        // No per-chest time limit (it compared a growing count against the shrinking budget and gave up halfway: jr1b):
        // a chest is given up when the walk stops gaining (ChestCrawl.NoProgress); the budget ends the step.
        if (!crawl.Step(p, int.MaxValue, t))
        {
            if (!Nav.Arrived && !HopAntlion(p)) Pots(p);
            return;
        }
        // The chest's loot is in crawl.Value, not in the audit's other sources.
        lastValue = Purse.BagValue(p);
        if (Targets(p)) Finish(p, "success", "targets held");
        // until "value:N": the coins plus what Purse.Junk would sell for reach N silver (the Dynamite money).
        else if (valueTarget > 0 && Purse.Copper(p) + Purse.Sellable(p).total >= valueTarget) Finish(p, "success", "value target");
        // until "gate": what the Demolitionist needs and nothing more, 80 silver carried (the Merchant's 50 with a margin)
        // and an explosive (jr1/jr2: the Merchant gate failed in 12 of 16 runs, no explosive in 4).
        else if (gate && GateMet(p)) Finish(p, "success", "gate: the Merchant (or 80 silver) and an explosive");
        // Under 15 s left reaches no other chest: done.
        else if (budgetSeconds - t < 15) Finish(p, "success", "time budget");
        else if (crawl.Opened >= maxChests) Finish(p, "success", $"{maxChests} chests");
        else if (!crawl.Next(p)) Finish(p, crawl.Opened > 0 || crawl.Looted > 0 ? "success" : "fail: no reachable jungle chest", "no more jungle chests");
    }

    private Point pot = new(-1, -1);
    private int potTicks, pots;

    /// <summary>
    /// Pots passed within 3 tiles get a pickaxe swing on the way (one hit breaks one; the coins land in grab
    /// range while the pilot walks on): nothing is waited for, so each costs no time. Not while the navigator
    /// digs or builds with the item channel.
    /// </summary>
    private void Pots(Player p)
    {
        if (pot.X >= 0)
        {
            if (Main.tile[pot.X, pot.Y].TileType != TileID.Pots || !Main.tile[pot.X, pot.Y].HasTile)
            {
                pots++;
                potAt = Main.GameUpdateCount;
                Nav.Log?.Invoke($"pot at {pot.X},{pot.Y} broken");
                pot = new(-1, -1);
            }
            else if (++potTicks > 40 || Nav.ItemBusy) pot = new(-1, -1);
        }
        // No explosive yet (the Demolitionist's trigger, NPC.SpawnAllowed_Demolitionist): pots within 10 tiles are
        // worth a detour. WorldGen.SpawnThingsFromPot: one roll in 7 gives 1-4 Bombs (Scarab Bombs from desert pots)
        // anywhere above the underworld, so ~15 pots give one 90% of the time; the Merchant sells none.
        if (pot.X < 0 && NeedExplosive(p) && Navigator.Grounded(p) && !Nav.ItemBusy && ++potScan % 30 == 0)
        {
            Point at = new((int)(p.Center.X / 16), (int)(p.Center.Y / 16));
            float best = 11f;
            for (int dx = -10; dx <= 10; dx++)
            for (int dy = -8; dy <= 8; dy++)
            {
                Tile t = Main.tile[at.X + dx, at.Y + dy];
                float d = MathF.Sqrt(dx * dx + dy * dy);
                if (t.HasTile && t.TileType == TileID.Pots && d < best && !skippedPots.Contains(new Point(at.X + dx, at.Y + dy)))
                    (best, detour) = (d, new Point(at.X + dx, at.Y + dy));
            }
            if (detour.X >= 0)
            {
                detourTicks = 0;
                Nav.SetGoal(new ReachGoal([detour]));
                Nav.Log?.Invoke($"pot detour to {detour.X},{detour.Y} ({best:F0} tiles) for an explosive");
                return;
            }
        }
        if (pot.X < 0 && !Nav.ItemBusy && p.itemAnimation == 0)
        {
            Point at = new((int)(p.Center.X / 16), (int)(p.Center.Y / 16));
            for (int dx = -3; dx <= 3 && pot.X < 0; dx++)
            for (int dy = -3; dy <= 2 && pot.X < 0; dy++)
            {
                Tile t = Main.tile[at.X + dx, at.Y + dy];
                if (t.HasTile && t.TileType == TileID.Pots) (pot, potTicks) = (new Point(at.X + dx, at.Y + dy), 0);
            }
        }
        if (pot.X >= 0) UseAt(p, Kit.PickSlot, pot);
    }

    private long value0, lastValue;
    private uint potAt, killAt;
    private string lastKill;
    private readonly Dictionary<int, int> alive = [];
    private readonly Dictionary<string, long> gains = [];
    private readonly Dictionary<string, int> kills = [];

    /// <summary>
    /// Where the bag's shop value (Purse.BagValue) comes from outside chests: a rise within 4 s of a broken pot is the
    /// pot's, within 5 s of a kill nearby the enemy's (drops are picked up on the walk), the rest "other". Spending
    /// (arrows, potions, blocks) is not counted. Control skips the ticks fights take, so kills are found by the NPC
    /// slots seen alive near the pilot that are gone or dead since.
    /// </summary>
    private void Audit(Player p)
    {
        uint now = Main.GameUpdateCount;
        foreach (var (i, type) in alive.ToList())
        {
            NPC n = Main.npc[i];
            if (n.active && n.type == type && n.life > 0) continue;
            alive.Remove(i);
            if (n.type != type || Vector2.Distance(n.Center, p.Center) > 50 * 16) continue;
            string k = Lang.GetNPCNameValue(type);
            kills[k] = kills.GetValueOrDefault(k) + 1;
            (lastKill, killAt) = (k, now);
        }
        foreach (NPC n in Main.ActiveNPCs)
            if (!n.friendly && !n.townNPC && n.lifeMax > 5 && n.life > 0 && Vector2.Distance(n.Center, p.Center) < 40 * 16) alive.TryAdd(n.whoAmI, n.type);
        long v = Purse.BagValue(p), d = v - lastValue;
        lastValue = v;
        if (d <= 0) return;
        string src = now - potAt < 240 ? "pots" : lastKill != null && now - killAt < 300 ? lastKill : "other";
        gains[src] = gains.GetValueOrDefault(src) + d;
    }

    private Point detour = new(-1, -1);
    private int detourTicks, potScan, detours;
    private double? explosiveAt;
    private readonly HashSet<Point> skippedPots = [];

    /// <summary>The Merchant living here (his coin check is behind us; a reload to an older checkpoint can undo him: cg2_s34)
    /// or 80 silver carried for him, and an explosive for the Demolitionist.</summary>
    private static bool GateMet(Player p) => (NPC.AnyNPCs(NPCID.Merchant) || NPC.AnyNPCs(NPCID.Demolitionist) || Purse.Copper(p) >= 8000) && !NeedExplosive(p);

    private static bool NeedExplosive(Player p) => !NPC.unlockedDemolitionistSpawn && !NPC.AnyNPCs(NPCID.Demolitionist)
        && !p.inventory.Take(58).Any(it => !it.IsAir && ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn[it.type]);

    /// <summary>To the pot, one swing, back to the chest; 6 s at most.</summary>
    private void Detour(Player p)
    {
        Tile t = Main.tile[detour.X, detour.Y];
        bool gone = !t.HasTile || t.TileType != TileID.Pots;
        if (gone || ++detourTicks > 360 || Nav.Failure != null)
        {
            if (gone)
            {
                pots++;
                detours++;
                potAt = Main.GameUpdateCount;
            }
            else skippedPots.Add(detour);
            detour = new(-1, -1);
            crawl.Resume();
            return;
        }
        if (!Nav.Arrived)
        {
            Nav.Control(p);
            return;
        }
        Brake(p);
        UseAt(p, Kit.PickSlot, detour);
    }

    private void Finish(Player p, string result, string reason = null)
    {
        why = reason ?? result;
        Main.playerInventory = false;
        equipped = Bag.Equip(p);
        equipped.AddRange(WearMobility(p));
        bagOnly = Enumerable.Range(0, 50).Select(i => p.inventory[i]).Where(it => !it.IsAir && it.accessory && !it.vanity).Select(it => Bag.Name(it.type)).ToList();
        Result = result;
    }

    /// <summary>
    /// Mobility accessories still in the bag replace worn ones that are not mobility (the lowest rarity first);
    /// Bag.Equip already filled empty slots.
    /// </summary>
    public static List<string> WearMobility(Player p)
    {
        var done = new List<string>();
        int[] slots = Enumerable.Range(3, 7).Where(p.IsItemSlotUnlockedAndUsable).ToArray();
        foreach (int type in Mobility)
        {
            int i = Array.FindIndex(p.inventory, 0, 50, it => it.type == type);
            if (i < 0 || slots.Any(a => p.armor[a].type == type)) continue;
            int worst = slots.Where(a => p.armor[a].wingSlot <= 0 && Array.IndexOf(Mobility, p.armor[a].type) < 0)
                .OrderBy(a => p.armor[a].IsAir ? -1 : p.armor[a].rare).FirstOrDefault(-1);
            if (worst < 0) break;
            done.Add($"{Bag.Name(type)} for {(p.armor[worst].IsAir ? "empty" : Bag.Name(p.armor[worst].type))}");
            (p.armor[worst], p.inventory[i]) = (p.inventory[i], p.armor[worst]);
        }
        return done;
    }

    public override bool UsesItem => crawl != null && crawl.Chest >= 0 && Nav.Arrived || pot.X >= 0;

    /// <summary>
    /// Crossing the desert to the jungle, DesertBottleTask's rule: no evasive jumps at Vultures the copper sword
    /// cannot reach, run on (je2: two Vulture deaths, each half the purse); swings still land on what comes close.
    /// </summary>
    public override bool HoldStill => !Nav.Arrived && Main.LocalPlayer.ZoneDesert && Main.LocalPlayer.Center.Y / 16f < Main.worldSurface;

    private int hop, hopDir, hops;

    /// <summary>
    /// A buried Antlion ahead on the walk is jumped over, the direction held through the arc (DesertBottleTask.HopAntlion's
    /// rule: the navigator walks into it and every bite knocks the pilot back into it; je1_s15, je2: three deaths).
    /// </summary>
    private bool HopAntlion(Player p)
    {
        if (hop > 0)
        {
            hop--;
            p.controlJump = hop > 25;
            p.controlLeft = hopDir < 0;
            p.controlRight = hopDir > 0;
            return true;
        }
        int dir = p.controlRight ? 1 : p.controlLeft ? -1 : 0;
        if (dir == 0 || !Navigator.Grounded(p) || !p.releaseJump) return false;
        foreach (NPC n in Main.ActiveNPCs)
        {
            if (n.type != NPCID.Antlion) continue;
            float dx = (n.Center.X - p.Center.X) * dir, dy = n.Center.Y - p.Center.Y;
            if (dx < 0 || dx > 5 * 16 || Math.Abs(dy) > 4 * 16) continue;
            hop = 45;
            hopDir = dir;
            hops++;
            Nav.Log?.Invoke($"antlion ahead at {dx / 16:F1},{dy / 16:F1}: hop");
            return true;
        }
        return false;
    }

    public override object Detail => new
    {
        why, seconds = Math.Round(Seconds, 1), budget_s = budgetSeconds, coins_start = Purse.Text(coins0),
        opened = crawl?.Opened, skipped = crawl?.Skipped, accessories = crawl?.Accessories, equipped,
        worn = Main.LocalPlayer.armor.Skip(3).Take(7).Where(a => !a.IsAir).Select(a => Bag.Name(a.type)).ToArray(),
        accessories_in_bag = bagOnly,
        coins_gained = crawl == null ? null : Purse.Text(Purse.Copper(Main.LocalPlayer) - coins0), coins = Purse.Text(Purse.Copper(Main.LocalPlayer)),
        pots, pot_detours = detours, explosive_at_s = explosiveAt,
        // The value audit, copper at shop prices: the bag before and after, the chests' loot, the other pickups by source.
        value_start = value0, value_end = Purse.BagValue(Main.LocalPlayer), chest_value = crawl?.Value, gains, kills,
        sellable = Purse.Sellable(Main.LocalPlayer).total, value_target = valueTarget, antlion_hops = hops, town_arrivals_s = arrivals.Seen, chests = crawl?.Log,
    };
}

/// <summary>Step-relative seconds at which the town NPCs a route waits for first lived in the world.</summary>
internal sealed class Arrivals
{
    private static readonly int[] Watched = [NPCID.Merchant, NPCID.Demolitionist, NPCID.Nurse, NPCID.ArmsDealer];
    public readonly Dictionary<string, double> Seen = [];
    private readonly HashSet<int> before = Watched.Where(NPC.AnyNPCs).ToHashSet();

    public void Update(double t)
    {
        foreach (int type in Watched)
            if (!before.Contains(type) && NPC.AnyNPCs(type)) Seen.TryAdd(Lang.GetNPCNameValue(type), Math.Round(t, 1));
    }

    public string[] Present => Watched.Where(NPC.AnyNPCs).Select(t => Lang.GetNPCNameValue(t)).ToArray();
}

/// <summary>
/// Dynamite from the Demolitionist. He moves in (Main.UpdateTime_SpawnTownNPCs, daytime, one town NPC per
/// 7200-tick check) when a player carries an explosive (NPC.SpawnAllowed_Demolitionist:
/// ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn) and the Merchant already lives there, who in turn
/// needs 50 silver carried (NPC.SpawnAllowed_Merchant); every newcomer needs a free valid room, and a homeless
/// Guide takes the first one (WorldGen.SpawnTownNPC: FindAHomelessNPC). So three rooms and three checks at
/// least. With no explosive held the step opens the nearest chests until one turns up; then it waits by the
/// house, sells `sell` items and buys `count` Dynamite (NPCShopDatabase.RegisterBombGuy: always stocked,
/// Item.buyPrice 20 silver) through ShopTask. Logs the arrival times, the price paid and the money short.
/// </summary>
internal sealed class BuyDynamiteTask(int count, HashSet<int> sell, double explosiveBudgetSeconds, bool autoSell = false, int want = ItemID.Dynamite) : Step
{
    private enum Phase { Explosive, Wait, Buy }

    private Phase phase = Phase.Wait;
    private ChestCrawl crawl;
    private ShopTask shop, merchantShop;
    private object gunSale;
    private long coins0, coinsAtShop, unitPrice;
    private int held0, boughtN;
    private long sellableAtShop;
    private double? merchantAt, demoAt, shopAt;
    private bool merchant0, demo0;
    private string note;
    private string[] explosives0;
    private string clock0;

    private static bool Explosive(Player p) => p.inventory.Take(58).Any(it => !it.IsAir && ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn[it.type]);

    private uint start;
    private double Seconds => (Main.GameUpdateCount - start) / 60.0;

    public override void Start(Player p)
    {
        start = Main.GameUpdateCount;
        coins0 = Purse.Copper(p);
        clock0 = $"{(Main.dayTime ? "day" : "night")} {Main.time:F0}";
        held0 = Bag.Count(p, want);
        explosives0 = p.inventory.Take(58).Where(it => !it.IsAir && ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn[it.type]).Select(it => $"{Bag.Name(it.type)} x{it.stack}").ToArray();
        merchant0 = NPC.AnyNPCs(NPCID.Merchant);
        demo0 = NPC.AnyNPCs(NPCID.Demolitionist);
        if (held0 >= count)
        {
            Result = "success";
            return;
        }
        // No Merchant and under 50 silver: he never comes, and the Demolitionist needs him (je3a_s34: three deaths
        // searching chests for an explosive at dusk with 12 silver in the purse).
        if (!merchant0 && !demo0 && !NPC.unlockedMerchantSpawn && coins0 < 5000)
        {
            Result = $"fail: the Merchant needs 50 silver carried, have {Purse.Text(coins0)}";
            return;
        }
        if (!demo0 && !NPC.unlockedDemolitionistSpawn && !Explosive(p) && explosiveBudgetSeconds <= 0)
        {
            // No separate search (wrn runs: three deaths underground looking for one): the jungle step's pots bring it.
            Result = "fail: no explosive carried";
            return;
        }
        if (!demo0 && !NPC.unlockedDemolitionistSpawn && !Explosive(p))
        {
            phase = Phase.Explosive;
            crawl = new ChestCrawl(Nav, (_, c) => Main.tile[c.x, c.y].TileType == TileID.Containers2 ? null : 1f);
            if (!crawl.Next(p)) Result = "fail: no explosive held and no chest left to find one";
        }
    }

    public override void Control(Player p)
    {
        Tick++;
        double t = Seconds;
        if (merchantAt == null && NPC.AnyNPCs(NPCID.Merchant)) merchantAt = t;
        if (demoAt == null && NPC.AnyNPCs(NPCID.Demolitionist)) demoAt = t;
        switch (phase)
        {
            case Phase.Explosive:
                if (Explosive(p))
                {
                    note = $"explosive found in chest {crawl.Opened} at {t:F0} s";
                    phase = Phase.Wait;
                    return;
                }
                if (t > explosiveBudgetSeconds)
                {
                    Result = "fail: no explosive found";
                    return;
                }
                if (crawl.Step(p, 90 * 60, t) && !crawl.Next(p)) Result = "fail: no explosive in the chests";
                return;
            case Phase.Wait:
                // Guns and bullets carried let the Arms Dealer in first (NPC.SpawnAllowed_ArmsDealer; he comes before the
                // Demolitionist in UpdateTime_SpawnTownNPCs and takes the free room: jd1_s11's Boomstick): sold to the Merchant.
                if (merchantShop != null)
                {
                    if (!ToShopRoom(p, NPCID.Merchant)) return;
                    Idle();
                    merchantShop.Control(p);
                    if (merchantShop.Result == null) return;
                    gunSale = merchantShop.Detail;
                    merchantShop = null;
                    return;
                }
                if (gunSale == null && NPC.AnyNPCs(NPCID.Merchant) && !NPC.AnyNPCs(NPCID.ArmsDealer) && !NPC.AnyNPCs(NPCID.Demolitionist) && !NPC.unlockedArmsDealerSpawn)
                {
                    var guns = p.inventory.Take(50).Where(it => !it.IsAir && (it.ammo == AmmoID.Bullet || it.useAmmo == AmmoID.Bullet)).Select(it => it.type).ToHashSet();
                    if (guns.Count > 0)
                    {
                        merchantShop = new ShopTask(NPCID.Merchant, [], guns);
                        merchantShop.Nav.Threats = Nav.Threats;
                        merchantShop.Nav.Log = Nav.Log;
                        merchantShop.Combat = Combat;
                        merchantShop.Start(p);
                        return;
                    }
                    gunSale = "none carried";
                }
                // No Merchant, no Demolitionist: the Merchant comes only to 50 silver carried (jd3_s7: 41 s after two deaths
                // halved the purse, 2400 s of waiting for nothing).
                if (!NPC.AnyNPCs(NPCID.Merchant) && !NPC.AnyNPCs(NPCID.Demolitionist) && !NPC.unlockedMerchantSpawn && Purse.Copper(p) < 5000)
                {
                    Result = $"fail: the Merchant needs 50 silver carried, have {Purse.Text(Purse.Copper(p))}";
                    return;
                }
                if (!NPC.AnyNPCs(NPCID.Demolitionist)) absentSeen = true;
                if (NPC.AnyNPCs(NPCID.Demolitionist))
                {
                    phase = Phase.Buy;
                    shopAt = t;
                    coinsAtShop = Purse.Copper(p);
                    // "sell": ["auto"]: everything Purse.Junk names goes first (the explosive that brought him stays).
                    var sale = new HashSet<int>(sell);
                    if (autoSell) sale.UnionWith(Purse.Junk(p));
                    (sellableAtShop, _) = Purse.Sellable(p);
                    shop = new ShopTask(NPCID.Demolitionist, new() { [want] = count }, sale);
                    shop.Nav.Threats = Nav.Threats;
                    shop.Nav.Log = Nav.Log;
                    shop.Combat = Combat;
                    shop.Start(p);
                    return;
                }
                // Wait in the last room with its outer door shut: at night the yard is where zombies killed the waiting
                // pilot (je1_s55: three deaths by the house), and a goal in a closed room sent the navigator digging around
                // it for minutes (je2b_s55). Town NPCs still move in (WorldGen.SpawnTownNPC spawns them off-screen).
                if (Shelter(p)) return;
                // By the house (NpcWaitTask's way): the room check and the spawn run near the player.
                if (HouseTask.Site is Point s && Math.Abs(p.Center.X / 16f - (s.X + 10)) > 25)
                {
                    if (Nav.Goal == null || Nav.Arrived || Nav.Failure != null) Nav.SetGoal(new BoxGoal(s.X + 3, s.Y - 1, s.X + 6, s.Y - 1));
                    Nav.Control(p);
                    return;
                }
                Brake(p);
                return;
            case Phase.Buy:
                if (!ToShopRoom(p, NPCID.Demolitionist)) return;
                Idle();
                // The price while talking to him (Player.GetItemExpectedPrice: his happiness adjusts it).
                if (p.talkNPC >= 0 && Main.npc[p.talkNPC].type == NPCID.Demolitionist)
                {
                    p.GetItemExpectedPrice(new Item(want), out _, out long buy);
                    unitPrice = buy;
                }
                shop.Control(p);
                if (shop.Result == null) return;
                boughtN = Bag.Count(p, want) - held0;
                int held = Bag.Count(p, want);
                Result = held >= count ? "success"
                    : unitPrice > 0 && Purse.Copper(p) < unitPrice ? $"fail: money: {held}/{count} Dynamite, short {Purse.Text((count - held) * unitPrice - Purse.Copper(p))}"
                    : "fail: " + shop.Result;
                return;
        }
    }

    /// <summary>
    /// Into the room the seller stands in when he is indoors (ShopTask's walk plans closed doors as walls: je4 "cannot
    /// reach the Merchant" three times); outdoors ShopTask walks to him itself. True once there.
    /// </summary>
    private bool ToShopRoom(Player p, int type)
    {
        NPC n = Main.npc.FirstOrDefault(x => x.active && x.type == type);
        if (n == null) absentSeen = true;
        else if (absentSeen && arrivedAt == 0) { arrivedAt = diagTicks + 1; Nav.Log?.Invoke($"shop: {Lang.GetNPCNameValue(type)} moved in during the step at {n.Center / 16f}: to him at once"); }
        if (n == null || !HouseDoor.Find(out int x0, out int f, out int rooms)) return true;
        float dx = Math.Abs(n.Center.X - p.Center.X) / 16f, dy = Math.Abs(n.Center.Y - p.Center.Y) / 16f;
        if (++diagTicks % 600 == 0)
            Nav.Log?.Invoke($"shop wait: {Lang.GetNPCNameValue(type)} at {n.Center.X / 16:F0},{n.Center.Y / 16:F0} room {HouseDoor.RoomOf(n)} homeless {n.homeless}; "
                + $"pilot at {p.Center.X / 16:F1},{p.Bottom.Y / 16:F1} inside {HouseDoor.Inside(p)} grounded {Navigator.Grounded(p)} v {p.velocity.X:F1},{p.velocity.Y:F1} goal {Nav.Goal != null} day {Main.dayTime}");
        // Already in talk range (through a wall counts): ShopTask talks at once.
        if (dx < Player.tileRangeX && dy < Player.tileRangeY && Navigator.Grounded(p)) return true;
        // Far from the house (the shop step started where the jungle left the pilot; cg6b_s15: door walking 440 tiles
        // out, "cannot reach the Demolitionist"): to the yard first.
        float hx = x0 + rooms * 4.5f;
        if (Math.Abs(p.Center.X / 16f - hx) > rooms * 4.5f + 25)
        {
            if (Nav.Goal == null || Nav.Arrived || Nav.Failure != null) Nav.SetGoal(new BoxGoal(x0 + rooms * 9 + 3, f - 1, x0 + rooms * 9 + 6, f - 1));
            Nav.Control(p);
            return false;
        }
        int room = HouseDoor.RoomOf(n);
        if (room >= 0) return door.To(p, Nav, room);
        // Outdoors. A homeless one (no free room) never comes in (jm6_s55: 40 min): ShopTask walks to him.
        if (n.homeless) return HouseDoor.Inside(p) ? door.To(p, Nav, rooms) : true;
        // In the daytime town NPCs roam up to 50 tiles either side of home (NPC.AI_007), and a newcomer spawns off-screen
        // and walks in: chasing him across the surface got the pilot stuck (cg6a_s47: 80 tiles after a fresh Demolitionist,
        // rescued). He is walked to only when near (12 tiles, 18 once on the way); otherwise the pilot waits where it is,
        // outside by day, in the shut house at night (he comes home by dusk: the resting-spot rule).
        // After 20 s of waiting by day, up to 30 tiles (f18_s55_1: the Demolitionist moved in 132 s into x_grenades and roamed
        // 45-65 tiles off until its 240 s ran out; walking up to 70 got stuck at 44, xg_s55_1_2); a failed walk waits again.
        if (Main.dayTime && !chasing) dayWait++;
        if (Nav.Failure != null && chasing && dx >= 12) chaseFailed = true;
        // Moved in during the step (xf: 4 of 8 failures, 87-208 s into it, then roaming by day): to him at once, 60 s, 70 tiles.
        bool fresh = arrivedAt > 0 && diagTicks - arrivedAt < 3600 && !chaseFailed && dx < 70 && dy < 15;
        bool near = dx < (chasing ? 18 : 12) && dy < 8 || fresh || Main.dayTime && dayWait > 1200 && !chaseFailed && dx < 30 && dy < 10;
        if (near && !chasing && dx >= 12) Nav.Log?.Invoke($"shop: after {Lang.GetNPCNameValue(type)}, {dx:F0} tiles off after {dayWait / 60} s of waiting");
        chasing = near && (Main.dayTime || fresh);
        if (chasing) return HouseDoor.Inside(p) ? door.To(p, Nav, n.Center.X / 16f < hx ? -1 : rooms) : true;
        if (!Main.dayTime) Shelter(p);
        else
        {
            Idle();
            Brake(p);
        }
        return false;
    }

    private bool chasing, chaseFailed, absentSeen;
    private int diagTicks, dayWait, arrivedAt;

    /// <summary>The game's own room check per room of the house (read-only), and who calls it home.</summary>
    private static object[] RoomChecks()
    {
        if (!HouseDoor.Find(out int x0, out int f, out int rooms)) return null;
        var list = new object[rooms];
        for (int k = 0; k < rooms; k++)
        {
            int cx = x0 + k * 9 + 4, cy = f - 2;
            bool ok = WorldGen.StartRoomCheck(cx, cy) && WorldGen.RoomNeeds(NPCID.Demolitionist);
            NPC home = Main.npc.FirstOrDefault(n => n.active && n.townNPC && !n.homeless && n.homeTileX >= x0 + k * 9 && n.homeTileX <= x0 + k * 9 + 9 && Math.Abs(n.homeTileY - f) < 6);
            list[k] = new { room = k, valid = ok, home = home == null ? null : Lang.GetNPCNameValue(home.type) };
        }
        return list;
    }

    /// <summary>
    /// No goal while standing still or while ShopTask walks: the runner's stuck rescue reads this step's navigator, and a
    /// goal left over from the walk home looked like 90 s of navigating without moving (cg4: three rescues mid-purchase).
    /// </summary>
    private void Idle()
    {
        if (Nav.Goal != null) Nav.SetGoal(null);
    }

    private int shelterNights;
    private bool sheltered;
    private readonly HouseDoor door = new();

    /// <summary>
    /// Into the house's last room through its outer (right) door, the doors shut behind: zombies do not open doors
    /// outside a Blood Moon (NPC.AI_003_Fighters: the door-opening types turn back unless Main.bloodMoon) and the
    /// fliers cannot pass the blocks. False when there is no house to go to.
    /// </summary>
    private bool Shelter(Player p)
    {
        if (!HouseDoor.Find(out _, out _, out _)) return false;
        if (door.Pass(p, Nav, inward: true))
        {
            if (!sheltered) shelterNights++;
            sheltered = true;
            Idle();
            Brake(p);
            door.Shut(p);
        }
        else sheltered = false;
        return true;
    }

    public override bool UsesItem => merchantShop != null ? merchantShop.UsesItem : phase == Phase.Buy ? shop.UsesItem : phase == Phase.Explosive && crawl.Chest >= 0 && Nav.Arrived;

    public override object Detail
    {
        get
        {
            Player p = Main.LocalPlayer;
            int missing = Math.Max(0, count - Bag.Count(p, want));
            long unit = unitPrice > 0 ? unitPrice : 2000;
            var (sellable, top) = Purse.Sellable(p);
            int rooms = HouseTask.Planned.Values.Where(h => h is { Length: 3 }).Sum(h => h[2]);
            return new
            {
                count, held = Bag.Count(p, want), bought = boughtN,
                coins_start = Purse.Text(coins0), coins_at_shop = shop == null ? null : Purse.Text(coinsAtShop), coins_end = Purse.Text(Purse.Copper(p)),
                price_each = unitPrice > 0 ? Purse.Text(unitPrice) : null, spent = shop == null ? null : Purse.Text(coinsAtShop - Purse.Copper(p)),
                sold_for = shop == null ? null : Purse.Text(Purse.Copper(p) - coinsAtShop + (long)boughtN * unitPrice), sellable_at_shop = Purse.Text(sellableAtShop),
                coins_for_dynamite = shop == null ? null : Purse.Text(Purse.Copper(p) + (long)boughtN * unitPrice),
                short_by = missing > 0 ? Purse.Text(missing * unit - Purse.Copper(p)) : null,
                sellable = Purse.Text(sellable), sellable_top = top,
                clock_start = clock0, explosives_at_start = explosives0, merchant_present_at_start = merchant0, demolitionist_present_at_start = demo0,
                merchant_at_s = merchantAt.HasValue ? Math.Round(merchantAt.Value, 1) : (double?)null,
                demolitionist_at_s = demoAt.HasValue ? Math.Round(demoAt.Value, 1) : (double?)null,
                shop_at_s = shopAt.HasValue ? Math.Round(shopAt.Value, 1) : (double?)null,
                rooms, room_checks = RoomChecks(), town = Main.npc.Where(n => n.active && n.townNPC).Select(n => $"{Lang.GetNPCNameValue(n.type)}{(n.homeless ? " (homeless)" : "")}").ToArray(),
                explosive_search = crawl?.Log, note, gun_sale = gunSale, shelter_nights = shelterNights, shop = shop?.Detail,
            };
        }
    }
}

/// <summary>
/// Through the doors of the first house HouseTask built (HouseTask.Planned: x0, floor row, rooms; doors in every
/// 9th column, 3 rows high over the floor): stand 3 tiles off the door, open it like HouseTask.Leave does (a right
/// click; headless the interaction path does not fire, so after a moment the same WorldGen.OpenDoor it calls), walk
/// through, next door. Inward ends in the last room (entered by the right door); outward ends right of the house.
/// The navigator plans closed doors as walls (jd1_s3, jl1_s15: 25 chests "no path" in 1.6 s from inside the house).
/// </summary>
internal sealed class HouseDoor
{
    private int ticks, fails;
    private readonly bool[] stuck = new bool[2];

    public static bool Find(out int x0, out int f, out int rooms)
    {
        int[] h = HouseTask.Planned.Values.FirstOrDefault(v => v is { Length: 3 });
        (x0, f, rooms) = h == null ? (0, 0, 0) : (h[0], h[1], h[2]);
        return h != null;
    }

    /// <summary>The body is between the house's outer walls, on its floor.</summary>
    public static bool Inside(Player p)
    {
        if (!Find(out int x0, out int f, out int rooms)) return false;
        float px = p.Center.X / 16f;
        return px > x0 + 0.5f && px < x0 + rooms * 9 + 0.5f && Math.Abs(p.Bottom.Y / 16f - f) < 2.5f;
    }

    /// <summary>One tick; true once on the far side (inward: in the last room; outward: right of the house).</summary>
    public bool Pass(Player p, Navigator nav, bool inward) => !Find(out _, out _, out int rooms) || !inward && !Inside(p) || To(p, nav, inward ? rooms - 1 : rooms);

    /// <summary>The room an NPC stands in (0..rooms-1), or -1 outside the house.</summary>
    public static int RoomOf(NPC n)
    {
        if (!Find(out int x0, out int f, out int rooms)) return -1;
        float x = n.Center.X / 16f;
        return x > x0 + 0.5f && x < x0 + rooms * 9 + 0.5f && Math.Abs(n.Bottom.Y / 16f - f) < 2.5f ? Math.Clamp((int)((x - x0) / 9f), 0, rooms - 1) : -1;
    }

    /// <summary>
    /// One tick toward room `room` (0..rooms-1; -1 = outside left of the house, rooms = outside right); true once there.
    /// </summary>
    public bool To(Player p, Navigator nav, int room)
    {
        if (!Find(out int x0, out int f, out int rooms)) return true;
        int right = x0 + rooms * 9;
        float px = p.Center.X / 16f;
        bool inside = Inside(p);
        // Outside the walls on either side counts at once (the 1-tile bands at the wall columns made goals alternate,
        // jm1_s15, or sent the pilot at the left door round to the right one through the shut house, cg1_s34).
        int at = inside ? Math.Clamp((int)((px - x0) / 9f), 0, rooms - 1) : px > right - 0.5f ? rooms : px < x0 + 0.5f ? -1 : int.MinValue;
        if (at == room) return true;
        // An outer door that would not open (stuck[0] left, stuck[1] right): round to the other one.
        if (at == -1 && room >= 0 && stuck[0] || at == rooms && room < rooms && stuck[1])
        {
            Go(p, nav, at == -1 ? right + 3 : x0 - 4, f);
            return false;
        }
        if (at == int.MinValue)
        {
            // On the roof or under the floor: round to the nearer end.
            Go(p, nav, room < 0 ? x0 - 4 : right + 3, f);
            return false;
        }
        // The door between here and the next room toward the target: its column, and the side the body stands on.
        int dx = room < at ? x0 + at * 9 : x0 + (at + 1) * 9;
        int side = room < at ? 1 : -1;
        Tile d = Main.tile[dx, f - 3];
        // An open door, or none left in the doorway (cv1a_s15: 40 min at the left doorway "opening" a door that was gone).
        if (d.HasTile && d.TileType == TileID.OpenDoor || !d.HasTile || d.TileType != TileID.ClosedDoor)
        {
            Go(p, nav, dx - side * 4, f);
            return false;
        }
        float stand = dx + side * 2.5f;
        if (Math.Abs(px - stand) > 1.5f || Math.Abs(p.Bottom.Y / 16f - f) > 2f)
        {
            Go(p, nav, (int)stand, f);
            return false;
        }
        if (p.velocity.X > 0.3f) p.controlLeft = true;
        else if (p.velocity.X < -0.3f) p.controlRight = true;
        Navigator.Aim(new Point(dx, f - 2));
        p.controlUseTile = ++ticks % 2 == 1;
        if (ticks % 40 == 39 && !WorldGen.OpenDoor(dx, f - 3, -side) && !WorldGen.OpenDoor(dx, f - 3, side) && ++fails % 5 == 0 && (dx == x0 || dx == right))
        {
            // Both swings blocked: room 0's Work Bench inside the left door, a terrain step outside it (cv1a_s15, cv1a_s55:
            // 40 minutes at the left door, no Dynamite).
            stuck[dx == x0 ? 0 : 1] = true;
            nav.Log?.Invoke($"door at {dx},{f - 3} does not open: round to the other one");
        }
        return false;
    }

    /// <summary>Shuts the house's open doors the body is clear of (inside, every half second).</summary>
    public void Shut(Player p)
    {
        if (!Find(out int x0, out int f, out int rooms) || ++ticks % 30 != 0) return;
        float px = p.Center.X / 16f;
        for (int k = 0; k <= rooms; k++)
        {
            int x = x0 + k * 9;
            if (Main.tile[x, f - 3].HasTile && Main.tile[x, f - 3].TileType == TileID.OpenDoor && Math.Abs(px - x) > 2.5f) WorldGen.CloseDoor(x, f - 3);
        }
    }

    private Vector2 lastAt;
    private int stillTicks, nudge, nudgeDir;

    /// <summary>
    /// Walks to (x, floor). On the floor row (doorways, rooms) a body that has not moved half a tile in 3 s is walked
    /// straight at the target for a second instead: the planner would not cross an open door's tiles and stood in the
    /// doorway for minutes (cg5b_s55: rescued mid-purchase).
    /// </summary>
    private void Go(Player p, Navigator nav, int x, int f)
    {
        float px = p.Center.X / 16f;
        if (nudge > 0)
        {
            nudge--;
            p.controlLeft = nudgeDir < 0;
            p.controlRight = nudgeDir > 0;
            return;
        }
        if (Vector2.Distance(p.Center, lastAt) > 8f)
        {
            lastAt = p.Center;
            stillTicks = 0;
        }
        // Only by the house (cg6b_s15: nudged blind 440 tiles away from it).
        if (++stillTicks > 180 && Math.Abs(p.Bottom.Y / 16f - f) < 2.5f && Math.Abs(px - x) > 0.8f && Math.Abs(px - x) < 15f)
        {
            (nudge, nudgeDir, stillTicks) = (60, Math.Sign(x + 0.5f - px), 0);
            nav.Log?.Invoke($"door nudge toward {x}");
            return;
        }
        if (nav.Goal is not BoxGoal b || b.X0 != x || nav.Failure != null || nav.Arrived) nav.SetGoal(new BoxGoal(x, f - 1, x + 1, f - 1));
        nav.Control(p);
    }
}

/// <summary>
/// What a chest is worth to the WR route before it is opened: coins plus the shop price of the items the route sells
/// (Purse.Junk), averaged by chest tile, style and depth layer over ~270 generated Classic small worlds (the test seeds
/// 15/34/47/55/94/221/308 left out; scripts/wr_money.py --table; at least 5 chests a key), sold by the wide Purse.Junk. A runner knows the chest type and depth, not
/// the contents, so the detour rule prices a chest by this table, never by Chest.item.
/// </summary>
internal static class ChestValue
{
    /// <summary>Copper by (tile type, style, layer 0 surface / 1 underground / 2 cavern / 3 underworld).</summary>
    private static readonly Dictionary<(int, int, int), int> Expected = new()
    {
        [(21, 0, 0)] = 5495, [(21, 0, 1)] = 5352, [(21, 1, 0)] = 12346, [(21, 1, 1)] = 13737, [(21, 1, 2)] = 20617,
        [(21, 4, 2)] = 63467, [(21, 4, 3)] = 66773, [(21, 8, 1)] = 13744, [(21, 8, 2)] = 19882, [(21, 10, 1)] = 21471,
        [(21, 10, 2)] = 29063, [(21, 11, 1)] = 17985, [(21, 11, 2)] = 23625, [(21, 12, 0)] = 13181, [(21, 12, 1)] = 13277,
        [(21, 13, 0)] = 16985, [(21, 15, 1)] = 10743, [(21, 15, 2)] = 16940, [(21, 16, 2)] = 41566, [(21, 17, 0)] = 20486,
        [(21, 17, 1)] = 23470, [(21, 17, 2)] = 27133, [(21, 32, 2)] = 27105, [(21, 50, 1)] = 14778, [(21, 50, 2)] = 21970,
        [(21, 51, 1)] = 6931, [(21, 51, 2)] = 23372, [(467, 4, 1)] = 14345, [(467, 4, 2)] = 21642, [(467, 10, 1)] = 13523,
        [(467, 10, 2)] = 21751,
    };

    /// <summary>Any other chest: the layer's mean.</summary>
    private static readonly int[] ByLayer = [9095, 16119, 23508, 66751];

    public static int Layer(int y) => y < Main.worldSurface ? 0 : y < Main.rockLayer ? 1 : y < Main.UnderworldLayer ? 2 : 3;

    public static int Of(int x, int y)
    {
        Tile t = Main.tile[x, y];
        int layer = Layer(y);
        return Expected.TryGetValue((t.TileType, t.TileFrameX / 36, layer), out int v) ? v : ByLayer[layer];
    }

    /// <summary>
    /// Seconds a there-and-back detour to a chest costs: Resources.TravelEstimate both ways at 25 units a second
    /// (the jungle crawl's mean 5 tiles/s across; digging down ~2, up ~1.4 tiles/s) plus 3 s to open it.
    /// </summary>
    public static float DetourSeconds(Point at, Point c) => (Resources.TravelEstimate(at, c) + Resources.TravelEstimate(c, at)) / 25f + 3f;
}

/// <summary>One chest off the way (ChestCrawl's walk-reach-open-Loot All on that chest only); the step resumes after.</summary>
internal sealed class ChestDetourTask(int chest, int budgetTicks) : TaskExec
{
    private ChestCrawl crawl;
    private int ticks;
    public long Coins;
    private long before;

    public long Value => crawl?.Value ?? 0;

    public override void Start(Player p)
    {
        before = Purse.Copper(p);
        crawl = new ChestCrawl(Nav, (i, _) => i == chest ? 1f : null);
        if (!crawl.Next(p)) Result = "fail: no chest";
    }

    public override void Control(Player p)
    {
        if (Result != null) return;
        if (crawl.Step(p, budgetTicks, ++ticks / 60.0))
            Result = crawl.Opened > 0 ? "success" : "skipped";
        Coins = Purse.Copper(p) - before;
    }

    public override object Detail => new { chest, crawl?.Log };

    public override bool UsesItem => crawl?.Chest >= 0 && Nav.Arrived;
}
