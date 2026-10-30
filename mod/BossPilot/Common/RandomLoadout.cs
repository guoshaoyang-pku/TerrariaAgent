using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.ID;

namespace BossPilot.Common;

/// <summary>
/// Scenario loadout "random_stage": after the plan has granted its own kit, its main weapon (the
/// first non-consumable ranged or magic weapon in the hotbar) with that weapon's ammo, the armor,
/// the accessories and max life are redrawn from what a run can have when it reaches this boss
/// (docs/kb progression: drops, crafts and shops before the boss). The weapon and armor come from
/// the boss's own stage (70%) or the one before, as a run carries its newest gear; accessories
/// the best running boots so far, then the newest two stages', then every stage's. The plan's throwables (grenades), other weapons and their ammo,
/// potions and buffs stay. Each attempt of a scenario draws again, from a seed of the scenario
/// name (less any tactic suffix) and the attempt, so a run is repeatable and tactic A/Bs are paired. Weapons are ranged only: every plan aims from
/// the held weapon's shot speed (bows and guns alike), but none swings or channels. The result
/// row's `gear` records what was drawn.
/// </summary>
public static class RandomLoadout
{
    public const string Name = "random_stage";

    private sealed record Stage(int From, (int weapon, int ammo)[] Weapons, int[][] Armor, int[] Accessories, int LifeMin, int LifeMax);

    private static readonly int[] None = [];

    private static int[][] Sets(params int[][] sets) => sets;

