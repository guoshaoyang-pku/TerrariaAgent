using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.UI;

namespace BossPilot.Campaign;

/// <summary>
/// A test outside the route ("loot_audit"): the money the desert really gives, to check scripts/wr_money.py's scan.
/// Around the bottle chest (the pyramid and its desert: `radius` columns either side, from 80 rows over the surface
/// line to 150 under the cavern line) the pilot is teleported to every chest (opened, Loot All), every pot (broken:
/// WorldGen.KillTile, the drops picked up) and every Gold/Silver/Copper/Platinum Coin Pile tile (mined), held in place
/// and unhurt; coins and the shop value (Purse.Value) of what each kind gave are counted.
/// </summary>
internal sealed class LootAuditTask(int radius) : Step
{
    private readonly List<(string kind, Point at)> targets = [];
    private readonly Dictionary<string, long> coins = [], value = [];
    private readonly Dictionary<string, int> count = [];
    private readonly List<object> log = [];
    private int index = -1, phase, ticks;
    private long coins0, value0;
    private Vector2 hold;

    public override void Start(Player p)
    {
        Chest bottle = Main.chest.FirstOrDefault(c => c != null && c.item.Any(it => it != null && it.type == ItemID.SandstorminaBottle));
        Point o = bottle != null ? new Point(bottle.x, bottle.y) : new Point(Main.spawnTileX, Main.spawnTileY);
        int y0 = (int)Main.worldSurface - 80, y1 = (int)Main.rockLayer + 150;
        for (int x = Math.Max(10, o.X - radius); x <= Math.Min(Main.maxTilesX - 10, o.X + radius); x++)
        for (int y = Math.Max(10, y0); y <= Math.Min(Main.maxTilesY - 10, y1); y++)
        {
            Tile t = Main.tile[x, y];
            if (!t.HasTile) continue;
            if (t.TileType == TileID.Pots && t.TileFrameX % 36 == 0 && t.TileFrameY % 36 == 0) targets.Add(("pot", new Point(x, y)));
            else if (t.TileType is TileID.CopperCoinPile or TileID.SilverCoinPile or TileID.GoldCoinPile or TileID.PlatinumCoinPile) targets.Add(("pile", new Point(x, y)));
        }
        for (int i = 0; i < Main.maxChests; i++)
        {
            Chest c = Main.chest[i];
            if (c != null && Math.Abs(c.x - o.X) <= radius && c.y >= y0 && c.y <= y1 && !Chest.IsLocked(c.x, c.y)) targets.Add(("chest", new Point(c.x, c.y)));
        }
        coins0 = Purse.Copper(p);
        value0 = Purse.BagValue(p);
        Nav.Log?.Invoke($"loot audit around {o.X},{o.Y}: {targets.Count(t => t.kind == "chest")} chests, {targets.Count(t => t.kind == "pot")} pots, {targets.Count(t => t.kind == "pile")} coin pile tiles");
        Next(p);
    }

    private void Next(Player p)
    {
        index++;
        phase = ticks = 0;
        if (index >= targets.Count) Result = "success";
    }

    public override void Control(Player p)
    {
        if (Result != null) return;
        p.statLife = p.statLifeMax2;
        p.immune = true;
        p.immuneTime = 60;
        var (kind, at) = targets[index];
        ticks++;
        if (phase == 0)
        {
            hold = new Vector2(at.X * 16 - 8, at.Y * 16 - 40);
            phase = 1;
            before = (Purse.Copper(p), Purse.BagValue(p));
        }
        p.position = hold;
        p.velocity = Vector2.Zero;
        // Teleported, not fallen: no fall damage.
        p.fallStart = p.fallStart2 = (int)(p.position.Y / 16f);
        if (phase == 1 && ticks >= 3)
        {
            Tile t = Main.tile[at.X, at.Y];
            if (kind == "chest")
            {
                int ci = Chest.FindChest(at.X, at.Y);
                if (ci >= 0)
                {
                    p.OpenChest(at.X, at.Y, ci);
                    ChestUI.LootAll();
                    p.chest = -1;
                    Main.playerInventory = false;
                }
            }
            else if (t.HasTile) WorldGen.KillTile(at.X, at.Y);
            phase = 2;
        }
        else if (phase == 2)
        {
            // The drops: stand on each one within 12 tiles in turn (the normal pickup), 40 ticks in all.
            Item near = Main.item.FirstOrDefault(it => it.active && Vector2.Distance(it.Center, new Vector2(at.X * 16, at.Y * 16)) < 12 * 16);
            if (near != null) hold = near.Center - new Vector2(p.width / 2f, p.height / 2f);
            if (ticks > 45 || near == null && ticks > 12)
            {
                long dc = Purse.Copper(p) - before.coins, dv = Purse.BagValue(p) - before.value;
                coins[kind] = coins.GetValueOrDefault(kind) + dc;
                value[kind] = value.GetValueOrDefault(kind) + dv;
                count[kind] = count.GetValueOrDefault(kind) + 1;
                if (kind == "chest" || dc >= 10000) log.Add(new { kind, at = new[] { at.X, at.Y }, coins = dc, value = dv });
                if (Bag.FreeSlots(p) < 4) Bag.MakeRoom(p, 6);
                Next(p);
            }
        }
    }

    private (long coins, long value) before;

    public override object Detail => new
    {
        targets = targets.Count, done = Math.Min(index, targets.Count), count, coins, value,
        coins_total = Purse.Copper(Main.LocalPlayer) - coins0, value_total = Purse.BagValue(Main.LocalPlayer) - value0, log,
    };
}
