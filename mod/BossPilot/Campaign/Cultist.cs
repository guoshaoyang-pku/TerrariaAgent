using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Where the Lunatic Cultist is fought: an open, level floor beside the dungeon door (harness on foot: a flat
/// 190-wide floor with platform rows wins every attempt with Regeneration, the hilly ground there 0/4, a hall
/// dug underground 0/10 since the Cultist hides in the rock). Its floor is a row the hall builder levels:
/// hills cut down to it, valleys bridged along it, so the site is the row and span cheapest to dig and fill,
/// 110-250 tiles from the door on the side away from the world's edge (the Cultist leaves the pilot only past
/// 350 tiles), clear of the dungeon, with both ends on ground.
/// </summary>
internal static class CultistArena
{
    public const int Half = 95, Height = 30;

    public static Point? Site()
    {
        int dir = Main.dungeonX < Main.maxTilesX / 2 ? 1 : -1;
        Point? best = null;
        int bestCost = int.MaxValue;
        for (int off = 110; off <= 250; off += 2)
        {
            int c = Main.dungeonX + dir * off, x0 = c - Half, x1 = c + Half;
            if (!WorldGen.InWorld(x0, 60, 20) || !WorldGen.InWorld(x1, 60, 20)) continue;
            int g0 = Landmarks.GroundY(x0), g1 = Landmarks.GroundY(x1);
            for (int f = Math.Max(g0, g1) - 1; f <= Math.Min(g0, g1) + 12; f++)
            {
                if (f < 100 || f > Main.worldSurface) continue;
                int cost = 0;
                bool dungeon = false;
                for (int x = x0; x <= x1 && !dungeon && cost < bestCost; x++)
                {
                    if (!Navigator.SolidTile(x, f)) cost += 3;
                    for (int y = f - Height; y < f; y++)
                    {
                        Tile t = Main.tile[x, y];
                        if (t.HasTile && Main.tileDungeon[t.TileType] || Main.wallDungeon[t.WallType]) dungeon = true;
                        if (Navigator.SolidTile(x, y)) cost++;
                    }
                }
                if (dungeon || cost >= bestCost) continue;
                bestCost = cost;
                best = new Point(c, f);
            }
        }
        return best;
    }

    /// <summary>The end of the arena away from the door: where the pilot waits out of the ritual's sight.</summary>
    public static Point FarEnd(Point site) => new(site.X + (site.X > Main.dungeonX ? 1 : -1) * (Half - 6), site.Y - 1);
}

/// <summary>
/// The Lunatic Cultist's summoning. Once Golem and Skeletron are down, every 600 ticks while no player is
/// within ~72x40 tiles of the dungeon door (CultistRitual.TrySpawning, WorldGen.PlayerLOS), a Mysterious
/// Tablet (437) appears there with two Cultist Archers (379) and two Lunatic Devotees (438) beside it; when all
/// four are gone the Cultist (439) rises 11 tiles beside the tablet (NPC.AI aiStyle 83). Waits where it stands
/// for the tablet, then walks within bow range and shoots them, the archers first. Success once the Cultist is
/// in the world.
/// </summary>
internal sealed class RitualTask : Step
{
    private int shots, waited;
    private NPC target;

    public override void Start(Player p)
    {
        if (NPC.AnyNPCs(NPCID.CultistBoss)) Result = "success";
    }

    public override void Control(Player p)
    {
        Tick++;
        if (NPC.AnyNPCs(NPCID.CultistBoss))
        {
            Result = "success";
            return;
        }
        if (!NPC.AnyNPCs(NPCID.CultistTablet))
        {
            // Waiting out of the door's sight (the ritual rechecks every 10 s, every minute with danger about).
            waited++;
            Brake(p);
            return;
        }
        if (target == null || !target.active || target.type is not (NPCID.CultistArcherBlue or NPCID.CultistDevote))
            target = Main.npc.Where(n => n.active && n.type is NPCID.CultistArcherBlue or NPCID.CultistDevote)
                .OrderBy(n => n.type == NPCID.CultistArcherBlue ? 0 : 1).ThenBy(n => Vector2.Distance(n.Center, p.Center)).FirstOrDefault();
        if (target == null)
        {
            // All four gone: the Cultist rises on the tablet's next update.
            Brake(p);
            return;
        }
        if (Vector2.Distance(p.Center, target.Center) < 30 * 16 && Navigator.Grounded(p)
            && Collision.CanHit(p.position, p.width, p.height, target.position, target.width, target.height))
        {
            Brake(p);
            if (p.itemAnimation > 0 && p.selectedItem != Kit.BowSlot) return;
            p.selectedItem = Kit.BowSlot;
            Navigator.AimWorld(target.Center);
            bool press = p.itemAnimation == 0 && p.releaseUseItem;
            p.controlUseItem = press;
            if (press) shots++;
            return;
        }
        // Up to the door from the arena's side, onto the colonnade floor the ritual stands on.
        Point at = new((int)(target.Center.X / 16f), (int)(target.Bottom.Y / 16f));
        int side = p.Center.X > target.Center.X ? 1 : -1;
        if (Nav.Goal is not BoxGoal g || Math.Abs(g.X0 - (at.X + side * 10 - 3)) > 2 || Nav.Failure != null)
            Nav.SetGoal(new BoxGoal(at.X + side * 10 - 3, at.Y - 3, at.X + side * 10 + 3, at.Y + 1));
        Nav.Control(p);
        if (Tick > 36000) Result = "fail: cannot get at the ritual: " + (Nav.Failure ?? "timeout");
    }

    public override bool UsesItem => true;
    public override object Detail => new { shots, waited, left = Main.npc.Count(n => n.active && n.type is NPCID.CultistArcherBlue or NPCID.CultistDevote) };
}
