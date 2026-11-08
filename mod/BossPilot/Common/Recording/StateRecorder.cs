using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Map;
using Terraria.ModLoader;

namespace BossPilot.Common.Recording;

/// <summary>
/// Compact state recording for headless runs, to be rendered into video later
/// (scripts/render_recording.py). Set BOSSPILOT_RECORD to a folder and each server process writes
/// one gzip stream there: a header with the game's own map colors, a keyframe of the whole tile
/// map, then every BOSSPILOT_RECORD_EVERY ticks (default 2) a frame with the pilot and every NPC
/// and projectile near it, tile changes around the pilot every 30 ticks, the clock every second,
/// and text marks (attempts, campaign segments). A frame is a few hundred bytes before
/// compression, so an hour of play is tens of MB; nothing is drawn while recording.
///
/// Records: u8 kind, i32 length, payload (little endian).
///   1 header   UTF-8 JSON (version, world, size, tile/wall palettes as [r,g,b] per type)
///   2 tiles    i32 x0, y0, w, h, then w*h cells (Cell)
///   3 diff     u32 tick, i32 n, then n x (u16 x, u16 y, Cell)
///   4 frame    u32 tick, player, u16 npcs x Npc, u16 projectiles x Proj
///   5 mark     u32 tick, UTF-8 text
///   6 clock    u32 tick, f32 Main.time, u8 dayTime
/// Cell: u16 tile (0 none, else type + 1; bit 15 actuated), u16 wall, u8 liquid (high 2 bits type, low 6 amount / 4).
/// </summary>
public sealed class StateRecorder : ModSystem
{
    public const int Version = 1;
    private const int DiffEvery = 30, DiffHalfW = 140, DiffHalfH = 85;
    private const float RangeX = 1400f, RangeY = 1400f;

    private static StateRecorder instance;
    private BinaryWriter w;
    private Stream file;
    private int every = 2;
    private uint tick;
    private ushort[] shadowTile, shadowWall;
    private byte[] shadowLiquid;
    private readonly MemoryStream buf = new();
    private BinaryWriter bw;
    private string pendingDir;

    public static bool Recording => instance?.w != null;

    public override void Load() => instance = this;

    public override void Unload()
    {
        Close();
        instance = null;
    }

    public override void OnWorldLoad()
    {
        string dir = Environment.GetEnvironmentVariable("BOSSPILOT_RECORD");
        if (string.IsNullOrEmpty(dir)) return;
        if (int.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_RECORD_EVERY"), out int e) && e > 0) every = e;
        pendingDir = dir;
    }

    public override void OnWorldUnload() => Close();

    /// <summary>Adds a text mark (attempt start, campaign segment, result) at the current tick.</summary>
    public static void Mark(string text)
    {
        StateRecorder r = instance;
        if (r == null) return;
        if (r.w == null && r.pendingDir != null && Main.LocalPlayer?.active == true)
        {
            r.Open(r.pendingDir);
            r.pendingDir = null;
        }
        if (r.w == null) return;
        r.Begin();
        r.bw.Write(r.tick);
        r.bw.Write(Encoding.UTF8.GetBytes(text));
        r.End(5);
    }

    public override void PostUpdateEverything()
    {
        if (global::BossPilot.Common.Headless.KernelFork.Active) return;
        if (pendingDir != null && Main.LocalPlayer?.active == true)
        {
            Open(pendingDir);
            pendingDir = null;
        }
        if (w == null) return;
        tick++;
        Player p = Main.LocalPlayer;
        if (tick % 60 == 1) Clock();
        if (tick % DiffEvery == 0) Diff((int)(p.Center.X / 16f), (int)(p.Center.Y / 16f));
        if (tick % every == 0) Frame(p);
    }

    private void Open(string dir)
    {
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"rec_{DateTime.Now:yyyyMMdd_HHmmss}_{Environment.ProcessId}.bprec");
        file = new GZipStream(File.Create(path), CompressionLevel.Optimal);
        w = new BinaryWriter(file);
        bw = new BinaryWriter(buf);
        Header();
        Keyframe();
        Mod.Logger.Info($"[BossPilot] recording to {path} every {every} ticks");
    }

