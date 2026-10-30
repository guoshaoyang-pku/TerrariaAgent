using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Common.Movement;

/// <summary>
/// The flying minecart (1.4.4.9): a cart that runs onto an upward ramp end leaves the rails at 45
/// degrees and flies ballistically. Stepped with the kernel's own rules and collision:
/// - Minecart.TrackCollision at a ramp end (track frame 16 going right, 17 going left; frames 18/19
///   launch downward) sets velocity to (vx, -0.707 |vx|) and Flag_UsedRamp; Player.Update then gives
///   cartRampTime = |vx| / RunSpeed * 20 ticks without gravity. At 13 px/tick that is 20 ticks of
///   straight 45-degree climb (11.5 tiles), then a ballistic arc another 6.6 tiles up.
/// - In the air a cart cannot accelerate (HorizontalMovement only while velocity.Y == 0) and at 1
///   px/tick or more it keeps its speed: the arc is fixed at the ramp. Gravity 0.4, max fall 10.
/// - A held Umbrella caps the fall at 2 px/tick after the move (ItemCheck runs after collision, so the
///   cart sinks 2.4 px a tick) and keeps resetting fallStart (no fall damage).
/// - Water: gravity 0.2, max fall 5, and the cart moves half its velocity (Player.Update scales the
///   velocity by 0.5 around TrackCollision, then WaterCollision moves half of it). No fall damage.
/// - Landing on track keeps vx and costs no fall damage (Player.Update skips it when
///   mount.Cart && Minecart.OnTrack): a relay pad catches the cart at full speed, and a ramp at its
///   far end launches it again. Landing anywhere else is onWrongGround: 0.2 px/tick slowdown, a
///   fresh direction press dismounts, and fall damage (rows - 25) * 10 where the rows count from
///   where the cart left the rails (fallStart is not raised during the climb), not from the apex.
/// - Tile collision ignores platforms (carts fall through them); a solid side stops vx, which is how
///   a floating island or a hill catches a flight.
/// </summary>
public static class CartFlight
{
    public const short RampUpRight = 16, RampUpLeft = 17;
    /// <summary>The mounted hitbox: 20 x (42 + the cart's heightBoost 10).</summary>
    public const int Height = 52;
    /// <summary>
    /// Where the cart is on its first tick off an upward ramp end, relative to the end tile's top-left
    /// corner going right (cart_lab, 13 px/tick: x 3..14 px with the sub-step phase, y always -48).
    /// </summary>
    public const float LaunchDx = 8.6f, LaunchDy = -48f;

    /// <summary>The state right after a launch off the ramp end at tile e, at speed v in direction dir.</summary>
    public static State Launch(Point e, int dir, float v, float runSpeed = 13f) => new()
    {
        Pos = new Vector2(dir > 0 ? e.X * 16 + LaunchDx : e.X * 16 + 16 - LaunchDx - 20, e.Y * 16 + LaunchDy),
        Vel = new Vector2(dir * v, -LaunchSlope * v),
        RampTime = (int)(v / runSpeed * 20f),
    };

    /// <summary>Speed after accelerating from rest along n track tiles (0.04 px/tick per tick, capped at the run speed).</summary>
    public static float RunUpSpeed(int tiles, float runSpeed = 13f, float acc = 0.04f) => Math.Min(runSpeed, (float)Math.Sqrt(2 * acc * 16 * tiles));
    public const float Gravity = 0.4f, MaxFall = 10f, UmbrellaFall = 2f, LaunchSlope = 0.70710677f, WetGravity = 0.2f, WetMaxFall = 5f;

    public struct State
    {
        public Vector2 Pos, Vel, LastBoost;
        public int RampTime;
        public bool OnTrack;

        public static State From(Player p) => new()
        {
            Pos = p.position, Vel = p.velocity, LastBoost = p.lastBoost, RampTime = p.cartRampTime, OnTrack = p.onTrack,
        };
    }

    public enum End { Flying, Track, Ground, Wall, Water }

    /// <summary>What a flight did: where it ended, how, after how long, and its highest point.</summary>
    public struct Outcome
    {
        public End End;
        public int Ticks;
        public Vector2 At;
        public float ApexY, FallTiles, LeftY;
        public List<Vector2> Path;

        public int Damage => End == End.Ground && FallTiles > 25f ? (int)(FallTiles - 25f) * 10 : 0;
        public override string ToString() => $"{End} after {Ticks} t at {At / 16f} apex row {ApexY / 16f:F1} fall {FallTiles:F0} rows";
    }

