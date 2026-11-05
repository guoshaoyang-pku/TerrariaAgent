using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common.Movement;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// The blasted hellevator from a perch (route type "shaft_feed", item Dynamite or Bomb, count = rows a stage may open). Kernel facts:
/// Projectile.Kill puts the blast's tile circle on the stick (Dynamite radius 7, a stick on the floor opens ~6 rows; Bomb radius 4, ~3
/// rows); AI_016 lets a stick fall through platforms, and each blast drops the sticks lying there onto the new floor, so a stream thrown
/// straight down from a Wood Platform over the hole sinks at one blast per throw: 6 rows / 40 ticks, 3 rows / 25 ticks. Stick and Bomb
/// boxes reach the pilot from 9 and 5 rows. Grenades break no tiles. A stage: prime at the feet, off to the side, a platform bridge from the
/// lip to the middle, throw; when the stream is done, down through the platform, the bottle's jump before the floor (it resets the fall),
/// up the wall on the same bottle to a new perch. The WR's hotbar has the same Wood Platforms (116), with Rope (505) we don't copy yet.
/// </summary>
internal sealed class ShaftFeedTask(int item, int stage, int period = 0) : Step
{
    private enum Ph { Prime, Clear, Bridge, Feed, Wait, Drop, Wall, Rise }

    private readonly bool bomb = item == ItemID.Bomb;
    private int Proj => bomb ? ProjectileID.Bomb : ProjectileID.Dynamite;
    private int Box => bomb ? 6 : 10;
    private int Off => bomb ? 8 : 12;
    private int Period => period > 0 ? period : bomb ? 25 : 40;
    private int MaxGap => bomb ? 130 : 240;
    private static int Stop => Main.UnderworldLayer - 25;

    private Ph ph;
    private int hx, row, side = 1, t, thrown, stageThrown, stages, primes, tries, wallCell, rise, startY, lastThrow = -1000, blockedTicks;
    private bool bottleUsed, jumpHeld;
    private string note;
    private const int maxStages = 4;
    private readonly List<object> log = [];

    public override bool UsesItem => true;

    private static bool Solid(int x, int y)
    {
        Tile c = Main.tile[x, y];
        return c.HasTile && Main.tileSolid[c.TileType] && !Main.tileSolidTop[c.TileType];
    }

    private int Floor(int from)
    {
        for (int y = from; y < Main.maxTilesY - 5; y++)
            if (Solid(hx, y) || Solid(hx + 1, y) || Main.tile[hx, y].LiquidAmount > 200) return y;
        return Main.maxTilesY;
    }

    private int Live(Player p) => Main.projectile.Count(pr => pr.active && pr.type == Proj && pr.owner == p.whoAmI);

    private static int Feet(Player p) => (int)((p.Bottom.Y + 1f) / 16f);

    private void Set(Ph n, Player p)
    {
        log.Add(new { n = n.ToString(), s = Tick / 60, x = (int)(p.Center.X / 16f), feet = Feet(p), floor = Floor(Feet(p)), thrown });
        ph = n;
        t = 0;
    }

    public override void Start(Player p)
    {
        hx = (int)(p.Center.X / 16f);
        startY = Feet(p);
        row = startY;
        int l = 0, r = 0;
        for (int k = 1; k <= 14; k++)
        {
            if (Math.Abs(Top(hx - k) - startY) <= 2 && !Solid(hx - k, startY - 1) && !Solid(hx - k, startY - 2) && l == k - 1) l++;
            if (Math.Abs(Top(hx + k) - startY) <= 2 && !Solid(hx + k, startY - 1) && !Solid(hx + k, startY - 2) && r == k - 1) r++;
        }
        side = r >= l ? 1 : -1;
        if (Math.Max(l, r) < Off + 1) Restart(p, "no room to prime");
    }

