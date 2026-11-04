using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Harness-only kernel test of the WR's sand reseal (route type sand_reseal_test; count = the shaft's height H, negative: no
/// platform in the roof cell; docs/kb/wr_runs/hell_house/chimney_door_recheck.md on claude/wr-video-research). From a state in
/// the hell house with its bed spawn stored: the roof cell over column x0+7 emptied (a Wood Platform in it unless bare), an
/// H-tall 1-wide shaft with dirt walls over it, open to the air (all with WorldGen). Then a falling Sand projectile at the shaft's
/// top (what a Sand Block placed there becomes), CheckSpawn read every tick until it settles, and Player.Spawn(RecallFromItem)
/// called 25 ticks after it (the earliest a Recall Potion's Spawn comes after a block's 15-tick use: itemTime 20 of its 30), then
/// once more after it settles. Logged: CheckSpawn per tick (when it flips), the two landings, where the sand came to rest.
/// The pilot's own moves are not tested here: the kernel is.
/// </summary>
internal sealed class SandResealTest(int count) : Step
{
    private readonly int height = Math.Abs(count);
    private readonly bool bare = count < 0;
    private int c, roof, x0, f, ticks = -1, settled = -1;
    private Point bed;
    private readonly List<object> log = [];
    private readonly List<int> checks = [];
    private string landing1, landing2;

    public override void Start(Player p)
    {
        if (HellHouseTask.House is not Point h) { Result = "fail: no hell house"; return; }
        x0 = h.X; f = h.Y; c = x0 + 7; roof = f - 5;
        bed = new Point(p.SpawnX, p.SpawnY);
        if (bed.X < 0 || !Player.CheckSpawn(bed.X, bed.Y)) { Result = $"fail: no valid bed spawn stored ({bed})"; return; }
        WorldGen.KillTile(c, roof, noItem: true);
        if (!bare) WorldGen.PlaceTile(c, roof, TileID.Platforms, mute: true, forced: true);
        for (int y = roof - 1; y >= roof - height; y--)
        {
            WorldGen.KillTile(c, y, noItem: true);
            foreach (int x in new[] { c - 1, c + 1 })
                if (!Navigator.SolidTile(x, y)) WorldGen.PlaceTile(x, y, TileID.Dirt, mute: true, forced: true);
        }
        int top = roof - height - 1, cleared = 0;
        while (top > roof - height - 30 && (Navigator.SolidTile(c, top) || Navigator.SolidTile(c, top - 1)))
        {
            WorldGen.KillTile(c, top, noItem: true);
            WorldGen.KillTile(c, top - 1, noItem: true);
            top--; cleared++;
        }
        bool ok = Player.CheckSpawn(bed.X, bed.Y);
        log.Add(new { setup = new { column = c, roof, height, platform = !bare, cleared, check_spawn_open = ok, reason = WorldGen.roomCheckFailureReason.ToString() } });
        Projectile.NewProjectile(new EntitySource_Misc("sand_reseal_test"), new Vector2(c * 16 + 8, (roof - height) * 16 + 8), Vector2.Zero, ProjectileID.SandBallFalling, 10, 0f, Main.myPlayer);
        ticks = 0;
    }

    private string Where(Player p)
    {
        if (p.Center.X / 16f > x0 && p.Center.X / 16f < x0 + 10 && Math.Abs(p.Bottom.Y / 16f - f) < 6) return "the box";
        return p.Center.Y / 16f < Main.worldSurface ? "world spawn" : $"elsewhere {p.Center / 16f}";
    }

    public override void Control(Player p)
    {
        Tick++;
        if (ticks < 0) return;
        ticks++;
        bool any = false;
        foreach (Projectile pr in Main.projectile) if (pr.active && pr.type == ProjectileID.SandBallFalling) any = true;
        checks.Add(Player.CheckSpawn(bed.X, bed.Y) ? 1 : 0);
        if (ticks == 25)
        {
            p.Spawn(PlayerSpawnContext.RecallFromItem);
            landing1 = Where(p);
        }
        if (!any && settled < 0 && ticks > 2) settled = ticks;
        if (settled > 0 && ticks == Math.Max(settled, 25) + 60)
        {
            Point? sandAt = null;
            for (int y = roof - height; y <= f && sandAt == null; y++)
                for (int x = x0; x <= x0 + 9 && sandAt == null; x++)
                    if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.Sand) sandAt = new Point(x, y);
            bool ok = Player.CheckSpawn(bed.X, bed.Y);
            p.Spawn(PlayerSpawnContext.RecallFromItem);
            landing2 = Where(p);
            int flip = checks.IndexOf(1), unflip = checks.IndexOf(0);
            log.Add(new { recall_at_25 = landing1, sand_settled_tick = settled, sand_at = sandAt, check_spawn_first_true_tick = flip, first_false_tick = unflip,
                check_spawn_after = ok, reason = WorldGen.roomCheckFailureReason.ToString(), recall_after = landing2 });
            Console.WriteLine("[BossPilot] sand reseal test: " + System.Text.Json.JsonSerializer.Serialize(log));
            Result = "success";
        }
        if (ticks > 1200) Result = "fail: the sand never settled";
    }

    public override object Detail => new { height, bare, log };
}
