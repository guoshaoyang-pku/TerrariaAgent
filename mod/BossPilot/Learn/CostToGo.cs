using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace BossPilot.Learn;

/// <summary>
/// What the pilot's kit can do, read from the game's own numbers (no item or tile lists): the best pickaxe in the bag
/// (its power and ticks a hit), ticks a tile at run speed, rising and falling, and how many tiles a jump with every
/// worn extra jump rises. `Dig` is the pickaxe time for one tile: the game's own damage a hit (Player.GetPickaxeDamage,
/// called through reflection and kept per tile type and layer) and WorldGen.CanKillTile. The other hands are slots
/// too, each by what its item's own fields say it does: a plain solid block to place and a platform (createTile; the
/// largest stacks), an item whose swing hits (damage, not noMelee: the most damage), one that shoots (damage, shoot,
/// noMelee; ammo in the bag when it needs any) and a thrown one (damage, shoot, consumable) the card lets the pilot
/// spend.
/// </summary>
internal sealed class Pace
{
    public int PickSlot = -1, PickPower, HitTicks = 1, JumpReach;
    public int BlockSlot = -1, TopSlot = -1, MeleeSlot = -1, ShotSlot = -1, ThrownSlot = -1;
    public float RunTicks, UpTicks, DownTicks;
    /// <summary>The price of a lava cell in ticks (a hazard price, not a time).</summary>
    public const float LavaTicks = 600f;

    private static readonly MethodInfo PickDamage = typeof(Player).GetMethod("GetPickaxeDamage", BindingFlags.Instance | BindingFlags.NonPublic);
    private readonly Dictionary<int, int> damage = [];
    private readonly Player player;

    public Pace(Player p, Func<Item, bool> spend = null)
    {
        player = p;
        void Best(ref int slot, int i, Func<Item, int> by)
        {
            if (slot < 0 || by(p.inventory[i]) > by(p.inventory[slot])) slot = i;
        }
        for (int i = 0; i < 50; i++)
        {
            Item it = p.inventory[i];
            if (it.IsAir) continue;
            if (it.pick > PickPower) { PickSlot = i; PickPower = it.pick; }
            if (it.createTile >= 0)
            {
                int ct = it.createTile;
                if (TileID.Sets.Platforms[ct]) Best(ref TopSlot, i, q => q.stack);
                else if (Main.tileSolid[ct] && !Main.tileSolidTop[ct] && !Main.tileFrameImportant[ct] && !TileID.Sets.Falling[ct]) Best(ref BlockSlot, i, q => q.stack);
            }
            // Ammunition has a damage too, but is not used by hand.
            else if (it.damage > 0 && it.ammo == 0)
            {
                if (it.shoot > 0 && it.consumable) { if (spend != null && spend(it)) Best(ref ThrownSlot, i, q => q.stack); }
                else if (it.shoot > 0 && it.noMelee) { if (it.useAmmo == 0 || p.ChooseAmmo(it) != null) Best(ref ShotSlot, i, q => q.damage + (q.useAmmo > 0 ? p.ChooseAmmo(q).damage : 0)); }
                else if (!it.noMelee) Best(ref MeleeSlot, i, q => q.damage);
            }
        }
        if (PickSlot >= 0) HitTicks = Math.Max(1, (int)(p.inventory[PickSlot].useTime * p.pickSpeed));
        RunTicks = 16f / Math.Max(1f, Math.Max(p.maxRunSpeed, p.accRunSpeed));
        UpTicks = 16f / Player.jumpSpeed;
        DownTicks = 16f / Math.Max(1f, p.maxFallSpeed);
        float rise = Player.jumpSpeed * Player.jumpHeight + Player.jumpSpeed * Player.jumpSpeed / (2f * Player.defaultGravity), all = rise;
        foreach (ExtraJump j in ExtraJumpLoader.OrderedJumps)
            if (p.GetJumpState(j).Enabled) all += Player.jumpSpeed * Player.jumpHeight * j.GetDurationMultiplier(p) + rise - Player.jumpSpeed * Player.jumpHeight;
        JumpReach = (int)(all / 16f);
    }

    /// <summary>A tile that blocks a body (sloped and half tiles too: the game's SolidTile leaves those out).</summary>
    public static bool Solid(int x, int y)
    {
        if (!WorldGen.InWorld(x, y, 2)) return true;
        Tile t = Main.tile[x, y];
        return t.HasUnactuatedTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
    }

