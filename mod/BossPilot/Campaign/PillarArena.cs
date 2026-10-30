using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Where a celestial pillar is fought: a level floor dug like the Cultist's (the hall builder at a surface row,
/// 191 wide, platform rows 12 and 24), near the pillar and in sight of it. Harness (Stardust, 20-kill shield,
/// Tactical Shotgun with the campaign's armor and accessories): that floor 6/10, the ground as it is 0/5, a
/// sky bridge 1/4 or 0/4 with a second row, the same floor floating over open air 0/10. The pillar's enemies
/// come for anyone within 4000 px of it (Player.ZoneTower*), and every one killed takes a point off its shield
/// wherever it dies, so the floor only has to be in that zone; once the shield is down the pillar is shot from
/// it, so most of the floor has to see the pillar over the dug box (the tiles above the floor row in the box are
/// counted as gone).
/// </summary>
internal static class PillarArena
{
    public const int Half = 95, Height = 30;

    public static int Tower(string boss) => boss switch
    {
        "pillar_vortex" => NPCID.LunarTowerVortex,
        "pillar_stardust" => NPCID.LunarTowerStardust,
        "pillar_nebula" => NPCID.LunarTowerNebula,
        "pillar_solar" => NPCID.LunarTowerSolar,
        _ => -1,
    };

    public static NPC Find(int type) => Main.npc.FirstOrDefault(n => n.active && n.type == type);

    /// <summary>Shield fights that ran out of enemies in reach (PillarPlan "stalled"): which zone-edge spot is next.</summary>
    public static int Stalls;

    /// <summary>The shield's kills left (NPC.ShieldStrengthTower*).</summary>
    public static int Shield(int type) => type switch
    {
        NPCID.LunarTowerVortex => NPC.ShieldStrengthTowerVortex,
        NPCID.LunarTowerStardust => NPC.ShieldStrengthTowerStardust,
        NPCID.LunarTowerNebula => NPC.ShieldStrengthTowerNebula,
        NPCID.LunarTowerSolar => NPC.ShieldStrengthTowerSolar,
        _ => 0,
    };

    /// <summary>
    /// A segment's `only` on a pillar: "shield:pillar_x" while its shield is up, "noshield:pillar_x" once it is
    /// down and the pillar stands, "pillar:pillar_x" while it stands.
    /// </summary>
    public static bool Holds(string only)
    {
        string[] parts = only.Split(':');
        int type = Tower(parts[1]);
        bool alive = Find(type) != null;
        return parts[0] switch
        {
            "shield" => alive && Shield(type) > 0,
            "noshield" => alive && Shield(type) == 0,
            "pillar" => alive,
            _ => true,
        };
    }

    /// <summary>
    /// Where to stand to shoot the pillar once its shield is down: the nearest standing spot (a solid or platform
    /// tile with three free rows over it) up to 40 columns either side and 30 rows under its foot, in its sight
    /// (the Stardust pillar floats over the Twins' old sky bridge: its deck).
    /// </summary>
    public static Point? Perch(int type)
    {
        NPC pillar = Find(type);
        if (pillar == null) return null;
        Vector2 c = pillar.Center;
        int px = (int)(c.X / 16), foot = (int)(pillar.Bottom.Y / 16);
        Point? best = null;
        float bestD = float.MaxValue;
        for (int x = px - 40; x <= px + 40; x++)
        for (int y = foot - 4; y <= foot + 30; y++)
        {
            if (!WorldGen.InWorld(x, y, 10)) continue;
            Tile t = Main.tile[x, y];
            bool stand = t.HasTile && (Main.tileSolid[t.TileType] || TileID.Sets.Platforms[t.TileType]);
            if (!stand || Solid(x, y - 1) || Solid(x, y - 2) || Solid(x, y - 3)) continue;
            float d = Math.Abs(x - px) + Math.Abs(y - foot) * 0.5f;
            if (d >= bestD || !Collision.CanHitLine(new Vector2(x * 16 + 8, (y - 2) * 16), 1, 1, c, 1, 1)) continue;
            bestD = d;
            best = new Point(x, y);
        }
        return best;
    }

