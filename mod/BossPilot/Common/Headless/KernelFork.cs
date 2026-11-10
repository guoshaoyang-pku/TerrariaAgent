using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Utilities;

namespace BossPilot.Common.Headless;

/// <summary>
/// Rollouts on the real kernel. Between two ticks (HeadlessSim.Pump runs the queued requests after a tick), Take copies the
/// game's state: the pilot, every NPC, projectile and world item, both random generators, the static value fields of the
/// game's core classes, the liquid queues and the tiles of a region. Run then calls Main.Update forward under a policy that
/// sets the pilot's controls, and Restore puts everything back, so the next real tick starts from the same state. While a
/// rollout runs, Active is true: the harness's own per-tick hooks (the campaign's controls, hit and hurt notes, the cheat
/// audit, recorders) stand aside, and the policy drives the pilot instead.
/// </summary>
public static class KernelFork
{
    public static bool Active { get; private set; }

    /// <summary>A rollout's controls: sets the pilot's control flags (and aim) for rollout tick t.</summary>
    public delegate void Policy(Player p, int t);

    private static Policy policy;
    private static int tick;
    private static Rollout current;

    /// <summary>What a rollout saw, tick by tick (end of each tick), plus the hurts the pilot took.</summary>
    public sealed class Rollout
    {
        public readonly List<Vector2> Pos = [];
        public readonly List<int> Life = [];
        public readonly List<(int Tick, int Damage, string By)> Hurts = [];
        public int Ticks;
        public bool Died;
        public double Ms;
        public int Hurt => Hurts.Sum(h => h.Damage);
        /// <summary>Tiles or walls the rollout killed outside the State's region (Restore cannot give them back: a bug).</summary>
        public int Leaks;
        public Point? FirstLeak;
    }

    /// <summary>Every tile or wall a rollout killed outside its State's region, since the harness started.</summary>
    public static int Leaks { get; private set; }

    private static Rectangle guard;

    /// <summary>From the tile/wall kill hooks while a rollout runs: a change outside the region is a leak.</summary>
    internal static void NoteTileKill(int i, int j)
    {
        if (!Active || current == null || guard.Contains(i, j)) return;
        current.Leaks++;
        current.FirstLeak ??= new Point(i, j);
        if (Leaks++ < 10) Console.WriteLine($"[BossPilot] KernelFork: tile {i},{j} killed outside the region {guard} at rollout tick {tick} (saved, put back at Restore)");
        // Copy on write: the tile and its neighbours (their frames change with it), as they were, for Restore.
        Array[] arrays = TileArrays();
        for (int x = i - 1; x <= i + 1; x++)
            for (int y = j - 1; y <= j + 1; y++)
            {
                if (x < 0 || y < 0 || x >= Main.tile.Width || y >= Main.tile.Height || guard.Contains(x, y)) continue;
                int index = y + x * Main.tile.Height;
                if (!cow.ContainsKey(index)) cow[index] = arrays.Select(a => a.GetValue(index)).ToArray();
            }
    }

    /// <summary>Tiles outside the region a rollout killed (and their neighbours), as they were before: Restore puts them back.</summary>
    private static readonly Dictionary<int, object[]> cow = [];

    private static void PutBackOutside()
    {
        if (cow.Count == 0) return;
        Array[] arrays = TileArrays();
        foreach ((int index, object[] was) in cow)
            for (int k = 0; k < arrays.Length; k++) arrays[k].SetValue(was[k], index);
        cow.Clear();
    }

    // ---------------------------------------------------------------- requests between ticks

    private static readonly Queue<Action> pending = new();

    /// <summary>Runs `work` after the current tick ends (outside Main.Update), before the next one starts.</summary>
    public static void Enqueue(Action work) => pending.Enqueue(work);

    internal static void RunPending()
    {
        while (pending.Count > 0) pending.Dequeue()();
    }

    // ---------------------------------------------------------------- hooks the harness calls

    /// <summary>The pilot's controls for this rollout tick (from ModPlayer.SetControls while Active).</summary>
    public static void Control(Player p)
    {
        ResetControls(p);
        policy?.Invoke(p, tick);
    }

