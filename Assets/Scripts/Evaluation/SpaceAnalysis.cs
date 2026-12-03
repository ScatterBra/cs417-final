using System.Collections.Generic;
using UnityEngine;

/// <summary>A room found on one storey: cells enclosed by full walls (doors and
/// windows included, low edges excluded), plus everything the evaluation knows
/// about it.</summary>
public class SpaceRoom
{
    public int id;
    public int level;
    public readonly List<Vector2Int> cells = new List<Vector2Int>();
    public readonly HashSet<Vector2Int> cellSet = new HashSet<Vector2Int>();
    public int flooredCells;
    public float area;                    // m² of floored cells
    public int stairwellCells;            // openings over the stairs below: finished, not counted as area
    public bool FullyFloored => flooredCells + stairwellCells == cells.Count;
    public bool habitable;                // fully floored (a room you can live in)

    public readonly List<WallPiece> doors = new List<WallPiece>();
    public int exteriorDoors;
    public readonly Dictionary<string, int> exteriorWindowsByFacing = new Dictionary<string, int>();
    public int exteriorWindows, interiorWindows, exteriorWalls;
    public bool hasShoji;

    public readonly List<FurniturePiece> furniture = new List<FurniturePiece>();   // fully inside
    public readonly List<FurniturePiece> straddling = new List<FurniturePiece>();  // partly inside
    public readonly Dictionary<string, int> tags = new Dictionary<string, int>();
    public int lamps, skylights;

    public string type = "";              // primary type id, "" = untyped
    public readonly List<string> serves = new List<string>();
    public bool reachable, reachableWithoutStairs, covered;
    public int uncoveredCells;
    public Vector2Int heart;
    public bool hasInteraction;
    public Vector3 interactionLocal;      // grid-local point the client walks to
    public bool passThrough;
    public float freeShare = 1f;
    public RoomAttributes attributes;

    public int Tag(string t) => tags.TryGetValue(t, out var n) ? n : 0;
    public bool Serves(string typeId) => serves.Contains(typeId);
    public string Label => serves.Count == 0 ? "Room" : string.Join(" + ", serves.ConvertAll(RoomTypes.Name));
    public string Where => Label + (level == 0 ? ", ground floor" : ", floor " + (level + 1));
}

public enum LinkKind { Wall, Window, Door }

public class StairReport
{
    public StairPiece piece;
    public Vector2Int entry, exit;
    public bool entryClear, exitClear, used;
    public string problem;                // why it cannot be used ("" when fine)
}

/// <summary>
/// One read of the plot for the evaluation. Two separate models:
/// <list type="bullet">
/// <item>Rooms: flood fill over enclosed cells, stopped by every full wall
/// (doors and windows also separate rooms). Low edges never close a room, so a
/// half wall divides an open plan without splitting it.</item>
/// <item>Walking: quarter-cell grid at agent size 0.5 m (2×2 sub-cells). Walls
/// and windows block, doors / shoji / arched doors / fence gates pass through
/// their middle 0.5 m, half walls, railings and fences block, furniture blocks
/// its rotated footprint, stairs connect their entry cell to their exit cell on
/// the storey above. The NavMesh the client walks on is built from the same
/// pieces with the same rules (HouseNavMesh).</item>
/// </list>
/// </summary>
public class SpaceAnalysis
{
    public const int Margin = 8;          // street ring around the plot, in sub-cells (2 cells)

    public readonly GridSystem grid;
    public readonly float cellSize;
    public readonly int levels;
    public readonly List<SpaceRoom> rooms = new List<SpaceRoom>();
    public readonly List<StairReport> stairs = new List<StairReport>();
    public readonly List<WallPiece> entrances = new List<WallPiece>();       // exterior ground-floor doors
    public readonly List<WallPiece> usableEntrances = new List<WallPiece>();
    public readonly List<(SpaceRoom a, SpaceRoom b, LinkKind kind)> links = new List<(SpaceRoom, SpaceRoom, LinkKind)>();
    public int storeysUsed;
    public bool[] storeyReached;
    public readonly List<FurniturePiece> outdoorFurniture = new List<FurniturePiece>();
    public FurnitureStats habitableStats;  // furniture stats inside habitable rooms
    public FurnitureStats allStats;        // every piece on the plot (for explanations)
    public Vector2Int streetSpawn;         // sub-cell block the client starts on (level 0)

    readonly Dictionary<long, SpaceRoom> roomAt = new Dictionary<long, SpaceRoom>();
    readonly HashSet<long> enclosed = new HashSet<long>();
    // walking grid
    readonly int sw, sh;                   // sub-cells incl. margin
    bool[][] walk;                         // [level][i * sh + j]
    bool[][] reach;                        // block reached (with stairs)
    bool[][] reachFlat;                    // block reached without using stairs
    readonly EvaluationConfig cfg;
    readonly string[] clientStyle;

    static long Key(int level, int x, int z) => ((long)level << 40) | ((long)(x + 1024) << 20) | (uint)(z + 1024);