    /// <summary>
    /// A spot on the ground 200 tiles from the pillar toward the world's spawn (the zone reaches 250): its
    /// enemies come there, and a death is a short walk from it.
    /// </summary>
    public static Point? Edge(int type)
    {
        NPC pillar = Find(type);
        if (pillar == null) return null;
        Vector2 c = pillar.Center / 16f;
        int dir = Main.spawnTileX < c.X ? -1 : 1;
        // 185-215 tiles out, the column with the least in the sky over it (pc8, Solar: the first such spot was under
        // the campaign's old platform rows, among trees, and the fight there saw few enemies); after a stalled fight
        // the next best one at least 25 tiles from those before it (Stalls).
        var spots = new List<(Point at, int junk)>();
        for (int x = (int)c.X; Math.Abs(x - c.X) < 250; x += dir)
        {
            int g = Ground(x);
            // (A chasm's floor can be past the band before the band starts: skip, do not stop. Vortex: corruption.)
            float d = Vector2.Distance(new Vector2(x, g), c);
            if (d < 185f || d > 215f) continue;
            int junk = 0;
            for (int xx = x - 8; xx <= x + 8; xx++)
            for (int y = g - 40; y < g - 1; y++)
                if (WorldGen.InWorld(xx, y, 2) && Main.tile[xx, y].HasTile) junk++;
            spots.Add((new Point(x, g), junk));
        }
        var picks = new List<Point>();
        foreach (var s in spots.OrderBy(s => s.junk))
            if (picks.All(q => Math.Abs(q.X - s.at.X) >= 25)) picks.Add(s.at);
        return picks.Count == 0 ? null : picks[Stalls % picks.Count];
    }

    private static bool Solid(int x, int y) => WorldGen.InWorld(x, y, 2) && Navigator.SolidTile(x, y);

    /// <summary>
    /// The land surface in column x: the first solid tile from the top with at least 4 solid in the 12 rows from
    /// it (the campaign's old sky bridges, one-row strips a few rows apart, stand over several pillars; a dug
    /// floor's 4-row slab counts).
    /// </summary>
    public static int Ground(int x)
    {
        int limit = (int)Main.rockLayer;
        for (int y = 50; y < limit; y++)
        {
            if (!Solid(x, y)) continue;
            int n = 0;
            for (int k = y; k < y + 12 && k < limit; k++)
                if (Solid(x, k) || Main.tile[x, k].LiquidAmount > 0) n++;
            if (n >= 4) return y;
        }
        return limit;
    }

    /// <summary>Line of sight from a floor point to the pillar, the dug box [x0, x1] x [top, floor) taken as air.</summary>
    private static bool Sees(Vector2 from, Vector2 to, int x0, int x1, int top, int floor)
    {
        Vector2 d = to - from;
        int n = (int)(d.Length() / 8f);
        for (int i = 1; i < n; i++)
        {
            Vector2 q = from + d * (i / (float)n);
            int x = (int)(q.X / 16), y = (int)(q.Y / 16);
            if (x >= x0 && x <= x1 && y >= top && y < floor) continue;
            if (Solid(x, y)) return false;
        }
        return true;
    }

    /// <summary>
    /// The solid tiles to mine so that half the floor at `site` sees the pillar: on the lines from the floor
    /// points with the fewest tiles in the way (the Stardust pillar floats over the campaign's old sky bridge,
    /// which hides it from every floor in the valley under it). Empty when half already see it.
    /// </summary>
    public static List<Point> Window(int type, Point site)
    {
        var cells = new List<Point>();
        NPC pillar = Find(type);
        if (pillar == null) return cells;
        int x0 = site.X - Half, x1 = site.X + Half, f = site.Y;
        var lines = new List<List<Point>>();
        for (int x = x0 + 5; x <= x1 - 5; x += 6)
        {
            var on = new List<Point>();
            Vector2 from = new(x * 16 + 8, (f - 3) * 16), d = pillar.Center - from;
            int n = (int)(d.Length() / 8f);
            for (int i = 1; i < n; i++)
            {
                Vector2 q = from + d * (i / (float)n);
                Point c = new((int)(q.X / 16), (int)(q.Y / 16));
                if (c.X >= x0 && c.X <= x1 && c.Y >= f - Height && c.Y < f) continue;
                if (Solid(c.X, c.Y) && !on.Contains(c)) on.Add(c);
            }
            lines.Add(on);
        }
        var set = new HashSet<Point>();
        foreach (var on in lines.OrderBy(l => l.Count).Take(lines.Count / 2 + 1))
            foreach (Point c in on) set.Add(c);
        cells.AddRange(set.OrderBy(c => c.X).ThenBy(c => c.Y));
        return cells;
    }

