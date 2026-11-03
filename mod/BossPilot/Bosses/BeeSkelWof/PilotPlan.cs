using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using BossPilot.Common;

namespace BossPilot.Bosses.BeeSkelWof;

/// <summary>
/// Shared scaffolding of the three plans: per-attempt reset, hazard intake,
/// the MPC step, trigger and quick-heal. Subclasses only decide the goal,
/// the aim point and boss-specific hazards.
/// </summary>
public abstract class PilotPlan : BossPlan
{
    protected Planner Planner = new();
    private FightContext seen;

    protected abstract Goal Think(Player p, NPC boss, FightContext ctx, out Vector2 aim, out bool shoot);

    protected virtual void Begin(Player p, FightContext ctx) { }

    /// <summary>A last say on the goal the planner drives to (a scripted routine's spot).</summary>
    protected virtual Goal Adjust(Player p, NPC boss, Goal g) => g;

    /// <summary>After the planner's keys and the weapon's: a scripted routine's own keys and items, when it has the controls.</summary>
    protected virtual void After(Player p, NPC boss, FightContext ctx) { }

    /// <summary>The plan runs the stuck escape below (Skeletron: kg grid, every loss pinned in a pit).</summary>
    protected virtual bool Escapes => false;

    private int stuckTicks, escapeTicks = -1, escapeTries, escapeDir, cooldown, lastLife, lastHurt = -1000, cadence;
    private Vector2 escapeFrom;

    /// <summary>
    /// Stuck: under 0.4 px/tick across for 15 ticks on the ground while the plan presses left or right, or two hits 36-44
    /// ticks apart (a hit at every end of the immunity: something sits on the pilot). Then, overriding the planner's keys:
    /// a full jump and, in the air, the bottle's jump (Bottles.Climb's release-and-press), toward the goal or away from the
    /// boss; still within 3 tiles across of the start after it, a block placed as a step in front at the feet and the jump again;
    /// after that the other way. 60 ticks between escapes. (kg: the planner held "right, no jump" in a pit at x 813 while
    /// the spinning head hit it every 40 ticks until it died, at 160 to 320 life alike.)
    /// </summary>
    private void Escape(Player p, NPC boss, in Goal g)
    {
        int t = ++escapeClock;
        if (p.statLife < lastLife)
        {
            int gap = t - lastHurt;
            cadence = gap is >= 36 and <= 44 ? cadence + 1 : 0;
            lastHurt = t;
        }
        lastLife = p.statLife;
        bool grounded = p.velocity.Y == 0f;
        if (escapeTicks < 0)
        {
            if (cooldown > 0) { cooldown--; return; }
            // Pressing a way but not moving (the plan's own keys this tick): standing still to shoot is not stuck (se2: a
            // test on the goal's distance alone fired on every planned stop, 1/20 and 0/20).
            bool pressing = p.controlLeft != p.controlRight;
            stuckTicks = grounded && pressing && Math.Abs(p.velocity.X) < 0.4f ? stuckTicks + 1 : 0;
            if (stuckTicks < 15 && cadence < 1) return;
            escapeTicks = 0;
            escapeTries = 0;
            escapeFrom = p.Center;
            escapeDir = p.controlLeft != p.controlRight ? (p.controlRight ? 1 : -1) : boss != null && boss.Center.X > p.Center.X ? -1 : 1;
            Trace.Line($"escape: stuck at {p.Center / 16f} (speed {p.velocity.X:F2}, {stuckTicks} ticks, cadence {cadence}), dir {escapeDir}");
            stuckTicks = 0;
            cadence = 0;
        }
        escapeTicks++;
        p.controlLeft = escapeDir < 0;
        p.controlRight = escapeDir > 0;
        if (escapeTries == 1 && escapeTicks <= 12)
        {
            // A step: a block in front of the feet (the column ahead, the feet's row), then jump.
            int fx = (int)((p.Center.X + escapeDir * 20f) / 16f), fy = (int)((p.Bottom.Y - 8f) / 16f);
            p.controlJump = false;
            if (!Explore.Navigator.SolidTile(fx, fy) && Explore.Kit.Blocks(p) > 0)
            {
                if (p.itemAnimation == 0) p.selectedItem = Explore.Kit.BlockSlot;
                Explore.Navigator.Aim(new Point(fx, fy));
                p.controlUseItem = p.selectedItem == Explore.Kit.BlockSlot;
            }
            return;
        }
        int j = escapeTries == 1 ? escapeTicks - 12 : escapeTicks;
        p.controlJump = j <= 18 || Common.Movement.Bottles.Climb(grounded, p.jump, j == 20, Common.Movement.Bottles.Used(p), Common.Movement.Bottles.Of(p).Length) && j > 21;
        if (j < 45 && !(grounded && j > 25)) return;
        // Landed (or 45 ticks): out if the pilot got clear of where it was stuck.
        // Out means across: a hop straight up landed back in the same pit (se1 s55 x 628).
        bool outOf = Math.Abs(p.Center.X - escapeFrom.X) > 48f;
        if (outOf || escapeTries >= 2)
        {
            Trace.Line($"escape: {(outOf ? "out" : "gave up")} after {escapeTries + 1} tries at {p.Center / 16f}");
            escapeTicks = -1;
            cooldown = 60;
            return;
        }
        escapeTries++;
        if (escapeTries == 2) escapeDir = -escapeDir;
        escapeTicks = 0;
        escapeFrom = p.Center;
    }