    public SpaceAnalysis(GridSystem grid, EvaluationConfig cfg = null, string[] clientStyle = null)
    {
        this.grid = grid;
        this.cfg = cfg ?? EvaluationConfig.Active;
        this.clientStyle = clientStyle ?? new string[0];
        cellSize = grid.cellSize;
        levels = grid.maxLevels;
        sw = grid.width * 4 + Margin * 2;
        sh = grid.height * 4 + Margin * 2;

        for (int l = 0; l < levels; l++)
            if (grid.LevelHasContent(l)) storeysUsed = l + 1;

        for (int l = 0; l < levels; l++) FindRooms(l);
        AssignFurniture();
        foreach (var r in rooms) ClassifyRoom(r);
        BuildWalkGrid();
        Traverse();
        FindLinksAndPassThrough();
        foreach (var r in rooms) ComputeAttributes(r);
    }

    // ---------------------------------------------------------------- rooms

    public SpaceRoom RoomAt(int level, int x, int z) => roomAt.TryGetValue(Key(level, x, z), out var r) ? r : null;
    public bool IsEnclosed(int level, int x, int z) => enclosed.Contains(Key(level, x, z));
    bool InPlot(int x, int z) => x >= 0 && z >= 0 && x < grid.width && z < grid.height;

    void FindRooms(int level)
    {
        var cells = grid.ComputeEnclosedCells(level);
        if (cells.Count == 0) return;
        foreach (var c in cells) enclosed.Add(Key(level, c.x, c.y));
        var visited = new HashSet<Vector2Int>();
        var cellSet = new HashSet<Vector2Int>(cells);
        foreach (var start in cells)
        {
            if (visited.Contains(start)) continue;
            var room = new SpaceRoom { id = rooms.Count, level = level };
            var q = new Queue<Vector2Int>();
            q.Enqueue(start);
            visited.Add(start);
            while (q.Count > 0)
            {
                var c = q.Dequeue();
                room.cells.Add(c);
                room.cellSet.Add(c);
                roomAt[Key(level, c.x, c.y)] = room;
                void Spread(int nx, int nz, bool blocked)
                {
                    var n = new Vector2Int(nx, nz);
                    if (blocked || !cellSet.Contains(n) || visited.Contains(n)) return;
                    visited.Add(n);
                    q.Enqueue(n);
                }
                Spread(c.x, c.y + 1, grid.HasWall(c.x, c.y + 1, 0, level));
                Spread(c.x, c.y - 1, grid.HasWall(c.x, c.y, 0, level));
                Spread(c.x + 1, c.y, grid.HasWall(c.x + 1, c.y, 1, level));
                Spread(c.x - 1, c.y, grid.HasWall(c.x, c.y, 1, level));
            }
            // stable order: cells sorted, heart = cell nearest the centroid
            room.cells.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
            Vector2 sum = Vector2.zero;
            foreach (var c in room.cells) sum += new Vector2(c.x + 0.5f, c.y + 0.5f);
            sum /= room.cells.Count;
            float best = float.MaxValue;
            foreach (var c in room.cells)
            {
                float d = (new Vector2(c.x + 0.5f, c.y + 0.5f) - sum).sqrMagnitude;
                if (d < best - 1e-4f) { best = d; room.heart = c; }
            }
            foreach (var c in room.cells)
            {
                bool floored = grid.HasFloor(c.x, c.y, level) || grid.HasPlatform(c.x, c.y, level);
                if (floored) room.flooredCells++;
                // the stairwell opening above a staircase is finished, just not floor area
                else if (level > 0 && grid.HasStair(c.x, c.y, level - 1)) room.stairwellCells++;
                bool covered = grid.HasRoofAt(c.x, c.y, level + 1) || grid.HasFloor(c.x, c.y, level + 1)
                               || grid.HasStair(c.x, c.y, level) || grid.HasPlatform(c.x, c.y, level + 1);
                if (!covered) room.uncoveredCells++;
            }
            room.area = room.flooredCells * cellSize * cellSize;
            room.habitable = room.FullyFloored;
            room.covered = room.uncoveredCells == 0;
            rooms.Add(room);
        }

        // boundary openings, once per wall per side
        foreach (var w in grid.EnumerateWalls())
        {
            if (w.level != level) continue;
            Vector2Int a, b; string facingFromA, facingFromB;
            if (w.dir == 0) { a = new Vector2Int(w.x, w.z); b = new Vector2Int(w.x, w.z - 1); facingFromA = "south"; facingFromB = "north"; }
            else { a = new Vector2Int(w.x, w.z); b = new Vector2Int(w.x - 1, w.z); facingFromA = "west"; facingFromB = "east"; }
            var ra = RoomAt(level, a.x, a.y);
            var rb = RoomAt(level, b.x, b.y);
            if (ra == rb) continue; // a stray wall inside one room (or outside)
            if (ra != null) CountOpening(ra, w, rb == null, facingFromA);
            if (rb != null) CountOpening(rb, w, ra == null, facingFromB);
        }
    }

