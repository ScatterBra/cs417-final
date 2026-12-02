using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Building supplies (TDD 1e): every structural piece consumes Wood, Plaster,
/// Glass and/or Roof Tile. Like <see cref="ComputeTotalCost"/>, usage is
/// recomputed from the grid state, so placing, erasing, loading and resetting
/// can never drift out of sync. The job's stock lives on the Brief.
/// </summary>
public partial class GridSystem
{
    [System.Serializable]
    public struct MaterialBill
    {
        public int wood, plaster, glass, tile;

        public MaterialBill(int wood, int plaster, int glass, int tile)
        { this.wood = wood; this.plaster = plaster; this.glass = glass; this.tile = tile; }

        public static MaterialBill operator +(MaterialBill a, MaterialBill b) =>
            new MaterialBill(a.wood + b.wood, a.plaster + b.plaster, a.glass + b.glass, a.tile + b.tile);
        public static MaterialBill operator -(MaterialBill a, MaterialBill b) =>
            new MaterialBill(a.wood - b.wood, a.plaster - b.plaster, a.glass - b.glass, a.tile - b.tile);
        public static MaterialBill operator *(MaterialBill a, int n) =>
            new MaterialBill(a.wood * n, a.plaster * n, a.glass * n, a.tile * n);

        public bool IsEmpty => wood == 0 && plaster == 0 && glass == 0 && tile == 0;

        /// <summary>"3 plaster, 1 wood" (only the non-zero parts).</summary>
        public override string ToString()
        {
            var parts = new List<string>();
            if (wood != 0) parts.Add(wood + " wood");
            if (plaster != 0) parts.Add(plaster + " plaster");
            if (glass != 0) parts.Add(glass + " glass");
            if (tile != 0) parts.Add(tile + " roof tile");
            return parts.Count == 0 ? "none" : string.Join(", ", parts);
        }
    }

    // ---- bills per piece ----------------------------------------------------

    public static MaterialBill BillForWall(WallOpening opening)
    {
        var wall = new MaterialBill(1, 3, 0, 0);
        switch (opening)
        {
            case WallOpening.Door: return wall + new MaterialBill(2, 0, 0, 0);
            case WallOpening.Window: return wall + new MaterialBill(1, 0, 2, 0);
            case WallOpening.Shoji: return wall + new MaterialBill(3, 0, 0, 0);
            case WallOpening.ArchedDoor: return wall + new MaterialBill(2, 1, 0, 0);
            case WallOpening.Tokonoma: return wall + new MaterialBill(4, 0, 0, 0);
            default: return wall;
        }
    }

    public static MaterialBill BillForEdge(EdgeKind k)
    {
        switch (k)
        {
            case EdgeKind.HalfWall: return new MaterialBill(0, 2, 0, 0);
            case EdgeKind.LowWall: return new MaterialBill(0, 1, 0, 0);
            case EdgeKind.FenceGate: return new MaterialBill(2, 0, 0, 0);
            default: return new MaterialBill(1, 0, 0, 0); // railing, fence
        }
    }

    public static MaterialBill BillForFloor() => new MaterialBill(1, 0, 0, 0);
    public static MaterialBill BillForStair() => new MaterialBill(6, 0, 0, 0);
    public static MaterialBill BillForPillar() => new MaterialBill(2, 0, 0, 0);
    public static MaterialBill BillForBalcony() => new MaterialBill(2, 0, 0, 0);
    public static MaterialBill BillForPlatform(PlatformKind k) => new MaterialBill(2, 0, 0, 0); // both timber decks
    public static MaterialBill BillForFixture(RoofFixtureKind k) =>
        k == RoofFixtureKind.Skylight ? new MaterialBill(1, 0, 2, 0) : new MaterialBill(0, 3, 0, 1);

    /// <summary>Per covered cell: tiles on pitched roofs, a plaster slab on flat ones.</summary>
    public static MaterialBill BillForRoofCell(RoofShape shape) =>
        shape == RoofShape.Flat ? new MaterialBill(0, 2, 0, 0) : new MaterialBill(0, 0, 0, 2);

    // ---- totals ---------------------------------------------------------------

    /// <summary>Supplies used by everything currently built.</summary>
    public MaterialBill ComputeMaterialUse()
    {
        EnsureInit();
        var total = new MaterialBill();
        foreach (var w in walls.Values) total += BillForWall(w.opening);
        foreach (var e in edges.Values) total += BillForEdge(e.kind);
        total += BillForFloor() * floors.Count;
        total += BillForStair() * StairCount;
        total += BillForPillar() * pillars.Count;
        total += BillForBalcony() * balconies.Count;
        foreach (var p in platforms.Values) total += BillForPlatform(p.kind);
        foreach (var f in fixtures.Values) total += BillForFixture(f.kind);
        foreach (var r in roofs.Values) total += BillForRoofCell(r.shape); // one entry per covered cell
        return total;
    }

    /// <summary>Supply change if the roof on this level were (re)built with this shape.</summary>
    public MaterialBill RoofBillDelta(int level, RoofShape shape)
    {
        var bill = BillForRoofCell(shape) * ComputeRoofableCells(level).Count;
        foreach (var r in roofs.Values) if (r.level == level) bill -= BillForRoofCell(r.shape);
        return bill;
    }
}
