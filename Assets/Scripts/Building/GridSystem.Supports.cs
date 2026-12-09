using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Pillars (on grid points) and balconies (deck slabs on upper-storey cells),
/// TDD 1a. Same pipeline as the other pieces: one dictionary each, a root
/// transform, a per-kind SurfaceStyle catalog in Resources (PillarStyles,
/// BalconyStyles), procedural geometry with an optional style prefab, and
/// hooks for level reveal / visibility / clear / domain-reload recovery.
/// </summary>
public partial class GridSystem
{
    [Header("Pillars & balconies")]
    public float pillarWidth = 0.2f;
    public float balconyThickness = 0.14f;
    public int pillarPrice = 400;
    public int balconyPrice = 350;

    // Pillars key on grid points with CellKey (x 0..width, z 0..height).
    readonly Dictionary<long, PillarPiece> pillars = new Dictionary<long, PillarPiece>();
    readonly Dictionary<long, BalconyPiece> balconies = new Dictionary<long, BalconyPiece>();
    [System.NonSerialized] Transform pillarRoot;
    [System.NonSerialized] Transform balconyRoot;
    [System.NonSerialized] SurfaceStyle[] pillarStyles;
    [System.NonSerialized] SurfaceStyle[] balconyStyles;
    [System.NonSerialized] Dictionary<string, Material> supportMats;

    public int PillarCount => pillars.Count;
    public int BalconyCount => balconies.Count;

    static string PillarName(int x, int z, int level) => $"Pillar_{x}_{z}_{level}";
    static string BalconyName(int x, int z, int level) => $"Balcony_{x}_{z}_{level}";

    /// <summary>Hook for EnsureInit.</summary>
    void InitSupports()
    {
        pillarRoot = GetOrCreateChild("Pillars");
        balconyRoot = GetOrCreateChild("Balconies");
        LoadSupportStyles();
    }

    // ---- queries --------------------------------------------------------

    public bool HasPillar(int x, int z, int level = 0) => pillars.ContainsKey(CellKey(x, z, level));
    public bool HasBalcony(int x, int z, int level = 0) => balconies.ContainsKey(CellKey(x, z, level));
    public bool TryGetPillar(int x, int z, int level, out PillarPiece p) => pillars.TryGetValue(CellKey(x, z, level), out p);
    public IEnumerable<PillarPiece> EnumeratePillars() => pillars.Values;
    public IEnumerable<BalconyPiece> EnumerateBalconies() => balconies.Values;

    /// <summary>Nearest grid point to a world point; dist in metres. False outside the plot.</summary>
    public bool TryGetVertexAt(Vector3 world, out int x, out int z, out float dist)
    {
        Vector3 lp = transform.InverseTransformPoint(world);
        x = Mathf.RoundToInt(lp.x / cellSize);
        z = Mathf.RoundToInt(lp.z / cellSize);
        dist = new Vector2(lp.x - x * cellSize, lp.z - z * cellSize).magnitude;
        return x >= 0 && x <= width && z >= 0 && z <= height;
    }

    /// <summary>True when one of the cell's four corners has a pillar on the storey below.</summary>
    public bool CellHasPillarBelow(int x, int z, int level)
    {
        int b = level - 1;
        return b >= 0 && (HasPillar(x, z, b) || HasPillar(x + 1, z, b) || HasPillar(x, z + 1, b) || HasPillar(x + 1, z + 1, b));
    }

    /// <summary>Something to stand on: a floor tile, a balcony deck or an engawa.</summary>
    public bool HasDeck(int x, int z, int level) =>
        HasFloor(x, z, level) || HasBalcony(x, z, level) || HasEngawa(x, z, level);

    public Vector3 PillarBaseLocal(int x, int z, int level) => new Vector3(x * cellSize, LevelBaseY(level), z * cellSize);
    public Vector3 PillarCenterWorld(int x, int z, int level) =>
        transform.TransformPoint(PillarBaseLocal(x, z, level) + Vector3.up * (wallHeight * 0.5f));
    public Vector3 PillarGhostScale() => new Vector3(pillarWidth, wallHeight, pillarWidth);

    // top of the slab sits flush with floor tiles (0.12 m above the storey base)
    public Vector3 BalconyCenterLocal(int x, int z, int level) =>
        new Vector3((x + 0.5f) * cellSize, LevelBaseY(level) + 0.12f - balconyThickness * 0.5f, (z + 0.5f) * cellSize);
    public Vector3 BalconyCenterWorld(int x, int z, int level) => transform.TransformPoint(BalconyCenterLocal(x, z, level));
    public Vector3 BalconyScale() => new Vector3(cellSize, balconyThickness, cellSize);

    int SupportsCost() => pillars.Count * pillarPrice + balconies.Count * balconyPrice;

    // ---- mutations ------------------------------------------------------

    public bool CanPlacePillar(int x, int z, int level = 0) =>
        level >= 0 && level < maxLevels && x >= 0 && x <= width && z >= 0 && z <= height && !HasPillar(x, z, level);

