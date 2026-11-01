using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Common;

/// <summary>
/// Per-boss strategy: loadout, arena site, spawn and per-tick controls.
/// One subclass per boss lives in Bosses/ and is discovered by reflection,
/// keyed by its BossCatalog name. Without a plan the generic LoadoutGiver +
/// AutoPilot are used, so every boss stays runnable while plans are written.
/// </summary>
public abstract class BossPlan
{
    /// <summary>BossCatalog key, e.g. "king_slime".</summary>
    public abstract string Boss { get; }

    public BossCatalog.BossEntry Entry => BossCatalog.Bosses[Boss];

    /// <summary>Name in result rows (a tactic wrapper names the plan it wraps).</summary>
    public virtual string Name => GetType().Name;

    /// <summary>Called once per attempt after the pilot is reset.</summary>
    public virtual void GrantLoadout(Player p, ScenarioConfig s) => LoadoutGiver.Grant(p, Entry, s.Loadout);

    /// <summary>Tile the arena floor is centered on; the pilot is teleported onto it.</summary>
    public virtual Point ArenaSite(ScenarioConfig s) => ArenaSites.Default(s.Biome);

    /// <summary>Extra building after ArenaBuilder (walls, campfires, temple bricks...).</summary>
    public virtual void DecorateArena(Point site, ScenarioConfig s) { }

    /// <summary>
    /// Spawns the boss. Default: 25 tiles above the pilot. (NPC.SpawnOnPlayer searches
    /// a screen-sized ring that a headless server never sizes, so it silently fails.)
    /// </summary>
    public virtual void SpawnBoss(Player p, ScenarioConfig s) => SpawnAbove(p, Entry.NpcId, 25);

    /// <summary>True while the plan is still setting up before it summons the boss itself (no boss is not a spawn failure yet).</summary>
    public virtual bool Pending => false;

    /// <remarks>
    /// Boss spawns start at npc slot 1, as vanilla NPC.SpawnBoss does (Start: 1): in slot 0 a
    /// Destroyer head loses its whole body on the first tick (AI_037 kills segments with ai[1] &lt;= 0).
    /// </remarks>
    public static int SpawnAbove(Player p, int type, int tiles)
    {
        int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_BossSpawn(p), (int)p.Center.X, (int)p.Center.Y - tiles * 16, type, Start: 1);
        if (i < Main.maxNPCs) Main.npc[i].target = p.whoAmI;
        return i;
    }

    /// <summary>
    /// Sets the pilot's controls for this tick (called from ModPlayer.SetControls).
    /// Return false to fall back to AutoPilot for this tick.
    /// </summary>
    public virtual bool Control(Player p, NPC boss, FightContext ctx) => false;

    /// <summary>
    /// A boss already in the world was adopted (TrialRunner.Adopt: a campaign summoned it itself), so
    /// SpawnBoss's setup did not run: derive it from the boss and the site here.
    /// </summary>
    public virtual void Adopted(Player p, FightContext ctx) { }

    /// <summary>A result that ends the fight before the boss is gone (the scenario's `until`), or null to fight on.</summary>
    public virtual string EarlyEnd(Player p, ScenarioConfig s) => null;

    /// <summary>The part to hit now when another controller (a tactic) fights this boss; null = its choice.</summary>
    public virtual NPC Focus(Player p) => null;
    /// <summary>
    /// Where a wrapping tactic should aim the held weapon, when the plan knows better than leading
    /// its focus part (the Destroyer: the Stormbow cursor that rains on the most segments). Null: lead the focus.
    /// </summary>
    public virtual Vector2? ShotAim(Player p) => null;

    /// <summary>
    /// A point a tactic wants the pilot to reach (a nurse, a pickup); null = none. Plans whose
    /// planner supports it steer for it while dodging as usual (JungleTempleOcean and SlimesEye add the
    /// distance to their objective, Endgame.EndgamePlan makes it the goal); others ignore it.
    /// </summary>
    public Vector2? Detour { get; set; }

    private static Dictionary<string, BossPlan> plans;

    public static BossPlan For(string boss)
    {
        plans ??= typeof(BossPlan).Assembly.GetTypes()
            // Tactic wrappers (Tactics/) take the plan they wrap and are built per scenario instead.
            .Where(t => !t.IsAbstract && typeof(BossPlan).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null)
            .Select(t => (BossPlan)Activator.CreateInstance(t))
            .ToDictionary(p => p.Boss);
        return plans.GetValueOrDefault(boss);
    }

    internal static void Unload() => plans = null;
}

/// <summary>Per-tick fight info handed to BossPlan.Control.</summary>
public sealed class FightContext
{
    public int Tick { get; internal set; }
    public ScenarioConfig Scenario { get; internal set; }
    public Point Site { get; internal set; }
    /// <summary>Scratch state a plan may keep across ticks of one attempt.</summary>
    public Dictionary<string, float> Memory { get; } = [];

    /// <summary>Points the cursor (and so item use) at a world position.</summary>
    public static void Aim(Vector2 world)
    {
        Main.mouseX = (int)(world.X - Main.screenPosition.X);
        Main.mouseY = (int)(world.Y - Main.screenPosition.Y);
    }
}

