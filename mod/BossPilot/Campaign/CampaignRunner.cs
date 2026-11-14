using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using BossPilot.Common;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Serial playthrough on one world and one character (Spec 1.2): runs the job's segments in order, each
/// continuing from the state the previous one left. No world restore, no granted items or stats, no forced
/// tiles, no direct spawns (see <see cref="CheatAudit"/>). Exploration tasks and the combat layer come from
/// Explore/, crafting, building and the boss fight from the campaign steps.
/// A failed segment is retried (attempts); deaths are the game's own (the pilot respawns at the spawn point
/// and the segment starts over from there). Checkpoints save the world and the player to disk (Spec 16.2:
/// save/load is allowed), and a job can resume from one.
/// Output in the out dir: segments.jsonl (one row per segment attempt), campaign.json (summary: timeline,
/// crafted items, deaths, final result, cheat audit), trace-*.jsonl per segment, checkpoints/.
/// </summary>
public sealed class CampaignRunner
{
    public static CampaignRunner Current { get; private set; }

    public bool Started { get; private set; }
    public bool Done { get; private set; }
    public bool SpawnsEnabled { get; private set; } = true;

    private readonly CampaignJob job;
    private readonly string outDir;
    private StreamWriter rows;
    private DateTime wallStart;
    private double WallSeconds => (DateTime.UtcNow - wallStart).TotalSeconds;
    private long ticks;
    private int segIndex, attempt, runs;
    private Run cur;
    private Point arenaSite = new(-1, -1);
    private readonly Dictionary<Point, int> deathsAt = [];
    private BridgePlan bridge;
    private RowPlan hellRow;
    private string freshFor;
    private Vector2? lastFightAt;
    private Point? returnTo;
    private string finalResult;
    private bool wasDead;
    private bool wasLava;
    private readonly string[] lavaRing = new string[60];
    private string lastHurt;
    private readonly List<object> timeline = [];
    private readonly List<object> deaths = [];
    private readonly Dictionary<string, int> crafted = [];
    private readonly Dictionary<string, int> visits = [];
    private readonly List<object> craftLog = [];
    private object startingItems;
    private readonly ResumeState resumed;
    // Director mode (job "director": true): batches of segments from scripts/director.py through a file mailbox.
    private Director director;
    private int batchStart;
    private string pendingBoundary;
    private readonly List<object> batchRows = [];

    /// <summary>Editor grants by step (the latest attempt's), for the summary.</summary>
    private readonly Dictionary<string, List<EditorGrant.Entry>> editorGrants = [];
    private System.Collections.Generic.HashSet<int> townSeen = [];
    internal static int BridgeOpenCols;
    private bool wofLogged;

    private sealed class Run
    {
        public CampaignSegment Spec;
        public TaskExec Exec;
        public Combat Combat;
        public Guard Guard;
        public bool Fighting;
        public int Ticks, Hits, Damage, Deaths;
        public Dictionary<int, int> Inv0;
        public double Clock0;
        public bool Day0;
        public StreamWriter Trace;
        public List<string> Trashed = [];
        public List<string> Equipped = [];
        public List<EditorGrant.Entry> Grants = [];
    }

    /// <summary>What a checkpoint stores besides the world and player files.</summary>
    public sealed class ResumeState
    {
        public int Segment { get; set; }
        /// <summary>Label of the segment to continue with (wins over the index when the route was edited since).</summary>
        public string SegmentName { get; set; }
        /// <summary>start / rolling / end / attempt (SaveCheckpoint).</summary>
        public string Kind { get; set; }
        public long Ticks { get; set; }
        public int[] ArenaSite { get; set; }
        public BridgePlan Bridge { get; set; }
        public float[] LastFightAt { get; set; }
        public List<int[]> Avoid { get; set; } = [];
        public int[] House { get; set; }
        public Dictionary<string, int[]> Houses { get; set; }
        public RowPlan HellRow { get; set; }
        /// <summary>HellHouseTask.RowSide: the hell house stands on the row's start, its front door this way.</summary>
        public int HellRowSide { get; set; }
        /// <summary>Where the pilot stood (tile): a loaded character enters at the spawn point and walks back first.</summary>
        public int[] Position { get; set; }
        public List<JsonElement> Timeline { get; set; } = [];
        public List<JsonElement> Deaths { get; set; } = [];
        public Dictionary<string, int> Crafted { get; set; } = [];
        public JsonElement? StartingItems { get; set; }
        public List<ReloadEntry> Reloads { get; set; } = [];
        /// <summary>The checkpoint a reload restarted from (run_campaign.py sets it): the newest one until the next save.</summary>
        public string ReloadFrom { get; set; }
        /// <summary>The world and pilot as saved (WorldPrint): checked when the checkpoint is loaded.</summary>
        public WorldPrint Print { get; set; }
        /// <summary>The pilot's live state the .plr does not hold (where it stands, life, buffs): put back on load.</summary>
        public PilotState Pilot { get; set; }
    }

    /// <summary>
    /// A load is a snapshot restore (the user's rule): the pilot is put back where it stood, moving as it was, with its
    /// life, mana, buffs and timers, held item and spawn point. Before this a load entered at the spawn point and walked
    /// back (return_*): k_bones checkpoints walked 500-1500 tiles through the crimson at night (24 of 34 k_bones deaths).
    /// </summary>
    public sealed class PilotState
    {
        public float[] Pos { get; set; }
        public float[] Vel { get; set; }
        public int Life { get; set; }
        public int Mana { get; set; }
        public int Selected { get; set; }
        public int Direction { get; set; }
        public int[] Buffs { get; set; }
        public int[] BuffTimes { get; set; }
        public int[] Spawn { get; set; }

        public static PilotState Take(Player p) => new()
        {
            Pos = [p.position.X, p.position.Y],
            Vel = [p.velocity.X, p.velocity.Y],
            Life = p.statLife,
            Mana = p.statMana,
            Selected = p.selectedItem,
            Direction = p.direction,
            Buffs = p.buffType.Where((b, i) => b > 0 && p.buffTime[i] > 0).ToArray(),
            BuffTimes = p.buffTime.Where((t, i) => p.buffType[i] > 0 && t > 0).ToArray(),
            Spawn = [p.SpawnX, p.SpawnY],
        };

        public void Apply(Player p)
        {
            p.position = new Vector2(Pos[0], Pos[1]);
            p.velocity = Vel is { Length: 2 } ? new Vector2(Vel[0], Vel[1]) : Vector2.Zero;
            p.oldPosition = p.position;
            p.fallStart = p.fallStart2 = (int)(p.position.Y / 16f);
            // 0: not stored (a checkpoint converted from a tile Position), the loaded value stands.
            if (Life > 0) p.statLife = Life;
            if (Mana > 0) p.statMana = Mana;
            p.selectedItem = Selected;
            p.direction = Direction;
            for (int i = 0; i < p.buffType.Length; i++)
            {
                p.buffType[i] = 0;
                p.buffTime[i] = 0;
            }
            for (int i = 0; i < (Buffs?.Length ?? 0) && i < p.buffType.Length; i++)
            {
                p.buffType[i] = Buffs[i];
                p.buffTime[i] = BuffTimes[i];
            }
            if (Spawn is { Length: 2 })
            {
                p.SpawnX = Spawn[0];
                p.SpawnY = Spawn[1];
            }
        }
    }

    /// <summary>A death undone by reloading a checkpoint (or, Fallback, one that was respawned instead).</summary>
    public sealed class ReloadEntry
    {
        public string Segment { get; set; }
        public string Cause { get; set; }
        public long DeathTicks { get; set; }
        public long CheckpointTicks { get; set; }
        /// <summary>Game ticks the run's clock keeps for it: back to the checkpoint plus the reload's 600.</summary>
        public long Lost { get; set; }
        public bool Fallback { get; set; }
        /// <summary>Died on the walk back from the spawn point to the segment's checkpoint (counted for the segment).</summary>
        public bool WalkBack { get; set; }
        /// <summary>The dirt row (wof_row): cells laid in the attempt that died (since its load), and laid in all.</summary>
        public int? Cells { get; set; }
        public int? RowCells { get; set; }
        /// <summary>Where the pilot died (tiles) and the step's leg then (a chest tour's stop), when it has one.</summary>
        public int X { get; set; }
        public int Y { get; set; }
        public string Leg { get; set; }
        /// <summary>The same death as an earlier reload of this segment: same cause, same place, as long after its load.</summary>
        public bool Repeat { get; set; }
    }

    /// <summary>Legs of `segment` a reload already died on twice the same way (tour3 arm C, 2026-11-15: three runs died
    /// the same death five times over, 3544, 2305 and 1987 ticks after each load, and failed the step). The step skips them.</summary>
    public IReadOnlySet<string> RepeatLegs(string segment) =>
        reloads.Where(r => r.Repeat && r.Segment == segment && r.Leg != null).Select(r => r.Leg).ToHashSet();

