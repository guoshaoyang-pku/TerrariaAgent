using System.Linq;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Harness only (never the route; CheatAudit counts nothing here, it writes the player directly): route type
/// "harness_kit" sets max life to `count` (life crystals, then fruit past 400) at full life, and with target "ore" wears
/// the ore armor set matching the held bow's ore (Lead, Tungsten, else Iron), to measure the Skeletron fight's curve
/// from the route's pre-summon checkpoints (the WR eats ~10 crystals before Skeletron and fights at 320).
/// </summary>
internal sealed class HarnessKitTask(int life, string armor) : Step
{
    private string note;
    private readonly System.Collections.Generic.List<string> grants = [];

    public override void Start(Player p)
    {
        if (life > 0)
        {
            p.ConsumedLifeCrystals = System.Math.Clamp((life - 100) / 20, 0, 15);
            p.ConsumedLifeFruit = System.Math.Clamp((life - 400) / 5, 0, 20);
            p.statLifeMax = life;
            p.statLifeMax2 = life;
        }
        // "dyn<n>" in the target: n Dynamite into a free bag slot (the route's Demolitionist leg, for measurement).
        int di = armor.IndexOf("dyn");
        if (di >= 0 && int.TryParse(new string(armor[(di + 3)..].TakeWhile(char.IsDigit).ToArray()), out int sticks))
            for (int i = 10; i < 50; i++)
                if (p.inventory[i].IsAir)
                {
                    p.inventory[i].SetDefaults(ItemID.Dynamite);
                    p.inventory[i].stack = sticks;
                    break;
                }
        // "wr": the WR's inventory at his summon (48:12, docs/kb/wr_runs/skeletron_trace/setup.md): Grenade x94, Dynamite x40
        // (here also the ledge's makings: Wood Platform x60, Dirt Block x200), topped up to those counts; each grant logged.
        countsBefore = $"bricks {Explore.Kit.Count(p, ItemID.PinkBrick) + Explore.Kit.Count(p, ItemID.BlueBrick) + Explore.Kit.Count(p, ItemID.GreenBrick)}, dirt {Explore.Kit.Count(p, ItemID.DirtBlock)}, stone {Explore.Kit.Count(p, ItemID.StoneBlock)}, platforms {Explore.Kit.Count(p, ItemID.WoodPlatform)}, wood {Explore.Kit.Count(p, ItemID.Wood)}";
        if (armor.Contains("wr"))
            foreach ((int type, int want) in new[] { (ItemID.Grenade, 94), (ItemID.Dynamite, 40), (ItemID.WoodPlatform, 60), (ItemID.DirtBlock, 200) })
            {
                int have = Explore.Kit.Count(p, type);
                if (have >= want) continue;
                int slot = type == ItemID.WoodPlatform && p.inventory[Explore.Kit.PlatformSlot].IsAir ? Explore.Kit.PlatformSlot : -1;
                for (int i = 10; i < 50 && slot < 0; i++)
                    if (p.inventory[i].IsAir || p.inventory[i].type == type) slot = i;
                if (slot < 0) continue;
                int add = want - have;
                if (p.inventory[slot].type == type) p.inventory[slot].stack += add;
                else
                {
                    p.inventory[slot].SetDefaults(type);
                    p.inventory[slot].stack = add;
                }
                grants.Add($"{Lang.GetItemNameValue(type)} +{add}");
            }
        // The WR's way up to his parapet: a grappling hook (two grapples, 788.98 and 790.23).
        if (armor.Contains("wr") && p.miscEquips[4].IsAir)
        {
            p.miscEquips[4].SetDefaults(ItemID.GrapplingHook);
            grants.Add("Grappling Hook +1");
        }
        if (armor.Contains("ore"))
        {
            int bow = p.inventory[Kit.BowSlot].type;
            (int h, int b, int l) = bow switch
            {
                ItemID.LeadBow => (ItemID.LeadHelmet, ItemID.LeadChainmail, ItemID.LeadGreaves),
                ItemID.TungstenBow => (ItemID.TungstenHelmet, ItemID.TungstenChainmail, ItemID.TungstenGreaves),
                ItemID.SilverBow => (ItemID.SilverHelmet, ItemID.SilverChainmail, ItemID.SilverGreaves),
                ItemID.TinBow => (ItemID.TinHelmet, ItemID.TinChainmail, ItemID.TinGreaves),
                _ => (ItemID.IronHelmet, ItemID.IronChainmail, ItemID.IronGreaves),
            };
            p.armor[0].SetDefaults(h);
            p.armor[1].SetDefaults(b);
            p.armor[2].SetDefaults(l);
        }
        p.statLife = p.statLifeMax;
        // What the route carries toward a brick perch (dungeon brick is blast-proof before Skeletron; dirt is not).
        int bricks = Explore.Kit.Count(p, ItemID.PinkBrick) + Explore.Kit.Count(p, ItemID.BlueBrick) + Explore.Kit.Count(p, ItemID.GreenBrick);
        note = $"bricks {bricks}, dirt {Explore.Kit.Count(p, ItemID.DirtBlock)}, platforms {Explore.Kit.Count(p, ItemID.WoodPlatform)}, life {p.statLifeMax}, armor {p.armor[0].Name}/{p.armor[1].Name}/{p.armor[2].Name}, grants [{string.Join(", ", grants)}]";
        Nav.Log?.Invoke("harness kit: " + note);
    }

