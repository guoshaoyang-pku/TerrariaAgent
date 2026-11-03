using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common;
using BossPilot.Common.Tactics;
using BossPilot.Bosses.BeeSkelWof;
using Grenades = BossPilot.Bosses.EvilDeer.Grenades;
using WrSkel = BossPilot.Campaign.WrSkel;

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

    // The Classic WR order fights Skeletron before the Wall of Flesh, after a short opening: what the campaign's
    // opening (scripts/campaign_eoc.json up to 'equip') leaves on new seeds. With Flaming or Jester's Arrows.
    private static readonly Kit.Tier WrEarly = new(
        ItemID.PlatinumBow, ItemID.FlamingArrow, 999,
        ItemID.PumpkinHelmet, ItemID.PumpkinBreastplate, ItemID.PumpkinLeggings,
        [ItemID.HermesBoots], [], Life: 200);

    private static readonly Kit.Tier WrEarlyJester = WrEarly with { Ammo = ItemID.JestersArrow, Buffs = [BuffID.Ironskin] };

    // What seeds 3 and 11 carried out of the opening: no armor, no accessories, 160 life.
    private static readonly Kit.Tier WrBare = WrEarly with { Head = ItemID.None, Body = ItemID.None, Legs = ItemID.None, Accessories = [], Life = 160 };

    private static readonly Kit.Tier WrBareJester = WrBare with { Ammo = ItemID.JestersArrow };

    // One upgrade each over the bare kit: iron armor (from the ore the opening mines), or 4 more life crystals.
    private static readonly Kit.Tier WrIron = WrBare with { Head = ItemID.IronHelmet, Body = ItemID.IronChainmail, Legs = ItemID.IronGreaves };

    private static readonly Kit.Tier WrLife = WrBare with { Life = 240 };

    // The early kit's two halves at its 200 life: Hermes Boots alone, pumpkin armor alone.
    private static readonly Kit.Tier WrBoots = WrBare with { Accessories = [ItemID.HermesBoots], Life = 200 };

    private static readonly Kit.Tier WrPumpkin = WrEarly with { Accessories = [] };

    // The WR's own kit at 12:45 (video frame): 95 Grenades from the Demolitionist, 180 life, no armor seen.
    private static readonly Kit.Tier WrGrenade = new(
        ItemID.Grenade, 0, 0, ItemID.None, ItemID.None, ItemID.None, [ItemID.HermesBoots], [], Life: 180);

    // The WR route's seed 34 at the dungeon door (sg1_s34): 100 Grenades bought, 100 life, no boots.
    private static readonly Kit.Tier WrGrenade100 = WrGrenade with { Accessories = [], Life = 100 };

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Main.hardMode = s.Loadout == "campaign"; // pre-hardmode boss; JobRunner never resets world progression
        Blasting = StickTest = Mine = false;
        // "gear:<bow>:<ammo>:<life>[:<accessory>...]": a run's actual bag, no armor (the WR route's post-hellevator check).
        if (s.Loadout?.StartsWith("gear:") == true)
        {
            string[] g = s.Loadout.Split(':');
            int Id(string n) => ItemID.Search.TryGetId(n, out int id) ? id : throw new ArgumentException($"unknown item {n}");
            var gear = WrBare with { Weapon = Id(g[1]), Ammo = Id(g[2]), Life = int.Parse(g[3]), Accessories = g.Skip(4).Select(Id).ToArray() };
            Kit.Apply(p, gear, s.MaxDurationSeconds);
            return;
        }
        // "wr_mine<life>_<n>_w<tiles>": HARNESS ONLY, the minefield baseline (Mine): life, sticks, kite half-width.
        Mine = s.Loadout?.StartsWith("wr_mine") == true;
        if (Mine)
        {
            string[] m = s.Loadout.Split('_');
            Blasting = true;
            Kit.Apply(p, WrGrenade with { Life = int.Parse(m[1][4..]) }, s.MaxDurationSeconds);
            p.inventory[9].SetDefaults(ItemID.Dynamite);
            p.inventory[9].stack = int.Parse(m[2]);
            MineHalf = m.Length > 3 ? int.Parse(m[3][1..]) : 20;
            return;
        }
        // "wr_sticktest_<n>": HARNESS ONLY, the throw test (StickTest): the boss kept out of the way, the pilot at full life.
        StickTest = s.Loadout?.StartsWith("wr_sticktest") == true;
        if (StickTest)
        {
            Blasting = true;
            Kit.Apply(p, WrGrenade with { Life = 320 }, s.MaxDurationSeconds);
            p.inventory[9].SetDefaults(ItemID.Dynamite);
            p.inventory[9].stack = int.Parse(s.Loadout.Split('_')[2]);
            return;
        }
        // "wr_blast_<n>" / "wr_blast100_<n>": the grenade kit (180 life and boots / 100 life, none) plus n Dynamite.
        if (s.Loadout?.StartsWith("wr_blast") == true)
        {
            Blasting = true;
            string[] b = s.Loadout.Split('_');
            // blast320: the WR's own life at Skeletron (video: 320/320, Sn0wMak3r 46:32).
            Kit.Apply(p, b[1] == "blast100" ? WrGrenade100 : b[1] == "blast320" ? WrGrenade with { Life = 320 } : WrGrenade, s.MaxDurationSeconds);
            p.inventory[9].SetDefaults(ItemID.Dynamite);
            p.inventory[9].stack = int.Parse(b[2]);
            // "_l<n>": Lambda = n / 10 (the self-damage weight, harness tuning).
            Lambda = b.Length > 3 && b[3].StartsWith('l') ? int.Parse(b[3][1..]) / 10f : 1f;
            return;
        }
        Kit.Tier tier = s.Loadout switch
        {
            "min_preboss" => MinPreboss, "stage_plus" => StagePlus, "campaign" => Campaign, "wr_early" => WrEarly,
            "wr_early_jester" => WrEarlyJester, "wr_grenade" => WrGrenade, "wr_grenade_100" => WrGrenade100, "wr_bare" => WrBare,
            "wr_bare_jester" => WrBareJester, "wr_iron" => WrIron, "wr_life" => WrLife, "wr_boots" => WrBoots, "wr_pumpkin" => WrPumpkin, _ => StageDefault,
        };
        Kit.Apply(p, Main.masterMode ? Kit.Master(tier) : tier, s.MaxDurationSeconds);
    }

    /// <summary>
    /// The dungeon scenarios fight where runners do: on the surface in front of the dungeon
    /// entrance, on the side toward the world center (the Old Man's door; inside, Dungeon
    /// Guardians one-shot). The old site was a room carved 63 rows down inside the dungeon.
    /// </summary>
    public override Point ArenaSite(ScenarioConfig s)
    {
        if (s.Biome != "dungeon") return ArenaSites.Default(s.Biome);
        if (s.Arena == "slope") return SlopeSite();
        int x = Main.dungeonX + (Main.dungeonX < Main.maxTilesX / 2 ? 40 : -40);
        // Expert/Master need the long runway (WideHalf): a skybridge over the ground there.
        if (Main.expertMode) return new Point(x, Terrain.SkyRow(x - WideHalf, x + WideHalf, 8));
        // Classic: the flattest ground near the door (the campaign's "dungeon" arena fights on the same).
        return ArenaSites.DungeonRun();
    }

    /// <summary>The terrain in front of the dungeon as it is (wider platform rows in Expert), first-kill world state.</summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        // Attempts must not inherit a previous kill: every attempt is a first Skeletron.
        NPC.downedBoss3 = false;
        Shelf = null;
        if (s.Biome != "dungeon") return;
        if (s.Arena == "shelf")
        {
            BuildShelf(site);
            return;
        }
        int half = s.Arena == "open_sky" ? 80 : 60;
        int height = s.Arena == "open_sky" ? 80 : 40;
        if (Main.expertMode)
        {
            Terrain.SkyBridge(site.X - WideHalf, site.X + WideHalf - 1, site.Y);
            Widen(site, s, half, height);
            half = WideHalf;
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

    /// <summary>
    /// HARNESS ONLY (arena "shelf"): a 25-tile slab of dungeon bricks 11 tiles over the floor, with platform steps up
    /// at its east end; the stand-in for the dungeon entrance's roof the WR is said to hook onto. A stick resting on it
    /// is where the hovering head sits (~220 px over the pilot) while the pilot stands under it; dungeon bricks do not
    /// crater. Not in the route: no seed carries a hook (a gem hook is 15 of one gem).
    /// </summary>
    public static (int x0, int x1, int top)? Shelf;

    /// <summary>
    /// HARNESS (arena "slope"): the WR's spot, the grass slope at the dungeon entrance (video 770-794 s: standing on
    /// it outside the brick wall). The surface column within 15-70 tiles of the door, either side, with the largest
    /// rise over the next 12 columns toward the door.
    /// </summary>
    private static Point SlopeSite()
    {
        int best = Main.dungeonX, rise = -1, gy = 0;
        foreach (int dir in new[] { -1, 1 })
            for (int d = 15; d <= 70; d++)
            {
                int x = Main.dungeonX + dir * d, g0 = Ground(x), g1 = Ground(x - dir * 12);
                if (g0 >= Main.worldSurface || g1 >= Main.worldSurface || Main.tile[x, g0 - 1].LiquidAmount > 0) continue;
                if (g0 - g1 > rise)
                {
                    rise = g0 - g1;
                    best = x;
                    gy = g0;
                }
            }
        JoustLog.Line($"skeletron slope site {best},{gy}: {rise} tiles up over 12 toward the door at {Main.dungeonX}");
        return new Point(best, gy);
    }

    private static int Ground(int x)
    {
        int y = 50;
        while (y < Main.maxTilesY - 50 && !Terrain.SolidBlock(x, y)) y++;
        return y;
    }

    private static void BuildShelf(Point site)
    {
        int g = site.Y - 30;
        while (g < Main.maxTilesY - 50 && !Terrain.SolidBlock(site.X, g)) g++;
        int top = g - 11, x0 = site.X - 12, x1 = site.X + 12;
        for (int x = x0; x <= x1; x++)
        {
            for (int y = top - 5; y < top; y++) WorldGen.KillTile(x, y, noItem: true);
            for (int y = top; y <= top + 1; y++)
            {
                WorldGen.KillTile(x, y, noItem: true);
                WorldGen.PlaceTile(x, y, TileID.BlueDungeonBrick, mute: true, forced: true);
            }
        }
        Terrain.Platforms(x1 + 1, x1 + 5, g - 4);
        Terrain.Platforms(x1 + 1, x1 + 3, g - 8);
        Shelf = (x0, x1, top);
    }

    // Expert/Master spins chase at up to ~9.5 px/tick for 400 ticks, so a 120-tile arena pins the
    // pilot against a wall every spin; Expert players fight Skeletron on a long runway instead.
    private const int WideHalf = 125;

    /// <summary>Extends the platform rows to WideHalf tiles each side, over the terrain that is there.</summary>
    private static void Widen(Point site, ScenarioConfig s, int half, int height)
    {
        int gap = s.Arena == "open_sky" ? 14 : 12;
        for (int r = 1; r <= 3; r++)
        {
            Terrain.Platforms(site.X - WideHalf, site.X - half - 1, site.Y - gap * r);
            Terrain.Platforms(site.X + half, site.X + WideHalf - 1, site.Y - gap * r);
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
        // The dynamite trials summon as the route does: NPC.SpawnSkeletron puts the head at the Old Man's center, who
        // stands beside the pilot at the door; its first rise to hover height is the WR's window (14 sticks in ~16 s).
        int i = Blasting
            ? NPC.NewNPC(new Terraria.DataStructures.EntitySource_BossSpawn(p), (int)p.Center.X + 3 * 16 * (Main.dungeonX > p.Center.X / 16 ? 1 : -1), (int)p.Bottom.Y - 21, NPCID.SkeletronHead, Start: 1)
            : SpawnAbove(p, NPCID.SkeletronHead, 22);
        if (Blasting && i < Main.maxNPCs) Main.npc[i].target = p.whoAmI;
        if (i < Main.maxNPCs) p.nearbyActiveNPCs += Main.npc[i].npcSlots;
    }

    private float halfWidth;
    private float runSide;

    protected override void Begin(Player p, FightContext ctx)
    {
        halfWidth = (Main.expertMode && ctx.Scenario.Biome == "dungeon" ? WideHalf - 3 : ctx.Scenario.Arena == "open_sky" ? 76f : 57f) * 16f;
        runSide = 0f;
        bowSlot = p.selectedItem;
        campaign = ctx.Scenario.Name.StartsWith("campaign");
        string t = ctx.Scenario.Tactic ?? "";
        string[] opts = t.StartsWith("sk:") ? t[3..].Split(',') : [];
        countMode = opts.Contains("count1") ? 1 : opts.Contains("count2") ? 2 : CountHitsMode;
        hybrid = ExtraGrenades || opts.Contains("hybrid");
        grenadeMode = opts.Contains("grenades");
        fallCost = opts.Contains("fall");
        // "dyn": the dynamite planner (Blast; grenades in hand between sticks) in a route fight, with the sticks the bag holds.
        if (campaign) Blasting = opts.Contains("dyn");
        wr = campaign && opts.Contains("wr") && WrSkel.Ready ? WrPhase.Opener : WrPhase.Off;
        // The volley's searched parameters (sk:wr,hk=5,ay=-8,wx=3): hook stand columns out from the perch's edge brick,
        // the hook's aim height relative to the perch's top (px), wait-spot columns out from the drop column.
        int Opt(string k, int d) => opts.FirstOrDefault(o => o.StartsWith(k + "=")) is string o && int.TryParse(o[(k.Length + 1)..], out int v) ? v : d;
        if (WrSkel.Hook && Opt("hk", 0) > 0) WrSkel.HookX = WrSkel.LedgeX - WrSkel.Dir * Opt("hk", 0);
        hookAimY = Opt("ay", -8);
        WrSkel.WaitShift = Opt("wx", 0);
        wrTicks = failedClimbs = trailed = 0;
        wrStart = Slot(p, ItemID.Grenade) is int g0 && g0 >= 0 ? p.inventory[g0].stack : 0;
        Trace.Line($"wr: {(wr == WrPhase.Off ? "off" : $"on: pillar {WrSkel.Pillar} dir {WrSkel.Dir} floor {WrSkel.Floor}")}");
    }

    // ---------------------------------------------------------------- the WR's routine (sk:wr)

    private enum WrPhase { Off, Opener, ToLadder, Climb, Ledge, Volley, Drop, Wait, Done }
    private WrPhase wr;
    private int wrTicks, wrStart, repaired, fixTicks;
    private Point? fixing;
    private readonly System.Collections.Generic.HashSet<Point> skip = [];

    /// <summary>Opener grenades (the WR's 3 at point blank), sticks a volley (his 6, then 8, then 4; here 4: a stick lands
    /// only if the head is down on the pile at its blast, ~130 ticks after the pilot reaches the floor, so sticks thrown
    /// 40 ticks apart more than ~120 ticks before the last one go off over an empty ledge, wr8: 6 sticks, 590 hp).</summary>
    public static int WrGrenades = 3, WrSticks = 4, WrVolleyTicks = 300, WrHoverLeft = 450;

    private void WrSet(WrPhase ph, Player p)
    {
        Trace.Line($"wr: {wr} -> {ph} at {p.Center / 16f} life {p.statLife} tick {wrTicks}");
        if (ph == WrPhase.Wait)
            foreach (Projectile pr in Main.projectile)
                if (pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite)
                    Trace.Line($"wr:   stick at {pr.Center / 16f} v {pr.velocity} fuse {pr.timeLeft}");
        wr = ph;
        wrTicks = 0;
        if (ph == WrPhase.Volley) wrStart = Count(p, ItemID.Dynamite);
        if (ph == WrPhase.ToLadder) wrStart = 0;
        if (ph == WrPhase.Climb) { repaired = 0; skip.Clear(); fixing = null; lastHook = -100; swing = false; }
    }

    /// <summary>
    /// His P6, volley 2 while retreating (797.5-802.9, 8 sticks): the spinning head chases the pilot along the floor and
    /// trails it, so a stick dropped at the feet lies where the head passes ~5 s later. The spinning head closes at ~1.5
    /// px/tick (wh7), ~25 tiles a fuse: during the spin (ai[1] 1), between volleys, grounded, a stick at the feet when the
    /// head is 10-30 tiles out, 50+ ticks apart, at most WrTrail a spin (wh7: a running-away trigger never fired, the
    /// pilot parked in a pocket). The planner's own-stick hazards move the pilot off the pile, the head following over
    /// it. Returns true on a throw tick (the bow rule stays off).
    /// </summary>
    private bool Trail(Player p, NPC boss)
    {
        if (wr != WrPhase.Wait || boss.ai[1] == 0f) { if (boss.ai[1] == 0f) trailed = 0; return false; }
        int d = Slot(p, ItemID.Dynamite);
        float dist = Vector2.Distance(p.Center, boss.Center);
        if (d < 0 || trailed >= WrTrail || p.velocity.Y != 0f || dist < 10 * 16f || dist > 30 * 16f || ++trailGap < 50) return false;
        // Room to get out of its blast (8 tiles) away from the head along the floor: wh8 threw in a pocket and died to it.
        Point me = Explore.Navigator.NodeOf(p);
        if (WrSkel.Run(me.X, me.Y, p.Center.X >= boss.Center.X ? 1 : -1) < 9) return false;
        if (p.itemAnimation == 0) p.selectedItem = d;
        if (p.selectedItem != d) return true;
        Explore.Navigator.AimWorld(new Vector2(p.Center.X, p.Bottom.Y + 8f));
        if (p.itemAnimation == 0 && p.releaseUseItem)
        {
            p.controlUseItem = true;
            trailed++;
            trailGap = 0;
            Trace.Line($"wr:   trail stick at {p.Center / 16f}, head {dist / 16f:F0} tiles out");
        }
        return true;
    }

    private int trailed, trailGap, failedClimbs, lastHook = -100;
    private bool swing;
    private int hookAimY = -8;
    public static int WrTrail = 8;

    /// <summary>A stick lower than the ledge's surface (fallen off it).</summary>
    private static bool Stray(Projectile pr) => pr.Center.Y > (WrSkel.LedgeRow + 1) * 16f;

    private static bool AnyLit(Player p)
    {
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite) return true;
        return false;
    }

    private static int Count(Player p, int type)
    {
        int n = 0;
        for (int i = 0; i < 58; i++) if (p.inventory[i].type == type) n += p.inventory[i].stack;
        return n;
    }

    /// <summary>On the floor under the ledge (waiting, or between hovers): the planner kept on the floor's shelf (wr3 dodged
    /// off its end and fell 20 rows, out of reach of the ladder); with sticks lit, within a tile and a half of the column
    /// under the ledge's middle.</summary>
    protected override Goal Adjust(Player p, NPC boss, Goal g)
    {
        // Spinning: free to run (the retreat volley runs along the floor, Trail).
        if (wr != WrPhase.Wait || boss.ai[1] != 0f) return g;
        // A stick off the ledge (rolled off its edge: wr9 died to one on the floor): the planner free to get away from it.
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite && Stray(pr)) return g;
        (int l, int r) = FloorShelf();
        // Off the shelf (the spin drove it down the slope, wr8 and wr11): back to the ladder's foot, hopping up the steps.
        Point me = Explore.Navigator.NodeOf(p);
        if (!AnyLit(p) && (me.Y > WrSkel.Floor + 1 || me.X < l - 1 || me.X > r + 1))
        {
            g.X = (WrSkel.Climb + 0.5f) * 16f;
            g.Tol = 16f;
            g.WX = Math.Max(g.WX, 1f);
            g.PreferY = WrSkel.Floor * 16f;
            g.WY = 0.3f;
            return g;
        }
        g.MinX = Math.Max(g.MinX, l * 16f + 8f);
        g.MaxX = Math.Min(g.MaxX, (r + 1) * 16f - 8f);
        if (!AnyLit(p)) return g;
        g.X = (WrSkel.StandX + 0.5f) * 16f;
        g.Tol = 24f;
        g.WX = 1f;
        return g;
    }

    /// <summary>The floor's walkable columns around WaitX (ground under, two rows of air), out to 20 tiles.</summary>
    private static (int, int) FloorShelf()
    {
        static bool Walk(int x) => !Explore.Navigator.SolidTile(x, WrSkel.Floor) && !Explore.Navigator.SolidTile(x, WrSkel.Floor - 1)
            && Explore.Navigator.SolidTile(x, WrSkel.Floor + 1);
        int l = WrSkel.WaitX, r = WrSkel.WaitX;
        while (l > WrSkel.WaitX - 20 && Walk(l - 1)) l--;
        while (r < WrSkel.WaitX + 20 && Walk(r + 1)) r++;
        return (l, r);
    }

    /// <summary>
    /// The routine's keys (docs/kb/wr_runs/skeletron_trace/procedure.md): P2 grenades at the head point blank; P3 to the
    /// ledge (here: the platform ladder, jumping up through it); P4 a volley of sticks onto the ledge beside the feet; S
    /// (Down) through the platforms to the floor; P5 wait under the pile (the planner dodging in place) until its sticks are
    /// gone; again while sticks are left; then the bow fight as before.
    /// </summary>
    protected override void After(Player p, NPC boss, FightContext ctx)
    {
        if (wr is WrPhase.Off or WrPhase.Done || boss == null || boss.type != NPCID.SkeletronHead) return;
        wrTicks++;
        // Explosives only in the opener and the volleys: anywhere else the bow (the plan's own weapon logic would keep
        // throwing what is held: wr1 threw 14 sticks for a 6-stick volley, one into the pit at the pilot's feet).
        if (Trail(p, boss)) return;
        if (wr is not (WrPhase.Opener or WrPhase.Volley) && p.HeldItem.type is ItemID.Dynamite or ItemID.Grenade)
        {
            p.controlUseItem = false;
            if (p.itemAnimation == 0) p.selectedItem = bowSlot;
        }
        Point me = Explore.Navigator.NodeOf(p);
        int sx = WrSkel.Climb, top = WrSkel.Top;
        bool grounded = p.velocity.Y == 0f;
        // The way up only while the head hovers (ai[1] 0, ai[2] counting to 800): spinning it chases and hits every 40
        // ticks, and wr2 died standing still on the ladder repairing it. Down to the floor, the planner dodging there.
        if (wr is WrPhase.ToLadder or WrPhase.Climb or WrPhase.Ledge && boss.ai[1] != 0f) { WrSet(WrPhase.Drop, p); return; }
        switch (wr)
        {
            case WrPhase.Opener:
            {
                int g = Slot(p, ItemID.Grenade);
                if (g < 0 || wrStart - Count(p, ItemID.Grenade) >= WrGrenades || wrTicks > 150) { WrSet(WrPhase.ToLadder, p); return; }
                if (p.itemAnimation == 0) p.selectedItem = g;
                Explore.Navigator.AimWorld(boss.Center);
                p.controlUseItem = p.selectedItem == g && p.itemAnimation == 0 && p.releaseUseItem;
                return;
            }
            case WrPhase.ToLadder:
                if (Math.Abs(p.Center.X / 16f - (sx + 0.5f)) <= 0.7f && grounded) { WrSet(WrPhase.Climb, p); return; }
                if (wrTicks > 420) { WrSet(WrPhase.Wait, p); return; }
                p.controlRight = sx + 0.5f > p.Center.X / 16f;
                p.controlLeft = !p.controlRight;
                p.controlJump = p.controlJump && !grounded; // the planner's hop only once off the ground
                p.controlDown = false;
                return;
            case WrPhase.Climb when WrSkel.Hook:
            {
                // His P3, two grapples: the hook at a hard tile above the perch's top within reach and in a clear line
                // (the one nearest the throw spot; else the perch's edge brick, hanging under it); pulled up past the
                // top, off the chain (a jump lets go) onto the brick toward the throw column. wh1/wh2: a jump off a hang
                // under the edge fell short of the top.
                if (me.Y <= top && grounded) { WrSet(WrPhase.Ledge, p); return; }
                if (wrTicks > 300) { failedClimbs++; WrSet(WrPhase.Drop, p); return; }
                p.controlDown = false;
                bool hooked = p.grapCount > 0;
                // Over the top: onto the brick, the jump (and bottle jumps) kept going.
                bool bottle = Common.Movement.Bottles.Climb(grounded, p.jump, p.releaseJump, Common.Movement.Bottles.Used(p), Common.Movement.Bottles.Of(p).Length);
                if (p.Bottom.Y < WrSkel.LedgeRow * 16f - 2f)
                {
                    p.controlJump = bottle;
                    p.controlRight = WrSkel.Dir > 0;
                    p.controlLeft = WrSkel.Dir < 0;
                    return;
                }
                // Hanging still up to 8 rows under the top (the bench's s47/s55 hangs: 5-7 rows, under the overhang):
                // off the chain with a jump, out from under the overhang, a bottle jump near the top of it, then in
                // over the brick (the branch above).
                if (hooked && p.velocity.Length() < 1f && p.Bottom.Y <= (WrSkel.LedgeRow + 8f) * 16f) { swing = true; p.controlJump = true; return; }

                if (swing && !hooked)
                {
                    if (grounded || p.velocity.Y > 1f && Common.Movement.Bottles.Used(p) >= Common.Movement.Bottles.Of(p).Length) { swing = false; return; }
                    p.controlJump = bottle;
                    // Under the overhang (a few px of margin: beside its face the hitbox touches it, wi1).
                    bool under = (WrSkel.Dir > 0 ? p.Right.X > WrSkel.LedgeX * 16f + 4f : p.Left.X < (WrSkel.LedgeX + 1) * 16f - 4f) && p.Bottom.Y > WrSkel.LedgeRow * 16f;
                    p.controlRight = under ? WrSkel.Dir < 0 : WrSkel.Dir > 0;
                    p.controlLeft = under ? WrSkel.Dir > 0 : WrSkel.Dir < 0;
                    return;
                }
                p.controlLeft = p.controlRight = false;
                // Stopped before the jump (wi1 drifted 2 tiles in, under the overhang, on the walk's momentum).
                if (grounded && Math.Abs(p.velocity.X) > 0.5f)
                {
                    p.controlLeft = p.velocity.X > 0f;
                    p.controlRight = p.velocity.X < 0f;
                    p.controlJump = false;
                    return;
                }
                p.controlJump = !hooked && (grounded || p.jump > 0);
                bool still = hooked ? p.velocity.Length() < 1f : !grounded && p.velocity.Y > -2f && p.velocity.Y < 1f;
                if (still && wrTicks - lastHook > 20)
                {
                    lastHook = wrTicks;
                    // The hang in the drop column beside the edge, level with it: a platform there (passed on the jump up)
                    // or a hard tile out on the open side; the perch itself hangs the pilot under its overhang (wh5, wh6:
                    // s55_9's perch is 3 rows of brick over open space). Else the edge brick.
                    Point target = new(WrSkel.LedgeX, WrSkel.LedgeRow);
                    int c0 = WrSkel.WaitX, best = int.MaxValue;
                    // From the column out: the perch's edge brick (the pull slides up its outer face).
                    if (WrSkel.HookX != WrSkel.WaitX) best = -1;
                    else best = int.MaxValue;
                    for (int k = 0; k <= 2; k++)
                    for (int y = WrSkel.LedgeRow - 5; y <= WrSkel.LedgeRow + 1; y++)
                    {
                        int x = c0 - WrSkel.Dir * k;
                        Tile t = Main.tile[x, y];
                        bool plat = t.HasTile && TileID.Sets.Platforms[t.TileType];
                        if (best < 0 || !(plat || k > 0 && Explore.Navigator.SolidTile(x, y))) continue;
                        if (Vector2.Distance(p.Center, new Vector2(x * 16f + 8f, y * 16f + 8f)) > 290f) continue;
                        int score = Math.Abs(y - WrSkel.LedgeRow) + 2 * k;
                        if (score < best) { best = score; target = new Point(x, y); }
                    }
                    float bestD = best < int.MaxValue ? 0f : float.MaxValue;
                    Vector2 stand = new((WrSkel.ThrowX + 0.5f) * 16f, (WrSkel.LedgeRow - 1.5f) * 16f);
                    for (int x = WrSkel.LedgeX - 4; x <= WrSkel.LedgeX + 10; x++)
                    for (int y = WrSkel.LedgeRow - 20; y <= WrSkel.LedgeRow - 3; y++)
                    {
                        if (!Explore.Navigator.SolidTile(x, y) || TileID.Sets.Platforms[Main.tile[x, y].TileType]) continue;
                        Vector2 at = new(x * 16f + 8f, y * 16f + 8f);
                        if (Vector2.Distance(p.Center, at) > 290f || !Collision.CanHitLine(p.position, p.width, p.height, new Vector2(x * 16f, y * 16f + 16f), 16, 1)) continue;
                        float dd = Vector2.Distance(at, stand);
                        if (dd < bestD) { bestD = dd; target = new Point(x, y); }
                    }
                    // From out: at a point just over the perch's top edge (aimed at the edge tile, the hook's flight grazed
                    // the overhang's bottom corner and latched there, wi1), so it catches the outer face's top.
                    if (WrSkel.HookX != WrSkel.WaitX && target == new Point(WrSkel.LedgeX, WrSkel.LedgeRow))
                        Explore.Navigator.AimWorld(new Vector2((WrSkel.Dir > 0 ? WrSkel.LedgeX * 16f : (WrSkel.LedgeX + 1) * 16f) + WrSkel.Dir * 4f, WrSkel.LedgeRow * 16f + hookAimY));
                    else
                        Explore.Navigator.Aim(target);
                    p.controlHook = true;
                    Trace.Line($"wr:   hook at {target} from {p.Center / 16f} hooked {hooked} v {p.velocity}");
                }
                return;
            }
            case WrPhase.Climb:
            {
                if (me.Y <= top && grounded) { WrSet(WrPhase.Ledge, p); return; }
                if (wrTicks > 360 + 45 * repaired) { WrSet(WrPhase.Drop, p); return; }
                // Standing on a level whose way up the last volley blew away (the pillar's dirt and the platforms within the
                // sticks' 7 tiles; wr1's climbs all timed out): put the missing cells back, then jump on.
                int k = 0;
                for (int i = 1; i <= WrSkel.Levels; i++)
                    if (me.Y <= WrSkel.StandRow(i) + 1) k = i;
                if (grounded && k < WrSkel.Levels && Math.Abs(p.Center.X / 16f - (sx + 0.5f)) <= 0.7f
                    && WrSkel.Missing(k, skip, out bool platform) is Point cell)
                {
                    if (cell != fixing) { fixing = cell; fixTicks = 0; repaired++; }
                    if (++fixTicks > 90) skip.Add(cell);
                    p.controlLeft = p.controlRight = p.controlJump = p.controlDown = false;
                    if (!WrSkel.Place(p, cell, platform)) skip.Add(cell);
                    return;
                }
                p.controlLeft = p.Center.X / 16f > sx + 0.9f;
                p.controlRight = p.Center.X / 16f < sx + 0.1f;
                p.controlJump = grounded || p.jump > 0;
                p.controlDown = false;
                return;
            }
            case WrPhase.Ledge:
            {
                // Off the top platform onto the brick (his parapet), centered on the ledge's column.
                float lx = WrSkel.ThrowX + 0.5f, off = lx - p.Center.X / 16f;
                if (Math.Abs(off) <= 0.6f && grounded) { WrSet(WrPhase.Volley, p); return; }
                if (wrTicks > 180 || me.Y > top + 2) { WrSet(WrPhase.Drop, p); return; }
                p.controlRight = off > 0.6f;
                p.controlLeft = off < -0.6f;
                p.controlJump = p.controlDown = false;
                return;
            }
            case WrPhase.Volley:
            {
                int d = Slot(p, ItemID.Dynamite);
                if (d < 0 || wrStart - Count(p, ItemID.Dynamite) >= WrSticks || wrTicks > WrVolleyTicks || me.Y > top + 2) { WrSet(WrPhase.Drop, p); return; }
                // Knocked off the ledge's column (wr2, wr3: after 2 sticks): back onto it, no throws meanwhile (the stick
                // would fall off the bricks).
                float off = WrSkel.ThrowX + 0.5f - p.Center.X / 16f;
                p.controlRight = off > 0.6f;
                p.controlLeft = off < -0.6f;
                p.controlJump = p.controlDown = false;
                // Thrown only standing still (a stick thrown on the move rolled off the bricks and blew the floor away
                // under the wait, wr4).
                if (Math.Abs(off) > 0.6f || !grounded || Math.Abs(p.velocity.X) > 0.5f) return;
                if (p.itemAnimation == 0) p.selectedItem = d;
                // Onto the ledge's surface two columns out from the feet (the sticks lie there, as on his parapet).
                // Straight down at the feet: a stick aimed a tile out rolled along the bricks or off the edge (wr1).
                float ax = p.Center.X, ay = p.Bottom.Y + 8f;
                Explore.Navigator.AimWorld(new Vector2(ax, ay));
                p.controlUseItem = p.selectedItem == d && p.itemAnimation == 0 && p.releaseUseItem;
                return;
            }
            case WrPhase.Drop:
                // Back off the brick onto the platforms, Down through them to the floor under the ledge (off the hook
                // first: a jump lets go).
                p.controlDown = true;
                p.controlJump = p.grapCount > 0;
                p.controlLeft = p.Center.X / 16f > WrSkel.StandX + 1f;
                p.controlRight = p.Center.X / 16f < WrSkel.StandX;
                if (me.Y >= WrSkel.Floor && grounded || wrTicks > 240) WrSet(WrPhase.Wait, p);
                return;
            case WrPhase.Wait:
            {
                bool lit = AnyLit(p);
                // Still on the ladder (a stalled drop: wr6 waited on the platform 8 rows under its pile and died to it): on
                // down through it to the floor; on the floor, no Down (wr1 fell 24 rows during a wait).
                p.controlDown = me.Y < WrSkel.Floor - 1;
                if (p.controlDown) p.controlJump = false;
                if (lit && wrTicks < 420 || wrTicks < 60) return; // the planner keeps the pilot under the pile
                // Not back at the ladder's foot in a minute and a half (fallen out of reach): the bow fight.
                if (wrTicks > 5400) { WrSet(WrPhase.Done, p); return; }
                if (me.Y > WrSkel.Floor + 1 || Math.Abs(me.X - sx) > 6) return;
                // A climb, a volley and the fuses take ~8 s: up again only early in a hover (ai[2] under WrHoverLeft).
                // Two failed climbs (wh7: volley 1's blasts took the platforms the hook needed): the floor's retreat
                // volleys (Trail) and the bow from here on.
                if (Slot(p, ItemID.Dynamite) >= 0 && boss.ai[1] == 0f && boss.ai[2] < WrHoverLeft && failedClimbs < 2) WrSet(WrPhase.ToLadder, p);
                else if (Slot(p, ItemID.Dynamite) < 0) WrSet(WrPhase.Done, p);
                return;
            }
        }
    }

    private bool campaign, hybrid, grenadeMode, fallCost;
    private int countMode;

    /// <summary>
    /// The route's fights (natural ground): Planner.CountHits over a 60-tick horizon, so a jump out of a pin beats pressing
    /// into the wall. 0 off (the route), 1 on every tick, 2 only when pinned (the pilot immune, or the last plan's best
    /// option already hit on its first tick). 20 pre-summon checkpoints x2 a seed (10 independent fights a seed: each
    /// checkpoint replays near-deterministically, and a change flips which ones win): off 10/20 + 8/20 (sb2); 1 with
    /// Steps.FightTask.PlanWalks 17/20 + 4/20 (sm3), 1 alone 11/20 + 4/20 (sm1); 2 with PlanWalks 5/20 + 10/20 (sm4).
    /// </summary>
    public static int CountHitsMode;

    private int bowSlot;

    /// <summary>
    /// The stuck escape (PilotPlan.Escape). Off: from the 20 pre-summon checkpoints x2 it won fewer (se3: s55 2/20, s47
    /// 5/20; with the pits filled first, sp2: 1/20, 7/20; the bow fight alone 7-10/20 and 4-8/20).
    /// </summary>
    public static bool StuckEscape;

    protected override bool Escapes => StuckEscape;

    /// <summary>
    /// The bow fight throws Grenades too, when 10+ are held (the WR route buys them): whenever an arc meets the head and
    /// its blast clears the pilot (GrenadeAim), at half life or more; the bow otherwise. Off: on the route's pre-summon
    /// checkpoints it won fewer (sg1: s55 2/20, s47 5/20 against 10/20 and 8/20 with the bow alone; wins threw 55-90).
    /// </summary>
    public static bool ExtraGrenades;

    protected override Goal Think(Player p, NPC boss, FightContext ctx, out Vector2 aim, out bool shoot)
    {
        bool pinned = campaign && (countMode == 1 || countMode == 2 && (p.immune || Planner.LastHitAt == 1));
        Planner.CountHits = pinned;
        Planner.FallCost = campaign && fallCost;
        Planner.Horizon = pinned ? 60 : 40;
        float cx = ctx.Site.X * 16f + 8f;
        var goal = new Goal { X = cx, Tol = 12 * 16, WX = 0.3f, MinX = cx - halfWidth, MaxX = cx + halfWidth, PreferY = float.NaN, KeepJump = true };
        aim = boss?.Center ?? p.Center + new Vector2(0, -200);
        shoot = boss != null;
        bool head = boss != null && boss.type == NPCID.SkeletronHead;
        AddGenericHazards(p, n => head && (n.whoAmI == boss.whoAmI || n.type == NPCID.SkeletronHand && (int)n.ai[1] == boss.whoAmI));
        // The routine's own sticks (sk:wr), out of the volley: the blast's 250 px box around each that goes off within the
        // horizon (wr1: a knocked throw fell into the pit and blew up the pilot waiting there, 239).
        // No-stand zone (round 3b: 6 self-kills): every live stick's box where StickSim says it will lie when it goes off
        // (a stick still rolling or falling lands elsewhere than it is), from 150 ticks before its blast, and a stray's
        // box where it is now for its whole fuse; weighted as the 180 a stick takes against the head's 40.
        if (wr is not (WrPhase.Off or WrPhase.Done or WrPhase.Volley or WrPhase.Opener))
        {
            foreach ((Vector2 at, int left) in Lit(p))
                if (left <= 150)
                    Planner.Hazards.Add(new Hazard { Pos = at - new Vector2(125f), Size = new Vector2(250f), Vel = Vector2.Zero, Margin = 16f, Weight = 4f, Id = -1, GravDelay = int.MaxValue });
            foreach (Projectile pr in Main.projectile)
                if (pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite && Stray(pr))
                    Planner.Hazards.Add(new Hazard { Pos = pr.Center - new Vector2(125f), Size = new Vector2(250f), Vel = Vector2.Zero, Margin = 16f, Weight = 4f, Id = -1, GravDelay = int.MaxValue });
        }
        // Under the surface line in the dungeon the Guardian spawns and kills in a hit (round 2 bench: 7 of 14 s55 fights
        // dodged down the slope into it): in sk:wr, all of it below the line is a hazard to the planner.
        if (wr is not (WrPhase.Off or WrPhase.Done) && p.Bottom.Y < Main.worldSurface * 16f)
            Planner.Hazards.Add(new Hazard { Pos = new Vector2(p.Center.X - 4000f, (float)Main.worldSurface * 16f + 16f), Size = new Vector2(8000f, 4000f), Vel = Vector2.Zero, Margin = 0f, Weight = 1f, Id = -1, GravDelay = int.MaxValue });
        if (!head) return goal;
        Planner.AddSkeletron(boss, 6f);
        if (StickTest)
        {
            StickTestTick(p, boss, ctx, ref goal, out aim, out shoot);
            return goal;
        }
        if (Mine && !Main.expertMode)
        {
            MineTick(p, boss, ctx, ref goal, out aim, out shoot);
            return goal;
        }
        if (!Main.expertMode && Blasting)
        {
            AddOwnSticks(p);
            if (Blast(p, boss, ctx, ref goal, out Vector2 bAim))
            {
                aim = bAim;
                shoot = p.HeldItem.type == ItemID.Dynamite || p.HeldItem.type == ItemID.Grenade && GrenadeAim(p, boss, out aim);
                return goal;
            }
            // Grenades in hand when the bag has 60+ (the WR's 95): the grenade mode below.
            int g = Slot(p, ItemID.Grenade);
            if (g >= 0 && p.itemAnimation == 0 && (p.inventory[g].stack >= 60 || p.HeldItem.type == ItemID.Grenade)) p.selectedItem = g;
        }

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
            // Grenades reach ~250 px sideways: kite the Classic spin (1.5 px/tick) at 14 tiles to throw at it.
            goal.X = boss.Center.X + side * (p.HeldItem.type == ItemID.Grenade && !Main.expertMode ? 14 : 22) * 16;
            goal.Tol = 3 * 16;
            goal.WX = 1f;
        }
        // "sk:grenades": the grenade mode below on the route too, with Grenades in hand while any are left.
        if (grenadeMode && !Blasting && !Mine && p.itemAnimation == 0 && Slot(p, ItemID.Grenade) is int gm && gm >= 0 && p.inventory[gm].stack > 0)
            p.selectedItem = gm;
        if (p.HeldItem.type == ItemID.Grenade)
        {
            // The WR's weapon (12:45 frame, 95 Grenades). The hovering head keeps its top 250 px over the pilot's top:
            // its lower edge ~170 px over the pilot's center, out of a standing throw's reach (5.5 px/tick, gravity
            // after 10 ticks: ~130 px) but not of one from a jump's apex. So: under the head and a little to one
            // side, wanting to be a jump's height up, throwing when an arc meets the head. A grenade explodes on an
            // NPC or after its 3 s fuse, and its 128 px blast hurts the thrower: the misses are hazards.
            if (boss.ai[1] == 0f)
            {
                float side = p.Center.X >= boss.Center.X ? 1f : -1f;
                if (Math.Abs(boss.Center.X + side * 40f - cx) > halfWidth - 3 * 16) side = -side;
                goal.X = boss.Center.X + side * 40f;
                goal.Tol = 2 * 16;
                goal.WX = 1f;
                goal.PreferY = boss.Center.Y + 130f;
                goal.WY = 0.6f;
                // Just out of a spin the head is level with the pilot and rising: under it is where it hits
                // (bc3: 9 of 20 hits taken at hover ticks 10-120, the head 2-4 tiles off). Wait it out 14 tiles aside.
                if (boss.Center.Y > p.Center.Y - 160f)
                {
                    goal.X = boss.Center.X + side * 14 * 16f;
                    goal.Tol = 3 * 16;
                    goal.PreferY = float.NaN;
                    goal.WY = 0f;
                }
            }
            AddOwnGrenades(p);
            shoot = GrenadeAim(p, boss, out aim);
            return goal;
        }
        if (hybrid && !grenadeMode && !Blasting && !Mine && head && Slot(p, ItemID.Grenade) is int gs && gs >= 0 && p.inventory[gs].stack > 0
            && (p.inventory[gs].stack >= 10 || p.selectedItem == gs))
        {
            AddOwnGrenades(p);
            if (p.itemAnimation > 0 && p.selectedItem == gs)
            {
                shoot = false; // a throw on its way out
                return goal;
            }
            if (p.itemAnimation == 0)
            {
                if (p.statLife >= p.statLifeMax2 / 2 && GrenadeAim(p, boss, out Vector2 gAim))
                {
                    p.selectedItem = gs;
                    aim = gAim;
                    shoot = true;
                    return goal;
                }
                if (p.selectedItem == gs && bowSlot != gs) p.selectedItem = bowSlot;
            }
        }
        // Expert/Master: each living hand gives the head +25 defense, so the hands go first.
        aim = LeadAt(p, Main.expertMode ? NearestHand(p, boss) ?? boss : boss);
        return goal;
    }

    /// <summary>
    /// A throw whose arc meets the head's lower part where the head will be on arrival (Grenades.Solve against
    /// the head led by its velocity, twice), the blast point more than 180 px from the pilot; aim is
    /// a point along the throw direction (the cursor sets the direction).
    /// </summary>
    private static bool GrenadeAim(Player p, NPC head, out Vector2 aim)
    {
        Vector2 c = p.Center, part = new(0f, head.height / 2f - 20f), target = head.Center + part;
        aim = target;
        float speed = p.HeldItem.shootSpeed;
        Vector2 dir = Vector2.Zero;
        int ticks = 0;
        for (int k = 0; k < 2; k++)
        {
            if (!Grenades.Solve(c, target, speed, 28f, out dir, out ticks)) return false;
            target = head.Center + part + head.velocity * ticks;
        }
        Vector2 hit = Grenades.At(c, dir * speed, ticks);
        // The blast is a 128 px box where the shell meets the head (sooner than predicted on a head coming closer):
        // clear of the body by a margin of 24 px. A 180 px radius here refused every throw that could reach the
        // hovering head (its lower edge ~190 px over the pilot, a throw from a jump's apex meets it ~130 px up:
        // gr0, one throw in 140 s, 0/4).
        if (Math.Abs(hit.X - c.X) < 64f + p.width / 2f + 24f && Math.Abs(hit.Y - c.Y) < 64f + p.height / 2f + 24f) return false;
        // A hand on the way sets the shell off beside the pilot.
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.SkeletronHand && Vector2.Distance(n.Center, c) < 140f) return false;
        if (!Collision.CanHitLine(c, 1, 1, target, 1, 1)) return false;
        aim = c + dir * 160f;
        return true;
    }

    /// <summary>
    /// The pilot's own grenades once they come down or lie on the floor (rising ones only explode on an NPC):
    /// a 64 px margin for the 128 px blast around the 14 px shell.
    /// </summary>
    private void AddOwnGrenades(Player p)
    {
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.type != ProjectileID.Grenade || pr.owner != p.whoAmI || pr.velocity.Y < 0f) continue;
            if (pr.velocity.Length() < 1f)
                Planner.AddProjectile(pr, 58f);
            else
                Planner.AddProjectile(pr, 58f, 0.2f, 0, 16f);
        }
    }

    // ---------------------------------------------------------------- dynamite (Classic)

    /// <summary>
    /// The current Classic WR's Skeletron is mostly dynamite. A stick (projectile 29) lies where it lands and goes off
    /// StickSim.Fuse ticks after the throw as a 250 px box doing 250. Skeletron's moves are exact (SkeletronPart: AI_011
    /// head, AI_012 hands; Classic spin 1.5 px/tick at the pilot for 400 ticks, defense 0), and so is the pilot's run
    /// (PlayerSim). So a throw is planned with a script for the pilot until the blast: stand for `wait` ticks, then
    /// run one way (DynamiteWall's method: the head follows the run and passes over the sticks left on it). A throw is
    /// taken when, with the script played out against the head and both hands, the box meets the head at the blast,
    /// misses the pilot, and nothing touches the pilot before; the script then drives the pilot until its last stick
    /// goes off. Grenades fill the time between. A stationary pilot alone found one window a cycle (bl1-bl5).
    /// </summary>
    private bool Blast(Player p, NPC head, FightContext ctx, ref Goal goal, out Vector2 aim)
    {
        aim = head.Center;
        int tick = ctx.Tick;
        int dyn = Slot(p, ItemID.Dynamite);
        // A chosen throw keeps its stick and aim until the stick is out: a use that went a few ticks late took
        // whatever aim the tick had (ef2: planned 15 degrees down, thrown 45 degrees up).
        if (pendingUntil > tick && dyn >= 0)
        {
            if (Main.projectile.Any(q => q.active && q.type == ProjectileID.Dynamite && q.owner == p.whoAmI && !seenSticks.Contains(q.identity)))
                pendingUntil = 0;
            else
            {
                p.selectedItem = dyn;
                aim = StickSim.AimPoint(p.Center, pendingAngle);
                return true;
            }
        }
        bool committed = holdUntil > tick;
        if (committed && tick - scriptStart < planned.Length && Vector2.Distance(p.position, planned[tick - scriptStart]) > 32f)
        {
            // A knock is a new start: replan from where the pilot is, every lit stick's blast kept off the body.
            bool re = Search(p, head, tick, false, goal.MinX, goal.MaxX, out _, out int rw, out int rd, out Vector2[] rt, safeOnly: true);
            JoustLog.Line($"skeletron blast: knocked at t {tick} ({(p.position - planned[tick - scriptStart]) / 16f} tiles off the plan): {(re ? $"replanned, wait {rw} dir {rd}" : "no safe script")}");
            if (re)
            {
                scriptStart = tick;
                scriptWait = rw;
                scriptDir = rd;
                planned = rt;
            }
            else
            {
                holdUntil = 0;
                committed = false;
            }
        }
        // Only on a tick the throw goes out now (no use cooldown, the key released): a throw that waited out a
        // grenade's 45-tick use went off 48 ticks late, by the pilot running on into its blast (bc2: 149 -> 0).
        // On the ground (StickSim throws from a standing body) and 2 s into the fight (sh1: a throw on tick 0, the pilot
        // still dropping in, blew it up 5 s in).
        // Walking too: the throw's start comes from PlayerSim with the kernel's slope collision (a walk down the
        // entrance slope had left ~0.9 tiles off without it, ef3).
        bool ready = p.itemAnimation == 0 && p.itemTime == 0 && p.releaseUseItem && p.velocity.Y == 0f && tick > 120 && tick % 3 == 0;
        if (dyn >= 0 && ready && Search(p, head, tick, committed, goal.MinX, goal.MaxX, out float angle, out int wait, out int dir, out Vector2[] track))
        {
            if (!committed)
            {
                scriptStart = tick;
                scriptWait = wait;
                scriptDir = dir;
                planned = track;
            }
            p.selectedItem = dyn;
            aim = StickSim.AimPoint(throwOrigin, angle);
            pendingAngle = angle;
            pendingUntil = tick + 10;
            holdUntil = Math.Max(holdUntil, tick + StickSim.Fuse + 2);
            sticks++;
            var tr = new Vector2[StickSim.Fuse + 1];
            var lit0 = Lit(p).Select(l => (l.left, l.at)).ToList();
            predicted.Enqueue(StickSim.Engine(p, throwOrigin, new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * StickSim.Speed, StickSim.Fuse - 1, 0, -1, lit0, tr).At);
            tracks.Enqueue((tr, p.velocity.X, Main.GameUpdateCount));
            throwFrom.Enqueue((throwOrigin, new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * StickSim.Speed, p.Center, p.velocity));
            JoustLog.Line($"skeletron blast: stick {sticks} at t {tick} angle {MathHelper.ToDegrees(angle):F0} lands {predicted.Last() / 16f}, script wait {scriptWait - (tick - scriptStart)} dir {scriptDir}, head {(head.Center - p.Center) / 16f} spin {head.ai[1]:F0}/{head.ai[2]:F0}");
            return true;
        }
        if (!committed)
        {
            // Sticks still lit and no script: away from the nearest, 12 tiles past it (sh3: a broken script's stick, and
            // the climb goal walked the pilot back beside it; four deaths at 13 s).
            Projectile lit = null;
            foreach (Projectile pr in Main.projectile)
                if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && (lit == null || Vector2.Distance(pr.Center, p.Center) < Vector2.Distance(lit.Center, p.Center)))
                    lit = pr;
            if (lit != null)
            {
                float away = p.Center.X >= lit.Center.X ? 1f : -1f;
                if (lit.Center.X + away * 12 * 16 > goal.MaxX || lit.Center.X + away * 12 * 16 < goal.MinX) away = -away;
                goal.X = lit.Center.X + away * 12 * 16;
                goal.Tol = 2 * 16;
                goal.WX = 1f;
                goal.PreferY = float.NaN;
                goal.WY = 0f;
                HoldGrenade(p);
                return true;
            }
            // Shelf arena: up onto the slab during the first half of the hover, to lay sticks on it.
            if (Shelf is var (sx0, sx1, stop) && dyn >= 0 && head.ai[1] == 0f && head.ai[2] < 500f)
            {
                goal.X = (sx0 + sx1) * 8f + 8f;
                goal.Tol = 6 * 16;
                goal.WX = 1f;
                goal.PreferY = stop * 16f - p.height / 2f;
                goal.WY = 1f;
                HoldGrenade(p);
                return true;
            }
            return false;
        }
        HoldGrenade(p);
        return true;
    }

    /// <summary>Grenades in hand between sticks (the caller throws one when GrenadeAim finds a safe arc).</summary>
    private static void HoldGrenade(Player p)
    {
        int g = Slot(p, ItemID.Grenade);
        if (g >= 0 && p.itemAnimation == 0) p.selectedItem = g;
    }

    /// <summary>
    /// HARNESS ONLY: the minefield baseline (loadout wr_mine&lt;life&gt;_&lt;n&gt;_w&lt;half&gt;). The WR's 14 sticks in 16 s are a
    /// stick every use, not per-stick precision: throw whenever the use is free at the ground under the head (the
    /// landing StickSim.Engine predicts nearest it, 9+ tiles from the pilot), and kite back and forth over a field
    /// MineHalf tiles either side of the site so the head (hovering over the pilot, or chasing it in the spin) crosses
    /// the lit sticks; a stick within 50 ticks of its blast sends the pilot clear of its box first.
    /// </summary>
    public static bool Mine;
    public static int MineHalf = 20;
    private int kiteDir = 1;

    private void MineTick(Player p, NPC head, FightContext ctx, ref Goal goal, out Vector2 aim, out bool shoot)
    {
        aim = head.Center;
        shoot = false;
        AddOwnSticks(p);
        Planner.AddSkeletron(head, 6f);
        float cx = ctx.Site.X * 16f + 8f, half = MineHalf * 16f;
        if (p.Center.X > cx + half - 32f) kiteDir = -1;
        if (p.Center.X < cx - half + 32f) kiteDir = 1;
        goal.X = cx + kiteDir * half;
        goal.Tol = 16f;
        goal.WX = 1f;
        goal.PreferY = float.NaN;
        goal.WY = 0f;
        // Clear of any stick about to go off: its box (125) and the body, plus a margin.
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.type != ProjectileID.Dynamite || pr.owner != p.whoAmI || pr.timeLeft > 50) continue;
            if (Math.Abs(pr.Center.X - p.Center.X) < 125f + 10f + 40f && Math.Abs(pr.Center.Y - p.Center.Y) < 125f + 21f + 40f)
            {
                float away = p.Center.X >= pr.Center.X ? 1f : -1f;
                goal.X = pr.Center.X + away * (125f + 10f + 80f);
                break;
            }
        }
        int dyn = Slot(p, ItemID.Dynamite);
        if (dyn < 0 || p.itemAnimation != 0 || p.itemTime != 0 || !p.releaseUseItem || ctx.Tick < 60) return;
        Vector2 from = p.Center + p.velocity;
        float bestErr = float.MaxValue, bestA = float.NaN;
        var blasts = Lit(p).Select(l => (l.left, l.at)).ToList();
        for (int k = 0; k < 24; k++)
        {
            float a = k * MathHelper.TwoPi / 24f;
            var r = StickSim.Engine(p, from, new Vector2(MathF.Cos(a), MathF.Sin(a)) * StickSim.Speed, StickSim.Fuse - 1, 0, -1, blasts);
            if (r.Wet || Math.Abs(r.At.X - p.Center.X) < 9 * 16f) continue;
            float err = Math.Abs(r.At.X - head.Center.X);
            if (err < bestErr) { bestErr = err; bestA = a; }
        }
        if (float.IsNaN(bestA)) return;
        p.selectedItem = dyn;
        aim = StickSim.AimPoint(from, bestA);
        shoot = true;
        sticks++;
    }

    /// <summary>HARNESS ONLY: the stick throw test (loadout wr_sticktest_n).</summary>
    public static bool StickTest;

    private static readonly int[] TestAngles = [-75, -60, -45, -30, -15, 0, 15, 30, 45, 60, 75, 105, 120, 135, 150, 165, 180, 195, 210, 225, 240, 255];
    private int testThrows;
    private readonly System.Collections.Generic.List<int> gone = [];
    private (Vector2 at, bool[,] snap)? pendingCrater, craterCheck;
    private readonly System.Collections.Generic.Dictionary<int, (Vector2[] sim, Vector2[] eng, int left0, double ms, bool disturbed)> first = [];
    private readonly System.Collections.Generic.Dictionary<int, (Vector2[] sim, Vector2[] eng, int left0, bool running, double ms)> tests = [];

    /// <summary>
    /// HARNESS ONLY. Every 90 ticks a throw at the next test angle, standing (blocks of 22) or running (the next 22),
    /// then away from the lit sticks. Each stick, from its first seen state (position, velocity, age, fuse), is
    /// predicted by StickSim (Run) and by the game's own update (Engine); both are logged against it at ages 10, 60,
    /// 120 and on its last tick before the blast. The boss is parked 40 tiles up (90 despawned it) and the pilot kept
    /// at full life, so neither enters the test. Identities are reused once a stick is gone: its entry goes with it.
    /// </summary>
    private void StickTestTick(Player p, NPC boss, FightContext ctx, ref Goal goal, out Vector2 aim, out bool shoot)
    {
        aim = p.Center;
        shoot = false;
        p.statLife = p.statLifeMax2;
        foreach (NPC n in Main.npc)
            if (n.active && n.type is NPCID.SkeletronHead or NPCID.SkeletronHand)
            {
                n.position = p.position + new Vector2(0f, -40 * 16f);
                n.velocity = Vector2.Zero;
            }
        if (pendingCrater is var (pat, psnap) && psnap != null && !Main.projectile.Any(q => q.active && q.type == ProjectileID.Dynamite && q.Center == pat))
        {
            craterCheck = (pat, psnap);
            pendingCrater = null;
        }
        // A crater just made: the tiles gone against the model's (StickSim.Crater) around the stick that blew.
        if (craterCheck is var (cat, before) && before != null)
        {
            var model = new System.Collections.Generic.List<Point>();
            StickSim.Crater(cat, model);
            StickSim.Restore(model);
            var modelSet = new System.Collections.Generic.HashSet<Point>(model);
            int gone = 0, both = 0, x0 = (int)(cat.X / 16f) - 20, y0 = (int)(cat.Y / 16f) - 20;
            float sx = 0f, sy = 0f;
            for (int i = 0; i < 40; i++)
                for (int j = 0; j < 40; j++)
                    if (before[i, j] && !Main.tile[x0 + i, y0 + j].HasTile)
                    {
                        gone++;
                        sx += x0 + i - cat.X / 16f;
                        sy += y0 + j - cat.Y / 16f;
                        if (modelSet.Contains(new Point(x0 + i, y0 + j))) both++;
                    }
            if (gone > 0) JoustLog.Line($"cratercheck at {cat / 16f}: {gone} tiles gone, centroid {sx / gone:F1},{sy / gone:F1} from the stick; model {model.Count} tiles, {both} in common");
            craterCheck = null;
        }
        bool fresh = false;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft > 4 && !tests.ContainsKey(pr.identity)) fresh = true;
        if (fresh)
        {
            // A new stick: every lit one re-predicted with it (its blast may crater under them).
            var all = Main.projectile.Where(q => q.active && q.type == ProjectileID.Dynamite && q.owner == p.whoAmI && q.timeLeft > 4).OrderBy(q => q.timeLeft).ToList();
            var blasts = new System.Collections.Generic.List<(int, Vector2)>();
            foreach (Projectile q in all)
            {
                var eng = new Vector2[400];
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Vector2 at = StickSim.Engine(p, q.Center, q.velocity, q.timeLeft - 4, (int)q.ai[0], q.timeLeft, blasts, eng).At;
                double ms = sw.Elapsed.TotalMilliseconds;
                var sim = new Vector2[400];
                StickSim.Run(q.Center, q.velocity, q.timeLeft - 4, flying: q.ai[0] > 5, slopes: true, blasts: blasts, track: sim);
                bool known = tests.TryGetValue(q.identity, out var old);
                if (!known) first[q.identity] = (sim, eng, q.timeLeft, ms, false);
                // Re-based on this tick: index 0 is now.
                tests[q.identity] = (sim, eng, q.timeLeft, known ? old.running : Math.Abs(p.velocity.X) > 0.5f, ms);
                blasts.Add((q.timeLeft - 4, at));
            }
        }
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.type != ProjectileID.Dynamite || pr.owner != p.whoAmI || pr.timeLeft <= 3) continue;
            if (pr.timeLeft == 4)
            {
                // Full horizon from first sight; disturbed when another stick blew within 14 tiles meanwhile.
                if (first.TryGetValue(pr.identity, out var f0))
                {
                    int a = f0.left0 - pr.timeLeft;
                    if (a > 0 && a < f0.eng.Length)
                        JoustLog.Line($"stickfull id {pr.identity} horizon {a} {(f0.disturbed ? "disturbed" : "clean")} sim {(pr.Center - f0.sim[a]).Length() / 16f:F2} engine {(pr.Center - f0.eng[a]).Length() / 16f:F2} engine_ms {f0.ms:F2}");
                    first.Remove(pr.identity);
                }
                foreach (int id in first.Keys.ToList())
                {
                    Projectile o = Main.projectile.FirstOrDefault(q => q.active && q.identity == id && q.type == ProjectileID.Dynamite);
                    if (o != null && Vector2.Distance(o.Center, pr.Center) < 14 * 16f) first[id] = first[id] with { disturbed = true };
                }
                var snap = new bool[40, 40];
                int x0 = (int)(pr.Center.X / 16f) - 20, y0 = (int)(pr.Center.Y / 16f) - 20;
                for (int i = 0; i < 40; i++)
                    for (int j = 0; j < 40; j++)
                        snap[i, j] = WorldGen.InWorld(x0 + i, y0 + j) && Main.tile[x0 + i, y0 + j].HasTile;
                pendingCrater = (pr.Center, snap);
            }
            if (!tests.ContainsKey(pr.identity))
            {
                var lit = Lit(p).Select(l => (l.left, l.at)).ToList();
                var sim = new Vector2[400];
                var eng = new Vector2[400];
                StickSim.Run(pr.Center, pr.velocity, pr.timeLeft - 4, flying: pr.ai[0] > 5, slopes: true, blasts: lit, track: sim);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                StickSim.Engine(p, pr.Center, pr.velocity, pr.timeLeft - 4, (int)pr.ai[0], pr.timeLeft, lit, eng);
                tests[pr.identity] = (sim, eng, pr.timeLeft, Math.Abs(p.velocity.X) > 0.5f, sw.Elapsed.TotalMilliseconds);
            }
            var (s, e, left0, running, ms) = tests[pr.identity];
            int age = left0 - pr.timeLeft;
            if (age > 0 && age < e.Length && !diverged.Contains(pr.identity) && (pr.Center - e[age]).Length() > 4f)
            {
                diverged.Add(pr.identity);
                var ev = age > 1 ? e[age] - e[age - 1] : Vector2.Zero;
                int blowing = Main.projectile.Count(q => q.active && q.type == ProjectileID.Dynamite && q.timeLeft <= 3);
                JoustLog.Line($"stickleave id {pr.identity} age {age} actual {pr.Center / 16f} v {pr.velocity} engine {e[age] / 16f} v {ev}; pilot {(p.Center - pr.Center) / 16f}; sticks blowing {blowing}; other sticks {Main.projectile.Count(q => q.active && q.type == ProjectileID.Dynamite) - 1}");
            }
            if (age is 10 or 60 or 120 || pr.timeLeft == 4)
            {
                Point tl = (pr.Bottom / 16f).ToPoint();
                string ground = Main.tile[tl.X, tl.Y].HasTile ? (Main.tileSolidTop[Main.tile[tl.X, tl.Y].TileType] ? "platform" : Main.tile[tl.X, tl.Y].Slope != SlopeType.Solid || Main.tile[tl.X, tl.Y].IsHalfBlock ? "slope" : "flat") : "air";
                if (pr.timeLeft == 4) gone.Add(pr.identity);
                JoustLog.Line($"sticktest id {pr.identity} age {(pr.timeLeft == 4 ? "blast" : age.ToString())} {(running ? "running" : "standing")} ground {ground} sim {(pr.Center - s[age]).Length() / 16f:F2} engine {(pr.Center - e[age]).Length() / 16f:F2} engine_ms {ms:F2}");
            }
        }
        foreach (int id in gone) tests.Remove(id);
        gone.Clear();
        // The throw schedule.
        int k = ctx.Tick / 90, phase = ctx.Tick % 90;
        bool run = k / TestAngles.Length % 2 == 1;
        float cx = ctx.Site.X * 16f + 8f;
        goal.X = run ? (k % 2 == 0 ? goal.MinX + 64f : goal.MaxX - 64f) : p.Center.X;
        goal.Tol = run ? 16f : 4f;
        goal.WX = 1f;
        goal.KeepJump = false;
        // Away from lit sticks between throws.
        Projectile near = Main.projectile.Where(q => q.active && q.type == ProjectileID.Dynamite && q.owner == p.whoAmI && q.timeLeft < 120)
            .OrderBy(q => Vector2.Distance(q.Center, p.Center)).FirstOrDefault();
        if (near != null && Vector2.Distance(near.Center, p.Center) < 14 * 16f)
            goal.X = near.Center.X + (p.Center.X >= near.Center.X ? 1 : -1) * 16 * 16f;
        int dyn = Slot(p, ItemID.Dynamite);
        // Any state of the pilot: each stick is predicted from its own first seen state.
        if (phase >= 30 && phase < 60 && dyn >= 0 && p.itemAnimation == 0 && p.itemTime == 0 && testThrows <= k)
        {
            p.selectedItem = dyn;
            float a = MathHelper.ToRadians(TestAngles[k % TestAngles.Length]);
            aim = StickSim.AimPoint(p.Center, a);
            shoot = true;
            testThrows = k + 1;
        }
    }

    /// <summary>The dynamite + grenade layer: on for the wr_blast harness loadouts only; the route keeps its bow fight.</summary>
    public static bool Blasting;

    /// <summary>The script's planned body position, by tick since it started: a pilot off it by 2 tiles has left the plan.</summary>
    private Vector2[] planned = [];
    private float pendingAngle;
    private Vector2 throwOrigin;
    private int pendingUntil;
    private readonly System.Collections.Generic.HashSet<int> seenSticks = [];
    private readonly System.Collections.Generic.Queue<Vector2> predicted = new();
    private readonly System.Collections.Generic.Queue<(Vector2[] tr, float vx, uint at)> tracks = new();
    private readonly System.Collections.Generic.HashSet<int> diverged = [];
    private readonly System.Collections.Generic.Queue<(Vector2 from, Vector2 v, Vector2 pc, Vector2 pv)> throwFrom = new();
    private readonly System.Collections.Generic.Dictionary<int, (Vector2[] tr, float vx, int left0)> trackOf = [];
    private readonly System.Collections.Generic.Dictionary<int, Vector2> restAt = [];
    private int holdUntil, sticks, blasts, hits, scriptStart, scriptWait, scriptDir;

    /// <summary>The script's input at tick `t` of the fight: 0 (stand, braking) before its wait, then its direction.</summary>
    private int ScriptDir(int t) => Script(t - scriptStart, scriptWait, scriptDir);

    /// <summary>A script's input at tick `t` of it: wait &gt;= 0 stands `wait` then runs `dir`; wait &lt; 0 runs `dir` for -wait, then stands.</summary>
    private static int Script(int t, int wait, int dir) => wait >= 0 ? (t < wait ? 0 : dir) : (t < -wait ? dir : 0);

    /// <summary>While a script runs, it has the keys (the planner's hop away from a hand broke every hold, bl4/bl5).</summary>
    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        bool r = base.Control(p, boss, ctx);
        if (holdUntil > ctx.Tick)
        {
            int d = ScriptDir(ctx.Tick);
            p.controlJump = p.controlDown = false;
            p.controlLeft = d < 0;
            p.controlRight = d > 0;
        }
        return r;
    }

    /// <summary>
    /// The best throw now: over the scripts (stand 0-150 ticks, then run left or right; while committed only the
    /// running script) and 72 angles, the widest overlap of the stick's box with the head at its blast.
    /// </summary>
    private bool Search(Player p, NPC head, int tick, bool committed, float minX, float maxX, out float angle, out int wait, out int dir, out Vector2[] track, bool safeOnly = false)
    {
        angle = float.NaN;
        wait = 0;
        dir = 0;
        track = null;
        var lit = Lit(p);
        float floor = p.statLifeMax2 * 0.25f;
        if (safeOnly)
        {
            // A knock's replan: the script that costs the least.
            float least = float.MaxValue;
            for (int w = -150; w <= 150; w += 15)
                for (int d = -1; d <= 1; d += 2)
                {
                    if (!Play(p, head, w, d, minX, maxX, lit, out _, out _, out Vector2[] path, out float h) || h >= least) continue;
                    least = h;
                    wait = w;
                    dir = d;
                    track = path;
                }
            return least < float.MaxValue && p.statLife - least >= floor;
        }
        // Thrown from where this tick's move puts the body (PlayerSim, slopes on, the script's input or the current run).
        var st0 = PlayerSim.From(p);
        bool sl = PlayerSim.Slopes;
        PlayerSim.Slopes = true;
        PlayerSim.Step(ref st0, committed ? ScriptDir(tick) : Math.Abs(p.velocity.X) > 0.1f ? Math.Sign(p.velocity.X) : 0, false, false);
        PlayerSim.Slopes = sl;
        Vector2 from = st0.Center;
        throwOrigin = from;
        var landing = new (Vector2 at, bool ok)[72];
        var blasts = lit.Select(l => (l.left, l.at)).ToList();
        var tr = new Vector2[StickSim.Fuse + 1];
        for (int k = 0; k < 72; k++)
        {
            float a = k * MathHelper.TwoPi / 72f;
            // The game's own stick (StickSim.Engine): 100% of undisturbed sticks within 0.5 tiles at the blast on the
            // entrance slope over the full fuse, ~0.25 ms a stick (st5); StickSim's own physics 15%.
            var r = StickSim.Engine(p, from, new Vector2(MathF.Cos(a), MathF.Sin(a)) * StickSim.Speed, StickSim.Fuse - 1, 0, -1, blasts, tr);
            landing[k] = (r.At, !r.Wet);
        }
        // The best by score: the boss damage of a hit (250 spinning, 240 hovering) less Lambda times the expected
        // self-damage (the script's hits, and this stick's own blast on the body), never a plan whose worst case
        // leaves under a quarter of max life. The WR takes ~100 damage and throws 14 sticks in 16 s: no zero-risk wait.
        float best = 0f;
        var scripts = new System.Collections.Generic.List<(int w, int d)>();
        int el = tick - scriptStart;
        if (committed) scripts.Add((scriptWait >= 0 ? Math.Max(0, scriptWait - el) : Math.Min(0, scriptWait + el), scriptDir));
        else
            for (int w = -150; w <= 150; w += 15)
                for (int d = -1; d <= 1; d += 2)
                    scripts.Add((w, d));
        foreach (var (w, d) in scripts)
        {
            if (!Play(p, head, w, d, minX, maxX, lit, out Rectangle body, out Rectangle at, out Vector2[] path, out float hurt)) continue;
            for (int k = 0; k < 72; k++)
            {
                if (!landing[k].ok) continue;
                var box = new Rectangle((int)landing[k].at.X - 125, (int)landing[k].at.Y - 125, 250, 250);
                float ox = Math.Min(box.Right, at.Right) - Math.Max(box.Left, at.Left), oy = Math.Min(box.Bottom, at.Bottom) - Math.Max(box.Top, at.Top);
                if (Math.Min(ox, oy) < 8f) continue;
                float self = hurt + (Inflate(box, 8).Intersects(body) ? StickHurt : 0f);
                if (p.statLife - self < floor) continue;
                // A crater under a lit stick moves it (8 tiles, as DynamiteWall keeps).
                bool crater = false;
                foreach (var (sat, _) in lit) if (Vector2.Distance(sat, landing[k].at) < 8 * 16f) crater = true;
                if (crater) continue;
                float score = (head.ai[1] == 1f ? 250f : 240f) - Lambda * self + Math.Min(ox, oy) * 0.05f;
                if (score > best)
                {
                    best = score;
                    angle = k * MathHelper.TwoPi / 72f;
                    wait = w;
                    dir = d;
                    track = path;
                }
            }
        }
        return !float.IsNaN(angle);
    }

    /// <summary>
    /// Plays the script (stand `wait`, then run `dir`) for a fuse against the head and both hands. False when any of
    /// them touches the pilot first; else the pilot's and the head's hitboxes on the blast tick.
    /// </summary>
    /// <summary>The pilot's lit sticks: where each will lie (StickSim from its flight now) and ticks to its blast.</summary>
    private static System.Collections.Generic.List<(Vector2 at, int left)> Lit(Player p)
    {
        var lit = new System.Collections.Generic.List<(Vector2, int)>();
        var blasts = new System.Collections.Generic.List<(int, Vector2)>();
        foreach (Projectile pr in Main.projectile.Where(q => q.active && q.type == ProjectileID.Dynamite && q.owner == p.whoAmI && q.timeLeft > 3).OrderBy(q => q.timeLeft))
        {
            // In fuse order: each lies where the earlier ones' craters leave it.
            Vector2 at = StickSim.Engine(p, pr.Center, pr.velocity, pr.timeLeft - 4, (int)pr.ai[0], pr.timeLeft, blasts).At;
            lit.Add((at, pr.timeLeft - 3));
            blasts.Add((pr.timeLeft - 3, at));
        }
        return lit;
    }

    /// <summary>Self-damage per contact (Classic, no defense): own stick (measured 170-188), head (32, x1.3 spinning), hand.</summary>
    private const float StickHurt = 180f, HeadHurt = 40f, HandHurt = 22f;
    /// <summary>Weight of expected self-damage against expected boss damage (tuned in the harness).</summary>
    public static float Lambda = 1f;

    /// <summary>
    /// Plays the script (Script) for a fuse against the head, both hands and the lit sticks, with PlayerSim.Slopes
    /// on: false only when the pilot would leave the arena (the Guardians past its ends). `hurt` adds what it takes,
    /// one hit per 40-tick immunity; `body`/`at` are the pilot and the head on the blast tick.
    /// </summary>
    private static bool Play(Player p, NPC head, int wait, int dir, float minX, float maxX, System.Collections.Generic.List<(Vector2 at, int left)> lit,
        out Rectangle body, out Rectangle at, out Vector2[] path, out float hurt)
    {
        var undo = new System.Collections.Generic.List<Point>();
        bool slopes = PlayerSim.Slopes;
        PlayerSim.Slopes = true;
        try
        {
            return PlayOut(p, head, wait, dir, minX, maxX, lit, undo, out body, out at, out path, out hurt);
        }
        finally
        {
            PlayerSim.Slopes = slopes;
            StickSim.Restore(undo);
        }
    }

    private static bool PlayOut(Player p, NPC head, int wait, int dir, float minX, float maxX, System.Collections.Generic.List<(Vector2 at, int left)> lit,
        System.Collections.Generic.List<Point> undo, out Rectangle body, out Rectangle at, out Vector2[] path, out float hurt)
    {
        body = at = default;
        hurt = 0f;
        path = new Vector2[StickSim.Fuse + 1];
        var st = PlayerSim.From(p);
        path[0] = st.Pos;
        var hp = SkeletronPart.Head(head);
        Vector2 hPos = head.position, hVel = head.velocity, hSize = head.Size;
        var hands = new System.Collections.Generic.List<(SkeletronPart part, Vector2 pos, Vector2 vel, Vector2 size)>();
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.SkeletronHand && (int)n.ai[1] == head.whoAmI)
                hands.Add((SkeletronPart.Hand(n, head), n.position, n.velocity, n.Size));
        int immune = p.immune ? p.immuneTime : 0;
        for (int t = 1; t <= StickSim.Fuse; t++)
        {
            foreach (var (sat, left) in lit) if (left == t - 1) StickSim.Crater(sat, undo);
            PlayerSim.Step(ref st, Script(t - 1, wait, dir), false, false);
            path[t] = st.Pos;
            Vector2 pc = st.Center;
            // In the arena: past its ends lie the dungeon's Guardians (bc1: four deaths at 26 s, the run 40-54 tiles out).
            if (pc.X < minX || pc.X > maxX) return false;
            if (immune > 0) immune--;
            var me = new Rectangle((int)st.Pos.X, (int)st.Pos.Y, PlayerSim.W, PlayerSim.H);
            foreach (var (sat, left) in lit)
                if (left == t && immune == 0 && new Rectangle((int)sat.X - 125, (int)sat.Y - 125, 250, 250).Intersects(Inflate(me, 8)))
                {
                    hurt += StickHurt;
                    immune = 40;
                }
            bool spin = hp.Spin;
            hp.StepHead(ref hPos, ref hVel, hSize, st.Pos, pc);
            if (immune == 0 && Inflate(me, 4).Intersects(new Rectangle((int)hPos.X, (int)hPos.Y, (int)hSize.X, (int)hSize.Y)))
            {
                hurt += HeadHurt;
                immune = 40;
            }
            for (int i = 0; i < hands.Count; i++)
            {
                var h = hands[i];
                h.part.StepHand(ref h.pos, ref h.vel, h.size, hPos, hSize, spin, st.Pos, pc);
                hands[i] = h;
                if (immune == 0 && Inflate(me, 4).Intersects(new Rectangle((int)h.pos.X, (int)h.pos.Y, (int)h.size.X, (int)h.size.Y)))
                {
                    hurt += HandHurt;
                    immune = 40;
                }
            }
        }
        body = new Rectangle((int)st.Pos.X, (int)st.Pos.Y, PlayerSim.W, PlayerSim.H);
        at = new Rectangle((int)hPos.X, (int)hPos.Y, (int)hSize.X, (int)hSize.Y);
        return true;
    }

    private static Rectangle Inflate(Rectangle r, int d) => new(r.X - d, r.Y - d, r.Width + 2 * d, r.Height + 2 * d);

    /// <summary>The pilot's own lit sticks as hazards near their blast: the 250 px box, a margin for the body.</summary>
    private void AddOwnSticks(Player p)
    {
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.type != ProjectileID.Dynamite || pr.owner != p.whoAmI) continue;
            if (seenSticks.Add(pr.identity))
            {
                // The nearest prediction to where it starts its flight (a planned throw that did not go out leaves one).
                // The throw of this game tick (or the 2 before): a planned throw that did not go out is dropped.
                while (tracks.Count > 0 && tracks.Peek().at + 2 < Main.GameUpdateCount) { tracks.Dequeue(); if (predicted.Count > 0) predicted.Dequeue(); }
                if (tracks.Count > 0)
                {
                    restAt[pr.identity] = predicted.Dequeue();
                    if (throwFrom.Count > 0)
                    {
                        var (o, ov, pc0, pv0) = throwFrom.Dequeue();
                        JoustLog.Line($"throwcheck: planned from {o / 16f} v {ov}; stick seen at {pr.Center / 16f} v {pr.velocity} ai0 {pr.ai[0]} left {pr.timeLeft}; before its update {(pr.Center - pr.velocity) / 16f}; pilot then {pc0 / 16f} v {pv0}, now {p.Center / 16f} dir {p.direction}");
                    }
                    var (tr, vx, _) = tracks.Dequeue();
                    trackOf[pr.identity] = (tr, vx, pr.timeLeft);
                }
                JoustLog.Line($"skeletron blast: stick out at t {Main.GameUpdateCount}, timeLeft {pr.timeLeft}, from {pr.Center / 16f}");
            }
            // Validation: actual against predicted, at fixed points of the flight.
            if (trackOf.TryGetValue(pr.identity, out var tk))
            {
                int age = tk.left0 - pr.timeLeft + 1;
                if (age is 10 or 30 or 60 or 120 or 200 or 290 && age < tk.tr.Length && tk.tr[age] != Vector2.Zero)
                    JoustLog.Line($"stickcheck id {pr.identity} age {age} vx0 {tk.vx:F1} off {(pr.Center - tk.tr[age]).Length() / 16f:F2} tiles ({(pr.Center - tk.tr[age]) / 16f})");
                // Where it first leaves the prediction by a quarter tile: actual position and velocity against it.
                if (age > 0 && age < tk.tr.Length && !diverged.Contains(pr.identity) && (pr.Center - tk.tr[age]).Length() > 4f)
                {
                    diverged.Add(pr.identity);
                    Vector2 pv = age > 1 ? tk.tr[age] - tk.tr[age - 1] : Vector2.Zero;
                    Point tl = (pr.Bottom / 16f).ToPoint();
                    JoustLog.Line($"stickdiverge id {pr.identity} age {age} actual {pr.Center / 16f} v {pr.velocity} predicted {tk.tr[age] / 16f} v {pv}; tile under {Main.tile[tl.X, tl.Y].HasTile}/{Main.tile[tl.X, tl.Y].TileType} slope {Main.tile[tl.X, tl.Y].Slope} half {Main.tile[tl.X, tl.Y].IsHalfBlock}; wet {pr.wet}; lit {Main.projectile.Count(q => q.active && q.type == ProjectileID.Dynamite)}");
                }
            }
            if (pr.timeLeft == 3)
            {
                blasts++;
                NPC h = Main.npc.FirstOrDefault(n => n.active && n.type == NPCID.SkeletronHead);
                bool hit = h != null && h.Hitbox.Intersects(new Rectangle((int)pr.Center.X - 125, (int)pr.Center.Y - 125, 250, 250));
                if (hit) hits++;
                string off = restAt.TryGetValue(pr.identity, out Vector2 want) ? $" (predicted {want / 16f}, off {(pr.Center - want) / 16f})" : "";
                JoustLog.Line($"skeletron blast: at {pr.Center / 16f}{off} {(hit ? "HIT" : "miss")} {hits}/{blasts}, head {(h == null ? "-" : $"{(h.Center - pr.Center) / 16f}")} tiles from the stick, pilot {(p.Center - pr.Center) / 16f}, head life {h?.life}");
            }
            // From 1.5 s before: a script broken by a knock leaves its sticks lit, and the plan's own goal walked the
            // pilot back into one (sh2: two of four deaths, 97 -> 0 and 2.6 tiles from the stick).
            if (pr.timeLeft < 90) Planner.AddProjectile(pr, 150f);
        }
    }

    private static int Slot(Player p, int type)
    {
        for (int i = 0; i < 58; i++)
            if (p.inventory[i].type == type && p.inventory[i].stack > 0) return i;
        return -1;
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
