using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Step-by-step controller lessons for the headset, run inside the Tutorial level
/// alongside the building tutorial (GameUI.Tutorial). A banner on the HUD shows one
/// instruction at a time; it moves on only when the player has actually done it
/// (the actions come from <see cref="VRModeManager.Performed"/>), with a chime and a
/// short "Done" beat in between. Progress is kept in PlayerPrefs and starts over when
/// the tutorial does.
/// </summary>
public class VRControllerLessons : MonoBehaviour
{
    public const string StepPref = "uikea_vr_lesson_step";

    enum Goal { PressUI, Pan, Orbit, Zoom, Recenter, Build, Levels, ReadCard, Walk }

    static readonly (Goal goal, string title, string text)[] Steps =
    {
        (Goal.PressUI,  "Point and press",
            "Aim the ray from your RIGHT controller at a button (try <b>Got it</b> on the card) and pull the <b>trigger</b>."),
        (Goal.Pan,      "Slide the model",
            "Push the <b>LEFT stick</b> to slide the house model around the table."),
        (Goal.Orbit,    "Walk round the table",
            "Push the <b>RIGHT stick</b> left or right to turn the model."),
        (Goal.Zoom,     "Get closer",
            "Push the <b>RIGHT stick</b> up or down to zoom in and out."),
        (Goal.Recenter, "Lost it?",
            "<b>Click the RIGHT stick</b> down to bring the model back in front of you."),
        (Goal.Build,    "Lay a floor",
            "Aim at the grid, <b>hold the trigger</b> and drag to lay floor tiles."),
        (Goal.Levels,   "Up and down",
            "Press <b>Y</b> to go up a storey, then <b>X</b> to come back down."),
        (Goal.ReadCard, "Your cheat sheet",
            "Raise your <b>LEFT hand</b> in front of your face: every control is written on the card above it."),
        (Goal.Walk,     "Step inside",
            "Press the <b>LEFT menu button</b> to walk inside your house, then press it again to come back."),
    };

    // how much of each action finishes a step
    const float PanSeconds = 0.8f, OrbitDegrees = 60f, ZoomAmount = 0.35f, ReadSeconds = 0.6f;
    const float DoneBeat = 1.1f;

    VRModeManager vr;
    BuildManager bm;
    MissionManager mission;

    RectTransform banner;
    TMP_Text tag, title, body;
    Image backdrop;

    int step = -1;          // loaded lazily from PlayerPrefs
    float progress;         // amount done on the current step
    bool wentUp, wentDown;  // Levels step
    int floorsAtStart = -1; // Build step
    float doneUntil;        // "Done" beat before the next step shows

    static readonly Color Panel = new Color(0.08f, 0.10f, 0.12f, 0.94f);
    static readonly Color DoneColor = new Color(0.30f, 0.62f, 0.40f, 0.96f);
    static readonly Color Accent = new Color(0.95f, 0.72f, 0.29f);

    public void Init(VRModeManager manager, BuildManager build)
    {
        vr = manager;
        bm = build;
        vr.Performed += OnPerformed;
    }

    void OnDestroy()
    {
        if (vr != null) vr.Performed -= OnPerformed;
    }

    int Step
    {
        get { if (step < 0) step = PlayerPrefs.GetInt(StepPref, 0); return step; }
        set { step = value; PlayerPrefs.SetInt(StepPref, value); PlayerPrefs.Save(); }
    }

    bool Finished => Step >= Steps.Length;

    bool Running
    {
        get
        {
            if (bm == null) bm = FindFirstObjectByType<BuildManager>();
            if (mission == null) mission = FindFirstObjectByType<MissionManager>();
            var ui = GameUI.Instance;
            return bm != null && bm.SessionStarted && mission != null && mission.IsTutorial
                   && ui != null && !ui.MenuOpen && !GameUI.StudioOpen;
        }
    }

    void OnPerformed(VRModeManager.ControllerAction action, float amount)
    {
        if (!Running || Finished || Time.unscaledTime < doneUntil) return;
        switch (Steps[Step].goal)
        {
            case Goal.PressUI:  if (action == VRModeManager.ControllerAction.PressUI) progress = 1f; break;
            case Goal.Pan:      if (action == VRModeManager.ControllerAction.Pan) progress += amount / PanSeconds; break;
            case Goal.Orbit:    if (action == VRModeManager.ControllerAction.Orbit) progress += amount / OrbitDegrees; break;
            case Goal.Zoom:     if (action == VRModeManager.ControllerAction.Zoom) progress += amount / ZoomAmount; break;
            case Goal.Recenter: if (action == VRModeManager.ControllerAction.Recenter) progress = 1f; break;
            case Goal.Levels:
                if (action == VRModeManager.ControllerAction.LevelUp) wentUp = true;
                if (action == VRModeManager.ControllerAction.LevelDown && wentUp) wentDown = true;
                progress = (wentUp ? 0.5f : 0f) + (wentDown ? 0.5f : 0f);
                break;
            case Goal.Walk:     if (action == VRModeManager.ControllerAction.WalkToggle) progress += 0.5f; break;
        }
    }

