using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Small builder for houses in code: used by the evaluation tests and by the
/// editor demo menu (UIKEA → Evaluation → Build reference house) to show a
/// complete, passing commission. It only calls GridSystem's public placement
/// API, so whatever it builds a player could build by hand.
/// </summary>
public class HouseKit
{
    public readonly GridSystem g;
    public HouseKit(GridSystem grid) { g = grid; g.EnsureInit(); }

    /// <summary>Floor a w×d rectangle and close its outline with walls (shared walls are reused).</summary>
    public void Room(int x0, int z0, int w, int d, int level = 0)
    {
        for (int x = x0; x < x0 + w; x++)
            for (int z = z0; z < z0 + d; z++)
                if (!g.HasFloor(x, z, level)) g.PlaceFloor(x, z, level);
        for (int x = x0; x < x0 + w; x++)
        {
            if (!g.HasWall(x, z0, 0, level)) g.PlaceWall(x, z0, 0, level);
            if (!g.HasWall(x, z0 + d, 0, level)) g.PlaceWall(x, z0 + d, 0, level);
        }
        for (int z = z0; z < z0 + d; z++)
        {
            if (!g.HasWall(x0, z, 1, level)) g.PlaceWall(x0, z, 1, level);
            if (!g.HasWall(x0 + w, z, 1, level)) g.PlaceWall(x0 + w, z, 1, level);
        }
    }

    public void Opening(int x, int z, int dir, WallOpening o, int level = 0)
    {
        if (g.TryGetWall(x, z, dir, level, out var w))
        {
            if (w.opening != o) g.ToggleOpening(x, z, dir, o, level);
        }
        else g.PlaceWall(x, z, dir, level, o);
    }

    public void Door(int x, int z, int dir, int level = 0) => Opening(x, z, dir, WallOpening.Door, level);
    public void Window(int x, int z, int dir, int level = 0) => Opening(x, z, dir, WallOpening.Window, level);
    public void Solid(int x, int z, int dir, int level = 0) => Opening(x, z, dir, WallOpening.None, level);

    public FurniturePiece Put(string item, int sx, int sz, int rot = 0, int level = 0)
    {
        var it = g.FindItem(item);
        if (it == null) { Debug.LogWarning("HouseKit: no catalog item " + item); return null; }
        return g.PlaceFurniture(it, sx, sz, rot, level);
    }

    /// <summary>Line furniture up along the room's north wall, row by row,
    /// keeping the south row and the east column free as a walkway.
    /// Returns the pieces that could not be placed.</summary>
    public List<string> Furnish(int x0, int z0, int w, int d, int level, params string[] items)
    {
        var left = new List<string>(items);
        int xEnd = (x0 + w - 1) * 4;           // east column stays free
        for (int row = z0 + d - 1; row > z0 && left.Count > 0; row--)
        {
            int sx = x0 * 4;
            for (int i = 0; i < left.Count;)
            {
                var it = g.FindItem(left[i]);
                if (it == null) { left.RemoveAt(i); continue; }
                int iw = Mathf.RoundToInt(it.size.x / g.SubCell), id = Mathf.RoundToInt(it.size.z / g.SubCell);
                int sz = row * 4 + 4 - id;
                if (sx + iw <= xEnd && sz >= (z0 + 1) * 4 && g.PlaceFurniture(it, sx, sz, 0, level) != null)
                {
                    sx += iw;
                    left.RemoveAt(i);
                }
                else i++;
            }
        }
        return left;
    }

    public void Roof(int storey, RoofShape shape = RoofShape.Hip) => g.PlaceAutoRoof(storey + 1, shape);

    public void Clear() => g.ClearAll();

    // ---- reference layouts ----------------------------------------------------------

    public struct RoomPlan
    {
        public int w;
        public string[] items;
        public bool windowSouth, windowNorth, windowEast;
        public RoomPlan(int w, bool south, bool north, params string[] items)
        { this.w = w; this.items = items; windowSouth = south; windowNorth = north; windowEast = false; }
    }

    /// <summary>Rows of rooms (row 0 at the street). Doors: the front door in the
    /// first room's south wall, a door between neighbours in a row (south cell),
    /// and a door from each row's first room up into the next row (east column).
    /// Returns furniture that did not fit.</summary>
    public List<string> Rows(int x0, int z0, int depth, params RoomPlan[][] rows)
    {
        var missing = new List<string>();
        int z = z0;
        for (int r = 0; r < rows.Length; r++)
        {
            int x = x0;
            foreach (var plan in rows[r]) { Room(x, z, plan.w, depth); x += plan.w; }
            z += depth;
        }
        z = z0;
        for (int r = 0; r < rows.Length; r++)
        {
            int x = x0;
            for (int c = 0; c < rows[r].Length; c++)
            {
                var p = rows[r][c];
                if (r == 0 && c == 0) Door(x + 1, z, 0);
                if (c > 0) Door(x, z, 1);
                if (r + 1 < rows.Length && c == 0) Door(x + p.w - 1, z + depth, 0);
                if (p.windowSouth && r == 0) Window(x + (c == 0 ? 0 : 1), z, 0);
                if (p.windowNorth && r == rows.Length - 1) Window(x + 1, z + depth, 0);
                if (c == rows[r].Length - 1) Window(x + p.w, z + depth - 1, 1); // east outside wall
                missing.AddRange(Furnish(x, z, p.w, depth, 0, p.items));
                x += p.w;
            }
            z += depth;
        }
        Roof(0);
        return missing;
    }
}
