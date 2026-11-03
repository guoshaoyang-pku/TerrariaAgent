using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.UI;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// The WR opening's first segment ("desert_bottle"): from spawn with the starting tools, to the chest holding a
/// Sandstorm in a Bottle (the pyramid's, or an underground desert chest), dug and walked to by the navigator;
/// the chest is emptied like ChestTask does it (right click, LootAll) and the bottle worn (Bag.Equip). The chest
/// is the one at x/y when given (scripts/desert_prefilter.py's position), else the loaded chest holding a bottle
/// nearest by travel estimate; worlds without one are rejected before the run (scripts/wr_seeds.json).
/// </summary>
internal sealed class DesertBottleTask(int? x, int? y) : Step
{
    private int chest = -1, openTicks, fallbacks, reachTicks = -1, hop, hopDir, hops;
    /// <summary>The bottle chest (a chest detour leaves it alone).</summary>
    public int TargetChest => chest;
    /// <summary>Game ticks (Main.GameUpdateCount), not Tick: the combat layer's turns count too.</summary>
    private uint startTick;
    private readonly List<string> taken = [];
    private List<string> equipped = [];
    private Point at;

    public override void Start(Player p)
    {
        startTick = Main.GameUpdateCount;
        if (Bag.Owned(p, ItemID.SandstorminaBottle) > 0)
        {
            equipped = Bag.Equip(p);
            Result = "success";
            return;
        }
        Point from = Navigator.NodeOf(p);
        float best = float.MaxValue;
        for (int i = 0; i < Main.maxChests; i++)
        {
            Chest c = Main.chest[i];
            if (c == null || !c.item.Any(it => it != null && it.type == ItemID.SandstorminaBottle)) continue;
            float d = x is int cx && y is int cy ? Vector2.Distance(new Vector2(c.x, c.y), new Vector2(cx, cy)) : Resources.TravelEstimate(from, new Point(c.x, c.y));
            if (d < best)
            {
                best = d;
                chest = i;
            }
        }
        if (chest < 0)
        {
            Result = "fail: no chest holds a Sandstorm in a Bottle";
            return;
        }
        Chest ch = Main.chest[chest];
        at = new Point(ch.x, ch.y);
        Nav.Log?.Invoke($"bottle chest {chest} at {ch.x},{ch.y} (dx {ch.x - Main.spawnTileX}, dy {ch.y - Main.spawnTileY})");
        // Surface first (ChestCrawl's way): seed 221's walk tunnelled into the sand dune heaped against the pyramid's
        // side 44 columns short of the chest and was buried there (no path on every attempt); over the dune instead.
        Nav.SetGoal(new SurfaceFirst(new ReachGoal([at, new Point(ch.x + 1, ch.y), new Point(ch.x, ch.y + 1), new Point(ch.x + 1, ch.y + 1)], Navigator.PickBoost(p)), ch.x - 4, ch.x + 5));
    }

    public override void Control(Player p)
    {
        if (!Nav.Arrived)
        {
            FollowNav(p);
            HopAntlion(p);
            return;
        }
        if (reachTicks < 0) reachTicks = Ticks;
        Chest c = Main.chest[chest];
        // In reach: a right click on the chest, the way ChestTask opens one (the direct open when it never fires headless).
        if (p.chest != chest)
        {
            Brake(p);
            Navigator.Aim(at);
            p.controlUseTile = ++openTicks % 2 == 1;
            if (openTicks > 30)
            {
                fallbacks++;
                p.OpenChest(c.x, c.y, chest);
            }
            return;
        }
        taken.AddRange(c.item.Where(it => it != null && !it.IsAir).Select(it => $"{Bag.Name(it.type)} x{it.stack}"));
        ChestUI.LootAll();
        p.chest = -1;
        Main.playerInventory = false;
        equipped = Bag.Equip(p);
        bool worn = Enumerable.Range(3, 7).Any(a => p.armor[a].type == ItemID.SandstorminaBottle);
        Result = worn ? "success" : "fail: bottle not worn";
    }

    private const int HopTicks = 45;

    /// <summary>
    /// A buried Antlion on the path is jumped over: a full jump, the direction held through the whole arc (from a
    /// standstill a 20-tick hop gains ~1 tile across, k_s47: it landed back on the Antlion nine times). The navigator walks
    /// into it: each bite knocks the pilot back, it walks in again (h_s19: two deaths in one spot, 10 life per bite
    /// plus its sand), and the copper sword cannot kill it (45 life, 10 defense).
    /// </summary>
    private void HopAntlion(Player p)
    {
        if (hop > 0)
        {
            hop--;
            p.controlJump = hop > HopTicks - 20;
            p.controlLeft = hopDir < 0;
            p.controlRight = hopDir > 0;
            return;
        }
        int dir = p.controlRight ? 1 : p.controlLeft ? -1 : 0;
        if (dir == 0 || !Navigator.Grounded(p) || !p.releaseJump) return;
        foreach (NPC n in Main.ActiveNPCs)
        {
            if (n.type != NPCID.Antlion) continue;
            float dx = (n.Center.X - p.Center.X) * dir, dy = n.Center.Y - p.Center.Y;
            if (dx < 0 || dx > 5 * 16 || System.Math.Abs(dy) > 4 * 16) continue;
            hop = HopTicks;
            hopDir = dir;
            hops++;
            Nav.Log?.Invoke($"antlion ahead at {dx / 16:F1},{dy / 16:F1}: hop");
            return;
        }
    }

    private int Ticks => (int)(Main.GameUpdateCount - startTick);

    public override bool UsesItem => chest >= 0 && Nav.Arrived;

    /// <summary>
    /// On the way: no evasive jumps at what the starting copper sword cannot reach (db_s47b: three deaths to Vultures,
    /// 65 s of dodging on the open sand 80 tiles short of the pyramid); the pilot runs on like a runner does and
    /// still swings at whatever comes into reach.
    /// </summary>
    public override bool HoldStill => !Nav.Arrived;

    public override object Detail => new { chest = new[] { at.X, at.Y }, dx = at.X - Main.spawnTileX, dy = at.Y - Main.spawnTileY, reach_ticks = reachTicks, ticks = Ticks, taken, equipped, open_fallbacks = fallbacks, antlion_hops = hops };
}
