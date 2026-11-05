using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace BossPilot.Explore;

/// <summary>
/// Combat layer under the exploration tasks (Spec 7.3/7.4, 8.2): every tick it predicts the nearby
/// hostiles (<see cref="ThreatSet"/>), picks the most urgent target in line of fire and attacks it with
/// the kit's sword (in the game's melee reach) or bow (lead from the predicted track), and drinks a
/// healing potion when low. Two ways to act:
/// <list type="bullet">
/// <item>Overlay: while the navigator only moves (walking, jumping, falling), shots ride along on the
/// free item channel, so chasers slower than a sprint are shot without stopping.</item>
/// <item>Preempt: when a hit is imminent, or the pilot is about to stand still (digging, bridging,
/// pillaring, mining a vein, opening a chest) with an attacker engaged, the task is not run this tick
/// (its timers freeze) and the pilot fights: it holds still for clean shots, and when the predicted
/// threats would touch it, a kinematic MPC picks the step/jump/cloud-jump that takes the least damage
/// (kiting) while the weapon keeps working. Only on the ground and outside committed jumps, so a
/// fight never cuts a navigation jump short.</item>
/// </list>
/// Anchored turrets (antlions, man eaters) are only shot in passing: standing next to one to trade
/// blows loses. A target that keeps its life for 6 s of engagement is ignored for 15 s.
/// The navigator reads the same predictions to keep its MPC rollouts out of contact and to price
/// routes near hostiles (<see cref="NavGrid"/> danger).
/// </summary>
internal sealed class Combat
{
    public readonly ThreatSet Threats = new();
    public int Shots, Swings, Heals, PreemptTicks, Kills, Evades, MeleeDealt, Grenades;
    /// <summary>Damage dealt per enemy name.</summary>
    public readonly SortedDictionary<string, int> Dealt = [];
    public Action<string> Log;

    /// <summary>Contact within this many ticks preempts the task even while moving.</summary>
    private const int Imminent = 40;
    /// <summary>Targets further than this are only shot when they come at the pilot.</summary>
    private const float Engage = 30f * 16f;
    private const int EvadeHorizon = 60, Immunity = 40;

    private Threat target;

    /// <summary>
    /// Better-than-wooden arrows the bow leaves for the boss fight: wooden ones are shot first (the ammo
    /// order), and with none of those left, at or under this many better ones the sword fights (a Voodoo
    /// Demon still gets shot).
    /// </summary>
    public int ArrowReserve;

    /// <summary>A target was chosen this tick (in reach of the sword or a clear line for the bow).</summary>
    public bool HasTarget => target != null;
    private Vector2 aim;
    private bool melee, grenade;
    private int grenadeSlot = -1;
    private int tick, preemptRun, cooldownUntil, lastTarget = -1;
    private bool wasPreempting;
    private int runLife, runDealt;

    private struct Engagement
    {
        public int Type, Life, Ticks;
    }

    private readonly Dictionary<int, Engagement> engaged = [];
    private readonly Dictionary<int, int> ignoreUntil = [];

    /// <summary>
    /// Per-tick update before the task runs. Returns true when the fight takes this tick (preempt):
    /// the caller then skips the task and calls <see cref="Fight"/>.
    /// </summary>
    public bool Begin(Player p, TaskExec task)
    {
        tick++;
        Threats.Build(p);
        shotLog.Tick(p);
        if (Road)
        {
            road.Tick();
            NoteRoadHit(p, task);
        }
        Heal(p);
        target = Choose(p);
        if (NoPreempt)
        {
            if (wasPreempting) Log?.Invoke("fight over (no preempts in hell)");
            wasPreempting = false;
            evadeT = -1;
            return false;
        }
        if (Rest(p, task))
        {
            if (!wasPreempting) Log?.Invoke($"rest at {p.statLife}/{p.statLifeMax2}: no heal held, nothing coming");
            wasPreempting = true;
            return true;
        }
        bool pre = Preempt(p, task);
        // Flag hellbat_wr: a Hellbat stops nothing (the WR walks on and throws).
        if (HellbatWr && pre && evadeT < 0 && target != null && Main.npc[target.Npc].type == NPCID.Hellbat) pre = false;
        TrackBats(p, pre);
        // The whole streak, evasive jumps included (an evade that keeps restarting on landing returns before
        // Preempt's own count): 15 s that cost no life and hit nothing give the task 30 s (mfh: 30 min of
        // jumping at a Giant Bat behind the rock). Gaps under 2 s do not end it (pl2c: 40 min of 10-tick fights
        // with a Moth inside the wall, one calm tick apart).
        if (pre)
        {
            calm = 0;
            if (streak++ == 0)
            {
                streakLife = p.statLife;
                streakDealt = MeleeDealt + Dealt.Values.Sum();
            }
            if (streak > 900)
            {
                bool idle = p.statLife >= streakLife && MeleeDealt + Dealt.Values.Sum() == streakDealt;
                streak = 0;
                if (idle)
                {
                    evadeT = -1;
                    preemptRun = 0;
                    cooldownUntil = tick + 1800;
                    pre = false;
                    Log?.Invoke("fight: 15 s of evading with nothing happening, letting the task run for 30 s");
                }
            }
        }
        else if (++calm > 120) streak = 0;
        if (pre != wasPreempting) Log?.Invoke(pre ? $"fight: {Describe(target)} contact {Threats.Contact}{(target == null ? Untargetable(p) : "")}" : "fight over");
        wasPreempting = pre;
        if (pre) PreemptTicks++;
        return pre;
    }

    private int streak, streakLife, streakDealt, calm;
    private int restTicks, restCooldown;

    /// <summary>
    /// Low (under half) with no healing item to drink and nothing coming: stand still on the ground until 85%
    /// (Player.UpdateLifeRegen: standing regenerates 2.5x as fast as walking, up to ~2 life a second after 30 s
    /// unhit). wrn5/f1: a 125-life pilot dug and walked on at 38 life for over a minute in the underground
    /// jungle, and the next Man Eater bite killed it. At most 90 s in a row, then the task gets 30 s.
    /// </summary>
    /// <summary>
    /// Set by a step walking out of danger to rest elsewhere (dungeon_bones' retreat): no stops on the way. Not in the
    /// dungeon either: its spawns come every few seconds (wrn16_s15 k_bones: "rest at 10/100" halfway out, the next
    /// Spike Ball pass killed it).
    /// </summary>
    public bool NoRest;

    /// <summary>Set by the guard while the pilot stands in its box: fights hold still there (no evasive moves).</summary>
    public bool Hold;

    /// <summary>The guard layer runs over this combat layer (job flag "guard"): grenades at worms too.</summary>
    public bool Guarded;

