using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// The WR's Skeletron (Sn0wMak3r 48:12, docs/kb/wr_runs/skeletron_trace on claude/wr-video-research-b5af36): sticks thrown
/// onto a ledge ~16 tiles over the floor, then the pilot drops to the floor under it; Skeletron's head hovers with its top
/// 250 px over the pilot's (NPC.AI aiStyle 11), so it sits in the pile when the 5 s fuses go off. He used a dungeon
/// parapet and a grappling hook; our pilot has neither, so the setup builds the ledge: a block pillar beside an open
/// column near the Old Man and wooden platform rows every 4 rows off it up to 16 rows (the pilot jumps up through them and
/// drops through with Down, his "S"). The geometry is shared with the executor in the Skeletron plan (sk:wr).
/// </summary>
public static class WrSkel
{
    /// <summary>Standing row on the floor (air over solid), the pillar's column, the side the platforms reach (+1/-1).</summary>
    public static int Floor = -1, Pillar, Dir;

    /// <summary>Platform columns: Pillar + Dir*1 .. Pillar + Dir*Width.</summary>
    public const int Width = 5, Levels = 4, Step = 4;

    public static bool Ready => Floor > 0;

    /// <summary>Standing row on level k (0 = the floor, Levels = the top ledge).</summary>
    public static int StandRow(int k) => Floor - Step * k;

    /// <summary>The platform tile row of level k (1..Levels).</summary>
    public static int PlatformRow(int k) => Floor + 1 - Step * k;

    public static int Col(int i) => Pillar + Dir * i;
}

