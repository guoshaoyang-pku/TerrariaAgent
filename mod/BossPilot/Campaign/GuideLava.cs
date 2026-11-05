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
        bool was = !g.homeless && Math.Abs(g.homeTileX - (h.X + 4)) <= 6 && Math.Abs(g.homeTileY - h.Y) <= 6;
        // Home kept and in the room (he teleported in while the pilot was away): nothing to do; MoveTownNPC refuses a room
        // he already holds (wr_s47_1: "home refused", then the run went on with him at home).
        bool ok = was && GuideLavaTask.InHouse(g) || Assign(g, h);
        // Refused as occupied (f19: "score -1 occupied True" on both refusals): whose home the room is. The Guide's own (his
        // home tile in the room but off the check's 6 tiles) is a home already set: he teleports in on a night as any.
        string occupant = "";
        if (!ok)
            foreach (NPC n in Main.npc)
                if (n.active && n.townNPC && !n.homeless && n.homeTileX >= h.X - 1 && n.homeTileX <= h.X + 10 && n.homeTileY >= h.Y - 6 && n.homeTileY <= h.Y + 2)
                {
                    occupant = $", the room is {n.TypeName}'s (home {n.homeTileX},{n.homeTileY})";
                    if (n.whoAmI == g.whoAmI) ok = true;
                }
        note = $"Guide #{g.whoAmI} at {g.Center / 16f} ({(GuideLavaTask.InHouse(g) ? "in the house" : "not in the house")}, home {(was ? "kept" : "lost")}): home {(ok ? "set" : "refused")} to {g.homeTileX},{g.homeTileY} (room {WorldGen.roomCheckFailureReason}; "
            + $"chair {HouseTask.Flag("roomChair")} table {HouseTask.Flag("roomTable")} light {HouseTask.Flag("roomTorch")} door {HouseTask.Flag("roomDoor")}; "
            // MoveTownNPC past the room check: ScoreRoom's score, the room held by another NPC, evil, a stinkbug (f16-f18: 11
            // refusals with every need met and no failure reason).
            + $"score {WorldGen.hiScore} occupied {HouseTask.Flag("roomOccupied")} evil {HouseTask.Flag("roomEvil")} stinkbug {HouseTask.Flag("roomHasStinkbug")}){occupant}";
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
    /// <summary>Route flag pour_shut: the front door shut before each bucket (the A/B against pouring at once).</summary>
    public bool ShutFirst;
    /// <summary>Route flag guide_seal: the front doorway walled up before the bucket (Seal).</summary>
    public bool SealFirst;
    /// <summary>Route flag fill_on_descent: the bucket comes full (w_fill); w_guide pours, it does not fill the first.</summary>
    public bool BucketFirst;
    /// <summary>
    /// Route flag guide_wait_inside: the waits in the hell house with the Guide, not outside its front door, and out of that
    /// door only once he stands within the pour's reach of it (the WR is in the box with him: docs/kb/wr_runs/wof/reference.md;
    /// wg, f22's w_guide states x3: 15 of 21 tries without a wall dead outside the door, 8 waiting for him to come home and 10
    /// waiting for him to come within reach, 40-270 s in, to Demon Sickles, Burning Spheres and Bone Serpents).
    /// </summary>
    public bool WaitInside;
    private static bool PilotIn(Player p) => HellHouseTask.House is Point h && p.Center.X / 16f > h.X + 0.5f && p.Center.X / 16f < h.X + 9.5f
        && p.Bottom.Y / 16f > h.Y - 4.5f && p.Bottom.Y / 16f < h.Y + 0.5f;
    private enum Phase { Wait, Fill, Seal, Pour, Chase, Done }
    private bool sealedIn;
    private Phase phase;
    private int phaseTicks, waits, waitLimit, shutTries, pours, pourTick, pourWait, chases;
    private bool poured, idling;
    private LavaFillTask refill;
    private Point lava = new(-1, -1);
    private string note;

    internal static bool InHouse(NPC g) => HellHouseTask.House is Point h && g.Center.X / 16f > h.X + 0.5f && g.Center.X / 16f < h.X + 9.5f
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
            // The fight keeps to the row in front of the house (the room behind the door holds the lava).
            if (HellHouseTask.FightDoor is (int fdx, _, int fout) && plan() is RowPlan fr)
            {
                int near = fdx + fout * 2, far = fr.Start + fout * 300;
                far = Math.Clamp(far, fr.X0, fr.X1);
                Common.Tactics.DynamiteWall.AdoptSpan = (Math.Min(near, far), Math.Max(near, far));
            }
            // Where the fight starts (wr2: the one w_fight died within 10 s on every try, from 3 rows under the row).
            int px = (int)(p.Center.X / 16f), feet = (int)Math.Round((p.position.Y + p.height) / 16f);
            bool onRow = plan() is RowPlan rr && px >= rr.X0 && px <= rr.X1 && Math.Abs(feet - rr.RowAt(px)) <= 1;
            note = $"the wall is up ({Main.npc[Main.wofNPCIndex].Center / 16f}), pilot {p.Center / 16f} life {p.statLife}/{p.statLifeMax2} on the row {onRow}, "
                + $"dynamite {Bag.Count(p, ItemID.Dynamite)}, fight span {Common.Tactics.DynamiteWall.AdoptSpan}";
            Nav.Log?.Invoke(note);
            Result = "success";
            return;
        }
        NPC g = GuideHomeTask.Guide;
        // Dead: he comes back by day in his last room (WorldGen.SpawnTownNPC tries TownManager's room first; under the
        // surface it does not move him for a player near), so the pilot keeps off along the row, out of the room's range.
        // The Guide gone with the Wall in the world (his death spawned it: Main.wofNPCIndex is set on the Wall's first AI tick,
        // after the tick he died; rs2: 6 runs logged "no Guide" with the Wall up): the summon, a success.
        if (g == null && NPC.AnyNPCs(NPCID.WallofFlesh)) { note = "the wall is up (the Guide gone)"; Result = "success"; return; }
        if (g == null && phase != Phase.Wait) { Result = "fail: no Guide"; return; }
        if (phase != Phase.Wait && phaseTicks > 14400) { Result = $"fail: {phase} took 4 minutes"; return; }
        Point h = HellHouseTask.House.Value;
        RowPlan r = plan();
        int side = HellHouseTask.RowSide != 0 ? HellHouseTask.RowSide : HellHouseTask.LongSide(r);
        switch (phase)
        {
            case Phase.Wait:
                if (g != null && InHouse(g))
                {
                    if (Guard != null && Guard.Release(p, this)) return;
                    Set(Phase.Fill);
                    return;
                }
                if (g == null && phaseTicks % 1800 == 1) Nav.Log?.Invoke("guide_lava: no Guide (dead): waiting off the row for his respawn");
                // By day he does not go home (AI_007: night, rain, an eclipse or a slime rain only): off along the row
                // until dusk, then 90 s more (wg_s47_2: assigned at noon, the step gave up and the doll hunt died). A
                // route that assigns him at the hell house's build has him home long before.
                // Dead at night he has all of the next day to come back in: g3-g5, 4 of 13 failed summons gave up after 90 s of a night.
                if (waitLimit == 0) waitLimit = (Main.dayTime ? (int)(54000 - Main.time) : g == null ? (int)(32400 - Main.time) + 18000 : 0) + 5400;
                if (waitLimit > 54000 + 5400) { Result = $"fail: the Guide is not in the hell house (at {g?.Center / 16f})"; return; }
                // Off along the row, out of his and the home's screen, until he is home.
                // Flag fill_on_descent: at the row's start by the front door, where the pour is (wg1_f14_s55_6: 80 along a
                // 34-cell short row is off its end in the open, dead there among 28 threats waiting for him).
                // Still far off (on the surface: hl_home's vent dropped his home), he teleports home only on a night with
                // the home off every screen (NPC.AI_007): then 80 along, as before (wg2: 5 of 20 "did not come home" from
                // the door, the Guide at the surface spawn).
                bool far = g == null || Vector2.Distance(g.Center, new Vector2(h.X * 16 + 80, h.Y * 16)) > 100 * 16;
                int away = BucketFirst && !far ? r.Start : r.Start + side * 80;
                // Flag guide_wait_inside: in the house (he comes home with the pilot there only if he is already near: far
                // off, the 80 along as before, off his home's screen).
                if (WaitInside && BucketFirst && !far)
                {
                    if (PilotIn(p)) { Brake(p); idling = true; }
                    else
                    {
                        if (Nav.Goal is not BoxGoal ib || ib.X0 != h.X + 3) Nav.SetGoal(new BoxGoal(h.X + 3, h.Y - 1, h.X + 6, h.Y - 1));
                        Nav.Control(p);
                    }
                    if (phaseTicks > waitLimit) Result = g == null ? "fail: the Guide did not respawn" : $"fail: the Guide did not come home ({g.Center / 16f}, home {g.homeTileX},{g.homeTileY})";
                    return;
                }
                // Arrived, a guarded run waits in the guard's box there (Guard.Idle) instead of in the open.
                if (idling && Guard != null) Guard.Idle(p, this);
                else
                {
                    if (Nav.Goal is not BoxGoal b || b.X0 != away) Nav.SetGoal(new BoxGoal(away, r.RowAt(away) - 1, away, r.RowAt(away) - 1));
                    Nav.Control(p);
                    if (Nav.Arrived || Nav.Failure != null)
                    {
                        idling = true;
                        Brake(p);
                    }
                }
                if (phaseTicks > waitLimit) Result = g == null ? "fail: the Guide did not respawn" : $"fail: the Guide did not come home ({g.Center / 16f}, home {g.homeTileX},{g.homeTileY})";
                return;
            case Phase.Fill:
                if (Bag.Count(p, ItemID.LavaBucket) > 0) { Set(SealFirst && !sealedIn ? Phase.Seal : Phase.Pour); return; }
                // The WR comes with the bucket full (docs/kb/wr_runs/wof/reference.md: one pour, the empty bucket after it);
                // the route fills it at the row (w_fill). The first bucket missing is a bug of the route, not a fill here
                // (wr2: 7 of 10 "Fill took 2 minutes" in the hell's open with the Guide waiting). A second bucket (pours > 0)
                // only from the row's own lava, 20 s.
                // Empty with an Empty Bucket held (a reload after the pour: the rolling checkpoint holds the poured bucket,
                // bs2_f18_s55_6_2 then failed "no Lava Bucket" on every try): filled again the w_fill way, 90 s at most.
                if (BucketFirst && Bag.Find(p, it => it.type == ItemID.EmptyBucket) >= 0)
                {
                    if (refill == null)
                    {
                        refill = new LavaFillTask(plan) { Combat = Combat };
                        refill.Nav.Threats = Nav.Threats;
                        refill.Nav.Log = Nav.Log;
                        refill.Start(p);
                    }
                    if (refill.Result == null) { refill.Control(p); return; }
                    if (refill.Result != "success") { Result = $"fail: bucket {pours + 1} not refilled ({refill.Result})"; return; }
                    refill = null;
                    return;
                }
                if (BucketFirst) { Result = "fail: no bucket at the pour"; return; }
                int bucket = Bag.Find(p, it => it.type == ItemID.EmptyBucket);
                if (bucket < 0) { Result = "fail: no Empty Bucket"; return; }
                if (lava.X < 0)
                {
                    lava = RowLava(r, side);
                    if (lava.X < 0) lava = NearestLava(h, 60);
                    if (lava.X < 0) { Result = "fail: no lava within 60 tiles of the hell house"; return; }
                    Nav.Log?.Invoke($"bucket at the lava {lava}");
                }
                if (!Navigator.InReach(p, lava))
                {
                    // From the row over it (a bucket reaches liquid through the row's block; wl_s47_1: lava under the
                    // house's floor had no way to it).
                    int sy = r.RowAt(lava.X) - 1;
                    bool fromRow = lava.Y > sy && lava.Y - sy <= 5 && lava.X > Math.Min(r.X0, r.X1) && lava.X < Math.Max(r.X0, r.X1);
                    if (Nav.Goal is not BoxGoal fb || fb.X0 != lava.X - (fromRow ? 1 : 3))
                        Nav.SetGoal(fromRow ? new BoxGoal(lava.X - 1, sy, lava.X + 1, sy) : new BoxGoal(lava.X - 3, lava.Y - 6, lava.X + 3, lava.Y - 1));
                    Nav.Control(p);
                    if (Nav.Failure != null && ++waits > 6) Result = $"fail: cannot reach the lava at {lava}: {Nav.Failure}";
                    return;
                }
                Brake(p);
                if (Main.tile[lava.X, lava.Y].LiquidAmount == 0 || Main.tile[lava.X, lava.Y].LiquidType != LiquidID.Lava) { lava = new(-1, -1); return; }
                UseAt(p, bucket, lava);
                return;
            case Phase.Seal:
                if (Seal(p, g, r)) Set(Phase.Pour);
                return;
            case Phase.Chase:
            {
                if (g.lavaWet) { poured = true; pourTick = Tick; Set(Phase.Pour); return; }
                // Back in the house with a full bucket: the pour from the door again.
                if (InHouse(g)) { poured = Bag.Count(p, ItemID.LavaBucket) == 0; pourTick = Tick; Set(Phase.Pour); return; }
                int lb = Bag.Find(p, it => it.type == ItemID.LavaBucket);
                if (lb < 0)
                {
                    if (refill == null)
                    {
                        refill = new LavaFillTask(plan) { Combat = Combat };
                        refill.Nav.Threats = Nav.Threats;
                        refill.Nav.Log = Nav.Log;
                        refill.Start(p);
                    }
                    if (refill.Result == null) { refill.Control(p); return; }
                    if (refill.Result != "success") { Result = $"fail: chase bucket not refilled ({refill.Result})"; return; }
                    refill = null;
                    return;
                }
                // His feet cell (the lava takes the cell he stands in), from within the bucket's reach beside him.
                var at = new Point((int)(g.Center.X / 16f), (int)(g.Bottom.Y / 16f) - 1);
                if (!Navigator.InReach(p, at) || !Navigator.Grounded(p))
                {
                    int gx = at.X, gy = (int)Math.Round(g.Bottom.Y / 16f) - 1;
                    if (Nav.Goal is not BoxGoal cg || Math.Abs(cg.X0 - (gx - 3)) > 2 || Nav.Failure != null)
                        Nav.SetGoal(new BoxGoal(gx - 3, gy - 2, gx + 3, gy));
                    Nav.Control(p);
                    if (Nav.Failure != null && ++waits > 12) Result = $"fail: cannot get to the Guide at {g.Center / 16f}: {Nav.Failure}";
                    return;
                }
                Brake(p);
                UseAt(p, lb, at);
                if (Bag.Count(p, ItemID.LavaBucket) == 0 || phaseTicks % 30 == 29)
                {
                    Nav.Log?.Invoke($"guide_lava: chase pour at {at} (Guide {g.Center / 16f} life {g.life})");
                    if (Bag.Count(p, ItemID.LavaBucket) == 0) { poured = true; pourTick = Tick; Set(Phase.Pour); }
                }
                return;
            }
            case Phase.Pour:
            {
                // From outside the front door into the room's first cell: the lava runs over the floor to the Guide, the
                // door shuts on it, and the pilot steps off along the row (wm_s47_2 / wn_s47_3: poured from inside, it ran
                // out of the open door onto the start cell, and the fight began there at 102/160 life, dead in 6-13 s).
                if (HellHouseTask.FightDoor is not (int dx, int top, int outDir)) { Result = "fail: no front door"; return; }
                int lb = Bag.Find(p, it => it.type == ItemID.LavaBucket);
                if (lb >= 0 && !poured)
                {
                    // Into the room cell nearest him that a bucket reaches from one cell outside the door, 4 in at most
                    // (ws_s47_1: poured into the cell by the door, it never reached him in his chair 3 cells further in).
                    var cell = new Point(dx - outDir, top + 2);
                    if (InHouse(g))
                    {
                        int gx = (int)(g.Center.X / 16f);
                        cell = new Point(outDir > 0 ? Math.Clamp(gx, dx - 4, dx - 1) : Math.Clamp(gx, dx + 1, dx + 4), top + 2);
                    }
                    int standX = dx + outDir;
                    bool there = Math.Abs(p.Center.X / 16f - (standX + 0.5f)) <= 0.8f;
                    // Flag fill_on_descent: from wherever by the front door's outside the Guide's cell is in the bucket's reach
                    // (the short row is up to 20 under the floor: wg/wr2 f14 s308 "Pour took 2 minutes" 9 under, arrived on the
                    // row); the row's start when the row is in reach, else the stair's or the shaft's top at the floor.
                    int floor = top + 3;
                    // The row at the door's floor (the house on the bridge's start): the stand is on the row itself, where the
                    // fight starts (bf2_s55_5_2: poured from 4 rows up on the house's wall, the pilot then dropped off its far
                    // side into a pit under the row's level and the wall had it in 4 s).
                    bool rowAtDoor = Math.Abs(r.RowAt(dx + outDir) - floor) <= 1;
                    if (BucketFirst)
                    {
                        if (InHouse(g)) cell = new Point((int)(g.Center.X / 16f), top + 2);
                        there = Navigator.Grounded(p) && (p.Center.X / 16f - (dx + 0.5f)) * outDir > 0.5f && (p.Center.X / 16f - (dx + 0.5f)) * outDir < 4.5f
                            && (!rowAtDoor || Math.Abs(p.Bottom.Y / 16f - r.RowAt((int)(p.Center.X / 16f))) < 0.6f);
                    }
                    while (there && !Navigator.InReach(p, cell) && cell.X != dx - outDir) cell.X += outDir;
                    // Flag guide_wait_inside: inside with him until he stands within 4 of the front door (the reach of a bucket
                    // from one cell outside it), 30 s at most, then out of the door to pour.
                    if (WaitInside && BucketFirst && PilotIn(p) && InHouse(g) && Math.Abs(g.Center.X / 16f - (dx + 0.5f)) > 4.5f && pourWait < 1800)
                    {
                        Brake(p);
                        if (pourWait++ % 300 == 0) Nav.Log?.Invoke($"pour: inside with the Guide ({g.Center / 16f}) until he is by the front door {dx}");
                        return;
                    }
                    if (!there || !Navigator.InReach(p, cell))
                    {
                        if (BucketFirst)
                        {
                            int a = dx + outDir, b2 = dx + outDir * 3;
                            int y0 = rowAtDoor ? r.RowAt(a) - 1 : floor - 4, y1 = rowAtDoor ? r.RowAt(a) - 1 : floor + 2;
                            if (Nav.Goal is not BoxGoal pb2 || pb2.X0 != Math.Min(a, b2) || pb2.Y0 != y0)
                                Nav.SetGoal(new BoxGoal(Math.Min(a, b2), y0, Math.Max(a, b2), y1));
                            Nav.Control(p);
                            if (Nav.Failure != null && ++waits > 6) Result = $"fail: cannot get by the front door: {Nav.Failure}";
                            if (phaseTicks % 300 == 1) Nav.Log?.Invoke($"pour: to the door {dx},{floor} pilot {p.Center / 16f} cell {cell} there {there} reach {Navigator.InReach(p, cell)}");
                            return;
                        }
                        if (Nav.Goal is not BoxGoal pb || pb.X0 != standX) Nav.SetGoal(new BoxGoal(standX, r.RowAt(standX) - 1, standX, r.RowAt(standX) - 1));
                        Nav.Control(p);
                        if (Nav.Failure != null && ++waits > 6) Result = $"fail: cannot get to the front door: {Nav.Failure}";
                        return;
                    }
                    Brake(p);
                    // Flag fill_on_descent: onto his own cell (the WR: the floor next to him, dead in a second); out of reach
                    // (deeper in than a bucket reaches from outside), up to 30 s for him to come nearer, then the nearest cell.
                    if (BucketFirst && InHouse(g) && cell.X != (int)(g.Center.X / 16f) && pourWait++ < 1800)
                    {
                        if (pourWait % 300 == 1) Nav.Log?.Invoke($"pour: waiting for the Guide ({g.Center / 16f}) in reach, nearest cell {cell}");
                        return;
                    }
                    // The front door shut first, the lava poured through it (a bucket needs no way through): an open door
                    // swung in does not shut on the Guide or the lava's cell (WorldGen.CloseDoor: Collision.EmptyTile over
                    // its cells), and he walked out of it (wu_s47_1/9).
                    if (ShutFirst && Main.tile[dx, top].HasTile && Main.tile[dx, top].TileType == TileID.OpenDoor && phaseTicks < 1800)
                    {
                        Navigator.Aim(new Point(dx, top + 1));
                        p.controlUseTile = phaseTicks % 2 == 1;
                        if (phaseTicks % 20 == 19) WorldGen.CloseDoor(dx, top);
                        return;
                    }
                    UseAt(p, lb, cell);
                    if (phaseTicks % 60 == 1) Nav.Log?.Invoke($"lava into the room at {cell} (Guide {g.Center / 16f}, life {g.life}) from {p.Center / 16f}");
                    return;
                }
                if (lb < 0 && !poured)
                {
                    poured = true;
                    pours++;
                    pourTick = Tick;
                }
                // One bucket spreads thin over the floor (wr_s47_1: he walked out of the shut front door at 181 of 250):
                // while he lives in the house out of the lava 4 s on, another bucket, 3 in all.
                if (poured && pours < 3 && Tick - pourTick > 240 && InHouse(g) && !g.lavaWet && Bag.Count(p, ItemID.EmptyBucket) > 0)
                {
                    Nav.Log?.Invoke($"guide_lava: bucket {pours + 1} (Guide {g.Center / 16f} life {g.life})");
                    poured = false;
                    lava = new(-1, -1);
                    Set(Phase.Fill);
                    return;
                }
                // Out of the house alive 4 s after a pour (rh2: on 5 runs he walked out of the back door at 140-165 of 250 and
                // healed on the row while the step waited out its 2 minutes): after him, a bucket onto his own cell, 3 at most.
                // Only after a pour: the wall spawns only for a death with his hitbox in lava (NPC.checkDead), and a bucket on
                // him in the open before one (gd2: from the Wait, he walked out of it and burned to death, "no Guide" on 7 of 15).
                if (BucketFirst && poured && chases < 3 && Tick - pourTick > 240 && g.active && g.life > 0 && !InHouse(g) && !g.lavaWet
                    && Bag.Find(p, it => it.type is ItemID.EmptyBucket or ItemID.LavaBucket) >= 0)
                {
                    chases++;
                    Nav.Log?.Invoke($"guide_lava: the Guide out of the house at {g.Center / 16f} life {g.life}: after him (chase {chases})");
                    Set(Phase.Chase);
                    return;
                }
                // The door shut on it (the headless right click: WorldGen.CloseDoor), then off along the row and healed.
                Tile d = Main.tile[dx, top];
                if (d.HasTile && d.TileType == TileID.OpenDoor && shutTries++ < (ShutFirst ? 1200 : 120))
                {
                    Brake(p);
                    Navigator.Aim(new Point(dx, top + 1));
                    p.controlUseTile = shutTries % 2 == 1;
                    if (shutTries % 20 == 19) WorldGen.CloseDoor(dx, top);
                    return;
                }
                int off = dx + outDir * 8;
                if (Nav.Goal is not BoxGoal ab || ab.X0 != off) Nav.SetGoal(new BoxGoal(off, r.RowAt(off) - 1, off, r.RowAt(off) - 1));
                if (!Nav.Arrived) Nav.Control(p); else Brake(p);
                if (p.statLife < p.statLifeMax2 * 0.75f && !p.HasBuff(BuffID.PotionSickness) && p.potionDelay == 0 && p.QuickHeal_GetItemToUse() != null) p.QuickHeal();
                if (phaseTicks % 120 == 1) Nav.Log?.Invoke($"poured; door {(Main.tile[dx, top].TileType == TileID.ClosedDoor ? "shut" : "open")}, Guide {g.Center / 16f} life {g.life}, pilot {p.statLife}/{p.statLifeMax2}");
                return;
            }
        }
    }

    /// <summary>
    /// The front doorway walled up before the bucket: the door picked out (shut, or swung either way) and a block in each
    /// of its 3 cells, from two cells outside it. Without it the lava ran over the floor, he walked out of the open door
    /// (a door swung in does not shut on him or the lava: WorldGen.CloseDoor) and stood on the row at 250 life until the
    /// step gave up (abA/B/C_s47: 11 of 60 runs "Pour took 2 minutes", the rest of the long pours dead to the hell's
    /// flyers). Waits while he stands within a column of the doorway. True when sealed (or given up after 60 s).
    /// </summary>
    private bool Seal(Player p, NPC g, RowPlan r)
    {
        if (HellHouseTask.FightDoor is not (int dx, int top, int outDir)) return true;
        if (phaseTicks > 3600) { Nav.Log?.Invoke("guide_lava: seal given up"); return true; }
        Point? door = null, next = null;
        for (int x = dx - 1; x <= dx + 1 && door == null; x++)
            for (int y = top; y <= top + 2; y++)
                if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType is TileID.OpenDoor or TileID.ClosedDoor) { door = new Point(x, y); break; }
        for (int y = top; y <= top + 2 && door == null; y++)
            if (!Navigator.SolidTile(dx, y)) { next = new Point(dx, y); break; }
        if (door == null && next == null) { sealedIn = true; Nav.Log?.Invoke($"guide_lava: doorway {dx} sealed (Guide {g.Center / 16f})"); return true; }
        int sx = dx + outDir * 2;
        if (Math.Abs(p.Center.X / 16f - (sx + 0.5f)) > 0.8f)
        {
            if (Nav.Goal is not BoxGoal bg || bg.X0 != sx) Nav.SetGoal(new BoxGoal(sx, r.RowAt(sx) - 1, sx, r.RowAt(sx) - 1));
            Nav.Control(p);
            if (Nav.Failure != null && ++waits > 6) { Nav.Log?.Invoke($"guide_lava: seal: cannot stand at {sx}: {Nav.Failure}"); return true; }
            return false;
        }
        Brake(p);
        // Not on him: the block would wall him into the doorway, out of the room's lava.
        if (!InHouse(g) || (dx - g.Center.X / 16f) * outDir < 1.5f) return false;
        Point q = door ?? next.Value;
        if (phaseTicks % 300 == 1) Nav.Log?.Invoke($"guide_lava: seal {(door != null ? "door out at" : "block at")} {q} (Guide {g.Center / 16f})");
        if (door != null)
        {
            if (p.itemAnimation > 0 && p.selectedItem != Kit.PickSlot) return false;
            UseAt(p, Kit.PickSlot, q);
            return false;
        }
        int block = Bag.FindBlock(p);
        if (block < 0) { Nav.Log?.Invoke("guide_lava: seal: no blocks"); return true; }
        if (p.itemAnimation > 0 && p.selectedItem != block) return false;
        UseAt(p, block, q);
        return false;
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
        waits = 0;
        Nav.Log?.Invoke($"guide_lava: {ph}");
    }

    /// <summary>
    /// Lava under the laid row on its long side within 40 cells of the start, at most 3 rows under the feet there (a
    /// bucket's reach from the row, Player.tileRangeY 4 from the body's bottom tile; wr2_f14_s308_4/9: 4 under, "arrived"
    /// over it until "Fill took 2 minutes"): the nearest. (-1,-1) if none.
    /// </summary>
    internal static Point RowLava(RowPlan r, int side)
    {
        for (int k = 2; k <= 40; k++)
        {
            int x = r.Start + side * k, row = r.RowAt(x);
            if (!Navigator.SolidTile(x, row)) continue;
            for (int y = row + 1; y <= row + 3; y++)
            {
                Tile t = Main.tile[x, y];
                if (t.HasTile && Main.tileSolid[t.TileType]) break;
                if (t.LiquidAmount >= 200 && t.LiquidType == LiquidID.Lava) return new Point(x, y);
            }
        }
        return new Point(-1, -1);
    }

    /// <summary>The nearest lava cell (full enough to fill a bucket) within `range` tiles of the house, a dry cell over it.</summary>
    internal static Point NearestLava(Point h, int range)
    {
        Point best = new(-1, -1);
        float bd = float.MaxValue;
        for (int x = h.X - range; x <= h.X + range; x++)
            for (int y = h.Y - 10; y <= h.Y + 25; y++)
            {
                Tile t = Main.tile[x, y], up = Main.tile[x, y - 1];
                if (t.HasTile && Main.tileSolid[t.TileType] || t.LiquidAmount < 200 || t.LiquidType != LiquidID.Lava) continue;
                if (up.LiquidAmount > 0) continue;
                // Not the poured lava in the room (ws_s47_1: the second bucket scooped up the first, by the door).
                if (x >= h.X - 1 && x <= h.X + 10 && y >= h.Y - 5 && y <= h.Y + 1) continue;
                float d = Math.Abs(x - (h.X + 5)) + Math.Abs(y - h.Y) * 1.5f;
                if (d < bd) { bd = d; best = new Point(x, y); }
            }
        return best;
    }

    public override bool UsesItem => phase is Phase.Fill or Phase.Seal or Phase.Pour or Phase.Chase;
    public override object Detail => new { phase = phase.ToString(), lava = new[] { lava.X, lava.Y }, note };
}

