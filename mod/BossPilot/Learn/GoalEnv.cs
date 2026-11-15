using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using BossPilot.Campaign;
using BossPilot.Common.Combat;
using BossPilot.Common.Headless;

namespace BossPilot.Learn;

/// <summary>
/// "learn_goal": priced targets on the known map as a closed loop "code proposes futures, the engine previews, a chooser
/// picks" (learn/goal_loop.py is the chooser). The task card is data (the file BOSSPILOT_GOAL_CARD names, else the
/// step's own fields): the target kinds ("TileName" = had when the body is inside the game's own interaction reach of
/// the tile, never opened; "TileName:ItemName" = had when the item is in the bag) with their prices in seconds, prices
/// of single targets (x, y, kind, price), the radius scanned around the start, an episode's budget, the life floor, the
/// start mode (micro: a teleport, training only; route: where the checkpoint is), whether locked chests count, what the
/// pilot may spend, the price of a death. Each target has a cost-to-go table (CostToGo); the open targets are tags.
/// Every K ticks the proposers emit N candidates, each C chunks of K ticks: a chunk is a primitive (move left/none/
/// right, vertical none/tap/hold/down, use) or closed loop (the base policy: the tag's table downhill, and, when the
/// episode has it, a defence). A use is "the item in a slot at a cell or at a hostile"; what a slot does comes from its
/// item's own fields (Pace): the pickaxe at the first blocking cell in one of eight directions, at the tag's own tile
/// or at what the body sticks in (1-10); a block or platform under the feet, in the gap ahead at foot level or between
/// the body and what is coming (11-13); a swing, a shot or a throw at the nearest hostile the item reaches (14-16).
/// With previews on, one Take and a rollout per candidate (Restore between) give its summary after C*K ticks and again
/// after a base-policy tail. The chooser's pick has its first chunk executed for real. Episodes are KernelFork rollouts
/// from the step's start. Nothing here opens a chest or calls BossPilot.Explore (the fork holds the chests' contents,
/// but not that namespace's statics). The standing checks ride on every episode: the world's hash after the episode's
/// Restore and around the previews of every 50th decision (`leaks` of `leak_checks`), the picked candidate's first
/// chunk as previewed against the real ticks (`preview_misses`), and, when the trainer asks, the episode's picks played
/// again from the same start (flag 64, `replay_part`) or the previews run on a random stream that is not the real one
/// (flags 1024 and 2048).
/// </summary>
internal sealed class LearnGoalTask(CampaignSegment seg) : Step
{
    public const int NMax = 64, KT = 4, TF = 8, GW = 33, GH = 33, NV = 40, SumN = 16, TailN = 6, NProp = 8, NUse = 17;
    private const int MsgHello = 1, MsgDecide = 2, MsgPick = 3, MsgEnd = 4, MsgReset = 5, MsgShort = 6;
    private static int Env(string name, int d) => int.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_GOAL_" + name), out int v) ? v : d;
    /// <summary>Ticks a chunk, chunks a candidate, a table's half width, tiles of reach, the micro start's ring around
    /// its target (tiles) and its largest lower bound (seconds, 0 = half the budget), and the tiles either side of the
    /// pilot a decision's Take holds (0 = the whole world: the game's random tile updates and settling liquids write
    /// anywhere, and a smaller region let them through, so previews then changed the real episode).</summary>
    private static readonly int K = Env("K", 15), C = Env("CHUNKS", 5), Half = Env("HALF", 110), Reach = Env("REACH", 2),
        MicroMin = Env("MICRO_MIN", 40), MicroMax = Env("MICRO_MAX", 80), MaxLb = Env("MAX_LB", 0), Region = Env("REGION", 0);
    private static readonly int CF = 4 + 3 * C + SumN + TailN;
    /// <summary>The world's hash is checked around the previews of every LeakK-th decision (0 = never) and after every
    /// episode; CENSUS=1 also compares every static of the game after each episode with the start state's (1-2 s).</summary>
    private static readonly int LeakK = Env("LEAK_K", 50);
    private static readonly bool CensusOn = Env("CENSUS", 0) > 0;
    /// <summary>Round 1's behaviour, for one comparison run each: POT_OLD=1 the potential's -999 and negative worths (also
    /// the episode's flag 4096), REACH_OLD=1 a chest had within REACH tiles of the body, locked or not. SEED_RAND=0 leaves
    /// the game's random stream as the process has it (1: an episode starts it from its start seed, so the arms of a
    /// start share a stream in any process). RESEED: previews on a stream that is not the real one in every episode (1
    /// a stream a decision, 2 a stream a candidate).</summary>
    private static readonly bool PotOld = Env("POT_OLD", 0) > 0, ReachOld = Env("REACH_OLD", 0) > 0, SeedRand = Env("SEED_RAND", 1) > 0;
    private static readonly int Reseed = Env("RESEED", 0);

    private readonly record struct Kind(string Name, int Tile, int Item, float Price);
    /// <summary>A target: its tiles, its price, the anchors at which it is had (`Arrived`, the table's zero).</summary>
    private sealed class Target { public Rectangle Tiles, Arrived; public int Kind; public float Price; public bool Locked; public CostToGo Table; }
    private struct Prim { public byte Move, Vert, Use; }
    /// <summary>What would touch the body first: its box and velocity, the hostile (null: a projectile), ticks to it.</summary>
    private readonly record struct Foe(Rectangle Box, Vector2 Vel, NPC Npc, int T);

    /// <summary>A candidate future: `Open` open-loop chunks, closed loop (the base policy toward `Tag`) after them.</summary>
    private sealed class Cand
    {
        public int Proposer, Tag = -1, Open;
        public long After;
        public Prim[] Chunks = Enumerable.Repeat(new Prim { Move = 255, Vert = 255, Use = 255 }, C).ToArray();
        public float[] Sum = new float[SumN], Tail = new float[TailN];
    }

    /// <summary>What an episode has collected so far (copied for a preview, so the real episode's is never written).</summary>
    private sealed class Ep
    {
        public bool[] Open;
        public int[] Held, Got;
        public float Value;
        public int FirstTick = -1, FirstTag = -1, Tag = -1, Ax, Ay, Still;
        public Ep Copy() => new() { Open = (bool[])Open.Clone(), Held = (int[])Held.Clone(), Got = (int[])Got.Clone(), Value = Value, FirstTick = FirstTick, FirstTag = FirstTag, Tag = Tag, Ax = Ax, Ay = Ay, Still = Still };
    }

    private Kind[] kinds;
    // The card: targets that count, the locked ones that do not (watched all the same), single targets' prices.
    private readonly List<Target> targets = [], lockedOut = [];
    private readonly List<(int X, int Y, string Kind, float Price)> listed = [];
    private readonly HashSet<string> spend = [];
    private int radius, budget0, unmatched;
    private float deathS;
    private bool route, lockedOk;
    private List<Target> card = [];
    private Target[] watched = [];
    private bool[] oldSeen = [], newSeen = [];
    private Pace pace;
    private Ep ep;
    private Cand chosen, lastWin;
    private Random rng = new(1);
    private int now, maxTicks, floorLife, decisionTick, decisions, episodes, minLife, lastAnim, threatTicks, reseedCount;
    private long previewTicks, trajHash;
    private double previewMs, takeMs;
    // Picks by proposer, by the use kind of the pick's first chunk (none, dig, place, strike) and by its use; uses that started in
    // the real ticks (dig, place, swing, shot, throw); the bag's stacks at the start and at the last real tick (the row's
    // `spent` leaves the coin slots out).
    private readonly int[] picks = new int[NProp], usePicks = new int[4], useCodes = new int[NUse], uses = new int[5];
    private int[] stacks0 = [], types0 = [], stacks = [];
    // The trainer's settings for the next episode.
    private int startSeed = -1, nCand = 1, tail, budget, reseed;
    private bool previews, takeOnly, trace, stop, serving, shortlist, blind, twice, replaying, strikeOn, placeOn, defend, potOld;
    private int previewChecks, previewMisses, leakChecks, leaks;
    // The fork's standing checks: the world's hash at the start state, a census of the game's statics there (when asked),
    // the picks of the episode and the pilot's track tick by tick, for playing it again.
    private ulong world0;
    private Dictionary<string, KernelFork.Seen> censusAtStart;
    private readonly List<Cand> played = [];
    private readonly List<long> track = [];
    private string note = "";
    private BinaryWriter w;
    private BinaryReader rd;

    public override bool OwnsControls => true;
    public override string Mode => serving ? "learn_goal serving" : "learn_goal";
    public override object Detail => new { episodes, note };

