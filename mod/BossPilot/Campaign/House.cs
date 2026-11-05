using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// A row of town NPC rooms built from the inventory near the spawn point, each valid for WorldGen's room
/// check (StartRoomCheck/RoomNeeds/ScoreRoom): 8x4 interior with Wood Walls behind it, blocks for the
/// ceiling and the wall tops, the ground as the floor, a door in every wall column (closed doors are
/// room boundaries, so neighbours share them), a work bench, a chair and a torch per room. Rooms are
/// 9 columns apart (shared walls). The floor spot ScoreRoom picks lies mid-room, away from the doors.
/// Town NPCs move in by themselves (UpdateTime_SpawnTownNPCs, random tile updates on house walls);
/// the first free room goes to the homeless Guide.
/// Everything is placed by the player with the item in hand and in reach; the last outer door is
/// set from inside too, walking left to right; then the pilot opens the right door and walks out.
/// The hell house (HellHouseTask) is one such room at a given site with walls of its own kind, a bed in
/// the middle and no walk out.
/// prison (flag house_prison, the runners' build; user note on debug_s308: ours is slow and costs too much): Wood Platforms for
/// the ceiling and the side columns, no blocks, no doors. CheckRoom stops at a platform (tileSolid) and RoomNeeds counts one as
/// the door (Sets.RoomNeeds.CountsAsDoor), so the same 8x4 room stays valid with 60 cells; the ground stays the floor,
/// because ScoreRoom's home spot takes no solid-top tile. The background walls stay: SpawnTownNPC starts on a house wall cell.
/// </summary>
internal sealed class HouseTask(int rooms, string label = "house", Point? at = null, int wall = ItemID.WoodWall, bool bed = false, bool chairLeft = false, bool prison = false) : Step
{
    private const int Inner = 8, High = 4, Pitch = 9;
    private int x0, f;
    private bool sited;
    private readonly List<Job> jobs = [];
    private int jobIndex, jobTicks, tries, skipped, switchTicks;
    private bool repaired;
    private readonly List<Job> skippedJobs = [];
    private readonly Dictionary<int, int> standOffset = [];
    private readonly HashSet<Point> watched = [];
    private string note;
    private readonly List<object> checks = [];
    /// <summary>Controlled ticks by job kind (the ticks the combat layer took are not here).</summary>
    private readonly SortedDictionary<string, int> kindTicks = [];

    private enum Kind { Mine, Block, Wall, Object }

    private sealed class Job
    {
        public Kind Kind;
        public Point Cell;
        /// <summary>Object jobs: the item to place (its tile is checked at the cell).</summary>
        public int Item;
        /// <summary>Column to stand at (center), and whether outside the house.</summary>
        public int StandX;
        public int Requeued;
        /// <summary>Mine a floor tile that is sloped or half (it is refilled with a full block next).</summary>
        public bool Reshape;
        public override string ToString() => $"{Kind} {Bag.Name(Item)} {Cell}";
    }

    /// <summary>The first house (where the NPCs are waited for).</summary>
    public static Point? Site => Planned.Values.FirstOrDefault() is { Length: 3 } h ? new Point(h[0], h[1]) : null;

    private int Width => rooms * Pitch + 1;

    /// <summary>Each house segment's site (x0, floor row, rooms) by segment label: kept across attempts and checkpoints.</summary>
    public static Dictionary<string, int[]> Planned = [];

    public override void Start(Player p)
    {
        int want = rooms;
        if (Planned.TryGetValue(label, out int[] known) && known is { Length: 3 })
        {
            (x0, f, rooms) = (known[0], known[1], known[2]);
            sited = true;
        }
        if (!sited && at is Point a)
        {
            (x0, f) = (a.X, a.Y);
            sited = true;
        }
        // Fewer rooms if no site fits them all (the first try at any count, one room included: wrn1_s7 asked for 1
        // and the loop never searched).
        while (!sited && !Find() && rooms > 1) rooms--;
        if (!sited)
        {
            Result = $"fail: no site for {want} rooms near spawn";
            return;
        }
        Planned[label] = [x0, f, rooms];
        Plan(p);
    }

