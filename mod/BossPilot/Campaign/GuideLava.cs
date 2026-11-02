using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// The Guide assigned to the hell house's room, as the housing menu does (WorldGen.MoveTownNPC: StartRoomCheck and
/// RoomNeeds, then his home tile). He moves in by himself: a town NPC whose home is set teleports there (NPC.AI_007,
/// AI_007_TownEntities_TeleportToHome) at night, in rain, an eclipse or a slime rain, when no player is within a
/// screen and 62 px (NPC.sWidth/sHeight + safeRangeX/Y: ~64 tiles across, ~37 down) of him or of the home.
/// </summary>
internal sealed class GuideHomeTask : Step
{
    private string note;

    public static NPC Guide => Main.npc.FirstOrDefault(n => n.active && n.type == NPCID.Guide);

    public override void Start(Player p)
    {
        if (HellHouseTask.House is not Point h) { Result = "fail: no hell house"; return; }
        if (Guide is not NPC g) { Result = "fail: no Guide"; return; }
        bool ok = Assign(g, h);
        note = $"Guide #{g.whoAmI} at {g.Center / 16f}: home {(ok ? "set" : "refused")} to {g.homeTileX},{g.homeTileY} (room {WorldGen.roomCheckFailureReason}; "
            + $"chair {HouseTask.Flag("roomChair")} table {HouseTask.Flag("roomTable")} light {HouseTask.Flag("roomTorch")} door {HouseTask.Flag("roomDoor")})";
        Nav.Log?.Invoke(note);
        Result = ok ? "success" : "fail: the hell house is no room for the Guide";
    }

    public override void Control(Player p) { }

    /// <summary>As the housing menu does: MoveTownNPC only checks the room; moveRoom then sets his home there.</summary>
    public static bool Assign(NPC g, Point h)
    {
        if (!WorldGen.MoveTownNPC(h.X + 4, h.Y - 2, g.whoAmI)) return false;
        WorldGen.moveRoom(h.X + 4, h.Y - 2, g.whoAmI);
        return !g.homeless && Math.Abs(g.homeTileX - (h.X + 4)) <= 6 && Math.Abs(g.homeTileY - h.Y) <= 6;
    }

    public override object Detail => new { note };
}

/// <summary>
/// The wall spawned the WR way (NPC.checkDead: the Guide, type 22, dying with his hitbox in lava, below maxTilesY - 205,
/// calls SpawnWOF there; SpawnWOF moves the spawn away from the world's center until no player is within 1200 px, and the
/// wall then walks toward the center). The hell house stands on the row's behind side, so the wall comes from behind the
/// start and runs along the row. Steps: the Guide in the house (else, at night, the pilot goes 70+ tiles off along the
/// row so he teleports home; 90 s); an Empty Bucket filled at the nearest lava; in at the front door, the lava poured on
/// the Guide's cell; out onto the row. Done when the wall is up.
/// </summary>
internal sealed class GuideLavaTask(Func<RowPlan> plan) : Step
{
    private enum Phase { Wait, Fill, Pour, Done }
    private Phase phase;
    private int phaseTicks, waits, waitLimit;
    private Point lava = new(-1, -1);
    private string note;

    private static bool InHouse(NPC g) => HellHouseTask.House is Point h && g.Center.X / 16f > h.X + 0.5f && g.Center.X / 16f < h.X + 9.5f
        && g.Bottom.Y / 16f > h.Y - 4.5f && g.Bottom.Y / 16f < h.Y + 0.5f;

