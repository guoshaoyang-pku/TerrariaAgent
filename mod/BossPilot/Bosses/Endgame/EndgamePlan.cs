using System;
using System.Collections.Generic;
using BossPilot.Common;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Bosses.Endgame;

/// <summary>
/// Shared controller for the endgame bosses: every tick it asks the boss for
/// its hazard list (kernel-replica predictors), a goal point and keep-in box,
/// runs the receding-horizon Planner on the broom model, then aims, fires and
/// drinks healing potions. Subclasses supply the boss knowledge.
/// </summary>
public abstract class EndgamePlan : BossPlan
{
    protected readonly Planner Planner = new();
    protected readonly List<Hazard> Hazards = [];
    internal Planner PlannerForLog => Planner;

    /// <summary>Fills <see cref="Hazards"/> for this tick.</summary>
    protected abstract void CollectHazards(Player p, FightContext ctx);

    /// <summary>Sets Planner.Goal / Planner.Box for this tick.</summary>
    protected abstract void ChooseGoal(Player p, FightContext ctx);

    /// <summary>World point to shoot at, or null to hold fire.</summary>
    protected abstract Vector2? AimPoint(Player p, FightContext ctx);

    /// <summary>
    /// Projectile speed of the held weapon in px/tick (weapon + ammo, extra updates included), for
    /// target leading. It used to be the weapon's shootSpeed x2, which ignored the ammo.
    /// </summary>
    protected virtual float ShotSpeed(Player p) => Math.Max(8f, Common.Combat.Ballistics.ShotSpeed(p, p.HeldItem, out _, out _));

    private readonly Vector2[] modelPath = new Vector2[61];

    /// <summary>
    /// Leads a target whose AI replica is a hazard model (EmpressBody): the model is stepped
    /// against the pilot flying on with its last broom input, and the shot meets it on that path.
    /// </summary>
    protected Vector2 LeadModel(Player p, Hazard model, Func<Vector2> center)
    {
        model.Rewind();
        Vector2 pos = p.Center, vel = p.velocity;
        modelPath[0] = center();
        for (int t = 1; t < modelPath.Length; t++)
        {
            BroomModel.Step(ref pos, ref vel, Planner.LastUx, Planner.LastUy);
            model.Step(pos);
            modelPath[t] = center();
        }
        model.Rewind();
        float speed = ShotSpeed(p);
        Vector2 aim = modelPath[0];
        for (int i = 0; i < 3; i++)
            aim = modelPath[(int)Math.Min(Vector2.Distance(p.Center, aim) / speed + 0.5f, modelPath.Length - 1)];
        return aim;
    }

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        // Headless servers never rescan SceneMetrics (the client lighting engine does), so keep
        // the pilot's Zone* flags (Hallow, Dungeon, sky...) current for the scenario's biome.
        if (ctx.Tick % 30 == 1) p.ForceUpdateBiomes();
        Hazards.Clear();
        CollectHazards(p, ctx);
        ChooseGoal(p, ctx);
        if (Detour is Vector2 detour)
        {
            // A tactic's errand (the nurse) overrides the plan's own goal; the hazards still rule.
            Planner.Goal = detour;
            Planner.GoalWeight = 0.05f;
        }
        (int ux, int uy) = Planner.Plan(p.Center, p.velocity, Hazards);

        p.controlLeft = ux < 0;
        p.controlRight = ux > 0;
        p.controlUp = uy < 0;
        p.controlJump = uy < 0 && (p.velocity.Y == 0f || !p.mount.Active);
        p.controlDown = uy > 0;

        Vector2? aim = AimPoint(p, ctx);
        if (aim.HasValue)
        {
            FightContext.Aim(aim.Value);
            Common.Combat.Ballistics.Trigger(p);
        }

        if (p.statLife < p.statLifeMax2 * 0.55f && p.potionDelay <= 0) p.QuickHeal();
        DebugLog.Tick(p, ctx, ux, uy, Planner, Hazards.Count);
        return true;
    }

    /// <summary>Leads a moving target for a straight shot from the pilot.</summary>
    protected Vector2 Lead(Player p, Vector2 target, Vector2 targetVel)
    {
        float speed = ShotSpeed(p);
        float t = Vector2.Distance(p.Center, target) / speed;
        t = Math.Min(t, 40f);
        return target + targetVel * t;
    }

    public override void SpawnBoss(Player p, ScenarioConfig s) => SpawnAbove(p, Entry.NpcId, 12);

    /// <summary>Common healing stack for every tier: potions in the inventory for QuickHeal.</summary>
    protected static void GiveHealing(Player p, bool super)
    {
        Kit.Hotbar(p, 9, super ? ItemID.SuperHealingPotion : ItemID.GreaterHealingPotion, 30);
    }

    protected static NPC FindNpc(int type)
    {
        foreach (NPC n in Main.npc)
            if (n.active && n.type == type) return n;
        return null;
    }
}