    private bool Rest(Player p, TaskExec task)
    {
        bool want = p.statLife < p.statLifeMax2 * (restTicks > 0 ? 0.85f : 0.5f) && tick >= restCooldown && !NoRest && !p.ZoneDungeon
            && (p.HasBuff(BuffID.PotionSickness) || p.potionDelay > 0 || p.QuickHeal_GetItemToUse() == null)
            && Threats.Contact > 180 && target == null && evadeT < 0
            && Navigator.Grounded(p) && !p.wet && !task.Nav.Committed && !p.HasBuff(BuffID.Poisoned) && !p.onFire && !Rush
            && Collision.HurtTiles(p.position, p.width, p.height, p).type < 0;
        if (!want)
        {
            restTicks = 0;
            return false;
        }
        if (++restTicks > 5400)
        {
            restTicks = 0;
            restCooldown = tick + 1800;
            return false;
        }
        PreemptTicks++;
        return true;
    }

    /// <summary>A heal is due and must be a Lesser (or plain) Healing Potion, used like any item.</summary>
    public bool DrinkLesser;

    /// <summary>Holds and uses the smallest healing potion; done once potion sickness sets in.</summary>
    public void Drink(Player p, Func<int, int> hold)
    {
        if (!DrinkLesser) return;
        if (p.potionDelay > 0 || p.HasBuff(BuffID.PotionSickness))
        {
            DrinkLesser = false;
            Heals++;
            Log?.Invoke($"heal (lesser) at {p.statLife}");
            return;
        }
        if (p.itemAnimation > 0 || !p.ItemTimeIsZero) return;
        int slot = -1;
        for (int i = 0; i < 50 && slot < 0; i++)
            if (p.inventory[i].type is ItemID.LesserHealingPotion or ItemID.HealingPotion) slot = i;
        if (slot < 0)
        {
            DrinkLesser = false;
            return;
        }
        hold(slot);
        p.controlUseItem = p.releaseUseItem;
    }

    /// <summary>
    /// In the underworld, Obsidian Skin kept up when a potion is held (lava immunity: wb0, w_row, 4 of 12 deaths were
    /// lava after a knock or a fall). Drunk on a tick the item channel is free.
    /// </summary>
    public void KeepBuffs(Player p, TaskExec task, Func<int, int> hold)
    {
        if (!p.ZoneUnderworldHeight || p.HasBuff(BuffID.ObsidianSkin) || DrinkLesser || task.UsesItem || task.Nav.ItemBusy
            || p.itemAnimation > 0 || !p.ItemTimeIsZero || p.controlUseItem) return;
        for (int i = 0; i < 50; i++)
            if (p.inventory[i].type == ItemID.ObsidianSkinPotion && p.inventory[i].stack > 0)
            {
                hold(i);
                p.controlUseItem = p.releaseUseItem;
                if (p.releaseUseItem) Log?.Invoke("obsidian skin");
                return;
            }
    }

    private bool Preempt(Player p, TaskExec task)
    {
        if (evadeT >= 0) return true; // an evasive jump runs to its landing
        // Flag road_mpc: a pilot on the move stays on the move (RoadMpc); only 20 ticks at a standstill (a chest, a block
        // being mined, a wall) let a fight start.
        // Work edges keep the stop and fight (v2/v3 without it: hl_dig deaths 16 -> 42-61, hl_row 150 -> 177-180).
        if (Road && RoadMpc.V2 && task.Nav.Walking) return false;
        if (Road && !RoadMpc.V2)
        {
            stillTicks = Math.Abs(p.velocity.X) < 1.2f || task.UsesItem || task.WalkNav.ItemBusy ? stillTicks + 1 : 0;
            if (stillTicks < 20) return false;
        }
        // Under water with half the breath gone the navigator's drown reflex has the controls (wading counts as standing:
        // f7_s55_1 fought a slime 16 rows up while drowning).
        if (p.wet && !p.lavaWet && p.breath <= p.breathMax / 2) return false;
        Navigator nav = task.Nav;
        // Knocked off its feet by the target it is fighting (a hit's knockback, under its immunity): the fight goes on
        // in the air. Ending it there handed the controls back to the task (mining) for the 20 ticks to the next bite,
        // one swing or shot per exchange (f3_s34: five Zombie exchanges of 15 for ~8, at the home shaft).
        if (wasPreempting && !Navigator.Grounded(p) && p.immune && !p.wet && !nav.Committed && target != null && !target.Turret
            && Dist(p, target) < 8f * 16f)
            return true;
        // On the ground only: swimming in place would sink the pilot (water fights stay overlay shots).
        if (!Navigator.Grounded(p) || nav.Committed || tick < cooldownUntil)
            return false;
        bool imminent = Threats.Contact <= Imminent && !(p.immune && p.immuneTime > Threats.Contact + 10);
        // Nothing to hit: stop only for an evasive move that beats holding still, else keep the task going.
        holdStill = task.HoldStill || Hold;
        if (imminent && (target == null || target.Turret))
        {
            if (!FightMpc)
            {
                if (!holdStill) Search(p, p.immune ? p.immuneTime : 0);
                imminent = evadeT >= 0;
            }
        }
        bool engage = false;
        // Guarded: a rooted biter is fought too, from outside its reach (standing still), never from inside it.
        if (Guarded && target != null && target.Turret && target.Npc >= 0 && Main.npc[target.Npc].aiStyle == NPCAIStyleID.ManEater
            && !Guard.InRootReach(p.Center, Main.npc[target.Npc]) && (Math.Abs(p.velocity.X) < 1.2f || task.UsesItem))
            engage = true;
        else if (target != null && !target.Turret)
        {
            bool stationary = Math.Abs(p.velocity.X) < 1.2f || nav.ItemBusy || task.UsesItem;
            engage = stationary && (target.Contact <= Threat.Horizon || Dist(p, target) < 12f * 16f)
                // A Martian Probe is stopped for wherever it is in reach: 500 life, and 4 s after it comes within
                // 22 tiles over the pilot it has flown off and started Martian Madness (NPC.AI aiStyle 80).
                || Main.npc[target.Npc].type == NPCID.MartianProbe;
        }
        if (Rush) engage = false;
        if (Road) engage = engage && target.Contact <= Imminent;
        if (!imminent && !engage)
        {
            preemptRun = 0;
            return false;
        }
        // Never stand off forever: after 15 s of fighting give the task 3 s to move on; when those 15 s
        // cost no life and hit nothing (hostiles crawling on walls out of line, never reaching the
        // pilot), give it 30 s.
        if (preemptRun == 0)
        {
            runLife = p.statLife;
            runDealt = MeleeDealt + Dealt.Values.Sum();
        }
        if (++preemptRun > 900)
        {
            bool idle = p.statLife >= runLife && MeleeDealt + Dealt.Values.Sum() == runDealt;
            preemptRun = 0;
            cooldownUntil = tick + (idle ? 1800 : 180);
            Log?.Invoke(idle ? "fight: 15 s of nothing happening, letting the task run for 30 s" : "fight: 15 s without a break, letting the task run");
            return false;
        }
        return true;
    }

