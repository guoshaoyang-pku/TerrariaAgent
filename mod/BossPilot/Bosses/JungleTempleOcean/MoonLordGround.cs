using System;
using System.Collections.Generic;
using BossPilot.Bosses.Endgame;
using BossPilot.Common;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Bosses.JungleTempleOcean;

/// <summary>
/// Moon Lord fought on foot with wings: the campaign has no Witch's Broom for the Endgame plan's hover, so MoonLord
/// hands campaign fights here. The Endgame plan's kernel models (MoonLordModels.cs: the core's chase frame, the
/// hands' and head's bolt and sphere volleys, deathrays, True Eyes, Phantasmal Eyes) are one planner threat
/// stepped in lockstep along every candidate path (HazardSet: the parts ride on the core's predicted motion).
/// The core steers to sit 130 px under the pilot, faster than a run; the pilot keeps to one side of it on the
/// floor and the platform rows and shoots the head first (its deathray), then the weaker hand, then the core.
/// </summary>
public sealed class MoonLordGround : PilotPlan
{
    /// <summary>Not a catalog boss: MoonLord delegates its campaign fights to this plan.</summary>
    public override string Boss => "moon_lord_ground";

    private const int HalfWidth = 95, Height = 70;
    private static readonly int[] PlatformRows = [11, 22];

    private static readonly HashSet<int> Npcs = [NPCID.MoonLordCore, NPCID.MoonLordHand, NPCID.MoonLordHead, NPCID.MoonLordFreeEye, NPCID.MoonLordLeechBlob];
    private static readonly HashSet<int> Projs =
    [
        ProjectileID.PhantasmalEye, ProjectileID.PhantasmalSphere, ProjectileID.PhantasmalDeathray, ProjectileID.MoonLeech, ProjectileID.PhantasmalBolt,
    ];
    protected override ISet<int> ModelledNpcs => Npcs;
    protected override ISet<int> ModelledProjectiles => Projs;

    private static readonly int[] Chloro = [ItemID.ChlorophyteHelmet, ItemID.ChlorophytePlateMail, ItemID.ChlorophyteGreaves];
    private static readonly int[] BowAccessories = [ItemID.HermesBoots, ItemID.DemonWings, ItemID.MagicQuiver, ItemID.CrossNecklace, ItemID.PhilosophersStone];
    private static readonly int[] GunAccessories = [ItemID.HermesBoots, ItemID.DemonWings, ItemID.SharkToothNecklace, ItemID.CrossNecklace, ItemID.PhilosophersStone];
    private static readonly int[] StrongAccessories = [ItemID.FrostsparkBoots, ItemID.FishronWings, ItemID.SniperScope, ItemID.DestroyerEmblem, ItemID.AnkhShield];

