using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Flat and gable variants of the auto roof (TDD 1a). Same contract as
/// <see cref="BuildHipRoofMesh"/>: plot-local coordinates, the parent sits at the
/// grid origin of its level, the footprint is any set of cells, and the roof
/// surface carries a MeshCollider for geometry-first pointer picking.
/// </summary>
public partial class GridSystem
{
    [Header("Flat roof")]
    public float flatRoofThickness = 0.18f;
    public float parapetHeight = 0.32f;

    [System.NonSerialized] Material flatRoofMaterial;

    /// <summary>Flat slab over the footprint with a low parapet on every outer edge.</summary>
    void BuildFlatRoof(Transform parent, List<Vector2Int> cells)
    {
        if (flatRoofMaterial == null) flatRoofMaterial = CreateLitMaterial(new Color(0.58f, 0.57f, 0.55f));
        var inSet = new HashSet<Vector2Int>(cells);
        float s = cellSize, h = flatRoofThickness, T = 0.1f;

        var verts = new List<Vector3>();
        var tris = new List<int>();
        foreach (var c in cells)
        {
            float x0 = c.x * s, z0 = c.y * s, x1 = x0 + s, z1 = z0 + s;
            Quad(verts, tris, new Vector3(x0, h, z0), new Vector3(x0, h, z1), new Vector3(x1, h, z1), new Vector3(x1, h, z0)); // top
            Quad(verts, tris, new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1), new Vector3(x0, 0f, z1)); // underside
        }
        MakeRoofMeshObject(parent, "RoofMesh", verts, tris, flatRoofMaterial, true);