    /// <summary>Every control flag cleared, as the input leaves them before SetControls (and an open-loop plan starts from).</summary>
    public static void ResetControls(Player p)
    {
        foreach (FieldInfo f in ControlFields) f.SetValue(p, false);
    }

    private static FieldInfo[] controlFields;

    private static FieldInfo[] ControlFields => controlFields ??= typeof(Player).GetFields(BindingFlags.Instance | BindingFlags.Public)
        .Where(f => f.FieldType == typeof(bool) && f.Name.StartsWith("control")).ToArray();

    public static void NoteHurt(int damage, string by) => current?.Hurts.Add((tick, damage, by));

    // ---------------------------------------------------------------- state

    public sealed class State
    {
        internal object player;
        internal object[] npc, projectile, item;
        internal object rand, genRand;
        internal (FieldInfo F, object V)[] statics;
        internal object[] liquid, liquidBuffer;
        internal Rectangle region;
        internal Array[] tiles;
        internal (object Live, object Snap)[] extras = [];
        internal (FieldInfo F, object Live, object Snap)[] staticRefs = [];
        public double TakeMs;
    }

    private static readonly Type[] StaticOwners =
    [
        typeof(Main), typeof(NPC), typeof(Projectile), typeof(Item), typeof(Player), typeof(WorldGen), typeof(Liquid), typeof(Collision),
        typeof(LiquidBuffer), typeof(Wiring),
    ];

    private static FieldInfo[] staticFields, staticRefFields;

    private static FieldInfo[] StaticRefFields => staticRefFields ??= typeof(KernelFork).Assembly.GetTypes()
        .Where(t => t.Namespace is string n && (n.StartsWith("BossPilot.Common.Tactics") || n.StartsWith("BossPilot.Bosses") || n == "BossPilot.Common"
            || n.StartsWith("BossPilot.Common.Movement")) && !t.ContainsGenericParameters)
        .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        .Where(f => !f.IsLiteral && !f.IsInitOnly && !f.FieldType.IsValueType && !typeof(Delegate).IsAssignableFrom(f.FieldType)
                    && !f.IsDefined(typeof(ThreadStaticAttribute)) && !(f.FieldType == typeof(string)))
        .ToArray();

    private static FieldInfo[] StaticFields => staticFields ??= StaticOwners
        // Every value static of this mod too (AutoPilot.BridgeLineY, the movement models' constants...), all but this class's own.
        .Concat(typeof(KernelFork).Assembly.GetTypes().Where(t => t.Namespace is string n && n.StartsWith("BossPilot") && !n.StartsWith("BossPilot.Common.Headless")
            && !t.ContainsGenericParameters))
        .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        .Where(f => !f.IsLiteral && !f.IsInitOnly && f.FieldType.IsValueType && !f.IsDefined(typeof(ThreadStaticAttribute)))
        .ToArray();