    /// <summary>
    /// Ground within 3 rows of one floor row over the house and two columns each side (bumps are dug out,
    /// dips filled), no liquid, out of hostile biomes; the most even site nearest the spawn point.
    /// Trees standing in the house are felled.
    /// </summary>
    private bool Find()
    {
        int w = Width;
        float best = float.MaxValue;
        // Away from the spawn point, where the Guide wanders (a solid block cannot go where an NPC stands).
        for (int r = 25; r < 340; r += 2)
        foreach (int start in new[] { Main.spawnTileX + r, Main.spawnTileX - r - w })
        {
            if (start < 60 || start + w > Main.maxTilesX - 60 || Arena.NearHostileBiome(start, start + w)) continue;
            var gs = new List<int>();
            bool ok = true;
            for (int x = start - 2; x <= start + w + 1 && ok; x++)
            {
                int g0 = Landmarks.GroundY(x);
                int gy = g0 < Main.worldSurface ? Arena.Ground(x, g0 - 2, g0 + 4) : -1;
                if (gy < 0) ok = false;
                else gs.Add(gy);
            }
            if (!ok) continue;
            var sorted = gs.OrderBy(v => v).ToList();
            int g = sorted[sorted.Count / 2];
            if (gs.Any(v => Math.Abs(v - g) > 3)) continue;
            // Level ground just outside both ends: the pilot walks out there and sets the last door from outside.
            if (Math.Abs(gs[0] - g) > 1 || Math.Abs(gs[1] - g) > 1 || Math.Abs(gs[^1] - g) > 1 || Math.Abs(gs[^2] - g) > 1) continue;
            for (int x = start; x < start + w && ok; x++)
            for (int y = g - High - 1; y <= g && ok; y++)
                if (Main.tile[x, y].LiquidAmount > 0) ok = false;
            if (!ok) continue;
            int trees = 0;
            for (int x = start - 3; x <= start + w + 2; x++)
                if (Main.tile[x, g - 1].HasTile && Main.tileAxe[Main.tile[x, g - 1].TileType]) trees++;
            float score = gs.Sum(v => Math.Abs(v - g)) * 4f + trees * 25f + r;
            if (score < best)
            {
                best = score;
                x0 = start;
                f = g;
                sited = true;
            }
        }
        return sited;
    }

    /// <summary>The ordered build list; done jobs are skipped when the task runs again after a death.</summary>
    private void Plan(Player p)
    {
        int w = Width;
        int Mid(int x) => Math.Clamp(x, x0 + 2, x0 + w - 3);
        // Clear the volume: natural blocks and plants inside the rooms and the ceiling row.
        for (int x = x0; x < x0 + w; x++)
        for (int y = f - High - 1; y < f; y++)
            jobs.Add(new Job { Kind = Kind.Mine, Cell = new(x, y), StandX = Mid(x) });
        // Floor (the ground, filled bottom-up where it dips), placed from solid floor two or more columns
        // away: a block never goes where the body stands.
        var level = new Dictionary<int, int>();
        for (int x = x0 - 6; x < x0 + w + 6; x++) level[x] = Arena.Ground(x, f - 4, f + 5);
        int FloorStand(int x)
        {
            for (int d = 2; d <= 5; d++)
                foreach (int c in new[] { x - d, x + d })
                    if (level.TryGetValue(c, out int gy) && gy >= 0 && gy <= f) return c;
            return x - 3;
        }
        for (int x = x0; x < x0 + w; x++)
        {
            int gy = level[x];
            // A sloped or half floor tile is no anchor for a door or a chair: replace it with a full block.
            Tile ft = Main.tile[x, f];
            if (ft.HasTile && (ft.IsHalfBlock || ft.Slope != Terraria.ID.SlopeType.Solid))
                jobs.Add(new Job { Kind = Kind.Mine, Cell = new(x, f), StandX = FloorStand(x), Reshape = true });
            for (int y = gy > f ? gy - 1 : f; y >= f; y--)
                jobs.Add(new Job { Kind = Kind.Block, Cell = new(x, y), StandX = FloorStand(x) });
        }
        // Background walls bottom-up (a wall needs a tile or wall next to it), then the wall tops and ceiling.
        for (int y = f - 1; y >= f - High; y--)
        for (int k = 0; k < rooms; k++)
        for (int i = 1; i <= Inner; i++)
            jobs.Add(new Job { Kind = Kind.Wall, Cell = new(x0 + k * Pitch + i, y), Item = wall, StandX = Mid(x0 + k * Pitch + i) });
        // The ceiling first, from a cell with a wall under it; the side columns come last (below).
        if (prison)
        {
            for (int x = x0 + 1; x <= x0 + w; x++)
            {
                int cx = x == x0 + w ? x0 : x;
                jobs.Add(new Job { Kind = Kind.Object, Cell = new(cx, f - High - 1), Item = ItemID.WoodPlatform, StandX = Mid(cx) });
            }
        }
        else
        {
            for (int j = 0; j <= rooms; j++)
                jobs.Add(new Job { Kind = Kind.Block, Cell = new(x0 + j * Pitch, f - High), StandX = Mid(x0 + j * Pitch + (j == rooms ? -2 : 2)) });
            for (int x = x0; x < x0 + w; x++)
                jobs.Add(new Job { Kind = Kind.Block, Cell = new(x, f - High - 1), StandX = Mid(x) });
        }
        // Furniture per room: work bench (2x1, origin left), chair (1x2, origin bottom), torch on the wall.
        for (int k = 0; k < rooms; k++)
        {
            int xa = x0 + k * Pitch;
            // chairLeft: mirrored, the chair 2 in from the left door (the hell box with its front door on the left: the Guide
            // sits where a bucket from outside that door reaches him; wg2_f14_s308_4: in his chair 7 in, the lava poured at
            // the door's cell, "bucket 2 not filled" on 9 of 20).
            jobs.Add(new Job { Kind = Kind.Object, Cell = new(xa + (chairLeft ? 7 : 1), f - 1), Item = ItemID.WorkBench, StandX = xa + 4 });
            jobs.Add(new Job { Kind = Kind.Object, Cell = new(xa + (chairLeft ? 2 : 7), f - 1), Item = ItemID.WoodenChair, StandX = xa + 5 });
            // A bed (4x2, origin its second column, bottom row) on columns 3..6 under the torch.
            if (bed) jobs.Add(new Job { Kind = Kind.Object, Cell = new(xa + 4, f - 1), Item = ItemID.Bed, StandX = xa + 2 });
        }
        // Torches make the rooms valid (RoomNeeds): last before the doors, so no NPC moves in mid-build.
        for (int k = 0; k < rooms; k++)
            jobs.Add(new Job { Kind = Kind.Object, Cell = new(x0 + k * Pitch + 4, f - 3), Item = ItemID.Torch, StandX = x0 + k * Pitch + 5 });
        // The side columns last, left to right, each from its right: a platform at foot height steps the pilot up the stack
        // (Collision.StepUp), so a finished column cannot be walked through (hp3: 20-40 s stalls crossing them, 1.3 s a platform
        // against the 10 ticks one takes), and past the bench, which stands on columns 1-2 and steps the pilot up too (hp5: 10-20 s a column);
        // the last one from outside, where the walk out starts.
        for (int j = 0; j <= rooms && prison; j++)
        for (int y = f - 1; y >= f - High; y--)
            jobs.Add(new Job { Kind = Kind.Object, Cell = new(x0 + j * Pitch, y), Item = ItemID.WoodPlatform, StandX = x0 + j * Pitch + (j < rooms ? 4 : 2) });
        // Doors, left to right from the room on their right; the last one from outside.
        for (int j = 0; j <= rooms && !prison; j++)
        {
            int xc = x0 + j * Pitch;
            jobs.Add(new Job { Kind = Kind.Object, Cell = new(xc, f - 3), Item = ItemID.WoodenDoor, StandX = j < rooms ? xc + 3 : xc - 3 });
        }
        note = $"house at {x0},{f}: {jobs.Count} jobs";
        Protect();
    }

