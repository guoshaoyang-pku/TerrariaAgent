using System.Linq;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace BossPilot.Campaign;

/// <summary>A new Classic (softcore) character, made the way UICharacterCreation makes one.</summary>
internal static class Character
{
    /// <summary>
    /// The starting kit of a non-Journey character: Copper Shortsword, Copper Pickaxe and Copper Axe with a
    /// random prefix each (UICharacterCreation.SetupPlayerStatsAndInventoryBasedOnDifficulty), then the
    /// mods' starting items (PlayerLoader.GetStartingItems / SetStartInventory, none for BossPilot). Life
    /// and mana stay at a new player's 100 / 20. Returns what the character starts with, for the report.
    /// </summary>
    public static object SetupNew(Player p)
    {
        for (int i = 0; i < p.inventory.Length; i++) p.inventory[i].TurnToAir();
        int n = 0;
        foreach (int type in new[] { ItemID.CopperShortsword, ItemID.CopperPickaxe, ItemID.CopperAxe })
        {
            p.inventory[n].SetDefaults(type);
            p.inventory[n++].Prefix(-1);
        }
        var vanilla = p.inventory.Where(x => !x.IsAir).Select(x => x.Clone());
        PlayerLoader.SetStartInventory(p, PlayerLoader.GetStartingItems(p, vanilla));
        p.selectedItem = 0;
        return new
        {
            items = p.inventory.Where(x => !x.IsAir).Select(x => $"{Lang.GetItemNameValue(x.type)}{(x.prefix > 0 ? $" ({Lang.prefix[x.prefix].Value})" : "")}").ToArray(),
            life_max = p.statLifeMax,
            mana_max = p.statManaMax,
            difficulty = p.difficulty,
        };
    }
}