    /// <summary>A tile a body stands on: solid, or solid on top only (a platform).</summary>
    public static bool Floor(int x, int y)
    {
        if (!WorldGen.InWorld(x, y, 2)) return true;
        Tile t = Main.tile[x, y];
        return t.HasUnactuatedTile && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]);
    }

    /// <summary>Pickaxe ticks to clear the cell: 0 when nothing blocks a body there, infinite when the kit cannot dig it.</summary>
    public float Dig(int x, int y)
    {
        if (!WorldGen.InWorld(x, y, 2)) return float.PositiveInfinity;
        Tile t = Main.tile[x, y];
        // A liquid cell: lava its hazard price, water a tile's run again (the game halves the speed in it; and a body
        // in liquid is then no standing place to jump from).
        float c = t.LiquidAmount == 0 ? 0f : t.LiquidType == LiquidID.Lava ? LavaTicks : RunTicks;
        if (!Solid(x, y)) return c;
        int d = Damage(x, y);
        return d <= 0 ? float.PositiveInfinity : c + (float)Math.Ceiling(100.0 / d) * HitTicks;
    }

    /// <summary>The pickaxe's damage a hit to the tile at (x, y), of 100: the game's own (it depends on the tile type and,
    /// for a few, on the layer and the side of the world); 0 when the kit cannot break it.</summary>
    public int Damage(int x, int y)
    {
        Tile t = Main.tile[x, y];
        if (PickSlot < 0 || !t.HasTile || !WorldGen.CanKillTile(x, y)) return 0;
        int key = t.TileType << 3 | (y > Main.worldSurface ? 1 : 0) | (y >= Main.UnderworldLayer ? 2 : 0)
            | (x < Main.maxTilesX * 0.35 || x > Main.maxTilesX * 0.65 ? 4 : 0);
        if (!damage.TryGetValue(key, out int d)) damage[key] = d = (int)PickDamage.Invoke(player, [x, y, PickPower, 0, t]);
        return d;
    }
}

