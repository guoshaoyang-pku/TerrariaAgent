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
    /// What the bag would fetch at a shop (Item.value / 5 per item: Player.SellItem), not counting coins,
    /// equipped gear, the kit slots' tools, ammo and route materials; the biggest stacks by value.
    /// </summary>
    public static (long total, List<object> top) Sellable(Player p)
    {
        var rows = new List<(string name, long value)>();
        for (int i = 0; i < 50; i++)
        {
            Item it = p.inventory[i];
            if (it.IsAir || it.IsACoin || it.value <= 0 || it.ammo > 0 || it.pick > 0 || it.axe > 0 || it.hammer > 0 || it.damage > 0 && it.useAmmo != AmmoID.None) continue;
            if (Bag.RouteItems.Contains(it.type) || ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn[it.type]) continue;
            rows.Add((Bag.Name(it.type) + (it.stack > 1 ? " x" + it.stack : ""), (long)it.value / 5 * it.stack));
        }
        return (rows.Sum(r => r.value), rows.OrderByDescending(r => r.value).Take(8).Select(r => (object)new { item = r.name, sells_for = Text(r.value) }).ToList());
    }
}

/// <summary>
/// Opens chests one after another with the owner's navigator (ChestTask's walk-reach-open-Loot All), the
/// nearest first by travel estimate times a per-chest weight; `pick` filters and weights (null = skip).
/// </summary>
internal sealed class ChestCrawl(Navigator nav, Func<int, Chest, float?> pick)
{
    public readonly List<object> Log = [];
    public readonly List<string> Accessories = [];
    public int Opened, Skipped;
    public int Chest = -1;
    private readonly HashSet<int> done = [];
    private int openTicks, reachTicks;

    /// <summary>Picks the next chest; false when none is left.</summary>
    public bool Next(Player p)
    {
        Point at = Navigator.NodeOf(p);
        Chest = -1;
        float best = float.MaxValue;
        for (int i = 0; i < Main.maxChests; i++)
        {
            Chest c = Main.chest[i];
            if (c == null || done.Contains(i)) continue;
            Tile t = Main.tile[c.x, c.y];
            if (!t.HasTile || !TileID.Sets.BasicChest[t.TileType] || Terraria.Chest.IsLocked(c.x, c.y)) continue;
            if (!c.item.Any(it => it != null && !it.IsAir)) continue;
            if (pick(i, c) is not float w) continue;
            float d = Resources.TravelEstimate(at, new Point(c.x, c.y)) * w;
            if (d < best)
            {
                best = d;
                Chest = i;
            }
        }
        if (Chest < 0) return false;
        Chest ch = Main.chest[Chest];
        nav.Log?.Invoke($"chest {Chest} at {ch.x},{ch.y}: target (weighted estimate {best:F0})");
        nav.SetGoal(new ReachGoal([new Point(ch.x, ch.y), new Point(ch.x + 1, ch.y), new Point(ch.x, ch.y + 1), new Point(ch.x + 1, ch.y + 1)]));
        openTicks = reachTicks = 0;
        return true;
    }

