using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Structure tutorial (TDD 1j pop-up tutorials, 1k tutorial progression), active
/// only in the Tutorial story level.
/// <para>Progression: at first only the Floor tool is open; Walls,
/// Doors/Windows, Stairs, the Roof and finally Pillars/Balconies (with everything
/// else) unlock one by one as the player builds. The stage only ever moves forward
/// and is kept in PlayerPrefs.</para>
/// <para>Pop-ups: the first time Floor / Wall / Door / Stair / Roof / Pillar /
/// Balcony / Erase is picked, a card explains it. Each card shows once (PlayerPrefs).</para>
/// </summary>
public partial class GameUI
{
    const string StagePref = "uikea_tutorial_stage";
    const string SeenPrefix = "uikea_tutorial_seen_";
    const int StageDone = 5;

    // stage -> what the next unlock needs (shown when a locked tool is clicked)
    static readonly string[] UnlockHints =
    {
        "Lay 4 floor tiles to unlock walls.",
        "Build 4 walls to unlock doors and windows.",
        "Put a door in a wall to unlock stairs.",
        "Close a room with walls to unlock the roof.",
        "Put a roof on the house to unlock pillars, balconies and everything else.",
    };

    static readonly (string title, string body)[] UnlockCards =
    {
        ("Walls unlocked", "Walls stand on cell edges next to floor tiles."),
        ("Doors & windows unlocked", "Cut doors and windows into the walls you have built."),
        ("Stairs unlocked", "Stairs lead up to the next floor."),
        ("Roof unlocked", "Your room is closed: put a roof on it."),
        ("Pillars & balconies unlocked", "The house is covered. Pillars hold up balconies; verandas, split-level floors and furniture are open too."),
    };

    int tutorialStage = -1;
    float tutorialCheckAt;
    BuildManager.Tool lastToolSeen = (BuildManager.Tool)(-1);
    BuildManager.Tool? flashTool;
    float flashUntil;

    RectTransform tutorialCard;
    TMP_Text tutorialTitle, tutorialBody;

    // ---- progression (1k) ----------------------------------------------------------

    /// <summary>Both the tool gates (1k) and the pop-ups (1j) live only in the Tutorial level.</summary>
    bool InTutorialLevel => mission != null && mission.IsTutorial;
    bool TutorialActive => InTutorialLevel && TutorialStage < StageDone;

    /// <summary>Start the tutorial over: lock the tools again and re-arm every pop-up.
    /// Called when the Tutorial level starts on an empty plot or is Reset.</summary>
    void ResetTutorialProgress()
    {
        TutorialStage = 0;
        foreach (var key in PopupKeys)
            PlayerPrefs.DeleteKey(SeenPrefix + key);
        PlayerPrefs.DeleteKey(VRControllerLessons.StepPref); // headset: controller lessons start over too
        PlayerPrefs.Save();
        lastToolSeen = (BuildManager.Tool)(-1);
        flashTool = null;
    }

    int TutorialStage
    {
        get { if (tutorialStage < 0) tutorialStage = PlayerPrefs.GetInt(StagePref, 0); return tutorialStage; }
        set { tutorialStage = value; PlayerPrefs.SetInt(StagePref, value); PlayerPrefs.Save(); }
    }

    /// <summary>Stage at which a tool opens (Floor and Erase are always open).</summary>
    static int UnlockStageOf(BuildManager.Tool t)
    {
        switch (ToolbarGroupOf(t))
        {
            case BuildManager.Tool.Floor:
            case BuildManager.Tool.Erase: return 0;
            case BuildManager.Tool.Wall: return 1;
            case BuildManager.Tool.Door:
            case BuildManager.Tool.Window: return 2;
            case BuildManager.Tool.Stair: return 3;
            case BuildManager.Tool.Roof: return 4;
            default: return StageDone; // pillar, balcony group, furniture
        }
    }

    public bool IsToolLocked(BuildManager.Tool t) => TutorialActive && UnlockStageOf(t) > TutorialStage;

    void ShowLockedHint(BuildManager.Tool t) =>
        ShowToast("Locked for now. " + UnlockHints[Mathf.Clamp(TutorialStage, 0, UnlockHints.Length - 1)]);

