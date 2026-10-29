using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace BossPilot.Campaign;

/// <summary>
/// Items that heal a little but are a route's ingredients (Bottled Water restores 20 life, a Mushroom 15):
/// not drunk or eaten. Player.QuickHeal picks its potion through CombinedHooks.CanUseItem, so this keeps the
/// quick heal off them while the route needs them; outside a campaign RouteItems is empty.
/// </summary>
internal sealed class IngredientGuard : GlobalItem
{
    public override bool CanUseItem(Item item, Player player) =>
        !(item.type is ItemID.BottledWater or ItemID.Mushroom && Bag.RouteItems.Contains(item.type));
}