    /// <summary>The house's blocks are not terrain for the navigator to dig through (NavGrid.Blacklist).</summary>
    public static void Protect()
    {
        foreach (int[] h in Planned.Values)
        {
            if (h is not { Length: 3 }) continue;
            int hx = h[0], hf = h[1], w = h[2] * Pitch + 1;
            for (int x = hx; x < hx + w; x++)
            for (int y = hf - High - 1; y <= hf; y++)
                NavGrid.Blacklist.Add(NavGrid.Key(x, y));
        }
    }

    private bool Done(Job j)
    {
        Tile t = Main.tile[j.Cell.X, j.Cell.Y];
        switch (j.Kind)
        {
            case Kind.Mine when j.Reshape:
                return !t.HasTile || !t.IsHalfBlock && t.Slope == Terraria.ID.SlopeType.Solid;
            case Kind.Mine:
                // Natural blocks and plants in the rooms go; the house's own tiles stay (a retry after a death).
                // Furniture counts as ours only on (or under) the cells planned for it; a station left
                // behind by an earlier craft is in the way like any other tile.
                // The door column holds only the door: a bench left there by a craft at the site (wrn12 seed 47) goes.
                return !t.HasTile || IsOurs(j.Cell) || t.TileType is TileID.ClosedDoor or TileID.OpenDoor && OurObjectCell(j.Cell)
                    || t.TileType is TileID.WorkBenches or TileID.Chairs or TileID.Torches or TileID.Beds && OurObjectCell(j.Cell) && (j.Cell.X - x0) % Pitch != 0
                    || !Main.tileSolid[t.TileType] && !Main.tileCut[t.TileType] && !Main.tileAxe[t.TileType] && !Main.tileFrameImportant[t.TileType];
            case Kind.Block:
                return Navigator.SolidTile(j.Cell.X, j.Cell.Y);
            case Kind.Wall:
                // A natural background wall is no house wall: with a hammer in the bag it is smashed and walled over.
                return t.WallType != WallID.None && (Main.wallHouse[t.WallType] || Bag.Find(Main.LocalPlayer, it => it.hammer > 0) < 0);
            default:
                int tile = ContentSamples.ItemsByType[j.Item].createTile;
                return t.HasTile && (t.TileType == tile || tile == TileID.ClosedDoor && t.TileType == TileID.OpenDoor);
        }
    }

    /// <summary>A cell our door, bench, chair or torch occupies.</summary>
    private bool OurObjectCell(Point c)
    {
        int k = (c.X - x0) % Pitch;
        if (k == 0) return c.Y >= f - 3 && c.Y <= f - 1; // door column
        return c.Y == f - 1 && (k is 1 or 2 or 7) || c.Y == f - 2 && k == 7 || c.Y == f - 3 && k == 4 || bed && c.Y >= f - 2 && c.Y <= f - 1 && k is >= 3 and <= 6;
    }

