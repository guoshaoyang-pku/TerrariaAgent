using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using BossPilot.Common.Headless;

namespace BossPilot.Common.Recording;

/// <summary>
/// Windowed counterpart of HeadlessSim, for filming fights. A GUI client started with
/// BOSSPILOT_JOB set enters BOSSPILOT_WORLD from the main menu (via MenuBootstrap), runs the job
/// with the same JobRunner as the headless servers (boss scenarios or an explore job; results.jsonl
/// in BOSSPILOT_OUT), keeps simulating while its window is unfocused, and quits when the job is
/// done. FightRecorder films each fight or exploration task when BOSSPILOT_VIDEO_DIR is set.
/// A campaign job is filmed whole, from its checkpoint to its end, as one video: with
/// BOSSPILOT_VIDEO_STRIDE=N the client runs N ticks per drawn frame with no 60 Hz cap, and a "wait"
/// segment BOSSPILOT_VIDEO_IDLE ticks per drawn frame (default 120), so a video frame is one drawn
/// frame and long waits compress. BOSSPILOT_VIDEO_TAG is drawn in the bottom corner with the segment.
/// BOSSPILOT_VIDEO_STOP_AT=<segment> and BOSSPILOT_VIDEO_MAX_TICKS=<n> end the job, and with it the video.
/// Launched by scripts/record_fights.py and scripts/film_route.py.
/// </summary>
public sealed class ClientJob : ModSystem
{
    public static bool Active { get; private set; }
    public static string OutDir { get; private set; }
    /// <summary>World file this client enters from the main menu.</summary>
    public static string WorldPath { get; private set; }
    /// <summary>Game ticks (in world) that ran while the window had no input focus / was minimized / was hidden.</summary>
    public static long UnfocusedTicks { get; private set; }
    public static long MinimizedTicks { get; private set; }
    public static long HiddenTicks { get; private set; }

    private static JobRunner job;
    private static Explore.ExploreRunner explore;
    private static int exploreFilmed;
    private static Campaign.CampaignRunner campaign;
    private static int campaignTicks;
    private static string videoTag;
    /// <summary>Ticks per drawn frame on a filmed campaign (0: one update per Game.Tick, as on any other job).</summary>
    public static int Stride { get; private set; }
    private static int idleStride = 120;
    private static string stopAt;
    private static int maxTicks = int.MaxValue;
    private static log4net.ILog log;
    private static string windowMode;
    private static bool windowPlaced;

    // Game.IsActive has an internal setter; the backing field is set without firing OnActivated.
    private static readonly FieldInfo isActiveField =
        typeof(Game).GetField("INTERNAL_isActive", BindingFlags.Instance | BindingFlags.NonPublic);

    private static string JobPath => Main.dedServ ? null : Environment.GetEnvironmentVariable("BOSSPILOT_JOB");

    /// <summary>Character file to enter the world with (a resumed campaign), else null for a new one.</summary>
    public static string PlayerFile => job?.PlayerFile;

    public override void Load()
    {
        string jobPath = JobPath;
        if (string.IsNullOrEmpty(jobPath)) return;
        OutDir = Environment.GetEnvironmentVariable("BOSSPILOT_OUT") ?? Path.GetDirectoryName(jobPath);
        WorldPath = Environment.GetEnvironmentVariable("BOSSPILOT_WORLD") ?? Path.Combine(Main.WorldPath, "arena.wld");
        // normal | minimized | hidden: what happens to the window once the game is up.
        windowMode = Environment.GetEnvironmentVariable("BOSSPILOT_WINDOW") ?? "normal";
        Directory.CreateDirectory(OutDir);
        log = Mod.Logger;
        if (isActiveField == null) log.Warn("[BossPilot] client job: FNA Game.INTERNAL_isActive not found; an unfocused window will pause the game");
        HeadlessSim.SuppressErrorDialogs();
        if (HeadlessSim.JobKind(jobPath) == "campaign") Campaign.CheatAudit.Install(Mod);
        videoTag = Environment.GetEnvironmentVariable("BOSSPILOT_VIDEO_TAG");
        marksOn = Environment.GetEnvironmentVariable("BOSSPILOT_VIDEO_MARKS") == "1";
        if (int.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_VIDEO_STRIDE"), out int stride)) Stride = stride;
        if (int.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_VIDEO_IDLE"), out int idle)) idleStride = idle;
        stopAt = Environment.GetEnvironmentVariable("BOSSPILOT_VIDEO_STOP_AT");
        if (int.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_VIDEO_MAX_TICKS"), out int limit)) maxTicks = limit;
        // Singleplayer pauses whenever the window is unfocused (Main.DoUpdate: !hasFocus -> gamePaused,
        // return), and a recording client normally sits behind other windows.
        On_Main.DoUpdate += KeepActive;
        // Autosave stalls a frame mid-fight and would write over the template world copy.
        On_WorldGen.saveAndPlay += orig => { };
        On_WorldGen.saveToonWhilePlaying += orig => { };
        if (OperatingSystem.IsMacOS()) DisableAppNap();
        Active = true;
    }

    private static bool marksOn;
    private static StreamWriter marks;
    private static int marksWritten;

    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector, string utf8);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector, ulong options, IntPtr reason);
    private static IntPtr appNapActivity;

    /// <summary>
    /// macOS naps a process whose windows are all hidden or minimized (timers coalesced, fewer frames),
    /// which slows a recording to well under real time. An NSProcessInfo activity opts out.
    /// </summary>
    private static void DisableAppNap()
    {
        const ulong UserInitiated = 0x00FFFFFF, LatencyCritical = 0xFF00000000;
        IntPtr info = Send(objc_getClass("NSProcessInfo"), sel_registerName("processInfo"));
        IntPtr reason = Send(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), "BossPilot fight recording");
        appNapActivity = Send(Send(info, sel_registerName("beginActivityWithOptions:reason:"), UserInitiated | LatencyCritical, reason),
            sel_registerName("retain"));
        log.Info($"[BossPilot] client job: App Nap disabled (activity {appNapActivity})");
    }

