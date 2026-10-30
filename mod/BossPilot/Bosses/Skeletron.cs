using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common;
using BossPilot.Bosses.BeeSkelWof;

namespace BossPilot.Bosses;

/// <summary>
/// Skeletron (head 35 aiStyle 11, hands 36 aiStyle 12). Kernel facts used:
/// Main.IsItDay() forces ai[1] = 2 (1000 damage, 9999 defense) and a target more
/// than 2000 px away makes it despawn (ai[1] = 3); 1.4.4.9 has no "left the
/// dungeon" check in Classic. Head: ai[1] = 0 hovers with its top 250 px above
/// the pilot's top for 800 ticks, ai[1] = 1 spins toward the pilot at 1.5 px/tick
/// for 400 ticks (defense -10). Hands alternate (ai[3] staggered by 150): rise to
/// 200 px above the head then slam at the pilot at 18 px/tick, later swing out
/// to 500 px and sweep at 17 px/tick; both aimed at the pilot's center at launch.
/// Classic shoots no skulls. Dungeon spawns: ZoneDungeon needs 250 dungeon
/// bricks nearby, the pilot below worldSurface and a dungeon wall at its center;
/// before Skeletron is downed every dungeon spawn is a Dungeon Guardian
/// (spawnRate 10), so the arena sits where maxSpawns stays 5 (pilot top above
/// worldSurface*16 + 1080 px) and Calming (x0.6) makes it 5 &lt; Skeletron's 6 npc slots.
/// </summary>
public sealed class Skeletron : PilotPlan
{
    public override string Boss => "skeletron";

    // After Queen Bee: same ranged kit (Molten Fury + Jester's Arrows pierce the hands
    // and fly straight up at the head), Fossil armor, standard mobility accessories.
    private static readonly Kit.Tier MinPreboss = new(
        ItemID.DemonBow, ItemID.JestersArrow, 999,
        ItemID.FossilHelm, ItemID.FossilShirt, ItemID.FossilPants,
        [ItemID.HermesBoots, ItemID.CloudinaBottle],
        [BuffID.Ironskin, BuffID.Calm], Life: 240);

    private static readonly Kit.Tier StageDefault = new(
        ItemID.MoltenFury, ItemID.JestersArrow, 999,
        ItemID.FossilHelm, ItemID.FossilShirt, ItemID.FossilPants,
        [ItemID.HermesBoots, ItemID.CloudinaBalloon, ItemID.Aglet, ItemID.AnkletoftheWind, ItemID.LuckyHorseshoe],
        [BuffID.Swiftness, BuffID.Ironskin, BuffID.Regeneration, BuffID.Archery, BuffID.Calm], Life: 340, Potion: ItemID.HealingPotion);

    // One stage ahead (dungeon loot, pre-WoF): Hellwing Bow, Necro armor.
    private static readonly Kit.Tier StagePlus = new(
        ItemID.HellwingBow, ItemID.JestersArrow, 999,
        ItemID.NecroHelmet, ItemID.NecroBreastplate, ItemID.NecroGreaves,
        [ItemID.HermesBoots, ItemID.CloudinaBalloon, ItemID.Aglet, ItemID.AnkletoftheWind, ItemID.LuckyHorseshoe],
        [BuffID.Swiftness, BuffID.Ironskin, BuffID.Regeneration, BuffID.Archery, BuffID.Calm], Life: 400, Potion: ItemID.HealingPotion);

