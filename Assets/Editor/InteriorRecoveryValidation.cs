using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Run Write and Read in separate batch-mode processes with the same unique
// UIKEA_RECOVERY_TEST_ID. All fixture saves go to that run's temporary folder.
public static class InteriorRecoveryValidation
{
    const string PhaseKey = "UIKEA.InteriorRecovery.Phase";
    const string ScenePath = "Assets/Scenes/SampleScene.unity";

    public static void Write() => StartPhase("write");
    public static void Read() => StartPhase("read");

    static string TestFolder()
    {
        string id = Environment.GetEnvironmentVariable("UIKEA_RECOVERY_TEST_ID");
        if (!Guid.TryParseExact(id, "N", out var guid))
            throw new ArgumentException("Set UIKEA_RECOVERY_TEST_ID to a unique GUID in N format.");
        return Path.Combine(Path.GetTempPath(), "UIKEA-recovery-" + guid.ToString("N"));
    }

    static void StartPhase(string phase)
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Use batch mode for this check.");
        string folder = TestFolder();
        if (phase == "write")
        {
            if (Directory.Exists(folder)) throw new IOException("Use a fresh recovery test ID.");
            Directory.CreateDirectory(folder);
        }
        else if (!File.Exists(Path.Combine(folder, "building_free.json")))
            throw new FileNotFoundException("Run the writer first.");
        EditorSceneManager.OpenScene(ScenePath);
        SessionState.SetString(PhaseKey, phase);
        WatchPlayMode();
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void WatchPlayMode()
    {
        if (string.IsNullOrEmpty(SessionState.GetString(PhaseKey, ""))) return;
        EditorApplication.update -= RunWhenReady;
        EditorApplication.update += RunWhenReady;
    }

    static void RunWhenReady()
    {
        if (!EditorApplication.isPlaying || Time.frameCount < 3) return;
        EditorApplication.update -= RunWhenReady;
        string phase = SessionState.GetString(PhaseKey, "");
        SessionState.EraseString(PhaseKey);
        try
        {
            var bm = UnityEngine.Object.FindAnyObjectByType<BuildManager>();
            Check(bm != null && bm.grid != null && !bm.SessionStarted, "Shared scene is at main menu");
            bm.saveSlot = Path.Combine(TestFolder(), "building_free");
            bm.grid.ClearAll();
            if (phase == "write") WriteAndRestart(bm);
            else ReadFromPreviousProcess(bm);
            bm.EndSession();
            Debug.Log("RECOVERY PASS " + phase);
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }

    static void Click(string name)
    {
        var button = GameObject.Find(name);
        Check(button != null && button.GetComponent<Button>().interactable, name + " is available");
        button.GetComponent<Button>().onClick.Invoke();
    }

    static void WriteAndRestart(BuildManager bm)
    {
        var grid = bm.grid;
        Check(grid.PlaceFurniture(grid.FindItem("Chair"), 2, 2, 0, 0) != null, "Starting chair placed");
        Click("Btn_FREE BUILD");
        Check(bm.SessionStarted && bm.FreeMode, "Started Free Build via menu");
        Check(grid.PlaceFurniture(grid.FindItem("Sofa"), 12, 8, 1, 0, FurnitureFinish.Teal) != null, "Rotated teal sofa placed");
        Click("Icon_Save");
        CheckSavedLayout(grid);
        bm.SelectFurniture(grid.FindItem("Lamp"));
        Click("RestartLayout");
        Click("RestartLayoutPrompt/Btn_Cancel");
        CheckSavedLayout(grid);
        Check(bm.ShowPlacementControls, "Cancel preserves selection");
        Click("RestartLayout");
        Click("RestartLayoutPrompt/Btn_Restore");
        Check(grid.EnumerateFurniture().Single().itemName == "Chair", "Restore returns to session starting chair");
        Check(!bm.ShowPlacementControls, "Restore clears pending selection");
        Click("Btn_Load");
        CheckSavedLayout(grid);
        // Persist an empty autosave. The manual save must survive both restart
        // and a full process boundary, distinct from autosave restoration.
        grid.ClearAll();
        bm.EndSession();
        bm.BeginSession(false);
        Check(grid.EnumerateFurniture().Single().itemName == "Chair", "Fresh story mode starts from scene layout, not free mode edits");
    }

    static void ReadFromPreviousProcess(BuildManager bm)
    {
        Click("Btn_FREE BUILD");
        Check(!bm.grid.EnumerateFurniture().Any(), "Fresh process restored empty free autosave");
        Click("Btn_Load");
        CheckSavedLayout(bm.grid);
        Click("RestartLayout");
        Click("RestartLayoutPrompt/Btn_Restore");
        Check(!bm.grid.EnumerateFurniture().Any(), "Restart uses the opening autosave, even after manual Load");
    }

    static void CheckSavedLayout(GridSystem grid)
    {
        var items = grid.EnumerateFurniture().ToArray();
        Check(items.Length == 2 && items.Any(f => f.itemName == "Chair"), "Chair and sofa present");
        var sofa = items.Single(f => f.itemName == "Sofa");
        Check(sofa.sx == 12 && sofa.sz == 8 && sofa.rot == 1 && sofa.level == 0 && sofa.finish == FurnitureFinish.Teal,
            "Sofa position, rotation, level and finish match");
        Check(grid.ComputeTotalCost() == grid.FindItem("Chair").price + grid.FindItem("Sofa").price,
            "Recalculated budget matches selected furniture");
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Debug.Log("[Interior recovery] " + message);
    }
}
