using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common.Headless;

namespace BossPilot.Common.Tactics;

/// <summary>
/// The Wall of Flesh fight improved on the real kernel (DynamiteWall's m1). The fight's own controller (BaseControl) runs
/// every tick; every `Commit` ticks a plan is made between two ticks. Each candidate overrides the controller's movement for
/// the next `Commit` ticks (and may throw one Dynamite at one angle), then leaves it to the controller; candidate "Base"
/// overrides nothing, so a plan is never worse than the controller on what the kernel shows. Each candidate is played
/// `Horizon` ticks by KernelFork with the controller's own state copied and put back. Score: survive longest, then the
/// least damage taken, then the most taken off the wall, then the gap kept. The chosen override then runs for real, and
/// each real tick is checked against the rollout (Mismatches).
/// </summary>
public sealed class WallMpc
{
    public const int Commit = 15, Horizon = 330;
    private static readonly float[] Angles = [-170f, -150f, -130f, -110f, -60f];

    private enum Move { Base, Away, AwayJump, Stand, Toward, Macro }

    /// <summary>Macro: one of the movement planner's own candidates (open loop for `MacroTicks`), the best few by its model.</summary>
    private sealed record Candidate(Move Move, float? Angle, Bosses.BeeSkelWof.Cand? Macro = null)
    {
        public override string ToString() => (Macro is Bosses.BeeSkelWof.Cand m ? $"macro {m}" : Move.ToString()) + (Angle is float a ? $" throw {a:F0}" : "");
    }

    public const int MacroTicks = 40, PlannerTop = 6, OpenTop = 6;
    private static readonly float[] OpenAngles = [-140f, -100f];

    private Candidate plan;
    private int dir, slot, gun;
    private List<Vector2> predicted;
    private int t = -1;
    private bool planning;
    /// <summary>m2: plan with the controller alone (an accuracy check: every real tick must match its rollout).</summary>
    public bool BaseOnly;
    public int Plans, Mismatches, Checked, Throws, Overrides;
    public double Ms;
    public string Last;
    private string base0, real0, hashAfter, hashRollout0, hashReal0;
    private object[] hashState;
    private Func<int> lastPlannerTick;
    private static int restoreWarnings;
    private object[] realStatics, rolloutStatics;
    private List<string> pickHashes;
    private List<Dictionary<string, string>> pickStatics;
    private readonly Dictionary<Candidate, List<string>> candHashes = [];
    private bool partReported;

    private static string Controls(Player p)
    {
        string hz = TrialRunner.Instance.Plan is DynamiteWall dw && dw.Inner.Moves is Bosses.BeeSkelWof.Planner pl
            ? $"goal x {pl.LastGoal.X:F1} tol {pl.LastGoal.Tol:F1} wx {pl.LastGoal.WX:F1} min {pl.LastGoal.MinX:F0} max {pl.LastGoal.MaxX:F0} y {pl.LastGoal.PreferY:F1} wy {pl.LastGoal.WY:F1} keep {pl.LastGoal.KeepJump} hz {pl.Hazards.Count}"
            : "(no planner: " + TrialRunner.Instance.Plan?.GetType().Name + ")";
        return $"L{(p.controlLeft ? 1 : 0)} R{(p.controlRight ? 1 : 0)} J{(p.controlJump ? 1 : 0)} D{(p.controlDown ? 1 : 0)} U{(p.controlUseItem ? 1 : 0)} sel {p.selectedItem} plan {Bosses.BeeSkelWof.Trace.LastPlan} hz [{hz}]";
    }

    /// <summary>Real ticks, before the controller runs: the part hashes on a plan's first tick (debugging partings).</summary>
    public void BeforeController(object[] state)
    {
        // Open loop: the state this real tick starts from against the one its rollout tick started from.
        if (plan != null && t >= 0 && t < Commit)
        {
                if (OpenLoop && !partReported && pickHashes != null && t < pickHashes.Count)
            {
                string real = KernelFork.PartHashes();
                if (real != pickHashes[t])
                {
                    partReported = true;
                    string[] a = pickHashes[t].Split("; "), b = real.Split("; ");
                    Console.WriteLine($"[BossPilot] wall_mpc state parts at plan {Plans} tick {t}: " + string.Join("; ", a.Zip(b).Where(x => x.First != x.Second).Select(x => x.First + " vs " + x.Second)));
                    if (pickStatics != null && t < pickStatics.Count)
                    {
                        var now = KernelFork.GameStatics();
                        Console.WriteLine("[BossPilot] wall_mpc game statics parting: " + string.Join(", ", now.Where(kv => pickStatics[t].GetValueOrDefault(kv.Key) != kv.Value).Take(15).Select(kv => $"{kv.Key} {pickStatics[t].GetValueOrDefault(kv.Key)} vs {kv.Value}")));
                    }
                }
            }
        }
        if (plan != null && t == 0)
        {
            hashReal0 = KernelFork.PartHashes() + $" | ctx {((FightContext)state[1]).Tick}";
            realStatics = KernelFork.StaticValues();
        }
    }

