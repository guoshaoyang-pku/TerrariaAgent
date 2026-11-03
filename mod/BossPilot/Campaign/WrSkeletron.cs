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

    /// <summary>The perch is reached with the grappling hook (wr_perch; no ladder, Levels 0), as the WR did.</summary>
    public static bool Hook;

    public static bool Ready => Floor > 0 && (Hook || Rows.Length > 0);

    /// <summary>The standing row on top of the ledge.</summary>
    public static int Top => Hook ? LedgeRow - 1 : StandRow(Levels);
    public static int Levels => Rows.Length;

    /// <summary>Standing row on level k (0 = the floor).</summary>
    public static int StandRow(int k) => k == 0 ? Floor : Rows[k - 1] - 1;

    public static int PlatformRow(int k) => Rows[k - 1];

    public static int Col(int i) => Pillar + Dir * i;

    /// <summary>The ladder's climbing column (jumped up through), and the floor column the pilot waits on under the ledge.</summary>
    public static int Climb => Hook ? HookX : Col(Math.Min(2, Width));

    /// <summary>Where the hook is fired from: a column out from the drop column when that is open the whole way (the pull
    /// then slides up the perch's outer face; from the drop column the body overlaps the perch and hangs under it).</summary>
    public static int HookX;
    public static int WaitX => LedgeX - Dir;

    /// <summary>Where the pilot waits for the blasts: the drop column, moved WaitShift columns out (searched, sk:wr wx=).</summary>
    public static int WaitShift;
    public static int StandX => WaitX - Dir * WaitShift;

    /// <summary>The volley's column: up to four tiles in from the ledge's edge where the brick runs on (sticks thrown at the
    /// feet land up to a tile and a half toward the edge: from the edge brick they rolled off into the drop, wr5, and from
    /// two in, one of four, wr9); the blast's 250 px still reach the head over the wait column.</summary>
    public static int ThrowX;

    /// <summary>Walkable columns from c along dir on the floor near row f (steps of a row), up to 30.</summary>
    public static int Run(int c, int f, int dir)
    {
        int n = 0, y = f;
        for (int x = c + dir; n < 30; x += dir)
        {
            int ny = -1;
            foreach (int dy in new[] { 0, -1, 1 })
                if (!Navigator.SolidTile(x, y + dy) && !Navigator.SolidTile(x, y + dy - 1) && !Navigator.SolidTile(x, y + dy - 2) && Navigator.SolidTile(x, y + dy + 1)) { ny = y + dy; break; }
            if (ny < 0) break;
            y = ny;
            n++;
        }
        return n;
    }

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
        WrSkel.Hook = false;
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

/// <summary>
/// Route type "wr_perch", before the summon (a scan, no time): the WR's geometry (docs/kb/wr_runs/skeletron_trace on
/// claude/wr-video-research-b5af36, 5ac3292): a dungeon-brick perch 8-22 rows (16 preferred) over a floor above the surface line
/// (his parapet, 16 up, over the entrance corridor; never a floor deeper in the dungeon, where the Guardian spawns: wr
/// bench round 2 lost 7 of 14 s55 fights to it), the column beside the perch's edge open from the floor to it (the drop,
/// and the hook's line up), and a runway on that floor for the retreat volley (longer scored better). Nearest to the Old
/// Man wins. The fight's sk:wr climbs it with the grappling hook.
/// </summary>
internal sealed class WrPerchTask : Step
{
    private string note;

    public override void Start(Player p) { }

