using BossPilot.Common;
using Terraria;
using Terraria.ID;

namespace BossPilot.Explore;

/// <summary>Grants the exploration kit into fixed slots the navigator relies on.</summary>
public static class Kit
{
    public const int PickSlot = 0, BlockSlot = 1, PlatformSlot = 2, TorchSlot = 3, RopeSlot = 4, MirrorSlot = 5,
        PotionSlot = 6, WeaponSlot = 7, TrackSlot = 8, AxeSlot = 9, HammerSlot = 10, UmbrellaSlot = 11, AmmoSlot = 54, DynamiteSlot = 12,
        // The campaign's bag (Campaign.Bag) keeps its bow in 8, its work slot in 9 and its axe in 10 (Bag.AxeSlot): campaign
        // steps never lay track or fly a cart, so these explore slots and the bag's do not meet.
        BowSlot = 8;

    public static void Grant(Player p, KitSpec k)
    {
        for (int i = 0; i < p.inventory.Length; i++) p.inventory[i].TurnToAir();
        for (int i = 0; i < p.armor.Length; i++) p.armor[i].TurnToAir();
        for (int i = 0; i < p.miscEquips.Length; i++) p.miscEquips[i].TurnToAir();

        Set(p.inventory, PickSlot, Id(k.Pickaxe, ItemID.CopperPickaxe), 1);
        Set(p.inventory, BlockSlot, ItemID.DirtBlock, k.Blocks);
        Set(p.inventory, PlatformSlot, ItemID.WoodPlatform, k.Platforms);
        Set(p.inventory, TorchSlot, ItemID.Torch, k.Torches);
        Set(p.inventory, RopeSlot, ItemID.Rope, k.Rope);
        if (k.Mirror) Set(p.inventory, MirrorSlot, ItemID.MagicMirror, 1);
        Set(p.inventory, PotionSlot, ItemID.LesserHealingPotion, k.Potions);
        if (!string.IsNullOrEmpty(k.Weapon)) Set(p.inventory, WeaponSlot, Id(k.Weapon, ItemID.CopperShortsword), 1);
        // Track and bow share slot 8 (TrackSlot, BowSlot): a track-laying kit goes without the bow, as master-mode's did.
        if (!string.IsNullOrEmpty(k.Bow) && k.Tracks == 0)
        {
            Set(p.inventory, BowSlot, Id(k.Bow, ItemID.WoodenBow), 1);
            Set(p.inventory, AmmoSlot, Id(k.Arrows, ItemID.WoodenArrow), k.ArrowCount);
        }
        // Minecart travel: track (Iron Bar + Wood at an anvil makes 50), an axe for trees on the
        // route, and the cart in the minecart slot (15 Iron Bars + 10 Wood, or the Merchant). The
        // track hook mounts miscEquips[2] and falls back to the free Wooden Minecart (10 px/tick,
        // 0.03 acceleration against the Minecart's 13 and 0.04) when that slot is empty.
        if (k.Tracks > 0) Set(p.inventory, TrackSlot, ItemID.MinecartTrack, k.Tracks);
        if (!string.IsNullOrEmpty(k.Axe)) Set(p.inventory, AxeSlot, Id(k.Axe, ItemID.CopperAxe), 1);
        if (k.Minecart) Set(p.miscEquips, 2, ItemID.Minecart, 1);
        // Flying minecart: a hammer turns a track end into a launch ramp; an Umbrella (surface chest
        // loot) held in flight caps the fall at 2 px/tick.
        if (!string.IsNullOrEmpty(k.Hammer)) Set(p.inventory, HammerSlot, Id(k.Hammer, ItemID.WoodenHammer), 1);
        if (k.Umbrella) Set(p.inventory, UmbrellaSlot, ItemID.Umbrella, 1);
        if (k.Dynamite > 0) Set(p.inventory, DynamiteSlot, ItemID.Dynamite, k.Dynamite);
        if (k.Doll) Set(p.inventory, 40, ItemID.GuideVoodooDoll, 1);
        if (k.House)
        {
            Set(p.inventory, 41, ItemID.Bed, 1);
            Set(p.inventory, 42, ItemID.WoodenDoor, 2);
            Set(p.inventory, 43, ItemID.WoodenChair, 1);
            Set(p.inventory, 44, ItemID.WorkBench, 1);
        }
        if (k.Boots) Set(p.armor, 3, ItemID.HermesBoots, 1);
        if (k.Cloud) Set(p.armor, 4, ItemID.CloudinaBottle, 1);
        if (k.Hook) Set(p.miscEquips, 4, ItemID.GrapplingHook, 1);
        LoadoutGiver.SetMaxStats(p, k.Life);
        if (k.Featherfall) p.AddBuff(BuffID.Featherfall, 60 * 60 * 30);
        if (k.ObsidianSkin) p.AddBuff(BuffID.ObsidianSkin, 60 * 60 * 30);
        p.selectedItem = PickSlot;
    }

    /// <summary>
    /// Plain building blocks the navigator may pillar and bridge with: solid, not a platform, not falling
    /// (sand, silt), not an ore. Explore kits hold dirt; a campaign also uses stone and the like.
    /// </summary>
    public static bool IsBuildBlock(Item it) =>
        !it.IsAir && it.createTile >= 0 && it.createWall < 0 && Main.tileSolid[it.createTile] && !Main.tileSolidTop[it.createTile]
        && !TileID.Sets.Falling[it.createTile] && !TileID.Sets.Ore[it.createTile] && !Main.tileFrameImportant[it.createTile];

    /// <summary>Blocks the navigator can place from BlockSlot.</summary>
    public static int Blocks(Player p) => IsBuildBlock(p.inventory[BlockSlot]) ? p.inventory[BlockSlot].stack : 0;

    public static int Count(Player p, int type)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (p.inventory[i].type == type) n += p.inventory[i].stack;
        return n;
    }

    private static int Id(string name, int fallback) =>
        ItemID.Search.TryGetId(name, out int id) ? id : fallback;

    private static void Set(Item[] items, int slot, int type, int stack)
    {
        if (stack <= 0) return;
        items[slot] = new Item();
        items[slot].SetDefaults(type);
        items[slot].stack = System.Math.Min(stack, items[slot].maxStack);
    }
}
