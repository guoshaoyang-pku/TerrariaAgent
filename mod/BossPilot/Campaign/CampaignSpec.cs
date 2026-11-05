using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BossPilot.Campaign;

/// <summary>
/// A serial playthrough ({"kind": "campaign", ...}): one world, one fresh character, segments run in order,
/// each continuing from where the last one left the world and the player. Nothing is granted or restored;
/// the only state changes are the player's own actions. Run by <see cref="CampaignRunner"/>.
/// </summary>
public sealed class CampaignJob
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = "campaign";
    [JsonPropertyName("segments")] public List<CampaignSegment> Segments { get; init; } = [];
    /// <summary>Natural hostile spawns (the normal game).</summary>
    [JsonPropertyName("spawns")] public bool Spawns { get; init; } = true;
    /// <summary>Save world + player + campaign state after every segment marked checkpoint (or all: "every").</summary>
    [JsonPropertyName("checkpoints")] public string Checkpoints { get; init; } = "marked";
    /// <summary>
    /// Death recovery (save/load allowed): a checkpoint before every risky segment and every 60 game seconds on
    /// the ground, and a death reloads the newest one instead of respawning (scripts/run_campaign.py restarts the
    /// server from it; the clock keeps the ticks lost plus 600 per reload). Four reloads of one segment (any cause,
    /// its walk back from the spawn point included) fall back to the respawn.
    /// </summary>
    [JsonPropertyName("reload")] public bool Reload { get; init; }
    /// <summary>Route switches (e.g. "dynamite_leg"): a segment naming a flag runs only when it is set true here.</summary>
    [JsonPropertyName("flags")] public Dictionary<string, bool> Flags { get; init; } = [];
    /// <summary>Continue from the checkpoint the runner staged in the save dir (player file + state.json).</summary>
    [JsonPropertyName("resume")] public bool Resume { get; init; }
    /// <summary>Whole-campaign limits: game hours and deaths.</summary>
    [JsonPropertyName("max_game_hours")] public double MaxGameHours { get; init; } = 8;
    [JsonPropertyName("max_deaths")] public int MaxDeaths { get; init; } = 12;
    /// <summary>
    /// Stop (with a checkpoint) once the segment with this label succeeds: one stage of a branched run. "a|b": any of
    /// them (the first fight's loot, or the retry's).
    /// </summary>
    [JsonPropertyName("stop_after")] public string StopAfter { get; init; }
    /// <summary>Arrows the pilot's own fights (not boss fights) leave alone, for the boss.</summary>
    [JsonPropertyName("arrow_reserve")] public int ArrowReserve { get; init; }
    /// <summary>The player's Luck stat, a logged run setting (HarnessLuck): at least this, up to the game's cap of 1. Not an item grant.</summary>
    [JsonPropertyName("luck")] public float Luck { get; init; }
    [JsonPropertyName("trace")] public bool Trace { get; init; } = true;
    /// <summary>
    /// World difficulty the route is meant for ("classic", "expert", "master"). The world is generated with it
    /// (scripts/run_campaign.py: server config difficulty=N); the runner only checks the loaded world matches
    /// and never changes Main.GameMode. Null: no check.
    /// </summary>
    [JsonPropertyName("difficulty")] public string Difficulty { get; init; }
    /// <summary>World evil the world was generated with ("crimson", "corruption"); the runner only checks it. Null: no check.</summary>
    [JsonPropertyName("evil")] public string Evil { get; init; }
    /// <summary>
    /// Director mode: after the route's own segments, each batch comes from scripts/director.py through the
    /// out/mailbox files (Director.cs); a failed or interrupted batch goes back to it instead of ending the run.
    /// </summary>
    [JsonPropertyName("director")] public bool Director { get; init; }
    /// <summary>Wall seconds to wait for one director command before the run ends.</summary>
    [JsonPropertyName("director_timeout")] public double DirectorTimeout { get; init; } = 3 * 3600;
    /// <summary>The boss whose defeat makes the run a success (BossCatalog key; summary boss_defeated).</summary>
    [JsonPropertyName("goal")] public string Goal { get; init; } = "eye_of_cthulhu";

    public static int GameModeOf(string difficulty) => difficulty switch
    {
        "master" => Terraria.ID.GameModeID.Master,
        "expert" => Terraria.ID.GameModeID.Expert,
        "journey" => Terraria.ID.GameModeID.Creative,
        _ => Terraria.ID.GameModeID.Normal,
    };

    public static string NameOf(int gameMode) => gameMode switch
    {
        Terraria.ID.GameModeID.Master => "master",
        Terraria.ID.GameModeID.Expert => "expert",
        Terraria.ID.GameModeID.Creative => "journey",
        _ => "classic",
    };

    public static CampaignJob Parse(string json) =>
        JsonSerializer.Deserialize<CampaignJob>(json, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
        ?? throw new JsonException("empty campaign job");
}

