using UnityEngine;

/// <summary>
/// Player-facing building rules (TDD 1b Foundation Buildings, 1f Error Tolerant
/// Lessons). Each check returns null when the action is allowed, otherwise a
/// message saying why it failed and how to fix it.
///
/// These sit on top of the low-level CanPlace* checks, which stay permissive so
/// old saves (e.g. walls built before the floor rule) still load.
/// </summary>
public partial class GridSystem
{
    // ---- 1b foundations -------------------------------------------------

    /// <summary>True when a floor tile touches this wall edge on either side.</summary>
    public bool EdgeHasFloor(int x, int z, int dir, int level)
    {
        // dir 0: edge between cells (x, z-1) and (x, z); dir 1: between (x-1, z) and (x, z)
        if (HasFloor(x, z, level)) return true;
        return dir == 0 ? HasFloor(x, z - 1, level) : HasFloor(x - 1, z, level);
    }

    /// <summary>True when a floor tile or balcony deck touches this edge on either side.</summary>
    public bool EdgeHasDeck(int x, int z, int dir, int level)
    {
        if (HasDeck(x, z, level)) return true;
        return dir == 0 ? HasDeck(x, z - 1, level) : HasDeck(x - 1, z, level);
    }

    /// <summary>True when some staircase on the storey below reaches <paramref name="level"/>.</summary>
    public bool LevelHasStairAccess(int level)
    {
        if (level <= 0) return true;
        foreach (var s in stairs.Values) if (s.level == level - 1) return true;
        return false;
    }

    bool EdgeInPlot(int x, int z, int dir) =>
        dir == 0 ? (x >= 0 && x < width && z >= 0 && z <= height)
                 : (x >= 0 && x <= width && z >= 0 && z < height);

    bool CellInPlot(int x, int z) => x >= 0 && x < width && z >= 0 && z < height;

    static string Storey(int level) => level == 0 ? "the ground floor" : "floor " + (level + 1);

    public const string OutsidePlot =
        "Outside the plot: you can only build inside the lot lines. Move back onto the grid.";

    // ---- 1f catches -----------------------------------------------------

    /// <summary>New wall on an edge (catches: outside plot, overlapping, wall with no floor).</summary>
    public string WallRuleError(int x, int z, int dir, int level)
    {
        if (level < 0 || level >= maxLevels || !EdgeInPlot(x, z, dir)) return OutsidePlot;
        if (HasWall(x, z, dir, level))
            return "There's already a wall here. Erase it first, or pick a wall style to repaint it.";
        if (TryGetEdgePiece(x, z, dir, level, out var low))
            return "There's a " + EdgeLabel(low.kind) + " on this edge. Erase it first to build a full wall.";
        if (!EdgeHasFloor(x, z, dir, level))
            return "Walls need a floor: lay a floor tile next to this edge first, then build the wall.";
        return null;
    }

    public static string EdgeLabel(EdgeKind k)
    {
        switch (k)
        {
            case EdgeKind.HalfWall: return "half-wall";
            case EdgeKind.Railing: return "railing";
            case EdgeKind.LowWall: return "low wall";
            case EdgeKind.FenceGate: return "fence gate";
            default: return "fence";
        }
    }

    /// <summary>True when a fence runs straight on from this edge (either end).</summary>
    public bool EdgeHasFenceInLine(int x, int z, int dir, int level)
    {
        bool Fence(int ex, int ez) => TryGetEdgePiece(ex, ez, dir, level, out var e) && e.kind == EdgeKind.Fence;
        return dir == 0 ? Fence(x - 1, z) || Fence(x + 1, z) : Fence(x, z - 1) || Fence(x, z + 1);
    }