    // What the campaign carries after Plantera (Skeletron put off until then): Marrow + Holy Arrows,
    // Hallowed armor, no wings (this pilot's model is wingless).
    private static readonly Kit.Tier Campaign = new(
        ItemID.Marrow, ItemID.HolyArrow, 999,
        ItemID.HallowedHelmet, ItemID.HallowedPlateMail, ItemID.HallowedGreaves,
        [ItemID.HermesBoots, ItemID.MagicQuiver, ItemID.SharkToothNecklace, ItemID.CrossNecklace],
        [], Life: 400, Potion: ItemID.GreaterHealingPotion);

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Main.hardMode = s.Loadout == "campaign"; // pre-hardmode boss; JobRunner never resets world progression
        Kit.Tier tier = s.Loadout switch { "min_preboss" => MinPreboss, "stage_plus" => StagePlus, "campaign" => Campaign, _ => StageDefault };
        Kit.Apply(p, Main.masterMode ? Kit.Master(tier) : tier, s.MaxDurationSeconds);
    }

    /// <summary>Real dungeon column, floor deep enough for ZoneDungeon on every platform but above the 1.7x maxSpawns band.</summary>
    public override Point ArenaSite(ScenarioConfig s)
    {
        if (s.Biome != "dungeon") return ArenaSites.Default(s.Biome);
        int floor = (int)Main.worldSurface + 63;
        return new Point(Main.dungeonX, floor);
    }

    /// <summary>Dungeon walls behind the whole arena and a dungeon-brick floor (ZoneDungeon), first-kill world state.</summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        // Attempts must not inherit a previous kill: every attempt is a first Skeletron.
        NPC.downedBoss3 = false;
        if (s.Biome != "dungeon") return;
        int half = s.Arena == "open_sky" ? 80 : 60;
        int height = s.Arena == "open_sky" ? 80 : 40;
        if (Main.expertMode)
        {
            Widen(site, s, half, height);
            half = WideHalf;
        }
        for (int x = site.X - half - 2; x <= site.X + half + 2; x++)
        {
            for (int y = site.Y - height - 2; y < site.Y; y++)
                if (WorldGen.InWorld(x, y, 2)) Main.tile[x, y].WallType = WallID.BlueDungeonUnsafe;
            for (int y = site.Y; y < site.Y + 3; y++)
                if (WorldGen.InWorld(x, y, 2) && x >= site.X - half && x < site.X + half) Main.tile[x, y].ResetToType(TileID.BlueDungeonBrick);
        }
        BreakWaterCandles(site.X - half - 85, site.X + half + 85, site.Y - height - 62, site.Y + 62);
    }

    /// <summary>
    /// A lit Water Candle (tile 49, frameX &lt; 18) anywhere in the 169x124 biome scan sets
    /// ZoneWaterCandle: maxSpawns x1.5 (6 -> 9 with Calm in the dungeon), more than Skeletron's
    /// npc slots, so Dungeon Guardians spawn mid-fight. Worldgen puts them on dungeon shelves;
    /// break every one the pilot's scan can reach from anywhere in the arena.
    /// </summary>
    internal static void BreakWaterCandles(int x0, int x1, int y0, int y1)
    {
        for (int x = Math.Max(x0, 1); x <= Math.Min(x1, Main.maxTilesX - 2); x++)
            for (int y = Math.Max(y0, 1); y <= Math.Min(y1, Main.maxTilesY - 2); y++)
                if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.WaterCandle)
                    WorldGen.KillTile(x, y, fail: false, effectOnly: false, noItem: true);
    }

    // Expert/Master spins chase at up to ~9.5 px/tick for 400 ticks, so a 120-tile arena pins the
    // pilot against a wall every spin; Expert players fight Skeletron on a long runway instead.
    private const int WideHalf = 125;

    /// <summary>Extends the arena box, its floor and its platform rows to WideHalf tiles each side.</summary>
    private static void Widen(Point site, ScenarioConfig s, int half, int height)
    {
        int gap = s.Arena == "open_sky" ? 14 : 12;
        for (int x = site.X - WideHalf; x < site.X + WideHalf; x++)
        {
            if (!WorldGen.InWorld(x, site.Y, 2) || x >= site.X - half && x < site.X + half) continue;
            for (int y = site.Y - height; y < site.Y; y++)
            {
                Main.tile[x, y].LiquidAmount = 0;
                if (Main.tile[x, y].HasTile) WorldGen.KillTile(x, y, fail: false, effectOnly: false, noItem: true);
            }
            for (int y = site.Y; y < site.Y + 3; y++)
                if (Main.tile[x, y].HasTile) Main.tile[x, y].ResetToType(TileID.BlueDungeonBrick);
                else WorldGen.PlaceTile(x, y, TileID.BlueDungeonBrick, mute: true, forced: true);
            for (int r = 1; r <= 3; r++)
                WorldGen.PlaceTile(x, site.Y - gap * r, TileID.Platforms, mute: true, forced: true, style: 0);
        }
    }

    /// <summary>
    /// SpawnBoss runs after this tick's NPC.CheckActive, so the next NPC.SpawnNPC would still
    /// count 0 nearby npc slots (and roll a Dungeon Guardian at spawnRate 10). In vanilla the
    /// Old Man summon happens during the player update, before CheckActive; credit the slots.
    /// </summary>
    public override void SpawnBoss(Player p, ScenarioConfig s)
    {
        ClearHostiles();
        int i = SpawnAbove(p, NPCID.SkeletronHead, 22);
        if (i < Main.maxNPCs) p.nearbyActiveNPCs += Main.npc[i].npcSlots;
    }

    private float halfWidth;
    private float runSide;

    protected override void Begin(Player p, FightContext ctx)
    {
        halfWidth = (Main.expertMode && ctx.Scenario.Biome == "dungeon" ? WideHalf - 3 : ctx.Scenario.Arena == "open_sky" ? 76f : 57f) * 16f;
        runSide = 0f;
    }

    protected override Goal Think(Player p, NPC boss, FightContext ctx, out Vector2 aim, out bool shoot)
    {
        float cx = ctx.Site.X * 16f + 8f;
        var goal = new Goal { X = cx, Tol = 12 * 16, WX = 0.3f, MinX = cx - halfWidth, MaxX = cx + halfWidth, PreferY = float.NaN, KeepJump = true };
        aim = boss?.Center ?? p.Center + new Vector2(0, -200);
        shoot = boss != null;
        bool head = boss != null && boss.type == NPCID.SkeletronHead;
        AddGenericHazards(p, n => head && (n.whoAmI == boss.whoAmI || n.type == NPCID.SkeletronHand && (int)n.ai[1] == boss.whoAmI));
        if (!head) return goal;
        Planner.AddSkeletron(boss, 6f);

        // Expert/Master on the long runway: wait out the hover near the end the pilot is on, and set
        // off for the far end ~1.5 s before the spin (hover clock 700 of 800), so the head starts
        // the spin behind a pilot already at full speed instead of right above one that must pass
        // under it (the spin outruns the 6 px/tick pilot beyond ~450 px, so the runway is the margin).
        bool runway = Main.expertMode && ctx.Scenario.Biome == "dungeon";
        if (runway)
        {
            if (boss.ai[1] == 1f || boss.ai[1] == 0f && boss.ai[2] >= 700f)
            {
                if (runSide == 0f) runSide = p.Center.X < cx ? 1f : -1f;
            }
            else runSide = 0f;
            goal.X = runSide != 0f ? cx + runSide * halfWidth : p.Center.X < cx ? cx - halfWidth * 0.8f : cx + halfWidth * 0.8f;
        }

        if (boss.ai[1] == 1f)
        {
            // Spin: kite toward the side with more room, staying ~22 tiles ahead.
            float side = boss.Center.X < cx ? 1f : -1f;
            if (Math.Abs(p.Center.X - boss.Center.X) > 12 * 16) side = Math.Sign(p.Center.X - boss.Center.X);
            if (runway) side = runSide;
            goal.X = boss.Center.X + side * 22 * 16;
            goal.Tol = 3 * 16;
            goal.WX = 1f;
        }
        // Expert/Master: each living hand gives the head +25 defense, so the hands go first.
        aim = LeadAt(p, Main.expertMode ? NearestHand(p, boss) ?? boss : boss);
        return goal;
    }

    private static NPC NearestHand(Player p, NPC head)
    {
        NPC best = null;
        float bd = float.MaxValue;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || n.type != NPCID.SkeletronHand || (int)n.ai[1] != head.whoAmI) continue;
            float d = Vector2.DistanceSquared(n.Center, p.Center);
            if (d < bd) { bd = d; best = n; }
        }
        return best;
    }
}