    private void Close()
    {
        if (w == null) return;
        w.Flush();
        w.Dispose();
        file.Dispose();
        w = null;
        file = null;
        shadowTile = shadowWall = null;
        shadowLiquid = null;
    }

    private void Begin()
    {
        buf.SetLength(0);
        buf.Position = 0;
    }

    private void End(byte kind)
    {
        bw.Flush();
        w.Write(kind);
        w.Write((int)buf.Length);
        w.Write(buf.GetBuffer(), 0, (int)buf.Length);
    }

    private void Header()
    {
        int[][] tiles = new int[TileID.Count][], walls = new int[WallID.Count][];
        bool colors = Palette(tiles, walls);
        var head = new
        {
            version = Version, world = Main.worldName, seed = WorldGen.currentWorldSeed, crimson = WorldGen.crimson,
            width = Main.maxTilesX, height = Main.maxTilesY, every,
            surface = (int)Main.worldSurface, rock = (int)Main.rockLayer, underworld = Main.UnderworldLayer,
            mapColors = colors, tiles, walls,
        };
        Begin();
        bw.Write(JsonSerializer.SerializeToUtf8Bytes(head));
        End(1);
    }

    /// <summary>
    /// The minimap's colors per tile and wall type (MapHelper). A dedicated server never builds
    /// them, so they are built here; when that fails the renderer falls back to its own table.
    /// </summary>
    private static bool Palette(int[][] tiles, int[][] walls)
    {
        try
        {
            if (MapHelper.tileLookup == null) MapHelper.Initialize();
            for (int t = 0; t < tiles.Length; t++)
            {
                MapTile m = MapTile.Create(MapHelper.tileLookup[t], 255, 0);
                Color c = MapHelper.GetMapTileXnaColor(ref m);
                tiles[t] = [c.R, c.G, c.B];
            }
            for (int t = 0; t < walls.Length; t++)
            {
                MapTile m = MapTile.Create(MapHelper.wallLookup[t], 255, 0);
                Color c = MapHelper.GetMapTileXnaColor(ref m);
                walls[t] = [c.R, c.G, c.B];
            }
            return true;
        }
        catch (Exception)
        {
            for (int t = 0; t < tiles.Length; t++) tiles[t] = [128, 128, 128];
            for (int t = 0; t < walls.Length; t++) walls[t] = [60, 60, 60];
            return false;
        }
    }

    private static void Cell(int x, int y, out ushort tile, out ushort wall, out byte liquid)
    {
        Tile t = Main.tile[x, y];
        tile = t.HasTile ? (ushort)((t.TileType + 1) | (t.IsActuated ? 0x8000 : 0)) : (ushort)0;
        wall = t.WallType;
        liquid = t.LiquidAmount == 0 ? (byte)0 : (byte)((t.LiquidType & 3) << 6 | Math.Max(1, t.LiquidAmount >> 2));
    }

    private void Keyframe()
    {
        int W = Main.maxTilesX, H = Main.maxTilesY;
        shadowTile = new ushort[W * H];
        shadowWall = new ushort[W * H];
        shadowLiquid = new byte[W * H];
        // Row bands keep each record small enough for one buffer.
        for (int y0 = 0; y0 < H; y0 += 100)
        {
            int h = Math.Min(100, H - y0);
            Begin();
            bw.Write(0); bw.Write(y0); bw.Write(W); bw.Write(h);
            for (int y = y0; y < y0 + h; y++)
            for (int x = 0; x < W; x++)
            {
                Cell(x, y, out ushort tile, out ushort wall, out byte liquid);
                int i = y * W + x;
                shadowTile[i] = tile; shadowWall[i] = wall; shadowLiquid[i] = liquid;
                bw.Write(tile); bw.Write(wall); bw.Write(liquid);
            }
            End(2);
        }
    }

