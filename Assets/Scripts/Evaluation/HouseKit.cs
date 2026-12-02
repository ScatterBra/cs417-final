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

    static RoomPlan P(int w, bool s, bool n, params string[] items) => new RoomPlan(w, s, n, items);

    static readonly string[] BedSet = { "Bed", "Chair" };
    static readonly string[] BathSet = { "Toilet", "Bathtub" };
    static readonly string[] KitchenSet = { "KitchenCounter", "Fridge", "Chair" };
    static readonly string[] DiningSet = { "Table", "Chair", "Chair", "Chair" };
    static readonly string[] LivingSet = { "Sofa", "Table", "Chair" };

    /// <summary>A passing, starter-furniture-only house for story level <paramref name="index"/>
    /// (used by the feasibility tests and the editor demo menu).</summary>
    public void Reference(int index)
    {
        switch (index)
        {
            case 0: Rows(2, 2, 3, new[] { P(3, true, true, "Bed"), P(3, true, false, "Sofa", "Table") }); break;
            case 1: Rows(2, 2, 3, new[] { P(3, true, false, LivingSet), P(3, true, true, "Bed", "Chair", "Chair"), P(3, false, true, BathSet) }); break;
            case 2:
                Rows(2, 2, 3,
                    new[] { P(3, true, false, KitchenSet), P(3, true, false, DiningSet), P(3, true, false, BathSet) },
                    new[] { P(3, false, true, BedSet), P(3, false, true, BedSet), P(3, false, true, "Crib", "Chair") });
                break;
            case 3:
                Rows(2, 2, 3,
                    new[] { P(3, true, false, "Sofa", "Chair", "Chair"), P(3, true, false, "Desk", "Chair", "Bookshelf", "Chair"), P(3, true, false, KitchenSet) },
                    new[] { P(3, false, true, "Bed", "Chair"), P(3, false, true, BathSet) });
                break;
            case 4:
                Rows(2, 2, 3,
                    new[] { P(6, true, false, "Sofa", "Table", "Chair", "Chair", "Chair", "Chair"), P(3, true, false, KitchenSet), P(3, true, false, DiningSet) },
                    new[] { P(6, false, true, "Bed", "Chair", "Chair", "Chair"), P(3, false, true, "Bed", "Chair"), P(3, false, true, BathSet) });
                break;
            case 5:
                Rows(2, 2, 3,
                    new[] { P(3, true, false, "Bed", "Sofa"), P(3, true, false, "Desk", "Chair", "Bookshelf", "Chair"), P(3, true, true, BathSet) },
                    new[] { P(3, false, true, "KitchenCounter", "Fridge", "Sofa") });
                break;
            case 6:
                Rows(1, 2, 3, new[]
                {
                    P(7, true, false, "Sofa", "Table", "Chair", "Chair", "Chair", "Chair", "Chair", "Chair"),
                    P(3, true, false, "Desk", "Chair", "Bookshelf"), P(3, false, true, BedSet), P(3, false, true, BathSet), P(3, true, false, KitchenSet),
                });
                break;
            case 7:
                Rows(2, 2, 3,
                    new[] { P(3, true, false, LivingSet), P(3, true, false, KitchenSet), P(3, true, false, DiningSet), P(3, true, false, "TeaTable", "FloorCushion", "FloorCushion", "Chair") },
                    new[] { P(3, false, true, BedSet), P(3, false, true, BedSet), P(3, false, true, BedSet), P(3, false, true, BathSet) });
                break;
        }
    }


    /// <summary>Dream House (level 4) on two storeys: living, kitchen, dining and bath
    /// on the ground floor, stairs in the living room, three bedrooms upstairs.
    /// Exercises stairs, the stairwell opening, floors-as-cover and the NPC climb.</summary>
    public void ReferenceTwoStorey()
    {
        // ground floor (doors between rooms sit in the free south row, like Rows)
        Room(2, 2, 6, 3); Room(8, 2, 3, 3); Room(11, 2, 3, 3); Room(2, 5, 3, 3);
        Door(3, 2, 0); Door(8, 2, 1); Door(11, 2, 1); Door(4, 5, 0);
        Window(6, 2, 0); Window(9, 2, 0); Window(12, 2, 0); Window(14, 3, 1); Window(3, 8, 0);
        g.PlaceStair(5, 3, 0, 0);                       // climbs +X: (5,3)->(6,3), lands on (7,3) upstairs
        Furnish(2, 3, 3, 2, 0, "Table", "Chair");       // keeps (4,4) free for the bathroom door
        Furnish(5, 3, 3, 2, 0, "Sofa", "Chair");
        Furnish(8, 2, 3, 3, 0, KitchenSet);
        Furnish(11, 2, 3, 3, 0, DiningSet);
        Furnish(2, 5, 3, 3, 0, BathSet);
        // upstairs: A over the west part and the bathroom, B with the stairwell, C east
        Room(2, 2, 3, 6, 1); Room(5, 2, 6, 3, 1); Room(11, 2, 3, 3, 1);
        g.RemoveFloor(5, 3, 1); g.RemoveFloor(6, 3, 1);  // the stairwell stays open
        Door(5, 4, 1, 1); Door(11, 2, 1, 1);
        Window(2, 3, 1, 1); Window(3, 8, 0, 1); Window(8, 5, 0, 1); Window(14, 3, 1, 1); Window(12, 2, 0, 1);
        Furnish(2, 2, 3, 6, 1, "Bed", "Chair", "Chair");
        Furnish(8, 2, 3, 3, 1, "Bed");                  // keeps the landing (7,3) and the south row free
        Furnish(11, 2, 3, 3, 1, "Bed", "Chair");
        Roof(1);
    }
}
