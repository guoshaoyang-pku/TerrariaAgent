using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;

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