/// <summary>
/// One campaign segment. Types (fields in brackets):
/// <list type="bullet">
/// <item>explore tasks, as in explore jobs: landmark [target], goto [x, y], ore [ores, count], chests [count],
/// life_crystal [count];</item>
/// <item>chop [count]: fell trees with the held axe until `count` wood;</item>
/// <item>craft [item, count]: craft through Main.recipe, sub-recipes and stations included;</item>
/// <item>hunt [items]: let the combat layer kill hostiles and collect the drops until the counts are held;</item>
/// <item>use [item, count]: use a consumable (life crystals); equip: wear the best armor/accessories held;</item>
/// <item>wait [until: night|day|dusk]: hold a safe spot (fighting what comes) until the clock gets there;</item>
/// <item>altar: walk into crafting range of the nearest reachable demon/crimson altar;</item>
/// <item>arena [width, height]: platforms row and campfire from the inventory;</item>
/// <item>summon [item]: use a boss summon at night; fight [boss, site_dy]: the boss plan's Control on the held gear;</item>
/// <item>loot [radius]: pick up the drops around the last fight; plants [item, count]: cut plants that drop it;
/// mow [item, count]: cut that many plants of its kind, any style, for the grass to grow new ones;
/// orbs [count]: smash Shadow Orbs / Crimson Hearts with a hammer until the evil boss comes (every third);</item>
/// <item>skybridge [target biome, rise, half, offset]: pillar + platform row high above the biome's ground;</item>
/// <item>house [count rooms]: town NPC rooms near spawn; npcs [items: NPC names]: wait until they moved in;</item>
/// <item>shop [target NPC, items]: buy through the NPC's shop UI; dig [item, count]: dig dirt or stone;</item>
/// <item>hellbridge [length]: the Wall of Flesh runway; doll: throw the Guide Voodoo Doll into the lava at its far end;</item>
/// <item>jump [target]: continue at that segment; end: stop here (the route's last segment).</item>
/// </list>
/// </summary>
public sealed class CampaignSegment
{
    [JsonPropertyName("name")] public string Name { get; init; }
    [JsonPropertyName("type")] public string Type { get; init; }
    [JsonPropertyName("target")] public string Target { get; init; }
    [JsonPropertyName("ores")] public List<string> Ores { get; init; } = [];
    [JsonPropertyName("count")] public int Count { get; init; } = 1;
    [JsonPropertyName("x")] public int? X { get; init; }
    [JsonPropertyName("y")] public int? Y { get; init; }
    [JsonPropertyName("item")] public string Item { get; init; }
    /// <summary>hunt: item name -> count to hold; skip_if: segment is skipped when all of these are held.</summary>
    [JsonPropertyName("items")] public Dictionary<string, int> Items { get; init; } = [];
    /// <summary>shop: items sold to the NPC (whole stacks, as a shift-click with the shop open) before buying.</summary>
    [JsonPropertyName("sell")] public List<string> Sell { get; init; } = [];
    [JsonPropertyName("skip_if")] public Dictionary<string, int> SkipIf { get; init; } = [];
    /// <summary>Skipped when any one of these is held (a summon already made: no more of its materials).</summary>
    [JsonPropertyName("skip_any")] public Dictionary<string, int> SkipAny { get; init; } = [];
    /// <summary>An ore step's count is the total to hold, not more to mine (a death restarts the step).</summary>
    [JsonPropertyName("total")] public bool Total { get; init; }
    /// <summary>Starts allowed before the run gives up on a loop (deaths restart a step; default 30).</summary>
    [JsonPropertyName("max_visits")] public int MaxVisits { get; init; } = 30;
    /// <summary>craft: item name -> count the craft must leave in the bag (kept for a later step).</summary>
    [JsonPropertyName("reserve")] public Dictionary<string, int> Reserve { get; init; } = [];
    [JsonPropertyName("until")] public string Until { get; init; }
    /// <summary>guard_bench: "wait" (a waiting step) or "walk" (back and forth along the site).</summary>
    [JsonPropertyName("mode")] public string Mode { get; init; }
    /// <summary>hunt: wait until this time of day before hunting (night: demon eyes), then hunt until `until`.</summary>
    [JsonPropertyName("at")] public string At { get; init; }
    [JsonPropertyName("boss")] public string Boss { get; init; }
    [JsonPropertyName("width")] public int Width { get; init; } = 30;
    [JsonPropertyName("height")] public int Height { get; init; } = 6;
    /// <summary>arena: minimum distance (tiles) from the spawn point, out of the Guide's town range.</summary>
    [JsonPropertyName("away")] public int Away { get; init; } = 80;
    /// <summary>craft: pick the placed stations back up afterwards (carry them to the next site).</summary>
    [JsonPropertyName("carry")] public bool Carry { get; init; } = true;
    [JsonPropertyName("max_seconds")] public double MaxSeconds { get; init; } = 600;
    [JsonPropertyName("spawns")] public bool? Spawns { get; init; }
    /// <summary>Attempts before the segment counts as failed (deaths and timeouts both use one).</summary>
    [JsonPropertyName("attempts")] public int Attempts { get; init; } = 3;
    /// <summary>A failed optional segment does not stop the campaign.</summary>
    [JsonPropertyName("optional")] public bool Optional { get; init; }
    /// <summary>On failure, continue from this segment (by name) instead, e.g. a fight goes back to farming.</summary>
    [JsonPropertyName("on_fail")] public string OnFail { get; init; }
    [JsonPropertyName("checkpoint")] public bool Checkpoint { get; init; }
    /// <summary>
    /// "day" or "night": the segment is skipped at other times (daytime chores between night hunts); "eclipse";
    /// "crimson" or "corruption": skipped in a world of the other evil (one route for both); pillar conditions
    /// ("shield:pillar_solar", PillarArena.Holds).
    /// </summary>
    [JsonPropertyName("only")] public string Only { get; init; }
    /// <summary>A route flag (CampaignJob.Flags) this segment belongs to, or several ("a|b"): skipped unless one is on.</summary>
    [JsonPropertyName("flag")] public string Flag { get; init; }
    /// <summary>"surface": skipped while the pilot is under the surface (in the underworld after a hellbridge).</summary>
    [JsonPropertyName("where")] public string Where { get; init; }

