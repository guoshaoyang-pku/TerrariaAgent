using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using BossPilot.Common.Combat;
using BossPilot.Common.Movement;

namespace BossPilot.Common.Tactics;

/// <summary>Scenario "tactic" axis: wraps a boss plan in a boss-agnostic way of fighting.</summary>
public static class TacticCatalog
{
    /// <summary>Wraps the plan in a tactic; "a+b" stacks them, b outermost (cart_gun+nurse: a nurse for the cart gunner).</summary>
    public static BossPlan Wrap(string tactic, BossPlan plan)
    {
        if (tactic != null && tactic.Contains('+'))
        {
            foreach (string t in tactic.Split('+')) plan = Wrap(t, plan);
            return plan;
        }
        return One(tactic, plan);
    }

    private static BossPlan One(string tactic, BossPlan plan) => tactic switch
    {
        "" or null => plan,
        "joust" when plan != null => new CartJoust(plan, 16, "CartJoust"),
        // 13 tiles between bumpers: the cart bounces in place at full speed, so the lance keeps its
        // x1.77 while the pilot stays within ~100 px and lets the boss come onto it. Shorter loses
        // speed: each bounce spends ticks over the bumper's railless sub-columns, where the kernel
        // brakes a cart by 0.2/tick (onWrongGround), and the rail must give that back at 0.04/tick.
        "joust_pin" when plan != null => new CartJoust(plan, 6, "CartJoustPin"),
        "cart_gun" when plan != null => new CartGun(plan, 40),
        // The arena's whole floor (191 wide): fewer turns for a chaser faster than a run to catch up at (Moon Lord's core).
        "cart_gun_long" when plan != null => new CartGun(plan, 90),
        "nurse" when plan != null => new NurseCall(plan),
        // The Destroyer's runner kill (DynamiteShaft): Dynamite onto a Cobalt pad 65 tiles under a sky
        // perch, then the real summon, which can only put the worm on the pad (11/12 kills, 0 hits).
        "dynamite" when plan != null => new DynamiteShaft(plan, 10, perch: 110, preThrow: 300, spawnDx: -1, pad: 65),
        // The WR's look-alike: a shaft under an 18-tile perch; the summon usually lands 70-140 tiles away.
        // The Wall of Flesh's runner kill: lit Dynamite left on the hellbridge for the wall to walk into.
        "dynamite_wall" when plan != null => new DynamiteWall(plan),
        // Sweep form: dynamite_wall:l<dirt row length in tiles>:b<tiles of row behind the start>.
        _ when plan != null && tactic.StartsWith("dynamite_wall:") => DynamiteWall.Parse(tactic, plan),
        "dynamite_shaft" when plan != null => new DynamiteShaft(plan, 10),
        "dynamite_late" when plan != null => new DynamiteShaft(plan, 10, preThrow: 1),
        "dynamite_deep" when plan != null => new DynamiteShaft(plan, 60),
        // Sweep form: dynamite:d<depth>:h<perch>:p<preThrow ticks>:s<spawn tiles to the side>.
        _ when plan != null && tactic.StartsWith("dynamite:") => DynamiteShaft.Parse(tactic, plan),
        // Skeletron's own options ("sk:count1,walk,hybrid,grenades"), read by the plan from the scenario (Skeletron.Begin).
        _ when plan != null && tactic.StartsWith("sk:") => plan,
        _ => throw new ArgumentException($"unknown tactic '{tactic}' for {plan?.Boss ?? "a plan-less boss"}"),
    };
}

/// <summary>
/// Minecart joust: a shuttle track (Cart.LayShuttle) through the pilot's site, a minecart and a
/// jousting lance. The cart runs up to its top speed (13 px/tick, lance x1.77; 20 and x2.67 with
/// the Upgrade Kit) and then bounces between the bumpers on its own; the pilot only holds the lance
/// on the plan's focus part (else the nearest damageable boss part) and re-arms it after every hit.
/// Nothing dodges, so it pays where the arena keeps the boss's body off the track while the lance
/// still reaches it: Plantera's "void" arena pins her at her hook leash right over the shuttle
/// (Master 12/12 in 22-32 s); elsewhere it trades about a hit a second for the lance's damage
/// (docs/master_mode.md, sections 10-11). The wrapped plan keeps its arena, spawn and kit, re-fitted
/// for melee in a cart (GrantLoadout).
/// </summary>
public sealed class CartJoust : BossPlan
{
    public readonly BossPlan Inner;
    /// <summary>Tiles of track either side of the site.</summary>
    private readonly int halfLength;
    private readonly string name;

