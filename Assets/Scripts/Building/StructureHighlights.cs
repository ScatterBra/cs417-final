using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Ambient highlighting for the structure (TDD 1i). Polls the grid a few times a
/// second and reacts to what changed — no hooks into the placement code:
/// <list type="bullet">
/// <item>a room <b>glows</b> when its cells become fully enclosed by walls;</item>
/// <item>a storey's floor <b>flashes</b> when every enclosed cell on it is floored;</item>
/// <item>a roof <b>shimmers</b> when it is completed (or re-shaped);</item>
/// <item>a red <b>warning pulses</b> on every piece whose support is missing
/// (the same check as the Inspect panel's Support row).</item>
/// </list>
/// Big jumps (loading a save, Reset, entering a level) re-baseline silently.
/// </summary>
public class StructureHighlights : MonoBehaviour
{
    public float pollInterval = 0.4f;

    GridSystem grid;
    BuildManager bm;

    bool baseline;
    int lastPieceCount = -1;
    readonly Dictionary<int, HashSet<Vector2Int>> enclosed = new Dictionary<int, HashSet<Vector2Int>>();
    readonly HashSet<int> finishedLevels = new HashSet<int>();
    readonly HashSet<RoofPiece> roofsSeen = new HashSet<RoofPiece>();
    float nextPoll;

    // one-shot effects
    enum Kind { Glow, Flash, Shimmer }
    class Fx { public GameObject go; public Material mat; public float start, dur, peak; public Color color; public Kind kind; }
    readonly List<Fx> effects = new List<Fx>();

    // persistent warning boxes (pooled), all pulsing with one shared material
    Material warnMat;
    readonly List<Transform> warnBoxes = new List<Transform>();
    int warnUsed;

    static readonly Color GlowColor = new Color(1f, 0.82f, 0.45f);
    static readonly Color FlashColor = new Color(1f, 1f, 1f);
    static readonly Color ShimmerColor = new Color(1f, 0.93f, 0.75f);
    static readonly Color WarnColor = new Color(1f, 0.22f, 0.18f);

    void Start()
    {
        grid = FindFirstObjectByType<GridSystem>();
        bm = FindFirstObjectByType<BuildManager>();
        warnMat = MakeMaterial(WarnColor, false);
    }

    void Update()
    {
        if (grid == null || bm == null) return;
        if (!bm.SessionStarted)
        {
            baseline = false;
            SetWarnings(null);
            return;
        }
        AnimateEffects();
        var wc = WarnColor;
        wc.a = 0.18f + 0.22f * (0.5f + 0.5f * Mathf.Sin(Time.time * 6f));
        warnMat.SetColor("_BaseColor", wc);

        if (Time.time < nextPoll) return;
        nextPoll = Time.time + pollInterval;
        Poll();
    }

    int PieceCount() =>
        grid.WallCount + grid.FloorCount + grid.StairCount + grid.EdgeCount
        + grid.PillarCount + grid.BalconyCount + grid.RoofCount + grid.PlatformCount + grid.FixtureCount;

    void Poll()
    {
        int count = PieceCount();
        bool silent = !baseline || Mathf.Abs(count - lastPieceCount) > 20; // load / reset / new level
        lastPieceCount = count;
        baseline = true;

        // rooms enclosed + storeys finished
        for (int level = 0; level < grid.maxLevels; level++)
        {
            var cells = new HashSet<Vector2Int>(grid.ComputeEnclosedCells(level));
            enclosed.TryGetValue(level, out var before);
            if (!silent && before != null)
            {
                var fresh = new List<Vector2Int>();
                foreach (var c in cells) if (!before.Contains(c)) fresh.Add(c);
                if (fresh.Count > 0) GlowCells(level, fresh);
            }
            enclosed[level] = cells;

            bool finished = cells.Count > 0;
            foreach (var c in cells) if (!grid.HasFloor(c.x, c.y, level)) { finished = false; break; }
            if (finished && !finishedLevels.Contains(level) && !silent) FlashFloors(level);
            if (finished) finishedLevels.Add(level); else finishedLevels.Remove(level);
        }

        // roofs completed / re-shaped
        var roofsNow = new HashSet<RoofPiece>(grid.EnumerateRoofs());
        if (!silent)
            foreach (var r in roofsNow)
                if (!roofsSeen.Contains(r)) Shimmer(r);
        roofsSeen.Clear();
        roofsSeen.UnionWith(roofsNow);

        SetWarnings(CollectUnsupported());
    }

    // ---- effects -------------------------------------------------------------

    Vector3 LevelOrigin(int level, float above) =>
        grid.transform.position + Vector3.up * (grid.LevelBaseY(level) + above);

    void GlowCells(int level, List<Vector2Int> cells)
    {
        var go = new GameObject("RoomGlow");
        go.transform.SetParent(transform, false);
        go.transform.position = LevelOrigin(level, 0.14f); // just above the floor tiles
        var mat = MakeMaterial(GlowColor, true);
        grid.BuildFootprintPlane(go.transform, cells, mat);
        effects.Add(new Fx { go = go, mat = mat, start = Time.time, dur = 1.8f, peak = 0.55f, color = GlowColor, kind = Kind.Glow });
        FeedbackFX.I.Chime(CellsCentre(level, cells));
    }

