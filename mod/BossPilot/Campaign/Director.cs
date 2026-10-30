using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Terraria;

namespace BossPilot.Campaign;

/// <summary>
/// What the director sends back at a boundary (scripts/director.py): segments to run next (the route's own
/// segment types), the budget and interrupts for that batch, items to keep in the bag across batches, craft
/// plans to report (a query: answered at once with a new report, nothing runs), a checkpoint first, or the end.
/// </summary>
public sealed class DirectorCommand
{
    [JsonPropertyName("segments")] public List<CampaignSegment> Segments { get; init; } = [];
    /// <summary>Game seconds and deaths this batch may spend before it is interrupted (0: no limit).</summary>
    [JsonPropertyName("budget_seconds")] public double BudgetSeconds { get; init; }
    [JsonPropertyName("budget_deaths")] public int BudgetDeaths { get; init; }
    /// <summary>Interrupt after this many deaths in a row to the same cause (0: never).</summary>
    [JsonPropertyName("same_death")] public int SameDeath { get; init; } = 3;
    /// <summary>Interrupt when a Blood Moon, an eclipse or an invasion starts.</summary>
    [JsonPropertyName("events")] public bool Events { get; init; } = true;
    [JsonPropertyName("keep")] public List<string> Keep { get; init; } = [];
    /// <summary>Items to plan (craft from the bag as it is): missing materials and stations go in the next report.</summary>
    [JsonPropertyName("plan")] public Dictionary<string, int> Plan { get; init; } = [];
    [JsonPropertyName("checkpoint")] public bool Checkpoint { get; init; }
    [JsonPropertyName("finish")] public string Finish { get; init; }
}

/// <summary>
/// Director mode's mailbox (job "director": true): at each boundary the runner writes report-NNNN.json and
/// waits for command-NNNN.json in out/mailbox. The wait blocks the game's own update, so no game time passes
/// while the director thinks; that wall time is counted apart. Files are written whole (temp, then rename), so
/// a reader on another host (over ssh) never sees half of one.
/// </summary>
public sealed class Director
{
    private readonly string dir;
    private readonly double timeoutSeconds;
    public int N { get; private set; }
    /// <summary>Wall seconds spent waiting for commands.</summary>
    public double WaitSeconds { get; private set; }

    // The running batch's limits and counters.
    public DirectorCommand Batch { get; private set; } = new();
    public long BatchTicks0;
    public int BatchDeaths0;
    private string streakCause;
    private int streak;
    private bool blood, eclipse;
    private int invasion;

    public Director(string dir, double timeoutSeconds)
    {
        this.dir = dir;
        this.timeoutSeconds = timeoutSeconds;
        Directory.CreateDirectory(dir);
        // A server restarted from a checkpoint (scripts/run_campaign.py) goes on numbering where the last one stopped.
        foreach (string f in Directory.GetFiles(dir, "report-*.json"))
            if (int.TryParse(Path.GetFileNameWithoutExtension(f)[7..], out int k)) N = Math.Max(N, k);
    }

    private static readonly JsonSerializerOptions Read = new() { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Writes the report and blocks until the matching command arrives (null: timed out).</summary>
    public DirectorCommand Exchange(object report)
    {
        N++;
        string rep = Path.Combine(dir, $"report-{N:D4}.json"), cmd = Path.Combine(dir, $"command-{N:D4}.json");
        File.WriteAllText(rep + ".tmp", JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(rep + ".tmp", rep, true);
        Console.WriteLine($"[BossPilot] director: report {N}, waiting for {Path.GetFileName(cmd)}");
        var sw = Stopwatch.StartNew();
        try
        {
            while (sw.Elapsed.TotalSeconds < timeoutSeconds)
            {
                if (File.Exists(cmd))
                {
                    string json = File.ReadAllText(cmd);
                    try
                    {
                        return JsonSerializer.Deserialize<DirectorCommand>(json, Read) ?? new DirectorCommand();
                    }
                    catch (JsonException e)
                    {
                        Console.Error.WriteLine($"[BossPilot] director: bad command {N}: {e.Message}");
                        return new DirectorCommand { Finish = "director: bad command " + e.Message };
                    }
                }
                Thread.Sleep(100);
            }
            return null;
        }
        finally
        {
            WaitSeconds += sw.Elapsed.TotalSeconds;
        }
    }

    public void StartBatch(DirectorCommand c, long ticks, int deaths)
    {
        Batch = c;
        BatchTicks0 = ticks;
        BatchDeaths0 = deaths;
        streak = 0;
        streakCause = null;
        blood = Main.bloodMoon;
        eclipse = Main.eclipse;
        invasion = Main.invasionType;
    }

    public void NoteDeath(string cause)
    {
        if (cause == streakCause) streak++;
        else
        {
            streakCause = cause;
            streak = 1;
        }
    }

    /// <summary>Why the running batch stops here for the director, or null.</summary>
    public string Interrupt(long ticks, int deaths)
    {
        if (Batch.SameDeath > 0 && streak >= Batch.SameDeath)
        {
            streak = 0;
            return $"{Batch.SameDeath} deaths in a row to {streakCause}";
        }
        if (Batch.BudgetSeconds > 0 && (ticks - BatchTicks0) / 60.0 > Batch.BudgetSeconds) return $"game-time budget {Batch.BudgetSeconds} s spent";
        if (Batch.BudgetDeaths > 0 && deaths - BatchDeaths0 >= Batch.BudgetDeaths) return $"death budget {Batch.BudgetDeaths} spent";
        if (!Batch.Events) return null;
        string why = null;
        if (Main.bloodMoon && !blood) why = "a Blood Moon started";
        else if (Main.eclipse && !eclipse) why = "a solar eclipse started";
        else if (Main.invasionType > 0 && invasion == 0) why = $"an invasion started (type {Main.invasionType})";
        blood = Main.bloodMoon;
        eclipse = Main.eclipse;
        invasion = Main.invasionType;
        return why;
    }

    /// <summary>Craft plans for the queried items from the bag as it is: missing materials (all, and the ones with no recipe) and stations.</summary>
    public static object Plans(Dictionary<string, int> items, Player p)
    {
        var inv = Bag.Counts(p);
        var plans = new Dictionary<string, object>();
        foreach ((string name, int count) in items)
        {
            if (!Terraria.ID.ItemID.Search.TryGetId(name, out int id))
            {
                plans[name] = new { error = "unknown item" };
                continue;
            }
            CraftPlan plan = CraftPlan.Make(inv, [], id, count);
            plans[name] = new
            {
                ok = plan.Ok,
                held = inv.GetValueOrDefault(id),
                missing = plan.Missing.ToDictionary(kv => Bag.Name(kv.Key), kv => kv.Value),
                leaves = plan.Missing.Where(kv => !CraftPlan.RecipesFor(kv.Key).Any()).ToDictionary(kv => Bag.Name(kv.Key), kv => kv.Value),
                stations = plan.MissingStations.Select(CraftPlan.TileName).ToArray(),
                steps = plan.Ok ? plan.ToString() : null,
            };
        }
        return plans;
    }
}