    /// <summary>Wall tops and ceiling blocks are this house's own, not obstacles.</summary>
    private bool IsOurs(Point c) => prison
        ? Main.tile[c.X, c.Y].TileType == TileID.Platforms && (c.Y == f - High - 1 || c.Y < f && (c.X - x0) % Pitch == 0)
        : c.Y == f - High - 1 || c.Y == f - High && (c.X - x0) % Pitch == 0;

    public override void Control(Player p)
    {
        Tick++;
        if (Result != null) return;
        while (jobIndex < jobs.Count && Done(jobs[jobIndex]))
        {
            jobIndex++;
            jobTicks = tries = 0;
        }
        if (jobIndex >= jobs.Count)
        {
            // A room invalid at the end with jobs skipped: those jobs once more, in their order (xf_s47_3/4: floor blocks over the
            // site's pit skipped for "no path: budget" or an NPC on the cell, the doors over them "did not take", 2-3 of 4 rooms).
            if (!repaired && skippedJobs.Count > 0 && Enumerable.Range(0, rooms).Any(k => !WorldGen.StartRoomCheck(x0 + k * Pitch + 4, f - 2) || !WorldGen.RoomNeeds(NPCID.Merchant)))
            {
                repaired = true;
                checks.Add(new { repair = skippedJobs.Count });
                foreach (Job j in skippedJobs) { j.Requeued = 2; jobs.Add(j); }
                skippedJobs.Clear();
                jobTicks = tries = 0;
                return;
            }
            if (at == null && !Leave(p)) return;
            Finish();
            return;
        }
        Job job = jobs[jobIndex];
        jobTicks++;
        string spent = job.Kind == Kind.Object ? Bag.Name(job.Item) : job.Kind.ToString();
        kindTicks[spent] = kindTicks.GetValueOrDefault(spent) + 1;
        // Diagnostics: a furniture cell of a later job taken by something else.
        foreach (Job o in jobs.Skip(jobIndex + 1))
            if (o.Kind == Kind.Object && o.Item == ItemID.WoodenChair && !watched.Contains(o.Cell) && Main.tile[o.Cell.X, o.Cell.Y].HasTile)
            {
                watched.Add(o.Cell);
                Nav.Log?.Invoke($"house: {o} cell taken by {TileID.Search.GetName(Main.tile[o.Cell.X, o.Cell.Y].TileType)} during job {job} (sel {p.selectedItem} {Bag.Name(p.HeldItem.type)} use {p.controlUseItem} anim {p.itemAnimation} target {Player.tileTargetX},{Player.tileTargetY} nav {Nav.Mode})");
            }
        Tile jt = Main.tile[job.Cell.X, job.Cell.Y];
        if (jt.HasTile && jt.TileType == TileID.Trees)
        {
            // Fell the whole tree from its lowest trunk tile (WorldGen.CheckTree drops everything above).
            int by = job.Cell.Y;
            while (Main.tile[job.Cell.X, by + 1].HasTile && Main.tile[job.Cell.X, by + 1].TileType == TileID.Trees) by++;
            if (by != job.Cell.Y)
            {
                jobs.Insert(jobIndex, new Job { Kind = Kind.Mine, Cell = new(job.Cell.X, by), StandX = job.StandX });
                return;
            }
        }
        // A plant, sapling or sunflower where a block goes: clear it first.
        bool clear = job.Kind == Kind.Mine || job.Kind == Kind.Block && jt.HasTile && !Navigator.SolidTile(job.Cell.X, job.Cell.Y);
        bool smash = job.Kind == Kind.Wall && jt.WallType != WallID.None;
        // A natural wall smashes only next to a wall-free or house-wall cell (Player.CanPlayerSmashWall): later,
        // once the walls placed around it give it one.
        if (smash && !Player.CanPlayerSmashWall(job.Cell.X, job.Cell.Y))
        {
            if (job.Requeued >= 40)
            {
                Skip(job, "natural wall with no open side");
                return;
            }
            job.Requeued++;
            Requeue(job);
            jobTicks = tries = 0;
            return;
        }
        int slot = job.Kind switch
        {
            _ when smash => Bag.Find(p, it => it.hammer > 0),
            _ when clear && jt.HasTile && Main.tileAxe[jt.TileType] => Bag.Find(p, it => it.axe > 0),
            _ when clear => Kit.PickSlot,
            Kind.Block => Bag.FindBlock(p),
            _ => Bag.Find(p, it => it.type == job.Item),
        };
        if (slot < 0)
        {
            Result = $"fail: out of {(job.Kind == Kind.Block ? "blocks" : Bag.Name(job.Item))} at {job}";
            return;
        }
        // The last door: stand outside the right end (the house is closed once it is in).
        // All doors are set from inside (the last one from its own room); the pilot then opens it and leaves.
        bool outside = false;
        int standX = outside ? x0 + Width + 1 : job.StandX + standOffset.GetValueOrDefault(jobIndex);
        int boost = p.inventory[slot].tileBoost; // copper/tin tools reach one tile less
        // In reach from where the pilot stands is enough (bx1: the build was 76 s of the 145 of a built hell house against
        // the WR's 14 s ring, much of it walking to each job's own stand column); the stand column only when out of reach.
        bool there = Navigator.Grounded(p) && Navigator.InReach(p, job.Cell, boost)
            && (Math.Abs(p.Center.X - (standX * 16 + 8)) < 3 * 16f || job.Kind != Kind.Mine && jobTicks < 1200 && SameRoom(p, standX));
        // Blocks and doors never go where the body is: step aside first.
        bool solidJob = job.Kind == Kind.Block || job.Kind == Kind.Object && job.Item is ItemID.WoodenDoor or ItemID.WoodPlatform;
        var cellBox = new Rectangle(job.Cell.X * 16 - 2, job.Cell.Y * 16, 20, job.Item == ItemID.WoodenDoor ? 48 : 16);
        if (solidJob && there && p.Hitbox.Intersects(cellBox))
        {
            there = false;
            int away = p.Center.X >= job.Cell.X * 16 + 8 ? 1 : -1;
            standOffset[jobIndex] = standOffset.GetValueOrDefault(jobIndex) + away * 2;
            standX = (outside ? x0 + Width + 1 : job.StandX) + standOffset[jobIndex];
        }
        if (!there)
        {
            // Inside, the floor is f; outside, wherever the ground is.
            int gy = outside ? Arena.Ground(standX, f - 6, f + 6) : f;
            if (gy < 0) gy = f;
            if (Nav.Goal is not BoxGoal b || b.X0 != standX - 1)
                Nav.SetGoal(new BoxGoal(standX - 1, gy - 1, standX - 1, gy - 1));
            Nav.Control(p);
            if (Nav.Failure != null || jobTicks > 1800) Skip(job, Nav.Failure ?? "cannot get there");
            // Reach with this tool, from a little closer than the stand column when it falls short.
            else if (jobTicks > 600 && Nav.Arrived) standOffset[jobIndex] = Math.Sign(job.Cell.X - standX);
            return;
        }
        Brake(p);
        if (!Navigator.InReach(p, job.Cell, boost))
        {
            Skip(job, "out of reach");
            return;
        }
        // A solid tile cannot go where an NPC stands (Collision.EmptyTile: the Guide, a bunny): later.
        bool isDoor = job.Item == ItemID.WoodenDoor;
        if (solidJob && Main.npc.Any(n => n.active && n.Hitbox.Intersects(cellBox)))
        {
            // Doors keep their order (the house closes behind the last one): wait for the NPC to move on.
            if (isDoor && jobTicks < 3600)
            {
                tries = 0;
                return;
            }
            if (isDoor || job.Requeued >= 6)
            {
                Skip(job, "an NPC keeps standing there");
                return;
            }
            job.Requeued++;
            Requeue(job);
            jobTicks = tries = 0;
            return;
        }
        // Switching items: let the last use end with the button up first (an auto-reusing bench would
        // otherwise land on the next cell).
        if (p.HeldItem.type != p.inventory[slot].type && (p.itemAnimation > 0 || switchTicks++ < 2))
            return;
        switchTicks = 0;
        if (tries == 0 && job.Kind == Kind.Object)
            Nav.Log?.Invoke($"house: {job} with slot {slot} ({Bag.Name(p.inventory[slot].type)}), held {p.selectedItem} ({Bag.Name(p.HeldItem.type)}) anim {p.itemAnimation} at {p.position / 16f}");
        // A plain block left in an object's cell (gc1_f8_s308_5_2: the bed's cell held Stone, a skipped floor job):
        // mined out first.
        if (job.Kind == Kind.Object && jt.HasTile && Main.tileSolid[jt.TileType] && !Main.tileFrameImportant[jt.TileType])
        {
            if (p.itemAnimation > 0 && p.selectedItem != Kit.PickSlot) return;
            UseAt(p, Kit.PickSlot, job.Cell);
            return;
        }
        // Object cells are their placement origins (bench: left, chair: bottom, door: top).
        UseAt(p, slot, job.Cell);
        if (job.Item == ItemID.WoodenChair && tries < 25)
            Nav.Log?.Invoke($"house tick: job {job} slot {slot} sel {p.selectedItem} held {Bag.Name(p.HeldItem.type)} use {p.controlUseItem} anim {p.itemAnimation} time {p.itemTime} target {Player.tileTargetX},{Player.tileTargetY} mouse {Main.mouseItem.type} cell {Main.tile[job.Cell.X, job.Cell.Y].TileType}/{Main.tile[job.Cell.X, job.Cell.Y].HasTile}");
        // A copper axe needs a dozen swings per trunk tile (axe power 7 x 1.2 per hit, 100 to break).
        if (++tries > (Main.tileAxe[jt.TileType] && jt.HasTile ? 1500 : 240))
        {
            // The bed (4 wide on the floor) somewhere else in the room before giving up (gc1: "no bed in the house" on
            // 8 attempts, the bed's footprint over a gap or the pilot): one column on, 4 times.
            if (job.Item == ItemID.Bed && job.Requeued < 4)
            {
                job.Requeued++;
                int lo = x0 + 2, hi = x0 + Width - 4;
                job.Cell = new Point(job.Cell.X + 1 > hi ? lo : job.Cell.X + 1, job.Cell.Y);
                job.StandX = job.Cell.X < x0 + Width / 2 ? job.Cell.X + 3 : job.Cell.X - 2;
                standOffset.Remove(jobIndex);
                tries = jobTicks = 0;
                Nav.Log?.Invoke($"house: the bed tries {job.Cell}");
                return;
            }
            Tile c = Main.tile[job.Cell.X, job.Cell.Y];
            Tile up = Main.tile[job.Cell.X, job.Cell.Y - 1], down = Main.tile[job.Cell.X, job.Cell.Y + (job.Item == ItemID.WoodenDoor ? 3 : 1)];
            Skip(job, $"did not take: cell {(c.HasTile ? TileID.Search.GetName(c.TileType) : "-")} f{c.TileFrameX},{c.TileFrameY} wall {c.WallType}, held {Bag.Name(p.HeldItem.type)}, "
                + $"above {(up.HasTile ? TileID.Search.GetName(up.TileType) : "-")} below {(down.HasTile ? TileID.Search.GetName(down.TileType) : "-")}, "
                + $"pilot {p.position.X / 16f:F1},{p.position.Y / 16f:F1}, target {Player.tileTargetX},{Player.tileTargetY}, anim {p.itemAnimation}");
        }
    }

