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
/// dug underground 0/10 since the Cultist hides in the rock; without its platform rows 2/8). Its floor is a
/// row the hall builder levels: hills cut down to it, valleys bridged along it, rows 12 and 24 laid over it, so
/// the site is the row and span cheapest to dig and fill, 110-250 tiles from the door (the Cultist leaves the
/// pilot only past 350 tiles), clear of the dungeon, the sea and the evil biome, with both ends on ground.
/// </summary>
internal static class CultistArena
{
    public const int Half = 95, Height = 30;

    public static Point? Site()
    {
        Point? best = null;
        int bestCost = int.MaxValue;
        // Either side of the door (cu2: east of this one is corrupt; waiting there at night, Corruptors, World
        // Feeders and slimes wore the pilot down and a chasm swallowed it).
        foreach (int dir in new[] { 1, -1 })
        for (int off = 110; off <= 250; off += 2)
        {
            int c = Main.dungeonX + dir * off, x0 = c - Half, x1 = c + Half;
            if (!WorldGen.InWorld(x0, 60, 40) || !WorldGen.InWorld(x1, 60, 40)) continue;
            int g0 = Landmarks.GroundY(x0), g1 = Landmarks.GroundY(x1);
            for (int f = Math.Max(g0, g1) - 1; f <= Math.Min(g0, g1) + 12; f++)
            {
                if (f < 100 || f > Main.worldSurface) continue;
                int cost = 0, evil = 0;
                bool bad = false;
                for (int x = x0; x <= x1 && !bad && cost < bestCost; x++)
                {
                    if (!Navigator.SolidTile(x, f)) cost += 3;
                    for (int y = f - Height; y < f + 30; y++)
                    {
                        Tile t = Main.tile[x, y];
                        if (t.HasTile && (TileID.Sets.Corrupt[t.TileType] || TileID.Sets.Crimson[t.TileType])) evil++;
                        if (y >= f) continue;
                        // No dungeon in the box and no sea (the beach west of this door).
                        if (t.HasTile && Main.tileDungeon[t.TileType] || Main.wallDungeon[t.WallType] || t.LiquidAmount > 0) bad = true;
                        if (Navigator.SolidTile(x, y)) cost++;
                    }
                }
                if (bad || evil > 30 || cost >= bestCost) continue;
                bestCost = cost;
                best = new Point(c, f);
            }
        }
        return best;
    }

    /// <summary>The end of the arena away from the door: where the pilot waits out of the ritual's sight.</summary>
    public static Point FarEnd(Point site) => new(site.X + (site.X > Main.dungeonX ? 1 : -1) * (Half - 6), site.Y - 1);

    /// <summary>
    /// The end of the arena toward the door: where the pilot gets back onto the floor after the ritual (cu5/cu6:
    /// the walk to the middle cost ~200 life under the Cultist's attacks).
    /// </summary>
    public static Point NearEnd(Point site) => new(site.X - (site.X > Main.dungeonX ? 1 : -1) * (Half - 10), site.Y - 1);
}

