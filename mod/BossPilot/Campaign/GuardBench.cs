using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Harness only (scripts/campaign_guard_bench.json, never the route): the guard bench. Each segment puts the pilot on a
/// fixed site of a biome (hell: where the first bench segment found it; dungeon: a brick floor under the entrance;
/// jungle: an underground jungle floor), gives back the kit the first segment saw (inventory, full life, no buffs),
/// clears hostiles and spawns a fixed wave of one of the route's killers at fixed offsets, then waits `max_seconds`
/// as a waiting step does (the runner's combat layer and, with the "guard" flag, <see cref="Guard"/> around it).
/// Ends in success when the time is up or the wave is dead; a death ends the segment as the runner's own.
/// </summary>
internal sealed class GuardBenchTask(string scenario, string mode, int period) : Step
{
    private record Spawn(int Type, int Dx, int Dy, int At = 0, bool Floor = false);

    /// <summary>Wave offsets in tiles from the pilot's feet (Dy &lt; 0 is up); At = seconds into the segment.</summary>
    private static readonly Dictionary<string, (string Site, Spawn[] Wave)> Scenarios = new()
    {
        ["hellbats"] = ("hell", [new(NPCID.Hellbat, 22, -10), new(NPCID.Hellbat, -24, -8), new(NPCID.Hellbat, 28, -4),
            new(NPCID.Hellbat, -20, -14, 15), new(NPCID.Hellbat, 20, -14, 15), new(NPCID.Hellbat, -26, -6, 30)]),
        ["demon"] = ("hell", [new(NPCID.Demon, 26, -10), new(NPCID.Demon, -30, -8, 20)]),
        ["serpent"] = ("hell", [new(NPCID.BoneSerpentHead, 30, 12)]),
        ["hell_mix"] = ("hell", [new(NPCID.Hellbat, 22, -10), new(NPCID.Hellbat, -24, -8), new(NPCID.Demon, 30, -10),
            new(NPCID.FireImp, -18, 0, 5, true), new(NPCID.LavaSlime, 16, 0, 10, true), new(NPCID.Hellbat, 20, -14, 25)]),
        ["bones"] = ("dungeon", [new(NPCID.AngryBones, 14, 0, 0, true), new(NPCID.AngryBonesBig, -16, 0, 0, true),
            new(NPCID.AngryBonesBigMuscle, 22, 0, 10, true), new(NPCID.AngryBonesBigHelmet, -22, 0, 20, true)]),
        ["casters"] = ("dungeon", [new(NPCID.DarkCaster, 16, 0, 0, true), new(NPCID.DarkCaster, -18, 0, 5, true),
            new(NPCID.AngryBones, 22, 0, 10, true), new(NPCID.CursedSkull, -20, -6, 15)]),
        ["hornets"] = ("jungle", [new(NPCID.Hornet, 20, -8), new(NPCID.Hornet, -22, -6), new(NPCID.Hornet, 24, -12, 10),
            new(NPCID.Hornet, -18, -12, 20)]),
        // Rooted out of reach (natural spawns come off-screen; a pilot meets one by walking up to it): waiting, the
        // plant is fought from where it stands; walking, the way passes them (gr1-gr6: rooted 8-9 tiles from a waiting
        // pilot, inside both reaches, 9-22/24 deaths whatever it did).
        ["maneaters"] = ("jungle", [new(NPCID.ManEater, 24, 0, 0, true), new(NPCID.ManEater, -26, 0, 0, true),
            new(NPCID.Hornet, 22, -8, 5), new(NPCID.JungleSlime, -16, 0, 10, true)]),
        ["maneaters_walk"] = ("jungle", [new(NPCID.ManEater, 16, 0, 0, true), new(NPCID.ManEater, -18, 0, 0, true),
            new(NPCID.Hornet, 22, -8, 5), new(NPCID.Hornet, -22, -8, 10)]),
        ["bones_walk"] = ("dungeon", [new(NPCID.AngryBones, 14, 0, 0, true), new(NPCID.AngryBonesBig, -16, 0, 0, true),
            new(NPCID.AngryBonesBigMuscle, 22, 0, 10, true), new(NPCID.CursedSkull, -20, -6, 15)]),
    };

