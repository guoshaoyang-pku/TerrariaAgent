using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Souls a flying boss drops hang in the air where it died (xt2: the Twins' Souls of Sight 20 rows over the
/// sky bridge, out of a walking pilot's reach; the Destroyer's Souls of Might were lost the same way). For
/// each one in reach of the fight: stand under it, put the wings on and fly straight up into it (the
/// navigator has no flight model; a held jump under the soul is all it takes). Success when none is left
/// that could be reached.
/// </summary>
internal sealed class SoulTask(Vector2 around, float radius) : Step
{
    private static readonly HashSet<int> Souls = [ItemID.SoulofSight, ItemID.SoulofMight, ItemID.SoulofFright, ItemID.SoulofLight, ItemID.SoulofNight, ItemID.SoulofFlight];
    private readonly HashSet<int> given = [];
    private int target = -1, flights, phaseTicks, got;
    private bool flying;
    private string wings;

    public override void Start(Player p)
    {
        wings = Bag.WearWings(p);
        if (wings == null && !p.armor.Any(a => a.wingSlot > 0)) Result = "fail: no wings to reach the souls";
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        if (target < 0 || !Main.item[target].active || !Souls.Contains(Main.item[target].type))
        {
            if (target >= 0 && !Main.item[target].active) got++;
            target = Next(p);
            flying = false;
            phaseTicks = 0;
            flights = 0;
            if (target < 0)
            {
                Result = "success";
                return;
            }
        }
        Item it = Main.item[target];
        float dx = it.Center.X - p.Center.X;
        if (flying)
        {
            // Up the column under the soul; a nudge sideways keeps it centered.
            p.controlJump = true;
            if (dx > 6f) p.controlRight = true;
            else if (dx < -6f) p.controlLeft = true;
            bool spent = p.wingTime <= 0f && p.velocity.Y >= 0f;
            if (p.Center.Y < it.Center.Y - 24f || spent || phaseTicks > 240)
            {
                flying = false;
                phaseTicks = 0;
                if (++flights >= 3) Give(target);
            }
            return;
        }
        if (Math.Abs(dx) < 20f && Navigator.Grounded(p))
        {
            if (it.Center.Y > p.Center.Y + 32f)
            {
                // Below the pilot (fell to the floor or the deck): the navigator walks to it.
                if (Nav.Goal is not ReachGoal) Nav.SetGoal(new ReachGoal([new Point((int)(it.Center.X / 16f), (int)(it.Center.Y / 16f))], 0));
                Nav.Control(p);
                if (Nav.Failure != null || phaseTicks > 1800) Give(target);
                return;
            }
            flying = true;
            phaseTicks = 0;
            p.controlJump = true;
            return;
        }
        // Under it: any stand in its column, up to 40 rows below (node: center column x + 1, floor row y + 1).
        int ix = (int)(it.Center.X / 16f), iy = (int)(it.Center.Y / 16f);
        if (Nav.Goal is not BoxGoal g || g.X0 != ix - 2 || Nav.Failure != null)
        {
            if (Nav.Failure != null) Give(target);
            else Nav.SetGoal(new BoxGoal(ix - 2, iy, ix - 1, iy + 40));
        }
        Nav.Control(p);
        if (phaseTicks > 3600) Give(target);
    }

    private void Give(int i)
    {
        given.Add(i);
        target = -1;
    }

    /// <summary>The nearest soul within the radius of the fight not yet given up on.</summary>
    private int Next(Player p)
    {
        int best = -1;
        float bestD = float.MaxValue;
        for (int i = 0; i < Main.maxItems; i++)
        {
            Item it = Main.item[i];
            if (!it.active || !Souls.Contains(it.type) || given.Contains(i) || Vector2.Distance(it.Center, around) > radius * 16f) continue;
            float d = Vector2.Distance(it.Center, p.Center);
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        return best;
    }

    public override object Detail => new { got, given = given.Count, wings };
}
