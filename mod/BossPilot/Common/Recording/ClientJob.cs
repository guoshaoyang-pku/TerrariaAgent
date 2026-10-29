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
/// with the same JobRunner as the headless servers (results.jsonl in BOSSPILOT_OUT), keeps
/// simulating while its window is unfocused, and quits when the job is done. FightRecorder films
/// each fight when BOSSPILOT_VIDEO_DIR is set. Launched by scripts/record_fights.py.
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
    private static log4net.ILog log;
    private static string windowMode;
    private static bool windowPlaced;

    // Game.IsActive has an internal setter; the backing field is set without firing OnActivated.
    private static readonly FieldInfo isActiveField =
        typeof(Game).GetField("INTERNAL_isActive", BindingFlags.Instance | BindingFlags.NonPublic);

    private static string JobPath => Main.dedServ ? null : Environment.GetEnvironmentVariable("BOSSPILOT_JOB");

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
        // Singleplayer pauses whenever the window is unfocused (Main.DoUpdate: !hasFocus -> gamePaused,
        // return), and a recording client normally sits behind other windows.
        On_Main.DoUpdate += KeepActive;
        // Autosave stalls a frame mid-fight and would write over the template world copy.
        On_WorldGen.saveAndPlay += orig => { };
        On_WorldGen.saveToonWhilePlaying += orig => { };
        if (OperatingSystem.IsMacOS()) DisableAppNap();
        Active = true;
    }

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
    }

    private static void KeepActive(On_Main.orig_DoUpdate orig, Main self, ref GameTime gameTime)
    {
        if (!self.IsActive) isActiveField?.SetValue(self, true);
        self.InactiveSleepTime = TimeSpan.Zero;
        orig(self, ref gameTime);
        if (!windowPlaced && !Main.gameMenu) OnWorldEntered();
    }

    /// <summary>Applies BOSSPILOT_WINDOW once the world is entered and clears the view for filming.</summary>
    private static void OnWorldEntered()
    {
        windowPlaced = true;
        // The minimap covers a quarter of a 1280x720 frame, often right where the boss is.
        Main.mapStyle = 0;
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
            if (Main.LocalPlayer is { active: true, dead: false }) job.Begin();
            return;
        }
        TrialRunner t = TrialRunner.Instance;
        if (t.Current == TrialRunner.Phase.Fighting && !FightRecorder.Recording)
            FightRecorder.Begin(t.Scenario.Name);
        else if (t.Current == TrialRunner.Phase.Finished && FightRecorder.Recording)
            FightRecorder.End(t.FightTicks, t.Result);
        job.AfterTick();
        if (job.Done)
        {
            File.WriteAllText(Path.Combine(OutDir, "client_done"),
                $"unfocused_ticks={UnfocusedTicks} minimized_ticks={MinimizedTicks} hidden_ticks={HiddenTicks}\n");
            Main.instance.Exit();
        }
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
}
