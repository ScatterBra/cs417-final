using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Low edge pieces: half-walls, railings and fences (TDD 1a). They mirror the
/// wall pipeline — same edge keys, one dictionary, a root transform, per-kind
/// SurfaceStyle catalogs in Resources, procedural geometry with an optional
/// style prefab — but live apart from <c>walls</c> so they never close rooms
/// or carry roofs.
/// </summary>
public partial class GridSystem
{
    [Header("Low edges (half-wall / railing / fence)")]
    public float halfWallHeight = 1.1f;
    public float railingHeight = 1.0f;
    public float fenceHeight = 1.2f;
    public float lowWallHeight = 0.6f;

    [Header("Prices (newer pieces)")]
    public int shojiPrice = 900;
    public int halfWallPrice = 300;
    public int railingPrice = 250;
    public int fencePrice = 150;
    public int lowWallPrice = 200;
    public int fenceGatePrice = 300;
    public int archedDoorPrice = 1000;
    public int tokonomaPrice = 1200;

    readonly Dictionary<long, EdgePiece> edges = new Dictionary<long, EdgePiece>();
    [System.NonSerialized] Transform edgeRoot;
    [System.NonSerialized] Dictionary<EdgeKind, SurfaceStyle[]> edgeStyles;
    [System.NonSerialized] Dictionary<EdgeKind, Dictionary<string, SurfaceStyle>> edgeStyleLookup;
    [System.NonSerialized] Dictionary<string, Material> edgeStyleMats;

    public int EdgeCount => edges.Count;

    static string EdgeName(EdgeKind k, int x, int z, int dir, int level) => $"Edge_{k}_{x}_{z}_{dir}_{level}";

    public float EdgeHeight(EdgeKind k)
    {
        switch (k)
        {
            case EdgeKind.HalfWall: return halfWallHeight;
            case EdgeKind.Railing: return railingHeight;
            case EdgeKind.LowWall: return lowWallHeight;
            default: return fenceHeight; // fence, fence gate
        }
    }

    public int EdgePrice(EdgeKind k)
    {
        switch (k)
        {
            case EdgeKind.HalfWall: return halfWallPrice;
            case EdgeKind.Railing: return railingPrice;
            case EdgeKind.LowWall: return lowWallPrice;
            case EdgeKind.FenceGate: return fenceGatePrice;
            default: return fencePrice;
        }
    }

    /// <summary>Masonry low edges (plaster look) vs timber ones.</summary>
    public static bool IsMasonryEdge(EdgeKind k) => k == EdgeKind.HalfWall || k == EdgeKind.LowWall;

    /// <summary>Hook for EnsureInit.</summary>
    void InitEdges()
    {
        edgeRoot = GetOrCreateChild("Edges");
        LoadEdgeStyles();
    }

    // ---- queries --------------------------------------------------------

    public bool HasEdge(int x, int z, int dir, int level = 0) => edges.ContainsKey(WallKey(x, z, dir, level));

    public bool TryGetEdgePiece(int x, int z, int dir, int level, out EdgePiece piece) =>
        edges.TryGetValue(WallKey(x, z, dir, level), out piece);

    public IEnumerable<EdgePiece> EnumerateEdges() => edges.Values;

    /// <summary>Low-level occupancy check (rules live in GridSystem.Rules).</summary>
    public bool CanPlaceEdge(int x, int z, int dir, int level = 0)
    {
        if (level < 0 || level >= maxLevels) return false;
        if (dir == 0) { if (x < 0 || x >= width || z < 0 || z > height) return false; }
        else { if (x < 0 || x > width || z < 0 || z >= height) return false; }
        return !HasWall(x, z, dir, level) && !HasEdge(x, z, dir, level);
    }

    /// <summary>Transform anchor: edge midpoint at floor level (geometry grows up from it).</summary>
    public Vector3 EdgeBaseLocal(int x, int z, int dir, int level)
    {
        var c = WallCenterLocal(x, z, dir, level);
        return new Vector3(c.x, LevelBaseY(level), c.z);
    }

    public Vector3 EdgeCenterWorld(EdgeKind k, int x, int z, int dir, int level) =>
        transform.TransformPoint(EdgeBaseLocal(x, z, dir, level) + Vector3.up * (EdgeHeight(k) * 0.5f));

    /// <summary>Ghost box for an edge piece (world axes).</summary>
    public Vector3 EdgeScaleFor(EdgeKind k, int dir)
    {
        float L = cellSize + wallThickness, T = Mathf.Max(wallThickness, 0.12f), H = EdgeHeight(k);
        return dir == 0 ? new Vector3(L, H, T) : new Vector3(T, H, L);
    }