    public CartJoust(BossPlan inner, int halfLength, string name)
    {
        Inner = inner;
        this.halfLength = halfLength;
        this.name = name;
    }

    public override string Boss => Inner.Boss;
    public override string Name => $"{name}({Inner.Name})";

    private int x0, x1;

    /// <summary>Ranged/magic armor piece -> the melee piece from the same bars.</summary>
    private static readonly Dictionary<int, int> MeleePiece = new()
    {
        [ItemID.HallowedHelmet] = ItemID.HallowedMask, [ItemID.HallowedHeadgear] = ItemID.HallowedMask,
        [ItemID.AdamantiteMask] = ItemID.AdamantiteHelmet, [ItemID.AdamantiteHeadgear] = ItemID.AdamantiteHelmet,
        [ItemID.TitaniumHelmet] = ItemID.TitaniumMask, [ItemID.TitaniumHeadgear] = ItemID.TitaniumMask,
        [ItemID.ShroomiteMask] = ItemID.ChlorophyteMask, [ItemID.ShroomiteHelmet] = ItemID.ChlorophyteMask, [ItemID.ShroomiteHeadgear] = ItemID.ChlorophyteMask,
        [ItemID.ShroomiteBreastplate] = ItemID.ChlorophytePlateMail, [ItemID.ShroomiteLeggings] = ItemID.ChlorophyteGreaves,
    };

    public override Point ArenaSite(ScenarioConfig s) => Inner.ArenaSite(s);

    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        Inner.DecorateArena(site, s);
        x0 = site.X - halfLength;
        x1 = site.X + halfLength;
        Cart.LayShuttle(x0, x1, site.Y - 1);
        JoustLog.Line($"shuttle {x0}..{x1} row {site.Y - 1}");
    }

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Inner.GrantLoadout(p, s);
        // Hallowed Jousting Lance (12 Hallowed Bars) once a mechanical boss is down, else the Zoologist's.
        p.inventory[0].SetDefaults(NPC.downedMechBossAny ? ItemID.HallowJoustingLance : ItemID.JoustingLance);
        p.selectedItem = 0;
        p.miscEquips[2].SetDefaults(ItemID.Minecart);
        // Minecart Upgrade Kit: one part from each mechanical boss's treasure bag (Expert and up),
        // so it is there for every boss after the mechs: carts run 20 px/tick (lance x2.67) at 0.1
        // acceleration and fire lasers (Mount.CastSuperCartLaser). Set every attempt: it is a flag
        // on the player, not an item, and would otherwise carry over between scenarios.
        p.unlockedSuperCart = Main.expertMode && NPC.downedMechBoss1 && NPC.downedMechBoss2 && NPC.downedMechBoss3;
        p.enabledSuperCart = true;
        // The plans' kits are for a gunner who moves under their own power. The armor becomes the melee pieces of
        // the same bars (far more defense: Hallowed Mask 24 vs Helmet 11; Shroomite as the
        // Chlorophyte it is made from); a cart disables wings, so they become a Cross Necklace
        // (Mimic), whose doubled immunity after a hit is the lance's window (it is out again two
        // ticks later); the class emblem becomes the Warrior Emblem (both drop from the Wall of Flesh).
        for (int i = 0; i < 3; i++)
            if (MeleePiece.TryGetValue(p.armor[i].type, out int melee)) p.armor[i].SetDefaults(melee);
        bool necklace = false;
        for (int i = 3; i <= 9; i++) necklace |= p.armor[i].type is ItemID.CrossNecklace or ItemID.StarVeil;
        for (int i = 3; i <= 9; i++)
        {
            Item a = p.armor[i];
            if (a.type is ItemID.RangerEmblem or ItemID.SorcererEmblem or ItemID.SummonerEmblem) a.SetDefaults(ItemID.WarriorEmblem);
            else if (!necklace && a.wingSlot > 0)
            {
                a.SetDefaults(ItemID.CrossNecklace);
                necklace = true;
            }
        }
    }

    public override void SpawnBoss(Player p, ScenarioConfig s) => Inner.SpawnBoss(p, s);

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        Cart.Ride(p, (x0 + x1) * 8f);
        NPC target = Inner.Focus(p) ?? Target(p);
        // No speed, no damage (x0.1 standing): the lance waits for the cart.
        if (target != null && Cart.Riding(p)) Lance.Hold(p, target);
        if (p.statLife < p.statLifeMax2 / 2 && p.potionDelay == 0) p.QuickHeal();
        if (ctx.Tick % 60 == 0)
            JoustLog.Line($"t={ctx.Tick} p=({p.Center.X / 16:F1},{p.Center.Y / 16:F1}) v=({p.velocity.X:F1},{p.velocity.Y:F1}) cart={Cart.Riding(p)} lance={Lance.Out(p) != null} " +
                (target != null ? $"target {target.type} ({target.Center.X / 16:F1},{target.Center.Y / 16:F1}) life {target.life}" : "no target"));
        return true;
    }

    /// <summary>Nearest damageable boss-flagged NPC, else the nearest damageable large part.</summary>
    internal static NPC Target(Player p)
    {
        NPC best = null;
        float bestD = float.MaxValue;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || n.friendly || n.dontTakeDamage || n.lifeMax < 1000) continue;
            float d = Vector2.DistanceSquared(n.Center, p.Center) * (n.boss ? 1f : 4f);
            if (d < bestD) { bestD = d; best = n; }
        }
        return best;
    }
}

