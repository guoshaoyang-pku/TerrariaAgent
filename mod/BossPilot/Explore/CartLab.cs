using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common.Movement;

namespace BossPilot.Explore;

/// <summary>
/// Calibration rig for the flying minecart (task type cart_lab): in a clear stretch of sky it lays
/// a run-up and a 45-degree ramp straight into the world (a measurement, not route building),
/// launches the cart off the ramp and compares every tick of the real flight with CartFlight's
/// prediction made at the launch. Pad variants lay a landing pad where that prediction crosses the
/// rig's row, as soon as the cart leaves a ramp; the first pad of a relay ends in another ramp. One result row
/// lists, per flight: speed at the ramp, the ramp end's frame before and after hammering
/// (Minecart.FrameTrack with pound, what a hammer does), the launch, the arc, how it ended, the
/// life lost and the prediction error.
/// </summary>
internal sealed class CartLabTask : TaskExec
{
    private sealed record Variant(string Name, int Runup, int Ramp, bool Umbrella, int Pad, int RelayRamp = 0);

    private static readonly Variant[] Variants =
    [
        new("runup150_ramp1", 150, 1, false, 0),
        new("runup150_ramp6_pad", 150, 6, false, 40),
        new("runup150_ramp3_relay", 150, 3, false, 30, RelayRamp: 3),
        new("runup150_ramp3_umbrella", 150, 3, true, 0),
        new("runup60_ramp3", 60, 3, false, 0),
    ];

    private const int UmbrellaSlot = Kit.UmbrellaSlot, Width = 900;
    private int vi = -1, phase, phaseTicks, bx, row, flight;
    private readonly List<Point> laid = [];
    private CartFlight.Outcome pred;
    private int flightT, lastRampTime, rampTime0, leftover;
    private float maxErr, sumErr, rampSpeed, launchVy, apexY, hp0;
    private string frames, ended;
    private bool padLaid;
    private readonly List<object> results = [];
    private Vector2 launchPos;
    private readonly List<Point> rampEnds = [];

    public override void Start(Player p)
    {
        // A stretch of sky that is clear of tiles from 45 rows over the rig down to 3 rows under it.
        for (int y = Main.spawnTileY - 30; y > 80 && row == 0; y -= 5)
            foreach (int x0 in new[] { Main.spawnTileX + 20, Main.spawnTileX - 20 - Width })
                if (Clear(x0, x0 + Width, y - 45, y + 3)) { bx = x0; row = y; break; }
        if (row == 0) { Result = "fail: no clear sky stretch for the rig"; return; }
        p.inventory[UmbrellaSlot].SetDefaults(ItemID.Umbrella);
        Next(p);
    }

    private static bool Clear(int x0, int x1, int y0, int y1)
    {
        for (int x = x0; x <= x1; x++)
        for (int y = y0; y <= y1; y++)
            if (!WorldGen.InWorld(x, y, 5) || Main.tile[x, y].HasTile || Main.tile[x, y].LiquidAmount > 0) return false;
        return true;
    }

    private void Next(Player p)
    {
        if (p.mount.Active) p.mount.Dismount(p);
        leftover = 0;
        for (int x = bx - 2; x <= bx + Width; x++)
        for (int y = row - 45; y <= row + 3; y++)
        {
            // ClearEverything, not ClearTile: a cleared track keeps its frames, and a track placed
            // there later is framed from them (a stale diagonal frame cannot be hammered into a ramp).
            if (Main.tile[x, y].HasTile) leftover++;
            Main.tile[x, y].ClearEverything();
        }
        laid.Clear();
        rampEnds.Clear();
        if (++vi >= Variants.Length) { Result = "success"; return; }
        Variant v = Variants[vi];
        for (int k = 0; k < v.Runup; k++) Place(bx + k, row);
        Point end = Ramp(bx + v.Runup - 1, row, v.Ramp, out frames);
        Frame();
        p.position = new Vector2(bx * 16 + 8 - p.width / 2f, (row - 1) * 16 - 52 - 8);
        p.velocity = Vector2.Zero;
        p.fallStart = p.fallStart2 = (int)(p.position.Y / 16f);
        p.statLife = p.statLifeMax2;
        p.selectedItem = v.Umbrella ? UmbrellaSlot : Kit.PickSlot;
        phase = -1;
        phaseTicks = 0;
        flight = 0;
        padLaid = false;
        Common.Recording.StateRecorder.Mark($"cart lab {v.Name}");
    }

