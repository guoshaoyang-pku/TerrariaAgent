using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// After Skeletron: into the dungeon and kill what spawns there until the bag holds `count` Bones (the WR's 13:30-15:00).
/// Bone drops (ItemDropDatabase, npcNetIds19 = Angry Bones 31/294/295/296, Dark Caster 32, Cursed Skull 34): in
/// Classic a chain Bone Wand 1/250 -> Tally Counter 1/100 -> Golden Key 1/65 -> else 1-3 Bones (NotExpert), i.e. ~97%
/// of those kills drop 1-3 (mean ~1.94): 30 Bones is ~16 kills. Expert/Master: 2-6 Bones each.
/// The pilot stands in a dungeon room (dungeon walls behind it, so ZoneDungeon and its spawn table apply), the combat
/// layer kills what comes, a HuntTask picks the drops up; a room that stays quiet for 90 s is swapped for another.
/// </summary>
internal sealed class DungeonBonesTask(int count, int row) : Step
{
    private TaskExec sub;
    private bool hunting;
    private int bones0, kills0, rooms, quietTicks, lastKills, lastBones, failures;
    private readonly List<object> log = [];

    public override void Start(Player p)
    {
        bones0 = Bag.Count(p, ItemID.Bone);
        kills0 = Combat?.Kills ?? 0;
        if (bones0 >= count) Result = "success";
    }

    /// <summary>
    /// An open cell with dungeon wall behind it and a floor in a room of 70+ open dungeon-wall cells, `row` or more rows
    /// under the surface line (as goto_arena "dungeon"), a random one, not the one just left.
    /// </summary>
    public static Point? Room(int row, Point? not = null) => Rooms(row, not).Select(c => (Point?)c).FirstOrDefault();

    /// <summary>The rooms of Room, nearest the entrance first (dungeon bricks are beyond a pre-hardmode pickaxe: the way in is the entrance's corridors).</summary>
    public static List<Point> Rooms(int row, Point? not = null)
    {
        int top = Math.Max(Main.dungeonY + 15, (int)Main.worldSurface + Math.Max(8, row));
        static int Open(int cx, int cy)
        {
            int open = 0;
            for (int x = cx - 8; x <= cx + 8; x++)
            for (int y = cy - 5; y <= cy; y++)
                if (!Navigator.SolidTile(x, y) && Main.wallDungeon[Main.tile[x, y].WallType]) open++;
            return open;
        }
        // Small worlds' dungeon halls are narrow: the roomiest cells first (70+ open cells of 102, else 45+).
        foreach (int need in new[] { 70, 45 })
        {
            var cells = new List<Point>();
            for (int y = top; y <= top + 200; y += 2)
            for (int x = Main.dungeonX - 200; x <= Main.dungeonX + 200; x += 3)
            {
                if (!WorldGen.InWorld(x, y, 20)) continue;
                if (not is Point n && Math.Abs(n.X - x) < 30 && Math.Abs(n.Y - y) < 20) continue;
                Tile t = Main.tile[x, y];
                if (!Navigator.SolidTile(x, y) && !Navigator.SolidTile(x, y - 1) && !Navigator.SolidTile(x, y + 1) && Main.wallDungeon[t.WallType]
                    && Navigator.SolidTile(x, y + 2) && Open(x, y + 1) >= need)
                    cells.Add(new Point(x, y));
            }
            if (cells.Count > 0) return cells.OrderBy(c => Math.Abs(c.X - Main.dungeonX) + Math.Abs(c.Y - Main.dungeonY)).ToList();
        }
        return [];
    }

    private Point? room;

    private readonly HashSet<Point> tried = [];
    private bool atDoor;
    private int doorWalks, airTicks, retreat, retreatTicks, retreats;
    private bool wentHome, homing;