    public override void PostSetupContent()
    {
        if (Active) job = JobRunner.Load(JobPath, OutDir);
    }

    public override void Unload()
    {
        Active = false;
        job = null;
        explore = null;
        exploreFilmed = 0;
        campaign = null;
        campaignTicks = 0;
    }

    private static void KeepActive(On_Main.orig_DoUpdate orig, Main self, ref GameTime gameTime)
    {
        if (!self.IsActive) isActiveField?.SetValue(self, true);
        self.InactiveSleepTime = TimeSpan.Zero;
        orig(self, ref gameTime);
        if (!windowPlaced && !Main.gameMenu) OnWorldEntered();
        if (campaign == null || Stride <= 0) return;
        // The ticks of this frame that are not drawn. What a draw would have done for them is what the headless
        // server does by hand: the camera (aiming, on-screen checks) and the zone flags (the lighting scan).
        for (int n = (campaign.SegmentType == "wait" ? idleStride : Stride) - 1; n > 0 && !job.Done; n--)
        {
            Main.screenPosition = Main.LocalPlayer.Center - new Vector2(Main.screenWidth, Main.screenHeight) / 2f;
            if (campaignTicks % 4 == 0) Main.LocalPlayer.ForceUpdateBiomes();
            orig(self, ref gameTime);
        }
    }

    /// <summary>Applies BOSSPILOT_WINDOW once the world is entered and clears the view for filming.</summary>
    private static void OnWorldEntered()
    {
        windowPlaced = true;
        // The minimap covers a quarter of a 1280x720 frame, often right where the boss is.
        Main.mapStyle = 0;
        Main.superFast = Stride > 0; // the game's own switch: no 60 Hz gate in DoUpdate, no vsync, every update drawn
        IntPtr handle = Main.instance.Window.Handle;
        if (windowMode == "minimized") SDL2.SDL.SDL_MinimizeWindow(handle);
        else if (windowMode == "hidden") SDL2.SDL.SDL_HideWindow(handle);
        log.Info($"[BossPilot] client job: window {windowMode}");
    }

    public override void PostUpdateEverything()
    {
        if (job == null || job.Done) return;
        // FNA only clears IsActive on a focus-lost event, and a window that never had focus sends none.
        var flags = (SDL2.SDL.SDL_WindowFlags)SDL2.SDL.SDL_GetWindowFlags(Main.instance.Window.Handle);
        if (!flags.HasFlag(SDL2.SDL.SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS)) UnfocusedTicks++;
        if (flags.HasFlag(SDL2.SDL.SDL_WindowFlags.SDL_WINDOW_MINIMIZED)) MinimizedTicks++;
        if (flags.HasFlag(SDL2.SDL.SDL_WindowFlags.SDL_WINDOW_HIDDEN)) HiddenTicks++;
        if (!job.Started)
        {
            // A GUI world entry spawns the player a few ticks after the world loads.
            if (Main.LocalPlayer is not { active: true, dead: false }) return;
            job.Begin();
            explore = Explore.ExploreRunner.Current;
            if (explore != null) FilmExplore();
            campaign = Campaign.CampaignRunner.Current;
            if (campaign != null) FightRecorder.Begin("campaign", () => campaignTicks, 0);
            if (job.Done) Quit();
            return;
        }
        if (campaign != null)
        {
            campaignTicks++;
            job.AfterTick();
            if (!job.Done && campaign.SegmentLabel == stopAt) job.Fail("film: reached " + stopAt);
            else if (!job.Done && campaignTicks >= maxTicks) job.Fail("film: tick limit");
            if (job.Done) FightRecorder.End(campaignTicks, "done");
        }
        else if (explore == null)
        {
            TrialRunner t = TrialRunner.Instance;
            if (t.Current == TrialRunner.Phase.Fighting && !FightRecorder.Recording)
            {
                // A Moon Lord kill earlier on this client rolls the credits over the next fights (drawing
                // and music only).
                Terraria.GameContent.Events.CreditsRollEvent.Reset();
                FightRecorder.Begin(t.Scenario.Name, () => TrialRunner.Instance.FightTicks, ResultRows());
            }
            else if (t.Current == TrialRunner.Phase.Finished && FightRecorder.Recording)
                FightRecorder.End(t.FightTicks, t.Result);
            job.AfterTick();
        }
        else
        {
            job.AfterTick();
            FilmExplore();
        }
        if (job.Done) Quit();
    }

