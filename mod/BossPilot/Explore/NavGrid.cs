using System;
using System.Collections.Generic;
using System.Reflection;
using Terraria;
using Terraria.ID;

namespace BossPilot.Explore;

/// <summary>
/// Mining model of the held pickaxe: ticks to break a tile, using the kernel's own
/// Player.GetPickaxeDamage (per-tile pick-power gates and damage scaling) and WorldGen.CanKillTile.
/// </summary>
internal sealed class Miner
{
    private static Func<Player, int, int, int, int, Tile, int> pickDamage;

    public readonly int Pick, UseTime;
    private readonly Player player;
    private readonly Dictionary<int, int> cache = [];

    public Miner(Player p, Item pickaxe)
    {
        player = p;
        Pick = pickaxe?.pick ?? 0;
        UseTime = Math.Max(1, (int)((pickaxe?.useTime ?? 20) * p.pickSpeed));
        pickDamage ??= typeof(Player).GetMethod("GetPickaxeDamage", BindingFlags.Instance | BindingFlags.NonPublic)
            .CreateDelegate<Func<Player, int, int, int, int, Tile, int>>();
    }

    /// <summary>Ticks of continuous swinging to break the tile at (x, y); -1 if this pickaxe cannot.</summary>
    public int Ticks(int x, int y)
    {
        Tile t = Main.tile[x, y];
        if (!t.HasTile) return 0;
        int type = t.TileType;
        // Hive blocks release bees when broken: route round them like rock the pick cannot cut.
        if (Pick <= 0 || Main.tileAxe[type] || Main.tileHammer[type] || type is TileID.Boulder or TileID.Explosives
            or TileID.Containers or TileID.Containers2 or TileID.DemonAltar or TileID.Hive) return -1;
        if (!WorldGen.CanKillTile(x, y)) return -1;
        // Hellstone mined below the underworld line leaves lava in its place (WorldGen.KillTile).
        if (type == TileID.Hellstone && y > Main.UnderworldLayer) return -1;
        // A hanging Bee Hive (tile 444) falls and bursts into bees when the block it hangs from goes.
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 2; dy++)
            if (WorldGen.InWorld(x + dx, y + dy, 1) && Main.tile[x + dx, y + dy].HasTile && Main.tile[x + dx, y + dy].TileType == TileID.BeeHive) return -1;
        // Damage depends on the tile type and a few position gates (depth, dungeon side); cache by those.
        int key = type * 8 + (y > Main.worldSurface ? 1 : 0) + (y >= Main.UnderworldLayer ? 2 : 0)
                  + (x < Main.maxTilesX * 0.35 || x > Main.maxTilesX * 0.65 ? 4 : 0);
        if (!cache.TryGetValue(key, out int dmg))
        {
            try { dmg = pickDamage(player, x, y, Pick, 0, t); }
            catch { dmg = 0; }
            cache[key] = dmg;
        }
        if (dmg <= 0) return -1;
        int hits = (100 + dmg - 1) / dmg;
        return hits * UseTime;
    }
}

/// <summary>
/// Planner view of a rectangular window of the world: per-tile body blocking, standing support,
/// liquids, hazards and the ticks needed to dig a tile out. Built once per plan; cells outside the
/// window are solid and undiggable.
/// </summary>
internal sealed class NavGrid
{
    public const byte Solid = 1, Top = 2, Lava = 4, Water = 8, Hazard = 16, NoDig = 32, Falls = 64, Occupied = 128;

    /// <summary>The pilot does not burn in lava (an Obsidian Skin potion): lava is planned as water.</summary>
    public static bool LavaImmune;

    /// <summary>Hot blocks do not burn (Player.fireWalk: Obsidian Skin, Obsidian Skull and its upgrades).</summary>
    public static bool FireWalk;

    public readonly int X0, Y0, W, H;
    private readonly byte[] flags;
    private readonly ushort[] dig;
    private readonly ushort[] danger;

    /// <summary>Tiles a pickaxe failed to break in practice this attempt (world coords packed).</summary>
    public static readonly HashSet<long> Blacklist = [];

    /// <summary>Cells the navigator never puts a block in (the air around a fight bridge: shots go through it).</summary>
    public static readonly HashSet<long> NoPlace = [];

    public static long Key(int x, int y) => ((long)x << 32) | (uint)y;