    /// <summary>Preempted tick: evade predicted contact (or hold still), and attack the target.</summary>
    public void Fight(Player p)
    {
        // Over a lava lake (a bridge, a ledge): no dodging, and off the bridge's head first. A hit's knockback is 1-3
        // tiles, so the fight stands on 4 tiles of footing each way (fr_s55_5/3: Hellbats knocked the pilot off the
        // bridge's head toward the hell house, 76 lava deaths in hl_house over 30 fresh runs).
        if (Navigator.OverLava(p))
        {
            int fx = (int)(p.Center.X / 16f), fy = (int)((p.Bottom.Y + 2f) / 16f);
            int left = 0, right = 0;
            while (left < 4 && Navigator.SolidTile(fx - left - 1, fy)) left++;
            while (right < 4 && Navigator.SolidTile(fx + right + 1, fy)) right++;
            if (Navigator.SolidTile(fx, fy) && (left < 4 || right < 4) && left + right > 0)
            {
                bool back = left > right;
                p.controlLeft = back;
                p.controlRight = !back;
            }
            else if (p.velocity.X > 0.3f) p.controlLeft = true;
            else if (p.velocity.X < -0.3f) p.controlRight = true;
            Attack(p);
            return;
        }
        if (FightMpc)
        {
            dodging = road.Fight(p, Threats);
            if (!dodging)
            {
                if (p.velocity.X > 0.3f) p.controlLeft = true;
                else if (p.velocity.X < -0.3f) p.controlRight = true;
            }
        }
        else if (holdStill || !Evade(p))
        {
            if (p.velocity.X > 0.3f) p.controlLeft = true;
            else if (p.velocity.X < -0.3f) p.controlRight = true;
        }
        Attack(p);
    }

    /// <summary>After the task's own controls: shoot on the free item channel.</summary>
    public void Overlay(Player p, TaskExec task)
    {
        if (target == null || p.controlUseItem || p.controlUseTile || task.Nav.ItemBusy || task.UsesItem) return;
        if (p.itemAnimation > 0 && p.selectedItem != Kit.WeaponSlot && p.selectedItem != Kit.BowSlot && p.selectedItem != grenadeSlot) return;
        if (target.Contact > Threat.Horizon && Dist(p, target) > 18f * 16f && !(Guarded && target.Turret)) return; // not coming at us yet
        Attack(p);
    }

    private static float Dist(Player p, Threat t) => Vector2.Distance(p.Center, t.Track[0].Center);

    /// <summary>Life of the pool an NPC's hits drain: worm segments share their head's (realLife).</summary>
    private static int Life(NPC n) => n.realLife >= 0 && Main.npc[n.realLife].active ? Main.npc[n.realLife].life : n.life;

    private static string Describe(Threat t)
    {
        if (t == null) return "-";
        NPC n = Main.npc[t.Npc];
        return $"{Lang.GetNPCNameValue(n.type)}#{t.Npc} {Life(n)}/{n.lifeMax} contact {t.Contact}{(t.Turret ? " turret" : "")}";
    }

    /// <summary>Diagnostics: why the soonest-contact threat is not a target.</summary>
    private string Untargetable(Player p)
    {
        Threat t = null;
        foreach (Threat c in Threats.All)
            if (t == null || c.Contact < t.Contact) t = c;
        if (t == null) return "";
        if (t.Npc < 0) return $" (soonest: projectile {-t.Type})";
        NPC n = Main.npc[t.Npc];
        Vector2 d = (n.Center - p.Center) / 16f;
        return $" (soonest: {Lang.GetNPCNameValue(n.type)}#{t.Npc} at {d.X:F1},{d.Y:F1} canHit {p.CanHit(n)} line {Collision.CanHitLine(p.Center, 1, 1, n.Center, 1, 1)} ignored {ignoreUntil.GetValueOrDefault(t.Npc) > tick} turret {t.Turret})";
    }

    public void NoteHit(NPC n, int damage)
    {
        string name = Lang.GetNPCNameValue(n.type);
        Dealt[name] = Dealt.GetValueOrDefault(name) + damage;
        if (Life(n) <= 0) Kills++;
    }

    /// <summary>
    /// The WR route's hellevator (set by the runner while it runs): heal only below 30% life and only while more than
    /// 5 healing potions are held, so the Wall of Flesh row starts with them (pot2_s34: 10 crafted, 9 drunk on the way down).
    /// </summary>
    public static bool ShaftRules;

    /// <summary>
    /// Route flag hell_rush (set by the runner in the underworld outside the boss fight): an engaged attacker no longer stops a
    /// standing step (only a hit within Imminent ticks does), and no rest stops. The WR's hell leg is ~82 s with 2 hits taken;
    /// sp5's hl_row spent 225-544 s pillaring 14-27 rows, most of it fight preempts by the lava ("15 s of evading").
    /// </summary>
    public static bool Rush;

    /// <summary>
    /// Route flag hell_no_preempt (set by the runner in the underworld outside the boss fight): the step is never stopped for
    /// a fight, an evade or a rest; shots ride along while it moves, healing and the guard's lava/edge veto stay. rh6: the
    /// preempts in hell took 4-9 hits a minute (the WR ~1.5 overall), 48-273 breaks of 1-2 s per 6 runs.
    /// </summary>
    public static bool NoPreempt;

    /// <summary>
    /// Route flag hellbat_wr (set by the runner in the underworld outside the boss fight): Hellbats the WR's way
    /// (docs/kb/wr_runs/hell_house/reference.md on claude/wr-video-research: he keeps walking and laying, an explosive at
    /// anything within ~10 tiles, a Hellbat dead to one Grenade, the hits taken): no stop or evade for a Hellbat, a Grenade at
    /// it from 8+ tiles (gr0 from 5: 10 deaths to its own blasts), thrown between the step's blocks (ThrowNow), the bow without
    /// Grenades. Every Hellbat hit logged with when it was seen, targeted and preempted.
    /// </summary>
    public static bool HellbatWr;

    private readonly Dictionary<int, (int seen, float seenD, int targeted, int preempted, float preD, int throws)> bats = [];
    private bool wasImmune;

    /// <summary>Hellbat bookkeeping and the hit log (HellbatWr or not: the same numbers for the baseline).</summary>
    private void TrackBats(Player p, bool pre)
    {
        foreach (Threat t in Threats.All)
        {
            if (t.Npc < 0 || Main.npc[t.Npc].type != NPCID.Hellbat) continue;
            float d = Dist(p, t) / 16f;
            if (!bats.TryGetValue(t.Npc, out var b) || b.seen == 0) b = (tick, d, 0, 0, 0f, 0);
            if (target == t && b.targeted == 0) b.targeted = tick;
            if (pre && target == t && b.preempted == 0) { b.preempted = tick; b.preD = d; }
            bats[t.Npc] = b;
        }
        bool hit = p.immune && !wasImmune;
        wasImmune = p.immune;
        if (!hit) return;
        foreach (var (id, b) in bats)
        {
            NPC n = Main.npc[id];
            if (!n.active || n.type != NPCID.Hellbat || Vector2.Distance(n.Center, p.Center) > 4f * 16f) continue;
            Log?.Invoke($"hellbat hit: #{id} seen {(tick - b.seen) / 60f:F1} s ago at {b.seenD:F0} tiles, targeted {(b.targeted > 0 ? $"{(tick - b.targeted) / 60f:F1} s ago" : "never")}, "
                + $"preempt {(b.preempted > 0 ? $"{(tick - b.preempted) / 60f:F1} s ago at {b.preD:F0} tiles" : "never")}, throws {b.throws}, pilot {(pre ? "preempting" : "on the step")} life {p.statLife}");
            bats.Remove(id);
            break;
        }
    }