    private static void Quit()
    {
        marks?.Dispose();
        File.WriteAllText(Path.Combine(OutDir, "client_done"),
            $"unfocused_ticks={UnfocusedTicks} minimized_ticks={MinimizedTicks} hidden_ticks={HiddenTicks}\n");
        Main.instance.Exit();
    }

    /// <summary>The filmed campaign's segment and clock, over the picture (the video's only caption).</summary>
    public override void PostDrawInterface(Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch)
    {
        if (campaign == null || !FightRecorder.Recording || campaign.SegmentLabel == null) return;
        if (marksOn)
        {
            // The run clock and step of every frame: film_route.py cuts and captions the video from these afterwards.
            marks ??= new StreamWriter(Path.ChangeExtension(FightRecorder.VideoPath, ".marks"));
            marks.WriteLine($"{campaign.Ticks}\t{campaign.SegmentLabel}\t{campaign.SegmentType}");
            if (++marksWritten % 30 == 0) marks.Flush();
            return;
        }
        long s = campaign.Ticks / 60;
        string speed = campaign.SegmentType == "wait" && Stride > 0 ? $"  time-lapse x{idleStride / Stride}" : "";
        Utils.DrawBorderString(spriteBatch, $"{videoTag}  {campaign.SegmentLabel}  {s / 3600}:{s / 60 % 60:D2}:{s % 60:D2}{speed}",
            new Vector2(12, Main.screenHeight - 30), Color.White, 0.9f);
    }

    /// <summary>One video per exploration task: a task ends and the next starts within one AfterTick.</summary>
    private static void FilmExplore()
    {
        if (FightRecorder.Recording && explore.TasksFinished > exploreFilmed)
        {
            exploreFilmed = explore.TasksFinished;
            FightRecorder.End(explore.LastTask.Ticks, explore.LastTask.Result);
        }
        if (!FightRecorder.Recording && explore.TaskLabel != null && !explore.Done)
            FightRecorder.Begin(explore.TaskLabel, () => explore.TaskTicks, ResultRows());
    }

    /// <summary>Rows in results.jsonl so far: the next row is the one the run being filmed will write.</summary>
    private static int ResultRows()
    {
        string path = Path.Combine(OutDir, "results.jsonl");
        return File.Exists(path) ? File.ReadAllLines(path).Length : 0;
    }
}

/// <summary>
/// Keeps the drawn UI out of the pilot's input on a client job. Plans aim by moving the cursor; over
/// the hotbar, hearts or buff icons the UI sets mouseInterface, Player.Update turns that into
/// delayUseItem, and delayUseItem only clears on a tick without use, which a held auto weapon never
/// has. A headless server draws no UI, so this matches its input.
/// </summary>
public sealed class ClientJobPlayer : ModPlayer
{
    public override void PreUpdate()
    {
        if (!ClientJob.Active || Player.whoAmI != Main.myPlayer) return;
        Player.mouseInterface = false;
        Player.delayUseItem = false;
    }

    public override void OnHurt(Player.HurtInfo info)
    {
        if (!FightRecorder.Recording || Player.whoAmI != Main.myPlayer) return;
        var src = info.DamageSource;
        string what = src.SourceNPCIndex >= 0 ? Lang.GetNPCNameValue(Main.npc[src.SourceNPCIndex].type)
            : src.SourceProjectileType > 0 ? Terraria.ID.ProjectileID.Search.GetName(src.SourceProjectileType)
            : src.SourceOtherIndex == 0 ? "fall" : $"other {src.SourceOtherIndex}"; // PlayerDeathReason.ByOther index
        FightRecorder.NoteHurt(info.Damage, what);
    }
}
