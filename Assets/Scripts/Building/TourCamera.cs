using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Tour mode (TDD Alpha: Constant Velocity Motion Scheme). Before a house is
/// submitted, the camera glides through it at a constant speed:
/// outside the front door -> through the door -> every room of the ground floor
/// (passing through the doors between rooms) -> up the stairs -> the upper rooms
/// -> up and out to an overview of the whole house.
/// The waypoints are smoothed with a Catmull-Rom spline and re-sampled by arc
/// length, so the speed is the same everywhere. T previews it; click / Esc skips.
/// </summary>
public class TourCamera : MonoBehaviour
{
    public float speed = 1.8f;        // metres per second, constant along the path
    public float eyeHeight = 1.55f;
    public float lookAhead = 2.2f;    // metres ahead on the path to look at
    public float fieldOfView = 65f;

    public static TourCamera Instance { get; private set; }
    public static bool Active => Instance != null && Instance.playing;

    GridSystem grid;
    BuildManager bm;
    IsoCameraController iso;

    bool playing;
    System.Action onDone;
    readonly List<Vector3> samples = new List<Vector3>();
    readonly List<float> arc = new List<float>(); // cumulative length at each sample
    float distance, overviewFrom;
    Vector3 houseCentre;
    float startedAt;

    // camera state to restore
    Camera cam;
    bool wasOrtho;
    float oldFov;
    Vector3 oldPos;
    Quaternion oldRot;

    void Awake() => Instance = this;

    void Start()
    {
        grid = FindFirstObjectByType<GridSystem>();
        bm = FindFirstObjectByType<BuildManager>();
        iso = FindFirstObjectByType<IsoCameraController>();
    }

    // ---- public API --------------------------------------------------------------

    /// <summary>Play the tour, then call <paramref name="done"/> (also when skipped
    /// or when a tour isn't possible, e.g. in VR or with nothing built).</summary>
    public void Play(System.Action done)
    {
        onDone = done;
        if (playing) return;
        if (grid == null || bm == null || VRModeManager.Active || !BuildPath())
        {
            Finish();
            return;
        }
        var walk = FindFirstObjectByType<WalkController>();
        if (walk != null && walk.Walking) walk.ExitWalk();

        cam = Camera.main;
        if (cam == null) { Finish(); return; }
        wasOrtho = cam.orthographic;
        oldFov = cam.fieldOfView;
        oldPos = cam.transform.position;
        oldRot = cam.transform.rotation;
        if (iso != null) iso.enabled = false;
        cam.orthographic = false;
        cam.fieldOfView = fieldOfView;
        cam.transform.position = samples[0];
        cam.transform.rotation = Quaternion.LookRotation(Flat(SampleAt(lookAhead) - samples[0]), Vector3.up);

        distance = 0f;
        startedAt = Time.unscaledTime;
        playing = true;
        bm.SnapReveal(); // every storey visible for the walk-through
        if (GameUI.Instance != null) GameUI.Instance.SetHudHidden(true);
    }

    public void Skip() { if (playing) Stop(); }

    // ---- playback -------------------------------------------------------------------

    void Update()
    {
        if (GameUI.StudioOpen) return;
        var kb = Keyboard.current;
        var mouse = Mouse.current;
        if (!playing)
        {
            // T previews the tour any time during a session
            if (kb != null && kb.tKey.wasPressedThisFrame && bm != null && bm.SessionStarted
                && (GameUI.Instance == null || !GameUI.Instance.MenuOpen))
                Play(null);
            return;
        }

        bool skip = Time.unscaledTime - startedAt > 0.3f
            && ((kb != null && kb.escapeKey.wasPressedThisFrame)
                || (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame)));
        if (skip) { Stop(); return; }

        distance += speed * Time.deltaTime; // constant velocity along the arc
        float total = arc[arc.Count - 1];
        if (distance >= total) { Stop(); return; }