    int EdgesCost()
    {
        int total = 0;
        foreach (var e in edges.Values) total += EdgePrice(e.kind);
        return total;
    }

    // ---- mutations ------------------------------------------------------

    public EdgePiece PlaceEdge(EdgeKind kind, int x, int z, int dir, int level = 0, string styleName = null)
    {
        EnsureInit();
        if (!CanPlaceEdge(x, z, dir, level)) return null;
        var go = new GameObject(EdgeName(kind, x, z, dir, level));
        go.transform.SetParent(edgeRoot, false);
        var piece = go.AddComponent<EdgePiece>();
        piece.x = x; piece.z = z; piece.dir = dir; piece.level = level; piece.kind = kind;
        piece.styleName = string.IsNullOrEmpty(styleName) || FindEdgeStyle(kind, styleName) == null
            ? DefaultEdgeStyleName(kind) : styleName;
        edges[WallKey(x, z, dir, level)] = piece;
        RebuildEdgeGeometry(piece);
        return piece;
    }

    public void RemoveEdge(int x, int z, int dir, int level = 0)
    {
        long key = WallKey(x, z, dir, level);
        if (edges.TryGetValue(key, out var piece))
        {
            edges.Remove(key);
            Kill(piece.gameObject);
        }
    }

    public void SetEdgeStyle(int x, int z, int dir, int level, string styleName)
    {
        if (string.IsNullOrEmpty(styleName)) return;
        if (!TryGetEdgePiece(x, z, dir, level, out var piece)) return;
        if (piece.styleName == styleName || FindEdgeStyle(piece.kind, styleName) == null) return;
        piece.styleName = styleName;
        RebuildEdgeGeometry(piece);
    }

    // ---- styles: one catalog per kind (Resources/HalfWallStyles, RailingStyles, FenceStyles) ----

    static string EdgeFolder(EdgeKind k) => k + "Styles";

    void LoadEdgeStyles()
    {
        if (edgeStyles != null) return;
        edgeStyles = new Dictionary<EdgeKind, SurfaceStyle[]>();
        edgeStyleLookup = new Dictionary<EdgeKind, Dictionary<string, SurfaceStyle>>();
        edgeStyleMats = new Dictionary<string, Material>();
        foreach (EdgeKind k in System.Enum.GetValues(typeof(EdgeKind)))
        {
            var arr = Resources.LoadAll<SurfaceStyle>(EdgeFolder(k));
            edgeStyles[k] = arr;
            var lookup = new Dictionary<string, SurfaceStyle>();
            foreach (var s in arr) lookup[s.name] = s;
            edgeStyleLookup[k] = lookup;
        }
    }

    public SurfaceStyle[] GetEdgeStyles(EdgeKind kind)
    {
        EnsureInit();
        return edgeStyles[kind];
    }

    public SurfaceStyle FindEdgeStyle(EdgeKind kind, string styleName)
    {
        LoadEdgeStyles();
        if (string.IsNullOrEmpty(styleName)) return null;
        edgeStyleLookup[kind].TryGetValue(styleName, out var s);
        return s;
    }

    public string DefaultEdgeStyleName(EdgeKind kind)
    {
        LoadEdgeStyles();
        string preferred = IsMasonryEdge(kind) ? "White" : "Wood";
        var hit = FindEdgeStyle(kind, preferred);
        if (hit != null) return hit.name;
        var arr = edgeStyles[kind];
        return arr.Length > 0 ? arr[0].name : "";
    }

    Material EdgeMaterialFor(EdgeKind kind, string styleName)
    {
        var s = FindEdgeStyle(kind, styleName);
        if (s == null) return IsMasonryEdge(kind) ? wallMaterial : frameMaterial;
        if (s.material != null) return s.material;
        string key = kind + ":" + s.name;
        if (!edgeStyleMats.TryGetValue(key, out var m) || m == null)
        {
            m = CreateLitMaterial(s.color);
            edgeStyleMats[key] = m;
        }
        return m;
    }

    // ---- geometry -------------------------------------------------------

    /// <summary>Wipe and regenerate an edge piece. Canonical frame like walls:
    /// length along local X (rotated 90° for dir 1), but the pivot sits at the
    /// floor, not mid-height.</summary>
    public void RebuildEdgeGeometry(EdgePiece piece)
    {
        var t = piece.transform;
        t.localPosition = EdgeBaseLocal(piece.x, piece.z, piece.dir, piece.level);
        t.localRotation = piece.dir == 1 ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
        t.localScale = EdgeDepthScale(piece); // a few mm apart from its neighbours (GridSystem.WallDepth)

        var old = new List<GameObject>();
        foreach (Transform c in t) old.Add(c.gameObject);
        foreach (var c in old) Kill(c);
        foreach (var col in t.GetComponents<Collider>()) Kill(col);

        BuildEdgeChildren(piece);
    }