    public override void Start(Player p)
    {
        if (HellHouseTask.House == null || plan() == null) { Result = "fail: no hell house or row"; return; }
        if (Main.wofNPCIndex >= 0) { Result = "success"; return; }
        // Assigned here if hl_guide did not (a run from an older checkpoint, or the room failed then).
        Point h = HellHouseTask.House.Value;
        if (GuideHomeTask.Guide is NPC g && (g.homeless || Math.Abs(g.homeTileX - (h.X + 4)) > 6 || Math.Abs(g.homeTileY - h.Y) > 6))
            Nav.Log?.Invoke($"Guide home {(GuideHomeTask.Assign(g, h) ? "set" : "refused")} to {g.homeTileX},{g.homeTileY} ({WorldGen.roomCheckFailureReason}; chair {HouseTask.Flag("roomChair")} table {HouseTask.Flag("roomTable")} light {HouseTask.Flag("roomTorch")} door {HouseTask.Flag("roomDoor")})");
        phase = Phase.Wait;
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        if (Main.wofNPCIndex >= 0)
        {
            note = $"the wall is up ({Main.npc[Main.wofNPCIndex].Center / 16f}), pilot {p.Center / 16f}";
            Nav.Log?.Invoke(note);
            Result = "success";
            return;
        }
        NPC g = GuideHomeTask.Guide;
        if (g == null) { Result = "fail: no Guide"; return; }
        if (phase != Phase.Wait && phaseTicks > 7200) { Result = $"fail: {phase} took 2 minutes"; return; }
        Point h = HellHouseTask.House.Value;
        RowPlan r = plan();
        int side = HellHouseTask.RowSide != 0 ? HellHouseTask.RowSide : HellHouseTask.LongSide(r);
        switch (phase)
        {
            case Phase.Wait:
                if (InHouse(g)) { Set(Phase.Fill); return; }
                // By day he does not go home (AI_007: night, rain, an eclipse or a slime rain only): off along the row
                // until dusk, then 90 s more (wg_s47_2: assigned at noon, the step gave up and the doll hunt died). A
                // route that assigns him at the hell house's build has him home long before.
                if (waitLimit == 0) waitLimit = (Main.dayTime ? (int)(54000 - Main.time) : 0) + 5400;
                if (waitLimit > 54000 + 5400) { Result = $"fail: the Guide is not in the hell house (at {g.Center / 16f})"; return; }
                // Off along the row, out of his and the home's screen, until he is home.
                int away = r.Start + side * 80;
                if (Nav.Goal is not BoxGoal b || b.X0 != away) Nav.SetGoal(new BoxGoal(away, r.RowAt(away) - 1, away, r.RowAt(away) - 1));
                Nav.Control(p);
                if (Nav.Arrived || Nav.Failure != null) Brake(p);
                if (phaseTicks > waitLimit) Result = $"fail: the Guide did not come home ({g.Center / 16f}, home {g.homeTileX},{g.homeTileY})";
                return;
            case Phase.Fill:
                if (Bag.Count(p, ItemID.LavaBucket) > 0) { Set(Phase.Pour); return; }
                int bucket = Bag.Find(p, it => it.type == ItemID.EmptyBucket);
                if (bucket < 0) { Result = "fail: no Empty Bucket"; return; }
                if (lava.X < 0)
                {
                    lava = NearestLava(h, 60);
                    if (lava.X < 0) { Result = "fail: no lava within 60 tiles of the hell house"; return; }
                    Nav.Log?.Invoke($"bucket at the lava {lava}");
                }
                if (!Navigator.InReach(p, lava))
                {
                    if (Nav.Goal is not BoxGoal fb || fb.X0 != lava.X - 3) Nav.SetGoal(new BoxGoal(lava.X - 3, lava.Y - 6, lava.X + 3, lava.Y - 1));
                    Nav.Control(p);
                    if (Nav.Failure != null && ++waits > 6) Result = $"fail: cannot reach the lava at {lava}: {Nav.Failure}";
                    return;
                }
                Brake(p);
                if (Main.tile[lava.X, lava.Y].LiquidAmount == 0 || Main.tile[lava.X, lava.Y].LiquidType != LiquidID.Lava) { lava = new(-1, -1); return; }
                UseAt(p, bucket, lava);
                return;
            case Phase.Pour:
            {
                int lb = Bag.Find(p, it => it.type == ItemID.LavaBucket);
                if (lb < 0) { Set(Phase.Fill); return; }
                // On the Guide's body cell (his head row): the lava falls on him in the room.
                var cell = new Point((int)(g.Center.X / 16f), (int)(g.position.Y / 16f) + 1);
                if (!Navigator.InReach(p, cell) || Math.Abs(p.Center.X / 16f - cell.X) < 2f)
                {
                    // Two to four tiles off him on the front door's side, inside the house.
                    int sx = Math.Clamp(cell.X + side * 3, h.X + 1, h.X + 8);
                    if (Nav.Goal is not BoxGoal pb || pb.X0 != sx) Nav.SetGoal(new BoxGoal(sx, h.Y - 1, sx, h.Y - 1));
                    Nav.Control(p);
                    if (Nav.Failure != null && ++waits > 6) Result = $"fail: cannot get to the Guide: {Nav.Failure}";
                    return;
                }
                Brake(p);
                UseAt(p, lb, cell);
                if (phaseTicks % 60 == 1) Nav.Log?.Invoke($"lava on the Guide at {cell} (Guide {g.Center / 16f}, life {g.life}) from {p.Center / 16f}");
                return;
            }
        }
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
        waits = 0;
        Nav.Log?.Invoke($"guide_lava: {ph}");
    }

    /// <summary>The nearest lava cell (full enough to fill a bucket) within `range` tiles of the house, a dry cell over it.</summary>
    private static Point NearestLava(Point h, int range)
    {
        Point best = new(-1, -1);
        float bd = float.MaxValue;
        for (int x = h.X - range; x <= h.X + range; x++)
            for (int y = h.Y - 10; y <= h.Y + 25; y++)
            {
                Tile t = Main.tile[x, y], up = Main.tile[x, y - 1];
                if (t.HasTile && Main.tileSolid[t.TileType] || t.LiquidAmount < 200 || t.LiquidType != LiquidID.Lava) continue;
                if (up.LiquidAmount > 0) continue;
                float d = Math.Abs(x - (h.X + 5)) + Math.Abs(y - h.Y) * 1.5f;
                if (d < bd) { bd = d; best = new Point(x, y); }
            }
        return best;
    }

    public override bool UsesItem => phase is Phase.Fill or Phase.Pour;
    public override object Detail => new { phase = phase.ToString(), lava = new[] { lava.X, lava.Y }, note };
}
