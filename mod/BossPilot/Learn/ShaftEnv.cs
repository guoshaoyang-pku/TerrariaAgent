using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using BossPilot.Campaign;
using BossPilot.Common.Headless;
using Kit = global::BossPilot.Explore.Kit;
using Navigator = global::BossPilot.Explore.Navigator;

namespace BossPilot.Learn;

/// <summary>
/// "learn_shaft": the hellevator as a learning environment (learn/shaft_ppo.py is the trainer). At the step's start the
/// whole world is taken (KernelFork.Take); every episode is one KernelFork rollout from that state, so a reset is the
/// rollout's own Restore and the harness's hooks (deaths, reloads, the cheat audit, recorders) stand aside. Every `K` ticks
/// the episode sends the trainer an observation and the reward since the last one and waits for the next action
/// (BOSSPILOT_LEARN_ADDR, host:port). The goal is a single one, the underworld row, plus the pickups the trainer's
/// `wants` weights (ore, gems, Life Crystals, coins), so the upper level can ask for resources on the way.
/// An action holds for K ticks: a move, a vertical (jump held, tapped, down through platforms) and an item use (a
/// Dynamite thrown at one of six angles, the pickaxe at one of three tiles, a platform under the feet). Each message also
/// carries the scripted expert's action (Rain with the pickaxe as fallback) for warm starts.
/// </summary>
internal sealed class LearnShaftTask(int maxSeconds) : Step
{
    public const int K = 10, GridW = 15, GridUp = 12, GridH = 64, NVec = 86, NMove = 4, NVert = 4, NUse = 12;
    private const int MsgHello = 1, MsgStep = 2, MsgAction = 3, MsgValue = 4;

    /// <summary>BOSSPILOT_LEARN_MODE: "options" (default: the learner picks one of the written skills below, each running
    /// until it ends) or "primitive" (a move, a vertical and an item use held for K ticks).</summary>
    public static readonly bool OptionsMode = Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_MODE") != "primitive";
    public const int NOpt = 17;
    public static readonly string[] OptionNames =
    [
        "pick_down", "throw_climb", "throw_run_left", "throw_run_right", "throw_down", "drop_g8", "drop_g12", "drop_g16",
        "wall_left", "wall_right", "to_column", "wait", "fight", "carpet_hover", "climb", "grenade", "ladder_cycle",
    ];

    private static readonly int[] OreItems =
    [
        ItemID.CopperOre, ItemID.TinOre, ItemID.IronOre, ItemID.LeadOre, ItemID.SilverOre, ItemID.TungstenOre, ItemID.GoldOre,
        ItemID.PlatinumOre, ItemID.Meteorite, ItemID.DemoniteOre, ItemID.CrimtaneOre, ItemID.Hellstone, ItemID.Obsidian,
    ];
    private static readonly int[] GemItems =
        [ItemID.Amethyst, ItemID.Topaz, ItemID.Sapphire, ItemID.Emerald, ItemID.Ruby, ItemID.Diamond, ItemID.Amber];

    private int colX, groundRow, maxTicks;
    private bool serving;
    private string note = "";
    private int episodes, successes, deaths;

    // ---- the episode in progress
    private int a0 = 1, a1, a2, decisionTick, decision, startFeet, bestFeet, bestTick, lastFeet, lastLife;
    private double[] lastRes = new double[4];
    private readonly float[] wants = new float[4];
    private bool reached, stalled, throwDone;
    private int throwsTried, throwsMade;
    private byte[] endGrid;
    private float[] endVec;
    private double pendingReward;

    private TcpClient client;
    private BinaryWriter w;
    private BinaryReader rd;
    private bool stop;
    private readonly List<double> rideSeconds = [];

    public override bool OwnsControls => true;
    public override string Mode => serving ? "learn_shaft serving" : "learn_shaft";

    public override object Detail => new { episodes, successes, deaths, note, ride_s_median = rideSeconds.Count > 0 ? rideSeconds.OrderBy(x => x).ElementAt(rideSeconds.Count / 2) : 0 };

