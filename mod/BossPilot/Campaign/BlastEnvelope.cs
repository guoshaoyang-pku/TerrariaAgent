using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common.Headless;

namespace BossPilot.Campaign;

/// <summary>
/// "blast_envelope": the Dynamite blast's reach on its owner, measured on the real kernel. From the state here (a shaft),
/// each rollout puts one stick at rest on the shaft's floor with 4 ticks of fuse left and the pilot at an offset (dx tiles
/// sideways, dy tiles of feet above the stick's centre, falling at vy px/tick), runs 12 ticks and restores. It records
/// whether the pilot was hurt and how many rows the blast opened under the stick (the deepest open row in the 3 columns
/// under it, against the floor). The grid's cells go into the detail.
/// </summary>
internal sealed class BlastEnvelopeTask : Step
{
    private bool asked;
    private object detail;

    public override object Detail => detail;

    public override void Start(Player p) { }

    private static readonly int[] Dx = [0, 2, 4, 6, 7, 8, 9, 10];
    private static readonly int[] Dy = [-4, -2, 0, 2, 4, 5, 6, 7, 8, 9, 10, 12];
    private static readonly float[] Vy = [0f, 5f, 10f];

    public override void Control(Player p)
    {
        if (Result != null || asked) return;
        asked = true;
        KernelFork.Enqueue(Measure);
    }

    private static int FloorBelow(int x, int from)
    {
        for (int y = from; y < Main.maxTilesY - 5; y++)
            if (WorldGen.SolidTile(x, y)) return y;
        return -1;
    }

    private void Measure()
    {
        Player me = Main.LocalPlayer;
        int cx = (int)(me.Center.X / 16f), cy = (int)(me.Center.Y / 16f);
        int floor = FloorBelow(cx, (int)(me.Bottom.Y / 16f));
        if (floor < 0) { Result = "fail: no floor"; return; }
        var region = new Rectangle(cx - 20, cy - 25, 40, 290);
        KernelFork.State s = KernelFork.Take(region);
        var stick = new Vector2(cx * 16f + 8f, floor * 16f - 5f);
        var cells = new List<object>();
        int hurtCells = 0, safeCells = 0;
        var gains = new List<int>();
        var safeEdge = new Dictionary<string, int>();
        foreach (float vy in Vy)
            foreach (int dx in Dx)
            {
                int lowestSafe = int.MaxValue;
                foreach (int dy in Dy)
                {
                    int opened = 0;
                    var r = KernelFork.Run(s, (pl, t) =>
                    {
                        KernelFork.ResetControls(pl);
                        if (t != 0) return;
                        // The pilot's feet dy tiles above the stick's centre, dx tiles to the side, falling at vy.
                        pl.position = new Vector2(stick.X + dx * 16f - pl.width / 2f, stick.Y - dy * 16f - pl.height);
                        pl.velocity = new Vector2(0f, vy);
                        pl.immune = false;
                        pl.immuneTime = 0;
                        int i = Projectile.NewProjectile(pl.GetSource_FromThis(), stick - new Vector2(5f, 5f) + new Vector2(5f, 5f), Vector2.Zero, ProjectileID.Dynamite, 0, 0f, pl.whoAmI);
                        if (i >= 0 && i < Main.maxProjectiles) Main.projectile[i].timeLeft = 4;
                    }, 12, (pl, t) =>
                    {
                        if (t == 11)
                        {
                            int deepest = floor - 1;
                            for (int x = cx - 1; x <= cx + 1; x++)
                                for (int y = floor; y < floor + 12 && !WorldGen.SolidTile(x, y); y++) deepest = Math.Max(deepest, y);
                            opened = deepest - floor + 1;
                        }
                        return true;
                    });
                    bool hurt = r.Hurts.Count > 0;
                    if (hurt) hurtCells++; else { safeCells++; lowestSafe = Math.Min(lowestSafe, dy >= 0 ? dy : int.MaxValue); }
                    if (dx == 0 && dy == 10 && vy == 0f) gains.Add(opened);
                    cells.Add(new { dx, dy, vy, hurt, dmg = r.Hurt, died = r.Died, opened });
                }
                safeEdge[$"vy{vy:0}_dx{dx}"] = lowestSafe == int.MaxValue ? -1 : lowestSafe;
            }
        detail = new
        {
            floor_row = floor, pilot_row = (int)(me.Bottom.Y / 16f), stick, hurt_cells = hurtCells, safe_cells = safeCells,
            rows_opened = gains.FirstOrDefault(), lowest_safe_dy_above = safeEdge, take_ms = Math.Round(s.TakeMs, 1), cells,
        };
        Result = "success";
    }
}