    /// <summary>New half-wall / railing / fence (catches: outside plot, overlapping,
    /// no floor; fences only on the ground).</summary>
    public string EdgeRuleError(EdgeKind kind, int x, int z, int dir, int level)
    {
        if (level < 0 || level >= maxLevels || !EdgeInPlot(x, z, dir)) return OutsidePlot;
        if (HasWall(x, z, dir, level))
            return "There's already a wall on this edge. Erase it first to put a " + EdgeLabel(kind) + " here.";
        if (TryGetEdgePiece(x, z, dir, level, out var low))
            return low.kind == kind
                ? "There's already a " + EdgeLabel(kind) + " here. Pick a style to repaint it, or Erase it."
                : "There's a " + EdgeLabel(low.kind) + " on this edge. Erase it first.";
        if (kind == EdgeKind.Fence || kind == EdgeKind.FenceGate)
        {
            if (level != 0)
                return "Fences stand in the yard: build them on the ground floor. Use a railing up here.";
            if (kind == EdgeKind.FenceGate && !EdgeHasFenceInLine(x, z, dir, level))
                return "A gate hangs in a fence: build a fence segment right next to this edge, in line with it, first.";
            return null; // yards have no floor tiles, so fences don't need one
        }
        if (!EdgeHasDeck(x, z, dir, level))
            return "A " + EdgeLabel(kind) + " needs a floor or balcony next to this edge. Lay one first.";
        return null;
    }

    /// <summary>New pillar on a grid point (catches: outside plot, overlapping,
    /// nothing to stand on).</summary>
    public string PillarRuleError(int x, int z, int level)
    {
        if (level < 0 || level >= maxLevels || x < 0 || x > width || z < 0 || z > height) return OutsidePlot;
        if (HasPillar(x, z, level)) return "There's already a pillar here. Pick a style to repaint it, or Erase it.";
        if (level > 0 && !HasDeck(x, z, level) && !HasDeck(x - 1, z, level)
            && !HasDeck(x, z - 1, level) && !HasDeck(x - 1, z - 1, level))
            return "Pillars need something to stand on: lay a floor tile or balcony next to this point first.";
        return null; // on the ground a pillar can stand in the yard
    }

    /// <summary>New engawa / split-level floor (catches: outside plot, overlapping,
    /// engawa off the floor edge, split level with no floor, blocked stairs).</summary>
    public string PlatformRuleError(PlatformKind kind, int x, int z, int level)
    {
        if (level < 0 || level >= maxLevels || !CellInPlot(x, z)) return OutsidePlot;
        if (TryGetPlatform(x, z, level, out var existing))
            return existing.kind == kind
                ? "There's already a " + PlatformLabel(kind) + " here. Pick a style to repaint it, or Erase it."
                : "There's a " + PlatformLabel(existing.kind) + " on this cell. Erase it first.";
        if (kind == PlatformKind.Engawa)
        {
            if (level != 0)
                return "An engawa is a ground-floor veranda. Use a balcony on upper floors.";
            if (HasFloor(x, z, level))
                return "This cell is indoors. An engawa runs outside, along the edge of the floor.";
            if (!CellTouchesFloor(x, z, level))
                return "An engawa needs a floor edge: put it right next to a floor tile of the house.";
            return null;
        }
        if (!HasFloor(x, z, level))
            return "A split-level floor is raised on a floor tile. Lay a floor tile here first.";
        if (HasStair(x, z, level) || (level > 0 && HasStair(x, z, level - 1)))
            return "Blocked stairs: a raised floor here would block the staircase. Pick another cell.";
        return null;
    }

    /// <summary>New skylight / chimney (catches: outside plot, overlapping, no roof).</summary>
    public string FixtureRuleError(RoofFixtureKind kind, int x, int z, int level)
    {
        if (level < 0 || level >= maxLevels || !CellInPlot(x, z)) return OutsidePlot;
        string label = FixtureLabel(kind);
        if (TryGetFixture(x, z, level, out var existing))
            return existing.kind == kind
                ? "There's already a " + label + " here. Pick a style to repaint it, or Erase it."
                : "There's a " + FixtureLabel(existing.kind) + " on this roof cell. Erase it first.";
        if (!CellHasRoof(x, z, level))
            return "A " + label + " sits in a roof: put a roof over this cell first "
                 + "(stay on this level and use the Roof tool).";
        return null;
    }

    /// <summary>New balcony deck (catches: ground level, outside plot, overlapping,
    /// blocked stairs, balcony with no pillar).</summary>
    public string BalconyRuleError(int x, int z, int level)
    {
        if (level <= 0)
            return "Balconies hang off upper floors. Go up a level (Level Up), or use floor tiles on the ground.";
        if (level >= maxLevels || !CellInPlot(x, z)) return OutsidePlot;
        if (HasBalcony(x, z, level)) return "There's already a balcony here. Pick a style to repaint it, or Erase it.";
        if (HasFloor(x, z, level)) return "This cell is already indoors (it has a floor tile). Balconies go outside the walls.";
        if (HasStair(x, z, level - 1))
            return "That's the stairwell: a balcony here would block the stairs. Leave this opening clear.";
        if (!CellHasPillarBelow(x, z, level))
            return "Balconies need pillars: put a pillar on " + Storey(level - 1)
                 + " at one of this cell's corners first.";
        return null;
    }

