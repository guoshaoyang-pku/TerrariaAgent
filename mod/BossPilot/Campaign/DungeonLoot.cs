using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// After Skeletron, the WR's dungeon run (docs/kb/wr_runs/dungeon_loot/reference.md, video 814-942 s): no camping for Bones
/// but a descent through the dungeon opening its Gold Chests with Golden Keys (5 chests, 3 keys: Muramasa, Cobalt Shield,
/// 6 Recall Potions, Dynamite), the Bones (31) from what is killed on the way, 128 s in all. Here: the dungeon's chests
/// read off the map (the census: each seed's plain wooden dungeon chests hold a Golden Key; s47 two, s55 one), the key
/// chests first, then the locked Gold Chests by what they hold (Cobalt Shield, then Muramasa, then the rest), ChestCrawl's
/// walk-reach-open with the key's unlock; the combat layer kills on the way and the Bones it drops are picked up in
/// passing. Done when no key and no key chest is left, everything wanted is held, or the step's time runs out (the
/// route's k_bones after it farms what is still missing).
/// </summary>
internal sealed class DungeonLootTask(string options = null) : Step
{
    private ChestCrawl crawl;
    private int bones0, keys0;
    private readonly List<string> got = [];
    private string why;

    /// <summary>Items logged as got (route target "all": a spare key opens any locked chest, not only one with Recall Potions).</summary>
    private static readonly int[] Wanted = [ItemID.CobaltShield, ItemID.Muramasa];

    private static bool InDungeon(Chest c) => Main.wallDungeon[Main.tile[c.x, c.y].WallType];

    private static bool KeyChest(Chest c) => c.item.Any(it => it != null && it.type == ItemID.GoldenKey);


    public override void Start(Player p)
    {
        bones0 = Bag.Count(p, ItemID.Bone);
        keys0 = Bag.Count(p, ItemID.GoldenKey);
        crawl = new ChestCrawl(Nav, (i, c) =>
        {
            if (!InDungeon(c)) return null;
            bool locked = Chest.IsLocked(c.x, c.y);
            // A key chest within 300 tiles (across plus down) of the entrance: s47's is 116 away, s55's only one ~1050 (never
            // reached in 3 attempts, bl3-bl5), so a seed like s55 skips the run at once.
            if (!locked) return KeyChest(c) && Math.Abs(c.x - Main.dungeonX) + Math.Abs(c.y - Main.dungeonY) <= 300 ? 1f : null;
            if (!ChestCrawl.KeyOpens(p, c.x, c.y)) return null;
            // The shield first wherever it is (knockback immunity: most hell lava deaths were knockbacks), then the Muramasa,
            // then Recall Potions; a second of what is held only for its potions.
            bool Holds(int t) => Bag.Count(p, t) + p.armor.Count(a => a.type == t) > 0;
            bool Has(int t) => c.item.Any(it => it != null && it.type == t);
            if (Has(ItemID.CobaltShield) && !Holds(ItemID.CobaltShield)) return 0.3f;
            if (Has(ItemID.Muramasa) && !Holds(ItemID.Muramasa)) return 0.6f;
            return Has(ItemID.RecallPotion) ? 1f : options?.Contains("all") == true ? 2f : null;
        }, unlock: true);
        Next(p);
    }

    private TaskExec walk;
    private int walks;
    private bool retried;