/// <summary>Default arena locations per biome, in tile coordinates of the floor row.</summary>
public static class ArenaSites
{
    public static Point Default(string biome)
    {
        int spawnX = Main.spawnTileX;
        return biome switch
        {
            // Ocean = within 380 tiles of a world edge, above the surface line.
            "ocean" => new Point(160, SurfaceAt(160)),
            "underworld" => new Point(spawnX, Main.maxTilesY - 110),
            // Just inside the sky layer (ZoneSkyHeight: y < 0.35 worldSurface). Higher leaves no headroom:
            // Player.Update clamps the player at tile 41.
            "space" => new Point(spawnX, (int)(Main.worldSurface * 0.35) - 1),
            "underground_jungle" => new Point(spawnX, (int)Main.rockLayer + 60),
            // In front of the dungeon entrance, toward the world center (where runners fight).
            "dungeon" => DungeonFront(),
            _ => new Point(spawnX, SurfaceAt(spawnX)),
        };
    }

    public static Point DungeonFront()
    {
        int x = Main.dungeonX + (Main.dungeonX < Main.maxTilesX / 2 ? 40 : -40);
        return new Point(x, SurfaceAt(x));
    }

    /// <summary>
    /// Ground in front of the dungeon for a fight kited sideways (Skeletron's spin): of the columns 20-160 tiles
    /// from the entrance on either side, the one with the fewest steps of more than 2 rows within `half`
    /// tiles each side (each one a jump while the head closes in; a gentle slope is no trouble), then the smallest
    /// height range, nearer the door on a tie; dry, natural ground (a living tree's canopy reads as the surface:
    /// seed 3 first got a site on leaves 24 rows over the ground, 1/6), not the dungeon's bricks, above the
    /// surface line. The fixed 40 tiles was the foot of a 32-row slope with five such steps on seed 11 (early
    /// kit 0/3 there).
    /// </summary>
    public static Point DungeonRun(int half = 40)
    {
        int toCenter = Main.dungeonX < Main.maxTilesX / 2 ? 1 : -1;
        int bestX = Main.dungeonX + toCenter * 40, best = int.MinValue;
        // Both sides of the entrance: the ocean side can be the flat one (seed 55: the best toward the center scored
        // -264, 158 tiles out, and Skeletron won every fight there in 19 s).
        foreach (int dir in new[] { toCenter, -toCenter })
        for (int d = 20; d <= 160; d += 2)
        {
            int x = Main.dungeonX + dir * d;
            if (x - half < 50 || x + half > Main.maxTilesX - 50) continue;
            int g = SurfaceAt(x);
            if (g >= Main.worldSurface || !NaturalGround(x, g)) continue;
            int steps = 0, bad = 0, lo = g, hi = g, prev = StandAt(x - half);
            for (int i = x - half; i <= x + half; i++)
            {
                int gi = StandAt(i);
                if (Math.Abs(gi - prev) > 2) steps++;
                if (Main.tile[i, gi - 1].LiquidAmount > 0 || !NaturalGround(i, gi)) bad++;
                lo = Math.Min(lo, gi);
                hi = Math.Max(hi, gi);
                prev = gi;
            }
            int score = -10 * steps - 3 * bad - Math.Max(0, hi - lo - 12) - d / 4;
            if (score > best)
            {
                best = score;
                bestX = x;
            }
        }
        Console.WriteLine($"[BossPilot] dungeon run site {bestX},{SurfaceAt(bestX)} ({Math.Abs(bestX - Main.dungeonX)} tiles from the entrance at {Main.dungeonX}, score {best}, surface line {Main.worldSurface:F0})");
        return new Point(bestX, SurfaceAt(bestX));
    }

    /// <summary>
    /// The highest thing the pilot can stand on in column x: SurfaceAt, or a platform or other solid-top tile over it
    /// (seed 34: a row of them 12 rows over the ground beside the site, which the pilot kept climbing onto, 0/3).
    /// </summary>
    private static int StandAt(int x)
    {
        int g = SurfaceAt(x);
        for (int y = (int)(Main.worldSurface * 0.4); y < g; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.HasTile && !t.IsActuated && Main.tileSolidTop[t.TileType]) return y;
        }
        return g;
    }

    private static bool NaturalGround(int x, int y)
    {
        int t = Main.tile[x, y].TileType;
        return !Main.tileDungeon[t] && t is not (TileID.LeafBlock or TileID.LivingWood or TileID.LivingMahogany or TileID.LivingMahoganyLeaves);
    }

    /// <summary>
    /// First solid tile from the top at column x. Platforms (solid-top) are skipped: otherwise the
    /// next attempt is built on the previous arena's top platform row, over the cleared void. The scan
    /// starts below the sky layer so a space arena's floor in the same column is not taken as ground.
    /// </summary>
    public static int SurfaceAt(int x)
    {
        for (int y = (int)(Main.worldSurface * 0.4); y < Main.worldSurface + 50; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType]) return y;
        }
        return (int)Main.worldSurface;
    }
}