    public override void Control(Player p)
    {
        NPC man = null;
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.OldMan) man = n;
        if (man == null) { Result = NPC.downedBoss3 ? "success" : "fail: no Old Man"; return; }
        int ox = (int)(man.Center.X / 16f), oy = (int)((man.Bottom.Y - 2f) / 16f);
        int best = int.MaxValue, found = 0;
        var why = new Dictionary<string, int>();
        void No(string r) => why[r] = why.GetValueOrDefault(r) + 1;
        var drops = new List<string>();
        (int x, int y, int s, int f, int run) pick = default;
        for (int x = ox - 70; x <= ox + 70; x++)
        for (int y = oy - 30; y <= oy + 10; y++)
        {
            if (!WorldGen.InWorld(x, y, 30)) continue;
            Tile t = Main.tile[x, y];
            if (!t.HasTile || !Main.tileDungeon[t.TileType] || Navigator.SolidTile(x, y - 1) || Navigator.SolidTile(x, y - 2) || Navigator.SolidTile(x, y - 3)) continue;
            foreach (int s in new[] { 1, -1 })
            {
                // s: from the open edge column into the brick.
                int c = x - s;
                // Platforms are no edge and no floor: the drop and the hook pass them (wh1: a dungeon shelf row
                // beside s55_9's corridor edge).
                if (Hard(c, y) || !Navigator.SolidTile(x + s, y)) { No("no edge"); continue; }
                int r = y;
                while (r < y + 24 && !Hard(c, r + 1) && Main.tile[c, r].LiquidAmount == 0) r++;
                int f = r;
                if (f - y < 8 || f - y > 22) { No(f - y < 8 ? "drop < 8" : "drop > 22"); drops.Add($"{x},{y}{(s > 0 ? "+" : "-")}{f - y}"); continue; }
                // Above the surface line: below it, in the dungeon, the Guardian spawns (Player.ZoneDungeon).
                if (f >= Main.worldSurface - 2) { No("floor under the surface line"); continue; }
                int run = WrSkel.Run(c, f, -1) + WrSkel.Run(c, f, 1) + 1;
                if (run < 1) { No("no floor"); continue; }
                found++;
                // Nearest, and the WR's 16 up preferred (the head hovers ~16 over the feet).
                int score = Math.Abs(x - ox) + 3 * Math.Abs(f - y - 16) + 3 * Math.Max(0, 16 - run);
                if (score < best) { best = score; pick = (x, y, s, f, run); }
            }
        }
        // The entrance as text (B dungeon brick, # other solid, - platform, ~ liquid, O the Old Man, _ the surface line).
        map = [];
        for (int y = oy - 30; y <= oy + 25; y++)
        {
            var row = new System.Text.StringBuilder($"{y,4} ");
            for (int x = ox - 60; x <= ox + 60; x++)
            {
                Tile t = Main.tile[x, y];
                row.Append(x == ox && y == oy ? 'O' : t.HasTile && Main.tileDungeon[t.TileType] ? 'B' : t.HasTile && TileID.Sets.Platforms[t.TileType] ? '-'
                    : Navigator.SolidTile(x, y) ? '#' : t.LiquidAmount > 0 ? '~' : y == (int)Main.worldSurface ? '_' : '.');
            }
            map.Add(row.ToString());
        }
        // The entrance as text (B dungeon brick, # other solid, - platform, ~ liquid, O the Old Man, _ the surface line).
        map = [];
        for (int y = oy - 30; y <= oy + 25; y++)
        {
            var row = new System.Text.StringBuilder($"{y,4} ");
            for (int x = ox - 60; x <= ox + 60; x++)
            {
                Tile t = Main.tile[x, y];
                row.Append(x == ox && y == oy ? 'O' : t.HasTile && Main.tileDungeon[t.TileType] ? 'B' : t.HasTile && TileID.Sets.Platforms[t.TileType] ? '-'
                    : Navigator.SolidTile(x, y) ? '#' : t.LiquidAmount > 0 ? '~' : y == (int)Main.worldSurface ? '_' : '.');
            }
            map.Add(row.ToString());
        }
        if (best == int.MaxValue) { Result = $"fail: no brick perch 8-22 over a floor above the surface line (Old Man {ox},{oy}; {string.Join(", ", why.Select(kv => $"{kv.Key} {kv.Value}"))}; drops {string.Join(" ", drops)})"; return; }
        WrSkel.LedgeX = pick.x;
        WrSkel.LedgeRow = pick.y;
        WrSkel.Dir = pick.s;
        WrSkel.Floor = pick.f;
        WrSkel.Pillar = pick.x - 2 * pick.s;
        WrSkel.Width = 1;
        WrSkel.Rows = [];
        WrSkel.Hook = true;
        WrSkel.ThrowX = pick.x;
        // The hook's stand: 4-5 columns out where the column is open down to a floor within 6 rows of the drop's and the
        // perch's edge within 290 px of the top of a jump there, so the pull's line clears the overhang's outer corner (from closer it hangs the
        // pilot under it: s47's perch is the roof's 4-row eave over a 14-row corridor, wi1); else the drop column.
        WrSkel.HookX = pick.x - pick.s;
        foreach (int k in new[] { 5, 4, 3, 2 })
        {
            int o = pick.x - k * pick.s, fo = pick.y - 2;
            while (fo < pick.f + 4 && !Hard(o, fo + 1)) fo++;
            bool clear = true;
            for (int y = pick.y - 2; y <= fo && clear; y++) clear = !Hard(o, y);
            if (!clear || !Hard(o, fo + 1) || Math.Abs(fo - pick.f) > 6) continue;
            // Fired near the top of a jump (~5 rows up).
            if (Vector2.Distance(new Vector2(o + 0.5f, fo - 6.5f), new Vector2(pick.x + 0.5f, pick.y + 0.5f)) * 16f > 290f) continue;
            WrSkel.HookX = o;
            break;
        }
        for (int k = 3; k >= 1; k--)
        {
            int tx = pick.x + pick.s * k;
            if (Enumerable.Range(1, k).All(j => Main.tileDungeon[Main.tile[pick.x + pick.s * j, pick.y].TileType] && Navigator.SolidTile(pick.x + pick.s * j, pick.y))
                && !Navigator.SolidTile(tx, pick.y - 1) && !Navigator.SolidTile(tx, pick.y - 2)) { WrSkel.ThrowX = tx; break; }
        }
        // The perch's surroundings as text (the same legend as the failure map; P the perch tile, F the floor under the edge).
        map = [];
        for (int y = pick.y - 8; y <= pick.f + 3; y++)
        {
            var row = new System.Text.StringBuilder($"{y,4} ");
            for (int x = pick.x - 14; x <= pick.x + 14; x++)
            {
                Tile t = Main.tile[x, y];
                row.Append(x == pick.x && y == pick.y ? 'P' : x == pick.x - pick.s && y == pick.f ? 'F' : t.HasTile && Main.tileDungeon[t.TileType] ? 'B'
                    : t.HasTile && TileID.Sets.Platforms[t.TileType] ? '-' : Navigator.SolidTile(x, y) ? '#' : t.LiquidAmount > 0 ? '~' : '.');
            }
            map.Add(row.ToString());
        }
        note = $"perch {pick.x},{pick.y} (throw at {WrSkel.ThrowX}, hook from {WrSkel.HookX}), floor {WrSkel.WaitX},{pick.f} ({pick.f - pick.y} up), runway {pick.run}, {found} candidates (Old Man {ox},{oy})";
        Nav.Log?.Invoke("wr perch: " + note);
        Result = "success";
    }

    private static bool Hard(int x, int y) => Navigator.SolidTile(x, y) && !TileID.Sets.Platforms[Main.tile[x, y].TileType];

    public override object Detail => new { note, map };
    private List<string> map;
}
