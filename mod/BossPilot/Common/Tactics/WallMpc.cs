using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common.Headless;

namespace BossPilot.Common.Tactics;

/// <summary>
/// The Wall of Flesh fight planned on the real kernel (DynamiteWall's m1). Every `Commit` ticks a plan is made between two
/// ticks: each candidate (a way to move for the next `Commit` ticks, with or without one Dynamite thrown at one angle, then
/// running on away from the wall) is played `Horizon` ticks forward by KernelFork, long enough for the stick's fuse and
/// blast. A death is out; then the least damage taken, then the most taken off the wall, then the distance kept. The chosen
/// candidate's first `Commit` ticks run for real with the very same controls, and each real tick is checked against what
/// the rollout said it would be (Mismatches).
/// </summary>
public sealed class WallMpc
{
    public const int Commit = 15, Horizon = 330;
    private static readonly float[] Angles = [-170f, -150f, -130f, -110f, -60f];

    private enum Move { Away, AwayJump, Stand, Toward }

    private sealed record Candidate(Move Move, float? Angle);

    private KernelFork.Policy plan;
    private List<Vector2> predicted;
    private int t = -1;
    private bool planning;
    public int Plans, Mismatches, Throws, Checked;
    public double Ms;
    public string Last;

    private static int Away(Player p, NPC wof) => p.Center.X >= wof.Center.X ? 1 : -1;

    private static int DynamiteSlot(Player p)
    {
        for (int i = 0; i < 50; i++)
            if (p.inventory[i].type == ItemID.Dynamite && p.inventory[i].stack > 0) return i;
        return -1;
    }

    /// <summary>The controls of candidate `c` at rollout tick k (0 = the first tick after the plan was made).</summary>
    private static KernelFork.Policy PolicyOf(Candidate c, int dir, (int x0, int x1)? span, int slot, int gun)
    {
        bool thrown = false;
        return (p, k) =>
        {
            float cx = p.Center.X / 16f;
            bool atEnd = span is (int x0, int x1) && (dir > 0 ? cx >= x1 - 1 : cx <= x0 + 1);
            Move m = k < Commit ? c.Move : Move.Away;
            int go = m switch { Move.Away or Move.AwayJump => dir, Move.Toward => -dir, _ => 0 };
            if (atEnd && go == dir) go = 0;
            p.controlRight = go > 0;
            p.controlLeft = go < 0;
            // Jumps: when asked, and on the way when running into something (a step, a crater's lip).
            p.controlJump = m == Move.AwayJump && k < Commit || go != 0 && Math.Abs(p.velocity.X) < 0.5f && k % 20 < 10;
            if (c.Angle is float deg && !thrown && slot >= 0 && p.itemAnimation == 0 && k < Commit)
            {
                float rad = MathHelper.ToRadians(dir > 0 ? deg : 180f - deg);
                p.selectedItem = slot;
                FightContext.Aim(StickSim.AimPoint(p.Center, rad));
                p.controlUseItem = true;
                thrown = true;
            }
            else if (p.itemAnimation == 0) p.selectedItem = gun;
        };
    }

    /// <summary>
    /// The controls for this tick: the plan's when one is running (true), else false and a plan is asked for after this tick.
    /// </summary>
    public bool Control(Player p, NPC wof, (int x0, int x1)? span, int gun)
    {
        if (plan != null && t >= 0 && t < Commit)
        {
            if (t > 0 && predicted != null && t - 1 < predicted.Count)
            {
                Checked++;
                if (predicted[t - 1] != p.position) Mismatches++;
            }
            plan(p, t);
            t++;
            return true;
        }
        plan = null;
        if (!planning && HeadlessSim.Active)
        {
            planning = true;
            KernelFork.Enqueue(() => Make(span, gun));
        }
        return false;
    }

    private void Make((int x0, int x1)? span, int gun)
    {
        planning = false;
        Player p = Main.LocalPlayer;
        NPC wof = Main.wofNPCIndex >= 0 ? Main.npc[Main.wofNPCIndex] : null;
        if (wof == null || !wof.active || p.dead) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int dir = Away(p, wof), slot = DynamiteSlot(p);
        var region = new Rectangle((int)(p.Center.X / 16) - 160, (int)(p.Center.Y / 16) - 60, 320, 120);
        KernelFork.State s = KernelFork.Take(region);
        var cands = new List<Candidate>();
        foreach (Move m in Enum.GetValues<Move>())
        {
            cands.Add(new Candidate(m, null));
            if (slot >= 0 && p.itemAnimation == 0)
                foreach (float a in Angles) cands.Add(new Candidate(m, a));
        }
        double best = double.NegativeInfinity;
        Candidate pick = null;
        List<Vector2> pickPos = null;
        string why = "";
        int life0 = wof.life;
        foreach (Candidate c in cands)
        {
            int minGap = int.MaxValue, life = life0;
            KernelFork.Rollout r = KernelFork.Run(s, PolicyOf(c, dir, span, slot, gun), Horizon, (me, k) =>
            {
                NPC w = Main.wofNPCIndex >= 0 ? Main.npc[Main.wofNPCIndex] : null;
                bool alive = w != null && w.active && w.type == NPCID.WallofFlesh;
                if (alive) minGap = Math.Min(minGap, (int)((me.Center.X - w.Center.X) * dir / 16f));
                life = alive ? w.life : 0;
                return true;
            });
            int dealt = life0 - life;
            double score = (r.Died ? -1e7 : 0) - 200.0 * r.Hurt + dealt + Math.Min(minGap, 40) * 5.0;
            if (score > best)
            {
                best = score;
                pick = c;
                pickPos = r.Pos.Take(Commit).ToList();
                why = $"{c.Move}{(c.Angle is float a ? $" throw {a:F0}" : "")}: died {r.Died}, hurt {r.Hurt}, dealt {dealt}, gap {minGap}";
            }
        }
        Plans++;
        Ms += sw.Elapsed.TotalMilliseconds;
        if (pick == null) return;
        if (pick.Angle != null) Throws++;
        plan = PolicyOf(pick, dir, span, slot, gun);
        predicted = pickPos;
        t = 0;
        Last = $"{why} ({cands.Count} candidates, {sw.Elapsed.TotalMilliseconds:F0} ms)";
    }
}
