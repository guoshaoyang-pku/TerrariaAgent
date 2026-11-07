using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common;
using BossPilot.Bosses.BeeSkelWof;
using Grenades = BossPilot.Bosses.EvilDeer.Grenades;

namespace BossPilot.Bosses;

/// <summary>
/// Skeletron (head 35 aiStyle 11, hands 36 aiStyle 12). Kernel facts used:
/// Main.IsItDay() forces ai[1] = 2 (1000 damage, 9999 defense) and a target more
/// than 2000 px away makes it despawn (ai[1] = 3); 1.4.4.9 has no "left the
/// dungeon" check in Classic. Head: ai[1] = 0 hovers with its top 250 px above
/// the pilot's top for 800 ticks, ai[1] = 1 spins toward the pilot at 1.5 px/tick
/// for 400 ticks (defense -10). Hands alternate (ai[3] staggered by 150): rise to
/// 200 px above the head then slam at the pilot at 18 px/tick, later swing out
/// to 500 px and sweep at 17 px/tick; both aimed at the pilot's center at launch.
/// Classic shoots no skulls. Dungeon spawns: ZoneDungeon needs 250 dungeon
/// bricks nearby, the pilot below worldSurface and a dungeon wall at its center;
/// before Skeletron is downed every dungeon spawn is a Dungeon Guardian
/// (spawnRate 10), so the arena sits where maxSpawns stays 5 (pilot top above
/// worldSurface*16 + 1080 px) and Calming (x0.6) makes it 5 &lt; Skeletron's 6 npc slots.
/// </summary>
public sealed class Skeletron : PilotPlan
{
    public override string Boss => "skeletron";

    // After Queen Bee: same ranged kit (Molten Fury + Jester's Arrows pierce the hands
    // and fly straight up at the head), Fossil armor, standard mobility accessories.
    private static readonly Kit.Tier MinPreboss = new(
        ItemID.DemonBow, ItemID.JestersArrow, 999,
        ItemID.FossilHelm, ItemID.FossilShirt, ItemID.FossilPants,
        [ItemID.HermesBoots, ItemID.CloudinaBottle],
        [BuffID.Ironskin, BuffID.Calm], Life: 240);

    private static readonly Kit.Tier StageDefault = new(
        ItemID.MoltenFury, ItemID.JestersArrow, 999,
        ItemID.FossilHelm, ItemID.FossilShirt, ItemID.FossilPants,
        [ItemID.HermesBoots, ItemID.CloudinaBalloon, ItemID.Aglet, ItemID.AnkletoftheWind, ItemID.LuckyHorseshoe],
        [BuffID.Swiftness, BuffID.Ironskin, BuffID.Regeneration, BuffID.Archery, BuffID.Calm], Life: 340, Potion: ItemID.HealingPotion);

    // One stage ahead (dungeon loot, pre-WoF): Hellwing Bow, Necro armor.
    private static readonly Kit.Tier StagePlus = new(
        ItemID.HellwingBow, ItemID.JestersArrow, 999,
        ItemID.NecroHelmet, ItemID.NecroBreastplate, ItemID.NecroGreaves,
        [ItemID.HermesBoots, ItemID.CloudinaBalloon, ItemID.Aglet, ItemID.AnkletoftheWind, ItemID.LuckyHorseshoe],
        [BuffID.Swiftness, BuffID.Ironskin, BuffID.Regeneration, BuffID.Archery, BuffID.Calm], Life: 400, Potion: ItemID.HealingPotion);

    // What the campaign carries after Plantera (Skeletron put off until then): Marrow + Holy Arrows,
    // Hallowed armor, no wings (this pilot's model is wingless).
    private static readonly Kit.Tier Campaign = new(
        ItemID.Marrow, ItemID.HolyArrow, 999,
        ItemID.HallowedHelmet, ItemID.HallowedPlateMail, ItemID.HallowedGreaves,
        [ItemID.HermesBoots, ItemID.MagicQuiver, ItemID.SharkToothNecklace, ItemID.CrossNecklace],
        [], Life: 400, Potion: ItemID.GreaterHealingPotion);