    void BuildEdgeChildren(EdgePiece piece)
    {
        float L = cellSize + wallThickness;
        float H = EdgeHeight(piece.kind);
        Material m = EdgeMaterialFor(piece.kind, piece.styleName);

        // one simple box collider on the piece: blocks walking, catches build rays.
        // A gate only blocks at its posts, so walkers can pass through it.
        if (piece.kind == EdgeKind.FenceGate)
        {
            float px = L * 0.5f - 0.06f;
            foreach (float sx in new[] { -px, px })
            {
                var post = piece.gameObject.AddComponent<BoxCollider>();
                post.center = new Vector3(sx, H * 0.5f + 0.05f, 0f);
                post.size = new Vector3(0.12f, H + 0.1f, 0.12f);
            }
            var pick = piece.gameObject.AddComponent<BoxCollider>(); // thin, high: still catches build rays
            pick.center = new Vector3(0f, H + 0.02f, 0f);
            pick.size = new Vector3(L, 0.06f, 0.06f);
        }
        else
        {
            var box = piece.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, H * 0.5f, 0f);
            box.size = new Vector3(L, H, Mathf.Max(wallThickness, 0.1f));
        }

        var style = FindEdgeStyle(piece.kind, piece.styleName);
        if (style != null && style.prefab != null)
        {
            // Prefab convention: pivot at bottom-center of the 1 m segment, run along +X.
            var model = Instantiate(style.prefab, piece.transform);
            model.name = "Model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;
            foreach (var c in model.GetComponentsInChildren<Collider>()) Kill(c);
            return;
        }