    void FlashFloors(int level)
    {
        var cells = new List<Vector2Int>();
        foreach (var f in grid.EnumerateFloors()) if (f.level == level) cells.Add(new Vector2Int(f.x, f.z));
        if (cells.Count == 0) return;
        var go = new GameObject("FloorFlash");
        go.transform.SetParent(transform, false);
        go.transform.position = LevelOrigin(level, 0.13f);
        var mat = MakeMaterial(FlashColor, true);
        grid.BuildFootprintPlane(go.transform, cells, mat);
        effects.Add(new Fx { go = go, mat = mat, start = Time.time + 0.25f, dur = 1.2f, peak = 0.5f, color = FlashColor, kind = Kind.Flash });
        FeedbackFX.I.Chime(CellsCentre(level, cells), 1.25f);
    }

    void Shimmer(RoofPiece roof)
    {
        var go = new GameObject("RoofShimmer");
        go.transform.SetParent(transform, false);
        var mat = MakeMaterial(ShimmerColor, true);
        foreach (var mf in roof.GetComponentsInChildren<MeshFilter>())
        {
            var copy = new GameObject("Shine");
            copy.transform.SetParent(go.transform, false);
            copy.transform.SetPositionAndRotation(mf.transform.position + Vector3.up * 0.02f, mf.transform.rotation);
            copy.transform.localScale = mf.transform.lossyScale;
            copy.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            copy.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }
        effects.Add(new Fx { go = go, mat = mat, start = Time.time + 0.3f, dur = 1.6f, peak = 0.6f, color = ShimmerColor, kind = Kind.Shimmer });
        var b = BoundsOf(roof.transform);
        FeedbackFX.I.Chime(b.center, 0.85f);
    }

    void AnimateEffects()
    {
        float now = Time.time;
        for (int i = effects.Count - 1; i >= 0; i--)
        {
            var e = effects[i];
            if (e.go == null) { effects.RemoveAt(i); continue; }
            float u = (now - e.start) / e.dur;
            if (u >= 1f)
            {
                Destroy(e.go);
                Destroy(e.mat);
                effects.RemoveAt(i);
                continue;
            }
            float a = u < 0f ? 0f
                : e.kind == Kind.Flash ? Mathf.Abs(Mathf.Sin(u * Mathf.PI * 2f))         // two quick flashes
                : e.kind == Kind.Shimmer ? Mathf.Sin(u * Mathf.PI) * (0.6f + 0.4f * Mathf.Sin(u * Mathf.PI * 6f)) // shimmering swell
                : Mathf.Sin(u * Mathf.PI);                                               // glow in, glow out
            var c = e.color;
            c.a = Mathf.Max(0f, a) * e.peak;
            e.mat.SetColor("_BaseColor", c);
        }
    }

    // ---- structural warnings ----------------------------------------------------

    List<Component> CollectUnsupported()
    {
        var list = new List<Component>();
        void Check(Component c) { if (grid.TryDescribe(c, out var info) && !info.supported) list.Add(c); }
        foreach (var w in grid.EnumerateWalls()) Check(w);
        foreach (var e in grid.EnumerateEdges()) Check(e);
        foreach (var f in grid.EnumerateFloors()) if (f.level > 0) Check(f);
        foreach (var s in grid.EnumerateStairs()) if (s.level > 0) Check(s);
        foreach (var p in grid.EnumeratePillars()) if (p.level > 0) Check(p);
        foreach (var b in grid.EnumerateBalconies()) Check(b);
        foreach (var pf in grid.EnumeratePlatforms()) Check(pf);
        foreach (var fx in grid.EnumerateFixtures()) Check(fx);
        return list;
    }

    void SetWarnings(List<Component> pieces)
    {
        warnUsed = 0;
        if (pieces != null)
            foreach (var p in pieces)
            {
                if (p == null || !p.gameObject.activeInHierarchy) continue; // hidden storeys stay quiet
                var b = BoundsOf(p.transform);
                if (b.size == Vector3.zero) continue;
                var box = WarnBox(warnUsed++);
                box.position = b.center;
                box.localScale = b.size + Vector3.one * 0.08f;
            }
        for (int i = 0; i < warnBoxes.Count; i++)
            if (warnBoxes[i].gameObject.activeSelf != (i < warnUsed)) warnBoxes[i].gameObject.SetActive(i < warnUsed);
    }

    Transform WarnBox(int i)
    {
        while (warnBoxes.Count <= i)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "SupportWarning";
            Destroy(go.GetComponent<Collider>()); // never catches build rays
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshRenderer>().sharedMaterial = warnMat;
            go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            warnBoxes.Add(go.transform);
        }
        return warnBoxes[i];
    }

    // ---- helpers ------------------------------------------------------------------

    static Bounds BoundsOf(Transform t)
    {
        bool any = false;
        Bounds b = default;
        foreach (var r in t.GetComponentsInChildren<Renderer>())
        {
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        return b;
    }

    Vector3 CellsCentre(int level, List<Vector2Int> cells)
    {
        Vector2 sum = Vector2.zero;
        foreach (var c in cells) sum += new Vector2(c.x + 0.5f, c.y + 0.5f);
        sum /= Mathf.Max(1, cells.Count);
        return grid.transform.TransformPoint(new Vector3(sum.x * grid.cellSize, grid.LevelBaseY(level), sum.y * grid.cellSize));
    }

    /// <summary>Unlit transparent; additive for light effects, alpha-blended for warnings.</summary>
    static Material MakeMaterial(Color c, bool additive)
    {
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        var m = new Material(shader);
        m.SetFloat("_Surface", 1f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)RenderQueue.Transparent + 10;
        c.a = 0f;
        m.SetColor("_BaseColor", c);
        return m;
    }
}