    private int escapeClock;

    /// <summary>False for a fight that never stands still (the Wall of Flesh): an errand back to a fixed spot runs into the boss.</summary>
    protected virtual bool TakesErrands => true;

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        if (!ReferenceEquals(ctx, seen))
        {
            seen = ctx;
            Planner = new Planner();
            Begin(p, ctx);
        }
        PlayerSim.Bottles = Common.Movement.Bottles.Of(p);
        Planner.BeginTick(ctx.Tick);
        Goal g = Think(p, boss, ctx, out Vector2 aim, out bool shoot);
        g = Adjust(p, boss, g);
        // A tactic's errand (BossPlan.Detour, e.g. the nurse) replaces where the plan wants to stand.
        if (TakesErrands && Detour is Vector2 d)
        {
            g.X = MathHelper.Clamp(d.X, g.MinX, g.MaxX);
            g.Tol = 32f;
            g.WX = Math.Max(g.WX, 0.5f);
            g.PreferY = d.Y;
            g.WY = 0.3f;
        }
        Planner.Drive(p, g, ctx.Tick);
        Gun.Fire(p, aim, shoot);
        if (Escapes) Escape(p, boss, g);
        After(p, boss, ctx);
        // Player.Update reads controlQuickHeal after ResetControls and before PlayerLoader.SetControls, so a key set
        // here is cleared before it is read: it never drank a potion (no fight trace before this shows a heal).
        // Drink directly, as the other pilots do.
        if (p.statLife < p.statLifeMax2 * 0.45f && p.potionDelay == 0) p.QuickHeal();
        if (Trace.Verbose && ctx.Tick % 120 == 1)
            Trace.Line($"zones jungle {p.ZoneJungle} dungeon {p.ZoneDungeon} uw {p.ZoneUnderworldHeight} wet {p.wet} lava {p.lavaWet} counts jungle {Main.SceneMetrics.JungleTileCount} dungeon {Main.SceneMetrics.DungeonTileCount} npcs {CountHostiles()} calm {p.calmed}");
        if (Trace.Verbose && ctx.Tick % 3 == 0)
            Trace.Line($"t {ctx.Tick} p {p.Center.X / 16f:F1},{p.Center.Y / 16f:F1} v {p.velocity.X:F2},{p.velocity.Y:F2} hz {Planner.Hazards.Count} {Trace.LastPlan} " +
                       $"goal {g.X / 16f:F1} aim {aim.X / 16f:F1},{aim.Y / 16f:F1} boss {(boss == null ? "-" : $"{boss.Center.X / 16f:F1},{boss.Center.Y / 16f:F1} ai {boss.ai[0]:F0},{boss.ai[1]:F0},{boss.ai[2]:F0} hp {boss.life}")}");
        return true;
    }

    /// <summary>
    /// Adds every hostile NPC and projectile that could reach the pilot within the
    /// horizon. Plans add their own special cases first and pass those ids in skip.
    /// </summary>
    protected void AddGenericHazards(Player p, Func<NPC, bool> skipNpc = null, Func<Projectile, bool> skipProj = null)
    {
        Vector2 pc = p.Center;
        float reach = Planner.Horizon * 8f + 200f;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || n.friendly || n.townNPC || n.damage <= 0 || n.lifeMax <= 5) continue;
            if (skipNpc != null && skipNpc(n)) continue;
            float dist = Vector2.Distance(n.Center, pc) - Math.Max(n.width, n.height);
            if (dist > reach + n.velocity.Length() * Planner.Horizon) continue;
            switch (n.type)
            {
                case NPCID.Bee or NPCID.BeeSmall:
                    Planner.AddPursuer(n, 5.5f, 0.12f, 6f);
                    break;
                case NPCID.TheHungryII or NPCID.CursedSkull or NPCID.Hellbat or NPCID.Lavabat:
                    Planner.AddPursuer(n, Math.Max(4f, n.velocity.Length()), 0.15f, 8f);
                    break;
                default:
                    Planner.AddNpc(n, 6f);
                    break;
            }
        }
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || !pr.hostile || pr.damage <= 0) continue;
            if (skipProj != null && skipProj(pr)) continue;
            float sp = pr.velocity.Length() * (pr.extraUpdates + 1);
            float dist = Vector2.Distance(pr.Center, pc);
            if (dist > sp * Planner.Horizon + 200f) continue;
            if (pr.type == ProjectileID.QueenBeeStinger)
                Planner.AddProjectile(pr, 5f, 0.1f, Math.Max(0, 15 - (int)pr.ai[0]));
            else
                Planner.AddProjectile(pr, 5f);
        }
    }

    /// <summary>Nearest hostile NPC within range that is worth shooting before the boss.</summary>
    protected static NPC NearestThreat(Player p, float range, Func<NPC, bool> filter)
    {
        NPC best = null;
        float bd = range;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || n.friendly || n.dontTakeDamage || n.lifeMax <= 5 || !filter(n)) continue;
            float d = Vector2.Distance(n.Center, p.Center);
            if (d < bd && Collision.CanHit(p.Center, 1, 1, n.position, n.width, n.height)) { bd = d; best = n; }
        }
        return best;
    }

    /// <summary>Aim point leading a moving NPC with the held weapon's projectile (speed and arrow drop).</summary>
    protected static Vector2 LeadAt(Player p, NPC n, Vector2? point = null) => Gun.Lead(p, point ?? n.Center, n.velocity);

    private static int CountHostiles()
    {
        int n = 0;
        foreach (NPC npc in Main.npc) if (npc.active && !npc.friendly && !npc.townNPC) n++;
        return n;
    }

    /// <summary>Removes stray hostile NPCs before the summon (same cleanup JobRunner does at attempt start).</summary>
    protected static void ClearHostiles()
    {
        foreach (NPC n in Main.npc)
            if (n.active && !n.townNPC && !n.friendly) n.active = false;
    }
}