    /// <summary>
    /// One tick of a mounted cart, in Player.Update order: HorizontalMovement (no input in the air),
    /// gravity unless the ramp timer runs, the umbrella cap, then TrackCollision and tile collision.
    /// Returns the TrackCollision flags (bit 0 on track, bit 2 used a ramp).
    /// </summary>
    public static BitsByte Step(Player p, ref State s, int dir, bool umbrella, float runSpeed, float acc, int h = Height)
    {
        int w = p.width;
        bool grounded = s.Vel.Y == 0f, wet = Collision.WetCollision(s.Pos, w, h);
        float slow = s.OnTrack ? acc : 0.2f;
        Cart.Horizontal(ref s.Vel.X, dir, grounded, runSpeed, acc, slow);
        if (s.RampTime > 0) s.RampTime--;
        else s.Vel.Y += wet ? WetGravity : Gravity;
        float maxFall = wet ? WetMaxFall : MaxFall;
        if (s.Vel.Y > maxFall) s.Vel.Y = maxFall;
        float k = wet ? 0.5f : 1f;
        Vector2 vel = s.Vel * k;
        // The cart's own delegates (landing sound, sparks), so a pilot on foot can plan a flight too.
        BitsByte r = Minecart.TrackCollision(p, ref s.Pos, ref vel, ref s.LastBoost, w, h, false, false, p.fallStart2, false, Mount.mounts[MountID.Minecart].delegations);
        vel /= k;
        s.OnTrack = r[0];
        if (r[2]) s.RampTime = (int)(Math.Abs(vel.X) / runSpeed * 20f);
        Vector2 v = Collision.TileCollision(s.Pos, vel, w, h, true, true, (int)p.gravDir);
        s.Pos += v * k;
        s.Vel = v;
        if (umbrella && s.Vel.Y > UmbrellaFall) s.Vel.Y = UmbrellaFall;
        return r;
    }

    /// <summary>
    /// Flies a launched cart (no input) until it lands on track, lands elsewhere, hits a wall or the
    /// tick budget runs out. The path holds the top-left position after every tick.
    /// </summary>
    public static Outcome Fly(Player p, State s, int maxTicks, bool umbrella, bool keepPath = true, float runSpeed = 0f, float acc = 0f) =>
        Fly(p, s, maxTicks, umbrella ? int.MaxValue : 0, keepPath, runSpeed, acc);

    /// <summary>
    /// The same, holding the umbrella for the first `umbrellaTicks` ticks and then letting go: a
    /// glide that drops onto chosen ground instead of sailing into the next hillside.
    /// </summary>
    public static Outcome Fly(Player p, State s, int maxTicks, int umbrellaTicks, bool keepPath, float runSpeed, float acc)
    {
        // The mounted cart's own stats; a pilot on foot plans with the cart it will mount.
        if (runSpeed <= 0f) runSpeed = Cart.Riding(p) ? p.mount.RunSpeed : 13f;
        if (acc <= 0f) acc = Cart.Riding(p) ? p.mount.Acceleration : 0.04f;
        var o = new Outcome { ApexY = s.Pos.Y, LeftY = s.Pos.Y, Path = keepPath ? new List<Vector2>(maxTicks) : null };
        bool left = !s.OnTrack;
        for (int t = 1; t <= maxTicks; t++)
        {
            float vx = s.Vel.X;
            if (!left) o.LeftY = s.Pos.Y;
            bool umbrella = t <= umbrellaTicks;
            // Letting go of the umbrella resets nothing: fall damage counts from the last tick it was held.
            if (umbrella) o.LeftY = s.Pos.Y;
            Step(p, ref s, 0, umbrella, runSpeed, acc);
            o.Path?.Add(s.Pos);
            if (s.Pos.Y < o.ApexY) o.ApexY = s.Pos.Y;
            if (!s.OnTrack) left = true;
            o.Ticks = t;
            o.At = s.Pos;
            if (left && s.OnTrack) { o.End = End.Track; return o; }
            if (Collision.WetCollision(s.Pos, p.width, Height)) { o.End = End.Water; return o; }
            if (Math.Abs(s.Vel.X) < Math.Abs(vx) - 0.5f && !s.OnTrack) { o.End = End.Wall; break; }
            if (left && s.Vel.Y == 0f && !s.OnTrack) { o.End = End.Ground; break; }
        }
        if (o.Ticks == maxTicks && o.End == End.Flying) return o;
        o.FallTiles = (int)(o.At.Y / 16f) - (int)(o.LeftY / 16f);
        return o;
    }

    /// <summary>Range and timing of a level flight off a ramp at speed v (no obstacles): ticks until the cart is back at launch height.</summary>
    public static (int ticks, float tiles, float apexTiles) LevelArc(float v, float runSpeed = 13f)
    {
        float vy = -LaunchSlope * Math.Abs(v), y = 0f, apex = 0f;  // dry, no umbrella
        int ramp = (int)(Math.Abs(v) / runSpeed * 20f), t = 0;
        while (t < 2000)
        {
            t++;
            if (ramp > 0) ramp--;
            else vy = Math.Min(vy + Gravity, MaxFall);
            y += vy;
            apex = Math.Min(apex, y);
            if (y >= 0f) break;
        }
        return (t, Math.Abs(v) * t / 16f, -apex / 16f);
    }
}
