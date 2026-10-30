using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common;

namespace BossPilot.Bosses.Mechs;

/// <summary>
/// Loadout and world prep shared by the three mechanical bosses (one progression
/// stage: post-Wall of Flesh, first mechanical boss).
///
/// stage_default is the classic ranged speedrun kit for the first mech: Daedalus
/// Stormbow (Hallowed Mimic) - arrows rain from above the cursor and need no line of
/// sight - with the world evil's arrows (Ichor: -15 defense, or Cursed: Cursed Inferno;
/// both beat Holy Arrows on 24-48 defense mech parts) and Holy Arrows as spares; the
/// Destroyer plan puts piercing Jester's Arrows first. Adamantite ranged armor
/// from the first altars, Fairy Wings (130 flight ticks, 6.75 px/tick), Frostspark
/// Boots (6.75 run, rocket time adds flight), Lucky Horseshoe (no fall-damage hits),
/// Magic Quiver + Ranger Emblem, 400 HP (15 crystals; life fruit needs a mech kill),
/// the usual pre-fight potions (Calming against wyverns/harpies over sky arenas) and
/// Greater Healing Potions.
/// min_preboss drops to Marrow + Jester's Arrows, Mythril armor, Angel Wings, Hermes Boots.
/// stage_plus is one mech later: Hallowed armor, Avenger Emblem, Leaf Wings, 500 HP.
/// No bottles/balloons: extra jumps make the pilot's flight model ambiguous.
/// </summary>
public static class MechKit
{
    public static void Grant(Player p, ScenarioConfig s)
    {
        Main.hardMode = true;
        for (int i = 0; i < 58; i++) p.inventory[i].TurnToAir();
        for (int i = 0; i < p.armor.Length; i++) p.armor[i].TurnToAir();
        for (int i = 0; i < p.miscEquips.Length; i++) p.miscEquips[i].TurnToAir();

        // Master runs kill the Destroyer first (dynamite / quick Stormbow kill) and then have its
        // Hallowed bars for the other two: the Master kit is the Hallowed tier, with the life
        // fruit the first mech unlocks and Lifeforce.
        string tier = Main.masterMode && s.Loadout == "stage_default" && s.Boss != "destroyer" ? "stage_plus" : s.Loadout;
        switch (tier)
        {
            case "campaign":
            case "campaign_wings":
            case "campaign_pal":
            case "campaign_pal0":
            case "campaign_marrow":
            case "campaign_marrow0":
            case "campaign_dae":
            case "campaign_marrowh":
            case "campaign_rep":
                // What the campaign pilot carries into its first mech fight (milestone 4), with or without wings.
                Put(p, 0, s.Loadout.StartsWith("campaign_marrow") ? ItemID.Marrow : s.Loadout == "campaign_dae" ? ItemID.DaedalusStormbow
                    : s.Loadout == "campaign_rep" ? ItemID.HallowedRepeater : ItemID.HellwingBow);
                bool holy = s.Loadout is "campaign_dae" or "campaign_marrowh" or "campaign_rep";
                Put(p, 54, holy ? ItemID.HolyArrow : ItemID.WoodenArrow, 999);
                Put(p, 55, holy ? ItemID.HolyArrow : ItemID.WoodenArrow, 999);
                if (s.Loadout.StartsWith("campaign_pal") || s.Loadout.StartsWith("campaign_marrow") || s.Loadout is "campaign_dae" or "campaign_rep") Armor(p, ItemID.PalladiumHelmet, ItemID.PalladiumBreastplate, ItemID.PalladiumLeggings);
                else Armor(p, ItemID.MoltenHelmet, ItemID.MoltenBreastplate, ItemID.AncientShadowGreaves);
                Accessories(p, s.Loadout is "campaign" or "campaign_pal0" or "campaign_marrow0" ? ItemID.DepthMeter : ItemID.DemonWings, ItemID.HermesBoots,
                    ItemID.SharkToothNecklace, ItemID.MagmaStone, ItemID.CordageGuide);
                Put(p, 10, ItemID.LesserHealingPotion, 20);
                // The campaign carries the Destroyer's 8 Greater Healing Potions into the next mech fights.
                if (s.Loadout is "campaign_dae" or "campaign_marrow" or "campaign_marrowh" or "campaign_rep") Put(p, 11, ItemID.GreaterHealingPotion, 8);
                LoadoutGiver.SetMaxStats(p, 400);
                if (s.Buffs == "archery") Buffs(p, BuffID.Archery);
                break;
            case "min_preboss":
                Put(p, 0, ItemID.Marrow);
                Put(p, 54, ItemID.JestersArrow, 999);
                Armor(p, ItemID.MythrilHat, ItemID.MythrilChainmail, ItemID.MythrilGreaves);
                Accessories(p, ItemID.AngelWings, ItemID.HermesBoots, ItemID.LuckyHorseshoe, ItemID.RangerEmblem);
                Put(p, 10, ItemID.GreaterHealingPotion, 15);
                LoadoutGiver.SetMaxStats(p, 400);
                Buffs(p, BuffID.Ironskin, BuffID.Regeneration);
                break;
            case "stage_plus":
                Put(p, 0, ItemID.DaedalusStormbow);
                Put(p, 54, WorldGen.crimson ? ItemID.IchorArrow : ItemID.CursedArrow, 999);
                Put(p, 55, ItemID.HolyArrow, 999);
                Armor(p, ItemID.HallowedHelmet, ItemID.HallowedPlateMail, ItemID.HallowedGreaves);
                if (Main.masterMode)
                    // Leaf Wings need Plantera and the Avenger Emblem all three mechs: Angel Wings and the Ranger Emblem.
                    Accessories(p, ItemID.AngelWings, ItemID.FrostsparkBoots, ItemID.LuckyHorseshoe, ItemID.MagicQuiver, ItemID.RangerEmblem);
                else
                    Accessories(p, ItemID.LeafWings, ItemID.FrostsparkBoots, ItemID.LuckyHorseshoe, ItemID.MagicQuiver, ItemID.AvengerEmblem);
                Put(p, 10, ItemID.GreaterHealingPotion, 15);
                LoadoutGiver.SetMaxStats(p, 500);
                Buffs(p, BuffID.Ironskin, BuffID.Regeneration, BuffID.Swiftness, BuffID.Archery, BuffID.Wrath, BuffID.Endurance, BuffID.WellFed2, BuffID.Calm);
                if (Main.masterMode) Buffs(p, BuffID.Lifeforce);
                break;
            default: // stage_default
                Put(p, 0, ItemID.DaedalusStormbow);
                Put(p, 54, WorldGen.crimson ? ItemID.IchorArrow : ItemID.CursedArrow, 999);
                Put(p, 55, ItemID.HolyArrow, 999);
                Armor(p, ItemID.AdamantiteMask, ItemID.AdamantiteBreastplate, ItemID.AdamantiteLeggings);
                Accessories(p, ItemID.FairyWings, ItemID.FrostsparkBoots, ItemID.LuckyHorseshoe, ItemID.MagicQuiver, ItemID.RangerEmblem);
                Put(p, 10, ItemID.GreaterHealingPotion, 15);
                LoadoutGiver.SetMaxStats(p, 400);
                Buffs(p, BuffID.Ironskin, BuffID.Regeneration, BuffID.Swiftness, BuffID.Archery, BuffID.Wrath, BuffID.Endurance, BuffID.WellFed2, BuffID.Calm);
                break;
        }
        p.selectedItem = 0;
    }

