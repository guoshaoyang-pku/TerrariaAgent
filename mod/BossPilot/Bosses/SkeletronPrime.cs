using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common;
using BossPilot.Bosses.Mechs;

namespace BossPilot.Bosses;

/// <summary>
/// Skeletron Prime (head 127; Cannon 128, Saw 129, Vice 130, Laser 131). Killing the
/// head ends the fight: every arm checks its head each tick and dies with it (aiStyle
/// 33-36). Loadout: MechKit (Ichor/Cursed Arrows), all damage on the head.
///
/// Kernel facts (aiStyle 32, Classic): the head hovers 200-500 px above the pilot within
/// ±100 px (accel 0.1, max 8) for 600 ticks, then spins toward the pilot at only
/// 2 px/tick for 400 ticks (defense and contact damage doubled) while the arms switch to
/// chasing: Saw at 7 (accel 0.05), Vice re-lunging at 12 whenever slower than 2, Cannon
/// and Laser firing three to four times faster. Idle arms swing on timers: Saw rises and
/// strikes at 22, Vice strikes 5x at 20 then 5x sideways at 17; the Cannon lobs bombs
/// (128 px blast on landing), the Laser fires 8 px/tick death lasers. At day it chases
/// at up to 32 px/tick with 1000 damage - fights are at night.
///
/// Control: MPC planner over head, arms and projectiles, patrolling so the hovering head
/// and its arms trail behind; extra standoff from the head while it spins.
/// </summary>
public sealed class SkeletronPrime : MechPlan
{
    public override string Boss => "skeletron_prime";

    public override void SpawnBoss(Player p, ScenarioConfig s) => SpawnAbove(p, NPCID.SkeletronPrime, 32);

    /// <summary>
    /// Expert/Master (AI_032): the head hovers harder (0.03/4, 0.07/9.5) and spins at 6 px/tick
    /// x1.05 beyond 150 px and x1.1 per 50 px band from 200 to 600 px (up to ~15), against
    /// Classic's flat 2: past ~220 px it outruns the pilot. Master fights it on the skybridge.
    /// </summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        base.DecorateArena(site, s);
        if (MechKit.HasRunway(s)) BuildRunway(site);
    }

    private float runSide, stageSide, beat = 1f;

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        this.ctx = ctx;
        RefreshBiomes(p, ctx);
        planner.Threats.Clear();
        NPC head = Find(NPCID.SkeletronPrime), laser = Find(NPCID.PrimeLaser);
        // The spinning head re-aims at the pilot every tick: a pursuer, not a straight-line NPC.
        bool spin = head != null && head.ai[1] == 1f, spinSoon = head != null && head.ai[1] == 0f && 600f - head.ai[2] <= Planner.H;
        CollectThreats(p, n => (spin || spinSoon) && n.whoAmI == head.whoAmI, accCap: 0.5f);
        if (spin) planner.Threats.AddPursuer(head, 1, (int)(400f - head.ai[2]), Main.expertMode ? 6f : 2f, Main.expertMode);
        else if (spinSoon) planner.Threats.AddPursuer(head, (int)(600f - head.ai[2]) + 1, 400, Main.expertMode ? 6f : 2f, Main.expertMode);
        float patrol = PatrolTarget(p, 240f);
        if (MechKit.HasRunway(ctx.Scenario) && head != null)
        {
            // The spinning head closes to ~190 px, where its speed (6 x1.05 x1.1 per 50 px past 200)
            // matches the pilot's ~6.75, and stays there: escaping a 400-tick spin takes ~2700 px of
            // straight running, more than the ~2400 px from the middle of the skybridge to either end
            // (head hits came in 40-tick trains at the ends). So through the hover the pilot patrols a
            // short beat near the end it is closer to, sets off for the far end 1.5 s before the spin
            // (the head starts it behind a pilot already at speed) and runs there for the whole spin.
            (float left, float right) = MechKit.ArenaSpan(ctx);
            if (spin || head.ai[2] >= 510f)
            {
                if (runSide == 0f) runSide = p.Center.X < (left + right) / 2f ? 1f : -1f;
                patrol = runSide > 0f ? right - 120f : left + 120f;
            }
            else
            {
                runSide = 0f;
                if (stageSide == 0f || head.ai[2] < 2f) stageSide = p.Center.X < (left + right) / 2f ? -1f : 1f;
                float stage = stageSide < 0f ? left + 700f : right - 700f;
                if (Math.Abs(p.Center.X - stage) > 260f) beat = p.Center.X < stage ? 1f : -1f;
                patrol = stage + beat * 300f;
            }
        }
        if (laser != null) ShotSchedule.PrimeLaser(laser, planner.Threats);
        NPC saw = Find(NPCID.PrimeSaw), vice = Find(NPCID.PrimeVice), cannon = Find(NPCID.PrimeCannon);
        if (saw != null) ShotSchedule.PrimeSaw(saw, planner.Threats);
        if (vice != null) ShotSchedule.PrimeVice(vice, planner.Threats);
        if (cannon != null) ShotSchedule.PrimeCannon(cannon, planner.Threats);
        Drive(p, (s, t) => Goal(s, t, patrol, head));
        if (runSide != 0f && head != null && Vector2.Distance(head.Center, p.Center) < 600f) DashOn(p, (int)runSide);
        Shoot(p, Intruder(p) ?? (head != null && head.Center.Y > p.Center.Y - 560f ? head : null));
        Finish(p);
        return true;
    }

    /// <summary>
    /// On the run from the spin, take every Shield of Cthulhu dash the planner's own heading allows:
    /// chained dashes average ~8.7 px/tick against 6.75 running, which moves the point where the
    /// spinning head keeps pace from ~200 px out to ~370 px (3500 px of runway per spin).
    /// </summary>
    private static void DashOn(Player p, int dir)
    {
        int h = p.controlRight ? 1 : p.controlLeft ? -1 : 0;
        Common.Movement.DashState d = Common.Movement.Dash.From(p);
        if (h != dir || d.Delay != 0 || d.Mounted || !Common.Movement.Dash.Supported(d.Kind)) return;
        int forced = Common.Movement.Dash.Input(d, dir);
        p.controlLeft = forced < 0;
        p.controlRight = forced > 0;
    }

    private float Goal(PState s, int t, float patrol, NPC head)
    {
        float cost = ArenaCost(s, 48f, 0f, 26f);
        cost += Math.Abs(s.X - patrol) / 64f;
        if (head != null)
        {
            Vector2 hp = head.Center + (head.position - head.oldPosition) * t;
            float d = Vector2.Distance(hp, new Vector2(s.X, s.Y));
            float keep = head.ai[1] == 1f ? 360f : 220f;
            if (d < keep) cost += (keep - d) / 12f;
        }
        return cost;
    }
}