    // Cumulative pools: a boss of progression order N draws from every stage with From <= N
    // (BossCatalog orders: 1 King Slime ... 3 evil boss ... 6 Wall of Flesh ... 9 Plantera ... 13 Moon Lord).
    private static readonly Stage[] Stages =
    [
        // From the start: ore bows and guns from the Merchant / Arms Dealer, chest accessories.
        new(1,
            [(ItemID.WoodenBow, ItemID.WoodenArrow), (ItemID.CopperBow, ItemID.WoodenArrow), (ItemID.IronBow, ItemID.FlamingArrow),
             (ItemID.SilverBow, ItemID.FlamingArrow), (ItemID.GoldBow, ItemID.FlamingArrow), (ItemID.PlatinumBow, ItemID.FlamingArrow),
             (ItemID.FlintlockPistol, ItemID.MusketBall), (ItemID.Minishark, ItemID.MusketBall)],
            Sets(None, [ItemID.CopperHelmet, ItemID.CopperChainmail, ItemID.CopperGreaves], [ItemID.IronHelmet, ItemID.IronChainmail, ItemID.IronGreaves],
                 [ItemID.SilverHelmet, ItemID.SilverChainmail, ItemID.SilverGreaves], [ItemID.GoldHelmet, ItemID.GoldChainmail, ItemID.GoldGreaves],
                 [ItemID.PlatinumHelmet, ItemID.PlatinumChainmail, ItemID.PlatinumGreaves]),
            [ItemID.HermesBoots, ItemID.CloudinaBottle, ItemID.ShinyRedBalloon, ItemID.Aglet, ItemID.AnkletoftheWind, ItemID.LuckyHorseshoe,
             ItemID.BandofRegeneration, ItemID.FlurryBoots, ItemID.BlizzardinaBottle, ItemID.SandstorminaBottle],
            100, 200),
        // After the evil boss (Queen Bee, Skeletron, Deerclops): its bow, Musket, Meteor Shot, shadow/crimson and meteor armor.
        new(4,
            [(ItemID.DemonBow, ItemID.UnholyArrow), (ItemID.TendonBow, ItemID.FlamingArrow), (ItemID.Musket, ItemID.MeteorShot),
             (ItemID.Minishark, ItemID.MeteorShot), (ItemID.SpaceGun, 0)],
            Sets([ItemID.ShadowHelmet, ItemID.ShadowScalemail, ItemID.ShadowGreaves], [ItemID.CrimsonHelmet, ItemID.CrimsonScalemail, ItemID.CrimsonGreaves],
                 [ItemID.MeteorHelmet, ItemID.MeteorSuit, ItemID.MeteorLeggings], [ItemID.FossilHelm, ItemID.FossilShirt, ItemID.FossilPants]),
            [ItemID.CloudinaBalloon, ItemID.BlueHorseshoeBalloon, ItemID.FrogLeg, ItemID.CobaltShield],
            160, 300),
        // The Wall: hellstone weapons, Necro (Skeletron's dungeon) and Molten armor.
        new(6,
            [(ItemID.MoltenFury, ItemID.HellfireArrow), (ItemID.HellwingBow, ItemID.WoodenArrow), (ItemID.PhoenixBlaster, ItemID.MeteorShot),
             (ItemID.BeesKnees, ItemID.WoodenArrow)],
            Sets([ItemID.NecroHelmet, ItemID.NecroBreastplate, ItemID.NecroGreaves], [ItemID.MoltenHelmet, ItemID.MoltenBreastplate, ItemID.MoltenGreaves]),
            [ItemID.LightningBoots, ItemID.ObsidianShield, ItemID.BundleofBalloons],
            260, 400),
        // Early hardmode (Queen Slime, the mechs): ore repeaters, Shotgun, cursed/ichor ammo. No wings before Golem (RouteGear).
        new(7,
            [(ItemID.CobaltRepeater, ItemID.CursedArrow), (ItemID.MythrilRepeater, ItemID.IchorArrow), (ItemID.AdamantiteRepeater, ItemID.CursedArrow),
             (ItemID.Shotgun, ItemID.SilverBullet), (ItemID.ClockworkAssaultRifle, ItemID.CursedBullet), (ItemID.DaedalusStormbow, ItemID.HolyArrow)],
            Sets([ItemID.CobaltHelmet, ItemID.CobaltBreastplate, ItemID.CobaltLeggings], [ItemID.MythrilHelmet, ItemID.MythrilChainmail, ItemID.MythrilGreaves],
                 [ItemID.AdamantiteMask, ItemID.AdamantiteBreastplate, ItemID.AdamantiteLeggings], [ItemID.TitaniumHelmet, ItemID.TitaniumBreastplate, ItemID.TitaniumLeggings]),
            [ItemID.RangerEmblem, ItemID.CrossNecklace, ItemID.FrostsparkBoots],
            400, 460),
        // After the mechs (Plantera): Megashark, hallowed and chlorophyte gear; never homing Chlorophyte ammo (RouteGear).
        new(9,
            [(ItemID.Megashark, ItemID.CrystalBullet), (ItemID.HallowedRepeater, ItemID.HolyArrow), (ItemID.ChlorophyteShotbow, ItemID.HolyArrow)],
            Sets([ItemID.HallowedHelmet, ItemID.HallowedPlateMail, ItemID.HallowedGreaves], [ItemID.ChlorophyteHelmet, ItemID.ChlorophytePlateMail, ItemID.ChlorophyteGreaves]),
            [ItemID.AvengerEmblem, ItemID.MagicQuiver],
            450, 500),
        // After Plantera (Golem, Duke, Empress): Venus Magnum, Tactical Shotgun, Sniper Rifle, Pulse Bow, Shroomite.
        new(10,
            [(ItemID.VenusMagnum, ItemID.CrystalBullet), (ItemID.TacticalShotgun, ItemID.CrystalBullet), (ItemID.SniperRifle, ItemID.CrystalBullet),
             (ItemID.PulseBow, ItemID.HolyArrow)],
            Sets([ItemID.ShroomiteHelmet, ItemID.ShroomiteBreastplate, ItemID.ShroomiteLeggings]),
            [ItemID.SniperScope],
            500, 500),
        // After Golem (Duke, the Empress): its Stynger, Beetle Wings (beetle husks), Destroyer Emblem.
        new(11,
            [(ItemID.Stynger, ItemID.StyngerBolt), (ItemID.VenusMagnum, ItemID.IchorBullet)],
            Sets([ItemID.ShroomiteMask, ItemID.ShroomiteBreastplate, ItemID.ShroomiteLeggings]),
            [ItemID.DestroyerEmblem, ItemID.BeetleWings],
            500, 500),
        // The Cultist: nothing new to shoot (the Chain Gun is a Frost Moon drop, off the route).
        new(12,
            [(ItemID.Megashark, ItemID.IchorBullet)],
            Sets([ItemID.ShroomiteHeadgear, ItemID.ShroomiteBreastplate, ItemID.ShroomiteLeggings]),
            [],
            500, 500),
        // After the pillars (the Moon Lord): the Vortex Beater (Vortex armor needs Luminite, after the Moon Lord).
        new(13,
            [(ItemID.VortexBeater, ItemID.IchorBullet)],
            Sets([ItemID.HallowedHelmet, ItemID.HallowedPlateMail, ItemID.HallowedGreaves]),
            [],
            500, 500),
    ];

