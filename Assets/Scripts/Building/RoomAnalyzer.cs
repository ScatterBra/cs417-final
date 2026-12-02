using System.Collections.Generic;
using UnityEngine;

/// <summary>A detected room on one storey (legacy view of <see cref="SpaceRoom"/>).</summary>
public class RoomInfo
{
    public int level;
    public List<Vector2Int> cells = new List<Vector2Int>();
    public float areaM2;
    public int Area => cells.Count; // cells; use areaM2 for square metres
    public Dictionary<string, int> windowsByFacing = new Dictionary<string, int>(); // exterior windows only
    public int doorCount;
    public List<string> furnitureNames = new List<string>(); // pieces fully inside
    public string inferredType = "room";

    public int WindowsFacing(string facing) =>
        windowsByFacing.TryGetValue(facing, out var n) ? n : 0;
}

/// <summary>
/// Legacy entry point kept for the tour camera and trophies. Rooms, furniture
/// ownership and types come from <see cref="SpaceAnalysis"/>, so every caller
/// sees the same rooms as the client evaluation.
/// </summary>
public static class RoomAnalyzer
{
    public static List<RoomInfo> AnalyzeLevel(GridSystem grid, int level) => Convert(new SpaceAnalysis(grid), level);

    public static List<RoomInfo> Convert(SpaceAnalysis space, int level)
    {
        var list = new List<RoomInfo>();
        foreach (var r in space.rooms)
        {
            if (r.level != level) continue;
            var info = new RoomInfo
            {
                level = r.level, areaM2 = r.area, doorCount = r.doors.Count,
                inferredType = string.IsNullOrEmpty(r.type) ? "room" : r.type,
            };
            info.cells.AddRange(r.cells);
            foreach (var kv in r.exteriorWindowsByFacing) info.windowsByFacing[kv.Key] = kv.Value;
            foreach (var f in r.furniture) info.furnitureNames.Add(f.itemName);
            list.Add(info);
        }
        return list;
    }
}
