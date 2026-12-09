using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The Tutorial level's coach (TDD 1j pop-up tutorials, 1k tutorial progression):
/// one guided build of the tutorial brief (a living room and a bedroom under one roof)
/// in which every control is taught at the moment the build first needs it.
/// <para>One panel at the top of the HUD shows one step at a time: the chapter, the
/// step number, what to do (in mouse / keyboard words on the desktop, in controller
/// words in the headset), a meter for steps done by degrees, and the whole tutorial's
/// progress. A step moves on by itself once the player has really done it (read from
/// the plot, the live brief evaluation, the camera, or the headset's controller events),
/// with a chime and a short "Done" beat that names any tool it unlocked. Skip moves on
/// by hand.</para>
/// <para>Tools unlock step by step; a locked one is greyed out and says when it opens,
/// and the tool the current step asks for pulses in the toolbar until it is picked.
/// Progress is kept in PlayerPrefs and starts over when the tutorial does.</para>
/// </summary>
public partial class GameUI
{
    const string StepPref = "uikea_tutorial_step";

    enum CoachOn { Both, Desktop, VR }

    enum CoachGoal
    {
        Next, BriefPeek, PaletteFloor, FloorTiles, Orbit, Zoom, Pitch, Pan,
        OneRoom, Undo, TwoRooms, Doors, GoUp, Roof, GoDown, ViewInspect,
        WalkMove, Bedroom, Living, WalkOut, BriefOpen, Submitted,
    }

    sealed class CoachStep
    {
        public string chapter, title, desktop, vr;
        public CoachGoal goal;
        public CoachOn on;
        public bool meter;                  // show a percentage while it fills
        public BuildManager.Tool? flash;    // pulse this toolbar button until it is picked
        public BuildManager.Tool[] unlocks; // toolbar groups that open from this step on

        public CoachStep(string chapter, CoachGoal goal, string title, string desktop, string vr,
                         CoachOn on = CoachOn.Both, bool meter = false, BuildManager.Tool? flash = null,
                         params BuildManager.Tool[] unlocks)
        {
            this.chapter = chapter; this.goal = goal; this.title = title;
            this.desktop = desktop; this.vr = vr; this.on = on; this.meter = meter;
            this.flash = flash; this.unlocks = unlocks;
        }
    }

    const string ChStart = "GETTING STARTED", ChLook = "LOOKING AROUND", ChWalls = "WALLS AND ROOMS",
                 ChRoof = "THE ROOF", ChView = "VIEW MODE", ChFurnish = "FURNISHING", ChHand = "HANDING OVER";

    const int FloorTilesNeeded = 12; // a 4 x 3 drag: room for two rooms

