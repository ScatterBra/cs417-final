using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Engawa verandas and split-level floors (TDD Alpha pieces). Same pipeline as
/// pillars and balconies: one dictionary, a root transform, per-kind SurfaceStyle
/// catalogs (Resources/EngawaStyles, SplitLevelStyles), procedural geometry with an
/// optional style prefab, and hooks for reveal / visibility / clear / reindex.
/// </summary>
public partial class GridSystem
{
    [Header("Platforms (engawa / split level)")]
    public float engawaHeight = 0.4f;     // deck top above the ground
    public float splitLevelRise = 0.45f;  // step up above the floor tiles
    public int engawaPrice = 250;
    public int splitLevelPrice = 300;

    readonly Dictionary<long, PlatformPiece> platforms = new Dictionary<long, PlatformPiece>();
    [System.NonSerialized] Transform platformRoot;
    [System.NonSerialized] Dictionary<PlatformKind, SurfaceStyle[]> platformStyles;

    public int PlatformCount => platforms.Count;

    static string PlatformName(PlatformKind k, int x, int z, int level) => $"Platform_{k}_{x}_{z}_{level}";

    public static string PlatformLabel(PlatformKind k) => k == PlatformKind.Engawa ? "engawa" : "split-level floor";
    public int PlatformPrice(PlatformKind k) => k == PlatformKind.Engawa ? engawaPrice : splitLevelPrice;

    /// <summary>Hook for EnsureInit.</summary>
    void InitPlatforms()
    {
        platformRoot = GetOrCreateChild("Platforms");
        if (platformStyles != null) return;
        platformStyles = new Dictionary<PlatformKind, SurfaceStyle[]>();
        foreach (PlatformKind k in System.Enum.GetValues(typeof(PlatformKind)))
            platformStyles[k] = Resources.LoadAll<SurfaceStyle>(k + "Styles");
    }

    // ---- queries --------------------------------------------------------------

    public bool HasPlatform(int x, int z, int level) => platforms.ContainsKey(CellKey(x, z, level));
    public bool TryGetPlatform(int x, int z, int level, out PlatformPiece p) => platforms.TryGetValue(CellKey(x, z, level), out p);
    public IEnumerable<PlatformPiece> EnumeratePlatforms() => platforms.Values;
    public SurfaceStyle[] GetPlatformStyles(PlatformKind k) { EnsureInit(); return platformStyles[k]; }

    bool HasEngawa(int x, int z, int level) =>
        platforms.TryGetValue(CellKey(x, z, level), out var p) && p.kind == PlatformKind.Engawa;

    /// <summary>True when a floor tile touches this cell on one of its four sides.</summary>
    public bool CellTouchesFloor(int x, int z, int level) =>
        HasFloor(x + 1, z, level) || HasFloor(x - 1, z, level) || HasFloor(x, z + 1, level) || HasFloor(x, z - 1, level);

    /// <summary>Height of the platform's walking surface above its storey base.</summary>
    public float PlatformTop(PlatformKind k) => k == PlatformKind.Engawa ? engawaHeight : 0.12f + splitLevelRise;

    public Vector3 PlatformCenterWorld(PlatformKind k, int x, int z, int level) =>
        transform.TransformPoint(new Vector3((x + 0.5f) * cellSize, LevelBaseY(level) + PlatformTop(k) * 0.5f, (z + 0.5f) * cellSize));

    public Vector3 PlatformGhostScale(PlatformKind k) => new Vector3(cellSize, PlatformTop(k), cellSize);

    int PlatformsCost()
    {
        int t = 0;
        foreach (var p in platforms.Values) t += PlatformPrice(p.kind);
        return t;
    }

    // ---- mutations ------------------------------------------------------------

    public bool CanPlacePlatform(int x, int z, int level) =>
        level >= 0 && level < maxLevels && x >= 0 && x < width && z >= 0 && z < height && !HasPlatform(x, z, level);

    public PlatformPiece PlacePlatform(PlatformKind kind, int x, int z, int level, string styleName = null)
    {
        EnsureInit();
        if (!CanPlacePlatform(x, z, level)) return null;
        var go = new GameObject(PlatformName(kind, x, z, level));
        go.transform.SetParent(platformRoot, false);
        var p = go.AddComponent<PlatformPiece>();
        p.x = x; p.z = z; p.level = level; p.kind = kind;
        p.styleName = FindSupportStyle(platformStyles[kind], styleName) != null ? styleName : DefaultSupportStyle(platformStyles[kind]);
        platforms[CellKey(x, z, level)] = p;
        RebuildPlatformGeometry(p);
        return p;
    }

