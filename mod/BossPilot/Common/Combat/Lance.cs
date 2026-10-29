using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Common.Combat;

/// <summary>
/// Jousting lances (1.4.4.9): Jousting Lance 60 (Zoologist, hardmode, 30% bestiary), Hallowed 90
/// (12 Hallowed Bars at a Mythril Anvil), Shadow 130 (Giant Cursed Skull drop). A channelled spear
/// (AI 19): the projectile sits about 120 px out along the angle chosen when the use started and
/// stays out while the use button is held; the angle does not follow the cursor. Projectile.Damage
/// scales damage by 0.1 + 0.9 |v| / 7 with v the owner's velocity (any direction, uncapped) and
/// knockback by |v| / 7. A hit gives the NPC the default 10 immunity ticks (penetrate -1), so a
/// target in reach is hit 6 times a second, every part in reach separately. Player.Hurt removes the
/// lance, and as an item without autoReuse it needs the button released for one tick before the
/// next use (Player.ItemCheck: controlUseItem and releaseUseItem).
/// The hitbox depends on which way the owner faces (Projectile.Colliding's lance branch takes the
/// line's angle from the sprite rotation, which AI_019 sets from spriteDirection = -direction):
/// facing left it is the shaft, 16 to 112 px out along the aim; facing right it is a 95 px bar at
/// right angles to the aim at the tip, tangent to a 120 px circle round the owner, so it never
/// touches a target on top of the owner. Starting a use turns the owner toward the cursor
/// (ItemCheck_Shoot); a cart bumper turns a rider toward its new velocity.
/// </summary>
public static class Lance
{
    public static bool IsItem(int type) => type is ItemID.JoustingLance or ItemID.HallowJoustingLance or ItemID.ShadowJoustingLance;

    public static bool IsProjectile(int type) => type is ProjectileID.JoustingLance or ProjectileID.HallowJoustingLance or ProjectileID.ShadowJoustingLance;

    /// <summary>Projectile.Damage's speed factor on the lance's damage.</summary>
    public static float Multiplier(Vector2 ownerVelocity) => 0.1f + ownerVelocity.Length() / 7f * 0.9f;

    /// <summary>The pilot's lance projectile, or null when it is not out.</summary>
    public static Projectile Out(Player p)
    {
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.owner == p.whoAmI && IsProjectile(pr.type)) return pr;
        return null;
    }

    /// <summary>
    /// Keeps the lance on `target`: holds the button while the lance's own hitbox (the kernel's
    /// Projectile.Colliding) touches the target, or while it points within `reaimRadians` of the
    /// wanted angle with the shaft out (facing left) or the target far enough right for the tip bar.
    /// Otherwise lets go, and starts the next use as soon as the kernel accepts one (after a hit
    /// too). A target more above or below than beside gets a vertical shaft, which a pilot sweeping
    /// under it keeps hitting without re-aims; a near target is aimed at from a cursor just left of
    /// the pilot, so that the use turns the owner left and the shaft is what comes out.
    /// Returns whether the lance is out this tick.
    /// </summary>
    public static bool Hold(Player p, NPC target, float reaimRadians = 0.35f)
    {
        Vector2 to = target.Center - p.Center;
        bool bar = to.X > 100f;
        Vector2 want = bar ? to : Math.Abs(to.X) < Math.Abs(to.Y) ? new Vector2(-2f, to.Y) : new Vector2(Math.Min(to.X, -2f), to.Y);
        Projectile pr = Out(p);
        if (pr != null)
        {
            float off = Math.Abs(MathHelper.WrapAngle(pr.velocity.ToRotation() - want.ToRotation()));
            bool usable = bar || p.direction < 0;
            p.controlUseItem = pr.Colliding(pr.Hitbox, target.Hitbox) || (usable && off <= reaimRadians);
            return true;
        }
        bool ready = p.itemAnimation == 0 && p.releaseUseItem;
        if (ready) FightContext.Aim(p.Center + want);
        p.controlUseItem = ready;
        return false;
    }
}