        // parapets: one segment per outer cell edge, centred on the wall line
        float ph = h + parapetHeight;
        void Parapet(Vector3 center, Vector3 size)
        {
            var p = GameObject.CreatePrimitive(PrimitiveType.Cube);
            p.name = "Parapet";
            p.transform.SetParent(parent, false);
            p.transform.localPosition = center;
            // 1 cm thicker than the wall under it, whose top sits a few mm proud
            // (GridSystem.WallDepth): their side faces must not share a plane
            p.transform.localScale = size.x < size.z ? new Vector3(size.x + 0.01f, size.y, size.z)
                                                     : new Vector3(size.x, size.y, size.z + 0.01f);
            p.GetComponent<MeshRenderer>().sharedMaterial = wallMaterial;
        }
        foreach (var c in cells)
        {
            float cx = (c.x + 0.5f) * s, cz = (c.y + 0.5f) * s;
            if (!inSet.Contains(new Vector2Int(c.x + 1, c.y))) Parapet(new Vector3((c.x + 1) * s, ph * 0.5f, cz), new Vector3(T, ph, s + T));
            if (!inSet.Contains(new Vector2Int(c.x - 1, c.y))) Parapet(new Vector3(c.x * s, ph * 0.5f, cz), new Vector3(T, ph, s + T));
            if (!inSet.Contains(new Vector2Int(c.x, c.y + 1))) Parapet(new Vector3(cx, ph * 0.5f, (c.y + 1) * s), new Vector3(s + T, ph, T));
            if (!inSet.Contains(new Vector2Int(c.x, c.y - 1))) Parapet(new Vector3(cx, ph * 0.5f, c.y * s), new Vector3(s + T, ph, T));
        }
    }

    /// <summary>
    /// Gable roof: like the hip roof, but the eave distance is measured only
    /// across the ridge (1-D), so the roof slopes on two sides and the two ends
    /// stay vertical. The ridge runs along the footprint's longer side; the
    /// triangular gable ends are closed with wall-coloured faces.
    /// </summary>
    public void BuildGableRoofMesh(Transform parent, List<Vector2Int> cells, Material m)
    {
        var inSet = new HashSet<Vector2Int>(cells);
        int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
        foreach (var c in cells)
        {
            minX = Mathf.Min(minX, c.x); maxX = Mathf.Max(maxX, c.x);
            minZ = Mathf.Min(minZ, c.y); maxZ = Mathf.Max(maxZ, c.y);
        }
        bool ridgeAlongX = (maxX - minX) >= (maxZ - minZ);
        var across = ridgeAlongX ? new Vector2Int(0, 1) : new Vector2Int(1, 0); // slope direction
        var along = ridgeAlongX ? new Vector2Int(1, 0) : new Vector2Int(0, 1);  // ridge direction

        // 1-D distance to the eave, counted across the ridge (boundary rows = 1)
        var dist = new Dictionary<Vector2Int, int>();
        foreach (var c in cells)
        {
            int up = 0, down = 0;
            for (var n = c; inSet.Contains(n); n += across) up++;
            for (var n = c; inSet.Contains(n); n -= across) down++;
            dist[c] = Mathf.Min(up, down);
        }
        int D(Vector2Int c) => inSet.Contains(c) ? dist[c] : 0;

        // Corner height: the four cells around a corner form two cross-ridge pairs
        // (one per side of the corner along the ridge). Each pair gives the lower of
        // its two distances; the higher pair wins, so the gable ends stay vertical.
        float CornerH(int cx, int cz)
        {
            Vector2Int a0, a1, b0, b1;
            if (ridgeAlongX) { a0 = new Vector2Int(cx - 1, cz - 1); a1 = new Vector2Int(cx - 1, cz); b0 = new Vector2Int(cx, cz - 1); b1 = new Vector2Int(cx, cz); }
            else { a0 = new Vector2Int(cx - 1, cz - 1); a1 = new Vector2Int(cx, cz - 1); b0 = new Vector2Int(cx - 1, cz); b1 = new Vector2Int(cx, cz); }
            int best = 0;
            if (inSet.Contains(a0) || inSet.Contains(a1)) best = Mathf.Max(best, Mathf.Min(D(a0), D(a1)));
            if (inSet.Contains(b0) || inSet.Contains(b1)) best = Mathf.Max(best, Mathf.Min(D(b0), D(b1)));
            return best * roofPitch;
        }

        var verts = new List<Vector3>();
        var tris = new List<int>();
        var endVerts = new List<Vector3>();
        var endTris = new List<int>();
        float s = cellSize;
        foreach (var c in cells)
        {
            float x0 = c.x * s, z0 = c.y * s, x1 = x0 + s, z1 = z0 + s;
            var a = new Vector3(x0, CornerH(c.x, c.y), z0);
            var b = new Vector3(x1, CornerH(c.x + 1, c.y), z0);
            var cc = new Vector3(x1, CornerH(c.x + 1, c.y + 1), z1);
            var d = new Vector3(x0, CornerH(c.x, c.y + 1), z1);
            var mid = new Vector3((x0 + x1) * 0.5f, (a.y + b.y + cc.y + d.y) * 0.25f, (z0 + z1) * 0.5f);
            Tri(verts, tris, a, mid, b); Tri(verts, tris, b, mid, cc); Tri(verts, tris, cc, mid, d); Tri(verts, tris, d, mid, a);
            Quad(verts, tris, new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1), new Vector3(x0, 0f, z1)); // underside

            // gable ends: close the vertical gap where the ridge line leaves the footprint
            if (!inSet.Contains(c + along))
            {
                if (ridgeAlongX) TwoSidedQuad(endVerts, endTris, new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1), cc, b);
                else TwoSidedQuad(endVerts, endTris, new Vector3(x0, 0f, z1), new Vector3(x1, 0f, z1), cc, d);
            }
            if (!inSet.Contains(c - along))
            {
                if (ridgeAlongX) TwoSidedQuad(endVerts, endTris, new Vector3(x0, 0f, z0), new Vector3(x0, 0f, z1), d, a);
                else TwoSidedQuad(endVerts, endTris, new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), b, a);
            }
        }
        MakeRoofMeshObject(parent, "RoofMesh", verts, tris, m, true);
        if (endVerts.Count > 0) MakeRoofMeshObject(parent, "GableEnds", endVerts, endTris, wallMaterial, false);
    }

    // ---- mesh helpers ------------------------------------------------------

    static void Tri(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c)
    {
        int i = verts.Count;
        verts.Add(a); verts.Add(b); verts.Add(c);
        tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
    }

    static void Quad(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        Tri(verts, tris, a, b, c);
        Tri(verts, tris, a, c, d);
    }

    static void TwoSidedQuad(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        Quad(verts, tris, a, b, c, d);
        Quad(verts, tris, a, d, c, b);
    }

    static void MakeRoofMeshObject(Transform parent, string name, List<Vector3> verts, List<int> tris, Material m, bool collider)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var mesh = new Mesh { name = name };
        if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = m;
        if (collider) go.AddComponent<MeshCollider>().sharedMesh = mesh; // geometry-first pointer picking
    }
}
