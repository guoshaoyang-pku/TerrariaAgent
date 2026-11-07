using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// The player's own inventory, handled the way the inventory UI does: items are only moved between slots
/// (drag and drop, equip swaps, trash), never created or changed. Keeps the fixed slot layout the
/// navigator and combat layer read (<see cref="Kit"/>): best pickaxe, dirt, platforms, torches, mirror,
/// healing potion, best melee weapon, best bow, arrows in the ammo slots; slot 9 is the work slot for
/// whatever is being placed or used.
/// </summary>
internal static class Bag
{
    public const int WorkSlot = 9, AxeSlot = 10;

    public static int Id(string name) =>
        ItemID.Search.TryGetId(name, out int id) ? id : throw new ArgumentException($"unknown item {name}");

    public static string Name(int type) => ItemID.Search.TryGetName(type, out string n) ? n : type.ToString();

    public static int Count(Player p, int type) => Kit.Count(p, type);

    /// <summary>Held or worn (armor and accessory slots too): for "already have it" checks, not for crafting.</summary>
    public static int Owned(Player p, int type)
    {
        int n = Count(p, type);
        for (int i = 0; i < p.armor.Length; i++)
            if (p.armor[i].type == type) n += p.armor[i].stack;
        return n;
    }

    public static Dictionary<int, int> Counts(Player p)
    {
        var d = new Dictionary<int, int>();
        for (int i = 0; i < 58; i++)
        {
            Item it = p.inventory[i];
            if (!it.IsAir) d[it.type] = d.GetValueOrDefault(it.type) + it.stack;
        }
        return d;
    }

    public static int Find(Player p, Func<Item, bool> f)
    {
        for (int i = 0; i < 58; i++)
            if (!p.inventory[i].IsAir && f(p.inventory[i])) return i;
        return -1;
    }

    public static int FreeSlots(Player p)
    {
        int n = 0;
        for (int i = 0; i < 50; i++)
            if (p.inventory[i].IsAir) n++;
        return n;
    }

    public static void Swap(Player p, int a, int b)
    {
        if (a == b) return;
        (p.inventory[a], p.inventory[b]) = (p.inventory[b], p.inventory[a]);
    }

    /// <summary>Moves the stack in slot `from` into the hotbar work slot and selects it; returns the slot.</summary>
    public static int Hold(Player p, int from)
    {
        if (from < 0) return -1;
        if (from > 9)
        {
            Swap(p, from, WorkSlot);
            from = WorkSlot;
        }
        p.selectedItem = from;
        return from;
    }

    // ---------------------------------------------------------------- layout

    private static float MeleeScore(Item it) =>
        it.damage <= 0 || it.useAmmo > 0 || it.pick > 0 || it.axe > 0 || it.hammer > 0 || it.shoot > 0 && it.useStyle != ItemUseStyleID.Swing && it.useStyle != ItemUseStyleID.Rapier
            || !it.CountsAsClass(DamageClass.Melee) ? -1f
            : it.damage * 60f / Math.Max(1, it.useAnimation) * (1f + it.scale * 0.3f);