    private static readonly Dictionary<string, Point> sites = [];
    private static List<(int type, int stack, int prefix)> kit;
    private Spawn[] wave;
    private readonly HashSet<int> spawned = [], ours = [];
    private Point site;
    private int life0, kills, spawns, reach;
    private string note;

    public override void Start(Player p)
    {
        if (!Scenarios.TryGetValue(scenario, out var sc)) { Result = $"fail: unknown bench scenario {scenario}"; return; }
        wave = sc.Wave;
        if (!sites.TryGetValue(sc.Site, out site))
        {
            site = FindSite(p, sc.Site);
            if (site.X < 0) { Result = $"fail: no {sc.Site} site"; return; }
            sites[sc.Site] = site;
        }
        // The kit the first segment saw, every segment (arrows, potions and grenades spent stay out of the next trial).
        if (kit == null) kit = Enumerable.Range(0, 59).Select(i => (p.inventory[i].type, p.inventory[i].stack, (int)p.inventory[i].prefix)).ToList();
        for (int i = 0; i < 59; i++)
        {
            (int type, int stack, int prefix) = kit[i];
            if (p.inventory[i].type == type && p.inventory[i].stack == stack) continue;
            p.inventory[i].SetDefaults(type);
            if (type > 0)
            {
                p.inventory[i].stack = stack;
                if (prefix > 0) p.inventory[i].Prefix(prefix);
            }
        }
        for (int i = 0; i < Player.MaxBuffs; i++) p.buffType[i] = p.buffTime[i] = 0;
        p.potionDelay = 0;
        foreach (NPC n in Main.npc) if (n.active && !n.townNPC && !n.friendly) n.active = false;
        foreach (Projectile pr in Main.projectile) if (pr.active && pr.hostile) pr.active = false;
        p.position = new Vector2(site.X * 16 + 8 - p.width / 2f, (site.Y + 1) * 16 - p.height);
        p.velocity = Vector2.Zero;
        p.fallStart = p.fallStart2 = (int)(p.position.Y / 16f);
        p.statLife = p.statLifeMax2;
        p.immune = false;
        life0 = p.statLife;
        note = $"{scenario} at {sc.Site} {site.X},{site.Y}";
        Nav.Log?.Invoke($"bench {note} (mode {mode})");
    }