    public void RemovePlatform(int x, int z, int level)
    {
        long key = CellKey(x, z, level);
        if (platforms.TryGetValue(key, out var p)) { platforms.Remove(key); Kill(p.gameObject); }
    }

    public void SetPlatformStyle(int x, int z, int level, string styleName)
    {
        if (!TryGetPlatform(x, z, level, out var p) || FindSupportStyle(platformStyles[p.kind], styleName) == null) return;
        if (p.styleName == styleName) return;
        p.styleName = styleName;
        RebuildPlatformGeometry(p);
    }

    // ---- geometry ---------------------------------------------------------------

    /// <summary>Pivot at the cell centre on the storey base; the deck grows up from it.</summary>
    public void RebuildPlatformGeometry(PlatformPiece p)
    {
        var t = p.transform;
        t.localPosition = new Vector3((p.x + 0.5f) * cellSize, LevelBaseY(p.level), (p.z + 0.5f) * cellSize);
        t.localRotation = Quaternion.identity;
        t.localScale = Vector3.one;
        ClearChildren(t);
        var styles = platformStyles[p.kind];
        if (TryUseStylePrefab(styles, p.styleName, t)) return;

        var m = SupportMaterial(styles, p.kind + "Styles", p.styleName, floorMaterial);
        float s = cellSize;
        if (p.kind == PlatformKind.Engawa)
        {
            // timber deck on four short posts, plank seams running along X
            float top = engawaHeight, th = 0.08f;
            SupportPart(t, "Deck", new Vector3(0f, top - th * 0.5f, 0f), new Vector3(s, th, s), m, true);
            float pp = s * 0.5f - 0.06f;
            foreach (var (px, pz) in new[] { (-pp, -pp), (pp, -pp), (-pp, pp), (pp, pp) })
                SupportPart(t, "Post", new Vector3(px, (top - th) * 0.5f, pz), new Vector3(0.08f, top - th, 0.08f), frameMaterial, false);
            const int planks = 6;
            for (int i = 1; i < planks; i++)
                SupportPart(t, "Seam", new Vector3(0f, top + 0.002f, -s * 0.5f + s * i / planks),
                    new Vector3(s * 0.98f, 0.004f, 0.012f), frameMaterial, false);
        }
        else
        {
            // solid raised block on the floor tile, with a darker nosing round the top
            float bottom = 0.12f, rise = splitLevelRise;
            SupportPart(t, "Block", new Vector3(0f, bottom + rise * 0.5f, 0f), new Vector3(s, rise, s), m, true);
            SupportPart(t, "Nosing", new Vector3(0f, bottom + rise - 0.022f, 0f), new Vector3(s * 1.01f, 0.04f, s * 1.01f), frameMaterial, false); // top 2 mm under the tatami: was the same plane (z-fighting)
        }
    }

    // ---- hooks called from the core GridSystem paths ------------------------------

    void RevealPlatforms(int level, bool visible, float lift)
    {
        foreach (var p in platforms.Values)
        {
            if (p.level != level) continue;
            if (p.gameObject.activeSelf != visible) p.gameObject.SetActive(visible);
            p.transform.localPosition = new Vector3((p.x + 0.5f) * cellSize, LevelBaseY(p.level) + lift, (p.z + 0.5f) * cellSize);
        }
    }

    void SetPlatformsVisibleUpToLevel(int level)
    {
        foreach (var p in platforms.Values) p.gameObject.SetActive(p.level <= level);
    }

    void ClearPlatforms()
    {
        ClearChildren(platformRoot);
        platforms.Clear();
    }

    void ReindexPlatformsFromChildren()
    {
        platforms.Clear();
        var list = new List<Transform>();
        foreach (Transform c in platformRoot) list.Add(c);
        foreach (var c in list)
        {
            var p = c.GetComponent<PlatformPiece>();
            long key = p != null ? CellKey(p.x, p.z, p.level) : 0;
            if (p == null || platforms.ContainsKey(key)) { Kill(c.gameObject); continue; }
            platforms[key] = p;
            RebuildPlatformGeometry(p);
        }
    }
}