    public NavGrid(int x0, int y0, int w, int h, Miner miner, ThreatSet threats = null)
    {
        X0 = Math.Max(x0, 41);
        Y0 = Math.Max(y0, 41);
        W = Math.Min(x0 + w, Main.maxTilesX - 42) - X0;
        H = Math.Min(y0 + h, Main.maxTilesY - 42) - Y0;
        flags = new byte[W * H];
        dig = new ushort[W * H];
        for (int j = 0; j < H; j++)
        for (int i = 0; i < W; i++)
            Classify(X0 + i, Y0 + j, i + j * W, miner);
        if (threats != null && threats.All.Count > 0)
        {
            danger = new ushort[W * H];
            AddDanger(threats);
        }
    }

    /// <summary>
    /// Route-level enemy cost (Spec 7.4): time lost to harassment near each hostile, in ticks. A cell
    /// near a hostile costs up to 3 ticks per point of its contact damage (an Eater of Souls ~66), fading
    /// out over 12 tiles for flyers (they follow) and 7 for walkers and slimes. Planning steers around
    /// them, and terrain work (standing still to dig or build) next to them costs double on top.
    /// </summary>
    /// <summary>A guarded run's reach model for rooted lungers (Guard.Reach: the head's overshoot included), else null.</summary>
    public static Func<NPC, float> RootReach;

    private void AddDanger(ThreatSet threats)
    {
        foreach (Threat t in threats.All)
        {
            if (t.Npc < 0) continue;
            int cx = (int)(t.Track[0].X / 16f), cy = (int)(t.Track[0].Y / 16f);
            int r = t.Flyer ? 12 : 7;
            float w = 3f * Math.Clamp(t.Damage, 8, 40);
            // Man Eater, Snatcher, Angry Trapper (NPC.AI aiStyle 13): the head lunges from its anchor tile (ai[0], ai[1])
            // up to 150-350 px (x1.3 once it has waited), so the whole reach costs full weight (je1/je3/je4: six deaths
            // walking or pillaring past one; the 7-tile disc round the swinging head let the plan graze it).
            NPC n = Main.npc[t.Npc];
            bool flat = n.aiStyle == NPCAIStyleID.ManEater;
            // Spiked slimes shoot spike fans at a pilot within ~14 tiles (20-30 each; 65 life, 12 defense, beyond a wooden
            // bow): jh_s15 lost 100 life in 10 s twice digging past one in the underground jungle. Priced over that range.
            if (n.type is NPCID.SpikedJungleSlime or NPCID.SpikedIceSlime)
            {
                r = 15;
                w = 3f * 40;
            }
            if (flat)
            {
                (cx, cy) = ((int)n.ai[0], (int)n.ai[1]);
                r = RootReach != null ? (int)(RootReach(n) / 16f) + 1 : (n.type switch { NPCID.ManEater => 250, NPCID.AngryTrapper => 350, NPCID.Snatcher => 150, _ => 175 }) * 13 / 160 + 2;
            }
            for (int y = Math.Max(cy - r, Y0); y <= Math.Min(cy + r, Y0 + H - 1); y++)
            for (int x = Math.Max(cx - r, X0); x <= Math.Min(cx + r, X0 + W - 1); x++)
            {
                float d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (d >= r) continue;
                int i = Index(x, y);
                // A rooted lunger's reach is a wall unless nothing else goes (wrn5/f3: four Man Eater deaths mining or
                // cutting webs inside it, 30-39 a bite through the rock, out of line of fire).
                danger[i] = (ushort)Math.Min(flat ? 4000 : 400, danger[i] + (flat ? 2000f : w * (1f - d / r)));
            }
        }
    }

    /// <summary>Harassment cost of standing at node (x, y): the larger of the two body columns at mid height.</summary>
    public int Danger(int x, int y)
    {
        if (danger == null || !In(x, y - 1) || !In(x + 1, y - 1)) return 0;
        return Math.Max(danger[Index(x, y - 1)], danger[Index(x + 1, y - 1)]);
    }

