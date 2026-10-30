using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Bosses.Mechs;

/// <summary>Lead aiming for the weapons in the mech kit.</summary>
public static class Aiming
{
    /// <summary>
    /// Daedalus Stormbow (Player.ItemCheck_Shoot, type 3029): 3-4 arrows spawn at
    /// ~cursor X ± 100, at pilot.Center.Y - 600 - 150k, aimed at the cursor (always
    /// downward). Holy/Jester arrows here fly at 20 px/tick (speed cap with Archery +
    /// Magic Quiver), so the cursor is put where the target will be on arrival.
    /// </summary>
    public static Vector2 DaedalusLead(Player p, Vector2 c, Vector2 v, Vector2 a = default, float speed = 20f)
    {
        Vector2 aim = c;
        for (int i = 0; i < 3; i++)
        {
            Vector2 spawn = new(aim.X, p.Center.Y - 675f);
            float t = Math.Min(Vector2.Distance(aim, spawn) / speed, 90f);
            float ta = Math.Min(t, 25f);
            aim = c + v * t + a * (0.5f * ta * ta);
        }
        return aim;
    }

    /// <summary>
    /// Effective px/tick of the first arrow stack: (12.5 + ammo speed) * 1.1 (Magic Quiver)
    /// * 1.2 (Archery, capped at 20), times 1 + extraUpdates (Jester's Arrow has one).
    /// </summary>
    public static float ArrowSpeed(Player p)
    {
        for (int i = 54; i < 58; i++)
        {
            int type = p.inventory[i].type;
            if (type == Terraria.ID.ItemID.JestersArrow) return 34f;
            if (type > 0) return 20f;
        }
        return 20f;
    }

    /// <summary>
    /// Px/tick of the held weapon's next shot, as Player.PickAmmo builds it: weapon + ammo shootSpeed,
    /// Magic Quiver 1.1, Archery 1.2 (arrows, capped at 20), times 1 + extraUpdates of the projectile
    /// actually fired (a Hellwing Bow turns wooden arrows into Hellwings: 6 + 3 = 9).
    /// </summary>
    public static float ShotSpeed(Player p)
    {
        Item w = p.HeldItem;
        if (w.type == ItemID.DaedalusStormbow || w.useAmmo <= 0) return ArrowSpeed(p);
        Item ammo = p.ChooseAmmo(w);
        if (ammo == null || ammo.IsAir) return ArrowSpeed(p);
        float s = w.shootSpeed + ammo.shootSpeed;
        bool arrow = w.useAmmo == AmmoID.Arrow || w.useAmmo == AmmoID.Stake;
        if (arrow && p.magicQuiver) s *= 1.1f;
        if (arrow && p.archery && s < 20f) s = Math.Min(s * 1.2f, 20f);
        int proj = ShotProjectile(p);
        if (proj > 0 && proj < ContentSamples.ProjectilesByType.Count) s *= 1 + ContentSamples.ProjectilesByType[proj].extraUpdates;
        return s;
    }

    /// <summary>The projectile the held bow fires (Player.PickAmmo / ItemCheck_Shoot conversions it uses).</summary>
    public static int ShotProjectile(Player p)
    {
        Item w = p.HeldItem, ammo = p.ChooseAmmo(w);
        if (ammo == null || ammo.IsAir) return w.shoot;
        int proj = ammo.shoot;
        if (w.type == ItemID.HellwingBow && proj == ProjectileID.WoodenArrowFriendly) proj = ProjectileID.Hellwing;
        if (w.type == ItemID.Marrow) proj = ProjectileID.BoneArrow;
        return proj;
    }

    /// <summary>Whether the held weapon's shot goes on through what it hits (penetrate -1 or more than one).</summary>
    public static bool ShotPierces(Player p)
    {
        int proj = ShotProjectile(p);
        if (proj <= 0 || proj >= ContentSamples.ProjectilesByType.Count) return false;
        int pen = ContentSamples.ProjectilesByType[proj].penetrate;
        return pen < 0 || pen > 1;
    }

    /// <summary>Straight-shot lead for a projectile of the given speed from the pilot.</summary>
    public static Vector2 DirectLead(Player p, Vector2 c, Vector2 v, float speed)
    {
        Vector2 aim = c;
        for (int i = 0; i < 3; i++)
        {
            float t = Math.Min(Vector2.Distance(aim, p.Center) / speed, 60f);
            aim = c + v * t;
        }
        return aim;
    }
}