/// <summary>
/// Workaround for a headless-harness gap: SceneMetrics (biome tile counts behind
/// ZoneJungle, ZoneDungeon, ZoneCorrupt...) is only rescanned by Lighting.LightTiles,
/// which runs from Main.DoDraw, and a dedicated server never draws. Without this the
/// pilot is never "in the jungle" (Queen Bee enrages) or "in the dungeon". Rescans the
/// biome area around the pilot every 10 ticks, like a client's lighting pass would,
/// for this plan family's trials only.
/// </summary>
public sealed class BiomeScan : ModPlayer
{
    private static readonly HashSet<string> Bosses = ["queen_bee", "skeletron", "wall_of_flesh"];
    private static readonly bool NoScan = System.Environment.GetEnvironmentVariable("BSW_NOSCAN") == "1";

    public override void PreUpdate()
    {
        if (!Common.Headless.HeadlessSim.Active || Player.whoAmI != Main.myPlayer || Main.GameUpdateCount % 10 != 0 || NoScan) return;
        TrialRunner t = TrialRunner.Instance;
        if (t.Current is not (TrialRunner.Phase.Preparing or TrialRunner.Phase.Fighting) || t.Scenario == null || !Bosses.Contains(t.Scenario.Boss)) return;
        Main.SceneMetrics.ScanAndExportToMain(new SceneMetricsScanSettings { BiomeScanCenterPositionInWorld = Player.Center });
    }
}
