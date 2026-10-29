using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Bosses.SlimesEye;
using BossPilot.Common;

namespace BossPilot.Bosses;

/// <summary>
/// Eye of Cthulhu (NPC 4, aiStyle 4); Expert and up are modelled in EyeSim. Classic kernel facts used (NPC.cs, aiStyle == 4):
/// it despawns by day (Main.IsItDay), so trials run at night; no biome condition.
/// Phase 1 (ai[0] = 0): hovers towards 200 px above the player (speed 5, accel 0.04 per axis)
/// for 600 ticks, spawning a Servant (speed 5, accel 0.03 homing) every 110 ticks while above
/// the player within 500 px; then three dashes (ai[1] 1 -> 2) aimed at the player's center at
/// 6 px/tick, 40 ticks straight, x0.98 per tick, 150 ticks each. Below 50% life it spins
/// (ai[0] 1, 2; 100 ticks each), then phase 2 (ai[0] = 3): hover 120 px above (speed 6, accel
/// 0.07) for 200 ticks, three 6.8 px/tick dashes, 40 ticks straight then x0.97, 130 ticks each.
/// Dashes never lead the player, so a dash aimed at a moving player misses by its run speed
/// times the flight time.
/// </summary>
public sealed class EyeOfCthulhu : PilotPlan
{
    public override string Boss => "eye_of_cthulhu";

    private const int Half = 90;
    private static readonly int[] Rows = [12, 24, 36];