    private void Classify(int x, int y, int idx, Miner miner)
    {
        Tile t = Main.tile[x, y];
        byte f = 0;
        if (t.LiquidAmount > 0)
        {
            // Lava is a wall to the planner, except to a pilot it cannot burn (Obsidian Skin): then it is
            // a liquid to wade like water.
            if (t.LiquidType == LiquidID.Shimmer || t.LiquidType == LiquidID.Lava && !LavaImmune) f |= Lava;
            else if (t.LiquidAmount > 64) f |= Water;
        }
        if (t.HasTile && !t.IsActuated)
        {
            int type = t.TileType;
            if (Main.tileSolid[type] && !Main.tileSolidTop[type])
            {
                f |= Solid;
                if (TileID.Sets.Falling[type]) f |= Falls;
                int ticks = Blacklist.Contains(Key(x, y)) ? -1 : miner.Ticks(x, y);
                if (ticks < 0) f |= NoDig;
                else dig[idx] = (ushort)Math.Min(ticks, 60000);
            }
            else if (TopTile(t)) f |= Top;
            // Furniture, pots, torches... block placing a block here (cuttable plants do not).
            if (!Main.tileSolid[type] && !Main.tileCut[type]) f |= Occupied;
            // Touch damage exactly as Player.Update applies it (Collision.CanTileHurt: spikes, thorns, hot
            // blocks, rolling cactus...), plus tiles that trigger traps or hatch antlion larvae when broken.
            if (Collision.CanTileHurt((ushort)type, x, y, null) && !TileID.Sets.Suffocate[type]
                || type is TileID.PressurePlates or TileID.GeyserTrap or TileID.LandMine or TileID.Cobweb or 485) f |= Hazard;
        }
        flags[idx] = f;
    }

    /// <summary>
    /// A one-way floor the body stands on, as Collision.TileCollision decides it: platforms (solid and
    /// solid-top, any style; the style lives in TileFrameY) and the top row (TileFrameY 0) of solid-top
    /// furniture such as tables and work benches.
    /// </summary>
    public static bool TopTile(Tile t) =>
        t.HasTile && !t.IsActuated && Main.tileSolidTop[t.TileType] && (Main.tileSolid[t.TileType] || t.TileFrameY == 0);

    public bool In(int x, int y) => x >= X0 && y >= Y0 && x < X0 + W && y < Y0 + H;
    public int Index(int x, int y) => x - X0 + (y - Y0) * W;

    public byte F(int x, int y) => In(x, y) ? flags[Index(x, y)] : (byte)(Solid | NoDig);

    public bool IsSolid(int x, int y) => (F(x, y) & Solid) != 0;
    public bool Blocked(int x, int y) => (F(x, y) & (Solid | Lava)) != 0;
    public bool Support(int x, int y) => (F(x, y) & (Solid | Top)) != 0;
    public bool IsTop(int x, int y) => (F(x, y) & (Solid | Top)) == Top;
    public bool IsLava(int x, int y) => (F(x, y) & Lava) != 0;

    /// <summary>A block can be placed here: no tile (or a cuttable plant), no lava.</summary>
    public bool Placeable(int x, int y) => (F(x, y) & (Solid | Top | Occupied | Lava)) == 0 && !NoPlace.Contains(Key(x, y));

    /// <summary>
    /// Ticks to clear (x, y) for the body: 0 if already free, -1 if impossible (undiggable, lava, near lava).
    /// Falling tiles (sand, silt, slush) above slide into the opening: over the pilot's head that buries it
    /// (suffocation), elsewhere the whole falling column has to be mined out.
    /// </summary>
    public int ClearCost(int x, int y, bool overBody = false)
    {
        byte f = F(x, y);
        if ((f & Lava) != 0) return -1;
        if ((f & Solid) == 0) return 0;
        if ((f & NoDig) != 0) return -1;
        // Opening a tile next to lava floods the tunnel.
        if (IsLava(x - 1, y) || IsLava(x + 1, y) || IsLava(x, y - 1)) return -1;
        int c = dig[Index(x, y)] + 6;
        int k = 0;
        while (k < 14 && (F(x, y - 1 - k) & (Falls | Solid)) == (Falls | Solid)) k++;
        if (k > 0)
        {
            // Over the head it buries the pilot; a tall column refills the tunnel (each fallen tile mined again: the cost
            // below). Up to 12 tiles: a dune heaped on a pyramid's side is 15-30 tall and every way to seed 221's bottle
            // chest goes under one (with 6, no path on every attempt).
            if (overBody || k > 12) return -1;
            c = c * (1 + k) + 30;
        }
        return c;
    }