    // What the campaign carries out of the pillars: the Tactical Shotgun with Cursed Bullets (or a Phantasm from 18
    // Vortex Fragments, with its Chlorophyte arrows), Chlorophyte armor, Demon Wings.
    private static Kit KitFor(string tier) => tier switch
    {
        "campaign_ph" => new Kit(ItemID.Phantasm, ItemID.ChlorophyteArrow, Chloro, BowAccessories, [BuffID.Archery, BuffID.Ironskin], 400),
        // Staying power the save could add: 18 Life Fruits in its jungle (490), brewable Regeneration; and all the potions.
        "campaign_ph500" => new Kit(ItemID.Phantasm, ItemID.ChlorophyteArrow, Chloro, BowAccessories, [BuffID.Archery, BuffID.Ironskin, BuffID.Regeneration], 500),
        "campaign_phall" => new Kit(ItemID.Phantasm, ItemID.ChlorophyteArrow, Chloro, BowAccessories, [.. Kits.StandardBuffs, BuffID.Archery], 500),
        // Holy Arrows: no homing onto the leech clots (Chlorophyte: ~10% of the damage went into them).
        "campaign_phallh" => new Kit(ItemID.Phantasm, ItemID.HolyArrow, Chloro, BowAccessories, [.. Kits.StandardBuffs, BuffID.Archery], 500),
        "campaign_ph490h" => new Kit(ItemID.Phantasm, ItemID.HolyArrow, Chloro, BowAccessories, [BuffID.Archery, BuffID.Ironskin, BuffID.Regeneration], 490),
        "campaign_marrow" => new Kit(ItemID.Marrow, ItemID.ChlorophyteArrow, Chloro, BowAccessories, [BuffID.Archery, BuffID.Ironskin], 400),
        "campaign_strong" => new Kit(ItemID.ChainGun, ItemID.ChlorophyteBullet, [ItemID.ShroomiteHelmet, ItemID.ShroomiteBreastplate, ItemID.ShroomiteLeggings],
            StrongAccessories, Kits.StandardBuffs, 500),
        _ => new Kit(ItemID.TacticalShotgun, ItemID.CursedBullet, Chloro, GunAccessories, [BuffID.Ironskin], 400),
    };

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Kits.Hardmode(plantDown: true, golemDown: true);
        NPC.downedAncientCultist = true;
        NPC.LunarApocalypseIsUp = false;
        NPC.TowerActiveSolar = NPC.TowerActiveVortex = NPC.TowerActiveNebula = NPC.TowerActiveStardust = false;
        NPC.MoonLordCountdown = 0;
        Kits.Apply(p, KitFor(s.Loadout), s);
    }

    public override Point ArenaSite(ScenarioConfig s)
    {
        int x = Main.spawnTileX + 300;
        return new Point(x, Arenas.Surface(x));
    }

    /// <summary>"flat": a cleared box over a dirt floor with platform rows 11 and 22 (the pillars' floor); else the ground as it is.</summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        if (s.Arena.StartsWith("flat"))
        {
            Arenas.Carve(site, 2 * HalfWidth + 1, Height, TileID.Dirt, TileID.Grass, 4);
            var rows = new List<int>();
            foreach (int r in PlatformRows) rows.Add(site.Y - r);
            Arenas.PlatformRows(site.X - HalfWidth + 3, site.X + HalfWidth - 3, rows);
            Arena = ArenaInfo.FromTiles(site.X - HalfWidth, site.X + HalfWidth, site.Y - Height, site.Y);
            foreach (int r in rows) Arena.Platforms.Add(r * 16f);
            Arena.ScanGround();
        }
        else Arena = Measure(site);
        PilotLog.Line($"moon lord arena {s.Arena} at {site}");
    }

    /// <summary>A campaign fight: the ground around where Moon Lord found the pilot, with any platform rows across it.</summary>
    public override void Adopted(Player p, FightContext ctx) => Arena = Measure(ctx.Site);

    private static ArenaInfo Measure(Point site)
    {
        int x0 = site.X - HalfWidth, x1 = site.X + HalfWidth, floor = site.Y, high = site.Y;
        for (int x = x0; x <= x1; x++)
        {
            int g = Arenas.GroundBelow(x, site.Y - 40, 80);
            floor = Math.Max(floor, g);
            high = Math.Min(high, g);
        }
        ArenaInfo a = ArenaInfo.FromTiles(x0, x1, high - Height, floor);
        for (int y = high - Height + 2; y < floor - 3; y++)
        {
            int n = 0;
            for (int x = x0; x <= x1; x++)
                if (Main.tile[x, y].HasTile && TileID.Sets.Platforms[Main.tile[x, y].TileType]) n++;
            if (n > HalfWidth) a.Platforms.Add(y * 16f);
        }
        a.ScanGround();
        return a;
    }

    private readonly HazardSet set = new() { Tag = "moon", Margin = 6f, Grow = 0.15f, Weight = 1f };
    private NPC core;

    protected override void BuildThreats(Player p)
    {
        core = FindNpc(NPCID.MoonLordCore);
        set.Hazards.Clear();
        MoonLord.Collect(p, set.Hazards, Planner.H);
        set.Seal();
        Planner.Threats.Add(set);
        Planner.Objective = (k, st, b) => Objective(st);
    }

    private float Objective(PilotState s)
    {
        Vector2 c = s.Center;
        float cost = BoundsCost(c, 60f, 48f) + WingReserveCost(s);
        if (core == null) return cost + Math.Abs(c.X - Arena.Mid.X) / 200f;
        // To one side of the core (it closes in under the pilot; the hands spawn their eyes, spheres and bolts
        // 330-700 px out of it), within easy reach of the head over it.
        float dx = Math.Abs(c.X - core.Center.X);
        if (dx < 250f) cost += (250f - dx) / 40f;
        if (dx > 700f) cost += (dx - 700f) / 60f;
        return cost;
    }

    protected override Vector2? AimTarget(Player p, out Vector2 v)
    {
        v = Vector2.Zero;
        // The head first (its deathray), then the weaker hand, then the core.
        NPC best = null;
        float bestScore = float.MaxValue;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || n.dontTakeDamage) continue;
            float score = n.type switch
            {
                NPCID.MoonLordHead => 0f,
                NPCID.MoonLordHand => 1f + n.life / (float)n.lifeMax,
                NPCID.MoonLordCore => 3f,
                _ => float.MaxValue,
            };
            if (score < bestScore && Collision.CanHitLine(p.Center, 1, 1, n.Center, 1, 1)) { bestScore = score; best = n; }
        }
        if (best == null)
        {
            NPC head = FindNpc(NPCID.MoonLordHead);
            return head != null && head.ai[0] != -2f ? head.Center : core?.Center;
        }
        v = best.velocity;
        return best.Center;
    }

    protected override NPC BossNpc() => core;
}
