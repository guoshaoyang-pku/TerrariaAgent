using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Campaign;
using BossPilot.Common.Headless;

namespace BossPilot.Learn;

/// <summary>
/// "learn_goal": priced targets on the known map as a closed loop "code proposes futures, the engine previews, a chooser
/// picks" (learn/goal_loop.py is the chooser). The task card is data: the step's `items` are the target kinds
/// ("TileName" = reached when the body is within reach of the tile, "TileName:ItemName" = collected when the item is
/// in the bag) with their prices in seconds, `radius` the tiles around the start that are scanned, `max_seconds` an
/// episode's budget, `count` the life floor. Each target has a cost-to-go table (CostToGo); the open targets are tags.
/// Every K ticks the proposers emit N candidates, each C chunks of K ticks: a chunk is a primitive (move left/none/
/// right, vertical none/tap/hold/down, use none / the pickaxe at the first blocking cell in one of eight directions /
/// at the tag's own tile / at what the body sticks in) or closed loop (the base policy: the tag's table downhill). With previews on, one Take and
/// a rollout per candidate (Restore between) give its summary after C*K ticks and again after a base-policy tail. The
/// chooser's pick has its first chunk executed for real. Episodes are KernelFork rollouts from the step's start; a
/// micro-episode start (training only, logged) first puts the pilot on a random standing place near a random target.
/// Nothing here opens a chest or calls BossPilot.Explore (the fork restores neither).
/// </summary>
internal sealed class LearnGoalTask(CampaignSegment seg) : Step
{
    public const int NMax = 64, KT = 4, TF = 8, GW = 33, GH = 33, NV = 40, SumN = 16, TailN = 6;
    private const int MsgHello = 1, MsgDecide = 2, MsgPick = 3, MsgEnd = 4, MsgReset = 5, MsgShort = 6;
    private static int Env(string name, int d) => int.TryParse(Environment.GetEnvironmentVariable("BOSSPILOT_GOAL_" + name), out int v) ? v : d;
    /// <summary>Ticks a chunk, chunks a candidate, a table's half width, tiles of reach, the micro start's ring around
    /// its target (tiles) and its largest lower bound (seconds, 0 = half the budget), and the tiles either side of the
    /// pilot a decision's Take holds (0 = the whole world: the game's random tile updates and settling liquids write
    /// anywhere, and a smaller region let them through, so previews then changed the real episode).</summary>
    private static readonly int K = Env("K", 15), C = Env("CHUNKS", 5), Half = Env("HALF", 110), Reach = Env("REACH", 2),
        MicroMin = Env("MICRO_MIN", 40), MicroMax = Env("MICRO_MAX", 80), MaxLb = Env("MAX_LB", 0), Region = Env("REGION", 0);
    private static readonly int CF = 4 + 3 * C + SumN + TailN;

    private readonly record struct Kind(string Name, int Tile, int Item, float Price);
    private sealed class Target { public Rectangle Tiles; public int Kind; public CostToGo Table; }
    private struct Prim { public byte Move, Vert, Use; }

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
    private readonly List<Target> targets = [];
    private List<Target> card = [];
    private Pace pace;
    private Ep ep;
    private Cand chosen, lastWin;
    private Random rng = new(1);
    private int now, maxTicks, floorLife, decisionTick, decisions, episodes, minLife;
    private long previewTicks, trajHash;
    private double previewMs, takeMs;
    private readonly int[] picks = new int[6];
    // The trainer's settings for the next episode.
    private int startSeed = -1, nCand = 1, tail, budget;
    private bool previews, takeOnly, trace, stop, serving, shortlist, blind;
    private int previewChecks, previewMisses;
    private string note = "";
    private BinaryWriter w;
    private BinaryReader rd;

    public override bool OwnsControls => true;
    public override string Mode => serving ? "learn_goal serving" : "learn_goal";
    public override object Detail => new { episodes, note };

