using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// Meta-loop extras for the structure HUD:
/// <list type="bullet">
/// <item><b>Progress scoreboard</b>: in the Tutorial level a line under the budget
/// counts the unlocks cleared and still to go.</item>
/// <item><b>Ambient alerts</b>: the budget running low, a building supply running
/// low, and every brief requirement being met each pulse their HUD element, chime
/// and show a toast once, when the state flips (not on load / reset).</item>
/// <item><b>Achievements</b>: conditions checked continuously; each one cleared
/// raises a gold trophy beside the plot (kept across sessions in PlayerPrefs).</item>
/// <item><b>Secret</b>: tapping the same chimney three times in View mode lights
/// the fire: smoke starts rising from it and a hidden trophy appears.</item>
/// </list>
/// </summary>
public partial class GameUI
{
    // ---- progress scoreboard ----------------------------------------------------------
    TMP_Text scoreboardText;

    // ---- ambient alerts -----------------------------------------------------------------
    Button briefIconBtn;
    float milestoneCheckAt;
    bool alertBaseline;
    int alertPieceCount = -1;
    bool wasBudgetLow, wasBriefMet;
    readonly HashSet<string> lowSupplies = new HashSet<string>();
    readonly List<(RectTransform rt, float start)> hudPulses = new List<(RectTransform, float)>();

    // ---- achievements -------------------------------------------------------------------
    const string AchievementPrefix = "uikea_achievement_";

    static readonly (string id, string title, string body)[] Achievements =
    {
        ("first_room", "First Room", "Close a room with walls."),
        ("two_storeys", "Going Up", "Lay a floor on an upper level."),
        ("roofed_home", "A Roof Over Our Heads", "Finish a house with a door and a roof."),
        ("master_builder", "Master Builder", "Have 10 different kinds of piece in one house."),
        ("thrifty", "Thrifty Builder", "Roof a client's house while spending at most 60% of the budget."),
        ("hearth", "Hearth Keeper", "Secret: light the fire."),
    };

    readonly Dictionary<string, Transform> trophies = new Dictionary<string, Transform>();
    readonly List<(Transform t, float start)> risingTrophies = new List<(Transform, float)>();
    Material trophyGold, trophyBase;

    // ---- secret -------------------------------------------------------------------------
    int lastInspectTaps;
    RoofFixturePiece secretChimney;
    int secretTapCount;