    public override void Control(Player p)
    {
        // A tick for the game to recompute statLifeMax2 and defense, then full life again.
        if (++Tick < 3) return;
        p.statLife = p.statLifeMax2;
        Result = "success";
    }

    public override object Detail => new { note, before = countsBefore, life, armor, grants };
    private string countsBefore;
}

/// <summary>
/// Harness only: route type "crystal_census" counts the world's Life Crystals (2x2 Heart tiles) by where a runner on the
/// WR route could plausibly meet them: the hellevator's shaft (within 40 columns of x, the route's crystal detour
/// radius there; x defaults to the spawn column), the underground jungle (jungle grass or mud within 3 tiles), the way
/// from spawn to the dungeon near the surface (within 50 rows under the surface line), and in all. Result in Detail.
/// </summary>
internal sealed class CrystalCensusTask(int shaftX) : Step
{
    private object detail;

    public override void Start(Player p) { }

    public override void Control(Player p)
    {
        int sx = shaftX > 0 ? shaftX : Main.spawnTileX, surface = (int)Main.worldSurface, hell = Main.maxTilesY - 200;
        int lo = System.Math.Min(Main.spawnTileX, Main.dungeonX) - 20, hi = System.Math.Max(Main.spawnTileX, Main.dungeonX) + 20;
        int total = 0, shaft = 0, jungle = 0, approach = 0, nearSpawn = 0;
        var list = new System.Collections.Generic.List<int[]>();
        for (int x = 20; x < Main.maxTilesX - 20; x++)
        for (int y = 20; y < Main.maxTilesY - 20; y++)
        {
            Tile t = Main.tile[x, y];
            if (!t.HasTile || t.TileType != TileID.Heart || t.TileFrameX % 36 != 0 || t.TileFrameY % 36 != 0) continue;
            total++;
            bool inShaft = System.Math.Abs(x - sx) <= 40 && y > surface && y < hell;
            bool inJungle = false;
            for (int i = x - 3; i <= x + 4 && !inJungle; i++)
            for (int j = y - 3; j <= y + 4 && !inJungle; j++)
                if (WorldGen.InWorld(i, j) && Main.tile[i, j].HasTile && Main.tile[i, j].TileType is TileID.JungleGrass or TileID.Mud) inJungle = true;
            inJungle &= y > surface && y < hell;
            bool onApproach = x >= lo && x <= hi && y <= surface + 50;
            bool spawnArea = System.Math.Abs(x - Main.spawnTileX) <= 150 && y < Main.rockLayer;
            if (inShaft) shaft++;
            if (inJungle) jungle++;
            if (onApproach) approach++;
            if (spawnArea) nearSpawn++;
            list.Add([x, y, inShaft ? 1 : 0, inJungle ? 1 : 0, onApproach ? 1 : 0]);
        }
        // Underground jungle chests (the route's jungle crawl visits these): their positions, for crystals near them.
        var chests = new System.Collections.Generic.List<int[]>();
        foreach (Chest c in Main.chest)
        {
            if (c == null || c.y <= surface || c.y >= hell) continue;
            int mud = 0;
            for (int i = c.x - 3; i <= c.x + 4; i++)
            for (int j = c.y - 3; j <= c.y + 4; j++)
                if (WorldGen.InWorld(i, j) && Main.tile[i, j].HasTile && Main.tile[i, j].TileType is TileID.JungleGrass or TileID.Mud) mud++;
            if (mud >= 4) chests.Add([c.x, c.y]);
        }
        detail = new { jungle_chests = chests, seed = Main.ActiveWorldFileData?.SeedText, size = $"{Main.maxTilesX}x{Main.maxTilesY}", spawn = new[] { Main.spawnTileX, Main.spawnTileY }, dungeon = new[] { Main.dungeonX, Main.dungeonY }, shaft_x = sx, surface, total, shaft, jungle, approach, near_spawn = nearSpawn, crystals = list };
        Nav.Log?.Invoke($"crystals: total {total}, shaft {shaft}, jungle {jungle}, dungeon approach {approach}, near spawn {nearSpawn}");
        Result = "success";
    }

    public override object Detail => detail;
}