        void Part(string n, Vector3 bottomCenter, Vector3 size, Material mat)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Cube);
            c.name = n;
            Kill(c.GetComponent<Collider>()); // the piece's single box collider covers it
            c.transform.SetParent(piece.transform, false);
            c.transform.localPosition = bottomCenter + Vector3.up * (size.y * 0.5f);
            c.transform.localScale = size;
            c.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        switch (piece.kind)
        {
            case EdgeKind.LowWall: // a knee-high garden / planter wall
            case EdgeKind.HalfWall:
            {
                float T = wallThickness;
                Part("Body", Vector3.zero, new Vector3(L, H - 0.05f, T), m);
                Part("Cap", new Vector3(0f, H - 0.05f, 0f), new Vector3(L, 0.05f, T * 1.5f), frameMaterial);
                break;
            }
            case EdgeKind.Railing:
            {
                float half = L * 0.5f - 0.035f;
                Part("PostL", new Vector3(-half, 0f, 0f), new Vector3(0.07f, H, 0.07f), m);
                Part("PostR", new Vector3(half, 0f, 0f), new Vector3(0.07f, H, 0.07f), m);
                Part("Handrail", new Vector3(0f, H - 0.06f, 0f), new Vector3(L, 0.06f, 0.09f), m);
                Part("BottomRail", new Vector3(0f, 0.08f, 0f), new Vector3(L, 0.04f, 0.04f), m);
                const int balusters = 5;
                for (int i = 1; i <= balusters; i++)
                {
                    float bx = -half + 2f * half * i / (balusters + 1);
                    Part("Baluster", new Vector3(bx, 0.12f, 0f), new Vector3(0.03f, H - 0.18f, 0.03f), m);
                }
                break;
            }
            case EdgeKind.Fence:
            {
                float half = L * 0.5f - 0.05f;
                Part("PostL", new Vector3(-half, 0f, 0f), new Vector3(0.1f, H, 0.1f), frameMaterial);
                Part("PostR", new Vector3(half, 0f, 0f), new Vector3(0.1f, H, 0.1f), frameMaterial);
                Part("RailLow", new Vector3(0f, 0.25f, 0.06f), new Vector3(L, 0.07f, 0.035f), m);
                Part("RailHigh", new Vector3(0f, H - 0.3f, 0.06f), new Vector3(L, 0.07f, 0.035f), m);
                const int pickets = 6;
                float pw = (2f * half - 0.1f) / pickets;
                for (int i = 0; i < pickets; i++)
                {
                    float px = -half + 0.05f + pw * (i + 0.5f);
                    Part("Picket", new Vector3(px, 0.05f, 0.09f), new Vector3(pw * 0.72f, H - 0.12f, 0.025f), m);
                }
                break;
            }
            case EdgeKind.FenceGate:
            {
                // two sturdier posts, a framed gate leaf with a diagonal brace, a latch
                float half = L * 0.5f - 0.06f;
                Part("PostL", new Vector3(-half, 0f, 0f), new Vector3(0.12f, H + 0.1f, 0.12f), frameMaterial);
                Part("PostR", new Vector3(half, 0f, 0f), new Vector3(0.12f, H + 0.1f, 0.12f), frameMaterial);
                Part("CapL", new Vector3(-half, H + 0.1f, 0f), new Vector3(0.16f, 0.04f, 0.16f), m);
                Part("CapR", new Vector3(half, H + 0.1f, 0f), new Vector3(0.16f, 0.04f, 0.16f), m);
                float leafW = 2f * half - 0.16f, leafH = H - 0.2f, z = 0.04f;
                Part("RailBottom", new Vector3(0f, 0.12f, z), new Vector3(leafW, 0.07f, 0.04f), m);
                Part("RailTop", new Vector3(0f, 0.12f + leafH - 0.07f, z), new Vector3(leafW, 0.07f, 0.04f), m);
                Part("StileL", new Vector3(-leafW * 0.5f + 0.035f, 0.12f, z), new Vector3(0.07f, leafH, 0.04f), m);
                Part("StileR", new Vector3(leafW * 0.5f - 0.035f, 0.12f, z), new Vector3(0.07f, leafH, 0.04f), m);
                const int slats = 4;
                for (int i = 1; i <= slats; i++)
                {
                    float sx = -leafW * 0.5f + leafW * i / (slats + 1);
                    Part("Slat", new Vector3(sx, 0.19f, z + 0.01f), new Vector3(0.06f, leafH - 0.14f, 0.02f), m);
                }
                // diagonal brace (a rotated bar from the hinge-side bottom to the latch-side top)
                var brace = GameObject.CreatePrimitive(PrimitiveType.Cube);
                brace.name = "Brace";
                Kill(brace.GetComponent<Collider>());
                brace.transform.SetParent(piece.transform, false);
                float bw = leafW - 0.14f, bh = leafH - 0.14f;
                brace.transform.localPosition = new Vector3(0f, 0.12f + leafH * 0.5f, z - 0.025f);
                brace.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(bh, bw) * Mathf.Rad2Deg);
                brace.transform.localScale = new Vector3(Mathf.Sqrt(bw * bw + bh * bh), 0.06f, 0.025f);
                brace.GetComponent<MeshRenderer>().sharedMaterial = m;
                Part("Latch", new Vector3(leafW * 0.5f - 0.02f, H * 0.55f, z + 0.03f), new Vector3(0.1f, 0.03f, 0.03f), frameMaterial);
                break;
            }
        }
    }

    // ---- hooks called from the core GridSystem paths --------------------

    /// <summary>Level fly-in/out (ApplyLevelReveal).</summary>
    void RevealEdges(int level, bool visible, float lift)
    {
        foreach (var kv in edges)
        {
            if (LevelOfKey(kv.Key) != level) continue;
            var p = kv.Value;
            if (p.gameObject.activeSelf != visible) p.gameObject.SetActive(visible);
            p.transform.localPosition = EdgeBaseLocal(p.x, p.z, p.dir, p.level) + Vector3.up * lift;
            p.transform.localScale = EdgeDepthScale(p);
        }
    }

    void SetEdgesVisibleUpToLevel(int level)
    {
        foreach (var kv in edges) kv.Value.gameObject.SetActive(LevelOfKey(kv.Key) <= level);
    }

    void ClearEdges()
    {
        var list = new List<GameObject>();
        foreach (Transform c in edgeRoot) list.Add(c.gameObject);
        foreach (var go in list) Kill(go);
        edges.Clear();
    }

    /// <summary>Domain-reload recovery, like the wall loop in RebuildIndexFromChildren.</summary>
    void ReindexEdgesFromChildren()
    {
        edges.Clear();
        var children = new List<Transform>();
        foreach (Transform c in edgeRoot) children.Add(c);
        foreach (var c in children)
        {
            var piece = c.GetComponent<EdgePiece>();
            if (piece == null) { Kill(c.gameObject); continue; }
            long key = WallKey(piece.x, piece.z, piece.dir, piece.level);
            if (edges.ContainsKey(key) || walls.ContainsKey(key)) { Kill(c.gameObject); continue; }
            if (FindEdgeStyle(piece.kind, piece.styleName) == null) piece.styleName = DefaultEdgeStyleName(piece.kind);
            c.name = EdgeName(piece.kind, piece.x, piece.z, piece.dir, piece.level);
            edges[key] = piece;
            RebuildEdgeGeometry(piece);
        }
    }
}