/// <summary>
/// The cost-to-go table of one target, navigator-free: Dijkstra outward from the target over the tiles of a box, for
/// a body two tiles wide and three tall anchored at (left column, feet row). A move to one of the eight neighbours
/// costs the pickaxe ticks of the cells the body newly covers plus the ticks a tile at the kit's speed (run, rise or
/// fall). Straight up is allowed where a standing place lies at most a jump below; sideways-up as a stair (a floor
/// cell under the new place that the body did not come through); any other diagonal only through free cells (digging
/// goes level, then up or down: a body cannot cut a corner). Lower-bound style: no momentum, no enemies, no swing
/// alignment.
/// </summary>
internal sealed class CostToGo
{
    public static readonly (int Dx, int Dy)[] Moves = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, -1), (-1, -1), (1, 1), (-1, 1)];

    public readonly int X0, Y0, W, H;
    public readonly float[] T;

    public float At(int x, int y) => x < X0 || y < Y0 || x >= X0 + W || y >= Y0 + H ? float.PositiveInfinity : T[(y - Y0) * W + x - X0];

    /// <summary>The cost of the move `m` that ends with the body anchored at (x, y), from `dig`, `floor` and `gap` (live
    /// tiles or a table's own copy): infinite when the move is not allowed.</summary>
    public static float MoveCost(Pace k, int x, int y, int m, Func<int, int, float> dig, Func<int, int, bool> floor, Func<int, int, int> gap)
    {
        (int dx, int dy) = Moves[m];
        float c = Math.Max(dx != 0 ? k.RunTicks : 0f, dy > 0 ? k.DownTicks : dy < 0 ? k.UpTicks : 0f);
        if (dx != 0 && dy != 0 && !(dy < 0 && floor(dx > 0 ? x + 1 : x, y + 1)))
        {
            // Sideways and up or down that is no stair: through the air only. Nothing to dig on one of the two ways
            // round the corner (a body cannot cut it) and, going up, a standing place within the jump's reach below.
            bool free = Body(x, y, dig) == 0f && (Body(x - dx, y, dig) == 0f || Body(x, y - dy, dig) == 0f);
            return free && (dy > 0 || gap(x - dx, y - dy) < k.JumpReach) ? c : float.PositiveInfinity;
        }
        // Straight up: a jump from a standing place at most the kit's reach below.
        if (dy < 0 && dx == 0 && gap(x, y + 1) >= k.JumpReach) return float.PositiveInfinity;
        if (dx != 0)
        {
            int cx = dx > 0 ? x + 1 : x;
            c += dig(cx, y - 2) + dig(cx, y - 1) + dig(cx, y);
        }
        if (dy != 0)
        {
            int ry = dy > 0 ? y : y - 2;
            if (dx == 0) c += dig(x, ry) + dig(x + 1, ry);
            else c += dig(dx > 0 ? x : x + 1, ry);
        }
        return c;
    }

    /// <summary>Rows from the anchor down to a standing place (a free body over a floor), up to the kit's jump reach.</summary>
    public static int Gap(Pace k, int x, int y, Func<int, int, float> dig, Func<int, int, bool> floor)
    {
        for (int g = 0; g < k.JumpReach; g++, y++)
            if ((floor(x, y + 1) || floor(x + 1, y + 1)) && Body(x, y, dig) == 0f) return g;
        return k.JumpReach;
    }

    public static float Body(int x, int y, Func<int, int, float> dig) =>
        dig(x, y - 2) + dig(x, y - 1) + dig(x, y) + dig(x + 1, y - 2) + dig(x + 1, y - 1) + dig(x + 1, y);

    /// <summary>The anchors from which a body is within `reach` tiles of the tiles `goal` (the round-1 rule, and an item
    /// target's: the pickaxe then reaches it).</summary>
    public static Rectangle Within(Rectangle goal, int reach) =>
        new(goal.X - reach - 1, goal.Y - reach, goal.Width + 2 * reach + 1, goal.Height + 2 * reach + 2);

    /// <summary>The anchors from which the game lets a body use a tile of `goal` wherever it stands in its cell
    /// (Player.IsInTileInteractionRange with the player's own tileRangeX and tileRangeY).</summary>
    public static Rectangle InUse(Rectangle goal) =>
        new(goal.X - Player.tileRangeX, goal.Y - Player.tileRangeY + 2, goal.Width + 2 * Player.tileRangeX - 1, goal.Height + 2 * Player.tileRangeY - 1);

    /// <summary>The table of a target: zero at the anchors in `arrived` (those the kit can stand in, after digging), over
    /// the box `half` tiles either side of the target's middle `mid`.</summary>
    public CostToGo(Rectangle arrived, Point mid, int half, Pace k)
    {
        X0 = mid.X - half;
        Y0 = mid.Y - half;
        W = H = 2 * half + 1;
        var digs = new float[W * H];
        var floors = new bool[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                digs[y * W + x] = k.Dig(X0 + x, Y0 + y);
                floors[y * W + x] = Pace.Floor(X0 + x, Y0 + y);
            }
        float Dig(int x, int y) => x < X0 || y < Y0 || x >= X0 + W || y >= Y0 + H ? float.PositiveInfinity : digs[(y - Y0) * W + x - X0];
        bool Flr(int x, int y) => x < X0 || y < Y0 || x >= X0 + W || y >= Y0 + H || floors[(y - Y0) * W + x - X0];
        bool In(int x, int y) => x >= X0 + 1 && y >= Y0 + 3 && x < X0 + W - 2 && y < Y0 + H - 2;
        // Rows down to a standing place, per anchor, bottom up.
        var gaps = new int[W * H];
        Array.Fill(gaps, k.JumpReach);
        for (int y = Y0 + H - 3; y >= Y0 + 3; y--)
            for (int x = X0 + 1; x < X0 + W - 2; x++)
                gaps[(y - Y0) * W + x - X0] = (Flr(x, y + 1) || Flr(x + 1, y + 1)) && Body(x, y, Dig) == 0f ? 0
                    : Math.Min(k.JumpReach, gaps[(y + 1 - Y0) * W + x - X0] + 1);
        int GapAt(int x, int y) => In(x, y) ? gaps[(y - Y0) * W + x - X0] : k.JumpReach;
        T = new float[W * H];
        Array.Fill(T, float.PositiveInfinity);
        var queue = new PriorityQueue<int, float>();
        for (int y = arrived.Top; y < arrived.Bottom; y++)
            for (int x = arrived.Left; x < arrived.Right; x++)
            {
                if (!In(x, y)) continue;
                float c = Body(x, y, Dig);
                if (float.IsInfinity(c)) continue;
                T[(y - Y0) * W + x - X0] = c;
                queue.Enqueue((y - Y0) * W + x - X0, c);
            }
        while (queue.TryDequeue(out int at, out float d))
        {
            if (d > T[at]) continue;
            int x = X0 + at % W, y = Y0 + at / W;
            for (int m = 0; m < Moves.Length; m++)
            {
                int nx = x - Moves[m].Dx, ny = y - Moves[m].Dy;
                if (!In(nx, ny)) continue;
                float c = d + MoveCost(k, x, y, m, Dig, Flr, GapAt);
                int ni = (ny - Y0) * W + nx - X0;
                if (c < T[ni])
                {
                    T[ni] = c;
                    queue.Enqueue(ni, c);
                }
            }
        }
    }
}
