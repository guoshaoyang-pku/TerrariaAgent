using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Common;

/// <summary>
/// Builds the arena variants referenced by scenario configs, centered on the player, on the
/// world's own terrain (Common.Terrain): platform rows into open air, a dug bridge for the Wall,
/// the biome painted onto the blocks already there. Nothing is flattened or hollowed.
/// </summary>
public static class ArenaBuilder
{
    public static void Build(string arena, string biome, Vector2 center)
    {
        Point origin = (center / 16f).ToPoint();
        switch (arena)
        {
            case "flat_platforms":
                PaintBiomeFloor(origin, biome, width: 120);
                Platforms(origin, width: 120, rows: 3, gap: 12);
                break;
            case "open_sky":
                // Vertical juking needs somewhere to drop from/onto: the rows are built over
                // whatever is below. In the sky the floor is a 360-tile stone skybridge (a
                // wingless pilot dropping through a platform floor, or knocked off a short one,
                // falls to its death); on the ground a platform line only bridges the dips.
                if (Terrain.InSky(origin.Y)) Terrain.SkyBridge(origin.X - 180, origin.X + 179, origin.Y);
                else Terrain.Platforms(origin.X - 80, origin.X + 79, origin.Y);
                Platforms(origin, width: 160, rows: 3, gap: 14);
                break;
            case "enclosed":
                // 160x60: a 100x50 shoebox is smaller than the destroyer's
                // own body — the worm literally fills it. Wide enough that
                // coils cross the box one lane at a time. On the surface: built
                // walls and roof over the ground that is there; underground the
                // chamber itself is dug out (a hall, as the campaign digs by hand).
                if (origin.Y > Main.worldSurface) Dig(origin, width: 160, height: 60);
                PaintBiomeFloor(origin, biome, width: 160);
                Platforms(origin, width: 160, rows: 4, gap: 12);
                Box(origin, width: 160, height: 60);
                break;
            case "bridge":
                // Wall of Flesh style: one long horizontal runway. The wall
                // does not stop and the fight can run for minutes at ~12
                // tiles/s, so span nearly the whole world; dug like a hellbridge.
                Terrain.Bridge(origin.X - (Main.maxTilesX - 300) / 2, origin.X + (Main.maxTilesX - 300) / 2 - 1, origin.Y - 6, headroom: 8);
                break;
            default:
                break; // "natural" and the plan-built arenas: terrain untouched
        }
    }

    /// <summary>Digs the box interior above the floor row (tiles and liquid), for underground chambers.</summary>
    private static void Dig(Point origin, int width, int height)
    {
        for (int x = origin.X - width / 2 + 1; x < origin.X + width / 2; x++)
        for (int y = origin.Y - height + 1; y < origin.Y; y++)
        {
            if (!WorldGen.InWorld(x, y, 2)) continue;
            Tile t = Main.tile[x, y];
            t.LiquidAmount = 0;
            if (t.HasTile) t.ClearTile();
        }
    }

    /// <summary>Paints the biome's block onto the ground under the arena (Terrain.Paint).</summary>
    private static void PaintBiomeFloor(Point origin, string biome, int width)
    {
        (int tile, int threshold) = Terrain.BiomeBlock(biome);
        if (tile < 0) return;
        Terrain.Paint(origin.X - width / 2, origin.X + width / 2 - 1, origin.Y, (ushort)tile, threshold);
    }

    private static void Platforms(Point origin, int width, int rows, int gap)
    {
        for (int r = 0; r < rows; r++)
            Terrain.Platforms(origin.X - width / 2, origin.X + width / 2 - 1, origin.Y - gap * (r + 1));
    }

    private static void Box(Point origin, int width, int height)
    {
        for (int x = origin.X - width / 2; x <= origin.X + width / 2; x++)
        for (int y = origin.Y - height; y <= origin.Y + 10; y++)
        {
            bool edge = x == origin.X - width / 2 || x == origin.X + width / 2
                     || y == origin.Y - height || y == origin.Y + 10;
            if (edge && WorldGen.InWorld(x, y, 2))
                WorldGen.PlaceTile(x, y, TileID.Stone, mute: true, forced: true);
        }
    }
}