    /// <summary>Retry a job later, but before the doors (each one seals the room behind it).</summary>
    private void Requeue(Job job)
    {
        jobs.RemoveAt(jobIndex);
        // A wall waiting for the hammer goes before the furniture: smashing a wall drops the torch on it.
        int doors = jobs.FindIndex(jobIndex, j => job.Kind == Kind.Wall ? j.Kind == Kind.Object : j.Item == ItemID.WoodenDoor);
        if (job.Item == ItemID.WoodenDoor || doors < 0) jobs.Add(job);
        else jobs.Insert(doors, job);
    }

    private void Skip(Job job, string why)
    {
        // A door once more too (f18_s47_1: the last door's walk "no path: budget", skipped, the room's doorway a hole:
        // HoleInWallIsTooBig, no room for the Demolitionist, x_grenades timed out).
        if (job.Requeued < (job.Item == ItemID.WoodenDoor ? 1 : 2))
        {
            // Once more at the end of the list (what blocked it may be gone by then).
            job.Requeued++;
            Requeue(job);
            jobTicks = tries = 0;
            return;
        }
        skipped++;
        checks.Add(new { skipped = job.ToString(), why });
        if (!repaired) skippedJobs.Add(job);
        // Missing walls or furniture make the room invalid; the check at the end says which.
        jobIndex++;
        jobTicks = tries = 0;
    }