    /// <summary>skybridge: tiles above the highest ground, half-width of the fight span, pillar distance from its center.</summary>
    [JsonPropertyName("rise")] public int Rise { get; init; } = 40;
    [JsonPropertyName("half")] public int Half { get; init; } = 48;
    [JsonPropertyName("offset")] public int Offset { get; init; } = 72;
    /// <summary>fight: rows added to the arena site for the plan (a sky bridge's plan floor lies `rise` below it).</summary>
    [JsonPropertyName("site_dy")] public int SiteDy { get; init; }
    /// <summary>fight: the arena kind the plan is told about ("bridge" for a runway built for it).</summary>
    [JsonPropertyName("arena")] public string Arena { get; init; } = "natural";
    /// <summary>fight: a tactic wrapping the boss's plan (Tactics.TacticCatalog), e.g. "dynamite_wall:l160:b40".</summary>
    [JsonPropertyName("tactic")] public string Tactic { get; init; } = "";
    /// <summary>hellbridge: runway length in tiles.</summary>
    [JsonPropertyName("length")] public int Length { get; init; } = 1200;
    /// <summary>hellbridge: tiles the runway runs on past the world's center (the wall keeps going); 0: it ends at the pilot's side.</summary>
    [JsonPropertyName("past_center")] public int PastCenter { get; init; }
    /// <summary>altar: how many altars to smash with a hammer (0: walk to one and stand there, as a station).</summary>
    [JsonPropertyName("smash")] public int Smash { get; init; }
    /// <summary>Segment to go on from when an attempt ends in the pilot's death (respawned at home): the way back.</summary>
    [JsonPropertyName("on_death")] public string OnDeath { get; init; }
    /// <summary>skybridge: a new bridge, not the one built before (another boss's arena).</summary>
    [JsonPropertyName("fresh")] public bool Fresh { get; init; }
    /// <summary>skybridge / goto_arena "farm": a short platform row at `row` on top of the sky bridge's tower,
    /// reaching back over the bridge (constant sky spawns up there; drops fall onto the bridge).</summary>
    [JsonPropertyName("farm")] public bool Farm { get; init; }
    [JsonPropertyName("row")] public int Row { get; init; }
    /// <summary>craft: make as many as the materials allow when short of `count` (one at least).</summary>
    [JsonPropertyName("partial")] public bool Partial { get; init; }
    /// <summary>loot: pick-up radius in tiles around the last fight.</summary>
    [JsonPropertyName("radius")] public float Radius { get; init; } = 70f;

    /// <summary>
    /// A logged editor grant at the step's start (the from-scratch route's resource plan, docs: scripts/route_resources.md):
    /// each item topped up to this count held, "Copper" the purse in copper. Only the shortfall is given, never what the
    /// route already got; listed as the row's editor_grants and the summary's, apart from the cheat audit (which it
    /// does not touch: EditorGrant disarms it for the grant).
    /// </summary>
    [JsonPropertyName("grant")] public Dictionary<string, int> Grant { get; init; } = [];
    /// <summary>Step chest_tour: the chests' tiles in order, by world seed (scripts/make_tour_route.py, from a full map).</summary>
    [JsonPropertyName("tour")] public Dictionary<string, int[][]> Tour { get; init; } = [];
    [JsonPropertyName("grant_why")] public string GrantWhy { get; init; }
    /// <summary>
    /// A death here reloads the last checkpoint as usual but goes on from this segment, not the one that died (k_fight:
    /// a reload replays the same losing Skeletron fight, near-deterministic, so k_regroup's new night instead).
    /// </summary>
    [JsonPropertyName("reload_to")] public string ReloadTo { get; init; }

    public string Label => Name ?? (Type == "landmark" ? Target : Item != null ? $"{Type}_{Item}" : Type);
}
