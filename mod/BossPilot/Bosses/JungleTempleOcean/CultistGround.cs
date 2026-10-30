using System;
using System.Collections.Generic;
using BossPilot.Bosses.Endgame;
using BossPilot.Common;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Bosses.JungleTempleOcean;

/// <summary>
/// The Lunatic Cultist fought on foot with wings: the campaign has no Witch's Broom for the Endgame plan's
/// hover, so LunaticCultist hands campaign fights here. The Endgame plan's kernel models of the Cultist's
/// body and shots (CultistModels.cs) are this planner's threats, stepped along every candidate path and
/// tested shape by shape (an ice burst is six rays, a lightning arc a long band). The pilot keeps out to one
/// side of the Cultist, which ends every attack 200 px over the pilot, and shoots it outside the ritual and
/// in the ritual only once the real one shows with no clone on the line (LunaticCultist.ClearShot).
/// </summary>
public sealed class CultistGround : PilotPlan
{
    /// <summary>Not a catalog boss: LunaticCultist delegates its campaign fights to this plan.</summary>
    public override string Boss => "lunatic_cultist_ground";

    private const int Height = 70;
    private int HalfWidth = 95;
    private static readonly int[] PlatformRows = [11, 22];

    private static readonly HashSet<int> Npcs = [NPCID.CultistBoss, NPCID.CultistBossClone, NPCID.AncientLight];
    private static readonly HashSet<int> Projs =
    [
        ProjectileID.CultistBossIceMist, ProjectileID.CultistBossLightningOrb, ProjectileID.CultistBossLightningOrbArc,
        ProjectileID.CultistBossFireBall, ProjectileID.CultistRitual,
    ];
    protected override ISet<int> ModelledNpcs => Npcs;
    protected override ISet<int> ModelledProjectiles => Projs;

