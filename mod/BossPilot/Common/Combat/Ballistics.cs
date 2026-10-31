using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Common.Combat;

/// <summary>
/// The held ranged weapon as the kernel fires it (Player.ItemCheck_Shoot, Projectile AI 1): shot
/// speed is the weapon's shootSpeed plus its ammo's, x1.1 for arrows with the Magic Quiver, x1.2
/// for arrows under Archery up to 20 px/update (Player.PickAmmo), times the projectile's updates
/// per tick (Ichor and Jester's Arrows have two); arrows (not Jester's) fall 0.1 px/update^2 after 15 updates
/// (Holy Arrows 0.07 after 20). A weapon without autoReuse fires once per press, so the trigger
/// must be released between uses. Shared by every plan that aims the player's own weapon.
/// </summary>
public static class Ballistics
{
    /// <summary>Projectile speed (px/tick, extra updates included) and per-tick gravity after the delay (ticks).</summary>
    public static (float speed, float grav, float delay) Of(Player p)
    {
        float speed = ShotSpeed(p, p.HeldItem, out int proj, out int updates);
        float grav = 0f, delay = 0f;
        if (proj > 0 && ContentSamples.ProjectilesByType.TryGetValue(proj, out Projectile sample)
            && sample.aiStyle == ProjAIStyleID.Arrow && sample.arrow && proj != ProjectileID.JestersArrow)
        {
            grav = proj == ProjectileID.HolyArrow ? 0.07f : 0.1f;
            delay = proj == ProjectileID.HolyArrow ? 20f : 15f;
        }
        else if (proj == ProjectileID.Grenade)
        {
            // AI_016: no gravity for 10 ticks, then 0.2 px/tick² (Bosses/EvilDeer/Grenades.cs).
            grav = 0.2f;
            delay = 10f;
        }
        return (speed, grav * updates, delay / updates);
    }

    /// <summary>
    /// Px/tick of a shot from weapon w (held or not) with the ammo it would pick, extra updates included,
    /// and the projectile it fires (Player.PickAmmo / ItemCheck_Shoot conversions: the Marrow shoots Bone
    /// Arrows, the Hellwing Bow turns Wooden Arrows into Hellwings, 6 + 3 extra updates).
    /// </summary>
    public static float ShotSpeed(Player p, Item w, out int proj, out int updates)
    {
        float speed = w.shootSpeed;
        proj = w.shoot;
        if (w.useAmmo > 0)
        {
            Item ammo = p.ChooseAmmo(w);
            if (ammo != null)
            {
                speed += ammo.shootSpeed;
                if (ammo.shoot > 0) proj = ammo.shoot;
                if (w.type == ItemID.HellwingBow && proj == ProjectileID.WoodenArrowFriendly) proj = ProjectileID.Hellwing;
                if (w.type == ItemID.Marrow) proj = ProjectileID.BoneArrow;
            }
            if (w.useAmmo == AmmoID.Arrow && p.magicQuiver) speed *= 1.1f;
            if (w.useAmmo == AmmoID.Arrow && p.archery && speed < 20f) speed = Math.Min(20f, speed * 1.2f);
        }
        updates = 1;
        if (proj > 0 && ContentSamples.ProjectilesByType.TryGetValue(proj, out Projectile sample)) updates = 1 + sample.extraUpdates;
        return speed * updates;
    }

    /// <summary>World point to put the cursor on so a shot from the player meets the target (drop included).</summary>
    public static Vector2 Lead(Player p, Vector2 target, Vector2 targetVel, float maxTicks = 60f)
    {
        (float speed, float grav, float delay) = Of(p);
        if (speed <= 0.1f) return target;
        if (p.HeldItem.type == ItemID.DaedalusStormbow) return StormbowLead(p, target, targetVel, speed);
        Vector2 from = p.RotatedRelativePoint(p.MountedCenter);
        Vector2 aim = target;
        for (int i = 0; i < 3; i++)
        {
            float t = Vector2.Distance(from, aim) / speed;
            aim = target + targetVel * Math.Min(t, maxTicks);
            float ft = Math.Max(0f, t - delay);
            aim.Y -= 0.5f * grav * ft * ft;
        }
        return aim;
    }

    /// <summary>
    /// Daedalus Stormbow (Player.ItemCheck_Shoot): its 3-4 arrows spawn about the cursor's x,
    /// 600-750 px above the pilot, and fly at the cursor, so the lead is the flight from there.
    /// </summary>
    private static Vector2 StormbowLead(Player p, Vector2 target, Vector2 targetVel, float speed)
    {
        Vector2 aim = target;
        for (int i = 0; i < 3; i++)
        {
            Vector2 spawn = new(aim.X, p.Center.Y - 675f);
            aim = target + targetVel * Math.Min(Vector2.Distance(aim, spawn) / speed, 90f);
        }
        return aim;
    }

    /// <summary>Holds use for autoReuse weapons; otherwise presses it whenever the last use has ended.</summary>
    public static void Trigger(Player p, bool fire = true)
    {
        bool auto = p.HeldItem.autoReuse || p.autoReuseAllWeapons;
        p.controlUseItem = fire && (auto || (p.itemAnimation == 0 && p.releaseUseItem));
    }

    /// <summary>Aims at world and pulls the trigger (see <see cref="Trigger"/>).</summary>
    public static void Fire(Player p, Vector2 world, bool fire = true)
    {
        FightContext.Aim(world);
        Trigger(p, fire);
    }
}