    void BuildMilestoneHud(Transform dyn)
    {
        scoreboardText = MakeLabel(dyn, "", 20, Vector2.zero, new Vector2(500f, 28f));
        scoreboardText.raycastTarget = false;
        scoreboardText.color = new Color(1f, 1f, 1f, 0.8f);
        var rt = (RectTransform)scoreboardText.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -90f); // just under the budget line
    }

    void UpdateMilestones()
    {
        UpdateScoreboard();
        AnimateHudPulses();
        AnimateTrophies();
        if (bm == null || bm.grid == null) return;

        bool inGame = bm.SessionStarted && !(menuPanel != null && menuPanel.gameObject.activeSelf);
        foreach (var t in trophies.Values) if (t != null && t.gameObject.activeSelf != inGame) t.gameObject.SetActive(inGame);
        if (!inGame) { alertBaseline = false; return; }

        UpdateChimneySecret();
        if (Time.unscaledTime < milestoneCheckAt) return;
        milestoneCheckAt = Time.unscaledTime + 0.6f;
        CheckAmbientAlerts();
        CheckAchievements();
    }

    // ---- progress scoreboard ----------------------------------------------------------

    void UpdateScoreboard()
    {
        if (scoreboardText == null) return;
        bool show = InTutorialLevel && bm != null && bm.SessionStarted
                    && !(menuPanel != null && menuPanel.gameObject.activeSelf);
        if (!show) { scoreboardText.text = ""; return; }
        int done = Mathf.Clamp(TutorialStage, 0, StageDone);
        scoreboardText.text = done >= StageDone
            ? "Tutorial: all " + StageDone + " unlocks cleared"
            : "Tutorial unlocks: " + done + " / " + StageDone + " cleared, " + (StageDone - done) + " to go";
    }

    // ---- ambient alerts ---------------------------------------------------------------

    void CheckAmbientAlerts()
    {
        var g = bm.grid;
        var brief = mission != null && mission.StoryActive ? mission.Current : null;
        if (brief == null) { alertBaseline = false; return; }

        int count = g.WallCount + g.FloorCount + g.StairCount + g.EdgeCount + g.PillarCount
                    + g.BalconyCount + g.RoofCount + g.PlatformCount + g.FixtureCount;
        // first look after entering a level, loading or resetting: just take note
        bool silent = !alertBaseline || Mathf.Abs(count - alertPieceCount) > 20;
        alertPieceCount = count;
        alertBaseline = true;

        // budget running low: 85% or more spent
        int cost = g.ComputeTotalCost();
        bool budgetLow = brief.budget > 0 && cost >= brief.budget * 0.85f;
        if (budgetLow && !wasBudgetLow && !silent)
            Alert(budgetText, "Budget running low: $" + Mathf.Max(0, brief.budget - cost).ToString("N0") + " left.", 0.8f);
        wasBudgetLow = budgetLow;

        // a supply running low: under 15% of its stock left
        if (brief.HasSupplies)
        {
            var used = g.ComputeMaterialUse();
            var stock = new (string name, int left, int total)[]
            {
                ("Wood", brief.wood - used.wood, brief.wood),
                ("Plaster", brief.plaster - used.plaster, brief.plaster),
                ("Glass", brief.glass - used.glass, brief.glass),
                ("Roof tile", brief.roofTile - used.tile, brief.roofTile),
            };
            foreach (var (name, left, total) in stock)
            {
                bool low = total > 0 && left < total * 0.15f;
                if (low && !lowSupplies.Contains(name) && !silent)
                    Alert(suppliesText, name + " is running low: " + Mathf.Max(0, left) + " left.", 0.9f);
                if (low) lowSupplies.Add(name); else lowSupplies.Remove(name);
            }
        }

        // every requirement on the brief met
        // the shared evaluator decides, so this never disagrees with the brief or the report
        var live = EvaluationService.Instance != null ? EvaluationService.Instance.Live : null;
        bool met = live != null && live.requirements.Count > 0 && live.requirements.All(r => r.pass);
        if (met && !wasBriefMet && !silent)
            Alert(briefIconBtn != null ? (RectTransform)briefIconBtn.transform : null,
                  clientBrief != null && clientBrief.Visible ? "Every item on the brief is met. Submit when you are ready."
                                                             : "Every item on the brief is met. Open Brief to submit.", 1.3f);
        wasBriefMet = met;
    }

    void Alert(TMP_Text label, string message, float pitch) =>
        Alert(label != null ? (RectTransform)label.transform : null, message, pitch);

    void Alert(RectTransform target, string message, float pitch)
    {
        if (target != null) hudPulses.Add((target, Time.unscaledTime));
        ShowToast(message);
        FeedbackFX.I.Chime(PlotCentre(), pitch);
    }

    /// <summary>Two quick swells (ease in and out) on the HUD element that changed.</summary>
    void AnimateHudPulses()
    {
        for (int i = hudPulses.Count - 1; i >= 0; i--)
        {
            var (rt, start) = hudPulses[i];
            float u = (Time.unscaledTime - start) / 1.2f;
            if (rt == null || u >= 1f)
            {
                if (rt != null) rt.localScale = Vector3.one;
                hudPulses.RemoveAt(i);
                continue;
            }
            float s = Mathf.Sin(u * Mathf.PI * 2f);
            rt.localScale = Vector3.one * (1f + 0.22f * s * s);
        }
    }

    Vector3 PlotCentre()
    {
        var g = bm.grid;
        return g.transform.TransformPoint(new Vector3(g.width * g.cellSize * 0.5f, 0f, g.height * g.cellSize * 0.5f));
    }

    // ---- achievements -------------------------------------------------------------------

    static bool AchievementUnlocked(string id) => PlayerPrefs.GetInt(AchievementPrefix + id, 0) == 1;

    void CheckAchievements()
    {
        var g = bm.grid;
        var brief = mission != null && mission.StoryActive ? mission.Current : null;
        bool hasDoor = g.EnumerateWalls().Any(w => GridSystem.IsDoorLike(w.opening));

        TryUnlock("first_room", g.ComputeEnclosedCells(0).Count > 0);
        TryUnlock("two_storeys", g.EnumerateFloors().Any(f => f.level > 0));
        TryUnlock("roofed_home", hasDoor && g.RoofCount > 0);
        TryUnlock("master_builder", DistinctPieceKinds(g) >= 10);
        TryUnlock("thrifty", brief != null && brief.budget > 0 && g.RoofCount > 0
                             && g.ComputeTotalCost() <= brief.budget * 0.6f);

        // trophies for everything already earned (earlier sessions included)
        foreach (var a in Achievements)
            if (AchievementUnlocked(a.id) && (!trophies.TryGetValue(a.id, out var t) || t == null)) SpawnTrophy(a.id, false);
    }

    void TryUnlock(string id, bool condition)
    {
        if (!condition || AchievementUnlocked(id)) return;
        PlayerPrefs.SetInt(AchievementPrefix + id, 1);
        PlayerPrefs.Save();
        var a = Achievements.First(x => x.id == id);
        ShowToast("Achievement: " + a.title + ". " + a.body);
        FeedbackFX.I.Chime(PlotCentre(), 1.5f);
        SpawnTrophy(id, true);
    }

    static int DistinctPieceKinds(GridSystem g)
    {
        var kinds = new HashSet<string>();
        foreach (var w in g.EnumerateWalls()) kinds.Add("wall_" + w.opening);
        if (g.FloorCount > 0) kinds.Add("floor");
        if (g.StairCount > 0) kinds.Add("stair");
        if (g.PillarCount > 0) kinds.Add("pillar");
        if (g.BalconyCount > 0) kinds.Add("balcony");
        foreach (var r in g.EnumerateRoofs()) kinds.Add("roof_" + r.shape);
        foreach (var e in g.EnumerateEdges()) kinds.Add("edge_" + e.kind);
        foreach (var p in g.EnumeratePlatforms()) kinds.Add("platform_" + p.kind);
        foreach (var f in g.EnumerateFixtures()) kinds.Add("fixture_" + f.kind);
        if (g.EnumerateFurniture().Any()) kinds.Add("furniture");
        return kinds.Count;
    }

    /// <summary>A small gold cup on a plinth, in a row along the plot's left side.</summary>
    void SpawnTrophy(string id, bool rise)
    {
        var g = bm.grid;
        int slot = System.Array.FindIndex(Achievements, a => a.id == id);
        if (trophyGold == null)
        {
            trophyGold = TrophyMaterial(new Color(1f, 0.78f, 0.25f), 0.85f, 0.8f);
            trophyBase = TrophyMaterial(new Color(0.25f, 0.2f, 0.18f), 0f, 0.4f);
        }

        if (trophies.TryGetValue(id, out var old) && old != null) Destroy(old.gameObject);
        var root = new GameObject("Trophy_" + id).transform; // scene root: plot resets never sweep it away
        root.position = g.transform.TransformPoint(new Vector3(-1.6f * g.cellSize, 0f, (1f + slot * 1.6f) * g.cellSize));

        TrophyPart(root, PrimitiveType.Cube, new Vector3(0f, 0.12f, 0f), new Vector3(0.7f, 0.24f, 0.7f), trophyBase);
        TrophyPart(root, PrimitiveType.Cylinder, new Vector3(0f, 0.42f, 0f), new Vector3(0.12f, 0.18f, 0.12f), trophyGold);
        TrophyPart(root, PrimitiveType.Sphere, new Vector3(0f, 0.82f, 0f), new Vector3(0.55f, 0.5f, 0.55f), trophyGold);
        TrophyPart(root, PrimitiveType.Cylinder, new Vector3(0f, 1.04f, 0f), new Vector3(0.5f, 0.03f, 0.5f), trophyGold);
        TrophyPart(root, PrimitiveType.Sphere, new Vector3(-0.32f, 0.85f, 0f), new Vector3(0.16f, 0.28f, 0.08f), trophyGold);
        TrophyPart(root, PrimitiveType.Sphere, new Vector3(0.32f, 0.85f, 0f), new Vector3(0.16f, 0.28f, 0.08f), trophyGold);

        trophies[id] = root;
        if (rise)
        {
            root.localScale = Vector3.zero;
            risingTrophies.Add((root, Time.time));
            FeedbackFX.I.Thunk(root.position, FeedbackFX.Piece.Pillar, 0.8f);
        }
    }

    static void TrophyPart(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        Object.Destroy(go.GetComponent<Collider>()); // never catches build or inspect rays
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }

    static Material TrophyMaterial(Color c, float metallic, float smoothness)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        var m = new Material(shader);
        m.SetColor("_BaseColor", c);
        m.SetFloat("_Metallic", metallic);
        m.SetFloat("_Smoothness", smoothness);
        return m;
    }

    /// <summary>New trophies grow in with an overshoot, then every trophy turns slowly.</summary>
    void AnimateTrophies()
    {
        for (int i = risingTrophies.Count - 1; i >= 0; i--)
        {
            var (t, start) = risingTrophies[i];
            float u = (Time.time - start) / 0.7f;
            if (t == null || u >= 1f)
            {
                if (t != null) t.localScale = Vector3.one;
                risingTrophies.RemoveAt(i);
                continue;
            }
            const float c1 = 1.70158f, c3 = c1 + 1f; // ease-out-back
            float e = 1f + c3 * Mathf.Pow(u - 1f, 3f) + c1 * Mathf.Pow(u - 1f, 2f);
            t.localScale = Vector3.one * Mathf.Max(0f, e);
        }
        foreach (var t in trophies.Values)
            if (t != null) t.Rotate(0f, 40f * Time.deltaTime, 0f, Space.Self);
    }

    // ---- secret -------------------------------------------------------------------------

    /// <summary>Three taps in a row on the same chimney (View mode) light the fire.</summary>
    void UpdateChimneySecret()
    {
        if (bm.InspectTaps == lastInspectTaps) return;
        lastInspectTaps = bm.InspectTaps;
        var chimney = bm.Inspected as RoofFixturePiece;
        if (chimney == null || chimney.kind != RoofFixtureKind.Chimney) { secretChimney = null; secretTapCount = 0; return; }
        if (chimney != secretChimney) { secretChimney = chimney; secretTapCount = 0; }
        if (++secretTapCount < 3 || chimney.transform.Find("ChimneySmoke") != null) return;

        AddChimneySmoke(chimney.transform);
        ShowToast("Someone lit the fire! You found a secret.");
        FeedbackFX.I.Chime(chimney.transform.position, 0.7f);
        TryUnlock("hearth", true);
    }

    static void AddChimneySmoke(Transform chimney)
    {
        Bounds b = default;
        bool any = false;
        foreach (var r in chimney.GetComponentsInChildren<Renderer>())
        {
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        if (!any) b = new Bounds(chimney.position, Vector3.one);

        var go = new GameObject("ChimneySmoke");
        go.transform.SetParent(chimney, true);
        go.transform.position = new Vector3(b.center.x, b.max.y + 0.05f, b.center.z);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 3.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 0.7f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
        main.startColor = new Color(0.85f, 0.85f, 0.88f, 0.7f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var emission = ps.emission;
        emission.rateOverTime = 6f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 8f;
        shape.radius = 0.1f;
        shape.rotation = new Vector3(-90f, 0f, 0f); // straight up

        var sizeOver = ps.sizeOverLifetime;
        sizeOver.enabled = true;
        sizeOver.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 2.4f));

        var colorOver = ps.colorOverLifetime;
        colorOver.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.8f, 0.15f), new GradientAlphaKey(0f, 1f) });
        colorOver.color = grad;

        var r2 = go.GetComponent<ParticleSystemRenderer>();
        r2.sharedMaterial = FeedbackFX.CreateDustMaterial();
        r2.shadowCastingMode = ShadowCastingMode.Off;
        ps.Play();
    }
}
