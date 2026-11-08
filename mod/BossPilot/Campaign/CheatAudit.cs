using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Mono.Cecil;
using MonoMod.Cil;
using Terraria.ModLoader;
using OpCodes = Mono.Cecil.Cil.OpCodes;

namespace BossPilot.Campaign;

/// <summary>
/// Proof that a campaign never takes a harness shortcut. Installed only for campaign jobs, before any
/// content runs, as IL hooks on the mod's own code:
/// <list type="bullet">
/// <item>Entry counters on the harness's cheat helpers: loadout grants (LoadoutGiver, Explore.Kit, every
/// BossPlan.GrantLoadout), max-stat writes (LoadoutGiver.SetMaxStats), buffs and world flags
/// (TrialRunner.ApplyBuffs/ApplyWorldFlags), forced arenas (ArenaBuilder, BossPlan.DecorateArena), direct
/// boss spawns (BossPlan.SpawnBoss/SpawnAbove) and per-attempt world restores (WorldSnapshot.Restore).</item>
/// <item>Call-site counters: every instruction anywhere in the BossPilot assembly that calls or stores to a
/// game API able to create items, spawn NPCs, edit tiles, add buffs, raise max life, teleport, or set time,
/// weather, hardmode or boss progress gets a counter in front of it.</item>
/// </list>
/// Counters only count while armed (from the campaign's first segment on), so the fresh character's
/// starting kit (made the way character creation makes it) is not counted; it is reported separately.
/// Game code reached through the player's own actions (crafting, mining, placing, item use) is not BossPilot
/// IL and is not counted, which is the point: only those paths may change the world or the player.
/// </summary>
public static class CheatAudit
{
    public static bool Installed { get; private set; }
    public static bool Armed;

    private static readonly List<string> labels = [];
    private static int[] counts = [];
    public static int Methods { get; private set; }

    /// <summary>Cheat entry points, by declaring type and method name (overrides in subclasses included).</summary>
    private static readonly (string type, string[] methods)[] Entries =
    [
        ("BossPilot.Common.LoadoutGiver", ["Grant", "SetMaxStats"]),
        ("BossPilot.Explore.Kit", ["Grant"]),
        ("BossPilot.Common.ArenaBuilder", ["Build"]),
        ("BossPilot.Common.TrialRunner", ["Start", "Prepare", "ApplyWorldFlags", "ApplyBuffs", "BeginFight"]),
        ("BossPilot.Explore.WorldSnapshot", ["Restore"]),
        ("BossPilot.Common.Headless.JobRunner", ["ResetWorld"]),
        ("BossPilot.Explore.ExploreRunner", ["StartTask"]),
    ];

    private static readonly string[] PlanEntries = ["GrantLoadout", "DecorateArena", "SpawnBoss", "SpawnAbove"];

    /// <summary>Game members whose use from mod code would bypass the player's own actions.</summary>
    private static bool Watched(string t, string n, int parameters, bool store)
    {
        switch (t)
        {
            case "Terraria.NPC":
                return n is "SpawnOnPlayer" or "NewNPC" or "SpawnBoss" or "SpawnWOF" || store && n.StartsWith("downed");
            case "Terraria.WorldGen":
                return n.StartsWith("Place") || n is "KillTile" or "KillWall" or "ReplaceTile" || store && n is "spawnEye";
            case "Terraria.Tile":
                return n is "ResetToType" or "ClearTile" or "ClearEverything" or "CopyFrom" or "set_HasTile" or "set_TileType" or "set_WallType"
                    or "set_LiquidAmount" or "set_LiquidType" or "set_IsActuated" or "set_HasActuator" or "set_Slope" or "set_IsHalfBlock"
                    || n == "active" && parameters == 1;
            case "Terraria.Player":
                return n is "AddBuff" or "Teleport" or "QuickSpawnItem" or "QuickSpawnItemDirect" or "UseHealthMaxIncreasingItem"
                    or "UseManaMaxIncreasingItem" or "set_ConsumedLifeCrystals" or "set_ConsumedLifeFruit" or "set_ConsumedManaCrystals"
                    || store && n is "statLifeMax" or "statLifeMax2" or "statManaMax" or "statManaMax2" or "statDefense";
            case "Terraria.Entity":
                return store && n is "position";
            case "Terraria.Item":
                return n is "SetDefaults" or "NewItem" or "ChangeItemType" || store && n is "stack" or "type";
            case "Terraria.Main":
                return n is "StartRain" or "StopRain" || store && n is "hardMode" or "dayTime" or "time" or "raining" or "bloodMoon"
                    or "eclipse" or "windSpeedTarget" or "windSpeedCurrent";
            case "Terraria.ModLoader.PlayerLoader":
                return n is "ResetMaxStatsToVanilla" or "SetStartInventory";
            case "Terraria.GameContent.Events.Sandstorm":
                return n is "StartSandstorm" or "StopSandstorm";
        }
        return false;
    }