    private void Diff(int cx, int cy)
    {
        int W = Main.maxTilesX, H = Main.maxTilesY, n = 0;
        int x0 = Math.Max(0, cx - DiffHalfW), x1 = Math.Min(W - 1, cx + DiffHalfW);
        int y0 = Math.Max(0, cy - DiffHalfH), y1 = Math.Min(H - 1, cy + DiffHalfH);
        Begin();
        bw.Write(tick);
        bw.Write(0);
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            Cell(x, y, out ushort tile, out ushort wall, out byte liquid);
            int i = y * W + x;
            if (shadowTile[i] == tile && shadowWall[i] == wall && shadowLiquid[i] == liquid) continue;
            shadowTile[i] = tile; shadowWall[i] = wall; shadowLiquid[i] = liquid;
            bw.Write((ushort)x); bw.Write((ushort)y); bw.Write(tile); bw.Write(wall); bw.Write(liquid);
            n++;
        }
        if (n == 0) return;
        bw.Flush();
        long end = buf.Position;
        buf.Position = 4;
        bw.Write(n);
        bw.Flush();
        buf.Position = end;
        End(3);
    }

    private void Clock()
    {
        Begin();
        bw.Write(tick);
        bw.Write((float)Main.time);
        bw.Write((byte)(Main.dayTime ? 1 : 0));
        End(6);
    }

    private static short Rel(float d) => (short)Math.Clamp(d, short.MinValue, short.MaxValue);
    private static byte Half(int px) => (byte)Math.Clamp(px / 2, 1, 255);
    private static byte Angle(float r) => (byte)((int)Math.Round(r / MathHelper.TwoPi * 256f) & 255);

    private void Frame(Player p)
    {
        Begin();
        bw.Write(tick);
        Vector2 c = p.Center;
        bw.Write(c.X); bw.Write(c.Y);
        bw.Write(Rel(p.velocity.X * 100f)); bw.Write(Rel(p.velocity.Y * 100f));
        bw.Write((sbyte)p.direction);
        bw.Write((ushort)p.HeldItem.type);
        bw.Write((byte)Math.Min(p.itemAnimation, 255));
        bw.Write(Angle(p.itemRotation));
        bw.Write((ushort)Math.Max(0, p.statLife)); bw.Write((ushort)p.statLifeMax2);
        bw.Write((short)(p.mount.Active ? p.mount.Type : -1));
        bw.Write((byte)((p.dead ? 1 : 0) | (p.velocity.Y == 0f ? 2 : 0) | (p.immune ? 4 : 0) | (p.grappling[0] >= 0 ? 8 : 0)));

        long countAt = buf.Position;
        bw.Write((ushort)0);
        ushort n = 0;
        foreach (NPC npc in Main.npc)
        {
            if (!npc.active) continue;
            Vector2 d = npc.Center - c;
            if (Math.Abs(d.X) > RangeX || Math.Abs(d.Y) > RangeY) continue;
            bw.Write((ushort)npc.type); bw.Write(Rel(d.X)); bw.Write(Rel(d.Y));
            bw.Write(Half(npc.width)); bw.Write(Half(npc.height));
            bw.Write((byte)(npc.lifeMax > 0 ? Math.Clamp(npc.life * 255L / npc.lifeMax, 0, 255) : 0));
            bw.Write(Angle(npc.rotation));
            bw.Write((byte)((npc.boss ? 1 : 0) | (npc.friendly ? 2 : 0) | (npc.townNPC ? 4 : 0) | (npc.direction < 0 ? 8 : 0)));
            n++;
        }
        Patch(countAt, n);

        countAt = buf.Position;
        bw.Write((ushort)0);
        n = 0;
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active) continue;
            Vector2 d = pr.Center - c;
            if (Math.Abs(d.X) > RangeX || Math.Abs(d.Y) > RangeY) continue;
            bw.Write((ushort)pr.type); bw.Write(Rel(d.X)); bw.Write(Rel(d.Y));
            bw.Write(Half(pr.width)); bw.Write(Half(pr.height));
            bw.Write(Angle(pr.rotation));
            bw.Write((byte)((pr.hostile ? 1 : 0) | (pr.friendly ? 2 : 0) | (pr.owner == p.whoAmI ? 4 : 0)));
            n++;
        }
        Patch(countAt, n);
        End(4);
    }

    private void Patch(long at, ushort n)
    {
        bw.Flush();
        long end = buf.Position;
        buf.Position = at;
        bw.Write(n);
        bw.Flush();
        buf.Position = end;
    }
}
