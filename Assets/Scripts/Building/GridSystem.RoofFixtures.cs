using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Skylights and chimneys (TDD Alpha pieces), mounted on a roofed cell. Same
/// pipeline as the other pieces (dictionary, root, per-kind SurfaceStyle catalog
/// in Resources/SkylightStyles and ChimneyStyles, procedural geometry, hooks).
/// Each one is seated on the roof surface by a ray cast down onto the roof's
/// collider, so it follows hip, gable and flat roofs, and is re-seated whenever
/// the roof of its level is rebuilt.
/// </summary>
public partial class GridSystem
{
    [Header("Roof fixtures (skylight / chimney)")]
    public int skylightPrice = 700;
    public int chimneyPrice = 900;
    public float chimneyRise = 1.3f;

    readonly Dictionary<long, RoofFixturePiece> fixtures = new Dictionary<long, RoofFixturePiece>();
    [System.NonSerialized] Transform fixtureRoot;
    [System.NonSerialized] Dictionary<RoofFixtureKind, SurfaceStyle[]> fixtureStyles;

    public int FixtureCount => fixtures.Count;

    static string FixtureName(RoofFixtureKind k, int x, int z, int level) => $"Fixture_{k}_{x}_{z}_{level}";
    public static string FixtureLabel(RoofFixtureKind k) => k == RoofFixtureKind.Skylight ? "skylight" : "chimney";
    public int FixturePrice(RoofFixtureKind k) => k == RoofFixtureKind.Skylight ? skylightPrice : chimneyPrice;

    /// <summary>Hook for EnsureInit.</summary>
    void InitFixtures()
    {
        fixtureRoot = GetOrCreateChild("RoofFixtures");
        if (fixtureStyles != null) return;
        fixtureStyles = new Dictionary<RoofFixtureKind, SurfaceStyle[]>();
        foreach (RoofFixtureKind k in System.Enum.GetValues(typeof(RoofFixtureKind)))
            fixtureStyles[k] = Resources.LoadAll<SurfaceStyle>(k + "Styles");
    }

    // ---- queries ----------------------------------------------------------------

    public bool HasFixture(int x, int z, int level) => fixtures.ContainsKey(CellKey(x, z, level));
    public bool TryGetFixture(int x, int z, int level, out RoofFixturePiece f) => fixtures.TryGetValue(CellKey(x, z, level), out f);
    public IEnumerable<RoofFixturePiece> EnumerateFixtures() => fixtures.Values;
    public SurfaceStyle[] GetFixtureStyles(RoofFixtureKind k) { EnsureInit(); return fixtureStyles[k]; }

    /// <summary>True when the roof on this level covers the cell.</summary>
    public bool CellHasRoof(int x, int z, int level) => roofs.ContainsKey(CellKey(x, z, level));

    int FixturesCost()
    {
        int t = 0;
        foreach (var f in fixtures.Values) t += FixturePrice(f.kind);
        return t;
    }

    /// <summary>Where a fixture on this cell would sit: the roof surface point and
    /// its normal (plot-local). False when no roof covers the cell.</summary>
    public bool TryGetRoofSeat(int x, int z, int level, out Vector3 local, out Vector3 normal)
    {
        local = new Vector3((x + 0.5f) * cellSize, LevelBaseY(level), (z + 0.5f) * cellSize);
        normal = Vector3.up;
        if (!roofs.TryGetValue(CellKey(x, z, level), out var roof) || roof == null) return false;
        Physics.SyncTransforms(); // the roof mesh may have been rebuilt this frame
        var from = transform.TransformPoint(local + Vector3.up * (wallHeight * 3f));
        var ray = new Ray(from, -transform.up);
        foreach (var col in roof.GetComponentsInChildren<Collider>())
            if (col.Raycast(ray, out var hit, wallHeight * 6f))
            {
                local = transform.InverseTransformPoint(hit.point);
                normal = transform.InverseTransformDirection(hit.normal);
                return true;
            }
        return true; // roof registered but not hit (degenerate mesh): sit on the storey base
    }

