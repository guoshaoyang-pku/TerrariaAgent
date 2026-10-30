using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common;

namespace BossPilot.Bosses.Mechs;

/// <summary>
/// Base for the three mech plans: shared loadout, threat collection, the MPC planner,
/// patrol/arena goal terms and potion use. Subclasses add boss-specific predictors,
/// goal terms and targeting.
/// </summary>
public abstract class MechPlan : BossPlan
{
    protected readonly Planner planner = new();
    protected FightContext ctx;
    protected int patrolDir = 1;

    /// <summary>
    /// One planner step toward the plan's goal; a tactic's errand (BossPlan.Detour, e.g. the
    /// nurse) adds its distance on top, weaker than the plans' keep-away terms (the Twins keep
    /// Spazmatism off at 1/20 a pixel): at 1/8 the pilot flew into the boss to reach her.
    /// </summary>
    protected void Drive(Player p, Func<PState, int, float> goal)
    {
        if (Detour is Vector2 d) planner.Goal = (s, t) => goal(s, t) + Vector2.Distance(new Vector2(s.X, s.Y), d) / 32f;
        else planner.Goal = goal;
        planner.Drive(p);
    }

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        MechKit.Grant(p, s);
        planner.Reset();
        patrolDir = 1;
    }

    /// <summary>
    /// Surface arenas sit on the world spawn row. ArenaSites.Default uses SurfaceAt, which scans
    /// from the top of the world and, in a worker's reused world, finds the stone slab an
    /// earlier space arena left at worldSurface/4 (or an enclosed arena's ceiling), so the
    /// "surface" arena would be rebuilt in the sky among wyverns.
    /// </summary>
    public override Point ArenaSite(ScenarioConfig s)
    {
        if (s.Biome == "space") return ArenaSites.Default(s.Biome);
        // Master runways are skybridges over the terrain round spawn (MechPlan.BuildRunway).
        if (MechKit.HasRunway(s))
            return new Point(Main.spawnTileX, Terrain.SkyRow(Main.spawnTileX - MechKit.RunwayHalf, Main.spawnTileX + MechKit.RunwayHalf, 8));
        return new Point(Main.spawnTileX, Main.spawnTileY);
    }

    /// <summary>
    /// Stops a sandstorm the scenario did not ask for and lights the Peace Candles. The world
    /// itself is restored between attempts (JobRunner.ResetWorld), so the terrain is the world's.
    /// </summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        if (s.Weather != "sandstorm" && Terraria.GameContent.Events.Sandstorm.Happening)
            Terraria.GameContent.Events.Sandstorm.StopSandstorm();
        MechKit.PeaceCandles(site.X, site.Y);
    }

    /// <summary>
    /// Master skybridge (MechKit.HasRunway): RunwayHalf tiles each side, 8 rows over the highest
    /// ground round spawn (ArenaSite), as Master players build for the mechs (Terrain.SkyBridge:
    /// stone, so a dropping pilot does not fall into the valley below).
    /// </summary>
    protected static void BuildRunway(Point site) =>
        Terrain.SkyBridge(site.X - MechKit.RunwayHalf, site.X + MechKit.RunwayHalf - 1, site.Y);

    /// <summary>
    /// A headless server only rescans SceneMetrics (biome tile counts, candles) when asked;
    /// the desert sandstorm and the Peace Candles depend on it.
    /// </summary>
    protected static void RefreshBiomes(Player p, FightContext ctx)
    {
        if (ctx.Tick % 30 == 1) p.ForceUpdateBiomes();
    }

    /// <summary>Adds hostile NPCs (except those the predicate claims) and projectiles near the pilot.</summary>
    protected void CollectThreats(Player p, Func<NPC, bool> handled = null, float npcGrow = 0.6f, float accCap = 0.4f)
    {
        Threats th = planner.Threats;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || n.friendly || n.damage <= 0 || n.lifeMax <= 5) continue;
            if (Vector2.DistanceSquared(n.Center, p.Center) > 1500f * 1500f) continue;
            if (handled != null && handled(n)) continue;
            th.AddNpc(n, grow: npcGrow, accCap: accCap);
        }
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.hostile && Vector2.DistanceSquared(pr.Center, p.Center) < 1500f * 1500f)
                th.AddProjectile(pr);
    }

    /// <summary>Back-and-forth patrol target inside the arena; flips near either end.</summary>
    protected float PatrolTarget(Player p, float inset)
    {
        (float left, float right) = MechKit.ArenaSpan(ctx);
        if (p.Center.X > right - inset) patrolDir = -1;
        else if (p.Center.X < left + inset) patrolDir = 1;
        return patrolDir > 0 ? right - inset * 0.5f : left + inset * 0.5f;
    }

    /// <summary>Soft walls: cost for leaving [left+inset, right-inset] and for altitude outside [lo, hi] tiles.</summary>
    /// <summary>The campaign's fight row is a platform bridge over open air (the harness floor is ground).</summary>
    protected bool SkyBridge => ctx != null && ctx.Scenario.Name.StartsWith("campaign_");

    protected float ArenaCost(in PState s, float inset, float lo, float hi)
    {
        (float left, float right) = MechKit.ArenaSpan(ctx);
        float cost = 0f;
        if (s.X < left + inset) cost += (left + inset - s.X) / 3f;
        if (s.X > right - inset) cost += (s.X - right + inset) / 3f;
        // Off the end of a sky arena or a skybridge runway there is nothing to land on, and without
        // wings (RouteGear) the fall is fatal: as bad as a hit. Likewise below such a floor.
        bool raised = ctx.Scenario.Arena == "open_sky" || Terrain.InSky(ctx.Site.Y) || MechKit.HasRunway(ctx.Scenario);
        if (raised && (s.X < left || s.X > right)) cost += 400f + Math.Max(left - s.X, s.X - right);
        if (raised && s.Y > MechKit.FloorY(ctx) + 24f) cost += 400f + (s.Y - MechKit.FloorY(ctx)) / 4f;
        float alt = (MechKit.FloorY(ctx) - s.Y) / 16f;
        // Under a campaign sky bridge is the long way down to the body of the fight's mobs (tw1: five deaths
        // fighting the Twins 10-90 rows under the deck): steep.
        if (alt < lo) cost += (lo - alt) * (SkyBridge ? 15f : 2f);
        if (alt > hi) cost += (alt - hi) * 2f;
        if (!s.Ground && s.Wing < 30f) cost += (30f - s.Wing) * 0.04f * Math.Max(0f, alt - 3f);
        // The world's top edge (~41 tiles) pins the pilot: no room to dodge upward there.
        if (s.Y < 60 * 16f) cost += (60 * 16f - s.Y) / 4f;
        return cost;
    }

    private readonly Vector2[] aimDisp = new Vector2[Main.maxNPCs];
    private readonly uint[] aimSeen = new uint[Main.maxNPCs];

    /// <summary>Leads the Daedalus volley onto the target (velocity + one-tick acceleration), any other weapon by its own ballistics; holds or taps use.</summary>
    // Predicted path of a twin or Prime's head (TwinPredictor, PrimePredictor).
    private readonly Vector2[] twinPath = new Vector2[TwinPredictor.T + 1];

    protected void Shoot(Player p, NPC target)
    {
        if (target == null) { p.controlUseItem = false; return; }
        Vector2 v = target.position - target.oldPosition;
        int i = target.whoAmI;
        Vector2 a = aimSeen[i] + 1 == Main.GameUpdateCount ? v - aimDisp[i] : Vector2.Zero;
        aimDisp[i] = v; aimSeen[i] = Main.GameUpdateCount;
        if (a.LengthSquared() > 0.25f) a = Vector2.Normalize(a) * 0.5f;
        if (p.HeldItem.type == ItemID.DaedalusStormbow && (target.type == NPCID.Retinazer || target.type == NPCID.Spazmatism)
            && TwinPredictor.Path(target, p, twinPath, planner.BestTrajectory))
            FightContext.Aim(Aiming.DaedalusLead(p, twinPath, Aiming.ArrowSpeed(p)));
        else if (p.HeldItem.type == ItemID.DaedalusStormbow && target.type == NPCID.SkeletronPrime
            && PrimePredictor.Path(target, p, twinPath, planner.BestTrajectory))
            FightContext.Aim(Aiming.DaedalusLead(p, twinPath, Aiming.ArrowSpeed(p)));
        else if (p.HeldItem.type == ItemID.DaedalusStormbow)
            FightContext.Aim(Aiming.DaedalusLead(p, target.Center, v, a, Aiming.ArrowSpeed(p)));
        else
            FightContext.Aim(Common.Combat.Ballistics.Lead(p, target.Center, v)); // any other weapon, from its own shot speed and drop
        Common.Combat.Ballistics.Trigger(p);
    }

    /// <summary>A wyvern or harpy closing in on the pilot, shot before it reaches the arena.</summary>
    protected static NPC Intruder(Player p)
    {
        foreach (NPC n in Main.npc)
            if (n.active && (n.type == NPCID.WyvernHead || n.type == NPCID.Harpy || n.type == NPCID.AngryNimbus) && n.Center.Y > p.Center.Y - 560f
                && Vector2.DistanceSquared(n.Center, p.Center) < (n.type == NPCID.WyvernHead ? 640f * 640f : 320f * 320f))
                return n;
        return null;
    }

    protected static NPC Find(int type)
    {
        foreach (NPC n in Main.npc)
            if (n.active && n.type == type) return n;
        return null;
    }

    protected void Finish(Player p) => MechKit.MaybeHeal(p);

    public float LastCost => planner.BestCost;
    public int LastFirstHit => planner.BestFirstHit;
    public string HitHistory => planner.HitHistory();
    public string FreeHistory => planner.FreeHistory();
    public string TagHistory => planner.TagHistory();
}