    static void CountOpening(SpaceRoom room, WallPiece w, bool exterior, string facing)
    {
        if (exterior) room.exteriorWalls++;
        if (w.opening == WallOpening.Window)
        {
            if (exterior)
            {
                room.exteriorWindows++;
                room.exteriorWindowsByFacing.TryGetValue(facing, out int n);
                room.exteriorWindowsByFacing[facing] = n + 1;
            }
            else room.interiorWindows++;
        }
        else if (GridSystem.IsDoorLike(w.opening))
        {
            room.doors.Add(w);
            if (exterior) room.exteriorDoors++;
            if (w.opening == WallOpening.Shoji) room.hasShoji = true;
        }
    }

    // ---------------------------------------------------------------- furniture

    /// <summary>Rotated footprint in quarter-cell units: [i0, i1) × [j0, j1).</summary>
    public static RectInt SubFootprint(GridSystem grid, FurniturePiece f, FurnitureItem item)
    {
        var d = GridSystem.FurnFootprint(item, f.rot);
        int w = Mathf.Max(1, Mathf.RoundToInt(d.x / grid.SubCell));
        int h = Mathf.Max(1, Mathf.RoundToInt(d.y / grid.SubCell));
        return new RectInt(f.sx, f.sz, w, h);
    }

    void AssignFurniture()
    {
        foreach (var f in grid.EnumerateFurniture())
        {
            if (f == null) continue;
            var item = grid.FindItem(f.itemName);
            if (item == null) continue;
            allStats += item.stats;
            var fp = SubFootprint(grid, f, item);
            // which rooms the footprint's cells belong to (null = outdoors)
            SpaceRoom only = null;
            bool mixed = false, anyOutside = false, first = true;
            for (int cx = Mathf.FloorToInt(fp.xMin / 4f); cx <= Mathf.FloorToInt((fp.xMax - 1) / 4f); cx++)
                for (int cz = Mathf.FloorToInt(fp.yMin / 4f); cz <= Mathf.FloorToInt((fp.yMax - 1) / 4f); cz++)
                {
                    var r = RoomAt(f.level, cx, cz);
                    if (r == null) anyOutside = true;
                    if (first) { only = r; first = false; }
                    else if (r != only) mixed = true;
                }
            if (!mixed && !anyOutside && only != null)
            {
                only.furniture.Add(f);
                foreach (var t in RoomTypes.FunctionTags(item))
                {
                    only.tags.TryGetValue(t, out int n);
                    only.tags[t] = n + 1;
                }
                if (RoomTypes.HasTag(RoomTypes.FunctionTags(item), "light")) only.lamps++;
            }
            else
            {
                var touched = new HashSet<SpaceRoom>();
                for (int cx = Mathf.FloorToInt(fp.xMin / 4f); cx <= Mathf.FloorToInt((fp.xMax - 1) / 4f); cx++)
                    for (int cz = Mathf.FloorToInt(fp.yMin / 4f); cz <= Mathf.FloorToInt((fp.yMax - 1) / 4f); cz++)
                    {
                        var r = RoomAt(f.level, cx, cz);
                        if (r != null && touched.Add(r)) r.straddling.Add(f);
                    }
                if (touched.Count == 0) outdoorFurniture.Add(f);
            }
        }
        foreach (var fx in grid.EnumerateFixtures())
        {
            if (fx.kind != RoofFixtureKind.Skylight) continue;
            var r = RoomAt(fx.level - 1, fx.x, fx.z);
            if (r != null) r.skylights++;
        }
    }

    /// <summary>How much of a type's need list the room covers (count-aware).</summary>
    public int NeedMet(SpaceRoom room, RoomTypes.Need need)
    {
        switch (need.tag)
        {
            case "@window": return room.exteriorWindows >= need.count ? need.count : room.exteriorWindows;
            case "@shoji": return room.hasShoji ? 1 : 0;
            default: return Mathf.Min(need.count, room.Tag(need.tag));
        }
    }

    public bool CoreMet(SpaceRoom room, RoomTypes.Def def)
    {
        foreach (var n in def.core) if (NeedMet(room, n) < n.count) return false;
        return true;
    }

    void ClassifyRoom(SpaceRoom room)
    {
        room.serves.Clear();
        room.type = "";
        if (!room.habitable) return; // unfinished floor: not a room anyone can use yet
        RoomTypes.Def bestPrivate = null;
        foreach (var def in RoomTypes.All)
            if (def.isPrivate && CoreMet(room, def) && (bestPrivate == null || def.priority > bestPrivate.priority))
                bestPrivate = def;
        if (bestPrivate != null)
        {
            room.type = bestPrivate.id;
            room.serves.Add(bestPrivate.id);
            return;
        }
        var social = new List<RoomTypes.Def>();
        foreach (var def in RoomTypes.All)
            if (!def.isPrivate && CoreMet(room, def)) social.Add(def);
        social.Sort((a, b) => b.priority.CompareTo(a.priority));
        foreach (var d in social) room.serves.Add(d.id);
        if (social.Count > 0) room.type = social[0].id;
    }