    private static bool Watched(MemberReference m, bool store) =>
        Watched(m.DeclaringType?.FullName ?? "", m.Name, m is MethodReference mr ? mr.Parameters.Count : 0, store);

    /// <summary>Installs the hooks (campaign jobs only; call from Mod/ModSystem.Load).</summary>
    public static void Install(Mod mod)
    {
        if (Installed) return;
        Installed = true;
        Assembly asm = typeof(CheatAudit).Assembly;
        var entryTargets = new List<(MethodBase m, string label)>();
        foreach ((string typeName, string[] names) in Entries)
        {
            Type t = asm.GetType(typeName);
            if (t == null) continue;
            foreach (MethodInfo m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (names.Contains(m.Name)) entryTargets.Add((m, $"{t.Name}.{m.Name}"));
        }
        foreach (Type t in asm.GetTypes().Where(t => typeof(Common.BossPlan).IsAssignableFrom(t)))
            foreach (MethodInfo m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (PlanEntries.Contains(m.Name) && !m.IsAbstract) entryTargets.Add((m, $"BossPlan.{m.Name} ({t.Name})"));

        MethodInfo hit = typeof(CheatAudit).GetMethod(nameof(Hit));
        var entryByMethod = entryTargets.GroupBy(e => e.m).ToDictionary(g => g.Key, g => g.First().label);
        foreach (Type t in asm.GetTypes())
        {
            if (t == typeof(CheatAudit) || t.ContainsGenericParameters) continue;
            foreach (MethodBase m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                         .Cast<MethodBase>()
                         .Concat(t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)))
            {
                if (m.IsAbstract || m.ContainsGenericParameters || m.GetMethodBody() == null) continue;
                bool entry = entryByMethod.TryGetValue(m, out string entryLabel);
                if (!entry && !CallsWatched(m)) continue;
                string owner = $"{t.Name}.{m.Name}";
                try
                {
                    MonoModHooks.Modify(m, il =>
                    {
                        var c = new ILCursor(il);
                        var sites = new List<(Mono.Cecil.Cil.Instruction ins, string label)>();
                        foreach (Mono.Cecil.Cil.Instruction ins in il.Instrs)
                        {
                            bool store = ins.OpCode == OpCodes.Stfld || ins.OpCode == OpCodes.Stsfld;
                            bool call = ins.OpCode == OpCodes.Call || ins.OpCode == OpCodes.Callvirt || ins.OpCode == OpCodes.Newobj;
                            if ((store || call) && ins.Operand is MemberReference mr && Watched(mr, store))
                                sites.Add((ins, $"{mr.DeclaringType?.Name}.{mr.Name} @ {owner}"));
                        }
                        foreach ((Mono.Cecil.Cil.Instruction ins, string label) in sites)
                        {
                            c.Goto(ins, MoveType.Before);
                            c.MoveAfterLabels();
                            c.EmitLdcI4(Register(label));
                            c.EmitCall(hit);
                        }
                        if (entry)
                        {
                            c.Goto(0, MoveType.Before);
                            c.MoveAfterLabels();
                            c.EmitLdcI4(Register("entry " + entryLabel));
                            c.EmitCall(hit);
                        }
                    });
                    Methods++;
                }
                catch (Exception e)
                {
                    mod.Logger.Warn($"[BossPilot] cheat audit: cannot instrument {owner}: {e.Message}");
                }
            }
        }
        mod.Logger.Info($"[BossPilot] cheat audit: {Methods} methods, {labels.Count} counters");
    }

    private static int Register(string label)
    {
        lock (labels)
        {
            int i = labels.IndexOf(label);
            if (i >= 0) return i;
            labels.Add(label);
            Array.Resize(ref counts, labels.Count);
            return labels.Count - 1;
        }
    }

    public static void Hit(int id)
    {
        if (Armed && !Common.Headless.KernelFork.Active && id < counts.Length) Interlocked.Increment(ref counts[id]);
    }

    /// <summary>A counter outside the IL instrumentation (a reload that did not restore its checkpoint): counted always.</summary>
    public static void Flag(string label, int n)
    {
        int id = Register(label);
        Interlocked.Add(ref counts[id], n);
    }

    /// <summary>Total of all counters (must stay 0 for a valid campaign).</summary>
    public static int Total => counts.Sum();

    /// <summary>Report: every counter by label (entry counters first) and the executed ones.</summary>
    public static object Report()
    {
        var entries = new SortedDictionary<string, int>();
        var sites = new SortedDictionary<string, int>();
        for (int i = 0; i < labels.Count; i++)
        {
            if (labels[i].StartsWith("entry ")) entries[labels[i][6..]] = counts[i];
            else if (counts[i] > 0) sites[labels[i]] = counts[i];
        }
        return new
        {
            installed = Installed,
            total = Total,
            instrumented_methods = Methods,
            call_sites = labels.Count(l => !l.StartsWith("entry ")),
            entry_counters = entries,
            executed_call_sites = sites,
            watched_call_sites = labels.Where(l => !l.StartsWith("entry ")).OrderBy(l => l).ToArray(),
        };
    }

    // ---------------------------------------------------------------- IL pre-scan (System.Reflection)

    private static Dictionary<short, System.Reflection.Emit.OpCode> opcodes;

    /// <summary>Cheap scan of a method's IL for a watched call/store, so only those methods get IL hooks.</summary>
    private static bool CallsWatched(MethodBase m)
    {
        opcodes ??= typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (System.Reflection.Emit.OpCode)f.GetValue(null)).ToDictionary(o => o.Value);
        byte[] il;
        try { il = m.GetMethodBody()?.GetILAsByteArray(); }
        catch { return false; }
        if (il == null) return false;
        Module mod = m.Module;
        Type[] targs = m.DeclaringType?.IsGenericType == true ? m.DeclaringType.GetGenericArguments() : null;
        Type[] margs = m.IsGenericMethod ? m.GetGenericArguments() : null;
        int i = 0;
        while (i < il.Length)
        {
            short v = il[i++];
            if (v == 0xFE && i < il.Length) v = (short)(0xFE00 | il[i++]);
            if (!opcodes.TryGetValue(v, out System.Reflection.Emit.OpCode op)) return true; // unknown: instrument to be safe
            switch (op.OperandType)
            {
                case System.Reflection.Emit.OperandType.InlineMethod:
                case System.Reflection.Emit.OperandType.InlineField:
                {
                    int token = BitConverter.ToInt32(il, i);
                    i += 4;
                    try
                    {
                        MemberInfo mi = mod.ResolveMember(token, targs, margs);
                        bool store = op == System.Reflection.Emit.OpCodes.Stfld || op == System.Reflection.Emit.OpCodes.Stsfld;
                        bool call = op == System.Reflection.Emit.OpCodes.Call || op == System.Reflection.Emit.OpCodes.Callvirt || op == System.Reflection.Emit.OpCodes.Newobj;
                        if ((store || call) && mi?.DeclaringType != null && WatchedReflection(mi, store)) return true;
                    }
                    catch
                    {
                        return true;
                    }
                    break;
                }
                case System.Reflection.Emit.OperandType.InlineSwitch:
                    i += 4 + 4 * BitConverter.ToInt32(il, i);
                    break;
                case System.Reflection.Emit.OperandType.InlineNone:
                    break;
                case System.Reflection.Emit.OperandType.ShortInlineBrTarget:
                case System.Reflection.Emit.OperandType.ShortInlineI:
                case System.Reflection.Emit.OperandType.ShortInlineVar:
                    i += 1;
                    break;
                case System.Reflection.Emit.OperandType.InlineVar:
                    i += 2;
                    break;
                case System.Reflection.Emit.OperandType.InlineI8:
                case System.Reflection.Emit.OperandType.InlineR:
                    i += 8;
                    break;
                default:
                    i += 4;
                    break;
            }
        }
        return false;
    }

    private static bool WatchedReflection(MemberInfo mi, bool store) =>
        Watched(mi.DeclaringType.FullName, mi.Name, mi is MethodBase mb ? mb.GetParameters().Length : 0, store);
}
