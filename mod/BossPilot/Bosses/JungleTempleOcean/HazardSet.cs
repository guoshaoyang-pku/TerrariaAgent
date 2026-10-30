using System;
using System.Collections.Generic;
using BossPilot.Bosses.Endgame;
using Microsoft.Xna.Framework;

namespace BossPilot.Bosses.JungleTempleOcean;

/// <summary>
/// Endgame hazards stepped together as one planner threat: some ride on another one stepped before them in
/// the same tick (Moon Lord's hands, head and their shots on the core's MoonFrame), so they cannot be separate
/// threats each stepped through the whole horizon on its own. Shapes per tick, tested exactly; Boxes hold
/// their bounds.
/// </summary>
public sealed class HazardSet : Threat
{
    public readonly List<Hazard> Hazards = [];
    private readonly List<Shape>[] shapes = new List<Shape>[Planner.H];
    private bool reactive;

    public HazardSet()
    {
        for (int k = 0; k < Planner.H; k++) shapes[k] = [];
    }

    public override bool Reactive => reactive;

    /// <summary>Call after filling Hazards.</summary>
    public void Seal()
    {
        reactive = false;
        foreach (Hazard h in Hazards) reactive |= h.Reactive;
    }

    public override void Predict(Vector2[] centers)
    {
        foreach (Hazard h in Hazards) h.Rewind();
        for (int k = 0; k < Planner.H; k++)
        {
            List<Shape> sk = shapes[k];
            sk.Clear();
            Vector2 at = centers != null ? centers[k] : Vector2.Zero;
            foreach (Hazard h in Hazards) h.Step(at);
            foreach (Hazard h in Hazards)
                if (!h.Dead) h.Emit(sk);
            Boxes[k] = Bounds(sk);
        }
    }

    private static Box Bounds(List<Shape> sk)
    {
        if (sk.Count == 0) return Box.None;
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        foreach (Shape sh in sk)
        {
            Vector2 lo, hi;
            if (sh.IsSegment)
            {
                lo = Vector2.Min(sh.A, sh.B) - new Vector2(sh.R);
                hi = Vector2.Max(sh.A, sh.B) + new Vector2(sh.R);
            }
            else
            {
                lo = sh.A - sh.B;
                hi = sh.A + sh.B;
            }
            x0 = Math.Min(x0, lo.X); y0 = Math.Min(y0, lo.Y); x1 = Math.Max(x1, hi.X); y1 = Math.Max(y1, hi.Y);
        }
        return new Box(x0, y0, x1, y1);
    }

    public override float Gap(int k, in Box pilot)
    {
        Vector2 c = pilot.Center, h = new((pilot.X1 - pilot.X0) * 0.5f, (pilot.Y1 - pilot.Y0) * 0.5f);
        float best = float.MaxValue;
        foreach (Shape sh in shapes[k]) best = Math.Min(best, sh.Clearance(c, h));
        return best;
    }
}
