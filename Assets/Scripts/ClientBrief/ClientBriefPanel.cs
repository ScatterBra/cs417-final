using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

/// <summary>A client and the list of requirements their house must meet.</summary>
[System.Serializable]
public class ClientBriefData
{
    public string name;
    public List<string> requirements = new List<string>();
}

/// <summary>
/// Client Briefs &amp; Evaluation (owner: Li Ziyang, xiaotuzi7877).
/// Shows the current client's name, a checklist of requirements,
/// and a "Requirements Met: X / Y" counter with a progress bar.
/// Requirements can be toggled by clicking them or pressing 1..9 (placeholder until
/// RoomAnalyzer-driven automatic evaluation is integrated via SetRequirementMet).
/// "Next Client" (button or N key) cycles through the available client briefs.
/// </summary>
public class ClientBriefPanel : MonoBehaviour
{
    [Header("Client Brief (first client)")]
    public string clientName = "Grandma's New Home";
    public List<string> requirements = new List<string>
    {
        "At least 1 bedroom",
        "At least 1 bathroom",
        "No stairs in the house",
    };

    [Header("More clients (cycled with Next Client / N key)")]
    public List<ClientBriefData> moreClients = new List<ClientBriefData>
    {
        new ClientBriefData
        {
            name = "The Cat-Loving Illustrator",
            requirements = new List<string>
            {
                "A study with a window",
                "At least 1 bedroom",
                "Kitchen next to the dining room",
                "A sunny spot for the cat",
            },
        },
    };

    [Header("Layout")]
    public RenderMode renderMode = RenderMode.ScreenSpaceOverlay;
    public Vector2 panelSize = new Vector2(420, 240);

    static readonly Color PanelColor = new Color(0.13f, 0.18f, 0.23f, 0.92f);
    static readonly Color TitleColor = new Color(0.98f, 0.89f, 0.72f);
    static readonly Color TextColor = new Color(0.86f, 0.89f, 0.92f);
    static readonly Color MetColor = new Color(0.55f, 0.85f, 0.70f);
    static readonly Color BarBgColor = new Color(1f, 1f, 1f, 0.12f);
    static readonly Color ButtonColor = new Color(1f, 1f, 1f, 0.10f);

    readonly List<bool> met = new List<bool>();
    readonly List<TextMeshProUGUI> rowLabels = new List<TextMeshProUGUI>();
    TextMeshProUGUI counterLabel;
    RectTransform barFill;
    RectTransform panel;
    TextMeshProUGUI tagLabel, titleLabel;
    RectTransform nextClientButton;
    RectTransform briefTab;
    TMP_Text briefTabLabel;
    bool editingOverlay, briefExpanded, inSession, normallyCollapsed;
    int clientIndex;
    bool built;

    public Canvas Canvas { get; private set; }
    public int ClientCount => 1 + moreClients.Count;
    public int ClientIndex => clientIndex;
    public string CurrentClientName => clientIndex == 0 ? clientName : moreClients[clientIndex - 1].name;
    public List<string> CurrentRequirements => clientIndex == 0 ? requirements : moreClients[clientIndex - 1].requirements;
    public int MetCount { get { int n = 0; foreach (var m in met) if (m) n++; return n; } }
    public int TotalCount => CurrentRequirements.Count;

    void Awake() => Build();

    // XR interactors finish registering their shared input module when the scene loads.
    // Supply a desktop fallback after that registration, before the first input update.
    void Start() => EnsureEventSystem();

    /// <summary>Creates the Canvas UI under this object (idempotent).</summary>
    public void Build()
    {
        if (built) return;
        built = true;

        var canvasGo = new GameObject("ClientBriefCanvas", typeof(RectTransform));
        canvasGo.transform.SetParent(transform, false);
        Canvas = canvasGo.AddComponent<Canvas>();
        Canvas.renderMode = renderMode;
        Canvas.sortingOrder = 50;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        canvasGo.AddComponent<GraphicRaycaster>();

        BuildCompactTab();
        BuildPanel();
    }