    private static int DynamiteSlot(Player p)
    {
        for (int i = 0; i < 50; i++)
            if (p.inventory[i].type == ItemID.Dynamite && p.inventory[i].stack > 0) return i;
        return -1;
    }

    /// <summary>m3: plans are input sequences alone; the controller never runs in a rollout (its state can't follow it there).</summary>
    public bool OpenLoop;

    /// <summary>
    /// Open loop: every control of plan tick k from the candidate alone (all cleared first): the macro's movement for
    /// MacroTicks then running away with a hop when stalled; the stick thrown on the first free tick; the cursor ahead.
    /// The same function drives the rollout and the real ticks, so they get the same inputs.
    /// </summary>
    private static void OpenLoopControls(Candidate c, Player p, int k, int dir, (int x0, int x1)? span, int slot, int gun)
    {
        KernelFork.ResetControls(p);
        int go;
        bool jump, down = false;
        if (c.Macro is Bosses.BeeSkelWof.Cand m && k < MacroTicks)
        {
            m.At(k, out go, out jump, out down);
        }
        else
        {
            go = dir;
            jump = Math.Abs(p.velocity.X) < 0.5f && k % 20 < 10;
        }
        float cx = p.Center.X / 16f;
        if (span is (int x0, int x1) && (go > 0 ? cx >= x1 - 1 : go < 0 && cx <= x0 + 1)) go = 0;
        p.controlLeft = go < 0;
        p.controlRight = go > 0;
        p.controlJump = jump;
        p.controlDown = down;
        bool throwing = c.Angle is float && slot >= 0 && k < 3 && (p.itemAnimation == 0 || p.selectedItem == slot);
        if (throwing && p.itemAnimation == 0)
        {
            float rad = MathHelper.ToRadians(dir > 0 ? c.Angle.Value : 180f - c.Angle.Value);
            p.selectedItem = slot;
            FightContext.Aim(StickSim.AimPoint(p.Center, rad));
            p.controlUseItem = true;
        }
        else
        {
            if (p.itemAnimation == 0) p.selectedItem = gun;
            FightContext.Aim(p.Center + new Vector2(dir * 160f, 0f));
        }
    }

    /// <summary>Candidate `c`'s override at plan tick k, after the controller set this tick's controls.</summary>
    private static void Override(Candidate c, Player p, int k, int dir, (int x0, int x1)? span, int slot, int gun)
    {
        if (c.Move == Move.Base && c.Angle == null) return;
        if (c.Macro is Bosses.BeeSkelWof.Cand m)
        {
            if (k < MacroTicks)
            {
                m.At(k, out int md, out bool mj, out bool mdn);
                p.controlLeft = md < 0;
                p.controlRight = md > 0;
                p.controlJump = mj;
                p.controlDown = mdn;
            }
        }
        else if (c.Move != Move.Base)
        {
            float cx = p.Center.X / 16f;
            bool atEnd = span is (int x0, int x1) && (dir > 0 ? cx >= x1 - 1 : cx <= x0 + 1);
            int go = c.Move switch { Move.Away or Move.AwayJump => dir, Move.Toward => -dir, _ => 0 };
            if (atEnd && go == dir) go = 0;
            p.controlRight = go > 0;
            p.controlLeft = go < 0;
            p.controlJump = c.Move == Move.AwayJump || go != 0 && Math.Abs(p.velocity.X) < 0.5f && k % 20 < 10;
        }
        if (c.Angle is float deg && slot >= 0 && p.itemAnimation == 0 && k < 3)
        {
            float rad = MathHelper.ToRadians(dir > 0 ? deg : 180f - deg);
            p.selectedItem = slot;
            FightContext.Aim(StickSim.AimPoint(p.Center, rad));
            p.controlUseItem = true;
        }
    }

