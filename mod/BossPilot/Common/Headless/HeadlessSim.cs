using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.IO;
using Terraria.ModLoader;

namespace BossPilot.Common.Headless;

/// <summary>
/// Windowless trial host. On a dedicated server started with BOSSPILOT_JOB set,
/// the server loop's per-iteration callback drives Main.Update itself with
/// singleplayer semantics (netMode 0, myPlayer 0; dedServ stays true, so
/// nothing renders or plays sound) and no 60 Hz cap. Each server process is an
/// independent kernel: run one per core with scripts/run_trials.py.
/// </summary>
public sealed class HeadlessSim : ModSystem
{
    public static bool Active { get; private set; }
    public static string OutDir { get; private set; }
    public static long Ticks { get; private set; }

    // Wall-clock slice per server-loop iteration; keeps the hang watchdog fed.
    private const int SliceMs = 50;

    private static Action<GameTime> update;
    private static JobRunner job;
    private static StreamWriter exceptionLog;
    private static readonly HashSet<string> seenExceptions = [];
    private static readonly Dictionary<string, int> exceptionCounts = [];

    private static string JobPath => Main.dedServ ? Environment.GetEnvironmentVariable("BOSSPILOT_JOB") : null;

    /// <summary>
    /// BOSSPILOT_WORLD_EVIL (crimson / corruption) forces the template world's evil: worldgen reads
    /// WorldGen.WorldGenParam_Evil in a pass after this hook (the server CLI has no option for it).
    /// </summary>
    public override void PreWorldGen()
    {
        string evil = Environment.GetEnvironmentVariable("BOSSPILOT_WORLD_EVIL");
        if (evil == "crimson") WorldGen.WorldGenParam_Evil = 1;
        else if (evil == "corruption") WorldGen.WorldGenParam_Evil = 0;
    }

    /// <summary>
    /// BOSSPILOT_WORLD_SIZE=WxH (tiles): the size of an -autocreate world, in place of the CLI's three (4200x1200, ...).
    /// Set at the last moment before the game reads it: the CLI's -autocreate wrote Main.maxTilesX/Y before mods loaded,
    /// and WorldFile.LoadWorld's autocreate branch (world file absent) then runs WorldGen.clearWorld (sizes
    /// Main.sectionManager and, through setWorldSize, bottomWorld/rightWorld/maxSections) and GenerateWorld (sizes its
    /// own arrays before the PreWorldGen hook, which is therefore too late). A world that exists keeps its file's size.
    /// The tile map needs nothing: tModLoader allocates it once at 8401x2401.
    /// Measured floor of the game's generator (size sweeps on the cluster, 2026-11-15): width 2050 (below, the Reset pass has no
    /// room for the dungeon between the beach and 20% of the width and throws) and height 780 (at 770 the Micro Biomes
    /// pass throws on 15 of 24 seeds, at 600 and less passes throw or never end); 2100x800 made 64 of 64 seeds.
    /// </summary>
    private static void LoadWorldSized(On_WorldFile.orig_LoadWorld orig, bool loadFromCloud)
    {
        string size = Environment.GetEnvironmentVariable("BOSSPILOT_WORLD_SIZE");
        bool create = Main.autoGen && !File.Exists(Main.worldPathName);
        if (create && !string.IsNullOrEmpty(size))
        {
            string[] wh = size.Split('x');
            if (wh.Length == 2 && int.TryParse(wh[0], out int w) && int.TryParse(wh[1], out int h) && w >= 200 && h >= 200 && w < Main.tile.Width && h < Main.tile.Height)
            {
                Main.maxTilesX = w;
                Main.maxTilesY = h;
            }
            else Console.WriteLine($"[BossPilot] BOSSPILOT_WORLD_SIZE={size} ignored (want WxH, 200..{Main.tile.Width - 1} x 200..{Main.tile.Height - 1})");
        }
        var sw = Stopwatch.StartNew();
        orig(loadFromCloud);
        Console.WriteLine($"[BossPilot] world {(create ? "created and loaded" : "loaded")}: {Main.maxTilesX}x{Main.maxTilesY} in {sw.Elapsed.TotalSeconds:0.00} s");
    }

