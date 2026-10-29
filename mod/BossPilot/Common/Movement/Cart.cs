using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Common.Movement;

/// <summary>
/// Minecart riding (1.4.4.9). While mounted on a cart, Player.Update sets maxRunSpeed / accRunSpeed /
/// runAcceleration to the cart's (13 / 13 / 0.04; 20 with the Upgrade Kit), disables wings and extra
/// jumps, and on the track sets runSlowdown = runAcceleration. HorizontalMovement then accelerates only
/// while velocity.Y == 0, and with no input a cart at 1 px/tick or more keeps its speed (capped), so it
/// coasts. Collision is Minecart.TrackCollision (snaps onto the rails) followed by tile collision that
/// ignores platforms. The live movement constants come from PostUpdateRunSpeeds as for walking, so a
/// model only needs the horizontal rule and the collision path from here.
/// </summary>
public static class Cart
{
    public static bool Riding(Player p) => p.mount.Active && p.mount.Cart;

    /// <summary>Player.HorizontalMovement for a mounted cart (maxRun == accRun for every cart).</summary>
    public static void Horizontal(ref float vx, int dir, bool grounded, float maxRun, float acc, float slow)
    {
        if (dir < 0 && vx > -maxRun)
        {
            if (grounded) { if (vx > slow) vx -= slow; vx -= acc; }
        }
        else if (dir > 0 && vx < maxRun)
        {
            if (grounded) { if (vx < -slow) vx += slow; vx += acc; }
        }
        else if (Math.Abs(vx) >= 1f)
        {
            vx = MathHelper.Clamp(vx, -maxRun, maxRun);
        }
        else if (grounded) vx = vx > slow ? vx - slow : vx < -slow ? vx + slow : 0f;
        else { float h = slow * 0.5f; vx = vx > h ? vx - h : vx < -h ? vx + h : 0f; }
    }

    /// <summary>
    /// The cart's collision for one tick (Player.Update order): the kernel's track snap, then tile
    /// collision ignoring platforms. Returns the new velocity to add to pos; onTrack as the kernel sets it.
    /// TrackCollision only touches the Player for landing sounds and sparks, which a server skips.
    /// </summary>
    public static Vector2 Collide(Player p, ref Vector2 pos, ref Vector2 vel, ref Vector2 lastBoost, int w, int h, bool down, out bool onTrack)
    {
        BitsByte r = Minecart.TrackCollision(p, ref pos, ref vel, ref lastBoost, w, h, down, false, p.fallStart2, false, p.mount.Delegations);
        onTrack = r[0];
        return Collision.TileCollision(pos, vel, w, h, true, true, (int)p.gravDir);
    }

    /// <summary>Lays a straight, framed minecart track along row y from x0 to x1 (tiles), replacing what is there.</summary>
    public static void LayTrack(int x0, int x1, int y)
    {
        for (int x = x0; x <= x1; x++)
        {
            if (!WorldGen.InWorld(x, y, 2)) continue;
            Tile t = Main.tile[x, y];
            // ClearTile, not KillTile: killing Hellstone releases lava (WorldGen.KillTile).
            if (t.HasTile && t.TileType != TileID.MinecartTrack) t.ClearTile();
            t.LiquidAmount = 0;
            if (!Main.tile[x, y].HasTile) WorldGen.PlaceTile(x, y, TileID.MinecartTrack, mute: true, forced: true);
        }
        for (int x = x0 - 1; x <= x1 + 1; x++)
            if (WorldGen.InWorld(x, y, 2)) WorldGen.SquareTileFrame(x, y, resetFrame: true);
    }

    // Minecart track frames (Minecart.Initialize): flat ends whose outer half has tile height -2, the
    // bouncy bumper. TrackCollision reverses velocity.X there, so a cart keeps its speed both ways.
    private const short BouncyLeftEnd = 24, BouncyRightEnd = 25;

    /// <summary>
    /// A straight track from x0 to x1 on row y with a bouncy bumper at each end: a cart on it shuttles
    /// back and forth at whatever speed it has, with no input (it coasts at 1 px/tick or more). Framing
    /// keeps an end frame that fits its neighbours (Minecart.FrameTrack), so the bumpers stay.
    /// </summary>
    public static void LayShuttle(int x0, int x1, int y)
    {
        LayTrack(x0, x1, y);
        Main.tile[x0, y].TileFrameX = BouncyLeftEnd;
        Main.tile[x1, y].TileFrameX = BouncyRightEnd;
        Main.tile[x0, y].TileFrameY = Main.tile[x1, y].TileFrameY = -1;
    }