    void BuildCompactTab()
    {
        briefTab = NewUI("ClientBriefTab", Canvas.transform);
        briefTab.anchorMin = briefTab.anchorMax = briefTab.pivot = Vector2.one;
        briefTab.anchoredPosition = new Vector2(-22f, -12f);
        briefTab.sizeDelta = new Vector2(150f, 38f);
        briefTab.gameObject.AddComponent<Image>().color = PanelColor;
        briefTab.gameObject.AddComponent<Button>().onClick.AddListener(() =>
        {
            if (editingOverlay) briefExpanded = !briefExpanded;
            else normallyCollapsed = !normallyCollapsed;
            ShowBriefPanel();
        });
        float y = 0f;
        briefTabLabel = NewText("Label", briefTab, "Client brief", 18f, Color.white, ref y, 38f);
        briefTabLabel.rectTransform.offsetMin = new Vector2(0f, -38f);
        briefTabLabel.rectTransform.offsetMax = Vector2.zero;
        briefTabLabel.alignment = TextAlignmentOptions.Center;
        briefTabLabel.raycastTarget = false;
        briefTab.gameObject.SetActive(false);
    }

    public void SetEditingOverlay(bool editing, bool playing)
    {
        if ((editing == editingOverlay && playing == inSession) || panel == null || briefTab == null) return;
        if (editing != editingOverlay) briefExpanded = false;
        editingOverlay = editing;
        inSession = playing;
        ShowBriefPanel();
    }

    void ShowBriefPanel()
    {
        bool tabVisible = editingOverlay || inSession;
        bool showFull = editingOverlay ? briefExpanded : !inSession || !normallyCollapsed;
        briefTab.gameObject.SetActive(tabVisible);
        briefTabLabel.text = showFull ? "Hide brief" : "Client brief";
        panel.anchoredPosition = new Vector2(-24f, tabVisible ? -54f : -24f);
        panel.gameObject.SetActive(showFull);
    }

    /// <summary>Switches to the next client brief and resets its checklist.</summary>
    public void NextClient() => ShowClient((clientIndex + 1) % ClientCount);

    public void ShowClient(int index)
    {
        if (index < 0 || index >= ClientCount) return;
        clientIndex = index;
        if (built) BuildPanel();
    }

    void BuildPanel()
    {
        if (panel != null)
        {
            if (Application.isPlaying) Destroy(panel.gameObject);
            else DestroyImmediate(panel.gameObject);
        }

        // Panel (top-right corner, clear of the main menu)
        panel = NewUI("ClientBriefPanel", Canvas.transform);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(1, 1);
        panel.anchoredPosition = new Vector2(-24, -24);
        panel.sizeDelta = panelSize;
        panel.gameObject.AddComponent<Image>().color = PanelColor;

        float y = -18;
        var tag = NewText("Tag", panel, $"UIKEA / CLIENT BRIEF  {clientIndex + 1}/{ClientCount}", 15, TextColor * 0.8f, ref y, 22);
        tagLabel = tag;
        tag.fontStyle = FontStyles.UpperCase;
        titleLabel = NewText("ClientName", panel, CurrentClientName, 28, TitleColor, ref y, 44);
        titleLabel.fontStyle = FontStyles.Bold;

        // "Next Client" button in the header (top-right of the panel)
        var nextBtn = NewUI("NextClientButton", panel);
        nextClientButton = nextBtn;
        nextBtn.anchorMin = nextBtn.anchorMax = nextBtn.pivot = new Vector2(1, 1);
        nextBtn.anchoredPosition = new Vector2(-14, -14);
        nextBtn.sizeDelta = new Vector2(120, 28);
        nextBtn.gameObject.AddComponent<Image>().color = ButtonColor;
        nextBtn.gameObject.AddComponent<Button>().onClick.AddListener(NextClient);
        float by = 0;
        var nextLabel = NewText("Label", nextBtn, "Next Client (N)", 14, TitleColor, ref by, 28);
        nextLabel.rectTransform.offsetMin = new Vector2(0, -28);
        nextLabel.rectTransform.offsetMax = Vector2.zero;
        nextLabel.alignment = TextAlignmentOptions.Center;
        nextLabel.raycastTarget = false;

        met.Clear(); rowLabels.Clear();
        var reqs = CurrentRequirements;
        for (int i = 0; i < reqs.Count; i++)
        {
            met.Add(false);
            int index = i;
            var label = NewText("Requirement_" + (i + 1), panel, "", 20, TextColor, ref y, 32);
            var btn = label.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => ToggleRequirement(index));
            rowLabels.Add(label);
        }

        y -= 6;
        counterLabel = NewText("RequirementsCounter", panel, "", 20, TitleColor, ref y, 30);
        counterLabel.fontStyle = FontStyles.Bold;