    private static float BowScore(Player p, Item it)
    {
        // Guns count in boss fights only: the walks between shoot arrows (found and cheap; bullets are bought). While
        // the lunar pillars stand, everywhere: their enemies are the walks' danger too.
        bool gun = it.useAmmo == AmmoID.Bullet && (BossAmmo || NPC.LunarApocalypseIsUp);
        // Throwing Knives/Shuriken from the opening's chests (12 a throw, no ammo) on the walks: a Wooden Sword's 4 a
        // swing on a Zombie lost every night trade at 100 life (wrn5_s34/s55: 6 deaths, 0 shots, 169 knives held).
        // A short stack (one Rotten Egg) loses to the bow: it is thrown away in a second.
        if (Combat.Thrown(it)) return BossAmmo ? -1f : it.damage * 60f / Math.Max(1, it.useTime) * Math.Min(1f, it.stack / 20f);
        if (it.damage <= 0 || it.useAmmo != AmmoID.Arrow && !gun || !it.CountsAsClass(DamageClass.Ranged)) return -1f;
        Item ammo = p.ChooseAmmo(it);
        if (ammo == null) return 0.01f * it.damage;
        // Shots a use (Player.ItemCheck_Shoot): the Daedalus Stormbow drops 3-4 arrows (type 3029), the Chlorophyte
        // Shotbow fires 2-3 (1229), the Tactical Shotgun 6 pellets (679), the Shotgun 4-5 (534).
        float shots = it.type switch
        {
            ItemID.DaedalusStormbow => 3.3f,
            ItemID.ChlorophyteShotbow => 2.33f,
            ItemID.TacticalShotgun => 6f,
            ItemID.Shotgun => 4.5f,
            _ => 1f,
        };
        return (it.damage + ammo.damage) * 60f / Math.Max(1, it.useTime) * shots;
    }

    /// <summary>A boss fight is on: the best arrows go first.</summary>
    public static bool BossAmmo;

    /// <summary>Puts the best tools and weapons into the kit slots (call when no item is in use).</summary>
    public static void Organize(Player p)
    {
        if (p.itemAnimation > 0 || p.itemTime > 0 || Main.mouseItem.stack > 0) return;
        Place(p, Kit.PickSlot, it => it.pick > 0 ? it.pick * 100 - it.useTime : -1);
        Place(p, Kit.BlockSlot, BlockScore);
        Place(p, Kit.PlatformSlot, it => it.type == ItemID.WoodPlatform ? it.stack : -1);
        Place(p, Kit.TorchSlot, it => it.type == ItemID.Torch ? it.stack : -1);
        Place(p, Kit.MirrorSlot, it => it.type is ItemID.MagicMirror or ItemID.IceMirror ? 1 : -1);
        Place(p, Kit.PotionSlot, it => it.healLife > 0 && it.potion ? it.healLife * 1000 + it.stack : -1);
        Place(p, Kit.WeaponSlot, it => MeleeScore(it));
        Place(p, Kit.BowSlot, it => BowScore(p, it));
        Place(p, AxeSlot, it => it.axe > 0 && it.pick == 0 ? it.axe * 100 - it.useTime : -1);
        SortArrows(p);
    }

    /// <summary>
    /// The arrows' order in the ammo slots, also mid-shot (ammo is taken when a shot fires): a boss fight
    /// begins with the bow still drawn from the walk there, and Organize waits for it to rest (cu9: four
    /// Cultist fights shot Wooden Arrows with 3545 Chlorophyte ones in the bag).
    /// </summary>
    public static void SortArrows(Player p)
    {
        if (Main.mouseItem.stack > 0) return;
        // Arrows into the ammo slots (ChooseAmmo reads those first): in a boss fight the best first (Chlorophyte
        // ahead of its damage: they home and bounce; harness Golem 3/4 against Holy's 1/4), else the cheapest
        // but homing ones last (the good ones are kept for the boss; cu3: Chlorophyte arrows shot at the
        // Cultist's devotees all turned off to Wraiths and Possessed Armor).
        // All the stacks, the ones already in the ammo slots too (only the bag's used to be sorted, so the
        // Wooden Arrows put first for the walk stayed first in the fight).
        var arrows = Enumerable.Range(0, 58).Where(i => p.inventory[i].ammo == AmmoID.Arrow && !p.inventory[i].IsAir)
            .OrderByDescending(i => BossAmmo ? p.inventory[i].damage + (p.inventory[i].type == ItemID.ChlorophyteArrow ? 100 : 0)
                // Flaming Arrows first on the walks too: torch and gel the route holds anyway, 7 a hit + burning against
                // the Wooden Arrow's 5 (cavern Skeletons on the hellevator, 8 defense).
                : p.inventory[i].type == ItemID.FlamingArrow ? 1e6f : -p.inventory[i].value - (p.inventory[i].type == ItemID.ChlorophyteArrow ? 100000 : 0))
            .Select(i => p.inventory[i]).ToList();
        int slot = Kit.AmmoSlot;
        foreach (Item it in arrows)
        {
            if (slot >= 58) break;
            int i = Array.IndexOf(p.inventory, it);
            if (i != slot) Swap(p, i, slot);
            slot++;
        }
    }

