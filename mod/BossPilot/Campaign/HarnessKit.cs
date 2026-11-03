using System.Linq;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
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
        // "wr": the WR's hell kit (docs/kb/wr_runs/hell_house/reference.md: 116 Grenades, 14 Bombs, 194 Throwing Knives)
        // and the house's pieces as if crafted on the surface (route flag hell_kit_surface: nothing crafted in hell).
        // A full bag (hrk: the hell trip's ore and junk) takes none of it: room made first, as a mid-segment pickup would.
        if (armor.Contains("wr") && Bag.FreeSlots(p) < 9) Bag.MakeRoom(p, 9);
        if (armor.Contains("wr"))
            foreach ((int item, int n) in new[] { (ItemID.Grenade, 116), (ItemID.Bomb, 14), (ItemID.ThrowingKnife, 194), (ItemID.DirtWall, 32),
                (ItemID.WorkBench, 1), (ItemID.WoodenChair, 1), (ItemID.WoodenDoor, 2), (ItemID.Torch, 1), (ItemID.Bed, 1) })
            {
                int have = p.inventory.Where(it => it.type == item).Sum(it => it.stack);
                for (int i = 10; i < 50 && have < n; i++)
                    if (p.inventory[i].IsAir)
                    {
                        p.inventory[i].SetDefaults(item);
                        p.inventory[i].stack = n - have;
                        have = n;
                    }
            }
        // "god": no damage from anything for the rest of the run (HarnessGod), to measure what a step needs besides
        // survival (the w_row bench: does an unkillable pilot finish the row?).
        HarnessGod.On = armor.Contains("god");
        // "lava": the Obsidian Skin buff held for the rest of the run (HarnessLava), to measure what lava immunity buys a
        // step (hl_house: every lava entry a death, the guard's fixes no measurable change) before the route carries one.
        HarnessLava.On = armor.Contains("lava");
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
        // "shield": a Cobalt Shield worn (knockback immunity, +1 defense: the dungeon loot run's prize), to measure what it
        // buys in hell before the route carries one; in the first free accessory slot, else the last.
        if (armor.Contains("shield") && !p.armor.Take(10).Any(a => a.type == ItemID.CobaltShield))
        {
            int slot = Enumerable.Range(3, 5).FirstOrDefault(i => p.armor[i].IsAir, 7);
            p.armor[slot].SetDefaults(ItemID.CobaltShield);
        }
        // "fury": a Molten Fury in the bow slot (the best arrow weapon a pre-Wall route could plausibly make, from
        // hellstone), after the armor so "ore" still reads the route's own bow.
        if (armor.Contains("fury")) p.inventory[Kit.BowSlot].SetDefaults(ItemID.MoltenFury);
        p.statLife = p.statLifeMax;
        int knives = p.inventory.Where(it => it.type == ItemID.ThrowingKnife).Sum(it => it.stack), grenades = p.inventory.Where(it => it.type == ItemID.Grenade).Sum(it => it.stack);
        note = $"knives {knives}, grenades {grenades}, {(p.armor.Take(10).Any(a => a.type == ItemID.CobaltShield) ? "Cobalt Shield worn, " : "")}{(HarnessGod.On ? "GOD MODE (harness), " : "")}{(HarnessLava.On ? "OBSIDIAN SKIN (harness), " : "")}life {p.statLifeMax}, bow {p.inventory[Kit.BowSlot].Name}, armor {p.armor[0].Name}/{p.armor[1].Name}/{p.armor[2].Name}";
        Nav.Log?.Invoke("harness kit: " + note);
    }

    public override void Control(Player p)
    {
        // A tick for the game to recompute statLifeMax2 and defense, then full life again.
        if (++Tick < 3) return;
        p.statLife = p.statLifeMax2;
        Result = "success";
    }

    public override object Detail => new { note, life, armor };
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

/// <summary>Harness only: every hit dodged while <see cref="On"/> (harness_kit target "god").</summary>
public sealed class HarnessGod : ModPlayer
{
    public static bool On;

    public override bool FreeDodge(Player.HurtInfo info) => On;
}

/// <summary>Harness only: the Obsidian Skin buff kept on while <see cref="On"/> (harness_kit target "lava").</summary>
public sealed class HarnessLava : ModPlayer
{
    public static bool On;

    public override void PostUpdateBuffs()
    {
        if (On && Player.FindBuffIndex(BuffID.ObsidianSkin) < 0) Player.AddBuff(BuffID.ObsidianSkin, 60 * 60 * 10);
    }
}

/// <summary>
/// Harness only: route type "dungeon_census" lists the dungeon's chests (inside dungeon walls: position, rows under the
/// entrance, style: gold, locked gold, shadow..., the items), the Bound Mechanic and the Golden Keys held, in Detail and the
/// log (the WR's dungeon run opens 5 gold chests with 3 keys: docs/kb/wr_runs/dungeon_loot/reference.md).
/// </summary>
internal sealed class DungeonCensusTask : Step
{
    private object detail;

    public override void Start(Player p) { }

    public override void Control(Player p)
    {
        var chests = new System.Collections.Generic.List<object>();
        int locked = 0, open = 0;
        foreach (Chest c in Main.chest)
        {
            if (c == null || !WorldGen.InWorld(c.x, c.y, 2) || !Main.wallDungeon[Main.tile[c.x, c.y].WallType]) continue;
            Tile t = Main.tile[c.x, c.y];
            string style = t.TileType == TileID.Containers ? (t.TileFrameX / 36) switch
            {
                1 => "gold", 2 => "locked gold", 3 => "shadow", 4 => "locked shadow", int k => $"style {k}",
            } : $"{TileID.Search.GetName(t.TileType)} {t.TileFrameX / 36}";
            if (style == "locked gold") locked++;
            else if (style == "gold") open++;
            var items = c.item.Where(it => it != null && !it.IsAir).Select(it => $"{it.Name} x{it.stack}").ToArray();
            chests.Add(new { x = c.x, y = c.y, below = c.y - Main.dungeonY, across = c.x - Main.dungeonX, style, items });
            Nav.Log?.Invoke($"dungeon chest {c.x},{c.y} ({c.x - Main.dungeonX:+0;-0},{c.y - Main.dungeonY:+0;-0}) {style}: {string.Join(", ", items)}");
        }
        NPC mech = Main.npc.FirstOrDefault(n => n.active && n.type == NPCID.BoundMechanic);
        int keys = p.inventory.Where(it => it.type == ItemID.GoldenKey).Sum(it => it.stack);
        detail = new { dungeon = new[] { Main.dungeonX, Main.dungeonY }, surface = (int)Main.worldSurface, keys, mechanic = mech == null ? null : new[] { (int)(mech.Center.X / 16), (int)(mech.Center.Y / 16) }, locked, open, chests };
        Nav.Log?.Invoke($"dungeon census: entrance {Main.dungeonX},{Main.dungeonY}, {open} gold, {locked} locked gold, keys {keys}, mechanic {(mech == null ? "none" : $"{(int)(mech.Center.X / 16)},{(int)(mech.Center.Y / 16)}")}");
        Result = "success";
    }

    public override object Detail => detail;
}
