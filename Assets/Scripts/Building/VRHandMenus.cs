using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// Headset layout for the build UI. The head-locked HUD keeps only the numbers (budget,
/// supplies, progress) and the floor switcher; the desktop chrome is regrouped:
/// <list type="bullet">
/// <item><b>Wrist menu</b> (left menu button): Save / Load / Undo / Reset / Menu, Display
/// and the Furniture lessons, on a small panel above the left controller. Press with the right ray.</item>
/// <item><b>Client brief</b> (left stick click): opens and closes in the middle of the view.</item>
/// <item><b>Clear view</b>: from picking a piece of furniture until it is placed, the floating
/// panels (brief, Undo history, lesson card, wrist menu) step aside; then they come back.</item>
/// <item><b>Tool palette</b> (right stick click): the toolbar with its style and variant
/// rows and the furniture catalog, floating low in front of the player. Move with the
/// right stick, <b>A</b> picks, <b>B</b> closes (the ray and trigger work on it too).</item>
/// </list>
/// The camera buttons (rotate, bird's-eye, walk, zoom) and the Rotate / Confirm / Cancel
/// placement buttons are hidden: the controllers do all of that.
/// The existing GameUI buttons are moved, not copied, so every rule behind them (tutorial
/// locks, style rows, catalog) keeps working exactly as on desktop.
/// </summary>
public class VRHandMenus : MonoBehaviour
{
    public static VRHandMenus Instance { get; private set; }
    public static bool PaletteOpen { get; private set; }
    public static bool WristOpen { get; private set; }
    /// <summary>Last frame the palette handled input (VRModeManager leaves A / B / stick alone).</summary>
    public static int PaletteInputFrame { get; private set; } = -1;

    [Tooltip("Width of the tool palette's 1600-unit canvas, in player metres (the toolbar is ~70% of it).")]
    public float paletteWidth = 0.9f;
    public float paletteDistance = 0.6f;
    public float paletteDrop = 0.28f;
    public float paletteTilt = 28f;
    [Tooltip("Width of the wrist menu, in player metres.")]
    public float wristWidth = 0.26f;
    public float wristAbove = 0.11f;

    const float WristUnits = 680f;
    static readonly Color HighlightColor = new Color(0.95f, 0.72f, 0.29f, 1f);

    VRModeManager vr;
    BuildManager bm;
    Transform rig, head, leftHand;
    RectTransform hud, paletteRt, wristRt;
    Canvas hudCanvas, palette, wrist;
    readonly List<RectTransform> paletteRows = new List<RectTransform>();
    readonly RectTransform[] frame = new RectTransform[4];

    InputAction stick, stickClick, btnA, btnB, menuBtn, briefClick;
    Button current;
    bool latched, closeCheckPending;
    int panelsBeforePick;
    float repeatAt;
    readonly List<Button> buttons = new List<Button>();

    public void Init(VRModeManager manager, Transform rigRoot, Camera headCam, RectTransform hudRoot, Transform leftController)
    {
        Instance = this;
        vr = manager;
        rig = rigRoot;
        head = headCam.transform;
        hud = hudRoot;
        hudCanvas = hud.GetComponent<Canvas>();
        leftHand = leftController;

        stick = new InputAction(type: InputActionType.Value, binding: "<XRController>{RightHand}/{Primary2DAxis}", expectedControlType: "Vector2");
        stickClick = new InputAction(type: InputActionType.Button, binding: "<XRController>{RightHand}/{Primary2DAxisClick}");
        btnA = new InputAction(type: InputActionType.Button, binding: "<XRController>{RightHand}/{PrimaryButton}");
        btnB = new InputAction(type: InputActionType.Button, binding: "<XRController>{RightHand}/{SecondaryButton}");
        menuBtn = new InputAction(type: InputActionType.Button, binding: "<XRController>{LeftHand}/{MenuButton}");
        briefClick = new InputAction(type: InputActionType.Button, binding: "<XRController>{LeftHand}/{Primary2DAxisClick}");
        foreach (var a in new[] { stick, stickClick, btnA, btnB, menuBtn, briefClick }) a.Enable();

        var ui = GameUI.Instance;
        if (ui == null) return;
        ui.GetVRChrome(out var file, out var view, out var place, out var display);
        Hide(view);   // rotate / bird's-eye / view / walk / zoom: the controllers do this
        Hide(place);  // rotate / confirm / cancel: A, trigger and grip do this
        var briefTab = FindDeep(hud, "ClientBriefTab");
        if (briefTab != null) Hide((RectTransform)briefTab); // the brief opens with a left stick click

        CentrePanels(ui);
        BuildPalette(headCam);
        BuildWrist(headCam, file, display);
        SetPalette(false);
        SetWrist(false);
    }