    /// <summary>
    /// Mid-segment: the ranged slot emptied (the last knife thrown) or taken by a pickup (dirt fell into the free slot):
    /// the bow back in it. f6_s55: the bow stayed in the bag through the whole hellevator, the Skeleton fought by sword.
    /// </summary>
    public static void RefillWeapons(Player p)
    {
        if (p.itemAnimation > 0 || p.itemTime > 0 || Main.mouseItem.stack > 0 || BowScore(p, p.inventory[Kit.BowSlot]) > 0.5f) return;
        Place(p, Kit.BowSlot, it => BowScore(p, it));
    }

    /// <summary>Building blocks for the navigator's pillars and bridges: dirt first, then stone, then the biggest stack.</summary>
    // Stone before dirt: the dynamite Wall of Flesh's row is laid with dirt (~300 blocks), and the navigator's bridges
    // and pillars on the way down spent it (wrn13); the hellevator brings 900-2900 stone.
    private static float BlockScore(Item it) =>
        !Kit.IsBuildBlock(it) ? -1 : (it.type == ItemID.StoneBlock ? 2e6f : it.type == ItemID.DirtBlock ? 1e6f : 0f) + it.stack;

    /// <summary>All building blocks held (any type <see cref="Kit.IsBuildBlock"/> accepts).</summary>
    public static int BuildBlocks(Player p)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (Kit.IsBuildBlock(p.inventory[i])) n += p.inventory[i].stack;
        return n;
    }

    /// <summary>Slot of a building block to place by hand: dirt first, else stone or another plain block; -1 if none.</summary>
    public static int FindBlock(Player p)
    {
        int slot = Find(p, it => it.type == ItemID.DirtBlock);
        return slot >= 0 ? slot : Find(p, Kit.IsBuildBlock);
    }

    /// <summary>Refills an emptied block slot from the other block stacks (mid-segment; between uses only).</summary>
    public static void RefillBlocks(Player p)
    {
        if (Kit.Blocks(p) > 0 || p.itemAnimation > 0 || Main.mouseItem.stack > 0) return;
        Place(p, Kit.BlockSlot, BlockScore);
    }

    /// <summary>Moves the highest-scoring item (score >= 0) into `slot` unless the slot already holds the best.</summary>
    private static void Place(Player p, int slot, Func<Item, float> score)
    {
        int best = -1;
        float bestScore = -1f;
        for (int i = 0; i < 54; i++)
        {
            Item it = p.inventory[i];
            if (it.IsAir) continue;
            float s = score(it);
            if (s >= 0f && (s > bestScore || s == bestScore && i == slot))
            {
                bestScore = s;
                best = i;
            }
        }
        if (best >= 0 && best != slot && !(bestScore == score(p.inventory[slot]) && !p.inventory[slot].IsAir)) Swap(p, best, slot);
    }

    // ---------------------------------------------------------------- equipment

    /// <summary>
    /// Wears the best armor piece per slot and fills the accessory slots with accessories carried, like
    /// right-click equipping (the old piece goes back into the inventory slot). Returns what was equipped.
    /// </summary>
    public static List<string> Equip(Player p)
    {
        var done = new List<string>();
        // A full set whose bonus a ranged fight wants beats the best defense per slot.
        int[] set = Sets.FirstOrDefault(s => s.All(t => Owned(p, t) > 0));
        for (int part = 0; set != null && part < 3; part++)
        {
            if (p.armor[part].type == set[part]) continue;
            int i = Array.FindIndex(p.inventory, 0, 50, it => it.type == set[part]);
            if (i < 0) continue;
            done.Add(Name(set[part]));
            (p.armor[part], p.inventory[i]) = (p.inventory[i], p.armor[part]);
        }
        for (int part = 0; set == null && part < 3; part++)
        {
            int best = -1, bestDef = p.armor[part].IsAir ? -1 : p.armor[part].defense;
            for (int i = 0; i < 50; i++)
            {
                Item it = p.inventory[i];
                bool fits = part == 0 ? it.headSlot >= 0 : part == 1 ? it.bodySlot >= 0 : it.legSlot >= 0;
                if (!it.IsAir && fits && !it.vanity && it.defense > bestDef)
                {
                    best = i;
                    bestDef = it.defense;
                }
            }
            if (best < 0) continue;
            done.Add(Name(p.inventory[best].type));
            (p.armor[part], p.inventory[best]) = (p.inventory[best], p.armor[part]);
        }
        // armor[3..7] always; [8] with the Demon Heart in Expert/Master; [9] in Master (Player.IsItemSlotUnlockedAndUsable).
        int[] slots = Enumerable.Range(3, 7).Where(p.IsItemSlotUnlockedAndUsable).ToArray();
        // Off again: gear the navigator's model does not know (it plans to drop into water that water
        // walking boots stand the pilot on, forever).
        foreach (int a in slots)
        {
            if (!Unmodeled(p.armor[a])) continue;
            int free = Enumerable.Range(10, 40).FirstOrDefault(i => p.inventory[i].IsAir, -1);
            if (free < 0) continue;
            done.Add("off: " + Name(p.armor[a].type));
            (p.inventory[free], p.armor[a]) = (p.armor[a], p.inventory[free]);
        }
        for (int i = 0; i < 50; i++)
        {
            Item it = p.inventory[i];
            if (it.IsAir || !it.accessory || it.vanity || Unmodeled(it)) continue;
            bool worn = false;
            foreach (int a in slots)
                worn |= p.armor[a].type == it.type || it.wingSlot > 0 && p.armor[a].wingSlot > 0;
            if (worn) continue;
            // An empty slot, else the least useful one worn when this is worth more (the Shark Tooth Necklace in
            // the bag, a Depth Meter or a Blindfold worn).
            int slot = slots.FirstOrDefault(a => p.armor[a].IsAir, -1);
            if (slot < 0)
            {
                int worst = slots.Where(a => p.armor[a].wingSlot <= 0).OrderBy(a => AccessoryValue(p.armor[a])).FirstOrDefault(-1);
                if (worst >= 0 && AccessoryValue(p.armor[worst]) < AccessoryValue(it)) slot = worst;
            }
            if (slot < 0) continue;
            done.Add(Name(it.type));
            (p.armor[slot], p.inventory[i]) = (p.inventory[i], p.armor[slot]);
        }
        return done;
    }

    /// <summary>
    /// Wings go on for a boss fight only (the navigator's model has no flight; the boss plans' has): in
    /// place of the least useful accessory worn, which goes to the wings' inventory slot until the next
    /// segment's <see cref="Equip"/> swaps them back. Returns the wings' name, or null.
    /// </summary>
    public static string WearWings(Player p)
    {
        int[] slots = Enumerable.Range(3, 7).Where(p.IsItemSlotUnlockedAndUsable).ToArray();
        if (slots.Any(a => p.armor[a].wingSlot > 0)) return null;
        int w = -1;
        for (int i = 0; i < 50; i++)
            if (!p.inventory[i].IsAir && p.inventory[i].wingSlot > 0 && (w < 0 || p.inventory[i].rare > p.inventory[w].rare)) w = i;
        if (w < 0) return null;
        int slot = slots.FirstOrDefault(a => p.armor[a].IsAir, -1);
        if (slot < 0) slot = slots.OrderBy(a => AccessoryValue(p.armor[a])).First();
        (p.armor[slot], p.inventory[w]) = (p.inventory[w], p.armor[slot]);
        return Name(p.armor[slot].type);
    }

    /// <summary>
    /// Armor sets (head, body, legs) worn whole, the first owned one: Hallowed (ranged helmet; 34 defense,
    /// a dodge after a hit) once the mech bars make it, else Palladium (heals after every hit landed).
    /// </summary>
    private static readonly int[][] Sets =
    [
        [ItemID.ChlorophyteHelmet, ItemID.ChlorophytePlateMail, ItemID.ChlorophyteGreaves],
        [ItemID.HallowedHelmet, ItemID.HallowedPlateMail, ItemID.HallowedGreaves],
        [ItemID.PalladiumHelmet, ItemID.PalladiumBreastplate, ItemID.PalladiumLeggings],
    ];

    /// <summary>Information gadgets and melee-only effects are worth nothing in a ranged fight.</summary>
    private static int AccessoryValue(Item it) => it.type is ItemID.DepthMeter or ItemID.Compass or ItemID.CordageGuide
        or ItemID.CopperWatch or ItemID.TinWatch or ItemID.SilverWatch or ItemID.TungstenWatch or ItemID.GoldWatch
        or ItemID.PlatinumWatch or ItemID.MetalDetector or ItemID.Radar or ItemID.FishermansGuide or ItemID.WeatherRadio
        or ItemID.Sextant or ItemID.LifeformAnalyzer or ItemID.DPSMeter or ItemID.Stopwatch or ItemID.TallyCounter
        or ItemID.MagmaStone ? 0
        // A ranged boss pilot: damage first, then running speed (every plan dodges on foot; the harness kits
        // all wear boots, the campaign's stayed in the bag behind a Titan Glove and a Lucky Coin), the potion
        // cooldown, then armor penetration and longer immunity; the necklace worn least goes for the wings.
        // Debuff immunities nobody inflicts last.
        : it.type is ItemID.MagicQuiver or ItemID.RangerEmblem or ItemID.AvengerEmblem or ItemID.DestroyerEmblem ? 20
        : it.type is ItemID.HermesBoots or ItemID.FlurryBoots or ItemID.SailfishBoots or ItemID.SandBoots or ItemID.SpectreBoots
            or ItemID.LightningBoots or ItemID.FrostsparkBoots or ItemID.AmphibianBoots or ItemID.TerrasparkBoots ? 18
        : it.type is ItemID.PhilosophersStone or ItemID.CharmofMyths ? 16
        : it.type is ItemID.CrossNecklace or ItemID.StarVeil ? 15
        : it.type is ItemID.SharkToothNecklace ? 14
        : it.type is ItemID.Blindfold or ItemID.Megaphone or ItemID.Vitamins or ItemID.ArmorPolish or ItemID.Bezoar
            or ItemID.AdhesiveBandage or ItemID.FastClock or ItemID.TrifoldMap or ItemID.Nazar ? 1
        : it.rare + 1 + it.defense;

    /// <summary>
    /// Accessories outside the navigator's kinematic model: wall climbing (its rollouts would not match the
    /// body), water/lava walking (the pilot stands on liquid the planner means to drop into) and wings
    /// (a held jump turns into flight).
    /// </summary>
    private static bool Unmodeled(Item it) => it.wingSlot > 0 || it.type is ItemID.ShoeSpikes or ItemID.ClimbingClaws or ItemID.TigerClimbingGear
        or ItemID.WaterWalkingBoots or ItemID.ObsidianWaterWalkingBoots or ItemID.LavaWaders or ItemID.MasterNinjaGear
        // The Inner Tube floats the pilot on water the planner means to swim down through (jd1_s3: 150 s on a jungle pond).
        or ItemID.FloatingTube
        // Wearable since 1.4.4 but summons, not gear: equipping one takes it out of the bag.
        or ItemID.GuideVoodooDoll or ItemID.ClothierVoodooDoll;

    // ---------------------------------------------------------------- space

    /// <summary>Items the route names (crafted, hunted, held) and their recipes' ingredients: never trashed.</summary>
    public static readonly HashSet<int> RouteItems = [];

    /// <summary>Fills <see cref="RouteItems"/> from item names and the ingredients of their recipes (sub-recipes too).</summary>
    public static void NoteRouteItems(IEnumerable<string> names)
    {
        var todo = new Queue<(int type, int depth)>();
        foreach (string n in names)
            if (n != null && ItemID.Search.TryGetId(n, out int id)) todo.Enqueue((id, 0));
        while (todo.Count > 0)
        {
            (int type, int depth) = todo.Dequeue();
            if (!RouteItems.Add(type) || depth >= 3) continue;
            foreach (Recipe r in CraftPlan.RecipesFor(type))
                foreach (Item req in r.requiredItem)
                    if (req.type > 0) todo.Enqueue((req.type, depth + 1));
        }
    }

    /// <summary>
    /// Hardmode bag clutter (mfj: 50 slots full, the worm's iron bar stuck on the cursor): platforms other
    /// than the biggest stack, work benches but one, chairs and bookcases, potions that neither heal nor
    /// help a fight, bullets without a gun, spare accessories (wings and the worn ones excepted), armor
    /// once a full set is worn.
    /// </summary>
    private static bool HardmodeClutter(Player p, Item it)
    {
        if (it.createTile >= 0 && TileID.Sets.Platforms[it.createTile]) return it.type != Biggest(p, i => i.createTile >= 0 && TileID.Sets.Platforms[i.createTile]);
        if (it.createTile == TileID.WorkBenches) return it.type != Biggest(p, i => i.createTile == TileID.WorkBenches);
        if (it.createTile is TileID.Chairs or TileID.Bookcases) return true;
        if (it.buffType > 0 && it.consumable && it.healLife <= 0 && !BuffTask.Potions.Contains(it.type)) return true;
        if (it.ammo == AmmoID.Bullet && !p.inventory.Any(i => !i.IsAir && i.useAmmo == AmmoID.Bullet)) return true;
        if (it.accessory && !it.vanity && it.wingSlot <= 0) return AccessoryValue(it) == 0 || Owned(p, it.type) > 1;
        bool armor = (it.headSlot >= 0 || it.bodySlot >= 0 || it.legSlot >= 0) && !it.vanity;
        return armor && Sets.Any(set => Enumerable.Range(0, 3).All(k => p.armor[k].type == set[k])) && !Sets.Any(set => set.Contains(it.type));
    }

    /// <summary>The item type with the largest stack among those matching, or -1.</summary>
    private static int Biggest(Player p, Func<Item, bool> match)
    {
        int best = -1, n = 0;
        for (int i = 0; i < 50; i++)
            if (!p.inventory[i].IsAir && match(p.inventory[i]) && p.inventory[i].stack > n)
            {
                n = p.inventory[i].stack;
                best = p.inventory[i].type;
            }
        return best;
    }

    /// <summary>Items kept even when space runs low (route materials, tools, weapons, equipment).</summary>
    private static bool Keep(Player p, Item it)
    {
        if (RouteItems.Contains(it.type) || it.IsACoin || it.questItem || ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn[it.type]) return true;
        // The Guide's lava (f32: w_hell trashed the full bucket for room on 3 of the 5 runs w_guide lost, "no bucket at the pour").
        if (it.type is ItemID.LavaBucket or ItemID.EmptyBucket) return true;
        // The way home from hell without a bed (flag no_bed): g6, 2 of 3 "no recall item" runs had trashed theirs for room in hl_down or hl_house.
        if (it.type is ItemID.RecallPotion or ItemID.MagicMirror or ItemID.IceMirror) return true;
        // The hell house's pieces made on the surface (flag hell_kit_surface): worth almost nothing, so they were the first
        // stacks thrown out for room (f11_s47: the 32 Dirt Walls trashed on 9 of 10 runs, crafted again in hell).
        if (HellHouseTask.KitOnSurface && it.type is ItemID.DirtWall or ItemID.WorkBench or ItemID.WoodenChair or ItemID.WoodenDoor or ItemID.Bed or ItemID.Torch) return true;
        // Hardmode: pre-hardmode materials, situational potions (Battle Potions raise the spawn rate) and junk
        // accessories only when the route names them. (Every wood stays: arrows take the wood group.)
        if (Main.hardMode && HardmodeClutter(p, it)) return false;
        if (Main.hardMode && it.type is ItemID.DemoniteOre or ItemID.DemoniteBar or ItemID.CrimtaneOre or ItemID.CrimtaneBar
                or ItemID.ShadowScale or ItemID.TissueSample or ItemID.Shackle or ItemID.SummonerEmblem or ItemID.MeatGrinder
                or ItemID.BattlePotion or ItemID.WaterWalkingPotion or ItemID.SpelunkerPotion or ItemID.HunterPotion
                or ItemID.MiningPotion or ItemID.BuilderPotion or ItemID.PearlsandBlock)
            return false;
        // Crystals past the life cap, food (a minor buff), gear the pilot never puts on: room for the route.
        if (it.type == ItemID.LifeCrystal) return p.statLifeMax < 400;
        // Wings are worn only for fights (Unmodeled) but are kept; so are souls and the other hardmode
        // materials a later recipe needs (wings, mech summons, keys) once their own segment is behind.
        if (it.wingSlot > 0 || it.type is ItemID.SoulofNight or ItemID.SoulofLight or ItemID.SoulofFlight or ItemID.SoulofMight
            or ItemID.SoulofSight or ItemID.SoulofFright or ItemID.Feather or ItemID.PixieDust or ItemID.UnicornHorn
            or ItemID.CrystalShard or ItemID.CursedFlame or ItemID.Ichor or ItemID.HallowedBar or ItemID.RottenChunk
            or ItemID.Vertebrae or ItemID.Bone or ItemID.MechanicalWorm or ItemID.MechanicalEye or ItemID.MechanicalSkull
            or ItemID.Daybloom or ItemID.DaybloomSeeds
            // Progression past Plantera (pl4c: the Temple Key went in the trash while looting).
            or ItemID.TempleKey or ItemID.LihzahrdPowerCell or ItemID.BeetleHusk or ItemID.TruffleWorm
            or ItemID.CelestialSigil or ItemID.FragmentSolar or ItemID.FragmentVortex or ItemID.FragmentNebula
            or ItemID.FragmentStardust or ItemID.LunarBar or ItemID.ChlorophyteOre or ItemID.ChlorophyteBar)
            return true;
        if (ItemID.Sets.IsFood[it.type] || Unmodeled(it)) return false;
        if (it.type is ItemID.Wood or ItemID.Gel or ItemID.Lens or ItemID.LifeCrystal or ItemID.FallenStar or ItemID.StoneBlock or ItemID.DirtBlock
            or ItemID.Torch or ItemID.WoodPlatform or ItemID.Rope or ItemID.Mushroom or ItemID.SuspiciousLookingEye) return true;
        // Platforms of any kind: runways and landings get repaired with them. Any wood (arrows, benches take
        // the wood group); the Guide Voodoo Doll (the wall's summons: hunted, then thrown a few steps later).
        if (it.createTile >= 0 && TileID.Sets.Platforms[it.createTile]) return true;
        if (it.type == ItemID.GuideVoodooDoll || RecipeGroup.recipeGroups.TryGetValue(RecipeGroupID.Wood, out RecipeGroup wood) && wood.ContainsItem(it.type)) return true;
        // Ores and bars a later tier still uses (copper/tin/silver/tungsten only when the route names them).
        if (it.type is ItemID.IronOre or ItemID.LeadOre or ItemID.GoldOre or ItemID.PlatinumOre or ItemID.DemoniteOre or ItemID.CrimtaneOre
            or ItemID.Meteorite or ItemID.Hellstone or ItemID.Obsidian or ItemID.CobaltOre or ItemID.PalladiumOre or ItemID.MythrilOre
            or ItemID.OrichalcumOre or ItemID.AdamantiteOre or ItemID.TitaniumOre
            or ItemID.IronBar or ItemID.LeadBar or ItemID.GoldBar or ItemID.PlatinumBar or ItemID.DemoniteBar or ItemID.CrimtaneBar
            or ItemID.HellstoneBar or ItemID.CobaltBar or ItemID.PalladiumBar or ItemID.MythrilBar or ItemID.OrichalcumBar
            or ItemID.ShadowScale or ItemID.TissueSample) return true;
        if (it.potion || it.healLife > 0 || it.buffType > 0 && it.consumable || it.ammo > 0) return true;
        // Equipment worth wearing, not vanity: one of each accessory; armor that beats the piece worn there.
        if (it.accessory && !it.vanity) return Owned(p, it.type) <= 1;
        if ((it.headSlot >= 0 || it.bodySlot >= 0 || it.legSlot >= 0) && !it.vanity)
        {
            if (Sets.Any(set => set.Contains(it.type))) return Owned(p, it.type) <= 1;
            int slot = it.headSlot >= 0 ? 0 : it.bodySlot >= 0 ? 1 : 2;
            return Owned(p, it.type) <= 1 && it.defense > p.armor[slot].defense;
        }
        // Tools and weapons: only the best of each kind (the kit slots hold those).
        if (it.pick > 0) return it.pick >= p.inventory[Kit.PickSlot].pick;
        if (it.axe > 0) return it.axe >= BestOf(p, i => i.axe);
        if (it.hammer > 0) return it.hammer >= BestOf(p, i => i.hammer);
        if (it.damage > 0)
        {
            float melee = MeleeScore(it), bow = BowScore(p, it);
            if (melee >= 0) return melee >= MeleeScore(p.inventory[Kit.WeaponSlot]);
            // Thrown stacks are kept beside the bow (the knives run out, the bow is the walks' weapon then).
            if (bow >= 0) return Combat.Thrown(it) || bow >= Enumerable.Range(0, 58).Max(i => Combat.Thrown(p.inventory[i]) ? -1f : BowScore(p, p.inventory[i]));
            // Guns kept (the route may buy bullets); magic and thrown weapons the pilot does not use.
            return it.useAmmo == AmmoID.Bullet;
        }
        // Furniture and stations a route can place (not seeds, saplings, banners, webs, statues).
        return it.createTile >= 0 && CraftPlan.IsStation(it.createTile);
    }

    private static int BestOf(Player p, Func<Item, int> f)
    {
        int best = 0;
        for (int i = 0; i < 58; i++) best = Math.Max(best, f(p.inventory[i]));
        return best;
    }

    /// <summary>Trashes the least useful stack (the trash slot keeps only the last one) while fewer than `free` slots are open.</summary>
    public static List<string> MakeRoom(Player p, int free = 3)
    {
        var trashed = new List<string>();
        while (FreeSlots(p) < free)
        {
            int worst = -1;
            for (int i = 0; i < 50; i++)
            {
                // The tool and weapon kit slots hold what Organize put there; the other kit slots only
                // what is worth keeping anyway (a banner left in the platform slot is not).
                if (i is Kit.PickSlot or Kit.WeaponSlot or Kit.BowSlot or AxeSlot) continue;
                Item it = p.inventory[i];
                if (it.IsAir || Keep(p, it) || it.favorited) continue;
                if (worst < 0 || it.value * it.stack < p.inventory[worst].value * p.inventory[worst].stack) worst = i;
            }
            if (worst < 0) break;
            trashed.Add($"{Name(p.inventory[worst].type)} x{p.inventory[worst].stack}");
            (p.trashItem, p.inventory[worst]) = (p.inventory[worst], new Item());
        }
        return trashed;
    }

    /// <summary>Puts the item on the cursor (after a craft) into the inventory the way the UI does.</summary>
    public static void StowMouseItem(Player p)
    {
        if (Main.mouseItem.IsAir) return;
        Main.mouseItem = p.GetItem(p.whoAmI, Main.mouseItem, GetItemSettings.InventoryUIToInventorySettings);
    }
}