    /// <summary>The same cause within 8 tiles: on the same leg at any time (with enemies about the replay drifts: tf_vabcd_B_s1088_3
    /// drowned at stop 6, 1363,543, three times 4512-5003 ticks after the load), else as long after the load within 2 s.</summary>
    private static bool SameDeath(ReloadEntry a, ReloadEntry b) => a.Cause == b.Cause
        && Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) <= 8
        && (a.Leg != null && a.Leg == b.Leg || Math.Abs(a.DeathTicks - a.CheckpointTicks - (b.DeathTicks - b.CheckpointTicks)) <= 120);

    private const long ReloadCost = 600, RollingTicks = 3600;
    /// <summary>Env BOSSPILOT_DEBUG_RELOADS=N (a debug pass, not a legal run): N reloads a step, the row's stalls N too.</summary>
    private static readonly int DebugReloads = int.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_DEBUG_RELOADS"), out int dr) ? dr : 0;
    private static readonly int MaxReloads = DebugReloads > 0 ? DebugReloads : 4;
    /// <summary>
    /// The dirt row keeps what it lays (a rolling save every RowSection cells): reloaded up to MaxRowReloads times while
    /// the attempts lay at least RowProgress new cells; two attempts under that, and the respawn takes over as elsewhere.
    /// </summary>
    private const int RowProgress = 20, RowSection = 30;
    private static readonly int MaxRowReloads = Math.Max(12, DebugReloads), MaxRowStalls = DebugReloads > 0 ? DebugReloads : 2;
    /// <summary>Row cells when this attempt loaded (or the row was planned), and at the last save.</summary>
    private int rowAtLoad = -1, rowAtSave = -1;
    private RowPlan rowCounted;

    private RowPlan RowNow => cur?.Exec is HellBridgeTask { HellRow: true, Plan: not null } hb ? hb.Plan : hellRow;

    private bool RowSegment(string label) => job.Segments.FirstOrDefault(x => x.Label == label)?.Type == "wof_row";

    private static bool HostileNear(Player p, float tiles) => Main.npc.Any(n => n.active && !n.friendly && n.damage > 0 && n.lifeMax > 5
        && Vector2.Distance(n.Center, p.Center) < tiles * 16f);
    private readonly List<ReloadEntry> reloads = [];
    private string lastCheckpoint;
    private long lastCheckpointTicks;

    /// <summary>Segments a reload checkpoint goes before: everything that walks or fights out there, not the bench
    /// work, and not a boss fight itself (a saved world keeps no boss: the summon's checkpoint covers it).</summary>
    /// <summary>
    /// A reload checkpoint must load with the spawn point it relies on: in the underworld, a stored bed (the hell house)
    /// whose room is open right now (its door out to leave, a block over the bed) fails CheckSpawn on load and the
    /// reload lands at the world spawn (spawn1_s47: a rolling save just after the row step took the door out). Such
    /// moments are skipped; on the surface the world spawn is where a reload should land anyway.
    /// </summary>
    private static bool SpawnHolds(Player p) =>
        p.Center.Y / 16f < Main.UnderworldLayer - 40 || StoredSpawn(p) is not Point b || Player.CheckSpawn(b.X, b.Y);

    /// <summary>
    /// The bed this world's spawn list holds for the pilot (Player.spX/spY by world name and id), whatever SpawnX says
    /// right now: a spawn that failed CheckSpawn sets SpawnX to -1 for that once (spawn4_s47: a rescue recall with
    /// the hell house's door out), but the list keeps the bed, and the next load tries it again.
    /// </summary>
    internal static Point? StoredSpawn(Player p)
    {
        for (int i = 0; i < 200 && p.spN[i] != null; i++)
            if (p.spN[i] == Main.worldName && p.spI[i] == Main.worldID) return new Point(p.spX[i], p.spY[i]);
        return null;
    }

    private static bool Risky(CampaignSegment s) => s.Type is not ("craft" or "equip" or "stub" or "end" or "jump" or "fight" or "use" or "buffs" or "loot");

    private CampaignRunner(CampaignJob job, string outDir)
    {
        this.job = job;
        this.outDir = outDir;
        string statePath = Path.Combine(outDir, "..", "resume_state.json");
        if (job.Resume && File.Exists(statePath))
            resumed = JsonSerializer.Deserialize<ResumeState>(File.ReadAllText(statePath));
    }

    public static CampaignRunner Load(string json, string outDir) => new(CampaignJob.Parse(json), outDir);

    /// <summary>Player file to enter the world with (resume), else null for a fresh character.</summary>
    public string ResumePlayerFile
    {
        get
        {
            string f = Path.Combine(Main.PlayerPath, "Pilot.plr");
            return job.Resume && File.Exists(f) ? f : null;
        }
    }

    public void Begin()
    {
        Started = true;
        Current = this;
        rows = new StreamWriter(Path.Combine(outDir, "segments.jsonl"), append: true) { AutoFlush = true };
        Player p = Main.LocalPlayer;
        if (job.Difficulty != null && Main.GameMode != CampaignJob.GameModeOf(job.Difficulty))
        {
            wallStart = DateTime.UtcNow;
            Finish($"error: world is {CampaignJob.NameOf(Main.GameMode)}, the job is for {job.Difficulty}");
            return;
        }
        if (job.Evil != null && job.Evil != EvilName)
        {
            wallStart = DateTime.UtcNow;
            Finish($"error: world is {EvilName}, the job is for {job.Evil}");
            return;
        }
        if (resumed != null)
        {
            segIndex = resumed.Segment;
            int byName = resumed.SegmentName == null ? -1 : job.Segments.FindIndex(s => s.Label == resumed.SegmentName);
            if (byName >= 0) segIndex = byName;
            ticks = resumed.Ticks;
            if (resumed.ArenaSite is { Length: 2 }) arenaSite = new Point(resumed.ArenaSite[0], resumed.ArenaSite[1]);
            bridge = resumed.Bridge;
            foreach (int[] a in resumed.Avoid ?? []) GatherTask.Avoid.Add(new Point(a[0], a[1]));
            HouseTask.Planned = resumed.Houses ?? [];
            if (resumed.House is { Length: 3 } old) HouseTask.Planned.TryAdd("house", old);
            hellRow = resumed.HellRow;
            WofRow.Last ??= hellRow;
            HellHouseTask.RowSide = resumed.HellRowSide;
            if (resumed.LastFightAt is { Length: 2 }) lastFightAt = new Vector2(resumed.LastFightAt[0], resumed.LastFightAt[1]);
            resumed.Pilot?.Apply(p);
            bool placed = resumed.Pilot != null && Vector2.Distance(p.position, new Vector2(resumed.Pilot.Pos[0], resumed.Pilot.Pos[1])) < 1f
                && !Collision.SolidCollision(p.position + new Vector2(2f), p.width - 4, p.height - 4); // standing touches the floor
            if (!placed && resumed.Position is { Length: 2 } && Math.Abs(resumed.Position[0] - Main.spawnTileX) + Math.Abs(resumed.Position[1] - Main.spawnTileY) > 12)
            {
                // A checkpoint from before PilotState, or a spot the pilot no longer fits: the old walk back from the spawn point.
                returnTo = new Point(resumed.Position[0], resumed.Position[1]);
                Console.WriteLine($"[BossPilot] campaign: position not restored ({(resumed.Pilot == null ? "no pilot state in the checkpoint" : "blocked")}): walking back to {resumed.Position[0]},{resumed.Position[1]}");
                timeline.Add(new { restore_position = "failed", pilot_state = resumed.Pilot != null });
            }
            timeline.AddRange(resumed.Timeline.Cast<object>());
            deaths.AddRange(resumed.Deaths.Cast<object>());
            reloads.AddRange(resumed.Reloads ?? []);
            if (resumed.ReloadFrom != null)
            {
                lastCheckpoint = resumed.ReloadFrom;
                lastCheckpointTicks = resumed.Ticks;
            }
            foreach (var kv in resumed.Crafted) crafted[kv.Key] = kv.Value;
            startingItems = resumed.StartingItems;
            Console.WriteLine($"[BossPilot] campaign: resumed at segment {segIndex} ({job.Segments.ElementAtOrDefault(segIndex)?.Label}), life {p.statLifeMax}");
            CheckRestore(p);
            if (job.Flags.GetValueOrDefault("reload_probe") && resumed.ReloadFrom == null)
            {
                wallStart = DateTime.UtcNow;
                ReloadProbe(p);
                return;
            }
        }
        else
        {
            startingItems = Character.SetupNew(p);
            Console.WriteLine($"[BossPilot] campaign: fresh character {JsonSerializer.Serialize(startingItems)}, {CampaignJob.NameOf(Main.GameMode)} world, time {(Main.dayTime ? "day" : "night")} {Main.time:F0}");
        }
        JumpTemplates.Live = true;
        GatherTask.Shun = Arena.UnderDesert;
        NoteRoute(0);
        // From here on every harness shortcut is counted.
        CheatAudit.Armed = true;
        HarnessLuck.Value = job.Luck;
        // The hell house's route flags, from the start (Bag.Keep reads KitOnSurface while the surface kit is made).
        HellHouseTask.ShellFirst = job.Flags.GetValueOrDefault("house_shell");
        HellHouseTask.KitOnSurface = job.Flags.GetValueOrDefault("hell_kit_surface");
        HellHouseTask.NoBed = job.Flags.GetValueOrDefault("no_bed");
        HellHouseTask.BoxAtLanding = job.Flags.GetValueOrDefault("box_at_landing");
        wallStart = DateTime.UtcNow;
        if (job.Director)
        {
            // The route's segments (if any) run first; then each batch comes from the director.
            director = new Director(Path.Combine(outDir, "mailbox"), job.DirectorTimeout);
            if (resumed != null) segIndex = job.Segments.Count;
            pendingBoundary = "start";
            director.StartBatch(new DirectorCommand(), ticks, deaths.Count);
        }
        StartSegment();
    }

    /// <summary>The items the route still names from segment `from` on (and their ingredients): kept, never trashed.</summary>
    private void NoteRoute(int from)
    {
        Bag.RouteItems.Clear();
        // An ore step's ores too (vg1/vg2: the adamantite for the forge went in the trash on the walk home).
        Bag.NoteRouteItems(job.Segments.Skip(from).SelectMany(s => (s.Item?.Split('|') ?? []).Concat(s.Items.Keys.SelectMany(k => k.Split('|'))).Concat(s.SkipIf.Keys).Concat(s.SkipAny.Keys)
            .Concat((s.Ores ?? []).Where(o => Resources.OreTiles.ContainsKey(o) && Resources.TileDrop.ContainsKey(Resources.OreTiles[o]))
                .Select(o => ItemID.Search.GetName(Resources.TileDrop[Resources.OreTiles[o]])))));
    }

    public void AfterTick()
    {
        if (Done) return;
        ticks++;
        Player p = Main.LocalPlayer;
        if (ticks / 216000.0 > job.MaxGameHours)
        {
            Finish("timeout: campaign game-time limit");
            return;
        }
        if (cur == null) return;
        cur.Ticks++;
        if (cur.Trace != null && cur.Ticks % 30 == 0)
        {
            bool boss = TrialRunner.Instance.Current == TrialRunner.Phase.Fighting;
            cur.Trace.WriteLine(JsonSerializer.Serialize(new
            {
                t = cur.Ticks, x = Math.Round(p.Center.X / 16f, 1), y = Math.Round(p.Center.Y / 16f, 1), hp = p.statLife,
                mode = boss ? "boss" : cur.Fighting ? "fight" : cur.Exec.Mode,
                threats = cur.Combat.Threats.All.Count, day = Main.dayTime, clock = (int)Main.time,
                fight = boss ? FightLine(p) : null,
            }));
        }
        // The last second tick by tick, dumped with the map at a lava entry (hh0 hl_house: entries 1 column over and 2-3
        // rows under the 30-tick sample, no hit taken; the coarse trace does not say how).
        if (cur.Trace != null)
        {
            lavaRing[ticks % lavaRing.Length] = $"{cur.Ticks} {p.Center.X / 16f:F1},{p.Bottom.Y / 16f:F1} v{p.velocity.X:F1},{p.velocity.Y:F1} "
                + $"{(p.controlLeft ? "L" : "")}{(p.controlRight ? "R" : "")}{(p.controlJump ? "J" : "")}{(p.controlDown ? "D" : "")}{(p.controlUseItem ? "U" : "")} "
                + $"hp{p.statLife}{(p.immune ? "i" : "")} {(cur.Fighting ? "fight" : cur.Exec.Mode)} {p.inventory[p.selectedItem].Name}";
            if (p.lavaWet && !wasLava) DumpLava(p);
            wasLava = p.lavaWet;
        }

        if (p.dead && !wasDead)
        {
            wasDead = true;
            cur.Deaths++;
            var d = new { segment = cur.Spec.Label, index = segIndex, game_seconds = Math.Round(ticks / 60.0, 1), cause = lastHurt, x = (int)(p.Center.X / 16), y = (int)(p.Center.Y / 16) };
            deaths.Add(d);
            director?.NoteDeath(lastHurt);
            Console.WriteLine($"[BossPilot] campaign: death in {cur.Spec.Label} ({lastHurt})");
            cur.Trace?.WriteLine(JsonSerializer.Serialize(new { t = cur.Ticks, death = lastHurt }));
            if (job.Reload && lastCheckpoint != null)
            {
                // The walk back after a reload belongs to the segment it returns to; four reloads of a segment, whatever
                // killed the pilot, is a survival bug to fix, not something to grind through: the respawn takes over.
                bool walk = cur.Spec.Label.StartsWith("return_");
                var e = new ReloadEntry { Segment = walk ? cur.Spec.Label["return_".Length..] : cur.Spec.Label, WalkBack = walk, Cause = lastHurt,
                    DeathTicks = ticks, CheckpointTicks = lastCheckpointTicks, Lost = ticks - lastCheckpointTicks + ReloadCost,
                    X = (int)(p.Center.X / 16), Y = (int)(p.Center.Y / 16), Leg = (cur.Exec as ChestTourTask)?.Leg };
                bool row = RowSegment(e.Segment) && RowNow != null;
                if (row)
                {
                    e.RowCells = WofRow.LaidCells(RowNow);
                    e.Cells = e.RowCells - Math.Max(0, rowAtLoad);
                }
                var mine = reloads.Where(r => !r.Fallback && r.Segment == e.Segment).ToList();
                // The same death again: the reload would only replay it. A step with legs reloads and skips that leg; one
                // without respawns instead.
                e.Repeat = Common.Fixes.On('b') && !row && mine.Any(r => SameDeath(r, e));
                bool again = row
                    ? mine.Count < MaxRowReloads && (e.Cells >= RowProgress || mine.Count(r => r.Cells < RowProgress) < MaxRowStalls)
                    : mine.Count < MaxReloads && (!e.Repeat || e.Leg != null);
                if (again)
                {
                    reloads.Add(e);
                    File.WriteAllText(Path.Combine(outDir, "reload_request.json"), JsonSerializer.Serialize(new
                    {
                        checkpoint = lastCheckpoint, ticks = ticks + ReloadCost, reloads,
                        segment = cur.Spec.ReloadTo,
                    }, new JsonSerializerOptions { WriteIndented = true }));
                    Console.WriteLine($"[BossPilot] campaign: reload {lastCheckpoint} after a death in {e.Segment} ({e.Cause}), {e.Lost / 60.0:F0} game s lost"
                        + (e.Repeat ? $", the same death again: {e.Leg} skipped" : "")
                        + (cur.Spec.ReloadTo != null ? $", on at {cur.Spec.ReloadTo}" : "")
                        + (row ? $", row {e.RowCells} cells, {e.Cells} this attempt" : ""));
                    EndSegment("death (reload)");
                    Finish("reload");
                    return;
                }
                e.Fallback = true;
                e.Lost = 0;
                reloads.Add(e);
                Console.WriteLine($"[BossPilot] campaign: {(e.Repeat ? "the same death again, " : "")}{mine.Count} reloads of {e.Segment} already{(row ? $" ({e.Cells} cells this attempt)" : "")}: respawning instead ({e.Cause})");
            }
        }
        // The dirt row: cells laid when this attempt began, and a rolling save every RowSection cells laid (healthy,
        // on the ground, nothing hostile within 12 tiles), so a reload never lays much again.
        if (RowNow is RowPlan rp && rp != rowCounted)
        {
            rowCounted = rp;
            rowAtLoad = rowAtSave = WofRow.LaidCells(rp);
        }
        if (job.Reload && !p.dead && cur.Exec is HellBridgeTask { HellRow: true } rowTask && rowTask.Laid - rowAtSave >= RowSection
            && Navigator.Grounded(p) && !p.wet && p.statLife >= p.statLifeMax2 * 0.6f && !HostileNear(p, 12) && Main.wofNPCIndex < 0 && SpawnHolds(p))
        {
            Console.WriteLine($"[BossPilot] campaign: row {rowTask.Laid} cells ({rowTask.Laid - rowAtLoad} this attempt): rolling save");
            rowAtSave = rowTask.Laid;
            SaveCheckpoint(segIndex, "rolling");
        }
        // Rolling reload checkpoint: a minute of game time on the ground, healthy, no boss around, nothing hostile within
        // 12 tiles and nothing that hurts on touch within a tile: the load puts the pilot back right there (sk5_s55: a
        // save beside a dungeon spike pit, three reloads in a row dead 1.4 s after the load).
        if (job.Reload && !p.dead && ticks - lastCheckpointTicks >= RollingTicks && cur.Ticks > 60 && p.velocity.Y == 0f && !p.wet
            && p.statLife >= p.statLifeMax2 * 0.6f && Risky(cur.Spec) && !cur.Spec.Label.StartsWith("return_") && cur.Exec is not FightTask && TrialRunner.Instance.Current != TrialRunner.Phase.Fighting
            && Main.wofNPCIndex < 0 && !Main.npc.Any(n => n.active && n.boss) && SpawnHolds(p) && !HostileNear(p, 12)
            // Not with the bucket poured: every reload then walks out to fill it again (g2: 13 of 31 w_guide deaths in Fill).
            && !(cur.Exec is GuideLavaTask && Bag.Count(p, ItemID.LavaBucket) == 0)
            && Collision.HurtTiles(p.position - new Vector2(16f), p.width + 32, p.height + 32, p).type < 0)
            SaveCheckpoint(segIndex, "rolling");
        if (cur.Exec is FightTask fight) fight.Poll();
        if (!p.dead && Rescue(p)) return;
        if (p.dead)
        {
            // The game respawns the pilot (Player.UpdateDead); a fight ends on its own first.
            if (cur.Exec.Result == null && cur.Exec is not FightTask) cur.Exec.Result = "death";
            return;
        }
        if (wasDead)
        {
            wasDead = false;
            if (deaths.Count > job.MaxDeaths)
            {
                EndSegment("death");
                Finish($"stopped: {deaths.Count} deaths");
                return;
            }
        }
        string result = cur.Exec.Result;
        // Director mode: a batch over budget, a death streak or an event hands back now (never mid boss fight).
        if (result == null && director != null && cur.Exec is not FightTask && director.Interrupt(ticks, deaths.Count) is string why)
            result = "interrupted: " + why;
        if (result == null && cur.Ticks / 60.0 >= cur.Spec.MaxSeconds && cur.Exec is not FightTask)
        {
            result = "timeout";
            if (cur.Exec is GatherTask g && g.Target is Point t) GatherTask.Avoid.Add(t);
        }
        if (result == null) return;
        // A vein the pilot keeps dying on the way to is given up after two deaths (vg7: forty deaths heading
        // for one Chlorophyte tile across the desert).
        if (result == "death" && cur.Exec is GatherTask gd && gd.Target is Point dt && (deathsAt[dt] = deathsAt.GetValueOrDefault(dt) + 1) >= 2)
            GatherTask.Avoid.Add(dt);
        EndSegment(result);
        if (director != null && result.StartsWith("interrupted"))
        {
            pendingBoundary = result;
            segIndex = job.Segments.Count;
            attempt = 0;
            StartSegment();
            return;
        }
        bool ok = result == "success";
        int endedAt = segIndex;
        // "attempts": also after a failed attempt (long builds keep their progress for a resume).
        if (!ok && job.Checkpoints == "attempts" && !p.dead) SaveCheckpoint(segIndex, "attempt");
        int deathTo = !ok && result == "death" && cur.Spec.OnDeath != null ? job.Segments.FindIndex(batchStart, s => s.Label == cur.Spec.OnDeath) : -1;
        // w_shaft's plan into the saved state (a reload restarts the server: WofRow.Last was lost there, the hellevator lost its
        // column and its landing hold, and rh2_s308_6_1's hl_dig start was saved mid-fall, 4 reloads dead to the same fall).
        if (ok && cur.Exec is WofSiteTask { ByLanding: true, Plan: not null } wsite) hellRow = wsite.Plan;
        if (ok)
        {
            bool saved = cur.Spec.Checkpoint && job.Checkpoints != "none" || job.Checkpoints is "every" or "attempts";
            if (saved) SaveCheckpoint(segIndex + 1);
            segIndex++;
            attempt = 0;
            if (job.StopAfter != null && job.StopAfter.Split('|').Contains(cur.Spec.Label))
            {
                // One stage of a branched run (scripts/run_branches.py): its save is where the next stage starts.
                if (!saved) SaveCheckpoint(segIndex);
                Finish("stopped after " + cur.Spec.Label);
                return;
            }
        }
        else if (deathTo >= 0)
        {
            // Died out there (the underworld): back to where the way there starts (restock, the hellevator).
            segIndex = deathTo;
            attempt = 0;
        }
        else if (++attempt >= cur.Spec.Attempts)
        {
            attempt = 0;
            if (cur.Spec.OnFail != null)
            {
                int to = job.Segments.FindIndex(batchStart, s => s.Label == cur.Spec.OnFail);
                if (to < 0)
                {
                    Finish($"failed: {cur.Spec.Label} ({result}); on_fail {cur.Spec.OnFail} not found");
                    return;
                }
                segIndex = to;
            }
            else if (cur.Spec.Optional && job.StopAfter?.Split('|').Contains(cur.Spec.Label) == true)
            {
                // A staged test stops at its last segment whatever came of it (sa1: a failed x_hellevator ran on for hours).
                Finish($"failed: {cur.Spec.Label} ({result})");
                return;
            }
            else if (cur.Spec.Optional) segIndex++;
            else if (director != null)
            {
                // The director decides what a failure means.
                pendingBoundary = $"failed: {cur.Spec.Label} ({result})";
                segIndex = job.Segments.Count;
            }
            else
            {
                Finish($"failed: {cur.Spec.Label} ({result})");
                return;
            }
        }
        // A stage's last segment given up on (an optional one out of attempts, or its reloads spent): the stage ends
        // here too, not in the stages after it (jg2_s34_3: --stop-after j_chests ran on to w_hell).
        if (!ok && segIndex > endedAt && job.StopAfter != null && job.StopAfter.Split('|').Contains(cur.Spec.Label))
        {
            if (!p.dead) SaveCheckpoint(segIndex);
            Finish($"stopped after {cur.Spec.Label} ({result})");
            return;
        }
        StartSegment();
    }

    private Vector2 moveAnchor;
    private int lastMove;
    private HomeTask rescue;
    private int rescues;

    /// <summary>
    /// Stuck rescue: a segment whose navigator has been working (planning, jumping, digging, pillaring,
    /// swimming) for 90 s without the body moving 4 tiles is trapped (a flooded pit without a double jump
    /// or hook). Like a player would, drink a Recall Potion / use a mirror; the attempt then counts as
    /// failed and the segment's retry rules apply. Returns true while the rescue holds the controls.
    /// </summary>
    private bool Rescue(Player p)
    {
        if (rescue != null)
        {
            if (rescue.Result == null && cur.Ticks - lastMove < 900) return true;
            Console.WriteLine($"[BossPilot] campaign: rescue in {cur.Spec.Label}: {rescue.Result ?? "timeout"}");
            cur.Trace?.WriteLine(JsonSerializer.Serialize(new { t = cur.Ticks, rescue = rescue.Result ?? "timeout" }));
            rescue = null;
            // Counts as a failed attempt: retrying from spawn would walk the same route into the same trap,
            // so a gather target it was heading for is avoided from now on.
            if (cur.Exec.Result == null) cur.Exec.Result = "fail: stuck (rescued)";
            if (cur.Exec is GatherTask g && g.Target is Point t) GatherTask.Avoid.Add(t);
            return false;
        }
        if (Vector2.Distance(p.Center, moveAnchor) > 4 * 16f || cur.Ticks < 2)
        {
            moveAnchor = p.Center;
            lastMove = cur.Ticks;
            return false;
        }
        string mode = cur.Exec.Nav.Mode;
        bool navigating = cur.Exec.Nav.Goal != null && !cur.Exec.Nav.Arrived && mode is "plan" or "air" or "swim" or "pillar" or "bridge" or "mine" or "unbury";
        if (!navigating || cur.Ticks - lastMove < 5400 || cur.Exec is HuntTask or FightTask or HomeTask || HomeTask.RecallSlot(p) < 0) return false;
        rescues++;
        rescue = new HomeTask();
        rescue.Nav.Threats = cur.Combat.Threats;
        rescue.Start(p);
        lastMove = cur.Ticks;
        timeline.Add(new { rescue = cur.Spec.Label, index = segIndex, at = new[] { (int)(p.Center.X / 16), (int)(p.Center.Y / 16) }, game_seconds = Math.Round(ticks / 60.0, 1) });
        return true;
    }

    /// <summary>Per-tick controls, from ModPlayer.SetControls (combat layer first, as in explore jobs).</summary>
    public void Control(Player p)
    {
        if (cur == null || Done || cur.Exec.Result != null || p.dead) return;
        // A boss fight belongs to the plan (AutoPilot.SetControls): leave its controls alone.
        if (TrialRunner.Instance.Current == TrialRunner.Phase.Fighting) return;
        Navigator.ClearControls(p);
        Combat.ShaftRules = cur.Exec is HellevatorTask or DigToRowTask;
        Combat.Rush = job.Flags.GetValueOrDefault("hell_rush") && p.ZoneUnderworldHeight && cur.Spec.Type != "fight";
        Combat.NoPreempt = job.Flags.GetValueOrDefault("hell_no_preempt") && p.ZoneUnderworldHeight && cur.Spec.Type != "fight";
        Combat.HellbatWr = job.Flags.GetValueOrDefault("hellbat_wr") && p.ZoneUnderworldHeight && cur.Spec.Type != "fight";
        RoadMpc.V2 = job.Flags.GetValueOrDefault("road_mpc2");
        Combat.FightMpc = job.Flags.GetValueOrDefault("fight_mpc") && cur.Spec.Type != "fight";
        RoadMpc.Models = RoadMpc.V2 || Combat.FightMpc;
        Combat.ShotHold = job.Flags.GetValueOrDefault("shot_hold");
        Combat.HotMove = job.Flags.GetValueOrDefault("hot_move") && p.ZoneUnderworldHeight && cur.Spec.Type != "fight";
        Combat.ShotSim = job.Flags.GetValueOrDefault("shot_sim");
        Combat.Road = job.Flags.GetValueOrDefault("road_mpc") && cur.Spec.Type != "fight";
        HellBridgeTask.ClimbAtLanding = job.Flags.GetValueOrDefault("climb_at_landing");
        HellBridgeTask.PillarApron = job.Flags.GetValueOrDefault("pillar_apron");
        TreeShake.Enabled = job.Flags.GetValueOrDefault("tree_shake");
        HellBridgeTask.MaxPillar = job.Flags.GetValueOrDefault("no_pillar") ? 0 : 12;
        // One Recall Potion kept for hl_home while it is ahead (no bed in hell).
        HomeTask.Reserve = job.Flags.GetValueOrDefault("no_bed") && segIndex < job.Segments.FindIndex(q => q.Name == "hl_home") ? 1 : 0;
        if (rescue != null)
        {
            rescue.Control(p);
            return;
        }
        // Guarded: in lava, out first (the fight, the step and a retreat all wait).
        if (cur.Guard != null && cur.Guard.LavaEscape(p))
        {
            cur.Combat.Threats.Build(p);
            return;
        }
        // Guarded: falling onto lava, the Umbrella and a drift to ground first.
        if (cur.Guard != null && cur.Guard.LavaFall(p, slot => Bag.Hold(p, slot)))
        {
            cur.Combat.Threats.Build(p);
            return;
        }
        if (cur.Exec is HellBridgeTask hb && hb.Retreat(p))
        {
            cur.Combat.Threats.Build(p);
            return;
        }
        // Each town NPC's arrival (or death), with the step and the game clock: when the Demolitionist moves in decides the
        // shops (f14/f15: w_sticks 0/11 and 7/11, the Nurse before him).
        if (Main.GameUpdateCount % 60 == 0)
        {
            (signals ??= new RunSignals(outDir)).Tick(p, cur.Spec.Label, cur.Exec.Mode ?? "?");
            var town = new System.Collections.Generic.HashSet<int>(Main.npc.Where(n => n.active && n.townNPC).Select(n => n.type));
            foreach (int t in town.Except(townSeen))
                Console.WriteLine($"[BossPilot] campaign: town NPC in: {Lang.GetNPCNameValue(t)} at {ticks / 60.0:F0} s in {cur.Spec.Label} ({(Main.dayTime ? "day" : "night")} {Main.time:F0}), town {string.Join(",", town.Select(Lang.GetNPCNameValue))}");
            foreach (int t in townSeen.Except(town))
                Console.WriteLine($"[BossPilot] campaign: town NPC gone: {Lang.GetNPCNameValue(t)} at {ticks / 60.0:F0} s in {cur.Spec.Label}");
            townSeen = town;
        }
        // An unplanned Wall of Flesh (not in w_guide/w_doll/w_fight): where the Guide was, once.
        if (Main.wofNPCIndex >= 0 && !wofLogged && cur.Spec.Label is not ("w_guide" or "w_doll" or "w_fight" or "w_loot"))
        {
            wofLogged = true;
            Console.WriteLine($"[BossPilot] campaign: the Wall of Flesh came in {cur.Spec.Label} (pilot {p.Center / 16f}, Guide {(GuideHomeTask.Guide is NPC gd ? (gd.Center / 16f).ToString() : "dead")}, house {HellHouseTask.House})");
        }
        if (cur.Exec is { OwnsControls: true })
        {
            cur.Exec.Control(p);
            return;
        }
        cur.Fighting = cur.Combat.Begin(p, cur.Exec);
        // Guarded: a rail on the lava side first, in a fight or with anything hostile about (hc0: the pilot stood 5 s on
        // a pool's edge with the step vetoed, then a sphere out of line knocked it in; a knock into lava from 120+ life
        // is a death).
        // The rail only while laying the row (f6: on in every guarded step, hl_house deaths to Hellbats 17 -> 44 and Burning
        // Spheres 13 -> 28 against f5, 16 of 30 runs ended dying there; and it spent the house's wood as blocks).
        if (cur.Guard != null && cur.Exec is HellBridgeTask row && (cur.Fighting || cur.Combat.Threats.All.Count > 0) && !row.StandsOnRow(p) && cur.Guard.Rail(p))
        {
            cur.Combat.Drink(p, slot => Bag.Hold(p, slot));
            return;
        }
        // The guard's box under construction outranks the fight (its blocks need the item channel for a few seconds).
        if (cur.Guard is { Urgent: true } && cur.Exec is not null)
        {
            cur.Exec.Control(p);
            cur.Combat.Drink(p, slot => Bag.Hold(p, slot));
            return;
        }
        // Guarded: a walker closing from one side is kited (backing off at a run while the bow fires on the free channel).
        if (cur.Guard != null && !Combat.NoPreempt && cur.Guard.Kite(p))
        {
            cur.Combat.Overlay(p, cur.Exec);
            cur.Combat.Drink(p, slot => Bag.Hold(p, slot));
            cur.Guard.Veto(p);
            return;
        }
        if (cur.Fighting)
        {
            cur.Combat.Fight(p);
            cur.Combat.Drink(p, slot => Bag.Hold(p, slot));
            cur.Guard?.Veto(p);
            return;
        }
        if (CrystalDetour(p) || ChestDetour(p)) { }
        else if (cur.Exec.UsesItem && cur.Combat.ThrowNow(p)) { }
        else cur.Exec.Control(p);
        TreeShake.Tick(p, cur.Spec, cur.Exec);
        cur.Combat.Dodge(p, cur.Exec);
        cur.Combat.Overlay(p, cur.Exec);
        cur.Combat.Drink(p, slot => Bag.Hold(p, slot));
        cur.Combat.KeepBuffs(p, cur.Exec, slot => Bag.Hold(p, slot));
        cur.Guard?.Veto(p);
        UseLifeCrystal(p);
        if (cur.Ticks % 30 == 0) Bag.RefillBlocks(p);
        if (cur.Ticks % 30 == 15) Bag.RefillWeapons(p);
        // Mid-segment: pickups fill the bag (a tunnel of dirt and stone, a chest's junk).
        if (cur.Ticks % 300 == 150 && Bag.FreeSlots(p) < 2 && p.itemAnimation == 0 && Main.mouseItem.IsAir && !cur.Exec.UsesItem)
            cur.Trashed.AddRange(Bag.MakeRoom(p, 3));
    }

    /// <summary>
    /// A Life Crystal passed on the way (travel steps only: the desert, jungle and cave legs, walks home and to
    /// arenas): within 25 tiles, not tried before, the step pauses while a one-crystal gather mines it (30 s at
    /// most), then goes on where it was; UseLifeCrystal drinks it in at once (+20 life each).
    /// </summary>
    private bool CrystalDetour(Player p)
    {
        if (detour != null)
        {
            detour.Control(p);
            ++detourTicks;
            // In the shaft: worth it only if the way is found fast and short (a plan within 2 s, at most ~40 steps:
            // about 6 s each way); 7 of 18 untested detours ran out their 25 s behind rock.
            if (detourLimit < 1800 && detour.Result == null)
            {
                int steps = detour.Nav.PathSteps;
                if (steps < 0 && detourTicks > 120) detour.Result = "skipped: no plan in 2 s";
                else if (steps > 40 && !detourChecked) detour.Result = $"skipped: {steps} steps away";
                if (steps >= 0) detourChecked = true;
            }
            if (detour.Result == null && detourTicks < detourLimit) return true;
            Console.WriteLine($"[BossPilot] campaign: crystal detour in {cur.Spec.Label}: {detour.Result ?? "timeout"}");
            timeline.Add(new { crystal = cur.Spec.Label, result = detour.Result ?? "timeout", life = p.statLifeMax, game_seconds = Math.Round(ticks / 60.0, 1) });
            detour = null;
            return false;
        }
        // The hellevator digging down through the cavern layer (where the crystals are) with no dynamite chain live:
        // 40 tiles, 25 s each (the route reached hell at 100-180 life).
        // Only while max life is under 160: seeds that already carry the WR's life pay nothing (sg1_s34 reached
        // Skeletron at 100 and lost every fight; seeds 47/55 at 180-200 won).
        bool shaft = cur.Exec is HellevatorTask { Navigating: true } && job.Flags.GetValueOrDefault("shaft_crystals") && p.statLifeMax < 160;
        if (cur.Ticks % 60 != 30 || p.ConsumedLifeCrystals >= 15 || !shaft && cur.Spec.Type is not ("desert_bottle" or "jungle_accessories" or "chests"
            or "home" or "goto_arena" or "plants" or "buy_dynamite" or "chop" or "ore")) return false;
        int r = shaft ? 40 : 25;
        detourLimit = shaft ? 900 : 1800;
        Point n = Navigator.NodeOf(p);
        if (!shaft && job.Flags.GetValueOrDefault("chest_detours"))
            return ValuedCrystal(p, n);
        for (int x = n.X - r; x <= n.X + r; x++)
        for (int y = n.Y - r; y <= n.Y + r; y++)
        {
            if (!WorldGen.InWorld(x, y, 2) || !Main.tile[x, y].HasTile || Main.tile[x, y].TileType != TileID.Heart) continue;
            // One key per 2x2 crystal (its top-left).
            Point c = new(x - Main.tile[x, y].TileFrameX / 18 % 2, y - Main.tile[x, y].TileFrameY / 18 % 2);
            if (!crystalsTried.Add(c)) continue;
            detour = new GatherTask([TileID.Heart], 1);
            detour.Nav.Threats = cur.Combat.Threats;
            detour.Nav.Log = cur.Exec.Nav.Log;
            detour.Start(p);
            detourTicks = 0;
            detourChecked = false;
            Console.WriteLine($"[BossPilot] campaign: crystal at {c.X},{c.Y} in {cur.Spec.Label}: detour");
            return true;
        }
        return false;
    }

    /// <summary>
    /// flags.chest_detours: a chest passed on a travel step (the crystal detour's steps) is
    /// opened (the jungle crawls: chests their pick leaves out, wooden ones, others' biomes) when its expected value (ChestValue: by chest type and depth, as a runner judges it, never the
    /// contents) pays at least 0.03 gold (300 copper) per second of the there-and-back detour, within 30 tiles.
    /// </summary>
    private bool ChestDetour(Player p)
    {
        if (chestDetour != null)
        {
            if (chestDetourSeg != cur)
            {
                chestDetour = null;
                return false;
            }
            chestDetour.Control(p);
            if (chestDetour.Result == null) return true;
            double s = Math.Round((ticks - chestDetourStart) / 60.0, 1);
            timeline.Add(new { chest_detour = cur.Spec.Label, chest = chestDetourChest, ev = chestDetourEv, est_s = chestDetourEst, seconds = s,
                result = chestDetour.Result, value = chestDetour.Value, coins = chestDetour.Coins, game_seconds = Math.Round(ticks / 60.0, 1) });
            Console.WriteLine($"[BossPilot] campaign: chest detour in {cur.Spec.Label}: {chestDetour.Result} in {s} s, {chestDetour.Value} c of loot (expected {chestDetourEv})");
            chestDetour = null;
            return false;
        }
        if (cur.Ticks % 60 != 45 || !job.Flags.GetValueOrDefault("chest_detours") || cur.Exec.UsesItem || cur.Spec.Type is not ("desert_bottle"
            or "jungle_accessories" or "home" or "goto_arena" or "plants" or "buy_dynamite" or "chop" or "ore")) return false;
        // The step's own chest (the bottle, the crawl's next one) is the step's business.
        int own = cur.Exec switch { DesertBottleTask d => d.TargetChest, JungleAccessoriesTask j => j.TargetChest, _ => -1 };
        Point n = Navigator.NodeOf(p);
        int best = -1;
        float bestRate = 300f, bestEst = 0;
        int bestEv = 0;
        for (int i = 0; i < Main.maxChests; i++)
        {
            Chest c = Main.chest[i];
            if (c == null || i == own || Math.Abs(c.x - n.X) > 30 || Math.Abs(c.y - n.Y) > 30 || chestsTried.Contains(i)) continue;
            Tile t = Main.tile[c.x, c.y];
            if (!t.HasTile || !TileID.Sets.BasicChest[t.TileType] || Chest.IsLocked(c.x, c.y)) continue;
            // Opened already (by the route or before a reload's checkpoint): a runner remembers.
            if (!c.item.Any(it => it != null && !it.IsAir)) continue;
            Point at = new(c.x, c.y);
            if (Vector2.Distance(n.ToVector2(), at.ToVector2()) > 30) continue;
            int ev = ChestValue.Of(c.x, c.y);
            float est = ChestValue.DetourSeconds(n, at), rate = ev / est;
            if (rate < bestRate) continue;
            best = i;
            bestRate = rate;
            bestEst = est;
            bestEv = ev;
        }
        if (best < 0) return false;
        chestsTried.Add(best);
        chestDetour = new ChestDetourTask(best, (int)Math.Clamp(bestEst * 2 * 60, 600, 3600));
        chestDetour.Nav.Threats = cur.Combat.Threats;
        chestDetour.Nav.Log = cur.Exec.Nav.Log;
        chestDetour.Start(p);
        chestDetourSeg = cur;
        chestDetourStart = ticks;
        chestDetourChest = best;
        chestDetourEv = bestEv;
        chestDetourEst = Math.Round(bestEst, 1);
        Console.WriteLine($"[BossPilot] campaign: chest {best} at {Main.chest[best].x},{Main.chest[best].y} in {cur.Spec.Label}: detour (expected {bestEv} c, ~{bestEst:F0} s)");
        return true;
    }

    private ChestDetourTask chestDetour;
    private object chestDetourSeg;
    private long chestDetourStart;
    private int chestDetourChest, chestDetourEv;
    private double chestDetourEst;
    private readonly HashSet<int> chestsTried = [];

    /// <summary>
    /// flags.chest_detours: Life Crystals go by the detour rule chests use, valued in seconds saved later (until the
    /// Skeletron and Wall of Flesh fights measure it: 30 s each below 300 max life, falling to 0 at 400). Only a crystal
    /// a runner would see counts: within 30 tiles and showing (an open tile beside it, in a cave or on the ground).
    /// Taken when the there-and-back detour (ChestValue.DetourSeconds + 2 s to mine) costs no more than it is worth;
    /// every crystal seen is logged once (timeline crystal_seen) with its cost and whether it was taken.
    /// </summary>
    private bool ValuedCrystal(Player p, Point n)
    {
        int life = p.statLifeMax;
        float worth = life < 300 ? 30f : life >= 400 ? 0f : 30f * (400 - life) / 100f;
        Point best = new(-1, -1);
        float bestCost = float.MaxValue;
        for (int x = n.X - 30; x <= n.X + 30; x++)
        for (int y = n.Y - 30; y <= n.Y + 30; y++)
        {
            if (!WorldGen.InWorld(x, y, 3) || !Main.tile[x, y].HasTile || Main.tile[x, y].TileType != TileID.Heart) continue;
            Point c = new(x - Main.tile[x, y].TileFrameX / 18 % 2, y - Main.tile[x, y].TileFrameY / 18 % 2);
            if (c.X != x || c.Y != y || crystalsTried.Contains(c) || Vector2.Distance(n.ToVector2(), c.ToVector2()) > 30 || !Shows(c)) continue;
            float cost = ChestValue.DetourSeconds(n, c) + 2f;
            bool take = cost <= worth;
            if (crystalsSeen.Add(c))
            timeline.Add(new { crystal_seen = cur.Spec.Label, at = new[] { c.X, c.Y }, dist = Math.Round(Vector2.Distance(n.ToVector2(), c.ToVector2())),
                cost_s = Math.Round(cost, 1), worth_s = worth, life, taken = take, game_seconds = Math.Round(ticks / 60.0, 1) });
            if (take || crystalsSeen.Count > loggedSeen) Console.WriteLine($"[BossPilot] campaign: crystal at {c.X},{c.Y} in {cur.Spec.Label}: ~{cost:F0} s for {worth:F0} s{(take ? ", detour" : "")}");
            loggedSeen = crystalsSeen.Count;
            if (take && cost < bestCost)
            {
                best = c;
                bestCost = cost;
            }
        }
        if (best.X < 0) return false;
        crystalsTried.Add(best);
        timeline.Add(new { crystal_detour = cur.Spec.Label, at = new[] { best.X, best.Y }, cost_s = Math.Round(bestCost, 1), life, game_seconds = Math.Round(ticks / 60.0, 1) });
        detour = new GatherTask([TileID.Heart], 1);
        detour.Nav.Threats = cur.Combat.Threats;
        detour.Nav.Log = cur.Exec.Nav.Log;
        detour.Start(p);
        detourTicks = 0;
        detourChecked = false;
        detourLimit = (int)Math.Clamp(bestCost * 2 * 60, 600, 1800);
        return true;
    }

    /// <summary>A 2x2 crystal with an open tile on its rim: on screen in a cave or on the ground, not sealed in rock.</summary>
    private static bool Shows(Point c)
    {
        for (int i = c.X - 1; i <= c.X + 2; i++)
        for (int j = c.Y - 1; j <= c.Y + 2; j++)
        {
            if (i >= c.X && i <= c.X + 1 && j >= c.Y && j <= c.Y + 1) continue;
            Tile t = Main.tile[i, j];
            if (!t.HasTile || !Main.tileSolid[t.TileType]) return true;
        }
        return false;
    }

    private readonly Dictionary<string, int> hopeless = [];

    /// <summary>What a boss fight's outcome rests on: max life, defense, the bow and the weapon, 60+ grenades.</summary>
    private static string KitSignature(Player p) =>
        $"life {p.statLifeMax2} def {p.statDefense} bow {p.inventory[Kit.BowSlot].type} weapon {p.inventory[Kit.WeaponSlot].type} grenades {(p.CountItem(ItemID.Grenade, 60) >= 60 ? 1 : 0)}";

    private GatherTask detour;
    private int detourTicks, detourLimit = 1800;
    private bool detourChecked;
    private readonly HashSet<Point> crystalsTried = [], crystalsSeen = [];
    private int loggedSeen;

    /// <summary>A life crystal is used as soon as it is picked up, on a tick the task leaves the item channel free.</summary>

    private void UseLifeCrystal(Player p)
    {
        if (p.controlUseItem || p.itemAnimation > 0 || cur.Exec.UsesItem || cur.Exec.Nav.ItemBusy || p.ConsumedLifeCrystals >= 15
            || cur.Combat.Threats.Contact < 90 || cur.Exec is SummonTask or UseTask) return;
        int slot = Bag.Find(p, it => it.type == ItemID.LifeCrystal);
        if (slot < 0) return;
        Bag.Hold(p, slot);
        p.controlUseItem = p.releaseUseItem;
    }

    /// <summary>The lava-entry dump: the last 60 ticks and the map around.</summary>
    private void DumpLava(Player p)
    {
        var last = Enumerable.Range(1, lavaRing.Length).Select(k => lavaRing[(ticks + k) % lavaRing.Length]).Where(s => s != null).ToArray();
        cur.Trace.WriteLine(JsonSerializer.Serialize(new { t = cur.Ticks, lava_entry = last, map = Navigator.Dump((int)(p.position.X / 16f), (int)((p.Bottom.Y - 1f) / 16f), 12, 10) }));
    }

    public void NoteHurt(int damage, string source)
    {
        lastHurt = source;
        if (cur == null) return;
        cur.Combat.NoteHurt(source);
        (signals ??= new RunSignals(outDir)).Hurt(cur.Spec.Label, damage, source, Main.LocalPlayer);
        // A lava touch that kills on its tick (under ~80 life) is dead before AfterTick sees lavaWet: dumped here
        // (gr/gb benches: 118 of ~200 lava deaths had no dump).
        if (source == "other 2" && !wasLava && cur.Trace != null)
        {
            wasLava = true;
            DumpLava(Main.LocalPlayer);
        }
        cur.Hits++;
        cur.Damage += damage;
        cur.Trace?.WriteLine(JsonSerializer.Serialize(new { t = cur.Ticks, hurt = damage, source }));
    }

    private RunSignals signals;

    public void NoteHit(NPC n, int damage) => cur?.Combat.NoteHit(n, damage);
    public void NoteStruck(Projectile proj, NPC n) => cur?.Combat.NoteStruck(proj, n);

    public void NoteMelee(int damage)
    {
        if (cur != null) cur.Combat.MeleeDealt += damage;
    }

    public void Fail(string reason)
    {
        if (Done) return;
        if (cur != null) EndSegment("crash: " + reason);
        Finish("crash: " + reason);
    }

    // ---------------------------------------------------------------- segments

    private void StartSegment()
    {
        Player p = Main.LocalPlayer;
        while (true)
        {
            if (segIndex >= job.Segments.Count)
            {
                if (director == null)
                {
                    Finish("complete");
                    return;
                }
                if (!Boundary(pendingBoundary ?? "batch done")) return;
                pendingBoundary = null;
                continue;
            }
            CampaignSegment s = job.Segments[segIndex];
            if (s.Type == "jump" && s.Only is "crimson" or "corruption" && s.Only != EvilName)
            {
                // A jump of the other evil's path.
                segIndex++;
                continue;
            }
            if (s.Type == "jump")
            {
                int to = job.Segments.FindIndex(batchStart, x => x.Label == s.Target);
                if (to < 0)
                {
                    Finish($"failed: jump to unknown segment {s.Target}");
                    return;
                }
                timeline.Add(new { index = segIndex, segment = s.Label, type = s.Type, result = "jump to " + s.Target });
                segIndex = to;
                continue;
            }
            if (s.Type == "end")
            {
                // The route's last segment; what follows it is only reached through on_fail jumps.
                Finish("complete");
                return;
            }
            if (returnTo != null && s.Type is "hellbridge" or "home") returnTo = null; // finds its own way there
            if (returnTo is Point back)
            {
                // Resumed: walk from the spawn point back to where the checkpoint was taken, then go on.
                returnTo = null;
                s = new CampaignSegment { Name = "return_" + s.Label, Type = "goto", X = back.X, Y = back.Y, MaxSeconds = 900, Attempts = 1, Optional = true };
                job.Segments.Insert(segIndex, s);
                // The checkpoint stood in the underworld but the pilot came in up top: the hell house's bed failed
                // CheckSpawn on load (its room open when saved). Down into the house and its door hung first, so the
                // next reload lands there again.
                if (back.Y > Main.UnderworldLayer - 40 && p.Center.Y / 16f < Main.UnderworldLayer - 40 && HellHouseTask.House != null)
                {
                    s = new CampaignSegment { Name = "return_hell_" + job.Segments[segIndex + 1].Label, Type = "hell_house", Target = "back", MaxSeconds = 900, Attempts = 1, Optional = true };
                    job.Segments.Insert(segIndex, s);
                }
            }
            // A boss that won with more than half its life left against this very kit (life, defense, weapon, grenades)
            // wins again: the route's retry loop only walks out and dies on the way (sg1/sg2_s34: 100 life against
            // Skeletron at 87% each time, about 30 times, 57 more deaths on the walk to the dungeon). Three such losses, not one:
            // g3 stopped 6 of 30 runs on a single loss, with kits that win other fights.
            if (s.Type == "fight" && hopeless.GetValueOrDefault(s.Boss + "|" + KitSignature(p)) >= 3)
            {
                Finish($"failed: {s.Label}: lost to {s.Boss} with more than half its life left, kit unchanged ({KitSignature(p)})");
                return;
            }
            // on_fail loops (a craft failing back to its gathering step) must not spin forever.
            if (visits.GetValueOrDefault(s.Label) > s.MaxVisits)
            {
                if (director != null)
                {
                    // The director decides what a loop that does not end means.
                    pendingBoundary = $"failed: {s.Label} started more than {s.MaxVisits} times";
                    segIndex = job.Segments.Count;
                    continue;
                }
                Finish($"failed: {s.Label} started more than {s.MaxVisits} times");
                return;
            }
            visits[s.Label] = visits.GetValueOrDefault(s.Label) + 1;
            if (s.SkipIf.Count > 0 && s.SkipIf.All(kv => Bag.Owned(p, Bag.Id(kv.Key)) >= kv.Value)
                || s.SkipAny.Any(kv => Bag.Owned(p, Bag.Id(kv.Key)) >= kv.Value))
            {
                timeline.Add(new { index = segIndex, segment = s.Label, type = s.Type, result = "skipped (held)" });
                segIndex++;
                continue;
            }
            // where "no_wof": the Guide Voodoo Doll fallback, not needed once the wall is up (w_guide killed the Guide).
            if (s.Where == "no_wof" && Main.wofNPCIndex >= 0)
            {
                timeline.Add(new { index = segIndex, segment = s.Label, type = s.Type, result = "skipped (the wall is up)" });
                segIndex++;
                continue;
            }
            if (s.Where == "surface" && p.position.Y / 16f > Main.worldSurface)
            {
                timeline.Add(new { index = segIndex, segment = s.Label, type = s.Type, result = "skipped (not on the surface)" });
                segIndex++;
                continue;
            }
            if (s.Flag != null && !s.Flag.Split('|').Any(f => job.Flags.GetValueOrDefault(f)))
            {
                timeline.Add(new { index = segIndex, segment = s.Label, type = s.Type, result = $"skipped (flag {s.Flag} off)" });
                segIndex++;
                continue;
            }
            if (s.Only == "day" && !Main.dayTime || s.Only == "night" && Main.dayTime || s.Only == "eclipse" && !Main.eclipse
                || s.Only is "crimson" or "corruption" && s.Only != EvilName
                || s.Only?.Contains(':') == true && !PillarArena.Holds(s.Only))
            {
                timeline.Add(new { index = segIndex, segment = s.Label, type = s.Type, result = $"skipped (not {s.Only})" });
                segIndex++;
                continue;
            }
            cur?.Trace?.Dispose();
            SpawnsEnabled = s.Spawns ?? job.Spawns;
            NoteRoute(segIndex);
            // Not the walk back after a resume: its save would put the next resume at the spawn point.
            // A retry of the dirt row (after a timeout or a failure) saves only as its rolling saves do: healthy, nothing
            // hostile within 12 tiles (rprobe3: a retry's save kept 59 cells laid at whatever life and fight).
            bool rowRetry = s.Type == "wof_row" && attempt > 0 && (p.statLife < p.statLifeMax2 * 0.6f || HostileNear(p, 12));
            if (job.Reload && Risky(s) && !s.Label.StartsWith("return_") && !p.dead && !rowRetry && !Main.npc.Any(n => n.active && n.boss) && SpawnHolds(p)) SaveCheckpoint(segIndex, "start");
            // After the start's save: a reload to it grants again, and the step's latest grants are the ones counted.
            var grants = s.Grant.Count > 0 ? EditorGrant.Apply(p, s) : [];
            if (grants.Count > 0) editorGrants[s.Label] = grants;
            var run = new Run { Spec = s, Combat = new Combat { ArrowReserve = job.ArrowReserve }, Inv0 = Bag.Counts(p), Clock0 = ticks / 60.0, Day0 = Main.dayTime, Grants = grants };
            Bag.BossAmmo = false;
            Bag.Organize(p);
            run.Equipped = Bag.Equip(p);
            run.Trashed = Bag.MakeRoom(p, 5);
            try
            {
                run.Exec = Create(s, p);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"[BossPilot] campaign: segment {s.Label} failed to start: {e}");
                run.Exec = new FailedStep("error: " + e.Message);
            }
            run.Exec.Nav.Threats = run.Combat.Threats;
            if (run.Exec is Step step) step.Combat = run.Combat;
            // Not over a boss fight: the boss plan's own dodges drop and jump where the veto stops them (wg_s55: Skeletron
            // won 3 of 10 guarded, wg_s47 8/10 against 10/10 unguarded in wu_s47).
            if (job.Flags.GetValueOrDefault("guard") && s.Type != "fight")
            {
                run.Guard = new Guard(run.Combat) { Boxes = job.Flags.GetValueOrDefault("guard_box") };
                if (run.Exec is Step gs) gs.Guard = run.Guard;
            }
            if (job.Trace)
            {
                string name = string.Concat(s.Label.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_'));
                // Numbered on from the traces already there: a reload restarts the server, and its attempts' traces
                // overwrote the earlier ones from 001 (the deaths a reload undid were lost to the census).
                if (runs == 0)
                    foreach (string f in Directory.GetFiles(outDir, "trace-*.jsonl"))
                        if (int.TryParse(Path.GetFileName(f).AsSpan(6, 3), out int n)) runs = Math.Max(runs, n);
                run.Trace = new StreamWriter(Path.Combine(outDir, $"trace-{++runs:D3}-{segIndex:D2}-{name}.jsonl")) { AutoFlush = true };
                run.Exec.Nav.Log = msg => run.Trace.WriteLine(JsonSerializer.Serialize(new { t = run.Ticks, log = msg }));
                run.Combat.Log = run.Exec.Nav.Log;
                if (run.Guard != null) run.Guard.Log = run.Exec.Nav.Log;
            }
            cur = run;
            NavGrid.Blacklist.Clear();
            NavGrid.NoPlace.Clear();
            SkyBridgeTask.Protect(bridge);
            HouseTask.Protect();
            HallTask.Protect();
            Planner.BannedEdges.Clear();
            run.Exec.Start(p);
            Common.Recording.StateRecorder.Mark($"segment {s.Label} attempt {attempt}");
            Console.WriteLine($"[BossPilot] campaign: segment {segIndex} {s.Label} attempt {attempt} at {Navigator.NodeOf(p)} ({(Main.dayTime ? "day" : "night")} {Main.time:F0})");
            return;
        }
    }

    /// <summary>
    /// The Cultist's floor: the one begun already (the arena site, kept in checkpoints) once there is one by the
    /// dungeon, else a new pick (cu2: picked again after a death, the half-levelled first floor no longer won and
    /// a second was dug).
    /// </summary>
    private Point CultistSite() => arenaSite.X >= 0 && Math.Abs(arenaSite.X - Main.dungeonX) < 400 ? arenaSite
        : CultistArena.Site() ?? throw new InvalidOperationException("no site for the Cultist's floor");

    /// <summary>
    /// A pillar's floor: the arena site while it is in that pillar's zone (a death mid-dig picks the same one
    /// again), else a new pick (PillarArena.Site), kept as the arena site from then on.
    /// </summary>
    private Point PillarSite(string boss)
    {
        int type = PillarArena.Tower(boss);
        NPC pillar = PillarArena.Find(type) ?? throw new InvalidOperationException("no " + boss);
        if (arenaSite.X >= 0 && Vector2.Distance(new Vector2(arenaSite.X, arenaSite.Y), pillar.Center / 16f) < 245f) return arenaSite;
        Point site = PillarArena.Site(type, out string why) ?? throw new InvalidOperationException($"no floor for {boss}: {why}");
        global::BossPilot.Bosses.JungleTempleOcean.PilotLog.Line($"{boss} floor at {site}: {why}");
        return arenaSite = site;
    }

    private static string EvilName => WorldGen.crimson ? "crimson" : "corruption";

    private TaskExec Create(CampaignSegment s, Player p)
    {
        int Item() => Bag.Id(s.Item);
        switch (s.Type)
        {
            case "ore" when s.Total:
            {
                // The total to hold: what is already in the bag counts (vg5/vg6: each death asked for 300 more).
                int held = (s.Ores ?? []).Where(o => Resources.OreTiles.ContainsKey(o) && Resources.TileDrop.ContainsKey(Resources.OreTiles[o]))
                    .Sum(o => Bag.Count(p, Resources.TileDrop[Resources.OreTiles[o]]));
                if (held >= s.Count) return new FailedStep("success");
                return TaskExec.Create(new ExploreTask
                {
                    Name = s.Label, Type = s.Type, Target = s.Target, Ores = s.Ores, Count = s.Count - held, X = s.X, Y = s.Y,
                    MaxSeconds = s.MaxSeconds, Start = "continue",
                });
            }
            case "ore" when s.Items.Count > 0:
            {
                // A top-up: `count` ore minus what the bag holds already, each held item weighted by `items` (ore 1,
                // bars 3: the hellevator's pickups usually cover the bed's Sawmill, Chain and anvil); nothing short, no walk.
                int held = s.Items.Sum(kv => kv.Value * Bag.Count(p, Bag.Id(kv.Key)));
                if (held >= s.Count) return new StubStep(s.Label, $"ore held already ({held} of {s.Count})");
                return TaskExec.Create(new ExploreTask
                {
                    Name = s.Label, Type = "ore", Ores = s.Ores, Count = s.Count - held, MaxSeconds = s.MaxSeconds, Start = "continue",
                });
            }
            case "landmark":
            case "goto":
            case "ore":
            case "chests":
            case "life_crystal":
            case "dyn_hellevator":
                HellevatorTask.ChainFirst = job.Flags.GetValueOrDefault("chain_first");
                HellevatorTask.PerchOn = !job.Flags.TryGetValue("ride_perch", out bool rp) || rp;
                HellevatorTask.Column = job.Flags.GetValueOrDefault("shaft_on_plan") && (hellRow ?? WofRow.Last) is RowPlan hp && hp.Shaft > 0 ? hp.Shaft : -1;
                return TaskExec.Create(new ExploreTask
                {
                    Name = s.Label, Type = s.Type, Target = s.Target, Ores = s.Ores, Count = s.Count, X = s.X, Y = s.Y,
                    MaxSeconds = s.MaxSeconds, Start = "continue",
                    // The hellevator plans for the sticks it has (what buy_dynamite could pay for), not a full kit.
                    // Flag "ride": no budget, the chain all the way down with the pilot riding behind it under Featherfall (the WR's 羽落+雷管).
                    Budget = s.Type == "dyn_hellevator" ? job.Flags.GetValueOrDefault("ride") ? null : job.Flags.GetValueOrDefault("pick_shaft") ? 0 : Bag.Count(p, ItemID.Dynamite) : null,
                });
            case "home":
                return new HomeTask();
            case "chop":
                return new ChopTask(s.Count);
            case "craft":
                return new CraftTask(s.Item.Split('|').Select(Bag.Id).ToArray(), s.Count, s.Carry, s.Reserve.ToDictionary(kv => Bag.Id(kv.Key), kv => kv.Value), s.Partial);
            case "hunt":
                return new HuntTask(s.Items.ToDictionary(kv => Bag.Id(kv.Key), kv => kv.Value), s.Until, s.At);
            case "wait":
                return new HuntTask(s.Items.ToDictionary(kv => Bag.Id(kv.Key), kv => kv.Value), s.Until ?? "night", null);
            case "goto_arena":
                // target "bulb": beside the nearest Plantera's Bulb, on the row under it (the hall's floor).
                // target "bridge": the sky bridge's deck (the arena again: a later hall or room moved the site).
                if (s.Target == "bridge" && bridge != null)
                {
                    arenaSite = new Point(bridge.Center, bridge.Row);
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = bridge.Center, Y = bridge.Row - 1, MaxSeconds = s.MaxSeconds, Start = "continue" });
                }
                // target "dungeon": an open cell with dungeon wall behind it and a floor, under the surface
                // line (ZoneDungeon needs it: yd1/yd2 hunted 20 rows under the door, above the line, among
                // zombies), the nearest to the entrance column.
                if (s.Target == "dungeon")
                {
                    // "row": rows under the surface line to start looking (zb1/zb2: right under it the spot stayed
                    // quiet; a room deeper in lets the dungeon's walkers reach the pilot).
                    Point? cell = null;
                    int top = Math.Max(Main.dungeonY + 15, (int)Main.worldSurface + Math.Max(8, s.Row));
                    static bool Room(int cx, int cy)
                    {
                        int open = 0;
                        for (int x = cx - 8; x <= cx + 8; x++)
                        for (int y = cy - 5; y <= cy; y++)
                            if (!Navigator.SolidTile(x, y) && Main.wallDungeon[Main.tile[x, y].WallType]) open++;
                        return open >= 70;
                    }
                    // A different room each time (zb3: one room went quiet after a few kills and the hunt kept
                    // coming back to it): every 6th column/row of the dungeon's rooms, one picked at random.
                    var rooms = new List<Point>();
                    for (int y = top; y <= top + 160; y += 3)
                    for (int x = Main.dungeonX - 160; x <= Main.dungeonX + 160; x += 6)
                    {
                        if (!WorldGen.InWorld(x, y, 20)) continue;
                        Tile t = Main.tile[x, y];
                        if (!Navigator.SolidTile(x, y) && !Navigator.SolidTile(x, y - 1) && Main.wallDungeon[t.WallType] && Navigator.SolidTile(x, y + 2) && Room(x, y + 1))
                            rooms.Add(new Point(x, y));
                    }
                    if (rooms.Count > 0) cell = rooms[Main.rand.Next(rooms.Count)];
                    Point c = cell ?? throw new InvalidOperationException("no dungeon room under the entrance");
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = c.X, Y = c.Y + 1, MaxSeconds = s.MaxSeconds, Start = "continue" });
                }
                // target "old_man": beside the Old Man at the dungeon door.
                if (s.Target == "old_man")
                {
                    NPC man = Main.npc.FirstOrDefault(n => n.active && n.type == NPCID.OldMan) ?? throw new InvalidOperationException("no Old Man at the dungeon");
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = (int)(man.Center.X / 16f) - 3, Y = (int)(man.Bottom.Y / 16f) - 1, MaxSeconds = s.MaxSeconds, Start = "continue" });
                }
                // target "temple": where the way to the Lihzahrd Temple's door leaves the jungle (the door task
                // goes on from there); "altar": beside the altar.
                if (s.Target is "temple" or "altar")
                {
                    Point d = (s.Target == "temple" ? Temple.Entrance() : Temple.Altar()) ?? throw new InvalidOperationException("no Lihzahrd Temple " + s.Target);
                    Point g = s.Target == "temple" ? d : new Point(d.X - 4, d.Y + 1);
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = g.X, Y = g.Y, MaxSeconds = s.MaxSeconds, Start = "continue" });
                }
                // target "cultist": the site of the Cultist's floor (its hall levels it from there); "cultist_wait":
                // the floor's far end from the dungeon door, out of the ritual's sight; "cultist_near": its near end.
                // target "edge_pillar_<name>": just inside that pillar's zone on the home side (its enemies come
                // there; a short walk back after a death).
                if (s.Target?.StartsWith("edge_pillar_") == true)
                {
                    Point e = PillarArena.Edge(PillarArena.Tower(s.Target[5..])) ?? throw new InvalidOperationException("no " + s.Target[5..]);
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = e.X, Y = e.Y - 1, MaxSeconds = s.MaxSeconds, Start = "continue" });
                }
                // target "perch_pillar_<name>": a spot near that pillar in its sight (PillarArena.Perch).
                if (s.Target?.StartsWith("perch_pillar_") == true)
                {
                    Point e = PillarArena.Perch(PillarArena.Tower(s.Target[6..])) ?? throw new InvalidOperationException("no perch for " + s.Target[6..]);
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = e.X, Y = e.Y - 1, MaxSeconds = s.MaxSeconds, Start = "continue" });
                }
                // target "pillar_<name>": the floor for that celestial pillar (PillarSite).
                if (s.Target?.StartsWith("pillar_") == true)
                {
                    Point ps = PillarSite(s.Target);
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = ps.X, Y = ps.Y - 1, MaxSeconds = s.MaxSeconds, Start = "continue" });
                }
                if (s.Target == "cultist")
                {
                    Point cs = CultistSite();
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = cs.X, Y = cs.Y - 1, MaxSeconds = s.MaxSeconds, Start = "continue" });
                }
                if (s.Target is "cultist_wait" or "cultist_near")
                {
                    if (arenaSite.X < 0) throw new InvalidOperationException("no arena built yet");
                    Point w = s.Target == "cultist_wait" ? CultistArena.FarEnd(arenaSite) : CultistArena.NearEnd(arenaSite);
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = w.X, Y = w.Y, MaxSeconds = s.MaxSeconds, Start = "continue" });
                }
                // target "underground": 30 rows under the cavern line below the spawn (out of a solar eclipse's reach).
                if (s.Target == "underground")
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = Main.spawnTileX, Y = (int)Main.rockLayer + 30, MaxSeconds = s.MaxSeconds, Start = "continue" });
                if (s.Target == "bulb")
                {
                    Point bulb = HallTask.NearestBulb(Navigator.NodeOf(p)) ?? throw new InvalidOperationException("no Plantera's Bulb in the world");
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = bulb.X - 6, Y = bulb.Y + 1, MaxSeconds = s.MaxSeconds, Start = "continue" });
                }
                if (arenaSite.X < 0 && !(s.Target is "runway" or "runway_far" && hellRow != null)) throw new InvalidOperationException("no arena built yet");
                // target "ground": the ground under the arena (below a sky bridge); "runway": the middle of the
                // hellbridge (away from both ends over the lava).
                if (s.Target == "farm" && bridge != null)
                {
                    BridgePlan f = SkyBridgeTask.FarmOver(bridge, s.Row, 2 * s.Half) ?? throw new InvalidOperationException("no farm over the bridge");
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = f.Center, Y = f.Row - 1, MaxSeconds = s.MaxSeconds, Start = "continue" });
                }
                if (s.Target == "runway" && hellRow != null)
                    return TaskExec.Create(new ExploreTask { Name = s.Label, Type = "goto", X = (hellRow.X0 + hellRow.X1) / 2, Y = hellRow.Row - 1, MaxSeconds = s.MaxSeconds, Start = "continue" });
                // "runway_far": 30 tiles in from the doll's end (a Voodoo Demon killed there drops the doll into
                // the lava at the right end of the runway).
                if (s.Target == "runway_far" && hellRow != null)
                    return TaskExec.Create(new ExploreTask
                    {
                        Name = s.Label, Type = "goto", X = hellRow.ThrowX < hellRow.Start ? hellRow.X0 + 30 : hellRow.X1 - 30, Y = hellRow.Row - 1,
                        MaxSeconds = s.MaxSeconds, Start = "continue",
                    });
                return TaskExec.Create(new ExploreTask
                {
                    Name = s.Label, Type = "goto", X = arenaSite.X, Y = s.Target == "ground" ? Landmarks.GroundY(arenaSite.X) - 1 : arenaSite.Y - 1,
                    MaxSeconds = s.MaxSeconds, Start = "continue",
                });
            case "use":
                return new UseTask(Item(), s.Count);
            case "equip":
                return new EquipTask();
            case "buffs":
                return new BuffTask();
            case "altar":
                return new AltarTask(s.Smash);
            case "water":
                return new WaterTask();
            case "biome":
                return new BiomeGotoTask(s.Target ?? "evil");
            case "rope_shaft":
                return new RopeShaftTask(() => hellRow);
            case "climb":
                return new ClimbTask(() => hellRow);
            case "hellstone":
                return new LavaMineTask(TileID.Hellstone, ItemID.Hellstone, s.Count);
            case "lavamine":
                // An ore that lies against lava (obsidian, hellstone), mined from beside and its cell filled.
                return new LavaMineTask(Resources.OreTiles[s.Ores[0]], Resources.TileDrop[Resources.OreTiles[s.Ores[0]]], s.Count);
            case "arena":
                return new ArenaTask(s.Width, s.Height, s.Away);
            case "summon":
                return new SummonTask(Item(), BossCatalog.Bosses[s.Boss ?? "eye_of_cthulhu"].NpcId);
            case "fight":
                // "dungeon": Skeletron where the harness fights it (ArenaSites.DungeonRun, the flattest ground near the
                // entrance toward the world's center), not at the Old Man's door (wr5_s11: a Dungeon Guardian's 1000-damage hit).
                return new FightTask(s.Boss, () => s.Arena == "bridge" && hellRow != null ? new Point((hellRow.X0 + hellRow.X1) / 2, hellRow.Row)
                    : s.Arena == "door" && DoorArenaTask.Site is Point door ? door
                    : s.Arena is "dungeon" or "door" ? Common.ArenaSites.DungeonRun()
                    : arenaSite.X >= 0 && s.Arena != "here" ? new Point(arenaSite.X, arenaSite.Y + s.SiteDy)
                    : new Point((int)(Main.LocalPlayer.Center.X / 16), (int)(Main.LocalPlayer.Bottom.Y / 16) + s.SiteDy), s.MaxSeconds, s.Arena, s.Until, s.Tactic);
            case "hellbridge":
                return new HellBridgeTask(s.Length, hellRow, s.PastCenter);
            case "stub":
                // A route step whose tool has not landed yet: logged and passed over (target: what it will do).
                return new StubStep(s.Label, s.Target);
            case "wof_site":
                WofSiteTask.MaxDescent = job.Flags.GetValueOrDefault("descent_0") ? 0 : job.Flags.GetValueOrDefault("descent_10") ? 10 : job.Flags.GetValueOrDefault("descent_20") ? 20 : job.Flags.GetValueOrDefault("descent_30") ? 30 : 60;
                WofSiteTask.Roof = job.Flags.GetValueOrDefault("bridge_roof");
                WofSiteTask.MaxRise = job.Flags.GetValueOrDefault("bridge_rise") ? 25 : 3;
                WofSiteTask.Profile = job.Flags.GetValueOrDefault("hell_profile");
                // The Wall of Flesh's site chosen up top, and the walk to the hellevator's column over its start.
                return new WofSiteTask(s.Length > 0 && s.Length < 1000 ? s.Length : 260, s.Target == "here") { ByLanding = s.Target == "landing" };
            case "require":
                // The kit a fight needs (items: "A|B" alternatives -> 1), fixed first when missing (KitTask).
                return new KitTask(s.Items);
            case "guide_home":
                // The Guide assigned to the hell house (the housing menu's WorldGen.MoveTownNPC).
                return new GuideHomeTask();
            case "guide_lava":
                // The Guide killed with lava in the hell house: the WR's way to spawn the wall (NPC.checkDead, type 22).
                return new GuideLavaTask(() => hellRow ?? WofRow.Last) { ShutFirst = job.Flags.GetValueOrDefault("pour_shut"), SealFirst = job.Flags.GetValueOrDefault("guide_seal"), BucketFirst = job.Flags.GetValueOrDefault("fill_on_descent"), WaitInside = job.Flags.GetValueOrDefault("guide_wait_inside") };
            case "lava_fill":
                // The Lava Bucket filled before the pour (the WR's bucket comes full: one pour on the Guide in the box).
                return new LavaFillTask(() => hellRow ?? WofRow.Last);
            case "dig_row":
                WofSiteTask.MaxDescent = job.Flags.GetValueOrDefault("descent_0") ? 0 : job.Flags.GetValueOrDefault("descent_10") ? 10 : job.Flags.GetValueOrDefault("descent_20") ? 20 : job.Flags.GetValueOrDefault("descent_30") ? 30 : 60;
                WofSiteTask.Roof = job.Flags.GetValueOrDefault("bridge_roof");
                WofSiteTask.MaxRise = job.Flags.GetValueOrDefault("bridge_rise") ? 25 : 3;
                // hl_dig: landed off w_shaft's column (the navigating hellevator: bs2, 4-118 columns off on 12 of 18), the plan
                // made again from where the pilot stands, its column the shaft and the best row from its feet.
                if (s.Target != "hell" && (hellRow ?? WofRow.Last) is RowPlan dp && dp.Shaft > 0 && Math.Abs(p.Center.X / 16f - (dp.Shaft + 1)) > 3
                    && p.Bottom.Y / 16f >= Main.UnderworldLayer - 40 && Navigator.Grounded(p))
                {
                    int col = (int)(p.Center.X / 16f), sd = col >= Main.maxTilesX / 2 ? -1 : 1, st = col + sd * 2, ln = dp.X1 - dp.X0;
                    // From the column's own landing (the hellevator stops on a ledge in the rock over the underworld: nr, 9 of 12
                    // re-plans from rows 1003-1018 at 29-73 rows off; the shaft goes on down through it as w_shaft planned).
                    int feet0 = (int)Math.Round(p.Bottom.Y / 16f), land = job.Flags.GetValueOrDefault("bridge_rise") ? Math.Max(feet0, WofSiteTask.Landing(col, feet0)) : feet0;
                    var (rc, rr, ro) = WofSiteTask.BestBridge(st, sd, land, ln, new Miner(p, p.inventory[Kit.PickSlot]));
                    // No row in reach (a ledge over the underworld: every row from UL+10 is past the descent cap) keeps the plan
                    // (rh_s55_1_2: from 962 the re-plan's default row 964, in the rock over hell, laid at for 1000+ s).
                    if (rc < float.MaxValue)
                    {
                    hellRow = new RowPlan { Row = rr, Start = st, X0 = Math.Min(st, st + sd * ln), X1 = Math.Max(st, st + sd * ln), ThrowX = st + sd * (ln + 2), Shaft = col };
                    WofRow.Last = hellRow;
                    Console.WriteLine($"[BossPilot] campaign: hl_dig re-planned at the landing {col}: row {rr}, mouth max {ro} off, cost {rc:F0} (w_shaft's column {dp.Shaft}; feet {feet0}, its landing {land})");
                    }
                    else Console.WriteLine($"[BossPilot] campaign: hl_dig kept w_shaft's plan (row {dp.Row}, column {dp.Shaft}): no row in reach from {col},{feet0}");
                }
                return new DigToRowTask(() => hellRow ?? WofRow.Last, s.Target == "hell");
            case "wof_row":
                WofSiteTask.MaxDescent = job.Flags.GetValueOrDefault("descent_0") ? 0 : job.Flags.GetValueOrDefault("descent_10") ? 10 : job.Flags.GetValueOrDefault("descent_20") ? 20 : job.Flags.GetValueOrDefault("descent_30") ? 30 : 60;
                WofSiteTask.Roof = job.Flags.GetValueOrDefault("bridge_roof");
                WofSiteTask.MaxRise = job.Flags.GetValueOrDefault("bridge_rise") ? 25 : 3;
                HellBridgeTask.FastLay = job.Flags.GetValueOrDefault("fast_lay");
                HellBridgeTask.ThickBridge = job.Flags.GetValueOrDefault("thick_bridge");
                // The WR's arena (flag short_row): a short dirt row out of the box's front door at its floor's level, toward
                // where the Wall comes from; the fight is fought from its box end (docs/kb/wr_runs/wof/reference.md: 34 dirt,
                // the Wall from the left, dead 29 s after the summon).
                if (job.Flags.GetValueOrDefault("short_row") && HellHouseTask.House is Point bh && HellHouseTask.RowSide != 0)
                {
                    int side = HellHouseTask.RowSide, len = s.Count > 1 ? s.Count : 34;
                    int start = (side > 0 ? bh.X + 9 : bh.X) + side;
                    // The row's height near the box, as the WR's platform 12 rows under his: from 6 over the floor to 20
                    // under, the corridor (3 rows over the row) costed by what the pilot's pickaxe cannot cut or digs
                    // slowly, lava, cells to lay and the drop from the floor (f12box_s308_3: at the floor's level the row
                    // ran into a hill of Gold Ore and Stone, "walking the row stopped" on every try).
                    var miner = new Miner(p, p.inventory[Kit.PickSlot]);
                    int bestRow = bh.Y; float bestCost = float.MaxValue;
                    // A runway (flag runway_center, 260 cells): near the floor, each row off it costed as a tenth of the
                    // row's cells (rw bench: at 17-19 under the floor the way down from the door was dug and pillared
                    // through lava pockets, 10 of 34 w_row tries dead getting there).
                    bool runway = HellHouseTask.RunwayCenter;
                    for (int r = bh.Y - (runway ? 3 : 6); r <= bh.Y + (runway ? 8 : 20); r++)
                    {
                        float cost = Math.Abs(r - bh.Y) * (runway ? len / 10f : 2f);
                        for (int k = 0; k <= len; k++)
                        {
                            int x = start + side * k;
                            Tile cell = Main.tile[x, r];
                            if (cell.LiquidAmount > 0 && cell.LiquidType == LiquidID.Lava) cost += 200;
                            else if (!Navigator.SolidTile(x, r)) cost += 1;
                            for (int y = r - 3; y < r; y++)
                            {
                                if (!Navigator.SolidTile(x, y)) { if (Main.tile[x, y].LiquidAmount > 0 && Main.tile[x, y].LiquidType == LiquidID.Lava) cost += 200; continue; }
                                int t = miner.Ticks(x, y);
                                cost += t < 0 ? 300 : 1 + t / 30f;
                            }
                        }
                        if (cost < bestCost) { bestCost = cost; bestRow = r; }
                    }
                    Console.WriteLine($"[BossPilot] campaign: short row at {bestRow} (the box floor {bh.Y}), cost {bestCost:F0}");
                    hellRow = new RowPlan { Row = bestRow, Start = start, X0 = Math.Min(start, start + side * len), X1 = Math.Max(start, start + side * len), ThrowX = start + side * (len + 2) };
                    WofRow.Last = hellRow;
                    return new HellBridgeTask(len, hellRow, 0, headroom: 8, dirt: true, inHell: true);
                }
                // The WR's bridge (target "here", trip 1): from where the pilot stands at the landing, at about its height,
                // toward the world's center (the Wall comes from the far side), the height within 3 rows by the same costs
                // (fl2: w_site's row 40 under the landing, dug and pillared down to through lava, 0 cells on most tries).
                if (s.Target == "here" && p.Bottom.Y / 16f >= Main.UnderworldLayer - 40 && Navigator.Grounded(p))
                {
                    int len = s.Length > 0 && s.Length < 1000 ? s.Length : 180;
                    int side = p.Center.X / 16f >= Main.maxTilesX / 2 ? -1 : 1;
                    int feet = (int)Math.Round(p.Bottom.Y / 16f), start = (int)(p.Center.X / 16f) + side;
                    // Stepped along the open air (the WR's bridge goes down diagonal steps and over ruins: fight_kinematics.md
                    // 990-992): per column a height within 4 of the landing, up 1 or down 2 at most from the last (fl4: within 12, the
                    // laying lost the row on its 12-row steps, 3 of 20 laid against 7 flat; within 4, fl5 2 of 20, mostly
                    // "stuck"): flag bridge_steps, off: one height within 3 (the DP with no step), the fl3 row; a cell to
                    // lay costs 1, a body cell to mine 12 + its dig time (fl3: a flat row tunnelled 140-147 cells at 0.4/s),
                    // lava 200, Hellstone in the body 400; each step 0.5, each row off the landing 0.2.
                    var miner = new Miner(p, p.inventory[Kit.PickSlot]);
                    bool steps = job.Flags.GetValueOrDefault("bridge_steps");
                    int H = steps ? 4 : 3;
                    float Cell(int x, int r)
                    {
                        float c = 0;
                        Tile t = Main.tile[x, r];
                        if (t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava && !Navigator.SolidTile(x, r)) c += 200;
                        else if (!Navigator.SolidTile(x, r) || t.TileType == TileID.HellstoneBrick) c += 1;
                        for (int y = r - 3; y < r; y++)
                        {
                            Tile b = Main.tile[x, y];
                            if (!Navigator.SolidTile(x, y)) { if (b.LiquidAmount > 0 && b.LiquidType == LiquidID.Lava) c += 200; continue; }
                            if (b.TileType == TileID.Hellstone) { c += 400; continue; }
                            int tk = miner.Ticks(x, y);
                            c += tk < 0 ? 400 : 12 + tk / 10f;
                        }
                        return c;
                    }
                    int W = 2 * H + 1;
                    var cost = new float[len + 1, W];
                    var from = new int[len + 1, W];
                    for (int k = 0; k <= len; k++)
                    {
                        int x = start + side * k;
                        for (int hi = 0; hi < W; hi++)
                        {
                            int r = feet - H + hi;
                            float here = Cell(x, r) + Math.Abs(r - feet) * (steps ? 0.2f : len / 10f / (len + 1));
                            // Mouth fit (every 8th column): the Wall's mouth over a one-row bridge at r (DynamiteWall.Mouth, its
                            // AI's floor/ceiling scan) against the sticks' landings 6 over the row; past 4 rows off, 3 a row.
                            if (k % 8 == 0) here += Math.Max(0, Math.Abs(Common.Tactics.DynamiteWall.Mouth(x - 3, r) - (r - 6)) - 4) * 3f;
                            if (k == 0) { cost[k, hi] = here + Math.Abs(r - feet) * 5f; from[k, hi] = hi; continue; }
                            float best = float.MaxValue; int bi = hi;
                            // r - prev: -1 (one up) .. +3 (down)
                            for (int d = steps ? -1 : 0; d <= (steps ? 2 : 0); d++)
                            {
                                int pi = hi - d;
                                if (pi < 0 || pi >= W) continue;
                                float c = cost[k - 1, pi] + Math.Abs(d) * 0.5f;
                                if (c < best) { best = c; bi = pi; }
                            }
                            cost[k, hi] = best + here;
                            from[k, hi] = bi;
                        }
                    }
                    int end = 0;
                    for (int hi = 1; hi < W; hi++) if (cost[len, hi] < cost[len, end]) end = hi;
                    var rows = new int[len + 1];
                    for (int k = len, hi = end; k >= 0; k--) { rows[k] = feet - H + hi; hi = from[k, hi]; }
                    // Flat (no bridge_steps): the height free down toward the lava sea (WofSiteTask.BestBridge: the descent
                    // costed per row, the Wall's mouth fit; w_shaft offline on f18: the landing's own height 39-65 rows off).
                    if (!steps)
                    {
                        // Flag bridge_rise: the row w_shaft or hl_dig planned for this shaft kept (scored from the column's landing;
                        // from the feet, on the row or under a row to pillar up to, it moved off: nr_s47_6_3 1056 to 1051).
                        var (bc, brow, boff) = job.Flags.GetValueOrDefault("bridge_rise") && (hellRow ?? WofRow.Last) is RowPlan kp && kp.Shaft > 0
                            && Math.Abs(p.Center.X / 16f - (kp.Shaft + 1)) <= 3 ? (0f, kp.Row, -1) : WofSiteTask.BestBridge(start, side, feet, len, miner);
                        if (bc == float.MaxValue && (hellRow ?? WofRow.Last) is RowPlan kp2) (bc, brow, boff) = (0f, kp2.Row, -1);
                        for (int k = 0; k <= len; k++) rows[k] = brow;
                        Console.WriteLine($"[BossPilot] campaign: bridge height {brow} ({brow - feet:+#;-#;0} from the landing), mouth max {boff} off, cost {bc:F0}");
                    }
                    int x0 = Math.Min(start, start + side * len), x1 = Math.Max(start, start + side * len);
                    var heights = new int[x1 - x0 + 1];
                    int open = 0, mineCells = 0;
                    for (int k = 0; k <= len; k++)
                    {
                        int x = start + side * k;
                        heights[x - x0] = rows[k] - feet;
                        for (int y = rows[k] - 3; y < rows[k]; y++) if (Navigator.SolidTile(x, y)) mineCells++;
                        if (Navigator.SolidTile(x, rows[k] - 1) || Navigator.SolidTile(x, rows[k] - 2)) continue;
                        open++;
                    }
                    Console.WriteLine($"[BossPilot] campaign: bridge from the landing {start},{feet}: stepped {rows.Min() - feet:+#;-#;0}..{rows.Max() - feet:+#;-#;0}, {len} cells toward {side}, cost {cost[len, end]:F0}, {open} open columns, {mineCells} body cells to mine");
                    // Thicken where a one-row bridge leaves the mouth 8+ rows off the landings (and three rows bring it in).
                    var thick = new bool[x1 - x0 + 1];
                    int thickN = 0, offMax = 0;
                    for (int x = x0; x <= x1; x++)
                    {
                        int r = feet + heights[x - x0];
                        int off = Math.Abs(Common.Tactics.DynamiteWall.Mouth(x - 3, r) - (r - 6));
                        offMax = Math.Max(offMax, off);
                        if (off > 8) { thick[x - x0] = true; thickN++; }
                    }
                    Console.WriteLine($"[BossPilot] campaign: bridge mouth fit: {thickN} of {x1 - x0 + 1} columns 8+ rows off over one row (max {offMax}), "
                        + $"over three rows max {Enumerable.Range(x0, x1 - x0 + 1).Where(x => x % 10 == 0).Select(x => Math.Abs(Common.Tactics.DynamiteWall.Mouth(x - 3, feet + heights[x - x0], 3) - (feet + heights[x - x0] - 6))).DefaultIfEmpty(0).Max()}");
                    // Flat: the row itself, no per-column heights (HellBridgeTask's pillar climbs to Plan.Row; as the feet plus
                    // heights, a row over the landing was "continued" at the floor: sp3_s55_1, row 1050 laid from 1077).
                    hellRow = steps ? new RowPlan { Row = feet, Start = start, X0 = x0, X1 = x1, ThrowX = start + side * (len + 2), Heights = heights, Thick = thick }
                        : new RowPlan { Row = rows[0], Start = start, X0 = x0, X1 = x1, ThrowX = start + side * (len + 2), Thick = thick };
                    WofRow.Last = hellRow;
                    BridgeOpenCols = open;
                    return new HellBridgeTask(len, hellRow, 0, headroom: 8, dirt: true, inHell: true);
                }
                // The dynamite Wall of Flesh's dirt row from where the hellevator left the pilot (hellRow once laid).
                // Flag run_side: 180 walkable cells out of the fight door (HellHouseTask.FightDoor) before the summon, else a 185-cell
                // runway laid there at the house floor's height, the run plan from then on (wi s47_7/s55_2: 17-31 tiles of run).
                HellHouseTask.RunSide = job.Flags.GetValueOrDefault("run_side");
                if (HellHouseTask.RunSide && s.Target == null && HellHouseTask.FightDoor is (int rdx, int rtop, int rdir) && HellHouseTask.House is Point rh)
                {
                    int ry = rh.Y, walk = 0;
                    RowPlan cur0 = hellRow ?? WofRow.Last;
                    // The laid row's own heights where it runs (it steps off the house floor's level: rs_s47_3 "19 walkable"
                    // along the floor's row, a kill state's row laid again, dead in w_row 3 of 3), a step of 1 either way.
                    for (int k = 1; k <= 200; k++)
                    {
                        int x = rdx + rdir * k, y = cur0 != null && x >= cur0.X0 && x <= cur0.X1 ? cur0.RowAt(x) : ry;
                        bool ok = false;
                        for (int yy = y - 1; yy <= y + 1 && !ok; yy++)
                            ok = (Navigator.SolidTile(x, yy) || Main.tile[x, yy].HasTile && TileID.Sets.Platforms[Main.tile[x, yy].TileType])
                                && !Navigator.SolidTile(x, yy - 1) && !Navigator.SolidTile(x, yy - 2) && !Navigator.SolidTile(x, yy - 3);
                        if (!ok) break;
                        walk = k;
                    }
                    // The laid row reaching 150+ out of the door on that side: it stays (w_row lays its gaps); a new runway only
                    // where the row runs the other way.
                    int reach = cur0 == null ? 0 : rdir > 0 ? cur0.X1 - rdx : rdx - cur0.X0;
                    if (walk < 180 && reach >= 150)
                        Console.WriteLine($"[BossPilot] campaign: run side: {walk} walkable cells out of the fight door {rdx} toward {rdir}; the row reaches {reach}, its gaps laid");
                    else if (walk < 180)
                    {
                        int st = rdx + rdir, ln = 185;
                        hellRow = new RowPlan { Row = ry, Start = st, X0 = Math.Min(st, st + rdir * ln), X1 = Math.Max(st, st + rdir * ln), ThrowX = st + rdir * (ln + 2) };
                        WofRow.Last = hellRow;
                        Console.WriteLine($"[BossPilot] campaign: run side: {walk} walkable cells out of the fight door {rdx} toward {rdir} (house {rh.X}, center {Main.maxTilesX / 2}); a {ln}-cell runway from {st} at row {ry}");
                        return new HellBridgeTask(ln, hellRow, 0, headroom: 8, dirt: true, inHell: true);
                    }
                    Console.WriteLine($"[BossPilot] campaign: run side: {walk} walkable cells out of the fight door {rdx} toward {rdir}");
                }
                return WofRow.Task(p, s.Length > 0 && s.Length < 1000 ? s.Length : 160, hellRow);
            case "doll":
                return new DollTask(() => hellRow);
            case "desert_bottle":
                return new DesertBottleTask(s.X, s.Y);
            case "desert_loot":
                // count = the time budget in seconds, x = columns either side of the start (DesertLootTask).
                return new DesertLootTask(s.Count > 1 ? s.Count : 90, s.X ?? 250);
            case "chest_tour":
                // count = the time budget in seconds; tour = this world's stops (ChestTourTask).
                return new ChestTourTask(s.Tour.GetValueOrDefault(Main.ActiveWorldFileData.SeedText) ?? [], s.Count > 1 ? s.Count : 245, s.Label);
            case "fork_hellevator":
                // The hellevator as a KernelFork search (ForkRideTask); count = the time limit in seconds.
                ForkRideTask.Phased = job.Flags.GetValueOrDefault("ride_phased");
                return new ForkRideTask(s.MaxSeconds > 0 ? (int)s.MaxSeconds : 900);
            case "blast_envelope":
                // One stick at the shaft floor, the pilot on a grid of offsets at the blast (BlastEnvelopeTask).
                return new BlastEnvelopeTask();
            case "fork_test":
                // count = rollout ticks, x = timed rollouts, y = hotbar slot the policy uses (-1 none).
                return new ForkTestTask(s.Count > 1 ? s.Count : 180, s.X ?? 5, s.Y ?? -1, s.Mode is "shaft" or "rain", s.Mode == "rain");
            case "chest_price":
                // count = chests nearest the spawn, x = longest straight-line leg in seconds, y = blocks the planner may place.
                return new ChestPriceTask(s.Count > 1 ? s.Count : 60, s.X ?? 120, s.Y ?? 100);
            case "loot_audit":
                // A test, not a route step (LootAuditTask): x = columns either side of the bottle chest.
                return new LootAuditTask(s.X ?? 250);
            case "hell_house":
                // target: build | home | back | arm (HellHouseTask); built on the Wall of Flesh row's start when there is one.
                HellHouseTask.ShellFirst = job.Flags.GetValueOrDefault("house_shell");
                HellHouseTask.KitOnSurface = job.Flags.GetValueOrDefault("hell_kit_surface");
                HellHouseTask.BoxAtLanding = job.Flags.GetValueOrDefault("box_at_landing");
            HellHouseTask.RunwayCenter = job.Flags.GetValueOrDefault("runway_center");
            WofSiteTask.MaxDescent = job.Flags.GetValueOrDefault("descent_0") ? 0 : job.Flags.GetValueOrDefault("descent_10") ? 10 : job.Flags.GetValueOrDefault("descent_20") ? 20 : job.Flags.GetValueOrDefault("descent_30") ? 30 : 60;
                WofSiteTask.Roof = job.Flags.GetValueOrDefault("bridge_roof");
                WofSiteTask.MaxRise = job.Flags.GetValueOrDefault("bridge_rise") ? 25 : 3;
            HellBridgeTask.FastLay = job.Flags.GetValueOrDefault("fast_lay");
                return new HellHouseTask(s.Target ?? "build", () => hellRow ?? WofRow.Last);
            case "dungeon_loot":
                // The WR's dungeon run after Skeletron: Golden Keys from the wooden chests, the locked Gold Chests by priority.
                return new DungeonLootTask(s.Target);
            case "dungeon_bones":
                return new DungeonBonesTask(s.Count > 0 ? s.Count : 30, s.Row);
            case "loot":
                return new LootTask(lastFightAt ?? p.Center, s.Radius);
            case "take_tile":
                return new TakeTileTask(TileID.Search.TryGetId(s.Target, out int tileId) ? tileId : throw new ArgumentException($"unknown tile {s.Target}"), Item());
            case "souls":
                return new SoulTask(lastFightAt ?? p.Center, s.Radius > 0 ? s.Radius : 120);
            case "plants":
                return new PlantTask(Item(), s.Count);
            case "mow":
                return new PlantTask(Item(), s.Count, mow: true);
            case "orbs":
                return new OrbTask(s.Count > 0 ? s.Count : 3);
            case "sow":
                return new SowTask(Item(), s.Count > 0 ? s.Count : 30);
            case "dig":
                return new DigTask(Item(), s.Count);
            case "shop":
                return new ShopTask(NPCID.Search.TryGetId(s.Target, out int seller) ? seller : throw new ArgumentException($"unknown NPC {s.Target}"),
                    s.Items.ToDictionary(kv => Bag.Id(kv.Key), kv => kv.Value), s.Sell.Select(Bag.Id).ToHashSet());
            case "house":
                return new HouseTask(s.Count, s.Label, prison: job.Flags.GetValueOrDefault("house_prison"));
            // WrShopping.cs. jungle_accessories: max_seconds is the budget (the step ends itself 15 s short of it: a fight may hold the controls past the end),
            // count the most chests (1 = no limit), items the targets that end it early, row the deepest chest in rows under rockLayer (default 40), target "any": every biome (the money crawl), until "gate": stop at 80 silver carried + an explosive, "value:N": stop once coins + Purse.Sellable reach N silver.
            case "jungle_accessories":
                return new JungleAccessoriesTask(s.MaxSeconds - 15, s.Count > 1 ? s.Count : 99, s.Items.ToDictionary(kv => Bag.Id(kv.Key), kv => kv.Value), s.Row != 0 ? s.Row : 40, s.Target == "any", s.Until == "gate",
                    s.Until?.StartsWith("value:") == true ? long.Parse(s.Until[6..]) * 100 : 0);
            // buy_dynamite: count Dynamite (default 170; item: another of his wares, e.g. Grenade), sell what is named first ("auto": Purse.Junk); no explosive carried fails at once (no search: the jungle step's pots bring one).
            case "buy_dynamite":
                return new BuyDynamiteTask(s.Count > 1 ? s.Count : 170, s.Sell.Where(n => n != "auto").Select(Bag.Id).ToHashSet(), 0, s.Sell.Contains("auto"),
                    s.Item != null ? Bag.Id(s.Item) : ItemID.Dynamite);
            case "npcs":
                return new NpcWaitTask(s.Items.Keys.Select(n => NPCID.Search.TryGetId(n, out int id) ? id : throw new ArgumentException($"unknown NPC {n}")).ToArray());
            case "skybridge":
                if (s.Farm)
                {
                    if (bridge == null) throw new InvalidOperationException("no sky bridge to build a farm on");
                    return new SkyBridgeTask("any", 0, s.Half, 0, SkyBridgeTask.FarmOver(bridge, s.Row, 2 * s.Half)
                        ?? throw new InvalidOperationException("the sky over the bridge tower is blocked"));
                }
                if (s.Fresh && freshFor != s.Label)
                {
                    // A new bridge for this boss: forget the last one, once per run (retries and the route's
                    // later loops through here continue the one built).
                    bridge = null;
                    freshFor = s.Label;
                }
                return new SkyBridgeTask(s.Target ?? "evil", s.Rise, s.Half, s.Offset, bridge);
            case "hall":
                // target "cultist": the level floor beside the dungeon door (CultistArena).
                if (s.Target == "cultist")
                    return new HallTask(at: CultistSite(), half: CultistArena.Half);
                // target "pillar_<name>": the floor for that celestial pillar.
                if (s.Target?.StartsWith("pillar_") == true)
                    return new HallTask(at: PillarSite(s.Target), half: PillarArena.Half);
                return new HallTask();
            case "ritual":
                return new RitualTask(waitOnly: s.Target == "wait");
            case "temple_room":
                return new HallTask(temple: true);
            case "old_man":
                return new OldManTask();
            case "temple_walk":
                return new TempleWalkTask(s.Target == "out");
            case "temple_door":
                return new TempleDoorTask();
            case "power_cell":
                return new PowerCellTask();
            case "golem_altar":
                return new GolemAltarTask();
            case "bulb":
                return new BulbTask();
            case "clear" when s.Target?.StartsWith("pillar_") == true:
                // A window through whatever hides the pillar from its floor (PillarArena.Window).
                return new ClearTask(PillarArena.Window(PillarArena.Tower(s.Target), PillarSite(s.Target)));
            case "clear":
                // "tower": the cells over the sky bridge tower's top (blocks a farm tower left there wall the
                // rungs off from the row).
                if (bridge == null) throw new InvalidOperationException("no sky bridge");
                return new ClearTask(Enumerable.Range(1, 4).Select(k => new Point(bridge.TowerX, bridge.Row - k)).ToList());
            case "probe":
                return new ProbeTask(s.Items.Keys.ToList(), outDir);
            case "spawn_door_probe":
                return new SpawnDoorProbe();
            case "crystal_census":
                return new CrystalCensusTask(s.X ?? 0);
            case "dungeon_census":
                return new DungeonCensusTask();
            case "sand_reseal_test":
                // Harness only: the kernel test of the WR's sand reseal (SandResealTest; count = the shaft's height).
                return new SandResealTest(s.Count != 0 ? s.Count : 10);
            case "shaft_feed":
                return new ShaftFeedTask(s.Item != null ? Bag.Id(s.Item) : ItemID.Dynamite, s.Count > 1 ? s.Count : 240, (int)(s.X ?? 0));
            case "sk_pit":
                return new SkPitTask(s.Count > 1 ? s.Count : 14, s.Target == null ? 3 : s.Target == "brick" ? 1 : 2, s.Target is null or "brick" ? 0 : int.Parse(s.Target), s.Target == "brick");
            case "harness_kit":
                return new HarnessKitTask(s.Count, s.Target ?? "current");
            case "fill_pits":
                return new PitFillTask(s.Target == "liquid");
            case "door_arena":
                return new DoorArenaTask(s.Length > 0 && s.Length < 200 ? s.Length : 40);
            case "guard_bench":
                return new GuardBenchTask(s.Target ?? "hellbats", s.Mode ?? "wait", s.Count);
            case "dev_spawn_test":
                return new DevSpawnTest();
            default:
                throw new ArgumentException($"unknown segment type {s.Type}");
        }
    }

    private void EndSegment(string result)
    {
        Run r = cur;
        Player p = Main.LocalPlayer;
        Main.playerInventory = false;
        if (r.Exec is HellevatorTask && result == "success")
        {
            int pots = 0;
            for (int i = 0; i < 58; i++) if (p.inventory[i].healLife > 0 && p.inventory[i].potion) pots += p.inventory[i].stack;
            Console.WriteLine($"[BossPilot] campaign: at hell ({r.Spec.Label}): {pots} healing potions, life {p.statLife}/{p.statLifeMax2}");
            timeline.Add(new { at_hell = r.Spec.Label, potions = pots, life = p.statLifeMax2, game_seconds = Math.Round(ticks / 60.0, 1) });
        }
        if (r.Exec is ArenaTask arena && result == "success") arenaSite = arena.Site;
        if (r.Exec is HallTask hall && hall.Site.X >= 0) arenaSite = hall.Site;
        if (r.Exec is GolemAltarTask altar && altar.Site.X >= 0) arenaSite = altar.Site;
        if (r.Exec is SkyBridgeTask sky && !r.Spec.Farm)
        {
            bridge = sky.Plan;
            if (result == "success") arenaSite = sky.Site;
        }
        if (r.Exec is FightTask fought && fought.LastBossAt != null) lastFightAt = fought.LastBossAt;
        if (r.Exec is FightTask lost && result != "success" && lost.BossHp > 0.5f)
            hopeless[r.Spec.Boss + "|" + KitSignature(p)] = hopeless.GetValueOrDefault(r.Spec.Boss + "|" + KitSignature(p)) + 1;
        if (r.Exec is HellBridgeTask hb) hellRow = hb.Plan;
        if (r.Exec is WofSiteTask ws && ws.Plan != null) hellRow = ws.Plan;
        Dictionary<int, int> inv = Bag.Counts(p);
        var gained = new SortedDictionary<string, int>();
        var used = new SortedDictionary<string, int>();
        foreach (int type in inv.Keys.Union(r.Inv0.Keys))
        {
            int d = inv.GetValueOrDefault(type) - r.Inv0.GetValueOrDefault(type);
            if (d > 0) gained[Bag.Name(type)] = d;
            else if (d < 0) used[Bag.Name(type)] = -d;
        }
        var segCrafted = new List<object>();
        if (r.Exec is Step st)
            foreach ((int type, int stack, string station) in st.Crafted)
            {
                string n = Bag.Name(type);
                crafted[n] = crafted.GetValueOrDefault(n) + stack;
                segCrafted.Add(new { item = n, stack, station });
                craftLog.Add(new { segment = r.Spec.Label, item = n, stack, station, game_seconds = Math.Round(ticks / 60.0, 1) });
            }
        double secs = r.Ticks / 60.0;
        var row = new
        {
            index = segIndex,
            segment = r.Spec.Label,
            type = r.Spec.Type,
            attempt,
            result,
            start_s = Math.Round(r.Clock0, 1),
            seconds = Math.Round(secs, 1),
            start_time = r.Day0 ? "day" : "night",
            end_time = (Main.dayTime ? "day " : "night ") + (int)Main.time,
            deaths = r.Deaths,
            hits = r.Hits,
            damage_taken = r.Damage,
            life = $"{p.statLife}/{p.statLifeMax2}",
            // Coins carried at the segment's end, in copper (the Merchant moves in at 50 silver carried: wrn9 ended under it on every seed).
            purse = Purse.Copper(p),
            luck = Math.Round(p.luck, 3),
            defense = (int)p.statDefense,
            items_gained = gained,
            items_used = used,
            crafted = segCrafted,
            trashed = r.Trashed,
            equipped = r.Equipped,
            combat = r.Combat.Detail,
            detail = r.Exec.Detail,
            spawns = SpawnsEnabled,
            cheat_counters = CheatAudit.Total,
            editor_grants = r.Grants,
        };
        string line = JsonSerializer.Serialize(row);
        rows.WriteLine(line);
        Common.Recording.StateRecorder.Mark($"segment {r.Spec.Label} attempt {attempt} {result}");
        Console.WriteLine("[BossPilot] " + line);
        timeline.Add(new { index = segIndex, segment = r.Spec.Label, type = r.Spec.Type, attempt, result, start_s = row.start_s, seconds = row.seconds, deaths = r.Deaths, life = row.life });
        if (director != null)
            batchRows.Add(new { segment = r.Spec.Label, type = r.Spec.Type, attempt, result, seconds = row.seconds, deaths = r.Deaths, life = row.life, gained, used, detail = r.Exec.Detail });
        r.Trace?.Flush();
        WriteSummary(null);
    }

    /// <summary>
    /// A director-mode boundary: the batch ran out, failed or was interrupted. Reports and waits for the next
    /// command; plan queries are answered with another report at once. False when the campaign ends here.
    /// </summary>
    private bool Boundary(string reason)
    {
        Player p = Main.LocalPlayer;
        object plans = null;
        while (true)
        {
            DirectorCommand c = director.Exchange(Report(reason, plans, p));
            if (c == null)
            {
                Finish("director: no command (timeout)");
                return false;
            }
            if (c.Finish != null)
            {
                Finish(c.Finish);
                return false;
            }
            if (c.Plan.Count > 0 && c.Segments.Count == 0)
            {
                plans = Director.Plans(c.Plan, p);
                reason = "plan";
                continue;
            }
            if (c.Checkpoint) SaveCheckpoint(segIndex);
            batchStart = job.Segments.Count;
            job.Segments.AddRange(c.Segments);
            segIndex = batchStart;
            attempt = 0;
            batchRows.Clear();
            NoteRoute(batchStart);
            Bag.NoteRouteItems(c.Keep);
            director.StartBatch(c, ticks, deaths.Count);
            if (c.Segments.Count > 0) return true;
            reason = "empty batch";
        }
    }

    /// <summary>What the director sees: the batch's segments and deaths, the pilot, the bag, the world's state.</summary>
    private object Report(string reason, object plans, Player p)
    {
        int d0 = director.BatchDeaths0;
        return new
        {
            n = director.N + 1,
            reason,
            game_seconds = Math.Round(ticks / 60.0, 1),
            batch_game_seconds = Math.Round((ticks - director.BatchTicks0) / 60.0, 1),
            wall_seconds = Math.Round(WallSeconds, 1),
            director_wait_seconds = Math.Round(director.WaitSeconds, 1),
            goal = job.Goal,
            goal_defeated = Downed(job.Goal),
            batch = batchRows,
            deaths_batch = deaths.Skip(d0).ToList(),
            deaths_total = deaths.Count,
            player = new
            {
                life = p.statLife, life_max = p.statLifeMax2, defense = (int)p.statDefense,
                armor = p.armor.Take(3).Select(a => a.IsAir ? "" : Bag.Name(a.type)).ToArray(),
                accessories = p.armor.Skip(3).Take(7).Where(a => !a.IsAir).Select(a => Bag.Name(a.type)).ToArray(),
                hotbar = p.inventory.Take(10).Select(i => i.IsAir ? "" : $"{Bag.Name(i.type)} x{i.stack}").ToArray(),
                coins_copper = Bag.Counts(p).Where(kv => kv.Key is >= Terraria.ID.ItemID.CopperCoin and <= Terraria.ID.ItemID.PlatinumCoin)
                    .Sum(kv => (long)kv.Value * (long)Math.Pow(100, kv.Key - Terraria.ID.ItemID.CopperCoin)),
                tile = new[] { (int)(p.Center.X / 16), (int)(p.Center.Y / 16) },
                spawn = new[] { Main.spawnTileX, Main.spawnTileY },
                free_slots = Bag.FreeSlots(p),
            },
            inventory = Bag.Counts(p).OrderBy(kv => kv.Key).ToDictionary(kv => Bag.Name(kv.Key), kv => kv.Value),
            world = new
            {
                hardmode = Main.hardMode, day = Main.dayTime, time = (int)Main.time, blood_moon = Main.bloodMoon, eclipse = Main.eclipse,
                invasion = Main.invasionType, invasion_size = Main.invasionSize, downed = DownedFlags(),
                // A mech boss can come on its own at night before the first is beaten (a free summon).
                bosses = Main.npc.Where(n => n.active && n.boss).Select(n => NPCID.Search.TryGetName(n.type, out string nn) ? nn : n.type.ToString()).Distinct().ToArray(),
                bridge = bridge == null ? null : new { center = bridge.Center, row = bridge.Row, half = bridge.Half },
                seed = Main.ActiveWorldFileData.SeedText,
                town = DirectorView.Town(),
                landmarks = DirectorView.Landmarks(),
            },
            // Where the pilot could go next: unopened chests near it (no contents).
            chests = DirectorView.Chests(p),
            // A server restarted from a checkpoint (a reload) reports "start" again: the segment it resumed at, so the
            // director sends the rest of the interrupted batch rather than taking it as done.
            resumed_at = resumed?.SegmentName,
            plans,
            cheat_counters = CheatAudit.Total,
        };
    }

    private void Finish(string result)
    {
        finalResult = result;
        Done = true;
        CheatAudit.Armed = false;
        cur?.Trace?.Dispose();
        WriteSummary(result);
        rows?.Dispose();
        Console.WriteLine($"[BossPilot] campaign finished: {result} after {ticks / 60.0:F0} game s, {deaths.Count} deaths, cheat counters {CheatAudit.Total}");
        Current = null;
    }

    private void WriteSummary(string result)
    {
        Player p = Main.LocalPlayer;
        var summary = new
        {
            result = result ?? "running",
            goal = job.Goal,
            boss_defeated = Downed(job.Goal),
            game_seconds = Math.Round(ticks / 60.0, 1),
            wall_seconds = Math.Round(WallSeconds, 1),
            speedup = WallSeconds > 0 ? Math.Round(ticks / 60.0 / WallSeconds, 1) : 0,
            segments_done = segIndex,
            rescues,
            segments_total = job.Segments.Count,
            deaths = deaths.Count,
            death_log = deaths,
            timeline,
            crafted = crafted.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value),
            craft_log = craftLog,
            starting_items = startingItems,
            player = new
            {
                life_max = p.statLifeMax, life_crystals = p.ConsumedLifeCrystals, defense = (int)p.statDefense,
                armor = p.armor.Take(3 + 5).Where(a => !a.IsAir).Select(a => Bag.Name(a.type)).ToArray(),
                hotbar = p.inventory.Take(11).Select(i => i.IsAir ? "" : $"{Bag.Name(i.type)} x{i.stack}").ToArray(),
                inventory = Bag.Counts(p).OrderBy(kv => kv.Key).ToDictionary(kv => Bag.Name(kv.Key), kv => kv.Value),
            },
            world = new
            {
                difficulty = CampaignJob.NameOf(Main.GameMode), evil = EvilName, day = Main.dayTime, time = (int)Main.time, Main.hardMode,
                downed_eye = NPC.downedBoss1, seed = Main.ActiveWorldFileData?.SeedText, size = $"{Main.maxTilesX}x{Main.maxTilesY}",
                downed = DownedFlags(),
            },
            resumed_from_segment = resumed?.Segment,
            reloads = new
            {
                deaths_avoided = reloads.Count(r => !r.Fallback),
                ticks_lost = reloads.Sum(r => r.Lost),
                fallbacks = reloads.Count(r => r.Fallback),
                per_segment = reloads.Where(r => !r.Fallback).GroupBy(r => r.Segment).ToDictionary(g => g.Key, g => g.Count()),
                log = reloads,
            },
            cheat_audit = CheatAudit.Report(),
            luck = job.Luck,
            weapon_grants = editorGrants.Values.SelectMany(g => g).Where(g => g.weapon).Sum(g => g.n),
            editor_grants = new
            {
                total = editorGrants.Values.SelectMany(g => g).GroupBy(g => g.item).ToDictionary(g => g.Key, g => g.Sum(e => e.n)),
                by_step = editorGrants,
            },
        };
        File.WriteAllText(Path.Combine(outDir, "campaign.json"), JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>The world's progress flag for a boss (BossCatalog key).</summary>
    /// <summary>A boss fight's trace line: the boss (tiles, life fraction, in sight) and the pilot's shooting.</summary>
    private static object FightLine(Player p)
    {
        NPC b = Main.npc.Where(n => n.active && n.boss).OrderBy(n => n.Distance(p.Center)).FirstOrDefault();
        return new
        {
            bx = b == null ? 0 : Math.Round(b.Center.X / 16f, 1), by = b == null ? 0 : Math.Round(b.Center.Y / 16f, 1),
            life = b == null ? 0 : Math.Round(b.life / (double)b.lifeMax, 3),
            los = b != null && Collision.CanHitLine(p.Center, 1, 1, b.Center, 1, 1),
            shoot = p.itemAnimation > 0, item = p.HeldItem.Name, def = p.statDefense, buffs = p.buffType.Count(t => t > 0),
            mobs = Main.npc.Count(n => n.active && !n.friendly && !n.boss && n.lifeMax > 5 && n.Distance(p.Center) < 800),
        };
    }

    public static bool Downed(string boss) => boss switch
    {
        "king_slime" => NPC.downedSlimeKing,
        "eye_of_cthulhu" => NPC.downedBoss1,
        "eater_of_worlds" or "brain_of_cthulhu" or "evil_boss" => NPC.downedBoss2,
        "queen_bee" => NPC.downedQueenBee,
        "skeletron" => NPC.downedBoss3,
        "deerclops" => NPC.downedDeerclops,
        "wall_of_flesh" => Main.hardMode,
        "queen_slime" => NPC.downedQueenSlime,
        "twins" => NPC.downedMechBoss2,
        "destroyer" => NPC.downedMechBoss1,
        "skeletron_prime" => NPC.downedMechBoss3,
        "plantera" => NPC.downedPlantBoss,
        "golem" => NPC.downedGolemBoss,
        "duke_fishron" => NPC.downedFishron,
        "empress_of_light" => NPC.downedEmpressOfLight,
        "lunatic_cultist" => NPC.downedAncientCultist,
        "moon_lord" => NPC.downedMoonlord,
        _ => false,
    };

    private static readonly string[] Milestones =
        ["king_slime", "eye_of_cthulhu", "evil_boss", "queen_bee", "skeletron", "deerclops", "wall_of_flesh", "queen_slime", "twins",
         "destroyer", "skeletron_prime", "plantera", "golem", "duke_fishron", "empress_of_light", "lunatic_cultist", "moon_lord"];

    private static Dictionary<string, bool> DownedFlags() => Milestones.ToDictionary(b => b, Downed);

    // ---------------------------------------------------------------- checkpoints

    /// <summary>Saves the world and the player through the game's own save code, plus the campaign state.</summary>
    /// <summary>
    /// Saves a checkpoint. `kind`: "start" (before a segment, the reload's), "rolling" (mid-segment; its own slot "NNr",
    /// so a segment's start save stays what it says: cry_s* first measured a mid-descent save as "before the
    /// hellevator"), "end" (after a segment, the marked ones), "attempt" (after a failed attempt).
    /// </summary>
    private void SaveCheckpoint(int nextSegment, string kind = "end")
    {
        var sw = Stopwatch.StartNew();
        // Mid-row (a rolling save in w_row): the row being laid, so a reload goes on with it (its shaft, dug by then, no
        // longer passes the site search's solid-column test).
        if (kind == "rolling" && cur?.Exec is HellBridgeTask { Plan: not null } hb)
        {
            hellRow = hb.Plan;
            if (hb.HellRow) rowAtSave = hb.Laid;
        }
        string dir = Path.Combine(outDir, "checkpoints", $"{nextSegment:D2}{(kind == "rolling" ? "r" : "")}");
        try
        {
            Directory.CreateDirectory(dir);
            Terraria.IO.WorldFile.SaveWorld(false);
            foreach (string ext in new[] { ".wld", ".twld" })
            {
                string src = Path.ChangeExtension(Main.worldPathName, ext);
                if (File.Exists(src)) File.Copy(src, Path.Combine(dir, "world" + ext), true);
            }
            Common.Headless.HeadlessSim.SavePlayerNow();
            foreach (string ext in new[] { ".plr", ".tplr" })
            {
                string src = Path.Combine(Main.PlayerPath, "Pilot" + ext);
                if (File.Exists(src)) File.Copy(src, Path.Combine(dir, "Pilot" + ext), true);
            }
            var state = new
            {
                Segment = nextSegment,
                SegmentName = job.Segments.ElementAtOrDefault(nextSegment)?.Label,
                Kind = kind,
                Ticks = ticks,
                ArenaSite = new[] { arenaSite.X, arenaSite.Y },
                Bridge = bridge,
                Avoid = GatherTask.Avoid.Select(a => new[] { a.X, a.Y }).ToList(),
                Houses = HouseTask.Planned,
                HellRow = hellRow,
                HellRowSide = HellHouseTask.RowSide,
                LastFightAt = lastFightAt is Vector2 f ? new[] { f.X, f.Y } : null,
                Position = new[] { (int)(Main.LocalPlayer.Center.X / 16), (int)(Main.LocalPlayer.Bottom.Y / 16) - 1 },
                Timeline = timeline,
                Deaths = deaths,
                Crafted = crafted,
                StartingItems = startingItems,
                Reloads = reloads,
                Print = WorldPrint.Take(Main.LocalPlayer),
                Pilot = PilotState.Take(Main.LocalPlayer),
            };
            WorldPrint.Dump(Path.Combine(dir, "tiles.gz"));
            File.WriteAllText(Path.Combine(dir, "resume_state.json"), JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
            lastCheckpoint = dir;
            lastCheckpointTicks = ticks;
            Player sp = Main.LocalPlayer;
            Console.WriteLine($"[BossPilot] campaign: checkpoint {dir} ({kind} {job.Segments.ElementAtOrDefault(nextSegment)?.Label}, {sw.ElapsedMilliseconds} ms), spawn {sp.SpawnX},{sp.SpawnY} check {(sp.SpawnX >= 0 && Player.CheckSpawn(sp.SpawnX, sp.SpawnY))}, pilot {(int)(sp.Center.X / 16)},{(int)(sp.Center.Y / 16)}");
            timeline.Add(new { checkpoint = nextSegment, kind, ms = sw.ElapsedMilliseconds });
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[BossPilot] campaign: checkpoint failed: {e}");
        }
    }

    /// <summary>
    /// A loaded checkpoint must be the world and the pilot exactly as saved (the reload is a full restore of the .wld and
    /// the .plr): anything else counts in the cheat audit.
    /// </summary>
    private void CheckRestore(Player p)
    {
        if (resumed?.Print == null) return;
        var diff = WorldPrint.Take(p).Diff(resumed.Print);
        // Tiles by the checkpoint's dump, cell by cell: what the game's own load changes is not counted (Classify).
        // A run's own reload: the checkpoint it saved; a --resume: the dump staged beside resume_state.json (rsmoke_1 on
        // a Linux node: one column settled on load, counted as foreign with no dump to classify it).
        string tiles = Path.Combine(resumed.ReloadFrom ?? Path.Combine(outDir, ".."), "tiles.gz");
        int native = 0;
        if (File.Exists(tiles) && diff.RemoveAll(d => d.StartsWith("tiles:")) > 0)
        {
            var (foreign, nat, lines) = WorldPrint.Classify(tiles);
            native = nat;
            if (foreign > 0) diff.Add($"tiles: {foreign} cells differ");
            // The world's liquid totals (Classify passes over liquid-only changes, so they are the liquid check): the load
            // settles liquid everywhere ("Settling liquids"), so within 1% with no cell foreign is the load's own (f17_s47_2:
            // "liquid 0" off by 0.5% on a reload, every changed cell native); more stays a mismatch.
            if (foreign == 0)
                diff.RemoveAll(d => System.Text.RegularExpressions.Regex.Match(d, @"^liquid \d+: (\d+) vs (\d+)$") is { Success: true } m
                    && Math.Abs(long.Parse(m.Groups[1].Value) - long.Parse(m.Groups[2].Value)) <= Math.Max(long.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value)) / 100);
            Console.WriteLine("[BossPilot] campaign: restore tile diff:\n" + string.Join("\n", lines));
        }
        string verdict = diff.Count == 0 ? "exact" + (native > 0 ? $" (load settled {native} cells)" : "") : "MISMATCH: " + string.Join("; ", diff);
        Console.WriteLine($"[BossPilot] campaign: restore check {verdict}");
        timeline.Add(new { restore = verdict, from = resumed.ReloadFrom });
        // A print from before WorldPrint version 2 cannot be compared column by column: a note, not a mismatch.
        int real = diff.Count(l => !l.StartsWith("tiles: not compared"));
        if (real > 0) CheatAudit.Flag("reload restore mismatch", real);
        string probe = Path.Combine(outDir, "reload_probe.json");
        if (resumed.ReloadFrom != null && File.Exists(probe))
        {
            var cells = JsonSerializer.Deserialize<List<int[]>>(File.ReadAllText(probe));
            string Cell(int[] c) => $"{c[0]},{c[1]}: tile {(Main.tile[c[0], c[1]].HasTile ? Main.tile[c[0], c[1]].TileType : -1)} liquid {Main.tile[c[0], c[1]].LiquidAmount}";
            int items = Main.item.Count(i => i.active);
            if (File.Exists(Path.Combine(outDir, "probe_tiles.bin")))
                Console.WriteLine("[BossPilot] campaign: reload probe tile diff:\n" + string.Join("\n", WorldPrint.DiffDump(Path.Combine(outDir, "probe_tiles.bin"))));
            Console.WriteLine($"[BossPilot] campaign: reload probe after: {string.Join("; ", cells.Select(Cell))}; items on the ground {items}; dirt held {p.CountItem(ItemID.DirtBlock, 9999)}");
        }
    }

    /// <summary>
    /// The reload test (flag reload_probe): a checkpoint, then blocks placed, blocks dug, water poured, an item dropped and
    /// one added to the bag, then a reload of that checkpoint; the reloaded run's CheckRestore must find it exact.
    /// </summary>
    private void ReloadProbe(Player p)
    {
        SaveCheckpoint(segIndex, "start");
        WorldPrint.Dump(Path.Combine(outDir, "probe_tiles.bin"));
        int px = (int)(p.Center.X / 16), py = (int)(p.Center.Y / 16);
        var cells = new List<int[]>();
        for (int x = px - 30; x < px + 30 && cells.Count < 9; x++)
            for (int y = py - 15; y < py + 15 && cells.Count < 9; y++)
            {
                Tile t = Main.tile[x, y];
                int kind = cells.Count / 3;
                if (kind == 0 && !t.HasTile && t.LiquidAmount == 0 && WorldGen.PlaceTile(x, y, TileID.Dirt, true, true)) cells.Add([x, y]);
                else if (kind == 1 && t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType] && t.TileType != TileID.Dirt)
                {
                    WorldGen.KillTile(x, y, noItem: true);
                    if (!Main.tile[x, y].HasTile) cells.Add([x, y]);
                }
                else if (kind == 2 && !t.HasTile && t.LiquidAmount == 0)
                {
                    t.LiquidType = LiquidID.Water;
                    t.LiquidAmount = 255;
                    cells.Add([x, y]);
                }
            }
        Item.NewItem(new Terraria.DataStructures.EntitySource_Misc("probe"), p.Center, Vector2.Zero, ItemID.Wood, 50);
        p.QuickSpawnItem(new Terraria.DataStructures.EntitySource_Misc("probe"), ItemID.DirtBlock, 77);
        File.WriteAllText(Path.Combine(outDir, "reload_probe.json"), JsonSerializer.Serialize(cells));
        string Cell(int[] c) => $"{c[0]},{c[1]}: tile {(Main.tile[c[0], c[1]].HasTile ? Main.tile[c[0], c[1]].TileType : -1)} liquid {Main.tile[c[0], c[1]].LiquidAmount}";
        Console.WriteLine($"[BossPilot] campaign: reload probe before: {string.Join("; ", cells.Select(Cell))}; items on the ground {Main.item.Count(i => i.active)}; dirt held {p.CountItem(ItemID.DirtBlock, 9999)}");
        var diff = WorldPrint.Take(p).Diff(JsonSerializer.Deserialize<ResumeState>(File.ReadAllText(Path.Combine(lastCheckpoint, "resume_state.json"))).Print);
        Console.WriteLine($"[BossPilot] campaign: reload probe changes vs the checkpoint: {string.Join("; ", diff)}");
        File.WriteAllText(Path.Combine(outDir, "reload_request.json"), JsonSerializer.Serialize(new { checkpoint = lastCheckpoint, ticks = ticks + ReloadCost, reloads }));
        Finish("reload");
    }

    private sealed class FailedStep(string why) : TaskExec
    {
        public override void Start(Player p) => Result = why;
        public override void Control(Player p) { }
    }
}
