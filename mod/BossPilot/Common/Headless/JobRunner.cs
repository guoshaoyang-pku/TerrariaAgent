using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;
using Terraria;

namespace BossPilot.Common.Headless;

/// <summary>
/// Executes a job file in headless mode: every scenario is attempted
/// `attempts` times; each attempt appends one row to results.jsonl in the out
/// dir and one line to stdout. Between attempts the pilot is healed, buffs
/// and hostile entities are cleared, and the arena is rebuilt.
/// Jobs with "kind": "explore" are handed to Explore.ExploreRunner instead (natural world, no arena), and
/// "kind": "campaign" to Campaign.CampaignRunner (one world and one fresh character, nothing reset).
/// </summary>
public sealed class JobRunner
{
    public sealed class Job
    {
        [JsonPropertyName("kind")] public string Kind { get; init; } = "boss";
        [JsonPropertyName("scenarios")] public List<ScenarioConfig> Scenarios { get; init; } = [];
        [JsonPropertyName("attempts")] public int Attempts { get; init; } = 1;
    }

    private readonly Job spec;
    private readonly StreamWriter results;
    private readonly Explore.ExploreRunner explore;
    private readonly Campaign.CampaignRunner campaign;
    private readonly Stopwatch attemptClock = new();
    private int scenarioIndex;
    private int attempt;

    public bool Started { get; private set; }
    public bool Done { get; private set; }

    private JobRunner(Job spec, string outDir)
    {
        this.spec = spec;
        results = new StreamWriter(Path.Combine(outDir, "results.jsonl"), append: true) { AutoFlush = true };
    }

    private JobRunner(Explore.ExploreRunner explore) => this.explore = explore;

    private JobRunner(Campaign.CampaignRunner campaign) => this.campaign = campaign;

    /// <summary>Character file to enter the world with (a resumed campaign), else null for a new one.</summary>
    public string PlayerFile => campaign?.ResumePlayerFile;

    public static JobRunner Load(string path, string outDir)
    {
        string json = File.ReadAllText(path);
        Job spec = JsonSerializer.Deserialize<Job>(json,
            new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (spec.Kind == "explore") return new JobRunner(Explore.ExploreRunner.Load(json, outDir));
        if (spec.Kind == "campaign") return new JobRunner(Campaign.CampaignRunner.Load(json, outDir));
        return new JobRunner(spec, outDir);
    }

    // World progress (NPC.downedBoss3, downedMechBoss1...) as loaded from the template world. A kill
    // sets these, and they change spawns and AI (Dungeon Guardians, Golem's Martian probes), so every
    // attempt starts from the template's values.
    private static readonly System.Reflection.FieldInfo[] progressFlags = Array.FindAll(
        typeof(NPC).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static),
        f => f.FieldType == typeof(bool) && f.Name.StartsWith("downed"));
    private object[] templateProgress;
    // Tiles, walls, liquids and chests of the template world. Arenas, sky bridges, painted biome
    // floors and dug halls from one scenario would otherwise shape every later one on this worker.
    private Explore.WorldSnapshot templateWorld;
    private float templateWind;
    // Town NPCs of the template world, slot by slot. Kills take some with them (Skeletron's death
    // removes the Old Man) and a freed slot 0 then goes to the next boss: the Destroyer's body
    // segments die at once when their head is npc 0 (AI_037: ai[1] <= 0). Every attempt starts
    // with the template's town NPCs back in their own slots.
    private readonly List<(int Slot, int Type, Vector2 Bottom, int HomeX, int HomeY, bool Homeless)> templateTown = [];

    public void Begin()
    {
        templateProgress = Array.ConvertAll(progressFlags, f => f.GetValue(null));
        Started = true;
        if (explore != null)
        {
            explore.Begin();
            Done = explore.Done;
            return;
        }
        if (campaign != null)
        {
            campaign.Begin();
            Done = campaign.Done;
            return;
        }
        templateWorld = Explore.WorldSnapshot.Take();
        templateWind = Main.windSpeedTarget;
        foreach (NPC n in Main.npc)
            if (n.active && n.townNPC)
                templateTown.Add((n.whoAmI, n.type, n.Bottom, n.homeTileX, n.homeTileY, n.homeless));
        StartAttempt();
    }

    public void AfterTick()
    {
        if (explore != null)
        {
            explore.AfterTick();
            Done = explore.Done;
            return;
        }
        if (campaign != null)
        {
            campaign.AfterTick();
            Done = campaign.Done;
            return;
        }
        if (TrialRunner.Instance.Current != TrialRunner.Phase.Finished) return;
        Record(TrialRunner.Instance.Result);
        TrialRunner.Instance.Abort();
        if (++attempt >= spec.Attempts)
        {
            attempt = 0;
            scenarioIndex++;
        }
        StartAttempt();
    }

    private void StartAttempt()
    {
        while (scenarioIndex < spec.Scenarios.Count)
        {
            ResetWorld();
            string msg = TrialRunner.Instance.Start(spec.Scenarios[scenarioIndex]);
            attemptClock.Restart();
            if (msg.StartsWith("prepared")) return;
            Record("error: " + msg);
            scenarioIndex++;
        }
        Done = true;
        results.Dispose();
    }

