using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Common.Tactics;

/// <summary>
/// The runners' Destroyer kill (Classic WR, Sn0wMak3r 48:12, 1080p video 30:38-30:50): the pilot
/// stands on a wooden platform ~18 tiles over a 2-wide shaft dug down from the surface, drops
/// Dynamite down it for ~6 s, and only then uses the Mechanical Worm. The worm homes up the shaft
/// at the pilot while the lit sticks go off inside it: 80000 -> 0 in ~4 s after the summon, no
/// damage taken (frames: 80000, 61137, 42758, 24837, 8057 one second apart).
///
/// Dynamite (projectile 29, one per 40-tick swing, no auto-reuse) explodes when its fuse ends into a
/// 250 x 250 px box doing 250 to every NPC in it; the 80 segments share one life (realLife), so each
/// segment inside a box costs the worm 250 - defense/2. Throwing before the summon is what makes it
/// fast: the sticks are already lying in the shaft when the body streams up through it.
///
/// Parameters (for the campaign director): perch height, shaft depth, pre-throw ticks before the
/// summon, how far away the worm spawns (vanilla SpawnOnPlayer puts bosses off-screen, 60-170
/// tiles to the side; it cannot run headless, so the spawn is placed at that distance).
/// </summary>
public sealed class DynamiteShaft : BossPlan
{
    public readonly BossPlan Inner;
    private readonly int depth, perch, preThrow, spawnDx, spawnBelow, pad;
    private Point lip;
    private bool dug, summoned;
    private int padY = -1;
    private int ticks, throws, lastLife = -1, summonTick;

    public DynamiteShaft(BossPlan inner, int depth, int perch = 18, int preThrow = 360, int spawnDx = 100, int spawnBelow = 80, int pad = 0)
    {
        Inner = inner;
        this.depth = depth;
        this.perch = perch;
        this.preThrow = preThrow;
        this.spawnDx = spawnDx;
        this.spawnBelow = spawnBelow;
        this.pad = pad;
    }

    public static DynamiteShaft Parse(string tactic, BossPlan inner)
    {
        int d = 10, h = 18, pre = 360, sx = 100, b = 80, k = 0;
        foreach (string f in tactic.Split(':')[1..])
        {
            int v = int.Parse(f[1..]);
            switch (f[0]) { case 'd': d = v; break; case 'h': h = v; break; case 'p': pre = v; break; case 's': sx = v; break; case 'b': b = v; break; case 'k': k = v; break; }
        }
        return new DynamiteShaft(inner, d, h, pre, sx, b, k);
    }