    private void Next(Player p)
    {
        // Shut in where the step starts (bl2 s55: k_loot's spot under Skeletron's arena, "no path: exhausted" to every
        // chest): the landmark walk to the dungeon's entrance (as dungeon_bones), then the chests given up are tried again;
        // that failing too, home by the recall item and the walk again.
        if (crawl.Log.Count > 0 && crawl.Log[^1].ToString().Contains("exhausted") && walks < 2)
        {
            walks++;
            walk = walks == 1 || HomeTask.RecallSlot(p) < 0 ? TaskExec.Create(new ExploreTask { Type = "landmark", Target = "dungeon", Start = "continue" }) : new HomeTask();
            walk.Nav.Threats = Nav.Threats;
            walk.Nav.Log = Nav.Log;
            if (walk is Step st) st.Combat = Combat;
            Nav.Log?.Invoke($"dungeon loot: shut in, {(walk is HomeTask ? "home by recall" : "walking to the entrance")}");
            walk.Start(p);
            return;
        }
        // Route target "retry": the chests given up once more from where the pilot is now (bl2 s47_9: the far key chest out of
        // the planner's reach from the deep start; bl4: reached on the retry in 3 of 16 s47 runs, +30 s median).
        if (!crawl.Next(p) && crawl.Skipped > 0 && !retried && options?.Contains("retry") == true)
        {
            retried = true;
            crawl.Forgive();
            Nav.Log?.Invoke("dungeon loot: the skipped chests again");
            if (crawl.Next(p)) return;
        }
        else if (crawl.Chest >= 0) return;
        if (crawl.Chest < 0) Finish(p, Bag.Count(p, ItemID.GoldenKey) > 0 ? "no wanted chest left for the keys held" : "no key and no key chest left");
    }

    private void Finish(Player p, string reason)
    {
        why = reason;
        Nav.Log?.Invoke($"dungeon loot: {reason}; opened {crawl.Opened}, skipped {crawl.Skipped}, keys {keys0} -> {Bag.Count(p, ItemID.GoldenKey)}, bones {Bag.Count(p, ItemID.Bone) - bones0}, got {string.Join(", ", got)}");
        Result = crawl.Opened > 0 ? "success" : "fail: " + reason;
    }

    public override void Control(Player p)
    {
        Tick++;
        if (Result != null) return;
        // Bones and Golden Keys sell for little: kept from Bag.MakeRoom (bl1: a key looted, gone at the locked chest).
        for (int i = 0; i < 50; i++)
            if (p.inventory[i].type is ItemID.Bone or ItemID.GoldenKey) p.inventory[i].favorited = true;
        // Room for a chest's Loot All (a full bag leaves the key in the chest, and the crawl counts it opened).
        if (Tick % 60 == 0 && Bag.FreeSlots(p) < 8 && p.itemAnimation == 0 && Main.mouseItem.IsAir) Bag.MakeRoom(p, 8);
        if (walk != null)
        {
            if (walk.Result == null)
            {
                walk.Control(p);
                return;
            }
            Nav.Log?.Invoke($"dungeon loot: walk {walk.Result}");
            bool home = walk is HomeTask;
            walk = null;
            crawl.Forgive();
            crawl.Log.Add(new { walk = home ? "home" : "entrance" });
            if (home) walks = 1; // from home: the entrance walk next
            Next(p);
            return;
        }
        var before = new HashSet<int>(Wanted.Where(t => Bag.Count(p, t) > 0));
        // 180 s to reach a chest (s47's key and Shield ~50 s each from the entrance; a respawn's walk from home ~160 s more:
        // 90 s cut it, bl5 s47_1).
        if (!crawl.Step(p, 60 * 180, Tick / 60.0)) return;
        foreach (int t in Wanted)
            if (!before.Contains(t) && Bag.Count(p, t) > 0) got.Add(Lang.GetItemNameValue(t));
        // The shield on at once (it is the reason for the trip).
        if (Bag.Count(p, ItemID.CobaltShield) > 0) Bag.Equip(p);
        Next(p);
    }

    public override bool UsesItem => crawl?.Chest >= 0 && Nav.Arrived;
    public override string Mode => "loot:" + Nav.Mode;
    public override object Detail => new { opened = crawl?.Opened, skipped = crawl?.Skipped, keys0, keys = Bag.Count(Main.LocalPlayer, ItemID.GoldenKey), bones = Bag.Count(Main.LocalPlayer, ItemID.Bone) - bones0, got, why, log = crawl?.Log };
}