/// <summary>
/// The Lava Bucket filled before the pour (route step lava_fill, flag fill_on_descent): from the laid row over its own
/// lava (RowLava), else the nearest lava within 40 tiles of the hell house with a dry cell over it, from a cell in the
/// bucket's reach. A lava cell the pilot stands by without reaching (2 s) is passed over for the next. 60 s at most.
/// </summary>
internal sealed class LavaFillTask(Func<RowPlan> plan) : Step
{
    private Point lava = new(-1, -1);
    private readonly System.Collections.Generic.HashSet<Point> passed = [];
    private int stuck, tries, pickTick;
    private string note;

    public override void Start(Player p)
    {
        if (Bag.Count(p, ItemID.LavaBucket) > 0) { Result = "success"; note = "already full"; return; }
        if (Bag.Find(p, it => it.type == ItemID.EmptyBucket) < 0) { Result = "fail: no Empty Bucket"; return; }
    }

    private Point Pick(Player p)
    {
        RowPlan r = plan();
        int side = HellHouseTask.RowSide != 0 ? HellHouseTask.RowSide : r != null ? HellHouseTask.LongSide(r) : 1;
        if (r != null)
            for (int k = 2; k <= 40; k++)
            {
                int x = r.Start + side * k, row = r.RowAt(x);
                if (!Navigator.SolidTile(x, row)) continue;
                for (int y = row + 1; y <= row + 3; y++)
                {
                    Tile t = Main.tile[x, y];
                    if (t.HasTile && Main.tileSolid[t.TileType]) break;
                    if (t.LiquidAmount >= 200 && t.LiquidType == LiquidID.Lava && !passed.Contains(new Point(x, y))) return new Point(x, y);
                }
            }
        Point c = HellHouseTask.House ?? Navigator.NodeOf(p);
        Point best = new(-1, -1);
        float bd = float.MaxValue;
        // 80 columns either way and 40 rows down (f16: "no lava within 40 tiles" on 3 of 19 fills, a dry landing).
        for (int x = c.X - 80; x <= c.X + 80; x++)
            for (int y = c.Y - 10; y <= c.Y + 40; y++)
            {
                if (!WorldGen.InWorld(x, y, 2)) continue;
                Tile t = Main.tile[x, y], up = Main.tile[x, y - 1];
                if (t.HasTile && Main.tileSolid[t.TileType] || t.LiquidAmount < 200 || t.LiquidType != LiquidID.Lava || up.LiquidAmount > 0) continue;
                if (passed.Contains(new Point(x, y))) continue;
                // Not the poured lava in the box.
                if (HellHouseTask.House is Point hb && x >= hb.X - 1 && x <= hb.X + 10 && y >= hb.Y - 5 && y <= hb.Y + 1) continue;
                float d = Math.Abs(x - p.Center.X / 16f) + Math.Abs(y - p.Center.Y / 16f) * 1.5f;
                if (d < bd) { bd = d; best = new Point(x, y); }
            }
        return best;
    }