    // What the campaign carries out of milestone 7: Marrow + Chlorophyte arrows, Chlorophyte armor, Demon Wings.
    private static Kit KitFor(string tier) => tier switch
    {
        "campaign_holy" => new Kit(ItemID.Marrow, ItemID.HolyArrow, Chloro, Accessories, [BuffID.Archery, BuffID.Ironskin], 400),
        "campaign_tsg" => new Kit(ItemID.TacticalShotgun, ItemID.SilverBullet, Chloro, Accessories, [BuffID.Ironskin], 400),
        // Brewed Regeneration and the Philosopher's Stone (the campaign carries one) for the potion cooldown.
        "campaign_regen" => new Kit(ItemID.Marrow, ItemID.ChlorophyteArrow, Chloro, StoneAccessories, [BuffID.Archery, BuffID.Ironskin, BuffID.Regeneration], 400),
        "campaign_regen500" => new Kit(ItemID.Marrow, ItemID.ChlorophyteArrow, Chloro, StoneAccessories, [BuffID.Archery, BuffID.Ironskin, BuffID.Regeneration], 500),
        _ => new Kit(ItemID.Marrow, ItemID.ChlorophyteArrow, Chloro, Accessories, [BuffID.Archery, BuffID.Ironskin], 400),
    };
    private static readonly int[] Chloro = [ItemID.ChlorophyteHelmet, ItemID.ChlorophytePlateMail, ItemID.ChlorophyteGreaves];
    private static readonly int[] Accessories = [ItemID.HermesBoots, ItemID.DemonWings, ItemID.MagicQuiver, ItemID.CrossNecklace, ItemID.SharkToothNecklace];
    private static readonly int[] StoneAccessories = [ItemID.HermesBoots, ItemID.DemonWings, ItemID.MagicQuiver, ItemID.CrossNecklace, ItemID.PhilosophersStone];

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Kits.Hardmode(plantDown: true, golemDown: true);
        // A won attempt starts the lunar event (WorldGen.TriggerLunarApocalypse); the next attempt's world has
        // no pillars, so NPC.UpdateTowers began Moon Lord's countdown and he came 60 s into it (lcr1: every
        // loss followed a win, hit by Phantasmal eyes, bolts and the deathray).
        NPC.LunarApocalypseIsUp = false;
        NPC.TowerActiveSolar = NPC.TowerActiveVortex = NPC.TowerActiveNebula = NPC.TowerActiveStardust = false;
        NPC.MoonLordCountdown = 0;
        NPC.downedAncientCultist = false;
        Kits.Apply(p, KitFor(s.Loadout), s);
    }

    /// <summary>On the surface beside the dungeon door, on the side away from the world's edge.</summary>
    public override Point ArenaSite(ScenarioConfig s)
    {
        HalfWidth = s.Arena.EndsWith("_wide") ? 150 : 95;
        int x = Main.dungeonX + (Main.dungeonX < Main.maxTilesX / 2 ? 130 : -130);
        if (s.Arena == "hall") return new Point(x, Arenas.Surface(x) + 45);
        if (!s.Arena.StartsWith("sky")) return new Point(x, Arenas.Surface(x));
        int high = int.MaxValue;
        for (int c = x - HalfWidth; c <= x + HalfWidth; c++) high = Math.Min(high, Arenas.Surface(c));
        return new Point(x, high - 30);
    }

    /// <summary>
    /// "flat": a cleared open box over a dirt floor with two platform rows; "sky"/"sky2": a platform row (and a
    /// second 11 over it) 30 rows over the highest ground under it, as a sky bridge; anything else: the ground
    /// as it is (what the campaign walks to).
    /// </summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        sky = s.Arena.StartsWith("sky");
        if (s.Arena == "hall")
        {
            // The campaign's dug hall (HallPlan, Plantera's): 121x30 underground, platform rows 12 and 24 up.
            int hx0 = site.X - Campaign.HallPlan.Half, hx1 = site.X + Campaign.HallPlan.Half;
            Arenas.Carve(site, 2 * Campaign.HallPlan.Half + 1, Campaign.HallPlan.Height, TileID.Stone, TileID.Stone, 4);
            var hrows = new List<int>();
            foreach (int r in Campaign.HallPlan.Rows) hrows.Add(site.Y - r);
            Arenas.PlatformRows(hx0, hx1, hrows);
            Arena = ArenaInfo.FromTiles(hx0, hx1, site.Y - Campaign.HallPlan.Height, site.Y);
            foreach (int r in hrows) Arena.Platforms.Add(r * 16f);
            Arena.ScanGround();
            PilotLog.Line($"cultist hall at {site}");
            return;
        }
        if (sky)
        {
            int x0 = site.X - HalfWidth, x1 = site.X + HalfWidth, row = site.Y;
            for (int x = x0; x <= x1; x++)
            for (int y = row - Height; y < row; y++)
                if (WorldGen.InWorld(x, y, 2)) Main.tile[x, y].ClearTile();
            var rows = s.Arena == "sky2" ? new List<int> { row, row - 11 } : [row];
            Arenas.PlatformRows(x0, x1, rows);
            Arena = ArenaInfo.FromTiles(x0, x1, row - Height, row);
            foreach (int r in rows) Arena.Platforms.Add(r * 16f);
            Arena.ScanGround();
            PilotLog.Line($"cultist sky arena x {x0}..{x1} row {row}");
            return;
        }
        if (s.Arena.StartsWith("flat"))
        {
            Arenas.Carve(site, 2 * HalfWidth + 1, Height, TileID.Dirt, TileID.Grass, 4);
            // "flat0": the floor alone; "flat_hi"/"flat_lo": only the upper/lower row.
            var rows = new List<int>();
            foreach (int r in PlatformRows)
                if (s.Arena != "flat0" && !(s.Arena == "flat_hi" && r == PlatformRows[0]) && !(s.Arena == "flat_lo" && r == PlatformRows[1]))
                    rows.Add(site.Y - r);
            Arenas.PlatformRows(site.X - HalfWidth + 3, site.X + HalfWidth - 3, rows);
            Arena = ArenaInfo.FromTiles(site.X - HalfWidth, site.X + HalfWidth, site.Y - Height, site.Y);
            foreach (int r in rows) Arena.Platforms.Add(r * 16f);
            if (s.TempleRegen)
            {
                // A Campfire on the floor and a Heart Lantern hung under the lower platform row, mid-arena.
                WorldGen.PlaceTile(site.X - 4, site.Y - 1, TileID.Campfire, mute: true, forced: true);
                WorldGen.PlaceTile(site.X + 4, site.Y - PlatformRows[0] + 1, TileID.HangingLanterns, mute: true, forced: true, style: 9);
            }
            Arena.ScanGround();
            PilotLog.Line($"cultist flat arena at {site} half {HalfWidth}");
            return;
        }
        Arena = Measure(site);
    }

    private bool sky;

    /// <summary>A campaign fight: the ground around the site as it is, with any platform rows laid across it.</summary>
    public override void Adopted(Player p, FightContext ctx) => Arena = Measure(ctx.Site);

    private ArenaInfo Measure(Point site)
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
        PilotLog.Line($"cultist ground x {x0}..{x1} ground {high}..{floor} platforms {a.Platforms.Count}");
        return a;
    }

    /// <summary>Where the ritual's Cultist appears: 11 tiles beside the tablet at the dungeon door.</summary>
    public override void SpawnBoss(Player p, ScenarioConfig s)
    {
        int x = Main.dungeonX + (p.Center.X > Main.dungeonX * 16 ? 11 : -11);
        int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_BossSpawn(p), x * 16 + 10, Main.dungeonY * 16 - 2, NPCID.CultistBoss);
        if (i < Main.maxNPCs) Main.npc[i].target = p.whoAmI;
    }

    private readonly List<ShapeThreat> shapePool = [];
    private int shapeUsed;
    private NPC boss;

    protected override void BuildThreats(Player p)
    {
        shapeUsed = 0;
        boss = null;
        // A sky bridge is the floor: never drop through its lowest row.
        Planner.AllowDown = !sky || p.Bottom.Y < Arena.Floor - 40f;
        Vector2 me = p.Center;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || Vector2.DistanceSquared(n.Center, me) > 1600f * 1600f) continue;
            if (n.type == NPCID.CultistBoss)
            {
                boss = n;
                Planner.Boss = Shapes("cultist", new CultistBody(n), 6f, 0.3f);
            }
            else if (n.type == NPCID.AncientLight) Shapes("light", new AncientLight(n), 4f, 0.2f);
        }
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || !pr.hostile || Vector2.DistanceSquared(pr.Center, me) > 1600f * 1600f) continue;
            switch (pr.type)
            {
                case ProjectileID.CultistBossIceMist: Shapes("mist", new IceMist(pr), 4f, 0.15f); break;
                case ProjectileID.CultistBossLightningOrb: Shapes("orb", new LightningOrb(pr), 4f, 0.15f); break;
                case ProjectileID.CultistBossLightningOrbArc: Shapes("arc", new LightningArc(pr), 4f, 0.15f); break;
                case ProjectileID.CultistBossFireBall: Shapes("fire", new CultistFireball(pr), 4f, 0.15f); break;
            }
        }
        ritualStand = boss != null && boss.ai[0] == 5f && boss.ai[1] >= 60f && boss.ai[1] < 420f ? ClearStand(p, boss) : null;
        Planner.Objective = (k, st, b) => Objective(st, b);
    }

    private Vector2? ritualStand;

    /// <summary>
    /// In the ritual the real Cultist hides on the circle point farthest from the pilot, clones on the others:
    /// the nearest place on the floor or a platform row from which the line to it misses every clone (hitting
    /// it ends the ritual; a clone hit, or no hit by ai[1] 420, brings a Phantasm Dragon).
    /// </summary>
    private Vector2? ClearStand(Player p, NPC real)
    {
        Vector2? best = null;
        float bestD = float.MaxValue;
        for (float x = Arena.Left + 48f; x <= Arena.Right - 48f; x += 32f)
        {
            if (!sky) Try(new Vector2(x, Arena.GroundUnder(x - 10f, x + 10f) - 22f));
            foreach (float py in Arena.Platforms) Try(new Vector2(x, py - 22f));
        }
        return best;

        void Try(Vector2 at)
        {
            float d = Math.Abs(at.X - p.Center.X) + 2f * Math.Abs(at.Y - p.Center.Y);
            if (d >= bestD || !LunaticCultist.ClearShot(at, real)) return;
            bestD = d;
            best = at;
        }
    }

    private ShapeThreat Shapes(string tag, Hazard h, float margin, float grow)
    {
        if (shapeUsed == shapePool.Count) shapePool.Add(new ShapeThreat());
        ShapeThreat t = shapePool[shapeUsed++];
        t.Hazard = h; t.Tag = tag; t.Margin = margin; t.Grow = grow; t.Weight = 1f;
        Planner.Threats.Add(t);
        return t;
    }

    private float Objective(PilotState s, Box b)
    {
        Vector2 c = s.Center;
        float cost = BoundsCost(c, 60f, 48f) + WingReserveCost(s);
        if (ritualStand is Vector2 r) return cost + Vector2.Distance(c, r) / 30f;
        if (!b.Valid) return cost + Math.Abs(c.X - Arena.Mid.X) / 200f;
        // Beside the Cultist rather than under it (each attack starts 200 px over the pilot; fireballs and
        // lightning come down from there), but within a bow's easy reach.
        float dx = Math.Abs(c.X - b.Center.X);
        if (dx < 300f) cost += (300f - dx) / 50f;
        if (dx > 650f) cost += (dx - 650f) / 50f;
        return cost;
    }

    protected override Vector2? AimTarget(Player p, out Vector2 v)
    {
        v = Vector2.Zero;
        if (boss == null) return null;
        if (boss.ai[0] == 5f)
        {
            // The ritual: only the real Cultist, once it shows, along a line no clone is on.
            if (boss.ai[1] < 118f || boss.ai[1] >= 420f || !LunaticCultist.ClearShot(p.Center, boss)) return null;
            return boss.Center;
        }
        v = boss.ai[0] == 1f ? boss.velocity * 0.5f : boss.velocity;
        return boss.Center;
    }

    /// <summary>
    /// An Endgame hazard as a planner threat: stepped along the candidate path (the pilot's center for the
    /// reactive ones), its shapes kept per tick and tested exactly; Boxes hold their bounds.
    /// </summary>
    private sealed class ShapeThreat : Threat
    {
        public Hazard Hazard;
        private readonly List<Shape>[] shapes = new List<Shape>[Planner.H];

        public ShapeThreat()
        {
            for (int k = 0; k < Planner.H; k++) shapes[k] = [];
        }

        public override bool Reactive => Hazard.Reactive;

        public override void Predict(Vector2[] centers)
        {
            Hazard.Rewind();
            for (int k = 0; k < Planner.H; k++)
            {
                List<Shape> sk = shapes[k];
                sk.Clear();
                Hazard.Step(centers != null ? centers[k] : Vector2.Zero);
                if (!Hazard.Dead) Hazard.Emit(sk);
                Boxes[k] = Bounds(sk);
            }
        }

        private static Box Bounds(List<Shape> sk)
        {
            if (sk.Count == 0) return Box.None;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (Shape sh in sk)
            {
                Vector2 lo, hi;
                if (sh.IsSegment)
                {
                    lo = Vector2.Min(sh.A, sh.B) - new Vector2(sh.R);
                    hi = Vector2.Max(sh.A, sh.B) + new Vector2(sh.R);
                }
                else
                {
                    lo = sh.A - sh.B;
                    hi = sh.A + sh.B;
                }
                x0 = Math.Min(x0, lo.X); y0 = Math.Min(y0, lo.Y); x1 = Math.Max(x1, hi.X); y1 = Math.Max(y1, hi.Y);
            }
            return new Box(x0, y0, x1, y1);
        }

        public override float Gap(int k, in Box pilot)
        {
            Vector2 c = pilot.Center, h = new((pilot.X1 - pilot.X0) * 0.5f, (pilot.Y1 - pilot.Y0) * 0.5f);
            float best = float.MaxValue;
            foreach (Shape sh in shapes[k]) best = Math.Min(best, sh.Clearance(c, h));
            return best;
        }
    }
}
