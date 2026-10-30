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
    /// DaedalusLead along a predicted path (path[t] = target center at tick t, e.g. TwinPredictor):
    /// the cursor goes where the target will be when arrows from above the cursor arrive.
    /// </summary>
    public static Vector2 DaedalusLead(Player p, Vector2[] path, float speed)
    {
        Vector2 aim = path[0];
        for (int i = 0; i < 4; i++)
        {
            Vector2 spawn = new(aim.X, p.Center.Y - 675f);
            int t = (int)Math.Min(Vector2.Distance(aim, spawn) / speed + 0.5f, path.Length - 1);
            aim = path[t];
        }
        return aim;
    }

    /// <summary>
    /// Px/tick of the Daedalus Stormbow's arrows (held or in slot 0): (12.5 + ammo speed) * 1.1
    /// (Magic Quiver) * 1.2 (Archery, capped at 20 px/update), times 1 + extraUpdates (Jester's
    /// 34, Ichor 40, Holy and Cursed 20). It used to say 20 for every arrow but Jester's, which
    /// doubled the lead with Ichor Arrows.
    /// </summary>
    public static float ArrowSpeed(Player p)
    {
        Item bow = p.HeldItem.type == Terraria.ID.ItemID.DaedalusStormbow ? p.HeldItem : p.inventory[0];
        return Common.Combat.Ballistics.ShotSpeed(p, bow, out _, out _);
    }

    /// <summary>Px/tick of the held weapon's next shot (Ballistics.ShotSpeed); the Stormbow's arrows, or a weapon with no ammo, ArrowSpeed.</summary>
    public static float ShotSpeed(Player p)
    {
        Item w = p.HeldItem;
        if (w.type == ItemID.DaedalusStormbow || w.useAmmo <= 0 || p.ChooseAmmo(w) is not { IsAir: false }) return ArrowSpeed(p);
        return Common.Combat.Ballistics.ShotSpeed(p, w, out _, out _);
    }

    /// <summary>The projectile the held weapon fires (Ballistics.ShotSpeed's conversions).</summary>
    public static int ShotProjectile(Player p)
    {
        Common.Combat.Ballistics.ShotSpeed(p, p.HeldItem, out int proj, out _);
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