    public override void Control(Player p)
    {
        Tick++;
        if (Result != null) return;
        if (Bag.Count(p, ItemID.LavaBucket) > 0)
        {
            // The use button let go and the bucket out of the hand: held, the full bucket pours itself back out on the next
            // use (wg1: w_fill "success", then "no Lava Bucket at the pour" on 4 of 11).
            p.controlUseItem = false;
            if (p.HeldItem.type == ItemID.LavaBucket && p.itemAnimation == 0) p.selectedItem = Kit.PickSlot;
            if (p.itemAnimation > 0 || p.HeldItem.type == ItemID.LavaBucket) return;
            Result = "success"; note = $"filled at {lava} in {Tick / 60f:F1} s"; Nav.Log?.Invoke("lava fill: " + note); return;
        }
        if (Tick > 5400) { Result = $"fail: no lava filled in 90 s (last {lava}, {passed.Count} passed over)"; return; }
        // Out of reach 10 s after it was picked: the next (gd_s47_1_1: lava 23 rows under the row, the navigator neither arrived
        // nor failed, "0 passed over" at 90 s).
        if (lava.X >= 0 && !Navigator.InReach(p, lava) && Tick - pickTick > 600)
        {
            passed.Add(lava);
            note = $"passed over {lava} (out of reach for 10 s)";
            lava = new(-1, -1);
        }
        if (lava.X < 0 || Main.tile[lava.X, lava.Y].LiquidAmount == 0 || Main.tile[lava.X, lava.Y].LiquidType != LiquidID.Lava)
        {
            lava = Pick(p);
            pickTick = Tick;
            stuck = 0;
            if (lava.X < 0) { Result = "fail: no lava within 80 tiles"; return; }
            Nav.Log?.Invoke($"lava fill: the lava at {lava}, pilot {p.Center / 16f}");
        }
        int bucket = Bag.Find(p, it => it.type == ItemID.EmptyBucket);
        if (bucket < 0) { Result = "fail: no Empty Bucket"; return; }
        if (!Navigator.InReach(p, lava))
        {
            // Stand 3-4 rows over the lava (the bucket's reach is 4 rows from the body's bottom tile): from 1 row up a hit knocked
            // the pilot in (f23: 7 of 9 w_fill deaths in lava, at the edge it filled from).
            if (Nav.Goal is not BoxGoal b || b.X0 != lava.X - 2)
                Nav.SetGoal(new BoxGoal(lava.X - 2, lava.Y - 4, lava.X + 2, lava.Y - 3));
            Nav.Control(p);
            if ((Nav.Arrived || Nav.Failure != null) && ++stuck > 120)
            {
                passed.Add(lava);
                note = $"passed over {lava} ({Nav.Failure ?? "arrived out of reach"})";
                lava = new(-1, -1);
            }
            return;
        }
        Brake(p);
        UseAt(p, bucket, lava);
        if (++tries % 60 == 0) { passed.Add(lava); lava = new(-1, -1); }
    }

