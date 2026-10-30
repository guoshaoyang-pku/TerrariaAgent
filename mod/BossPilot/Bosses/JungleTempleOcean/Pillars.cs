using System;
using System.Collections.Generic;
using BossPilot.Common;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Bosses.JungleTempleOcean;

/// <summary>
/// A celestial pillar on foot (the lunar event after the Cultist). The pillar itself does not attack; its
/// shield (NPC.ShieldStrengthTower*, 100 in Classic) drops by one for every one of its faction's enemies
/// killed (NPC.NPCLoot sends a TowerDamageBolt to it from wherever the enemy died), and those enemies spawn
/// thick around the pilot while it is within 4000 px of the pillar (Player.ZoneTower*). So the pilot holds
/// a floor near the pillar and shoots the nearest enemy until the shield is down, then the pillar
/// (20000 life, 20 defense). Threats are the planner's generic ones (every hostile shot and body, moving
/// straight); the objective keeps the pilot inside the floor and off the enemies.
/// </summary>
public abstract class PillarPlan : PilotPlan
{
    protected abstract int Tower { get; }
    protected abstract int Shield { get; set; }

    private const int HalfWidth = 95, Height = 70;
    private static readonly int[] PlatformRows = [11, 22];

    private static readonly int[] Chloro = [ItemID.ChlorophyteHelmet, ItemID.ChlorophytePlateMail, ItemID.ChlorophyteGreaves];
    private static readonly int[] Accessories = [ItemID.HermesBoots, ItemID.DemonWings, ItemID.MagicQuiver, ItemID.CrossNecklace, ItemID.PhilosophersStone];
    private static readonly int[] Shroomite = [ItemID.ShroomiteHelmet, ItemID.ShroomiteBreastplate, ItemID.ShroomiteLeggings];
    private static readonly int[] StrongAcc = [ItemID.FrostsparkBoots, ItemID.FishronWings, ItemID.SniperScope, ItemID.DestroyerEmblem, ItemID.AnkhShield];