    public override void Load()
    {
        if (string.IsNullOrEmpty(JobPath)) return;
        On_WorldFile.LoadWorld += LoadWorldSized;
        // Campaign jobs: count every harness shortcut from the first tick (Campaign.CheatAudit).
        if (JobKind() == "campaign") Campaign.CheatAudit.Install(Mod);
        // tML shows fatal errors in a native Cocoa dialog even on a dedicated server, which pops
        // over the desktop and blocks the process until clicked. Keep them on the console.
        MethodInfo box = typeof(Main).Assembly.GetType("Terraria.ModLoader.Engine.ErrorReporting")
            .GetMethod("MessageBoxShow", BindingFlags.Static | BindingFlags.NonPublic);
        MonoModHooks.Add(box, (Action<Action<string, bool>, string, bool>)((orig, message, fatal) =>
            Console.Error.WriteLine($"[BossPilot] suppressed {(fatal ? "fatal " : "")}error dialog: {message}")));

        // The server's net thread deactivates every player slot without a connected client, which
        // would remove the pilot (and make bosses despawn). Headless servers never have clients.
        On_Netplay.UpdateConnectedClients += orig => { };

        // Client-only visuals that netMode 0 now reaches but a server never loaded (sky, screen shaders).
        On_Player.ManageSpecialBiomeVisuals += (orig, self, biomeName, inZone, source) => { };
        On_Cloud.UpdateClouds += orig => { };    // reads cloud textures
        On_Cloud.addCloud += orig => { };
        Terraria.GameContent.On_ChromaHotkeyPainter.Update += (orig, self) => { };
        Terraria.On_Gore.Update += (orig, self) => { };
        // Damage numbers measure fonts; a throw here aborts Player.Hurt before life loss and immunity.
        // 100 = "no slot", what a server returns.
        Terraria.On_CombatText.NewText_Rectangle_Color_string_bool_bool += (orig, location, color, text, dramatic, dot) => 100;
        // Singleplayer saves the character on death/autosave from a thread-pool thread; the pilot has no
        // file, so the throw there is unhandled and aborts the process. Headless runs never persist.
        On_Player.SavePlayer += (orig, file, skipMapSave) =>
        {
            if (allowPlayerSave) orig(file, skipMapSave);
        };
        On_WorldGen.saveToonWhilePlaying += orig => { };
        On_WorldGen.saveAndPlay += orig => { };
        // A failed player save calls SaveAndQuit, which saves again from a thread-pool thread and quits to the
        // (absent) menu; headless runs end through the job runner instead.
        On_WorldGen.SaveAndQuit += (orig, callback) => { };
        // Completion pops a UI toast; the conditions themselves are registered in EnterAsLocalPlayer.
        Terraria.Achievements.On_AchievementManager.AchievementCompleted += (orig, self, achievement) => { };
    }

