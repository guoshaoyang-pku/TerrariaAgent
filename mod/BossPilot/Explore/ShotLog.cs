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
    }

    private readonly List<Shot> shots = [];
    private Shot pending;
    public readonly SortedDictionary<string, int[]> Stats = [];
    private static readonly string[] Outcomes = ["fired", "hit", "other", "wall", "air", "gone", "nofire", "gap_px", "wall_gap_px"];

    public void Pressed(Player p, NPC n)
    {
        Close(pending, "nofire");
        pending = new Shot { Npc = n.whoAmI, Type = n.type, Moving = Math.Abs(p.velocity.X) > 1f || p.velocity.Y != 0f, Dist = Vector2.Distance(p.Center, n.Center) };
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
                if (alive) s.Gap = Math.Min(s.Gap, new HitBox(n.Center.X, n.Center.Y, n.width * 0.5f, n.height * 0.5f).Gap(new HitBox(pr.Center.X, pr.Center.Y, pr.width * 0.5f, pr.height * 0.5f)));
                continue;
            }
            shots.RemoveAt(k);
            bool wall = Collision.SolidCollision(s.Last + s.LastVel * 2f - new Vector2(4f), 8, 8);
            Close(s, s.Hit ? "hit" : s.Other ? "other" : !alive ? "gone" : wall ? "wall" : "air");
        }
    }

    public void Struck(Projectile proj, NPC target)
    {
        foreach (Shot s in shots)
            if (s.Proj == proj.whoAmI && s.Identity == proj.identity)
            {
                if (target.whoAmI == s.Npc) s.Hit = true;
                else s.Other = true;
            }
    }
}