    /// <summary>
    /// Expert and up: each boss's treasure bag has an Expert accessory, there from the next boss on
    /// (by progression order): King Slime's Royal Gel, the Eye's Shield of Cthulhu, the evil boss's
    /// Worm Scarf or Brain of Confusion, Queen Bee's Hive Pack, Skeletron's Bone Glove, Queen Slime's
    /// Volatile Gelatin, Plantera's Spore Sac, Golem's Shiny Stone, Duke's Shrimpy Truffle. A draw
    /// always wears the shield and the evil boss's item (the plans dash with the shield); the rest
    /// would push out wings and emblems, so they are not drawn.
    /// </summary>
    private static (int from, int item)[] ExpertAccessories() =>
    [
        (2, ItemID.RoyalGel), (3, ItemID.EoCShield), (4, WorldGen.crimson ? ItemID.BrainOfConfusion : ItemID.WormScarf),
        (5, ItemID.HiveBackpack), (6, ItemID.BoneGlove), (8, ItemID.VolatileGelatin), (10, ItemID.SporeSac),
        (11, ItemID.ShinyStone), (12, ItemID.ShrimpyTruffle),
    ];

    /// <summary>Running boots, worst to best; a draw keeps the best one its stage allows.</summary>
    private static readonly HashSet<int> Boots = [ItemID.HermesBoots, ItemID.FlurryBoots, ItemID.LightningBoots, ItemID.FrostsparkBoots];

    private static readonly Dictionary<string, int> attempts = [];

    /// <summary>Redraws the gear for this attempt of <paramref name="s"/>; a no-op for other loadouts.</summary>
    public static void Apply(Player p, ScenarioConfig s, BossCatalog.BossEntry boss)
    {
        if (s.Loadout != Name) return;
        int attempt = attempts.TryGetValue(s.Name, out int n) ? n : 0;
        attempts[s.Name] = attempt + 1;
        // Seeded without the tactic suffix (run_trials names it <name>.<tactic>): a tactic and the plain plan draw the same gear.
        var rng = new Random(StableHash(s.Name.Split('.')[0]) * 31 + attempt);
        Stage[] open = Stages.Where(st => st.From <= boss.ProgressionOrder).ToArray();
        Stage top = open[^1];
        Stage recent = open.Length > 1 && rng.NextDouble() >= 0.7 ? open[^2] : top;

        var (weapon, ammo) = recent.Weapons[rng.Next(recent.Weapons.Length)];
        ReplaceMainWeapon(p, weapon, ammo);

        int[][] sets = recent.Armor.Length > 0 ? recent.Armor : top.Armor;
        int[] set = sets[rng.Next(sets.Length)];
        for (int i = 0; i < 3; i++)
        {
            p.armor[i] = new Item();
            if (i < set.Length) p.armor[i].SetDefaults(set[i]);
        }

        // Boots first: every run keeps its best running boots (Hermes, Lightning, Frostspark). Then the
        // newest accessories (a run swaps early ones for emblems), then the rest, each group shuffled.
        int boots = open.SelectMany(st => st.Accessories).Where(Boots.Contains).Last();
        var newest = open.Skip(Math.Max(0, open.Length - 2)).SelectMany(st => st.Accessories).Distinct()
            .Where(a => !Boots.Contains(a)).OrderBy(_ => rng.Next()).ToList();
        var rest = open.SelectMany(st => st.Accessories).Distinct().Where(a => !Boots.Contains(a)).Except(newest).OrderBy(_ => rng.Next());
        // Then wings once there are any (left out a quarter of the time before Plantera, when a run
        // may still lack souls of flight), then the Expert items no run leaves in a chest (the
        // Shield of Cthulhu, the evil boss's), then the newest others.
        int[] wings = newest.Concat(rest).Where(a => new Item(a).wingSlot > 0).ToArray();
        int[] core = wings.Length > 0 && (boss.ProgressionOrder >= 9 || rng.NextDouble() >= 0.25) ? [boots, wings[0]] : [boots];
        int[] expert = Main.expertMode
            ? ExpertAccessories().Where(e => e.from <= boss.ProgressionOrder && e.item is ItemID.EoCShield or ItemID.WormScarf or ItemID.BrainOfConfusion).Select(e => e.item).ToArray()
            : [];
        // (wingSlot is -1 on anything that is not wings.)
        var pool = core.Concat(expert).Concat(newest.Concat(rest).Where(a => new Item(a).wingSlot <= 0).Except(expert)).ToList();
        // The Demon Heart (the Wall's Expert bag) unlocks the sixth slot, so only after the Wall.
        p.extraAccessory = Main.expertMode && boss.ProgressionOrder > 6;
        int slots = 0;
        for (int slot = 3; slot <= 9; slot++)
        {
            p.armor[slot] = new Item();
            if (p.IsItemSlotUnlockedAndUsable(slot)) slots++;
        }
        int count = Math.Min(pool.Count, rng.Next(Math.Max(1, slots - 2), slots + 1));
        int next = 0;
        for (int slot = 3; slot <= 9 && next < count; slot++)
        {
            if (!p.IsItemSlotUnlockedAndUsable(slot)) continue;
            // One pair of wings at most.
            while (next < pool.Count && new Item(pool[next]).wingSlot > 0 && p.armor.Take(10).Any(a => a.wingSlot > 0)) next++;
            if (next >= pool.Count) break;
            p.armor[slot].SetDefaults(pool[next++]);
        }

        int life = rng.Next(top.LifeMin / 20, top.LifeMax / 20 + 1) * 20;
        LoadoutGiver.SetMaxStats(p, life, ammo == 0 ? 200 : 20);
        if (ammo == 0) GiveManaPotions(p);
    }

