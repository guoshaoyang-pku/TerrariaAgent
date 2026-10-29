using Terraria;
using Terraria.ID;
using BossPilot.Common;

namespace BossPilot.Bosses.JungleTempleOcean;

/// <summary>A complete pilot kit: gun + ammo, armor, accessories, buffs, max life.</summary>
public sealed record Kit(int Gun, int Ammo, int[] Armor, int[] Accessories, int[] Buffs, int Life);

/// <summary>Applies kits and the hardmode world flags these bosses assume.</summary>
public static class Kits
{
    /// <summary>Standard speedrun potions for a hardmode boss (all brewable before Plantera).</summary>
    public static readonly int[] StandardBuffs =
    [
        BuffID.Ironskin, BuffID.Regeneration, BuffID.Swiftness, BuffID.Endurance,
        BuffID.Wrath, BuffID.Rage, BuffID.Lifeforce, BuffID.AmmoReservation, BuffID.WellFed,
    ];

    /// <summary>
    /// The world's evil bullet (Ichor, -15 defense, or Cursed) for bosses with parts that do not
    /// end the fight: a Chlorophyte bullet locks onto the first damageable NPC within 300 px of it
    /// and homes on that for good, so Golem's fists and Plantera's tentacles took a third or more
    /// of the damage.
    /// </summary>
    public static int EvilBullet => WorldGen.crimson ? ItemID.IchorBullet : ItemID.CursedBullet;

    public static void Apply(Player p, Kit kit, ScenarioConfig s)
    {
        for (int i = 0; i < 58; i++) p.inventory[i].TurnToAir();
        for (int i = 0; i < p.armor.Length; i++) p.armor[i] = new Item();
        for (int i = 0; i < p.dye.Length; i++) p.dye[i] = new Item();
        for (int i = 0; i < p.miscEquips.Length; i++) p.miscEquips[i] = new Item();

        p.inventory[0].SetDefaults(kit.Gun);
        p.inventory[54].SetDefaults(kit.Ammo);
        p.inventory[54].stack = p.inventory[54].maxStack;
        p.inventory[55].SetDefaults(kit.Ammo);
        p.inventory[55].stack = p.inventory[55].maxStack;
        // Every speedrunner carries healing potions; the pilot quaffs one below half life.
        p.inventory[9].SetDefaults(ItemID.GreaterHealingPotion);
        p.inventory[9].stack = 10;
        for (int i = 0; i < kit.Armor.Length && i < 3; i++) p.armor[i].SetDefaults(kit.Armor[i]);
        // Every unlocked accessory slot: 3..7, 8 (Demon Heart, eaten after the Wall of Flesh in
        // Expert/Master) and 9 (Master), the extra ones with the evil boss's Expert item and the Shield
        // of Cthulhu (a tap dash the planner models).
        p.extraAccessory = Main.expertMode;
        int[] accessories = Main.expertMode
            ? [.. kit.Accessories, WorldGen.crimson ? ItemID.BrainOfConfusion : ItemID.WormScarf, ItemID.EoCShield]
            : kit.Accessories;
        int next = 0;
        for (int slot = 3; slot <= 9 && next < accessories.Length; slot++)
            if (p.IsItemSlotUnlockedAndUsable(slot)) p.armor[slot].SetDefaults(accessories[next++]);
        p.selectedItem = 0;

        LoadoutGiver.SetMaxStats(p, kit.Life, 20);
        int duration = (int)(s.MaxDurationSeconds * 60) + 3600;
        foreach (int b in kit.Buffs) p.AddBuff(b, duration);
        p.statLife = p.statLifeMax2;
    }

    /// <summary>World state of the boss's place in progression (Classic difficulty is left untouched).</summary>
    public static void Hardmode(bool plantDown, bool golemDown)
    {
        Main.hardMode = true;
        NPC.downedMechBoss1 = NPC.downedMechBoss2 = NPC.downedMechBoss3 = NPC.downedMechBossAny = true;
        NPC.downedPlantBoss = plantDown;
        NPC.downedGolemBoss = golemDown;
        // An invasion started during an earlier attempt (e.g. a Martian probe) must not carry over.
        Main.invasionType = 0;
        Main.invasionSize = 0;
        Main.invasionDelay = 0;
    }
}