    static readonly CoachStep[] CoachSteps =
    {
        // ---- getting started: point and press, the tools, the first floor
        new CoachStep(ChStart, CoachGoal.Next, "Your first client",
            "Your first client wants a small home: a <b>living room</b> and a <b>bedroom</b>, with a door and a roof. " +
            "Each step moves on by itself once you have done it. Click <b>Next</b> to begin.",
            "Your first client wants a small home: a <b>living room</b> and a <b>bedroom</b>, with a door and a roof. " +
            "Each step moves on by itself once you have done it. Aim your <b>RIGHT</b> hand's ray at <b>Next</b> and pull the <b>trigger</b>.",
            unlocks: new[] { BuildManager.Tool.Floor, BuildManager.Tool.Erase }),
        new CoachStep(ChStart, CoachGoal.BriefPeek, "Read the brief",
            "Everything the client asked for is on their <b>Brief</b> (top left). Open it, read the list, then close it " +
            "again. Its lines tick themselves off as you build.",
            "Everything the client asked for is on their brief. <b>Click the LEFT stick</b> (press it down) to open it, " +
            "read the list, then click it again to close it. Its lines tick themselves off as you build."),
        new CoachStep(ChStart, CoachGoal.PaletteFloor, "Your tools",
            null,
            "<b>Click the RIGHT stick</b> to open your tools. Push the stick to move the highlight, <b>A</b> picks and " +
            "<b>B</b> closes. Pick <b>Floor</b>.",
            CoachOn.VR, flash: BuildManager.Tool.Floor),
        new CoachStep(ChStart, CoachGoal.FloorTiles, "Lay the floor",
            "Pick <b>Floor</b> in the toolbar (or press <b>2</b>). Press on the grid and drag a rectangle of at least " +
            "<b>4 x 3</b> tiles. Every room stands on a floor.",
            "Aim at the grid, <b>hold the trigger</b> and drag a rectangle of at least <b>4 x 3</b> tiles, then let go. " +
            "Every room stands on a floor.",
            meter: true, flash: BuildManager.Tool.Floor),

        // ---- looking around: now there is something to look at
        new CoachStep(ChLook, CoachGoal.Orbit, "Circle the house",
            "Press <b>Q</b> or <b>E</b> (or the turn arrows, top right) to turn the view round the house.",
            "Push the <b>RIGHT stick</b> left or right to circle the house.",
            meter: true),
        new CoachStep(ChLook, CoachGoal.Zoom, "Get closer",
            "Scroll the <b>mouse wheel</b> (or press <b>+</b> and <b>-</b>) to zoom in and out.",
            "Push the <b>RIGHT stick</b> up or down to zoom in and out.",
            meter: true),
        new CoachStep(ChLook, CoachGoal.Pitch, "Look from above",
            "Press <b>V</b> (or <b>Top</b>, top right) for the bird's-eye plan, then <b>V</b> again to tilt back.",
            "Push the <b>LEFT stick</b> forward to swing up over the house, and back to swing down. Your view stays on the house.",
            meter: true),
        new CoachStep(ChLook, CoachGoal.Pan, "Slide the view",
            "Hold <b>W A S D</b> (or drag with the <b>middle mouse button</b>) to slide the view across the plot.",
            null,
            CoachOn.Desktop, meter: true),

        // ---- walls and rooms: walls, undo / the wrist menu, two rooms, doors
        new CoachStep(ChWalls, CoachGoal.OneRoom, "Raise the walls",
            "Pick <b>Wall</b> (or press <b>1</b>). Press on an edge of the floor and drag along it to raise walls. " +
            "Go all the way round to close a room.",
            "Open your tools and pick <b>Wall</b>. Aim at an edge of the floor, <b>hold the trigger</b> and sweep along it. " +
            "Go all the way round to close a room.",
            flash: BuildManager.Tool.Wall, unlocks: new[] { BuildManager.Tool.Wall }),
        new CoachStep(ChWalls, CoachGoal.Undo, "Take it back",
            "Everyone misplaces a wall. Press <b>Ctrl+Z</b> (or <b>Undo</b>, top left) to take back your last step, " +
            "then build it again. <b>Erase</b> (key <b>3</b>) removes any single piece.",
            "Press the <b>LEFT menu button</b>: your wrist menu holds Save, Load, Undo, Reset, the Menu, Display and the " +
            "Furniture lessons. Point at <b>Undo</b>, then <b>Undo last step</b>, and build it again. <b>Erase</b> in your " +
            "tools removes any single piece."),
        new CoachStep(ChWalls, CoachGoal.TwoRooms, "Two rooms",
            "The client needs two rooms. Drag a wall straight across the floor so it closes into <b>two rooms</b>.",
            "The client needs two rooms. Sweep a wall straight across the floor so it closes into <b>two rooms</b>.",
            meter: true, flash: BuildManager.Tool.Wall),
        new CoachStep(ChWalls, CoachGoal.Doors, "Doors and windows",
            "Pick <b>Door</b> (key <b>4</b>) and click an outside wall for the front door, then the wall between the rooms " +
            "so both can be reached. <b>Window</b> (key <b>5</b>) lets the daylight in.",
            "Open your tools, pick <b>Door</b> and pull the <b>trigger</b> on an outside wall, then on the wall between " +
            "the rooms so both can be reached. <b>Window</b> lets the daylight in.",
            meter: true, flash: BuildManager.Tool.Door, unlocks: new[] { BuildManager.Tool.Door, BuildManager.Tool.Window }),

        // ---- the roof: levels up and down
        new CoachStep(ChRoof, CoachGoal.GoUp, "One level up",
            "A roof goes on from the level above the walls. Press <b>]</b> (or the up arrow on the right) to go up one level.",
            "A roof goes on from the level above the walls. Press <b>Y</b> to go up one level.",
            unlocks: new[] { BuildManager.Tool.Roof }),
        new CoachStep(ChRoof, CoachGoal.Roof, "Put a roof on",
            "Pick <b>Roof</b> (key <b>7</b>), choose <b>Hip</b>, <b>Flat</b> or <b>Gable</b> in the row above it, " +
            "and click over the house.",
            "Open your tools and pick <b>Roof</b> (the row above it has <b>Hip</b>, <b>Flat</b> and <b>Gable</b>), " +
            "then pull the <b>trigger</b> over the house.",
            flash: BuildManager.Tool.Roof),
        new CoachStep(ChRoof, CoachGoal.GoDown, "Back to the ground",
            "Press <b>[</b> (or the down arrow) to come back to the ground floor.",
            "Press <b>X</b> to come back down to the ground floor."),

        // ---- view mode: look and inspect without building
        new CoachStep(ChView, CoachGoal.ViewInspect, "Look, don't touch",
            "Press <b>Tab</b> (or <b>View</b>, top right): clicks stop building. Click a wall to read what it is made of " +
            "and what it costs, then press <b>Tab</b> again to build.",
            "Squeeze the <b>RIGHT grip</b>: it drops what you are holding and switches to View mode. Pull the <b>trigger</b> " +
            "on a wall to read about it, then <b>click the RIGHT stick</b> to build again.",
            meter: true),

        // ---- furnishing: walking inside, furniture makes the rooms count
        new CoachStep(ChFurnish, CoachGoal.WalkMove, "Step inside",
            "Press <b>F</b> (or <b>Walk</b>, top right) to walk into your house. <b>W A S D</b> move; hold the " +
            "<b>right mouse button</b> to look round. Click a door to open it.",
            "Press <b>B</b> to step inside at life size. The <b>LEFT stick</b> walks; the <b>RIGHT stick</b> turns in steps, " +
            "and pushing it forward teleports. Pull the <b>trigger</b> on a door to open it.",
            meter: true),
        new CoachStep(ChFurnish, CoachGoal.Bedroom, "A bed for the bedroom",
            "A room counts once it is closed, floored and furnished. Pick <b>Furn</b> (key <b>8</b>), open the " +
            "<b>Bedroom</b> tab and choose a bed. Click inside one room, <b>R</b> turns it, the green tick places it.",
            "A room counts once it is closed, floored and furnished. Open your tools, pick <b>Furn</b>, then the " +
            "<b>Bedroom</b> tab and a bed. While it is in your hand the floating panels step aside so you can see the room; " +
            "they come back once it is down. Aim inside one room: <b>A</b> turns it, the <b>trigger</b> places it, " +
            "the <b>RIGHT grip</b> drops it.",
            flash: BuildManager.Tool.Furniture, unlocks: new[] { BuildManager.Tool.Furniture }),
        new CoachStep(ChFurnish, CoachGoal.Living, "A sofa for the living room",
            "Now open the <b>Living</b> tab and put a sofa or a bench in the other room.",
            "Now open the <b>Living</b> tab and put a sofa or a bench in the other room.",
            flash: BuildManager.Tool.Furniture),
        new CoachStep(ChFurnish, CoachGoal.WalkOut, "Back to the table",
            "Press <b>F</b> again to step back out to the model.",
            "Press <b>B</b> to step back out to the model."),

        // ---- handing over: the brief and submit
        new CoachStep(ChHand, CoachGoal.BriefOpen, "Check the brief",
            "Open <b>Brief</b> (top left) again. Ticked lines are done; click a red one and the camera shows you where it " +
            "falls short. The <b>mouse wheel</b> scrolls a long list.",
            "<b>Click the LEFT stick</b> to open the brief again. Ticked lines are done; point at a red one to see where it " +
            "falls short. With your ray on the list, that hand's stick scrolls it.",
            unlocks: new[] { BuildManager.Tool.Stair, BuildManager.Tool.Pillar, BuildManager.Tool.Balcony }),
        new CoachStep(ChHand, CoachGoal.Submitted, "Hand over the keys",
            "When every must-have is ticked, press <b>Submit</b> at the bottom of the brief. Stairs, pillars and balconies " +
            "are open now if you want to add more first.",
            "When every must-have is ticked, point at <b>Submit</b> at the bottom of the brief and pull the <b>trigger</b> " +
            "(closed it? a <b>LEFT stick</b> click opens it). Stairs, pillars and balconies are open now if you want to add more first."),
    };