    public override void Start(Player p)
    {
        var prices = Environment.GetEnvironmentVariable("BOSSPILOT_GOAL_PRICES") is { Length: > 0 } e
            ? e.Split(',').ToDictionary(s => s.Split('=')[0], s => int.Parse(s.Split('=')[1])) : seg.Items;
        kinds = prices.Select(kv =>
        {
            string[] a = kv.Key.Split(':');
            return new Kind(kv.Key, TileID.Search.GetId(a[0]), a.Length > 1 ? ItemID.Search.GetId(a[1]) : 0, kv.Value);
        }).ToArray();
        floorLife = seg.Count > 1 ? seg.Count : 0;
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
            pace = new Pace(p);
            Scan(p);
            KernelFork.State s0 = KernelFork.Take(new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2));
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
                floor = floorLife, life = p.statLifeMax2, budget_s = (int)seg.MaxSeconds, take_ms = Math.Round(s0.TakeMs, 1), night = !Main.dayTime,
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

    /// <summary>The targets: every object of a priced tile type within the step's radius of the start (an object = the
    /// connected cells of one type).</summary>
    private void Scan(Player p)
    {
        (int cx, int cy) = Anchor(p);
        int r = (int)seg.Radius;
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
                targets.Add(new Target { Tiles = tiles, Kind = k });
            }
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
    /// chunks into its candidate, so the candidates stay what a run with no previews proposes) and the budget in
    /// seconds (0 = the step's).</summary>
    private void ReadReset()
    {
        if (rd.ReadInt32() != MsgReset) throw new IOException("expected a reset");
        startSeed = rd.ReadInt32();
        nCand = Math.Clamp(rd.ReadInt32(), 1, NMax);
        tail = rd.ReadInt32();
        int flags = rd.ReadInt32();
        budget = rd.ReadInt32();
        if (budget <= 0) budget = (int)seg.MaxSeconds;
        stop = (flags & 1) != 0;
        previews = (flags & 2) != 0;
        trace = (flags & 4) != 0;
        takeOnly = (flags & 8) != 0;
        shortlist = (flags & 16) != 0;
        blind = (flags & 32) != 0;
    }

    // ------------------------------------------------------------------ live state the fork does not hold

