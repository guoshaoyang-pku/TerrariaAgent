using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace BossPilot.Common.Recording;

/// <summary>
/// Films fights and exploration tasks on a GUI client. After every drawn frame the back buffer is
/// copied into an ffmpeg child that encodes BOSSPILOT_VIDEO_DIR/&lt;name&gt;.mp4 at 60 fps. Video frame
/// i shows tick i of the fight or task: a tick that was never drawn repeats the previous frame and a
/// second draw of the same tick is dropped, so the video is exactly as long as the logged run.
/// ClientJob starts and ends each recording; a writer thread feeds ffmpeg so encoding never runs on
/// the game thread. With BOSSPILOT_VIDEO_STRIDE=N (ClientJob: N ticks per drawn frame) a video frame is
/// one drawn frame instead, at 60/N fps, and nothing repeats: stretches run at a larger stride compress.
/// </summary>
public sealed class FightRecorder : ModSystem
{
    private const int PoolSize = 4;

    public static bool Recording => scenario != null;
    public static string VideoPath => videoPath;

    private static string videoDir, ffmpegPath, encoderArgs;
    private static log4net.ILog log;

    private static string scenario, videoPath;
    private static Func<int> ticks;
    private static int resultRow;
    private static readonly System.Collections.Generic.List<object> hurts = [];
    private static Process ffmpeg;
    private static Thread writer;
    private static BlockingCollection<(Color[] frame, int copies)> queue;
    private static BlockingCollection<Color[]> spare;
    private static int width, height;
    private static int written, draws, repeated, failedReads, lastTick;
    private static long unfocused0, minimized0, hidden0;
    private static readonly Stopwatch fightClock = new();
    private static readonly Stopwatch readClock = new();