    /// <summary>Ramp of `rise` rows up to the right from the run-up's last tile, its end hammered into an upward ramp end.</summary>
    private Point Ramp(int ex, int y, int rise, out string seenFrames)
    {
        for (int i = 1; i <= rise; i++) Place(ex + i, y - i);
        Point end = new(ex + rise, y - rise);
        rampEnds.Add(end);
        Frame();
        var seen = new List<int> { Main.tile[end.X, end.Y].TileFrameX };
        for (int i = 0; i < 12 && Main.tile[end.X, end.Y].TileFrameX != CartFlight.RampUpRight; i++)
        {
            Minecart.FrameTrack(end.X, end.Y, pound: true, mute: true);
            seen.Add(Main.tile[end.X, end.Y].TileFrameX);
        }
        seenFrames = string.Join(">", seen);
        if (Main.tile[end.X, end.Y].TileFrameX != CartFlight.RampUpRight)
        {
            // What the end tile is framed against: every tile around it, with its track frames.
            var around = new List<string>();
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                Tile t = Main.tile[end.X + dx, end.Y + dy];
                if (t.HasTile) around.Add($"({dx},{dy}) {t.TileType} {t.TileFrameX}/{t.TileFrameY}");
            }
            seenFrames += " around " + string.Join("; ", around);
        }
        return end;
    }

    private void Place(int x, int y)
    {
        if (!Main.tile[x, y].HasTile) WorldGen.PlaceTile(x, y, TileID.MinecartTrack, mute: true, forced: true);
        laid.Add(new Point(x, y));
    }

    private void Frame()
    {
        foreach (Point c in laid) WorldGen.SquareTileFrame(c.X, c.Y, resetFrame: true);
    }

    public override void Control(Player p)
    {
        Tick++;
        if (Result != null) return;
        Variant v = Variants[vi];
        phaseTicks++;
        p.selectedItem = v.Umbrella ? UmbrellaSlot : Kit.PickSlot;
        switch (phase)
        {
            case -1: // get in the cart above the first tile (a fresh mount the tick after a dismount)
                if (!p.mount.Active) p.mount.SetMount(MountID.Minecart, p);
                else { phase = 0; phaseTicks = 0; }
                break;
            case 0: // on the rails: accelerate toward the ramp
                if (p.onTrack) p.controlRight = true;
                if (p.cartRampTime > 0 && lastRampTime == 0) Launch(p, v);
                else if (phaseTicks > 1500)
                {
                    ended = $"no launch: at {p.position / 16f} v {p.velocity} onTrack {p.onTrack} mounted {p.mount.Active}";
                    Record(p, v);
                    Next(p);
                }
                break;
            case 1: // flying: compare with the prediction made at the launch
            {
                flightT++;
                if (flightT <= pred.Path.Count)
                {
                    float e = Vector2.Distance(p.position, pred.Path[flightT - 1]);
                    maxErr = Math.Max(maxErr, e);
                    sumErr += e;
                }
                apexY = Math.Min(apexY, p.position.Y);
                if (p.onTrack && flightT > 3) { ended = "track"; phase = 2; phaseTicks = 0; }
                else if (p.velocity.Y == 0f && !p.onTrack && flightT > 3) { ended = "ground"; phase = 2; phaseTicks = 0; }
                else if (!p.mount.Active) { ended = "dismounted"; phase = 2; phaseTicks = 0; }
                else if (phaseTicks > 1200) { ended = "timeout"; Record(p, v); Next(p); }
                break;
            }
            case 2: // landed: let fall damage and the pad's grip show, then the relay ramp may launch again
                if (p.onTrack) p.controlRight = false;
                if (p.cartRampTime > 0 && lastRampTime == 0) { Record(p, v); Launch(p, v); break; }
                if (phaseTicks >= (v.RelayRamp > 0 && flight == 1 && ended == "track" ? 120 : 20)) { Record(p, v); Next(p); }
                break;
        }
        lastRampTime = p.cartRampTime;
    }

    private void Launch(Player p, Variant v)
    {
        flight++;
        rampSpeed = p.velocity.X;
        launchVy = p.velocity.Y;
        rampTime0 = p.cartRampTime;
        launchPos = p.position;
        hp0 = p.statLife;
        pred = CartFlight.Fly(p, CartFlight.State.From(p), 1200, v.Umbrella);
        if (v.Pad > 0)
        {
            // Where the predicted arc comes down through the rig's row: lay the pad around it now.
            int land = -1;
            foreach (Vector2 q in pred.Path)
                if (q.Y + p.height >= row * 16 && q.Y > launchPos.Y) { land = (int)((q.X + p.width / 2f) / 16f); break; }
            if (land > 0)
            {
                int x0 = land - 12, x1 = land + v.Pad;
                for (int x = x0; x <= x1; x++) Place(x, row);
                if (v.RelayRamp > 0 && flight == 1) Ramp(x1, row, v.RelayRamp, out _);
                Frame();
                padLaid = true;
                // The pad changes the flight: predict it again with the pad in place.
                pred = CartFlight.Fly(p, CartFlight.State.From(p), 1200, v.Umbrella);
            }
        }
        flightT = 0;
        maxErr = sumErr = 0f;
        apexY = float.MaxValue;
        phase = 1;
        phaseTicks = 0;
    }

    private void Record(Player p, Variant v)
    {
        int n = Math.Max(1, Math.Min(flightT, pred.Path?.Count ?? 0));
        results.Add(new
        {
            variant = v.Name, flight, leftover, frames,
            // Where the cart is on the first tick off the ramp, relative to the ramp end tile's top-left corner (px).
            launch_rel = flight >= 1 && flight <= rampEnds.Count ? new[] { Math.Round(launchPos.X - rampEnds[flight - 1].X * 16f, 2), Math.Round(launchPos.Y - rampEnds[flight - 1].Y * 16f, 2) } : null, ramp_speed = Math.Round(rampSpeed, 2), launch_vy = Math.Round(launchVy, 2), ramp_time = rampTime0,
            height = p.height, ended, flight_ticks = flightT, range_tiles = Math.Round((p.position.X - launchPos.X) / 16f, 1),
            apex_tiles = Math.Round((launchPos.Y - apexY) / 16f, 1), end_row_delta = Math.Round((p.position.Y - launchPos.Y) / 16f, 1),
            vx_end = Math.Round(p.velocity.X, 2), hp_lost = hp0 - p.statLife, mounted = p.mount.Active,
            predicted = pred.Path == null ? null : pred.ToString(), pred_damage = pred.Damage,
            pred_err_max_px = Math.Round(maxErr, 1), pred_err_mean_px = Math.Round(sumErr / n, 2),
            level_arc = CartFlight.LevelArc(rampSpeed).ToString(),
        });
    }

    public override object Detail => new { rig = new[] { bx, row }, variants = results };
}