    public override bool UsesItem => true;
    public override object Detail => new { lava = new[] { lava.X, lava.Y }, passed = passed.Count, note };
}

/// <summary>
/// The kit check before a fight (type "require"): each key of `items` is a set of alternatives ("LeadBow|IronBow")
/// one of which must be held. Missing ones are fixed first: iron/lead ore for the bars they take (3 ore a bar), then
/// the craft; what is still missing after that is logged (wj_s47: Skeletron fought with the Wooden Bow, 160 life and
/// 1 defense because the bow step found no anvil and too little ore). Worn counts (f2_s47: the Lead Helmet crafted and
/// worn in hl_house was "missing", and k_kit mined ore for another for up to 900 s).
/// </summary>
internal sealed class KitTask(System.Collections.Generic.Dictionary<string, int> items) : Step
{
    private int[][] groups;
    private System.Collections.Generic.List<int[]> missing;
    private TaskExec sub;
    private int craftAt = -1;
    private string note;

    /// <summary>Iron/lead bars an item of the kit takes (ore bows 7, helmets 15, the bucket 3).</summary>
    private static int Bars(int item) => item switch
    {
        ItemID.EmptyBucket => 3,
        _ when Lang.GetItemNameValue(item).EndsWith("Helmet") => 15,
        _ => 7,
    };