    /// <summary>The game's state now, with the tiles of `region` (tile coordinates).</summary>
    /// <summary>`extras`: the harness's own controller objects a rollout runs (the fight plan): copied with every BossPilot object
    /// they reach, so the plan's state goes back too.</summary>
    public static State Take(Rectangle region, params object[] extras)
    {
        var sw = Stopwatch.StartNew();
        // The scene's tile counts are rescanned here and after every restore: a scan is a function of the tiles and the
        // pilot's place, which come back exactly, so a rollout's first tick and the next real tick see the same scene.
        Rescan();
        region = Rectangle.Intersect(region, new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2));
        var s = new State
        {
            player = Snap(Main.player[Main.myPlayer]),
            npc = Main.npc.Select(Snap).ToArray(),
            projectile = Main.projectile.Select(Snap).ToArray(),
            item = Main.item.Select(Snap).ToArray(),
            rand = Snap(Main._rand),
            genRand = Snap(WorldGen._genRand),
            statics = StaticFields.Select(f => (f, f.GetValue(null))).ToArray(),
            liquid = Main.liquid.Select(Snap).ToArray(),
            liquidBuffer = Main.liquidBuffer.Select(Snap).ToArray(),
            region = region,
            tiles = TileArrays().Select(a => CopyRegion(a, region)).ToArray(),
        };
        var seen = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        // The scene's tile counts (zones, the sunflower) and every component on the pilot go back too.
        var roots = extras.Where(e => e != null).ToList();
        roots.Add(Main.SceneMetrics);
        foreach (Terraria.ModLoader.ModPlayer mp in Main.LocalPlayer.ModPlayers) roots.Add(mp);
        s.extras = roots.Select(e => (e, SnapGraph(e, seen))).ToArray();
        // The plans' shared static objects (planners, caches): their state goes back too.
        s.staticRefs = StaticRefFields.Select(f => (f, v: f.GetValue(null))).Where(x => x.v != null)
            .Select(x => (x.f, x.v, Copied(x.v, seen))).ToArray();
        s.TakeMs = sw.Elapsed.TotalMilliseconds;
        return s;
    }

    public static void Restore(State s)
    {
        Put(Main.player[Main.myPlayer], s.player);
        for (int i = 0; i < Main.npc.Length; i++) Put(Main.npc[i], s.npc[i]);
        for (int i = 0; i < Main.projectile.Length; i++) Put(Main.projectile[i], s.projectile[i]);
        for (int i = 0; i < Main.item.Length; i++) Put(Main.item[i], s.item[i]);
        Put(Main._rand, s.rand);
        Put(WorldGen._genRand, s.genRand);
        foreach ((FieldInfo f, object v) in s.statics) f.SetValue(null, v);
        for (int i = 0; i < Main.liquid.Length; i++) Put(Main.liquid[i], s.liquid[i]);
        for (int i = 0; i < Main.liquidBuffer.Length; i++) Put(Main.liquidBuffer[i], s.liquidBuffer[i]);
        Array[] live = TileArrays();
        for (int k = 0; k < live.Length; k++) PasteRegion(live[k], s.tiles[k], s.region);
        PutBackOutside();
        var done = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach ((object o, object b) in s.extras) PutGraph(o, b, done);
        Rescan();
        foreach ((FieldInfo f, object was, object snap) in s.staticRefs)
        {
            if (snap != null && Graphed(snap.GetType()) && f.GetValue(null) == was) PutGraph(was, snap, done);
            else f.SetValue(null, Copied(snap, new Dictionary<object, object>(ReferenceEqualityComparer.Instance)));
        }
    }

    /// <summary>
    /// Runs the real game `ticks` ticks from `s` under `p`, then restores `s`. `observe` sees each tick's end and may stop the
    /// rollout early by returning false. The caller must be between ticks (an Enqueue'd request).
    /// </summary>
    public static Rollout Run(State s, Policy p, int ticks, Func<Player, int, bool> observe = null)
    {
        var sw = Stopwatch.StartNew();
        var r = new Rollout();
        // Re-entrant: a Run from an `observe` callback (between two ticks of an outer rollout, e.g. a learner's episode
        // searching its next action) leaves the outer rollout's policy, tick, record and guard as they were.
        (bool wasActive, Policy wasPolicy, int wasTick, Rollout wasCurrent, Rectangle wasGuard) = (Active, policy, tick, current, guard);
        current = r;
        guard = s.region;
        policy = p;
        Active = true;
        try
        {
            Player me = Main.player[Main.myPlayer];
            for (tick = 0; tick < ticks; tick++)
            {
                HeadlessSim.Step();
                // What the fight runner does at the end of a real tick that plans read (its clock, the boss's life).
                TrialRunner.Instance.RolloutTick();
                r.Ticks++;
                r.Pos.Add(me.position);
                r.Life.Add(me.statLife);
                if (me.dead)
                {
                    r.Died = true;
                    break;
                }
                if (observe != null && !observe(me, tick)) break;
            }
        }
        finally
        {
            Active = false;
            policy = null;
            current = null;
            Restore(s);
            (Active, policy, tick, current, guard) = (wasActive, wasPolicy, wasTick, wasCurrent, wasGuard);
        }
        r.Ms = sw.Elapsed.TotalMilliseconds;
        return r;
    }


    // ---------------------------------------------------------------- the harness's controller objects

    private static bool Ours(Type t) => t.Namespace is string n && n.StartsWith("BossPilot") && !typeof(Delegate).IsAssignableFrom(t)
        && !typeof(Terraria.ModLoader.Mod).IsAssignableFrom(t) && !typeof(Terraria.ModLoader.ModSystem).IsAssignableFrom(t)
        && !n.StartsWith("BossPilot.Common.Headless") && !t.IsValueType;

    private static bool Collection(Type t) => t.IsGenericType && t.Namespace == "System.Collections.Generic";

    /// <summary>Copied field by field, recursively, and restored in place: our own objects and the generic collections they hold
    /// (a copy-constructed Dictionary or HashSet can enumerate in another order, and a plan that iterates one decides otherwise).</summary>
    private static bool Graphed(Type t) => Ours(t) || Collection(t);

    private static FieldInfo[] RefFields(Type t)
    {
        if (refFields.TryGetValue(t, out FieldInfo[] f)) return f;
        var list = new List<FieldInfo>();
        for (Type k = t; k != null && k != typeof(object); k = k.BaseType)
            list.AddRange(k.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(x => !x.FieldType.IsValueType));
        return refFields[t] = list.ToArray();
    }

    private static readonly Dictionary<Type, FieldInfo[]> refFields = [];

    private static object Copied(object v, Dictionary<object, object> seen) => v switch
    {
        null => null,
        Item or Mount or Item[] => Detached(v),
        // Arrays of arrays and of our own objects: every element its own copy (a shallow clone shared the inner arrays,
        // which the rollouts then wrote: the planner's hazard tracks).
        Array a when a.GetType().GetElementType() is Type e && (e.IsArray || Graphed(e) || typeof(object) == e) => CopiedArray(a, seen),
        Array a => a.Clone(),
        _ when Graphed(v.GetType()) => SnapGraph(v, seen),
        _ => v,
    };

    private static Array CopiedArray(Array a, Dictionary<object, object> seen)
    {
        if (a.Rank != 1) return (Array)a.Clone();
        Array b = Array.CreateInstance(a.GetType().GetElementType(), a.Length);
        for (int i = 0; i < a.Length; i++) b.SetValue(Copied(a.GetValue(i), seen), i);
        return b;
    }

    /// <summary>A hash of the harness objects given (as PartHashes reads them), to check that a restore gave back what was taken.</summary>
    public static string ObjectHash(object o) => DeepHash(o);

    /// <summary>Debugging: armed before a rollout, the fight controller records the part hashes and statics at its first call.</summary>
    public static bool ProbeArmed;
    public static string Probe;
    public static object[] ProbeStatics;

    public static object[] StaticValues() => StaticFields.Select(f => f.GetValue(null)).ToArray();

    /// <summary>The game's own statics as name=value, for naming the ones that part.</summary>
    public static Dictionary<string, string> GameStatics() => StaticFields.Where(f => !(f.DeclaringType.Namespace ?? "").StartsWith("BossPilot") && !f.Name.StartsWith("upTimer"))
        .ToDictionary(f => f.DeclaringType.Name + "." + f.Name, f => f.GetValue(null)?.ToString() ?? "null");

    /// <summary>The names of the statics that differ between two StaticValues.</summary>
    public static string StaticDiff(object[] a, object[] b)
    {
        if (a == null || b == null) return "?";
        var names = new List<string>();
        for (int i = 0; i < StaticFields.Length && i < a.Length && i < b.Length; i++)
            if (!Equals(a[i], b[i])) names.Add($"{StaticFields[i].DeclaringType.Name}.{StaticFields[i].Name} {a[i]} vs {b[i]}");
        return string.Join(", ", names.Take(12));
    }

    /// <summary>A working copy of a harness object graph (our objects and collections deep, game objects shared): a rollout
    /// runs on it, so the live graph is never written. Copy the copy again for each rollout.</summary>
    public static object CloneGraph(object o) => SnapGraph(o, new Dictionary<object, object>(ReferenceEqualityComparer.Instance));

    /// <summary>
    /// A rollout of a boss fight: the fight runner's plan and context are copied (CloneGraph) and swapped in while it runs, so
    /// the live plan is never written and needs no restore; the runner's boss life fraction is put back after.
    /// </summary>
    public static Rollout RunOn(BossPlan plan, FightContext ctx, State s, Policy p, int ticks, Func<Player, int, bool> observe = null)
    {
        var seen = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        var planCopy = (BossPlan)SnapGraph(plan, seen);
        var ctxCopy = (FightContext)SnapGraph(ctx, seen);
        TrialRunner trial = TrialRunner.Instance;
        float hp = trial.BossHpFraction;
        var was = trial.SwapFight(planCopy, ctxCopy);
        try { return Run(s, p, ticks, observe); }
        finally
        {
            trial.SwapFight(was.Plan, was.Context);
            trial.SetBossHpFraction(hp);
        }
    }

    /// <summary>Per field of `o` (its own and inherited), a hash of the value: for naming the fields a restore did not give back.</summary>
    public static Dictionary<string, string> FieldHashes(object o)
    {
        var d = new Dictionary<string, string>();
        for (Type k = o.GetType(); k != null && k != typeof(object); k = k.BaseType)
            foreach (FieldInfo f in k.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                object v = f.GetValue(o);
                d[k.Name + "." + f.Name] = v == null ? "null" : v.GetType().IsValueType ? v.ToString() : DeepHash(v);
            }
        return d;
    }

    private static object SnapGraph(object o, Dictionary<object, object> seen)
    {
        if (seen.TryGetValue(o, out object done)) return done;
        Type t = o.GetType();
        object b = RuntimeHelpers.GetUninitializedObject(t);
        seen[o] = b;
        Copier.Of(t).Copy(o, b);
        foreach (FieldInfo f in RefFields(t)) f.SetValue(b, Copied(f.GetValue(o), seen));
        return b;
    }

    /// <summary>The snapshot `b` back into the live `o`: its own BossPilot objects restored in place, collections and arrays fresh.</summary>
    private static void PutGraph(object o, object b, HashSet<object> done)
    {
        if (!done.Add(o)) return;
        Type t = o.GetType();
        FieldInfo[] refs = RefFields(t);
        object[] liveRefs = refs.Select(f => f.GetValue(o)).ToArray();
        Copier.Of(t).Copy(b, o);
        for (int i = 0; i < refs.Length; i++)
        {
            object saved = refs[i].GetValue(b), live = liveRefs[i];
            if (saved != null && Graphed(saved.GetType()) && live != null && live.GetType() == saved.GetType())
            {
                refs[i].SetValue(o, live);
                PutGraph(live, saved, done);
            }
            else refs[i].SetValue(o, Copied(saved, new Dictionary<object, object>(ReferenceEqualityComparer.Instance)));
        }
    }


    // ---------------------------------------------------------------- debugging: where a rollout and the game part

    /// <summary>Hashes of the parts of the state a rollout depends on, to find the first part that differs between two moments.</summary>
    public static string PartHashes(params object[] extras)
    {
        var parts = new List<string>
        {
            "player " + DeepHash(Main.player[Main.myPlayer]),
            "npc " + Combine(Main.npc.Where(n => n.active).Select(DeepHash)),
            "proj " + Combine(Main.projectile.Where(x => x.active).Select(DeepHash)),
            "item " + Combine(Main.item.Where(x => x.active).Select(DeepHash)),
            "rand " + DeepHash(Main._rand),
            "game statics " + Combine(StaticFields.Where(f => !(f.DeclaringType.Namespace ?? "").StartsWith("BossPilot") && !f.Name.StartsWith("upTimer")).Select(f => (f.GetValue(null)?.GetHashCode() ?? 0).ToString())),
            "mod statics " + Combine(StaticFields.Where(f => (f.DeclaringType.Namespace ?? "").StartsWith("BossPilot")).Select(f => (f.GetValue(null)?.GetHashCode() ?? 0).ToString())),
            "mouse " + Main.mouseX + "," + Main.mouseY + " screen " + Main.screenPosition,
            "tiles " + TileHash(new Rectangle((int)(Main.LocalPlayer.Center.X / 16) - 60, (int)(Main.LocalPlayer.Center.Y / 16) - 40, 120, 80)),
            "scene " + DeepHash(Main.SceneMetrics),
            "modplayers " + Combine(ModPlayerHashes()),
        };
        foreach (object e in extras) if (e != null) parts.Add(e.GetType().Name + " " + DeepHash(e));
        return string.Join("; ", parts);
    }

    private static IEnumerable<string> ModPlayerHashes()
    {
        var list = new List<string>();
        foreach (Terraria.ModLoader.ModPlayer mp in Main.LocalPlayer.ModPlayers) list.Add(mp.GetType().Name + DeepHash(mp));
        return list;
    }

    private static string TileHash(Rectangle r)
    {
        var h = new HashCode();
        foreach (Array a in TileArrays())
        {
            Array buf = CopyRegion(a, Rectangle.Intersect(r, new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2)));
            foreach (object x in buf) h.Add(x);
        }
        return h.ToHashCode().ToString("x8");
    }

    private static string Combine(IEnumerable<string> xs)
    {
        var h = new HashCode();
        foreach (string x in xs) h.Add(x);
        return h.ToHashCode().ToString("x8");
    }

    private static string DeepHash(object o)
    {
        var h = new HashCode();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Add(object v, int depth)
        {
            switch (v)
            {
                case null: h.Add(0); return;
                case string str: h.Add(str); return;
                case Array a when a.GetType().GetElementType().IsValueType:
                    foreach (object x in a) h.Add(x);
                    return;
                case Array a:
                    if (depth > 0) foreach (object x in a) Add(x, depth - 1);
                    return;
            }
            Type t = v.GetType();
            if (t.IsValueType) { h.Add(v); return; }
            if (depth <= 0 || !seen.Add(v) || typeof(Delegate).IsAssignableFrom(t)) return;
            if (!(Ours(t) || t == typeof(Item) || t == typeof(Player) || t == typeof(NPC) || t == typeof(Projectile) || t == typeof(UnifiedRandom) || t == typeof(SceneMetrics) || Collection(t) || t.IsSubclassOf(typeof(Terraria.ModLoader.ModPlayer)))) return;
            if (v is System.Collections.IEnumerable en && Collection(t)) { foreach (object x in en) Add(x, depth - 1); return; }
            for (Type k = t; k != null && k != typeof(object); k = k.BaseType)
                foreach (FieldInfo f in k.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    Add(f.GetValue(v), depth - 1);
        }
        Add(o, 4);
        return h.ToHashCode().ToString("x8");
    }

    private static void Rescan() =>
        Main.SceneMetrics.ScanAndExportToMain(new SceneMetricsScanSettings { BiomeScanCenterPositionInWorld = Main.LocalPlayer.Center });

    // ---------------------------------------------------------------- copying

    private static Array[] TileArrays() =>
    [
        Main.tile.GetData<TileTypeData>(), Main.tile.GetData<WallTypeData>(), Main.tile.GetData<LiquidData>(),
        Main.tile.GetData<TileWallWireStateData>(), Main.tile.GetData<TileWallBrightnessInvisibilityData>(),
    ];

    // Tilemap index = y + x * Main.tile.Height (the map is allocated at the largest world size, so not Main.maxTilesY): a column is contiguous.
    private static Array CopyRegion(Array a, Rectangle r)
    {
        Array buf = Array.CreateInstance(a.GetType().GetElementType(), r.Width * r.Height);
        for (int x = 0; x < r.Width; x++) Array.Copy(a, (r.X + x) * Main.tile.Height + r.Y, buf, x * r.Height, r.Height);
        return buf;
    }

    private static void PasteRegion(Array a, Array buf, Rectangle r)
    {
        for (int x = 0; x < r.Width; x++) Array.Copy(buf, x * r.Height, a, (r.X + x) * Main.tile.Height + r.Y, r.Height);
    }

    /// <summary>A detached copy of `o`: every field, with its own arrays, Items and mount.</summary>
    private static object Snap(object o)
    {
        if (o == null) return null;
        Type t = o.GetType();
        object b = RuntimeHelpers.GetUninitializedObject(t);
        Copier c = Copier.Of(t);
        c.Copy(o, b);
        foreach (FieldInfo f in c.Deep)
            if (f.GetValue(o) is object v) f.SetValue(b, Detached(v));
        return b;
    }

    /// <summary>Writes the snapshot `b` back into the live object `o` (the same object and arrays, so references stay valid).</summary>
    private static void Put(object o, object b)
    {
        if (o == null || b == null) return;
        Copier c = Copier.Of(o.GetType());
        // Arrays the live object will keep: their contents, before the field copy points them at the snapshot's.
        var keep = new List<(FieldInfo F, Array Live)>();
        foreach (FieldInfo f in c.Deep)
            if (f.GetValue(o) is Array live && f.GetValue(b) is Array saved && live.Length == saved.Length && live.GetType() == saved.GetType())
                keep.Add((f, live));
        c.Copy(b, o);
        foreach (FieldInfo f in c.Deep)
        {
            object saved = f.GetValue(b);
            (FieldInfo F, Array Live) k = keep.FirstOrDefault(x => x.F == f);
            if (k.Live != null)
            {
                if (saved is Item[] items)
                    for (int i = 0; i < items.Length; i++) k.Live.SetValue(items[i]?.Clone(), i);
                else Array.Copy((Array)saved, k.Live, k.Live.Length);
                f.SetValue(o, k.Live);
            }
            else f.SetValue(o, saved == null ? null : Detached(saved));
        }
    }

    private static object Detached(object v) => v switch
    {
        Item[] items => items.Select(i => i?.Clone()).ToArray(),
        Array a => a.Clone(),
        Item i => i.Clone(),
        Mount m => Snap(m),
        // The pickaxe's per-tile damage (Player.hitTile): its own entries, or a rollout's swings carry into the next one.
        HitTile h => SnapHitTile(h),
        _ => v,
    };

    private static HitTile SnapHitTile(HitTile h)
    {
        var b = (HitTile)Snap(h);
        b.data = h.data?.Select(d => (HitTile.HitTileObject)Snap(d)).ToArray();
        return b;
    }

    /// <summary>Per type: a compiled copy of the writable fields (readonly ones by reflection), and the fields needing their own copy.</summary>
    private sealed class Copier
    {
        private static readonly Dictionary<Type, Copier> cache = [];
        private readonly Action<object, object> copy;
        private readonly FieldInfo[] readOnly;
        public readonly FieldInfo[] Deep;

        public static Copier Of(Type t)
        {
            if (!cache.TryGetValue(t, out Copier c)) cache[t] = c = new Copier(t);
            return c;
        }

        private Copier(Type t)
        {
            var fields = new List<FieldInfo>();
            for (Type k = t; k != null && k != typeof(object); k = k.BaseType)
                fields.AddRange(k.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
            var dm = new DynamicMethod($"fork_copy_{t.Name}", null, [typeof(object), typeof(object)], typeof(KernelFork).Module, true);
            ILGenerator il = dm.GetILGenerator();
            foreach (FieldInfo f in fields.Where(f => !f.IsInitOnly))
            {
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Castclass, t);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, t);
                il.Emit(OpCodes.Ldfld, f);
                il.Emit(OpCodes.Stfld, f);
            }
            il.Emit(OpCodes.Ret);
            copy = dm.CreateDelegate<Action<object, object>>();
            readOnly = fields.Where(f => f.IsInitOnly).ToArray();
            Deep = fields.Where(f => f.FieldType.IsArray || f.FieldType == typeof(Item) || f.FieldType == typeof(Mount) || f.FieldType == typeof(HitTile)).ToArray();
        }

        public void Copy(object from, object to)
        {
            copy(from, to);
            foreach (FieldInfo f in readOnly) f.SetValue(to, f.GetValue(from));
        }
    }
}

/// <summary>KernelFork's leak guard: a tile killed during a rollout outside the taken region.</summary>
public sealed class ForkLeakTile : Terraria.ModLoader.GlobalTile
{
    public override void KillTile(int i, int j, int type, ref bool fail, ref bool effectOnly, ref bool noItem)
    {
        if (!fail && !effectOnly) KernelFork.NoteTileKill(i, j);
    }
}

/// <summary>KernelFork's leak guard: a wall killed during a rollout outside the taken region.</summary>
public sealed class ForkLeakWall : Terraria.ModLoader.GlobalWall
{
    public override void KillWall(int i, int j, int type, ref bool fail)
    {
        if (!fail) KernelFork.NoteTileKill(i, j);
    }
}
