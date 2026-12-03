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
public partial class ClientBriefPanel : MonoBehaviour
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
    readonly List<string> rowPoints = new List<string>(); // "15/15" per row, empty = not scored

    [Tooltip("Tallest the requirement list gets before it scrolls (about 5 rows).")]
    public float maxListHeight = 165f;
    TextMeshProUGUI counterLabel;
    RectTransform barFill;
    RectTransform panel;
    TextMeshProUGUI tagLabel, titleLabel;
    RectTransform nextClientButton;
    RectTransform briefTab;
    TMP_Text briefTabLabel;
    bool editingOverlay, briefExpanded, overlayBlocked;
    float currentTextScale = 1f;
    RectTransform viewport, content, submitButton;
    TMP_Text scrollHint;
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

        visible = !startHidden;
        BuildCompactTab();
        BuildPanel();
    }

    void BuildCompactTab()
    {
        briefTab = NewUI("ClientBriefTab", Canvas.transform);
        briefTab.anchorMin = briefTab.anchorMax = briefTab.pivot = panelAnchor;
        briefTab.anchoredPosition = panelOffset;
        briefTab.sizeDelta = new Vector2(150f, 38f);
        briefTab.gameObject.AddComponent<Image>().color = PanelColor;
        briefTab.gameObject.AddComponent<Button>().onClick.AddListener(() =>
        {
            briefExpanded = !briefExpanded;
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

    public void SetEditingOverlay(bool editing, bool blocked)
    {
        if (editing == editingOverlay && blocked == overlayBlocked) return;
        if (editing != editingOverlay) briefExpanded = false;
        editingOverlay = editing;
        overlayBlocked = blocked;
        ShowBriefPanel();
    }

    void ShowBriefPanel()
    {
        if (panel == null || briefTab == null) return;
        bool show = visible && !overlayBlocked;
        bool showTab = show && editingOverlay;
        briefTab.gameObject.SetActive(showTab);
        briefTabLabel.text = briefExpanded ? "Hide brief" : "Client brief";
        panel.anchoredPosition = panelOffset + (showTab ? Vector2.down * 42f : Vector2.zero);
        panel.gameObject.SetActive(show && (!editingOverlay || briefExpanded));
    }

    public void SetVisible(bool value)
    {
        bool opening = value && !visible;
        visible = value;
        briefExpanded = value && editingOverlay;
        ShowBriefPanel();
        if (opening && panel != null && panel.gameObject.activeSelf && isActiveAndEnabled) StartCoroutine(PopIn(panel));
    }

    public void ToggleVisible() => SetVisible(!visible);

    public void SetPlacement(Vector2 anchor, Vector2 offset)
    {
        panelAnchor = anchor;
        panelOffset = offset;
        if (panel == null) return;
        panel.anchorMin = panel.anchorMax = panel.pivot = anchor;
        briefTab.anchorMin = briefTab.anchorMax = briefTab.pivot = anchor;
        briefTab.anchoredPosition = offset;
        FitTextRows(currentTextScale);
        ShowBriefPanel();
    }

    /// <summary>Show an outside brief (e.g. the current story job) in this panel.
    /// Its ticks come from automatic evaluation (SetRequirementMet), not clicks;
    /// <paramref name="notes"/> are unscored wishes listed under the checklist.
    /// Rebuilds only when the content changed.</summary>
    public void ShowExternalBrief(string title, List<string> reqs, List<string> notes = null)
    {
        notes ??= new List<string>();
        bool same = HasExternal && externalName == title && externalRequirements.Count == reqs.Count
                    && externalNotes.Count == notes.Count;
        if (same) for (int i = 0; i < reqs.Count && same; i++) same = externalRequirements[i] == reqs[i];
        if (same) for (int i = 0; i < notes.Count && same; i++) same = externalNotes[i] == notes[i];
        if (same) return;
        if (externalName != title) { verdictText = null; verdictPassed = canAdvance = false; } // a new job: no verdict yet
        externalName = title;
        externalRequirements = new List<string>(reqs);
        externalNotes = new List<string>(notes);
        if (built) BuildPanel();
    }

    /// <summary>Back to the built-in client list.</summary>
    public void ClearExternalBrief()
    {
        if (!HasExternal) return;
        externalName = null;
        externalRequirements = null;
        externalNotes = new List<string>();
        if (built) BuildPanel();
    }

    List<string> externalNotes = new List<string>();

    // ---- job footer (outside briefs only): live score, Submit, verdict, Next Level ----

    /// <summary>Called by the panel's Submit / Next Level buttons (wired by GameUI).</summary>
    public System.Action onSubmit, onNextLevel;

    int scoreNow, scoreMax;
    string verdictText;
    bool verdictPassed, canAdvance;
    TextMeshProUGUI scoreLabel, verdictLabel;
    GameObject nextLevelButton;

    static readonly Color FailColor = new Color(0.95f, 0.55f, 0.50f);

    /// <summary>Live score from the evaluation, shown under the checklist.</summary>
    public void SetScore(int score, int max)
    {
        scoreNow = score;
        scoreMax = max;
        if (scoreLabel != null && jobBrief == null) scoreLabel.text = $"Score: {score} / {max}";
    }

    /// <summary>Result of the last Submit: the client's words, pass/fail, and
    /// whether a Next Level button should appear.</summary>
    public void SetVerdict(string text, bool passed, bool nextAvailable)
    {
        verdictText = text;
        verdictPassed = passed;
        canAdvance = passed && nextAvailable;
        if (jobBrief != null && built) { BuildPanel(); return; } // the commission view sizes itself around the verdict
        ApplyVerdict();
        FitTextRows(currentTextScale);
    }

    void ApplyVerdict()
    {
        if (verdictLabel != null)
        {
            verdictLabel.text = string.IsNullOrEmpty(verdictText) ? ""
                : (verdictPassed ? "PASSED  " : "NOT YET  ") + "“" + verdictText + "”";
            verdictLabel.color = verdictPassed ? MetColor : FailColor;
        }
        if (nextLevelButton != null) nextLevelButton.SetActive(canAdvance);
    }

    RectTransform FooterButton(string name, string text, float rightInset, float y, float width, Color color, System.Action onClick)
    {
        var b = NewUI(name, panel);
        b.anchorMin = b.anchorMax = b.pivot = new Vector2(1, 1);
        b.anchoredPosition = new Vector2(-rightInset, y);
        b.sizeDelta = new Vector2(width, 34);
        b.gameObject.AddComponent<Image>().color = color;
        b.gameObject.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
        float by = 0;
        var label = NewText("Label", b, text, 17, TitleColor, ref by, 34);
        label.rectTransform.offsetMin = new Vector2(0, -34);
        label.rectTransform.offsetMax = Vector2.zero;
        label.alignment = TextAlignmentOptions.Center;
        label.fontStyle = FontStyles.Bold;
        label.raycastTarget = false;
        return b;
    }

    /// <summary>Switches to the next client brief and resets its checklist.</summary>
    public void NextClient()
    {
        if (HasExternal || jobBrief != null) return; // a story job can't be skipped from here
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
            panel.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(panel.gameObject);
            else DestroyImmediate(panel.gameObject);
        }
        if (jobBrief != null) { BuildCommissionPanel(); return; } // structured job (see .Commission.cs)

        // Panel (top-right corner by default; GameUI re-places it under its Brief button)
        panel = NewUI("ClientBriefPanel", Canvas.transform);
        panel.anchorMin = panel.anchorMax = panel.pivot = panelAnchor;
        panel.anchoredPosition = panelOffset;
        panel.sizeDelta = panelSize;
        panel.gameObject.AddComponent<Image>().color = PanelColor;

        float y = -18;
        string tagText = HasExternal ? "UIKEA / CLIENT BRIEF  CURRENT JOB"
                                     : $"UIKEA / CLIENT BRIEF  {clientIndex + 1}/{ClientCount}";
        tagLabel = NewText("Tag", panel, tagText, 15, TextColor * 0.8f, ref y, 22);
        tagLabel.fontStyle = FontStyles.UpperCase;
        titleLabel = NewText("ClientName", panel, CurrentClientName, 28, TitleColor, ref y, 44);
        titleLabel.fontStyle = FontStyles.Bold;

        // "Next Client" button in the header (top-right of the panel); story jobs
        // advance through the mission flow instead
        var nextBtn = NewUI("NextClientButton", panel);
        nextClientButton = nextBtn;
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

        // Requirement rows (and an outside brief's wishes) sit in a scroll list of
        // bounded height, so a long brief never pushes the panel off screen.
        viewport = NewUI("RequirementList", panel);
        viewport.anchorMin = new Vector2(0, 1); viewport.anchorMax = new Vector2(1, 1); viewport.pivot = new Vector2(0.5f, 1);
        viewport.gameObject.AddComponent<RectMask2D>();
        viewport.gameObject.AddComponent<Image>().color = Color.clear; // drag target for scrolling
        content = NewUI("Content", viewport);
        content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1); content.pivot = new Vector2(0.5f, 1);
        content.offsetMin = content.offsetMax = Vector2.zero;

        float ly = 0;
        met.Clear(); rowLabels.Clear(); rowPoints.Clear();
        var reqs = CurrentRequirements;
        for (int i = 0; i < reqs.Count; i++)
        {
            met.Add(false);
            rowPoints.Add("");
            int index = i;
            var label = NewText("Requirement_" + (i + 1), content, "", 20, TextColor, ref ly, 32);
            var btn = label.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => ToggleRequirement(index));
            rowLabels.Add(label);
        }
        // unscored wishes of an outside brief, under the scored rows
        if (HasExternal && externalNotes.Count > 0)
        {
            ly -= 8;
            foreach (var note in externalNotes)
            {
                var n = NewText("Wish", content, "Wish: " + note, 17, TextColor * 0.85f, ref ly, 26);
                n.fontStyle = FontStyles.Italic;
                n.raycastTarget = false;
            }
        }

        var scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.content = content;
        scroll.viewport = viewport;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 28;
        counterLabel = NewText("RequirementsCounter", panel, "", 20, TitleColor, ref y, 30);
        counterLabel.fontStyle = FontStyles.Bold;
        scrollHint = NewText("ScrollHint", panel, "Scroll for more", 15, TextColor * 0.7f, ref y, 30);
        scrollHint.alignment = TextAlignmentOptions.MidlineRight;
        scrollHint.raycastTarget = false;

        var barBg = NewUI("ProgressBar", panel);
        barBg.anchorMin = new Vector2(0, 1); barBg.anchorMax = new Vector2(1, 1); barBg.pivot = new Vector2(0, 1);
        barBg.offsetMin = new Vector2(20, y - 12); barBg.offsetMax = new Vector2(-20, y);
        barBg.gameObject.AddComponent<Image>().color = BarBgColor;
        barFill = NewUI("Fill", barBg);
        barFill.anchorMin = Vector2.zero; barFill.anchorMax = new Vector2(0, 1);
        barFill.offsetMin = barFill.offsetMax = Vector2.zero;
        barFill.gameObject.AddComponent<Image>().color = MetColor;
        y -= 12;

        // job footer: live score on the left, Submit (+ Next Level) on the right,
        // the client's verdict after a Submit underneath
        scoreLabel = null; verdictLabel = null; nextLevelButton = null; submitButton = null;
        if (HasExternal)
        {
            y -= 14;
            float rowY = y;
            scoreLabel = NewText("Score", panel, "", 22, TitleColor, ref y, 34);
            scoreLabel.fontStyle = FontStyles.Bold;
            scoreLabel.raycastTarget = false;
            submitButton = FooterButton("SubmitButton", "Submit", 20, rowY, 110, new Color(0.30f, 0.55f, 0.42f, 0.95f), () => onSubmit?.Invoke());
            nextLevelButton = FooterButton("NextLevelButton", "Next Level", 140, rowY, 130, ButtonColor * 2f,
                () => onNextLevel?.Invoke()).gameObject;
            y -= 6;
            verdictLabel = NewText("Verdict", panel, "", 17, MetColor, ref y, 44);
            verdictLabel.fontStyle = FontStyles.Italic;
            verdictLabel.alignment = TextAlignmentOptions.TopLeft;
            verdictLabel.raycastTarget = false;
            SetScore(scoreNow, scoreMax);
            ApplyVerdict();
        }

        panel.sizeDelta = new Vector2(panelSize.x, Mathf.Max(panelSize.y, -y + 24));
        panel.gameObject.SetActive(visible);

        Refresh();
        FitTextRows(currentTextScale);
        ShowBriefPanel();
    }

    // Header controls share the first row; the following rows reserve their actual wrapped
    // height. This also accommodates longer client names and independently authored briefs.
    public void FitTextRows(float textScale)
    {
        currentTextScale = textScale;
        if (panel == null || barFill == null || viewport == null) return;
        // The adjacent catalog needs its top controls clear even at the largest preset.
        float width = panelSize.x * Mathf.Lerp(1f, textScale, .4f);
        float y = -10f;
        nextClientButton.sizeDelta = new Vector2(120, 28) * textScale;
        float headerRight = HasExternal ? 20f : 22f + nextClientButton.sizeDelta.x;
        float bodyWidth = width - 40f;
        FitRow(tagLabel, headerRight, width - 20f - headerRight, nextClientButton.sizeDelta.y, ref y);
        y -= 3f;
        FitRow(titleLabel, 20f, bodyWidth, 34f, ref y);
        float listY = 0;
        foreach (Transform child in content)
        {
            var row = child.GetComponent<TMP_Text>();
            if (row != null) FitRow(row, 20f, bodyWidth, 28f, ref listY);
        }
        float viewHeight = Mathf.Min(-listY, maxListHeight);
        content.sizeDelta = new Vector2(0, -listY);
        viewport.offsetMin = new Vector2(0, y - viewHeight);
        viewport.offsetMax = new Vector2(0, y);
        y -= viewHeight + 5f;
        bool scrolls = -listY > viewHeight + 1f;
        scrollHint.gameObject.SetActive(scrolls);
        if (scrolls)
        {
            float hintY = y;
            FitRow(scrollHint, 20f, bodyWidth, 28f, ref hintY);
        }
        float hintSpace = scrolls ? 132f : 0;
        FitRow(counterLabel, 20f + hintSpace, bodyWidth - hintSpace, 28f, ref y);
        var bar = (RectTransform)barFill.parent;
        bar.offsetMin = new Vector2(20, y - 12);
        bar.offsetMax = new Vector2(-20, y);
        y -= 12;
        if (HasExternal && scoreLabel != null)
        {
            y -= 10f;
            submitButton.anchoredPosition = new Vector2(-20, y);
            var next = (RectTransform)nextLevelButton.transform;
            next.anchoredPosition = new Vector2(-140, y);
            FitRow(scoreLabel, 280f, width - 300f, 36f, ref y);
            y -= 6f;
            FitRow(verdictLabel, 20f, bodyWidth, 24f, ref y);
        }
        panel.sizeDelta = new Vector2(width, Mathf.Max(panelSize.y, -y + 18f));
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
        if (HasExternal || jobBrief != null) return; // an outside brief is ticked by evaluation, not by hand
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

    /// <summary>Points a requirement earned, shown at the right end of its row
    /// (e.g. "15/15"), so the score can be read line by line.</summary>
    public void SetRequirementPoints(int index, int points, int maxPoints, string progress = null)
    {
        if (index < 0 || index >= rowPoints.Count) return;
        rowPoints[index] = progress ?? (points + "/" + maxPoints);
        Refresh();
    }

    void Refresh()
    {
        if (jobBrief != null) return; // the commission view is rebuilt from its result
        var reqs = CurrentRequirements;
        for (int i = 0; i < rowLabels.Count; i++)
        {
            string pts = i < rowPoints.Count && rowPoints[i].Length > 0
                ? "<pos=86%><color=" + (met[i] ? "#8CD9B3" : "#E8908A") + ">" + rowPoints[i] + "</color>" : "";
            rowLabels[i].text = (met[i] ? "<color=#8CD9B3>[x]</color> " : "[  ] ") + reqs[i] + pts;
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
        if (kb == null || panel == null || !panel.gameObject.activeInHierarchy) return; // 1-9 are build-tool shortcuts while the brief is closed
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