    // ---- state ------------------------------------------------------------------------

    int tutorialStep = -1; // index into CoachSteps; loaded lazily

    int coachShown = -1;     // the step the panel is drawing
    float coachDoneUntil;    // "Done" beat before the next step shows
    string coachRendered;    // last text drawn, so TMP only rebuilds on change

    // per-step progress, cleared when a step begins
    bool coachNextPressed, coachPalettePicked, coachUndone, coachSawView, coachSawInspect, coachBriefSeen;
    float coachYaw, coachPitch, coachZoom, coachPan, coachWalked;
    bool coachHasCam, coachHasWalkPos;
    float coachLastYaw, coachLastPitch, coachLastSize;
    Vector3 coachLastPivot, coachWalkPos;
    int coachEpoch = -1, coachUndoCount;

    VRModeManager coachVr; // the headset rig whose controller events are counted

    // ---- panel ------------------------------------------------------------------------

    const float CoachW = 780f, CoachTop = -154f, HintTop = -146f; // the desktop file / view bars reach -146
    static readonly Color CoachFill = new Color(PanelColor.r, PanelColor.g, PanelColor.b, 0.95f);
    static readonly Color CoachDoneFill = new Color(0.20f, 0.45f, 0.30f, 0.95f);

    RectTransform coachPanel, coachFill;
    Image coachBg;
    TMP_Text coachTag, coachTitle, coachBody;
    Button coachNext, coachSkip;

