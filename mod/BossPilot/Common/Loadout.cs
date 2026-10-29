using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using BossPilot.Common.Movement;

namespace BossPilot.Common;

/// <summary>
/// What the pilot actually carries when a fight starts: weapons, mobility, defense and healing,
/// read from the Player (docs/kb/equipment_aware.md, step 1). Recorded with every result row so a
/// plan's outcome can be tied to the gear it had, and the basis for plans that choose a tactic
/// from the gear instead of assuming a kit.
/// </summary>
public sealed class Loadout
{
    public sealed record Weapon(string Name, int Damage, string Class, int UseTime, float ShootSpeed, int Ammo, bool AutoReuse);

    public List<Weapon> Weapons { get; init; } = [];
    public float MaxRun { get; init; }
    public float AccRun { get; init; }
    public int WingFlyTime { get; init; }
    public bool RocketBoots { get; init; }
    public int DashKind { get; init; }
    public float DashSpeed { get; init; }
    public int ExtraJumps { get; init; }
    public bool Hook { get; init; }
    public bool Minecart { get; init; }
    public int MinecartTracks { get; init; }
    public int Life { get; init; }
    public int Defense { get; init; }
    public float Endurance { get; init; }
    public int HealingPotions { get; init; }
    public List<string> Accessories { get; init; } = [];

    public static Loadout Snapshot(Player p)
    {
        var weapons = new List<Weapon>();
        for (int i = 0; i < 50; i++)
        {
            Item it = p.inventory[i];
            if (it.IsAir || it.damage <= 0 || it.ammo != AmmoID.None || it.consumable && it.useStyle == 0) continue;
            int ammo = 0;
            if (it.useAmmo != AmmoID.None)
                foreach (Item a in p.inventory)
                    if (!a.IsAir && a.ammo == it.useAmmo) ammo += a.stack;
            weapons.Add(new Weapon(it.Name, p.GetWeaponDamage(it), it.DamageType?.Name, it.useTime, it.shootSpeed, ammo, it.autoReuse));
        }
        int potions = 0, tracks = 0;
        foreach (Item it in p.inventory)
        {
            if (it.IsAir) continue;
            if (it.healLife > 0 && it.potion) potions += it.stack;
            if (it.type == ItemID.MinecartTrack) tracks += it.stack;
        }
        var acc = new List<string>();
        for (int s = 3; s < 10; s++)
            if (!p.armor[s].IsAir && p.IsItemSlotUnlockedAndUsable(s)) acc.Add(p.armor[s].Name);
        int jumps = 0;
        if (p.GetJumpState(ExtraJump.CloudInABottle).Enabled) jumps++;
        if (p.GetJumpState(ExtraJump.BlizzardInABottle).Enabled) jumps++;
        if (p.GetJumpState(ExtraJump.SandstormInABottle).Enabled) jumps++;
        if (p.GetJumpState(ExtraJump.FartInAJar).Enabled) jumps++;
        if (p.GetJumpState(ExtraJump.TsunamiInABottle).Enabled) jumps++;
        var stats = p.GetModPlayer<Bosses.Mechs.PilotStatsPlayer>();
        return new Loadout
        {
            Weapons = weapons,
            MaxRun = stats.MaxRun, AccRun = stats.AccRun,
            WingFlyTime = p.wingTimeMax, RocketBoots = p.rocketBoots != 0,
            DashKind = p.dashType, DashSpeed = Dash.Supported(p.dashType) ? Dash.Speed(p.dashType) : 0f,
            ExtraJumps = jumps,
            Hook = !p.miscEquips[4].IsAir,
            Minecart = !p.miscEquips[2].IsAir || tracks > 0,
            MinecartTracks = tracks,
            Life = p.statLifeMax2, Defense = p.statDefense, Endurance = p.endurance,
            HealingPotions = potions, Accessories = acc,
        };
    }
}
