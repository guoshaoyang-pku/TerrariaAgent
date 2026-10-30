using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Bosses.SlimesEye;

/// <summary>
/// Arena helpers. Sites are found by the first *solid* tile from the top: the shared
/// ArenaSites.SurfaceAt also stops on platforms, so after one flat_platforms arena every later
/// attempt is built on the previous arena's top platform row, 36 tiles higher, over a void.
/// </summary>
public static class ArenaKit
{
    public static int Surface(int x)
    {
        for (int y = 50; y < Main.worldSurface + 50; y++)
            if (Tiles.Solid(x, y)) return y;
        return (int)Main.worldSurface;
    }

    public static Point Site(int x) => new(x, Surface(x));

    /// <summary>
    /// Standard arena around site on the terrain that is there (Common.Terrain): the ground under
    /// [x-half, x+half) painted `floorTile` when that is a biome block (stone leaves it alone), and
    /// platform rows at the given heights above the site's floor row, into open air only. The
    /// `clear` and `wallHeight` the old builder used (a cleared box with stone end walls) are gone:
    /// hills, trees and drops at the ends stay.
    /// </summary>
    public static void Flat(Point site, int half, int clear, int[] rows, int wallHeight, ushort floorTile = TileID.Stone, int floorDepth = 6)
    {
        int x0 = site.X - half, x1 = site.X + half - 1;
        if (floorTile != TileID.Stone)
        {
            (int tile, int threshold) = Common.Terrain.BiomeBlock(floorTile == TileID.Pearlstone ? "hallow" : "");
            Common.Terrain.Paint(x0, x1, site.Y, floorTile, tile < 0 ? (x1 - x0 + 1) * floorDepth : threshold);
        }
        foreach (int r in rows) Common.Terrain.Platforms(x0, x1, site.Y - r);
    }
}
