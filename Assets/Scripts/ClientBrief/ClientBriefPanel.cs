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
    [Tooltip("Corner the panel hangs from (1,1 = top-right). GameUI moves it under its Brief button.")]
    public Vector2 panelAnchor = new Vector2(1, 1);
    public Vector2 panelOffset = new Vector2(-24, -24);
    [Tooltip("Hidden until opened (GameUI's Brief button toggles it).")]
    public bool startHidden = true;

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
    int clientIndex;
    bool built;
    bool visible;

    // A brief supplied from outside (the story-mode job from MissionManager);
    // while set it replaces the built-in client list.
    string externalName;
    List<string> externalRequirements;
    bool HasExternal => externalRequirements != null;

    public Canvas Canvas { get; private set; }
    public bool Visible => visible;
    public int ClientCount => 1 + moreClients.Count;
    public int ClientIndex => clientIndex;
    public string CurrentClientName => HasExternal ? externalName
        : clientIndex == 0 ? clientName : moreClients[clientIndex - 1].name;
    public List<string> CurrentRequirements => HasExternal ? externalRequirements
        : clientIndex == 0 ? requirements : moreClients[clientIndex - 1].requirements;
    public int MetCount { get { int n = 0; foreach (var m in met) if (m) n++; return n; } }
    public int TotalCount => CurrentRequirements.Count;

    void Awake() => Build();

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

        EnsureEventSystem();
        visible = !startHidden;
        BuildPanel();
    }

    public void SetVisible(bool v)
    {
        visible = v;
        if (panel != null) panel.gameObject.SetActive(v);
    }

    public void ToggleVisible() => SetVisible(!visible);

    /// <summary>Move the panel (e.g. under the button that opens it).</summary>
    public void SetPlacement(Vector2 anchor, Vector2 offset)
    {
        panelAnchor = anchor;
        panelOffset = offset;
        if (panel != null)
        {
            panel.anchorMin = panel.anchorMax = panel.pivot = anchor;
            panel.anchoredPosition = offset;
        }
    }

    /// <summary>Show an outside brief (e.g. the current story job) in this panel.
    /// Rebuilds only when the content changed, so ticks survive re-opening.</summary>
    public void ShowExternalBrief(string title, List<string> reqs)
    {
        bool same = HasExternal && externalName == title && externalRequirements.Count == reqs.Count;
        if (same) for (int i = 0; i < reqs.Count && same; i++) same = externalRequirements[i] == reqs[i];
        if (same) return;
        externalName = title;
        externalRequirements = new List<string>(reqs);
        if (built) BuildPanel();
    }

    /// <summary>Back to the built-in client list.</summary>
    public void ClearExternalBrief()
    {
        if (!HasExternal) return;
        externalName = null;
        externalRequirements = null;
        if (built) BuildPanel();
    }

    /// <summary>Switches to the next client brief and resets its checklist.</summary>
    public void NextClient()
    {
        if (HasExternal) return; // a story job can't be skipped from here
        ShowClient((clientIndex + 1) % ClientCount);
    }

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

        // Panel (top-right corner by default; GameUI re-places it under its Brief button)
        panel = NewUI("ClientBriefPanel", Canvas.transform);
        panel.anchorMin = panel.anchorMax = panel.pivot = panelAnchor;
        panel.anchoredPosition = panelOffset;
        panel.sizeDelta = panelSize;
        panel.gameObject.AddComponent<Image>().color = PanelColor;

        float y = -18;
        string tagText = HasExternal ? "UIKEA / CLIENT BRIEF  CURRENT JOB"
                                     : $"UIKEA / CLIENT BRIEF  {clientIndex + 1}/{ClientCount}";
        var tag = NewText("Tag", panel, tagText, 15, TextColor * 0.8f, ref y, 22);
        tag.fontStyle = FontStyles.UpperCase;
        NewText("ClientName", panel, CurrentClientName, 28, TitleColor, ref y, 44).fontStyle = FontStyles.Bold;

        // "Next Client" button in the header (top-right of the panel); story jobs
        // advance through the mission flow instead
        var nextBtn = NewUI("NextClientButton", panel);
        nextBtn.gameObject.SetActive(!HasExternal);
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
        panel.gameObject.SetActive(visible);

        Refresh();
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
        if (kb == null || !visible) return; // 1-9 are build-tool shortcuts while the brief is closed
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
