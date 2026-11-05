using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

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
    public static Result Throw(Vector2 from, float angle, int ticks = Fuse, bool slopes = false, System.Collections.Generic.IReadOnlyList<(int tick, Vector2 at)> blasts = null) =>
        Run(from, new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * Speed, ticks, slopes: slopes, blasts: blasts);

    /// <summary>
    /// The tiles a stick's blast at `at` (its center) destroys (Projectile.Kill, type 29): the 200 x 200 box is for the dust, the projectile goes
    /// back to 10 x 10 about its center before ExplodeTiles takes its `position`, so the circle (radius 7 tiles) sits on the stick, 5 px up and
    /// left (shaft_feed: sticks sink ~6 rows a blast; the circle 100 px off would leave the floor under them). Dungeon bricks, chests and
    /// Projectile.CanExplodeTile's list survive. They are cleared in the world for the length of a simulation and restored by Restore.
    /// </summary>
    public static void Crater(Vector2 at, System.Collections.Generic.List<Point> undo)
    {
        Vector2 c = at - new Vector2(5f);
        int i0 = Math.Max(0, (int)(c.X / 16f - 7)), i1 = Math.Min(Main.maxTilesX - 1, (int)(c.X / 16f + 7));
        int j0 = Math.Max(0, (int)(c.Y / 16f - 7)), j1 = Math.Min(Main.maxTilesY - 1, (int)(c.Y / 16f + 7));
        for (int i = i0; i <= i1; i++)
            for (int j = j0; j <= j1; j++)
            {
                float dx = i - c.X / 16f, dy = j - c.Y / 16f;
                if (Math.Sqrt(dx * dx + dy * dy) >= 7) continue;
                Tile t = Main.tile[i, j];
                if (!t.HasTile || !Explodes(i, j)) continue;
                t.HasTile = false;
                undo.Add(new Point(i, j));
            }
    }

    public static void Restore(System.Collections.Generic.List<Point> undo)
    {
        foreach (Point q in undo)
        {
            Tile t = Main.tile[q.X, q.Y];
            t.HasTile = true;
        }
        undo.Clear();
    }

    /// <summary>Projectile.CanExplodeTile, Classic before hardmode.</summary>
    private static bool Explodes(int x, int y)
    {
        ushort type = Main.tile[x, y].TileType;
        if (Main.tileDungeon[type] || TileID.Sets.BasicChest[type]) return false;
        return type switch
        {
            26 or 88 or 107 or 108 or 111 or 211 or 221 or 222 or 223 or 226 or 237 or 470 or 475 => false,
            37 or 58 => Main.hardMode,
            77 => Main.hardMode || y < Main.UnderworldLayer,
            137 => NPC.downedGolemBoss || (uint)(Main.tile[x, y].TileFrameY / 18 - 1) > 3u,
            _ => true,
        };
    }

    /// <summary>
    /// A stick from `center` at `v`; `flying` for one already past its first 5 straight ticks. `slopes`: the kernel's
    /// Collision.SlopeCollision after the tile collision (Projectile.HandleMovement, every non-pet projectile), which
    /// slides a stick down sloped tiles: without it sticks on the dungeon's grass slope came to rest 5-10 tiles off
    /// the prediction (om2). Off by default: the Wall of Flesh's flat bridge keeps its tested numbers.
    /// </summary>
    public static Result Run(Vector2 center, Vector2 v, int ticks, bool flying = false, bool slopes = false,
        System.Collections.Generic.IReadOnlyList<(int tick, Vector2 at)> blasts = null, Vector2[] track = null)
    {
        Vector2 pos = center - new Vector2(Size / 2f);
        bool wet = false;
        var undo = new System.Collections.Generic.List<Point>();
        for (int t = 1; t <= ticks; t++)
        {
            // Earlier sticks go off on their ticks: the ground under this one may go with them.
            if (blasts != null)
                foreach (var (bt, bat) in blasts)
                    if (bt == t) Crater(bat, undo);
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
            if (track != null && t < track.Length) track[t] = pos + new Vector2(Size / 2f);
            if (pos.Y > (Main.maxTilesY - 20) * 16) break;
        }
        Restore(undo);
        return new Result { At = pos + new Vector2(Size / 2f), Wet = wet };
    }

    /// <summary>
    /// The game's own stick: a scratch Dynamite (projectile 29) put in a free Main.projectile slot and stepped with
    /// Projectile.Update for `ticks` (AI_016, HandleMovement's tile and slope collision, wetness: the real per-tick
    /// order), its track read back. Contained: the slot's own object is put back, Main.rand is swapped for a scratch
    /// generator (the stick's dust rolls would shift the game's), the stick hurts nothing (not friendly or hostile,
    /// no damage: no hits, no tile cutting), and it stops 4 ticks short of its fuse, before AI_016's blast resize and
    /// Kill's tile explosion. Dust, sound and light are no-ops on the dedicated server. Earlier sticks' craters as Run.
    /// </summary>
    public static Result Engine(Player owner, Vector2 center, Vector2 v, int ticks, int age0 = 0, int timeLeft = -1,
        System.Collections.Generic.IReadOnlyList<(int tick, Vector2 at)> blasts = null, Vector2[] track = null)
    {
        int slot = -1;
        for (int i = Main.maxProjectiles - 1; i >= 0; i--)
            if (!Main.projectile[i].active) { slot = i; break; }
        if (slot < 0) return Run(center, v, ticks, flying: age0 > 5, slopes: true, blasts: blasts, track: track);
        Projectile keep = Main.projectile[slot];
        Terraria.Utilities.UnifiedRandom rand = Main.rand;
        var undo = new System.Collections.Generic.List<Point>();
        var pr = new Projectile();
        try
        {
            Main.projectile[slot] = pr;
            Main.rand = new Terraria.Utilities.UnifiedRandom(slot);
            pr.SetDefaults(ProjectileID.Dynamite);
            pr.whoAmI = slot;
            pr.owner = owner.whoAmI;
            pr.Center = center;
            pr.velocity = v;
            pr.active = true;
            pr.friendly = pr.hostile = false;
            pr.damage = 0;
            pr.timeLeft = timeLeft > 0 ? timeLeft : Fuse + 3 - age0;
            pr.ai[0] = age0;
            for (int t = 1; t <= ticks && pr.active && pr.timeLeft > 4; t++)
            {
                if (blasts != null)
                    foreach (var (bt, bat) in blasts)
                        if (bt == t) Crater(bat, undo);
                pr.Update(slot);
                if (track != null && t < track.Length) track[t] = pr.Center;
            }
            return new Result { At = pr.Center, Wet = pr.wet };
        }
        finally
        {
            Main.projectile[slot] = keep;
            Main.rand = rand;
            Restore(undo);
        }
    }

    /// <summary>Cursor point that throws from `from` at `angle` (the item aims along from -> cursor).</summary>
    public static Vector2 AimPoint(Vector2 from, float angle) => from + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 160f;

    /// <summary>Whether a blast at `at` (its 250 x 250 px box) reaches a player hitbox.</summary>
    public static bool Hurts(Vector2 at, Rectangle player) =>
        new Rectangle((int)at.X - 125, (int)at.Y - 125, 250, 250).Intersects(player);
}