    // ---- progression ------------------------------------------------------------------

    /// <summary>The tool gates and the coach live only in the Tutorial level.</summary>
    bool InTutorialLevel => mission != null && mission.IsTutorial;
    bool TutorialActive => InTutorialLevel && TutorialStep < CoachSteps.Length;

    int TutorialStep
    {
        get { if (tutorialStep < 0) tutorialStep = PlayerPrefs.GetInt(StepPref, 0); return tutorialStep; }
        set { tutorialStep = value; PlayerPrefs.SetInt(StepPref, value); PlayerPrefs.Save(); }
    }

    /// <summary>Start the tutorial over: lock the tools again, first step.
    /// Called when the Tutorial level starts on an empty plot or is Reset.</summary>
    void ResetTutorialProgress()
    {
        TutorialStep = 0;
        coachShown = -1;
        coachDoneUntil = 0f;
    }

    static bool OnThisPlatform(CoachStep s) =>
        s.on == CoachOn.Both || (s.on == CoachOn.VR) == VRModeManager.Active;

    /// <summary>First step at or after <paramref name="i"/> that this platform runs.</summary>
    static int NextStepFrom(int i)
    {
        while (i < CoachSteps.Length && !OnThisPlatform(CoachSteps[i])) i++;
        return i;
    }

    static (int number, int total) StepNumber(int index)
    {
        int number = 0, total = 0;
        for (int i = 0; i < CoachSteps.Length; i++)
        {
            if (!OnThisPlatform(CoachSteps[i])) continue;
            total++;
            if (i <= index) number++;
        }
        return (number, total);
    }

    /// <summary>Step from which a toolbar group opens (after the tutorial: everything).</summary>
    static int UnlockStepOf(BuildManager.Tool t)
    {
        var group = ToolbarGroupOf(t);
        for (int i = 0; i < CoachSteps.Length; i++)
            if (System.Array.IndexOf(CoachSteps[i].unlocks, group) >= 0) return i;
        return CoachSteps.Length;
    }

    public bool IsToolLocked(BuildManager.Tool t) => TutorialActive && UnlockStepOf(t) > TutorialStep;

    void ShowLockedHint(BuildManager.Tool t)
    {
        int at = NextStepFrom(UnlockStepOf(t));
        ShowToast(at < CoachSteps.Length
            ? "Locked for now: " + ToolName(ToolbarGroupOf(t)) + " open at the step \"" + CoachSteps[at].title + "\"."
            : "Locked for now: it opens when the tutorial is done.");
    }

    static string ToolName(BuildManager.Tool group)
    {
        switch (group)
        {
            case BuildManager.Tool.Furniture: return "Furniture";
            case BuildManager.Tool.Erase: return "Erase";
            case BuildManager.Tool.Stair: return "Stairs";
            case BuildManager.Tool.Balcony: return "Balconies";
            default: return group + "s"; // Floors, Walls, Doors, Windows, Roofs, Pillars
        }
    }

