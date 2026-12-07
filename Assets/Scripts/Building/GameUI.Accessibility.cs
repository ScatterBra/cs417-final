using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public partial class GameUI
{
    const string ContrastKey = "UIKEA.Display.HighContrast";
    const string FontKey = "UIKEA.Display.PlainFont";
    const string SizeKey = "UIKEA.Display.TextSize";
    static readonly float[] TextScales = { 1f, 1.1f, 1.2f };
    public static bool HighContrastEnabled => Instance != null && Instance.contrastOn;

    bool contrastOn, plainFont;
    int sizeStep;
    TMP_FontAsset plainFace;
    TMP_Text contrastSetting, fontSetting, sizeSetting;
    RectTransform displayOverlay, displayLauncher;
    Canvas[] displayCanvases;
    ClientBriefPanel clientDisplay;
    Transform catalogBrowser;
    readonly List<Graphic> graphicsInCanvas = new();
    readonly Dictionary<TMP_Text, TextDefaults> originalText = new();
    readonly List<TMP_Text> destroyedLabels = new();
    readonly Dictionary<(Material source, bool darkText), Material> outlinedMaterials = new();
    readonly List<InteriorAccessibility> contrastEffects = new();

    readonly struct TextDefaults
    {
        public readonly TMP_FontAsset font;
        public readonly Material material;
        public readonly float size, min, max;
        public readonly bool autoSize;
        public TextDefaults(TMP_Text text)
        {
            font = text.font;
            material = text.fontSharedMaterial;
            size = text.fontSize;
            min = text.fontSizeMin;
            max = text.fontSizeMax;
            autoSize = text.enableAutoSizing;
        }
    }

    void BuildAccessibility(Transform root)
    {
        contrastOn = PlayerPrefs.GetInt(ContrastKey, 0) != 0;
        plainFont = PlayerPrefs.GetInt(FontKey, 0) != 0;
        sizeStep = Mathf.Clamp(PlayerPrefs.GetInt(SizeKey, 0), 0, TextScales.Length - 1);
        plainFace = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
        if (plainFace == null) plainFace = TMP_Settings.defaultFontAsset;

        var corner = MakeBar(root, Vector2.zero, Vector2.zero, new Vector2(14f, 138f), new Vector2(168f, 50f));
        displayLauncher = corner;
        MakeButton(corner, "Display", Vector2.zero, corner.sizeDelta, () =>
        {
            displayOverlay.SetAsLastSibling();
            displayOverlay.gameObject.SetActive(true);
        });

        displayOverlay = MakePanel(root, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
        displayOverlay.name = "DisplaySettings";
        displayOverlay.anchorMax = Vector2.one;
        displayOverlay.offsetMin = displayOverlay.offsetMax = Vector2.zero;
        displayOverlay.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.70f);
        var sheet = MakePanel(displayOverlay, Vector2.one * .5f, Vector2.one * .5f, Vector2.zero, new Vector2(440f, 350f));
        sheet.GetComponent<Image>().color = new Color(.09f, .11f, .13f, 1f);
        MakeLabel(sheet, "Display settings", 31, new Vector2(0, 135), new Vector2(408, 48)).raycastTarget = false;
        contrastSetting = DisplaySettingButton(sheet, "High contrast", 69f, () =>
        {
            contrastOn = !contrastOn;
            SaveDisplaySettings();
        });
        fontSetting = DisplaySettingButton(sheet, "Plain font", 7f, () =>
        {
            plainFont = !plainFont;
            SaveDisplaySettings();
        });
        sizeSetting = DisplaySettingButton(sheet, "Text size", -55f, () =>
        {
            sizeStep = (sizeStep + 1) % TextScales.Length;
            SaveDisplaySettings();
        });
        MakeButton(sheet, "Done", new Vector2(0f, -128f), new Vector2(155f, 50f), () => displayOverlay.gameObject.SetActive(false));
        displayOverlay.gameObject.SetActive(false);
        RefreshSettingLabels();
        // Includes the client brief canvas, which is created in Awake, and our nested HUD canvas.
        displayCanvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include);
        clientDisplay = FindAnyObjectByType<ClientBriefPanel>(FindObjectsInactive.Include);
        if (furnitureCatalog != null) catalogBrowser = furnitureCatalog.transform.Find("FurnitureCatalog/Browser");
        if (DisplayAdjusted) ApplyDisplaySettings();
        StartCoroutine(WatchNewGraphics());
    }

    bool DisplayAdjusted => contrastOn || plainFont || sizeStep != 0;

    public static bool InteriorModalOpen => FinishInspectionKit.IsOpen || InteriorPanelOpen;

    public static bool InteriorPanelOpen => StudioOpen || InteriorSamples.IsOpen ||
        (Instance != null && ((Instance.displayOverlay != null && Instance.displayOverlay.gameObject.activeSelf) ||
                              (Instance.resetDialog != null && Instance.resetDialog.gameObject.activeSelf)));

    void LateUpdate()
    {
        if (displayLauncher != null)
        {
            var position = new Vector2(14f, MenuOpen ? 18f : 138f);
            if (displayLauncher.anchoredPosition != position) displayLauncher.anchoredPosition = position;
        }
        if (clientDisplay != null && displayOverlay != null)
            clientDisplay.SetEditingOverlay(catalogBrowser != null && catalogBrowser.gameObject.activeInHierarchy,
                InteriorModalOpen || MenuOpen);
    }

    TMP_Text DisplaySettingButton(Transform parent, string name, float y, UnityAction action)
    {
        var button = MakeButton(parent, name, new Vector2(0, y), new Vector2(382, 52), action);
        return button.GetComponentInChildren<TMP_Text>();
    }

    void RefreshSettingLabels()
    {
        contrastSetting.text = "High contrast: " + (contrastOn ? "On" : "Off");
        fontSetting.text = "Plain font: " + (plainFont ? "On" : "Off");
        sizeSetting.text = $"Text size: {Mathf.RoundToInt(TextScales[sizeStep] * 100f)}%";
    }

    void SaveDisplaySettings()
    {
        RefreshSettingLabels();
        PlayerPrefs.SetInt(ContrastKey, contrastOn ? 1 : 0);
        PlayerPrefs.SetInt(FontKey, plainFont ? 1 : 0);
        PlayerPrefs.SetInt(SizeKey, sizeStep);
        PlayerPrefs.Save();
        ApplyDisplaySettings();
    }

    void ApplyDisplaySettings()
    {
        if (bm != null) bm.SetPreviewContrast(contrastOn);
        foreach (var entry in originalText)
            if (entry.Key != null) StyleText(entry.Key, entry.Value);

        for (int i = contrastEffects.Count - 1; i >= 0; i--)
        {
            var effect = contrastEffects[i];
            if (effect == null) contrastEffects.RemoveAt(i);
            else effect.enabled = contrastOn;
        }

        if (DisplayAdjusted) DiscoverGraphics();
        else originalText.Clear();
        if (clientDisplay != null) clientDisplay.FitTextRows(TextScales[sizeStep]);
    }

    // Runtime furniture cards and client brief rows are replaced when their contents change.
    // Scan only UI subtrees, including panels whose Canvas or Graphic is currently disabled.
    System.Collections.IEnumerator WatchNewGraphics()
    {
        var delay = new WaitForSecondsRealtime(.25f);
        while (true)
        {
            yield return delay;
            if (DisplayAdjusted) DiscoverGraphics();
        }
    }

    void DiscoverGraphics()
    {
        if (displayCanvases == null) return;
        bool newClientText = false;
        foreach (var canvas in displayCanvases)
        {
            if (canvas == null) continue;
            if (canvas.rootCanvas != canvas) continue;
            canvas.GetComponentsInChildren(true, graphicsInCanvas);
            for (int i = 0; i < graphicsInCanvas.Count; i++)
            {
                var graphic = graphicsInCanvas[i];
                if (graphic is TMP_Text text && !originalText.ContainsKey(text))
                {
                    var defaults = new TextDefaults(text);
                    originalText.Add(text, defaults);
                    StyleText(text, defaults);
                    if (clientDisplay != null && text.transform.IsChildOf(clientDisplay.transform)) newClientText = true;
                }
                else if (contrastOn && (graphic is Image || graphic is RawImage)
                    && !graphic.TryGetComponent<InteriorAccessibility>(out _))
                {
                    contrastEffects.Add(graphic.gameObject.AddComponent<InteriorAccessibility>());
                }
            }
        }
        graphicsInCanvas.Clear();
        if (newClientText) clientDisplay.FitTextRows(TextScales[sizeStep]);
        // Release references to discarded pages. The common case has no allocations.
        destroyedLabels.Clear();
        foreach (var entry in originalText)
            if (entry.Key == null) destroyedLabels.Add(entry.Key);
        foreach (var label in destroyedLabels) originalText.Remove(label);
        for (int i = contrastEffects.Count - 1; i >= 0; i--)
            if (contrastEffects[i] == null) contrastEffects.RemoveAt(i);
    }

    void StyleText(TMP_Text label, TextDefaults defaults)
    {
        var face = plainFont && plainFace != null ? plainFace : defaults.font;
        if (face != null && face != label.font) label.font = face;
        var material = face != defaults.font && face != null ? face.material : defaults.material;
        if (material != null)
        {
            if (contrastOn) material = GetOutline(material, label.color.grayscale < .33f);
            if (label.fontSharedMaterial != material) label.fontSharedMaterial = material;
        }
        float scale = TextScales[sizeStep];
        bool fitButton = scale > 1f && !defaults.autoSize
            && label.textWrappingMode == TextWrappingModes.NoWrap
            && label.GetComponentInParent<Button>() != null;
        label.enableAutoSizing = defaults.autoSize || fitButton;
        label.fontSize = defaults.size * scale;
        label.fontSizeMin = fitButton ? defaults.size : defaults.min * scale;
        label.fontSizeMax = fitButton ? defaults.size * scale : defaults.max * scale;
    }

    Material GetOutline(Material source, bool darkText)
    {
        if (!source.HasProperty(ShaderUtilities.ID_OutlineWidth)) return source;
        if (outlinedMaterials.TryGetValue((source, darkText), out var result)) return result;
        result = new Material(source);
        result.EnableKeyword("OUTLINE_ON");
        result.SetColor(ShaderUtilities.ID_OutlineColor, darkText ? Color.white : Color.black);
        result.SetFloat(ShaderUtilities.ID_OutlineWidth, .08f);
        if (result.HasProperty(ShaderUtilities.ID_FaceDilate)) result.SetFloat(ShaderUtilities.ID_FaceDilate, .16f);
        outlinedMaterials.Add((source, darkText), result);
        return result;
    }

    void OnDestroy()
    {
        foreach (var material in outlinedMaterials.Values) Destroy(material);
    }
}