    /// <summary>
    /// Called after the controller set this tick's controls: applies the plan's override (true when it changed anything), and
    /// asks for a new plan after this tick once the current one has run `Commit` ticks.
    /// </summary>
    public bool Control(Player p, NPC wof, (int x0, int x1)? span, int gun, BossPlan fightPlan, FightContext ctx, Bosses.BeeSkelWof.Planner planner, object[] state)
    {
        if (plan != null && t >= 0 && t < Commit)
        {
            if (t > 0 && predicted != null && t - 1 < predicted.Count)
            {
                Checked++;
                if (predicted[t - 1] != p.position)
                {
                    // The first few partings, for finding what the rollouts leave out.
                    if (Mismatches++ < 5)
                        Console.WriteLine($"[BossPilot] wall_mpc parting: plan {Plans} tick {t - 1} ({plan}) predicted {predicted[t - 1]} real {p.position} v {p.velocity}");
                }
            }
            if (t == 0) real0 = Controls(p);
            if (t == 1 && predicted != null && predicted.Count > 0 && predicted[0] != p.position)
            {
                Console.WriteLine($"[BossPilot] wall_mpc tick-0 controls: rollout {base0} | real {real0}");
                Console.WriteLine($"[BossPilot] wall_mpc hashes after plan: {hashAfter}");
                Console.WriteLine($"[BossPilot] wall_mpc hashes rollout 0: {hashRollout0}");
                Console.WriteLine($"[BossPilot] wall_mpc hashes real 0:    {hashReal0}");
                Console.WriteLine($"[BossPilot] wall_mpc statics differing: {KernelFork.StaticDiff(rolloutStatics, realStatics)}");
            }
            if (OpenLoop) OpenLoopControls(plan, p, t, dir, span, slot, this.gun);
            else Override(plan, p, t, dir, span, slot, this.gun);
            t++;
            return OpenLoop || plan.Move != Move.Base || plan.Angle != null || plan.Macro != null;
        }
        plan = null;
        if (!planning && HeadlessSim.Active)
        {
            planning = true;
            KernelFork.Enqueue(() => Make(span, gun, fightPlan, ctx, state, planner));
        }
        return false;
    }