    /// <summary>Ends the job after a harness exception, recording it against the current scenario.</summary>
    public void Fail(string reason)
    {
        if (Done) return;
        if (explore != null)
        {
            explore.Fail(reason);
            Done = true;
            return;
        }
        if (campaign != null)
        {
            campaign.Fail(reason);
            Done = true;
            return;
        }
        if (scenarioIndex < spec.Scenarios.Count) Record("crash: " + reason);
        Done = true;
        results.Dispose();
    }

    private void Record(string result)
    {
        TrialRunner t = TrialRunner.Instance;
        ScenarioConfig s = spec.Scenarios[scenarioIndex];
        double wall = attemptClock.Elapsed.TotalSeconds;
        var row = new
        {
            scenario = s.Name,
            boss = s.Boss,
            attempt,
            result,
            seconds = Math.Round(t.FightTicks / 60.0, 2),
            hits = t.Hits,
            damage_taken = t.DamageTaken,
            boss_hp_frac = Math.Round(t.BossHpFraction, 4),
            plan = t.Plan?.Name ?? $"none:{s.Controller}",
            tactic = s.Tactic,
            loadout = s.Loadout,
            difficulty = s.Difficulty,
            gear = t.Gear,
            dealt = t.Dealt,
            speedup = wall > 0 ? Math.Round(t.FightTicks / 60.0 / wall, 1) : 0,
            state = StateExport.Instance.RunPath,
        };
        string line = JsonSerializer.Serialize(row);
        results.WriteLine(line);
        Console.WriteLine("[BossPilot] " + line);
    }

    /// <summary>
    /// World events a kill starts that outlive the fight (the template world has none of them). A Lunatic
    /// Cultist kill starts the lunar event (WorldGen.TriggerLunarApocalypse); once the pillars are cleared
    /// below, WorldGen.UpdateLunarApocalypse counts them as defeated and summons Moon Lord into the next
    /// scenario. A Moon Lord kill rolls the credits (drawing and music only). A Wall of Flesh kill converts
    /// the world to hardmode on a thread-pool thread (WorldGen.smCallBack) that is still writing hallow and
    /// evil strips when the next attempt restores the tiles, so wait for it first.
    /// </summary>
    private static void ClearWorldEvents()
    {
        NPC.LunarApocalypseIsUp = false;
        NPC.TowerActiveSolar = NPC.TowerActiveVortex = NPC.TowerActiveNebula = NPC.TowerActiveStardust = false;
        NPC.ShieldStrengthTowerSolar = NPC.ShieldStrengthTowerVortex = NPC.ShieldStrengthTowerNebula = NPC.ShieldStrengthTowerStardust = 0;
        NPC.MoonLordCountdown = 0;
        Terraria.GameContent.Events.CreditsRollEvent.Reset();
        var wait = Stopwatch.StartNew();
        while (WorldGen.IsGeneratingHardMode && wait.Elapsed.TotalSeconds < 120) System.Threading.Thread.Sleep(10);
        if (WorldGen.IsGeneratingHardMode) Console.Error.WriteLine("[BossPilot] hardmode conversion still running after 120 s; restoring the world anyway");
    }

    private void ResetWorld()
    {
        for (int i = 0; i < progressFlags.Length; i++) progressFlags[i].SetValue(null, templateProgress[i]);
        ClearWorldEvents();
        templateWorld.Restore();
        // Weather is global state too; the scenario's own weather is applied after this.
        Main.raining = false;
        Main.StopRain();
        if (Terraria.GameContent.Events.Sandstorm.Happening) Terraria.GameContent.Events.Sandstorm.StopSandstorm();
        Main.windSpeedTarget = Main.windSpeedCurrent = templateWind;
        foreach (NPC n in Main.npc) n.active = false;
        foreach (var t in templateTown)
        {
            int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_SpawnNPC(), (int)t.Bottom.X, (int)t.Bottom.Y, t.Type, Start: t.Slot);
            if (i >= Main.maxNPCs) continue;
            Main.npc[i].homeTileX = t.HomeX;
            Main.npc[i].homeTileY = t.HomeY;
            Main.npc[i].homeless = t.Homeless;
        }
        foreach (Projectile pr in Main.projectile) pr.active = false;
        foreach (Item it in Main.item) it.active = false;

        Player p = Main.LocalPlayer;
        if (p.dead)
        {
            p.dead = false;
            p.respawnTimer = 0;
            p.Spawn(PlayerSpawnContext.ReviveFromDeath);
        }
        for (int i = 0; i < Player.MaxBuffs; i++)
        {
            p.buffType[i] = 0;
            p.buffTime[i] = 0;
        }
        p.statLife = p.statLifeMax2;
        p.statMana = p.statManaMax2;
        p.immune = false;
        p.immuneTime = 0;
        p.velocity = Vector2.Zero;
    }
}
