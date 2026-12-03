using System;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Invoke in Unity batch mode with -executeMethod InteriorWorkshopValidation.Run (without -quit).
// The scenario starts from a fresh profile and keeps its autosave in a unique temporary folder.
public static class InteriorWorkshopValidation
{
    const string RunKey = "UIKEA.InteriorWorkshop.Validation";
    static int step;
    static double deadline;
    static BuildManager builder;
    static InteriorWorkshop studio;
    static FurniturePiece chair, table, spareChair;
    static string folder;

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Use Unity batch mode.");
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        SessionState.SetBool(RunKey, true);
        Watch();
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Watch()
    {
        if (!SessionState.GetBool(RunKey, false)) return;
        step = 0;
        deadline = EditorApplication.timeSinceStartup + 100;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Workshop step " + step);
            if (!EditorApplication.isPlaying || Time.frameCount < 3) return;
            switch (step)
            {
                case 0:
                    studio = InteriorWorkshop.Instance;
                    builder = UnityEngine.Object.FindAnyObjectByType<BuildManager>();
                    Check(studio != null && builder != null && !builder.SessionStarted, "shared scene starts at menu");
                    var input = UnityEngine.Object.FindObjectsByType<UnityEngine.EventSystems.EventSystem>().Where(s => s.isActiveAndEnabled).ToArray();
                    Check(input.Length == 1 && input[0].currentInputModule != null, "shared scene has one active event system with a working input module");
                    folder = Path.Combine(Path.GetTempPath(), "uikea-workshop-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(folder);
                    builder.saveSlot = Path.Combine(folder, "building_free");
                    builder.grid.ClearAll();
                    Click("Btn_FREE BUILD");
                    break;
                case 1:
                    if (!GameObject.Find("StudioWorkshop/Btn_Furniture lessons")) return;
                    Click("StudioWorkshop/Btn_Furniture lessons");
                    ClickWorkshopAction("Start workshop");
                    GameUI.Instance.ToggleCatalog(true);
                    Check(GameObject.Find("Quick_Chair") && GameObject.Find("Quick_Lamp") && !GameObject.Find("Btn_All"), "controller shortcut opens several items with full browser collapsed");
                    Tip("quick-open");
                    Click("Btn_Browse");
                    Check(GameObject.Find("Btn_All"), "Browse expands full inventory");
                    GameUI.Instance.ToggleCatalog(true);
                    Check(!GameObject.Find("Btn_Browse"), "controller shortcut hides entire modal");
                    OpenBrowser();
                    Tip("catalog");
                    Check(GameObject.Find("Btn_Move") == null, "move control starts hidden");
                    Check(FindCatalogItem("Chair"), "chair can be found in the expanded catalog");
                    Click("Item_Chair/Btn_Pin");
                    Tip("quick");
                    Click("Quick_Chair");
                    Tip("preview");
                    chair = ConfirmNew("Chair", 4, 4);
                    Tip("confirm");
                    Check(!studio.MoveUnlocked, "placement reveals before unlocking");
                    OpenBrowser();
                    ClickWorkshopAction("Try Move");
                    Check(studio.MoveUnlocked && !studio.FinishUnlocked && GameObject.Find("Btn_Move") != null, "Move becomes available on acceptance");

                    CaptureIfRequested("workshop-move-unlocked");
                    spareChair = Place("Chair", 16, 8);
                    int cost = builder.grid.ComputeTotalCost();
                    OpenBrowser();
                    Click("Btn_Move");
                    Tip("move");
                    Tap(chair.transform.position);
                    Tap(spareChair.transform.position);
                    builder.RotatePlacement();
                    builder.ConfirmPlacement();
                    Check(builder.FurniturePlacementHint.Contains("Overlap"), "occupied destination reports why the move failed");
                    builder.CancelPlacement();
                    Check(chair.sx == 4 && chair.sz == 4 && chair.rot == 0, "reject/rotate/cancel preserves original transform");

                    OpenBrowser();
                    Click("Btn_Move");
                    Tap(chair.transform.position);
                    Tap(CellCenter(builder.grid.FindItem("Chair"), 6, 4));
                    builder.ConfirmPlacement();
                    Check(chair.sx == 6 && chair.sz == 4 && builder.grid.EnumerateFurniture().Count() == 2 && builder.grid.ComputeTotalCost() == cost, "confirmed move reuses instance without charging twice");
                    table = Place("Table", 12, 4);
                    break;
                case 2:
                    if (!WorkshopAction("Try a finish")) return;
                    Check(!studio.FinishUnlocked, "finish controls withheld until introduction");
                    ClickWorkshopAction("Try a finish");
                    Check(studio.FinishUnlocked && !studio.PremiumUnlocked, "finishes enabled");
                    FinishPiece(chair, FurnitureFinish.Amber);
                    Tip("finish");
                    FinishPiece(table, FurnitureFinish.Teal);
                    Check(spareChair.finish == FurnitureFinish.Original, "another instance of the same asset keeps its original finish");
                    break;
                case 3:
                    // Exercise the layout poll across frames with a mismatched finish.
                    if (Time.realtimeSinceStartupAsDouble - decisionAt < .8) return;
                    Check(!studio.PremiumUnlocked && !WorkshopAction("Open lamp access"), "different finishes do not unlock premium");
                    FinishPiece(table, FurnitureFinish.Amber);
                    break;
                case 4:
                    if (!WorkshopAction("Open lamp access")) return;
                    OpenBrowser();
                    Click("Btn_Living");
                    Check(!studio.PremiumUnlocked && !FindCatalogItem("ArcLamp"), "premium item hidden before reveal acceptance");
                    ClickWorkshopAction("Open lamp access");
                    Check(studio.PremiumUnlocked && FindCatalogItem("ArcLamp"), "premium item added to catalog only after acceptance");
                    Place("ArcLamp", 24, 4);
                    Place("Sofa", 28, 4);
                    Check(spareChair.finish == FurnitureFinish.Original, "other chair remains original after finish matching");
                    Place("Bed", 4, 20);
                    Place("Lamp", 12, 20);
                    break;
                case 5:
                    if (!GameObject.Find("Studio trophy - Reading corner")) return;
                    Check(GameObject.Find("Studio trophy - Bedside light") != null && GameObject.Find("Studio trophy - Table for two") != null, "all three distinct layout trophies spawned");
                    Check(CardHas("Studio complete"), "final premium practice completed");
                    CaptureIfRequested("workshop-complete");
                    builder.EndSession();
                    builder.BeginSession(false);
                    break;
                case 6:
                    if (studio.PremiumUnlocked || GameObject.Find("Studio trophy - Reading corner")) return;
                    Check(!studio.MoveUnlocked && !studio.FinishUnlocked, "story mode has separate workshop progress");
                    builder.EndSession();
                    builder.BeginSession(true);
                    break;
                case 7:
                    if (!studio.PremiumUnlocked || !GameObject.Find("Studio trophy - Reading corner")) return;
                    Check(studio.MoveUnlocked && studio.FinishUnlocked, "free workshop progress restored");
                    var chairs = builder.grid.EnumerateFurniture().Where(piece => piece.itemName == "Chair").ToArray();
                    Check(chairs.Length == 2 && chairs.Single(p => p.sx == 6).finish == FurnitureFinish.Amber && chairs.Single(p => p.sx == 16).finish == FurnitureFinish.Original, "saved layout keeps independent finishes and moved location");
                    Finish(true);
                    return;
            }
            decisionAt = Time.realtimeSinceStartupAsDouble;
            step++;
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            Finish(false);
        }
    }