    public override void Start(Player p)
    {
        Dictionary<string, float> prices = seg.Items.ToDictionary(kv => kv.Key, kv => (float)kv.Value);
        (radius, budget0, floorLife, route, lockedOk) = ((int)seg.Radius, (int)seg.MaxSeconds, seg.Count > 1 ? seg.Count : 0, seg.Mode == "route", ReachOld);
        if (Environment.GetEnvironmentVariable("BOSSPILOT_GOAL_CARD") is { Length: > 0 } path)
        {
            // The card file: every field is optional and stands for the step's own.
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement c = doc.RootElement;
            if (c.TryGetProperty("kinds", out JsonElement v)) prices = v.EnumerateObject().ToDictionary(k => k.Name, k => k.Value.GetSingle());
            if (c.TryGetProperty("radius", out v)) radius = v.GetInt32();
            if (c.TryGetProperty("budget_s", out v)) budget0 = v.GetInt32();
            if (c.TryGetProperty("life_floor", out v)) floorLife = v.GetInt32();
            if (c.TryGetProperty("start", out v)) route = v.GetString() == "route";
            if (c.TryGetProperty("locked", out v)) lockedOk |= v.GetBoolean();
            if (c.TryGetProperty("death_s", out v)) deathS = v.GetSingle();
            if (c.TryGetProperty("spend", out v)) spend.UnionWith(v.EnumerateArray().Select(x => x.GetString()));
            // Single targets' prices: a list, or a list per world seed.
            if (c.TryGetProperty("targets", out v))
            {
                if (v.ValueKind == JsonValueKind.Object) v = v.TryGetProperty(Main.ActiveWorldFileData.SeedText, out JsonElement mine) ? mine : default;
                if (v.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement t in v.EnumerateArray())
                        listed.Add((t.GetProperty("x").GetInt32(), t.GetProperty("y").GetInt32(), t.GetProperty("kind").GetString(), t.GetProperty("price").GetSingle()));
            }
        }
        if (Environment.GetEnvironmentVariable("BOSSPILOT_GOAL_PRICES") is { Length: > 0 } e)
            prices = e.Split(',').ToDictionary(s => s.Split('=')[0], s => float.Parse(s.Split('=')[1]));
        // A kind only single targets name: its other targets are worth nothing and stay off the card.
        foreach (var l in listed) prices.TryAdd(l.Kind, 0f);
        kinds = prices.Select(kv =>
        {
            string[] a = kv.Key.Split(':');
            return new Kind(kv.Key, TileID.Search.GetId(a[0]), a.Length > 1 ? ItemID.Search.GetId(a[1]) : 0, kv.Value);
        }).ToArray();
    }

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
        Player p = Main.LocalPlayer;
        TcpClient client = null;
        try
        {
            pace = new Pace(p, it => spend.Contains(ItemID.Search.GetName(it.type)));
            Scan(p);
            var whole = new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2);
            // A census runs the static constructors nothing had touched: before the start state is taken.
            if (CensusOn) KernelFork.Census();
            KernelFork.State s0 = KernelFork.Take(whole);
            world0 = KernelFork.WorldHash();
            // What a whole-world Take and a Restore cost here (the first Take also listed the game's statics).
            double takeMs0 = 0, restoreMs0 = 0, hashMs0 = 0;
            double[] takeParts0 = new double[4], restoreParts0 = new double[4];
            for (int i = -3; i < 10; i++)
            {
                // Three rounds unmeasured (the first compile the copiers), then ten; each Take writes over the copies
                // the round before gave back, as a decision's does.
                var t0 = Stopwatch.StartNew();
                KernelFork.Restore(s0);
                double restore = t0.Elapsed.TotalMilliseconds;
                using KernelFork.State again = KernelFork.Take(whole);
                t0.Restart();
                KernelFork.WorldHash();
                if (i < 0) continue;
                (restoreMs0, takeMs0, hashMs0) = (restoreMs0 + restore / 10, takeMs0 + again.TakeMs / 10, hashMs0 + t0.Elapsed.TotalMilliseconds / 10);
                for (int k = 0; k < 4; k++) (takeParts0[k], restoreParts0[k]) = (takeParts0[k] + again.TakeParts[k] / 10, restoreParts0[k] + KernelFork.RestoreParts[k] / 10);
            }
            // The census to compare with, after a first Restore: that one gives this mod's own objects on the pilot
            // fresh arrays and collections (KernelFork.PutGraph), which a census of Main.player sees once.
            if (CensusOn) censusAtStart = KernelFork.Census();
            string[] hp = (Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_ADDR") ?? "").Split(':');
            if (hp.Length != 2) throw new InvalidOperationException("BOSSPILOT_LEARN_ADDR not set");
            client = new TcpClient { NoDelay = true };
            client.Connect(hp[0], int.Parse(hp[1]));
            w = new BinaryWriter(client.GetStream());
            rd = new BinaryReader(client.GetStream());
            (int ax, int ay) = Anchor(p);
            Json(MsgHello, new
            {
                id = Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_ID") ?? "", seed = Main.ActiveWorldFileData.SeedText,
                k = K, chunks = C, nmax = NMax, kt = KT, tf = TF, gw = GW, gh = GH, nv = NV, cf = CF, sum_n = SumN, tail_n = TailN,
                kinds = kinds.Select(q => new { name = q.Name, tile = q.Tile, item = q.Item, price = q.Price }),
                targets = kinds.Select((q, i) => targets.Count(t => t.Kind == i)), start = new[] { ax, ay },
                pick = pace.PickSlot >= 0 ? p.inventory[pace.PickSlot].Name : null, pick_power = pace.PickPower, hit_ticks = pace.HitTicks,
                run_ticks = pace.RunTicks, up_ticks = pace.UpTicks, down_ticks = pace.DownTicks, jump_reach = pace.JumpReach,
                floor = floorLife, life = p.statLifeMax2, budget_s = budget0, take_ms = Math.Round(takeMs0, 2), restore_ms = Math.Round(restoreMs0, 2),
                world_hash_ms = Math.Round(hashMs0, 2), held_objects = s0.Objects, take_parts = takeParts0.Select(x => Math.Round(x, 2)), restore_parts = restoreParts0.Select(x => Math.Round(x, 2)), world = new[] { Main.maxTilesX, Main.maxTilesY }, night = !Main.dayTime,
                n_prop = NProp, n_use = NUse,
                // The card as read, the bag at the start and the slots the hands use.
                card = new
                {
                    radius, start = route ? "route" : "micro", locked = lockedOk, locked_out = lockedOut.Count, death_s = deathS, spend, listed = listed.Count, unmatched,
                    reach = ReachOld ? $"within {Reach} tiles" : $"the game's: tileRangeX {Player.tileRangeX}, tileRangeY {Player.tileRangeY}", pot_old = PotOld, seed_rand = SeedRand,
                },
                target_list = targets.Concat(lockedOut).Select(t => new { x = t.Tiles.X, y = t.Tiles.Y, kind = kinds[t.Kind].Name, price = t.Price, locked = t.Locked }),
                hands = new { pick = Named(p, pace.PickSlot), block = Named(p, pace.BlockSlot), top = Named(p, pace.TopSlot), melee = Named(p, pace.MeleeSlot), shot = Named(p, pace.ShotSlot), thrown = Named(p, pace.ThrownSlot) },
                bag = Enumerable.Range(0, 58).Where(i => !p.inventory[i].IsAir).Select(i => (i, it: p.inventory[i])).Select(q => new
                {
                    slot = q.i, name = ItemID.Search.GetName(q.it.type), q.it.stack, q.it.pick, tile = q.it.createTile, q.it.damage, melee = !q.it.noMelee, q.it.shoot,
                    q.it.shootSpeed, q.it.useAmmo, q.it.ammo, q.it.consumable, q.it.useTime, q.it.autoReuse,
                }),
            });
            ReadReset();
            while (!stop) Episode(s0);
            KernelFork.Restore(s0);
            Result = $"success: {episodes} episodes";
        }
        catch (Exception e)
        {
            Result = $"fail: {e.GetType().Name}: {e.Message}";
            Console.WriteLine($"[BossPilot] learn_goal: {e}");
        }
        finally
        {
            client?.Close();
        }
    }

    private static string Named(Player p, int slot) => slot < 0 ? null : $"{slot}: {ItemID.Search.GetName(p.inventory[slot].type)} x{p.inventory[slot].stack}";

    /// <summary>The targets: every object of a priced tile type within the card's radius of the start (an object = the
    /// connected cells of one type). Its price is its own when the card lists it, else its kind's; one worth nothing
    /// is left out, a locked one (the game's own Chest.IsLocked) is watched but stays off the card unless the card
    /// says locked ones count.</summary>
    private void Scan(Player p)
    {
        (int cx, int cy) = Anchor(p);
        int r = radius;
        var hit = new HashSet<int>();
        var seen = new HashSet<Point>();
        for (int x = Math.Max(10, cx - r); x <= Math.Min(Main.maxTilesX - 11, cx + r); x++)
            for (int y = Math.Max(10, cy - r); y <= Math.Min(Main.maxTilesY - 11, cy + r); y++)
            {
                if (!Main.tile[x, y].HasTile) continue;
                int type = Main.tile[x, y].TileType, k = Array.FindIndex(kinds, q => q.Tile == type);
                if (k < 0 || !seen.Add(new Point(x, y))) continue;
                var tiles = new Rectangle(x, y, 1, 1);
                var todo = new Stack<Point>([new Point(x, y)]);
                while (todo.TryPop(out Point c))
                {
                    tiles = Rectangle.Union(tiles, new Rectangle(c.X, c.Y, 1, 1));
                    for (int m = 0; m < 4; m++)
                    {
                        var n = new Point(c.X + CostToGo.Moves[m].Dx, c.Y + CostToGo.Moves[m].Dy);
                        if (Main.tile[n.X, n.Y].HasTile && Main.tile[n.X, n.Y].TileType == type && seen.Add(n)) todo.Push(n);
                    }
                }
                var near = new Rectangle(tiles.X - 1, tiles.Y - 1, tiles.Width + 2, tiles.Height + 2);
                int li = listed.FindIndex(l => l.Kind == kinds[k].Name && near.Contains(l.X, l.Y));
                var t = new Target
                {
                    Tiles = tiles, Kind = k, Price = li >= 0 ? listed[li].Price : kinds[k].Price, Locked = Chest.IsLocked(x, y),
                    Arrived = kinds[k].Item > 0 || ReachOld ? CostToGo.Within(tiles, Reach) : CostToGo.InUse(tiles),
                };
                if (li >= 0) hit.Add(li);
                if (t.Price > 0f) (t.Locked && !lockedOk ? lockedOut : targets).Add(t);
            }
        unmatched = listed.Count - hit.Count;
        watched = targets.Concat(lockedOut).Where(t => kinds[t.Kind].Item == 0).ToArray();
    }

    private void Json(int type, object o)
    {
        byte[] b = JsonSerializer.SerializeToUtf8Bytes(o);
        w.Write(type);
        w.Write(b.Length);
        w.Write(b);
        w.Flush();
    }

    /// <summary>The trainer's settings for the next episode: the start (a micro start's seed, -1 = the step's own start),
    /// candidates a decision, tail ticks, flags (1 stop, 2 previews, 4 trace, 8 a Take and a Restore a decision with no
    /// preview: a check of what those alone do to the episode, 16 shortlist: the candidates are sent unpreviewed, the
    /// chooser names the ones to preview and picks among those, 32 blind: a preview does not write the base policy's
    /// chunks into its candidate, so the candidates stay what a run with no previews proposes, 64 twice: the fork's
    /// standing check, the episode's picks are played again from the same start with no previews and the row says at
    /// which tick the pilot's track parted, -1 = never; what the episode's hands and base policy have: 128 strike, 256
    /// place, 512 the defence and the evading candidates; 1024 and 2048 the previews on a random stream that is not the
    /// real one, one a decision or one a candidate; 4096 round 1's potential) and the budget in seconds (0 = the
    /// card's).</summary>
    private void ReadReset()
    {
        if (rd.ReadInt32() != MsgReset) throw new IOException("expected a reset");
        startSeed = rd.ReadInt32();
        nCand = Math.Clamp(rd.ReadInt32(), 1, NMax);
        tail = rd.ReadInt32();
        int flags = rd.ReadInt32();
        budget = rd.ReadInt32();
        if (budget <= 0) budget = budget0;
        stop = (flags & 1) != 0;
        previews = (flags & 2) != 0;
        trace = (flags & 4) != 0;
        takeOnly = (flags & 8) != 0;
        shortlist = (flags & 16) != 0;
        blind = (flags & 32) != 0;
        twice = (flags & 64) != 0;
        strikeOn = (flags & 128) != 0;
        placeOn = (flags & 256) != 0;
        defend = (flags & 512) != 0;
        reseed = (flags & 2048) != 0 ? 2 : (flags & 1024) != 0 ? 1 : Reseed;
        potOld = PotOld || (flags & 4096) != 0;
    }

    // ------------------------------------------------------------------ an episode

    private void Episode(KernelFork.State s0)
    {
        Player p = Main.LocalPlayer;
        episodes++;
        played.Clear();
        leakChecks = leaks = 0;
        (int cluster, float[] lbs, int life0) = Begin(s0, p);
        (int ax, int ay) = (ep.Ax, ep.Ay);
        var sw = Stopwatch.StartNew();
        Decide(p, 0);
        if (stop) return;
        KernelFork.Rollout r = KernelFork.Run(s0, (pl, t) => Act(pl, chosen, t - decisionTick, false), maxTicks, Observe);
        if (stop) return;
        var end = JsonSerializer.SerializeToNode(new
        {
            id = Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_ID"), seed = Main.ActiveWorldFileData.SeedText, start_seed = startSeed,
            micro = cluster >= 0, start = new[] { ax, ay }, cluster, card = card.Count, lb_s = lbs.Length > 0 ? lbs[0] : -1f,
            lb_first_s = ep.FirstTag >= 0 ? lbs[ep.FirstTag] : -1f, first_kind = ep.FirstTag >= 0 ? kinds[card[ep.FirstTag].Kind].Name : null,
            end = r.Died ? "died" : Array.IndexOf(ep.Open, true) < 0 ? "done" : "time", ticks = r.Ticks, value = ep.Value,
            // A death's price is the card's and stands apart: `value` is what was collected, death or not.
            died = r.Died, death_cost = r.Died ? deathS : 0f,
            got = kinds.Select((q, i) => ep.Got[i]), first_tick = ep.FirstTick, hits = r.Hurts.Count, life_lost = r.Hurt, min_life = minLife, life0,
            hurts = r.Hurts.Select(h => new { h.Tick, h.Damage, h.By }), decisions, n = nCand, tail, previews,
            strike = strikeOn, place = placeOn, defend, reseed, pot_old = potOld,
            preview_ticks = previewTicks, preview_ms = Math.Round(previewMs), take_ms = Math.Round(takeMs), ms = Math.Round(sw.Elapsed.TotalMilliseconds),
            picks, use_picks = usePicks, use_codes = useCodes, uses, threat_ticks = threatTicks,
            spent = Enumerable.Range(0, 58).Where(i => i is < 50 or > 53 && types0[i] > 0 && stacks[i] < stacks0[i]).GroupBy(i => ItemID.Search.GetName(types0[i])).ToDictionary(g => g.Key, g => g.Sum(i => stacks0[i] - stacks[i])),
            // Chests (locked ones too) the body came to in the real ticks, by round 1's rule and by the game's reach.
            reach_old = oldSeen.Count(b => b), reach_new = newSeen.Count(b => b),
            reach_old_locked = watched.Where((t, i) => t.Locked && oldSeen[i]).Count(), reach_new_locked = watched.Where((t, i) => t.Locked && newSeen[i]).Count(),
            preview_checks = previewChecks, preview_misses = previewMisses, traj = trajHash.ToString("x"), night = !Main.dayTime,
        })!.AsObject();
        // The fork's standing checks, after the episode's own Restore: the world's tiles and chests as at the start
        // state, every static of the game too (when asked), and the same picks played again giving the same track.
        leakChecks++;
        if (KernelFork.WorldHash() != world0) leaks++;
        if (censusAtStart != null)
        {
            List<string> diff = KernelFork.CensusDiff(censusAtStart, KernelFork.Census()).Where(n => !n.StartsWith("BossPilot") && !n.Contains("upTimer")).ToList();
            end["census_diff"] = diff.Count;
            if (diff.Count > 0) Console.WriteLine($"[BossPilot] learn_goal e{episodes}: {diff.Count} statics of the game differ from the start state after the restore: {string.Join(" ", diff.Take(60))}");
        }
        if (twice)
        {
            long[] first = [.. track];
            replaying = true;
            Begin(s0, p);
            Decide(p, 0);
            KernelFork.Run(s0, (pl, t) => Act(pl, chosen, t - decisionTick, false), maxTicks, Observe);
            replaying = false;
            int n = Math.Min(first.Length, track.Count), part = first.Length == track.Count ? -1 : n;
            for (int i = n - 1; i >= 0; i--)
                if (first[i] != track[i]) part = i;
            end["replay_part"] = part;
            leakChecks++;
            if (KernelFork.WorldHash() != world0) leaks++;
        }
        end["leak_checks"] = leakChecks;
        end["leaks"] = leaks;
        Json(MsgEnd, end);
        ReadReset();
    }

    /// <summary>An episode's start: the step's start state again, the micro start, the card, the counters.</summary>
    private (int Cluster, float[] Lbs, int Life0) Begin(KernelFork.State s0, Player p)
    {
        KernelFork.Restore(s0);
        rng = new Random(startSeed * 7919 + 17);
        maxTicks = budget * 60;
        int cluster = startSeed >= 0 && !route ? Micro(p, startSeed) : -1;
        // The game's random stream from the start seed: the arms of a start then share it, in this process or another.
        if (SeedRand && startSeed >= 0)
        {
            Main._rand.SetSeed(unchecked(startSeed * 1000003 + 271));
            WorldGen._genRand.SetSeed(unchecked(startSeed * 31337 + 7));
        }
        (int ax, int ay) = Anchor(p);
        // The card: the targets whose tables cover the start, nearest (by cost-to-go) first. Tables are of the start
        // state's tiles (every episode starts from them), so they are built here and kept.
        card = targets.Where(t => Math.Abs(t.Tiles.Center.X - ax) <= Half - 15 && Math.Abs(t.Tiles.Center.Y - ay) <= Half - 15).ToList();
        foreach (Target t in card) t.Table ??= new CostToGo(t.Arrived, t.Tiles.Center, Half, pace);
        card = card.Where(t => !float.IsInfinity(t.Table.At(ax, ay))).OrderBy(t => t.Table.At(ax, ay)).Take(12).ToList();
        now = decisions = 0;
        ep = new Ep
        {
            Open = Enumerable.Repeat(true, card.Count).ToArray(), Held = kinds.Select(q => q.Item > 0 ? Count(p, q.Item) : 0).ToArray(),
            Got = new int[kinds.Length], Ax = ax, Ay = ay,
        };
        previewTicks = previewChecks = previewMisses = 0;
        previewMs = takeMs = 0;
        trajHash = 17;
        minLife = p.statLife;
        Array.Clear(picks);
        Array.Clear(usePicks);
        Array.Clear(useCodes);
        Array.Clear(uses);
        (oldSeen, newSeen) = (new bool[watched.Length], new bool[watched.Length]);
        stacks0 = p.inventory.Take(58).Select(it => it.stack).ToArray();
        types0 = p.inventory.Take(58).Select(it => it.type).ToArray();
        stacks = (int[])stacks0.Clone();
        lastAnim = threatTicks = reseedCount = 0;
        lastWin = null;
        track.Clear();
        return (cluster, card.Select(t => t.Table.At(ax, ay) / 60f).ToArray(), p.statLife);
    }

    /// <summary>A micro-episode start (training only): the pilot put on a random standing place in the ring around a random
    /// target, with that target's lower bound under the limit. Returns the target, -1 when no place was found.</summary>
    private int Micro(Player p, int seed)
    {
        var r = new Random(seed);
        float maxLb = MaxLb > 0 ? MaxLb : budget / 2f;
        for (int a = 0; a < 30 && targets.Count > 0; a++)
        {
            int ti = r.Next(targets.Count);
            Target t = targets[ti];
            t.Table ??= new CostToGo(t.Arrived, t.Tiles.Center, Half, pace);
            for (int i = 0; i < 200; i++)
            {
                double ang = r.NextDouble() * Math.PI * 2, d = MicroMin + r.NextDouble() * (MicroMax - MicroMin);
                int x = t.Tiles.Center.X + (int)(Math.Cos(ang) * d), y = t.Tiles.Center.Y + (int)(Math.Sin(ang) * d);
                float lb = t.Table.At(x, y) / 60f;
                if (float.IsInfinity(lb) || lb > maxLb || lb < 2f || CostToGo.Body(x, y, pace.Dig) != 0f || !(Pace.Floor(x, y + 1) || Pace.Floor(x + 1, y + 1))) continue;
                p.position = new Vector2(x * 16 + 6, (y + 1) * 16 - p.height);
                p.velocity = Vector2.Zero;
                p.fallStart = p.fallStart2 = (int)(p.position.Y / 16f);
                return ti;
            }
        }
        return -1;
    }

    private bool Observe(Player p, int tick)
    {
        trajHash = Mix(trajHash, p);
        track.Add(trajHash);
        now = tick + 1;
        minLife = Math.Min(minLife, p.statLife);
        // The real ticks' own counts: uses that started, by what the item in the hand is; the bag; ticks with something
        // a second from the body; chests come to by the old rule and by the game's.
        if (p.itemAnimation > lastAnim)
        {
            Item it = p.inventory[p.selectedItem];
            uses[it.createTile >= 0 ? 1 : p.selectedItem == pace.PickSlot ? 0 : !it.noMelee ? 2 : it.consumable ? 4 : 3]++;
        }
        lastAnim = p.itemAnimation;
        for (int i = 0; i < 58; i++) stacks[i] = p.inventory[i].type == types0[i] ? p.inventory[i].stack : 0;
        if (now % 4 == 0 && Threat(p, 60) != null) threatTicks += 4;
        var within = new Rectangle((int)p.position.X - Reach * 16, (int)p.position.Y - Reach * 16, p.width + Reach * 32, p.height + Reach * 32);
        for (int i = 0; i < watched.Length; i++)
        {
            Rectangle tl = watched[i].Tiles;
            if (Math.Abs(tl.Center.X * 16 - p.Center.X) > 400f || Math.Abs(tl.Center.Y * 16 - p.Center.Y) > 400f) continue;
            oldSeen[i] |= within.Intersects(new Rectangle(tl.X * 16, tl.Y * 16, tl.Width * 16, tl.Height * 16));
            newSeen[i] |= InUse(p, watched[i]);
        }
        Check(p);
        if (Array.IndexOf(ep.Open, true) < 0 || now >= maxTicks) return false;
        if (now - decisionTick >= K) Decide(p, now);
        return !stop;
    }

    // ------------------------------------------------------------------ targets, tags and their worth

    private static long Mix(long h, Player p)
    {
        foreach (float f in new[] { p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.statLife })
            h = (h ^ BitConverter.SingleToInt32Bits(f)) * 1099511628211L;
        return h;
    }

    private static (int, int) Anchor(Player p) => ((int)Math.Floor((p.position.X + 3f) / 16f), (int)Math.Floor((p.position.Y + p.height - 1f) / 16f));

    private static int Count(Player p, int type)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (p.inventory[i].type == type) n += p.inventory[i].stack;
        return n;
    }

    private static float Sec(float ticks) => float.IsInfinity(ticks) ? 999f : ticks / 60f;

    /// <summary>A tile of the target that still stands.</summary>
    private Point? LiveTile(Target t)
    {
        for (int x = t.Tiles.Left; x < t.Tiles.Right; x++)
            for (int y = t.Tiles.Top; y < t.Tiles.Bottom; y++)
                if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == kinds[t.Kind].Tile) return new Point(x, y);
        return null;
    }

    /// <summary>The target's item lying in the world within 20 tiles of it (its tile was broken).</summary>
    private Item Dropped(Target t) => Main.item.Where(it => it.active && it.type == kinds[t.Kind].Item
        && Vector2.DistanceSquared(it.Center, t.Tiles.Center.ToVector2() * 16f) < 320f * 320f).MinBy(it => Vector2.DistanceSquared(it.Center, Main.LocalPlayer.Center));

    /// <summary>What a tag is worth from an anchor, in seconds: its price (when it can be had in the time left) less its
    /// cost-to-go. The potential of a state is the best open tag's worth; the base policy follows that tag.</summary>
    private float Worth(int i, int ax, int ay)
    {
        float s = card[i].Table.At(ax, ay) / 60f;
        return float.IsInfinity(s) ? float.NegativeInfinity : (s <= (maxTicks - now) / 60f ? card[i].Price : 0f) - s;
    }

    /// <summary>The open tag worth most; the current one is kept while it is within 2 s of the best.</summary>
    private int BestTag(Player p, int cur)
    {
        (int ax, int ay) = Anchor(p);
        int best = -1;
        float bv = float.NegativeInfinity, cv = float.NegativeInfinity;
        for (int i = 0; i < card.Count; i++)
        {
            if (!ep.Open[i]) continue;
            float v = Worth(i, ax, ay);
            if (v > bv) { bv = v; best = i; }
            if (i == cur) cv = v;
        }
        return cv >= bv - 2f && !float.IsNegativeInfinity(cv) ? cur : best;
    }

    /// <summary>The potential of a state, in seconds: what the best open tag is still worth from here, never under 0 (a
    /// target out of time or off every table is worth nothing, not a debt). Round 1's (`potOld`) was -999 with open
    /// targets and none on a table, and the best tag's worth even when negative: a teacher scoring with it would
    /// rather stand next to a target than take it.</summary>
    private float Potential(Player p)
    {
        int b = BestTag(p, -1);
        (int ax, int ay) = Anchor(p);
        if (potOld) return b >= 0 ? Worth(b, ax, ay) : Array.IndexOf(ep.Open, true) < 0 ? 0f : -999f;
        return b >= 0 ? Math.Max(0f, Worth(b, ax, ay)) : 0f;
    }

    /// <summary>The body inside the game's own interaction reach of one of the target's tiles (what lets a player open a
    /// chest: Player.IsInTileInteractionRange with the player's tile range).</summary>
    private static bool InUse(Player p, Target t)
    {
        for (int x = t.Tiles.Left; x < t.Tiles.Right; x++)
            for (int y = t.Tiles.Top; y < t.Tiles.Bottom; y++)
                if (p.IsInTileInteractionRange(x, y, TileReachCheckSettings.Simple)) return true;
        return false;
    }

    private void Collect(int i)
    {
        ep.Open[i] = false;
        ep.Value += card[i].Price;
        ep.Got[card[i].Kind]++;
        if (ep.FirstTick < 0) { ep.FirstTick = now; ep.FirstTag = i; }
    }

    /// <summary>End of a tick (real or previewed): what was collected. An item kind: its count in the bag rose (the
    /// nearest open target of the kind is the one); a reach kind: the body inside the game's reach of its tiles.</summary>
    private void Check(Player p)
    {
        (int ax, int ay) = Anchor(p);
        if (ax != ep.Ax || ay != ep.Ay || p.itemAnimation > 0) { ep.Ax = ax; ep.Ay = ay; ep.Still = 0; }
        else ep.Still++;
        for (int k = 0; k < kinds.Length; k++)
        {
            if (kinds[k].Item == 0) continue;
            int held = Count(p, kinds[k].Item);
            for (int n = ep.Held[k]; n < held; n++)
            {
                int best = -1;
                float bd = float.MaxValue;
                for (int i = 0; i < card.Count; i++)
                    if (ep.Open[i] && card[i].Kind == k && Vector2.DistanceSquared(card[i].Tiles.Center.ToVector2() * 16f, p.Center) is float d && d < bd) { best = i; bd = d; }
                if (best >= 0) Collect(best);
            }
            ep.Held[k] = held;
        }
        var body = new Rectangle((int)p.position.X - Reach * 16, (int)p.position.Y - Reach * 16, p.width + Reach * 32, p.height + Reach * 32);
        for (int i = 0; i < card.Count; i++)
        {
            if (!ep.Open[i]) continue;
            Target t = card[i];
            if (kinds[t.Kind].Item == 0)
            {
                if (ReachOld ? body.Intersects(new Rectangle(t.Tiles.X * 16, t.Tiles.Y * 16, t.Tiles.Width * 16, t.Tiles.Height * 16)) : InUse(p, t)) Collect(i);
            }
            // Its tile gone and its item nowhere near: lost (closed with nothing).
            else if (now % 30 == 0 && LiveTile(t) == null && Dropped(t) == null) ep.Open[i] = false;
        }
        if (ep.Tag < 0 || !ep.Open[ep.Tag]) ep.Tag = BestTag(p, -1);
    }

    // ------------------------------------------------------------------ primitives and the base policy

    private bool Blocks(int x, int y) => Pace.Solid(x, y) && !float.IsInfinity(pace.Dig(x, y));

    private int LiveGap(int x, int y) => CostToGo.Gap(pace, x, y, pace.Dig, Pace.Floor);

    /// <summary>What the body sticks in, when the game says it does (Player.stickyBreak counts up): a tile over the body
    /// that does not block it and that the pickaxe breaks in one hit (a web, by the game's own damage table).</summary>
    private Point? StickCell(Player p)
    {
        if (p.stickyBreak <= 0) return null;
        for (int x = (int)(p.position.X / 16f); x <= (int)((p.position.X + p.width - 1) / 16f); x++)
            for (int y = (int)(p.position.Y / 16f); y <= (int)((p.position.Y + p.height - 1) / 16f); y++)
                if (WorldGen.InWorld(x, y, 2) && !Pace.Floor(x, y) && pace.Damage(x, y) >= 100) return new Point(x, y);
        return null;
    }

    /// <summary>The cell inside the reach of the item in the slot (the game's own test for tools and for placing).</summary>
    private static bool InRange(Player p, Point c, int slot)
    {
        if (slot < 0) return false;
        Item it = p.inventory[slot];
        int boost = it.tileBoost + (it.createTile >= 0 ? p.blockRange : 0);
        return p.position.X / 16f - Player.tileRangeX - boost <= c.X && (p.position.X + p.width) / 16f + Player.tileRangeX + boost - 1f >= c.X
            && p.position.Y / 16f - Player.tileRangeY - boost <= c.Y && (p.position.Y + p.height) / 16f + Player.tileRangeY + boost - 2f >= c.Y;
    }

    private static bool Has(Player p, int slot) => slot >= 0 && !p.inventory[slot].IsAir;

    /// <summary>A cell the game lets a tile go into from the slot: empty, in reach, nobody in it, and something to hold on
    /// to (a solid neighbour, or a wall behind it or behind a neighbour).</summary>
    private static bool Placeable(Player p, Point c, int slot)
    {
        if (!Has(p, slot) || !WorldGen.InWorld(c.X, c.Y, 5) || !InRange(p, c, slot) || !Collision.EmptyTile(c.X, c.Y)) return false;
        if (Main.tile[c.X, c.Y].WallType > 0) return true;
        for (int m = 0; m < 4; m++)
        {
            Tile n = Main.tile[c.X + CostToGo.Moves[m].Dx, c.Y + CostToGo.Moves[m].Dy];
            if (n.HasTile && Main.tileSolid[n.TileType] || n.WallType > 0) return true;
        }
        return false;
    }

    /// <summary>The row right under the feet (the floor's own row when the body stands).</summary>
    private static int FootRow(Player p) => (int)((p.position.Y + p.height + 15.9f) / 16f);

    /// <summary>Where a tile makes a floor for the body: 11 under the feet while in the air (a pillar grows from there),
    /// 12 the first cell with no floor ahead at foot level (a bridge), 13 a wall: the lowest free cell of the column
    /// between the body and what is coming.</summary>
    private Point? PlaceCell(Player p, Prim pr, int slot)
    {
        (int ax, int ay) = Anchor(p);
        int row = FootRow(p), mid = (int)(p.Center.X / 16f);
        if (pr.Use == 11)
        {
            if (p.velocity.Y == 0f) return null;
            foreach (int x in new[] { mid, mid == ax ? ax + 1 : ax })
                if (Placeable(p, new Point(x, row), slot)) return new Point(x, row);
            return null;
        }
        if (pr.Use == 12)
        {
            int dir = pr.Move == 0 ? -1 : pr.Move == 2 ? 1 : p.direction;
            for (int i = 0, x = dir > 0 ? ax + 1 : ax; i < 4; i++, x += dir)
                if (!Pace.Floor(x, row)) return Placeable(p, new Point(x, row), slot) ? new Point(x, row) : null;
            return null;
        }
        if (Threat(p, 90) is not { } th) return null;
        int side = th.Box.Center.X > p.Center.X ? 1 : -1, wx = side > 0 ? ax + 2 : ax - 1;
        for (int y = ay; y >= ay - 2; y--)
            if (!Pace.Solid(wx, y)) return Placeable(p, new Point(wx, y), slot) ? new Point(wx, y) : null;
        return null;
    }

    /// <summary>What would touch the body first within `horizon` ticks, by velocities alone (straight lines, the pilot's
    /// own motion taken off): a hostile that hurts on contact or a hostile projectile. One that tiles stop counts only
    /// with a free line to the body.</summary>
    private static Foe? Threat(Player p, int horizon)
    {
        Foe? first = null;
        Rectangle body = p.Hitbox;
        void See(Rectangle box, Vector2 vel, NPC npc, bool through)
        {
            Vector2 rel = vel - p.velocity;
            float far = (Math.Abs(rel.X) + Math.Abs(rel.Y)) * horizon + 80f;
            if (Math.Abs(box.Center.X - body.Center.X) > far || Math.Abs(box.Center.Y - body.Center.Y) > far) return;
            for (int t = 0; t <= horizon && (first == null || t < first.Value.T); t += 4)
            {
                Rectangle b = box;
                b.Offset((int)(rel.X * t), (int)(rel.Y * t));
                b.Inflate(4, 4);
                if (!b.Intersects(body)) continue;
                if (through || Collision.CanHit(box.Location.ToVector2(), box.Width, box.Height, p.position, p.width, p.height)) first = new Foe(box, vel, npc, t);
                return;
            }
        }
        for (int i = 0; i < Main.maxNPCs; i++)
        {
            NPC n = Main.npc[i];
            if (n.active && !n.friendly && n.damage > 0 && n.life > 0) See(n.Hitbox, n.velocity, n, n.noTileCollide);
        }
        for (int i = 0; i < Main.maxProjectiles; i++)
        {
            Projectile pr = Main.projectile[i];
            if (pr.active && pr.hostile && pr.damage > 0) See(pr.Hitbox, pr.velocity, null, !pr.tileCollide);
        }
        return first;
    }

    /// <summary>The hostile inside the reach of a strike: 14 the swing of the melee item (its box around the body), 15 and
    /// 16 a shot or a throw (a free line, and no further than the shot flies in 45 ticks).</summary>
    private bool Reaches(Player p, NPC n, int use)
    {
        int slot = use == 14 ? pace.MeleeSlot : use == 15 ? pace.ShotSlot : pace.ThrownSlot;
        if (!Has(p, slot) || !n.active || !n.CanBeChasedBy()) return false;
        Item it = p.inventory[slot];
        if (use == 14)
        {
            float w = 32f * p.GetAdjustedItemScale(it);
            Rectangle r = p.Hitbox;
            r.Inflate((int)(w * 1.2f), (int)(w * 0.75f));
            return r.Intersects(n.Hitbox);
        }
        float speed = it.shootSpeed;
        if (it.useAmmo > 0)
        {
            if (p.ChooseAmmo(it) is not Item ammo) return false;
            speed += ammo.shootSpeed;
        }
        return Vector2.Distance(p.Center, n.Center) < Math.Max(1f, speed) * 45f && Collision.CanHitLine(p.position, p.width, p.height, n.position, n.width, n.height);
    }

    /// <summary>The strike that reaches the hostile now (the swing first), 0 = none.</summary>
    private int StrikeUse(Player p, NPC n)
    {
        for (int use = 14; use <= 16; use++)
            if (Reaches(p, n, use)) return use;
        return 0;
    }

    private static int UseKind(int use) => use == 0 || use > 16 ? 0 : use <= 10 ? 1 : use <= 13 ? 2 : 3;

    /// <summary>The hand of a use at this tick: the slot, the world point the cursor goes to and, for a strike, the
    /// hostile (the nearest the item reaches); null when the use has nothing to do now.</summary>
    private (int Slot, Vector2 At, NPC Foe)? Hand(Player p, Prim pr, int tag)
    {
        (int ax, int ay) = Anchor(p);
        static Vector2 Mid(Point c) => new(c.X * 16 + 8, c.Y * 16 + 8);
        if (pr.Use <= 10)
        {
            Point? cell = pr.Use < 9 ? DigCell(ax, ay, pr.Use - 1) : pr.Use == 10 ? StickCell(p)
                : tag >= 0 && tag < card.Count && ep.Open[tag] && kinds[card[tag].Kind].Item > 0 ? LiveTile(card[tag]) : null;
            return cell is Point c && InRange(p, c, pace.PickSlot) ? (pace.PickSlot, Mid(c), (NPC)null) : null;
        }
        if (pr.Use <= 13)
        {
            // A floor is a platform when the bag has one (a body passes it from below), a wall is a block.
            int slot = pr.Use < 13 && Has(p, pace.TopSlot) ? pace.TopSlot : pace.BlockSlot;
            return placeOn && PlaceCell(p, pr, slot) is Point c ? (slot, Mid(c), (NPC)null) : null;
        }
        if (!strikeOn || pr.Use > 16) return null;
        NPC foe = null;
        for (int i = 0; i < Main.maxNPCs; i++)
        {
            NPC n = Main.npc[i];
            if (n.active && !n.friendly && Vector2.DistanceSquared(n.Center, p.Center) < (foe == null ? 1e7f : Vector2.DistanceSquared(foe.Center, p.Center)) && Reaches(p, n, pr.Use)) foe = n;
        }
        return foe == null ? null : (pr.Use == 14 ? pace.MeleeSlot : pr.Use == 15 ? pace.ShotSlot : pace.ThrownSlot, foe.Center, foe);
    }

    /// <summary>The first cell the pickaxe has to clear for the move `m` from the anchor: the row the body newly covers
    /// (above or below), then the column ahead top down (a level move looks one column further).</summary>
    private Point? DigCell(int ax, int ay, int m)
    {
        (int dx, int dy) = CostToGo.Moves[m];
        if (dy != 0)
        {
            int ry = dy > 0 ? ay + 1 : ay - 3;
            for (int x = dx > 0 ? ax + 1 : ax; x <= (dx < 0 ? ax : ax + 1); x++)
                if (Blocks(x, ry)) return new Point(x, ry);
        }
        for (int ahead = 0; dx != 0 && ahead < (dy == 0 ? 2 : 1); ahead++)
            for (int y = ay - 2 + dy; y <= ay + dy; y++)
                if (Blocks((dx > 0 ? ax + 2 : ax - 1) + ahead * dx, y)) return new Point((dx > 0 ? ax + 2 : ax - 1) + ahead * dx, y);
        return null;
    }

    /// <summary>
    /// The base policy for one tick: the tag's table downhill. Of the eight moves from the anchor, the one with the least
    /// (cost now, on the live tiles) + (table at the neighbour); its blocking cells are dug, then it is walked, jumped
    /// (fresh presses at the apex for the extra jumps) or dropped. The tag's own tile is hit as soon as the pickaxe
    /// reaches it; when it is gone the walk is to its dropped item.
    /// </summary>
    private Prim BasePrim(Player p, int tag)
    {
        var pr = new Prim { Move = 1 };
        // The defence: what would touch the body within a second is struck when a hand reaches it, else stepped away from.
        Foe? th = defend && p.immuneTime < 30 ? Threat(p, 60) : null;
        int strike = strikeOn && th is { Npc: not null } f ? StrikeUse(p, f.Npc) : 0;
        pr.Use = (byte)strike;
        if (tag < 0 || tag >= card.Count || !ep.Open[tag]) return pr;
        Target t = card[tag];
        (int ax, int ay) = Anchor(p);
        bool away = th != null && strike == 0;
        Vector2 gone = th is { } q ? p.Center - q.Box.Center.ToVector2() : default;
        int m = -1;
        float bc = float.PositiveInfinity;
        for (int i = 0; i < 8 && (away || t.Table.At(ax, ay) > 0f); i++)
        {
            int nx = ax + CostToGo.Moves[i].Dx, ny = ay + CostToGo.Moves[i].Dy;
            // Stepping away: of the moves that do not go toward it, the one that loses least cost-to-go.
            if (away && CostToGo.Moves[i].Dx * gone.X + CostToGo.Moves[i].Dy * gone.Y < 0f) continue;
            float c = t.Table.At(nx, ny);
            if (!float.IsInfinity(c)) c += CostToGo.MoveCost(pace, nx, ny, i, pace.Dig, Pace.Floor, LiveGap);
            if (c < bc) { bc = c; m = i; }
        }
        Point? own = kinds[t.Kind].Item > 0 ? LiveTile(t) : null;
        if (m < 0)
        {
            // At the target, or off its table: sideways toward it, or toward its dropped item once its tile is gone.
            float gx = own == null && kinds[t.Kind].Item > 0 && Dropped(t) is Item it ? it.Center.X : t.Tiles.Center.X * 16f;
            if (Math.Abs(gx - p.Center.X) > 8f) m = gx > p.Center.X ? 0 : 1;
        }
        if (m >= 0)
        {
            (int dx, int dy) = CostToGo.Moves[m];
            bool dig = DigCell(ax, ay, m) != null, grounded = p.velocity.Y == 0f;
            pr.Move = (byte)(dx > 0 ? 2 : dx < 0 ? 0 : 1);
            if (dig) pr.Use = (byte)(1 + m);
            if (dx == 0)
            {
                // Straight up or down: the body inside its two columns first; down through a platform.
                float off = p.position.X - ax * 16f;
                pr.Move = (byte)(off < 0f ? 2 : off > 12f ? 0 : 1);
                if (dy > 0 && grounded && !dig) pr.Vert = 3;
            }
            bool stair = dy < 0 && dx != 0 && grounded && Pace.Floor(dx > 0 ? ax + 2 : ax - 1, ay) && ep.Still < 20;
            // A jump starts on a fresh press at rest (or falling, for an extra jump) and is held while it rises. A body
            // that bobs on a slope or in a web is at rest every other tick only: the press waits for that tick.
            bool press = p.jump > 0 || (p.velocity.Y == 0f || p.velocity.Y > 1f) && p.releaseJump;
            if (dy < 0 && !dig && !stair || dx != 0 && !dig && ep.Still is > 20 and < 40) pr.Vert = (byte)(press ? 2 : 0);
        }
        if (strike > 0) pr.Use = (byte)strike;
        else if (own is Point o && InRange(p, o, pace.PickSlot)) pr.Use = 9;
        else if (StickCell(p) != null) pr.Use = 10;
        return pr;
    }

    /// <summary>The controls of one tick of a primitive (`j` = the tick in its chunk). Open loop, a held jump lets go for
    /// the chunk's first tick (a fresh press starts the next jump) and a tap is ticks 1-3.</summary>
    private void Apply(Player p, Prim pr, int j, int tag, bool closed)
    {
        p.controlLeft = pr.Move == 0;
        p.controlRight = pr.Move == 2;
        p.controlJump = closed ? pr.Vert == 2 : pr.Vert == 2 && (j > 0 || p.jump > 0) || pr.Vert == 1 && j is > 0 and < 4;
        p.controlDown = pr.Vert == 3;
        // The hand: the slot's item with the cursor on the cell or on the hostile. An item still in use keeps the hand.
        if (pr.Use == 0 || Hand(p, pr, tag) is not { } h || p.itemAnimation > 0 && p.selectedItem != h.Slot) return;
        p.selectedItem = h.Slot;
        Item it = p.inventory[h.Slot];
        Vector2 at = h.At;
        if (h.Foe != null)
        {
            // A shot leads the hostile by the item's own shot speed; a swing starts facing it (a body turns with its
            // move keys, and only while no item is in use).
            if (pr.Use > 14) at = Ballistics.Lead(p, h.Foe.Center, h.Foe.velocity);
            else if (p.itemAnimation == 0) (p.controlLeft, p.controlRight) = (h.Foe.Center.X < p.Center.X, h.Foe.Center.X >= p.Center.X);
        }
        Main.mouseX = (int)(at.X - Main.screenPosition.X);
        Main.mouseY = (int)(at.Y - Main.screenPosition.Y);
        p.controlUseItem = it.autoReuse || p.itemAnimation == 0 && p.releaseUseItem;
    }

    /// <summary>Tick `j` of a candidate: its open-loop chunk, or the base policy toward the episode's tag (a preview
    /// writes down what the base policy did at each chunk's first tick).</summary>
    private void Act(Player p, Cand c, int j, bool record)
    {
        int ch = j / K;
        bool closed = ch >= c.Open;
        Prim pr = closed ? BasePrim(p, ep.Tag) : c.Chunks[ch];
        if (record && closed && ch < C && j % K == 0) c.Chunks[ch] = pr;
        Apply(p, pr, j % K, closed ? ep.Tag : c.Tag, closed);
    }

    // ------------------------------------------------------------------ proposers

    /// <summary>A random primitive, each factor kept from the chunk before with probability 0.6. Use: none 0.4, else by
    /// the kinds the episode has, weighted dig 0.6 (a direction 0.5, the tag's tile 0.05, the stick cell 0.05), place 0.2,
    /// strike 0.2 (with digging alone this is round 1's draw).</summary>
    private Prim RandomPrim(Prim prev, bool first)
    {
        Prim pr = prev;
        if (first || rng.NextDouble() > 0.6) pr.Move = (byte)rng.Next(3);
        if (first || rng.NextDouble() > 0.6) pr.Vert = (byte)(rng.NextDouble() switch { < 0.5 => 0, < 0.65 => 1, < 0.9 => 2, _ => 3 });
        if (first || rng.NextDouble() > 0.6)
        {
            Player p = Main.LocalPlayer;
            bool place = placeOn && (Has(p, pace.BlockSlot) || Has(p, pace.TopSlot));
            int[] strikes = strikeOn ? new[] { pace.MeleeSlot, pace.ShotSlot, pace.ThrownSlot }.Select((slot, i) => Has(p, slot) ? 14 + i : 0).Where(u => u > 0).ToArray() : [];
            double u = rng.NextDouble(), v = (u - 0.4) / 0.6 * (0.6 + (place ? 0.2 : 0.0) + (strikes.Length > 0 ? 0.2 : 0.0));
            pr.Use = (byte)(u < 0.4 ? 0 : v < 0.5 ? 1 + rng.Next(8) : v < 0.55 ? 9 : v < 0.6 || !place && strikes.Length == 0 ? 10
                : place && (v < 0.8 || strikes.Length == 0) ? 11 + rng.Next(Has(p, pace.BlockSlot) ? 3 : 2) : strikes[rng.Next(strikes.Length)]);
        }
        return pr;
    }

    /// <summary>
    /// The candidates of one decision. 0: the base policy toward the best tag. Then the last winner shifted by one chunk
    /// (2); when something would touch the body within two seconds and the episode has the defence, "evade and keep
    /// going" (6: two chunks over it, back with a jump, back, or straight up, striking when a hand reaches, then the
    /// base policy); when the table's way is over a second slower than a straight one with floors laid and the episode
    /// places, "place" (7: a bridge toward the tag, a pillar under it); the base policy toward up to two other tags (1);
    /// and in turn: a deviation (3: one or two random chunks, then the base policy), a mutation of the shifted winner
    /// (4: one factor resampled from a random chunk on) and a factored random sequence with persistence (5).
    /// </summary>
    private List<Cand> Propose(Player p, int[] tags)
    {
        var list = new List<Cand>(nCand) { new() { Proposer = 0, Tag = ep.Tag } };
        void Fixed(int proposer, int open, Prim pr)
        {
            if (list.Count >= nCand) return;
            var c = new Cand { Proposer = proposer, Tag = ep.Tag, Open = open };
            for (int j = 0; j < open; j++) c.Chunks[j] = pr;
            list.Add(c);
        }
        Cand Shifted(int proposer)
        {
            var c = new Cand { Proposer = proposer, Tag = ep.Tag, Open = C };
            for (int i = 0; i < C; i++)
            {
                // A chunk the winner left to the base policy and no preview wrote down: the base policy from there on.
                if (lastWin.Chunks[Math.Min(i + 1, C - 1)].Move == 255) { c.Open = i; break; }
                c.Chunks[i] = lastWin.Chunks[Math.Min(i + 1, C - 1)];
            }
            return c;
        }
        if (list.Count < nCand && lastWin != null) list.Add(Shifted(2));
        (int ax, int ay) = Anchor(p);
        if (defend && Threat(p, 120) is { } th)
        {
            int side = th.Box.Center.X > p.Center.X ? 1 : -1;
            byte use = (byte)(!strikeOn || th.Npc == null ? 0 : StrikeUse(p, th.Npc) is > 0 and int su ? su : Has(p, pace.ShotSlot) ? 15 : Has(p, pace.MeleeSlot) ? 14 : 0);
            Prim[] ways =
            [
                new() { Move = (byte)(1 + side), Vert = 2, Use = use }, new() { Move = (byte)(1 - side), Vert = 2, Use = use },
                new() { Move = (byte)(1 - side), Use = use }, new() { Move = 1, Vert = 2, Use = use },
            ];
            for (int i = 0; i < Math.Clamp(nCand / 4, 1, 4); i++) Fixed(6, 2, ways[i]);
        }
        if (placeOn && ep.Tag >= 0 && ep.Open[ep.Tag] && (Has(p, pace.BlockSlot) || Has(p, pace.TopSlot)))
        {
            // The straight way to where the tag is had, as if a floor lay wherever the body goes.
            Rectangle a = card[ep.Tag].Arrived;
            int dx = ax < a.Left ? a.Left - ax : ax >= a.Right ? a.Right - 1 - ax : 0, dy = ay < a.Top ? a.Top - ay : ay >= a.Bottom ? a.Bottom - 1 - ay : 0;
            float straight = Math.Max(Math.Abs(dx) * pace.RunTicks, dy < 0 ? -dy * pace.UpTicks : dy * pace.DownTicks);
            if (card[ep.Tag].Table.At(ax, ay) > straight + 60f)
            {
                int n = Math.Min(2, nCand / 4);
                if (dx != 0 && n-- > 0) Fixed(7, C, new Prim { Move = (byte)(dx > 0 ? 2 : 0), Use = 12 });
                if (dy < -2 && n > 0) Fixed(7, C, new Prim { Move = (byte)(dx > 1 ? 2 : dx < -1 ? 0 : 1), Vert = 2, Use = 11 });
            }
        }
        foreach (int t in tags.Where(t => t != ep.Tag).Take(2))
            if (list.Count < nCand) list.Add(new Cand { Proposer = 1, Tag = t });
        for (int i = 0; list.Count < nCand; i++)
        {
            Cand c;
            if (i % 3 == 0)
            {
                c = new Cand { Proposer = 3, Tag = ep.Tag, Open = rng.NextDouble() < 0.7 ? 1 : 2 };
                for (int j = 0; j < c.Open; j++) c.Chunks[j] = RandomPrim(j > 0 ? c.Chunks[j - 1] : default, j == 0);
            }
            else if (i % 3 == 1 && lastWin != null)
            {
                c = Shifted(4);
                int from = rng.Next(C), what = rng.Next(3);
                Prim r = RandomPrim(default, true);
                for (int j = from; j < c.Open; j++)
                {
                    if (what == 0) c.Chunks[j].Move = r.Move;
                    else if (what == 1) c.Chunks[j].Vert = r.Vert;
                    else c.Chunks[j].Use = r.Use;
                }
            }
            else
            {
                c = new Cand { Proposer = 5, Tag = ep.Tag, Open = C };
                for (int j = 0; j < C; j++) c.Chunks[j] = RandomPrim(j > 0 ? c.Chunks[j - 1] : default, j == 0);
            }
            list.Add(c);
        }
        return list;
    }

    // ------------------------------------------------------------------ a decision: propose, preview, ask, execute

    /// <summary>One candidate rolled from `st` for its C chunks, then `tail` ticks of the base policy; its summary after
    /// the chunks (Sum) and after the tail (Tail). The episode's own record is set aside and put back.</summary>
    private void Preview(Player p, KernelFork.State st, Cand c, int[] tags, float[] ctg0)
    {
        Ep real = ep;
        int now0 = now, h = C * K, life0 = p.statLife;
        Vector2 pos0 = p.position;
        ep = real.Copy();
        if (c.Tag >= 0) ep.Tag = c.Tag;
        bool shortDone = false, tailDone = false;
        if (reseed > 0)
        {
            // The standing check of what the previews owe to sharing the real random stream: this one runs on another
            // (one a decision, or one a candidate). The Run's own Restore puts the real stream back.
            int sd = unchecked(startSeed * 1000003 + now0 * 7919 + (reseed > 1 ? ++reseedCount * 104729 : 0) + 12345);
            Main._rand.SetSeed(sd);
            WorldGen._genRand.SetSeed(unchecked(sd * 31 + 7));
        }
        KernelFork.Rollout r = KernelFork.Run(st, (pl, j) => Act(pl, c, j, !blind), h + tail, (pl, j) =>
        {
            now = now0 + j + 1;
            if (j + 1 == K) c.After = Mix(17, pl);
            Check(pl);
            bool last = now >= maxTicks || Array.IndexOf(ep.Open, true) < 0;
            if (!shortDone && (j + 1 == h || last))
            {
                shortDone = true;
                (int ax, int ay) = Anchor(pl);
                c.Sum[0] = 1f;
                c.Sum[1] = (j + 1) / 60f;
                c.Sum[2] = life0 - pl.statLife;
                c.Sum[4] = ep.Value - real.Value;
                for (int i = 0; i < tags.Length; i++) c.Sum[5 + i] = Sec(card[tags[i]].Table.At(ax, ay)) - ctg0[i];
                c.Sum[9] = pl.velocity.X;
                c.Sum[10] = pl.velocity.Y;
                c.Sum[11] = pl.velocity.Y == 0f ? 1f : 0f;
                c.Sum[12] = (pl.position.X - pos0.X) / 16f;
                c.Sum[13] = (pl.position.Y - pos0.Y) / 16f;
                c.Sum[14] = Potential(pl);
                c.Sum[15] = pl.statLife;
                ep.Tag = BestTag(pl, ep.Tag);
            }
            if (tail > 0 && (j + 1 == h + tail || last))
            {
                tailDone = true;
                c.Tail = [1f, (j + 1) / 60f, pl.statLife, 0f, ep.Value - real.Value, Potential(pl)];
            }
            return !last;
        });
        previewTicks += r.Ticks;
        if (r.Died && !shortDone) c.Sum = [1f, r.Ticks / 60f, life0, 1f, ep.Value - real.Value, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0f, 0f];
        if (r.Died && tail > 0 && !tailDone) c.Tail = [1f, r.Ticks / 60f, 0f, 1f, ep.Value - real.Value, 0f];
        ep = real;
        now = now0;
    }

    private void Decide(Player p, int tick)
    {
        decisionTick = tick;
        if (replaying)
        {
            // The standing check: the pick this decision had the first time, no proposals, no previews, no chooser.
            ep.Tag = BestTag(p, ep.Tag);
            chosen = lastWin = played[Math.Min(decisions++, played.Count - 1)];
            if (chosen.Tag >= 0 && ep.Open[chosen.Tag]) ep.Tag = chosen.Tag;
            return;
        }
        // The picked candidate's first chunk, as previewed, against what the real ticks did.
        if (tick > 0 && lastWin is { After: not 0 })
        {
            previewChecks++;
            if (Mix(17, p) != lastWin.After) previewMisses++;
        }
        ep.Tag = BestTag(p, ep.Tag);
        (int ax, int ay) = Anchor(p);
        int[] tags = Enumerable.Range(0, card.Count).Where(i => ep.Open[i] && !float.IsNegativeInfinity(Worth(i, ax, ay)))
            .OrderByDescending(i => Worth(i, ax, ay)).Take(KT).ToArray();
        float[] ctg0 = tags.Select(i => Sec(card[i].Table.At(ax, ay))).ToArray();
        List<Cand> cands = Propose(p, tags);
        foreach (Cand c in cands)
            if (c.Open == 0) c.Chunks[0] = BasePrim(p, c.Tag);
        if (takeOnly && !previews)
            KernelFork.Restore(KernelFork.Take(new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2)));
        void Previews(IEnumerable<Cand> which)
        {
            var sw = Stopwatch.StartNew();
            bool check = LeakK > 0 && decisions % LeakK == 0;
            ulong before = check ? KernelFork.WorldHash() : 0;
            KernelFork.State st = KernelFork.Take(Region > 0 ? new Rectangle(ax - Region, ay - Region, 2 * Region, 2 * Region)
                : new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2));
            takeMs += st.TakeMs;
            foreach (Cand c in which) Preview(p, st, c, tags, ctg0);
            st.Dispose();
            if (check)
            {
                leakChecks++;
                if (KernelFork.WorldHash() != before) leaks++;
            }
            previewMs += sw.Elapsed.TotalMilliseconds;
        }
        // The fixed-size message: header (the last two: the tail's ticks, -1 not previewed, -2 a shortlist is asked;
        // the value collected so far), the tile grid (two planes), the pilot's vector, the tags, NMax candidate slots.
        void Send(int mode)
        {
            var f = new float[NV + KT * TF + NMax * CF];
            Context(p, f);
            for (int i = 0; i < tags.Length; i++)
            {
                Target t = card[tags[i]];
                float[] tf = [1f, t.Tiles.Center.X - ax, t.Tiles.Center.Y - ay, t.Price, ctg0[i], t.Kind, kinds[t.Kind].Item > 0 ? 1f : 0f, tags[i] == ep.Tag ? 1f : 0f];
                tf.CopyTo(f, NV + i * TF);
            }
            for (int i = 0; i < cands.Count; i++)
            {
                Cand c = cands[i];
                int o = NV + KT * TF + i * CF;
                (f[o], f[o + 1], f[o + 2], f[o + 3]) = (1f, c.Proposer, Array.IndexOf(tags, c.Tag), c.Open);
                for (int j = 0; j < C; j++)
                {
                    Prim pr = c.Chunks[j];
                    (f[o + 4 + 3 * j], f[o + 5 + 3 * j], f[o + 6 + 3 * j]) = pr.Move == 255 ? (-1f, -1f, -1f) : (pr.Move, pr.Vert, pr.Use);
                }
                c.Sum.CopyTo(f, o + 4 + 3 * C);
                c.Tail.CopyTo(f, o + 4 + 3 * C + SumN);
            }
            byte[] grid = Grid(p, tags);
            var buf = new byte[f.Length * 4];
            Buffer.BlockCopy(f, 0, buf, 0, buf.Length);
            foreach (int v in new[] { MsgDecide, episodes, decisions, tick, cands.Count, mode, (int)ep.Value }) w.Write(v);
            w.Write(grid);
            w.Write(buf);
            w.Flush();
        }
        if (previews && !shortlist) Previews(cands);
        Send(shortlist ? -2 : previews ? tail : -1);
        if (shortlist)
        {
            if (rd.ReadInt32() != MsgShort) throw new IOException("expected a shortlist");
            ulong mask = (uint)rd.ReadInt32() | (ulong)(uint)rd.ReadInt32() << 32;
            Previews(cands.Where((c, i) => (mask >> i & 1) != 0));
            Send(tail);
        }
        if (rd.ReadInt32() != MsgPick) throw new IOException("expected a pick");
        int pick = Math.Clamp(rd.ReadInt32(), 0, cands.Count - 1);
        if ((rd.ReadInt32() & 1) != 0) stop = true;
        chosen = lastWin = cands[pick];
        played.Add(chosen);
        picks[chosen.Proposer]++;
        usePicks[UseKind(chosen.Chunks[0].Use)]++;
        useCodes[Math.Min((int)chosen.Chunks[0].Use, NUse - 1)]++;
        if (chosen.Tag >= 0 && ep.Open[chosen.Tag]) ep.Tag = chosen.Tag;
        if (trace)
        {
            Prim b = cands[0].Chunks[0];
            string tg = ep.Tag >= 0 ? $"{kinds[card[ep.Tag].Kind].Name} d({card[ep.Tag].Tiles.Center.X - ax},{card[ep.Tag].Tiles.Center.Y - ay}) ctg {Sec(card[ep.Tag].Table.At(ax, ay)):0.0}s tile {(LiveTile(card[ep.Tag]) != null ? 1 : 0)}" : "none";
            Console.WriteLine($"[BossPilot] goal trace e{episodes} d{decisions} t{tick} at({ax},{ay}) v({p.velocity.X:0.0},{p.velocity.Y:0.0}) life {p.statLife} anim {p.itemAnimation} still {ep.Still} stick {p.stickyBreak} wet {(p.wet ? 1 : 0)} tag {ep.Tag}: {tg} base m{b.Move} v{b.Vert} u{b.Use} pick {pick} p{chosen.Proposer} sum[{string.Join(" ", cands[pick].Sum.Select(x => x.ToString("0.#")))}] tail[{string.Join(" ", cands[pick].Tail.Select(x => x.ToString("0.#")))}] value {ep.Value} open {ep.Open.Count(o => o)}");
        }
        decisions++;
    }

    // ------------------------------------------------------------------ the context a net would need

    /// <summary>The pilot's vector: motion, life, the kit's numbers, the time left, the four nearest hostiles.</summary>
    private void Context(Player p, float[] v)
    {
        (int ax, int ay) = Anchor(p);
        float[] own =
        [
            p.velocity.X / 10f, p.velocity.Y / 10f, (p.position.X - ax * 16f) / 16f, (p.position.Y + p.height - (ay + 1) * 16f) / 16f,
            p.statLife / (float)Math.Max(1, p.statLifeMax2), p.statLifeMax2 / 400f, p.immuneTime / 60f, p.itemAnimation / 30f,
            p.velocity.Y == 0f ? 1f : 0f, p.wet ? 1f : 0f, p.lavaWet ? 1f : 0f, (maxTicks - now) / (float)Math.Max(1, maxTicks),
            pace.PickPower / 100f, pace.HitTicks / 30f, pace.RunTicks / 10f, pace.JumpReach / 30f,
            floorLife / (float)Math.Max(1, p.statLifeMax2), p.breath / (float)Math.Max(1, p.breathMax), (ay - p.fallStart) / 50f, p.jump / 15f,
        ];
        own.CopyTo(v, 0);
        int k = 20;
        foreach (NPC n in Main.npc.Where(n => n.active && !n.friendly && n.damage > 0 && n.lifeMax > 5)
                     .OrderBy(n => Vector2.DistanceSquared(n.Center, p.Center)).Take(4))
        {
            float[] foe = [(n.Center.X - p.Center.X) / 640f, (n.Center.Y - p.Center.Y) / 640f, n.velocity.X / 5f, n.velocity.Y / 5f, n.damage / 50f];
            foe.CopyTo(v, k);
            k += 5;
        }
    }

    /// <summary>The tiles around the body (GW x GH, the body's middle row in the centre), two planes of a byte a cell.
    /// Plane 0, bits: 1 blocks a body, 2 a floor on top only (platform), 4 water or honey, 8 lava, 16 outside the
    /// world, 32 a tile of an open tag, 64 cannot be dug by the kit. Plane 1: pickaxe ticks / 2 (255 = cannot).</summary>
    private byte[] Grid(Player p, int[] tags)
    {
        var g = new byte[2 * GW * GH];
        (int ax, int ay) = Anchor(p);
        for (int gy = 0; gy < GH; gy++)
            for (int gx = 0; gx < GW; gx++)
            {
                int x = ax - GW / 2 + gx, y = ay - 1 - GH / 2 + gy, b = 0;
                if (!WorldGen.InWorld(x, y, 2)) { g[gy * GW + gx] = 16; g[GW * GH + gy * GW + gx] = 255; continue; }
                Tile t = Main.tile[x, y];
                float dig = pace.Dig(x, y);
                if (Pace.Solid(x, y)) b |= 1;
                else if (Pace.Floor(x, y)) b |= 2;
                if (t.LiquidAmount > 0) b |= t.LiquidType == LiquidID.Lava ? 8 : 4;
                if (tags.Any(i => card[i].Tiles.Contains(x, y))) b |= 32;
                if (float.IsInfinity(dig)) b |= 64;
                g[gy * GW + gx] = (byte)b;
                g[GW * GH + gy * GW + gx] = (byte)(float.IsInfinity(dig) ? 255 : Math.Min(254f, dig / 2f));
            }
        return g;
    }
}