/// <summary>
/// The Lunatic Cultist's summoning. Once Golem and Skeletron are down, every 600 ticks while no player is
/// within ~72x40 tiles of the dungeon door (CultistRitual.TrySpawning, WorldGen.PlayerLOS), a Mysterious
/// Tablet (437) appears there with two Cultist Archers (379) and two Lunatic Devotees (438) beside it; when all
/// four are gone the Cultist (439) rises 11 tiles beside the tablet (NPC.AI aiStyle 83). Waits where it stands
/// for the tablet (`waitOnly`: success then), then walks within bow range and shoots them, the archers first.
/// Success once the Cultist is in the world.
/// </summary>
internal sealed class RitualTask(bool waitOnly = false) : Step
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
        if (waitOnly)
        {
            Result = "success";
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
        Vector2 aim = target.Center - new Vector2(0f, 6f);
        if (Vector2.Distance(p.Center, target.Center) < 30 * 16 && Navigator.Grounded(p) && Clear(p.Center, aim))
        {
            Brake(p);
            if (p.itemAnimation > 0 && p.selectedItem != Kit.BowSlot) return;
            p.selectedItem = Kit.BowSlot;
            Navigator.AimWorld(aim);
            bool press = p.itemAnimation == 0 && p.releaseUseItem;
            p.controlUseItem = press;
            if (press) shots++;
            return;
        }
        // Onto the colonnade floor the ritual stands on, at the nearest spot with a clear shot (cu1/cu2: from 10
        // tiles east a dungeon brick hid the far archer, which shot the waiting pilot dead).
        Point stand = Stand(p, target);
        // Arrived but the band is not clear from where the pilot actually stands (cu6: a column off the stand,
        // the brick on the floor in the way, it stood there ten minutes): try the next stand.
        if (Navigator.Grounded(p) && Math.Abs(p.Center.X / 16f - (stand.X + 0.5f)) < 2.5f && Math.Abs(p.Bottom.Y / 16f - stand.Y) < 1.5f)
        {
            blocked.Add(stand);
            if (blocked.Count > 40) blocked.Clear();
            stand = Stand(p, target);
        }
        if (Nav.Goal is not BoxGoal g || g.X0 != stand.X - 2 || Nav.Failure != null)
        {
            if (Nav.Failure != null) blocked.Add(stand);
            Nav.SetGoal(new BoxGoal(stand.X - 2, stand.Y - 1, stand.X, stand.Y - 1));
        }
        Nav.Control(p);
        if (Tick > 36000) Result = "fail: cannot get at the ritual: " + (Nav.Failure ?? "timeout");
    }

    private readonly System.Collections.Generic.HashSet<Point> blocked = [];

    /// <summary>
    /// A band an arrow's width wide is open from the bow to the aim point, not just the line between the centers
    /// (cu3: from 6 tiles west the line passed 5 px over a dungeon brick on the floor and every arrow hit it).
    /// The aim is 6 px over the target's center, so a brick on the floor costs only the band's low edge
    /// (cu7: a band 7 px under the center missed every stand beside the brick).
    /// </summary>
    private static bool Clear(Vector2 from, Vector2 to)
    {
        foreach (float dy in new[] { -7f, 0f, 4f })
            if (!Collision.CanHitLine(from + new Vector2(0, dy), 1, 1, to + new Vector2(0, dy), 1, 1)) return false;
        return true;
    }

    /// <summary>
    /// A column on the target's floor 2-14 tiles from it, room to stand, and a clear line from a standing
    /// pilot's body to it; the nearest to the pilot (node: column + 1, floor row - 1).
    /// </summary>
    private Point Stand(Player p, NPC t)
    {
        int floor = (int)(t.Bottom.Y / 16f), tx = (int)(t.Center.X / 16f);
        Point best = new(tx + (p.Center.X > t.Center.X ? 3 : -3), floor);
        float bestD = float.MaxValue;
        for (int k = 2; k <= 14; k++)
        foreach (int side in new[] { 1, -1 })
        {
            int x = tx + side * k;
            var cell = new Point(x, floor);
            if (blocked.Contains(cell) || !Navigator.SolidTile(x, floor) && !TileID.Sets.Platforms[Main.tile[x, floor].TileType]) continue;
            if (Navigator.SolidTile(x, floor - 1) || Navigator.SolidTile(x, floor - 2) || Navigator.SolidTile(x, floor - 3)) continue;
            if (!Clear(new Vector2(x * 16 + 8, floor * 16 - p.height / 2f), t.Center - new Vector2(0f, 6f))) continue;
            float d = Math.Abs(x * 16 + 8 - p.Center.X) + 2f * Math.Abs(floor * 16 - p.Bottom.Y);
            if (d < bestD)
            {
                bestD = d;
                best = cell;
            }
        }
        return best;
    }

    public override bool UsesItem => true;
    public override object Detail => new
    {
        shots, waited, left = Main.npc.Count(n => n.active && n.type is NPCID.CultistArcherBlue or NPCID.CultistDevote),
        ritual = Conditions(),
    };

    /// <summary>What CultistRitual.UpdateTime/CheckRitual see now: why no tablet has come.</summary>
    public static object Conditions()
    {
        int x = Main.dungeonX, y = Main.dungeonY;
        var center = new Vector2(x * 16 + 8, y * 16 - 64 - 8 - 27);
        return new
        {
            delay = (int)Terraria.GameContent.Events.CultistRitual.delay, recheck = (int)Terraria.GameContent.Events.CultistRitual.recheck,
            danger = NPC.AnyDanger(), invasion = Main.invasionType, seen = WorldGen.PlayerLOS(x - 6, y) || WorldGen.PlayerLOS(x + 6, y),
            roof = WorldGen.SolidTile(Main.tile[x, y - 7]), floor = Terraria.GameContent.Events.CultistRitual.CheckFloor(center, out _),
        };
    }
}