/// <summary>Logs every lance hit of a joust (damage against the kernel's speed factor).</summary>
public sealed class JoustHitLog : GlobalNPC
{
    public override void OnHitByProjectile(NPC npc, Projectile projectile, NPC.HitInfo hit, int damageDone)
    {
        if (!Lance.IsProjectile(projectile.type) || TrialRunner.Instance.Plan is not CartJoust) return;
        Player p = Main.player[projectile.owner];
        JoustLog.Line($"  hit t={TrialRunner.Instance.FightTicks} {npc.type} {damageDone} (src {hit.SourceDamage}, crit {hit.Crit}) |v|={p.velocity.Length():F1} x{Lance.Multiplier(p.velocity):F2} life {npc.life}");
    }
}

/// <summary>Logs what hit the pilot during a joust.</summary>
public sealed class JoustHurtLog : ModPlayer
{
    public override void OnHurt(Player.HurtInfo info)
    {
        if (global::BossPilot.Common.Headless.KernelFork.Active) return;
        if (Player.whoAmI != Main.myPlayer || TrialRunner.Instance.Plan is not CartJoust || TrialRunner.Instance.Current != TrialRunner.Phase.Fighting) return;
        var src = info.DamageSource;
        string what = src.SourceNPCIndex >= 0 ? $"npc {Main.npc[src.SourceNPCIndex].type}" :
            src.SourceProjectileType > 0 ? $"proj {src.SourceProjectileType}" : $"other {src.SourceOtherIndex}";
        JoustLog.Line($"  hurt t={TrialRunner.Instance.FightTicks} {info.Damage} by {what} p=({Player.Center.X / 16:F1},{Player.Center.Y / 16:F1}) v=({Player.velocity.X:F1},{Player.velocity.Y:F1}) cart={Cart.Riding(Player)}");
    }
}

/// <summary>Per-scenario joust notes in the headless out dir.</summary>
public static class JoustLog
{
    private static StreamWriter w;
    private static string scenario;

    public static void Line(string s)
    {
        if (global::BossPilot.Common.Headless.KernelFork.Active) return;
        string dir = Headless.HeadlessSim.OutDir;
        if (dir == null) return;
        string sc = TrialRunner.Instance.Scenario?.Name ?? "none";
        if (w == null || sc != scenario)
        {
            w?.Dispose();
            scenario = sc;
            w = new StreamWriter(Path.Combine(dir, $"joust_{sc}.log"), append: true) { AutoFlush = true };
        }
        w.WriteLine(s);
    }
}
