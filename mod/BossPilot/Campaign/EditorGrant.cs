using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.UI;

namespace BossPilot.Campaign;

/// <summary>
/// The from-scratch route's editor grants (segment field "grant"): what the route's resource plan is still short of,
/// given the way an editor would, logged with the step and the reason. Only the shortfall against what is held; the
/// cheat audit is disarmed for the grant itself, which is reported apart (row and summary "editor_grants") so that the
/// audit stays 0 for everything else and the grant total can be driven down batch by batch. Weapons, ammo and explosives
/// come from loot, the shops or crafting only: any given here is counted apart (summary "weapon_grants"), and a run with
/// one does not count.
/// </summary>
internal static class EditorGrant
{
    public sealed record Entry(string item, int n, string step, string reason, bool weapon = false);

    /// <summary>Does damage, is shot, or is an explosive; a block that doubles as ammo (Sand) is not one.</summary>
    public static bool IsWeapon(int type)
    {
        var it = new Item();
        it.SetDefaults(type);
        return ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn[type] || it.createTile < 0 && (it.damage > 0 || it.ammo > 0);
    }

    public static List<Entry> Apply(Player p, CampaignSegment s)
    {
        var log = new List<Entry>();
        bool armed = CheatAudit.Armed;
        CheatAudit.Armed = false;
        try
        {
            foreach ((string name, int want) in s.Grant)
            {
                if (name == "Copper")
                {
                    long short_ = want - Purse.Copper(p);
                    if (short_ <= 0) continue;
                    long left = short_;
                    foreach ((int coin, long value) in new[] { (ItemID.PlatinumCoin, 1000000L), (ItemID.GoldCoin, 10000L), (ItemID.SilverCoin, 100L), (ItemID.CopperCoin, 1L) })
                    {
                        int k = (int)(left / value);
                        if (k > 0) Give(p, coin, k);
                        left -= k * value;
                    }
                    log.Add(new Entry("Copper", (int)short_, s.Label, s.GrantWhy));
                    continue;
                }
                // "A|B|C": any of them held or worn counts; the last (the cheapest, as the route lists them) is given.
                string[] alts = name.Split('|');
                var ids = new List<int>();
                foreach (string a in alts)
                    if (ItemID.Search.TryGetId(a, out int id)) ids.Add(id);
                    else Console.Error.WriteLine($"[BossPilot] campaign: grant: unknown item {a}");
                if (ids.Count == 0) continue;
                int held = 0;
                foreach (int id in ids) held += Bag.Owned(p, id);
                int n = want - held;
                if (n <= 0) continue;
                int given = Give(p, ids[^1], n);
                log.Add(new Entry(alts[^1], given, s.Label, s.GrantWhy, IsWeapon(ids[^1])));
            }
        }
        finally
        {
            CheatAudit.Armed = armed;
        }
        foreach (Entry e in log)
            Console.WriteLine($"[BossPilot] campaign: editor grant {e.item} x{e.n} at {e.step} ({e.reason})");
        return log;
    }

    /// <summary>Into the bag as a pickup goes (stacks first, then free slots); what does not fit is not given.</summary>
    private static int Give(Player p, int type, int n)
    {
        int given = 0;
        var probe = new Item();
        probe.SetDefaults(type);
        int max = Math.Max(1, probe.maxStack);
        while (given < n)
        {
            var it = new Item();
            it.SetDefaults(type);
            it.stack = Math.Min(max, n - given);
            int want = it.stack;
            Item rest = p.GetItem(p.whoAmI, it, GetItemSettings.InventoryEntityToPlayerInventorySettings);
            int took = want - (rest.IsAir ? 0 : rest.stack);
            given += took;
            if (took < want) break;
        }
        return given;
    }
}
