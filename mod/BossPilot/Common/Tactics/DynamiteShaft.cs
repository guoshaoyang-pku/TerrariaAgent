using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Common.Tactics;

/// <summary>
/// The runners' Destroyer kill (Classic WR, Sn0wMak3r 48:12, video 30:20-30:48): a narrow shaft
/// dug straight down from the surface, the pilot at its lip, Dynamite dropped down it while the
/// worm homes up from below through the ground. Dynamite (projectile 29, thrown every 40 ticks at
/// 4 px/tick) explodes at the end of its fuse into a 250 x 250 px box doing 250 to every NPC in it;
/// the Destroyer's 80 segments share one life (realLife), so a blast among packed segments deals
/// 250 times the segments it covers (Expert's /5 for explosives only applies to the Eater of
/// Worlds). The blast also breaks tiles (radius 7), so the shaft opens into a crater where the body
/// keeps passing.
///
/// The pilot stands on a short platform `Perch` tiles over the opening, beside the gap over the
/// shaft, and drops a stick through the gap every swing (Dynamite does not auto-reuse: one press
/// per throw). Standing at the lip failed: the pilot's own blasts hurt it and broke the ground
/// under it, and it fell down the shaft to the worm. The log line per second gives the boss life,
/// so the life lost per second says how many segments the blasts reached.
/// </summary>
public sealed class DynamiteShaft : BossPlan
{
    public readonly BossPlan Inner;
    private readonly int depth;
    private Point lip;
    private bool dug;
    private const int Perch = 12;
    private int ticks, throws, lastLife = -1;

    public DynamiteShaft(BossPlan inner, int depth)
    {
        Inner = inner;
        this.depth = depth;
    }

    public override string Boss => Inner.Boss;
    public override string Name => $"Dynamite({Inner.Name})";
    public override Point ArenaSite(ScenarioConfig s) => Inner.ArenaSite(s);
    public override NPC Focus(Player p) => Inner.Focus(p);

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Inner.GrantLoadout(p, s);
        p.inventory[9].SetDefaults(ItemID.Dynamite);
        p.inventory[9].stack = 999;
    }

    /// <summary>The surface only: the shaft is the arena (no sky bridge for this fight).</summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        int ground = site.Y;
        while (ground > 50 && Navigable(site.X, ground - 1)) ground--;
        while (ground < Main.maxTilesY - 50 && !Main.tile[site.X, ground].HasTile) ground++;
        // Two columns, `depth` tiles down from the surface, cleared of tiles and liquid.
        for (int y = ground; y < ground + depth; y++)
        for (int x = site.X + 1; x <= site.X + 2; x++)
        {
            Tile t = Main.tile[x, y];
            t.ClearTile();
            t.LiquidAmount = 0;
        }
        // A perch: platforms over the left lip, a gap over the shaft, platforms past it.
        for (int x = site.X - 3; x <= site.X + 5; x++)
            if (x < site.X + 1 || x > site.X + 2) WorldGen.PlaceTile(x, ground - Perch, TileID.Platforms, mute: true, forced: true);
        lip = new Point(site.X, ground);
        dug = true;
        ticks = throws = 0;
        lastLife = -1;
    }

    private static bool Navigable(int x, int y) => !Main.tile[x, y].HasTile || !Main.tileSolid[Main.tile[x, y].TileType];

    public override void SpawnBoss(Player p, ScenarioConfig s)
    {
        // The pilot stands on the ground at the shaft's left lip; the worm comes from 80 tiles below.
        p.position = new Vector2(lip.X * 16f + 8f - p.width / 2f, (lip.Y - Perch) * 16f - p.height);
        p.velocity = Vector2.Zero;
        p.fallStart = lip.Y - Perch - 3;
        int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_BossSpawn(p), lip.X * 16, (lip.Y + 80) * 16, NPCID.TheDestroyer, Start: 1);
        if (i < Main.maxNPCs) Main.npc[i].target = p.whoAmI;
    }

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        ticks++;
        if (!dug) return false;
        int life = boss?.realLife >= 0 ? Main.npc[boss.realLife].life : boss?.life ?? 0;
        if (ticks % 60 == 0)
        {
            JoustLog.Line($"dynamite t {ticks / 60}s life {life} (-{(lastLife < 0 ? 0 : lastLife - life)}/s) throws {throws} pilot {p.statLife}/{p.statLifeMax2} at {p.Center / 16f}");
            lastLife = life;
        }
        if (p.statLife < p.statLifeMax2 / 2 && p.potionDelay == 0) p.QuickHeal();
        // Hold still on the perch; drop each stick through the gap, straight down the shaft.
        if (p.itemAnimation == 0) p.selectedItem = 9;
        FightContext.Aim(new Vector2((lip.X + 2) * 16f, (lip.Y + 6) * 16f));
        bool press = p.selectedItem == 9 && p.inventory[9].stack > 0 && p.itemAnimation == 0 && (ticks & 1) == 0;
        p.controlUseItem = press;
        if (press) throws++;
        return true;
    }
}
