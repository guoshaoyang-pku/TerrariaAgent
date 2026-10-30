using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Read-only world/recipe dump for planning a route ("probe" segment): the recipes of the listed items as
/// tModLoader has them (ingredients, groups, stations), the starting state, altars and trees near spawn.
/// </summary>
internal sealed class ProbeTask(List<string> items, string outDir) : Step
{
    public override void Start(Player p)
    {
        var recipes = new Dictionary<string, object>();
        foreach (string name in items)
        {
            if (!ItemID.Search.TryGetId(name, out int id)) continue;
            recipes[name] = CraftPlan.RecipesFor(id).Select(r => new
            {
                stack = r.createItem.stack,
                ingredients = r.requiredItem.Where(i => i.type > 0).Select(i => $"{Bag.Name(i.type)} x{i.stack}").ToArray(),
                groups = r.acceptedGroups.Select(g => RecipeGroup.recipeGroups.TryGetValue(g, out var rg) ? rg.GetText() : g.ToString()).ToArray(),
                stations = r.requiredTile.Where(t => t >= 0).Select(CraftPlan.TileName).ToArray(),
            }).ToArray();
        }
        int altars = 0, trees = 0;
        var altarList = new List<int[]>();
        for (int x = 45; x < Main.maxTilesX - 45; x++)
        for (int y = 40; y < Main.UnderworldLayer; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.HasTile && t.TileType == TileID.DemonAltar && t.TileFrameX % 54 == 0 && t.TileFrameY % 36 == 0)
            {
                altars++;
                altarList.Add([x, y, y - Landmarks.SurfaceY(x)]);
            }
            if (System.Math.Abs(x - Main.spawnTileX) < 160 && ChopTask.IsTrunk(x, y)) trees++;
        }
        var info = new
        {
            spawn = new[] { Main.spawnTileX, Main.spawnTileY },
            world = new { Main.maxTilesX, Main.maxTilesY, surface = (int)Main.worldSurface, rock = (int)Main.rockLayer, WorldGen.crimson, Main.GameMode, seed = Main.ActiveWorldFileData?.SeedText,
                invasion = new { type = Main.invasionType, size = Main.invasionSize, start = Main.invasionSizeStart, x = (int)Main.invasionX, NPC.downedPirates, NPC.downedGoblins },
                mechs = new { NPC.downedMechBoss1, NPC.downedMechBoss2, NPC.downedMechBoss3 }, bulbs = Bulbs(), temple = Temple(), life_fruit = LifeFruit(), dungeon = Dungeon(), towers = Towers(), pillar_sites = PillarArena.Describe() },
            time = new { Main.dayTime, Main.time },
            town = Main.npc.Where(n => n.active && n.townNPC).Select(n => new { n.type, name = Lang.GetNPCNameValue(n.type), x = (int)(n.Center.X / 16), y = (int)(n.Center.Y / 16), home = new[] { n.homeTileX, n.homeTileY } }).ToArray(),
            altars,
            altar_list = altarList.OrderBy(a => System.Math.Abs(a[0] - Main.spawnTileX)).ToArray(),
            trees_near_spawn = trees,
            player = new { life = p.statLifeMax, inv = Bag.Counts(p).ToDictionary(kv => Bag.Name(kv.Key), kv => kv.Value) },
            landmarks = Landmarks.Info(),
            orbs = Orbs(),
            recipes,
        };
        File.WriteAllText(Path.Combine(outDir, "probe.json"), JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(outDir, "orb_maps.txt"), OrbMaps());
        if (templeMap != null) File.WriteAllText(Path.Combine(outDir, "temple_map.txt"), templeMap);
        if (dungeonMap != null) File.WriteAllText(Path.Combine(outDir, "dungeon_map.txt"), dungeonMap);
        File.WriteAllText(Path.Combine(outDir, "evil_grid.txt"), Grid(Landmarks.Spans().Where(s => s.Biome is "corruption" or "crimson")));
        File.WriteAllText(Path.Combine(outDir, "hell_grid.txt"), HellGrid());
        File.WriteAllText(Path.Combine(outDir, "world_map.txt"), WorldMap());
        Result = "success";
    }

    public override void Control(Player p) { }

    /// <summary>Top-left tiles of the Shadow Orbs / Crimson Hearts (2x2, tile 31).</summary>
    public static List<Microsoft.Xna.Framework.Point> OrbTiles()
    {
        var list = new List<Microsoft.Xna.Framework.Point>();
        for (int x = 45; x < Main.maxTilesX - 45; x++)
        for (int y = 40; y < Main.UnderworldLayer; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.HasTile && t.TileType == TileID.ShadowOrbs && t.TileFrameX % 36 == 0 && t.TileFrameY % 36 == 0) list.Add(new(x, y));
        }
        return list;
    }

    private static object Orbs() => OrbTiles().Select(o =>
    {
        int surf = Landmarks.SurfaceY(o.X);
        int evil = 0, solidAbove = int.MaxValue;
        for (int x = o.X - 7; x <= o.X + 8; x++)
        for (int y = o.Y - 7; y <= o.Y + 8; y++)
            if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType is TileID.Ebonstone or TileID.Demonite or TileID.Crimstone or TileID.Crimtane) evil++;
        // The clearest column up to the surface within 6 tiles to each side (solid tiles in the way).
        for (int x = o.X - 6; x <= o.X + 7; x++)
        {
            int n = 0;
            for (int y = Landmarks.SurfaceY(x); y < o.Y; y++)
                if (Navigator.SolidTile(x, y)) n++;
            solidAbove = System.Math.Min(solidAbove, n);
        }
        return new { x = o.X, y = o.Y, surface = surf, depth = o.Y - surf, evil_tiles = evil, solid_above = solidAbove, from_spawn = o.X - Main.spawnTileX };
    }).ToArray();

    /// <summary>Tile classes (as in OrbMaps) over each evil span +-40 columns, rows 150..600, for offline route checks.</summary>
    private static string Grid(IEnumerable<Landmarks.Span> spans)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var s in spans)
        {
            int x0 = s.X0 - 40, x1 = s.X1 + 40, y0 = 150, y1 = 600;
            sb.AppendLine($"grid {x0} {y0} {x1} {y1}");
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++) sb.Append(Cell(x, y));
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    /// <summary>The underworld across the world (H hellstone, A ash, B bricks of the ruined houses, L lava, = other solid).</summary>
    private static string HellGrid()
    {
        var sb = new System.Text.StringBuilder();
        int x0 = 60, x1 = Main.maxTilesX - 60, y0 = Main.UnderworldLayer - 20, y1 = Main.maxTilesY - 20;
        sb.AppendLine($"grid {x0} {y0} {x1} {y1}");
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                Tile t = Main.tile[x, y];
                char c = '.';
                if (t.HasTile && Main.tileSolid[t.TileType])
                    c = t.TileType switch { TileID.Hellstone => 'H', TileID.Ash => 'A', TileID.ObsidianBrick or TileID.HellstoneBrick => 'B', _ => TileID.Sets.Platforms[t.TileType] ? '-' : '=' };
                else if (t.HasTile) c = t.TileType == TileID.Hellforge ? 'F' : ',';
                else if (t.LiquidAmount > 0) c = t.LiquidType == LiquidID.Lava ? 'L' : '~';
                sb.Append(c);
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>
    /// The Lihzahrd Temple: altar, locked doors (Lihzahrd door style 11, frameY 594..647), brick extent,
    /// and chests holding Lihzahrd Power Cells.
    /// </summary>
    private static string templeMap;

    private static object Temple()
    {
        int bx0 = int.MaxValue, bx1 = -1, by0 = int.MaxValue, by1 = -1;
        var doors = new List<int[]>();
        int[] altar = null;
        for (int x = 40; x < Main.maxTilesX - 40; x++)
        for (int y = 40; y < Main.UnderworldLayer; y++)
        {
            Tile t = Main.tile[x, y];
            if (!t.HasTile) continue;
            if (t.TileType == TileID.LihzahrdBrick)
            {
                bx0 = System.Math.Min(bx0, x); bx1 = System.Math.Max(bx1, x);
                by0 = System.Math.Min(by0, y); by1 = System.Math.Max(by1, y);
            }
            if (t.TileType is TileID.ClosedDoor or TileID.OpenDoor && t.TileFrameY >= 594 && t.TileFrameY < 648)
                doors.Add([x, y, t.TileType, t.TileFrameX, t.TileFrameY]);
            if (t.TileType == TileID.LihzahrdAltar && t.TileFrameX == 0 && t.TileFrameY == 0) altar = [x, y];
        }
        var cells = new List<int[]>();
        foreach (Chest c in Main.chest)
        {
            if (c == null) continue;
            int n = c.item.Where(i => i != null && i.type == ItemID.LihzahrdPowerCell).Sum(i => i.stack);
            if (n > 0) cells.Add([c.x, c.y, n]);
        }
        var room = Campaign.Temple.Room();
        object roomInfo = null;
        if (room is { } r)
        {
            int spikes = 0;
            for (int x = r.left; x <= r.right; x++)
            for (int y = r.top; y <= r.floor; y++)
                if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.WoodenSpikes) spikes++;
            roomInfo = new { r.left, r.right, r.top, r.floor, spikes,
                openings = Campaign.Temple.Openings(r).Select(o => new[] { o.X, o.Y }).ToList() };
        }
        // The temple and 40 tiles around it: # Lihzahrd brick, = other solid, L open with Lihzahrd wall,
        // . other open, ~ liquid, D door, A altar, - platform, ^ spikes.
        if (bx1 > 0)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"x0 {bx0 - 40} y0 {by0 - 40}");
            for (int y = by0 - 40; y <= by1 + 40; y++)
            {
                for (int x = bx0 - 40; x <= bx1 + 40; x++)
                {
                    Tile t = Main.tile[x, y];
                    char c = t.HasTile && t.TileType == TileID.ClosedDoor ? 'D' : t.HasTile && t.TileType == TileID.LihzahrdAltar ? 'A'
                        : t.HasTile && t.TileType == TileID.WoodenSpikes ? '^' : t.HasTile && TileID.Sets.Platforms[t.TileType] ? '-'
                        : t.HasTile && t.TileType == TileID.PressurePlates ? 'P' : t.HasTile && t.TileType == TileID.Traps ? 'T'
                        : t.HasTile && t.TileType == TileID.LihzahrdBrick ? '#' : t.HasTile && Main.tileSolid[t.TileType] ? '='
                        : t.LiquidAmount > 0 ? '~' : t.WallType == WallID.LihzahrdBrickUnsafe ? 'L' : '.';
                    sb.Append(c);
                }
                sb.AppendLine();
            }
            templeMap = sb.ToString();
        }
        return new { altar, doors, bricks = new[] { bx0, by0, bx1, by1 }, cell_chests = cells, room = roomInfo };
    }

    /// <summary>The celestial pillars (lunar event): where they stand, their life and shields.</summary>
    private static object Towers() => new
    {
        NPC.LunarApocalypseIsUp, NPC.ShieldStrengthTowerSolar, NPC.ShieldStrengthTowerVortex, NPC.ShieldStrengthTowerNebula,
        NPC.ShieldStrengthTowerStardust, NPC.TowerActiveSolar, NPC.TowerActiveVortex, NPC.TowerActiveNebula, NPC.TowerActiveStardust,
        pillars = Main.npc.Where(n => n.active && n.type is NPCID.LunarTowerSolar or NPCID.LunarTowerVortex or NPCID.LunarTowerNebula or NPCID.LunarTowerStardust)
            .Select(n => new { n.type, name = Lang.GetNPCNameValue(n.type), x = (int)(n.Center.X / 16), y = (int)(n.Bottom.Y / 16), n.life, n.lifeMax, n.defense, ground = Landmarks.GroundY((int)(n.Center.X / 16)) }).ToArray(),
    };

    private static string dungeonMap;

    /// <summary>
    /// The dungeon door where the Cultist ritual chants (CultistRitual.TrySpawning at Main.dungeonX/Y): its
    /// timers, the NPCs there, and a map around it (# solid, B dungeon brick, = platform, w wall only, O the
    /// ritual's anchor tile).
    /// </summary>
    private static object Dungeon()
    {
        int dx = Main.dungeonX, dy = Main.dungeonY;
        var sb = new System.Text.StringBuilder();
        for (int y = dy - 45; y <= dy + 12; y++)
        {
            sb.Append($"{y,5} ");
            for (int x = dx - 100; x <= dx + 100; x++)
            {
                if (!WorldGen.InWorld(x, y, 2)) { sb.Append(' '); continue; }
                Tile t = Main.tile[x, y];
                char c = '.';
                if (x == dx && y == dy) c = 'O';
                else if (t.HasTile && TileID.Sets.Platforms[t.TileType]) c = '=';
                else if (t.HasTile && Main.tileDungeon[t.TileType]) c = 'B';
                else if (t.HasTile && Main.tileSolid[t.TileType]) c = '#';
                else if (t.WallType > 0) c = 'w';
                sb.Append(c);
            }
            sb.AppendLine();
        }
        dungeonMap = sb.ToString();
        var npcs = Main.npc.Where(n => n.active && System.Math.Abs(n.Center.X / 16 - dx) < 150 && System.Math.Abs(n.Center.Y / 16 - dy) < 80)
            .Select(n => new { n.type, name = Lang.GetNPCNameValue(n.type), x = (int)(n.Center.X / 16), y = (int)(n.Center.Y / 16) }).ToArray();
        var surface = new List<int>();
        var evil = new List<int>();
        var water = new List<int>();
        for (int x = System.Math.Max(50, dx - 400); x <= System.Math.Min(Main.maxTilesX - 50, dx + 400); x++)
        {
            int sy = Bosses.JungleTempleOcean.Arenas.Surface(x);
            surface.Add(sy);
            int e = 0, w = 0;
            for (int y = sy - 40; y < sy + 60; y++)
            {
                Tile t = Main.tile[x, y];
                if (t.HasTile && (TileID.Sets.Corrupt[t.TileType] || TileID.Sets.Crimson[t.TileType])) e++;
                if (y < sy && t.LiquidAmount > 0) w++;
            }
            evil.Add(e);
            water.Add(w);
        }
        return new { x = dx, y = dy, surface_x0 = System.Math.Max(50, dx - 400), surface, evil, water, Terraria.GameContent.Events.CultistRitual.delay, Terraria.GameContent.Events.CultistRitual.recheck,
            NPC.downedGolemBoss, NPC.downedBoss3, NPC.downedAncientCultist, npcs };
    }

    /// <summary>Life Fruit (tile 236, top-left frame) in the world.</summary>
    private static List<int[]> LifeFruit()
    {
        var found = new List<int[]>();
        for (int x = 40; x < Main.maxTilesX - 40; x++)
            for (int y = (int)Main.worldSurface; y < Main.UnderworldLayer; y++)
                if (Main.tile[x, y] is { HasTile: true, TileType: TileID.LifeFruit } t && t.TileFrameX % 36 == 0 && t.TileFrameY == 0)
                    found.Add([x, y]);
        return found;
    }

    /// <summary>Plantera's Bulbs (tile 238, top-left frame) in the world.</summary>
    private static List<int[]> Bulbs()
    {
        var found = new List<int[]>();
        for (int x = 40; x < Main.maxTilesX - 40; x++)
            for (int y = (int)Main.worldSurface; y < Main.UnderworldLayer; y++)
                if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.PlanteraBulb && Main.tile[x, y].TileFrameX == 0 && Main.tile[x, y].TileFrameY == 0)
                    found.Add([x, y]);
        return found;
    }

    /// <summary>
    /// The whole world, one char per tile, for siting shafts: . open air, ' air in front of a wall,
    /// s spider-nest wall, m/g marble/granite wall, = solid, # evil stone, M marble, G granite, J jungle,
    /// I ice/snow, D sand, H hellstone, O obsidian, X meteorite, - platform, w cobweb, A demon altar, , other tile,
    /// ~ water, L lava, h honey.
    /// </summary>
    private static string WorldMap()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"map {Main.maxTilesX} {Main.maxTilesY} surface {(int)Main.worldSurface} rock {(int)Main.rockLayer} hell {Main.UnderworldLayer} spawn {Main.spawnTileX} {Main.spawnTileY}");
        for (int y = 0; y < Main.maxTilesY; y++)
        {
            for (int x = 0; x < Main.maxTilesX; x++)
            {
                Tile t = Main.tile[x, y];
                char c;
                if (t.HasTile && TileID.Sets.Platforms[t.TileType]) c = '-';
                else if (t.HasTile && Main.tileSolid[t.TileType])
                    c = t.TileType switch
                    {
                        TileID.Hellstone => 'H',
                        TileID.Obsidian => 'O',
                        TileID.Meteorite => 'X',
                        TileID.Ebonstone or TileID.Crimstone or TileID.CorruptGrass or TileID.CrimsonGrass or TileID.Ebonsand or TileID.Crimsand => '#',
                        TileID.Marble => 'M',
                        TileID.Granite => 'G',
                        TileID.Mud or TileID.JungleGrass => 'J',
                        TileID.SnowBlock or TileID.IceBlock => 'I',
                        TileID.Sand or TileID.HardenedSand or TileID.Sandstone => 'D',
                        _ => '=',
                    };
                else if (t.HasTile) c = t.TileType == TileID.Cobweb ? 'w' : t.TileType == TileID.DemonAltar ? 'A' : ',';
                else if (t.LiquidAmount > 0) c = t.LiquidType switch { LiquidID.Lava => 'L', LiquidID.Honey => 'h', _ => '~' };
                else if (t.WallType == WallID.SpiderUnsafe) c = 's';
                else if (t.WallType == WallID.MarbleUnsafe) c = 'm';
                else if (t.WallType == WallID.GraniteUnsafe) c = 'g';
                else c = t.WallType > 0 ? '\'' : '.';
                sb.Append(c);
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static char Cell(int x, int y)
    {
        Tile t = Main.tile[x, y];
        if (t.HasTile && t.TileType == TileID.ShadowOrbs) return 'O';
        if (t.HasTile && t.TileType is TileID.Ebonstone or TileID.Crimstone) return '#';
        if (t.HasTile && t.TileType is TileID.Demonite or TileID.Crimtane) return 'D';
        if (t.HasTile && TileID.Sets.Platforms[t.TileType]) return '-';
        if (t.HasTile && Main.tileSolid[t.TileType]) return '=';
        if (t.HasTile && t.TileType is TileID.CorruptThorns or TileID.CrimsonThorns) return 't';
        if (t.HasTile) return ',';
        if (t.LiquidAmount > 0) return t.LiquidType == LiquidID.Lava ? 'L' : '~';
        return '.';
    }

    /// <summary>ASCII maps around each orb: # ebonstone/crimstone, D demonite/crimtane, = other solid, - platform, O orb, ~ liquid.</summary>
    private static string OrbMaps()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var o in OrbTiles())
        {
            int surf = Landmarks.SurfaceY(o.X);
            int y0 = System.Math.Min(surf, o.Y) - 12, y1 = o.Y + 12;
            sb.AppendLine($"orb at {o.X},{o.Y} (surface {surf}), columns {o.X - 30}..{o.X + 31}, rows {y0}..{y1}");
            for (int y = y0; y <= y1; y++)
            {
                sb.Append($"{y,5} ");
                for (int x = o.X - 30; x <= o.X + 31; x++)
                {
                    sb.Append(Cell(x, y));
                }
                sb.AppendLine();
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }
}

/// <summary>
/// Development check only (never in a campaign route): does NPC.SpawnOnPlayer place the Eye on this
/// headless server? It sets night and calls the spawn directly, so the cheat audit counts it.
/// </summary>
internal sealed class DevSpawnTest : Step
{
    private int t;

    public override void Start(Player p)
    {
        Main.dayTime = false;
        Main.time = 0;
        NPC.SpawnOnPlayer(p.whoAmI, NPCID.EyeofCthulhu);
    }

    public override void Control(Player p)
    {
        if (++t < 5) return;
        NPC eye = Main.npc.FirstOrDefault(n => n.active && n.type == NPCID.EyeofCthulhu);
        where = eye != null ? $"eye at {(int)(eye.Center.X / 16)},{(int)(eye.Center.Y / 16)}, player {(int)(p.Center.X / 16)},{(int)(p.Center.Y / 16)}" : null;
        Result = eye != null ? "success" : "fail: no eye";
        if (eye != null) eye.active = false;
    }

    private string where;
    public override object Detail => new { where };
}