    public override void Load()
    {
        if (Main.dedServ) return;
        videoDir = Environment.GetEnvironmentVariable("BOSSPILOT_VIDEO_DIR");
        if (string.IsNullOrEmpty(videoDir)) return;
        ffmpegPath = Environment.GetEnvironmentVariable("BOSSPILOT_FFMPEG") ?? "/opt/homebrew/bin/ffmpeg";
        encoderArgs = Environment.GetEnvironmentVariable("BOSSPILOT_VIDEO_ARGS")
            ?? "-c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -movflags +faststart";
        log = Mod.Logger;
        Directory.CreateDirectory(videoDir);
        On_Main.DoDraw += CaptureAfterDraw;
        // BOSSPILOT_VIDEO_LIGHT=<0..1>: a floor under every tile's light, so unlit caves, dug shafts and the
        // night surface stay visible on video. Drawing only: lighting does not feed any AI or player
        // logic, and a headless server computes none at all.
        if (float.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_VIDEO_LIGHT"),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float light) && light > 0f)
        {
            var floor = new Vector3(light);
            Terraria.Graphics.Light.On_LightingEngine.GetColor += (orig, self, x, y) => Vector3.Max(orig(self, x, y), floor);
            Terraria.Graphics.Light.On_LegacyLighting.GetColor += (orig, self, x, y) => Vector3.Max(orig(self, x, y), floor);
            log.Info($"[BossPilot] recorder: light floor {light}");
        }
    }

    public override void Unload()
    {
        if (Recording) End(written, "unload");
        videoDir = null;
    }

    /// <summary>
    /// Starts a recording; the encoder opens on the first drawn frame. `tickCount` gives the ticks the
    /// fight or task has run, and `row` is the index its row will have in OutDir/results.jsonl.
    /// </summary>
    public static void Begin(string name, Func<int> tickCount, int row)
    {
        if (videoDir == null || Recording) return;
        scenario = name;
        ticks = tickCount;
        resultRow = row;
        hurts.Clear();
        written = draws = repeated = failedReads = lastTick = 0;
        (unfocused0, minimized0, hidden0) = (ClientJob.UnfocusedTicks, ClientJob.MinimizedTicks, ClientJob.HiddenTicks);
        readClock.Reset();
        fightClock.Restart();
    }

    /// <summary>Damage the pilot took, stamped with the video time (for review stills).</summary>
    public static void NoteHurt(int damage, string source)
    {
        if (Recording) hurts.Add(new { t = Math.Round(ticks() / 60.0, 2), damage, source });
    }

    /// <summary>Pads the video to the run's final tick, closes the encoder and writes the sidecar.</summary>
    public static void End(int fightTicks, string result)
    {
        if (!Recording) return;
        fightClock.Stop();
        int ffmpegExit = -1;
        if (ffmpeg != null)
        {
            // The final tick may not have been drawn yet: show the last frame for the rest of the fight.
            if (ClientJob.Stride <= 0 && fightTicks > written)
            {
                queue.Add((null, fightTicks - written));
                repeated += fightTicks - written;
                written = fightTicks;
            }
            queue.CompleteAdding();
            writer.Join();
            if (!ffmpeg.WaitForExit(120_000)) ffmpeg.Kill();
            ffmpegExit = ffmpeg.ExitCode;
            ffmpeg.Dispose();
            ffmpeg = null;
        }
        double fightSeconds = fightTicks / 60.0;
        var sidecar = new
        {
            scenario,
            result,
            video = videoPath,
            width,
            height,
            fight_ticks = fightTicks,
            // This run's row in the client's results.jsonl (hits, damage, items...).
            results_file = ClientJob.OutDir == null ? null : Path.Combine(ClientJob.OutDir, "results.jsonl"),
            result_row = resultRow,
            hurts,
            frames = written,
            drawn_frames = draws,
            repeated_frames = repeated,
            failed_reads = failedReads,
            fight_seconds = Math.Round(fightSeconds, 2),
            wall_seconds = Math.Round(fightClock.Elapsed.TotalSeconds, 2),
            realtime_factor = fightClock.Elapsed.TotalSeconds > 0 ? Math.Round(fightSeconds / fightClock.Elapsed.TotalSeconds, 3) : 0,
            readback_ms_per_frame = draws > 0 ? Math.Round(readClock.Elapsed.TotalMilliseconds / draws, 2) : 0,
            // Fight ticks during which the window had no input focus / was minimized / hidden.
            unfocused_ticks = ClientJob.UnfocusedTicks - unfocused0,
            minimized_ticks = ClientJob.MinimizedTicks - minimized0,
            hidden_ticks = ClientJob.HiddenTicks - hidden0,
            ffmpeg_exit = ffmpegExit,
        };
        if (videoPath != null)
            File.WriteAllText(Path.ChangeExtension(videoPath, ".json"), JsonSerializer.Serialize(sidecar, new JsonSerializerOptions { WriteIndented = true }));
        log.Info($"[BossPilot] recorder: {scenario} {result}: {written} frames ({repeated} repeated) in {fightClock.Elapsed.TotalSeconds:F1}s -> {videoPath}");
        scenario = videoPath = null;
    }

    private static void CaptureAfterDraw(On_Main.orig_DoDraw orig, Main self, GameTime gameTime)
    {
        orig(self, gameTime);
        if (!Recording) return;
        int due = ClientJob.Stride > 0 ? Math.Min(1, ticks() - lastTick) : ticks() - written;
        if (due <= 0) return;
        lastTick = ticks();
        GraphicsDevice device = self.GraphicsDevice;
        if (ffmpeg == null && !Open(device.PresentationParameters)) return;
        PresentationParameters pp = device.PresentationParameters;
        if (pp.BackBufferWidth != width || pp.BackBufferHeight != height)
        {
            // Resized mid-fight: keep the video's size and repeat frames until it is back.
            failedReads++;
            return;
        }
        Color[] frame = spare.Take(); // blocks while ffmpeg is behind, which slows the game, not the video
        readClock.Start();
        device.GetBackBufferData(new Rectangle(0, 0, width, height), frame, 0, frame.Length);
        readClock.Stop();
        queue.Add((frame, due));
        draws++;
        repeated += due - 1;
        written += due;
    }

    private static bool Open(PresentationParameters pp)
    {
        width = pp.BackBufferWidth;
        height = pp.BackBufferHeight;
        string name = scenario;
        for (int n = 2; File.Exists(Path.Combine(videoDir, name + ".mp4")); n++) name = $"{scenario}-{n}";
        videoPath = Path.Combine(videoDir, name + ".mp4");
        var psi = new ProcessStartInfo(ffmpegPath,
            $"-hide_banner -loglevel warning -nostats -y -f rawvideo -pix_fmt rgba -s {width}x{height} -r {(ClientJob.Stride > 0 ? 60.0 / ClientJob.Stride : 60):0.###} -i - {encoderArgs} \"{videoPath}\"")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
        };
        try
        {
            ffmpeg = Process.Start(psi);
        }
        catch (Exception e)
        {
            log.Error($"[BossPilot] recorder: cannot start {ffmpegPath}: {e.Message}");
            scenario = null;
            return false;
        }
        var ffmpegLog = new StreamWriter(Path.ChangeExtension(videoPath, ".ffmpeg.log")) { AutoFlush = true };
        ffmpeg.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (ffmpegLog) ffmpegLog.WriteLine(e.Data); };
        ffmpeg.Exited += (_, _) => { lock (ffmpegLog) ffmpegLog.Dispose(); };
        ffmpeg.EnableRaisingEvents = true;
        ffmpeg.BeginErrorReadLine();
        queue = new BlockingCollection<(Color[], int)>(PoolSize);
        spare = new BlockingCollection<Color[]>(PoolSize);
        for (int i = 0; i < PoolSize; i++) spare.Add(new Color[width * height]);
        Stream stdin = ffmpeg.StandardInput.BaseStream;
        writer = new Thread(() => Feed(stdin)) { IsBackground = true, Name = "BossPilot video writer" };
        writer.Start();
        log.Info($"[BossPilot] recorder: {scenario} -> {videoPath} ({width}x{height})");
        return true;
    }

    /// <summary>Writer thread: each queued frame goes to ffmpeg `copies` times; a null frame repeats the last one.</summary>
    private static void Feed(Stream stdin)
    {
        Color[] last = null;
        try
        {
            foreach ((Color[] frame, int copies) in queue.GetConsumingEnumerable())
            {
                if (frame != null)
                {
                    if (last != null) spare.Add(last);
                    last = frame;
                }
                if (last == null) continue;
                ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(last.AsSpan());
                for (int i = 0; i < copies; i++) stdin.Write(bytes);
            }
        }
        catch (IOException e)
        {
            log.Error($"[BossPilot] recorder: ffmpeg pipe closed: {e.Message}");
            // Keep draining so the game thread never blocks on a dead encoder.
            foreach ((Color[] frame, _) in queue.GetConsumingEnumerable())
                if (frame != null) spare.Add(frame);
        }
        finally
        {
            stdin.Close();
        }
    }
}