    /// <summary>Best type the room is missing pieces for, and what is missing ("" if none).</summary>
    public string ClosestTypeHint(SpaceRoom room, out string typeId)
    {
        typeId = null;
        float best = 0f;
        string missing = "";
        foreach (var def in RoomTypes.All)
        {
            if (room.Serves(def.id)) continue;
            int need = 0, have = 0;
            var lack = new List<string>();
            foreach (var n in def.core)
            {
                need += n.count;
                int m = NeedMet(room, n);
                have += m;
                if (m < n.count) lack.Add(n.label);
            }
            float f = need > 0 ? have / (float)need : 0f;
            if (f > best && f < 1f) { best = f; typeId = def.id; missing = string.Join(" and ", lack); }
        }
        return missing;
    }

    // ---------------------------------------------------------------- walking grid

    int Idx(int i, int j) => (i + Margin) * sh + (j + Margin);
    bool InSub(int i, int j) => i >= -Margin && j >= -Margin && i < sw - Margin && j < sh - Margin;

    public bool Walkable(int level, int i, int j) => InSub(i, j) && walk[level][Idx(i, j)];

    void BuildWalkGrid()
    {
        walk = new bool[levels][];
        int pw = grid.width * 4, ph = grid.height * 4;
        for (int l = 0; l < levels; l++)
        {
            var w = walk[l] = new bool[sw * sh];
            for (int i = -Margin; i < pw + Margin; i++)
                for (int j = -Margin; j < ph + Margin; j++)
                {
                    int cx = Mathf.FloorToInt(i / 4f), cz = Mathf.FloorToInt(j / 4f);
                    bool ok;
                    if (!InPlot(cx, cz)) ok = l == 0; // the street ring is ground only
                    else if (grid.HasStair(cx, cz, l)) ok = false;
                    else if (l == 0) ok = true;       // ground: grass or floor
                    else ok = grid.HasDeck(cx, cz, l) || grid.HasPlatform(cx, cz, l);
                    w[Idx(i, j)] = ok;
                }
        }
        foreach (var f in grid.EnumerateFurniture())
        {
            var item = f != null ? grid.FindItem(f.itemName) : null;
            if (item == null || f.level < 0 || f.level >= levels) continue;
            var fp = SubFootprint(grid, f, item);
            for (int i = fp.xMin; i < fp.xMax; i++)
                for (int j = fp.yMin; j < fp.yMax; j++)
                    if (InSub(i, j)) walk[f.level][Idx(i, j)] = false;
        }
        foreach (var p in grid.EnumeratePillars())
        {
            if (p.level < 0 || p.level >= levels) continue;
            for (int di = -1; di <= 0; di++)
                for (int dj = -1; dj <= 0; dj++)
                    if (InSub(p.x * 4 + di, p.z * 4 + dj)) walk[p.level][Idx(p.x * 4 + di, p.z * 4 + dj)] = false;
        }
        // free floor share per room (cramped check)
        foreach (var r in rooms)
        {
            int free = 0, total = 0;
            foreach (var c in r.cells)
                for (int a = 0; a < 4; a++)
                    for (int b = 0; b < 4; b++)
                    {
                        total++;
                        if (walk[r.level][Idx(c.x * 4 + a, c.y * 4 + b)]) free++;
                    }
            r.freeShare = total > 0 ? free / (float)total : 1f;
        }
    }

    /// <summary>Can one step cross the line between neighbouring sub-cells?</summary>
    public bool CanCross(int level, int i0, int j0, int i1, int j1)
    {
        if (i1 != i0)
        {
            int hi = Mathf.Max(i0, i1);
            if (((hi % 4) + 4) % 4 != 0) return true; // inside a cell
            int x = hi / 4 - (hi < 0 && hi % 4 != 0 ? 1 : 0);
            x = Mathf.FloorToInt(hi / 4f);
            int z = Mathf.FloorToInt(j0 / 4f);
            int along = ((j0 % 4) + 4) % 4;
            return EdgePassable(level, x, z, 1, along);
        }
        else
        {
            int hj = Mathf.Max(j0, j1);
            if (((hj % 4) + 4) % 4 != 0) return true;
            int z = Mathf.FloorToInt(hj / 4f);
            int x = Mathf.FloorToInt(i0 / 4f);
            int along = ((i0 % 4) + 4) % 4;
            return EdgePassable(level, x, z, 0, along);
        }
    }

    /// <summary>Wall-line rule shared with HouseNavMesh: doors pass through their
    /// middle two sub-cells, everything else on the line blocks.</summary>
    bool EdgePassable(int level, int x, int z, int dir, int along)
    {
        if (grid.TryGetWall(x, z, dir, level, out var wall))
            return GridSystem.IsDoorLike(wall.opening) && (along == 1 || along == 2);
        if (grid.TryGetEdgePiece(x, z, dir, level, out var edge))
            return edge.kind == EdgeKind.FenceGate && (along == 1 || along == 2);
        return true;
    }