    public override void Start(Player p)
    {
        colX = (int)(p.Center.X / 16f);
        groundRow = (int)(p.Bottom.Y / 16f);
        maxTicks = (int.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_MAXS"), out int ms) ? ms : maxSeconds) * 60;
        stallTicks = (int.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_STALLS"), out int ss) ? ss : 30) * 60;
    }

    private int stallTicks = 1800;

    public override void Control(Player p)
    {
        if (Result != null) return;
        KernelFork.ResetControls(p);
        if (serving) return;
        serving = true;
        KernelFork.Enqueue(Serve);
    }

    // ------------------------------------------------------------------ the serving loop (between two real ticks)

    private void Serve()
    {
        if (Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_ORACLE") is string ob && ob.Length > 0)
        {
            Oracle(int.TryParse(ob, out int beam) && beam > 0 ? beam : 8);
            return;
        }
        string addr = Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_ADDR");
        if (string.IsNullOrEmpty(addr))
        {
            Result = "fail: BOSSPILOT_LEARN_ADDR not set";
            return;
        }
        Player p = Main.LocalPlayer;
        var world = new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2);
        KernelFork.State s0 = KernelFork.Take(world);
        // Costs, for the shield's budget: a second whole-world take, a small region's, and a restore.
        var swc = System.Diagnostics.Stopwatch.StartNew();
        KernelFork.Take(world);
        double tw = swc.Elapsed.TotalMilliseconds;
        swc.Restart();
        KernelFork.Take(new Rectangle((int)(p.Center.X / 16f) - 30, (int)(p.Center.Y / 16f) - 40, 60, 400));
        double ts = swc.Elapsed.TotalMilliseconds;
        swc.Restart();
        KernelFork.Restore(s0);
        double tr = swc.Elapsed.TotalMilliseconds;
        costs = $"take_world {tw:0.0} ms, take_60x400 {ts:0.0} ms, restore_world {tr:0.0} ms";
        Console.WriteLine($"[BossPilot] learn_shaft: {costs}");
        try
        {
            string[] hp = addr.Split(':');
            client = new TcpClient { NoDelay = true };
            client.Connect(hp[0], int.Parse(hp[1]));
            NetworkStream ns = client.GetStream();
            w = new BinaryWriter(ns);
            rd = new BinaryReader(ns);
            Hello(p, s0.TakeMs);
            while (!stop)
            {
                Episode(s0);
            }
            KernelFork.Restore(s0);
            Result = $"success: {episodes} episodes, {successes} to hell, {deaths} deaths";
        }
        catch (Exception e)
        {
            Result = $"fail: {e.GetType().Name}: {e.Message}";
            Console.WriteLine($"[BossPilot] learn_shaft: {e}");
        }
        finally
        {
            client?.Close();
        }
    }

    private void Hello(Player p, double takeMs)
    {
        string json = JsonSerializer.Serialize(new
        {
            id = Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_ID") ?? "",
            seed = Main.ActiveWorldFileData.SeedText, col = colX, ground = groundRow, hell_row = Main.UnderworldLayer,
            k = K, grid_w = GridW, grid_h = GridH, grid_up = GridUp, nvec = NVec, nmove = NMove, nvert = NVert, nuse = NUse,
            heads = OptionsMode ? new[] { NOpt } : new[] { NMove, NVert, NUse }, options = OptionsMode ? OptionNames : null,
            take_ms = Math.Round(takeMs, 1), costs, carpet_in_bag = Array.FindIndex(p.inventory, 0, 58, it => it.type == ItemID.FlyingCarpet),
            max_ticks = maxTicks,
            inv = Enumerable.Range(0, 58).Where(i => !p.inventory[i].IsAir).Select(i => $"{i}:{p.inventory[i].Name}x{p.inventory[i].stack}"),
            acc = p.armor.Skip(3).Take(7).Where(a => !a.IsAir).Select(a => a.Name),
        });
        byte[] b = Encoding.UTF8.GetBytes(json);
        w.Write(MsgHello);
        w.Write(b.Length);
        w.Write(b);
        w.Flush();
        ReadAction(out nextFlags);
    }

    /// <summary>Sends a step (the observation now, the reward since the last, done 0/1 terminal/2 truncated, the expert's
    /// action, and a JSON note at the episode's end) and reads the trainer's action, or at an episode's end its reset.</summary>
    private void Send(byte[] grid, float[] vec, double reward, int done, (int, int, int) expert, string info)
    {
        w.Write(MsgStep);
        w.Write(episodes);
        w.Write(decision);
        w.Write((float)reward);
        w.Write(done);
        w.Write(grid);
        foreach (float f in vec) w.Write(f);
        w.Write(expert.Item1);
        w.Write(expert.Item2);
        w.Write(expert.Item3);
        w.Write(sendMask);
        byte[] b = Encoding.UTF8.GetBytes(info ?? "");
        w.Write(b.Length);
        w.Write(b);
        w.Flush();
    }

    /// <summary>The trainer's reply: an action (move, vertical, use), flags (bit 0: stop serving, bit 1: carpet on for the
    /// next episode) and the four `wants` weights.</summary>
    private (int, int, int) ReadAction(out int flags)
    {
        int type = rd.ReadInt32();
        if (type != MsgAction) throw new IOException($"unexpected message {type}");
        int m = rd.ReadInt32(), v = rd.ReadInt32(), u = rd.ReadInt32();
        flags = rd.ReadInt32();
        for (int i = 0; i < 4; i++) wants[i] = rd.ReadSingle();
        if ((flags & 1) != 0) stop = true;
        shieldOn = (flags & 8) != 0;
        mpcOn = (flags & 32) != 0;
        // Options: the three ints are the trainer's candidates, best first (the shield tries them in this order).
        if (OptionsMode) return (Math.Clamp(m, 0, NOpt - 1), Math.Clamp(v, 0, NOpt - 1), Math.Clamp(u, 0, NOpt - 1));
        return (Math.Clamp(m, 0, NMove - 1), Math.Clamp(v, 0, NVert - 1), Math.Clamp(u, 0, NUse - 1));
    }

    private int nextFlags;
    private string costs = "";
    private int sendMask = -1;
    private bool shieldOn, dayStart, mpcOn;
    private int lastExecuted, lastShield, shieldRejects, shieldChecks;
    private double shieldMs;

    /// <summary>Start states found on the way down (Go-Explore): one per 50-row band under the ground, taken in an episode and
    /// kept once the pilot lived 8 s past it. An episode starts from one when the trainer's flag bit 2 says so.</summary>
    private readonly Dictionary<int, KernelFork.State> archive = [];
    private KernelFork.State pendingArch;
    private int pendingBand, pendingTick, startBand;
    private readonly Random archRng = new(1);
    private KernelFork.State s0;

    private void Episode(KernelFork.State start0)
    {
        s0 = start0;
        Player p = Main.LocalPlayer;
        KernelFork.State s = s0;
        startBand = 0;
        if ((nextFlags & 4) != 0 && archive.Count > 0)
        {
            startBand = archive.Keys.ElementAt(archRng.Next(archive.Count));
            s = archive[startBand];
        }
        KernelFork.Restore(s);
        pendingArch = null;
        // Per-episode setup inside the fork (Restore at the rollout's end undoes it): the carpet on or off (surface starts).
        if (startBand == 0) SetCarpet(p, (nextFlags & 2) != 0);
        dayStart = false;
        if (startBand == 0 && (nextFlags & 16) != 0)
        {
            // Training only (inside the fork): a day start (the WR digs its shaft by day, ~410-539 s), the night's hostiles gone.
            dayStart = true;
            Main.dayTime = true;
            Main.time = 3600 + archRng.Next(20000);
            foreach (NPC n in Main.npc)
                if (n.active && !n.friendly && !n.townNPC && n.lifeMax > 5) n.active = false;
        }
        bool carpet = p.armor.Skip(3).Take(7).Any(a => a.type == ItemID.FlyingCarpet);
        trajHash = 17;
        Array.Clear(optCounts);
        Array.Clear(ladVarCounts);
        shieldChecks = shieldRejects = 0;
        shieldMs = 0;
        episodes++;
        decision = 0;
        reached = stalled = false;
        throwsTried = throwsMade = 0;
        startFeet = bestFeet = lastFeet = Feet(p);
        bestTick = 0;
        exLastThrow = -999;
        lastLife = p.statLife;
        lastRes = Resources(p);
        lastGap = Gap(p);
        pendingReward = 0;
        endGrid = null;
        (a0, a1, a2) = Exchange(p, 0, 0);
        if (OptionsMode && shieldOn) a0 = Shield(p, Candidates(p));
        decisionTick = 0;
        throwDone = false;
        OptionStart(p);
        if (stop) return;
        KernelFork.Rollout r = KernelFork.Run(s, Policy, maxTicks, Observe);
        pendingArch = null;
        if (stop) return;
        int done = reached || r.Died || stalled ? 1 : 2;
        double reward = pendingReward;
        if (stalled) reward += -5.0;
        if (r.Died)
        {
            deaths++;
            reward += -10.0;
        }
        if (reached)
        {
            successes++;
            reward += 5.0;
            rideSeconds.Add(r.Ticks / 60.0);
        }
        string why = reached ? "hell" : r.Died ? "died" : stalled ? "stalled" : "time";
        string info = JsonSerializer.Serialize(new
        {
            id = Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_ID"), end = why, breath = endBreath, lava = endLava, wet = endWet, ticks = r.Ticks, rows = bestFeet - startFeet, carpet, throws_tried = throwsTried, throws_made = throwsMade,
            start_band = startBand, archive = archive.Count, depth = bestFeet - groundRow, day_start = dayStart,
            opts = OptionsMode ? Enumerable.Range(0, NOpt).Where(i => optCounts[i] > 0).ToDictionary(i => OptionNames[i], i => optCounts[i]) : null,
            hurts = r.Hurts.Select(h => new { h.Tick, h.Damage, h.By }).Take(6), leaks = r.Leaks, ms = Math.Round(r.Ms),
            traj = trajHash.ToString("x"), lad_vars = ladVarCounts.ToArray(), shield_checks = shieldChecks, shield_rejects = shieldRejects, shield_ms = Math.Round(shieldMs),
        });
        if (episodes <= 3 || episodes % 50 == 0)
            Console.WriteLine($"[BossPilot] learn_shaft: episode {episodes} {info}");
        byte[] grid = endGrid ?? new byte[GridW * GridH];
        float[] vec = endVec ?? new float[NVec];
        sendMask = -1;
        Send(grid, vec, reward, done, (0, lastExecuted, lastShield), info);
        ReadAction(out nextFlags);
    }

    /// <summary>The observation now and the reward since the last decision, sent; the reply is the next action.</summary>
    private static readonly int TraceEpisodes = int.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_TRACE"), out int te) ? te : 0;

    private (int, int, int) Exchange(Player p, double reward, int done)
    {
        (byte[] g, float[] v) = Observation(p);
        sendMask = OptionsMode ? OptionMask(p) : -1;
        int exo = OptionsMode ? OptionExpert(p) : 0;
        if (OptionsMode && (sendMask >> exo & 1) == 0) exo = Enumerable.Range(0, NOpt).First(o => (sendMask >> o & 1) != 0);
        (int, int, int) ex = OptionsMode ? (exo, lastExecuted, lastShield) : Expert(p);
        Send(g, v, reward, done, ex, "");
        (int, int, int) act = ReadAction(out _);
        if (episodes <= TraceEpisodes)
        {
            var sticks = Main.projectile.Where(pr => pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite)
                .Select(pr => $"({(pr.Center.X - p.Center.X) / 16f:0},{pr.Center.Y / 16f - Feet(p):0},{pr.timeLeft})");
            int wall = WallSide(p, out int wd);
            Console.WriteLine($"[BossPilot] trace e{episodes} d{decision} x{p.Center.X / 16f - colX:0.0} feet{Feet(p) - groundRow} floor+{FloorUnder(p) - Feet(p)} v({p.velocity.X:0.0},{p.velocity.Y:0.0}) life{p.statLife} plat{(OnPlatform(p) ? 1 : 0)} wall{wall}:{wd} anim{p.itemAnimation} sticks[{string.Join(" ", sticks)}] act{(OptionsMode ? OptionNames[act.Item1] : act.ToString())} ex{(OptionsMode ? OptionNames[ex.Item1] : ex.ToString())} r{reward:0.00}");
        }
        return act;
    }

    private (int, int, int) ExchangeUnused(Player p, double reward, int done)
    {
        (byte[] g, float[] v) = Observation(p);
        Send(g, v, reward, done, Expert(p), "");
        return ReadAction(out _);
    }

    private void Policy(Player p, int t)
    {
        if (OptionsMode) OptionControl(p, t - decisionTick);
        else Apply(p, t - decisionTick);
    }

    private long trajHash;

    private int endBreath;
    private bool endLava, endWet;

    private bool Observe(Player p, int tick)
    {
        endBreath = p.breath;
        endLava = p.lavaWet;
        endWet = p.wet;
        trajHash = trajHash * 1000003 ^ HashCode.Combine(p.position, p.velocity, p.statLife);
        int feet = Feet(p);
        if (feet > bestFeet) { bestFeet = feet; bestTick = tick; }
        if (feet > Main.UnderworldLayer + 2)
        {
            reached = true;
            pendingReward = StepReward(p, tick + 1 - decisionTick);
            return false;
        }
        if (tick - bestTick > stallTicks)
        {
            stalled = true;
            pendingReward = StepReward(p, tick + 1 - decisionTick);
            (endGrid, endVec) = Observation(p);
            return false;
        }
        if (tick == maxTicks - 1)
        {
            pendingReward = StepReward(p, tick + 1 - decisionTick);
            (endGrid, endVec) = Observation(p);
            return true;
        }
        if (OptionsMode ? !OptionDone(p, tick + 1 - decisionTick) : (tick + 1 - decisionTick) < K) return true;
        if (pendingArch != null && tick - pendingTick >= 480)
        {
            archive[pendingBand] = pendingArch;
            pendingArch = null;
        }
        int band = (feet - groundRow) / 50;
        if (pendingArch == null && band >= 1 && band != startBand && (!archive.ContainsKey(band) || archRng.NextDouble() < 0.05))
        {
            pendingArch = KernelFork.Take(new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2));
            pendingBand = band;
            pendingTick = tick;
        }
        double reward = StepReward(p, tick + 1 - decisionTick) - 0.02;
        decision++;
        (a0, a1, a2) = Exchange(p, reward, 0);
        if (OptionsMode && shieldOn) a0 = Shield(p, Candidates(p));
        decisionTick = tick + 1;
        throwDone = false;
        OptionStart(p);
        return !stop;
    }

    /// <summary>Reward since the last decision: 0.1 a row deeper (a potential, so climbing back costs it), 0.05 a second,
    /// 0.05 a hit point lost, and the wanted pickups.</summary>
    private double StepReward(Player p, int ticks)
    {
        double rt = -0.15 * ticks / 60.0;
        int feet = Feet(p), gap = Gap(p);
        double r = 0.2 * (feet - lastFeet) + 0.1 * (gap - lastGap);
        lastGap = gap;
        if (p.statLife < lastLife) r -= 0.02 * (lastLife - p.statLife);
        double[] res = Resources(p);
        for (int i = 0; i < 4; i++) r += wants[i] * (res[i] - lastRes[i]);
        lastFeet = feet;
        lastLife = p.statLife;
        lastRes = res;
        return r + rt;
    }

    private int lastGap;

    /// <summary>Open rows under the feet (the floor, platforms not counted), up to 30: a potential, so blasting the floor
    /// away is worth something before the pilot drops into it (and dropping turns it into depth).</summary>
    private static int Gap(Player p) => Math.Clamp(FloorUnder(p) - Feet(p), 0, 30);

    /// <summary>Ore, gems, Life Crystals (items in the bag) and coins (in gold).</summary>
    private static double[] Resources(Player p)
    {
        double ore = 0, gems = 0, crystals = 0, coins = 0;
        for (int i = 0; i < 58; i++)
        {
            Item it = p.inventory[i];
            if (it.IsAir) continue;
            if (Array.IndexOf(OreItems, it.type) >= 0) ore += it.stack;
            else if (Array.IndexOf(GemItems, it.type) >= 0) gems += it.stack;
            else if (it.type == ItemID.LifeCrystal) crystals += it.stack;
            else if (it.IsACoin) coins += it.value / 5.0 * it.stack / 10000.0;
        }
        return [ore, gems, crystals, coins];
    }

    // ------------------------------------------------------------------ actions

    /// <summary>The held action at tick j of its K: move 0 left, 1 none, 2 right, 3 toward the column; vertical 0 none,
    /// 1 Jump held, 2 Jump tapped (3 ticks), 3 Down; use 0 none, 1-6 a Dynamite thrown (down, down-left, down-right,
    /// left, right, up-and-over toward the column), 7-9 the pickaxe (below, left, right), 10 a platform under the feet.</summary>
    private void Apply(Player p, int j)
    {
        float colC = colX * 16f + 16f;
        int go = a0 switch { 0 => -1, 2 => 1, 3 => Math.Abs(colC - p.Center.X) > 6f ? Math.Sign(colC - p.Center.X) : 0, _ => 0 };
        p.controlLeft = go < 0;
        p.controlRight = go > 0;
        p.controlJump = a1 == 1 || a1 == 2 && j < 3;
        p.controlDown = a1 == 3;
        switch (a2)
        {
            case >= 1 and <= 6:
                if (throwDone) break;
                if (j == 0) throwsTried++;
                if (p.itemAnimation > 0 || p.inventory[Kit.DynamiteSlot].stack <= 0) break;
                if (p.inventory[Kit.DynamiteSlot].type != ItemID.Dynamite) RefillSticks(p);
                p.selectedItem = Kit.DynamiteSlot;
                if (a2 == 6) Common.FightContext.Aim(new Vector2(colC, ColumnFloor() * 16f));
                else
                {
                    float deg = a2 switch { 1 => 90f, 2 => 120f, 3 => 60f, 4 => 180f, _ => 0f };
                    Common.FightContext.Aim(Common.Tactics.StickSim.AimPoint(p.Center, MathHelper.ToRadians(deg)));
                }
                p.controlUseItem = true;
                throwDone = true;
                throwsMade++;
                break;
            case >= 7 and <= 9:
                if (p.itemAnimation > 0 && p.selectedItem != Kit.PickSlot) break;
                p.selectedItem = Kit.PickSlot;
                Navigator.Aim(PickTarget(p, a2 - 7));
                p.controlUseItem = true;
                break;
            case 11:
                if (Hostile(p, 40) is not NPC foe) break;
                int ws = WeaponSlot(p);
                if (ws < 0 || p.itemAnimation > 0 && p.selectedItem != ws) break;
                p.selectedItem = ws;
                Common.FightContext.Aim(foe.Center);
                p.controlUseItem = true;
                break;
            case 10:
                if (p.itemAnimation > 0 || PerchTile(p) is not Point pt) break;
                int slot = Array.FindIndex(p.inventory, 0, 58, it => it.createTile == TileID.Platforms && it.stack > 0);
                if (slot < 0) break;
                p.selectedItem = slot;
                Navigator.Aim(pt);
                p.controlUseItem = true;
                break;
        }
    }

    /// <summary>The bow in the campaign bag's slot (arrows in the ammo slots), else the first other weapon.</summary>
    private static int WeaponSlot(Player p)
    {
        if (p.inventory[Kit.BowSlot] is { IsAir: false, damage: > 0 }) return Kit.BowSlot;
        return Array.FindIndex(p.inventory, 0, 50, it => !it.IsAir && it.damage > 0 && it.pick == 0 && it.axe == 0 && it.type != ItemID.Dynamite
            && it.type != ItemID.Bomb && it.type != ItemID.Grenade && it.ammo == 0 && !it.consumable);
    }

    private static NPC Hostile(Player p, float tiles) => Main.npc.Where(n => n.active && !n.friendly && n.damage > 0 && n.lifeMax > 5
        && Vector2.DistanceSquared(n.Center, p.Center) < tiles * tiles * 256f).OrderBy(n => Vector2.DistanceSquared(n.Center, p.Center)).FirstOrDefault();

    /// <summary>The column's floor: the first solid row under the ground row at the column's two tiles.</summary>
    private int ColumnFloor()
    {
        for (int y = groundRow - 2; y < Main.maxTilesY - 5; y++)
            if (WorldGen.SolidTile(colX, y) || WorldGen.SolidTile(colX + 1, y)) return y;
        return Main.maxTilesY;
    }

    private static void RefillSticks(Player p)
    {
        int more = Array.FindIndex(p.inventory, 0, 58, i => i.type == ItemID.Dynamite && i.stack > 0);
        if (more >= 0 && more != Kit.DynamiteSlot) (p.inventory[more], p.inventory[Kit.DynamiteSlot]) = (p.inventory[Kit.DynamiteSlot], p.inventory[more]);
    }

    /// <summary>The pickaxe's tile: the first solid tile under the hitbox (0), or beside it at the feet row (1 left, 2 right).</summary>
    private static Point PickTarget(Player p, int where)
    {
        int fy = (int)(p.Bottom.Y / 16f), x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        if (where == 0)
        {
            for (int y = fy; y <= fy + 2; y++)
                for (int x = x0; x <= x1; x++)
                    if (WorldGen.SolidTile(x, y)) return new Point(x, y);
            // Standing on something that is not solid (a pot, a chest, a tree's top): that, so the pickaxe is not swung at air.
            for (int y = fy; y <= fy + 2; y++)
                for (int x = x0; x <= x1; x++)
                    if (Main.tile[x, y].HasTile) return new Point(x, y);
            return new Point((int)(p.Center.X / 16f), fy);
        }
        int sx = where == 1 ? x0 - 1 : x1 + 1;
        for (int y = fy - 1; y >= fy - 3; y--)
            if (WorldGen.SolidTile(sx, y)) return new Point(sx, y);
        return new Point(sx, fy - 1);
    }

    /// <summary>An empty tile one or two rows under the feet with a solid tile or a platform beside it.</summary>
    private static Point? PerchTile(Player p)
    {
        int cx = (int)(p.Center.X / 16f), row = (int)(p.Bottom.Y / 16f) + (p.velocity.Y > 4f ? 1 : 0);
        for (int r = row; r <= row + 1; r++)
            foreach (int dx in new[] { 0, -1, 1 })
            {
                int x = cx + dx;
                if (!WorldGen.InWorld(x, r, 2) || Main.tile[x, r].HasTile) continue;
                if (WorldGen.SolidTile(x - 1, r) || WorldGen.SolidTile(x + 1, r)
                    || Main.tile[x - 1, r] is { HasTile: true, TileType: TileID.Platforms } || Main.tile[x + 1, r] is { HasTile: true, TileType: TileID.Platforms })
                    return new Point(x, r);
            }
        return null;
    }

    private static void SetCarpet(Player p, bool on)
    {
        int worn = Array.FindIndex(p.armor, 3, 7, a => a.type == ItemID.FlyingCarpet);
        int bag = Array.FindIndex(p.inventory, 0, 58, it => it.type == ItemID.FlyingCarpet);
        if (on && worn < 0 && bag >= 0) (p.armor[3], p.inventory[bag]) = (p.inventory[bag], p.armor[3]);
        else if (!on && worn >= 0)
        {
            int free = Array.FindIndex(p.inventory, 10, 40, it => it.IsAir);
            if (free >= 0) (p.armor[worn], p.inventory[free]) = (p.inventory[free], p.armor[worn]);
        }
    }

    // ------------------------------------------------------------------ options (written skills the learner sequences)

    private int optFeet0, optThrown = -1;
    private bool optThrowDone;

    private readonly int[] optCounts = new int[NOpt];

    private void OptionStart(Player p)
    {
        if (OptionsMode) optCounts[a0]++;
        ladVar = nextLadVar >= 0 ? nextLadVar : 1;
        nextLadVar = -1;
        optFeet0 = Feet(p);
        optThrown = -1;
        optThrowDone = false;
    }

    private static bool CarpetWorn(Player p) => p.armor.Skip(3).Take(7).Any(a => a.type == ItemID.FlyingCarpet);

    /// <summary>One stick thrown at `at` on the first free tick; the stick is then tracked until it goes off.</summary>
    private void ThrowAt(Player p, Vector2 at)
    {
        if (optThrowDone || p.itemAnimation > 0) return;
        if (p.inventory[Kit.DynamiteSlot].type != ItemID.Dynamite || p.inventory[Kit.DynamiteSlot].stack <= 0) RefillSticks(p);
        if (p.inventory[Kit.DynamiteSlot].type != ItemID.Dynamite || p.inventory[Kit.DynamiteSlot].stack <= 0) { optThrowDone = true; return; }
        p.selectedItem = Kit.DynamiteSlot;
        Common.FightContext.Aim(at);
        p.controlUseItem = true;
        optThrowDone = true;
        throwsTried++;
        throwsMade++;
    }

    /// <summary>The nearest row a blast may come from under the feet: an own live stick within 9 tiles sideways, else the floor.</summary>
    private static int DangerRow(Player p)
    {
        int feet = Feet(p), row = FloorUnder(p);
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite && pr.Center.Y / 16f > feet - 2
                && Math.Abs(pr.Center.X - p.Center.X) < 9 * 16)
                row = Math.Min(row, (int)(pr.Center.Y / 16f));
        return row;
    }

