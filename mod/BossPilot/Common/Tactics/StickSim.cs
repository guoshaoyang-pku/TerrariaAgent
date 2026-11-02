using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace BossPilot.Common.Tactics;

/// <summary>
/// Where a thrown Dynamite stick (projectile 29, 10 x 10) goes off, stepped with the kernel's rules
/// (Projectile.AI_016, HandleMovement): straight for its first 5 ticks, then 0.2 px/tick of gravity;
/// on the ground x speed x0.97 x0.99 per tick; a wall or a landing faster than 0.7 bounces it back
/// at 0.4 x 0.8 of the speed; platforms do not stop it; in water it moves half its velocity. The
/// item throws it from the thrower's center at 4 px/tick toward the cursor, and it explodes on its
/// ~297th tick. The world's tiles are taken as they are now: blasts before then only remove tiles,
/// so a stick goes off at or below where this says.
/// </summary>
public static class StickSim
{
    public const int Fuse = 297, Size = 10;
    public const float Speed = 4f;

    public struct Result
    {
        public Vector2 At;
        public bool Wet;
    }

    /// <summary>The stick's center on its blast tick (or after `ticks`), thrown from `from` at `angle`.</summary>
    public static Result Throw(Vector2 from, float angle, int ticks = Fuse, bool slopes = false) =>
        Run(from, new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * Speed, ticks, slopes: slopes);

    /// <summary>
    /// A stick from `center` at `v`; `flying` for one already past its first 5 straight ticks. `slopes`: the kernel's
    /// Collision.SlopeCollision after the tile collision (Projectile.HandleMovement, every non-pet projectile), which
    /// slides a stick down sloped tiles: without it sticks on the dungeon's grass slope came to rest 5-10 tiles off
    /// the prediction (om2). Off by default: the Wall of Flesh's flat bridge keeps its tested numbers.
    /// </summary>
    public static Result Run(Vector2 center, Vector2 v, int ticks, bool flying = false, bool slopes = false)
    {
        Vector2 pos = center - new Vector2(Size / 2f);
        bool wet = false;
        for (int t = 1; t <= ticks; t++)
        {
            if (flying || t > 5)
            {
                if (v.Y == 0f && v.X != 0f)
                {
                    v.X *= 0.97f * 0.99f;
                    if (Math.Abs(v.X) < 0.01f) v.X = 0f;
                }
                v.Y += 0.2f;
            }
            Vector2 last = v;
            Vector2 c = Collision.TileCollision(pos, v, Size, Size, true, true);
            if (slopes)
            {
                Vector4 sc = Collision.SlopeCollision(pos, c, Size, Size, 0f, fall: true);
                pos = new Vector2(sc.X, sc.Y);
                c = new Vector2(sc.Z, sc.W);
            }
            wet = Collision.WetCollision(pos, Size, Size);
            pos += wet ? c * 0.5f : c;
            v = c;
            if (v.X != last.X) v.X = -last.X * 0.32f;
            if (v.Y != last.Y && last.Y > 0.7f) v.Y = -last.Y * 0.32f;
            if (pos.Y > (Main.maxTilesY - 20) * 16) break;
        }
        return new Result { At = pos + new Vector2(Size / 2f), Wet = wet };
    }

    /// <summary>Cursor point that throws from `from` at `angle` (the item aims along from -> cursor).</summary>
    public static Vector2 AimPoint(Vector2 from, float angle) => from + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 160f;

    /// <summary>Whether a blast at `at` (its 250 x 250 px box) reaches a player hitbox.</summary>
    public static bool Hurts(Vector2 at, Rectangle player) =>
        new Rectangle((int)at.X - 125, (int)at.Y - 125, 250, 250).Intersects(player);
}
