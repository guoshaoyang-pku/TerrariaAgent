using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Bosses.Endgame;

/// <summary>
/// Wide platform arenas for the endgame fights, built on the terrain that is there
/// (Common.Terrain): ArenaBuilder's 120x40 layout is too small for bosses that dash 550 px and
/// hover 500 px above the pilot, so the plans widen it with a platform line at the site's floor
/// row (it bridges dips, and is the whole floor in the sky) and standard wood-platform rows
/// above it, all into open air. Nothing is cleared.
/// </summary>
public static class Arenas
{
    public static void Platforms(Point site, int width, int height, int rows, int gap)
    {
        int x0 = site.X - width / 2, x1 = site.X + width / 2 - 1;
        if (Common.Terrain.InSky(site.Y)) Common.Terrain.SkyBridge(x0, x1, site.Y);
        else Common.Terrain.Platforms(x0, x1, site.Y);
        for (int r = 1; r <= rows; r++) Common.Terrain.Platforms(x0, x1, site.Y - gap * r);
    }

    /// <summary>
    /// Keep-in box in world px: inset from the arena sides, between two heights above
    /// the floor (tiles), and below the world-top clamp (Player.Update keeps
    /// position.Y >= Main.topWorld + 656, ~tile 41).
    /// </summary>
    public static Rectangle FlightBox(Point site, int width, int inset, int lowTiles, int highTiles)
    {
        int left = (site.X - width / 2 + inset) * 16, right = (site.X + width / 2 - inset) * 16;
        int top = Math.Max(site.Y - highTiles, 47) * 16, bottom = (site.Y - lowTiles) * 16;
        if (bottom - top < 160) bottom = top + 160;
        return new Rectangle(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Surface row at column x, scanning from below the space layer so floating
    /// floors left by an earlier space arena in the same world are ignored, and
    /// skipping platforms (tileSolid is true for them too) so an attempt never
    /// builds its arena on the previous attempt's top platform row.
    /// </summary>
    public static int SurfaceAt(int x)
    {
        for (int y = (int)(Main.worldSurface * 0.4); y < Main.worldSurface + 50; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType]) return y;
        }
        return (int)Main.worldSurface;
    }

    /// <summary>
    /// Arena site for a biome: surface sites at the spawn column; space just inside the
    /// sky layer (ZoneSkyHeight: tile y <= 0.35 worldSurface) and off the spawn column.
    /// </summary>
    public static Point Site(string biome)
    {
        if (biome == "space")
        {
            int x = Main.spawnTileX + (Main.spawnTileX < Main.maxTilesX / 2 ? 300 : -300);
            return new Point(x, (int)(Main.worldSurface * 0.35) - 1);
        }
        return new Point(Main.spawnTileX, SurfaceAt(Main.spawnTileX));
    }
}