        cam.transform.position = SampleAt(distance);
        // look along the path, then at the house during the final rise
        Vector3 target = distance < overviewFrom
            ? SampleAt(distance + lookAhead)
            : Vector3.Lerp(SampleAt(Mathf.Min(distance + lookAhead, total)), houseCentre,
                Mathf.SmoothStep(0f, 1f, (distance - overviewFrom) / Mathf.Max(0.01f, total - overviewFrom)));
        var dir = target - cam.transform.position;
        if (dir.sqrMagnitude > 1e-4f)
        {
            var want = Quaternion.LookRotation(dir, Vector3.up);
            cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, want, 1f - Mathf.Exp(-4f * Time.deltaTime));
        }
    }

    void Stop()
    {
        playing = false;
        if (cam != null)
        {
            cam.orthographic = wasOrtho;
            cam.fieldOfView = oldFov;
            cam.transform.SetPositionAndRotation(oldPos, oldRot);
        }
        if (iso != null)
        {
            iso.enabled = true;
            iso.ApplyTransform(false);
        }
        if (bm != null) bm.SnapReveal();
        if (GameUI.Instance != null) GameUI.Instance.SetHudHidden(false);
        Finish();
    }

    void Finish()
    {
        var cb = onDone;
        onDone = null;
        cb?.Invoke();
    }

    // ---- path ------------------------------------------------------------------------

    Vector3 Eye(Vector2Int c, int level) => grid.transform.TransformPoint(new Vector3(
        (c.x + 0.5f) * grid.cellSize, grid.LevelBaseY(level) + eyeHeight, (c.y + 0.5f) * grid.cellSize));

    Vector3 EyeOnEdge(int x, int z, int dir, int level)
    {
        var w = grid.WallCenterWorld(x, z, dir, level);
        return new Vector3(w.x, grid.transform.position.y + grid.LevelBaseY(level) + eyeHeight, w.z);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude < 1e-6f ? Vector3.forward : v; }

    /// <summary>The two cells either side of a wall edge.</summary>
    static (Vector2Int, Vector2Int) Sides(WallPiece w) =>
        w.dir == 0 ? (new Vector2Int(w.x, w.z), new Vector2Int(w.x, w.z - 1))
                   : (new Vector2Int(w.x, w.z), new Vector2Int(w.x - 1, w.z));

    /// <summary>The cell of a room closest to its centroid (centroids of L-shapes can fall outside).</summary>
    static Vector2Int Heart(RoomInfo r)
    {
        Vector2 sum = Vector2.zero;
        foreach (var c in r.cells) sum += new Vector2(c.x, c.y);
        sum /= r.cells.Count;
        var best = r.cells[0];
        float bd = float.MaxValue;
        foreach (var c in r.cells)
        {
            float d = (new Vector2(c.x, c.y) - sum).sqrMagnitude;
            if (d < bd) { bd = d; best = c; }
        }
        return best;
    }

    bool BuildPath()
    {
        var points = new List<Vector3>();
        var doors = new List<WallPiece>();
        foreach (var w in grid.EnumerateWalls()) if (GridSystem.IsDoorLike(w.opening)) doors.Add(w);

        Vector3 here = default;
        bool started = false;

        for (int level = 0; level < grid.maxLevels; level++)
        {
            var rooms = RoomAnalyzer.AnalyzeLevel(grid, level);
            if (rooms.Count == 0) continue;
            var roomOf = new Dictionary<Vector2Int, RoomInfo>();
            foreach (var r in rooms) foreach (var c in r.cells) roomOf[c] = r;

            RoomInfo current = null;
            if (!started)
            {
                // come in through a front door: a door on this storey with one side outdoors
                foreach (var d in doors)
                {
                    if (d.level != level) continue;
                    var (a, b) = Sides(d);
                    bool ina = roomOf.ContainsKey(a), inb = roomOf.ContainsKey(b);
                    if (ina == inb) continue;
                    var inside = ina ? a : b;
                    var outside = ina ? b : a;
                    var outward = Eye(outside, level) - Eye(inside, level);
                    points.Add(Eye(outside, level) + outward.normalized * 3f);
                    points.Add(Eye(outside, level));
                    points.Add(EyeOnEdge(d.x, d.z, d.dir, level));
                    points.Add(Eye(inside, level));
                    current = roomOf[inside];
                    break;
                }
                if (current == null) // no front door: start just outside the plot edge facing the first room
                {
                    current = rooms[0];
                    var heart = Eye(Heart(current), level);
                    var front = new Vector3(heart.x, heart.y, grid.transform.position.z - 3f);
                    points.Add(front);
                }
                started = true;
            }
            else
            {
                // arrive from the stairs: start in the room nearest to where we are
                float bd = float.MaxValue;
                foreach (var r in rooms)
                {
                    float d = (Eye(Heart(r), level) - here).sqrMagnitude;
                    if (d < bd) { bd = d; current = r; }
                }
            }

            // visit every room, nearest first, through a shared door when there is one
            var left = new List<RoomInfo>(rooms);
            while (current != null)
            {
                left.Remove(current);
                points.Add(Eye(Heart(current), level));
                here = points[points.Count - 1];
                RoomInfo next = null;
                float best = float.MaxValue;
                foreach (var r in left)
                {
                    float d = (Eye(Heart(r), level) - here).sqrMagnitude;
                    if (d < best) { best = d; next = r; }
                }
                if (next == null) break;
                foreach (var d in doors)
                {
                    if (d.level != level) continue;
                    var (a, b) = Sides(d);
                    if (!roomOf.TryGetValue(a, out var ra) || !roomOf.TryGetValue(b, out var rb)) continue;
                    if (!((ra == current && rb == next) || (ra == next && rb == current))) continue;
                    var near = ra == current ? a : b;
                    var far = ra == current ? b : a;
                    points.Add(Eye(near, level));
                    points.Add(EyeOnEdge(d.x, d.z, d.dir, level));
                    points.Add(Eye(far, level));
                    break;
                }
                current = next;
            }

            // up the stairs of this storey, if any lead higher
            foreach (var s in grid.EnumerateStairs())
            {
                if (s.level != level) continue;
                var bottom = new Vector2Int(s.x, s.z);
                var top = new Vector2Int(s.x + (s.rot == 0 ? 1 : s.rot == 2 ? -1 : 0), s.z + (s.rot == 1 ? 1 : s.rot == 3 ? -1 : 0));
                points.Add(Eye(bottom, level));
                points.Add(Eye(top, level + 1));
                here = points[points.Count - 1];
                break;
            }
        }
        if (points.Count < 2) return false;

        // final rise to an overview of the whole house
        houseCentre = grid.transform.TransformPoint(new Vector3(grid.width * grid.cellSize * 0.5f,
            grid.LevelBaseY(1), grid.height * grid.cellSize * 0.5f));
        var last = points[points.Count - 1];
        var away = Flat(last - houseCentre).normalized;
        int overviewIndex = points.Count;
        points.Add(last + Vector3.up * 2.5f + away * 2f);
        points.Add(houseCentre + away * 14f + Vector3.up * (grid.LevelBaseY(grid.maxLevels) * 0.6f + 6f));

        Resample(Dedupe(points), overviewIndex);
        return arc.Count > 1 && arc[arc.Count - 1] > 0.5f;
    }

    static List<Vector3> Dedupe(List<Vector3> pts)
    {
        var o = new List<Vector3>();
        foreach (var p in pts) if (o.Count == 0 || (p - o[o.Count - 1]).sqrMagnitude > 0.04f) o.Add(p);
        return o;
    }

    /// <summary>Catmull-Rom through the waypoints, densely sampled, with the arc
    /// length at every sample so playback can move at a constant speed.</summary>
    void Resample(List<Vector3> pts, int overviewIndex)
    {
        samples.Clear();
        arc.Clear();
        overviewFrom = float.MaxValue;
        const int perSegment = 20;
        float len = 0f;
        for (int i = 0; i < pts.Count - 1; i++)
        {
            Vector3 p0 = pts[Mathf.Max(i - 1, 0)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Mathf.Min(i + 2, pts.Count - 1)];
            if (i == Mathf.Min(overviewIndex, pts.Count - 2) && overviewFrom == float.MaxValue) overviewFrom = len;
            for (int k = 0; k < perSegment; k++)
            {
                float t = k / (float)perSegment;
                var p = 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t * t
                                + (-p0 + 3f * p1 - 3f * p2 + p3) * t * t * t);
                if (samples.Count > 0) len += Vector3.Distance(samples[samples.Count - 1], p);
                samples.Add(p);
                arc.Add(len);
            }
        }
        var end = pts[pts.Count - 1];
        len += Vector3.Distance(samples[samples.Count - 1], end);
        samples.Add(end);
        arc.Add(len);
    }

    /// <summary>Point at arc length d (binary search + lerp between samples).</summary>
    Vector3 SampleAt(float d)
    {
        if (d <= 0f) return samples[0];
        if (d >= arc[arc.Count - 1]) return samples[samples.Count - 1];
        int lo = 0, hi = arc.Count - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (arc[mid] < d) lo = mid; else hi = mid;
        }
        float seg = arc[hi] - arc[lo];
        return Vector3.Lerp(samples[lo], samples[hi], seg > 1e-5f ? (d - arc[lo]) / seg : 0f);
    }
}