    /// <summary>Flag hellbat_wr: a throw at a Hellbat target now, between the step's own item uses (true: this tick is the throw's).</summary>
    public bool ThrowNow(Player p)
    {
        if (!HellbatWr || target == null || Main.npc[target.Npc].type != NPCID.Hellbat) return false;
        int slot = grenade ? grenadeSlot : melee ? -1 : Kit.BowSlot;
        if (slot < 0) return false;
        if (p.itemAnimation > 0 && p.selectedItem != slot) return false;
        if (bats.TryGetValue(target.Npc, out var b) && p.itemAnimation == 0 && p.releaseUseItem) { b.throws++; bats[target.Npc] = b; }
        Attack(p);
        return true;
    }

    public static bool ShaftMayHeal(Player p)
    {
        int n = 0;
        for (int i = 0; i < 58; i++) if (p.inventory[i].healLife > 0 && p.inventory[i].potion) n += p.inventory[i].stack;
        return p.statLife < p.statLifeMax2 * 0.3f && n > 5;
    }

    /// <summary>Quick heal below 45% life, or below 60% with hostiles around (a 60 s potion sickness follows).</summary>
    private void Heal(Player p)
    {
        if (ShaftRules)
        {
            if (ShaftMayHeal(p) && !p.HasBuff(BuffID.PotionSickness) && p.potionDelay <= 0)
            {
                p.QuickHeal();
                Heals++;
                Log?.Invoke($"heal (shaft) at {p.statLife}");
            }
            return;
        }
        // In the Lihzahrd Temple no sips at 60% that block the next potion for a minute (gw10: one at 285, then
        // the spike pit left 58 and nothing could follow): below 45% only, still a Lesser one while any is held
        // (the Greater ones are for Golem; a death in the temple costs a walk, the hazards it cleared stay cleared).
        if (p.ZoneLihzhardTemple)
        {
            if (p.statLife >= p.statLifeMax2 * 0.45f || p.HasBuff(BuffID.PotionSickness) || p.potionDelay > 0) return;
            if (Kit.Count(p, ItemID.LesserHealingPotion) + Kit.Count(p, ItemID.HealingPotion) > 0) DrinkLesser = true;
            else
            {
                p.QuickHeal();
                Heals++;
            }
            return;
        }
        float frac = Threats.All.Count > 0 ? 0.6f : 0.45f;
        if (p.statLife >= p.statLifeMax2 * frac || p.HasBuff(BuffID.PotionSickness) || p.potionDelay > 0) return;
        // None of those: whatever the game's quick heal would drink (Mushrooms, Bottled Honey from the jungle).
        if (Kit.Count(p, ItemID.LesserHealingPotion) + Kit.Count(p, ItemID.HealingPotion) == 0)
        {
            if (p.QuickHeal_GetItemToUse() == null) return;
            p.QuickHeal();
            Heals++;
            Log?.Invoke($"heal at {p.statLife}");
            return;
        }
        // Greater Healing Potions are kept for boss fights: QuickHeal drinks one whenever 50 life is missing
        // (pl5c: all seven gone digging the Plantera hall, then a Lesser one's sickness in the fight). The
        // caller drinks the small one by hand (DrinkLesser) on a tick the item channel is free.
        // Below 30% a Greater one is worth it (gw5..gw8: the temple's spike pits and Lihzahrds outran 50-life sips).
        if (Kit.Count(p, ItemID.GreaterHealingPotion) > 0 && p.statLife >= p.statLifeMax2 * 0.3f)
        {
            DrinkLesser = true;
            return;
        }
        p.QuickHeal();
        Heals++;
        Log?.Invoke($"heal at {p.statLife}");
    }

    // ---------------------------------------------------------------- targeting