    static double decisionAt;

    static void CaptureIfRequested(string name)
    {
        if (Environment.GetEnvironmentVariable("UIKEA_WORKSHOP_CAPTURE") != "1") return;
        var canvas = GameObject.Find("GameCanvas").GetComponent<Canvas>();
        bool enabled = canvas.enabled;
        try
        {
            // A headless editor can leave the menu backdrop waiting for end of frame with its HUD disabled.
            canvas.enabled = true;
            AccessibilityPlayCheck.Capture(name);
        }
        finally { canvas.enabled = enabled; }
    }

    static void OpenBrowser()
    {
        if (GameObject.Find("Btn_All")) return;
        if (GameObject.Find("Btn_Browse")) Click("Btn_Browse");
        else GameUI.Instance.ToggleCatalog();
        Check(GameObject.Find("Btn_All") != null, "expanded catalog available");
    }

    static void Tip(string id)
    {
        var tip = GameObject.Find("DecorationTip_" + id);
        Check(tip && !string.IsNullOrWhiteSpace(tip.GetComponentInChildren<TMP_Text>().text), "visible first-use guidance: " + id);
    }

    // The UI callback and shared input handlers are real. Only the hardware ray hit is substituted.
    static void Tap(Vector3 point)
    {
        var handler = typeof(BuildManager).GetMethod("UpdateFurniturePointer", BindingFlags.NonPublic | BindingFlags.Instance);
        if (handler == null) throw new MissingMethodException("BuildManager.UpdateFurniturePointer");
        handler.Invoke(builder, new object[] { point, true });
    }