    void OnDestroy()
    {
        foreach (var a in new[] { stick, stickClick, btnA, btnB, menuBtn, briefClick }) a?.Dispose();
        PaletteOpen = WristOpen = false;
        if (Instance == this) Instance = null;
    }

    /// <summary>Open the palette if it is closed.</summary>
    public void ShowPalette()
    {
        if (palette != null && !PaletteOpen) SetPalette(true);
    }

    public void ClosePalette()
    {
        if (palette != null && PaletteOpen) SetPalette(false);
    }

    [Tooltip("Undo history and client brief: how much bigger than the rest of the HUD.")]
    public float panelGrow = 1.3f;
    [Tooltip("Undo history and client brief: how much nearer the eyes than the HUD, in metres.")]
    public float panelCloser = 0.12f;

    /// <summary>On the head-locked HUD the desktop corners sit at the edge of sight, so the
    /// Undo history (from the wrist) and the client brief (left stick click) open in the middle,
    /// larger and a little in front of the rest of the HUD.</summary>
    void CentrePanels(GameUI ui)
    {
        var mid = new Vector2(0.5f, 0.5f);
        float metresPerUnit = Mathf.Max(hud.localScale.x, 1e-6f); // HUD units -> metres (head-locked scale)
        float towardEyes = -panelCloser / metresPerUnit;          // the HUD faces the eyes along -z

        var history = ui.HistoryPanel;
        if (history != null)
        {
            history.anchorMin = history.anchorMax = history.pivot = mid;
            history.anchoredPosition3D = new Vector3(0f, 0f, towardEyes);
            history.localScale = Vector3.one * panelGrow;
        }
        var brief = FindFirstObjectByType<ClientBriefPanel>();
        if (brief != null)
        {
            brief.SetPlacement(mid, Vector2.zero);
            // scale its whole canvas layer: the panel's own pop-in animation resets the panel's scale
            if (brief.Canvas != null)
            {
                var layer = (RectTransform)brief.Canvas.transform;
                layer.localScale = Vector3.one * panelGrow;
                layer.anchoredPosition3D = new Vector3(layer.anchoredPosition.x, layer.anchoredPosition.y, towardEyes);
            }
        }
    }

    static void Hide(RectTransform rt)
    {
        if (rt == null) return;
        // not "??": in the Editor a missing component is a fake-null object that ?? doesn't catch
        var g = rt.GetComponent<CanvasGroup>();
        if (g == null) g = rt.gameObject.AddComponent<CanvasGroup>();
        g.alpha = 0f;
        g.blocksRaycasts = false;
        g.interactable = false;
    }

    static Transform FindDeep(Transform t, string name)
    {
        foreach (Transform c in t)
        {
            if (c.name == name) return c;
            var r = FindDeep(c, name);
            if (r != null) return r;
        }
        return null;
    }

