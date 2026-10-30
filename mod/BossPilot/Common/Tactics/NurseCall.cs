using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common.Support;

namespace BossPilot.Common.Tactics;

/// <summary>
/// Nurse support (the speedrun "nurse" style): the wrapped plan fights as usual, with a Nurse
/// sealed in a stone cell one tile under the arena floor at its site, where boss shots that hit
/// tiles cannot reach her and talk range still does (Support.Nurse). A plan that fights somewhere
/// else (the Eater's and the Destroyer's sky bridges) gets the cell moved under the pilot's start
/// on the first tick. Below 70% life the plan is sent over her (BossPlan.Detour), and a heal is
/// bought whenever she is in range below 90%: the whole missing life at once, past potion
/// sickness, for coins (the pilot gets some platinum).
/// </summary>
public sealed class NurseCall : BossPlan
{
    public readonly BossPlan Inner;
    public NurseCall(BossPlan inner) => Inner = inner;

    public override string Boss => Inner.Boss;
    public override string Name => $"Nurse({Inner.Name})";
    public override Point ArenaSite(ScenarioConfig s) => Inner.ArenaSite(s);
    public override void SpawnBoss(Player p, ScenarioConfig s) => Inner.SpawnBoss(p, s);
    public override NPC Focus(Player p) => Inner.Focus(p);
    public override Vector2? ShotAim(Player p) => Inner.ShotAim(p);

    /// <summary>Platinum coins carried: a full Master heal after Golem costs ~500 x 400 copper = 20 gold.</summary>
    private const int Platinum = 5;
    private int heals;
    private Point cell;
    private bool moved;

    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        Inner.DecorateArena(site, s);
        cell = site;
        Seal(site.X, site.Y);
        heals = 0;
        moved = false;
    }

    /// <summary>A 3 x 3 cell under the floor row (sx, sy), in a stone shell, with the Nurse in it; the floor row itself stays solid.</summary>
    private static void Seal(int sx, int sy)
    {
        for (int x = sx - 2; x <= sx + 2; x++)
        for (int y = sy + 1; y <= sy + 4; y++)
        {
            if (!WorldGen.InWorld(x, y, 2)) continue;
            Tile t = Main.tile[x, y];
            bool inside = x >= sx - 1 && x <= sx + 1 && y <= sy + 3;
            if (inside) { t.ClearTile(); t.LiquidAmount = 0; }
            else t.ResetToType(TileID.Stone);
        }
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.Nurse) n.active = false;
        NPC.NewNPC(new Terraria.DataStructures.EntitySource_WorldEvent(), sx * 16 + 8, (sy + 4) * 16, NPCID.Nurse);
        JoustLog.Line($"nurse cell under ({sx},{sy})");
    }

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Inner.GrantLoadout(p, s);
        p.inventory[50].SetDefaults(ItemID.PlatinumCoin);
        p.inventory[50].stack = Platinum;
    }

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        if (!moved)
        {
            moved = true;
            (int x, int y) = CartGun.FloorUnder(p);
            if (System.Math.Abs(y - cell.Y) > 4 || System.Math.Abs(x - cell.X) > 40) Seal(x, y);
        }
        NPC nurse = Nurse.Find();
        // A few big hits kill a small life pool (Master King Slime: ~100 a hit against 200 life), so
        // head for her at 70% and top up whenever in range below 90%.
        bool hurt = p.statLife < p.statLifeMax2 * 0.7f && nurse != null;
        // Stand on the floor over her cell.
        Inner.Detour = hurt ? nurse.Center - new Vector2(0f, 64f) : null;
        bool r = Inner.Control(p, boss, ctx);
        if (nurse != null && p.statLife < p.statLifeMax2 * 0.9f && Nurse.TryHeal(p, nurse))
        {
            heals++;
            JoustLog.Line($"  nurse heal {heals} t={ctx.Tick} life {p.statLife}/{p.statLifeMax2}");
        }
        return r;
    }
}