/// <summary>
/// Route type "wr_skeleton_setup", before the summon (charged to the clock): picks the spot (the first column pair out of
/// the dungeon's walls and bricks, either side of the Old Man, with floor under 6 columns and no solid tile in the 18 rows
/// over them), then builds level by level: from level k the pillar cells up to the next platform row and that row's
/// Width platforms off the pillar, a jump up onto it, and so on to the top; then Down to the floor and back to the Old Man.
/// Blocks from the bag (BlockSlot) and Wood Platforms (PlatformSlot).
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
        // Probe: dungeon-brick ledges (a brick with 3 rows of air over it) within 60 columns of the Old Man that have a
        // standing floor 13-18 rows straight under them (outside the bricks): the WR's parapet; dynamite cannot break
        // them before hardmode (Projectile.CanExplodeTile: tileDungeon).
        var ledges = new System.Text.StringBuilder();
        int found = 0;
        for (int x = ox - 60; x <= ox + 60; x++)
        for (int y = oy - 40; y <= oy + 10; y++)
        {
            if (!WorldGen.InWorld(x, y, 30)) continue;
            Tile t = Main.tile[x, y];
            if (!t.HasTile || !Main.tileDungeon[t.TileType] || Navigator.SolidTile(x, y - 1) || Navigator.SolidTile(x, y - 2) || Navigator.SolidTile(x, y - 3)) continue;
            foreach (int dx in new[] { -2, -1, 1, 2 })
            {
                int c = x + dx, g = -1;
                for (int k = 12; k <= 20 && g < 0; k++)
                    if (!Navigator.SolidTile(c, y + k - 1) && !Navigator.SolidTile(c, y + k - 2) && Navigator.SolidTile(c, y + k)) g = y + k - 1;
                bool open = g > 0;
                for (int yy = y; yy < g && open; yy++) if (Navigator.SolidTile(c, yy)) open = false;
                if (!open) continue;
                if (found++ < 12) ledges.Append($" ({x},{y})->floor({c},{g})");
                break;
            }
        }
        Nav.Log?.Invoke($"wr setup: {found} brick ledges over open floor near the Old Man {ox},{oy}:{ledges}");
        int toCenter = Main.dungeonX < Main.maxTilesX / 2 ? 1 : -1;
        foreach (int d in new[] { toCenter, -toCenter })
        {
            int from = ox + d * 2;
            while (Math.Abs(from - ox) < 40 && Dungeonish(from)) from += d;
            for (int x = from; Math.Abs(x - ox) < 60; x += d)
            {
                int f = Ground(x, oy);
                if (f < 0 || !Open(x, d, f)) continue;
                // The pillar on the far side, the platforms reaching back toward the Old Man: coming from his door the
                // pilot walks straight under the ledge (wr0: a pillar on the near side was a 16-row wall in the way).
                WrSkel.Floor = f;
                WrSkel.Pillar = x + d * WrSkel.Width;
                WrSkel.Dir = -d;
                note = $"pillar {x}, platforms {WrSkel.Col(1)}..{WrSkel.Col(WrSkel.Width)}, floor row {f}, top ledge row {WrSkel.PlatformRow(WrSkel.Levels)} (Old Man {ox},{oy})";
                Nav.Log?.Invoke("wr setup: " + note);
                return;
            }
        }
        Result = "fail: no open spot by the Old Man";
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

    /// <summary>The pillar column and Width platform columns: floor within a row of f, no solid tile 18 rows up, no liquid.</summary>
    private static bool Open(int x, int d, int f)
    {
        for (int i = 0; i <= WrSkel.Width; i++)
        {
            int c = x + d * i;
            if (Math.Abs(Ground(c, f) - f) > 1) return false;
            for (int y = f - 18; y <= f; y++)
                if (Navigator.SolidTile(c, y) || Main.tile[c, y].LiquidAmount > 0 || Main.tile[c, y].HasTile && TileID.Sets.Platforms[Main.tile[c, y].TileType]) return false;
        }
        return true;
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
        int stand = WrSkel.StandRow(level), sx = WrSkel.Col(2);
        // Far from the build column (on the floor, coming from the Old Man): walk there first.
        if (Math.Abs(p.Center.X / 16f - (sx + 0.5f)) > 6f)
        {
            if (Nav.Goal is not BoxGoal g || g.X0 != sx) Nav.SetGoal(new BoxGoal(sx, WrSkel.Floor, sx, WrSkel.Floor));
            Nav.Control(p);
            if (Nav.Failure != null) Result = $"fail: cannot reach the build column: {Nav.Failure}";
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
        int next = WrSkel.PlatformRow(level + 1);
        Point? cell = null;
        bool platform = false;
        for (int y = stand; y >= next && cell == null; y--)
            if (!Navigator.SolidTile(WrSkel.Pillar, y) && !bad.Contains(new Point(WrSkel.Pillar, y))) cell = new Point(WrSkel.Pillar, y);
        for (int i = 1; i <= WrSkel.Width && cell == null; i++)
        {
            Point c = new(WrSkel.Col(i), next);
            Tile t = Main.tile[c.X, c.Y];
            if (!(t.HasTile && TileID.Sets.Platforms[t.TileType]) && !bad.Contains(c)) { cell = c; platform = true; }
        }
        if (cell == null)
        {
            level++;
            return;
        }
        if (current != cell) { current = cell; cellTicks = 0; }
        if (++cellTicks > 240) { bad.Add(cell.Value); return; }
        Brake(p);
        int slot = platform ? Kit.PlatformSlot : Kit.BlockSlot;
        if (platform ? p.inventory[slot].type != ItemID.WoodPlatform || p.inventory[slot].stack <= 0 : Kit.Blocks(p) <= 0)
        {
            Bag.RefillBlocks(p);
            if (platform ? p.inventory[slot].stack <= 0 : Kit.Blocks(p) <= 0) { Result = $"fail: out of {(platform ? "platforms" : "blocks")}"; return; }
        }
        if (p.itemAnimation == 0) p.selectedItem = slot;
        Navigator.Aim(cell.Value);
        p.controlUseItem = p.selectedItem == slot;
    }

    public override bool UsesItem => true;
    public override object Detail => new { note, level, seconds = Math.Round(Tick / 60.0, 1), skipped = bad.Count };
}