    /// <summary>
    /// The pilot inside the house, in the room of the job's stand column (rooms split at the inner walls). From anywhere
    /// in reach it walled itself out or in: f14 seed 55, 10 of 30 h_house tries shut in the west room behind its east
    /// door, every later step "no path"; seed 47, 47 deaths, outside the walls each job's walk went for the planner's
    /// frontier, 2000 tiles east into the ocean by night.
    /// </summary>
    private bool SameRoom(Player p, int standX)
    {
        float px = p.Center.X / 16f;
        if (px < x0 + 1 || px > x0 + Width - 1) return false;
        return (int)((px - x0) / Pitch) == (standX - x0) / Pitch;
    }

    /// <summary>Runs the game's own room check on every room (read-only) and reports.</summary>
    private int leaveTicks;

    /// <summary>
    /// Out through the right door: open it like a right click (controlUseTile on the door; headless the
    /// interaction path does not fire, so after a moment the same WorldGen.OpenDoor it calls), walk out.
    /// True once outside (or given up).
    /// </summary>
    private bool Leave(Player p)
    {
        int dx = x0 + Width - 1, outX = x0 + Width + 3;
        if (p.Center.X / 16f > dx + 1 || ++leaveTicks > 2400) return true;
        Tile d = Main.tile[dx, f - 3];
        if (d.HasTile && d.TileType == TileID.ClosedDoor)
        {
            if (Math.Abs(p.Center.X / 16f - dx) > 4)
            {
                if (Nav.Goal is not BoxGoal b || b.X0 != dx - 4)
                    Nav.SetGoal(new BoxGoal(dx - 4, f - 1, dx - 3, f - 1));
                Nav.Control(p);
                return false;
            }
            Brake(p);
            Navigator.Aim(new Point(dx, f - 2));
            p.controlUseTile = leaveTicks % 2 == 1;
            if (leaveTicks % 40 == 39) WorldGen.OpenDoor(dx, f - 3, 1);
            return false;
        }
        int gy = Arena.Ground(outX, f - 6, f + 6);
        if (Nav.Goal is not BoxGoal g || g.X0 != outX - 1)
            Nav.SetGoal(new BoxGoal(outX - 1, (gy < 0 ? f : gy) - 1, outX, (gy < 0 ? f : gy) - 1));
        Nav.Control(p);
        return Nav.Arrived;
    }