    static Vector3 CellCenter(FurnitureItem item, int x, int z)
    {
        return builder.grid.transform.TransformPoint(new Vector3(x * builder.grid.SubCell + item.size.x * .5f, 0, z * builder.grid.SubCell + item.size.z * .5f));
    }

    static FurniturePiece ConfirmNew(string name, int sx, int sz)
    {
        var item = builder.grid.FindItem(name);
        int count = builder.grid.EnumerateFurniture().Count();
        Tap(CellCenter(item, sx, sz));
        builder.ConfirmPlacement();
        var piece = builder.grid.EnumerateFurniture().Single(p => p.itemName == name && p.sx == sx && p.sz == sz);
        Check(builder.grid.EnumerateFurniture().Count() == count + 1, "confirmed placement: " + name);
        Check(UnityEngine.Object.FindObjectsByType<StudioFeedback>(FindObjectsSortMode.None).Any(fx => fx.GetComponent<AudioSource>().spatialBlend == 1f && fx.GetComponent<ParticleSystem>() && fx.GetComponentInChildren<MeshRenderer>()), "placement emits positional audio, particle burst and motion marker");
        return piece;
    }

    static FurniturePiece Place(string name, int sx, int sz)
    {
        OpenBrowser();
        var item = builder.grid.FindItem(name);
        Click("Btn_" + item.CatalogCategory);
        Check(FindCatalogItem(name), name + " found in its category");
        Click("Select_" + name);
        return ConfirmNew(name, sx, sz);
    }

    static bool FindCatalogItem(string name)
    {
        var previous = GameObject.Find("Btn_Prev").GetComponent<Button>();
        var next = GameObject.Find("Btn_Next").GetComponent<Button>();
        while (previous.interactable) previous.onClick.Invoke();
        while (GameObject.Find("Select_" + name) == null)
        {
            if (!next.interactable) return false;
            next.onClick.Invoke();
        }
        return true;
    }

    static void FinishPiece(FurniturePiece piece, FurnitureFinish target)
    {
        OpenBrowser();
        Click("Btn_" + target);
        Tap(piece.transform.position);
        Check(piece.finish == target, "instance finish changed through catalog: " + target);
    }

    static bool CardHas(string text)
    {
        var card = GameObject.Find("StudioLesson");
        return card != null && card.GetComponentsInChildren<TMP_Text>().Any(label => label.text == text);
    }

    static bool WorkshopAction(string label) => CardHas(label);

    static void ClickWorkshopAction(string label)
    {
        Check(WorkshopAction(label), "lesson offers " + label);
        GameObject.Find("StudioLesson").GetComponentInChildren<Button>().onClick.Invoke();
    }

    static void Click(string path) => GameObject.Find(path).GetComponent<Button>().onClick.Invoke();

    static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException("Workshop validation failed: " + description);
        Debug.Log("[Workshop test] " + description);
    }

    static void Finish(bool success)
    {
        EditorApplication.update -= Tick;
        SessionState.EraseBool(RunKey);
        if (builder != null && builder.SessionStarted && !string.IsNullOrEmpty(folder)) builder.EndSession();
        if (folder != null)
        {
            foreach (var slot in new[] { "building_free", "building_story" })
                PlayerPrefs.DeleteKey("UIKEA.Workshop.v1." + Path.Combine(folder, slot));
            PlayerPrefs.Save();
            foreach (var name in new[] { "autosave_free.json", "autosave_story.json" })
            {
                var path = Path.Combine(folder, name);
                if (File.Exists(path)) File.Delete(path);
            }
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        if (success) Debug.Log("WORKSHOP PASS");
        EditorApplication.Exit(success ? 0 : 1);
    }
}