    private void Next(Player p)
    {
        hunting = false;
        // First to the entrance (where the Old Man stood), landing between tries: a replan in mid-air finds no start.
        if (!atDoor)
        {
            room = null;
            // The landmark walk keeps to the surface: the fight site can be 160 tiles out and a respawn is at home
            // (wrn14 seed 15: a plain goto from 900 tiles east failed "no path: exhausted" every time).
            Begin(TaskExec.Create(new ExploreTask { Type = "landmark", Target = "dungeon", Start = "continue" }), p);
            return;
        }
        var all = Rooms(row);
        room = all.Where(c => !tried.Contains(c) && !(room is Point r && Math.Abs(r.X - c.X) < 30 && Math.Abs(r.Y - c.Y) < 20)).Select(c => (Point?)c).FirstOrDefault()
            ?? (all.Count > 0 ? all[Main.rand.Next(Math.Min(6, all.Count))] : null);
        if (room is Point t) tried.Add(t);
        hunting = false;
        quietTicks = 0;
        if (room is not Point c)
        {
            int walls = 0;
            for (int y = (int)Main.worldSurface; y < Main.worldSurface + 200; y += 2)
            for (int x = Main.dungeonX - 200; x <= Main.dungeonX + 200; x += 2)
                if (WorldGen.InWorld(x, y, 20) && Main.wallDungeon[Main.tile[x, y].WallType]) walls++;
            Result = $"fail: no dungeon room under the entrance (dungeon {Main.dungeonX},{Main.dungeonY}, surface {(int)Main.worldSurface}, dungeon wall cells {walls})";
            return;
        }
        rooms++;
        Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = c.X, Y = c.Y + 1, Start = "continue" }), p);
    }

    private void Begin(TaskExec t, Player p)
    {
        sub = t;
        sub.Nav.Threats = Nav.Threats;
        sub.Nav.Log = Nav.Log;
        if (sub is Step st) st.Combat = Combat;
        sub.Start(p);
    }

    public override void Control(Player p)
    {
        Tick++;
        if (Result != null) return;
        // Bones are worth 1 copper: Bag.MakeRoom trashes them first when the bag fills (kb6_s15: 72 kills, 0 Bones).
        for (int i = 0; i < 50; i++)
            if (p.inventory[i].type == ItemID.Bone) p.inventory[i].favorited = true;
        int bones = Bag.Count(p, ItemID.Bone), kills = (Combat?.Kills ?? 0) - kills0;
        if (bones >= count)
        {
            Result = "success";
            return;
        }
        if (sub == null)
        {
            Next(p);
            return;
        }
        // Below half life (wrn13 seed 15: a Wooden Bow and 120 life against Angry Bones packs and Dark Caster bolts
        // died 4 Bones in, and every respawn then died crossing the crimson): back to the entrance, out of the dungeon's
        // spawns, and wait there until life is back.
        if (retreat == 0 && atDoor && p.statLife < p.statLifeMax2 / 2)
        {
            retreat = 1;
            retreats++;
            log.Add(new { retreat = p.statLife, at = new[] { (int)(p.Center.X / 16f), (int)(p.Center.Y / 16f) } });
            hunting = false;
            Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = Main.dungeonX, Y = Main.dungeonY - 1, Start = "continue" }), p);
            retreatTicks = 0;
        }
        if (retreat > 0)
        {
            retreatTicks++;
            if (retreat == 1)
            {
                if (sub.Result == null && retreatTicks < 1800)
                {
                    sub.Control(p);
                    return;
                }
                retreat = 2;
                retreatTicks = 0;
            }
            Brake(p);
            if (p.statLife < p.statLifeMax2 * 9 / 10 && retreatTicks < 60 * 150) return;
            retreat = 0;
            Next(p);
            return;
        }
        if (homing)
        {
            if (sub.Result == null)
            {
                sub.Control(p);
                return;
            }
            homing = false;
            log.Add(new { home = sub.Result });
            Next(p);
            return;
        }
        if (sub.Result == null) sub.Control(p);
        if (!hunting && !atDoor)
        {
            if (sub.Result == null) return;
            if (sub.Result == "success" || Vector2.Distance(p.Center, new Vector2(Main.dungeonX, Main.dungeonY) * 16f) < 12 * 16f) atDoor = true;
            else
            {
                log.Add(new { door = sub.Result, at = new[] { (int)(p.Center.X / 16f), (int)(p.Center.Y / 16f) }, map = doorWalks == 0 ? Around(p) : null });
                // Land before the next try (a replan in mid-air finds no start), but not forever (hanging in a cobweb).
                if (!Navigator.Grounded(p) && ++airTicks < 300) return;
                airTicks = 0;
                // Shut in where the pickaxe cannot dig out (wrn14 seed 15: a crimstone chasm the walk back fell into,
                // every replan "exhausted"): home by the recall item, and the walk again from there.
                if (sub.Result.Contains("exhausted") && !wentHome && HomeTask.RecallSlot(p) >= 0)
                {
                    wentHome = true;
                    log.Add(new { home = "recall" });
                    Begin(new HomeTask(), p);
                    homing = true;
                    return;
                }
                if (++doorWalks > 8)
                {
                    Result = "fail: cannot reach the dungeon entrance";
                    return;
                }
            }
            Next(p);
            return;
        }
        if (!hunting)
        {
            if (sub.Result == null) return;
            if (sub.Result != "success")
            {
                log.Add(new { room = new[] { room.Value.X, room.Value.Y }, walk = sub.Result });
                if (++failures > 12) Result = "fail: no dungeon room reached";
                else Next(p);
                return;
            }
            hunting = true;
            Begin(new HuntTask(new Dictionary<int, int> { [ItemID.Bone] = count }, null, null), p);
            return;
        }
        // Quiet for 90 s (no kill, no Bone): another room (zb3: one room went quiet after a few kills).
        quietTicks = kills != lastKills || bones != lastBones ? 0 : quietTicks + 1;
        lastKills = kills;
        lastBones = bones;
        if (sub.Result == null && quietTicks < 5400) return;
        log.Add(new { room = new[] { room.Value.X, room.Value.Y }, hunt = sub.Result ?? "quiet", kills, bones = bones - bones0, at_s = Math.Round(Tick / 60.0, 1) });
        Next(p);
    }

    /// <summary>The ground around the pilot as text: # solid, ~ liquid, P pilot, . open.</summary>
    private static string[] Around(Player p)
    {
        Point n = Navigator.NodeOf(p);
        var rows = new List<string>();
        for (int y = n.Y - 14; y <= n.Y + 10; y++)
        {
            var sb = new System.Text.StringBuilder($"{y,4} ");
            for (int x = n.X - 40; x <= n.X + 25; x++)
                sb.Append(x == n.X && y == n.Y ? 'P' : Navigator.SolidTile(x, y) ? '#' : Main.tile[x, y].LiquidAmount > 0 ? '~' : Main.tile[x, y].HasTile ? 'f' : '.');
            rows.Add(sb.ToString());
        }
        return [.. rows];
    }

    public override bool UsesItem => sub?.UsesItem == true;
    public override string Mode => sub?.Mode ?? "bones";
    public override object Detail => new { count, bones = Bag.Count(Main.LocalPlayer, ItemID.Bone) - bones0, kills = (Combat?.Kills ?? 0) - kills0, rooms, retreats, log };
}