    /// <summary>One tick toward the current chest; true when it was looted or given up this tick.</summary>
    public bool Step(Player p, int reachBudget, double t)
    {
        Chest c = Main.chest[Chest];
        if (!nav.Arrived)
        {
            nav.Control(p);
            if (nav.Failure != null || ++reachTicks > reachBudget)
            {
                string why = nav.Failure != null ? "unreachable: " + nav.Failure : $"not reached in {reachBudget / 60} s";
                Log.Add(new { chest = Chest, at = new[] { c.x, c.y }, t = Math.Round(t, 1), result = why });
                nav.Log?.Invoke($"chest {Chest}: skipped, {why}");
                done.Add(Chest);
                Skipped++;
                return true;
            }
            return false;
        }
        // In reach: a right click (TileInteractionsUse), else the same state change directly.
        openTicks++;
        if (p.chest != Chest)
        {
            if (p.velocity.X > 0.3f) p.controlLeft = true;
            else if (p.velocity.X < -0.3f) p.controlRight = true;
            Navigator.Aim(new Point(c.x, c.y));
            p.controlUseTile = openTicks % 2 == 1;
            if (openTicks > 30) p.OpenChest(c.x, c.y, Chest);
            return false;
        }
        long before = Purse.Copper(p);
        var items = c.item.Where(it => it != null && !it.IsAir).Select(it => it.stack > 1 ? $"{Bag.Name(it.type)} x{it.stack}" : Bag.Name(it.type)).ToList();
        foreach (Item it in c.item)
            if (it != null && !it.IsAir && it.accessory) Accessories.Add(Bag.Name(it.type));
        Tile tile = Main.tile[c.x, c.y];
        ChestUI.LootAll();
        p.chest = -1;
        Main.playerInventory = false;
        done.Add(Chest);
        Opened++;
        Log.Add(new { chest = Chest, at = new[] { c.x, c.y }, style = tile.TileFrameX / 36, t = Math.Round(t, 1), coins = Purse.Text(Purse.Copper(p) - before), items });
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
internal sealed class JungleAccessoriesTask(double budgetSeconds, int maxChests, Dictionary<int, int> target) : Step
{
    private static readonly int[] JungleTiles = [TileID.JungleGrass, TileID.Mud, TileID.Hive, TileID.RichMahogany, TileID.LivingMahogany, TileID.LivingMahoganyLeaves];
    private ChestCrawl crawl;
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

    private static bool InJungle(int x, int y)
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
            if (Array.IndexOf(JungleTiles, (int)t.TileType) >= 0) hit++;
        }
        return solid > 0 && hit * 5 >= solid;
    }

    private uint start;
    /// <summary>Game seconds since Start (Control is not called on every tick: fights and rescues take some).</summary>
    private double Seconds => (Main.GameUpdateCount - start) / 60.0;

    public override void Start(Player p)
    {
        start = Main.GameUpdateCount;
        coins0 = Purse.Copper(p);
        // Containers style 8 Rich Mahogany, 10 Ivy: the jungle's own chests count as 60% of their distance.
        crawl = new ChestCrawl(Nav, (_, c) =>
        {
            Tile t = Main.tile[c.x, c.y];
            if (t.TileType == TileID.Containers2 || !InJungle(c.x, c.y)) return null;
            int style = t.TileFrameX / 36;
            return style is 8 or 10 ? 0.6f : 1f;
        });
        if (!crawl.Next(p)) Finish(p, "fail: no jungle chest");
    }

    private bool Targets(Player p) => target.Count > 0 && target.All(kv => Bag.Count(p, kv.Key) + p.armor.Count(a => a.type == kv.Key) >= kv.Value);