    const float SkylightDepth = 0.12f, ChimneySink = 0.35f;

    /// <summary>The ghost box for a fixture on this cell, posed exactly like the piece
    /// will be: a skylight lies in the roof slope (box centre lifted along the
    /// surface normal), a chimney stands plumb and includes the part sunk into the roof.</summary>
    public void FixtureGhostPose(RoofFixtureKind k, int x, int z, int level,
        out Vector3 center, out Quaternion rotation, out Vector3 size)
    {
        TryGetRoofSeat(x, z, level, out var local, out var normal);
        if (k == RoofFixtureKind.Skylight)
        {
            var tilt = Quaternion.FromToRotation(Vector3.up, normal);
            center = transform.TransformPoint(local + normal * (SkylightDepth * 0.5f));
            rotation = transform.rotation * tilt;
            size = new Vector3(cellSize * 0.7f, SkylightDepth, cellSize * 0.7f);
        }
        else
        {
            center = transform.TransformPoint(local + Vector3.up * ((chimneyRise - ChimneySink) * 0.5f));
            rotation = transform.rotation;
            size = new Vector3(0.5f, chimneyRise + ChimneySink, 0.5f);
        }
    }

    /// <summary>Centre of the ghost (for sounds / puffs placed with it).</summary>
    public Vector3 FixtureGhostCenter(RoofFixtureKind k, int x, int z, int level)
    {
        FixtureGhostPose(k, x, z, level, out var c, out _, out _);
        return c;
    }

    // ---- mutations ----------------------------------------------------------------

    public bool CanPlaceFixture(int x, int z, int level) =>
        level >= 0 && level < maxLevels && x >= 0 && x < width && z >= 0 && z < height && !HasFixture(x, z, level);

    public RoofFixturePiece PlaceFixture(RoofFixtureKind kind, int x, int z, int level, string styleName = null)
    {
        EnsureInit();
        if (!CanPlaceFixture(x, z, level)) return null;
        var go = new GameObject(FixtureName(kind, x, z, level));
        go.transform.SetParent(fixtureRoot, false);
        var f = go.AddComponent<RoofFixturePiece>();
        f.x = x; f.z = z; f.level = level; f.kind = kind;
        f.styleName = FindSupportStyle(fixtureStyles[kind], styleName) != null ? styleName : DefaultSupportStyle(fixtureStyles[kind]);
        fixtures[CellKey(x, z, level)] = f;
        RebuildFixtureGeometry(f);
        return f;
    }

    public void RemoveFixture(int x, int z, int level)
    {
        long key = CellKey(x, z, level);
        if (fixtures.TryGetValue(key, out var f)) { fixtures.Remove(key); Kill(f.gameObject); }
    }

    public void SetFixtureStyle(int x, int z, int level, string styleName)
    {
        if (!TryGetFixture(x, z, level, out var f) || FindSupportStyle(fixtureStyles[f.kind], styleName) == null) return;
        if (f.styleName == styleName) return;
        f.styleName = styleName;
        RebuildFixtureGeometry(f);
    }

    /// <summary>Re-seat every fixture of a level on its (new) roof surface.</summary>
    void RefitFixtures(int level)
    {
        foreach (var f in fixtures.Values)
            if (f.level == level) RebuildFixtureGeometry(f);
    }

    // ---- geometry -------------------------------------------------------------------

