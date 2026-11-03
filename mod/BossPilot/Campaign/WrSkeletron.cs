using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// The WR's Skeletron (Sn0wMak3r 48:12, docs/kb/wr_runs/skeletron_trace on claude/wr-video-research-b5af36): sticks thrown
/// onto a ledge ~16 tiles over the floor, then the pilot drops to the floor under it; Skeletron's head hovers with its top
/// 250 px over the pilot's (NPC.AI aiStyle 11), so it sits in the pile when the 5 s fuses go off. His ledge is the dungeon's
/// brick parapet: before hardmode dynamite breaks every block but dungeon brick, chests, meteorite and hellstone
/// (Projectile.CanExplodeTile), and a ledge built of dirt or platforms let the sticks fall onto the pilot (wr0). So the
/// ledge here is a natural brick one by the Old Man, and the setup builds only the way up (he used a hook): a block pillar
/// two columns out on the open side and wooden platform rows between it and the ledge, ~4 rows apart, the top one level with
/// the brick (the pilot jumps up through them, and drops through with Down, his "S"). Shared with the plan's sk:wr executor.
/// </summary>
public static class WrSkel
{
    /// <summary>The floor's standing row under the ledge, the brick ledge (its column and tile row), the pillar's column, the
    /// side from the pillar toward the ledge (+1/-1), platform cells per row (Pillar + Dir*1 .. Pillar + Dir*Width).</summary>
    public static int Floor = -1, LedgeX, LedgeRow, Pillar, Dir, Width;

    /// <summary>Platform tile rows of levels 1..Levels; the last is the ledge's row.</summary>
    public static int[] Rows = [];

    public static bool Ready => Floor > 0 && Rows.Length > 0;
    public static int Levels => Rows.Length;

    /// <summary>Standing row on level k (0 = the floor).</summary>
    public static int StandRow(int k) => k == 0 ? Floor : Rows[k - 1] - 1;

    public static int PlatformRow(int k) => Rows[k - 1];

    public static int Col(int i) => Pillar + Dir * i;

    /// <summary>The ladder's climbing column (jumped up through), and the floor column the pilot waits on under the ledge.</summary>
    public static int Climb => Col(Math.Min(2, Width));
    public static int WaitX => LedgeX - Dir;

    /// <summary>The volley's column: up to four tiles in from the ledge's edge where the brick runs on (sticks thrown at the
    /// feet land up to a tile and a half toward the edge: from the edge brick they rolled off into the drop, wr5, and from
    /// two in, one of four, wr9); the blast's 250 px still reach the head over the wait column.</summary>
    public static int ThrowX;

    /// <summary>The next missing cell between level k and level k+1: the pillar up to k+1's platform row, then that row's
    /// platforms off the pillar (the builder's order, also the fight's repair of what its own sticks blew away).</summary>
    public static Point? Missing(int k, ICollection<Point> skip, out bool platform)
    {
        platform = false;
        int next = PlatformRow(k + 1);
        for (int y = StandRow(k); y >= next; y--)
            if (!Navigator.SolidTile(Pillar, y) && !skip.Contains(new Point(Pillar, y))) return new Point(Pillar, y);
        platform = true;
        for (int i = 1; i <= Width; i++)
        {
            Point c = new(Col(i), next);
            Tile t = Main.tile[c.X, c.Y];
            if (!(t.HasTile && TileID.Sets.Platforms[t.TileType]) && !skip.Contains(c)) return c;
        }
        return null;
    }

    /// <summary>One use toward placing `cell` (a Wood Platform or a bag block); false when out of them.</summary>
    public static bool Place(Player p, Point cell, bool platform)
    {
        int slot = platform ? Kit.PlatformSlot : Kit.BlockSlot;
        if (platform ? p.inventory[slot].type != ItemID.WoodPlatform || p.inventory[slot].stack <= 0 : Kit.Blocks(p) <= 0)
        {
            Bag.RefillBlocks(p);
            if (platform ? p.inventory[slot].stack <= 0 : Kit.Blocks(p) <= 0) return false;
        }
        if (p.itemAnimation == 0) p.selectedItem = slot;
        Navigator.Aim(cell);
        p.controlUseItem = p.selectedItem == slot;
        return true;
    }
}

/// <summary>
/// Route type "wr_skeleton_setup", before the summon (charged to the clock): the nearest brick ledge to the Old Man (a
/// dungeon brick with 3 rows of air over it) with a standing floor 12-20 rows straight under a column beside it and the
/// columns out to the pillar open between; then builds level by level: from level k the pillar cells up to the next
/// platform row and that row's platforms off the pillar, a jump up onto it, and so on to the ledge's row; then Down to the
/// floor and back to the Old Man. Blocks from the bag (BlockSlot) and Wood Platforms (PlatformSlot).
/// </summary>
internal sealed class WrSetupTask : Step
{
    private int level, jumpTicks, cellTicks, levelTicks;
    private bool down, back;
    private Point? current;
    private readonly HashSet<Point> bad = [];
    private string note;
    private int ox, oy;

