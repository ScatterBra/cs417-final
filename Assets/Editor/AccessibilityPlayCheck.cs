using System;
using System.Collections;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Runs against the shared scene. Does not start a building session or touch layout save files.
public static class AccessibilityPlayCheck
{
    const string BatchFlag = "UIKEA.AccessibilityCheck.Active";
    static readonly string[] keys = { "UIKEA.Display.HighContrast", "UIKEA.Display.PlainFont", "UIKEA.Display.TextSize" };
    static IEnumerator batchRoutine;
    static double deadline;

    // Standalone: Unity -batchmode -projectPath ... -executeMethod AccessibilityPlayCheck.StartBatch
    public static void StartBatch()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Use the batch editor to run this check.");
        EditorSceneManager.OpenScene(InteriorDecorationSetup.ScenePath);
        SessionState.SetBool(BatchFlag, true);
        Listen();
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Listen()
    {
        if (!SessionState.GetBool(BatchFlag, false)) return;
        deadline = EditorApplication.timeSinceStartup + 120;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Display check timed out");
            if (!EditorApplication.isPlaying || GameObject.Find("Btn_Display") == null) return;
            batchRoutine ??= Run();
            if (!batchRoutine.MoveNext()) Finish(0);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            Finish(1);
        }
    }

    static void Finish(int status)
    {
        (batchRoutine as IDisposable)?.Dispose();
        SessionState.EraseBool(BatchFlag);
        EditorApplication.update -= Tick;
        EditorApplication.Exit(status);
    }

    // A combined PlayMode suite may also yield this routine after GameUI.Start.
    public static IEnumerator Run()
    {
        var existed = keys.Select(PlayerPrefs.HasKey).ToArray();
        var values = keys.Select(key => PlayerPrefs.GetInt(key, 0)).ToArray();
        var gameCanvas = GameObject.Find("GameCanvas").GetComponent<Canvas>();
        bool canvasEnabled = gameCanvas.enabled;
        var menu = gameCanvas.transform.Find("MainMenu").gameObject;
        bool menuOpen = menu.activeSelf;
        var overlay = gameCanvas.transform.Find("DisplaySettings").gameObject;
        var originalOpen = overlay.activeSelf;
        var launcher = GameObject.Find("Btn_Display").GetComponent<Button>();
        var client = UnityEngine.Object.FindAnyObjectByType<ClientBriefPanel>();
        var catalog = UnityEngine.Object.FindAnyObjectByType<InteriorDecorationCatalog>();
        var builder = UnityEngine.Object.FindAnyObjectByType<BuildManager>();
        var tool = builder.tool;
        bool clientVisible = client.Canvas.gameObject.activeSelf;
        bool briefRequested = client.Visible;
        var browser = catalog.transform.Find("FurnitureCatalog");
        bool wasCatalogOpen = browser.gameObject.activeSelf;
        bool wasBrowserOpen = browser.Find("Browser").gameObject.activeSelf;
        string previousCategory = SelectedCategory(browser);
        try
        {
            // The frosted backdrop yields WaitForEndOfFrame, which a batch editor can skip.
            if (Application.isBatchMode) gameCanvas.enabled = true;
            if (!originalOpen) launcher.onClick.Invoke();
            Check(overlay.activeInHierarchy, "Open Display from the normal UI");
            SetValue(overlay, 0, 0);
            SetValue(overlay, 1, 0);
            SetValue(overlay, 2, 0);
            var title = FindText("Concrete Heart");
            var originalFace = title.font;
            float originalSize = title.fontSize;
            client.Canvas.gameObject.SetActive(false);
            SetValue(overlay, 0, 1);
            SetValue(overlay, 1, 1);
            SetValue(overlay, 2, 2);
            var plain = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");

            Check(originalFace != plain && title.font == plain,
                $"Original title font changes to the bundled sans face (before={originalFace}, after={title.font}, expected={plain})");
            Check(Mathf.Abs(title.fontSize - originalSize * 1.2f) < .01f, "120% preset changes the original title size");
            Check(title.fontSharedMaterial.GetFloat(ShaderUtilities.ID_OutlineWidth) > 0, "High contrast applies an outline to type");
            Check(GameUI.HighContrastEnabled, "High contrast toggle is enabled");
            Check(keys.Select(key => PlayerPrefs.GetInt(key)).SequenceEqual(new[] { 1, 1, 2 }), "Chosen options persist");
            CheckButtonBounds(overlay);
            CaptureIfRequested("display-options-120");

            Press(overlay, "Btn_Done");
            Check(!overlay.activeSelf, "Done closes the sheet");
            menu.SetActive(false);
            builder.SetTool(BuildManager.Tool.Furniture);
            catalog.SetVisible(true);
            Press(browser.gameObject, "Btn_Bedroom");
            client.Canvas.gameObject.SetActive(true);
            client.SetVisible(true);
            var until = Time.realtimeSinceStartupAsDouble + .65;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
            var card = browser.Find("Browser/Cards/Item_Bed");
            Check(card != null && card.gameObject.activeInHierarchy, "Filter interaction rebuilds visible furniture cards");
            Check(card.GetComponentsInChildren<TMP_Text>().All(t => t.font == plain), "New card text inherits the selected font");
            Check(client.Canvas.GetComponentsInChildren<TMP_Text>().All(t => t.font == plain), "Reactivated external canvas inherits settings");
            var clientTab = client.Canvas.transform.Find("ClientBriefTab");
            var clientBody = client.Canvas.transform.Find("ClientBriefPanel");
            Check(clientTab.gameObject.activeInHierarchy && !clientBody.gameObject.activeSelf,
                "Client brief collapses so catalog controls remain accessible");
            clientTab.GetComponent<Button>().onClick.Invoke();
            Check(clientBody.gameObject.activeInHierarchy, "Client brief can be reopened during editing");
            CheckClientRows(client);
            CaptureIfRequested("display-client-120");
            clientTab.GetComponent<Button>().onClick.Invoke();
            CheckButtonBounds(browser.gameObject);
            CaptureIfRequested("display-furniture-120");
            var selected = browser.GetComponentsInChildren<Button>().Single(b => b.name == "Btn_Bedroom");
            var originalTint = selected.image.color;
            var effect = selected.image.GetComponent<InteriorAccessibility>();
            Check(effect != null && effect.enabled, "Selected category has a contrast treatment");
            using (var mesh = new VertexHelper())
            {
                mesh.AddVert(Vector3.zero, originalTint, Vector2.zero);
                effect.ModifyMesh(mesh);
                var v = new UIVertex();
                mesh.PopulateUIVertex(ref v, 0);
                Check(!v.color.Equals((Color32)originalTint) && selected.image.color == originalTint,
                    "Contrast changes rendered color while preserving logical selection");
            }

            launcher.onClick.Invoke();
            SetValue(overlay, 0, 0);
            SetValue(overlay, 1, 0);
            SetValue(overlay, 2, 0);
            Check(title.font == originalFace && Mathf.Abs(title.fontSize - originalSize) < .01f,
                "Default settings restore authored font and size");
            Check(!effect.enabled && selected.image.color == originalTint,
                "Disabling contrast restores current selected tint");
            Debug.Log("AccessibilityPlayCheck: PASS");
        }
        finally
        {
            try
            {
                for (int i = 0; i < keys.Length; i++) SetValue(overlay, i, Mathf.Clamp(values[i], 0, i == 2 ? 2 : 1));
                Press(browser.gameObject, previousCategory);
                catalog.SetVisible(wasCatalogOpen);
                browser.Find("Browser").gameObject.SetActive(wasBrowserOpen);
                client.SetVisible(briefRequested);
                client.Canvas.gameObject.SetActive(clientVisible);
                builder.SetTool(tool);
                overlay.SetActive(originalOpen);
                menu.SetActive(menuOpen);
                gameCanvas.enabled = canvasEnabled;
            }
            finally
            {
                for (int i = 0; i < keys.Length; i++)
                {
                    if (existed[i]) PlayerPrefs.SetInt(keys[i], values[i]);
                    else PlayerPrefs.DeleteKey(keys[i]);
                }
                PlayerPrefs.Save();
            }
        }
    }

    // Render the actual desktop camera and live UI to a deterministic game-resolution frame.
    static void CaptureIfRequested(string name)
    {
        if (Environment.GetEnvironmentVariable("UIKEA_DISPLAY_SCREENSHOTS") != "1") return;
        Capture(name);
    }

    internal static void Capture(string name)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            throw new InvalidOperationException("Capturing display evidence requires an active graphics device.");
        var camera = Camera.main;
        var overlays = UnityEngine.Object.FindObjectsByType<Canvas>()
            .Where(c => c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay)
            .Select(c => (canvas: c, cam: c.worldCamera, distance: c.planeDistance, sort: c.sortingOrder)).ToArray();
        var originalTarget = camera.targetTexture;
        var previousActive = RenderTexture.active;
        var target = RenderTexture.GetTemporary(1600, 900, 24, RenderTextureFormat.ARGB32);
        var pixels = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            foreach (var entry in overlays)
            {
                entry.canvas.renderMode = RenderMode.ScreenSpaceCamera;
                entry.canvas.worldCamera = camera;
                entry.canvas.planeDistance = camera.nearClipPlane + .1f;
            }
            Canvas.ForceUpdateCanvases();
            camera.Render();
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
            pixels.Apply();
            Directory.CreateDirectory("Logs");
            File.WriteAllBytes(Path.Combine("Logs", name + ".png"), pixels.EncodeToPNG());
        }
        finally
        {
            foreach (var entry in overlays)
            {
                entry.canvas.planeDistance = entry.distance;
                entry.canvas.worldCamera = entry.cam;
                entry.canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                entry.canvas.sortingOrder = entry.sort;
            }
            camera.targetTexture = originalTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.Destroy(pixels);
        }
    }

    static string SelectedCategory(Transform browser)
    {
        var buttons = browser.GetComponentsInChildren<Button>(true);
        foreach (string name in new[] { "All", "Bedroom", "Living", "Dining", "Kitchen", "Bathroom", "Other" })
        {
            var button = buttons.First(b => b.name == "Btn_" + name);
            if (button.image.color.r > button.image.color.b) return button.name;
        }
        return "Btn_All";
    }

    static TMP_Text FindText(string value) => UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include)
        .First(text => text.text == value);

    static void Press(GameObject panel, string name) => panel.GetComponentsInChildren<Button>(true)
        .First(button => button.name == name).onClick.Invoke();

    static void SetValue(GameObject overlay, int keyIndex, int value)
    {
        string name = new[] { "Btn_High contrast", "Btn_Plain font", "Btn_Text size" }[keyIndex];
        for (int n = 0; n < 3 && PlayerPrefs.GetInt(keys[keyIndex], 0) != value; n++) Press(overlay, name);
    }

    static void CheckClientRows(ClientBriefPanel client)
    {
        Canvas.ForceUpdateCanvases();
        var rows = client.Canvas.GetComponentsInChildren<TMP_Text>()
            .Where(t => t.name == "ClientName" || t.name.StartsWith("Requirement_"));
        foreach (var row in rows)
        {
            row.ForceMeshUpdate();
            var rendered = row.GetRenderedValues(true);
            if (rendered.y > row.rectTransform.rect.height + 2f)
                throw new InvalidOperationException("Client brief row spills into the next row: " + row.text);
        }
    }

    static void CheckButtonBounds(GameObject root)
    {
        Canvas.ForceUpdateCanvases();
        foreach (var button in root.GetComponentsInChildren<Button>())
        {
            foreach (var text in button.GetComponentsInChildren<TMP_Text>())
            {
                if (string.IsNullOrEmpty(text.text) || text.text.Contains("\n")) continue;
                text.ForceMeshUpdate();
                var rendered = text.GetRenderedValues(true);
                var bounds = text.rectTransform.rect.size;
                if (rendered.x > bounds.x + 2f || rendered.y > bounds.y + 2f)
                    throw new InvalidOperationException($"{button.name}: {text.text} exceeds its label bounds ({rendered} vs {bounds})");
            }
        }
    }

    static void Check(bool passed, string description)
    {
        if (!passed) throw new InvalidOperationException(description);
        Debug.Log("PASS display: " + description);
    }
}