    public void RebuildFixtureGeometry(RoofFixturePiece f)
    {
        if (TryGetRoofSeat(f.x, f.z, f.level, out var seat, out var normal))
        {
            f.seatLocal = seat;
            f.seatNormal = normal;
        }
        else if (f.seatLocal == Vector3.zero) // never seated (e.g. roof erased before a reload)
            f.seatLocal = seat;

        var t = f.transform;
        t.localPosition = f.seatLocal;
        t.localScale = Vector3.one;
        // skylights lie in the slope; chimneys stay plumb
        t.localRotation = f.kind == RoofFixtureKind.Skylight
            ? Quaternion.FromToRotation(Vector3.up, f.seatNormal)
            : Quaternion.identity;
        ClearChildren(t);
        var styles = fixtureStyles[f.kind];
        if (TryUseStylePrefab(styles, f.styleName, t)) return;

        var m = SupportMaterial(styles, f.kind + "Styles", f.styleName, frameMaterial);
        if (f.kind == RoofFixtureKind.Skylight)
        {
            float w = cellSize * 0.7f, fr = 0.06f, h = SkylightDepth; // same box as the ghost
            SupportPart(t, "FrameN", new Vector3(0f, h * 0.5f, (w - fr) * 0.5f), new Vector3(w, h, fr), m, true);
            SupportPart(t, "FrameS", new Vector3(0f, h * 0.5f, -(w - fr) * 0.5f), new Vector3(w, h, fr), m, false);
            SupportPart(t, "FrameE", new Vector3((w - fr) * 0.5f, h * 0.5f, 0f), new Vector3(fr, h, w - 2f * fr), m, false);
            SupportPart(t, "FrameW", new Vector3(-(w - fr) * 0.5f, h * 0.5f, 0f), new Vector3(fr, h, w - 2f * fr), m, false);
            SupportPart(t, "Glass", new Vector3(0f, h * 0.8f, 0f), new Vector3(w - 2f * fr, 0.02f, w - 2f * fr), glassMaterial, false);
            SupportPart(t, "Mullion", new Vector3(0f, h * 0.85f, 0f), new Vector3(0.025f, 0.03f, w - 2f * fr), m, false);
        }
        else
        {
            // brick stack sunk a little into the roof, with a crown and a flue pot
            float sink = ChimneySink, rise = chimneyRise, s = 0.5f;
            SupportPart(t, "Stack", new Vector3(0f, (rise - sink) * 0.5f, 0f), new Vector3(s, rise + sink, s), m, true);
            SupportPart(t, "Crown", new Vector3(0f, rise + 0.04f, 0f), new Vector3(s + 0.1f, 0.08f, s + 0.1f), frameMaterial, false);
            SupportPart(t, "Band", new Vector3(0f, rise - 0.25f, 0f), new Vector3(s + 0.04f, 0.05f, s + 0.04f), frameMaterial, false);
            SupportPart(t, "Flue", new Vector3(0f, rise + 0.2f, 0f), new Vector3(0.16f, 0.24f, 0.16f), frameMaterial, false);
        }
    }

    // ---- hooks called from the core GridSystem paths -------------------------------

    void RevealFixtures(int level, bool visible, float lift)
    {
        foreach (var f in fixtures.Values)
        {
            if (f.level != level) continue;
            if (f.gameObject.activeSelf != visible) f.gameObject.SetActive(visible);
            f.transform.localPosition = f.seatLocal + Vector3.up * lift;
        }
    }

    void SetFixturesVisibleUpToLevel(int level)
    {
        foreach (var f in fixtures.Values) f.gameObject.SetActive(f.level <= level);
    }

    void ClearFixtures()
    {
        ClearChildren(fixtureRoot);
        fixtures.Clear();
    }

    /// <summary>Domain-reload recovery; runs after roofs so fixtures can re-seat.</summary>
    void ReindexFixturesFromChildren()
    {
        fixtures.Clear();
        var list = new List<Transform>();
        foreach (Transform c in fixtureRoot) list.Add(c);
        foreach (var c in list)
        {
            var f = c.GetComponent<RoofFixturePiece>();
            long key = f != null ? CellKey(f.x, f.z, f.level) : 0;
            if (f == null || fixtures.ContainsKey(key)) { Kill(c.gameObject); continue; }
            fixtures[key] = f;
            RebuildFixtureGeometry(f);
        }
    }
}