    public override void Control(Player p)
    {
        Tick++;
        // The wave again every `period` seconds (a long wait meets a steady stream, not one pack).
        // 25 s to settle first (a waiting step arrives before what attacks it, and waits for minutes).
        if (Tick <= Quiet) { Wait(p); return; }
        int t = Tick - Quiet;
        int round = period > 0 ? (t - 1) / (period * 60) : 0;
        for (int key = 0; key < wave.Length; key++)
        {
            Spawn s = wave[key];
            int due = round * period * 60 + s.At * 60 + 1;
            if (t < due || !spawned.Add(round * 100 + key)) continue;
            if (ours.Count >= 8) continue;
            Point at = Along(s);
            float ai0 = 0f, ai1 = 0f;
            int px = at.X * 16 + 8, py = (at.Y + 1) * 16;
            if (s.Type == NPCID.ManEater)
            {
                // AI_013 hangs from the tile in ai[0..1]: the floor under its spot.
                ai0 = at.X;
                ai1 = at.Y + 1;
                py -= 32;
            }
            int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_DebugCommand("GuardBench"), px, py, s.Type, ai0: ai0, ai1: ai1);
            if (i < Main.maxNPCs)
            {
                ours.Add(i);
                spawns++;
                Nav.Log?.Invoke($"bench spawn {Lang.GetNPCNameValue(s.Type)}#{i} at {at.X - site.X},{at.Y - site.Y}");
            }
        }
        // Diagnostics: how far a rooted plant's head gets from its root (Guard.Reach's model).
        foreach (int i in ours)
            if (Main.npc[i].active && Main.npc[i].aiStyle == NPCAIStyleID.ManEater)
                reach = Math.Max(reach, (int)Vector2.Distance(Main.npc[i].Center, Guard.Root(Main.npc[i])));
        foreach (int i in ours.ToList())
            if (!Main.npc[i].active || Main.npc[i].life <= 0)
            {
                ours.Remove(i);
                kills++;
            }
        Wait(p);
        if (period == 0 && Tick > Quiet + 30 && spawned.Count == wave.Length && ours.Count == 0) Result = "success";
    }

    private const int Quiet = 1500;

    /// <summary>After 110 s of waves the wait ends: the guard takes its refuge down and the pilot walks off, as a step that
    /// moves on would (rp4: the campaign's deaths came at the exit, which a bench that only waited never saw).</summary>
    private const int ExitAfter = 110 * 60;
    private bool released;

    private void Wait(Player p)
    {
        if (Tick > Quiet + ExitAfter)
        {
            if (!released && Guard != null && Guard.Release(p, this)) return;
            released = true;
            Walk(p);
            return;
        }
        if (mode == "walk" || scenario.EndsWith("_walk")) Walk(p);
        else if (Guard != null) Guard.Idle(p, this);
        else Brake(p);
    }

    /// <summary>Walk mode (and "_walk" scenarios): back and forth 30 tiles either side of the site (travel under attack).</summary>
    private int walkDir = 1;

    private void Walk(Player p)
    {
        int gx = site.X + walkDir * 30;
        if (Nav.Goal is not BoxGoal b || b.X0 != gx) Nav.SetGoal(new BoxGoal(gx, site.Y - 4, gx, site.Y + 4));
        Nav.Control(p);
        if (Nav.Arrived || Nav.Failure != null) walkDir = -walkDir;
    }

    /// <summary>
    /// The spawn cell, the same whatever the pilot built at the site: a flyer's the open 2x2 cell nearest the offset at
    /// least 10 tiles from the site; a walker's the floor cell at the offset's column (within 3 rows of the site's) whose
    /// floor runs to within 2 cells of the site; a worm's head the offset itself (it burrows).
    /// </summary>
    private Point Along(Spawn s)
    {
        Point want = new(site.X + s.Dx, site.Y + s.Dy);
        if (s.Type == NPCID.BoneSerpentHead) return want;
        // A rooted plant: on any floor (2 rows of air) nearest the offset, at least as far out as the offset (a waiting
        // pilot starts out of its ~22-tile reach when the offset says so) and at most 10 columns further.
        if (s.Type == NPCID.ManEater)
            for (int k = 0; k <= 10; k++)
            {
                int x = want.X + Math.Sign(s.Dx) * k;
                for (int dy = 0; dy <= 15; dy++)
                    foreach (int yy in new[] { site.Y + dy, site.Y - dy })
                        if (Clear(x, yy, 2, 1) && Navigator.SolidTile(x, yy + 1)) return new Point(x, yy);
            }
        if (!s.Floor)
        {
            Point best = want;
            float bd = float.MaxValue;
            for (int dx = -8; dx <= 8; dx++)
            for (int dy = -8; dy <= 8; dy++)
            {
                Point c = new(want.X + dx, want.Y + dy);
                if (Vector2.Distance(c.ToVector2(), site.ToVector2()) < 10f || !Clear(c.X, c.Y, 2, 2)) continue;
                float d = dx * dx + dy * dy;
                if (d < bd) { bd = d; best = c; }
            }
            return best;
        }
        int sign = Math.Sign(s.Dx);
        for (int dist = Math.Abs(s.Dx); dist >= 6; dist--)
        {
            int x = site.X + sign * dist;
            for (int yy = site.Y - 3; yy <= site.Y + 3; yy++)
                if (Clear(x, yy, 3, 1) && Navigator.SolidTile(x, yy + 1) && Connected(x, yy)) return new Point(x, yy);
        }
        return new Point(site.X + sign * 6, site.Y);
    }

    /// <summary>A walk along the floor from (x, y) back to 2 cells from the site, a step of at most two rows at a time.</summary>
    private bool Connected(int x, int y)
    {
        int sign = Math.Sign(site.X - x);
        for (int cx = x + sign; Math.Abs(cx - site.X) > 2; cx += sign)
        {
            int fy = -1;
            for (int yy = y - 2; yy <= y + 2 && fy < 0; yy++)
                if (Clear(cx, yy, 3, 1) && Navigator.SolidTile(cx, yy + 1)) fy = yy;
            if (fy < 0) return false;
            y = fy;
        }
        return true;
    }

    private static bool Clear(int x, int y, int rows, int cols)
    {
        for (int c = 0; c < cols; c++)
        for (int r = 0; r < rows; r++)
            if (!WorldGen.InWorld(x + c, y - r, 5) || Navigator.SolidTile(x + c, y - r) || Main.tile[x + c, y - r].LiquidAmount > 0) return false;
        return true;
    }

    /// <summary>
    /// A standing cell (3 rows of air, a solid floor, a run of 7 such cells either side within a row) in the biome:
    /// hell the pilot's own cell when it is in the underworld; dungeon the nearest to 40 rows under the entrance with
    /// a dungeon wall behind; jungle the median one over the underground jungle's grass.
    /// </summary>
    private static Point FindSite(Player p, string biome)
    {
        Point me = Navigator.NodeOf(p);
        if (biome == "hell") return p.ZoneUnderworldHeight && Stand(me.X, me.Y) ? me : new Point(-1, -1);
        var cands = new List<Point>();
        if (biome == "dungeon")
        {
            int cx = Main.dungeonX, cy = Main.dungeonY + 40;
            for (int x = cx - 150; x <= cx + 150; x++)
            for (int y = Main.dungeonY + 15; y < Math.Min(Main.maxTilesY - 210, Main.dungeonY + 160); y++)
            {
                if (!WorldGen.InWorld(x, y, 20) || !Stand(x, y) || !Main.wallDungeon[Main.tile[x, y].WallType]) continue;
                ushort f = Main.tile[x, y + 1].TileType;
                if (f is TileID.BlueDungeonBrick or TileID.GreenDungeonBrick or TileID.PinkDungeonBrick && Flat(x, y)) cands.Add(new Point(x, y));
            }
            return cands.Count == 0 ? new Point(-1, -1) : cands.MinBy(c => Math.Abs(c.X - cx) + Math.Abs(c.Y - cy) * 2 - Room(c) * 4);
        }
        for (int x = 100; x < Main.maxTilesX - 100; x += 2)
        for (int y = (int)Main.worldSurface + 30; y < Main.maxTilesY - 220; y++)
            if (Stand(x, y) && Main.tile[x, y + 1].TileType is TileID.JungleGrass or TileID.Mud && Main.tile[x, y].WallType is WallID.JungleUnsafe or WallID.MudUnsafe
                && Flat(x, y, 4)) cands.Add(new Point(x, y));
        return cands.Count == 0 ? new Point(-1, -1) : cands.OrderBy(c => c.X).ElementAt(cands.Count / 2);
    }

    private static bool Stand(int x, int y) =>
        WorldGen.InWorld(x, y, 5) && !Navigator.SolidTile(x, y) && !Navigator.SolidTile(x, y - 1) && !Navigator.SolidTile(x, y - 2)
        && Navigator.SolidTile(x, y + 1) && Main.tile[x, y].LiquidAmount == 0;

    /// <summary>Open floor cells either side along the row (up to 20): a corridor the wave can come down.</summary>
    private static int Room(Point c)
    {
        int n = 0;
        foreach (int d in new[] { -1, 1 })
            for (int k = 1; k <= 20 && Stand(c.X + d * k, c.Y); k++) n++;
        return n;
    }

    private static bool Flat(int x, int y, int half = 7)
    {
        for (int dx = -half; dx <= half; dx++)
            if (!Stand(x + dx, y)) return false;
        return true;
    }

    public override object Detail => new { scenario, mode, site = new[] { site.X, site.Y }, kills, spawns, reach, left = ours.Count, note };
}