    /// <summary>A 0.5 m agent standing on sub-cells (i..i+1, j..j+1).</summary>
    public bool BlockValid(int level, int i, int j)
    {
        if (!Walkable(level, i, j) || !Walkable(level, i + 1, j) || !Walkable(level, i, j + 1) || !Walkable(level, i + 1, j + 1))
            return false;
        return CanCross(level, i, j, i + 1, j) && CanCross(level, i, j + 1, i + 1, j + 1)
            && CanCross(level, i, j, i, j + 1) && CanCross(level, i + 1, j, i + 1, j + 1);
    }

    public bool Reached(int level, int i, int j) => InSub(i, j) && reach[level][Idx(i, j)];

    void Traverse()
    {
        reach = new bool[levels][];
        reachFlat = new bool[levels][];
        for (int l = 0; l < levels; l++) { reach[l] = new bool[sw * sh]; reachFlat[l] = new bool[sw * sh]; }

        // stairs: entry cell behind the bottom step, exit cell past the top step
        int[] dx = { 1, 0, -1, 0 }, dz = { 0, 1, 0, -1 };
        foreach (var s in grid.EnumerateStairs())
        {
            var rep = new StairReport { piece = s };
            int ex = s.x - dx[s.rot], ez = s.z - dz[s.rot];
            int tx = s.x + dx[s.rot], tz = s.z + dz[s.rot];
            int ox = s.x + 2 * dx[s.rot], oz = s.z + 2 * dz[s.rot];
            rep.entry = new Vector2Int(ex, ez);
            rep.exit = new Vector2Int(ox, oz);
            bool entryWall = WallBetween(s.level, ex, ez, s.x, s.z);
            bool exitWall = WallBetween(s.level + 1, tx, tz, ox, oz);
            rep.entryClear = !entryWall && (InPlot(ex, ez) || s.level == 0) && AnyBlockIn(s.level, ex, ez);
            rep.exitClear = s.level + 1 < levels && InPlot(ox, oz) && !exitWall && AnyBlockIn(s.level + 1, ox, oz);
            if (entryWall) rep.problem = "a wall blocks the bottom step";
            else if (!rep.entryClear) rep.problem = "the space at the bottom step is blocked";
            else if (s.level + 1 >= levels || !InPlot(ox, oz)) rep.problem = "the top step runs off the plot";
            else if (exitWall) rep.problem = "a wall blocks the top of the stairs";
            else if (!(grid.HasDeck(ox, oz, s.level + 1) || grid.HasPlatform(ox, oz, s.level + 1)))
                rep.problem = "there is no floor where the stairs arrive";
            else if (!rep.exitClear) rep.problem = "furniture blocks the top of the stairs";
            else rep.problem = "";
            stairs.Add(rep);
        }

        // seeds: the street ring
        var q = new Queue<(int l, int i, int j)>();
        for (int i = -Margin; i < grid.width * 4 + Margin - 1; i++)
            for (int j = -Margin; j < grid.height * 4 + Margin - 1; j++)
            {
                bool street = i < -1 || j < -1 || i >= grid.width * 4 || j >= grid.height * 4;
                if (!street || !BlockValid(0, i, j)) continue;
                reach[0][Idx(i, j)] = true;
                q.Enqueue((0, i, j));
            }
        Flood(q, reach, true);

        q.Clear();
        for (int i = -Margin; i < grid.width * 4 + Margin - 1; i++)
            for (int j = -Margin; j < grid.height * 4 + Margin - 1; j++)
                if (reach[0][Idx(i, j)] && (i < -1 || j < -1 || i >= grid.width * 4 || j >= grid.height * 4))
                {
                    reachFlat[0][Idx(i, j)] = true;
                    q.Enqueue((0, i, j));
                }
        Flood(q, reachFlat, false);

        // the client starts in front of the plot (south edge, middle)
        streetSpawn = new Vector2Int(grid.width * 2 - 1, -Margin + 2);

        storeyReached = new bool[levels];
        for (int l = 0; l < levels; l++)
            for (int k = 0; k < reach[l].Length && !storeyReached[l]; k++)
                if (reach[l][k] && (l > 0)) storeyReached[l] = true;
        if (levels > 0) storeyReached[0] = true;

        foreach (var rep in stairs)
            rep.used = rep.problem == "" && AnyReachedIn(rep.piece.level, rep.entry.x, rep.entry.y);

        // rooms: reachable and where the client stands
        foreach (var r in rooms)
        {
            float best = float.MaxValue;
            foreach (var c in r.cells)
                for (int a = 0; a <= 2; a++)
                    for (int b = 0; b <= 2; b++)
                    {
                        int i = c.x * 4 + a, j = c.y * 4 + b;
                        if (!reach[r.level][Idx(i, j)] || !BlockInRoom(r, i, j)) continue;
                        r.reachable = true;
                        if (reachFlat[r.level][Idx(i, j)]) r.reachableWithoutStairs = true;
                        Vector2 p = new Vector2((i + 1) * 0.25f, (j + 1) * 0.25f);
                        float d = (p - new Vector2(r.heart.x + 0.5f, r.heart.y + 0.5f)).sqrMagnitude;
                        if (d < best - 1e-4f)
                        {
                            best = d;
                            r.hasInteraction = true;
                            r.interactionLocal = new Vector3((i + 1) * grid.SubCell, grid.LevelBaseY(r.level) + 0.12f, (j + 1) * grid.SubCell);
                        }
                    }
        }

        // entrances: exterior ground-floor doors, usable when the 0.5 m doorway block is reached
        foreach (var w in grid.EnumerateWalls())
        {
            if (w.level != 0 || !GridSystem.IsDoorLike(w.opening)) continue;
            Vector2Int a, b;
            if (w.dir == 0) { a = new Vector2Int(w.x, w.z); b = new Vector2Int(w.x, w.z - 1); }
            else { a = new Vector2Int(w.x, w.z); b = new Vector2Int(w.x - 1, w.z); }
            bool ia = RoomAt(0, a.x, a.y) != null, ib = RoomAt(0, b.x, b.y) != null;
            if (ia == ib) continue;
            entrances.Add(w);
            int bi = w.dir == 0 ? w.x * 4 + 1 : w.x * 4 - 1;
            int bj = w.dir == 0 ? w.z * 4 - 1 : w.z * 4 + 1;
            if (BlockValid(0, bi, bj) && reach[0][Idx(bi, bj)]) usableEntrances.Add(w);
        }
    }