    /// <summary>New floor tile (catches: outside plot, overlapping, upper floor with no
    /// stairs, blocked stairs).</summary>
    public string FloorRuleError(int x, int z, int level)
    {
        if (level < 0 || level >= maxLevels || !CellInPlot(x, z)) return OutsidePlot;
        if (HasFloor(x, z, level)) return "This tile is already floored. Pick a floor style to repaint it.";
        if (HasBalcony(x, z, level)) return "There's a balcony on this cell. Erase it first to lay a floor here.";
        if (HasEngawa(x, z, level)) return "There's an engawa on this cell. Erase it first to lay a floor here.";
        if (level > 0 && HasStair(x, z, level - 1))
            return "That's the stairwell: a floor here would block the stairs. Leave this opening clear.";
        if (!LevelHasStairAccess(level))
            return "Upper floors need stairs: build a staircase on " + Storey(level - 1)
                 + " first, so people can reach " + Storey(level) + ".";
        return null;
    }

    /// <summary>Door or window on an edge (catches: outside plot, door with no wall).</summary>
    public string OpeningRuleError(int x, int z, int dir, int level, WallOpening opening)
    {
        if (level < 0 || level >= maxLevels || !EdgeInPlot(x, z, dir)) return OutsidePlot;
        if (!HasWall(x, z, dir, level))
        {
            string what = OpeningLabel(opening);
            what = (what.StartsWith("a") ? "An " : "A ") + what;
            return what + " needs a full wall to sit in. Build a wall on this edge first, then add it.";
        }
        return null;
    }

    /// <summary>New staircase (catches: outside plot, top level, overlapping, blocked
    /// stairs, stairs with no floor under them).</summary>
    public string StairRuleError(int x, int z, int rot, int level)
    {
        if (level < 0 || level >= maxLevels) return OutsidePlot;
        if (level >= maxLevels - 1)
            return "Stairs can't go on the top floor: there is nothing above to climb to.";
        int tx = x + StairDX[rot], tz = z + StairDZ[rot];
        if (!CellInPlot(x, z) || !CellInPlot(tx, tz))
            return "The staircase runs off the plot. Rotate it or move it further inside.";
        if (HasStair(x, z, level) || HasStair(tx, tz, level))
            return "Another staircase is already here. Erase it or pick an empty spot.";
        if (StairCrossesWall(x, z, tx, tz, level))
            return "Blocked stairs: a wall cuts across this staircase. Erase that wall or rotate the stairs.";
        if (level > 0 && (!HasFloor(x, z, level) || !HasFloor(tx, tz, level)))
            return "Stairs need a floor to stand on. Lay floor tiles under both cells of the staircase first.";
        return null;
    }

    bool StairCrossesWall(int x, int z, int tx, int tz, int level)
    {
        if (tx == x + 1) return HasWall(x + 1, z, 1, level);
        if (tx == x - 1) return HasWall(x, z, 1, level);
        if (tz == z + 1) return HasWall(x, z + 1, 0, level);
        if (tz == z - 1) return HasWall(x, z, 0, level);
        return false;
    }

    /// <summary>Auto roof on a level (catch: unsupported roof).</summary>
    public string RoofRuleError(int level)
    {
        if (level <= 0)
            return "Unsupported roof: a roof sits on top of walls. Go up one level (Level Up) to roof the floor below.";
        if (!CanPlaceAutoRoof(level))
            return "Unsupported roof: there's no closed ring of walls on " + Storey(level - 1)
                 + " to hold it up. Close the walls into a room first.";
        return null;
    }

    // ---- budget (catch: out of budget) ----------------------------------

    /// <summary>Price of the auto roof that would be generated on this level, minus
    /// the roof it replaces.</summary>
    public int RoofCostDelta(int level)
    {
        int newCells = ComputeRoofableCells(level).Count;
        int oldCells = 0;
        foreach (var r in roofs.Values) if (r.level == level) oldCells++;
        return (newCells - oldCells) * roofPricePerCell;
    }
}