    /// <summary>
    /// Most urgent NPC threat that a shot or swing can reach: soonest predicted contact, then distance.
    /// The sword needs the game's own melee reach test (Player.CanHit); the bow a clear line.
    /// </summary>
    private Threat Choose(Player p)
    {
        Item ranged = p.inventory[Kit.BowSlot];
        bool thrown = Thrown(ranged);
        bool bow = thrown || ranged.useAmmo > 0 && p.ChooseAmmo(ranged) != null;
        bool sword = !p.inventory[Kit.WeaponSlot].IsAir;
        bool spare = thrown || ArrowReserve <= 0 || ArrowsHeld(p, ItemID.WoodenArrow) > 0 || ArrowsHeld(p) > ArrowReserve;
        grenadeSlot = -1;
        for (int i = 0; i < 50 && grenadeSlot < 0; i++)
            if (p.inventory[i].type == ItemID.Grenade && p.inventory[i].stack > 0) grenadeSlot = i;
        // The last explosive held while no Demolitionist lives is his ticket in (NPC.SpawnAllowed_Demolitionist): not thrown
        // (xf_s308_3: g_gate's 5 Grenades thrown at j_chests, "no explosive carried" at x_grenades, he never came).
        if (grenadeSlot >= 0 && !NPC.AnyNPCs(NPCID.Demolitionist))
        {
            int bombs = 0;
            for (int i = 0; i < 58; i++)
                if (!p.inventory[i].IsAir && ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn[p.inventory[i].type]) bombs += p.inventory[i].stack;
            if (bombs <= 1) grenadeSlot = -1;
        }
        if (!bow && !sword && grenadeSlot < 0) return null;
        Vector2 from = p.RotatedRelativePoint(p.MountedCenter);
        HitBox body = HitBox.Of(p.position, p.width, p.height);
        Threat best = null;
        float bestScore = float.MaxValue;
        Vector2 bestAim = default;
        bool bestMelee = false, bestGrenade = false;
        foreach (Threat t in Threats.All)
        {
            if (t.Npc < 0) continue;
            NPC n = Main.npc[t.Npc];
            if (n.dontTakeDamage || ignoreUntil.TryGetValue(t.Npc, out int until) && tick < until) continue;
            float d = Vector2.Distance(n.Center, p.Center);
            // Guarded: a rooted biter from outside its ~30-tile reach, up to 40 tiles.
            if (d > (Guarded && n.aiStyle == NPCAIStyleID.ManEater ? 40f * 16f : Engage) && t.Contact > Threat.Horizon) continue;
            // Sword when the box will be in swing reach within a few ticks (never on turrets), else the bow.
            HitBox soon = t.Track[Math.Min(6, Threat.Horizon)];
            // Swing reach (Player.ItemCheck_GetMeleeHitbox): ~34 px ahead of the center, head to feet.
            bool close = Math.Abs(soon.X - body.X) - soon.HW < 36f && soon.Y + soon.HH > body.Y - 50f && soon.Y - soon.HH < body.Y + 30f;
            bool useSword = sword && close && !t.Turret && p.CanHit(n);
            // sh1: past 20 tiles 44% hit moving; the flight is long enough for the target to go where the track did not.
            bool shot = bow && (spare || n.type == NPCID.VoodooDemon || n.type == NPCID.BurningSphere) && !(ShotSim && d > 20f * 16f && !t.Turret);
            // A Burning Sphere has 1 life: the first thing to reach it kills it, so the arrow (hb0 w_row: the weapon slot's
            // Wooden Boomerang, picked at point blank for its 30/s, hit after the sphere did; 13 of 50 deaths).
            if (n.type == NPCID.BurningSphere && shot) useSword = false;
            // In swing reach the sword only when it out-damages the bow on this target: a Wooden Sword's 4 a swing on
            // a Zombie (6 defense) traded 14 a hit for 11 swings and lost every night at 100 life (wrn5, b0: 7 deaths
            // at the hellevator's top); point-blank arrows or knives do half again as much and push it off.
            Vector2 at = default;
            bool lob = grenadeSlot >= 0 && !t.Turret && Lob(p, from, t, n, out at);
            if (lob) useSword = false;
            else if (useSword && shot && RangedRate(p, n) > MeleeRate(p, n))
            {
                // Point blank, a clear line to its head will do (from a dug pit the line to the center grazes the rim).
                at = Lead(p, from, t);
                Vector2 head = n.Top + new Vector2(0f, 6f);
                if (Collision.CanHitLine(from, 1, 1, head, 1, 1) && !Collision.CanHitLine(from, 1, 1, at, 1, 1)) at = head;
                useSword = !Collision.CanHitLine(from, 1, 1, at, 1, 1) || ShotSim && !ArcClear(p, from, at, t);
            }
            if (lob) { }
            else if (useSword) at = n.Center;
            else if (shot)
            {
                at = Lead(p, from, t);
                if (!Collision.CanHitLine(from, 1, 1, at, 1, 1) || !Collision.CanHitLine(from, 1, 1, n.Center, 1, 1) || ShotSim && !ArcClear(p, from, at, t)) continue;
            }
            else continue;
            // A Fire Imp in line first: it teleports beside the pilot and keeps casting Burning Spheres while it lives
            // (wb0, w_row: spheres 4 of 12 hell deaths, its own hits 1), whatever bat is nearer.
            // Its spheres before the imp itself: each is one arrow, and each that lands is ~27 and On Fire.
            float score = Math.Min(t.Contact, 200) * 8f + d - (n.type == NPCID.MartianProbe ? 5000f : n.type == NPCID.BurningSphere ? 2400f : n.type == NPCID.FireImp ? 1600f : 0f);
            if (score < bestScore)
            {
                bestScore = score;
                best = t;
                bestAim = at;
                bestMelee = useSword;
                bestGrenade = lob;
            }
        }
        if (best == null) return null;
        // Engagement bookkeeping per NPC slot: time spent on it since its life last dropped.
        NPC bn = Main.npc[best.Npc];
        int life = Life(bn);
        if (!engaged.TryGetValue(best.Npc, out Engagement e) || e.Type != bn.type || life < e.Life || life > e.Life + 20)
            e = new Engagement { Type = bn.type, Life = life };
        e.Ticks++;
        engaged[best.Npc] = e;
        if (e.Ticks > 360)
        {
            Log?.Invoke($"fight: ignoring {Describe(best)} (no damage in 6 s)");
            ignoreUntil[best.Npc] = tick + 900;
            engaged.Remove(best.Npc);
            return null;
        }
        if (best.Npc != lastTarget)
            Log?.Invoke($"target {Describe(best)} {(bestGrenade ? "grenade" : bestMelee ? "sword" : "bow")} ({p.inventory[Kit.WeaponSlot].Name} {MeleeRate(p, bn):F0}/s, {p.inventory[Kit.BowSlot].Name} {(bow ? RangedRate(p, bn) : 0f):F0}/s)");
        lastTarget = best.Npc;
        aim = bestAim;
        melee = bestMelee;
        grenade = bestGrenade;
        return best;
    }

    /// <summary>
    /// A thrown weapon that is its own ammo (Throwing Knife, Shuriken, Javelin...): held in the bow's slot and used
    /// like the bow (the game spends one per throw). Not Bones: thrown too, but the dungeon_bones step collects them
    /// for the route's recipes (wrn15 seeds 15/34: the bag's count went down while killing). Not explosives (AI_016,
    /// Grenades): their blast hurts the thrower, so they are lobbed only by <see cref="Lob"/> (sk1_s15: the bought
    /// Grenades in the bow's slot, thrown at slimes point-blank, two deaths to its own blasts on the walk).
    /// </summary>
    public static bool Thrown(Item it) =>
        !it.IsAir && it.type != ItemID.Bone && !ProjectileID.Sets.Explosive[it.shoot] && it.shoot != ProjectileID.Grenade && it.consumable && it.useAmmo == 0 && it.shoot > ProjectileID.None && it.damage > 0 && it.createTile < 0
        && it.CountsAsClass(DamageClass.Ranged);

    /// <summary>Damage per second on this NPC (its defense taken off as the game does, at least 1 a hit).</summary>
    private static float Rate(int damage, int defense, int useTime) => Math.Max(1f, damage - defense * 0.5f) * 60f / Math.Max(1, useTime);

    private static float MeleeRate(Player p, NPC n)
    {
        Item w = p.inventory[Kit.WeaponSlot];
        return Rate(p.GetWeaponDamage(w), n.defense, w.useAnimation);
    }

    private static float RangedRate(Player p, NPC n)
    {
        Item w = p.inventory[Kit.BowSlot];
        Item ammo = Thrown(w) ? null : p.ChooseAmmo(w);
        return Rate(p.GetWeaponDamage(w) + (ammo == null ? 0 : p.GetWeaponDamage(ammo)), n.defense, w.useTime);
    }