    /// <summary>Dust, gore, rain and floating text are not in a KernelFork state, yet which of their slots are free decides
    /// draws from Main.rand (Dust.NewDust). Every episode starts with them empty and every preview puts them back.</summary>
    private static readonly Array[] Loose = [Main.dust, Main.gore, Main.rain, Main.combatText, Main.popupText];
    private static readonly FieldInfo[][] LooseFields = Loose.Select(a => a.GetType().GetElementType()
        .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)).ToArray();
    private static readonly FieldInfo[] LooseActive = LooseFields.Select(fs => fs.FirstOrDefault(f => f.Name == "active")).ToArray();

    private static (object[][][] Slots, float Dust) TakeLoose(bool empty = false) => (Loose.Select((a, k) => a.Cast<object>().Select(o =>
        !empty && o != null && LooseActive[k] != null && (bool)LooseActive[k].GetValue(o) ? LooseFields[k].Select(f => f.GetValue(o)).ToArray() : null).ToArray()).ToArray(),
        empty ? 0f : Dust.dCount);

    private static void PutLoose((object[][][] Slots, float Dust) s)
    {
        Dust.dCount = s.Dust;
        for (int k = 0; k < Loose.Length; k++)
            for (int i = 0; LooseActive[k] != null && i < Loose[k].Length; i++)
            {
                if (Loose[k].GetValue(i) is not object o) continue;
                if (s.Slots[k][i] is object[] was)
                    for (int f = 0; f < was.Length; f++) LooseFields[k][f].SetValue(o, was[f]);
                else if ((bool)LooseActive[k].GetValue(o)) LooseActive[k].SetValue(o, false);
            }
    }

    // ------------------------------------------------------------------ an episode

    private void Episode(KernelFork.State s0)
    {
        Player p = Main.LocalPlayer;
        KernelFork.Restore(s0);
        PutLoose(TakeLoose(true));
        episodes++;
        rng = new Random(startSeed * 7919 + 17);
        maxTicks = budget * 60;
        int cluster = startSeed >= 0 ? Micro(p, startSeed) : -1;
        (int ax, int ay) = Anchor(p);
        // The card: the targets whose tables cover the start, nearest (by cost-to-go) first. Tables are of the start
        // state's tiles (every episode starts from them), so they are built here and kept.
        card = targets.Where(t => Math.Abs(t.Tiles.Center.X - ax) <= Half - 15 && Math.Abs(t.Tiles.Center.Y - ay) <= Half - 15).ToList();
        foreach (Target t in card) t.Table ??= new CostToGo(t.Tiles, Reach, Half, pace);
        card = card.Where(t => !float.IsInfinity(t.Table.At(ax, ay))).OrderBy(t => t.Table.At(ax, ay)).Take(12).ToList();
        now = decisions = 0;
        ep = new Ep
        {
            Open = Enumerable.Repeat(true, card.Count).ToArray(), Held = kinds.Select(q => q.Item > 0 ? Count(p, q.Item) : 0).ToArray(),
            Got = new int[kinds.Length], Ax = ax, Ay = ay,
        };
        float[] lbs = card.Select(t => t.Table.At(ax, ay) / 60f).ToArray();
        previewTicks = previewChecks = previewMisses = 0;
        previewMs = takeMs = 0;
        trajHash = 17;
        minLife = p.statLife;
        Array.Clear(picks);
        lastWin = null;
        int life0 = p.statLife;
        var sw = Stopwatch.StartNew();
        Decide(p, 0);
        if (stop) return;
        KernelFork.Rollout r = KernelFork.Run(s0, (pl, t) => Act(pl, chosen, t - decisionTick, false), maxTicks, Observe);
        if (stop) return;
        Json(MsgEnd, new
        {
            id = Environment.GetEnvironmentVariable("BOSSPILOT_LEARN_ID"), seed = Main.ActiveWorldFileData.SeedText, start_seed = startSeed,
            micro = cluster >= 0, start = new[] { ax, ay }, cluster, card = card.Count, lb_s = lbs.Length > 0 ? lbs[0] : -1f,
            lb_first_s = ep.FirstTag >= 0 ? lbs[ep.FirstTag] : -1f, first_kind = ep.FirstTag >= 0 ? kinds[card[ep.FirstTag].Kind].Name : null,
            end = r.Died ? "died" : Array.IndexOf(ep.Open, true) < 0 ? "done" : "time", ticks = r.Ticks, value = ep.Value,
            got = kinds.Select((q, i) => ep.Got[i]), first_tick = ep.FirstTick, hits = r.Hurts.Count, life_lost = r.Hurt, min_life = minLife, life0,
            hurts = r.Hurts.Select(h => new { h.Tick, h.Damage, h.By }).Take(6), decisions, n = nCand, tail, previews,
            preview_ticks = previewTicks, preview_ms = Math.Round(previewMs), take_ms = Math.Round(takeMs), ms = Math.Round(sw.Elapsed.TotalMilliseconds),
            picks, preview_checks = previewChecks, preview_misses = previewMisses, leaks = r.Leaks, traj = trajHash.ToString("x"), night = !Main.dayTime,
        });
        ReadReset();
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
            t.Table ??= new CostToGo(t.Tiles, Reach, Half, pace);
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
        now = tick + 1;
        minLife = Math.Min(minLife, p.statLife);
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
        return float.IsInfinity(s) ? float.NegativeInfinity : (s <= (maxTicks - now) / 60f ? kinds[card[i].Kind].Price : 0f) - s;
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

    private float Potential(Player p)
    {
        int b = BestTag(p, -1);
        (int ax, int ay) = Anchor(p);
        return b >= 0 ? Worth(b, ax, ay) : Array.IndexOf(ep.Open, true) < 0 ? 0f : -999f;
    }

    private void Collect(int i)
    {
        ep.Open[i] = false;
        ep.Value += kinds[card[i].Kind].Price;
        ep.Got[card[i].Kind]++;
        if (ep.FirstTick < 0) { ep.FirstTick = now; ep.FirstTag = i; }
    }

    /// <summary>End of a tick (real or previewed): what was collected. An item kind: its count in the bag rose (the
    /// nearest open target of the kind is the one); a reach kind: the body within reach of the tiles.</summary>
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
                if (body.Intersects(new Rectangle(t.Tiles.X * 16, t.Tiles.Y * 16, t.Tiles.Width * 16, t.Tiles.Height * 16))) Collect(i);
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

    private bool InPickRange(Player p, Point c)
    {
        if (pace.PickSlot < 0) return false;
        int boost = p.inventory[pace.PickSlot].tileBoost;
        return p.position.X / 16f - Player.tileRangeX - boost <= c.X && (p.position.X + p.width) / 16f + Player.tileRangeX + boost - 1f >= c.X
            && p.position.Y / 16f - Player.tileRangeY - boost <= c.Y && (p.position.Y + p.height) / 16f + Player.tileRangeY + boost - 2f >= c.Y;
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
        if (tag < 0 || tag >= card.Count || !ep.Open[tag]) return pr;
        Target t = card[tag];
        (int ax, int ay) = Anchor(p);
        int m = -1;
        float bc = float.PositiveInfinity;
        for (int i = 0; i < 8 && t.Table.At(ax, ay) > 0f; i++)
        {
            int nx = ax + CostToGo.Moves[i].Dx, ny = ay + CostToGo.Moves[i].Dy;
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
        if (own is Point o && InPickRange(p, o)) pr.Use = 9;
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
        if (pr.Use == 0 || pace.PickSlot < 0 || p.itemAnimation > 0 && p.selectedItem != pace.PickSlot) return;
        (int ax, int ay) = Anchor(p);
        Point? cell = pr.Use < 9 ? DigCell(ax, ay, pr.Use - 1) : pr.Use == 10 ? StickCell(p)
            : tag >= 0 && tag < card.Count && ep.Open[tag] && kinds[card[tag].Kind].Item > 0 ? LiveTile(card[tag]) : null;
        if (cell is not Point c || !InPickRange(p, c)) return;
        p.selectedItem = pace.PickSlot;
        Main.mouseX = (int)(c.X * 16 + 8 - Main.screenPosition.X);
        Main.mouseY = (int)(c.Y * 16 + 8 - Main.screenPosition.Y);
        p.controlUseItem = p.inventory[pace.PickSlot].autoReuse || p.itemAnimation == 0 && p.releaseUseItem;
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

    private Prim RandomPrim(Prim prev, bool first)
    {
        Prim pr = prev;
        if (first || rng.NextDouble() > 0.6) pr.Move = (byte)rng.Next(3);
        if (first || rng.NextDouble() > 0.6) pr.Vert = (byte)(rng.NextDouble() switch { < 0.5 => 0, < 0.65 => 1, < 0.9 => 2, _ => 3 });
        if (first || rng.NextDouble() > 0.6) pr.Use = (byte)(rng.NextDouble() switch { < 0.4 => 0, < 0.9 => 1 + rng.Next(8), < 0.95 => 9, _ => 10 });
        return pr;
    }

    /// <summary>
    /// The candidates of one decision. 0: the base policy toward the best tag. Then the base policy toward up to two
    /// other tags (1), the last winner shifted by one chunk (2), and in turn: a deviation (3: one or two random chunks,
    /// then the base policy), a mutation of the shifted winner (4: one factor resampled from a random chunk on) and a
    /// factored random sequence with persistence (5).
    /// </summary>
    private List<Cand> Propose(int[] tags)
    {
        var list = new List<Cand>(nCand) { new() { Proposer = 0, Tag = ep.Tag } };
        foreach (int t in tags.Where(t => t != ep.Tag).Take(2))
            if (list.Count < nCand) list.Add(new Cand { Proposer = 1, Tag = t });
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
        List<Cand> cands = Propose(tags);
        foreach (Cand c in cands)
            if (c.Open == 0) c.Chunks[0] = BasePrim(p, c.Tag);
        if (takeOnly && !previews)
            KernelFork.Restore(KernelFork.Take(new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2)));
        void Previews(IEnumerable<Cand> which)
        {
            var sw = Stopwatch.StartNew();
            KernelFork.State st = KernelFork.Take(Region > 0 ? new Rectangle(ax - Region, ay - Region, 2 * Region, 2 * Region)
                : new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2));
            takeMs += st.TakeMs;
            var loose = TakeLoose();
            foreach (Cand c in which)
            {
                Preview(p, st, c, tags, ctg0);
                PutLoose(loose);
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
                float[] tf = [1f, t.Tiles.Center.X - ax, t.Tiles.Center.Y - ay, kinds[t.Kind].Price, ctg0[i], t.Kind, kinds[t.Kind].Item > 0 ? 1f : 0f, tags[i] == ep.Tag ? 1f : 0f];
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
        picks[chosen.Proposer]++;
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
