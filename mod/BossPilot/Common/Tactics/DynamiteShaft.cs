using System;
using System.Linq;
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
    private const int Perch = 10, Dodge = 7;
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
        // No knockback (a dungeon chest item on the route): one hit used to throw the pilot off its
        // one-wide pillar, into its own blasts and the worm's path.
        // Classic has accessory slots 3-7 (8 needs the Demon Heart, 9 is Master-only).
        int slot = 7;
        for (int i = 3; i <= 7; i++)
            if (p.armor[i].IsAir) { slot = i; break; }
        p.armor[slot].SetDefaults(ItemID.CobaltShield);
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
        // The WR's perch: a one-wide pillar of blocks beside the opening, the pilot on top, out of
        // the blast box (a platform row was smashed by the rising worm and dropped the pilot).
        for (int y = ground - Perch; y < ground; y++) WorldGen.PlaceTile(site.X, y, TileID.Stone, mute: true, forced: true);
        // A ledge to step onto while the head shoots up past the perch column.
        for (int x = site.X - Dodge; x < site.X; x++) WorldGen.PlaceTile(x, ground - Perch, TileID.Stone, mute: true, forced: true);
        lip = new Point(site.X, ground);
        dug = true;
        ticks = throws = 0;
        lastLife = -1;
    }

    private static bool Navigable(int x, int y) => !Main.tile[x, y].HasTile || !Main.tileSolid[Main.tile[x, y].TileType];

    public override void SpawnBoss(Player p, ScenarioConfig s)
    {
        // The pilot stands on the ground at the shaft's left lip; the worm comes from 80 tiles below.
        p.position = new Vector2((lip.X - 2) * 16f + 8f - p.width / 2f, (lip.Y - Perch) * 16f - p.height);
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
            JoustLog.Line($"dynamite t {ticks / 60}s life {life} (-{(lastLife < 0 ? 0 : lastLife - life)}/s) throws {throws} pilot {p.statLife}/{p.statLifeMax2} at {p.Center / 16f} noKB {p.noKnockback} acc {string.Join(",", System.Linq.Enumerable.Range(3, 5).Select(i => p.armor[i].Name))}");
            lastLife = life;
        }
        if (p.statLife < p.statLifeMax2 / 2 && p.potionDelay == 0) p.QuickHeal();
        // The head homes up the pilot's own column: step to the far end of the ledge while it is close
        // below or above, back over the pit once it has passed.
        NPC head = null;
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.TheDestroyer) { head = n; break; }
        // Home is two tiles in from the edge over the pit (running back at boot speed overshot a one-tile edge).
        float homeX = (lip.X - 2) * 16f + 8f, awayX = (lip.X - Dodge + 1) * 16f + 8f;
        bool near = head != null && Math.Abs(head.Center.X - homeX) < 120f && head.Center.Y > p.Center.Y - 400f && head.Center.Y < p.Center.Y + 420f;
        float wantX = near ? awayX : homeX;
        float dx = wantX - p.Center.X;
        // Walk toward it; inside 12 px let go, and brake against any speed left near the edge side.
        p.controlRight = dx > 12f || Math.Abs(dx) <= 12f && p.velocity.X < -0.5f;
        p.controlLeft = dx < -12f || Math.Abs(dx) <= 12f && p.velocity.X > 0.5f;
        // Drop each stick at the pit mouth.
        if (p.itemAnimation == 0) p.selectedItem = 9;
        FightContext.Aim(new Vector2((lip.X + 2) * 16f, (lip.Y + 2) * 16f));
        bool press = p.selectedItem == 9 && p.inventory[9].stack > 0 && p.itemAnimation == 0 && (ticks & 1) == 0;
        p.controlUseItem = press;
        if (press) throws++;
        return true;
    }
}
