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
    // The same with a gun: the Shark Tooth Necklace (also carried) for the Magic Quiver.
    private static readonly int[] GunAccessories = [ItemID.HermesBoots, ItemID.DemonWings, ItemID.SharkToothNecklace, ItemID.CrossNecklace, ItemID.PhilosophersStone];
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
        // Weapons this save can reach (the Marrow turns every arrow into a Bone Arrow, so the Chlorophyte arrows
        // only add damage): a Hallowed Repeater (12 Hallowed Bars, homing arrows kept), the Tactical Shotgun it
        // carries (Cursed Bullets: Cursed Flames + Musket Balls), a Chlorophyte Shotbow (18 Chlorophyte Bars),
        // a Megashark.
        "campaign_rep" => new Kit(ItemID.HallowedRepeater, ItemID.ChlorophyteArrow, Chloro, Accessories, [BuffID.Archery, BuffID.Ironskin], 400),
        "campaign_reph" => new Kit(ItemID.HallowedRepeater, ItemID.HolyArrow, Chloro, Accessories, [BuffID.Archery, BuffID.Ironskin], 400),
        "campaign_shot" => new Kit(ItemID.ChlorophyteShotbow, ItemID.ChlorophyteArrow, Chloro, Accessories, [BuffID.Archery, BuffID.Ironskin], 400),
        "campaign_tac" => new Kit(ItemID.TacticalShotgun, ItemID.CursedBullet, Chloro, GunAccessories, [BuffID.Ironskin], 400),
        "campaign_megac" => new Kit(ItemID.Megashark, ItemID.CursedBullet, Chloro, GunAccessories, [BuffID.Ironskin], 400),
        // Pairs: a reachable gun with the speedrunner's potions and 500 life, or with its accessories.
        "campaign_tacb" => new Kit(ItemID.TacticalShotgun, ItemID.CursedBullet, Chloro, GunAccessories, Kits.StandardBuffs, 500),
        "campaign_tacs" => new Kit(ItemID.TacticalShotgun, ItemID.CursedBullet, Chloro, StrongAcc, [BuffID.Ironskin], 400),
        "campaign_megab" => new Kit(ItemID.Megashark, ItemID.CursedBullet, Chloro, GunAccessories, Kits.StandardBuffs, 500),
        "campaign_b" => new Kit(ItemID.Marrow, ItemID.ChlorophyteArrow, Chloro, Accessories, [.. Kits.StandardBuffs, BuffID.Archery], 500),
        // The shotgun with the speedrunner's accessories wins (pq4 4/4); which of them: each one back to the
        // campaign's (1 boots, 2 wings, 3 scope, 4 emblem, 5 Ankh Shield).
        "campaign_tacs1" => TacSwap(0, ItemID.HermesBoots),
        "campaign_tacs2" => TacSwap(1, ItemID.DemonWings),
        "campaign_tacs3" => TacSwap(2, ItemID.SharkToothNecklace),
        "campaign_tacs4" => TacSwap(3, ItemID.CrossNecklace),
        "campaign_tacs5" => TacSwap(4, ItemID.PhilosophersStone),
        // Boots and wings decide it (pq5: Hermes Boots or Demon Wings back, 2/4 each). Reachable upgrades: Fairy
        // Wings (Souls of Flight + Pixie Dust), Beetle Wings (Souls of Flight + 8 Beetle Husks), Spectre Boots
        // (Rocket Boots from the Goblin Tinkerer).
        "campaign_tacf" => new Kit(ItemID.TacticalShotgun, ItemID.CursedBullet, Chloro, Swap(GunAccessories, 1, ItemID.FairyWings), [BuffID.Ironskin], 400),
        "campaign_tacw" => new Kit(ItemID.TacticalShotgun, ItemID.CursedBullet, Chloro, Swap(GunAccessories, 1, ItemID.BeetleWings), [BuffID.Ironskin], 400),
        "campaign_tacr" => new Kit(ItemID.TacticalShotgun, ItemID.CursedBullet, Chloro, Swap(GunAccessories, 0, ItemID.SpectreBoots), [BuffID.Ironskin], 400),
        "campaign_tacrw" => new Kit(ItemID.TacticalShotgun, ItemID.CursedBullet, Chloro,
            Swap(Swap(GunAccessories, 0, ItemID.SpectreBoots), 1, ItemID.BeetleWings), [BuffID.Ironskin], 400),
        "campaign_tough" => new Kit(ItemID.Marrow, ItemID.ChlorophyteArrow, Chloro, Accessories,
            [BuffID.Archery, BuffID.Ironskin, BuffID.Regeneration, BuffID.Endurance], 500),
        _ => new Kit(ItemID.Marrow, ItemID.ChlorophyteArrow, Chloro, Accessories, [BuffID.Archery, BuffID.Ironskin], 400),
    };

    private static int[] Swap(int[] items, int slot, int item)
    {
        int[] a = [.. items];
        a[slot] = item;
        return a;
    }

    private static Kit TacSwap(int slot, int campaignItem)
    {
        int[] acc = [.. StrongAcc];
        acc[slot] = campaignItem;
        return new Kit(ItemID.TacticalShotgun, ItemID.CursedBullet, Chloro, acc, [BuffID.Ironskin], 400);
    }

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Kits.Hardmode(plantDown: true, golemDown: true);
        NPC.downedAncientCultist = true;
        // An attempt that ends with the pillar standing leaves the event up with no pillar NPC; the next
        // attempt's first world update (WorldGen.UpdateLunarApocalypse) then finds none and starts Moon Lord's
        // countdown, and he came a minute in (pa_c, pa_w: the "deaths" after a loss were Phantasmal bolts,
        // spheres and the deathray). SpawnBoss raises the event again with its pillar.
        NPC.LunarApocalypseIsUp = false;
        NPC.TowerActiveSolar = NPC.TowerActiveVortex = NPC.TowerActiveNebula = NPC.TowerActiveStardust = false;
        NPC.MoonLordCountdown = 0;
        Kits.Apply(p, KitFor(s.Loadout), s);
    }

    private const int BridgeHalf = 60, BridgeRise = 30, PillarOverBridge = 18;
    private int bridgeRow = -1;

    /// <summary>
    /// A surface site 300 tiles out from the spawn (the pillars stand spread over the surface); "bridge": the
    /// row 30 over the highest ground under a 121-wide span there.
    /// </summary>
    public override Point ArenaSite(ScenarioConfig s)
    {
        int x = Main.spawnTileX + 300;
        if (!s.Arena.StartsWith("bridge") && !s.Arena.StartsWith("sky")) return new Point(x, Arenas.Surface(x));
        int high = int.MaxValue, half = s.Arena.StartsWith("sky") ? HalfWidth : BridgeHalf;
        for (int c = x - half; c <= x + half; c++) high = Math.Min(high, Arenas.Surface(c));
        return new Point(x, high - BridgeRise);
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
        else if (s.Arena.StartsWith("bridge"))
        {
            // The campaign's sky bridges (the Stardust pillar floats over the Twins' old one): a platform row
            // over open air ("bridge2": a second row 11 over it), the pillar over its middle.
            var rows = new List<int> { site.Y };
            if (s.Arena == "bridge2") rows.Add(site.Y - 11);
            Arenas.PlatformRows(site.X - BridgeHalf, site.X + BridgeHalf, rows);
            Arena = ArenaInfo.FromTiles(site.X - BridgeHalf, site.X + BridgeHalf, site.Y - Height, site.Y);
            foreach (int r in rows) Arena.Platforms.Add(r * 16f);
        }
        else if (s.Arena.StartsWith("sky"))
        {
            // The flat floor floated: one row of dirt 191 wide over open air, platform rows 11 and 22 over it
            // (a campaign floor under a pillar that stands in the air).
            for (int x = site.X - HalfWidth; x <= site.X + HalfWidth; x++)
            {
                Main.tile[x, site.Y].ResetToType(TileID.Dirt);
                for (int y = site.Y - Height; y < site.Y; y++) Main.tile[x, y].ClearTile();
            }
            var rows = new List<int>();
            foreach (int r in PlatformRows) rows.Add(site.Y - r);
            Arenas.PlatformRows(site.X - HalfWidth + 3, site.X + HalfWidth - 3, rows);
            Arena = ArenaInfo.FromTiles(site.X - HalfWidth, site.X + HalfWidth, site.Y - Height, site.Y);
            foreach (int r in rows) Arena.Platforms.Add(r * 16f);
        }
        else Arena = ArenaInfo.FromTiles(site.X - HalfWidth, site.X + HalfWidth, site.Y - Height, site.Y + 20);
        bridgeRow = s.Arena.StartsWith("bridge") || s.Arena == "sky" ? site.Y : -1;
        ScanLand();
        blindFor = null;
        blindTick = -100000;
        Arena.ScanGround();
        PilotLog.Line($"pillar arena {s.Arena} at {site}");
    }

    /// <summary>
    /// The campaign's floor (Campaign.PillarArena: the hall builder's 191-wide floor with platform rows 12 and 24),
    /// found again from the tiles.
    /// </summary>
    public override void Adopted(Player p, FightContext ctx)
    {
        campaign = true;
        moved = false;
        unreachable.Clear();
        stillAt = p.Center;
        stillSince = 0;
        busySince = 0;
        SetArena(ctx.Site);
    }

    private bool campaign, moved;

    private void SetArena(Point site)
    {
        Arena = ArenaInfo.FromTiles(site.X - HalfWidth, site.X + HalfWidth, site.Y - Height, site.Y + 20);
        // Standing on a shelf over open air (a sky bridge's deck): the arena is the shelf.
        static bool Deck(int x, int y) => Main.tile[x, y].HasTile && (Main.tileSolid[Main.tile[x, y].TileType] || TileID.Sets.Platforms[Main.tile[x, y].TileType]);
        int fy = site.Y;
        if (Deck(site.X, fy) && !Deck(site.X, fy + 1) && !Deck(site.X, fy + 4) && !Deck(site.X, fy + 8))
        {
            int l = site.X, r = site.X;
            while (l > site.X - HalfWidth && Deck(l - 1, fy)) l--;
            while (r < site.X + HalfWidth && Deck(r + 1, fy)) r++;
            Arena = ArenaInfo.FromTiles(l, r, fy - Height, fy);
            PilotLog.Line($"pillar arena: a deck {l}..{r} at row {fy}");
        }
        foreach (int r in new[] { 12, 24 })
        {
            int y = site.Y - r, on = 0;
            for (int x = site.X - HalfWidth; x <= site.X + HalfWidth; x++)
                if (Main.tile[x, y].HasTile && TileID.Sets.Platforms[Main.tile[x, y].TileType]) on++;
            if (on > HalfWidth) Arena.Platforms.Add(y * 16f);
        }
        Arena.ScanGround();
        ScanLand();
        blindFor = null;
        blindTick = -100000;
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
        int x = (int)(p.Center.X / 16) + (bridgeRow >= 0 ? 10 : 70);
        int y = bridgeRow >= 0 ? bridgeRow - PillarOverBridge : Arenas.GroundBelow(x, (int)(p.Center.Y / 16) - 20);
        int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_BossSpawn(p), x * 16, y * 16, Tower);
        if (i < Main.maxNPCs) Main.npc[i].target = p.whoAmI;
    }

    private NPC pillar, target, hunt;

    protected override void BuildThreats(Player p)
    {
        pillar = FindNpc(Tower);
        target = null;
        hunt = null;
        float best = float.MaxValue, bestAny = float.MaxValue;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || n.friendly || n.dontTakeDamage || n.type == Tower || n.lifeMax <= 5) continue;
            float d = Vector2.Distance(n.Center, p.Center);
            if (d < 1600f && d < bestAny && !unreachable.Contains(n.whoAmI))
            {
                bestAny = d;
                hunt = n;
            }
            if (d > 900f || !Collision.CanHitLine(p.Center, 1, 1, n.Center, 1, 1)) continue;
            if (d < best)
            {
                best = d;
                target = n;
            }
        }
        AddFactionThreats(p);
        if (Ctx.Tick % 1800 == 0)
        {
            int near = 0, seen = 0;
            foreach (NPC n in Main.npc)
                if (n.active && !n.friendly && n.lifeMax > 5 && n.type != Tower && Vector2.Distance(n.Center, p.Center) < 1600f)
                {
                    near++;
                    if (Collision.CanHitLine(p.Center, 1, 1, n.Center, 1, 1)) seen++;
                }
            PilotLog.Line($"  shield {Shield}, {near} enemies within 100 tiles ({seen} in sight, {unreachable.Count} given up), pilot ({p.Center.X / 16:F0},{p.Center.Y / 16:F0})");
        }
        // Campaign, shield down: the arena moves to where the pillar can be shot from (Campaign.PillarArena.Perch) and
        // the pilot fights its way there (pc7: walking in from the zone's edge died there every time, 11 in a row).
        if (campaign && !moved && Shield == 0 && pillar != null && global::BossPilot.Campaign.PillarArena.Perch(Tower) is Point perch)
        {
            moved = true;
            SetArena(perch);
            PilotLog.Line($"pillar arena moved to the perch {perch}");
        }
        divers.Clear();
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.VortexRifleman && Vector2.Distance(n.Center, p.Center) < 900f
                && Collision.CanHitLine(n.Center, 0, 0, p.Center, 0, 0))
                divers.Add((n.Center, Math.Max(0f, n.ai[3]) / 30f));
        if (Shield == 0) RefreshSight(pillar);
        Planner.Objective = (k, st, b) => Objective(st);
    }

    // Faction attacks the straight-line model got wrong (pq1-pq3, campaign kits on Stardust: the Milkyway Weaver's
    // head a quarter of the damage, then the Flow Invader's stars and the Twinkles).
    private static readonly HashSet<int> OwnNpcs = [NPCID.StardustWormHead, NPCID.StardustCellBig, NPCID.NebulaHeadcrab];
    private static readonly HashSet<int> OwnProjectiles = [ProjectileID.StardustJellyfishSmall, ProjectileID.Twinkle, ProjectileID.StardustSoldierLaser, ProjectileID.NebulaBolt];
    private readonly List<BeamThreat> beams = [];
    protected override ISet<int> ModelledNpcs => OwnNpcs;
    protected override ISet<int> ModelledProjectiles => OwnProjectiles;

    private readonly List<LeadShot> leads = [];
    private readonly List<(Vector2 at, float charge)> divers = [];

    private void AddFactionThreats(Player p)
    {
        int lead = 0;
        foreach (NPC n in Main.npc)
        {
            // A Storm Diver's charge (NPC.AI ai[3] 0-30, counting up while the player is within 800 px, in sight
            // and more beside than above or below it) fires four lasers from its gun at 30 px/tick, aimed ahead
            // (pq11: nine tenths of the damage on Vortex).
            if (n.active && n.type == NPCID.VortexRifleman && n.ai[3] >= 0f && n.ai[3] < 30f)
            {
                // Utils.GetChaseResults with half the player's velocity: aimed ahead; four lasers jittered
                // 0.8 px a step over three steps a tick, a fan ~30 px wide by the time it arrives.
                int left = 30 - (int)n.ai[3];
                if (lead == leads.Count) leads.Add(new LeadShot());
                LeadShot t = leads[lead++];
                t.Origin = n.Center + new Vector2(n.direction * 30, 2f) + n.velocity * left;
                t.Speed = 30f; t.Half = 20f; t.Lead = 0.5f; t.Delay = left;
                t.Tag = "diver_shot"; t.Margin = 4f; t.Grow = 0.1f; t.Weight = 1f;
                Planner.Threats.Add(t);
            }
            if (!n.active || !OwnNpcs.Contains(n.type) || Vector2.DistanceSquared(n.Center, p.Center) > 1600f * 1600f) continue;
            NPC npc = n;
            if (n.type == NPCID.StardustWormHead)
                Func("weaver", (centers, boxes) => SteerWorm(npc, centers, boxes, 9f, 0.3f), 4f, 0.15f);
            // NPC.AI aiStyle 85 in sight of the player (ai[0] 1): homes in at 8 px/tick (Star Cell; the Brain
            // Suckler 5.5, on the head) plus distance/100, blended 1/50 per tick. pq6: the Star Cells hit hardest.
            else if (n.ai[0] == 1f)
                Func($"homing{n.type}", (centers, boxes) => Homing(npc, centers, boxes, npc.type == NPCID.StardustCellBig ? 8f : 5.5f,
                    npc.type == NPCID.NebulaHeadcrab ? -21f : 0f), 4f, 0.2f);
            else Linear($"npc{n.type}", n.Center, n.velocity, n.width / 2f, n.height / 2f, 1000, 1, 4f, 0.3f);
        }
        int beam = 0;
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || !pr.hostile || Vector2.DistanceSquared(pr.Center, p.Center) > 2400f * 2400f) continue;
            float hw = pr.width / 2f, hh = pr.height / 2f;
            if (pr.type == ProjectileID.StardustSoldierLaser)
            {
                // Projectile.AI aiStyle 84: the Stargazer's beam, held at its shoulder along the direction it was
                // fired (at the player, jittered), out to the first tile (localAI[1], <= 2400 px); 90 ticks, harmless
                // for the first 30 (Projectile.Damage skips it).
                if (beam == beams.Count) beams.Add(new BeamThreat());
                BeamThreat t = beams[beam++];
                Vector2 dir = pr.velocity.SafeNormalize(Vector2.UnitX);
                float len = pr.localAI[1] > 0f ? pr.localAI[1] : 2400f;
                t.Set(pr.Center, pr.Center + dir * len, 12f, Math.Max(0, 31 - (int)pr.localAI[0]), 90 - (int)pr.localAI[0]);
                t.Tag = "beam537"; t.Margin = 6f; t.Grow = 0.1f; t.Weight = 1f;
                Planner.Threats.Add(t);
                continue;
            }
            if (Vector2.DistanceSquared(pr.Center, p.Center) > 1600f * 1600f) continue;
            if (pr.type == ProjectileID.NebulaEye)
            {
                // The Nebula Floater's eye (aiStyle 102 too) fires a laser every 180 ticks it sees the player: 8 px a
                // step, three steps a tick (extraUpdates 2).
                int left = 180 - (int)pr.ai[0];
                if (left > 0 && left < Planner.H) Virtual("eye_laser", pr.Center, 24f, 8f, 1f, left);
            }
            if (pr.type == ProjectileID.NebulaBolt)
            {
                // A Predictor's bolt hangs where it was dropped for 90 ticks, then flies at the player at 20 px/tick.
                int left = 90 - (int)pr.ai[0];
                if (left <= 0) Linear("bolt", pr.Center, pr.velocity, hw, hh, pr.timeLeft, 1 + pr.extraUpdates, 3f, 0.12f);
                else
                {
                    Linear("bolt_held", pr.Center, pr.velocity, hw, hh, left, 1, 3f, 0.12f);
                    if (left < Planner.H) Virtual("bolt_launch", pr.Center + pr.velocity * left, 20f, hw + 6f, 1f, left);
                }
                continue;
            }
            if (pr.type == ProjectileID.StardustJellyfishSmall)
            {
                // Projectile.AI aiStyle 102: rides along with its Flow Invader until ai[0] reaches 210, then
                // flies at the player at 16 px/tick (aim jittered by up to 50 px and 20%).
                int left = 210 - (int)pr.ai[0];
                if (left <= 0)
                {
                    Linear("star", pr.Center, pr.velocity, hw, hh, pr.timeLeft, 1 + pr.extraUpdates, 3f, 0.12f);
                    continue;
                }
                int o = (int)pr.ai[1];
                Vector2 ride = o >= 0 && o < Main.maxNPCs && Main.npc[o].active ? Main.npc[o].velocity : Vector2.Zero;
                Linear("star_held", pr.Center, ride, hw, hh, left, 1, 3f, 0.12f);
                if (left < Planner.H) Virtual("star_launch", pr.Center + ride * left, 16f, hw + 6f, 1f, left);
            }
            else if (pr.type == ProjectileID.Twinkle)
                // Thrown up three at a time when a Twinkle bursts: gravity 0.1, gone after 60 ticks.
                Linear("twinkle", pr.Center, pr.velocity, hw, hh, Math.Max(1, 60 - (int)pr.ai[0]), 1, 3f, 0.12f, gravity: 0.1f);
        }
    }

    private static void Homing(NPC n, Vector2[] centers, Box[] boxes, float speed, float aimDy)
    {
        Vector2 pos = n.Center, vel = n.velocity;
        float hw = n.width / 2f, hh = n.height / 2f;
        for (int k = 0; k < Planner.H; k++)
        {
            Vector2 d = (centers?[k] ?? pos) + new Vector2(0f, aimDy) - pos;
            float len = d.Length();
            if (len > 1f) vel = (vel * 49f + d / len * (speed + len / 100f)) / 50f;
            pos += vel;
            boxes[k] = Box.Around(pos, hw, hh);
        }
    }

    /// <summary>
    /// A shot fired at tick Delay from Origin toward where the candidate path is then plus Lead times its velocity
    /// over the flight (a shooter that leads its aim), straight on at Speed.
    /// </summary>
    private sealed class LeadShot : Threat
    {
        public Vector2 Origin;
        public float Speed, Half, Lead;
        public int Delay;
        public override bool Reactive => true;

        public override void Predict(Vector2[] centers)
        {
            Vector2 p = Origin, v = Vector2.Zero;
            for (int k = 0; k < Planner.H; k++)
            {
                if (k < Delay || centers == null) { Boxes[k] = Box.None; continue; }
                if (k == Delay)
                {
                    Vector2 at = centers[k], vel = k > 0 ? centers[k] - centers[k - 1] : Vector2.Zero;
                    Vector2 aim = at + vel * Lead * (Vector2.Distance(at, Origin) / Speed) - Origin;
                    v = aim * (Speed / Math.Max(1f, aim.Length()));
                }
                p += v;
                Boxes[k] = Box.Around(p, Half, Half);
            }
        }
    }

    /// <summary>A beam segment that damages over ticks [from, to) of the horizon, with the exact segment clearance.</summary>
    private sealed class BeamThreat : Threat
    {
        private Endgame.Shape shape;
        private Box bounds;
        private int from, to;

        public void Set(Vector2 a, Vector2 b, float halfWidth, int from, int to)
        {
            shape = Endgame.Shape.Segment(a, b, halfWidth);
            bounds = new Box(Math.Min(a.X, b.X) - halfWidth, Math.Min(a.Y, b.Y) - halfWidth, Math.Max(a.X, b.X) + halfWidth, Math.Max(a.Y, b.Y) + halfWidth);
            this.from = from;
            this.to = to;
        }

        public override void Predict(Vector2[] centers)
        {
            for (int k = 0; k < Planner.H; k++) Boxes[k] = k >= from && k < to ? bounds : Box.None;
        }

        public override float Gap(int k, in Box pilot) =>
            shape.Clearance(pilot.Center, new Vector2((pilot.X1 - pilot.X0) * 0.5f, (pilot.Y1 - pilot.Y0) * 0.5f));
    }

    /// <summary>
    /// A worm head that always steers (NPC.AI_006_Worms with every tile counted as dug, as the Milkyway Weaver
    /// and the Crawltipede are): toward the tile under the pilot's center at `speed`, `accel` per axis per tick.
    /// </summary>
    private static void SteerWorm(NPC head, Vector2[] centers, Box[] boxes, float speed, float accel)
    {
        Vector2 pos = head.position, vel = head.velocity;
        float w = head.width, h = head.height;
        for (int k = 0; k < Planner.H; k++)
        {
            Vector2 tgt = centers?[k] ?? head.Center;
            float tx = (int)(tgt.X / 16f) * 16, ty = (int)(tgt.Y / 16f) * 16;
            float cx = (int)((pos.X + w * 0.5f) / 16f) * 16, cy = (int)((pos.Y + h * 0.5f) / 16f) * 16;
            float dx = tx - cx, dy = ty - cy;
            float dist = Math.Max(1f, (float)Math.Sqrt(dx * dx + dy * dy));
            float sx = dx * speed / dist, sy = dy * speed / dist;
            if ((vel.X > 0f && sx > 0f) || (vel.X < 0f && sx < 0f) || (vel.Y > 0f && sy > 0f) || (vel.Y < 0f && sy < 0f))
            {
                if (vel.X < sx) vel.X += accel; else if (vel.X > sx) vel.X -= accel;
                if (vel.Y < sy) vel.Y += accel; else if (vel.Y > sy) vel.Y -= accel;
                if (Math.Abs(sy) < speed * 0.2f && ((vel.X > 0f && sx < 0f) || (vel.X < 0f && sx > 0f)))
                    vel.Y += vel.Y > 0f ? accel * 2f : -accel * 2f;
                if (Math.Abs(sx) < speed * 0.2f && ((vel.Y > 0f && sy < 0f) || (vel.Y < 0f && sy > 0f)))
                    vel.X += vel.X > 0f ? accel * 2f : -accel * 2f;
            }
            else if (Math.Abs(dx) > Math.Abs(dy))
            {
                if (vel.X < sx) vel.X += accel * 1.1f; else if (vel.X > sx) vel.X -= accel * 1.1f;
                if (Math.Abs(vel.X) + Math.Abs(vel.Y) < speed * 0.5f) vel.Y += vel.Y > 0f ? accel : -accel;
            }
            else
            {
                if (vel.Y < sy) vel.Y += accel * 1.1f; else if (vel.Y > sy) vel.Y -= accel * 1.1f;
                if (Math.Abs(vel.X) + Math.Abs(vel.Y) < speed * 0.5f) vel.X += vel.X > 0f ? accel : -accel;
            }
            pos += vel;
            boxes[k] = new Box(pos.X, pos.Y, pos.X + w, pos.Y + h);
        }
    }

    private float Objective(PilotState s)
    {
        Vector2 c = s.Center;
        // Out of the arena: back in, the soft walls near it (quadratic, capped) and linearly from far (the arena may
        // have moved to the perch, 100+ tiles off).
        float outX = Math.Max(0f, Math.Max(Arena.Left + 60f - c.X, c.X - (Arena.Right - 60f))) / 32f;
        float outT = Math.Max(0f, Arena.Top + 48f - c.Y) / 32f;
        float cost = Math.Min(outX * outX, 40f) + outX + outT * outT + WingReserveCost(s);
        bool inside = c.X >= Arena.Left && c.X <= Arena.Right;
        // Room from the nearest enemy (most of them close in to hit), the floor's middle otherwise.
        if (target != null)
        {
            float d = Vector2.Distance(c, target.Center);
            if (d < 220f) cost += (220f - d) / 40f;
        }
        cost += Math.Abs(c.X - Arena.Mid.X) / 300f;
        // Nothing in sight while the shield is up: after the nearest enemy (pc8, Solar: stuck ones filled the spawn
        // cap, NPC.SpawnNPC counts every NPC near the player, and the pilot stood 600 s with no kill).
        if (target == null && hunt != null && Shield > 0)
            cost += Math.Max(0f, Vector2.Distance(c, hunt.Center) - 160f) / 64f;
        // Under the arena's ground (a hollow past its ends): back up (pq7: chased off the left end into one,
        // the pilot spent nine minutes there out of the pillar's sight, its shield already down).
        // A floor laid over a valley has open air under it, reached past its ends (pq8: in there for 850 s, 87 tiles
        // in): toward the nearer end too.
        float under = inside ? c.Y - Arena.GroundUnder(c.X - 8f, c.X + 8f) : 0f;
        if (under > 0f) cost += 2f + under / 12f + Math.Max(0f, Math.Min(c.X - Arena.Left, Arena.Right - c.X)) / 48f;
        // A Storm Diver charges its volley only while the player is within 800 px, in sight and within 45 degrees of
        // its horizontal, and its count runs back down otherwise (NPC.AI ai[3]): above or below them it never fires.
        foreach ((Vector2 at, float charge) in divers)
        {
            Vector2 d = c - at;
            if (Math.Abs(d.Y) <= Math.Abs(d.X) && d.LengthSquared() < 800f * 800f) cost += 1.5f + 4f * charge;
        }
        // Shield up: near the land (pc11, Solar: on an old one-row bridge 70 rows over it, out of its enemies' sight
        // and reach, while they spawned and rolled about below).
        if (Shield > 0 && land != null)
        {
            int li = Math.Clamp((int)(c.X / 16) - landX0, 0, land.Length - 1);
            float above = (land[li] * 16f - c.Y) / 16f;
            if (above > 26f) cost += (above - 26f) * 1f;
        }
        // Shield down: toward the floor that sees the pillar (the campaign's floors see it from half their width).
        if (Shield == 0 && blindFor != null)
        {
            int i = Math.Clamp((int)(c.X / 16) - blindX0, 0, blindFor.Length - 1);
            if (blindFor[i] > 0) cost += 1f + blindFor[i] * 0.15f;
        }
        return cost;
    }

    // Per arena column: the land's top row (Campaign.PillarArena.Ground: sky bridges skipped).
    private int[] land;
    private int landX0;

    private void ScanLand()
    {
        landX0 = (int)(Arena.Left / 16) - 2;
        int n = (int)(Arena.Right / 16) + 2 - landX0 + 1;
        land = new int[n];
        for (int i = 0; i < n; i++) land[i] = global::BossPilot.Campaign.PillarArena.Ground(landX0 + i);
    }

    // Per arena column: tiles to the nearest column whose floor or platform spots see the pillar (0: this one does).
    private int[] blindFor;
    private int blindX0, blindTick = -100000;

    private void RefreshSight(NPC tower)
    {
        if (tower == null || Ctx.Tick - blindTick < 300) return;
        blindTick = Ctx.Tick;
        blindX0 = (int)(Arena.Left / 16);
        int n = (int)(Arena.Right / 16) - blindX0 + 1;
        blindFor ??= new int[n];
        var levels = new List<float>();
        for (int i = 0; i < n; i++)
        {
            float x = (blindX0 + i) * 16 + 8;
            levels.Clear();
            levels.Add(Arena.GroundUnder(x - 8f, x + 8f) - 24f);
            foreach (float row in Arena.Platforms) levels.Add(row - 24f);
            bool sees = false;
            foreach (float y in levels) sees |= Collision.CanHitLine(new Vector2(x, y), 1, 1, tower.Center, 1, 1);
            blindFor[i] = sees ? 0 : int.MaxValue;
        }
        for (int i = 1; i < n; i++) if (blindFor[i - 1] != int.MaxValue) blindFor[i] = Math.Min(blindFor[i], blindFor[i - 1] + 1);
        for (int i = n - 2; i >= 0; i--) if (blindFor[i + 1] != int.MaxValue) blindFor[i] = Math.Min(blindFor[i], blindFor[i + 1] + 1);
        for (int i = 0; i < n; i++) if (blindFor[i] == int.MaxValue) blindFor[i] = 0;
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

    /// <summary>
    /// until "shield": done once the shield is down (the campaign then goes where it can shoot the pillar). In the
    /// campaign, "stuck" after 10 s without moving 3 tiles and with no enemy in sight (pc8, Solar: in a hollow on the
    /// way to the perch for 800 s; the route's navigator can dig out).
    /// </summary>
    public override string EarlyEnd(Player p, ScenarioConfig s)
    {
        if (s.Until == "shield" && Shield == 0) return "shield_down";
        if (!campaign || Ctx == null) return null;
        // Out of the pillar's zone (its enemies spawn within 4000 px): nothing here counts (pc16: a fight begun 400
        // tiles from the Vortex pillar after a death chased slimes).
        if (pillar != null && Vector2.Distance(p.Center, pillar.Center) > 235f * 16f) return "out_of_zone";
        // Nothing to shoot or hunt for 45 s with the shield up: the spawn cap is full of enemies stuck out of reach
        // (brs1 b2, Solar: shield 1 with 8 given up, nothing new for 10 minutes): somewhere else along the zone's edge.
        if (Shield > 0 && (target != null || hunt != null)) busySince = Ctx.Tick;
        else if (Shield > 0 && Ctx.Tick - busySince > 2700)
        {
            global::BossPilot.Campaign.PillarArena.Stalls++;
            PilotLog.Line($"  stalled at ({p.Center.X / 16:F0},{p.Center.Y / 16:F0}), {unreachable.Count} given up; next edge spot {(global::BossPilot.Campaign.PillarArena.Stalls)}");
            return "stalled";
        }
        if (Ctx.Tick % 60 == 0)
        {
            // Wanting to move: after an enemy out of sight, or outside the arena (moved to the perch).
            bool outside = p.Center.X < Arena.Left - 32f || p.Center.X > Arena.Right + 32f;
            bool hunting = hunt != null && Shield > 0;
            if (target != null || !hunting && !outside || Vector2.Distance(p.Center, stillAt) > 48f)
            {
                stillAt = p.Center;
                stillSince = Ctx.Tick;
            }
            else if (Ctx.Tick - stillSince > 600)
            {
                stillAt = p.Center;
                stillSince = Ctx.Tick;
                // An enemy that cannot be reached (in the ground, behind a wall): hunt another (pc10, Solar: the
                // fight kept ending "stuck" on one).
                if (!outside)
                {
                    int li = land == null ? -1 : Math.Clamp((int)(p.Center.X / 16) - landX0, 0, land.Length - 1);
                    PilotLog.Line($"  hunt gives up on npc{hunt.type} at ({hunt.Center.X / 16:F0},{hunt.Center.Y / 16:F0}), pilot ({p.Center.X / 16:F0},{p.Center.Y / 16:F0}) land {(li < 0 ? -1 : land[li])}");
                    unreachable.Add(hunt.whoAmI);
                    return null;
                }
                PilotLog.Line($"  stuck at ({p.Center.X / 16:F0},{p.Center.Y / 16:F0}) outside the arena {Arena.Left / 16:F0}..{Arena.Right / 16:F0}");
                return "stuck";
            }
        }
        return null;
    }

    private Vector2 stillAt;
    private int stillSince, busySince;
    private readonly HashSet<int> unreachable = [];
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