    private static bool PlacePlatform(Player p)
    {
        if (p.itemAnimation > 0 || PerchTile(p) is not Point pt) return false;
        int slot = Array.FindIndex(p.inventory, 0, 58, it => it.createTile == TileID.Platforms && it.stack > 0);
        if (slot < 0) return false;
        p.selectedItem = slot;
        Navigator.Aim(pt);
        p.controlUseItem = true;
        return true;
    }

    /// <summary>Up: the jump, then fresh presses for both bottle jumps, toward the nearer wall, and a platform under the feet
    /// once falling past the apex (the carpet holds when no platform can go in).</summary>
    private static void Climb(Player p, int j)
    {
        int wall = WallSide(p, out int wd);
        if (wd > 0 && wall != 0) { p.controlLeft = wall < 0; p.controlRight = wall > 0; }
        p.controlJump = j % 16 < 12;
        if (p.velocity.Y > 0.5f && !PlacePlatform(p) && CarpetWorn(p)) p.controlJump = true;
    }

    private void OptionControl(Player p, int j)
    {
        bool stuck = p.velocity.Y == 0f && Math.Abs(p.velocity.X) < 0.5f && j > 5;
        Vector2 feetAt = new(p.Center.X, p.Bottom.Y + 8f);
        switch (a0)
        {
            case 0:
                if (p.itemAnimation > 0 && p.selectedItem != Kit.PickSlot) break;
                p.selectedItem = Kit.PickSlot;
                Navigator.Aim(PickTarget(p, 0));
                p.controlUseItem = true;
                break;
            case 1:
                if (!optThrowDone) { ThrowAt(p, feetAt); break; }
                Climb(p, j);
                break;
            case 2:
            case 3:
                if (!optThrowDone) { ThrowAt(p, feetAt); break; }
                p.controlLeft = a0 == 2;
                p.controlRight = a0 == 3;
                if (stuck) p.controlJump = j % 20 < 10;
                break;
            case 4:
                ThrowAt(p, new Vector2(p.Center.X, p.Center.Y + 240f));
                break;
            case 5:
            case 6:
            case 7:
            {
                int g = a0 == 5 ? 8 : a0 == 6 ? 12 : 16;
                int wall = WallSide(p, out int wd);
                if (wd > 0 && wall != 0) { p.controlLeft = wall < 0; p.controlRight = wall > 0; }
                if (j < 15) { p.controlDown = true; break; }
                if (p.velocity.Y > 0f && DangerRow(p) - Feet(p) <= g && !PlacePlatform(p) && CarpetWorn(p)) p.controlJump = true;
                break;
            }
            case 8:
            case 9:
                p.controlLeft = a0 == 8;
                p.controlRight = a0 == 9;
                if (stuck) p.controlJump = j % 20 < 10;
                break;
            case 10:
            {
                float dx = colX * 16f + 16f - p.Center.X;
                if (Math.Abs(dx) > 6f) { p.controlLeft = dx < 0; p.controlRight = dx > 0; }
                if (stuck) p.controlJump = j % 20 < 10;
                break;
            }
            case 12:
            {
                if (Hostile(p, 40) is not NPC foe) break;
                int ws = WeaponSlot(p);
                if (ws < 0 || p.itemAnimation > 0 && p.selectedItem != ws) break;
                p.selectedItem = ws;
                Common.FightContext.Aim(foe.Center);
                p.controlUseItem = true;
                break;
            }
            case 13:
                p.controlJump = true;
                break;
            case 14:
                Climb(p, j);
                break;
            case 16:
                LadderCycle(p, j);
                break;
            case 15:
            {
                if (optThrowDone || Hostile(p, 30) is not NPC foe || Vector2.Distance(foe.Center, p.Center) < 96f) break;
                int gs = Array.FindIndex(p.inventory, 0, 58, it => it.type == ItemID.Grenade && it.stack > 0);
                if (gs < 0 || p.itemAnimation > 0) break;
                p.selectedItem = gs;
                Common.FightContext.Aim(foe.Center + foe.velocity * 12f);
                p.controlUseItem = true;
                optThrowDone = true;
                break;
            }
        }
        if (optThrowDone && optThrown < 0 && j > 0)
            for (int i = Main.maxProjectiles - 1; i >= 0; i--)
                if (Main.projectile[i] is { active: true, type: ProjectileID.Dynamite } pr && pr.owner == p.whoAmI && pr.timeLeft > 285) { optThrown = i; break; }
    }

