using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Explore;

/// <summary>
/// Where the pilot's shots went (user note on debug_s308: they expect near 100% hits): every press followed to the projectile it
/// fired and on to its end, counted by target and by whether the pilot was moving. Outcomes: hit the target, hit another NPC, a
/// block ("wall"), flew past ("air", with the closest gap to the target's box), target dead or gone first ("gone"), no projectile
/// at all ("nofire").
/// </summary>
internal sealed class ShotLog
{
    private sealed class Shot
    {
        public int Proj = -1, Identity, Npc, Type, Age;
        public bool Moving, Hit, Other;
        public float Dist, Gap = float.MaxValue;
        public Vector2 Last, LastVel;
        /// <summary>The solver's flight: the arrow 10 ticks out, the meeting tick, the target there. Measured against the real ones.</summary>
        public Vector2 Arrow10, Meet;
        public int MeetTick = -1, Flight;
        public float ArrowErr = -1f, TargetErr = -1f, Turn;
        public bool Struck;
        public Vector2 V0;
    }

    private readonly List<Shot> shots = [];
    private Shot pending;
    public readonly SortedDictionary<string, int[]> Stats = [];
    private static readonly string[] Outcomes = ["fired", "hit", "other", "wall", "air", "gone", "nofire", "gap_px", "wall_gap_px", "m_arrow_n", "m_arrow_px", "m_tgt_n", "m_tgt_px", "h_arrow_n", "h_arrow_px", "h_tgt_n", "h_tgt_px", "m_struck", "m_turned", "m_steady", "dv_sum_x10"];

    public void Pressed(Player p, NPC n, Vector2 arrow10 = default, Vector2 meet = default, int meetTick = -1)
    {
        Close(pending, "nofire");
        pending = new Shot { Npc = n.whoAmI, Type = n.type, Moving = Math.Abs(p.velocity.X) > 1f || p.velocity.Y != 0f, Dist = Vector2.Distance(p.Center, n.Center), V0 = n.velocity, Arrow10 = arrow10, Meet = meet, MeetTick = meetTick };
    }

    private void Close(Shot s, string how)
    {
        if (s == null) return;
        string key = $"{Lang.GetNPCNameValue(s.Type)}/{(s.Moving ? "moving" : "still")}/{(s.Dist < 160f ? "near" : s.Dist < 320f ? "mid" : "far")}";
        if (!Stats.TryGetValue(key, out int[] c)) Stats[key] = c = new int[Outcomes.Length];
        c[0]++;
        c[Array.IndexOf(Outcomes, how)]++;
        if (how == "air") c[7] += (int)Math.Min(s.Gap, 500f);
        if (how == "wall") c[8] += (int)Math.Min(s.Gap, 500f);
        // A miss: the target struck in flight (our earlier shot's knockback), or its velocity changed by 2+ px/tick on its own, or neither.
        if (how is "wall" or "air")
        {
            c[s.Struck ? 17 : s.Turn >= 2f ? 18 : 19]++;
            c[20] += (int)(s.Turn * 10f);
        }
        int at = how == "hit" ? 13 : 9;
        if (s.ArrowErr >= 0f) { c[at]++; c[at + 1] += (int)s.ArrowErr; }
        if (s.TargetErr >= 0f) { c[at + 2]++; c[at + 3] += (int)s.TargetErr; }
    }

    /// <summary>Once a tick: the pending press takes the newest shot of ours, the rest are followed.</summary>
    public void Tick(Player p)
    {
        if (pending != null)
        {
            if (++pending.Age > 8)
            {
                Close(pending, "nofire");
                pending = null;
            }
            else
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile pr = Main.projectile[i];
                    if (!pr.active || pr.owner != p.whoAmI || !pr.friendly || pr.minion || pr.aiStyle is not (ProjAIStyleID.Arrow or ProjAIStyleID.ThrownProjectile) || pr.ai[0] > 3f) continue;
                    if (shots.Exists(s => s.Proj == i && s.Identity == pr.identity)) continue;
                    pending.Proj = i;
                    pending.Identity = pr.identity;
                    shots.Add(pending);
                    pending = null;
                    break;
                }
        }
        for (int k = shots.Count - 1; k >= 0; k--)
        {
            Shot s = shots[k];
            Projectile pr = Main.projectile[s.Proj];
            NPC n = Main.npc[s.Npc];
            bool alive = n.active && n.type == s.Type;
            if (pr.active && pr.identity == s.Identity && !s.Hit && !s.Other)
            {
                s.Last = pr.Center;
                s.LastVel = pr.velocity;
                s.Flight++;
                if (alive) s.Turn = Math.Max(s.Turn, Vector2.Distance(n.velocity, s.V0));
                if (s.MeetTick >= 10 && s.Arrow10 != default && s.Flight == 10) s.ArrowErr = Vector2.Distance(pr.Center, s.Arrow10);
                if (s.MeetTick >= 0 && s.Flight == s.MeetTick && alive) s.TargetErr = Vector2.Distance(n.Center, s.Meet);
                if (alive) s.Gap = Math.Min(s.Gap, new HitBox(n.Center.X, n.Center.Y, n.width * 0.5f, n.height * 0.5f).Gap(new HitBox(pr.Center.X, pr.Center.Y, pr.width * 0.5f, pr.height * 0.5f)));
                continue;
            }
            shots.RemoveAt(k);
            bool wall = Collision.SolidCollision(s.Last + s.LastVel * 2f - new Vector2(4f), 8, 8);
            Close(s, s.Hit ? "hit" : s.Other ? "other" : !alive ? "gone" : wall ? "wall" : "air");
        }
    }

    /// <summary>A shot of ours is on its way to this NPC.</summary>
    public bool InFlight(int npc) => shots.Exists(s => s.Npc == npc) || pending?.Npc == npc;

    public void Struck(Projectile proj, NPC target)
    {
        foreach (Shot s in shots)
            if (s.Npc == target.whoAmI && !(s.Proj == proj.whoAmI && s.Identity == proj.identity)) s.Struck = true;
            else if (s.Proj == proj.whoAmI && s.Identity == proj.identity)
            {
                if (target.whoAmI == s.Npc) s.Hit = true;
                else s.Other = true;
            }
    }
}