    public override void PostSetupContent()
    {
        string jobPath = JobPath;
        if (string.IsNullOrEmpty(jobPath)) return;

        OutDir = Environment.GetEnvironmentVariable("BOSSPILOT_OUT") ?? Path.GetDirectoryName(jobPath);
        Directory.CreateDirectory(OutDir);
        job = JobRunner.Load(jobPath, OutDir);
        MethodInfo m = typeof(Main).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(GameTime)]);
        update = m.CreateDelegate<Action<GameTime>>(Main.instance);

        // Main.Update swallows exceptions, which would silently truncate ticks; log each new site once.
        exceptionLog = new StreamWriter(Path.Combine(OutDir, "exceptions.log")) { AutoFlush = true };
        AppDomain.CurrentDomain.FirstChanceException += LogException;
        Main.OnTickForThirdPartySoftwareOnly += Pump;
        Active = true;
    }

    public override void Unload()
    {
        if (!Active) return;
        Main.OnTickForThirdPartySoftwareOnly -= Pump;
        AppDomain.CurrentDomain.FirstChanceException -= LogException;
        exceptionLog?.Dispose();
        Active = false;
        update = null;
        job = null;
    }

    private static void Pump()
    {
        if (job.Done) return;
        try
        {
            if (!job.Started)
            {
                EnterAsLocalPlayer();
                job.Begin();
            }

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < SliceMs && !job.Done)
            {
                // A client's camera follows its player; aiming and on-screen checks rely on it.
                Main.screenPosition = Main.LocalPlayer.Center - new Vector2(Main.screenWidth, Main.screenHeight) / 2f;
                // Player.Update reads input and calls ModPlayer.SetControls only while focused.
                Main.hasFocus = true;
                // Zone flags (jungle, corruption, snow...) come from SceneMetrics, which only the client's
                // lighting engine rescans (every 4 frames, LightingEngine ExportMetrics). Without it biome
                // bosses enrage or despawn.
                if (Main.GameUpdateCount % 4 == 0) Main.LocalPlayer.ForceUpdateBiomes();
                update(new GameTime());
                Ticks++;
                job.AfterTick();
                // Rollouts asked for during this tick run here, between ticks (KernelFork).
                KernelFork.RunPending();
            }
        }
        catch (Exception e)
        {
            // An exception escaping this callback would crash the whole server; record it and exit instead.
            Console.Error.WriteLine($"[BossPilot] harness crash: {e}");
            job.Fail(e.GetType().Name + ": " + e.Message);
        }
        if (job.Done)
        {
            lock (seenExceptions)
                File.WriteAllText(Path.Combine(OutDir, "exception_counts.json"),
                    System.Text.Json.JsonSerializer.Serialize(exceptionCounts, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            Netplay.SaveOnServerExit = false;
            Netplay.Disconnect = true;
        }
    }

    /// <summary>One game tick exactly as Pump runs it, for a KernelFork rollout (no job hooks, no tick count).</summary>
    internal static void Step()
    {
        Main.screenPosition = Main.LocalPlayer.Center - new Vector2(Main.screenWidth, Main.screenHeight) / 2f;
        Main.hasFocus = true;
        if (Main.GameUpdateCount % 4 == 0) Main.LocalPlayer.ForceUpdateBiomes();
        update(new GameTime());
    }

    private static void EnterAsLocalPlayer()
    {
        Main.netMode = 0;
        Main.myPlayer = 0;
        // Servers never create a lighting engine, but with netMode 0 every AddLight/Clear reaches it.
        // Legacy mode: AddLight is screen-bounded and capped at 2000, so it cannot grow without draws.
        Lighting.Initialize();
        Lighting.Mode = Terraria.Graphics.Light.LightMode.Retro;
        // The camera reads the view matrices; a viewport override keeps them off the (null) GraphicsDevice.
        var viewport = new Microsoft.Xna.Framework.Graphics.Viewport(0, 0, Main.screenWidth, Main.screenHeight);
        Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        Main.GameViewMatrix.SetViewportOverride(viewport);
        Main.BackgroundViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        Main.BackgroundViewMatrix.SetViewportOverride(viewport);
        NullEffects.Register();
        // Blizzards (rain over snow) set the volume of the looping storm sound, which a server never plays
        // (SoundEngine.GetActiveSound returns null): Player.UpdateBiomes catches the NRE and sets this flag
        // itself; start with it set so a blizzard throws nothing.
        typeof(Player).GetField("disabledBlizzardSound", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, true);
        // Last statement of Main.DoUpdate when netMode != 2 (RGB keyboard); its Update is a no-op hook below.
        Main.ChromaPainter = new Terraria.GameContent.ChromaHotkeyPainter();
        // Pickup popups measure fonts; a throw there aborts the rest of Player.Update (incl. ItemCheck).
        Main.showItemText = false;
        // AchievementsHelper dereferences Main.Achievements unguarded (running, mining, kills...);
        // the initializer only registers conditions when netMode != 2, which now holds.
        typeof(Main).GetField("_achievements", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(Main.instance, new Terraria.Achievements.AchievementManager());
        Terraria.Initializers.AchievementInitializer.Load();
        string resume = job.PlayerFile;
        PlayerFileData data = resume != null ? Player.GetFileData(resume, false) : null;
        if (data == null)
        {
            data = new PlayerFileData(Path.Combine(Main.PlayerPath, "Pilot.plr"), false)
            {
                Name = "Pilot",
                // Written into the .plr header by Player.SavePlayer (campaign checkpoints).
                Metadata = FileMetadata.FromCurrentSettings(FileType.Player),
                // Normally set when a player file is loaded; Spawn reads it for journey-power state.
                Player = new Player { name = "Pilot", savedPerPlayerFieldsThatArentInThePlayerClass = new() },
            };
        }
        data.SetAsActive();
        Player p = Main.LocalPlayer;
        p.whoAmI = 0;
        p.active = true;
        p.Spawn(PlayerSpawnContext.SpawningIntoWorld);
        // A loaded pilot's stored spawn points (Player.spN/spI/spX/spY, one per world) and where it came in.
        if (resume != null)
        {
            var sps = Enumerable.Range(0, 200).TakeWhile(i => p.spN[i] != null).Select(i => $"{p.spN[i]}#{p.spI[i]}@{p.spX[i]},{p.spY[i]}");
            Console.WriteLine($"[BossPilot] entered: world {Main.worldName}#{Main.worldID}, stored spawns [{string.Join("; ", sps)}], SpawnX/Y {p.SpawnX},{p.SpawnY}"
                + $" (CheckSpawn {(p.SpawnX >= 0 && Player.CheckSpawn(p.SpawnX, p.SpawnY))}), at {(int)(p.Center.X / 16)},{(int)(p.Center.Y / 16)}");
        }
    }

    private static bool allowPlayerSave;

    /// <summary>Writes the pilot to Players/Pilot.plr with the game's own save code (campaign checkpoints).</summary>
    public static void SavePlayerNow()
    {
        Directory.CreateDirectory(Main.PlayerPath);
        allowPlayerSave = true;
        try { Player.SavePlayer(Main.ActivePlayerFileData, skipMapSave: true); }
        finally { allowPlayerSave = false; }
    }

    private static string JobKind()
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(JobPath),
                new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return doc.RootElement.TryGetProperty("kind", out var k) ? k.GetString() : "boss";
        }
        catch
        {
            return "boss";
        }
    }

    [ThreadStatic] private static bool inLogger;

    private static void LogException(object sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
    {
        if (inLogger) return;
        inLogger = true;
        try
        {
            // At first chance the exception's trace holds just the throwing frame; its IL offset pins the
            // statement (ilspycmd --il) even inside huge inlined methods like Main.DoUpdate.
            StackFrame top = new StackTrace(e.Exception, false).GetFrame(0);
            MethodBase m = top?.GetMethod();
            string site = $"{e.Exception.GetType().Name} @ {m?.DeclaringType?.Name}.{m?.Name}+IL_{top?.GetILOffset() ?? -1:X4}";
            lock (seenExceptions)
            {
                exceptionCounts[site] = exceptionCounts.GetValueOrDefault(site) + 1;
                if (seenExceptions.Count > 200 || !seenExceptions.Add(site)) return;
                // No file info: tML hooks source-line lookup, and that lookup itself throws here.
                exceptionLog?.WriteLine($"[tick {Ticks}] {site}: {e.Exception.Message}\n{new StackTrace(1, false)}\n");
            }
        }
        finally
        {
            inLogger = false;
        }
    }
}