    bool WallBetween(int level, int ax, int az, int bx, int bz)
    {
        if (level < 0 || level >= levels) return true;
        if (bx == ax + 1) return grid.HasWall(bx, az, 1, level) || EdgeBlocks(level, bx, az, 1);
        if (bx == ax - 1) return grid.HasWall(ax, az, 1, level) || EdgeBlocks(level, ax, az, 1);
        if (bz == az + 1) return grid.HasWall(ax, bz, 0, level) || EdgeBlocks(level, ax, bz, 0);
        if (bz == az - 1) return grid.HasWall(ax, az, 0, level) || EdgeBlocks(level, ax, az, 0);
        return false;
    }

    bool EdgeBlocks(int level, int x, int z, int dir) =>
        grid.TryGetEdgePiece(x, z, dir, level, out var e) && e.kind != EdgeKind.FenceGate;

    bool AnyBlockIn(int level, int cx, int cz)
    {
        if (level < 0 || level >= levels) return false;
        for (int a = 0; a <= 2; a++)
            for (int b = 0; b <= 2; b++)
                if (BlockValid(level, cx * 4 + a, cz * 4 + b)) return true;
        return false;
    }

    bool AnyReachedIn(int level, int cx, int cz)
    {
        for (int a = 0; a <= 2; a++)
            for (int b = 0; b <= 2; b++)
                if (Reached(level, cx * 4 + a, cz * 4 + b)) return true;
        return false;
    }

    bool BlockInRoom(SpaceRoom r, int i, int j) =>
        r.cellSet.Contains(new Vector2Int(Mathf.FloorToInt(i / 4f), Mathf.FloorToInt(j / 4f)))
        && r.cellSet.Contains(new Vector2Int(Mathf.FloorToInt((i + 1) / 4f), Mathf.FloorToInt((j + 1) / 4f)));

    void Flood(Queue<(int l, int i, int j)> q, bool[][] seen, bool useStairs)
    {
        while (q.Count > 0)
        {
            var (l, i, j) = q.Dequeue();
            void Try(int ni, int nj)
            {
                if (!InSub(ni, nj) || !InSub(ni + 1, nj + 1) || seen[l][Idx(ni, nj)] || !BlockValid(l, ni, nj)) return;
                seen[l][Idx(ni, nj)] = true;
                q.Enqueue((l, ni, nj));
            }
            Try(i + 1, j); Try(i - 1, j); Try(i, j + 1); Try(i, j - 1);
            if (!useStairs) continue;
            // stairs: standing fully inside an entry (or exit) cell takes you to the other end
            int cx = Mathf.FloorToInt(i / 4f), cz = Mathf.FloorToInt(j / 4f);
            if (Mathf.FloorToInt((i + 1) / 4f) != cx || Mathf.FloorToInt((j + 1) / 4f) != cz) continue;
            foreach (var s in stairs)
            {
                if (s.problem != "") continue;
                if (l == s.piece.level && s.entry.x == cx && s.entry.y == cz) Enter(s.piece.level + 1, s.exit);
                else if (l == s.piece.level + 1 && s.exit.x == cx && s.exit.y == cz) Enter(s.piece.level, s.entry);
            }
            void Enter(int nl, Vector2Int cell)
            {
                for (int a = 0; a <= 2; a++)
                    for (int b = 0; b <= 2; b++)
                    {
                        int ni = cell.x * 4 + a, nj = cell.y * 4 + b;
                        if (seen[nl][Idx(ni, nj)] || !BlockValid(nl, ni, nj)) continue;
                        seen[nl][Idx(ni, nj)] = true;
                        q.Enqueue((nl, ni, nj));
                    }
            }
        }
    }

