using Terraria;
using Terraria.ID;
using BossPilot.Common;

namespace BossPilot.Bosses.EvilDeer;

/// <summary>Loadout helpers: the pilot persists across attempts, so every slot a kit uses is rewritten.</summary>
public static class Kit
{
    /// <summary>Clears hotbar, ammo slots, armor and accessories.</summary>
    public static void Reset(Player p)
    {
        // Every slot: leftovers from another plan's kit (ammo, potions, bait) change what the kernel picks.
        for (int i = 0; i < 58; i++) p.inventory[i].TurnToAir();
        for (int i = 0; i < 10; i++) p.armor[i] = new Item();
        p.selectedItem = 0;
    }

    public static void Hotbar(Player p, int slot, int type, int stack = 1)
    {
        p.inventory[slot].SetDefaults(type);
        p.inventory[slot].stack = stack;
    }

    public static void Ammo(Player p, int type, int stack = 999)
    {
        for (int i = 54; i < 58; i++)
            if (p.inventory[i].IsAir)
            {
                p.inventory[i].SetDefaults(type);
                p.inventory[i].stack = stack;
                return;
            }
    }

    /// <summary>Lesser Healing Potions (gel, a mushroom and a bottle: what a run has by its first evil boss) in the last hotbar slot.</summary>
    public static void Potions(Player p, int stack = 10) => Hotbar(p, 9, ItemID.LesserHealingPotion, stack);

    /// <summary>Drinks below half life, the quick-heal rule of the other plan families.</summary>
    public static void Heal(Player p)
    {
        if (p.statLife < p.statLifeMax2 / 2 && p.potionDelay == 0) p.QuickHeal();
    }

    /// <summary>Armor set into slots 0-2.</summary>
    public static void Armor(Player p, int head, int body, int legs)
    {
        Equip(p, 0, head);
        Equip(p, 1, body);
        Equip(p, 2, legs);
    }

    /// <summary>
    /// Accessories into every unlocked slot (five in Classic pre-hardmode, plus the Master slot).
    /// Expert/Master add the Shield of Cthulhu (the Eye of Cthulhu comes first; its tap dash is modelled)
    /// and, for Deerclops, the evil boss's Expert item.
    /// </summary>
    public static void Accessories(Player p, params int[] types)
    {
        p.extraAccessory = false;
        if (Main.expertMode)
        {
            types = [.. types, ItemID.EoCShield];
            if (TrialRunner.Instance.Scenario?.Boss == "deerclops")
                types = [.. types, WorldGen.crimson ? ItemID.BrainOfConfusion : ItemID.WormScarf];
        }
        int next = 0;
        for (int slot = 3; slot <= 9 && next < types.Length; slot++)
            if (p.IsItemSlotUnlockedAndUsable(slot)) Equip(p, slot, types[next++]);
    }

    /// <summary>Potion buffs, as if drunk right before summoning.</summary>
    public static void Buffs(Player p, double seconds, params int[] buffs)
    {
        foreach (int b in buffs) p.AddBuff(b, (int)(seconds * 60) + 600);
    }

    private static void Equip(Player p, int slot, int type)
    {
        p.armor[slot] = new Item();
        p.armor[slot].SetDefaults(type);
    }
}
