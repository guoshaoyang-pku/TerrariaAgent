using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Common.Support;

/// <summary>
/// The Nurse's heal (Main.cs, the Nurse's chat button), done the way the button does it, since a
/// headless server has no chat UI to click. Price: the missing life plus 100 per debuff she can
/// remove, times the progress multiplier (Golem 200, Plantera 150, any mech 100, hardmode 60,
/// Skeletron or Queen Bee 25, evil boss 10, Eye 3), x2 in Expert and up, times the shop price
/// adjustment (happiness). Paid with Player.BuyItem; then the life is restored at once and the
/// debuffs removed, with no potion sickness and nothing against a boss being alive. The player must
/// be within talk range: a box of 2 x 5 by 2 x 4 tiles round its centre must touch her hitbox
/// (Player.Update closes the chat otherwise); she need not be in sight.
/// </summary>
public static class Nurse
{
    public static NPC Find()
    {
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.Nurse) return n;
        return null;
    }

    public static bool InRange(Player p, NPC nurse)
    {
        var talk = new Rectangle((int)(p.Center.X - Player.tileRangeX * 16), (int)(p.Center.Y - Player.tileRangeY * 16), Player.tileRangeX * 32, Player.tileRangeY * 32);
        return talk.Intersects(nurse.Hitbox);
    }

    private static bool Removable(int buff) => Main.debuff[buff] && !BuffID.Sets.NurseCannotRemoveDebuff[buff];

    public static long Price(Player p)
    {
        long price = p.statLifeMax2 - p.statLife;
        for (int i = 0; i < p.buffType.Length; i++)
            if (p.buffTime[i] > 0 && Removable(p.buffType[i])) price += 100;
        int mult = NPC.downedGolemBoss ? 200 : NPC.downedPlantBoss ? 150 : NPC.downedMechBossAny ? 100 : Main.hardMode ? 60
            : NPC.downedBoss3 || NPC.downedQueenBee ? 25 : NPC.downedBoss2 ? 10 : NPC.downedBoss1 ? 3 : 1;
        price *= mult;
        if (Main.expertMode) price *= 2;
        return (long)(price * p.currentShoppingSettings.PriceAdjustment);
    }

    /// <summary>Buys a heal if she is in talk range, there is anything to heal and the pilot can pay.</summary>
    public static bool TryHeal(Player p, NPC nurse)
    {
        if (nurse == null || !nurse.active || !InRange(p, nurse)) return false;
        int health = p.statLifeMax2 - p.statLife;
        if (health <= 0 || !p.BuyItem(Price(p))) return false;
        p.HealEffect(health);
        p.statLife += health;
        for (int i = 0; i < p.buffType.Length; i++)
            if (p.buffTime[i] > 0 && Removable(p.buffType[i])) { p.DelBuff(i); i = -1; }
        return true;
    }
}
