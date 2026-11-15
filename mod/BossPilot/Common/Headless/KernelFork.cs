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
/// game's state: every static field of the game's simulation classes and every object reachable from one (the pilot, the
/// NPC, projectile and item slots, both random generators, dust and gore, the world's trackers and timers...), the chests,
/// the liquid queues and the tiles of a region. Run then calls Main.Update forward under a policy that sets the pilot's
/// controls, and Restore puts everything back, so the next real tick starts from the same state. While a rollout runs,
/// Active is true: the harness's own per-tick hooks (the campaign's controls, hit and hurt notes, the cheat audit,
/// recorders) stand aside, and the policy drives the pilot instead. A Take and a Restore leave the live game as it was
/// (no rescan, nothing written): Census is the check of that, WorldHash the cheap one for tiles and chests.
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

    public sealed class State : IDisposable
    {
        internal (FieldInfo F, object V)[] statics;
        internal Held game, chests;
        internal ulong chestSign;
        internal int[] liquid, liquidBuffer;
        internal Rectangle region;
        internal Array[] tiles;
        internal (object Live, object Snap)[] extras = [];
        internal (FieldInfo F, object Live, object Snap)[] staticRefs = [];
        public double TakeMs;
        /// <summary>Of TakeMs: the game's statics and objects, the liquid queues and chests, the tiles, this mod's objects.</summary>
        public double[] TakeParts = new double[4];
        /// <summary>Objects of the game the state holds a copy of (but tiles, liquids and chests).</summary>
        public int Objects => game.Live.Count;

        /// <summary>A State that is done with (Dispose, or no longer referenced) gives its copies back: the tile planes and
        /// liquid queues to a pool by size, the game's objects' copies as a whole. A Take a decision copied some 80 MB
        /// into fresh memory each time (a whole world's tiles on the large-object heap, 30 000 objects for the
        /// collector to promote); the next Take writes over what this State held. Never use a State after Dispose.</summary>
        public void Dispose()
        {
            GiveBack();
            GC.SuppressFinalize(this);
        }

        ~State() => GiveBack();

        private void GiveBack()
        {
            foreach (Array a in (tiles ?? []).Append(liquid).Append(liquidBuffer))
            {
                if (a == null) continue;
                var bag = pool.GetOrAdd((a.GetType(), a.Length), _ => new System.Collections.Concurrent.ConcurrentBag<Array>());
                if (bag.Count < 2) bag.Add(a);
            }
            if (game != null && spare.Count < 2) spare.Add(game);
            (tiles, liquid, liquidBuffer, game) = (null, null, null, null);
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type, int), System.Collections.Concurrent.ConcurrentBag<Array>> pool = new();
    private static readonly System.Collections.Concurrent.ConcurrentBag<Held> spare = [];

    private static Array Rent(Type element, int length) =>
        pool.TryGetValue((element.MakeArrayType(), length), out var bag) && bag.TryTake(out Array old) ? old : Array.CreateInstance(element, length);

    private static FieldInfo[] staticFields, staticRefFields;

    private static FieldInfo[] StaticRefFields => staticRefFields ??= typeof(KernelFork).Assembly.GetTypes()
        .Where(t => t.Namespace is string n && (n.StartsWith("BossPilot.Common.Tactics") || n.StartsWith("BossPilot.Bosses") || n == "BossPilot.Common"
            || n.StartsWith("BossPilot.Common.Movement")) && !t.ContainsGenericParameters)
        .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        .Where(f => !f.IsLiteral && !f.IsInitOnly && !f.FieldType.IsValueType && !typeof(Delegate).IsAssignableFrom(f.FieldType)
                    && !f.IsDefined(typeof(ThreadStaticAttribute)) && !(f.FieldType == typeof(string)))
        .ToArray();

    /// <summary>Every value static of this mod (AutoPilot.BridgeLineY, the movement models' constants...), all but this namespace's own.</summary>
    private static FieldInfo[] ModStaticFields => staticFields ??= typeof(KernelFork).Assembly.GetTypes()
        .Where(t => t.Namespace is string n && n.StartsWith("BossPilot") && !n.StartsWith("BossPilot.Common.Headless") && !t.ContainsGenericParameters)
        .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        .Where(f => !f.IsLiteral && !f.IsInitOnly && f.FieldType.IsValueType && !f.IsDefined(typeof(ThreadStaticAttribute)))
        .ToArray();

    /// <summary>The value statics a state holds, the game's and the mod's (debugging: PartHashes, StaticDiff).</summary>
    private static FieldInfo[] StaticFields => allStaticFields ??= GameRoots.Where(r => r.Value).Select(r => r.F).Concat(ModStaticFields).ToArray();
    private static FieldInfo[] allStaticFields;

    /// <summary>The game's state now, with the tiles of `region` (tile coordinates).</summary>
    /// <summary>`extras`: the harness's own controller objects a rollout runs (the fight plan): copied with every BossPilot object
    /// they reach, so the plan's state goes back too.</summary>
    public static State Take(Rectangle region, params object[] extras)
    {
        var sw = Stopwatch.StartNew();
        region = Rectangle.Intersect(region, new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2));
        var s = new State { statics = ModStaticFields.Select(f => (f, f.GetValue(null))).ToArray(), game = HoldGame(), region = region };
        s.TakeParts[0] = sw.Elapsed.TotalMilliseconds;
        s.liquid = TakeLiquids();
        s.liquidBuffer = TakeLiquidBuffers();
        (s.chests, s.chestSign) = HoldChests();
        s.TakeParts[1] = sw.Elapsed.TotalMilliseconds;
        s.tiles = TileArrays().Select(a => CopyRegion(a, region, pooled: true)).ToArray();
        s.TakeParts[2] = sw.Elapsed.TotalMilliseconds;
        var seen = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        // Every component of this mod on the pilot goes back too (the game's own objects are in `game`).
        var roots = extras.Where(e => e != null).ToList();
        foreach (Terraria.ModLoader.ModPlayer mp in Main.LocalPlayer.ModPlayers) roots.Add(mp);
        s.extras = roots.Select(e => (e, SnapGraph(e, seen))).ToArray();
        // The plans' shared static objects (planners, caches): their state goes back too.
        s.staticRefs = StaticRefFields.Select(f => (f, v: f.GetValue(null))).Where(x => x.v != null)
            .Select(x => (x.f, x.v, Copied(x.v, seen))).ToArray();
        s.TakeMs = sw.Elapsed.TotalMilliseconds;
        for (int i = 3; i > 0; i--) s.TakeParts[i] = (i == 3 ? s.TakeMs : s.TakeParts[i]) - s.TakeParts[i - 1];
        return s;
    }

    /// <summary>Of the last Restore, in ms: the game's statics and objects, liquids and chests, tiles, this mod's objects.</summary>
    public static readonly double[] RestoreParts = new double[4];

    public static void Restore(State s)
    {
        var sw = Stopwatch.StartNew();
        PutBack(s.game);
        foreach ((FieldInfo f, object v) in s.statics) f.SetValue(null, v);
        double t0 = sw.Elapsed.TotalMilliseconds;
        PutLiquids(s.liquid);
        PutLiquidBuffers(s.liquidBuffer);
        if (ChestSign() != s.chestSign) PutBack(s.chests);
        double t1 = sw.Elapsed.TotalMilliseconds;
        Array[] live = TileArrays();
        for (int k = 0; k < live.Length; k++) PasteRegion(live[k], s.tiles[k], s.region);
        PutBackOutside();
        double t2 = sw.Elapsed.TotalMilliseconds;
        var done = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach ((object o, object b) in s.extras) PutGraph(o, b, done);
        foreach ((FieldInfo f, object was, object snap) in s.staticRefs)
        {
            if (snap != null && Graphed(snap.GetType()) && f.GetValue(null) == was) PutGraph(was, snap, done);
            else f.SetValue(null, Copied(snap, new Dictionary<object, object>(ReferenceEqualityComparer.Instance)));
        }
        (RestoreParts[0], RestoreParts[1], RestoreParts[2], RestoreParts[3]) = (t0, t1 - t0, t2 - t1, sw.Elapsed.TotalMilliseconds - t2);
    }

    // ---------------------------------------------------------------- the game's statics and all that hangs from them

    /// <summary>
    /// What a State holds of the game beside tiles, liquids and chests: every static field of the game's simulation
    /// classes (Roots) and every object reachable from one (Live), each with a shallow copy taken at the same moment
    /// (Copy). A restore writes each copy back into the object it came from, so the objects that existed at the Take are
    /// again as they were, with their references to each other (the entity slots, lists and tables hold the objects they
    /// held); objects made after the Take are no longer referenced by anything held.
    /// </summary>
    internal sealed class Held
    {
        public readonly List<object> Live = [], Copy = [];
        public (FieldInfo F, object V)[] Roots = [];
    }

    internal enum Kind : byte { Skip, Raw, Refs, Object }

    /// <summary>How objects of a type are held: not at all, an array cloned as it is, an array whose elements lead on,
    /// an object whose fields lead on (Refs: reference fields, Structs: struct fields with references inside).</summary>
    internal sealed class Shape
    {
        public Kind Kind;
        public FieldInfo[] Refs = [], Structs = [];
        public bool StructElements, Final;
        public Action<object, object> Back;
        public Action<object, Holder> Visit;
    }

    private static readonly Dictionary<Type, Shape> shapes = [];
    private static readonly Func<object, object> Clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Func<object, object>>();

    /// <summary>Namespaces of the game whose objects are not held, beside the Closed ones: placeholders of unloaded mods,
    /// the map, the drop rules (content tables).</summary>
    private static readonly string[] Unheld = ["Terraria.ModLoader.Default", "Terraria.Map", "Terraria.GameContent.ItemDropRules"];

    /// <summary>Classes whose objects are held: the game's own (but interface, drawing, sound, the loader's machinery, mods
    /// and their systems) and the collections. This mod's objects go back through `extras` and its static references.</summary>
    private static bool HeldType(Type t)
    {
        if (typeof(Delegate).IsAssignableFrom(t) || typeof(MemberInfo).IsAssignableFrom(t) || typeof(Terraria.ModLoader.Mod).IsAssignableFrom(t)
            || typeof(Terraria.ModLoader.ModSystem).IsAssignableFrom(t)) return false;
        string n = t.Namespace ?? "";
        if (n.StartsWith("System.Collections") || t.FullName!.StartsWith("System.Random") || t == typeof(System.Text.StringBuilder)) return true;
        return n.StartsWith("Terraria") && !Closed.Concat(Unheld).Any(c => n == c || n.StartsWith(c + "."));
    }

    private static readonly Dictionary<Type, bool> leads = [];

    /// <summary>How an object of a class or an array type is held (from the type alone: a type may refer to itself).</summary>
    private static Kind KindOf(Type t)
    {
        if (!t.IsArray) return HeldType(t) ? Kind.Object : Kind.Skip;
        Type e = t.GetElementType()!;
        if (e.IsPointer) return Kind.Skip;
        if (e.IsValueType) return Leads(e) ? Kind.Refs : Kind.Raw;
        return Followed(e) ? Kind.Refs : Kind.Raw;
    }

    /// <summary>A field of this type may hold an object the walk enters.</summary>
    private static bool Followed(Type ft) => !ft.IsValueType && !ft.IsPointer && ft != typeof(string) && !typeof(Delegate).IsAssignableFrom(ft)
        && !typeof(MemberInfo).IsAssignableFrom(ft) && !(ft.IsSealed && KindOf(ft) == Kind.Skip);

    /// <summary>A struct with a followed reference somewhere inside.</summary>
    private static bool Leads(Type t)
    {
        if (leads.TryGetValue(t, out bool yes)) return yes;
        leads[t] = false;
        if (t.IsPrimitive || t.IsEnum || RawSize(t) > 0) return false;
        foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            if (f.FieldType.IsValueType ? Leads(f.FieldType) : Followed(f.FieldType)) yes = true;
        return leads[t] = yes;
    }

    private static Shape ShapeOf(Type t)
    {
        if (shapes.TryGetValue(t, out Shape s)) return s;
        shapes[t] = s = new Shape();
        if (t.IsArray)
        {
            s.Kind = KindOf(t);
            s.StructElements = s.Kind == Kind.Refs && t.GetElementType()!.IsValueType;
            return s;
        }
        if (!t.IsValueType && !HeldType(t)) return s;
        var fields = new List<FieldInfo>();
        for (Type k = t; k != null && k != typeof(object) && k != typeof(ValueType) && (t.IsValueType || HeldType(k)); k = k.BaseType)
            fields.AddRange(k.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
        var refs = new List<FieldInfo>();
        var structs = new List<FieldInfo>();
        foreach (FieldInfo f in fields)
        {
            if (f.FieldType.IsValueType ? Leads(f.FieldType) : false) structs.Add(f);
            else if (Followed(f.FieldType)) refs.Add(f);
        }
        s.Refs = refs.ToArray();
        s.Structs = structs.ToArray();
        if (t.IsValueType) return s;
        s.Kind = Kind.Object;
        // The copy back: every field these classes declare that can be written (a readonly field cannot have changed).
        var dm = new DynamicMethod($"fork_back_{t.Name}", null, [typeof(object), typeof(object)], typeof(KernelFork).Module, true);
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
        s.Back = dm.CreateDelegate<Action<object, object>>();
        // The walk on: Reach for every reference field, those inside struct fields too (no reflection, nothing boxed).
        var vm = new DynamicMethod($"fork_visit_{t.Name}", null, [typeof(object), typeof(Holder)], typeof(KernelFork).Module, true);
        il = vm.GetILGenerator();
        MethodInfo reach = typeof(Holder).GetMethod(nameof(Holder.Reach))!;
        void Emit(Shape shape, List<FieldInfo> path)
        {
            foreach (FieldInfo f in shape.Refs)
            {
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, t);
                foreach (FieldInfo via in path) il.Emit(OpCodes.Ldflda, via);
                il.Emit(OpCodes.Ldfld, f);
                il.Emit(OpCodes.Call, reach);
            }
            foreach (FieldInfo f in shape.Structs) Emit(ShapeOf(f.FieldType), [.. path, f]);
        }
        Emit(s, []);
        il.Emit(OpCodes.Ret);
        s.Visit = vm.CreateDelegate<Action<object, Holder>>();
        // A copy of an object with a finalizer must never be finalized (it would release what the live object uses).
        s.Final = t.GetMethod("Finalize", BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes)?.DeclaringType != typeof(object);
        return s;
    }

    /// <summary>The walk from the roots: every object reached once, copied, and its references followed. Of the players
    /// only the pilot is entered (the other slots are never simulated).</summary>
    internal sealed class Holder(Held into, object pilot, int limit = int.MaxValue, HashSet<object> seen = null)
    {
        private readonly HashSet<object> seen = seen ?? new(ReferenceEqualityComparer.Instance);
        private readonly Stack<object> todo = new();
        private Type lastType;
        private Shape lastShape;
        public bool Over;

        private Shape Of(Type t)
        {
            if (!ReferenceEquals(t, lastType)) (lastType, lastShape) = (t, ShapeOf(t));
            return lastShape;
        }

        public void Reach(object v)
        {
            if (v == null) return;
            Type t = v.GetType();
            if (t.IsValueType) { Struct(v, t); return; }
            if (Of(t).Kind == Kind.Skip || v is Player && !ReferenceEquals(v, pilot) || !seen.Add(v)) return;
            todo.Push(v);
        }

        private void Struct(object boxed, Type t)
        {
            Shape s = ShapeOf(t);
            foreach (FieldInfo f in s.Refs) Reach(f.GetValue(boxed));
            foreach (FieldInfo f in s.Structs)
                if (f.GetValue(boxed) is object inner) Struct(inner, inner.GetType());
        }

        public void Run()
        {
            while (todo.Count > 0 && !Over)
            {
                object o = todo.Pop();
                Shape s = Of(o.GetType());
                // The copy: over the one a dead State held at this place in the walk when it is of the same type (and
                // length); the walk's order hardly changes from one Take to the next.
                int at = into.Live.Count;
                object was = at < into.Copy.Count ? into.Copy[at] : null;
                bool fits = was != null && ReferenceEquals(was.GetType(), o.GetType());
                into.Live.Add(o);
                if (s.Kind == Kind.Object)
                {
                    if (fits) s.Back(o, was);
                    else
                    {
                        was = Clone(o);
                        if (s.Final) GC.SuppressFinalize(was);
                    }
                    if (at < into.Copy.Count) into.Copy[at] = was;
                    else into.Copy.Add(was);
                    s.Visit(o, this);
                }
                else
                {
                    var a = (Array)o;
                    if (fits && ((Array)was).Length == a.Length) Array.Copy(a, (Array)was, a.Length);
                    else was = a.Clone();
                    if (at < into.Copy.Count) into.Copy[at] = was;
                    else into.Copy.Add(was);
                    if (s.Kind == Kind.Refs && s.StructElements)
                    {
                        foreach (object v in a)
                            if (v != null) Struct(v, v.GetType());
                    }
                    else if (s.Kind == Kind.Refs && a is object[] flat)
                        foreach (object v in flat) Reach(v);
                    else if (s.Kind == Kind.Refs)
                        foreach (object v in a) Reach(v);
                }
                Over = into.Live.Count > limit;
            }
        }
    }

    private sealed class Root
    {
        public string Name;
        public FieldInfo F;
        /// <summary>A value (its field is put back), a struct with references inside (they are followed too), a field
        /// that cannot be written (only what hangs from it is held).</summary>
        public bool Value, Leads, Fixed;
    }

    /// <summary>Namespaces of the game whose statics are not held (beside the Closed ones): content tables (ids and their
    /// sets, object data, drop rules, the bestiary's entries, world generation), files, input, chat. Classes of the
    /// game's own namespace that belong to the host, not the simulation, and the registry of the shops. Statics held
    /// another way.</summary>
    private static readonly string[] NoRoots =
    [
        "Terraria.ID", "Terraria.ObjectData", "Terraria.IO", "Terraria.GameInput", "Terraria.Chat", "Terraria.Map", "Terraria.WorldBuilding",
        "Terraria.GameContent.Bestiary", "Terraria.GameContent.ItemDropRules", "Terraria.GameContent.Creative", "Terraria.GameContent.Generation",
        "Terraria.GameContent.Biomes", "Terraria.GameContent.Personalities",
    ];
    private static readonly string[] HostTypes =
    [
        "Terraria.Program", "Terraria.MonoLaunch", "Terraria.Netplay", "Terraria.MessageBuffer", "Terraria.RemoteClient",
        "Terraria.RemoteServer", "Terraria.TimeLogger", "Terraria.Lang", "Terraria.IngameOptions", "Terraria.FrameSkipTest", "Terraria.TestHighFPSIssues",
        "Terraria.ModLoader.NPCShopDatabase",
    ];
    private static readonly string[] HeldApart =
        ["Terraria.Main.tile", "Terraria.Main.liquid", "Terraria.Main.liquidBuffer", "Terraria.Main.player", "Terraria.Main.chest", "Terraria.Main.upTimer"];

    /// <summary>Objects (and bytes of arrays) a single root may lead to; a root over it is a content table (recipes, the
    /// bestiary) or a host buffer (the net messages'): not held, named in the log once, and a census (which reads them
    /// all) shows whether one ever changes.</summary>
    private const int RootLimit = 25_000, RootBytes = 8_000_000;

    private static Root[] gameRoots;

    /// <summary>The static fields of the game a State holds: all of the simulation's classes (see NoRoots, HostTypes,
    /// HeldApart), thread statics included (the generators: rollouts run on the game's thread).</summary>
    private static Root[] GameRoots => gameRoots ??= BuildRoots();

    private static Root[] BuildRoots()
    {
        var sw = Stopwatch.StartNew();
        var roots = new List<Root>();
        var skipped = new List<string>();
        var big = new List<(string Name, int Objects, long Bytes)>();
        object pilot = Main.player[Main.myPlayer];
        foreach ((string name, FieldInfo f) in CensusRoots)
        {
            string n = f.DeclaringType!.Namespace!;
            if (!n.StartsWith("Terraria") || NoRoots.Any(c => n == c || n.StartsWith(c + "."))
                || HostTypes.Any(h => f.DeclaringType.FullName == h || f.DeclaringType.FullName!.StartsWith(h + "+")) || HeldApart.Contains(name)) continue;
            Type ft = f.FieldType;
            var r = new Root { Name = name, F = f, Value = ft.IsValueType, Fixed = f.IsInitOnly };
            object v;
            try { v = f.GetValue(null); }
            catch (Exception) { continue; }
            if (ft.IsValueType)
            {
                r.Leads = Leads(ft);
                if (r.Fixed && !r.Leads) continue;
            }
            else if (!Followed(ft))
            {
                if (r.Fixed) continue;
            }
            else
            {
                r.Leads = true;
                var held = new Held();
                var trial = new Holder(held, pilot, RootLimit);
                trial.Reach(v);
                trial.Run();
                long bytes = held.Live.Sum(o => o is Array a ? (long)a.Length * Math.Max(1, RawSize(a.GetType().GetElementType())) : 64L);
                if (trial.Over || bytes > RootBytes) { skipped.Add(name); continue; }
                if (held.Live.Count > 500 || bytes > 200_000) big.Add((name, held.Live.Count, bytes));
            }
            roots.Add(r);
        }
        Console.WriteLine($"[BossPilot] KernelFork: {roots.Count} static fields of the game held ({roots.Count(r => r.Leads)} lead to objects), in {sw.ElapsedMilliseconds} ms; "
            + $"not held, over {RootLimit} objects or {RootBytes} bytes: {string.Join(" ", skipped)}; the largest held (objects, about bytes): "
            + string.Join(" ", big.OrderByDescending(b => b.Bytes).Select(b => $"{b.Name}({b.Objects},{b.Bytes})")));
        return roots.ToArray();
    }

    /// <summary>Debugging: static fields left out of the game's part of a State, by a part of their names (BOSSPILOT_FORK_SKIP=a,b).</summary>
    private static readonly string[] SkipRoots = (Environment.GetEnvironmentVariable("BOSSPILOT_FORK_SKIP") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static readonly HashSet<object> seenInGame = new(1 << 16, ReferenceEqualityComparer.Instance);

    private static Held HoldGame()
    {
        // A dead State's lists and copies, written over (see Holder.Run), or new ones.
        if (!spare.TryTake(out Held h)) h = new Held();
        h.Live.Clear();
        Root[] all = GameRoots;
        seenInGame.Clear();
        var walk = new Holder(h, Main.player[Main.myPlayer], int.MaxValue, seenInGame);
        var values = new List<(FieldInfo, object)>(all.Length);
        foreach (Root r in all)
        {
            if (SkipRoots.Length > 0 && SkipRoots.Any(r.Name.Contains)) continue;
            object v = r.F.GetValue(null);
            if (!r.Fixed) values.Add((r.F, v));
            if (r.Leads) walk.Reach(v);
        }
        walk.Reach(Main.player[Main.myPlayer]);
        walk.Run();
        if (h.Copy.Count > h.Live.Count) h.Copy.RemoveRange(h.Live.Count, h.Copy.Count - h.Live.Count);
        h.Roots = values.ToArray();
        return h;
    }

    private static void PutBack(Held h)
    {
        List<object> live = h.Live, copy = h.Copy;
        for (int i = 0; i < live.Count; i++)
        {
            if (live[i] is Array a) Array.Copy((Array)copy[i], a, a.Length);
            else ShapeOf(live[i].GetType()).Back(copy[i], live[i]);
        }
        foreach ((FieldInfo f, object v) in h.Roots) f.SetValue(null, v);
    }

    // ---------------------------------------------------------------- the leak check

    /// <summary>
    /// A hash of every tile of the world (all five planes: tile types, walls, liquids, frames and flags, brightness)
    /// and of the chests' contents (ChestSign): the check that a rollout and its Restore left the world as it was.
    /// About 70 MB a 4200 x 1200 world; cheap enough for every episode and every k-th decision.
    /// </summary>
    public static ulong WorldHash()
    {
        ulong a = 0x9E3779B97F4A7C15UL, b = 0xC2B2AE3D27D4EB4FUL, c = 0x165667B19E3779F9UL, d = 0x27D4EB2F165667C5UL;
        foreach (Array plane in TileArrays())
        {
            int size = RawSize(plane.GetType().GetElementType()), column = Main.tile.Height * size, used = Main.maxTilesY * size;
            ref byte first = ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(plane);
            for (int x = 0; x < Main.maxTilesX; x++)
            {
                ReadOnlySpan<byte> bytes = System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AddByteOffset(ref first, (nint)((long)x * column)), used);
                ReadOnlySpan<ulong> words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(bytes);
                int i = 0;
                for (; i + 4 <= words.Length; i += 4)
                {
                    a = (System.Numerics.BitOperations.RotateLeft(a, 23) ^ words[i]) * 0x9FB21C651E98DF25UL;
                    b = (System.Numerics.BitOperations.RotateLeft(b, 23) ^ words[i + 1]) * 0x9FB21C651E98DF25UL;
                    c = (System.Numerics.BitOperations.RotateLeft(c, 23) ^ words[i + 2]) * 0x9FB21C651E98DF25UL;
                    d = (System.Numerics.BitOperations.RotateLeft(d, 23) ^ words[i + 3]) * 0x9FB21C651E98DF25UL;
                }
                for (; i < words.Length; i++) a = (System.Numerics.BitOperations.RotateLeft(a, 23) ^ words[i]) * 0x9FB21C651E98DF25UL;
                for (int k = words.Length * 8; k < bytes.Length; k++) b = (System.Numerics.BitOperations.RotateLeft(b, 23) ^ bytes[k]) * 0x9FB21C651E98DF25UL;
            }
        }
        return a ^ System.Numerics.BitOperations.RotateLeft(b, 17) ^ System.Numerics.BitOperations.RotateLeft(c, 31) ^ System.Numerics.BitOperations.RotateLeft(d, 47) ^ ChestSign();
    }

    // ---------------------------------------------------------------- chests and liquids

    private static Held chestsHeld;
    private static ulong chestsSign;

    /// <summary>The chests' places, names, frames and every slot's item type, stack and prefix, as one number.</summary>
    public static ulong ChestSign()
    {
        ulong h = 1469598103934665603UL;
        Chest[] all = Main.chest;
        for (int i = 0; i < all.Length; i++)
        {
            Chest c = all[i];
            if (c == null) continue;
            h = (h ^ (uint)i) * 1099511628211UL;
            h = (h ^ (uint)c.x) * 1099511628211UL;
            h = (h ^ (uint)c.y) * 1099511628211UL;
            h = (h ^ (uint)(c.name?.GetHashCode() ?? 0)) * 1099511628211UL;
            h = (h ^ (uint)(c.frame * 64 + c.frameCounter * 4096 + c.eatingAnimationTime * 2 + (c.bankChest ? 1 : 0))) * 1099511628211UL;
            Item[] items = c.item;
            for (int j = 0; items != null && j < items.Length; j++)
            {
                Item it = items[j];
                h = (h ^ (it == null ? 0xfffffffful : ((ulong)(uint)it.type << 32 | (uint)it.stack) ^ (ulong)it.prefix << 56)) * 1099511628211UL;
            }
        }
        return h;
    }

    /// <summary>The chests and their items, held like the game's other objects. Chests change rarely and hold some 20 000
    /// items a world, so the copy made at one Take serves every later Take until the chests' signature changes, and a
    /// Restore writes it back only when the signature is no longer the State's.</summary>
    private static (Held, ulong) HoldChests()
    {
        ulong sign = ChestSign();
        if (chestsHeld == null || sign != chestsSign)
        {
            var h = new Held();
            var walk = new Holder(h, null);
            walk.Reach(Main.chest);
            walk.Run();
            (chestsHeld, chestsSign) = (h, sign);
        }
        return (chestsHeld, chestsSign);
    }

    private static int[] TakeLiquids()
    {
        Liquid[] live = Main.liquid;
        var a = (int[])Rent(typeof(int), live.Length * 4);
        for (int i = 0; i < live.Length; i++)
        {
            Liquid l = live[i];
            (a[4 * i], a[4 * i + 1], a[4 * i + 2], a[4 * i + 3]) = (l.x, l.y, l.kill, l.delay);
        }
        return a;
    }

    private static void PutLiquids(int[] a)
    {
        Liquid[] live = Main.liquid;
        for (int i = 0; i < live.Length; i++)
        {
            Liquid l = live[i];
            (l.x, l.y, l.kill, l.delay) = (a[4 * i], a[4 * i + 1], a[4 * i + 2], a[4 * i + 3]);
        }
    }

    private static int[] TakeLiquidBuffers()
    {
        LiquidBuffer[] live = Main.liquidBuffer;
        var a = (int[])Rent(typeof(int), live.Length * 2);
        for (int i = 0; i < live.Length; i++) (a[2 * i], a[2 * i + 1]) = (live[i].x, live[i].y);
        return a;
    }

    private static void PutLiquidBuffers(int[] a)
    {
        LiquidBuffer[] live = Main.liquidBuffer;
        for (int i = 0; i < live.Length; i++) (live[i].x, live[i].y) = (a[2 * i], a[2 * i + 1]);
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

    // ---------------------------------------------------------------- census: all a restore should give back

    /// <summary>One static field in a census: a hash of everything reachable from it, how many objects that was, and
    /// whether the walk stopped at the budget.</summary>
    public readonly record struct Seen(int Hash, int Nodes, bool Cut);

    /// <summary>Namespaces of the game whose objects a census does not open (interface, drawing, sound, the loader).</summary>
    private static readonly string[] Closed =
    [
        "Terraria.Localization", "Terraria.UI", "Terraria.GameContent.UI", "Terraria.ModLoader.UI", "Terraria.Audio", "Terraria.Social",
        "Terraria.Graphics", "Terraria.ModLoader.Core", "Terraria.ModLoader.Engine", "Terraria.ModLoader.Assets", "Terraria.ModLoader.Config",
        "Terraria.Initializers", "Terraria.Net", "Terraria.Testing", "Terraria.Server", "Terraria.Cinematics", "Terraria.GameContent.Skies",
        "Terraria.GameContent.Shaders", "Terraria.GameContent.RGB", "Terraria.GameContent.Animations", "Terraria.GameContent.Dyes",
    ];

    private static bool Opened(Type t)
    {
        if (typeof(Delegate).IsAssignableFrom(t) || typeof(MemberInfo).IsAssignableFrom(t)) return false;
        if (t == typeof(Random) || t == typeof(System.Collections.BitArray) || t.FullName!.StartsWith("System.Tuple")) return true;
        return t.Namespace is string n && (n.StartsWith("Terraria") || n.StartsWith("BossPilot")) && !Closed.Any(c => n == c || n.StartsWith(c + "."));
    }

    private static readonly Dictionary<Type, FieldInfo[]> censusFields = [];
    private static readonly Dictionary<Type, int> rawSize = [];

    /// <summary>The instance fields a census reads of `t`: its own and those of its opened bases (every base of a struct).</summary>
    private static FieldInfo[] CensusFields(Type t)
    {
        if (censusFields.TryGetValue(t, out FieldInfo[] f)) return f;
        var list = new List<FieldInfo>();
        for (Type k = t; k != null && k != typeof(object) && k != typeof(ValueType) && (t.IsValueType || Opened(k)); k = k.BaseType)
            list.AddRange(k.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(x => !x.FieldType.IsPointer && x.FieldType != typeof(IntPtr) && x.FieldType != typeof(UIntPtr)));
        return censusFields[t] = list.ToArray();
    }

    /// <summary>Bytes an element of this type takes in an array when it holds no reference (its bytes are hashed), else 0.</summary>
    private static int RawSize(Type e)
    {
        if (rawSize.TryGetValue(e, out int n)) return n;
        n = 0;
        if (e.IsValueType && !e.IsPointer)
        {
            bool refs = (bool)typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.IsReferenceOrContainsReferences))!.MakeGenericMethod(e).Invoke(null, null)!;
            if (!refs) n = (int)typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!.MakeGenericMethod(e).Invoke(null, null)!;
        }
        return rawSize[e] = n;
    }

    private static int RawHash(Array a, long count)
    {
        int size = RawSize(a.GetType().GetElementType());
        var h = new HashCode();
        ref byte first = ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(a);
        long bytes = Math.Min(count, a.LongLength) * size;
        for (long at = 0; at < bytes; at += 1 << 30)
            h.AddBytes(System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AddByteOffset(ref first, (nint)at), (int)Math.Min(1 << 30, bytes - at)));
        return h.ToHashCode();
    }

    private sealed class Walker(int budget)
    {
        public int Nodes;
        public bool Cut;
        private readonly HashSet<object> seen = new(ReferenceEqualityComparer.Instance);

        public int Hash(object v)
        {
            if (v == null) return 0;
            Type t = v.GetType();
            if (t == typeof(IntPtr) || t == typeof(UIntPtr) || t.IsPointer) return 2;
            if (t.IsPrimitive || t.IsEnum || v is string || v is decimal) return v.GetHashCode();
            if (++Nodes > budget) { Cut = true; return 1; }
            var h = new HashCode();
            if (t.IsValueType)
            {
                foreach (FieldInfo f in CensusFields(t)) h.Add(Hash(f.GetValue(v)));
                return h.ToHashCode();
            }
            if (!seen.Add(v)) return 3;
            if (v is Array a)
            {
                if (RawSize(t.GetElementType()) > 0) return RawHash(a, a.LongLength);
                foreach (object x in a) h.Add(Hash(x));
                return h.ToHashCode();
            }
            if (t.Namespace is string n && n.StartsWith("System.Collections") && v is System.Collections.IEnumerable en && t != typeof(System.Collections.BitArray))
            {
                // A set or a table hashes the same in any order of its entries.
                bool loose = t.IsGenericType && t.GetGenericTypeDefinition() is Type g && (g == typeof(Dictionary<,>) || g == typeof(HashSet<>)
                    || g == typeof(System.Collections.Concurrent.ConcurrentDictionary<,>));
                int sum = 0, count = 0;
                foreach (object x in en)
                {
                    int e = Hash(x);
                    if (loose) sum += e * 31 + 7;
                    else h.Add(e);
                    count++;
                }
                h.Add(sum);
                h.Add(count);
                return h.ToHashCode();
            }
            if (v is System.Text.StringBuilder sb) return sb.ToString().GetHashCode();
            if (!Opened(t)) return 4;
            foreach (FieldInfo f in CensusFields(t)) h.Add(Hash(f.GetValue(v)));
            return h.ToHashCode();
        }
    }

    private static (string Name, FieldInfo F)[] censusRoots;

    /// <summary>Every static field of the game's and this mod's types (but the interface, drawing, sound and loader ones,
    /// compiler-made caches and this class; a thread static is read on the game's thread).</summary>
    private static (string Name, FieldInfo F)[] CensusRoots => censusRoots ??= new[] { typeof(Main).Assembly, typeof(KernelFork).Assembly }
        .SelectMany(a => { try { return a.GetTypes(); } catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); } })
        .Where(t => !t.ContainsGenericParameters && t != typeof(KernelFork) && !t.FullName!.Contains('<') && t.Namespace is string n
            && (n.StartsWith("Terraria") || n.StartsWith("BossPilot")) && !Closed.Any(c => n == c || n.StartsWith(c + ".")))
        .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(f => !f.IsLiteral && !f.Name.StartsWith("<>")
                && !typeof(Delegate).IsAssignableFrom(f.FieldType) && !f.FieldType.IsPointer)
            .Select(f => (t.FullName + "." + f.Name, f)))
        .ToArray();

    /// <summary>
    /// A hash per static field of the game and the mod (a walk of all that is reachable from it, `budget` objects at most),
    /// plus the world's tile planes ("tiles/..."). Two censuses of one state are equal; after a rollout and its Restore,
    /// the names that differ are what the State does not hold. `only`: the names to read (all when null).
    /// </summary>
    public static Dictionary<string, Seen> Census(int budget = 300_000, Func<string, bool> only = null)
    {
        var d = new Dictionary<string, Seen>();
        foreach ((string name, FieldInfo f) in CensusRoots)
        {
            if (only != null && !only(name)) continue;
            var w = new Walker(budget);
            int hash;
            try { hash = w.Hash(f.GetValue(null)); }
            catch (Exception e) { hash = e.GetType().Name.GetHashCode(); w.Cut = true; }
            d[name] = new Seen(hash, w.Nodes, w.Cut);
        }
        foreach (Array a in TileArrays())
        {
            string name = "tiles/" + a.GetType().GetElementType()!.Name;
            if (only == null || only(name)) d[name] = new Seen(RawHash(a, (long)Main.maxTilesX * Main.tile.Height), 1, false);
        }
        return d;
    }

    private static Dictionary<string, FieldInfo> rootByName;

    /// <summary>Debugging: the hashes of what hangs from `o`, by path (fields and array slots, `depth` levels down), to
    /// name the part of a root that differs between two moments. `o` may be a root's name.</summary>
    public static Dictionary<string, int> CensusPaths(object o, int depth, int budget = 300_000)
    {
        if (o is string name)
        {
            rootByName ??= CensusRoots.ToDictionary(r => r.Name, r => r.F);
            o = rootByName.TryGetValue(name, out FieldInfo rf) ? rf.GetValue(null) : null;
        }
        var d = new Dictionary<string, int>();
        void Go(object v, string path, int left)
        {
            Type t = v?.GetType();
            if (v == null || left == 0 || v is string || t.IsPrimitive || t.IsEnum || v is Array { Length: > 8192 } || t.IsArray && RawSize(t.GetElementType()) > 0
                || !t.IsArray && !t.IsValueType && !Opened(t))
            {
                d[path] = new Walker(budget).Hash(v);
                return;
            }
            if (v is Array a)
            {
                int i = 0;
                foreach (object x in a) Go(x, $"{path}[{i++}]", left - 1);
                return;
            }
            foreach (FieldInfo f in CensusFields(t)) Go(f.GetValue(v), path + "." + f.Name, left - 1);
        }
        Go(o, "", depth);
        return d;
    }

    /// <summary>The paths whose hashes differ between two CensusPaths.</summary>
    public static List<string> PathDiff(Dictionary<string, int> a, Dictionary<string, int> b) =>
        a.Keys.Union(b.Keys).Where(k => !a.TryGetValue(k, out int x) || !b.TryGetValue(k, out int y) || x != y).ToList();

    /// <summary>The names whose hashes differ between two censuses (with the sizes of what hangs from them).</summary>
    public static List<string> CensusDiff(Dictionary<string, Seen> a, Dictionary<string, Seen> b) =>
        a.Keys.Union(b.Keys).Where(k => !a.TryGetValue(k, out Seen x) || !b.TryGetValue(k, out Seen y) || x.Hash != y.Hash)
            .Select(k => $"{k}({(a.TryGetValue(k, out Seen x) ? x.Nodes : -1)}{(b.TryGetValue(k, out Seen y) && y.Cut ? "+" : "")})").ToList();

    // ---------------------------------------------------------------- copying

    private static Array[] TileArrays() =>
    [
        Main.tile.GetData<TileTypeData>(), Main.tile.GetData<WallTypeData>(), Main.tile.GetData<LiquidData>(),
        Main.tile.GetData<TileWallWireStateData>(), Main.tile.GetData<TileWallBrightnessInvisibilityData>(),
    ];

    // Tilemap index = y + x * Main.tile.Height (the map is allocated at the largest world size, so not Main.maxTilesY): a column is contiguous.
    private static Array CopyRegion(Array a, Rectangle r, bool pooled = false)
    {
        Array buf = pooled ? Rent(a.GetType().GetElementType(), r.Width * r.Height) : Array.CreateInstance(a.GetType().GetElementType(), r.Width * r.Height);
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

/// <summary>
/// The one place where the game's simulation draws from the machine's entropy: Main.ResetWindCounter seeds a generator
/// with a new Guid each time the wind counter runs out (every 15 to 45 game seconds), and when the counter next runs
/// out the game draws from Main.rand. Two runs from one state therefore part there, whatever a State holds. On a
/// headless job the same two numbers come from Main.rand, which a State does hold.
/// </summary>
public sealed class ForkWind : Terraria.ModLoader.ModSystem
{
    public override void Load()
    {
        // BOSSPILOT_FORK_ENTROPY=1 (debugging) leaves the game's own draw in place.
        if (!Main.dedServ || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BOSSPILOT_JOB")) || Environment.GetEnvironmentVariable("BOSSPILOT_FORK_ENTROPY") == "1") return;
        On_Main.ResetWindCounter += (orig, resetExtreme) =>
        {
            Main.windCounter = Main.rand.Next(900, 2701);
            if (resetExtreme) Main.extremeWindCounter = Main.rand.Next(10, 31);
        };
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