    // ---------------------------------------------------------------- links

    void FindLinksAndPassThrough()
    {
        var seen = new HashSet<(int, int, LinkKind)>();
        foreach (var w in grid.EnumerateWalls())
        {
            Vector2Int a, b;
            if (w.dir == 0) { a = new Vector2Int(w.x, w.z); b = new Vector2Int(w.x, w.z - 1); }
            else { a = new Vector2Int(w.x, w.z); b = new Vector2Int(w.x - 1, w.z); }
            var ra = RoomAt(w.level, a.x, a.y);
            var rb = RoomAt(w.level, b.x, b.y);
            if (ra == null || rb == null || ra == rb) continue;
            var kind = GridSystem.IsDoorLike(w.opening) ? LinkKind.Door
                : w.opening == WallOpening.Window ? LinkKind.Window : LinkKind.Wall;
            int lo = Mathf.Min(ra.id, rb.id), hi = Mathf.Max(ra.id, rb.id);
            if (seen.Add((lo, hi, kind))) links.Add((ra, rb, kind));
        }

        // a room is pass-through when another room can only be entered through it
        var baseline = RoomsReachableByDoors(null);
        foreach (var r in rooms)
        {
            if (!baseline.Contains(r)) continue;
            var without = RoomsReachableByDoors(r);
            foreach (var other in baseline)
                if (other != r && !without.Contains(other)) { r.passThrough = true; break; }
        }
    }

    /// <summary>Door graph (ignores furniture), entered from exterior ground doors
    /// and stairs; skip = treat that room as closed.</summary>
    HashSet<SpaceRoom> RoomsReachableByDoors(SpaceRoom skip)
    {
        var seen = new HashSet<SpaceRoom>();
        var q = new Queue<SpaceRoom>();
        foreach (var r in rooms)
            if (r.level == 0 && r.exteriorDoors > 0 && r != skip && seen.Add(r)) q.Enqueue(r);
        while (q.Count > 0)
        {
            var r = q.Dequeue();
            foreach (var (a, b, k) in links)
            {
                if (k != LinkKind.Door) continue;
                var n = a == r ? b : b == r ? a : null;
                if (n != null && n != skip && seen.Add(n)) q.Enqueue(n);
            }
            foreach (var s in stairs)
            {
                if (s.problem != "") continue;
                SpaceRoom n = null;
                if (RoomAt(s.piece.level, s.entry.x, s.entry.y) == r) n = RoomAt(s.piece.level + 1, s.exit.x, s.exit.y);
                else if (RoomAt(s.piece.level + 1, s.exit.x, s.exit.y) == r) n = RoomAt(s.piece.level, s.entry.x, s.entry.y);
                if (n != null && n != skip && seen.Add(n)) q.Enqueue(n);
            }
        }
        return seen;
    }

    public LinkKind? LinkBetween(SpaceRoom a, SpaceRoom b)
    {
        LinkKind? best = null;
        foreach (var (x, y, k) in links)
            if ((x == a && y == b) || (x == b && y == a))
                if (best == null || k > best) best = k;
        return best;
    }

    // ---------------------------------------------------------------- attributes

