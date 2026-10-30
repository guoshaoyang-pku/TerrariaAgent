using System;
using Terraria;

namespace BossPilot.Common.Movement;

/// <summary>Dash fields of Player that the planners' movement models carry along.</summary>
public struct DashState
{
    /// <summary>Player.dash while a dash runs or cools down, else Player.dashType (0 = none).</summary>
    public int Kind;
    /// <summary>Player.dashTime: the double-tap window (+ right, - left).</summary>
    public int Time;
    /// <summary>Player.dashDelay: -1 dashing, > 0 cooldown, 0 ready.</summary>
    public int Delay;
    /// <summary>Horizontal input of the previous tick (what Player.releaseLeft/releaseRight encode).</summary>
    public int PrevH;
    public bool Mounted;

    public readonly bool Dashing => Delay < 0;
}

/// <summary>
/// Replica of Player.DashMovement / DoCommonDashHandle (1.4.4.9) for the tap dashes: Tabi and Master
/// Ninja Gear (dash 1, 16.9 px/tick), Shield of Cthulhu (dash 2, 14.5) and dash 5 (16.9). A press of
/// a direction that was released last tick opens a 15-tick window; a second press inside it dashes.
/// While dashing, speed above 12 decays x0.992 (x0.985 for the shield), above the run cap x0.96
/// (x0.94); then the cap is set and a 20-tick (30 for the shield) cooldown starts. Runs after
/// HorizontalMovement and JumpMovement, before wings and tile collision. The shield's bonk (bounce,
/// 4 immunity frames) is not modelled: a planned dash into a hitbox still counts as a hit.
/// </summary>
public static class Dash
{
    public static bool Supported(int kind) => kind is 1 or 2 or 5;

    public static float Speed(int kind) => kind == 2 ? 14.5f : 16.9f;

    public static DashState From(Player p) => new()
    {
        Kind = p.dashDelay == 0 ? p.dashType : p.dash,
        Time = p.dashTime,
        Delay = p.dashDelay,
        // release* are written late in Player.Update, so at SetControls they still describe last tick.
        PrevH = !p.releaseRight ? 1 : !p.releaseLeft ? -1 : 0,
        Mounted = p.mount.Active,
    };

    /// <summary>
    /// Horizontal input that triggers a dash toward dir as soon as possible from this state: release a
    /// held direction, press it again; once dashing or cooling down, hold it.
    /// </summary>
    public static int Input(in DashState d, int dir) => d.Delay != 0 || !Supported(d.Kind) ? dir : d.PrevH == dir ? 0 : dir;

    /// <summary>One tick of Player.DashMovement for horizontal input h (velocity in px/tick).</summary>
    public static void Step(ref DashState d, ref float vx, int h, float maxRun, float accRun, bool wallAhead = false)
    {
        int prev = d.PrevH;
        d.PrevH = h;
        if (!Supported(d.Kind)) { d.Time = 0; d.Delay = 0; return; }
        if (d.Delay > 0) { d.Delay--; return; }
        if (d.Delay < 0)
        {
            bool shield = d.Kind == 2;
            float cap = Math.Max(accRun, maxRun);
            if (Math.Abs(vx) > 12f) vx *= shield ? 0.985f : 0.992f;
            else if (Math.Abs(vx) > cap) vx *= shield ? 0.94f : 0.96f;
            else
            {
                d.Delay = shield ? 30 : 20;
                if (vx != 0f) vx = Math.Sign(vx) * cap;
            }
            return;
        }
        if (d.Mounted) return;
        if (d.Time > 0) d.Time--;
        if (d.Time < 0) d.Time++;
        int dir = 0;
        if (h > 0 && prev <= 0)
        {
            if (d.Time > 0) dir = 1;
            else d.Time = 15;
        }
        else if (h < 0 && prev >= 0)
        {
            if (d.Time < 0) dir = -1;
            else d.Time = -15;
        }
        if (dir == 0) return;
        d.Time = 0;
        d.Delay = -1;
        vx = Speed(d.Kind) * dir * (wallAhead ? 0.5f : 1f);
    }
}