    /// <summary>
    /// The floor (center column, floor row) for the pillar of this type: within 160 tiles of it either way,
    /// both ends within 240 tiles of it (the zone is 250), the cheapest to dig and fill with at least half the
    /// floor in sight of the pillar; no dungeon, liquid or town in the box. Failing that (the Stardust pillar
    /// over the old bridge), the one cheapest to dig plus to open a window through what hides the pillar.
    /// </summary>
    public static Point? Site(int type, out string why)
    {
        Point? site = Site(type, true, out why);
        if (site != null) return site;
        string strict = why;
        site = Site(type, false, out why);
        why += $" (no floor in sight: {strict})";
        return site;
    }

    private static Point? Site(int type, bool needSight, out string why)
    {
        why = "";
        NPC pillar = Find(type);
        if (pillar == null)
        {
            why = "no pillar";
            return null;
        }
        Vector2 aim = pillar.Center;
        int px = (int)(aim.X / 16), py = (int)(aim.Y / 16);
        Point? best = null;
        float bestCost = float.MaxValue;
        int[] rejected = new int[4];
        float bestSight = 0f;
        for (int off = 0; off <= 160; off += 3)
        foreach (int dir in new[] { 1, -1 })
        {
            if (off == 0 && dir < 0) continue;
            int c = px + dir * off, x0 = c - Half, x1 = c + Half;
            if (!WorldGen.InWorld(x0, 60, 45) || !WorldGen.InWorld(x1, 60, 45)) continue;
            int g0 = Ground(x0), g1 = Ground(x1);
            for (int f = Math.Max(g0, g1) - 1; f <= Math.Min(g0, g1) + 12; f++)
            {
                if (f < 100 || f > Main.worldSurface) continue;
                if (Math.Max(Vector2.Distance(new Vector2(x0, f), new Vector2(px, py)), Vector2.Distance(new Vector2(x1, f), new Vector2(px, py))) > 240f)
                {
                    rejected[0]++;
                    continue;
                }
                float cost = 0f;
                bool bad = false;
                for (int x = x0; x <= x1 && !bad && cost < bestCost; x++)
                {
                    if (!Solid(x, f)) cost += 3;
                    for (int y = f - Height; y < f; y++)
                    {
                        Tile t = Main.tile[x, y];
                        if (t.HasTile && Main.tileDungeon[t.TileType] || Main.wallDungeon[t.WallType] || t.LiquidAmount > 0) bad = true;
                        // Town houses (their walls) stay.
                        if (Main.wallHouse[t.WallType]) bad = true;
                        if (Solid(x, y)) cost++;
                    }
                }
                if (bad)
                {
                    rejected[1]++;
                    continue;
                }
                if (cost >= bestCost) continue;
                int seen = 0, points = 0;
                for (int x = x0 + 5; x <= x1 - 5; x += 12)
                {
                    points++;
                    if (Sees(new Vector2(x * 16 + 8, (f - 3) * 16), aim, x0, x1, f - Height, f)) seen++;
                }
                float sight = seen / (float)points;
                if (sight < 0.5f && needSight)
                {
                    rejected[2]++;
                    bestSight = Math.Max(bestSight, sight);
                    continue;
                }
                // Less sight costs like digging (a third of the floor out of sight ~ a 60-tile hill); a tile to
                // mine for a window like 20 to dig (it is up in the air).
                cost += (1f - sight) * 3000f;
                if (sight < 0.5f) cost += 20f * Window(type, new Point(c, f)).Count;
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = new Point(c, f);
                    why = $"cost {cost:F0}, sight {sight:F2}";
                }
            }
        }
        if (best == null) why = $"rejected: zone {rejected[0]}, dungeon/liquid/house {rejected[1]}, out of sight {rejected[2]} (best sight {bestSight:F2})";
        return best;
    }

    public static object Describe() => new[] { NPCID.LunarTowerVortex, NPCID.LunarTowerSolar, NPCID.LunarTowerStardust, NPCID.LunarTowerNebula }
        .Select(t => { Point? s = Site(t, out string why); return new { type = t, site = s is Point q ? new[] { q.X, q.Y } : null, why }; }).ToArray();
}
