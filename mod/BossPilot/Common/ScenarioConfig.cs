using System.Text.Json;
using System.Text.Json.Serialization;

namespace BossPilot.Common;

/// <summary>
/// One boss-challenge scenario, decoded from configs/boss_matrix.json.
/// Arena / time / weather / loadout variations are scenario axes; the runner
/// executes every enabled scenario and records the outcome per attempt.
/// </summary>
public sealed class ScenarioConfig
{
    [JsonPropertyName("name")] public required string Name { get; init; }
    [JsonPropertyName("boss")] public required string Boss { get; init; }
    [JsonPropertyName("arena")] public string Arena { get; init; } = "flat_platforms";
    [JsonPropertyName("biome")] public string Biome { get; init; } = "forest";
    [JsonPropertyName("time")] public string Time { get; init; } = "night";
    [JsonPropertyName("weather")] public string Weather { get; init; } = "clear";
    [JsonPropertyName("loadout")] public string Loadout { get; init; } = "stage_default";
    [JsonPropertyName("buffs")] public string Buffs { get; init; } = "none";
    [JsonPropertyName("difficulty")] public string Difficulty { get; init; } = "classic";
    [JsonPropertyName("max_duration_seconds")] public double MaxDurationSeconds { get; init; } = 300;
    [JsonPropertyName("rescue_budget_ms")] public int RescueBudgetMs { get; init; } = 16;
    [JsonPropertyName("controller")] public string Controller { get; init; } = "auto";
    /// <summary>Boss-agnostic way of fighting that wraps the boss's plan (Tactics.TacticCatalog); "" = the plan's own.</summary>
    [JsonPropertyName("tactic")] public string Tactic { get; init; } = "";
    [JsonPropertyName("enabled")] public bool Enabled { get; init; } = true;
    /// <summary>Rows from the floor to a surface sky bridge (the Destroyer's platform row).</summary>
    [JsonPropertyName("bridge_height")] public int BridgeHeight { get; init; } = 80;
    /// <summary>Platform rows of that bridge, 5 rows apart downward (a wingless pilot drops and jumps back up).</summary>
    [JsonPropertyName("bridge_rows")] public int BridgeRows { get; init; } = 1;
    /// <summary>Plantera's hall: half width, height (tiles) and platform rows above the floor (harness 95/60/12,24,36,48).</summary>
    [JsonPropertyName("hall_half")] public int HallHalf { get; init; } = 95;
    [JsonPropertyName("hall_height")] public int HallHeight { get; init; } = 60;
    [JsonPropertyName("hall_rows")] public int[] HallRows { get; init; } = [12, 24, 36, 48];
    /// <summary>Golem's natural arena: platform rows above the altar room floor (what players place).</summary>
    [JsonPropertyName("temple_rows")] public int[] TempleRows { get; init; } = [12, 23];
    /// <summary>Golem's natural arena: the altar room's Wooden Spikes mined out first (a campaign can).</summary>
    [JsonPropertyName("temple_clear")] public bool TempleClear { get; init; }
    /// <summary>Golem's natural arena: the altar room's openings walled up (no Lihzahrd or Flying Snake walks in).</summary>
    [JsonPropertyName("temple_seal")] public bool TempleSeal { get; init; }
    /// <summary>Golem's natural arena: a Campfire and a Heart Lantern in the altar room (life regen +1 and +2).</summary>
    [JsonPropertyName("temple_regen")] public bool TempleRegen { get; init; }
    /// <summary>Celestial pillar fights: the shield's kills to start from (0: the game's own, 100 in Classic).</summary>
    [JsonPropertyName("shield")] public int Shield { get; init; }
    /// <summary>A fight's own end before the boss dies ("shield": a pillar's shield down), else null.</summary>
    [JsonPropertyName("until")] public string Until { get; init; }
    /// <summary>False: no Peace Candles at the stand (a campaign arena has none).</summary>
    [JsonPropertyName("candles")] public bool Candles { get; init; } = true;

    public static readonly string[] Arenas = ["flat_platforms", "open_sky", "enclosed", "natural", "bridge", "void"];
    public static readonly string[] Biomes = ["forest", "corruption", "crimson", "jungle", "underground_jungle", "ocean", "underworld", "dungeon", "hallow", "desert", "snow", "space"];
    public static readonly string[] Times = ["day", "night"];
    public static readonly string[] Weathers = ["clear", "rain", "sandstorm", "blizzard", "wind"];
    public static readonly string[] Loadouts = ["stage_default", "min_preboss", "stage_plus", RandomLoadout.Name,
        "campaign", "campaign_wings", "campaign_pal", "campaign_pal0", "campaign_marrow", "campaign_marrow0", "campaign_dae", "campaign_marrowh", "campaign_rep", "campaign_buffs", "campaign_gl", "campaign_chloro", "campaign_dae_buffs", "campaign_brew", "campaign_swift", "campaign_endur", "campaign_455", "campaign_irs", "campaign_optic", "campaign_optic_brew", "campaign_chloro_holy"];
    public static readonly string[] BuffsOptions = ["none", "standard", "archery"];
    public static readonly string[] Difficulties = ["classic", "expert", "master"];

    /// <summary>The world's game mode for this scenario (GameModeID); NPCs scale to it when they spawn.</summary>
    public int GameModeId => Difficulty switch
    {
        "master" => Terraria.ID.GameModeID.Master,
        "expert" => Terraria.ID.GameModeID.Expert,
        _ => Terraria.ID.GameModeID.Normal,
    };

    public static ScenarioConfig Parse(string json) =>
        JsonSerializer.Deserialize<ScenarioConfig>(json, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
        ?? throw new JsonException("empty scenario");
}