    /// <summary>
    /// The row in [yMin, yMax] whose track from x0 to x1 needs the least work: solid or liquid cells
    /// in the track row and the `headroom` rows above it (an open row also keeps sight lines open).
    /// </summary>
    public static int LeastDigRow(int x0, int x1, int yMin, int yMax, int headroom)
    {
        int best = yMax, bestCost = int.MaxValue;
        for (int y = yMin; y <= yMax; y++)
        {
            int cost = 0;
            for (int x = x0; x <= x1 && cost < bestCost; x++)
            for (int yy = y - headroom; yy <= y; yy++)
            {
                if (!WorldGen.InWorld(x, yy, 2)) continue;
                Tile t = Main.tile[x, yy];
                if ((t.HasTile && Main.tileSolid[t.TileType]) || t.LiquidAmount > 0) cost++;
            }
            if (cost < bestCost) { bestCost = cost; best = y; }
        }
        return best;
    }

    /// <summary>
    /// A track straight through whatever lies along row y, the way runners lay one across the
    /// underworld (track needs no support, so it spans lava and gaps): digs `headroom` rows above it,
    /// drains them, lids any liquid standing above the cut and caps both ends so nothing pours in.
    /// </summary>
    public static void LayRoute(int x0, int x1, int y, int headroom)
    {
        int top = y - headroom;
        for (int x = x0 - 1; x <= x1 + 1; x++)
        {
            bool cap = x < x0 || x > x1;
            for (int yy = top; yy < y; yy++)
            {
                if (!WorldGen.InWorld(x, yy, 2)) continue;
                Tile t = Main.tile[x, yy];
                if (cap) t.ResetToType(TileID.Stone);
                else if (t.HasTile) t.ClearTile();
                t.LiquidAmount = 0;
            }
            if (cap) continue;
            for (int yy = top - 1; yy > top - 40 && WorldGen.InWorld(x, yy, 2); yy--)
            {
                Tile t = Main.tile[x, yy];
                if (t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType]) break;
                if (t.LiquidAmount > 0) { Main.tile[x, top - 1].ResetToType(TileID.Stone); break; }
            }
        }
        LayTrack(x0, x1, y);
        for (int x = x0 - 2; x <= x1 + 2; x++)
        for (int yy = top - 2; yy <= y + 1; yy++)
            if (WorldGen.InWorld(x, yy, 2)) WorldGen.SquareTileFrame(x, yy, resetFrame: true);
    }

    /// <summary>
    /// Rides a shuttle (LayShuttle) at top speed: mounts first, then accelerates the way the cart
    /// already goes (toward <paramref name="centerX"/> from rest) until top speed, after which it
    /// coasts, since any input would only cost speed at the next bounce. No input until the cart is
    /// on the rails: a fresh direction press while it is not dismounts (Player.Update: velocity.Y
    /// == 0 and !Minecart.OnTrack), and the mount tick lands it above them. Top speed is the mount's
    /// RunSpeed (13, 20 with the Upgrade Kit): during SetControls p.maxRunSpeed still holds
    /// ResetEffects' walking 3.
    /// </summary>
    public static void Ride(Player p, float centerX)
    {
        if (!Riding(p)) { TryMount(p); return; }
        if (!p.onTrack) return;
        bool right = p.velocity.X > 0f || (p.velocity.X == 0f && p.Center.X < centerX);
        bool spin = Math.Abs(p.velocity.X) < p.mount.RunSpeed - 0.05f;
        p.controlRight = spin && right;
        p.controlLeft = spin && !right;
    }

    /// <summary>
    /// Gets on the pilot's cart when not riding: Player.QuickMount -> QuickMinecart launches a minecart
    /// hook (projectile 403) at the nearest track, which mounts the cart once it latches. QuickMount
    /// first removes every grappling hook, so it must not be called again while that hook is out.
    /// </summary>
    public static void TryMount(Player p)
    {
        if (Riding(p) || p.mount.Active) return;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.TrackHook) return;
        p.QuickMount();
    }
}