    /// <summary>
    /// Kits (Classic, second boss):
    /// stage_default - Minishark + Meteor Shot (meteorite from a smashed orb; it pierces and
    ///   bounces through Servants), platinum armor, Hermes Boots, Cloud in a Bottle, Shiny Red
    ///   Balloon, Lucky Horseshoe, Anklet of the Wind; Ironskin/Swiftness/Regeneration; 300 life.
    /// min_preboss - Gold Bow + Flaming Arrows, iron armor, Hermes Boots; 160 life.
    /// stage_plus - post-EoW/BoC: Minishark + Meteor Shot, shadow armor, adds Wrath; 400 life.
    /// </summary>
    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Main.hardMode = false;
        Kit.Clear(p);
        switch (s.Loadout)
        {
            case "min_preboss":
                Kit.Hotbar(p, (ItemID.GoldBow, 1), (ItemID.FlamingArrow, 999), (ItemID.LesserHealingPotion, 5));
                Kit.Armor(p, ItemID.IronHelmet, ItemID.IronChainmail, ItemID.IronGreaves);
                Kit.Accessories(p, ItemID.HermesBoots);
                LoadoutGiver.SetMaxStats(p, 160);
                break;
            case "stage_plus":
                Kit.Hotbar(p, (ItemID.Minishark, 1), (ItemID.MeteorShot, 999), (ItemID.HealingPotion, 5));
                Kit.Armor(p, ItemID.ShadowHelmet, ItemID.ShadowScalemail, ItemID.ShadowGreaves);
                Kit.Accessories(p, ItemID.HermesBoots, ItemID.CloudinaBottle, ItemID.ShinyRedBalloon, ItemID.LuckyHorseshoe, ItemID.AnkletoftheWind);
                Kit.Potions(p, s.MaxDurationSeconds, BuffID.Ironskin, BuffID.Swiftness, BuffID.Regeneration, BuffID.Wrath);
                LoadoutGiver.SetMaxStats(p, 400);
                break;
            default:
                Kit.Hotbar(p, (ItemID.Minishark, 1), (ItemID.MeteorShot, 999), (ItemID.LesserHealingPotion, 5));
                Kit.Armor(p, ItemID.PlatinumHelmet, ItemID.PlatinumChainmail, ItemID.PlatinumGreaves);
                Kit.Accessories(p, ItemID.HermesBoots, ItemID.CloudinaBottle, ItemID.ShinyRedBalloon, ItemID.LuckyHorseshoe, ItemID.AnkletoftheWind);
                Kit.Potions(p, s.MaxDurationSeconds, BuffID.Ironskin, BuffID.Swiftness, BuffID.Regeneration);
                LoadoutGiver.SetMaxStats(p, 300);
                break;
        }
    }

    public override Point ArenaSite(ScenarioConfig s) => ArenaKit.Site(Main.spawnTileX);

    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        if (s.Arena == "flat_platforms") ArenaKit.Flat(site, Half, clear: 45, Rows, wallHeight: 45);
    }

    private readonly EyeSim sim = new();
    private float wallL, wallR;

    protected override void BeginAttempt(Player p)
    {
        Planner.Threats.SkipNpcTypes = [NPCID.EyeofCthulhu];
        Planner.Margin = 16f;
        int half = Ctx.Scenario.Arena == "flat_platforms" ? Half : 78;
        wallL = (Ctx.Site.X - half) * 16f;
        wallR = (Ctx.Site.X + half) * 16f;
    }

    protected override IBossSim CaptureBoss(NPC boss)
    {
        sim.Capture(boss);
        return sim;
    }

    /// <summary>Stay low (on the floor or first row) away from the walls; keep some distance from the Eye.</summary>
    protected override float Prefer(Vector2 c, Box boss, int k)
    {
        float cost = 0f;
        if (boss.Valid)
        {
            float d = Vector2.Distance(c, new Vector2(boss.X, boss.Y));
            if (d < 12 * 16f) cost += (12 * 16f - d) * 0.02f;
        }
        float edge = Math.Max(wallL + 12 * 16f - c.X, c.X - (wallR - 12 * 16f));
        if (edge > 0f) cost += edge * 0.05f;
        // Natural ground (campaign fights): never walk off into a drop below the arena floor (fall damage;
        // the built arenas have a solid floor at Site.Y, so this never applies there).
        float below = c.Y - (Ctx.Site.Y + 4) * 16f;
        if (below > 0f) cost += below * 3f;
        return cost;
    }

    /// <summary>
    /// Forward model of aiStyle 4: Classic as in the class summary; Expert and up (Master) as in
    /// the kernel's expertMode branches. Phase 1 hovers at 7 px/tick (accel 0.15) for 210 ticks,
    /// dashes at 7 for 100 ticks each (x0.98 x0.985 after 40) and turns at 65% life. Phase 2 hovers
    /// faster the further it is (+1 / +0.05 past 400, 600, 800 px); dashes 6.8 x1 / x1.15 / x1.3,
    /// 50 ticks straight, 90 each; below 50% (and from the hover below 35%) it chains fast dashes
    /// (ai[1] 3 -> 4, five times): 20 px/tick at the pilot's centre minus 10x its velocity (x/4 in
    /// y), turned 45 degrees when mostly horizontal, 20 ticks straight (held while within 200 px),
    /// then x0.95 for 13. Below 12% it first dives 600 px under the pilot (speed 9, accel 0.3,
    /// 70 ticks) and opens with a 26 px/tick dash aimed 40x the velocity off; below 4% it only
    /// chains, 10 ticks each. The kernel's random spread (+-10%, +-2 px/tick) is left out.
    /// </summary>
    private sealed class EyeSim : IBossSim
    {
        private Vector2 c0, v0, pv0;
        private float ai0_, ai1_, ai2_, ai3_, hw, hh, life;
        private Vector2 c, v, prevPc, pv;
        private float a0, a1, a2, a3;
        private bool started;

        public void Capture(NPC n)
        {
            c0 = n.Center; v0 = n.velocity;
            ai0_ = n.ai[0]; ai1_ = n.ai[1]; ai2_ = n.ai[2]; ai3_ = n.ai[3];
            hw = n.width * 0.5f; hh = n.height * 0.5f;
            life = n.life / (float)n.lifeMax;
            pv0 = n.target is >= 0 and < Main.maxPlayers ? Main.player[n.target].velocity : Vector2.Zero;
        }

        public Vector2 Now() => c0;

        public void Reset()
        {
            c = c0; v = v0; a0 = ai0_; a1 = ai1_; a2 = ai2_; a3 = ai3_;
            pv = pv0; started = false;
        }

        public Box Step(Vector2 pc, float ptop, float pbottom)
        {
            if (started) pv = pc - prevPc;
            prevPc = pc;
            started = true;
            bool ex = Main.expertMode, low = ex && life < 0.12f, last = ex && life < 0.04f;
            if (a0 == 0f)
            {
                if (a1 == 0f)
                {
                    ThreatSet.HomingStep(ref v, c, pc - new Vector2(0f, 200f), ex ? 7f : 5f, ex ? 0.15f : 0.04f);
                    if (++a2 >= (ex ? 210f : 600f)) { a1 = 1f; a2 = 0f; a3 = 0f; }
                }
                else if (a1 == 1f) Aim(pc, ex ? 7f : 6f);
                else if (a1 == 2f)
                {
                    a2++;
                    if (a2 >= 40f) Damp(ex ? 0.98f * 0.985f : 0.98f);
                    if (a2 >= (ex ? 100f : 150f))
                    {
                        a3++;
                        a2 = 0f;
                        if (a3 >= 3f) { a1 = 0f; a3 = 0f; }
                        else a1 = 1f;
                    }
                }
            }
            else if (a0 == 3f)
            {
                if (a1 == 0f && low) a1 = 5f;
                if (a1 == 0f)
                {
                    float speed = 6f, acc = 0.07f, dist = Vector2.Distance(c, pc - new Vector2(0f, 120f));
                    if (ex)
                        for (float r = 400f; r <= 800f && dist > r; r += 200f) { speed += 1f; acc += 0.05f; }
                    ThreatSet.HomingStep(ref v, c, pc - new Vector2(0f, 120f), speed, acc);
                    if (++a2 >= 200f) { a1 = ex && life < 0.35f ? 3f : 1f; a2 = 0f; a3 = 0f; }
                    if (last) { a1 = 3f; a2 = 0f; a3 -= 1000f; }
                }
                else if (a1 == 1f) Aim(pc, 6.8f * (ex && a3 == 1f ? 1.15f : ex && a3 == 2f ? 1.3f : 1f));
                else if (a1 == 2f)
                {
                    a2++;
                    if (a2 >= (ex ? 50f : 40f)) Damp(ex ? 0.97f * 0.98f : 0.97f);
                    if (a2 >= (ex ? 90f : 130f))
                    {
                        a3++;
                        a2 = 0f;
                        if (a3 >= 3f)
                        {
                            a1 = 0f;
                            a3 = 0f;
                            if (ex && life < 0.5f) { a1 = 3f; a3 = 2f; } // + rand(1, 4): the middle
                        }
                        else a1 = 1f;
                    }
                }
                else if (a1 == 3f)
                {
                    if (a3 == 4f && low && c.Y > pc.Y) { a1 = 0f; a2 = 0f; a3 = 0f; }
                    else
                    {
                        float speed = 20f, lead = 10f;
                        if (a2 == -1f && !last) { lead *= 4f; speed *= 1.3f; }
                        if (last) lead *= 2f;
                        Vector2 d = pc - c - new Vector2(pv.X * lead, pv.Y * lead / 4f);
                        float len = d.Length();
                        if (len > 0.01f) v = d * (speed / len);
                        if (!last && len >= 100f && Math.Abs(v.X) > Math.Abs(v.Y))
                        {
                            float m = (Math.Abs(v.X) + Math.Abs(v.Y)) / 2f;
                            v = new Vector2(c.X > pc.X ? -m : m, c.Y > pc.Y ? -m : m);
                        }
                        a1 = 4f;
                        a2 = 0f;
                    }
                }
                else if (a1 == 4f)
                {
                    float straight = last ? 10f : 20f;
                    a2++;
                    if (a2 == straight && Vector2.Distance(c, pc) < 200f) a2--;
                    if (a2 >= straight) Damp(0.95f);
                    if (a2 >= straight + 13f)
                    {
                        a3++;
                        a2 = 0f;
                        if (a3 >= 5f) { a1 = 0f; a3 = 0f; }
                        else a1 = 3f;
                    }
                }
                else if (a1 == 5f)
                {
                    if (last) a1 = 3f;
                    else
                    {
                        ThreatSet.HomingStep(ref v, c, pc + new Vector2(0f, 600f), 9f, 0.3f);
                        if (++a2 >= 70f) { a1 = 3f; a2 = -1f; a3 = -1f; }
                    }
                }
            }
            else
            {
                // Transformation spin: drifts to a stop.
                v *= 0.98f;
                if (++a1 >= 100f) { a0++; a1 = 0f; if (a0 == 3f) { a2 = 0f; a3 = 0f; } }
            }
            c += v;
            return new Box(c.X, c.Y, hw, hh);
        }

        private void Aim(Vector2 pc, float speed)
        {
            Vector2 d = pc - c;
            float len = d.Length();
            if (len > 0.01f) v = d * (speed / len);
            a1 = 2f;
        }

        private void Damp(float k)
        {
            v *= k;
            if (Math.Abs(v.X) < 0.1f) v.X = 0f;
            if (Math.Abs(v.Y) < 0.1f) v.Y = 0f;
        }
    }
}