    private void Finish()
    {
        int valid = 0;
        for (int k = 0; k < rooms; k++)
        {
            int cx = x0 + k * Pitch + 4, cy = f - 2;
            bool ok = WorldGen.StartRoomCheck(cx, cy);
            bool needs = ok && WorldGen.RoomNeeds(NPCID.Merchant);
            if (ok && needs) valid++;
            checks.Add(new { room = k, at = new[] { cx, cy }, ok, needs, tiles = WorldGen.numRoomTiles, reason = WorldGen.roomCheckFailureReason.ToString(),
                chair = Flag("roomChair"), table = Flag("roomTable"), door = Flag("roomDoor"), torch = Flag("roomTorch") });
        }
        if (valid < rooms) checks.Add(new { map = Map() });
        Result = valid == rooms ? "success" : valid > 0 ? "success" : $"fail: no valid room ({skipped} jobs skipped)";
        note = $"{valid}/{rooms} rooms valid at {x0},{f}";
    }

    /// <summary>The house as text: # block (/ sloped, h half), D door, = platform/bench, f furniture, t tree, w wall only, . air.</summary>
    private string[] Map()
    {
        var rows = new List<string>();
        for (int y = f - High - 3; y <= f + 2; y++)
        {
            var sb = new System.Text.StringBuilder($"{y,4} ");
            for (int x = x0 - 3; x <= x0 + Width + 3; x++)
            {
                Tile t = Main.tile[x, y];
                char c = t.WallType != 0 ? 'w' : '.';
                if (t.HasTile)
                {
                    ushort ty = t.TileType;
                    c = ty is TileID.ClosedDoor or TileID.OpenDoor ? 'D' : ty == TileID.Trees ? 't' : Main.tileSolid[ty] && !Main.tileSolidTop[ty]
                        ? (t.IsHalfBlock ? 'h' : t.Slope != Terraria.ID.SlopeType.Solid ? '/' : '#') : Main.tileSolidTop[ty] ? '=' : Main.tileFrameImportant[ty] ? 'f' : ',';
                }
                if (t.LiquidAmount > 0) c = '~';
                sb.Append(c);
            }
            rows.Add(sb.ToString());
        }
        return rows.ToArray();
    }

    /// <summary>RoomNeeds' result flags (private statics of WorldGen).</summary>
    internal static bool Flag(string name) =>
        typeof(WorldGen).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null) is true;

    public override bool UsesItem => true;
    public override object Detail => new { note, jobs = jobs.Count, done = jobIndex, skipped, ticks = kindTicks, checks };
}

/// <summary>
/// Waits near the house until the wanted town NPCs live in the world (they move in by themselves) or the
/// time runs out; fights what comes meanwhile.
/// </summary>
internal sealed class NpcWaitTask(int[] wanted) : Step
{
    public override void Start(Player p) { }

    public override void Control(Player p)
    {
        Tick++;
        if (wanted.All(NPC.AnyNPCs))
        {
            Result = "success";
            return;
        }
        if (HouseTask.Site is Point s && Math.Abs(p.Center.X / 16f - (s.X + 10)) > 25)
        {
            if (Nav.Goal == null || Nav.Arrived) Nav.SetGoal(new BoxGoal(s.X + 3, s.Y - 1, s.X + 6, s.Y - 1));
            Nav.Control(p);
            return;
        }
        Brake(p);
    }

    public override object Detail => new { wanted = wanted.Select(t => Lang.GetNPCNameValue(t)).ToArray(), present = wanted.Where(NPC.AnyNPCs).Select(t => Lang.GetNPCNameValue(t)).ToArray() };
}

/// <summary>
/// Buys from a town NPC the way the UI does: walk up to it, talk (Player.SetTalkNPC), press the chat's
/// Shop button (Main.OpenShop, which fills the shop through Chest.SetupShop) and left-click the shop slot
/// (ItemSlot.LeftClick, context 15: Player.BuyItem takes the coins, the item goes onto the cursor), then
/// put the cursor stack into the inventory. Buys until `items` counts are held or the money runs out.
/// </summary>
internal sealed class ShopTask(int npcType, Dictionary<int, int> items, HashSet<int> sell = null) : Step
{
    /// <summary>Main.OpenShop's legacy shop index per NPC type (Main.GUIChatDrawInner).</summary>
    private static readonly Dictionary<int, int> ShopIndex = new()
    {
        [NPCID.Merchant] = 1, [NPCID.ArmsDealer] = 2, [NPCID.Dryad] = 3, [NPCID.Demolitionist] = 4, [NPCID.Clothier] = 5,
        [NPCID.GoblinTinkerer] = 6, [NPCID.Wizard] = 7, [NPCID.Mechanic] = 8,
    };

    private int npc = -1, phaseTicks, clicks;
    private bool open;
    private readonly Dictionary<string, int> bought = [], sold = [];
    private readonly HashSet<int> unaffordable = [];
    private string note;

    public override void Start(Player p)
    {
        if (!ShopIndex.ContainsKey(npcType)) Result = $"fail: no shop for {Lang.GetNPCNameValue(npcType)}";
    }

