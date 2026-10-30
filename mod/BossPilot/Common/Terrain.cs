using System;
using Terraria;
using Terraria.ID;

namespace BossPilot.Common;

/// <summary>
/// Arena building that keeps the world's terrain, the way a speedrunner builds an arena by hand:
/// platform rows go into open air only (a row that meets a hill stops at it), and a long bridge
/// digs no more than the row itself and the pilot's headroom above it. Hills, trees, caves and
/// floating islands stay; the old builders cleared boxes up to 250 x 95 tiles and laid a flat
/// stone floor, which made every fight easier than the world it is set in.
/// Tile coordinates, inclusive ranges.
/// </summary>
public static class Terrain
{
    /// <summary>The pilot is 3 tiles tall: a bridge clears this many rows above its platforms.</summary>
    public const int Headroom = 3;

    /// <summary>A solid block (not a platform) at (x, y).</summary>
    public static bool SolidBlock(int x, int y)
    {
        if (!WorldGen.InWorld(x, y, 2)) return false;
        Tile t = Main.tile[x, y];
        return t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
    }

    /// <summary>Platforms into the open cells of row y (no tile is removed).</summary>
    public static void Platforms(int x0, int x1, int y)
    {
        for (int x = x0; x <= x1; x++)
            if (WorldGen.InWorld(x, y, 5) && !Main.tile[x, y].HasTile)
                WorldGen.PlaceTile(x, y, TileID.Platforms, mute: true, forced: true, style: 0);
    }

    /// <summary>
    /// A walkable bridge on row y: a platform in every cell (blocks in the row are mined out) and
    /// <see cref="Headroom"/> clear rows above it, liquid included. ClearTile, not KillTile:
    /// killing Hellstone releases lava (WorldGen.KillTile).
    /// </summary>
    public static void Bridge(int x0, int x1, int y, int headroom = Headroom)
    {
        for (int x = x0; x <= x1; x++)
        {
            if (!WorldGen.InWorld(x, y, 5)) continue;
            for (int r = y - headroom; r < y; r++)
            {
                Tile a = Main.tile[x, r];
                a.LiquidAmount = 0;
                if (a.HasTile) a.ClearTile();
            }
            Tile t = Main.tile[x, y];
            if (t.HasTile && t.TileType != TileID.Platforms) t.ClearTile();
            if (!t.HasTile) WorldGen.PlaceTile(x, y, TileID.Platforms, mute: true, forced: true, style: 0);
        }
        for (int x = x0 - 1; x <= x1 + 1; x++)
        for (int r = y - headroom - 1; r <= y + 1; r++)
            if (WorldGen.InWorld(x, r, 5)) WorldGen.SquareTileFrame(x, r, resetFrame: false);
    }

    /// <summary>
    /// Turns the existing solid blocks under columns x0..x1 (from row y down) into the biome's
    /// block until there are enough for its SceneMetrics threshold; no cell changes shape, so
    /// caves stay caves. Returns how many blocks were converted.
    /// </summary>
    public static int Paint(int x0, int x1, int y, ushort tile, int threshold, int maxDepth = 80)
    {
        int need = threshold + threshold / 4 + (x1 - x0 + 1) * 2, n = 0;
        for (int r = y; r < y + maxDepth && n < need; r++)
        for (int x = x0; x <= x1; x++)
        {
            if (!WorldGen.InWorld(x, r, 5)) continue;
            Tile t = Main.tile[x, r];
            if (!t.HasTile || !Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]) continue;
            t.TileType = tile;
            n++;
        }
        for (int x = x0 - 1; x <= x1 + 1; x++)
        for (int r = y - 1; r <= Math.Min(y + maxDepth, Main.maxTilesY - 6); r++)
            if (WorldGen.InWorld(x, r, 5)) WorldGen.SquareTileFrame(x, r, resetFrame: false);
        return n;
    }

    /// <summary>The biome block and its SceneMetrics threshold, or (-1, 0) when the biome needs none.</summary>
    public static (int tile, int threshold) BiomeBlock(string biome) => biome switch
    {
        "corruption" => (TileID.Ebonstone, SceneMetrics.CorruptionTileThreshold),
        "crimson" => (TileID.Crimstone, SceneMetrics.CrimsonTileThreshold),
        "jungle" or "underground_jungle" => (TileID.JungleGrass, SceneMetrics.JungleTileThreshold),
        "hallow" => (TileID.Pearlstone, SceneMetrics.HallowTileThreshold),
        "desert" => (TileID.Sandstone, SceneMetrics.DesertTileThreshold),
        "snow" => (TileID.SnowBlock, SceneMetrics.SnowTileThreshold),
        _ => (-1, 0),
    };
}