    // The Classic WR order fights Skeletron before the Wall of Flesh, after a short opening: what the campaign's
    // opening (scripts/campaign_eoc.json up to 'equip') leaves on new seeds. With Flaming or Jester's Arrows.
    private static readonly Kit.Tier WrEarly = new(
        ItemID.PlatinumBow, ItemID.FlamingArrow, 999,
        ItemID.PumpkinHelmet, ItemID.PumpkinBreastplate, ItemID.PumpkinLeggings,
        [ItemID.HermesBoots], [], Life: 200);

    private static readonly Kit.Tier WrEarlyJester = WrEarly with { Ammo = ItemID.JestersArrow, Buffs = [BuffID.Ironskin] };

    // What seeds 3 and 11 carried out of the opening: no armor, no accessories, 160 life.
    private static readonly Kit.Tier WrBare = WrEarly with { Head = ItemID.None, Body = ItemID.None, Legs = ItemID.None, Accessories = [], Life = 160 };

    private static readonly Kit.Tier WrBareJester = WrBare with { Ammo = ItemID.JestersArrow };

    // One upgrade each over the bare kit: iron armor (from the ore the opening mines), or 4 more life crystals.
    private static readonly Kit.Tier WrIron = WrBare with { Head = ItemID.IronHelmet, Body = ItemID.IronChainmail, Legs = ItemID.IronGreaves };

    private static readonly Kit.Tier WrLife = WrBare with { Life = 240 };

    // The early kit's two halves at its 200 life: Hermes Boots alone, pumpkin armor alone.
    private static readonly Kit.Tier WrBoots = WrBare with { Accessories = [ItemID.HermesBoots], Life = 200 };

    private static readonly Kit.Tier WrPumpkin = WrEarly with { Accessories = [] };