    void ComputeAttributes(SpaceRoom r)
    {
        var a = new RoomAttributes { area = r.area };

        // Comfort: own furniture comfort + pair bonus, against what the room size asks for
        int raw = 0, bonus = 0;
        foreach (var f in r.furniture)
        {
            var item = grid.FindItem(f.itemName);
            if (item == null) continue;
            raw += item.stats.comfort;
            bonus += PairBonus(f);
        }
        a.comfortRaw = raw;
        a.comfortPairBonus = bonus;
        float comfortTarget = cfg.comfortTargetBase + cfg.comfortTargetPerM2 * r.area;
        a.comfort = Mathf.Clamp(100f * (raw + bonus) / Mathf.Max(1f, comfortTarget), 0f, 100f);

        // Brightness: exterior windows, skylights and lamps, diluted by floor area
        a.exteriorWindows = r.exteriorWindows;
        a.interiorWindows = r.interiorWindows;
        a.lamps = r.lamps;
        a.skylights = r.skylights;
        float light = cfg.lightPerWindow * r.exteriorWindows + cfg.lightPerSkylight * r.skylights + cfg.lightPerLamp * r.lamps;
        a.brightness = Mathf.Clamp(light / Mathf.Max(1f, r.area / cfg.lightReferenceArea), 0f, 100f);

        // Privacy: doors to the street, extra doors, and being walked through
        float privacy = 100f - cfg.privacyExteriorDoor * r.exteriorDoors
                        - cfg.privacyExtraDoor * Mathf.Max(0, r.doors.Count - 1)
                        - (r.passThrough ? cfg.privacyPassThrough : 0f);
        a.privacy = Mathf.Clamp(privacy, 0f, 100f);

        // Function: core set present, then the type's extras
        a.function = 0f;
        if (r.serves.Count > 0)
        {
            float sum = 0f;
            foreach (var id in r.serves) sum += FunctionScore(r, RoomTypes.Get(id));
            a.function = sum / r.serves.Count;
        }

        // Accessibility: on foot from the entrance; stairs and a cramped floor cost points
        if (!r.reachable) a.accessibility = 0f;
        else
        {
            float acc = r.reachableWithoutStairs ? 100f : cfg.accessUpstairs;
            if (r.freeShare < cfg.crampedFreeShare) acc -= cfg.crampedPenalty;
            a.accessibility = Mathf.Clamp(acc, 0f, 100f);
        }

        // Noise: an estimate (game rule, not acoustics) from noisy neighbours
        float own = 0f;
        foreach (var id in r.serves) own = Mathf.Max(own, RoomTypes.NoiseSource(id, cfg));
        float noise = own * cfg.noiseOwnShare;
        foreach (var other in rooms)
        {
            if (other == r || other.level != r.level) continue;
            var link = LinkBetween(r, other);
            if (link == null) continue;
            float src = 0f;
            foreach (var id in other.serves) src = Mathf.Max(src, RoomTypes.NoiseSource(id, cfg));
            float t = link == LinkKind.Door ? cfg.noiseThroughDoor : link == LinkKind.Window ? cfg.noiseThroughWindow : cfg.noiseThroughWall;
            noise += src * t;
        }
        noise += Mathf.Min(15f, cfg.noiseStreetPerExteriorWall * r.exteriorWalls * (r.level == 0 ? 1f : 0.5f));
        a.noise = Mathf.Clamp(noise, 0f, 100f);

        // Style: furniture and surfaces in the client's style words
        a.style = -1f;
        if (clientStyle.Length > 0)
        {
            int items = 0, match = 0;
            foreach (var f in r.furniture)
            {
                var item = grid.FindItem(f.itemName);
                if (item == null) continue;
                items++;
                foreach (var s in RoomTypes.StyleTags(item))
                    if (RoomTypes.HasTag(clientStyle, s)) { match++; break; }
            }
            string floorStyle = MajorityFloorStyle(r);
            if (floorStyle != null)
            {
                items++;
                var tag = RoomTypes.SurfaceStyleTag(floorStyle);
                if (tag != null && RoomTypes.HasTag(clientStyle, tag)) match++;
            }
            a.style = items > 0 ? 100f * match / items : 0f;
        }
        r.attributes = a;
    }

    int PairBonus(FurniturePiece f)
    {
        int n = 0;
        foreach (var o in grid.EnumerateFurniture())
        {
            if (o == null || o == f || o.level != f.level) continue;
            if (!RoomTypes.IsPair(f.itemName, o.itemName)) continue;
            Vector3 d = o.transform.localPosition - f.transform.localPosition;
            if (d.x * d.x + d.z * d.z <= cfg.pairRange * cfg.pairRange) n += cfg.pairBonus;
        }
        return n;
    }

    public float FunctionScore(SpaceRoom r, RoomTypes.Def def)
    {
        if (def == null || !CoreMet(r, def)) return 0f;
        if (def.extras.Length == 0) return 100f;
        float got = 0f;
        foreach (var e in def.extras) got += NeedMet(r, e) / (float)e.count;
        return cfg.functionCoreShare + (100f - cfg.functionCoreShare) * got / def.extras.Length;
    }

    string MajorityFloorStyle(SpaceRoom r)
    {
        var counts = new Dictionary<string, int>();
        foreach (var f in grid.EnumerateFloors())
        {
            if (f.level != r.level || !r.cellSet.Contains(new Vector2Int(f.x, f.z)) || string.IsNullOrEmpty(f.styleName)) continue;
            counts.TryGetValue(f.styleName, out int n);
            counts[f.styleName] = n + 1;
        }
        string best = null; int bn = 0;
        foreach (var kv in counts) if (kv.Value > bn || (kv.Value == bn && string.CompareOrdinal(kv.Key, best) < 0)) { best = kv.Key; bn = kv.Value; }
        return best;
    }

    // ---------------------------------------------------------------- helpers for UI / NPC

    public Vector3 CellCenterLocal(int level, Vector2Int c) =>
        new Vector3((c.x + 0.5f) * cellSize, grid.LevelBaseY(level) + 0.12f, (c.y + 0.5f) * cellSize);

    public Vector3 SpawnLocal => new Vector3((streetSpawn.x + 1) * grid.SubCell, 0.02f, (streetSpawn.y + 1) * grid.SubCell);

    /// <summary>Habitable furniture totals (stats of pieces fully inside habitable rooms).</summary>
    public void ComputeHabitableStats()
    {
        habitableStats = default;
        foreach (var r in rooms)
        {
            if (!r.habitable) continue;
            foreach (var f in r.furniture)
            {
                var item = grid.FindItem(f.itemName);
                if (item != null) habitableStats += item.stats;
            }
        }
    }
}