        var barBg = NewUI("ProgressBar", panel);
        barBg.anchorMin = new Vector2(0, 1); barBg.anchorMax = new Vector2(1, 1); barBg.pivot = new Vector2(0, 1);
        barBg.offsetMin = new Vector2(20, y - 12); barBg.offsetMax = new Vector2(-20, y);
        barBg.gameObject.AddComponent<Image>().color = BarBgColor;
        barFill = NewUI("Fill", barBg);
        barFill.anchorMin = Vector2.zero; barFill.anchorMax = new Vector2(0, 1);
        barFill.offsetMin = barFill.offsetMax = Vector2.zero;
        barFill.gameObject.AddComponent<Image>().color = MetColor;

        panel.sizeDelta = new Vector2(panelSize.x, Mathf.Max(panelSize.y, -y + 24));

        Refresh();
        FitTextRows(1f);
        ShowBriefPanel();
    }

    // Header controls share the first row; the following rows reserve their actual wrapped
    // height. This also accommodates longer client names and independently authored briefs.
    public void FitTextRows(float textScale)
    {
        if (panel == null || barFill == null) return;
        // The adjacent catalog needs its top controls clear even at the largest preset.
        float width = panelSize.x * Mathf.Lerp(1f, textScale, .4f);
        float y = -10f;
        nextClientButton.sizeDelta = new Vector2(120, 28) * textScale;
        float headerRight = 22f + nextClientButton.sizeDelta.x;
        float bodyWidth = width - 40f;
        FitRow(tagLabel, headerRight, width - 20f - headerRight, nextClientButton.sizeDelta.y, ref y);
        y -= 3f;
        FitRow(titleLabel, 20f, bodyWidth, 34f, ref y);
        foreach (var label in rowLabels) FitRow(label, 20f, bodyWidth, 26f, ref y);
        y -= 3f;
        FitRow(counterLabel, 20f, bodyWidth, 26f, ref y);
        var bar = (RectTransform)barFill.parent;
        bar.offsetMin = new Vector2(20, y - 12);
        bar.offsetMax = new Vector2(-20, y);
        panel.sizeDelta = new Vector2(width, Mathf.Max(panelSize.y, -y + 21f));
    }

    static void FitRow(TMP_Text text, float rightPadding, float width, float minHeight, ref float y)
    {
        float height = Mathf.Max(minHeight, Mathf.Ceil(text.GetPreferredValues(text.text, Mathf.Max(1f, width), Mathf.Infinity).y) + 3f);
        var rect = text.rectTransform;
        rect.offsetMin = new Vector2(20f, y - height);
        rect.offsetMax = new Vector2(-rightPadding, y);
        y -= height;
    }

    public void ToggleRequirement(int index)
    {
        if (index < 0 || index >= met.Count) return;
        SetRequirementMet(index, !met[index]);
    }

    /// <summary>Hook for automatic evaluation (e.g. RoomAnalyzer results).</summary>
    public void SetRequirementMet(int index, bool value)
    {
        if (index < 0 || index >= met.Count) return;
        met[index] = value;
        Refresh();
    }

    void Refresh()
    {
        var reqs = CurrentRequirements;
        for (int i = 0; i < rowLabels.Count; i++)
        {
            rowLabels[i].text = (met[i] ? "<color=#8CD9B3>[x]</color> " : "[  ] ") + reqs[i];
            rowLabels[i].color = met[i] ? MetColor : TextColor;
        }
        counterLabel.text = $"Requirements Met: {MetCount} / {TotalCount}";
        float t = TotalCount == 0 ? 0 : (float)MetCount / TotalCount;
        barFill.anchorMax = new Vector2(t, 1);
    }

    void Update()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return;
        for (int i = 0; i < Mathf.Min(9, met.Count); i++)
            if (kb[Key.Digit1 + i].wasPressedThisFrame) ToggleRequirement(i);
        if (kb.nKey.wasPressedThisFrame) NextClient();
#endif
    }

    static void EnsureEventSystem()
    {
        if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;
        var es = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
        es.AddComponent<InputSystemUIInputModule>();
#else
        es.AddComponent<StandaloneInputModule>();
#endif
    }

    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static TextMeshProUGUI NewText(string name, RectTransform parent, string text, float size, Color color, ref float y, float height)
    {
        var rt = NewUI(name, parent);
        rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(0, 1);
        rt.offsetMin = new Vector2(20, y - height); rt.offsetMax = new Vector2(-20, y);
        y -= height;
        var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
        tmp.text = text; tmp.fontSize = size; tmp.color = color;
        tmp.alignment = TextAlignmentOptions.MidlineLeft;
        tmp.raycastTarget = true;
        return tmp;
    }
}