    /// <summary>Advance the stage when its goal is met (checked a few times a second).</summary>
    void UpdateTutorialProgress()
    {
        if (!TutorialActive || bm == null || bm.grid == null || Time.unscaledTime < tutorialCheckAt) return;
        tutorialCheckAt = Time.unscaledTime + 0.3f;
        var g = bm.grid;
        bool next;
        switch (TutorialStage)
        {
            case 0: next = g.FloorCount >= 4; break;
            case 1: next = g.WallCount >= 4; break;
            case 2: next = g.EnumerateWalls().Any(w => GridSystem.IsDoorLike(w.opening)); break;
            case 3: next = g.CanPlaceAutoRoof(1) || g.RoofCount > 0; break; // a closed ring on the ground floor
            default: next = g.RoofCount > 0; break;
        }
        if (!next) return;

        var card = UnlockCards[TutorialStage];
        TutorialStage = TutorialStage + 1;
        ShowToast(card.title + ". " + card.body);
        FeedbackFX.I.Rotated(g.transform.TransformPoint(new Vector3(g.width * g.cellSize * 0.5f, 0f, g.height * g.cellSize * 0.5f)));
        flashTool = TutorialStage switch
        {
            1 => BuildManager.Tool.Wall,
            2 => BuildManager.Tool.Door,
            3 => BuildManager.Tool.Stair,
            4 => BuildManager.Tool.Roof,
            _ => BuildManager.Tool.Pillar,
        };
        flashUntil = Time.unscaledTime + 2.5f;
    }

