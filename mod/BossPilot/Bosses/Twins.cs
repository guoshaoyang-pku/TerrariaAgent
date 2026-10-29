using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common;
using BossPilot.Bosses.Mechs;

namespace BossPilot.Bosses;

/// <summary>
/// The Twins (Retinazer 125 + Spazmatism 126; the fight ends when both are dead, as with
/// the Mechanical Eye, which summons both). Loadout: MechKit (Ichor/Cursed Arrows).
///
/// Kernel facts (aiStyle 30/31, Classic): Retinazer hovers 300 px above and 300 px to the
/// side, firing a 9 px/tick laser (x3 extra updates) every 60 ticks while above the
/// pilot; every 600 ticks it dashes 4x at 12 px/tick. Spazmatism hovers 400 px to the
/// side at the pilot's height, firing 12 px/tick cursed flames every 60 ticks; every 600
/// ticks it dashes 10x at 13. Below 40% life each transforms: Retinazer alternates 300
/// ticks above (death laser every ~180) with 180 ticks at the side (laser every ~60);
/// Spazmatism chases at 4 px/tick to 180 px beside the pilot with a flamethrower
/// (~360 px reach, ~480 px with its own velocity added, 66 px box) for 400 ticks, then
/// dashes 6x at 14 (80 ticks each). Both flee at day.
///
/// Control: MPC planner over all of that - every laser, cursed flame, flamethrower burst and
/// dash is scheduled from the AI timers and aimed at each plan's own future position - with
/// a patrol goal so aimed shots trail behind. While Spazmatism transforms the goal crosses to
/// the arena end farther from it; from its last dash and while it flames, it runs away from it
/// (it chases at only 4 px/tick) with a ~560 px keep-away. Retinazer dies
/// first (measured 1-2 vs 2-4 hits): its first-form laser is the only noisy shot, its second
/// form's lasers are exact, and Spazmatism's second form then never overlaps a live Retinazer.
/// </summary>
public sealed class Twins : MechPlan
{
    public override string Boss => "twins";

    public override void SpawnBoss(Player p, ScenarioConfig s)
    {
        SpawnAt(p, NPCID.Retinazer, -30, -35);
        SpawnAt(p, NPCID.Spazmatism, 30, -35);
    }

    private static void SpawnAt(Player p, int type, int dx, int dy)
    {
        int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_BossSpawn(p), (int)p.Center.X + dx * 16, (int)p.Center.Y + dy * 16, type);
        if (i < Main.maxNPCs) Main.npc[i].target = p.whoAmI;
    }

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        this.ctx = ctx;
        RefreshBiomes(p, ctx);
        planner.Threats.Clear();
        CollectThreats(p, accCap: 0.45f);
        float patrol = PatrolTarget(p, 240f);
        NPC ret = Find(NPCID.Retinazer), spaz = Find(NPCID.Spazmatism);
        if (ret != null) { ShotSchedule.Retinazer(ret, p, planner.Threats); ShotSchedule.TwinDashes(ret, planner.Threats); }
        if (spaz != null)
        {
            ShotSchedule.Spazmatism(spaz, p, planner.Threats);
            ShotSchedule.TwinDashes(spaz, planner.Threats);
            ShotSchedule.SpazFlames(spaz, planner.Threats);
        }
        // Spazmatism's second form flames for 400 ticks while chasing at only 4 px/tick (aiming 180 px
        // beside the pilot); its flames reach ~480 px and are near-certain hits once it is that close,
        // and staying out of reach for the whole run takes ~2000 px of strip. So: while it transforms
        // (ai[0] 1, 2: it spins in place) cross to the arena end farther from it, past it if need be;
        // from its last dash (ai[3] 5) and while it flames, run away from it, never back past it.
        bool transform = spaz != null && spaz.ai[0] is 1f or 2f;
        bool flames = spaz != null && spaz.ai[0] == 3f && (spaz.ai[1] == 0f || spaz.ai[3] >= 5f);
        bool flee = transform || flames;
        if (flee)
        {
            (float left, float right) = MechKit.ArenaSpan(ctx);
            bool goRight = transform ? right - spaz.Center.X > spaz.Center.X - left : p.Center.X > spaz.Center.X;
            patrol = goRight ? right - 120f : left + 120f;
        }
        planner.Goal = (s, t) => Goal(s, t, patrol, spaz, flee, transform);
        planner.Drive(p);
        if (TraceOn && (ctx.Tick % 6 == 0 || ctx.Tick == 1))
            System.IO.File.AppendAllText(System.IO.Path.Combine(Common.Headless.HeadlessSim.OutDir, $"twins_{ctx.Scenario.Name}.log"),
                $"t {ctx.Tick} p {p.Center.X / 16f:F1},{p.Center.Y / 16f:F1} v {p.velocity.X:F1},{p.velocity.Y:F1} wing {p.wingTime:F0} hp {p.statLife}" +
                (spaz == null ? "" : $" spaz {spaz.Center.X / 16f:F1},{spaz.Center.Y / 16f:F1} d {Vector2.Distance(spaz.Center, p.Center):F0} ai {spaz.ai[0]},{spaz.ai[1]},{spaz.ai[2]},{spaz.ai[3]} life {spaz.life}") +
                (ret == null ? "" : $" ret {ret.Center.X / 16f:F1},{ret.Center.Y / 16f:F1} ai {ret.ai[0]},{ret.ai[1]} life {ret.life}") +
                $" flee {flee} patrol {patrol / 16f:F0} hit {planner.BestFirstHit} cost {planner.BestCost:F0}\n");
        Shoot(p, Intruder(p) ?? PickTarget(p, ret, spaz));
        Finish(p);
        return true;
    }

    private static readonly bool TraceOn = Environment.GetEnvironmentVariable("MECHS_TRACE") == "1";

    private float Goal(PState s, int t, float patrol, NPC spaz, bool flee, bool transform)
    {
        // Space has a quarter of the gravity: anything above the floor takes ages to come down.
        bool space = ctx.Scenario.Biome == "space";
        float cost = ArenaCost(s, 48f, 0f, space ? 5f : 12f) * (space ? 2f : 1f);
        cost += Math.Abs(s.X - patrol) / (flee ? 8f : 64f);
        if (spaz != null)
        {
            float d = Vector2.Distance(spaz.Center + (spaz.position - spaz.oldPosition) * t, new Vector2(s.X, s.Y));
            // Transforming it only hurts on contact; flaming, every tick inside its reach is a hit to come
            // (a flame flies 60 updates at 6 px plus half Spazmatism's velocity: ~480 px, +33 px box).
            float keep = transform ? 150f : flee ? 560f : 260f;
            if (d < keep) cost += (keep - d) / (transform ? 4f : flee ? 2f : 20f);
        }
        return cost;
    }

    private static NPC PickTarget(Player p, NPC ret, NPC spaz)
    {
        if (ret != null && ret.Center.Y > p.Center.Y - 560f) return ret;
        if (spaz != null && spaz.Center.Y > p.Center.Y - 560f) return spaz;
        return ret ?? spaz;
    }
}
