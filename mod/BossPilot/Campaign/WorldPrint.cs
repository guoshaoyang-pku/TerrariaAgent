using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.ID;

namespace BossPilot.Campaign;

/// <summary>
/// What a checkpoint holds, as hashes: every tile column (block, wall, liquid, shape), the chests' contents, the
/// pilot's items and stats, the clock and the boss flags. Stored with the checkpoint and checked right after a reload
/// loads it: a reload is a full restore of the world and the player, and anything that does not match (a tile placed
/// or dug after the save, an item kept) counts in the cheat audit.
/// </summary>
public sealed class WorldPrint
{
    /// <summary>2: liquid-settled cells hashed by wall only (Settles). Columns of an older print are not comparable.</summary>
    public int Version { get; set; }
    public int[] Columns { get; set; }
    /// <summary>Liquid per type (water, lava, honey, shimmer), summed: a load settles moving liquid between neighbouring
    /// cells (rprobe2: 53 cells, every one a liquid amount, the totals kept), so liquid is compared in sum, not per cell.</summary>
    public long[] Liquid { get; set; }
    public int Chests { get; set; }
    public int Player { get; set; }
    public double Time { get; set; }
    public bool Day { get; set; }
    public int Flags { get; set; }
    /// <summary>Where the pilot stands (px) and its life and mana: a load is a snapshot restore (PilotState).</summary>
    public float[] Pos { get; set; }
    public int[] Life { get; set; }

    public static WorldPrint Take(Player p) => new()
    {
        Version = 2,
        Columns = Enumerable.Range(0, Main.maxTilesX).Select(Column).ToArray(),
        Liquid = Liquids(),
        Chests = Hash(Main.chest.Where(c => c != null).SelectMany(c => new[] { c.x, c.y }.Concat(c.item.SelectMany(i => new[] { i?.type ?? 0, i?.stack ?? 0 })))),
        Player = PlayerHash(p),
        Time = Main.time,
        Day = Main.dayTime,
        Flags = Hash(new[] { NPC.downedBoss1, NPC.downedBoss2, NPC.downedBoss3, NPC.downedSlimeKing, NPC.downedQueenBee, NPC.downedDeerclops, Main.hardMode }.Select(b => b ? 1 : 0)),
        Pos = [p.position.X, p.position.Y],
        Life = [p.statLife, p.statMana],
    };

    public static int PlayerHash(Player p) => Hash(p.inventory.Concat(p.armor).Concat(p.miscEquips).Concat(p.bank.item).Concat(p.bank2.item)
        .SelectMany(i => new[] { i?.type ?? 0, i?.stack ?? 0, i?.prefix ?? 0 }).Concat(new[] { p.statLifeMax, p.statManaMax }));

    private static long[] Liquids()
    {
        var l = new long[4];
        for (int x = 0; x < Main.maxTilesX; x++)
            for (int y = 0; y < Main.maxTilesY; y++)
            {
                Tile t = Main.tile[x, y];
                if (t.LiquidAmount > 0 && t.LiquidType < 4) l[t.LiquidType] += t.LiquidAmount;
            }
        return l;
    }

    private static int Column(int x)
    {
        unchecked
        {
            int h = 17;
            for (int y = 0; y < Main.maxTilesY; y++)
            {
                Tile t = Main.tile[x, y];
                h = h * 31 + t.WallType;
                if (Settles(t))
                {
                    h = h * 31 - 7;
                    continue;
                }
                h = h * 31 + (t.HasTile ? t.TileType + 1 : 0);
                h = h * 31 + ((int)t.Slope * 2 + (t.IsHalfBlock ? 1 : 0)) * 2 + (t.HasActuator ? 1 : 0);
            }
            return h;
        }
    }

    /// <summary>
    /// A cell the world load itself may change (WorldFile.LoadWorld settles liquid): liquid in it, a plant or vine in
    /// liquid (dropped or reframed on load), or what lava meeting water or honey makes. The checkpoints of the k_bones
    /// bench differed from their own prints only in such cells (s34: a lava film on the hell row turned to Obsidian on 37
    /// cells; s47/s55: moss, jungle plants and herbs in lava gone, a vine in water reshaped). The saved .wld and the print
    /// come from the same tick: the load moved them. These cells count by wall only; liquid is checked in sum (Liquid).
    /// </summary>
    private static bool Settles(Tile t) => t.LiquidAmount > 0 || t.HasTile && t.TileType is TileID.Obsidian or TileID.HoneyBlock or TileID.CrispyHoneyBlock;