    void Update()
    {
        bool show = Running && (!Finished || Time.unscaledTime < doneUntil);
        if (show && banner == null) BuildBanner();
        if (banner == null) return;
        if (banner.gameObject.activeSelf != show) banner.gameObject.SetActive(show);
        if (!show) return;

        if (Time.unscaledTime < doneUntil) return; // holding the "Done" beat
        if (Finished) return;

        // goals that are checked by looking, not by an event
        var goal = Steps[Step].goal;
        if (goal == Goal.Build && bm.grid != null)
        {
            if (floorsAtStart < 0) floorsAtStart = bm.grid.FloorCount;
            if (bm.grid.FloorCount > floorsAtStart) progress = 1f;
        }
        if (goal == Goal.ReadCard && VRControlsCard.BeingRead) progress += Time.unscaledDeltaTime / ReadSeconds;

        if (progress >= 1f) CompleteStep();
        else ShowStep();
    }

    void CompleteStep()
    {
        int finished = Step;
        Step = finished + 1;
        progress = 0f;
        wentUp = wentDown = false;
        floorsAtStart = -1;
        doneUntil = Time.unscaledTime + DoneBeat;

        bool last = Step >= Steps.Length;
        tag.text = last ? "CONTROLLER LESSONS  COMPLETE" : $"LESSON {finished + 1} OF {Steps.Length}  DONE";
        title.text = last ? "You know the controls" : "Nice!";
        body.text = last ? "Keep following the tutorial cards to finish the house."
                         : "Next: " + Steps[Step].title;
        backdrop.color = DoneColor;
        var cam = Camera.main;
        if (FeedbackFX.I != null && cam != null)
            FeedbackFX.I.Chime(cam.transform.position + cam.transform.forward, last ? 1.5f : 1.2f);
    }

    void ShowStep()
    {
        var s = Steps[Step];
        backdrop.color = Panel;
        string meter = s.goal == Goal.Pan || s.goal == Goal.Orbit || s.goal == Goal.Zoom || s.goal == Goal.ReadCard
            ? $"   {Mathf.RoundToInt(Mathf.Clamp01(progress) * 100f)}%" : "";
        tag.text = $"CONTROLLER LESSON {Step + 1} OF {Steps.Length}{meter}";
        title.text = s.title;
        body.text = s.text;
    }

    /// <summary>Banner on the HUD, top centre under the budget line. Display only:
    /// it never catches the ray.</summary>
    void BuildBanner()
    {
        var canvas = GameObject.Find("GameCanvas");
        if (canvas == null) return;
        var mono = Resources.Load<TMP_FontAsset>("Fonts/JetBrainsMono SDF");

        var go = new GameObject("VR Controller Lesson", typeof(RectTransform), typeof(Image));
        banner = (RectTransform)go.transform;
        banner.SetParent(canvas.transform, false);
        banner.anchorMin = banner.anchorMax = banner.pivot = new Vector2(0.5f, 1f);
        banner.anchoredPosition = new Vector2(0f, -132f); // under the budget + progress line, clear of the tutorial card
        banner.sizeDelta = new Vector2(760f, 118f);
        backdrop = go.GetComponent<Image>();
        backdrop.color = Panel;
        backdrop.raycastTarget = false;

        TMP_Text Line(string name, float y, float h, float size)
        {
            var t = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            var rt = t.rectTransform;
            rt.SetParent(banner, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(22f, y - h);
            rt.offsetMax = new Vector2(-22f, y);
            if (mono != null) t.font = mono;
            t.fontSize = size;
            t.color = Color.white;
            t.alignment = TextAlignmentOptions.TopLeft;
            t.raycastTarget = false;
            return t;
        }
        tag = Line("Tag", -10f, 20f, 14f);
        tag.color = new Color(1f, 1f, 1f, 0.6f);
        tag.characterSpacing = 6f;
        title = Line("Title", -30f, 32f, 24f);
        title.fontStyle = FontStyles.Bold;
        title.color = Accent;
        body = Line("Body", -64f, 50f, 19f);
        body.textWrappingMode = TextWrappingModes.Normal;
    }
}