    public override void Start(Player p)
    {
        NPC man = null;
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.OldMan) man = n;
        if (man == null) { Result = NPC.downedBoss3 ? "success" : "fail: no Old Man"; return; }
        ox = (int)(man.Center.X / 16f);
        oy = (int)((man.Bottom.Y - 2f) / 16f);
        int best = int.MaxValue;
        var why = new List<string>();
        (int lx, int ly, int fx, int fy, int pc, int s)? chosen = null;
        for (int x = ox - 60; x <= ox + 60; x++)
        for (int y = oy - 40; y <= oy + 10; y++)
        {
            if (!WorldGen.InWorld(x, y, 30) || Math.Abs(x - ox) >= best) continue;
            Tile t = Main.tile[x, y];
            if (!t.HasTile || !Main.tileDungeon[t.TileType] || Navigator.SolidTile(x, y - 1) || Navigator.SolidTile(x, y - 2) || Navigator.SolidTile(x, y - 3)) continue;
            foreach (int dx in new[] { -1, 1, -2, 2 })
            {
                int c = x + dx, g = -1;
                for (int k = 12; k <= 20 && g < 0; k++)
                    if (!Navigator.SolidTile(c, y + k - 1) && !Navigator.SolidTile(c, y + k - 2) && Navigator.SolidTile(c, y + k)) g = y + k - 1;
                if (g < 0) continue;
                int s = Math.Sign(x - c);
                bool ok = false;
                for (int k = 1; k <= 3 && !ok; k++)
                {
                    int pc = c - k * s;
                    // The pillar on ground up to 8 rows higher (a slope; its cells there are ground already) or 1 lower.
                    int gp = Ground(pc, g);
                    if (gp < 0 || gp > g + 1 || gp < g - 8) { why.Add($"({x},{y}) k{k}: pillar floor {gp} vs {g}"); continue; }
                    LedgeAt(x, y, c, g, pc, s);
                    // The pillar's and the climbing column's whole height clear, and every platform cell (the brick wall
                    // under a ledge is fine: nothing goes there).
                    string bad = !Clear(pc, pc, y - 3, Math.Min(g, gp)) ? "pillar column" : !Clear(WrSkel.Climb, WrSkel.Climb, y - 3, g) ? "climbing column" : null;
                    for (int r = 1; r <= WrSkel.Levels && bad == null; r++)
                        if (!Clear(WrSkel.Col(1), WrSkel.Col(WrSkel.Width), WrSkel.PlatformRow(r), WrSkel.PlatformRow(r))) bad = $"platform row {WrSkel.PlatformRow(r)}";
                    if (bad != null) { why.Add($"({x},{y}) k{k}: {bad}"); WrSkel.Floor = -1; continue; }
                    best = Math.Abs(x - ox);
                    chosen = (x, y, c, g, pc, s);
                    ok = true;
                }
                if (ok) break;
            }
        }
        if (chosen is var (clx, cly, cfx, cfy, cpc, cs)) LedgeAt(clx, cly, cfx, cfy, cpc, cs);
        if (best == int.MaxValue) { Result = $"fail: no brick ledge by the Old Man ({string.Join("; ", why.GetRange(0, Math.Min(6, why.Count)))})"; return; }
        note = $"ledge {WrSkel.LedgeX},{WrSkel.LedgeRow} (throw at {WrSkel.ThrowX}), floor {WrSkel.WaitX},{WrSkel.Floor} on {TileID.Search.GetName(Main.tile[WrSkel.WaitX, WrSkel.Floor + 1].TileType)}, pillar {WrSkel.Pillar}, platform rows [{string.Join(",", WrSkel.Rows)}] x{WrSkel.Width} (Old Man {ox},{oy})";
        Nav.Log?.Invoke("wr setup: " + note);
    }

    private static void LedgeAt(int lx, int ly, int fx, int fy, int pc, int s)
    {
        WrSkel.LedgeX = lx;
        WrSkel.LedgeRow = ly;
        WrSkel.Floor = fy;
        WrSkel.Pillar = pc;
        WrSkel.Dir = s;
        WrSkel.Width = Math.Abs(lx - pc) - 1;
        WrSkel.ThrowX = lx;
        foreach (int k in new[] { 4, 3, 2, 1 })
        {
            int tx = lx + s * k;
            if (Main.tileDungeon[Main.tile[tx, ly].TileType] && Main.tile[tx, ly].HasTile && !Navigator.SolidTile(tx, ly - 1) && !Navigator.SolidTile(tx, ly - 2)
                && Enumerable.Range(1, k).All(j => Navigator.SolidTile(lx + s * j, ly))) { WrSkel.ThrowX = tx; break; }
        }
        int h = fy - (ly - 1), n = (h + 3) / 4;
        WrSkel.Rows = new int[n];
        for (int k = 1; k <= n; k++) WrSkel.Rows[k - 1] = fy + 1 - (int)Math.Round(k * h / (double)n);
    }

    /// <summary>No solid tile or liquid in columns a..b (either order), rows top..bottom.</summary>
    private static bool Clear(int a, int b, int top, int bottom)
    {
        for (int x = Math.Min(a, b); x <= Math.Max(a, b); x++)
        for (int y = top; y <= bottom; y++)
            if (!WorldGen.InWorld(x, y, 20) || Navigator.SolidTile(x, y) || Main.tile[x, y].LiquidAmount > 0) return false;
        return true;
    }

    private bool Dungeonish(int x)
    {
        for (int k = -1; k <= 8; k++)
        {
            Tile t = Main.tile[x, oy - k];
            if (Main.wallDungeon[t.WallType] || t.HasTile && t.TileType is TileID.BlueDungeonBrick or TileID.GreenDungeonBrick or TileID.PinkDungeonBrick) return true;
        }
        return false;
    }

    private static int Ground(int x, int near)
    {
        for (int k = 0; k <= 10; k++)
            foreach (int y in new[] { near + k, near - k })
                if (WorldGen.InWorld(x, y, 30) && !Navigator.SolidTile(x, y) && !Navigator.SolidTile(x, y - 1) && Navigator.SolidTile(x, y + 1) && Main.tile[x, y].LiquidAmount == 0) return y;
        return -1;
    }

    public override void Control(Player p)
    {
        Tick++;
        if (Tick > 60 * 120) { Result = $"fail: setup unfinished at level {level} after 120 s"; return; }
        Point me = Navigator.NodeOf(p);
        if (back)
        {
            // Back to the Old Man, where the summon is.
            if (Math.Abs(p.Center.X / 16f - ox) <= 3f && Navigator.Grounded(p)) { Result = "success"; Nav.Log?.Invoke($"wr setup: built in {Tick / 60f:F0} s"); return; }
            if (Nav.Goal is not BoxGoal b || b.X0 != ox - 3) Nav.SetGoal(new BoxGoal(ox - 3, oy - 1, ox + 2, oy));
            Nav.Control(p);
            if (Nav.Failure != null) Result = "success";
            return;
        }
        if (down)
        {
            // Down through the platforms to the floor.
            p.controlDown = true;
            if (me.Y >= WrSkel.Floor && Navigator.Grounded(p) || ++jumpTicks > 240) back = true;
            return;
        }
        int stand = WrSkel.StandRow(level), sx = WrSkel.Climb;
        // Far from the build column (on the floor, coming from the Old Man): walk there first.
        if (Math.Abs(p.Center.X / 16f - (sx + 0.5f)) > 6f)
        {
            if (Nav.Goal is not BoxGoal g || g.X0 != sx) Nav.SetGoal(new BoxGoal(sx, WrSkel.Floor, sx, WrSkel.Floor));
            Nav.Control(p);
            if (Nav.Failure != null) Result = $"fail: cannot reach the ledge's floor: {Nav.Failure}";
            return;
        }
        // Off the level being built: get onto it (from the floor or the level below).
        if (me.Y > stand + 1 || Math.Abs(p.Center.X / 16f - (sx + 0.5f)) > 0.7f && Navigator.Grounded(p))
        {
            if (Math.Abs(p.Center.X / 16f - (sx + 0.5f)) > 0.7f)
            {
                p.controlRight = sx + 0.5f > p.Center.X / 16f;
                p.controlLeft = !p.controlRight;
                return;
            }
            // Under it: jump up through the platform row.
            p.controlJump = Navigator.Grounded(p) || p.jump > 0;
            if (++levelTicks > 600) Result = $"fail: cannot get up to level {level}";
            return;
        }
        levelTicks = 0;
        // On level `level`: the pillar up to the next row, then that row's platforms; at the top, done.
        if (level >= WrSkel.Levels)
        {
            down = true;
            jumpTicks = 0;
            return;
        }
        Point? cell = WrSkel.Missing(level, bad, out bool platform);
        if (cell == null)
        {
            level++;
            return;
        }
        if (current != cell) { current = cell; cellTicks = 0; }
        if (++cellTicks > 240) { bad.Add(cell.Value); return; }
        Brake(p);
        if (!WrSkel.Place(p, cell.Value, platform)) Result = $"fail: out of {(platform ? "platforms" : "blocks")}";
    }

    public override bool UsesItem => true;
    public override object Detail => new { note, level, seconds = Math.Round(Tick / 60.0, 1), skipped = bad.Count };
}