    /// <summary>Greys out locked toolbar buttons; the tool the current step asks for
    /// pulses orange until it is picked. Runs after the normal selection tint.</summary>
    void ApplyToolLocks()
    {
        BuildManager.Tool? flash = null;
        if (TutorialActive && Time.unscaledTime >= coachDoneUntil && bm != null && bm.SessionStarted)
        {
            var step = CoachSteps[TutorialStep];
            if (step.flash.HasValue && ToolbarGroupOf(bm.tool) != step.flash.Value) flash = step.flash;
        }
        foreach (var (tool, bg, normal) in toolButtons)
        {
            bool locked = IsToolLocked(tool);
            var label = bg.GetComponentInChildren<TMP_Text>();
            if (label != null) label.alpha = locked ? 0.3f : 1f;
            if (locked) bg.color = new Color(normal.r, normal.g, normal.b, normal.a * 0.35f);
            else if (flash == tool)
                bg.color = Color.Lerp(normal, AccentColor, 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f));
        }
        if (bm != null && IsToolLocked(bm.tool)) bm.SetTool(BuildManager.Tool.Floor);
    }

    // ---- goals --------------------------------------------------------------------------

    /// <summary>How far the current step is done, 0..1 (1 moves on).</summary>
    float CoachProgress(CoachGoal goal)
    {
        bool vr = VRModeManager.Active;
        bool walking = walkCtrl != null && walkCtrl.Walking;
        switch (goal)
        {
            case CoachGoal.Next: return coachNextPressed ? 1f : 0f;
            case CoachGoal.BriefPeek: return coachBriefSeen ? (BriefVisible ? 0.5f : 1f) : 0f; // opened, then closed
            case CoachGoal.PaletteFloor:
                return coachPalettePicked && ToolbarGroupOf(bm.tool) == BuildManager.Tool.Floor ? 1f : 0f;
            case CoachGoal.FloorTiles: return GroundFloorTiles() / (float)FloorTilesNeeded;
            case CoachGoal.Orbit: return coachYaw / (vr ? 60f : 80f);   // desktop: one Q / E is 90
            case CoachGoal.Zoom: return coachZoom / 0.35f;
            case CoachGoal.Pitch: return coachPitch / (vr ? 25f : 50f); // desktop: bird's-eye is 60 up
            case CoachGoal.Pan: return coachPan / (3f * (bm.grid != null ? bm.grid.cellSize : 1f));
            case CoachGoal.OneRoom: return GroundRooms() >= 1 ? 1f : 0f;
            case CoachGoal.Undo: return coachUndone ? 1f : 0f;
            case CoachGoal.TwoRooms: return GroundRooms() / 2f;
            case CoachGoal.Doors: return (BriefLineMet("house.entrance") ? 0.5f : 0f) + (BriefLineMet("house.reach") ? 0.5f : 0f);
            case CoachGoal.GoUp: return bm.currentLevel >= 1 ? 1f : 0f;
            case CoachGoal.Roof: return BriefLineMet("house.roof") ? 1f : 0f;
            case CoachGoal.GoDown: return bm.currentLevel == 0 ? 1f : 0f;
            case CoachGoal.ViewInspect:
                return (coachSawView ? 1f / 3f : 0f) + (coachSawInspect ? 1f / 3f : 0f)
                       + (coachSawInspect && !bm.OverviewOn ? 1f / 3f : 0f);
            case CoachGoal.WalkMove: return walking ? coachWalked / 2.5f : 0f;
            case CoachGoal.Bedroom: return HasRoomOfType("bedroom") ? 1f : 0f;
            case CoachGoal.Living: return HasRoomOfType("living") ? 1f : 0f;
            case CoachGoal.WalkOut: return walking ? 0f : 1f;
            case CoachGoal.BriefOpen: return clientBrief != null && clientBrief.Visible ? 1f : 0f;
            case CoachGoal.Submitted:
                return submitState == SubmissionState.Touring || submitState == SubmissionState.Report ? 1f : 0f;
        }
        return 0f;
    }

    int GroundFloorTiles()
    {
        int n = 0;
        if (bm.grid != null)
            foreach (var f in bm.grid.EnumerateFloors()) if (f.level == 0) n++;
        return n;
    }

    /// <summary>Closed, fully floored rooms on the ground floor (from the live evaluation).</summary>
    int GroundRooms()
    {
        var live = eval != null ? eval.Live : null;
        if (live == null) return 0;
        int n = 0;
        foreach (var r in live.rooms) if (r.level == 0 && r.habitable) n++;
        return n;
    }

    bool HasRoomOfType(string type)
    {
        var live = eval != null ? eval.Live : null;
        if (live == null) return false;
        foreach (var r in live.rooms)
            if (r.type == type || (r.serves != null && r.serves.Contains(type))) return true;
        return false;
    }

    bool BriefLineMet(string id)
    {
        var live = eval != null ? eval.Live : null;
        if (live == null) return false;
        foreach (var r in live.requirements) if (r.id == id) return r.pass;
        return false;
    }

    /// <summary>Headset: counts the controller actions (VRModeManager raises them).</summary>
    void OnCoachAction(VRModeManager.ControllerAction action, float amount)
    {
        if (!TutorialActive || Time.unscaledTime < coachDoneUntil) return;
        switch (CoachSteps[TutorialStep].goal)
        {
            case CoachGoal.Orbit: if (action == VRModeManager.ControllerAction.Orbit) coachYaw += amount; break;
            case CoachGoal.Zoom: if (action == VRModeManager.ControllerAction.Zoom) coachZoom += amount; break;
            case CoachGoal.Pitch: if (action == VRModeManager.ControllerAction.Pitch) coachPitch += amount; break;
            case CoachGoal.PaletteFloor: if (action == VRModeManager.ControllerAction.PalettePick) coachPalettePicked = true; break;
        }
    }

    void HookCoachVR()
    {
        var vr = VRModeManager.Active ? VRModeManager.Instance : null;
        if (vr == coachVr) return;
        if (coachVr != null) coachVr.Performed -= OnCoachAction;
        coachVr = vr;
        if (coachVr != null) coachVr.Performed += OnCoachAction;
    }

    /// <summary>Things measured every frame rather than read off the plot: the desktop
    /// camera (turn, zoom, tilt, slide), undo, view mode, and walking distance.</summary>
    void SampleCoachInputs(CoachGoal goal)
    {
        bool walking = walkCtrl != null && walkCtrl.Walking;
        var cam = Camera.main;

        // desktop camera; the headset counts its stick events instead (head turns don't count)
        if (!VRModeManager.Active && cam != null && !walking)
        {
            var e = cam.transform.eulerAngles;
            var pivot = isoCam != null && isoCam.pivot != null ? isoCam.pivot.position : Vector3.zero;
            if (coachHasCam)
            {
                coachYaw += Mathf.Abs(Mathf.DeltaAngle(coachLastYaw, e.y));
                coachPitch += Mathf.Abs(Mathf.DeltaAngle(coachLastPitch, e.x));
                if (cam.orthographic && coachLastSize > 0f && cam.orthographicSize > 0f)
                    coachZoom += Mathf.Abs(Mathf.Log(cam.orthographicSize / coachLastSize));
                coachPan += new Vector2(pivot.x - coachLastPivot.x, pivot.z - coachLastPivot.z).magnitude;
            }
            coachLastYaw = e.y;
            coachLastPitch = e.x;
            coachLastSize = cam.orthographic ? cam.orthographicSize : 0f;
            coachLastPivot = pivot;
            coachHasCam = true;
        }
        else coachHasCam = false;

        // undo: the history shrank without the whole plot being swapped (load / reset)
        if (bm.PlotEpoch != coachEpoch) { coachEpoch = bm.PlotEpoch; coachUndoCount = bm.UndoCount; }
        else
        {
            if (goal == CoachGoal.Undo && bm.UndoCount < coachUndoCount) coachUndone = true;
            coachUndoCount = bm.UndoCount;
        }

        if (goal == CoachGoal.BriefPeek && BriefVisible) coachBriefSeen = true;

        if (goal == CoachGoal.ViewInspect)
        {
            if (bm.OverviewOn) coachSawView = true;
            if (bm.OverviewOn && bm.Inspected != null) coachSawInspect = true;
        }

        if (walking && cam != null)
        {
            var p = cam.transform.position;
            if (coachHasWalkPos)
            {
                float d = new Vector2(p.x - coachWalkPos.x, p.z - coachWalkPos.z).magnitude;
                if (d < 3f) coachWalked += d; // ignore the jump in through the door
            }
            coachWalkPos = p;
            coachHasWalkPos = true;
        }
        else coachHasWalkPos = false;
    }

    void BeginCoachStep()
    {
        coachShown = TutorialStep;
        coachRendered = null;
        coachNextPressed = coachPalettePicked = coachUndone = coachSawView = coachSawInspect = coachBriefSeen = false;
        coachYaw = coachPitch = coachZoom = coachPan = coachWalked = 0f;
        coachHasCam = coachHasWalkPos = false;
        coachEpoch = -1;
    }

    void CompleteCoachStep(bool skipped)
    {
        int finished = TutorialStep;
        int next = NextStepFrom(finished + 1);
        TutorialStep = next;
        coachShown = -1;
        coachRendered = null;
        coachDoneUntil = Time.unscaledTime + (skipped ? 0.6f : 1.3f);

        var (number, total) = StepNumber(finished);
        bool last = next >= CoachSteps.Length;
        var opened = new List<string>();
        for (int i = finished + 1; i <= Mathf.Min(next, CoachSteps.Length - 1); i++)
            foreach (var t in CoachSteps[i].unlocks) opened.Add(ToolName(t));
        if (last) opened.Clear();

        coachTag.text = last ? "TUTORIAL COMPLETE" : $"STEP {number} OF {total}  /  {(skipped ? "SKIPPED" : "DONE")}";
        coachTitle.text = last ? "Your first house is handed over" : skipped ? "Skipped" : "Nice!";
        coachTitle.color = Color.white;
        coachBody.text = last
            ? "Every tool is open now. Your next clients are waiting in the level select."
            : "Next: " + CoachSteps[next].title + "." + (opened.Count > 0 ? "  New in your tools: " + string.Join(", ", opened) + "." : "");
        coachBg.color = CoachDoneFill;
        coachNext.gameObject.SetActive(false);
        coachSkip.gameObject.SetActive(false);
        LayoutCoach(false);
        SetCoachBar(StepNumber(finished).number / (float)total);

        if (!skipped && FeedbackFX.I != null)
        {
            var cam = Camera.main;
            if (cam != null) FeedbackFX.I.Chime(cam.transform.position + cam.transform.forward, last ? 1.5f : 1.2f);
        }
    }

    void SkipCoachStep()
    {
        if (TutorialActive && Time.unscaledTime >= coachDoneUntil) CompleteCoachStep(true);
    }

    // ---- panel ------------------------------------------------------------------------

    /// <summary>The coach: top centre under the budget line, in the HUD's panel style
    /// (spaced grey tag, orange title, serif body). Only its buttons catch clicks / the ray.</summary>
    void BuildTutorialCoach(Transform root)
    {
        coachPanel = MakePanel(root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, CoachTop), new Vector2(CoachW, 170f));
        coachPanel.name = "TutorialCoach";
        coachBg = coachPanel.GetComponent<Image>();
        coachBg.color = CoachFill;
        coachBg.raycastTarget = false; // the plot under it still takes clicks

        coachTag = Label(coachPanel, "", 15, new Vector2(22f, -14f), new Vector2(CoachW - 150f, 22f), new Color(1f, 1f, 1f, 0.55f));
        coachTag.characterSpacing = 4f;
        coachTitle = Label(coachPanel, "", 28, new Vector2(22f, -40f), new Vector2(CoachW - 44f, 36f), AccentColor);
        coachTitle.fontStyle = FontStyles.Bold;
        coachBody = Label(coachPanel, "", 21, new Vector2(22f, -82f), new Vector2(CoachW - 44f, 80f), Color.white, fontSerif);
        coachBody.textWrappingMode = TextWrappingModes.Normal;
        coachBody.lineSpacing = 4f;
        coachBody.richText = true;

        coachSkip = MakeButton(coachPanel, "Skip", Vector2.zero, new Vector2(84f, 32f), SkipCoachStep);
        var srt = (RectTransform)coachSkip.transform;
        srt.anchorMin = srt.anchorMax = srt.pivot = new Vector2(1f, 1f);
        srt.anchoredPosition = new Vector2(-12f, -10f);
        coachSkip.GetComponent<Image>().color = Color.clear; // a quiet text button, like the file row's
        var skipLabel = coachSkip.GetComponentInChildren<TMP_Text>();
        skipLabel.fontSize = 17;
        skipLabel.color = new Color(1f, 1f, 1f, 0.55f);

        coachNext = MakeButton(coachPanel, "Next", Vector2.zero, new Vector2(130f, 46f), () => coachNextPressed = true);
        var nrt = (RectTransform)coachNext.transform;
        nrt.anchorMin = nrt.anchorMax = nrt.pivot = new Vector2(1f, 0f);
        nrt.anchoredPosition = new Vector2(-18f, 20f);
        coachNext.GetComponent<Image>().color = AccentColor;

        // whole-tutorial progress: a thin orange bar along the bottom edge
        var track = new GameObject("Progress", typeof(RectTransform), typeof(Image));
        var trt = (RectTransform)track.transform;
        trt.SetParent(coachPanel, false);
        trt.anchorMin = new Vector2(0f, 0f);
        trt.anchorMax = new Vector2(1f, 0f);
        trt.pivot = new Vector2(0.5f, 0f);
        trt.offsetMin = Vector2.zero;
        trt.offsetMax = new Vector2(0f, 4f);
        var trackImg = track.GetComponent<Image>();
        trackImg.color = new Color(1f, 1f, 1f, 0.10f);
        trackImg.raycastTarget = false;
        var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        coachFill = (RectTransform)fill.transform;
        coachFill.SetParent(trt, false);
        coachFill.anchorMin = Vector2.zero;
        coachFill.anchorMax = new Vector2(0f, 1f);
        coachFill.offsetMin = coachFill.offsetMax = Vector2.zero;
        var fillImg = fill.GetComponent<Image>();
        fillImg.color = AccentColor;
        fillImg.raycastTarget = false;

        coachPanel.gameObject.SetActive(false);
    }

    void SetCoachBar(float t) => coachFill.anchorMax = new Vector2(Mathf.Clamp01(t), 1f);

    /// <summary>Fit the panel to the body text; the Next button takes the bottom-right corner.</summary>
    void LayoutCoach(bool withNext)
    {
        float bodyW = CoachW - 44f - (withNext ? 150f : 0f);
        float bodyH = coachBody.GetPreferredValues(coachBody.text, bodyW, 0f).y;
        coachBody.rectTransform.sizeDelta = new Vector2(bodyW, bodyH + 4f);
        float h = 82f + Mathf.Max(bodyH, withNext ? 50f : 0f) + 24f;
        coachPanel.sizeDelta = new Vector2(CoachW, h);
    }

    void RenderCoachStep(CoachStep s, float progress)
    {
        var (number, total) = StepNumber(TutorialStep);
        string meter = s.meter && progress > 0f ? $"   {Mathf.RoundToInt(Mathf.Clamp01(progress) * 100f)}%" : "";
        string tag = $"STEP {number} OF {total}  /  {s.chapter}{meter}";
        string key = tag + "|" + TutorialStep;
        if (key == coachRendered) return;
        bool firstDraw = coachRendered == null || !coachRendered.EndsWith("|" + TutorialStep);
        coachRendered = key;

        coachTag.text = tag;
        if (!firstDraw) return; // only the meter moved

        bool withNext = s.goal == CoachGoal.Next;
        coachBg.color = CoachFill;
        coachTitle.color = AccentColor;
        coachTitle.text = s.title;
        coachBody.text = VRModeManager.Active ? s.vr : s.desktop;
        coachNext.gameObject.SetActive(withNext);
        coachSkip.gameObject.SetActive(!withNext);
        LayoutCoach(withNext);
        SetCoachBar((number - 1) / (float)total);
    }

    /// <summary>Shown in the Tutorial level while building; out of the way of menus,
    /// the studio, the submit flow and other modal panels.</summary>
    bool CoachVisible =>
        TutorialActive && bm != null && bm.SessionStarted && !MenuOpen && !InteriorModalOpen
        && submitState == SubmissionState.Idle;

    void UpdateCoach()
    {
        if (coachPanel == null || bm == null) return;
        bool show = CoachVisible || (InTutorialLevel && Time.unscaledTime < coachDoneUntil && bm.SessionStarted && !MenuOpen
                                     && submitState == SubmissionState.Idle);
        if (coachPanel.gameObject.activeSelf != show) coachPanel.gameObject.SetActive(show);
        // desktop: the brief and the Undo history open top left; slide right, clear of them
        // (the headset opens both in the middle, in front of the HUD)
        bool leftPanel = !VRModeManager.Active && ((clientBrief != null && clientBrief.Visible) || HistoryOpen);
        coachPanel.anchoredPosition = new Vector2(leftPanel ? 180f : 0f, CoachTop);
        if (furnitureHintBackground != null) // keep the furniture hint line clear of the coach
            furnitureHintBackground.rectTransform.anchoredPosition =
                new Vector2(0f, show ? CoachTop - coachPanel.sizeDelta.y - 10f : HintTop);

        if (!TutorialActive || !bm.SessionStarted || MenuOpen) return;
        HookCoachVR();
        if (Time.unscaledTime < coachDoneUntil) return; // holding the "Done" beat

        int at = NextStepFrom(TutorialStep); // a step for the other platform: pass over it
        if (at != TutorialStep) { TutorialStep = at; if (!TutorialActive) return; }
        if (coachShown != TutorialStep) BeginCoachStep();

        var step = CoachSteps[TutorialStep];
        SampleCoachInputs(step.goal);
        float progress = CoachProgress(step.goal);
        if (progress >= 1f) CompleteCoachStep(false);
        else if (show) RenderCoachStep(step, progress);
    }

    void UpdateTutorial()
    {
        UpdateCoach();
        ApplyToolLocks();
    }
}