    public bool CanPlaceBalcony(int x, int z, int level) =>
        level >= 1 && level < maxLevels && x >= 0 && x < width && z >= 0 && z < height
        && !HasBalcony(x, z, level) && !HasFloor(x, z, level);

    public PillarPiece PlacePillar(int x, int z, int level = 0, string styleName = null)
    {
        EnsureInit();
        if (!CanPlacePillar(x, z, level)) return null;
        var go = new GameObject(PillarName(x, z, level));
        go.transform.SetParent(pillarRoot, false);
        var p = go.AddComponent<PillarPiece>();
        p.x = x; p.z = z; p.level = level;
        p.styleName = FindSupportStyle(pillarStyles, styleName) != null ? styleName : DefaultSupportStyle(pillarStyles);
        pillars[CellKey(x, z, level)] = p;
        RebuildPillarGeometry(p);
        return p;
    }

    public BalconyPiece PlaceBalcony(int x, int z, int level, string styleName = null)
    {
        EnsureInit();
        if (!CanPlaceBalcony(x, z, level)) return null;
        var go = new GameObject(BalconyName(x, z, level));
        go.transform.SetParent(balconyRoot, false);
        var b = go.AddComponent<BalconyPiece>();
        b.x = x; b.z = z; b.level = level;
        b.styleName = FindSupportStyle(balconyStyles, styleName) != null ? styleName : DefaultSupportStyle(balconyStyles);
        balconies[CellKey(x, z, level)] = b;
        RebuildBalconyGeometry(b);
        return b;
    }

    public void RemovePillar(int x, int z, int level = 0)
    {
        if (pillars.TryGetValue(CellKey(x, z, level), out var p)) { pillars.Remove(CellKey(x, z, level)); Kill(p.gameObject); }
    }

    public void RemoveBalcony(int x, int z, int level)
    {
        if (balconies.TryGetValue(CellKey(x, z, level), out var b)) { balconies.Remove(CellKey(x, z, level)); Kill(b.gameObject); }
    }

    public void SetPillarStyle(int x, int z, int level, string styleName)
    {
        if (!pillars.TryGetValue(CellKey(x, z, level), out var p) || FindSupportStyle(pillarStyles, styleName) == null) return;
        if (p.styleName == styleName) return;
        p.styleName = styleName;
        RebuildPillarGeometry(p);
    }

    public void SetBalconyStyle(int x, int z, int level, string styleName)
    {
        if (!balconies.TryGetValue(CellKey(x, z, level), out var b) || FindSupportStyle(balconyStyles, styleName) == null) return;
        if (b.styleName == styleName) return;
        b.styleName = styleName;
        RebuildBalconyGeometry(b);
    }

    // ---- styles -----------------------------------------------------------

    void LoadSupportStyles()
    {
        if (pillarStyles != null) return;
        pillarStyles = Resources.LoadAll<SurfaceStyle>("PillarStyles");
        balconyStyles = Resources.LoadAll<SurfaceStyle>("BalconyStyles");
        supportMats = new Dictionary<string, Material>();
    }

    public SurfaceStyle[] GetPillarStyles() { EnsureInit(); return pillarStyles; }
    public SurfaceStyle[] GetBalconyStyles() { EnsureInit(); return balconyStyles; }

    static SurfaceStyle FindSupportStyle(SurfaceStyle[] arr, string styleName)
    {
        if (arr == null || string.IsNullOrEmpty(styleName)) return null;
        foreach (var s in arr) if (s.name == styleName) return s;
        return null;
    }

    static string DefaultSupportStyle(SurfaceStyle[] arr)
    {
        var wood = FindSupportStyle(arr, "Wood");
        if (wood != null) return wood.name;
        return arr != null && arr.Length > 0 ? arr[0].name : "";
    }

    Material SupportMaterial(SurfaceStyle[] arr, string folder, string styleName, Material fallback)
    {
        var s = FindSupportStyle(arr, styleName);
        if (s == null) return fallback;
        if (s.material != null) return s.material;
        string key = folder + ":" + s.name;
        if (!supportMats.TryGetValue(key, out var m) || m == null)
        {
            m = CreateLitMaterial(s.color);
            supportMats[key] = m;
        }
        return m;
    }

    // ---- geometry -----------------------------------------------------------

    static void ClearChildren(Transform t)
    {
        var old = new List<GameObject>();
        foreach (Transform c in t) old.Add(c.gameObject);
        foreach (var c in old) Kill(c);
    }

    GameObject SupportPart(Transform parent, string n, Vector3 center, Vector3 size, Material m, bool collider)
    {
        var c = GameObject.CreatePrimitive(PrimitiveType.Cube);
        c.name = n;
        if (!collider) Kill(c.GetComponent<Collider>());
        c.transform.SetParent(parent, false);
        c.transform.localPosition = center;
        c.transform.localScale = size;
        c.GetComponent<MeshRenderer>().sharedMaterial = m;
        return c;
    }