    public override void Start(Player p)
    {
        groups = [.. items.Keys.Select(k => k.Split('|').Select(Bag.Id).ToArray())];
        missing = [.. groups.Where(g => !g.Any(i => Bag.Owned(p, i) > 0))];
        if (missing.Count == 0) { Result = "success"; note = "kit held"; return; }
        int bars = missing.Sum(g => Bars(g[^1])) - Bag.Count(p, ItemID.IronBar) - Bag.Count(p, ItemID.LeadBar);
        int ore = Bag.Count(p, ItemID.IronOre) + Bag.Count(p, ItemID.LeadOre);
        note = $"missing {string.Join(", ", missing.Select(g => Bag.Name(g[^1])))}: {Math.Max(0, bars)} bars short, {ore} ore held";
        Nav.Log?.Invoke("kit: " + note);
        if (bars * 3 > ore)
            sub = TaskExec.Create(new ExploreTask { Name = "kit_ore", Type = "ore", Ores = ["lead", "iron"], Count = bars * 3 + 3, MaxSeconds = 900, Start = "continue" });
        else craftAt = 0;
        sub?.Start(p);
    }

    public override void Control(Player p)
    {
        Tick++;
        if (sub != null && sub.Result == null)
        {
            sub.Control(p);
            return;
        }
        if (craftAt < 0) craftAt = 0;
        else if (sub is Step st) Crafted.AddRange(st.Crafted);
        while (craftAt < missing.Count)
        {
            int[] g = missing[craftAt++];
            if (g.Any(i => Bag.Owned(p, i) > 0)) continue;
            sub = new CraftTask(g, 1, carry: true) { Combat = Combat };
            sub.Start(p);
            return;
        }
        var still = groups.Where(g => !g.Any(i => Bag.Owned(p, i) > 0)).Select(g => Bag.Name(g[^1])).ToList();
        note += still.Count == 0 ? "; fixed" : $"; still missing {string.Join(", ", still)}";
        Nav.Log?.Invoke("kit: " + note);
        Result = still.Count == 0 ? "success" : "fail: kit missing " + string.Join(", ", still);
    }

    public override bool UsesItem => sub?.UsesItem ?? false;
    public override object Detail => new { note };
}