    /// <summary>Greys out locked toolbar buttons; a newly opened one pulses orange.
    /// Runs after the normal selection tint, so it can override it.</summary>
    void ApplyToolLocks()
    {
        foreach (var (tool, bg, normal) in toolButtons)
        {
            bool locked = IsToolLocked(tool);
            var label = bg.GetComponentInChildren<TMP_Text>();
            if (label != null) label.alpha = locked ? 0.3f : 1f;
            if (locked) bg.color = new Color(normal.r, normal.g, normal.b, normal.a * 0.35f);
            else if (flashTool == tool && Time.unscaledTime < flashUntil)
                bg.color = Color.Lerp(normal, AccentColor, 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 10f));
        }
        if (bm != null && IsToolLocked(bm.tool)) bm.SetTool(BuildManager.Tool.Floor);
    }

    // ---- pop-ups (1j) ------------------------------------------------------------------

    static readonly string[] PopupKeys = { "Floor", "Wall", "Door", "Stair", "Roof", "Pillar", "Balcony", "Erase" };

    static string PopupKeyOf(BuildManager.Tool t)
    {
        switch (ToolbarGroupOf(t))
        {
            case BuildManager.Tool.Pillar: return "Pillar";
            case BuildManager.Tool.Balcony: return "Balcony";
            case BuildManager.Tool.Erase: return "Erase";
            case BuildManager.Tool.Floor: return "Floor";
            case BuildManager.Tool.Wall: return "Wall";
            case BuildManager.Tool.Door:
            case BuildManager.Tool.Window: return "Door";
            case BuildManager.Tool.Stair: return "Stair";
            case BuildManager.Tool.Roof: return "Roof";
            default: return null;
        }
    }

    static (string title, string body) PopupText(string key) =>
        VRModeManager.Active ? VRPopupText(key) : DesktopPopupText(key);

    /// <summary>The same cards in headset words: trigger instead of tap, buttons instead
    /// of on-screen icons.</summary>
    static (string title, string body) VRPopupText(string key)
    {
        switch (key)
        {
            case "Floor": return ("Floors come first",
                "Aim at the grid, hold the trigger and drag to lay a rectangle of tiles. Every wall needs a floor next to it.\n"
                + "Point at a style above the toolbar to choose the material, or to repaint tiles you already laid.");
            case "Wall": return ("Building walls",
                "Aim at a cell edge beside a floor tile and pull the trigger to raise a wall. Close a ring of walls to make a room.\n"
                + "The row above the toolbar also has half-walls, railings and fences.");
            case "Door": return ("Doors and windows",
                "Aim at a wall you have built and pull the trigger to cut a door or window; do it again to fill it back in.\n"
                + "Shoji are sliding paper doors. Every house needs at least one door.");
            case "Stair": return ("Stairs",
                "Pull the trigger on two cells to park a staircase. Press A to turn it, B to confirm, grip to cancel.\n"
                + "Stairs let you lay floors on the level above (press Y to go up).");
            case "Roof": return ("Roofs",
                "A roof sits on a closed ring of walls. Press Y to go one level up, choose Hip, Flat or Gable, "
                + "and pull the trigger anywhere. Do it again with another shape to swap it.");
            case "Pillar": return ("Pillars",
                "Aim at a grid point next to a floor tile and pull the trigger to stand a pillar there.\n"
                + "Pillars carry balconies: a balcony needs a pillar under one of its corners.");
            case "Balcony": return ("Balconies and verandas",
                "On an upper floor (Y), aim at a cell outside the walls above a pillar and pull the trigger.\n"
                + "The row above the toolbar also has the engawa veranda and the split-level floor.");
            case "Erase": return ("Erasing",
                "Aim at any piece and pull the trigger to remove it and get its money and supplies back.\n"
                + "Made a mistake? Undo in the top-left can roll back several steps at once.");
        }
        return DesktopPopupText(key);
    }

    static (string title, string body) DesktopPopupText(string key)
    {
        switch (key)
        {
            case "Floor": return ("Floors come first",
                "Press on the grid and drag to lay a rectangle of tiles. Every wall needs a floor next to it.\n"
                + "Pick a style above the toolbar to choose the material, or to repaint tiles you already laid.");
            case "Wall": return ("Building walls",
                "Tap a cell edge beside a floor tile to raise a wall. Close a ring of walls to make a room.\n"
                + "The row above the toolbar also has half-walls, railings and fences.");
            case "Door": return ("Doors and windows",
                "Tap a wall you have already built to cut a door or window into it; tap it again to fill it back in.\n"
                + "Shoji are sliding paper doors. Every house needs at least one door.");
            case "Stair": return ("Stairs",
                "Tap two cells to park a staircase, Rotate to turn it, then Confirm.\n"
                + "Stairs let you lay floors on the level above (use Level Up to get there).");
            case "Roof": return ("Roofs",
                "A roof sits on a closed ring of walls. Go one level up (Level Up), choose Hip, Flat or Gable, "
                + "and tap anywhere. Tap again with another shape to swap it.");
            case "Pillar": return ("Pillars",
                "Tap a grid point next to a floor tile to stand a pillar there.\n"
                + "Pillars carry balconies: a balcony needs a pillar under one of its corners.");
            case "Balcony": return ("Balconies and verandas",
                "On an upper floor, tap a cell outside the walls above a pillar to hang a balcony.\n"
                + "The row above the toolbar also has the engawa veranda and the split-level floor.");
            case "Erase": return ("Erasing",
                "Tap any piece to remove it and get its money and supplies back.\n"
                + "Made a mistake? Undo in the top-left can roll back several steps at once.");
        }
        return (key, "");
    }

    void BuildTutorialCard(Transform root)
    {
        var dimGo = new GameObject("TutorialCard", typeof(RectTransform), typeof(Image));
        dimGo.transform.SetParent(root, false);
        tutorialCard = (RectTransform)dimGo.transform;
        tutorialCard.anchorMin = Vector2.zero;
        tutorialCard.anchorMax = Vector2.one;
        tutorialCard.offsetMin = tutorialCard.offsetMax = Vector2.zero;
        dimGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f); // eats clicks while open

        var panel = MakePanel(tutorialCard, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 30f), new Vector2(640f, 300f));
        panel.GetComponent<Image>().color = new Color(PanelColor.r, PanelColor.g, PanelColor.b, 0.95f);

        var tag = MakeLabel(panel, "TUTORIAL", 15, new Vector2(0f, 120f), new Vector2(580f, 22f));
        tag.alignment = TextAlignmentOptions.Left;
        tag.color = new Color(1f, 1f, 1f, 0.55f);
        tag.characterSpacing = 8f;

        tutorialTitle = MakeLabel(panel, "", 30, new Vector2(0f, 86f), new Vector2(580f, 40f));
        tutorialTitle.alignment = TextAlignmentOptions.Left;
        tutorialTitle.fontStyle = FontStyles.Bold;
        tutorialTitle.color = AccentColor;

        tutorialBody = MakeLabel(panel, "", 22, new Vector2(0f, -6f), new Vector2(580f, 130f), fontSerif);
        tutorialBody.alignment = TextAlignmentOptions.TopLeft;
        tutorialBody.lineSpacing = 6f;

        MakeButton(panel, "Got it", new Vector2(220f, -112f), new Vector2(150f, 50f), () => tutorialCard.gameObject.SetActive(false));
        dimGo.SetActive(false);
    }

    /// <summary>Show a tool's card the first time that tool is picked.</summary>
    void UpdateTutorialPopups()
    {
        if (bm == null || tutorialCard == null || !bm.SessionStarted || !InTutorialLevel) return;
        if (menuPanel != null && menuPanel.gameObject.activeSelf) return;
        if (bm.tool == lastToolSeen) return;
        lastToolSeen = bm.tool;
        string key = PopupKeyOf(bm.tool);
        if (key == null || PlayerPrefs.GetInt(SeenPrefix + key, 0) == 1) return;

        PlayerPrefs.SetInt(SeenPrefix + key, 1);
        PlayerPrefs.Save();
        var (title, body) = PopupText(key);
        tutorialTitle.text = title;
        tutorialBody.text = body;
        tutorialCard.gameObject.SetActive(true);
        tutorialCard.SetAsLastSibling();
    }

    void UpdateTutorial()
    {
        UpdateTutorialProgress();
        ApplyToolLocks();
        UpdateTutorialPopups();
    }
}