    private void Attack(Player p)
    {
        if (target == null) return;
        int slot = grenade ? grenadeSlot : melee ? Kit.WeaponSlot : Kit.BowSlot;
        if (p.itemAnimation > 0 && p.selectedItem != slot) return; // finish the current swing first
        // Flag road_mpc2: a shot only when the plan predicts it hits.
        aimSolved = false;
        // Flag shot_hold: the next shot waits for the last to land: its knockback throws the target off the second's track
        // (fm: 293 of 899 misses on the surface, 229 of 795 in hell, were struck by an earlier shot in flight).
        if (ShotHold && !melee && !grenade && shotLog.InFlight(target.Npc)) return;
        if (Road && RoadMpc.V2 && !melee && !grenade)
        {
            if (p.itemAnimation > 0) return;
            (float speed, float grav, float delay) = Ballistics(p);
            if (!road.Solve(p, target, speed, grav, delay, out Vector2 solved))
            {
                Refused++;
                return;
            }
            aim = solved;
            aimSolved = true;
            NPC tn = Main.npc[target.Npc];
            if (Life(tn) <= road.ShotDamage - tn.defense / 2) road.Doom(target.Npc, (int)(Vector2.Distance(p.Center, tn.Center) / speed) + 2);
        }
        p.selectedItem = slot;
        Navigator.AimWorld(aim);
        // Neither weapon auto-reuses: press on the first free tick after a release.
        bool press = p.itemAnimation == 0 && p.releaseUseItem;
        p.controlUseItem = press;
        if (press)
        {
            if (grenade) Grenades++;
            else if (melee) Swings++;
            else
            {
                Shots++;
                if (Road && RoadMpc.V2 && aimSolved) shotLog.Pressed(p, Main.npc[target.Npc], RoadMpc.SolvedArrow10, RoadMpc.SolvedMeet, RoadMpc.SolvedTick);
                else shotLog.Pressed(p, Main.npc[target.Npc]);
            }
        }
    }

    /// <summary>
    /// A grenade for this target (the WR's dungeon weapon: 60 a blast against ~10 an arrow from a Wooden Bow): when two or
    /// more hostiles will be in the 128 px blast, or the target (30+ life) walks a corridor (a ceiling within 6 tiles over
    /// both). The arc (Grenades.Solve on its predicted track) must stay clear of blocks to it, and the blast clear of the
    /// pilot by a tile: it hurts its thrower (Projectile.BombsHurtPlayers). Never at flyers or under 80 life.
    /// </summary>
    private bool Lob(Player p, Vector2 from, Threat t, NPC n, out Vector2 at)
    {
        at = default;
        float d = Dist(p, t);
        // A miss rolls for the rest of the 3 s fuse and its blast hits the thrower for 50-66 (sk1_s34: 9 of 29 reloads
        // were its own grenades, mostly at Crimeras and Demon Eyes it missed, thrown under 70 life): flyers dodge the
        // arc, and only a pilot that survives one is let throw.
        // Guarded: a worm too (its body is a string of targets that share one life, and a grenade bursts on the first
        // segment it touches: the Bone Serpent's 300 life against a Lead Bow's 11 a second, gq0).
        bool worm = Guarded && n.aiStyle == NPCAIStyleID.Worm;
        // Guarded in the underworld, the WR's way (docs/kb/wr_runs/hell_house/reference.md: a grenade at anything within
        // ~10 tiles, a Hellbat among them, at 120 life and no armor): its slower flyers too (not Hellbats: gr0, 10 deaths to its own grenades, Hellbats 19 -> 27), from 5 tiles and 80 life (a blast of its own is 50-66; wk0/lf0, the
        // WR's kit in hl_house: 1 grenade an attempt against 56 knives, Demon Sickles and Bone Serpents ~50 of the deaths).
        bool hell = Guarded && p.ZoneUnderworldHeight && n.type is NPCID.Demon or NPCID.VoodooDemon or NPCID.FireImp or NPCID.LavaSlime;
        bool bat = HellbatWr && p.ZoneUnderworldHeight && n.type == NPCID.Hellbat;
        if (bat) hell = true;
        if (p.wet || t.Flyer && !worm && !hell) return false;
        // Not in or by the hell house: its walls throw a grenade back at the thrower (wi, w_guide waiting in the house:
        // 3 of 6 deaths on s47_8/9 to its own grenades).
        if (Campaign.HellHouseTask.House is Point hh && p.Center.X / 16f > hh.X - 6 && p.Center.X / 16f < hh.X + 16 && p.Center.Y / 16f > hh.Y - 12 && p.Center.Y / 16f < hh.Y + 4) return false;
        // A Hellbat from 8 tiles at any life (the WR throws at 47 of 120; the own-blast check below stays).
        if (hell ? (!bat && p.statLife < 80) || d < (bat ? 8f : 5f) * 16f : p.statLife < 80 || p.statLife < p.statLifeMax2 * 7 / 10 || d < 7f * 16f) return false;
        if (d > 22f * 16f) return false;
        float speed = p.inventory[grenadeSlot].shootSpeed;
        Vector2 goal = t.Track[0].Center, dir = default;
        int ticks = 0;
        for (int i = 0; i < 2; i++)
        {
            if (!Bosses.EvilDeer.Grenades.Solve(from, goal, speed, 18f, out dir, out ticks) || ticks > 60) return false;
            goal = t.Track[Math.Min(ticks, Threat.Horizon)].Center;
        }
        Vector2 v = dir * speed, pos = from;
        for (int k = 1; k < ticks - 2; k++)
        {
            if (k > 10) v.Y += 0.2f;
            pos += v;
            if (Collision.SolidCollision(pos - new Vector2(7f), 14, 14)) return false;
        }
        Vector2 hit = Bosses.EvilDeer.Grenades.At(from, dir * speed, ticks);
        if (Math.Abs(hit.X - p.Center.X) < 64f + p.width * 0.5f + 16f && Math.Abs(hit.Y - p.Center.Y) < 64f + p.height * 0.5f + 16f) return false;
        int inBlast = 0;
        foreach (Threat o in Threats.All)
        {
            if (o.Npc < 0 || Main.npc[o.Npc].dontTakeDamage) continue;
            HitBox b = o.Track[Math.Min(ticks, Threat.Horizon)];
            if (Math.Abs(b.X - hit.X) < 64f + b.HW && Math.Abs(b.Y - hit.Y) < 64f + b.HH) inBlast++;
        }
        if (inBlast < 2 && !hell && !(Life(n) >= 30 && Low(p.Center) && Low(n.Center))) return false;
        at = from + dir * 160f;
        return true;
    }

    private static bool Low(Vector2 c)
    {
        int x = (int)(c.X / 16f), y = (int)(c.Y / 16f);
        for (int k = 2; k <= 6; k++)
            if (Navigator.SolidTile(x, y - k)) return true;
        return false;
    }

    /// <summary>Projectile speed (px/tick) and arrow gravity for the bow with the ammo it would fire.</summary>
    private static (float speed, float grav, float delay) Ballistics(Player p)
    {
        Item w = p.inventory[Kit.BowSlot];
        float speed = w.shootSpeed;
        int proj = w.shoot;
        Item ammo = p.ChooseAmmo(w);
        if (ammo != null)
        {
            speed += ammo.shootSpeed;
            if (ammo.shoot > 0) proj = ammo.shoot;
        }
        int updates = 1;
        float grav = 0f, delay = 0f;
        if (proj > 0 && ContentSamples.ProjectilesByType.TryGetValue(proj, out Projectile sample))
        {
            updates = 1 + sample.extraUpdates;
            if (sample.aiStyle == ProjAIStyleID.Arrow && sample.arrow)
            {
                grav = 0.1f;
                delay = 15f;
            }
            else if (sample.aiStyle == ProjAIStyleID.ThrownProjectile)
            {
                // Knives and shuriken fly straight for 20 ticks, then fall at 0.4 px/tick^2.
                grav = 0.4f;
                delay = 20f;
            }
        }
        return (speed * updates, grav * updates, delay / updates);
    }