    private void Make((int x0, int x1)? span, int gunSlot, BossPlan fightPlan, FightContext ctx, object[] state, Bosses.BeeSkelWof.Planner planner)
    {
        planning = false;
        Player p = Main.LocalPlayer;
        NPC wof = Main.wofNPCIndex >= 0 ? Main.npc[Main.wofNPCIndex] : null;
        if (wof == null || !wof.active || p.dead) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int d = p.Center.X >= wof.Center.X ? 1 : -1, sl = DynamiteSlot(p);
        var region = new Rectangle((int)(p.Center.X / 16) - 160, (int)(p.Center.Y / 16) - 60, 320, 120);
        // The live plan is not in the snapshot: each rollout runs on its own copy of it (KernelFork.RunOn).
        KernelFork.State s = KernelFork.Take(region);
        string[] before = state.Select(KernelFork.ObjectHash).ToArray();
        var innerBefore = KernelFork.FieldHashes(state[2]);
        var cands = new List<Candidate>();
        if (OpenLoop && planner != null)
        {
            var macros = planner.Ranked.Where(x => !x.C.Dash).OrderBy(x => x.Cost).GroupBy(x => x.C.ToString()).Select(g => g.First().C).Take(OpenTop).ToList();
            foreach (var mc in macros)
            {
                cands.Add(new Candidate(Move.Macro, null, mc));
                if (sl >= 0 && p.itemAnimation == 0)
                    foreach (float a in OpenAngles) cands.Add(new Candidate(Move.Macro, a, mc));
            }
        }
        else
        foreach (Move m in new[] { Move.Base, Move.Away, Move.Stand })
            cands.Add(new Candidate(m, null));
        if (BaseOnly) cands.RemoveRange(1, cands.Count - 1);
        if (!OpenLoop && !BaseOnly && sl >= 0 && p.itemAnimation == 0)
            foreach (float a in Angles) cands.Add(new Candidate(Move.Base, a));
        // The movement planner's best few by its own model, each verified here on the kernel.
        if (planner != null && !BaseOnly && !OpenLoop)
            foreach ((Bosses.BeeSkelWof.Cand mc, float _) in planner.Ranked.Where(x => !x.C.Dash).OrderBy(x => x.Cost)
                         .GroupBy(x => x.C.ToString()).Select(g => g.First()).Take(PlannerTop))
                cands.Add(new Candidate(Move.Macro, null, mc));
        int life0 = wof.life;
        // Kept outside this object: a restore puts this object's own fields back (it is in the snapshot).
        string baseTick0 = null, rollout0 = null;
        var tickHashes = new Dictionary<Candidate, List<string>>();
        var tickStatics = new Dictionary<Candidate, List<Dictionary<string, string>>>();
        double best = double.NegativeInfinity, baseScore = double.NaN;
        Candidate pick = null;
        List<Vector2> pickPos = null;
        string why = "";
        foreach (Candidate c in cands)
        {
            int minGap = int.MaxValue, life = life0;
            bool isBase = c.Move == Move.Base && c.Angle == null && c.Macro == null;
            KernelFork.Rollout r = KernelFork.RunOn(fightPlan, ctx, s, (pl, k) =>
            {
                if (isBase && k == 0) KernelFork.ProbeArmed = true;
                if (OpenLoop)
                {
                    // The state each plan tick starts from (as the real tick's SetControls sees it), for finding a parting.
                    if (k < Commit) { if (!tickHashes.TryGetValue(c, out var lh)) tickHashes[c] = lh = []; lh.Add(KernelFork.PartHashes()); if (!tickStatics.TryGetValue(c, out var ls)) tickStatics[c] = ls = []; ls.Add(KernelFork.GameStatics()); }
                    OpenLoopControls(c, pl, k, d, span, sl, gunSlot);
                    return;
                }
                pl.GetModPlayer<AutoPilot>().RolloutControl();
                if (isBase && k == 0) baseTick0 = Controls(pl);
                if (k < Commit || c.Macro != null) Override(c, pl, k, d, span, sl, gunSlot);
            }, Horizon, (me, k) =>
            {
                NPC w = Main.wofNPCIndex >= 0 ? Main.npc[Main.wofNPCIndex] : null;
                bool alive = w != null && w.active && w.type == NPCID.WallofFlesh;
                if (alive) minGap = Math.Min(minGap, (int)((me.Center.X - w.Center.X) * d / 16f));
                life = alive ? w.life : 0;
                return alive;
            });
            int dealt = life0 - life;
            double score = (r.Died ? -1e6 + 1000.0 * r.Ticks : 0) - 200.0 * r.Hurt + dealt + Math.Min(minGap, 40) * 5.0;
            if (c.Move == Move.Base && c.Angle == null) baseScore = score;
            // Ties go to the controller (listed first): an override has to be better to be taken.
            if (score > best)
            {
                best = score;
                pick = c;
                pickPos = r.Pos.Take(Commit).ToList();
                why = $"{c}: died {r.Died} at {r.Ticks}, hurt {r.Hurt}, dealt {dealt}, gap {minGap}";
            }
        }
        base0 = baseTick0;
        // A restore must give back exactly what was taken: name the objects that came back otherwise.
        string[] after = state.Select(KernelFork.ObjectHash).ToArray();
        for (int i = 0; i < state.Length; i++)
            if (before[i] != after[i] && restoreWarnings++ < 6)
            {
                Console.WriteLine($"[BossPilot] wall_mpc restore differs: {state[i].GetType().Name} {before[i]} -> {after[i]} (plan {Plans + 1})");
                if (i == 2)
                    foreach ((string f, string h) in KernelFork.FieldHashes(state[2]))
                        if (innerBefore.GetValueOrDefault(f) != h) Console.WriteLine($"[BossPilot]   field {f}: {innerBefore.GetValueOrDefault(f)} -> {h}");
            }
        hashRollout0 = KernelFork.Probe;
        rolloutStatics = KernelFork.ProbeStatics;
        hashAfter = KernelFork.PartHashes() + $" | ctx {ctx.Tick}";
        lastPlannerTick = () => planner?.LastTick ?? -1;
        hashState = state;
        Plans++;
        Ms += sw.Elapsed.TotalMilliseconds;
        if (pick == null) return;
        if (pick.Angle != null) Throws++;
        if (pick.Move != Move.Base || pick.Angle != null || pick.Macro != null) Overrides++;
        plan = pick;
        dir = d;
        slot = sl;
        gun = gunSlot;
        predicted = pickPos;
        pickHashes = tickHashes.GetValueOrDefault(pick);
        pickStatics = tickStatics.GetValueOrDefault(pick);
        t = 0;
        Last = $"{why}; base {baseScore:F0} best {best:F0} ({cands.Count} candidates, {sw.Elapsed.TotalMilliseconds:F0} ms)";
        if (Plans % 8 == 1)
        {
            string line = $"wall_mpc plan {Plans}: {Last}; overrides {Overrides}, throws {Throws}, mismatches {Mismatches}/{Checked}";
            JoustLog.Line(line);
            Console.WriteLine("[BossPilot] " + line);
        }
    }
}