    public override void Control(Player p)
    {
        Tick++;
        double t = Seconds;
        arrivals.Update(t);
        if (t >= budgetSeconds)
        {
            Finish(p, "success", "time budget");
            return;
        }
        // The first chest gets what is left of the budget (it is the walk to the jungle), later ones 2 minutes.
        if (!crawl.Step(p, (int)(Math.Min(budgetSeconds - t, crawl.Opened + crawl.Skipped > 0 ? 120 : 1e6) * 60) + 1, t)) return;
        if (Targets(p)) Finish(p, "success", "targets held");
        // Under 15 s left reaches no other chest: done.
        else if (budgetSeconds - t < 15) Finish(p, "success", "time budget");
        else if (crawl.Opened >= maxChests) Finish(p, "success", $"{maxChests} chests");
        else if (!crawl.Next(p)) Finish(p, crawl.Opened > 0 ? "success" : "fail: no reachable jungle chest", "no more jungle chests");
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

    public override bool UsesItem => crawl != null && crawl.Chest >= 0 && Nav.Arrived;

    public override object Detail => new
    {
        why, seconds = Math.Round(Seconds, 1), budget_s = budgetSeconds,
        opened = crawl?.Opened, skipped = crawl?.Skipped, accessories = crawl?.Accessories, equipped,
        worn = Main.LocalPlayer.armor.Skip(3).Take(7).Where(a => !a.IsAir).Select(a => Bag.Name(a.type)).ToArray(),
        accessories_in_bag = bagOnly,
        coins_gained = crawl == null ? null : Purse.Text(Purse.Copper(Main.LocalPlayer) - coins0), coins = Purse.Text(Purse.Copper(Main.LocalPlayer)),
        town_arrivals_s = arrivals.Seen, chests = crawl?.Log,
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
internal sealed class BuyDynamiteTask(int count, HashSet<int> sell, double explosiveBudgetSeconds) : Step
{
    private enum Phase { Explosive, Wait, Buy }

    private Phase phase = Phase.Wait;
    private ChestCrawl crawl;
    private ShopTask shop, merchantShop;
    private object gunSale;
    private long coins0, coinsAtShop, unitPrice;
    private int held0, boughtN;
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
        held0 = Bag.Count(p, ItemID.Dynamite);
        explosives0 = p.inventory.Take(58).Where(it => !it.IsAir && ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn[it.type]).Select(it => $"{Bag.Name(it.type)} x{it.stack}").ToArray();
        merchant0 = NPC.AnyNPCs(NPCID.Merchant);
        demo0 = NPC.AnyNPCs(NPCID.Demolitionist);
        if (held0 >= count)
        {
            Result = "success";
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
                if (NPC.AnyNPCs(NPCID.Demolitionist))
                {
                    phase = Phase.Buy;
                    shopAt = t;
                    coinsAtShop = Purse.Copper(p);
                    shop = new ShopTask(NPCID.Demolitionist, new() { [ItemID.Dynamite] = count }, sell);
                    shop.Nav.Threats = Nav.Threats;
                    shop.Nav.Log = Nav.Log;
                    shop.Combat = Combat;
                    shop.Start(p);
                    return;
                }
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
                // The price while talking to him (Player.GetItemExpectedPrice: his happiness adjusts it).
                if (p.talkNPC >= 0 && Main.npc[p.talkNPC].type == NPCID.Demolitionist)
                {
                    p.GetItemExpectedPrice(new Item(ItemID.Dynamite), out _, out long buy);
                    unitPrice = buy;
                }
                shop.Control(p);
                if (shop.Result == null) return;
                boughtN = Bag.Count(p, ItemID.Dynamite) - held0;
                int held = Bag.Count(p, ItemID.Dynamite);
                Result = held >= count ? "success"
                    : unitPrice > 0 && Purse.Copper(p) < unitPrice ? $"fail: money: {held}/{count} Dynamite, short {Purse.Text((count - held) * unitPrice - Purse.Copper(p))}"
                    : "fail: " + shop.Result;
                return;
        }
    }

    public override bool UsesItem => merchantShop != null ? merchantShop.UsesItem : phase == Phase.Buy ? shop.UsesItem : phase == Phase.Explosive && crawl.Chest >= 0 && Nav.Arrived;

    public override object Detail
    {
        get
        {
            Player p = Main.LocalPlayer;
            int missing = Math.Max(0, count - Bag.Count(p, ItemID.Dynamite));
            long unit = unitPrice > 0 ? unitPrice : 2000;
            var (sellable, top) = Purse.Sellable(p);
            int rooms = HouseTask.Planned.Values.Where(h => h is { Length: 3 }).Sum(h => h[2]);
            return new
            {
                count, held = Bag.Count(p, ItemID.Dynamite), bought = boughtN,
                coins_start = Purse.Text(coins0), coins_at_shop = shop == null ? null : Purse.Text(coinsAtShop), coins_end = Purse.Text(Purse.Copper(p)),
                price_each = unitPrice > 0 ? Purse.Text(unitPrice) : null, spent = shop == null ? null : Purse.Text(coinsAtShop - Purse.Copper(p)),
                short_by = missing > 0 ? Purse.Text(missing * unit - Purse.Copper(p)) : null,
                sellable = Purse.Text(sellable), sellable_top = top,
                clock_start = clock0, explosives_at_start = explosives0, merchant_present_at_start = merchant0, demolitionist_present_at_start = demo0,
                merchant_at_s = merchantAt.HasValue ? Math.Round(merchantAt.Value, 1) : (double?)null,
                demolitionist_at_s = demoAt.HasValue ? Math.Round(demoAt.Value, 1) : (double?)null,
                shop_at_s = shopAt.HasValue ? Math.Round(shopAt.Value, 1) : (double?)null,
                rooms, town = Main.npc.Where(n => n.active && n.townNPC).Select(n => $"{Lang.GetNPCNameValue(n.type)}{(n.homeless ? " (homeless)" : "")}").ToArray(),
                explosive_search = crawl?.Log, note, gun_sale = gunSale, shop = shop?.Detail,
            };
        }
    }
}