    bool TryUseStylePrefab(SurfaceStyle[] arr, string styleName, Transform parent)
    {
        var s = FindSupportStyle(arr, styleName);
        if (s == null || s.prefab == null) return false;
        var model = Instantiate(s.prefab, parent);
        model.name = "Model";
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = Vector3.one;
        return true;
    }

    /// <summary>Pivot at the grid point on the storey base; the column grows up.</summary>
    public void RebuildPillarGeometry(PillarPiece p)
    {
        var t = p.transform;
        t.localPosition = PillarBaseLocal(p.x, p.z, p.level);
        t.localRotation = Quaternion.identity;
        t.localScale = Vector3.one;
        ClearChildren(t);
        if (TryUseStylePrefab(pillarStyles, p.styleName, t)) return;

        var m = SupportMaterial(pillarStyles, "PillarStyles", p.styleName, frameMaterial);
        float w = pillarWidth, H = wallHeight;
        SupportPart(t, "Shaft", new Vector3(0f, H * 0.5f, 0f), new Vector3(w, H, w), m, true);
        SupportPart(t, "Base", new Vector3(0f, 0.05f, 0f), new Vector3(w * 1.4f, 0.1f, w * 1.4f), frameMaterial, false);
        SupportPart(t, "Cap", new Vector3(0f, H - 0.032f, 0f), new Vector3(w * 1.3f, 0.08f, w * 1.3f), frameMaterial, false); // top 8 mm above the wall tops beside it
    }

    /// <summary>Pivot at the slab centre; plank seams run along X.</summary>
    public void RebuildBalconyGeometry(BalconyPiece b)
    {
        var t = b.transform;
        t.localPosition = BalconyCenterLocal(b.x, b.z, b.level);
        t.localRotation = Quaternion.identity;
        t.localScale = Vector3.one;
        ClearChildren(t);
        if (TryUseStylePrefab(balconyStyles, b.styleName, t)) return;

        var m = SupportMaterial(balconyStyles, "BalconyStyles", b.styleName, floorMaterial);
        float s = cellSize, th = balconyThickness;
        SupportPart(t, "Deck", Vector3.zero, new Vector3(s, th, s), m, true); // walkable
        const int planks = 5;
        for (int i = 1; i < planks; i++)
            SupportPart(t, "Seam", new Vector3(0f, th * 0.5f + 0.002f, -s * 0.5f + s * i / planks),
                new Vector3(s * 0.98f, 0.004f, 0.015f), frameMaterial, false);
        SupportPart(t, "Joist", new Vector3(0f, -th * 0.5f - 0.04f, 0f), new Vector3(s * 0.9f, 0.08f, 0.1f), frameMaterial, false);
    }

    // ---- hooks called from the core GridSystem paths --------------------

    void RevealSupports(int level, bool visible, float lift)
    {
        foreach (var p in pillars.Values)
        {
            if (p.level != level) continue;
            if (p.gameObject.activeSelf != visible) p.gameObject.SetActive(visible);
            p.transform.localPosition = PillarBaseLocal(p.x, p.z, p.level) + Vector3.up * lift;
        }
        foreach (var b in balconies.Values)
        {
            if (b.level != level) continue;
            if (b.gameObject.activeSelf != visible) b.gameObject.SetActive(visible);
            b.transform.localPosition = BalconyCenterLocal(b.x, b.z, b.level) + Vector3.up * lift;
        }
    }

    void SetSupportsVisibleUpToLevel(int level)
    {
        foreach (var p in pillars.Values) p.gameObject.SetActive(p.level <= level);
        foreach (var b in balconies.Values) b.gameObject.SetActive(b.level <= level);
    }

    void ClearSupports()
    {
        ClearChildren(pillarRoot);
        ClearChildren(balconyRoot);
        pillars.Clear();
        balconies.Clear();
    }

    /// <summary>Domain-reload recovery from the saved child objects.</summary>
    void ReindexSupportsFromChildren()
    {
        pillars.Clear();
        balconies.Clear();
        var list = new List<Transform>();
        foreach (Transform c in pillarRoot) list.Add(c);
        foreach (var c in list)
        {
            var p = c.GetComponent<PillarPiece>();
            long key = p != null ? CellKey(p.x, p.z, p.level) : 0;
            if (p == null || pillars.ContainsKey(key)) { Kill(c.gameObject); continue; }
            pillars[key] = p;
            RebuildPillarGeometry(p);
        }
        list.Clear();
        foreach (Transform c in balconyRoot) list.Add(c);
        foreach (var c in list)
        {
            var b = c.GetComponent<BalconyPiece>();
            long key = b != null ? CellKey(b.x, b.z, b.level) : 0;
            if (b == null || balconies.ContainsKey(key)) { Kill(c.gameObject); continue; }
            balconies[key] = b;
            RebuildBalconyGeometry(b);
        }
    }
}
