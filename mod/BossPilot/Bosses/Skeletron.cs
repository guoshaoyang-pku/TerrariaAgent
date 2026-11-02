using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common;
using BossPilot.Common.Tactics;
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

    // The WR route's seed 34 at the dungeon door (sg1_s34): 100 Grenades bought, 100 life, no boots.
    private static readonly Kit.Tier WrGrenade100 = WrGrenade with { Accessories = [], Life = 100 };

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Main.hardMode = s.Loadout == "campaign"; // pre-hardmode boss; JobRunner never resets world progression
        Blasting = false;
        // "gear:<bow>:<ammo>:<life>[:<accessory>...]": a run's actual bag, no armor (the WR route's post-hellevator check).
        if (s.Loadout?.StartsWith("gear:") == true)
        {
            string[] g = s.Loadout.Split(':');
            int Id(string n) => ItemID.Search.TryGetId(n, out int id) ? id : throw new ArgumentException($"unknown item {n}");
            var gear = WrBare with { Weapon = Id(g[1]), Ammo = Id(g[2]), Life = int.Parse(g[3]), Accessories = g.Skip(4).Select(Id).ToArray() };
            Kit.Apply(p, gear, s.MaxDurationSeconds);
            return;
        }
        // "wr_blast_<n>" / "wr_blast100_<n>": the grenade kit (180 life and boots / 100 life, none) plus n Dynamite.
        if (s.Loadout?.StartsWith("wr_blast") == true)
        {
            Blasting = true;
            string[] b = s.Loadout.Split('_');
            Kit.Apply(p, b[1] == "blast100" ? WrGrenade100 : WrGrenade, s.MaxDurationSeconds);
            p.inventory[9].SetDefaults(ItemID.Dynamite);
            p.inventory[9].stack = int.Parse(b[2]);
            return;
        }
        Kit.Tier tier = s.Loadout switch
        {
            "min_preboss" => MinPreboss, "stage_plus" => StagePlus, "campaign" => Campaign, "wr_early" => WrEarly,
            "wr_early_jester" => WrEarlyJester, "wr_grenade" => WrGrenade, "wr_grenade_100" => WrGrenade100, "wr_bare" => WrBare,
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
    }

    protected override Goal Think(Player p, NPC boss, FightContext ctx, out Vector2 aim, out bool shoot)
    {
        float cx = ctx.Site.X * 16f + 8f;
        var goal = new Goal { X = cx, Tol = 12 * 16, WX = 0.3f, MinX = cx - halfWidth, MaxX = cx + halfWidth, PreferY = float.NaN, KeepJump = true };
        aim = boss?.Center ?? p.Center + new Vector2(0, -200);
        shoot = boss != null;
        bool head = boss != null && boss.type == NPCID.SkeletronHead;
        AddGenericHazards(p, n => head && (n.whoAmI == boss.whoAmI || n.type == NPCID.SkeletronHand && (int)n.ai[1] == boss.whoAmI));
        if (!head) return goal;
        Planner.AddSkeletron(boss, 6f);
        if (!Main.expertMode && Blasting)
        {
            AddOwnSticks(p);
            if (Blast(p, boss, ctx, ref goal, out Vector2 bAim))
            {
                aim = bAim;
                shoot = p.HeldItem.type == ItemID.Dynamite || p.HeldItem.type == ItemID.Grenade && GrenadeAim(p, boss, out aim);
                return goal;
            }
            // Grenades in hand when the bag has 60+ (the WR's 95): the grenade mode below.
            int g = Slot(p, ItemID.Grenade);
            if (g >= 0 && p.itemAnimation == 0 && (p.inventory[g].stack >= 60 || p.HeldItem.type == ItemID.Grenade)) p.selectedItem = g;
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
                goal.X = boss.Center.X + side * 40f;
                goal.Tol = 2 * 16;
                goal.WX = 1f;
                goal.PreferY = boss.Center.Y + 130f;
                goal.WY = 0.6f;
            }
            AddOwnGrenades(p);
            shoot = GrenadeAim(p, boss, out aim);
            return goal;
        }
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
        // The blast is a 128 px box where the shell meets the head (sooner than predicted on a head coming closer):
        // clear of the body by a margin of 24 px. A 180 px radius here refused every throw that could reach the
        // hovering head (its lower edge ~190 px over the pilot, a throw from a jump's apex meets it ~130 px up:
        // gr0, one throw in 140 s, 0/4).
        if (Math.Abs(hit.X - c.X) < 64f + p.width / 2f + 24f && Math.Abs(hit.Y - c.Y) < 64f + p.height / 2f + 24f) return false;
        // A hand on the way sets the shell off beside the pilot.
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.SkeletronHand && Vector2.Distance(n.Center, c) < 140f) return false;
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
            if (!pr.active || pr.type != ProjectileID.Grenade || pr.owner != p.whoAmI || pr.velocity.Y < 0f) continue;
            if (pr.velocity.Length() < 1f)
                Planner.AddProjectile(pr, 58f);
            else
                Planner.AddProjectile(pr, 58f, 0.2f, 0, 16f);
        }
    }

    // ---------------------------------------------------------------- dynamite (Classic)

    /// <summary>
    /// The current Classic WR's Skeletron is mostly dynamite. A stick (projectile 29) lies where it lands and goes off
    /// StickSim.Fuse ticks after the throw as a 250 px box doing 250; the head's movement is exact (AI_011, Classic):
    /// hovering, its top springs toward 250 px over the pilot's top; spinning, it flies straight at the pilot's center at
    /// 1.5 px/tick for 400 ticks with 0 defense. So with the pilot standing still, where the head will be at a stick's
    /// blast is known: the hover keeps it ~220 px over the pilot (a stick on the floor 240 px under it misses), the
    /// spin brings it down. A throw is taken when, the pilot holding its spot until the blast, the box meets the head,
    /// misses the pilot by a margin, and the head never touches the pilot before; the pilot then holds still until it
    /// goes off. Grenades fill the time between.
    /// </summary>
    private bool Blast(Player p, NPC head, FightContext ctx, ref Goal goal, out Vector2 aim)
    {
        aim = head.Center;
        int tick = ctx.Tick;
        int dyn = Slot(p, ItemID.Dynamite);
        if (holdUntil > tick)
        {
            // A displaced pilot (a hand's knockback) breaks the prediction: the sticks out are left to chance.
            if (Math.Abs(p.Center.X - holdAt.X) > 24f || Math.Abs(p.Center.Y - holdAt.Y) > 24f)
            {
                JoustLog.Line($"skeletron blast: hold broken at t {tick} ({(p.Center - holdAt) / 16f} tiles off)");
                holdUntil = 0;
                return false;
            }
            Hold(ref goal, holdAt);
            if (dyn >= 0 && p.itemAnimation == 0 && Plan(p, head, out float a2))
            {
                Throw(p, dyn, a2, tick, out aim);
                return true;
            }
            int g = Slot(p, ItemID.Grenade);
            if (g >= 0 && p.itemAnimation == 0) p.selectedItem = g;
            return true;
        }
        if (dyn < 0) return false;
        bool still = p.velocity.Y == 0f && Math.Abs(p.velocity.X) < 0.3f;
        // The head tracks the pilot within 1-2 tiles while hovering (running aside first gave no offset, bl3): the
        // throw is the one landing ~9-10 tiles aside, taken late enough that the spin has brought the head down to it.
        float ai2 = head.ai[2];
        bool window = head.ai[1] == 0f && ai2 >= 800 - StickSim.Fuse + 40 && ai2 <= 800 - StickSim.Fuse + 130;
        if (window && !still)
        {
            Hold(ref goal, p.Center);
            return false;
        }
        if (window && ctx.Tick % 30 == 0)
            JoustLog.Line($"skeletron blast window t {ctx.Tick} ai2 {ai2:F0} still {still} head {(head.Center - p.Center) / 16f} plan {Explain(p, head)}");
        if (!still || p.itemAnimation != 0 || !Plan(p, head, out float a)) return false;
        holdAt = p.Center;
        Hold(ref goal, holdAt);
        Throw(p, dyn, a, tick, out aim);
        return true;
    }

    /// <summary>
    /// The dynamite + grenade layer, on for the wr_blast harness loadouts only: 1 hit in 7 sticks so far (bl5, 0/4 kills);
    /// the route keeps its bow fight until it wins in the harness.
    /// </summary>
    public static bool Blasting;

    private Vector2 holdAt;
    private int holdUntil, sticks, blasts, hits;

    /// <summary>While a stick is out, the pilot stands: the planner's hop away from a hand broke every hold (bl4).</summary>
    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        bool r = base.Control(p, boss, ctx);
        if (holdUntil > ctx.Tick)
        {
            // Brake to a stop, no jump.
            p.controlJump = p.controlDown = false;
            p.controlLeft = p.velocity.X > 0.1f;
            p.controlRight = p.velocity.X < -0.1f;
        }
        return r;
    }

    private static void Hold(ref Goal goal, Vector2 at)
    {
        goal.X = at.X;
        goal.Tol = 2f;
        goal.WX = 1f;
        goal.KeepJump = false;
    }

    private void Throw(Player p, int slot, float angle, int tick, out Vector2 aim)
    {
        p.selectedItem = slot;
        aim = StickSim.AimPoint(p.Center, angle);
        holdUntil = Math.Max(holdUntil, tick + StickSim.Fuse + 2);
        sticks++;
        JoustLog.Line($"skeletron blast: stick {sticks} at t {tick} angle {MathHelper.ToDegrees(angle):F0}, hold {p.Center / 16f} until t {holdUntil}");
    }

    /// <summary>The throw angle whose blast meets the head with the pilot held where it is; the widest margin.</summary>
    private static bool Plan(Player p, NPC head, out float angle)
    {
        angle = float.NaN;
        Vector2 c = p.Center;
        Rectangle body = p.Hitbox;
        var track = HeadTrack(head, p, StickSim.Fuse);
        // The head must not reach the pilot before the blast (contact, plus a margin for the hands' knock).
        foreach (Rectangle h in track)
            if (Inflate(h, 8).Intersects(body)) return false;
        Rectangle at = track[^1];
        float best = 0f;
        for (int k = 0; k < 72; k++)
        {
            float a = k * MathHelper.TwoPi / 72f;
            var r = StickSim.Throw(c, a);
            if (r.Wet) continue;
            var box = new Rectangle((int)r.At.X - 125, (int)r.At.Y - 125, 250, 250);
            if (Inflate(box, 4).Intersects(body)) continue;
            // Overlap of the box with the head, the smaller of the two axes: the margin left for error.
            float ox = Math.Min(box.Right, at.Right) - Math.Max(box.Left, at.Left), oy = Math.Min(box.Bottom, at.Bottom) - Math.Max(box.Top, at.Top);
            float m = Math.Min(ox, oy);
            if (m > Math.Max(best, 8f))
            {
                best = m;
                angle = a;
            }
        }
        return !float.IsNaN(angle);
    }

    private static string Explain(Player p, NPC head)
    {
        var track = HeadTrack(head, p, StickSim.Fuse);
        int touch = Array.FindIndex(track, h => Inflate(h, 8).Intersects(p.Hitbox));
        Rectangle at = track[^1];
        float bestM = -999f; Vector2 bestS = default;
        for (int k = 0; k < 72; k++)
        {
            var r = StickSim.Throw(p.Center, k * MathHelper.TwoPi / 72f);
            var box = new Rectangle((int)r.At.X - 125, (int)r.At.Y - 125, 250, 250);
            if (Inflate(box, 4).Intersects(p.Hitbox)) continue;
            float m = Math.Min(Math.Min(box.Right, at.Right) - Math.Max(box.Left, at.Left), Math.Min(box.Bottom, at.Bottom) - Math.Max(box.Top, at.Top));
            if (m > bestM) { bestM = m; bestS = r.At; }
        }
        return $"touch at {touch}, head at blast {(at.Center.ToVector2() - p.Center) / 16f}, best safe stick {(bestS - p.Center) / 16f} margin {bestM:F0}";
    }

    private static Rectangle Inflate(Rectangle r, int d) => new(r.X - d, r.Y - d, r.Width + 2 * d, r.Height + 2 * d);

    /// <summary>
    /// The head's hitbox for the next `ticks` ticks with the pilot standing where it is (AI_011, Classic: hover spring
    /// 0.02/2 vertical, 0.05/8 horizontal, 0.98 braking, 800 ticks; spin 1.5 px/tick at the pilot's center, 400 ticks).
    /// </summary>
    private static Rectangle[] HeadTrack(NPC head, Player p, int ticks)
    {
        var track = new Rectangle[ticks];
        Vector2 pos = head.position, v = head.velocity, pp = p.position;
        float ai1 = head.ai[1], ai2 = head.ai[2];
        Vector2 pc = pp + new Vector2(p.width / 2f, p.height / 2f);
        for (int t = 0; t < ticks; t++)
        {
            if (ai1 == 0f)
            {
                if (++ai2 >= 800f)
                {
                    ai2 = 0f;
                    ai1 = 1f;
                }
                if (pos.Y > pp.Y - 250f)
                {
                    if (v.Y > 0f) v.Y *= 0.98f;
                    v.Y -= 0.02f;
                    if (v.Y > 2f) v.Y = 2f;
                }
                else if (pos.Y < pp.Y - 250f)
                {
                    if (v.Y < 0f) v.Y *= 0.98f;
                    v.Y += 0.02f;
                    if (v.Y < -2f) v.Y = -2f;
                }
                float hx = pos.X + head.width / 2, px = pp.X + p.width / 2;
                if (hx > px)
                {
                    if (v.X > 0f) v.X *= 0.98f;
                    v.X -= 0.05f;
                    if (v.X > 8f) v.X = 8f;
                }
                if (hx < px)
                {
                    if (v.X < 0f) v.X *= 0.98f;
                    v.X += 0.05f;
                    if (v.X < -8f) v.X = -8f;
                }
            }
            else
            {
                if (++ai2 >= 400f)
                {
                    ai2 = 0f;
                    ai1 = 0f;
                }
                Vector2 d = pc - (pos + new Vector2(head.width / 2f, head.height / 2f));
                float len = d.Length();
                v = len > 0f ? d * (1.5f / len) : Vector2.Zero;
            }
            pos += v;
            track[t] = new Rectangle((int)pos.X, (int)pos.Y, head.width, head.height);
        }
        return track;
    }

    /// <summary>The pilot's own lit sticks as hazards near their blast: the 250 px box, a margin for the body.</summary>
    private void AddOwnSticks(Player p)
    {
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.type != ProjectileID.Dynamite || pr.owner != p.whoAmI) continue;
            if (pr.timeLeft == 3)
            {
                blasts++;
                NPC h = Main.npc.FirstOrDefault(n => n.active && n.type == NPCID.SkeletronHead);
                bool hit = h != null && h.Hitbox.Intersects(new Rectangle((int)pr.Center.X - 125, (int)pr.Center.Y - 125, 250, 250));
                if (hit) hits++;
                JoustLog.Line($"skeletron blast: {(hit ? "HIT" : "miss")} {hits}/{blasts}, head {(h == null ? "-" : $"{(h.Center - pr.Center) / 16f}")} tiles from the stick, pilot {(p.Center - pr.Center) / 16f}, head life {h?.life}");
            }
            if (pr.timeLeft < 40) Planner.AddProjectile(pr, 140f);
        }
    }

    private static int Slot(Player p, int type)
    {
        for (int i = 0; i < 58; i++)
            if (p.inventory[i].type == type && p.inventory[i].stack > 0) return i;
        return -1;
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
