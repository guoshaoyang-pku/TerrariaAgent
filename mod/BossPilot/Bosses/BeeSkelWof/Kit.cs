using System.Linq;
using Terraria;
using Terraria.ID;
using BossPilot.Common;

namespace BossPilot.Bosses.BeeSkelWof;

/// <summary>
/// Loadout helpers for the Queen Bee / Skeletron / Wall of Flesh plans. Every
/// attempt starts from an empty character (inventory, armor, accessories), so
/// a previous attempt's kit never leaks into the next one.
/// </summary>
public static class Kit
{
    public sealed record Tier(
        int Weapon, int Ammo, int AmmoStack,
        int Head, int Body, int Legs,
        int[] Accessories, int[] Buffs, int Life, int Mana = 20, int Potion = ItemID.LesserHealingPotion);

    /// <summary>
    /// Master variant of a pre-hardmode tier: the Master-only accessory slot takes the evil boss's
    /// Expert item (beaten before Queen Bee / Skeletron / the Wall of Flesh), life is at the 400
    /// crystal cap and Endurance joins the potions. The Eye of Cthulhu's Shield of Cthulhu (a tap dash
    /// the planner models) replaces the Aglet.
    /// </summary>
    public static Tier Master(Tier t) => t with
    {
        Accessories = [.. t.Accessories.Select(a => a == ItemID.Aglet ? ItemID.EoCShield : a),
            .. t.Accessories.Contains(ItemID.Aglet) ? (int[])[] : [ItemID.EoCShield],
            WorldGen.crimson ? ItemID.BrainOfConfusion : ItemID.WormScarf],
        Buffs = [.. t.Buffs, BuffID.Endurance],
        Life = 400,
    };

    public static void Apply(Player p, Tier t, double seconds)
    {
        for (int i = 0; i < p.inventory.Length; i++) p.inventory[i].TurnToAir();
        for (int i = 0; i < p.armor.Length; i++) p.armor[i].TurnToAir();
        for (int i = 0; i < p.dye.Length; i++) p.dye[i].TurnToAir();
        for (int i = 0; i < p.miscEquips.Length; i++) p.miscEquips[i].TurnToAir();

        p.inventory[0].SetDefaults(t.Weapon);
        if (p.inventory[0].consumable) p.inventory[0].stack = 99; // thrown weapons (Grenades): a shop's worth
        if (t.Ammo > 0)
        {
            // Ammo slots (54-57) are drawn from first; two full stacks cover any fight length.
            p.inventory[54].SetDefaults(t.Ammo);
            p.inventory[54].stack = t.AmmoStack;
            p.inventory[55].SetDefaults(t.Ammo);
            p.inventory[55].stack = t.AmmoStack;
        }
        p.inventory[1].SetDefaults(t.Potion);
        p.inventory[1].stack = 10;

        p.armor[0].SetDefaults(t.Head);
        p.armor[1].SetDefaults(t.Body);
        p.armor[2].SetDefaults(t.Legs);
        // Accessory slots armor[3..9]: 3..7 always, 8 with the Demon Heart in Expert/Master, 9 in Master.
        // These bosses come before the Wall of Flesh: no Demon Heart yet (a hardmode kit may have set it).
        p.extraAccessory = false;
        int next = 0;
        for (int slot = 3; slot <= 9 && next < t.Accessories.Length; slot++)
            if (p.IsItemSlotUnlockedAndUsable(slot)) p.armor[slot].SetDefaults(t.Accessories[next++]);

        int duration = (int)(seconds * 60) + 3600;
        foreach (int b in t.Buffs) p.AddBuff(b, duration);

        LoadoutGiver.SetMaxStats(p, t.Life, t.Mana);
        p.selectedItem = 0;
    }
}