    private static bool InTalkRange(Player p, NPC n) =>
        new Rectangle((int)(p.Center.X - Player.tileRangeX * 16), (int)(p.Center.Y - Player.tileRangeY * 16), Player.tileRangeX * 32, Player.tileRangeY * 32).Intersects(n.Hitbox);

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        if (npc < 0 || !Main.npc[npc].active || Main.npc[npc].type != npcType)
        {
            npc = Array.FindIndex(Main.npc, n => n.active && n.type == npcType);
            if (npc < 0)
            {
                Result = $"fail: no {Lang.GetNPCNameValue(npcType)} in the world";
                return;
            }
        }
        NPC n = Main.npc[npc];
        if (!open)
        {
            if (!InTalkRange(p, n) || !Navigator.Grounded(p))
            {
                // Anywhere within talk range: an NPC indoors is talked to through the wall or the roof.
                Point g = Kinematics.NodeOf(n.position, n.width, n.height);
                if (Nav.Goal is not BoxGoal b || Math.Abs(b.X0 + 4 - g.X) > 3 || Nav.Failure != null)
                    Nav.SetGoal(new BoxGoal(g.X - 4, g.Y - 3, g.X + 4, g.Y + 1));
                Nav.Control(p);
                // Town NPCs wander off from their houses (the Merchant 200+ tiles east of the spawn): 4 minutes.
                if (phaseTicks > 14400) Result = $"fail: cannot reach the {Lang.GetNPCNameValue(npcType)}";
                return;
            }
            Brake(p);
            // Right-click on the NPC: talk; then the chat's Shop button.
            p.SetTalkNPC(npc);
            Main.npcChatText = n.GetChat();
            typeof(Main).GetMethod("OpenShop", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(Main.instance, [ShopIndex[npcType]]);
            open = true;
            return;
        }
        Brake(p);
        if (!InTalkRange(p, n) || p.talkNPC != npc)
        {
            note = "walked out of talk range";
            Close(p);
            open = false;
            return;
        }
        Chest shop = Main.instance.shop[Main.npcShop];
        // Loot sold first (ItemSlot.SellOrTrash: a shift-click on the inventory slot with the shop open), one
        // stack a tick.
        int sale = sell == null ? -1 : Array.FindIndex(p.inventory, 0, 50, it => !it.IsAir && sell.Contains(it.type) && !it.favorited);
        if (sale >= 0)
        {
            string name = Bag.Name(p.inventory[sale].type);
            int stack = p.inventory[sale].stack;
            Terraria.UI.ItemSlot.SellOrTrash(p.inventory, 0, sale);
            if (p.inventory[sale].IsAir) sold[name] = sold.GetValueOrDefault(name) + stack;
            else sell.Remove(p.inventory[sale].type);
            return;
        }
        var want = items.Where(kv => !unaffordable.Contains(kv.Key) && Bag.Count(p, kv.Key) + (Main.mouseItem.type == kv.Key ? Main.mouseItem.stack : 0) < kv.Value).Select(kv => kv.Key).FirstOrDefault(-1);
        if (want < 0 || clicks > 5000)
        {
            Bag.StowMouseItem(p);
            Close(p);
            Result = items.All(kv => Bag.Count(p, kv.Key) >= kv.Value) ? "success" : bought.Count > 0 || sold.Count > 0 ? "success" : "fail: bought nothing";
            return;
        }
        int slot = Array.FindIndex(shop.item, it => it != null && it.type == want);
        if (slot < 0)
        {
            unaffordable.Add(want);
            note = $"{Bag.Name(want)} not in the shop";
            return;
        }
        if (!Main.mouseItem.IsAir && (Main.mouseItem.type != want || Main.mouseItem.stack >= Main.mouseItem.maxStack))
        {
            Bag.StowMouseItem(p);
            return;
        }
        // ItemSlot.LeftClick ignores clicks while an item is in use (in a pillar's zone the combat layer shoots
        // on the way in: pc3 "could not buy MusketBall" at the Arms Dealer).
        if (p.itemAnimation > 0 || p.itemTime > 0) return;
        int before = Main.mouseItem.type == want ? Main.mouseItem.stack : 0;
        // A left click on the shop slot (stackSplit is the UI's click-repeat timer).
        Main.stackSplit = 0;
        Main.mouseLeft = Main.mouseLeftRelease = true;
        Terraria.UI.ItemSlot.LeftClick(shop.item, 15, slot);
        Main.mouseLeft = false;
        clicks++;
        int after = Main.mouseItem.type == want ? Main.mouseItem.stack : 0;
        if (after > before) bought[Bag.Name(want)] = bought.GetValueOrDefault(Bag.Name(want)) + after - before;
        else
        {
            unaffordable.Add(want);
            note = $"could not buy {Bag.Name(want)}";
        }
    }

    private static void Close(Player p)
    {
        Bag.StowMouseItem(p);
        Main.SetNPCShopIndex(0);
        Main.npcChatText = "";
        p.SetTalkNPC(-1);
        Main.playerInventory = false;
    }

    public override bool UsesItem => open;
    public override object Detail => new { npc = Lang.GetNPCNameValue(npcType), bought, sold, note, clicks };
}