    private static int Hash(IEnumerable<int> xs)
    {
        unchecked
        {
            int h = 17;
            foreach (int v in xs) h = h * 31 + v;
            return h;
        }
    }

    /// <summary>Every tile's fields, for the reload probe's tile-by-tile diff.</summary>
    public static void Dump(string path)
    {
        using var w = new System.IO.BinaryWriter(new System.IO.Compression.GZipStream(System.IO.File.Create(path), System.IO.Compression.CompressionLevel.Fastest));
        for (int x = 0; x < Main.maxTilesX; x++)
            for (int y = 0; y < Main.maxTilesY; y++)
            {
                Tile t = Main.tile[x, y];
                w.Write((short)(t.HasTile ? t.TileType : -1));
                w.Write(t.WallType);
                w.Write(t.LiquidAmount);
                w.Write((byte)(t.LiquidType * 16 + (int)t.Slope * 2 + (t.IsHalfBlock ? 1 : 0)));
            }
    }

    /// <summary>
    /// The tiles that differ from a checkpoint's Dump, split: `native` the game's own load did (a load settles liquid:
    /// lava meeting water turns to obsidian, plants in liquid are cut; a slope on a tile that is not solid is not saved:
    /// wrn17), every other one `foreign` (a tile placed or dug after the save). Lines for the first `max` of each.
    /// </summary>
    public static (int foreign, int native, List<string> lines) Classify(string path, int max = 20)
    {
        int foreign = 0, native = 0;
        var lines = new List<string>();
        using var r = new System.IO.BinaryReader(new System.IO.Compression.GZipStream(System.IO.File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress));
        for (int x = 0; x < Main.maxTilesX; x++)
            for (int y = 0; y < Main.maxTilesY; y++)
            {
                short type = r.ReadInt16(); ushort wall = r.ReadUInt16(); byte liq = r.ReadByte(), bits = r.ReadByte();
                Tile t = Main.tile[x, y];
                int now = t.HasTile ? t.TileType : -1, shape = (int)t.Slope * 2 + (t.IsHalfBlock ? 1 : 0);
                if (type == now && wall == t.WallType && (bits & 15) == shape) continue;
                bool liquid = liq > 0 || t.LiquidAmount > 0;
                bool slopeOnly = type == now && wall == t.WallType && now >= 0 && (!Main.tileSolid[now] || Main.tileFrameImportant[now]);
                // Lava meeting water on load leaves obsidian on a dry cell beside the meeting (wg_s47_4 on a node: five
                // cells along y 1054 over the settled ones at 1055, all liquid 0 in the dump).
                // (also over a plant the liquid cut: f8_s47_5, moss 184 -> obsidian at 2185,947; or furniture lava burns:
                // f13_s47_4, a Sawmill and a WorkBench 106/18 -> obsidian at 2210,1016; or a stalactite the load broke, g10_s47_1/3:
                // 165 -> obsidian at 2234,817 and 2243-2244,818, lava and water settling beside them in the shaft)
                bool obsidian = (type == -1 || type >= 0 && (Main.tileCut[type] || Main.tileLavaDeath[type] || Main.tileFrameImportant[type])) && now == TileID.Obsidian && Near(x, y, n => n.LiquidAmount > 0 || n.HasTile && n.TileType == TileID.Obsidian);
                // A liquid that settles on load breaks what it kills (a pot's lower cells took lava, fr_s308_1: the whole 2x2
                // pot gone, its dry upper cells too): a lava/water-death tile gone beside liquid.
                // An object goes whole (f25_s55_4: lava mid-flow at save, settled by the load into the hell bed's left column, its 8
                // cells gone, 3 of them out of Near's reach; a real save and quit does the same): the reach of its widest kind.
                bool drowned = type >= 0 && now == -1 && (Main.tileLavaDeath[type] || Main.tileWaterDeath[type])
                    && (Near(x, y, n => n.LiquidAmount > 0) || Main.tileFrameImportant[type] && Reach(x, y, 4));
                // The dry half of an object whose other half the load turned to obsidian (f33_s47_2: a 2-tall stalactite at
                // 2230,869-870, lava 41 in its lower cell at save, obsidian there after the settle, the top cell gone with it).
                drowned |= type >= 0 && now == -1 && Main.tileFrameImportant[type] && Near(x, y, n => n.HasTile && n.TileType == TileID.Obsidian);
                bool isNative = wall == t.WallType && (liquid || slopeOnly || obsidian || drowned);
                if (isNative) native++; else foreign++;
                if ((isNative ? native : foreign) <= max)
                    lines.Add($"{(isNative ? "native" : "FOREIGN")} {x},{y}: tile {type}->{now} wall {wall}->{t.WallType} liquid {liq}->{t.LiquidAmount} shape {bits & 15}->{shape}");
            }
        return (foreign, native, lines);
    }