    /// <summary>Route flag shot_sim: a shot is fired only when ArcClear passes.</summary>
    public static bool ShotSim;

    /// <summary>
    /// The shot flown tick by tick with its real box to where it meets the target's track, against the tiles. sh0 (18 runs, 1154
    /// shots): 85% hit, and 109 of the 148 that missed went into a block: a 1 px straight line to the aim point says nothing of an
    /// arrow's arc or its width.
    /// </summary>
    private static bool ArcClear(Player p, Vector2 from, Vector2 aim, Threat t)
    {
        (float speed, float grav, float delay) = Ballistics(p);
        if (speed <= 0.1f) return false;
        Vector2 v = aim - from, pos = from;
        v = v.LengthSquared() > 1f ? Vector2.Normalize(v) * speed : new Vector2(speed, 0f);
        for (int k = 1; k <= Threat.Horizon; k++)
        {
            if (k > delay) v.Y = Math.Min(v.Y + grav, 16f);
            pos += v;
            HitBox b = t.Track[k];
            if (b.HW > 0f && new HitBox(pos.X, pos.Y, 5f, 5f).Overlaps(b)) return true;
            if (Collision.SolidCollision(pos - new Vector2(5f), 10, 10)) return false;
        }
        return false;
    }

    /// <summary>Aim point so an arrow meets the target's predicted track (flight time iterated, drop compensated).</summary>
    private static Vector2 Lead(Player p, Vector2 from, Threat t)
    {
        (float speed, float grav, float delay) = Ballistics(p);
        if (speed <= 0.1f) return t.Track[0].Center;
        Vector2 at = t.Track[0].Center, aimAt = at;
        for (int i = 0; i < 4; i++)
        {
            float ft = Vector2.Distance(from, at) / speed;
            at = t.Track[Math.Clamp((int)MathF.Round(ft), 0, Threat.Horizon)].Center;
            float g = Math.Max(0f, ft - delay);
            aimAt = at - new Vector2(0f, 0.5f * grav * g * g);
        }
        return aimAt;
    }

    // ---------------------------------------------------------------- evasion MPC

    private Policy evadePolicy;
    private PolicyRun evadeRun;
    private int evadeT = -1;
    private bool holdStill;

    private static readonly Policy[] EvadeCandidates = BuildCandidates();

    private static Policy[] BuildCandidates()
    {
        var list = new List<Policy> { new() { Dir = 0, DirTo = 0, CloudDelay = Policy.Never } };
        foreach (sbyte d in new sbyte[] { -1, 1 })
        {
            list.Add(new Policy { Dir = d, DirTo = short.MaxValue, CloudDelay = Policy.Never });
            list.Add(new Policy { Dir = d, DirTo = 12, Brake = true, CloudDelay = Policy.Never });
            list.Add(new Policy { Dir = d, DirTo = 25, Brake = true, CloudDelay = Policy.Never });
            foreach (byte jh in new byte[] { 6, 15 })
            {
                list.Add(new Policy { Dir = d, DirTo = short.MaxValue, JumpHold = jh, CloudDelay = Policy.Never });
                list.Add(new Policy { Dir = d, DirTo = 15, Brake = true, JumpHold = jh, CloudDelay = Policy.Never });
            }
            list.Add(new Policy { Dir = d, DirTo = short.MaxValue, JumpHold = 15, CloudDelay = 0 });
            list.Add(new Policy { Dir = d, DirFrom = 10, DirTo = short.MaxValue, JumpHold = 15, CloudDelay = 0 });
        }
        foreach (byte jh in new byte[] { 6, 15 })
            list.Add(new Policy { Dir = 0, DirTo = 0, JumpHold = jh, CloudDelay = Policy.Never });
        list.Add(new Policy { Dir = 0, DirTo = 0, JumpHold = 15, CloudDelay = 0 });
        return list.ToArray();
    }

    /// <summary>
    /// When a predicted threat would touch the pilot after its immunity runs out, roll the candidate
    /// policies through the kinematic model (the game's collision on the live map) against the threat
    /// tracks and follow the one with the least damage, then the least displacement. A maneuver runs
    /// until it lands (ground moves for 6 ticks), then the search repeats (receding horizon).
    /// Returns false when holding still is fine.
    /// </summary>
    private bool Evade(Player p)
    {
        if (evadeT >= 0)
        {
            bool done = evadeT >= EvadeHorizon || evadeT >= 6 && Navigator.Grounded(p);
            if (!done)
            {
                Apply(p);
                return true;
            }
            evadeT = -1;
        }
        int immune = p.immune ? p.immuneTime : 0;
        if (Threats.Contact > EvadeHorizon || Threats.Contact + 6 < immune || !Navigator.Grounded(p)) return false;
        Search(p, immune);
        if (evadeT < 0) return false;
        Apply(p);
        return true;
    }

    /// <summary>Flag road_mpc, after the task's own controls: RoadMpc's dodge on walking stretches.</summary>
    public void Dodge(Player p, TaskExec task)
    {
        // Flag hot_move: off a hot block whatever the step is doing, 30 life a second and half speed on it (Player.UpdateLifeRegen,
        // burned). ds, 54 hl_row runs: Burning took 1536 life, 860 on Hellstone Brick, 465 of it standing with no walk under way.
        if (HotMove && Math.Abs(p.velocity.X) < 1f && Collision.HurtTiles(p.position, p.width, p.height, null).type >= 0 && road.Fight(p, Threats))
        {
            dodging = true;
            return;
        }
        if (!Road) return;
        roadDir = p.controlRight ? 1 : p.controlLeft ? -1 : 0;
        Item w = p.inventory[Kit.BowSlot];
        road.ShotDamage = p.GetWeaponDamage(w) + (Thrown(w) || p.ChooseAmmo(w) == null ? 0 : p.GetWeaponDamage(p.ChooseAmmo(w)));
        road.UseTime = Math.Max(1, w.useTime);
        dodging = road.Apply(p, task.WalkNav, Threats);
    }