    public override string Boss => Inner.Boss;
    public override string Name => $"Dynamite({Inner.Name},d{depth},h{perch},pre{preThrow},{(pad > 0 ? $"pad{pad}," : "")}{(spawnDx < 0 ? "vanilla" : spawnDx == 0 ? $"below{spawnBelow}" : $"side{spawnDx}")})";
    public override Point ArenaSite(ScenarioConfig s) => Inner.ArenaSite(s);
    public override NPC Focus(Player p) => Inner.Focus(p);
    public override bool Pending => !summoned;

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Inner.GrantLoadout(p, s);
        p.inventory[9].SetDefaults(ItemID.Dynamite);
        p.inventory[9].stack = 999;
        // No knockback: one hit used to throw the pilot off its platform into its own blasts.
        // Classic has accessory slots 3-7 (8 needs the Demon Heart, 9 is Master-only).
        int slot = 7;
        for (int i = 3; i <= 7; i++)
            if (p.armor[i].IsAir) { slot = i; break; }
        p.armor[slot].SetDefaults(ItemID.CobaltShield);
    }

    /// <summary>The surface only: the shaft is the arena (no sky bridge for this fight).</summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        if (pad > 0) site = ClearSky(site);
        int ground = site.Y;
        while (ground > 50 && Navigable(site.X, ground - 1)) ground--;
        while (ground < Main.maxTilesY - 50 && !Main.tile[site.X, ground].HasTile) ground++;
        lip = new Point(site.X, ground);
        if (pad > 0)
        {
            // Sky variant: the pilot is over `perch` tiles up, more than the 94 rows SpawnOnPlayer
            // searches, so the ground offers no spawn spot; the only one left is a pad of Cobalt
            // (explosions cannot break Hardmode ore) `pad` tiles under the pilot, outside the
            // 36-row safe box. The sticks land on the pad, and the worm spawns stacked on them.
            int py = ground - perch + pad;
            for (int x = site.X - 3; x <= site.X + 7; x++)
                WorldGen.PlaceTile(x, py, TileID.Cobalt, mute: true, forced: true);
            padY = py;
        }
        else
        {
        // Two columns, `depth` tiles down from the surface, cleared of tiles and liquid.
        for (int y = ground; y < ground + depth; y++)
        for (int x = site.X + 1; x <= site.X + 2; x++)
        {
            Tile t = Main.tile[x, y];
            t.ClearTile();
            t.LiquidAmount = 0;
        }
        }
        // The WR's perch: a short wooden platform in the air beside the shaft's mouth, so sticks
        // dropped off its right edge fall straight down the shaft.
        for (int x = site.X - 2; x <= site.X; x++)
            WorldGen.PlaceTile(x, ground - perch, TileID.Platforms, mute: true, forced: true);
        lip = new Point(site.X, ground);
        dug = true;
        summoned = false;
        ticks = throws = 0;
        lastLife = -1;
    }

    /// <summary>
    /// The sky variant needs SpawnOnPlayer's whole search window (168 columns either side, 94 rows
    /// above and below the pilot) free of solid tiles but the pad: a floating island in it is a
    /// second spawn spot. Steps sideways along the surface until the window is clear.
    /// </summary>
    private Point ClearSky(Point site)
    {
        for (int k = 0; k < 60; k++)
        {
            int x = site.X + (k % 2 == 0 ? 1 : -1) * (k + 1) / 2 * 25;
            if (x < 200 || x > Main.maxTilesX - 200) continue;
            int g = Math.Max(60, (int)Main.worldSurface - 200);
            while (g < Main.maxTilesY - 50 && Navigable(x, g)) g++;
            int py = g - perch, solid = 0;
            for (int i = x - 170; i <= x + 170 && solid == 0; i++)
            for (int j = Math.Max(10, py - 96); j <= py + 96; j++)
                if (Main.tile[i, j].HasTile && Main.tileSolid[Main.tile[i, j].TileType]) { solid++; break; }
            if (solid == 0)
            {
                JoustLog.Line($"dynamite sky site {x},{g} (asked {site.X},{site.Y}, {k} steps)");
                return new Point(x, g);
            }
        }
        JoustLog.Line($"dynamite sky site: no clear window near {site}");
        return site;
    }

    private static bool Navigable(int x, int y) => !Main.tile[x, y].HasTile || !Main.tileSolid[Main.tile[x, y].TileType];

    /// <summary>The pilot goes onto the platform; the worm comes later, from Control.</summary>
    public override void SpawnBoss(Player p, ScenarioConfig s)
    {
        p.position = new Vector2(lip.X * 16f + 8f - p.width / 2f, (lip.Y - perch) * 16f - p.height);
        p.velocity = Vector2.Zero;
        p.fallStart = lip.Y - perch - 3;
    }

    private void Summon(Player p)
    {
        summoned = true;
        summonTick = ticks;
        // SpawnOnPlayer's spot is outside the screen plus its safe margin: 120+ tiles to the side at
        // the surface (s<n>), or 67-94 tiles straight below in a cave or the shaft itself (s0, b<n>
        // tiles under the surface), from where the head flies straight up at the pilot.
        int x, y;
        if (spawnDx < 0)
        {
            // The real Mechanical Worm summon (NPC.SpawnOnPlayer, 1920 x 1080 screen statics).
            NPC.SpawnOnPlayer(p.whoAmI, NPCID.TheDestroyer);
            foreach (NPC n in Main.npc)
                if (n.active && n.type == NPCID.TheDestroyer)
                    JoustLog.Line($"dynamite vanilla summon at t {ticks}: head at {n.Center / 16f}, pilot {p.Center / 16f}, lip {lip}, {throws} sticks thrown");
            return;
        }
        if (spawnDx == 0) { x = lip.X + 1; y = lip.Y + spawnBelow; }
        else
        {
            x = lip.X + (Main.rand.NextBool() ? spawnDx : -spawnDx);
            y = lip.Y - 5;
            while (y > 50 && Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType]) y--;
        }
        int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_BossSpawn(p), x * 16, y * 16, NPCID.TheDestroyer, Start: 1);
        if (i < Main.maxNPCs) Main.npc[i].target = p.whoAmI;
        JoustLog.Line($"dynamite summon at t {ticks}: worm at ({x},{y}), {throws} sticks thrown");
    }

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        ticks++;
        if (!dug) return false;
        if (!summoned && ticks >= preThrow) Summon(p);
        int life = boss == null ? 0 : boss.realLife >= 0 ? Main.npc[boss.realLife].life : boss.life;
        if (summoned && (ticks - summonTick) % 30 == 0)
        {
            JoustLog.Line($"dynamite +{(ticks - summonTick) / 60f:F1}s life {life} (-{(lastLife < 0 ? 0 : lastLife - life)}) throws {throws} pilot {p.statLife}/{p.statLifeMax2} head {(boss == null ? "-" : (boss.Center / 16f).ToString())}");
            lastLife = life;
        }
        // Where each stick goes off (timeLeft 3 is the tick it grows into the 250 px box), and who it can reach.
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft == 3)
            {
                int segs = 0;
                var box = new Rectangle((int)pr.Center.X - 125, (int)pr.Center.Y - 125, 250, 250);
                foreach (NPC n in Main.npc)
                    if (n.active && n.type is >= NPCID.TheDestroyer and <= NPCID.TheDestroyerTail && n.Hitbox.Intersects(box)) segs++;
                JoustLog.Line($"dynamite blast t {ticks} at {pr.Center / 16f} (lip {lip}) segs {segs} pilot {p.Center / 16f} hp {p.statLife}");
            }
        if (p.statLife < p.statLifeMax2 / 2 && p.potionDelay == 0) p.QuickHeal();
        // Stand still on the platform (never press down: that drops through it).
        float dx = lip.X * 16f + 8f - p.Center.X;
        p.controlRight = dx > 6f || Math.Abs(dx) <= 6f && p.velocity.X < -0.3f;
        p.controlLeft = dx < -6f || Math.Abs(dx) <= 6f && p.velocity.X > 0.3f;
        // Drop each stick down the shaft mouth.
        if (p.itemAnimation == 0) p.selectedItem = 9;
        FightContext.Aim(new Vector2((lip.X + 2) * 16f, (padY > 0 ? padY : lip.Y + 4) * 16f));
        bool press = p.selectedItem == 9 && p.inventory[9].stack > 0 && p.itemAnimation == 0 && (ticks & 1) == 0;
        p.controlUseItem = press;
        if (press) throws++;
        return true;
    }
}
