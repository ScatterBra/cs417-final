using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// The save-file / AI-scoring data model. Roof shapes are not stored — they are
/// re-derived from walls on load, so the file stays minimal and human-readable.
/// </summary>
[Serializable]
public class BuildingData
{
    public int version = 1;
    public string savedAt;
    public int width;
    public int height;
    public int maxLevels;
    public float cellSize;
    public float wallHeight;
    public List<WallEntry> walls = new List<WallEntry>();
    public List<FloorEntry> floors = new List<FloorEntry>();
    public List<StairEntry> stairs = new List<StairEntry>();
    public List<int> roofLevels = new List<int>();
    public List<string> roofShapes = new List<string>(); // parallel to roofLevels; absent in older saves
    public List<FurnEntry> furniture = new List<FurnEntry>();
    public List<EdgeEntry> edges = new List<EdgeEntry>(); // absent in older saves -> empty
    public List<PillarEntry> pillars = new List<PillarEntry>();
    public List<BalconyEntry> balconies = new List<BalconyEntry>();
    public List<PlatformEntry> platforms = new List<PlatformEntry>();
    public List<FixtureEntry> fixtures = new List<FixtureEntry>();
}

[Serializable] public class WallEntry { public int x, z, dir, level; public string opening; public string styleName; }
[Serializable] public class FloorEntry { public int x, z, level; public string style; }
[Serializable] public class StairEntry { public int x, z, rot, level; }
[Serializable] public class FurnEntry { public FurnitureFinish finish; public string item; public int sx, sz, rot, level; }
[Serializable] public class EdgeEntry { public int x, z, dir, level; public string kind; public string styleName; }
[Serializable] public class PillarEntry { public int x, z, level; public string styleName; }
[Serializable] public class BalconyEntry { public int x, z, level; public string styleName; }
[Serializable] public class PlatformEntry { public int x, z, level; public string kind; public string styleName; }
[Serializable] public class FixtureEntry { public int x, z, level; public string kind; public string styleName; }

/// <summary>Capture/apply the plot state as JSON; save/load it on disk.</summary>
public static class BuildingSerializer
{
    public static BuildingData Capture(GridSystem grid)
    {
        var d = new BuildingData
        {
            width = grid.width,
            height = grid.height,
            maxLevels = grid.maxLevels,
            cellSize = grid.cellSize,
            wallHeight = grid.wallHeight
        };
        foreach (var w in grid.EnumerateWalls())
            d.walls.Add(new WallEntry { x = w.x, z = w.z, dir = w.dir, level = w.level, styleName = w.styleName, opening = w.opening.ToString() });
        foreach (var f in grid.EnumerateFloors())
            d.floors.Add(new FloorEntry { x = f.x, z = f.z, level = f.level, style = f.styleName });
        foreach (var s in grid.EnumerateStairs())
            d.stairs.Add(new StairEntry { x = s.x, z = s.z, rot = s.rot, level = s.level });
        foreach (var r in grid.EnumerateRoofs())
        {
            d.roofLevels.Add(r.level);
            d.roofShapes.Add(r.shape.ToString()); // parallel to roofLevels
        }
        foreach (var f in grid.EnumerateFurniture())
            d.furniture.Add(new FurnEntry { finish = f.finish, item = f.itemName, sx = f.sx, sz = f.sz, rot = f.rot, level = f.level });
        foreach (var e in grid.EnumerateEdges())
            d.edges.Add(new EdgeEntry { x = e.x, z = e.z, dir = e.dir, level = e.level, kind = e.kind.ToString(), styleName = e.styleName });
        foreach (var p in grid.EnumeratePillars())
            d.pillars.Add(new PillarEntry { x = p.x, z = p.z, level = p.level, styleName = p.styleName });
        foreach (var b in grid.EnumerateBalconies())
            d.balconies.Add(new BalconyEntry { x = b.x, z = b.z, level = b.level, styleName = b.styleName });
        foreach (var p in grid.EnumeratePlatforms())
            d.platforms.Add(new PlatformEntry { x = p.x, z = p.z, level = p.level, kind = p.kind.ToString(), styleName = p.styleName });
        foreach (var fx in grid.EnumerateFixtures())
            d.fixtures.Add(new FixtureEntry { x = fx.x, z = fx.z, level = fx.level, kind = fx.kind.ToString(), styleName = fx.styleName });
        return d;
    }

    public static void Apply(GridSystem grid, BuildingData data)
    {
        grid.ClearAll();
        foreach (var w in data.walls)
        {
            var opening = WallOpening.None;
            Enum.TryParse(w.opening, true, out opening);
            grid.PlaceWall(w.x, w.z, w.dir, w.level, opening, w.styleName);
        }
        foreach (var f in data.floors)
            grid.PlaceFloor(f.x, f.z, f.level, f.style);
        if (data.pillars != null)
            foreach (var p in data.pillars) grid.PlacePillar(p.x, p.z, p.level, p.styleName);
        if (data.balconies != null)
            foreach (var b in data.balconies) grid.PlaceBalcony(b.x, b.z, b.level, b.styleName);
        if (data.platforms != null) // after floors and balconies; railings (edges) come next
            foreach (var p in data.platforms)
                if (Enum.TryParse(p.kind, true, out PlatformKind pk)) grid.PlacePlatform(pk, p.x, p.z, p.level, p.styleName);
        if (data.edges != null) // after balconies: railings may stand on them
            foreach (var e in data.edges)
                if (Enum.TryParse(e.kind, true, out EdgeKind kind))
                    grid.PlaceEdge(kind, e.x, e.z, e.dir, e.level, e.styleName);
        // cutOpening false: the saved floor list already reflects any stairwell cuts
        foreach (var s in data.stairs)
            grid.PlaceStair(s.x, s.z, s.rot, s.level, false);
        for (int i = 0; i < data.roofLevels.Count; i++)
        {
            var shape = RoofShape.Hip; // older saves: every roof was a hip roof
            if (data.roofShapes != null && i < data.roofShapes.Count) Enum.TryParse(data.roofShapes[i], true, out shape);
            grid.PlaceAutoRoof(data.roofLevels[i], shape);
        }
        if (data.fixtures != null) // after roofs: they seat on the roof surface
            foreach (var fx in data.fixtures)
                if (Enum.TryParse(fx.kind, true, out RoofFixtureKind fk)) grid.PlaceFixture(fk, fx.x, fx.z, fx.level, fx.styleName);
        foreach (var f in data.furniture)
            grid.PlaceFurniture(grid.FindItem(f.item), f.sx, f.sz, f.rot, f.level, f.finish);
    }

    public static string ToJson(GridSystem grid) => JsonUtility.ToJson(Capture(grid), true);

    static string PathFor(string slot) => Path.Combine(Application.persistentDataPath, slot + ".json");

    public static void SaveToFile(GridSystem grid, string slot)
    {
        var data = Capture(grid);
        data.savedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        string path = PathFor(slot);
        File.WriteAllText(path, JsonUtility.ToJson(data, true));
        Debug.Log($"Building saved to {path}");
    }

    public static bool LoadFromFile(GridSystem grid, string slot)
    {
        string path = PathFor(slot);
        if (!File.Exists(path)) return false;
        var data = JsonUtility.FromJson<BuildingData>(File.ReadAllText(path));
        if (data == null) return false;
        Apply(grid, data);
        return true;
    }
}
