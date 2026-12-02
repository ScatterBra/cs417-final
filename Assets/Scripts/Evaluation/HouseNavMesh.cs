using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Runtime NavMesh for the client tour, baked from the same walk model the
/// evaluator uses (SpaceAnalysis): every walkable sub-cell becomes floor,
/// every sub-cell boundary the evaluator refuses to cross (walls, windows,
/// the sides of a doorway, low edges) becomes a thin blocker, and every
/// staircase becomes a ramp from its entry cell to its landing. So the NPC can
/// walk exactly where the reachability rule says a person can, and nowhere else.
/// </summary>
public static class HouseNavMesh
{
    static NavMeshDataInstance instance;
    static NavMeshData data;

    public const float AgentRadius = 0.12f;
    public const float AgentHeight = 1.3f;

    public static bool Build(SpaceAnalysis space)
    {
        Clear();
        if (space == null || space.grid == null) return false;
        var grid = space.grid;
        var xf = grid.transform;
        float sub = grid.SubCell;
        var sources = new List<NavMeshBuildSource>();
        int pw = grid.width * 4, ph = grid.height * 4, m = SpaceAnalysis.Margin;

        Matrix4x4 At(Vector3 local, Quaternion rot) => Matrix4x4.TRS(xf.TransformPoint(local), xf.rotation * rot, Vector3.one);
        void Box(Vector3 localCenter, Vector3 size, Quaternion rot, int area) =>
            sources.Add(new NavMeshBuildSource { shape = NavMeshBuildSourceShape.Box, size = size, transform = At(localCenter, rot), area = area });

        for (int l = 0; l < space.levels; l++)
        {
            float top = grid.LevelBaseY(l) + 0.05f;
            // floor: run-length merged rows of walkable sub-cells
            for (int j = -m; j < ph + m; j++)
            {
                int run = int.MinValue;
                for (int i = -m; i <= pw + m; i++)
                {
                    bool w = i < pw + m && space.Walkable(l, i, j);
                    if (w && run == int.MinValue) run = i;
                    if (!w && run != int.MinValue)
                    {
                        float x0 = run * sub, x1 = i * sub;
                        Box(new Vector3((x0 + x1) * 0.5f, top - 0.05f, (j + 0.5f) * sub), new Vector3(x1 - x0, 0.1f, sub), Quaternion.identity, 0);
                        run = int.MinValue;
                    }
                }
            }
            // blockers on refused boundaries between two walkable sub-cells
            for (int i = -m; i < pw + m; i++)
                for (int j = -m; j < ph + m; j++)
                {
                    if (!space.Walkable(l, i, j)) continue;
                    if (space.Walkable(l, i + 1, j) && !space.CanCross(l, i, j, i + 1, j))
                        Box(new Vector3((i + 1) * sub, top + 0.6f, (j + 0.5f) * sub), new Vector3(0.06f, 1.2f, sub), Quaternion.identity, 1);
                    if (space.Walkable(l, i, j + 1) && !space.CanCross(l, i, j, i, j + 1))
                        Box(new Vector3((i + 0.5f) * sub, top + 0.6f, (j + 1) * sub), new Vector3(sub, 1.2f, 0.06f), Quaternion.identity, 1);
                }
        }

        // stairs: a ramp over the two stair cells, from the base edge up to the landing edge
        float cs = grid.cellSize;
        foreach (var s in space.stairs)
        {
            var p = s.piece;
            if (p == null) continue;
            var d = Dir(p.rot);
            Vector3 baseEdge = new Vector3((p.x + 0.5f) * cs - d.x * 0.5f * cs, grid.LevelBaseY(p.level), (p.z + 0.5f) * cs - d.y * 0.5f * cs);
            Vector3 run = new Vector3(d.x, 0, d.y) * (2f * cs);
            Vector3 topEdge = baseEdge + run + Vector3.up * (grid.LevelBaseY(p.level + 1) - grid.LevelBaseY(p.level));
            Vector3 slope = topEdge - baseEdge;
            var rot = Quaternion.LookRotation(slope.normalized, Vector3.Cross(slope, Vector3.Cross(Vector3.up, slope)).normalized);
            Box((baseEdge + topEdge) * 0.5f + Vector3.up * 0.02f, new Vector3(cs * 0.9f, 0.1f, slope.magnitude + 0.1f), rot, 0);
        }

        var settings = NavMesh.GetSettingsByID(0);
        settings.agentRadius = AgentRadius;
        settings.agentHeight = AgentHeight;
        settings.agentClimb = 0.3f;
        settings.agentSlope = 60f;
        settings.overrideVoxelSize = true;
        settings.voxelSize = 0.04f;
        settings.overrideTileSize = true;
        settings.tileSize = 128;
        var size = new Vector3((grid.width + 6) * cs, grid.LevelBaseY(space.levels) + 4f, (grid.height + 6) * cs);
        var center = xf.TransformPoint(new Vector3(grid.width * cs * 0.5f, size.y * 0.5f - 1f, grid.height * cs * 0.5f));
        var bounds = new Bounds(center, size);
        data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
        if (data == null) return false;
        instance = NavMesh.AddNavMeshData(data);
        return instance.valid;
    }

    public static void Clear()
    {
        if (instance.valid) instance.Remove();
        instance = default;
        if (data != null) Object.Destroy(data);
        data = null;
    }

    public static int AgentTypeId => NavMesh.GetSettingsByID(0).agentTypeID;

    static Vector2Int Dir(int rot)
    {
        switch (((rot % 4) + 4) % 4)
        {
            case 0: return new Vector2Int(1, 0);
            case 1: return new Vector2Int(0, 1);
            case 2: return new Vector2Int(-1, 0);
            default: return new Vector2Int(0, -1);
        }
    }
}
