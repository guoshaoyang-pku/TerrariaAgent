using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Route flag tree_shake (user, 2026-11-08: shake every tree on the way, eat the fruit): one axe swing at each tree trunk in reach while walking, no stop.
/// An axe hit that does not fell the tree shakes it (WorldGen.KillTile fail=true -> ShakeTree), once per tree per day, if its top is leafy and clear:
/// acorn 1/7, wood 1/12, coins 1/20, then critters, fruit 1/12 on forest trees. Fruit is food (Well Fed, buff 26: move speed, defense, damage); one is
/// eaten when no Well Fed is up. Counts go to the log.
/// </summary>
internal static class TreeShake
{
    public static bool Enabled;
    public static int Shakes, Eaten;
    private static readonly HashSet<Point> done = [];
    private static bool wasDay = true;

    public static void Tick(Player p, CampaignSegment spec, TaskExec exec)
    {
        if (!Enabled) return;
        if (Main.dayTime && !wasDay) done.Clear();
        wasDay = Main.dayTime;
        if (p.itemAnimation > 0 || p.controlUseItem || exec.UsesItem || spec.Type is "chop" or "fight" or "house") return;
        Eat(p);
        if (p.itemAnimation > 0 || p.controlUseItem || exec.Nav.Mode != "plan" || p.Center.Y / 16f > Main.worldSurface) return;
        Item axe = p.inventory[Bag.AxeSlot];
        if (axe.axe <= 0) return;
        int px = (int)(p.Center.X / 16f), py = (int)(p.Center.Y / 16f);
        for (int x = px - 4; x <= px + 4; x++)
            for (int y = py - 3; y <= py + 2; y++)
            {
                Tile t = Main.tile[x, y];
                if (!t.HasTile || t.TileType != TileID.Trees) continue;
                int b = y;
                while (b < Main.maxTilesY - 10 && Main.tile[x, b + 1].HasTile && Main.tile[x, b + 1].TileType == TileID.Trees) b++;
                var key = new Point(x, b);
                if (done.Contains(key) || !Navigator.InReach(p, new Point(x, y), axe.tileBoost)) continue;
                done.Add(key);
                Shakes++;
                p.selectedItem = Bag.AxeSlot;
                Navigator.Aim(new Point(x, y));
                p.controlUseItem = true;
                Console.WriteLine($"[BossPilot] tree_shake: tree at {x},{b} ({Shakes} shakes, {Eaten} fruit eaten)");
                return;
            }
    }

    private static void Eat(Player p)
    {
        if (p.HasBuff(BuffID.WellFed) || p.HasBuff(BuffID.WellFed2) || p.HasBuff(BuffID.WellFed3)) return;
        int slot = Array.FindIndex(p.inventory, 0, 50, it => !it.IsAir && it.buffType is BuffID.WellFed or BuffID.WellFed2 or BuffID.WellFed3 && it.consumable);
        if (slot < 0) return;
        p.selectedItem = slot;
        p.controlUseItem = true;
        Eaten++;
        Console.WriteLine($"[BossPilot] tree_shake: ate {p.inventory[slot].Name} ({Eaten} eaten)");
    }
}
