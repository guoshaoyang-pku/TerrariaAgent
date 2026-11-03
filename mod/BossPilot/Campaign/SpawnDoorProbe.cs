using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Campaign;

/// <summary>
/// Harness only (route type spawn_door_probe, never in the WR route): whether an open door of the hell house fails the
/// bed's spawn check (the WR toggles his spawn with a door: docs/kb/wr_runs/hell_house/spawn_teleports.md), and whether
/// a town NPC shuts an opened door again. Sets each door shut, open one way, open the other way (WorldGen.OpenDoor /
/// CloseDoor, as the headless right click), logs Player.CheckSpawn on the bed each time, then leaves one door open and
/// watches it 10 s.
/// </summary>
internal sealed class SpawnDoorProbe : Step
{
    private readonly List<object> log = [];
    private int watchDoor = -1, watchTicks;

    private static Point? Bed(Point h)
    {
        for (int x = h.X + 1; x <= h.X + 8; x++)
        {
            Tile t = Main.tile[x, h.Y - 1];
            if (!t.HasTile || t.TileType != TileID.Beds) continue;
            int sx = x - t.TileFrameX / 18 + (t.TileFrameX >= 72 ? 5 : 2);
            int fy = t.TileFrameY / 18;
            while (fy > 1) fy -= 2;
            return new Point(sx, h.Y - 1 - fy + 2);
        }
        return null;
    }

    private static string DoorState(int x, int top) => Main.tile[x, top].HasTile ? Main.tile[x, top].TileType switch
    {
        TileID.ClosedDoor => "shut",
        TileID.OpenDoor => $"open (frame {Main.tile[x, top].TileFrameX})",
        _ => TileID.Search.GetName(Main.tile[x, top].TileType),
    } : "none";

    public override void Start(Player p)
    {
        if (HellHouseTask.House is not Point h) { Result = "fail: no hell house"; return; }
        if (Bed(h) is not Point bed) { Result = "fail: no bed"; return; }
        int top = h.Y - 3;
        foreach (int dx in new[] { h.X, h.X + 9 })
        {
            WorldGen.CloseDoor(dx, top, forced: true);
            log.Add(new { door = dx, state = DoorState(dx, top), spawn_ok = Player.CheckSpawn(bed.X, bed.Y) });
            foreach (int dir in new[] { -1, 1 })
            {
                WorldGen.CloseDoor(dx, top, forced: true);
                bool opened = WorldGen.OpenDoor(dx, top, dir);
                log.Add(new { door = dx, open_dir = dir, opened, state = DoorState(dx, top), spawn_ok = Player.CheckSpawn(bed.X, bed.Y) });
                WorldGen.CloseDoor(dx, top, forced: true);
            }
        }
        // One door left open (outward if it opens that way), watched 10 s for an NPC shutting it.
        watchDoor = h.X + 9;
        if (!WorldGen.OpenDoor(watchDoor, top, 1)) WorldGen.OpenDoor(watchDoor, top, -1);
        log.Add(new { watch = watchDoor, state = DoorState(watchDoor, top), npcs_in_house = Npcs(h) });
    }

    private static string Npcs(Point h)
    {
        var s = new List<string>();
        foreach (NPC n in Main.npc)
            if (n.active && n.townNPC && Math.Abs(n.Center.X / 16f - (h.X + 5)) < 12 && Math.Abs(n.Center.Y / 16f - h.Y) < 8) s.Add($"{n.TypeName} {n.Center / 16f}");
        return string.Join(", ", s);
    }

    public override void Control(Player p)
    {
        Tick++;
        if (Result != null || HellHouseTask.House is not Point h) return;
        if (++watchTicks % 60 == 0)
            log.Add(new { t = watchTicks, state = DoorState(watchDoor, h.Y - 3), npcs_in_house = Npcs(h), spawn_ok = Bed(h) is Point b && Player.CheckSpawn(b.X, b.Y) });
        if (watchTicks >= 600)
        {
            Console.WriteLine("[BossPilot] spawn door probe: " + System.Text.Json.JsonSerializer.Serialize(log));
            Result = "success";
        }
    }

    public override object Detail => new { log };
}
