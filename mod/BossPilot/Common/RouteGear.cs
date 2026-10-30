using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace BossPilot.Common;

/// <summary>
/// Gear rules every boss kit follows: what a Classic Moon Lord speedrun on a Crimson world holds
/// when it reaches the boss (docs/kb/routes.md), not the strongest item that exists.
/// - No homing ammo: Chlorophyte bullets and arrows steer themselves, so the pilot's aim stops
///   mattering, and they are off the route (Chlorophyte is mined for armor, if at all).
/// - No Witch's Broom (Pumpkin Moon) and no wings before Golem: the route reaches flight with
///   Golem's Beetle Husks. Until then the pilot runs and jumps on boots and bottles.
/// - Ammo is the world evil's: Crimson gives Ichor (-15 defense) from hardmode Crimson monsters.
/// </summary>
public static class RouteGear
{
    /// <summary>Before Golem: Hermes Boots, the Pyramid's Sandstorm in a Bottle and a surface chest's Cloud in a Bottle.</summary>
    public static readonly int[] Foot = [ItemID.HermesBoots, ItemID.SandstorminaBottle, ItemID.CloudinaBottle];

    /// <summary>After Golem: Beetle Wings (8 Beetle Husks from Golem + 20 Souls of Flight), Hermes Boots and the Sandstorm bottle.</summary>
    public static readonly int[] Winged = [ItemID.BeetleWings, ItemID.HermesBoots, ItemID.SandstorminaBottle];

    /// <summary>Boss progression order (BossCatalog) after which wings are on the route: Golem.</summary>
    public const int WingsAfter = 10;

    public static int EvilBullet => WorldGen.crimson ? ItemID.IchorBullet : ItemID.CursedBullet;
    public static int EvilArrow => WorldGen.crimson ? ItemID.IchorArrow : ItemID.CursedArrow;

    private static readonly HashSet<int> Banned = [ItemID.ChlorophyteBullet, ItemID.ChlorophyteArrow, ItemID.WitchBroom];

    /// <summary>Mobility accessories for a boss at this progression order.</summary>
    public static int[] Mobility(int order) => order > WingsAfter ? Winged : Foot;

    /// <summary>
    /// Removes anything a kit holds against the rules and logs it, so a kit edit that breaks them
    /// shows up in the log instead of silently making a fight easier.
    /// </summary>
    public static void Enforce(Player p, BossCatalog.BossEntry entry, Mod mod)
    {
        bool wingsOk = entry.ProgressionOrder > WingsAfter;
        void Check(Item it, string where)
        {
            if (it.IsAir) return;
            bool wings = it.wingSlot > 0;
            if (!Banned.Contains(it.type) && (wingsOk || !wings)) return;
            mod.Logger.Warn($"[BossPilot] kit rule: removed {Lang.GetItemNameValue(it.type)} ({where}) for {entry.Name}");
            it.TurnToAir();
        }
        for (int i = 0; i < 58; i++) Check(p.inventory[i], $"inventory {i}");
        for (int i = 0; i < p.armor.Length; i++) Check(p.armor[i], $"armor {i}");
        for (int i = 0; i < p.miscEquips.Length; i++) Check(p.miscEquips[i], $"misc {i}");
        if (p.mount.Active && p.mount.Type == MountID.WitchBroom) p.mount.Dismount(p);
    }
}