    // The WR's own kit at 12:45 (video frame): 95 Grenades from the Demolitionist, 180 life, no armor seen.
    private static readonly Kit.Tier WrGrenade = new(
        ItemID.Grenade, 0, 0, ItemID.None, ItemID.None, ItemID.None, [ItemID.HermesBoots], [], Life: 180);

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Main.hardMode = s.Loadout == "campaign"; // pre-hardmode boss; JobRunner never resets world progression
        // "gear:<bow>:<ammo>:<life>[:<accessory>...]": a run's actual bag, no armor (the WR route's post-hellevator check).
        if (s.Loadout?.StartsWith("gear:") == true)
        {
            string[] g = s.Loadout.Split(':');
            int Id(string n) => ItemID.Search.TryGetId(n, out int id) ? id : throw new ArgumentException($"unknown item {n}");
            var gear = WrBare with { Weapon = Id(g[1]), Ammo = Id(g[2]), Life = int.Parse(g[3]), Accessories = g.Skip(4).Select(Id).ToArray() };
            Kit.Apply(p, gear, s.MaxDurationSeconds);
            return;
        }
        Kit.Tier tier = s.Loadout switch
        {
            "min_preboss" => MinPreboss, "stage_plus" => StagePlus, "campaign" => Campaign, "wr_early" => WrEarly,
            "wr_early_jester" => WrEarlyJester, "wr_grenade" => WrGrenade, "wr_bare" => WrBare,
            "wr_bare_jester" => WrBareJester, "wr_iron" => WrIron, "wr_life" => WrLife, "wr_boots" => WrBoots, "wr_pumpkin" => WrPumpkin, _ => StageDefault,
        };
        Kit.Apply(p, Main.masterMode ? Kit.Master(tier) : tier, s.MaxDurationSeconds);
    }

    /// <summary>
    /// The dungeon scenarios fight where runners do: on the surface in front of the dungeon
    /// entrance, on the side toward the world center (the Old Man's door; inside, Dungeon
    /// Guardians one-shot). The old site was a room carved 63 rows down inside the dungeon.
    /// </summary>
    public override Point ArenaSite(ScenarioConfig s)
    {
        if (s.Biome != "dungeon") return ArenaSites.Default(s.Biome);
        int x = Main.dungeonX + (Main.dungeonX < Main.maxTilesX / 2 ? 40 : -40);
        // Expert/Master need the long runway (WideHalf): a skybridge over the ground there.
        if (Main.expertMode) return new Point(x, Terrain.SkyRow(x - WideHalf, x + WideHalf, 8));
        // Classic: the flattest ground near the door (the campaign's "dungeon" arena fights on the same).
        return ArenaSites.DungeonRun();
    }

    /// <summary>The terrain in front of the dungeon as it is (wider platform rows in Expert), first-kill world state.</summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        // Attempts must not inherit a previous kill: every attempt is a first Skeletron.
        NPC.downedBoss3 = false;
        if (s.Biome != "dungeon") return;
        int half = s.Arena == "open_sky" ? 80 : 60;
        int height = s.Arena == "open_sky" ? 80 : 40;
        if (Main.expertMode)
        {
            Terrain.SkyBridge(site.X - WideHalf, site.X + WideHalf - 1, site.Y);
            Widen(site, s, half, height);
            half = WideHalf;
        }
        BreakWaterCandles(site.X - half - 85, site.X + half + 85, site.Y - height - 62, site.Y + 62);
    }

    /// <summary>
    /// A lit Water Candle (tile 49, frameX &lt; 18) anywhere in the 169x124 biome scan sets
    /// ZoneWaterCandle: maxSpawns x1.5 (6 -> 9 with Calm in the dungeon), more than Skeletron's
    /// npc slots, so Dungeon Guardians spawn mid-fight. Worldgen puts them on dungeon shelves;
    /// break every one the pilot's scan can reach from anywhere in the arena.
    /// </summary>
    internal static void BreakWaterCandles(int x0, int x1, int y0, int y1)
    {
        for (int x = Math.Max(x0, 1); x <= Math.Min(x1, Main.maxTilesX - 2); x++)
            for (int y = Math.Max(y0, 1); y <= Math.Min(y1, Main.maxTilesY - 2); y++)
                if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.WaterCandle)
                    WorldGen.KillTile(x, y, fail: false, effectOnly: false, noItem: true);
    }

    // Expert/Master spins chase at up to ~9.5 px/tick for 400 ticks, so a 120-tile arena pins the
    // pilot against a wall every spin; Expert players fight Skeletron on a long runway instead.
    private const int WideHalf = 125;

    /// <summary>Extends the platform rows to WideHalf tiles each side, over the terrain that is there.</summary>
    private static void Widen(Point site, ScenarioConfig s, int half, int height)
    {
        int gap = s.Arena == "open_sky" ? 14 : 12;
        for (int r = 1; r <= 3; r++)
        {
            Terrain.Platforms(site.X - WideHalf, site.X - half - 1, site.Y - gap * r);
            Terrain.Platforms(site.X + half, site.X + WideHalf - 1, site.Y - gap * r);
        }
    }

    /// <summary>
    /// SpawnBoss runs after this tick's NPC.CheckActive, so the next NPC.SpawnNPC would still
    /// count 0 nearby npc slots (and roll a Dungeon Guardian at spawnRate 10). In vanilla the
    /// Old Man summon happens during the player update, before CheckActive; credit the slots.
    /// </summary>
    public override void SpawnBoss(Player p, ScenarioConfig s)
    {
        ClearHostiles();
        int i = SpawnAbove(p, NPCID.SkeletronHead, 22);
        if (i < Main.maxNPCs) p.nearbyActiveNPCs += Main.npc[i].npcSlots;
    }

    private float halfWidth;
    private float runSide;

    protected override void Begin(Player p, FightContext ctx)
    {
        halfWidth = (Main.expertMode && ctx.Scenario.Biome == "dungeon" ? WideHalf - 3 : ctx.Scenario.Arena == "open_sky" ? 76f : 57f) * 16f;
        runSide = 0f;
        bowSlot = p.selectedItem;
        campaign = ctx.Scenario.Name.StartsWith("campaign");
        string t = ctx.Scenario.Tactic ?? "";
        string[] opts = t.StartsWith("sk:") ? t[3..].Split(',') : [];
        countMode = opts.Contains("count1") ? 1 : opts.Contains("count2") ? 2 : CountHitsMode;
        fallCost = opts.Contains("fall");
        string pitOpt = opts.FirstOrDefault(o => o.StartsWith("pit"));
        pit = pitOpt != null ? new SkeletronPit(int.TryParse(pitOpt[3..], out int n) ? n : 4) : null;
        spinGrenades = opts.Contains("gspin");
        string finish = opts.FirstOrDefault(o => o.StartsWith("gfin"));
        grenadeFinish = finish != null && int.TryParse(finish[4..], out int pct) ? pct / 100f : 0f;
        string holesOpt = opts.FirstOrDefault(o => o.StartsWith("holes"));
        holes = holesOpt != null ? new SkeletronHoles(int.TryParse(holesOpt[5..], out int hn) ? hn : 5) : null;
        string perchOpt = opts.FirstOrDefault(o => o.StartsWith("perch"));
        perch = perchOpt != null ? new SkeletronPerch(int.TryParse(perchOpt[5..], out int pn) ? pn : 6) : null;
        string nicheOpt = opts.FirstOrDefault(o => o.StartsWith("niche"));
        niche = nicheOpt != null ? new SkeletronNiche(int.TryParse(nicheOpt[5..], out int nn) ? nn : 5) : null;
        string floorOpt = opts.FirstOrDefault(o => o.StartsWith("floor"));
        brick = floorOpt != null ? new SkeletronFloor(int.TryParse(floorOpt[5..], out int fn) ? fn : 7) : null;
        string lipOpt = opts.FirstOrDefault(o => o.StartsWith("lip"));
        lip = lipOpt != null ? new SkeletronLip(int.TryParse(lipOpt[3..], out int ln2) ? ln2 : 6) : null;
        string lineOpt = opts.FirstOrDefault(o => o.StartsWith("line"));
        line = lineOpt != null ? new SkeletronLine(int.TryParse(lineOpt[4..], out int ln) ? ln : 3) : null;
    }

    private SkeletronPit pit;
    private SkeletronHoles holes;
    private SkeletronPerch perch;
    private SkeletronNiche niche;
    private SkeletronFloor brick;
    private SkeletronLip lip;
    private SkeletronLine line;

    /// <summary>
    /// "sk:gspin": the bow fight's motion with Grenades in hand during the spin and under 15% of the head's life. In the spin the head
    /// comes at the pilot's level, inside a throw's reach, at defense 0; the hover head is out of it, so the hover stays the bow's.
    /// </summary>
    private bool spinGrenades;

    /// <summary>
    /// "sk:gfin<percent>": the bow's fight, moves and all, down to that share of the head's life, then Grenades only, so the kill is explosive
    /// (l4: Grenades did 11,000 damage where Dynamite lines did 3,600; the whole-fight Grenade modes win 4/16 against the bow's 11/16).
    /// </summary>
    private float grenadeFinish;

    /// <summary>
    /// The finish's throw at a hovering head: from 6-14 columns off, a jump and the bottle (~22 rows) up beside it, a Grenade at it from under 200 px
    /// once level with its lower edge. The standing throw's arc tops out ~130 px short of it (gfin: 1-12 Grenades in 300 s of the finish).
    /// </summary>
    private void Hop(Player p, NPC head)
    {
        hopClock++;
        if (head.ai[1] != 0f) return;
        bool grounded = Explore.Navigator.Grounded(p);
        float dx = Math.Abs(p.Center.X - head.Center.X);
        if (grounded && dx is > 90f and < 230f && hopClock - hopAt > 25 && !FuseNear(p)) hopAt = hopClock;
        if (hopClock - hopAt < 70)
            p.controlJump = Common.Movement.Bottles.Climb(grounded, p.jump, (hopClock - hopAt) % 3 == 0, Common.Movement.Bottles.Used(p), Common.Movement.Bottles.Of(p).Length);
        p.controlUseItem = false;
        float d = Vector2.Distance(p.Center, head.Center);
        if (!grounded && p.Center.Y < head.Center.Y + 170f && d > 96f && d < 230f && p.itemAnimation == 0 && p.releaseUseItem)
        {
            FightContext.Aim(head.Center + head.velocity * 12f + new Vector2(0f, -24f));
            p.controlUseItem = true;
        }
    }

    private int hopClock, hopAt = -1000;

    /// <summary>One of the pilot's Grenades about to go off in reach of a hop (r3: 35 own blasts at ~50 a hit, the last hit of 9 of 29 lost fights).</summary>
    private static bool FuseNear(Player p)
    {
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Grenade && pr.owner == p.whoAmI && pr.timeLeft < 60
                && Math.Abs(pr.Center.X - p.Center.X) < 110f && Math.Abs(pr.Center.Y - p.Center.Y) < 200f) return true;
        return false;
    }

    private void PickGrenades(Player p, NPC head)
    {
        if (p.itemAnimation != 0) return;
        int g = Array.FindIndex(p.inventory, 0, 50, it => it.type == ItemID.Grenade && it.stack > 0);
        bool want = grenadeFinish > 0f ? head.life < head.lifeMax * grenadeFinish : head.ai[1] == 1f || head.life < head.lifeMax * 0.15f;
        if (g >= 0 && want) p.selectedItem = g;
        else if (p.HeldItem.type == ItemID.Grenade) p.selectedItem = bowSlot;
    }

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        bool r = base.Control(p, boss, ctx);
        pit?.After(p, boss);
        holes?.After(p, boss);
        perch?.After(p, boss);
        niche?.After(p, boss);
        brick?.After(p, boss);
        lip?.After(p, boss);
        line?.After(p, boss);
        if (grenadeFinish > 0f && boss is { type: NPCID.SkeletronHead } && p.HeldItem.type == ItemID.Grenade) Hop(p, boss);
        if (boss != null && (holes?.Holds(p) == true || perch?.Holds(p) == true || niche?.Holds(p) == true || brick?.Holds(p) == true || lip?.Holds(p) == true) && p.HeldItem.useAmmo == AmmoID.Arrow) p.controlUseItem = false;
        // The kill is the explosives': under the line's mark the bow holds fire (the plan keeps moving).
        if (line != null && boss != null && boss.type == NPCID.SkeletronHead && SkeletronLine.Holds(boss) && p.HeldItem.useAmmo == AmmoID.Arrow) p.controlUseItem = false;
        return r;
    }

    private bool campaign, fallCost;
    private int countMode;

    /// <summary>
    /// The route's fights (natural ground): Planner.CountHits over a 60-tick horizon, so a jump out of a pin beats pressing
    /// into the wall. 0 off (the route), 1 on every tick, 2 only when pinned (the pilot immune, or the last plan's best
    /// option already hit on its first tick). 20 pre-summon checkpoints x2 a seed (10 independent fights a seed: each
    /// checkpoint replays near-deterministically, and a change flips which ones win): off 10/20 + 8/20 (sb2); 1 with
    /// Steps.FightTask.PlanWalks 17/20 + 4/20 (sm3), 1 alone 11/20 + 4/20 (sm1); 2 with PlanWalks 5/20 + 10/20 (sm4).
    /// </summary>
    public static int CountHitsMode;

    private int bowSlot;

    /// <summary>
    /// The stuck escape (PilotPlan.Escape). Off: from the 20 pre-summon checkpoints x2 it won fewer (se3: s55 2/20, s47
    /// 5/20; with the pits filled first, sp2: 1/20, 7/20; the bow fight alone 7-10/20 and 4-8/20).
    /// </summary>
    public static bool StuckEscape;

    protected override bool Escapes => StuckEscape;

    /// <summary>
    /// The bow fight throws Grenades too, when 10+ are held (the WR route buys them): whenever an arc meets the head and
    /// its blast clears the pilot (GrenadeAim), at half life or more; the bow otherwise. Off: on the route's pre-summon
    /// checkpoints it won fewer (sg1: s55 2/20, s47 5/20 against 10/20 and 8/20 with the bow alone; wins threw 55-90).
    /// </summary>
    public static bool ExtraGrenades;

    protected override Goal Think(Player p, NPC boss, FightContext ctx, out Vector2 aim, out bool shoot)
    {
        bool pinned = campaign && (countMode == 1 || countMode == 2 && (p.immune || Planner.LastHitAt == 1));
        Planner.CountHits = pinned;
        Planner.FallCost = campaign && fallCost;
        Planner.Horizon = pinned ? 60 : 40;
        float cx = ctx.Site.X * 16f + 8f;
        var goal = new Goal { X = cx, Tol = 12 * 16, WX = 0.3f, MinX = cx - halfWidth, MaxX = cx + halfWidth, PreferY = float.NaN, KeepJump = true };
        aim = boss?.Center ?? p.Center + new Vector2(0, -200);
        shoot = boss != null;
        bool head = boss != null && boss.type == NPCID.SkeletronHead;
        AddGenericHazards(p, n => head && (n.whoAmI == boss.whoAmI || n.type == NPCID.SkeletronHand && (int)n.ai[1] == boss.whoAmI));
        if (!head) return goal;
        Planner.AddSkeletron(boss, 6f);
        if (spinGrenades || grenadeFinish > 0f) PickGrenades(p, boss);
        if (line != null)
        {
            foreach (Projectile pr in Main.projectile)
                if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft < 120) Planner.AddProjectile(pr, 125f);
            if (line.GoalX is float lx)
            {
                goal.X = lx;
                goal.Tol = 8f;
                goal.WX = 1f;
                goal.MinX = Math.Min(goal.MinX, lx - 160f);
                goal.MaxX = Math.Max(goal.MaxX, lx + 160f);
                aim = LeadAt(p, boss);
                return goal;
            }
        }
        if (perch != null || niche != null || brick != null || lip != null)
            foreach (Projectile pr in Main.projectile)
                if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft < 150) Planner.AddProjectile(pr, 140f);
        if ((perch?.GoalX(p, boss) ?? niche?.GoalX(p, boss) ?? brick?.GoalX(p, boss) ?? lip?.GoalX(p, boss)) is float qx)
        {
            goal.X = qx;
            // The spin's head moves 1.5 px/tick: a band to sidestep it in, not a point it walks into (fn: 123 touches' deaths on the floor).
            goal.Tol = brick != null && boss.ai[1] != 0f ? 80f : 8f;
            goal.WX = 1f;
            goal.MinX = Math.Min(goal.MinX, qx - 240f);
            goal.MaxX = Math.Max(goal.MaxX, qx + 240f);
            aim = LeadAt(p, boss);
            return goal;
        }
        if (holes != null)
        {
            foreach (Projectile pr in Main.projectile)
                if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft < 150) Planner.AddProjectile(pr, 125f);
            if (holes.GoalX(p, boss) is float hx)
            {
                goal.X = hx;
                goal.Tol = 8f;
                goal.WX = 1f;
                goal.MinX = Math.Min(goal.MinX, hx - 240f);
                goal.MaxX = Math.Max(goal.MaxX, hx + 240f);
                aim = LeadAt(p, boss);
                return goal;
            }
        }
        if (pit != null)
        {
            // Sticks on the ground with little fuse left: their box, whatever the plan is doing (the spin may take over mid-volley).
            foreach (Projectile pr in Main.projectile)
                if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft < 150) Planner.AddProjectile(pr, 125f);
            if (pit.GoalX(p, boss) is float gx)
            {
                goal.X = gx;
                goal.Tol = 8f;
                goal.WX = 1f;
                goal.MinX = Math.Min(goal.MinX, gx - 160f);
                goal.MaxX = Math.Max(goal.MaxX, gx + 160f);
                aim = LeadAt(p, boss);
                return goal;
            }
        }

        // Expert/Master on the long runway: wait out the hover near the end the pilot is on, and set
        // off for the far end ~1.5 s before the spin (hover clock 700 of 800), so the head starts
        // the spin behind a pilot already at full speed instead of right above one that must pass
        // under it (the spin outruns the 6 px/tick pilot beyond ~450 px, so the runway is the margin).
        bool runway = Main.expertMode && ctx.Scenario.Biome == "dungeon";
        if (runway)
        {
            if (boss.ai[1] == 1f || boss.ai[1] == 0f && boss.ai[2] >= 700f)
            {
                if (runSide == 0f) runSide = p.Center.X < cx ? 1f : -1f;
            }
            else runSide = 0f;
            goal.X = runSide != 0f ? cx + runSide * halfWidth : p.Center.X < cx ? cx - halfWidth * 0.8f : cx + halfWidth * 0.8f;
        }

        if (boss.ai[1] == 1f)
        {
            // Spin: kite toward the side with more room, staying ~22 tiles ahead.
            float side = boss.Center.X < cx ? 1f : -1f;
            if (Math.Abs(p.Center.X - boss.Center.X) > 12 * 16) side = Math.Sign(p.Center.X - boss.Center.X);
            if (runway) side = runSide;
            // Grenades reach ~250 px sideways: kite the Classic spin (1.5 px/tick) at 14 tiles to throw at it.
            goal.X = boss.Center.X + side * (p.HeldItem.type == ItemID.Grenade && !Main.expertMode ? 14 : 22) * 16;
            goal.Tol = 3 * 16;
            goal.WX = 1f;
        }
        if (p.HeldItem.type == ItemID.Grenade)
        {
            // The WR's weapon (12:45 frame, 95 Grenades). The hovering head keeps its top 250 px over the pilot's top:
            // its lower edge ~170 px over the pilot's center, out of a standing throw's reach (5.5 px/tick, gravity
            // after 10 ticks: ~130 px) but not of one from a jump's apex. So: under the head and a little to one
            // side, wanting to be a jump's height up, throwing when an arc meets the head. A grenade explodes on an
            // NPC or after its 3 s fuse, and its 128 px blast hurts the thrower: the misses are hazards.
            if (boss.ai[1] == 0f)
            {
                float side = p.Center.X >= boss.Center.X ? 1f : -1f;
                if (Math.Abs(boss.Center.X + side * 40f - cx) > halfWidth - 3 * 16) side = -side;
                goal.X = boss.Center.X + side * (grenadeFinish > 0f ? 144f : 40f);
                goal.Tol = (grenadeFinish > 0f ? 3 : 2) * 16;
                goal.WX = 1f;
                goal.PreferY = boss.Center.Y + 130f;
                goal.WY = 0.6f;
            }
            AddOwnGrenades(p);
            shoot = GrenadeAim(p, boss, out aim);
            return goal;
        }
        // ExtraGrenades / "sk:hybrid", "sk:grenades", "sk:dyn" (claude/wr-survive e70b9e5, 5461960) need 614455e's Skeletron
        // dynamite layer, which this branch leaves out.
        // Expert/Master: each living hand gives the head +25 defense, so the hands go first.
        aim = LeadAt(p, Main.expertMode ? NearestHand(p, boss) ?? boss : boss);
        return goal;
    }

    /// <summary>
    /// A throw whose arc meets the head's lower part where the head will be on arrival (Grenades.Solve against
    /// the head led by its velocity, twice), the blast point more than 180 px from the pilot; aim is
    /// a point along the throw direction (the cursor sets the direction).
    /// </summary>
    private static bool GrenadeAim(Player p, NPC head, out Vector2 aim)
    {
        Vector2 c = p.Center, part = new(0f, head.height / 2f - 20f), target = head.Center + part;
        aim = target;
        float speed = p.HeldItem.shootSpeed;
        Vector2 dir = Vector2.Zero;
        int ticks = 0;
        for (int k = 0; k < 2; k++)
        {
            if (!Grenades.Solve(c, target, speed, 28f, out dir, out ticks)) return false;
            target = head.Center + part + head.velocity * ticks;
        }
        Vector2 hit = Grenades.At(c, dir * speed, ticks);
        // The blast is a 128 px box where the shell meets the head (sooner than predicted on a head coming
        // closer): its own grenades dealt ~60% of the damage the pilot took at 140 px.
        if (Vector2.Distance(hit, c) < 180f) return false;
        if (!Collision.CanHitLine(c, 1, 1, target, 1, 1)) return false;
        aim = c + dir * 160f;
        return true;
    }

    /// <summary>
    /// The pilot's own grenades once they come down or lie on the floor (rising ones only explode on an NPC):
    /// a 64 px margin for the 128 px blast around the 14 px shell.
    /// </summary>
    private void AddOwnGrenades(Player p)
    {
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.type != ProjectileID.Grenade || pr.owner != p.whoAmI || pr.velocity.Y < 0f && pr.timeLeft > 45) continue;
            if (pr.timeLeft <= 45)
                Planner.AddProjectile(pr, 70f, 0.2f, 0, 16f);
            else if (pr.velocity.Length() < 1f)
                Planner.AddProjectile(pr, 58f);
            else
                Planner.AddProjectile(pr, 58f, 0.2f, 0, 16f);
        }
    }

    private static NPC NearestHand(Player p, NPC head)
    {
        NPC best = null;
        float bd = float.MaxValue;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || n.type != NPCID.SkeletronHand || (int)n.ai[1] != head.whoAmI) continue;
            float d = Vector2.DistanceSquared(n.Center, p.Center);
            if (d < bd) { bd = d; best = n; }
        }
        return best;
    }
}