    private static bool IsMainWeapon(Item it) =>
        !it.IsAir && it.damage > 0 && !it.consumable && it.ammo == 0 && (it.useAmmo > 0 || it.mana > 0 || it.shoot > ProjectileID.None);

    /// <summary>Puts the drawn weapon where the plan's main weapon was, and swaps only that weapon's ammo.</summary>
    private static void ReplaceMainWeapon(Player p, int weapon, int ammo)
    {
        int slot = 0;
        while (slot < 10 && !IsMainWeapon(p.inventory[slot])) slot++;
        if (slot == 10) slot = Enumerable.Range(0, 10).FirstOrDefault(i => p.inventory[i].IsAir);
        int oldAmmo = p.inventory[slot].useAmmo;
        p.inventory[slot].SetDefaults(weapon);
        bool kept = Enumerable.Range(0, 10).Any(i => i != slot && p.inventory[i].useAmmo == oldAmmo && oldAmmo > 0);
        for (int i = 54; i < 58; i++)
            if (oldAmmo > 0 && !kept && p.inventory[i].ammo == oldAmmo) p.inventory[i].TurnToAir();
        int newAmmo = p.inventory[slot].useAmmo, given = 0;
        for (int i = 54; i < 58 && ammo > 0 && given < 2; i++)
        {
            Item a = p.inventory[i];
            if (!a.IsAir && a.ammo != newAmmo) continue;
            a.SetDefaults(ammo);
            a.stack = a.maxStack;
            given++;
        }
        if (ammo > 0 && given == 0)
        {
            // Every ammo slot holds another weapon's ammo: the drawn weapon's goes in the last one.
            p.inventory[57].SetDefaults(ammo);
            p.inventory[57].stack = p.inventory[57].maxStack;
        }
        p.selectedItem = slot;
    }

    private static void GiveManaPotions(Player p)
    {
        for (int i = 1; i < 50; i++)
        {
            if (!p.inventory[i].IsAir) continue;
            p.inventory[i].SetDefaults(ItemID.LesserManaPotion);
            p.inventory[i].stack = 30;
            return;
        }
    }

    private static int StableHash(string s)
    {
        unchecked
        {
            int h = 17;
            foreach (char c in s) h = h * 31 + c;
            return h & 0x7fffffff;
        }
    }
}