    /// <summary>No wall for a perch, a floor too near, no room: the pick goes on from here (x_hellevator after this step). s2's restarts in caves
    /// primed at the pilot's feet with nowhere to walk: 25 of 40 runs died at them.</summary>
    private void Restart(Player p, string why = "no perch")
    {
        note = why;
        Result = "success";
    }

    private static int Top(int c)
    {
        for (int y = 40; y < Main.worldSurface + 100; y++)
            if (Solid(c, y)) return y;
        return -1;
    }

    private void Throw(Player p)
    {
        int s = Bag.Find(p, it => it.type == item);
        if (s < 0) return;
        Bag.Hold(p, s);
        Navigator.Aim(new Point((int)(p.Center.X / 16f), (int)(p.Center.Y / 16f) + 10));
        if (p.selectedItem == s && p.itemAnimation == 0 && p.releaseUseItem)
        {
            p.controlUseItem = true;
            if (Tick - lastThrow >= Period)
            {
                lastThrow = Tick;
                thrown++;
                stageThrown++;
            }
        }
    }

    public override void Control(Player p)
    {
        Tick++;
        t++;
        p.controlLeft = p.controlRight = p.controlJump = p.controlDown = p.controlUp = p.controlUseItem = false;
        int feet = Feet(p), px = (int)(p.Center.X / 16f), live = Live(p), sticks = Bag.Count(p, item);
        bool grounded = Navigator.Grounded(p);
        switch (ph)
        {
            case Ph.Prime:
                if (primes < (bomb ? 4 : 2) && sticks > 0)
                {
                    if (p.itemAnimation == 0 && t % 2 == 0 && Tick - lastThrow >= Period) { Throw(p); if (p.controlUseItem) primes++; }
                    return;
                }
                if (p.itemAnimation == 0) Set(Ph.Clear, p);
                return;
            case Ph.Clear:
                if (Math.Abs(p.Center.X / 16f - hx) < Off)
                {
                    p.controlRight = side > 0;
                    p.controlLeft = side < 0;
                    p.controlJump = grounded && Math.Abs(p.velocity.X) < 0.5f && t > 5;
                    return;
                }
                Brake(p);
                if (live == 0 && grounded)
                {
                    row = feet;
                    Set(Ph.Bridge, p);
                }
                return;
            case Ph.Bridge:
            {
                int dir = hx > px ? 1 : -1;
                if (Math.Abs(p.Center.X / 16f - (hx + 1f)) < 0.8f && grounded)
                {
                    Brake(p);
                    stageThrown = 0;
                    Set(Ph.Feed, p);
                    return;
                }
                if (t > 900) { Restart(p); return; }
                // On the ground the row follows the ground, and a step up is a hop (s1: 8 of 20 "bridge took 15 s").
                if (grounded && Solid(px, feet)) row = feet;
                if (grounded && Math.Abs(p.velocity.X) < 0.3f && t % 30 == 29) p.controlJump = true;
                // The first gap toward the middle, cell by cell: a platform needs a neighbour, and a cell picked ahead of the pilot's speed left a
                // hole it could not fill (s3: the second perch's "no perch").
                int gapAt = -1;
                for (int c = px + dir; c != hx + dir && Math.Abs(c - px) <= 4; c += dir)
                    if (!Main.tile[c, row].HasTile) { gapAt = c; break; }
                if (gapAt >= 0)
                {
                    int plat = Bag.Find(p, it => it.type == ItemID.WoodPlatform);
                    if (plat < 0) { Result = "fail: no platforms"; return; }
                    UseAt(p, plat, new Point(gapAt, row));
                }
                if (gapAt < 0 || Math.Abs(gapAt - px) >= 3)
                {
                    p.controlRight = dir > 0;
                    p.controlLeft = dir < 0;
                }
                else Brake(p);
                return;
            }
            case Ph.Feed:
            {
                Brake(p);
                int floor = Floor(feet + 1), gap = floor - feet;
                bool done = sticks == 0 || gap > MaxGap || floor >= Stop || stageThrown * (bomb ? 3 : 6) >= stage;
                if (done) { Set(Ph.Wait, p); return; }
                if (gap >= Box + 1 && t % 2 == 0 && Tick - lastThrow >= Period) Throw(p);
                else if (gap < Box + 1 && live == 0 && t > 120) { Restart(p, $"floor {gap} rows under the perch"); return; }
                return;
            }
            case Ph.Wait:
                Brake(p);
                if (live > 0) return;
                stages++;
                bottleUsed = false;
                jumpHeld = false;
                Set(Ph.Drop, p);
                return;
            case Ph.Drop:
            {
                p.controlDown = true;
                int gap = Floor(feet + 1) - feet;
                // The fall ends on the bottle: a jump in the air sets the fall's start again (Player.JumpMovement), rows from the floor.
                if (!grounded && gap <= 6 && p.velocity.Y > 6f && !bottleUsed) { p.controlDown = false; p.controlJump = jumpHeld; jumpHeld = true; if (p.controlJump) bottleUsed = true; return; }
                if (grounded && t > 60 && feet <= row + 2)
                {
                    // Not on the platform: off the lip by foot.
                    p.controlRight = hx + 1 > p.Center.X / 16f;
                    p.controlLeft = !p.controlRight;
                }
                if (grounded && t > 20 && feet > row + 2)
                {
                    if (feet >= Stop - 2 || sticks == 0 || stages >= maxStages) { Result = "success"; return; }
                    tries = 0;
                    Set(Ph.Wall, p);
                }
                else if (grounded && t > 90) p.controlDown = t % 20 < 10;
                else if (t > 1500) Result = "fail: the fall did not end";
                return;
            }
            case Ph.Wall:
            {
                // The bowl's wall nearest the pilot at a perch's height.
                row = feet - Box - 3;
                wallCell = -1;
                for (int k = 0; k <= 14 && wallCell < 0; k++)
                    foreach (int s in new[] { 1, -1 })
                        if (Solid(hx + s * k, row) && !Solid(hx + s * (k - 1), row)) { wallCell = hx + s * (k - 1); side = s; break; }
                if (wallCell < 0) { Restart(p); return; }
                if (Math.Abs(p.Center.X / 16f - wallCell - 0.5f) > 1f)
                {
                    bool right = wallCell + 0.5f > p.Center.X / 16f;
                    p.controlRight = right;
                    p.controlLeft = !right;
                    p.controlJump = grounded && Math.Abs(p.velocity.X) < 0.5f && t > 10;
                    if (t > 300) Restart(p);
                    return;
                }
                Brake(p);
                rise = 0;
                Set(Ph.Rise, p);
                return;
            }
            case Ph.Rise:
            {
                rise++;
                p.controlJump = Bottles.Climb(grounded, p.jump, rise % 3 == 0, Bottles.Used(p), Bottles.Of(p).Length);
                float mid = (wallCell + 0.5f) - p.Center.X / 16f;
                p.controlRight = mid > 0.3f;
                p.controlLeft = mid < -0.3f;
                if (feet <= row && !Main.tile[wallCell, row].HasTile)
                {
                    int plat = Bag.Find(p, it => it.type == ItemID.WoodPlatform);
                    if (plat < 0) { Result = "fail: no platforms"; return; }
                    UseAt(p, plat, new Point(wallCell, row));
                }
                if (Main.tile[wallCell, row].HasTile && grounded && feet == row)
                {
                    Set(Ph.Bridge, p);
                    return;
                }
                if (grounded && rise > 40 || rise > 300)
                {
                    if (++tries > 2) { Restart(p); return; }
                    Set(Ph.Wall, p);
                }
                return;
            }
        }
    }

    public override object Detail => new { item = Bag.Name(item), note, thrown, stages, rows = Feet(Main.LocalPlayer) - startY, seconds = Tick / 60, log };
}