    /// <summary>
    /// The MPC shield: the trainer's three candidate options, in its order, each rolled on the real kernel from now
    /// (KernelFork, nested in the episode's rollout) for the option and then idle until every own live stick has gone
    /// off; the first with no hurt at all is the one executed (first-hit safety), else the least hurt. The executed one
    /// and its rank (0-2, 3 = none was safe) go back to the trainer with the next observation.
    /// </summary>
    private int Shield(Player p, params int[] cands)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        KernelFork.State st = KernelFork.Take(new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2));
        (int sa0, int sFeet0, int sThrown, bool sDone, int sTried, int sMade) = (a0, optFeet0, optThrown, optThrowDone, throwsTried, throwsMade);
        int chosen = cands[0], rank = 3, bestHurt = int.MaxValue;
        int feet0 = Feet(p), life0 = p.statLife, gap0 = Gap(p);
        var seen = new HashSet<int>();
        var evals = new List<(int Cand, int Var, int Rank, bool Safe, double R, int Ticks, byte[] G, float[] V)>();
        // The ladder cycle's parameters (the throw's sideways offset from the wall, the floor gap before dropping) are
        // searched here: each variant is its own rollout.
        var trials = new List<(int C, int Var, int Rank)>();
        for (int i = 0; i < cands.Length; i++)
        {
            if (!seen.Add(cands[i])) continue;
            if (cands[i] == 16) for (int v = 0; v < LadVariants; v++) trials.Add((16, v, i));
            else trials.Add((cands[i], 0, i));
        }
        int chosenVar = 0, sVar = ladVar;
        foreach ((int c, int variant, int i) in trials)
        {
            ladVar = variant;
            a0 = c;
            optFeet0 = feet0;
            optThrown = -1;
            optThrowDone = false;
            int end = -1;
            double rr = 0;
            int ticks = 0;
            byte[] eg = null;
            float[] ev = null;
            shieldChecks++;
            KernelFork.Rollout r = KernelFork.Run(st, (pl, k) => { if (end < 0) OptionControl(pl, k); }, 660, (pl, k) =>
            {
                if (end < 0 && OptionDone(pl, k + 1)) end = k + 1;
                bool go = end < 0;
                if (!go)
                {
                    bool live = Main.projectile.Any(pr => pr.active && pr.owner == pl.whoAmI && pr.type == ProjectileID.Dynamite);
                    go = (live || k + 1 - end < 30) && k + 1 - end <= 330;
                }
                if (!go || k == 659)
                {
                    ticks = k + 1;
                    rr = 0.2 * (Feet(pl) - feet0) + 0.1 * (Gap(pl) - gap0) - 0.15 * ticks / 60.0 - 0.02 * Math.Max(0, life0 - pl.statLife);
                    if (mpcOn) (eg, ev) = Observation(pl);
                }
                return go;
            });
            int hurt = r.Died ? 100000 : r.Hurt;
            if (r.Died) rr = -10;
            evals.Add((c, variant, i, hurt == 0, rr, ticks, eg, ev));
            if (hurt == 0 && !mpcOn)
            {
                chosen = c;
                chosenVar = variant;
                rank = i;
                break;
            }
            if (hurt > 0) shieldRejects++;
            if (hurt < bestHurt && rank == 3) { bestHurt = hurt; chosen = c; chosenVar = variant; }
        }
        if (mpcOn && evals.Any(e => e.Safe))
        {
            // Value-guided: among the safe candidates, the best rollout reward plus the learner's value of where it ends.
            var safe = evals.Where(e => e.Safe && e.G != null).ToList();
            double[] vals = Values(safe.Select(e => (e.G, e.V)).ToList());
            double best = double.NegativeInfinity;
            for (int i = 0; i < safe.Count; i++)
            {
                double q = safe[i].R + Math.Pow(0.99, safe[i].Ticks / 40.0) * vals[i];
                if (q > best) { best = q; chosen = safe[i].Cand; chosenVar = safe[i].Var; rank = safe[i].Rank; }
            }
        }
        (a0, optFeet0, optThrown, optThrowDone, throwsTried, throwsMade) = (sa0, sFeet0, sThrown, sDone, sTried, sMade);
        ladVar = sVar;
        nextLadVar = chosen == 16 ? chosenVar : -1;
        if (chosen == 16) ladVarCounts[chosenVar]++;
        lastExecuted = chosen;
        lastShield = rank;
        shieldMs += sw.Elapsed.TotalMilliseconds;
        return chosen;
    }

    /// <summary>The shield's candidates: the trainer's three, then (with the MPC) the scripted expert's option and one at
    /// random, so options the policy has stopped proposing are still tried on the kernel.</summary>
    private int[] Candidates(Player p)
    {
        int mask = OptionMask(p);
        int[] valid = Enumerable.Range(0, NOpt).Where(o => (mask >> o & 1) != 0).ToArray();
        int ex = OptionExpert(p);
        var c = new List<int> { a0, a1, a2 };
        if (mpcOn) { c.Add(ex); c.Add(valid[archRng.Next(valid.Length)]); }
        return c.Where(o => (mask >> o & 1) != 0).DefaultIfEmpty(11).ToArray();
    }

    /// <summary>The learner's values of some observations (one round trip to the trainer).</summary>
    private double[] Values(List<(byte[] G, float[] V)> obs)
    {
        if (obs.Count == 0) return [];
        w.Write(MsgValue);
        w.Write(obs.Count);
        foreach ((byte[] g, float[] v) in obs)
        {
            w.Write(g);
            foreach (float f in v) w.Write(f);
        }
        w.Flush();
        int type = rd.ReadInt32();
        if (type != MsgValue) throw new IOException($"unexpected message {type} (value reply)");
        var outv = new double[obs.Count];
        for (int i = 0; i < obs.Count; i++) outv[i] = rd.ReadSingle();
        return outv;
    }

    private int ladLastThrow = -999;

    /// <summary>The ladder cycle's variants: the throw aimed `LadOffset` tiles away from the wall the pilot hugs (so the
    /// blast leaves that wall standing for the next platform), and down through the platform once the floor is
    /// `LadDrop` rows down. The shield's search picks one per use; without it the default (3 tiles, 18 rows).</summary>
    private static readonly int[] LadOffset = [0, 3, 6], LadDrop = [14, 20];
    private const int LadVariants = 6;
    private int ladVar = 1, nextLadVar = -1;
    private readonly int[] ladVarCounts = new int[LadVariants];

    private static bool LiveStickNear(Player p) => Main.projectile.Any(pr => pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite
        && Math.Abs(pr.Center.X - p.Center.X) < 9 * 16 && pr.Center.Y / 16f - Feet(p) is > -5 and < 12);

    /// <summary>
    /// The wall ladder as one option (up to 6 s): on a platform or ledge 10+ rows over the floor, a stick straight down
    /// every 45 ticks while fewer than 5 are live; once the floor is 18+ rows down, down through the platform, along the
    /// wall, and a platform 12 rows over the danger row (the carpet brakes where none can go in).
    /// </summary>
    private void LadderCycle(Player p, int j)
    {
        if (j == 0) ladLastThrow = -999;
        int feet = Feet(p), gap = FloorUnder(p) - feet;
        int wall = WallSide(p, out int wd);
        int off = LadOffset[ladVar % 3], drop = LadDrop[ladVar / 3];
        if (wd > 0 && wall != 0) { p.controlLeft = wall < 0; p.controlRight = wall > 0; }
        bool grounded = p.velocity.Y == 0f;
        int live = Main.projectile.Count(pr => pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite);
        if (grounded)
        {
            if (gap > drop && OnPlatform(p) && !LiveStickNear(p)) { p.controlDown = true; return; }
            if (gap >= 10 && live < 5 && j - ladLastThrow >= 45 && p.itemAnimation == 0)
            {
                optThrowDone = false;
                int away = wall < 0 ? 1 : wall > 0 ? -1 : 0;
                ThrowAt(p, new Vector2(p.Center.X + away * off * 16f, p.Center.Y + 240f));
                ladLastThrow = j;
            }
            return;
        }
        if (p.velocity.Y > 0f && DangerRow(p) - feet <= 12 && !PlacePlatform(p) && CarpetWorn(p)) p.controlJump = true;
    }

    /// <summary>Whether the option in progress has ended after `j` ticks.</summary>
    private bool OptionDone(Player p, int j)
    {
        // At least 10 ticks: an option that would end at once (a fight with no foe, a wall already reached) is not a free decision.
        if (j < 10) return false;
        bool grounded = p.velocity.Y == 0f;
        switch (a0)
        {
            case 0: return j >= 60 || j > 10 && grounded && Feet(p) > optFeet0;
            case 1:
            case 14: return j > 20 && OnPlatform(p) || j >= 180 || j > 40 && grounded;
            case 2:
            case 3: return optThrown >= 0 && !Main.projectile[optThrown].active || j >= 330 || j > 40 && optThrown < 0;
            case 4: return j >= 45;
            case 5:
            case 6:
            case 7: return j > 15 && grounded || j >= 240;
            case 8:
            case 9: return WallSide(p, out int wd) == (a0 == 8 ? -1 : 1) && wd == 0 || j >= 90;
            case 10: return Math.Abs(colX * 16f + 16f - p.Center.X) < 8f || j >= 120;
            case 12: return Hostile(p, 25) is null || j >= 180;
            case 15: return j >= 40;
            case 16: return j >= 360 || j > 30 && p.velocity.Y == 0f && !OnPlatform(p) && Gap(p) < 3 && !LiveStickNear(p);
            default: return j >= 30;
        }
    }

    /// <summary>The expert at the option level (a warm start and a baseline).</summary>
    /// <summary>The options that make sense now (bit o set): a fight needs a foe, a throw from height a floor 10+ rows down,
    /// a drop a platform (or the air), a wall walk a wall not already reached... Waiting always does.</summary>
    private int OptionMask(Player p)
    {
        bool grounded = p.velocity.Y == 0f, onPlat = OnPlatform(p);
        bool sticks = p.inventory.Take(58).Any(i => i.type == ItemID.Dynamite && i.stack > 0);
        int gap = FloorUnder(p) - Feet(p);
        int wall = WallSide(p, out int wd);
        NPC foe = Hostile(p, 25);
        int m = 0;
        void On(int o, bool ok) { if (ok) m |= 1 << o; }
        bool stickNear = Main.projectile.Any(pr => pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite
            && Math.Abs(pr.Center.X - p.Center.X) < 12 * 16 && Math.Abs(pr.Center.Y / 16f - Feet(p)) < 30);
        On(11, stickNear || foe != null || !grounded);
        On(0, grounded && !onPlat && gap <= 1);
        On(1, grounded && sticks && wall != 0 && wd <= 2);
        On(2, grounded && sticks);
        On(3, grounded && sticks);
        On(4, sticks && gap >= 10);
        On(5, onPlat || !grounded);
        On(6, onPlat || !grounded);
        On(7, onPlat || !grounded);
        On(8, !(wall < 0 && wd == 0));
        On(9, !(wall > 0 && wd == 0));
        On(10, Math.Abs(colX * 16f + 16f - p.Center.X) > 16f);
        On(12, foe != null && WeaponSlot(p) >= 0);
        On(13, CarpetWorn(p));
        On(14, wall != 0 && wd <= 3);
        On(15, foe != null && Vector2.Distance(foe.Center, p.Center) >= 96f && p.inventory.Take(58).Any(i => i.type == ItemID.Grenade && i.stack > 0));
        On(16, grounded && sticks && gap >= 10);
        return m == 0 ? 1 << 11 : m;
    }

    private int OptionExpert(Player p)
    {
        int feet = Feet(p), floor = FloorUnder(p), live = 0;
        bool near = false;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite)
            {
                live++;
                float rows = pr.Center.Y / 16f - feet;
                if (Math.Abs(pr.Center.X - p.Center.X) < 9 * 16 && rows > -5 && rows < 10) near = true;
            }
        bool grounded = p.velocity.Y == 0f;
        int wall = WallSide(p, out int wd);
        if (Hostile(p, 12) is not null && !near)
            return Array.FindIndex(p.inventory, 0, 58, it => it.type == ItemID.Grenade && it.stack > 0) >= 0 ? 15 : 12;
        if (near) return wall != 0 && wd <= 1 ? 14 : wall < 0 ? 9 : 8;
        if (!grounded) return 6;
        int above = floor - feet;
        if (above >= 10) return 16;
        if (live > 0) return 11;
        if (feet <= groundRow + 2 && Math.Abs(colX * 16f + 16f - p.Center.X) > 24f) return 10;
        if (wall != 0 && wd > 0 && wd <= 8) return wall < 0 ? 8 : 9;
        if (wall != 0 && wd == 0) return 1;
        return p.Center.X < colX * 16f + 16f ? 2 : 3;
    }

    // ------------------------------------------------------------------ the oracle (beam search over options)

    /// <summary>
    /// BOSSPILOT_LEARN_ORACLE=beam: no learner; a beam search over the options from the start state, on the real kernel.
    /// Each level, every kept state tries every option that makes sense there (rolled for the option, then idle until
    /// its own sticks have gone off, as the shield does); a hurt or a death drops the child; the rest are ranked by rows
    /// gained less 0.15 a second of game time, the best `beam` kept (their states taken by a rerun). It says how fast the
    /// option set can go down at all, and its plans are demonstrations for the learner.
    /// </summary>
    private void Oracle(int beam)
    {
        Player p = Main.LocalPlayer;
        var world = new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2);
        KernelFork.State root = KernelFork.Take(world);
        var swAll = System.Diagnostics.Stopwatch.StartNew();
        int startFeet = Feet(p);
        var frontier = new List<(KernelFork.State S, List<int> Plan, int Ticks, int Feet, double Score)> { (root, [], 0, startFeet, 0) };
        (List<int> Plan, int Ticks, int Feet) bestEver = ([], 0, startFeet);
        var levels = new List<object>();
        int maxLevels = int.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_ORACLE_LEVELS"), out int ml) ? ml : 40;
        for (int level = 0; level < maxLevels && frontier.Count > 0; level++)
        {
            var children = new List<(int Parent, int Opt, int Var, int Ticks, int Feet, double Score)>();
            for (int pi = 0; pi < frontier.Count; pi++)
            {
                var node = frontier[pi];
                KernelFork.Restore(node.S);
                int mask = OptionMask(p);
                for (int o = 0; o < NOpt; o++)
                {
                    if ((mask >> o & 1) == 0) continue;
                    int nv = o == 16 ? LadVariants : 1;
                    for (int v = 0; v < nv; v++)
                    {
                        (bool ok, int ticks, int feet, int setUp) = OracleRoll(node.S, o, v, false, out _);
                        if (!ok) continue;
                        int t = node.Ticks + ticks;
                        // Rows gained plus what is set up below (the open gap and 6 rows a live stick under the feet, up to 30).
                        double score = 0.2 * (feet - startFeet) + 0.1 * setUp - 0.15 * t / 60.0;
                        children.Add((pi, o, v, t, feet, score));
                    }
                }
            }
            if (children.Count == 0) break;
            // Distinct by (feet, ticks) so the beam keeps different situations, best first.
            var keep = children.OrderByDescending(c => c.Score).GroupBy(c => (c.Feet, c.Ticks / 30)).Select(g => g.First()).Take(beam).ToList();
            var next = new List<(KernelFork.State, List<int>, int, int, double)>();
            foreach (var c in keep)
            {
                var parent = frontier[c.Parent];
                KernelFork.Restore(parent.S);
                OracleRoll(parent.S, c.Opt, c.Var, true, out KernelFork.State taken);
                if (taken == null) continue;
                var plan = new List<int>(parent.Plan) { c.Opt * 10 + c.Var };
                next.Add((taken, plan, c.Ticks, c.Feet, c.Score));
                if (c.Feet > bestEver.Feet || c.Feet == bestEver.Feet && c.Ticks < bestEver.Ticks) bestEver = (plan, c.Ticks, c.Feet);
            }
            frontier = next;
            var top = keep[0];
            levels.Add(new { level, children = children.Count, best_rows = top.Feet - startFeet, best_s = Math.Round(top.Ticks / 60.0, 1), wall_s = Math.Round(swAll.Elapsed.TotalSeconds) });
            Console.WriteLine($"[BossPilot] learn_shaft oracle: level {level} children {children.Count} best rows {top.Feet - startFeet} at {top.Ticks / 60.0:0.0} s ({swAll.Elapsed.TotalSeconds:0} s wall)");
            if (frontier.Any(f => f.Feet > Main.UnderworldLayer + 2)) break;
        }
        KernelFork.Restore(root);
        string json = JsonSerializer.Serialize(new
        {
            id = Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_ID"), beam, rows = bestEver.Feet - startFeet, seconds = Math.Round(bestEver.Ticks / 60.0, 1),
            hell = bestEver.Feet > Main.UnderworldLayer + 2, plan = bestEver.Plan.Select(x => OptionNames[x / 10] + (x / 10 == 16 ? $"#{x % 10}" : "")),
            levels, wall_s = Math.Round(swAll.Elapsed.TotalSeconds),
        });
        Console.WriteLine($"[BossPilot] learn_shaft oracle: {json}");
        Result = $"success: oracle {bestEver.Feet - startFeet} rows in {bestEver.Ticks / 60.0:0} s";
    }

    /// <summary>One option from `s` (then idle until its own sticks are gone): whether it stayed unhurt, its ticks, and the
    /// feet row at the option's end. With `take`, the state at the option's end is taken (nested in the rollout).</summary>
    private (bool Ok, int Ticks, int Feet, int SetUp) OracleRoll(KernelFork.State s, int o, int variant, bool take, out KernelFork.State taken)
    {
        Player p = Main.LocalPlayer;
        a0 = o;
        ladVar = variant;
        optFeet0 = Feet(p);
        optThrown = -1;
        optThrowDone = false;
        int end = -1, feetAtEnd = Feet(p), setUp = 0;
        KernelFork.State got = null;
        var world = new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2);
        KernelFork.Rollout r = KernelFork.Run(s, (pl, k) => { if (end < 0) OptionControl(pl, k); }, 660, (pl, k) =>
        {
            if (end < 0 && OptionDone(pl, k + 1))
            {
                end = k + 1;
                feetAtEnd = Feet(pl);
                int below = Main.projectile.Count(pr => pr.active && pr.owner == pl.whoAmI && pr.type == ProjectileID.Dynamite
                    && pr.Center.Y / 16f > Feet(pl) + 2 && Math.Abs(pr.Center.X - pl.Center.X) < 12 * 16);
                setUp = Math.Min(30, Gap(pl) + 6 * below);
                if (take) got = KernelFork.Take(world);
            }
            if (end < 0) return true;
            bool live = Main.projectile.Any(pr => pr.active && pr.owner == pl.whoAmI && pr.type == ProjectileID.Dynamite);
            return (live || k + 1 - end < 30) && k + 1 - end <= 330;
        });
        taken = got;
        if (end < 0) { end = r.Ticks; feetAtEnd = r.Pos.Count > 0 ? FeetRow(r.Pos[^1]) : feetAtEnd; }
        return (!r.Died && r.Hurt == 0, end, feetAtEnd, setUp);
    }

    private static int FeetRow(Vector2 pos) => (int)((pos.Y + 42f) / 16f);

    // ------------------------------------------------------------------ observation

    private static int Feet(Player p) => (int)(p.Bottom.Y / 16f);

    /// <summary>The tiles around the pilot (GridW columns, GridUp rows above the feet row to GridH - GridUp - 1 below), one byte a
    /// cell: 1 solid, 2 platform, 4 water or honey, 8 lava, 16 outside the world; and the vector (pilot, sticks, enemies, goal).</summary>
    private (byte[], float[]) Observation(Player p)
    {
        var g = new byte[GridW * GridH];
        int cx = (int)(p.Center.X / 16f), fy = Feet(p);
        for (int gy = 0; gy < GridH; gy++)
            for (int gx = 0; gx < GridW; gx++)
            {
                int x = cx - GridW / 2 + gx, y = fy - GridUp + gy;
                byte b;
                if (!WorldGen.InWorld(x, y, 1)) b = 16;
                else
                {
                    Tile t = Main.tile[x, y];
                    b = 0;
                    if (t.HasTile && t.TileType == TileID.Platforms) b |= 2;
                    else if (WorldGen.SolidTile(x, y)) b |= 1;
                    if (t.LiquidAmount > 64) b |= t.LiquidType == LiquidID.Lava ? (byte)8 : (byte)4;
                }
                g[gy * GridW + gx] = b;
            }
        var v = new float[NVec];
        float colC = colX * 16f + 16f;
        v[0] = p.velocity.X / 10f;
        v[1] = p.velocity.Y / 10f;
        v[2] = (p.Center.X - colC) / 160f;
        v[3] = p.Bottom.Y / 16f - fy;
        v[4] = p.statLife / (float)Math.Max(1, p.statLifeMax2);
        v[5] = p.statLifeMax2 / 200f;
        v[6] = p.immuneTime / 60f;
        v[7] = p.itemAnimation / 30f;
        v[8] = p.velocity.Y == 0f ? 1 : 0;
        v[9] = p.wet ? 1 : 0;
        v[10] = p.lavaWet ? 1 : 0;
        v[11] = p.armor.Skip(3).Take(7).Any(a => a.type == ItemID.FlyingCarpet) ? 1 : 0;
        v[12] = p.carpetTime / 300f;
        v[13] = p.GetJumpState(ExtraJump.CloudInABottle).Available ? 1 : 0;
        v[14] = p.GetJumpState(ExtraJump.SandstormInABottle).Available ? 1 : 0;
        v[15] = (fy - p.fallStart) / 50f;
        v[16] = p.inventory.Take(58).Where(i => i.type == ItemID.Dynamite).Sum(i => i.stack) / 250f;
        v[17] = p.inventory.Take(58).Where(i => i.createTile == TileID.Platforms).Sum(i => i.stack) / 100f;
        v[18] = (Main.UnderworldLayer - fy) / 1000f;
        v[19] = (fy - groundRow) / 1000f;
        v[20] = decision * K / (float)Math.Max(1, maxTicks);
        v[21] = Main.dayTime ? 0 : 1;
        for (int i = 0; i < 4; i++) v[22 + i] = wants[i];
        int k = 26;
        foreach (Projectile pr in Main.projectile.Where(pr => pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite)
                     .OrderBy(pr => Vector2.DistanceSquared(pr.Center, p.Center)).Take(8))
        {
            v[k++] = (pr.Center.X - p.Center.X) / 320f;
            v[k++] = (pr.Center.Y - p.Bottom.Y) / 800f;
            v[k++] = pr.velocity.X / 10f;
            v[k++] = pr.velocity.Y / 10f;
            v[k++] = pr.timeLeft / 300f;
        }
        k = 66;
        foreach (NPC n in Main.npc.Where(n => n.active && !n.friendly && n.damage > 0 && n.lifeMax > 5)
                     .OrderBy(n => Vector2.DistanceSquared(n.Center, p.Center)).Take(4))
        {
            v[k++] = (n.Center.X - p.Center.X) / 640f;
            v[k++] = (n.Center.Y - p.Center.Y) / 640f;
            v[k++] = n.velocity.X / 5f;
            v[k++] = n.velocity.Y / 5f;
            v[k++] = n.life / (float)Math.Max(1, n.lifeMax);
        }
        return (g, v);
    }

    // ------------------------------------------------------------------ the scripted expert (warm start)

    private int exLastThrow = -999, exPhase;

    /// <summary>
    /// The scripted expert (a warm start for the learner, and a baseline): a wall ladder kept outside the blast envelope
    /// measured on the kernel (hurt within 8 tiles sideways and feet -4..+8 rows over a stick, 10-12 when falling).
    /// The pilot hugs the nearer wall (a platform needs a solid tile beside it; a blasted crater is ~15 wide, so its
    /// middle has none). On a platform 10+ rows over the floor: a stick down every 45 ticks while fewer than 6 are live;
    /// once the floor is 16+ rows down, through the platform, falling along the wall, and a new platform 12 rows over the
    /// floor. On a floor with nothing live: a stick down, then up (the jump, both bottle jumps) and a platform at the wall
    /// past the apex; with no wall in reach (the surface), away 10+ tiles sideways until it has gone off. A live stick
    /// within 9 tiles sideways and less than 10 rows under the feet: up and a platform, or away sideways. Hostiles
    /// within 12 tiles: the weapon.
    /// </summary>
    private (int, int, int) Expert(Player p)
    {
        int feet = Feet(p), floor = FloorUnder(p), live = 0;
        Projectile near = null;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite)
            {
                live++;
                float rows = pr.Center.Y / 16f - feet;
                if (Math.Abs(pr.Center.X - p.Center.X) < 9 * 16 && rows > -5 && rows < 10 && (near == null || pr.timeLeft < near.timeLeft)) near = pr;
            }
        bool grounded = p.velocity.Y == 0f, onPlat = OnPlatform(p);
        bool canThrow = p.itemAnimation == 0 && decision - exLastThrow >= 45 / K && live < 6;
        int wall = WallSide(p, out int wallDist);
        int toWall = wallDist == 0 ? 1 : wall < 0 ? 0 : wall > 0 ? 2 : 1;
        bool stuck = grounded && Math.Abs(p.velocity.X) < 0.5f;
        float colC = colX * 16f + 16f;
        if (Hostile(p, 12) is not null && WeaponSlot(p) >= 0 && near == null) return (1, 0, 11);
        if (near != null)
        {
            // A blast is coming within reach: up the wall and a platform when one is beside, else away sideways.
            if (wall != 0 && wallDist <= 1) return (toWall, 2, !grounded && p.velocity.Y > 0.5f ? 10 : 0);
            int away = near.Center.X < p.Center.X ? 2 : 0;
            return (away, stuck ? 2 : 0, 0);
        }
        int above = floor - feet;
        if (grounded)
        {
            if (above >= 10)
            {
                // On a platform (or a ledge) high over the floor: sticks down, then down through it once the floor has gone.
                if (above > 16 && onPlat) return (toWall, 3, 0);
                if (canThrow) { exLastThrow = decision; return (1, 0, 1); }
                return (1, 0, 0);
            }
            if (live > 0) return (toWall, 0, 0);
            // Nothing live, on a floor: back to the column on the surface, then to its wall, then a stick at the feet.
            if (feet <= groundRow + 2 && Math.Abs(colC - p.Center.X) > 24f) return (3, stuck ? 2 : 0, 0);
            if (wall != 0 && wallDist > 0 && wallDist <= 8) return (toWall, stuck ? 2 : 0, 0);
            if (canThrow) { exLastThrow = decision; return (1, 0, 1); }
            return (1, 0, 0);
        }
        // Falling: along the wall, a platform 12 rows over the floor.
        if (p.velocity.Y > 0f && above <= 13) return (toWall, 0, 10);
        return (toWall, 0, 0);
    }

    /// <summary>The nearer wall beside the pilot's body rows within 10 tiles: -1 left, 1 right, 0 none; `dist` in tiles.</summary>
    private static int WallSide(Player p, out int dist)
    {
        int y0 = (int)(p.position.Y / 16f), y1 = (int)((p.Bottom.Y - 1) / 16f);
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        for (int d = 1; d <= 10; d++)
        {
            for (int y = y0; y <= y1; y++)
            {
                if (WorldGen.SolidTile(x0 - d, y)) { dist = d - 1; return -1; }
                if (WorldGen.SolidTile(x1 + d, y)) { dist = d - 1; return 1; }
            }
        }
        dist = 99;
        return 0;
    }

    private static bool OnPlatform(Player p)
    {
        if (p.velocity.Y != 0f) return false;
        int y = (int)(p.Bottom.Y / 16f), x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        for (int x = x0; x <= x1; x++)
            if (Main.tile[x, y] is { HasTile: true, TileType: TileID.Platforms }) return true;
        return false;
    }

    private static int FloorUnder(Player p)
    {
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        for (int y = (int)(p.Bottom.Y / 16f); y < Main.maxTilesY - 5; y++)
            for (int x = x0; x <= x1; x++)
                if (WorldGen.SolidTile(x, y)) return y;
        return Main.maxTilesY;
    }
}