    /// <summary>Body (2 x 3 tiles, feet in row y) fits at node (x, y).</summary>
    public bool BodyFree(int x, int y)
    {
        for (int i = 0; i <= 1; i++)
        for (int j = -2; j <= 0; j++)
            if (Blocked(x + i, y + j)) return false;
        return true;
    }

    public bool Standable(int x, int y) => BodyFree(x, y) && (Support(x, y + 1) || Support(x + 1, y + 1));

    /// <summary>
    /// Extra cost of occupying node (x, y). Hazards: Collision.HurtTiles counts tiles overlapping or
    /// touching the hitbox, i.e. columns x..x+1, rows y-2..y+1 when centred (neighbour columns if off-centre).
    /// Water: submerged head means drowning and slow water physics.
    /// </summary>
    public int BodyPenalty(int x, int y)
    {
        int p = 0;
        for (int i = -1; i <= 2; i++)
        for (int j = -2; j <= 1; j++)
        {
            byte f = F(x + i, y + j);
            bool core = i is 0 or 1;
            if ((f & Hazard) != 0)
            {
                p += core ? 240 : j <= 0 ? 40 : 0;
                // A pressure plate fires whatever it is wired to: dart traps, boulders, explosives
                // (one underground killed a 400-life pilot outright). Walk around them; the flanking columns too: a
                // body off center by half a tile steps on them (f1-f6 seed 15: a node beside the plate at 2069,539,
                // the body drifted 8 px onto it, and the boulder 27 rows up killed it four times).
                // f8_s34: 4000 still let a frontier plan land beside one (Explosives under it): a wall now.
                if (In(x + i, y + j) && Main.tile[x + i, y + j].HasTile && Main.tile[x + i, y + j].TileType == TileID.PressurePlates) p += 100000;
                // Hot blocks (Hellstone, Meteorite: TileID.Sets.TouchDamageHot) give Burning on touch, ~30 life a second
                // with no hurt event (rb0_r34: 100 to 11 in 3 s jumping at a hellstone lip by the row). As lava, unless
                // fire-walking or under Obsidian Skin.
                else if (!FireWalk && In(x + i, y + j) && Main.tile[x + i, y + j].HasTile && TileID.Sets.TouchDamageHot[Main.tile[x + i, y + j].TileType])
                    p += core ? 3000 : j <= 0 ? 1500 : 0;
                // Dungeon spikes hit for 50-65 a touch, every 40 ticks while in them (sk4_s55: a plan dropped through a
                // spike pit by the first hunting room and died in it on 6 of 7 first attempts; thorns stay at 240).
                else if (In(x + i, y + j) && Main.tile[x + i, y + j].HasTile && Main.tile[x + i, y + j].TileType is TileID.Spikes or TileID.WoodenSpikes)
                    p += core ? 3000 : j <= 0 ? 1500 : 0;
            }
            if (core && j <= 0 && (f & Water) != 0) p += j == -2 ? 40 : 5;
            // Lava beside or under the body (the cells themselves are walls): a lava surface rises into the feet cell and
            // an off-center body grazes the flank (f7/f8 seed 15: two deaths walking a ledge over the pool at 2103,916).
            if ((f & Lava) != 0) p += core ? 3000 : 1500;
        }
        // Under a sand ceiling any nearby dig brings it down.
        if ((F(x, y - 3) & Falls) != 0 || (F(x + 1, y - 3) & Falls) != 0) p += 15;
        // The underground desert's walls are where Antlion Chargers and Tomb Crawlers spawn (NPC.SpawnNPC on
        // AllowsUndergroundDesertEnemiesToSpawn): 80-110 life, 20-38 a hit, beyond a wooden bow (p1/f9 seed 15: the
        // jungle leg tunnelled under the desert, 4 of 4 deaths there; at +40 a cell it still did). Routes keep to the surface where they can.
        if (In(x, y - 1) && WallID.Sets.AllowsUndergroundDesertEnemiesToSpawn[Main.tile[x, y - 1].WallType]) p += 200;
        return p + Danger(x, y);
    }

    /// <summary>
    /// Water deep enough to land a long fall in: three rows over the floor. Water forgives the fall only when the body
    /// was in it two ticks before touching the floor (Kinematics.Step); a 2-deep pool killed seed 3's pilot.
    /// </summary>
    public bool WetBody(int x, int y) => (F(x, y - 2) & Water) != 0 || (F(x + 1, y - 2) & Water) != 0;
}
