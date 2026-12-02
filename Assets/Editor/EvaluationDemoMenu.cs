using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Demo helpers for Client Briefs &amp; Evaluation (Play mode only):
/// start a story level, build its passing reference house, or build the same
/// house with the bed missing (the fail-then-fix demo). Note: they replace the
/// level's current plot, and the level autosave follows.
/// </summary>
public static class EvaluationDemoMenu
{
    const string Root = "UIKEA/Evaluation/";

    [MenuItem(Root + "Start Level 1 (First Client)")] static void Start1() => StartLevel(1);
    [MenuItem(Root + "Start Level 2 (Growing Family)")] static void Start2() => StartLevel(2);
    [MenuItem(Root + "Start Level 7 (Family Reunion)")] static void Start7() => StartLevel(7);

    [MenuItem(Root + "Start Level 1 (First Client)", true)]
    [MenuItem(Root + "Start Level 2 (Growing Family)", true)]
    [MenuItem(Root + "Start Level 7 (Family Reunion)", true)]
    [MenuItem(Root + "Build Reference House (current level)", true)]
    [MenuItem(Root + "Build House Missing The Bed (fail-then-fix)", true)]
    [MenuItem(Root + "Open Brief", true)]
    [MenuItem(Root + "Submit (opens the confirm dialog)", true)]
    [MenuItem(Root + "Dialog: Submit", true)]
    [MenuItem(Root + "Dialog: Replay tour", true)]
    [MenuItem(Root + "Dialog: Back to build", true)]
    static bool Playing() => Application.isPlaying;

    static void StartLevel(int index)
    {
        var ui = Object.FindAnyObjectByType<GameUI>();
        if (ui == null) { Debug.LogWarning("No GameUI in the scene."); return; }
        typeof(GameUI).GetMethod("StartLevel", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(ui, new object[] { index });
    }

    [MenuItem(Root + "Build Reference House (current level)")]
    static void BuildReference() => Build(false);

    [MenuItem(Root + "Build House Missing The Bed (fail-then-fix)")]
    static void BuildBroken() => Build(true);

    [MenuItem(Root + "Open Brief")]
    static void OpenBrief()
    {
        var ui = Object.FindAnyObjectByType<GameUI>();
        typeof(GameUI).GetMethod("ShowBrief", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(ui, new object[] { true });
    }

    [MenuItem(Root + "Submit (opens the confirm dialog)")]
    static void Submit()
    {
        var ui = Object.FindAnyObjectByType<GameUI>();
        typeof(GameUI).GetMethod("SubmitMission", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(ui, null);
    }

    [MenuItem(Root + "Dialog: Submit")] static void DSubmit() => Press("Button_Submit");
    [MenuItem(Root + "Dialog: Replay tour")] static void DReplay() => Press("Button_Replay tour");
    [MenuItem(Root + "Dialog: Back to build")] static void DBack() => Press("Button_Back to build");

    /// <summary>Click a button of the open confirm / report card.</summary>
    static void Press(string name)
    {
        foreach (var b in Object.FindObjectsByType<UnityEngine.UI.Button>())
            if (b.name == name && b.isActiveAndEnabled) { b.onClick.Invoke(); return; }
        Debug.LogWarning("No open dialog button " + name);
    }

    static void Build(bool withoutBed)
    {
        var grid = Object.FindAnyObjectByType<GridSystem>();
        var mission = Object.FindAnyObjectByType<MissionManager>();
        if (grid == null || mission == null || !mission.StoryActive) { Debug.LogWarning("Start a story level first."); return; }
        var kit = new HouseKit(grid);
        kit.Clear();
        kit.Reference(Mathf.Max(0, mission.LevelIndex));
        if (withoutBed)
            foreach (var f in grid.EnumerateFurniture())
                if (f.itemName == "Bed") { grid.RemoveFurniture(f); break; }
        Debug.Log($"Built the {(withoutBed ? "bed-less" : "reference")} house for level {mission.LevelIndex}.");
    }
}