    private static bool Reach(int x, int y, int r)
    {
        for (int i = -r; i <= r; i++)
        for (int j = -2; j <= 2; j++)
            if (WorldGen.InWorld(x + i, y + j, 2) && Main.tile[x + i, y + j].LiquidAmount > 0) return true;
        return false;
    }

    private static bool Near(int x, int y, Func<Tile, bool> f)
    {
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                if ((dx != 0 || dy != 0) && WorldGen.InWorld(x + dx, y + dy) && f(Main.tile[x + dx, y + dy])) return true;
        return false;
    }

    /// <summary>The tiles that differ from a Dump: (x, y, then, now), the first `max`.</summary>
    public static List<string> DiffDump(string path, int max = 40, bool liquids = true)
    {
        var d = new List<string>();
        using var r = new System.IO.BinaryReader(new System.IO.Compression.GZipStream(System.IO.File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress));
        int n = 0;
        for (int x = 0; x < Main.maxTilesX; x++)
            for (int y = 0; y < Main.maxTilesY; y++)
            {
                short type = r.ReadInt16(); ushort wall = r.ReadUInt16(); byte liq = r.ReadByte(), bits = r.ReadByte();
                Tile t = Main.tile[x, y];
                byte nb = (byte)(t.LiquidType * 16 + (int)t.Slope * 2 + (t.IsHalfBlock ? 1 : 0));
                bool settled = liq > 0 || type == TileID.Obsidian || type == TileID.HoneyBlock || type == TileID.CrispyHoneyBlock;
                if (!liquids && settled && Settles(t)) continue;
                if (type != (t.HasTile ? t.TileType : -1) || wall != t.WallType || (bits & 15) != (nb & 15) || liquids && (liq != t.LiquidAmount || bits != nb))
                {
                    if (n++ < max) d.Add($"{x},{y}: tile {type}->{(t.HasTile ? t.TileType : -1)} wall {wall}->{t.WallType} liquid {liq}/{bits >> 4}->{t.LiquidAmount}/{t.LiquidType} shape {bits & 15}->{nb & 15}");
                }
            }
        d.Insert(0, $"{n} tiles differ");
        return d;
    }

    /// <summary>What differs from `saved`, one line each (empty when the restore is exact).</summary>
    public List<string> Diff(WorldPrint saved)
    {
        var d = new List<string>();
        if (saved.Version < 2) d.Add("tiles: not compared (print from before version 2)");
        else if (saved.Columns?.Length == Columns.Length)
        {
            var cols = Enumerable.Range(0, Columns.Length).Where(x => Columns[x] != saved.Columns[x]).ToList();
            if (cols.Count > 0) d.Add($"tiles: {cols.Count} columns differ ({string.Join(",", cols.Take(12))}{(cols.Count > 12 ? ",…" : "")})");
        }
        else d.Add("tiles: world size differs");
        for (int i = 0; i < 4 && saved.Liquid != null; i++)
            if (Math.Abs(Liquid[i] - saved.Liquid[i]) > Math.Max(255 * 4, saved.Liquid[i] / 200))
                d.Add($"liquid {i}: {Liquid[i]} vs {saved.Liquid[i]}");
        if (Chests != saved.Chests) d.Add("chests differ");
        if (Player != saved.Player) d.Add("player items or stats differ");
        if (Math.Abs(Time - saved.Time) > 1 || Day != saved.Day) d.Add($"clock {Time:F0}/{Day} vs {saved.Time:F0}/{saved.Day}");
        if (Flags != saved.Flags) d.Add("boss flags differ");
        if (saved.Pos != null && Math.Abs(Pos[0] - saved.Pos[0]) + Math.Abs(Pos[1] - saved.Pos[1]) > 1f)
            d.Add($"pilot at {Pos[0] / 16f:F1},{Pos[1] / 16f:F1} vs {saved.Pos[0] / 16f:F1},{saved.Pos[1] / 16f:F1}");
        if (saved.Life != null && (Life[0] != saved.Life[0] || Life[1] != saved.Life[1]))
            d.Add($"life/mana {Life[0]}/{Life[1]} vs {saved.Life[0]}/{saved.Life[1]}");
        return d;
    }
}