    // What the campaign carries out of the Cultist: Marrow + Chlorophyte arrows, Chlorophyte armor, Demon Wings.
    private static Kit KitFor(string tier) => tier switch
    {
        "campaign_regen" => new Kit(ItemID.Marrow, ItemID.ChlorophyteArrow, Chloro, Accessories, [BuffID.Archery, BuffID.Ironskin, BuffID.Regeneration], 400),
        "campaign_holy" => new Kit(ItemID.Marrow, ItemID.HolyArrow, Chloro, Accessories, [BuffID.Archery, BuffID.Ironskin], 400),
        // Upgrade studies: a Megashark (Minishark and Illegal Gun Parts from the Arms Dealer, Souls of Might,
        // Shark Fins), or toughness (Life Fruit to 500, the brewable Regeneration and Endurance).
        "campaign_mega" => new Kit(ItemID.Megashark, ItemID.ChlorophyteBullet, Chloro, Accessories, [BuffID.Ironskin], 400),
        // Upper bound: what a speedrunner brings to the pillars (is it the gear or the plan?), and with one part
        // at a time back to the campaign's (w: Marrow + Chlorophyte arrows, a: Chlorophyte armor, c: its
        // accessories, b: its two potions and 400 life).
        "strong_w" => new Kit(ItemID.Marrow, ItemID.ChlorophyteArrow, Shroomite, StrongAcc, Kits.StandardBuffs, 500),
        "strong_a" => new Kit(ItemID.ChainGun, ItemID.ChlorophyteBullet, Chloro, StrongAcc, Kits.StandardBuffs, 500),
        "strong_c" => new Kit(ItemID.ChainGun, ItemID.ChlorophyteBullet, Shroomite, Accessories, Kits.StandardBuffs, 500),
        "strong_b" => new Kit(ItemID.ChainGun, ItemID.ChlorophyteBullet, Shroomite, StrongAcc, [BuffID.Ironskin, BuffID.AmmoReservation], 400),
        "strong" => new Kit(ItemID.ChainGun, ItemID.ChlorophyteBullet, [ItemID.ShroomiteHelmet, ItemID.ShroomiteBreastplate, ItemID.ShroomiteLeggings],
            [ItemID.FrostsparkBoots, ItemID.FishronWings, ItemID.SniperScope, ItemID.DestroyerEmblem, ItemID.AnkhShield], Kits.StandardBuffs, 500),
        "campaign_tough" => new Kit(ItemID.Marrow, ItemID.ChlorophyteArrow, Chloro, Accessories,
            [BuffID.Archery, BuffID.Ironskin, BuffID.Regeneration, BuffID.Endurance], 500),
        _ => new Kit(ItemID.Marrow, ItemID.ChlorophyteArrow, Chloro, Accessories, [BuffID.Archery, BuffID.Ironskin], 400),
    };

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Kits.Hardmode(plantDown: true, golemDown: true);
        NPC.downedAncientCultist = true;
        NPC.MoonLordCountdown = 0;
        Kits.Apply(p, KitFor(s.Loadout), s);
    }

    /// <summary>A surface site 300 tiles out from the spawn (the pillars stand spread over the surface).</summary>
    public override Point ArenaSite(ScenarioConfig s)
    {
        int x = Main.spawnTileX + 300;
        return new Point(x, Arenas.Surface(x));
    }

    /// <summary>"flat": a cleared box over a dirt floor with platform rows 11 and 22; else the ground as it is.</summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        if (s.Arena.StartsWith("flat"))
        {
            Arenas.Carve(site, 2 * HalfWidth + 1, Height, TileID.Dirt, TileID.Grass, 4);
            var rows = new List<int>();
            if (s.Arena != "flat0")
                foreach (int r in PlatformRows) rows.Add(site.Y - r);
            Arenas.PlatformRows(site.X - HalfWidth + 3, site.X + HalfWidth - 3, rows);
            Arena = ArenaInfo.FromTiles(site.X - HalfWidth, site.X + HalfWidth, site.Y - Height, site.Y);
            foreach (int r in rows) Arena.Platforms.Add(r * 16f);
        }
        else Arena = ArenaInfo.FromTiles(site.X - HalfWidth, site.X + HalfWidth, site.Y - Height, site.Y + 20);
        Arena.ScanGround();
        PilotLog.Line($"pillar arena {s.Arena} at {site}");
    }

    public override void Adopted(Player p, FightContext ctx)
    {
        Point site = ctx.Site;
        Arena = ArenaInfo.FromTiles(site.X - HalfWidth, site.X + HalfWidth, site.Y - Height, site.Y + 20);
        Arena.ScanGround();
    }

    /// <summary>
    /// The pillar on the floor's far side, the lunar event set up around it as WorldGen.TriggerLunarApocalypse
    /// leaves it (the other pillars down, this one's shield at `shield` kills, default 100).
    /// </summary>
    public override void SpawnBoss(Player p, ScenarioConfig s)
    {
        NPC.LunarApocalypseIsUp = true;
        NPC.TowerActiveSolar = Tower == NPCID.LunarTowerSolar;
        NPC.TowerActiveVortex = Tower == NPCID.LunarTowerVortex;
        NPC.TowerActiveNebula = Tower == NPCID.LunarTowerNebula;
        NPC.TowerActiveStardust = Tower == NPCID.LunarTowerStardust;
        Shield = s.Shield > 0 ? s.Shield : NPC.ShieldStrengthTowerMax;
        int x = (int)(p.Center.X / 16) + 70;
        int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_BossSpawn(p), x * 16, Arenas.GroundBelow(x, (int)(p.Center.Y / 16) - 20) * 16, Tower);
        if (i < Main.maxNPCs) Main.npc[i].target = p.whoAmI;
    }

    private NPC pillar, target;

    protected override void BuildThreats(Player p)
    {
        pillar = FindNpc(Tower);
        target = null;
        float best = float.MaxValue;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || n.friendly || n.dontTakeDamage || n.type == Tower || n.lifeMax <= 5) continue;
            float d = Vector2.Distance(n.Center, p.Center);
            if (d > 900f || !Collision.CanHitLine(p.Center, 1, 1, n.Center, 1, 1)) continue;
            if (d < best)
            {
                best = d;
                target = n;
            }
        }
        Planner.Objective = (k, st, b) => Objective(st);
    }

    private float Objective(PilotState s)
    {
        Vector2 c = s.Center;
        float cost = BoundsCost(c, 60f, 48f) + WingReserveCost(s);
        // Room from the nearest enemy (most of them close in to hit), the floor's middle otherwise.
        if (target != null)
        {
            float d = Vector2.Distance(c, target.Center);
            if (d < 220f) cost += (220f - d) / 40f;
        }
        cost += Math.Abs(c.X - Arena.Mid.X) / 300f;
        return cost;
    }

    protected override Vector2? AimTarget(Player p, out Vector2 v)
    {
        v = Vector2.Zero;
        if (Shield > 0 || pillar == null)
        {
            if (target == null) return null;
            v = target.velocity;
            return target.Center;
        }
        return Collision.CanHitLine(p.Center, 1, 1, pillar.Center, 1, 1) ? pillar.Center : target?.Center;
    }

    protected override NPC BossNpc() => pillar;
}

public sealed class PillarVortex : PillarPlan
{
    public override string Boss => "pillar_vortex";
    protected override int Tower => NPCID.LunarTowerVortex;
    protected override int Shield { get => NPC.ShieldStrengthTowerVortex; set => NPC.ShieldStrengthTowerVortex = value; }
}

public sealed class PillarStardust : PillarPlan
{
    public override string Boss => "pillar_stardust";
    protected override int Tower => NPCID.LunarTowerStardust;
    protected override int Shield { get => NPC.ShieldStrengthTowerStardust; set => NPC.ShieldStrengthTowerStardust = value; }
}

public sealed class PillarNebula : PillarPlan
{
    public override string Boss => "pillar_nebula";
    protected override int Tower => NPCID.LunarTowerNebula;
    protected override int Shield { get => NPC.ShieldStrengthTowerNebula; set => NPC.ShieldStrengthTowerNebula = value; }
}

public sealed class PillarSolar : PillarPlan
{
    public override string Boss => "pillar_solar";
    protected override int Tower => NPCID.LunarTowerSolar;
    protected override int Shield { get => NPC.ShieldStrengthTowerSolar; set => NPC.ShieldStrengthTowerSolar = value; }
}
