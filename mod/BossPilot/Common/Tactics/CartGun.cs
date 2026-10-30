using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common.Combat;
using BossPilot.Common.Movement;

namespace BossPilot.Common.Tactics;

/// <summary>
/// Minecart gunner: on the first tick of the fight, a shuttle track (Cart.LayShuttle) is laid on
/// the floor or platform under the pilot, wherever the wrapped plan put it (the Destroyer's sky
/// bridge, an arena floor). The cart runs at top speed between the bumpers and the pilot fires the
/// plan's own weapon from it (Common.Combat.Ballistics) where the plan says (BossPlan.ShotAim), else at
/// the plan's focus part, else the nearest damageable boss part. A shot aimed at where the pilot is (the Destroyer's and the Twins' lasers,
/// homing Probes slower than the cart) lands behind a cart that never stops; nothing else dodges,
/// so it is for places the boss's body cannot reach, and for a pilot without wings.
/// </summary>
public sealed class CartGun : BossPlan
{
    public readonly BossPlan Inner;
    /// <summary>Tiles of track either side of the pilot's start.</summary>
    private readonly int halfLength;
    private float centerX;
    private bool laid;

    public CartGun(BossPlan inner, int halfLength)
    {
        Inner = inner;
        this.halfLength = halfLength;
    }

    public override string Boss => Inner.Boss;
    public override string Name => $"CartGun({Inner.Name})";

    public override Point ArenaSite(ScenarioConfig s) => Inner.ArenaSite(s);
    public override void DecorateArena(Point site, ScenarioConfig s) { Inner.DecorateArena(site, s); laid = false; }
    public override void SpawnBoss(Player p, ScenarioConfig s) => Inner.SpawnBoss(p, s);
    public override NPC Focus(Player p) => Inner.Focus(p);
    public override Vector2? ShotAim(Player p) => Inner.ShotAim(p);

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Inner.GrantLoadout(p, s);
        p.miscEquips[2].SetDefaults(ItemID.Minecart);
        p.unlockedSuperCart = Main.expertMode && NPC.downedMechBoss1 && NPC.downedMechBoss2 && NPC.downedMechBoss3;
        p.enabledSuperCart = true;
    }

    /// <summary>The first floor tile or platform at or below the pilot's feet.</summary>
    internal static (int X, int Y) FloorUnder(Player p)
    {
        int x = (int)(p.Center.X / 16f), y = (int)((p.position.Y + p.height) / 16f);
        while (y < Main.maxTilesY - 10 && !(Main.tile[x, y].HasTile && (Main.tileSolid[Main.tile[x, y].TileType] || Main.tileSolidTop[Main.tile[x, y].TileType]))) y++;
        return (x, y);
    }

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        if (!laid)
        {
            // The track goes just above the row the pilot stands on.
            (int x, int y) = FloorUnder(p);
            Cart.LayShuttle(x - halfLength, x + halfLength, y - 1);
            centerX = x * 16f + 8f;
            laid = true;
            JoustLog.Line($"cart_gun shuttle {x - halfLength}..{x + halfLength} row {y - 1}");
            return true;
        }
        Cart.Ride(p, centerX);
        NPC target = Inner.Focus(p) ?? CartJoust.Target(p);
        if (Inner.ShotAim(p) is Vector2 aim) Ballistics.Fire(p, aim);
        else if (target != null) Ballistics.Fire(p, Ballistics.Lead(p, target.Center, target.velocity));
        else p.controlUseItem = false;
        if (p.statLife < p.statLifeMax2 / 2 && p.potionDelay == 0) p.QuickHeal();
        return true;
    }
}