    /// <summary>
    /// Life lost on the road: a real hit (OnHurt told NoteHurt what) by what, where it stood against the way the pilot was going and
    /// on what footing, sorted by RoadMpc.NoteHit; with no hit behind it a debuff's tick, by the buffs on the pilot. Hits no search
    /// covered go to Split by what the pilot was doing.
    /// </summary>
    private void NoteRoadHit(Player p, TaskExec task)
    {
        bool onFire = p.HasBuff(BuffID.OnFire);
        if (onFire && !wasOnFire) fireFrom = tick - hurtTick <= 2 ? hurtWhat : "no hit";
        wasOnFire = onFire;
        if (roadLife > 0 && p.statLife < roadLife)
        {
            int lost = roadLife - p.statLife;
            if (tick - hurtTick > 2 && (onFire || p.HasBuff(BuffID.Burning)))
            {
                Collision.HurtTile hot = Collision.HurtTiles(p.position, p.width, p.height, p);
                string key = p.HasBuff(BuffID.Burning)
                    ? $"burn|{(wasPreempting ? "fight" : task.Nav.Mode)}|{(hot.type >= 0 ? TileID.Search.GetName(hot.type) : "left")}"
                    : "fire|" + fireFrom;
                Split[key] = Split.GetValueOrDefault(key) + lost;
            }
            else if (tick - hurtTick > 2)
            {
                string buffs = "";
                for (int i = 0; i < p.buffType.Length; i++)
                    if (p.buffTime[i] > 0 && Main.debuff[p.buffType[i]]) buffs += (buffs == "" ? "" : "+") + BuffID.Search.GetName(p.buffType[i]);
                string key = "dot|" + (buffs == "" ? "none" : buffs);
                Split[key] = Split.GetValueOrDefault(key) + lost;
            }
            else if (hurtTick != noted)
            {
                noted = hurtTick;
                string side = roadDir == 0 ? "still" : "moving";
                string key = $"{hurtWhat}/{side}/{(dodging ? "dodge" : Navigator.Grounded(p) ? "ground" : "air")}";
                RoadHits[key] = RoadHits.GetValueOrDefault(key) + 1;
                string how = road.NoteHit(hurtWhat);
                if (how == "no_search")
                {
                    string doing = (wasPreempting ? "fight" : task.Nav.Mode) + "|" + hurtWhat;
                    Split[doing] = Split.GetValueOrDefault(doing) + 1;
                }
            }
        }
        roadLife = p.statLife;
    }

    /// <summary>A hit as OnHurt names it.</summary>
    public void NoteHurt(string what) => (hurtTick, hurtWhat) = (tick, what);

    private int hurtTick = -100, noted = -1;
    private bool wasOnFire;
    private string fireFrom = "?";
    private string hurtWhat = "?";
    public readonly SortedDictionary<string, int> Split = [];

    private int roadLife, roadDir;
    public static bool Road, FightMpc, HotMove, ShotHold;
    public readonly SortedDictionary<string, int> RoadHits = [];
    private readonly RoadMpc road = new();
    public int Refused;
    private bool aimSolved;
    private readonly ShotLog shotLog = new();
    public void NoteStruck(Projectile proj, NPC target) => shotLog.Struck(proj, target);
    private bool dodging;
    private int stillTicks;

    private void Apply(Player p)
    {
        Input c = evadeRun.Next(evadeT++, SimState.From(p));
        p.controlLeft = c.Left;
        p.controlRight = c.Right;
        p.controlJump = c.Jump;
    }

    private void Search(Player p, int immune)
    {
        MoveStats m = MoveStats.From(p);
        SimState s0 = SimState.From(p);
        s0.Airborne = false;
        float best = float.MaxValue, stand = float.MaxValue;
        Policy pick = default;
        foreach (Policy pol in EvadeCandidates)
        {
            float score = Score(pol, s0, m, immune);
            if (pol.Dir == 0 && pol.JumpHold == 0) stand = score;
            if (score < best)
            {
                best = score;
                pick = pol;
            }
        }
        // Holding still keeps the aim steady: move only for a real gain.
        if (best >= stand - 1f || best == float.MaxValue)
        {
            evadeT = -1;
            return;
        }
        Evades++;
        if (pick.Dir != evadePolicy.Dir || pick.JumpHold != evadePolicy.JumpHold)
            Log?.Invoke($"evade {pick} score {best:F0} vs stand {stand:F0}");
        evadePolicy = pick;
        evadeRun = new PolicyRun(pick);
        evadeT = 0;
    }

    private float Score(Policy pol, SimState s, MoveStats m, int immune)
    {
        var run = new PolicyRun(pol);
        Vector2 start = s.Pos;
        int vulnerable = immune, hazard = 0;
        float damage = 0f;
        for (int t = 0; t < EvadeHorizon; t++)
        {
            Kinematics.Step(ref s, m, run.Next(t, s));
            if (s.Lava) return float.MaxValue;
            int k = t + 1;
            if (k > vulnerable && Threats.Hits(HitBox.Of(s.Pos, m.Width, m.Height), k, out int dmg))
            {
                // Later contacts are less certain (the threats react to the move).
                damage += dmg * (k < 30 ? 1f : 0.6f);
                vulnerable = k + Immunity;
            }
            if (Collision.HurtTiles(s.Pos, m.Width, m.Height, null).type >= 0) hazard++;
            // A dodge onto a pressure plate fires its trap (f8_s34_2: one step right onto the plate over Explosives).
            if (OnPlate(s.Pos, m.Width, m.Height)) return float.MaxValue;
        }
        int pending = s.Vel.Y != 0f && !s.WasWet ? Math.Max(0, (int)(s.Pos.Y / 16f) - s.FallStart - 25) * 10 : 0;
        float moved = Vector2.Distance(start, s.Pos) / 16f;
        // Off a ledge (a runway's end over the underworld): falling away is never a dodge.
        float dropped = (s.Pos.Y - start.Y) / 16f;
        float drop = dropped > 4f ? 400f + dropped * 20f : 0f;
        return (damage + s.Damage + pending) * 10f + hazard * 15f + moved * 0.5f + (s.WasWet ? 20f : 0f) + (s.Vel.Y != 0f ? 5f : 0f) + drop;
    }

    public static bool OnPlate(Vector2 pos, int w, int h)
    {
        int x0 = (int)(pos.X / 16f), x1 = (int)((pos.X + w - 1) / 16f), y0 = (int)(pos.Y / 16f), y1 = (int)((pos.Y + h + 1) / 16f);
        for (int x = x0; x <= x1; x++)
        for (int y = y0; y <= y1; y++)
            if (WorldGen.InWorld(x, y) && Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.PressurePlates) return true;
        return false;
    }

    private static int ArrowsHeld(Player p, int only = 0)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (p.inventory[i].ammo == AmmoID.Arrow && (only == 0 || p.inventory[i].type == only)) n += p.inventory[i].stack;
        return n;
    }

    public object Detail => new { shots = Shots, swings = Swings, grenades = Grenades, heals = Heals, kills = Kills, evades = Evades, shot_log = shotLog.Stats, road = new { overrides = road.Overrides, searches = road.Searches, ms = Math.Round(road.Ms, 1), max_ms = Math.Round(road.MaxMs, 2), hits = RoadHits, classes = road.HitClass, split = Split, deep = road.DeepSearches, max_sim = road.MaxSimTicks, refused = Refused, error = road.Error }, preempt_ticks = PreemptTicks, dealt = Dealt, melee_dealt = MeleeDealt };
}