    Canvas WorldCanvas(string name, Transform parent, Camera cam, Vector2 size, Vector2 pivot, int order)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(TrackedDeviceGraphicRaycaster));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.sizeDelta = size;
        rt.pivot = pivot;
        var c = go.GetComponent<Canvas>();
        c.renderMode = RenderMode.WorldSpace;
        c.worldCamera = cam;
        c.sortingOrder = order;
        return c;
    }

    // ---------------------------------------------------------------- tool palette

    void BuildPalette(Camera cam)
    {
        palette = WorldCanvas("VR Tool Palette", rig, cam, new Vector2(1600f, 900f), new Vector2(0.5f, 0f), 20);
        paletteRt = (RectTransform)palette.transform;

        // toolbar + the style / variant rows above it are the HUD children anchored bottom-centre;
        // the furniture catalog is a full-size layer of its own
        var bottom = new Vector2(0.5f, 0f);
        foreach (Transform child in hud)
            if (child is RectTransform c && c.anchorMin == bottom && c.anchorMax == bottom) paletteRows.Add(c);
        var catalog = FindFirstObjectByType<InteriorDecorationCatalog>();
        if (catalog != null && catalog.transform.parent == hud) paletteRows.Add((RectTransform)catalog.transform);
        foreach (var row in paletteRows) row.SetParent(paletteRt, false);

        for (int i = 0; i < 4; i++)
        {
            var bar = new GameObject("Selection", typeof(RectTransform), typeof(Image));
            frame[i] = (RectTransform)bar.transform;
            frame[i].SetParent(paletteRt, false);
            frame[i].pivot = new Vector2(0.5f, 0.5f);
            var img = bar.GetComponent<Image>();
            img.color = HighlightColor;
            img.raycastTarget = false;
        }
    }

    void SetPalette(bool open)
    {
        PaletteOpen = open;
        palette.enabled = open;
        if (!open) { closeCheckPending = false; return; } // closed from elsewhere: nothing left to decide
        // opening the build tools ends View mode (entered with the right grip)
        if (bm == null) bm = FindFirstObjectByType<BuildManager>();
        if (bm != null && bm.OverviewOn) bm.ToggleOverviewMode();
        // straight ahead and low, like a tray held in front of you; it stays where it opened
        Vector3 headLocal = rig.InverseTransformPoint(head.position);
        Vector3 fwd = rig.InverseTransformDirection(head.forward);
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        Quaternion yaw = Quaternion.LookRotation(fwd.normalized, Vector3.up);
        paletteRt.localPosition = headLocal + yaw * Vector3.forward * paletteDistance + Vector3.down * paletteDrop;
        paletteRt.localRotation = yaw * Quaternion.Euler(paletteTilt, 0f, 0f);
        paletteRt.localScale = Vector3.one * (paletteWidth / 1600f);
        current = null;
        vr.RaiseFromMenus(VRModeManager.ControllerAction.PaletteOpen);
    }

    void CollectButtons()
    {
        buttons.Clear();
        foreach (var b in paletteRt.GetComponentsInChildren<Button>(false))
            if (b.IsActive() && b.IsInteractable()) buttons.Add(b);
    }

    Rect LocalRect(RectTransform rt)
    {
        var c = new Vector3[4];
        rt.GetWorldCorners(c);
        Vector2 a = paletteRt.InverseTransformPoint(c[0]), b = paletteRt.InverseTransformPoint(c[2]);
        return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }

    /// <summary>Pick the button nearest to <paramref name="from"/> in the stick direction
    /// (distance plus a penalty for being off-axis).</summary>
    Button Neighbour(Vector2 from, Vector2 dir)
    {
        Button best = null;
        float bestScore = float.MaxValue;
        foreach (var b in buttons)
        {
            if (b == current) continue;
            Vector2 d = LocalRect((RectTransform)b.transform).center - from;
            float along = Vector2.Dot(d, dir);
            if (along <= 1f) continue;
            float across = Mathf.Abs(d.x * dir.y - d.y * dir.x);
            float score = along + across * 2.5f;
            if (score < bestScore) { bestScore = score; best = b; }
        }
        return best;
    }

    Button Nearest(Vector2 to)
    {
        Button best = null;
        float bestD = float.MaxValue;
        foreach (var b in buttons)
        {
            float d = (LocalRect((RectTransform)b.transform).center - to).sqrMagnitude;
            if (d < bestD) { bestD = d; best = b; }
        }
        return best;
    }

    int ActivePanels()
    {
        int n = 0;
        foreach (var row in paletteRows) if (row != null && row.gameObject.activeInHierarchy) n++;
        return n;
    }

    void UpdatePalette()
    {
        CollectButtons();
        if (current == null || !buttons.Contains(current))
            current = Nearest(current != null ? LocalRect((RectTransform)current.transform).center : new Vector2(0f, 65f)); // toolbar row

        Vector2 s = stick.ReadValue<Vector2>();
        if (s.magnitude < 0.3f) latched = false;
        else if (s.magnitude > 0.65f && (!latched || Time.unscaledTime >= repeatAt) && current != null)
        {
            Vector2 dir = Mathf.Abs(s.x) >= Mathf.Abs(s.y) ? new Vector2(Mathf.Sign(s.x), 0f) : new Vector2(0f, Mathf.Sign(s.y));
            var next = Neighbour(LocalRect((RectTransform)current.transform).center, dir);
            if (next != null) current = next;
            repeatAt = Time.unscaledTime + (latched ? 0.18f : 0.4f); // hold to keep moving
            latched = true;
        }

        if (btnA.WasPressedThisFrame() && current != null)
        {
            panelsBeforePick = ActivePanels();
            current.onClick.Invoke();
            vr.RaiseFromMenus(VRModeManager.ControllerAction.PalettePick);
            closeCheckPending = true; // decide next frame, once GameUI has opened any rows
        }
        else if (closeCheckPending)
        {
            closeCheckPending = false;
            // a pick that opened a style / variant row or the catalog keeps the palette up;
            // a final choice closes it so the view is clear for building
            if (ActivePanels() <= panelsBeforePick) SetPalette(false);
        }
        if (PaletteOpen && btnB.WasPressedThisFrame()) SetPalette(false);
    }

    void DrawHighlight()
    {
        bool show = PaletteOpen && current != null;
        for (int i = 0; i < 4; i++) frame[i].gameObject.SetActive(show);
        if (!show) return;
        Rect r = LocalRect((RectTransform)current.transform);
        const float pad = 7f, w = 5f;
        float x0 = r.xMin - pad, x1 = r.xMax + pad, y0 = r.yMin - pad, y1 = r.yMax + pad;
        Place(frame[0], new Vector2((x0 + x1) / 2f, y1), new Vector2(x1 - x0 + w, w));
        Place(frame[1], new Vector2((x0 + x1) / 2f, y0), new Vector2(x1 - x0 + w, w));
        Place(frame[2], new Vector2(x0, (y0 + y1) / 2f), new Vector2(w, y1 - y0 + w));
        Place(frame[3], new Vector2(x1, (y0 + y1) / 2f), new Vector2(w, y1 - y0 + w));
        foreach (var f in frame) f.SetAsLastSibling();
    }

    /// <summary>Local coords from LocalRect are relative to the palette pivot, which is
    /// exactly what localPosition uses.</summary>
    static void Place(RectTransform rt, Vector2 localCentre, Vector2 size)
    {
        rt.sizeDelta = size;
        rt.localPosition = localCentre;
    }

    // ---------------------------------------------------------------- wrist menu

    void BuildWrist(Camera cam, RectTransform file, RectTransform display)
    {
        wrist = WorldCanvas("VR Wrist Menu", rig, cam, new Vector2(WristUnits, 170f), new Vector2(0.5f, 0.5f), 30);
        wristRt = (RectTransform)wrist.transform;
        var bg = wrist.gameObject.AddComponent<Image>();
        bg.color = new Color(0.08f, 0.10f, 0.12f, 0.92f);
        bg.raycastTarget = true; // the ray stops on the panel, never builds through it
        if (file != null)
        {
            file.SetParent(wristRt, false);
            file.anchorMin = file.anchorMax = file.pivot = new Vector2(0.5f, 0.5f);
            file.anchoredPosition = new Vector2(0f, 34f);
            TextOnlyButtons(file);
            DropBriefButton(file);
        }
        if (display != null)
        {
            display.SetParent(wristRt, false);
            display.anchorMin = display.anchorMax = display.pivot = new Vector2(0.5f, 0.5f);
            display.anchoredPosition = new Vector2(-110f, -46f);
        }
        // Furniture lessons (InteriorWorkshop): its tab joins the wrist beside Display;
        // its lesson card opens in the middle of the view like the brief.
        lessonsTab = hud.Find("FurnitureLessons/StudioWorkshop") as RectTransform;
        if (lessonsTab != null)
        {
            lessonsTab.SetParent(wristRt, false);
            lessonsTab.anchorMin = lessonsTab.anchorMax = lessonsTab.pivot = new Vector2(0.5f, 0.5f);
            lessonsTab.anchoredPosition = new Vector2(105f, -46f);
            lessonsButton = lessonsTab.GetComponentInChildren<Button>(true);
        }
        var card = hud.Find("FurnitureLessons/StudioLesson") as RectTransform;
        lessonCard = card;
        if (card != null)
        {
            float metresPerUnit = Mathf.Max(hud.localScale.x, 1e-6f);
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
            card.anchoredPosition3D = new Vector3(0f, 0f, -panelCloser / metresPerUnit);
            card.localScale = Vector3.one * panelGrow;
        }
    }

    RectTransform lessonsTab, lessonCard;
    Button lessonsButton;

    /// <summary>The brief has its own button now (left stick click): take it off the wrist
    /// row and spread the other five evenly across the panel.</summary>
    static void DropBriefButton(RectTransform row)
    {
        var brief = row.Find("Icon_Brief");
        if (brief != null) brief.gameObject.SetActive(false);
        var rest = new List<RectTransform>();
        foreach (Transform c in row)
            if (c.gameObject.activeSelf && c.GetComponent<Button>() != null) rest.Add((RectTransform)c);
        rest.Sort((a, b) => a.anchoredPosition.x.CompareTo(b.anchoredPosition.x));
        const float step = 112f; // 96-unit buttons with a 16-unit gap
        for (int i = 0; i < rest.Count; i++)
            rest[i].anchoredPosition = new Vector2((i - (rest.Count - 1) * 0.5f) * step, rest[i].anchoredPosition.y);
    }

    /// <summary>The lessons open once furniture does (the tutorial unlocks it part-way).</summary>
    void UpdateLessonsTab(GameUI ui)
    {
        if (lessonsButton == null) return;
        bool open = !ui.IsToolLocked(BuildManager.Tool.Furniture);
        if (lessonsButton.interactable == open) return;
        lessonsButton.interactable = open;
        foreach (var label in lessonsButton.GetComponentsInChildren<TMPro.TMP_Text>(true)) label.alpha = open ? 1f : 0.35f;
    }

    /// <summary>Wrist row as plain text buttons of one size: the icon buttons (Save, Brief,
    /// Menu) lose their picture and get their name written on them, and the borderless
    /// text buttons (Load, Undo, Reset) get the same dark fill, so the row reads evenly
    /// on a small panel.</summary>
    static void TextOnlyButtons(RectTransform row)
    {
        var ui = GameUI.Instance;
        var size = new Vector2(96f, 56f);
        foreach (var b in row.GetComponentsInChildren<Button>(true))
        {
            var rt = (RectTransform)b.transform;
            var img = b.GetComponent<Image>();
            rt.sizeDelta = size;
            if (b.name.StartsWith("Icon_"))
            {
                img.sprite = null;
                img.preserveAspect = false;
                var label = ui.MakeLabel(rt, b.name.Substring("Icon_".Length), 24, Vector2.zero, size);
                label.raycastTarget = false;
                label.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            }
            img.color = GameUI.ButtonColor;
            foreach (var text in b.GetComponentsInChildren<TMPro.TMP_Text>(true))
                text.rectTransform.sizeDelta = size;
        }
    }

    void SetWrist(bool open)
    {
        WristOpen = open;
        wrist.enabled = open;
        if (open) vr.RaiseFromMenus(VRModeManager.ControllerAction.WristMenu);
    }

    void PlaceWrist()
    {
        if (leftHand == null) return;
        float s = rig.lossyScale.x;
        wristRt.position = leftHand.position + Vector3.up * (wristAbove * s);
        Vector3 toPanel = wristRt.position - head.position;
        if (toPanel.sqrMagnitude > 1e-8f) wristRt.rotation = Quaternion.LookRotation(toPanel, Vector3.up);
        wristRt.localScale = Vector3.one * (wristWidth / WristUnits); // local to the rig: already scaled
    }

    // ---------------------------------------------------------------- client brief

    /// <summary>Left stick click: open or close the brief. If it is only tucked away for a
    /// piece of furniture in hand, the click brings it back instead of closing it.</summary>
    void UpdateBriefButton(GameUI ui)
    {
        if (!briefClick.WasPressedThisFrame()) return;
        var group = BriefGroup(ui);
        if (group != null && Untuck(group)) return;
        ui.ToggleBrief();
    }

    CanvasGroup BriefGroup(GameUI ui)
    {
        var c = ui.BriefCanvas;
        return c != null ? Group(c.transform) : null;
    }

    // ---------------------------------------------------------------- clear view while placing furniture

    // A panel faded out (alpha 0, rays pass through) while a picked piece of furniture waits
    // to be placed, and how to tell it is still open. Fading, not closing, leaves every
    // panel's own state alone, so "back" is simply alpha 1 again.
    readonly List<(CanvasGroup group, System.Func<bool> open)> tucked = new List<(CanvasGroup, System.Func<bool>)>();
    int seenPicks, seenCommits;
    bool clearView, wristWasOpen;

    bool FurnitureInHand => bm.tool == BuildManager.Tool.Furniture && bm.ShowPlacementControls;

    void UpdateClearView(GameUI ui)
    {
        bool picked = bm.FurniturePicks != seenPicks, placed = bm.FurnitureCommits != seenCommits;
        seenPicks = bm.FurniturePicks;
        seenCommits = bm.FurnitureCommits;

        if (clearView && (placed || !FurnitureInHand)) EndClearView(); // put down, cancelled or another tool
        else if (!clearView && picked && FurnitureInHand) BeginClearView(ui);

        // closed meanwhile (e.g. Undo pressed on the wrist): no longer ours to bring back
        for (int i = tucked.Count - 1; i >= 0; i--)
            if (tucked[i].group == null || !tucked[i].open())
            {
                SetFaded(tucked[i].group, false);
                tucked.RemoveAt(i);
            }
    }

    void BeginClearView(GameUI ui)
    {
        clearView = true;
        Tuck(BriefGroup(ui), () => ui.BriefVisible);
        var history = ui.HistoryPanel;
        if (history != null) Tuck(Group(history), () => history != null && history.gameObject.activeSelf);
        var card = lessonCard;
        if (card != null) Tuck(Group(card), () => card != null && card.gameObject.activeInHierarchy);
        wristWasOpen = WristOpen;
        if (WristOpen) SetWrist(false);
        if (PaletteOpen) SetPalette(false); // picked with the ray: the tray goes too (not brought back: it is a tool, not a page)
    }

    void EndClearView()
    {
        clearView = false;
        foreach (var (group, _) in tucked) SetFaded(group, false);
        tucked.Clear();
        if (wristWasOpen && !WristOpen) SetWrist(true);
        wristWasOpen = false;
    }

    void Tuck(CanvasGroup group, System.Func<bool> open)
    {
        if (group == null || !open()) return; // only what is on screen right now
        SetFaded(group, true);
        tucked.Add((group, open));
    }

    /// <summary>Bring one tucked panel back early. False if it was not tucked.</summary>
    bool Untuck(CanvasGroup group)
    {
        int i = tucked.FindIndex(x => x.group == group);
        if (i < 0) return false;
        SetFaded(group, false);
        tucked.RemoveAt(i);
        return true;
    }

    static CanvasGroup Group(Transform t)
    {
        // not "??": in the Editor a missing component is a fake-null object that ?? doesn't catch
        var g = t.GetComponent<CanvasGroup>();
        if (g == null) g = t.gameObject.AddComponent<CanvasGroup>();
        return g;
    }

    static void SetFaded(CanvasGroup g, bool faded)
    {
        if (g == null) return;
        g.alpha = faded ? 0f : 1f;
        g.blocksRaycasts = !faded;
        g.interactable = !faded;
    }

    // ---------------------------------------------------------------- per frame

    void Update()
    {
        if (palette == null) return;
        var ui = GameUI.Instance;
        if (bm == null) bm = FindFirstObjectByType<BuildManager>();
        bool allowed = ui != null && bm != null && bm.SessionStarted && !ui.MenuOpen && !GameUI.StudioOpen
                       && hudCanvas != null && hudCanvas.enabled; // closed in the menus and during the client tour
        if (!allowed)
        {
            if (PaletteOpen) SetPalette(false);
            if (WristOpen) SetWrist(false);
            // menus / tour: keep a piece in hand tucked; a finished session gives everything back
            if (clearView && (bm == null || !bm.SessionStarted)) EndClearView();
            return;
        }

        UpdateClearView(ui);
        UpdateBriefButton(ui);
        if (menuBtn.WasPressedThisFrame()) SetWrist(!WristOpen);
        if (WristOpen) UpdateLessonsTab(ui);
        if (PaletteOpen || closeCheckPending) PaletteInputFrame = Time.frameCount;
        if (stickClick.WasPressedThisFrame()) SetPalette(!PaletteOpen);
        else if (PaletteOpen) UpdatePalette();
    }

    void LateUpdate()
    {
        if (palette == null) return;
        if (WristOpen) PlaceWrist();
        DrawHighlight();
    }
}