    public static void Put(Player p, int slot, int type, int stack = 1)
    {
        p.inventory[slot].SetDefaults(type);
        p.inventory[slot].stack = stack;
    }

    private static void Armor(Player p, int head, int body, int legs)
    {
        p.armor[0].SetDefaults(head);
        p.armor[1].SetDefaults(body);
        p.armor[2].SetDefaults(legs);
    }

    /// <summary>
    /// Fills every unlocked accessory slot: armor[3..7], plus 8 (the Demon Heart, eaten after the
    /// Wall of Flesh in Expert/Master) and 9 (Master). The extra slots take the Expert items a
    /// Master run holds by the mechs: the evil boss's (Worm Scarf / Brain of Confusion) and the Eye
    /// of Cthulhu's Shield of Cthulhu (a 14.5 px/tick tap dash the mech planner models).
    /// </summary>
    private static void Accessories(Player p, params int[] types)
    {
        p.extraAccessory = Main.expertMode;
        if (Main.expertMode) types = [.. types, WorldGen.crimson ? ItemID.BrainOfConfusion : ItemID.WormScarf, ItemID.EoCShield];
        int next = 0;
        for (int slot = 3; slot <= 9 && next < types.Length; slot++)
            if (p.IsItemSlotUnlockedAndUsable(slot)) p.armor[slot].SetDefaults(types[next++]);
    }

    /// <summary>Potions drunk right before the fight; 8 minutes outlasts every scenario.</summary>
    private static void Buffs(Player p, params int[] buffs)
    {
        foreach (int b in buffs) p.AddBuff(b, 8 * 60 * 60);
    }

    /// <summary>Quick-heals below the threshold when potion sickness allows (the H key).</summary>
    public static void MaybeHeal(Player p, float fraction = 0.55f)
    {
        // The H key's own code (the control flag set from a plan never reached it: mfc died at 20 life with
        // 15 potions in the bag).
        if (p.statLife < p.statLifeMax2 * fraction && p.potionDelay <= 0) p.QuickHeal();
        // A fight outlasts one Archery Potion (4 min): the B key again once it runs out.
        if (!p.HasBuff(BuffID.Archery) && p.itemAnimation == 0 && p.HasItem(ItemID.ArcheryPotion)) p.QuickBuff();
    }

    /// <summary>
    /// Lit Peace Candles standing on the given floor row (spawn rate x1.3 slower, max spawns
    /// x0.7, on top of Calming): arena furniture against wyverns and harpies at sky height.
    /// </summary>
    public static void PeaceCandles(int centerX, int floorRow)
    {
        foreach (int dx in new[] { -30, 0, 30 })
        {
            int x = centerX + dx + 2, y = floorRow - 1;
            if (!WorldGen.InWorld(x, y, 2)) continue;
            WorldGen.KillTile(x, y, fail: false, effectOnly: false, noItem: true);
            WorldGen.PlaceTile(x, y, TileID.PeaceCandle, mute: true, forced: true);
        }
    }

    /// <summary>Master Twins and Skeletron Prime fight on a long skybridge (MechPlan.BuildRunway).</summary>
    public const int RunwayHalf = 180;

    public static bool HasRunway(ScenarioConfig s) =>
        Main.masterMode && s.Arena != "enclosed" && s.Boss is "twins" or "skeletron_prime";

    /// <summary>World X range of the built arena, in pixels.</summary>
    public static (float left, float right) ArenaSpan(FightContext ctx)
    {
        int half = ctx.Scenario.Arena switch { "open_sky" => 80, "enclosed" => 50, "bridge" => 200, _ => 60 };
        if (HasRunway(ctx.Scenario)) half = RunwayHalf;
        return ((ctx.Site.X - half) * 16f, (ctx.Site.X + half) * 16f);
    }

    public static float FloorY(FightContext ctx) => ctx.Site.Y * 16f;

    public static Vector2 SpawnOffset(Player p, int dxTiles, int dyTiles) => p.Center + new Vector2(dxTiles * 16, dyTiles * 16);
}
