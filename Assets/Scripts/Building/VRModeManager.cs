using System.Collections;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.UI;
using UnityEngine.XR.Management;

/// <summary>
/// VR front end for the builder. Two phases:
/// <list type="bullet">
/// <item><b>Tabletop (build)</b>: the XR Origin is scaled up, so the house reads as a
/// miniature model at waist height, seen from above like the desktop iso camera.
/// The world itself is never scaled, so all grid maths stays untouched.</item>
/// <item><b>Walk (interior)</b>: the rig returns to 1:1 inside the house and the XRI
/// Starter locomotion (move / turn / teleport / gravity) takes over.</item>
/// </list>
/// Bootstraps itself when the scene has an XR Origin and an XR loader is running;
/// without a headset the XR Origin is switched off and the desktop iso camera is used.
///
/// Controls — right trigger: build (same as a click/tap) · right grip: cancel ·
/// A: rotate · B: confirm · left menu: switch build / walk.
/// Tabletop only — left stick: pan · right stick ←/→: orbit 90° · right stick ↑/↓: zoom ·
/// X / Y: level down / up · right stick click: recenter · left stick click: furniture catalog.
/// </summary>
public class VRModeManager : MonoBehaviour
{
    /// <summary>Controller actions the player performed, for the controller lessons
    /// (<see cref="VRControllerLessons"/>). The float is an amount where it matters:
    /// seconds of panning, degrees of orbit, zoom (log of the scale change).</summary>
    public enum ControllerAction { PressUI, Pan, Orbit, Zoom, Recenter, LevelUp, LevelDown, WalkToggle }
    public event System.Action<ControllerAction, float> Performed;
    void Raise(ControllerAction a, float amount = 1f) => Performed?.Invoke(a, amount);

    public static VRModeManager Instance { get; private set; }
    public static bool Active => Instance != null && Instance.isActiveAndEnabled;

    [Header("Tabletop (build phase)")]
    public float startScale = 18f;
    public float minScale = 4f;
    public float maxScale = 40f;
    [Tooltip("Height of the model above the real floor, in player metres.")]
    public float tableHeight = 0.75f;
    [Tooltip("Horizontal distance from the head to the model centre, in player metres.")]
    public float viewDistance = 0.9f;
    public float zoomRate = 1.2f;
    [Tooltip("Pan speed in player metres per second.")]
    public float panSpeed = 0.6f;
    public float stickDeadzone = 0.25f;

    [Header("HUD: every UI panel is fixed to the view (player metres)")]
    [Tooltip("How far in front of the eyes the HUD sits. Keep it short so walls you stand next to don't cut through it.")]
    public float hudDistance = 0.5f;
    [Tooltip("Width of the 1600x900 HUD at that distance. 0.7 m at 0.5 m covers about 70 degrees.")]
    public float hudWidth = 0.7f;

    [Header("Menu pages: a big screen in a quiet room (player metres)")]
    [Tooltip("Home, level select and studio pages hang on a fixed screen in a dark room; the 3D model is hidden.")]
    public float menuScreenDistance = 1.8f;
    public float menuScreenWidth = 2.6f;

    [Header("Controller ray")]
    [Tooltip("Ray thickness compared with the XRI default.")]
    public float rayWidthBoost = 2.5f;

    [Header("Turning")]
    [Tooltip("Tabletop orbit speed, degrees per second at full stick.")]
    public float orbitSpeed = 45f;
    [Tooltip("Walk-mode smooth turn speed, degrees per second at full stick.")]
    public float walkTurnSpeed = 45f;

    [Header("Build-mode range (tabletop)")]
    [Tooltip("How far past the edge of the plot the model centre can be panned, in grid cells.")]
    public float panMarginCells = 2f;
    [Tooltip("How far the head may wander from the plot edge, in player metres (walking around the table).")]
    public float headMargin = 1.5f;

    XROrigin origin;
    Transform rig;
    Camera xrCam;
    GameObject locomotion;
    CharacterController rigCC;
    NearFarInteractor rightRay;
    Transform rightHand;
    readonly List<(CurveInteractionCaster caster, float baseDistance)> casters = new();
    float camNear, camFar;

    GridSystem grid;
    BuildManager bm;
    WalkController walk;

    bool tabletop;
    float scale = 1f;
    Vector3 pivot;
    float pivotLevelY;

    // menu pages hide the world behind an opaque dark room around the head
    RectTransform hudRt;
    bool menuPageShown;
    float nextDimScan;
    readonly List<UnityEngine.UI.Image> dimScan = new();
    // menu lobby: while a menu page is open the player is parked far from the scene
    // Far enough that the 10 m camera range never reaches the scene, close enough to the
    // origin that float precision stays sub-millimetre (at -20000 it was ~2 mm, which
    // made everything in the lobby shimmer).
    static readonly Vector3 LobbyPosition = new Vector3(0f, -1000f, 0f);
    bool inLobby, savedLocomotion, savedCC;
    Vector3 savedRigPos;
    Quaternion savedRigRot;
    float menuSettleUntil;
    Vector2 plotMin, plotMax; // world XZ of the plot, for the build-mode range

    InputAction trigger, grip, leftStick, rightStick, rightStickClick, catalogToggle, btnA, btnB, btnX, btnY, menu;

    // ---------------------------------------------------------------- bootstrap

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        // Runs after the scene's Awake but before any Start, so BuildManager /
        // WalkController see the headset camera when they cache Camera.main.
        var o = FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include);
        if (o == null || Instance != null) return;

        var mgr = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
        bool xrRunning = mgr != null && mgr.activeLoader != null;
        if (!xrRunning)
        {
            o.gameObject.SetActive(false); // desktop: keep the iso camera as the only camera
            return;
        }
        new GameObject("VRModeManager").AddComponent<VRModeManager>().Init(o);
    }

    void Init(XROrigin o)
    {
        Instance = this;
        origin = o;
        rig = o.transform;
        o.gameObject.SetActive(true);
        xrCam = o.Camera;
        camNear = xrCam.nearClipPlane;
        camFar = xrCam.farClipPlane;

        // Retire the desktop camera(s) so Camera.main resolves to the headset.
        foreach (var c in FindObjectsByType<Camera>(FindObjectsSortMode.None))
            if (c != xrCam && c.CompareTag("MainCamera")) c.gameObject.SetActive(false);

        var loc = rig.Find("Locomotion");
        locomotion = loc != null ? loc.gameObject : null;
        rigCC = o.GetComponent<CharacterController>();

        foreach (var nf in o.GetComponentsInChildren<NearFarInteractor>(true))
            if (nf.handedness == InteractorHandedness.Right || (rightRay == null && nf.name.Contains("Right")))
                rightRay = nf;
        var rh = FindChildRecursive(rig, "Right Controller");
        rightHand = rh != null ? rh : (rightRay != null ? rightRay.transform : null);

        foreach (var c in o.GetComponentsInChildren<CurveInteractionCaster>(true))
            casters.Add((c, c.castDistance));
        SetupRayVisuals(o);

        CreateActions();

        // walk mode: smooth (continuous) turning instead of the starter rig's snap turn
        foreach (var m in o.GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets.ControllerInputActionManager>(true))
            m.smoothTurnEnabled = true;
        foreach (var turn in o.GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning.ContinuousTurnProvider>(true))
            turn.turnSpeed = walkTurnSpeed;
    }

    void CreateActions()
    {
        trigger = Button("<XRController>{RightHand}/{TriggerButton}");
        grip = Button("<XRController>{RightHand}/{GripButton}");
        btnA = Button("<XRController>{RightHand}/{PrimaryButton}");
        btnB = Button("<XRController>{RightHand}/{SecondaryButton}");
        btnX = Button("<XRController>{LeftHand}/{PrimaryButton}");
        btnY = Button("<XRController>{LeftHand}/{SecondaryButton}");
        menu = Button("<XRController>{LeftHand}/{MenuButton}");
        rightStickClick = Button("<XRController>{RightHand}/{Primary2DAxisClick}");
        catalogToggle = Button("<XRController>{LeftHand}/{Primary2DAxisClick}");
        leftStick = new InputAction(type: InputActionType.Value, binding: "<XRController>{LeftHand}/{Primary2DAxis}", expectedControlType: "Vector2");
        rightStick = new InputAction(type: InputActionType.Value, binding: "<XRController>{RightHand}/{Primary2DAxis}", expectedControlType: "Vector2");
        leftStick.Enable();
        rightStick.Enable();
    }

    static InputAction Button(string path)
    {
        var a = new InputAction(type: InputActionType.Button, binding: path);
        a.Enable();
        return a;
    }

    void Start()
    {
        grid = FindFirstObjectByType<GridSystem>();
        bm = FindFirstObjectByType<BuildManager>();
        walk = FindFirstObjectByType<WalkController>();

        pivot = grid != null
            ? grid.transform.position + new Vector3(grid.width * grid.cellSize * 0.5f, 0f, grid.height * grid.cellSize * 0.5f)
            : rig.position;
        pivotLevelY = pivot.y;
        if (grid != null)
        {
            Vector3 g = grid.transform.position;
            plotMin = new Vector2(g.x, g.z);
            plotMax = plotMin + new Vector2(grid.width, grid.height) * grid.cellSize;
        }
        else plotMin = plotMax = new Vector2(pivot.x, pivot.z);
        scale = startScale;
        BeginTabletop();
        StartCoroutine(SetupWorldSpaceUI());
        gameObject.AddComponent<VRControllerLessons>().Init(this, bm);
        VRControlsCard.Create(FindChildRecursive(rig, "Left Controller"), xrCam, rig, () => tabletop);
    }

    void OnDestroy()
    {
        foreach (var a in new[] { trigger, grip, leftStick, rightStick, rightStickClick, catalogToggle, btnA, btnB, btnX, btnY, menu })
            a?.Dispose();
        if (Instance == this) Instance = null;
    }

    // ---------------------------------------------------------------- phases

    /// <summary>Build phase: giant rig over a miniature house.</summary>
    public void BeginTabletop()
    {
        tabletop = true;
        if (locomotion != null) locomotion.SetActive(false);
        if (rigCC != null) rigCC.enabled = false;
        Recenter();
    }

    /// <summary>Interior phase: 1:1 rig standing on <paramref name="floorPoint"/>.</summary>
    public void BeginWalk(Vector3 floorPoint)
    {
        tabletop = false;
        SetScale(1f);
        PlaceHead(floorPoint, floorPoint.y);
        if (rigCC != null) rigCC.enabled = true;
        if (locomotion != null) locomotion.SetActive(true);
    }

    /// <summary>The rig root (feet) — WalkController exposes this as the walker.</summary>
    public Transform RigTransform => rig;

    /// <summary>Put the model straight in front of the player at table height.</summary>
    void Recenter()
    {
        SyncPivotToLevel();
        SetScale(scale);
        float headYaw = xrCam.transform.eulerAngles.y;
        Vector3 fwd = Quaternion.Euler(0f, headYaw, 0f) * Vector3.forward;
        PlaceHead(pivot - fwd * (viewDistance * scale), pivot.y - tableHeight * scale);
    }

    /// <summary>Move the rig so the head lands above <paramref name="headXZ"/> and the
    /// rig floor sits at <paramref name="floorY"/>.</summary>
    void PlaceHead(Vector3 headXZ, float floorY)
    {
        Vector3 headOffset = xrCam.transform.position - rig.position;
        headOffset.y = 0f;
        rig.position = new Vector3(headXZ.x - headOffset.x, floorY, headXZ.z - headOffset.z);
    }

    void SetScale(float s)
    {
        rig.localScale = Vector3.one * s;
        xrCam.nearClipPlane = camNear * s;
        xrCam.farClipPlane = camFar * Mathf.Max(1f, s);
        foreach (var (caster, baseDistance) in casters)
            if (caster != null) caster.castDistance = baseDistance * s;
        // line widths are in world units: without this the ray gets s times thinner
        foreach (var (props, start, end) in rayWidths)
        {
            props.startWidth = start * s;
            props.endWidth = end * s;
        }
        foreach (var (curve, resting) in rayLengths)
            if (curve != null) curve.restingVisualLineLength = resting * s;
    }

    // ---------------------------------------------------------------- controller ray

    readonly List<(LineProperties props, float start, float end)> rayWidths = new();
    readonly List<(CurveVisualController curve, float resting)> rayLengths = new();

    /// <summary>Thicker controller rays, kept the same size for the player at any rig
    /// scale (see SetScale). Colours stay the XRI defaults.</summary>
    void SetupRayVisuals(XROrigin o)
    {
        foreach (var curve in o.GetComponentsInChildren<CurveVisualController>(true))
        {
            foreach (var p in new[] { curve.noValidHitProperties, curve.hoverHitProperties, curve.uiHitProperties,
                                      curve.selectHitProperties, curve.uiPressHitProperties })
            {
                if (p == null) continue;
                p.adjustWidth = true;
                rayWidths.Add((p, Mathf.Max(p.startWidth, 0.004f) * rayWidthBoost, Mathf.Max(p.endWidth, 0.003f) * rayWidthBoost));
            }
            rayLengths.Add((curve, curve.restingVisualLineLength));
        }
    }

    void SyncPivotToLevel()
    {
        if (grid == null || bm == null) return;
        float y = grid.transform.position.y + grid.LevelBaseY(bm.currentLevel);
        float dy = y - pivotLevelY;
        if (Mathf.Abs(dy) < 0.0001f) return;
        pivot.y += dy;
        pivotLevelY = y;
        rig.position += Vector3.up * dy; // ride up/down with the edited storey
    }

    // ---------------------------------------------------------------- input

    void Update()
    {
        if (inLobby) return; // menu pages: the rig is parked in the lobby, sticks do nothing
        if (trigger.WasPressedThisFrame() && rightRay != null && rightRay.TryGetCurrentUIRaycastResult(out _))
            Raise(ControllerAction.PressUI);
        if (GameUI.InteriorModalOpen) return;
        if (menu.WasPressedThisFrame() && walk != null && (bm == null || bm.SessionStarted))
        {
            walk.Toggle(); // WalkController calls back into BeginWalk / BeginTabletop
            Raise(ControllerAction.WalkToggle);
        }

        if (bm != null && bm.SessionStarted)
        {
            if (catalogToggle.WasPressedThisFrame() && GameUI.Instance != null)
                GameUI.Instance.ToggleCatalog(true);
            if (btnA.WasPressedThisFrame()) bm.RotatePlacement();
            if (btnB.WasPressedThisFrame()) bm.ConfirmPlacement();
            if (grip.WasPressedThisFrame() && bm.ShowPlacementControls) bm.CancelPlacement();
        }

        if (!tabletop) return;

        float dt = Time.deltaTime;

        if (bm != null && bm.SessionStarted)
        {
            if (btnX.WasPressedThisFrame()) { bm.StepLevel(-1); Raise(ControllerAction.LevelDown); }
            if (btnY.WasPressedThisFrame()) { bm.StepLevel(1); Raise(ControllerAction.LevelUp); }
        }
        SyncPivotToLevel();

        if (rightStickClick.WasPressedThisFrame()) { Recenter(); Raise(ControllerAction.Recenter); }

        // Right stick left/right: smooth orbit around the model centre.
        Vector2 rs = rightStick.ReadValue<Vector2>();
        if (Mathf.Abs(rs.x) > stickDeadzone && Mathf.Abs(rs.x) >= Mathf.Abs(rs.y))
        {
            float k = (Mathf.Abs(rs.x) - stickDeadzone) / (1f - stickDeadzone); // ease in from the deadzone
            rig.RotateAround(pivot, Vector3.up, -Mathf.Sign(rs.x) * k * orbitSpeed * dt);
            Raise(ControllerAction.Orbit, k * orbitSpeed * dt);
        }

        // Right stick ↑/↓: zoom = rescale the rig around the model centre.
        if (Mathf.Abs(rs.y) > stickDeadzone && Mathf.Abs(rs.y) > Mathf.Abs(rs.x))
        {
            float newScale = Mathf.Clamp(scale * Mathf.Exp(-rs.y * zoomRate * dt), minScale, maxScale);
            float k = newScale / scale;
            if (!Mathf.Approximately(k, 1f))
            {
                rig.position = pivot + (rig.position - pivot) * k;
                scale = newScale;
                SetScale(scale);
                Raise(ControllerAction.Zoom, Mathf.Abs(Mathf.Log(k)));
            }
        }

        // Left stick: pan, relative to where the head is facing; the model centre
        // stays over the plot (plus a small margin) so it can't be lost.
        Vector2 ls = leftStick.ReadValue<Vector2>();
        if (ls.sqrMagnitude > stickDeadzone * stickDeadzone)
        {
            Quaternion yawRot = Quaternion.Euler(0f, xrCam.transform.eulerAngles.y, 0f);
            Vector3 delta = yawRot * new Vector3(ls.x, 0f, ls.y) * (panSpeed * scale * dt);
            Vector3 next = ClampToPlot(pivot + delta, panMarginCells * (grid != null ? grid.cellSize : 1f));
            delta = next - pivot;
            rig.position += delta;
            pivot += delta;
            Raise(ControllerAction.Pan, dt);
        }
        KeepHeadInRange();
    }

    Vector3 ClampToPlot(Vector3 p, float margin)
    {
        p.x = Mathf.Clamp(p.x, plotMin.x - margin, plotMax.x + margin);
        p.z = Mathf.Clamp(p.z, plotMin.y - margin, plotMax.y + margin);
        return p;
    }

    /// <summary>Build mode: if the player physically walks too far from the table
    /// (each real step is scale-times bigger here), the rig slides them back to the edge.</summary>
    void KeepHeadInRange()
    {
        Vector3 head = xrCam.transform.position;
        float reach = (viewDistance + headMargin) * scale; // standing distance + room to walk round
        Vector3 nearest = ClampToPlot(head, 0f);
        Vector3 away = head - nearest;
        away.y = 0f;
        float d = away.magnitude;
        if (d > reach) rig.position -= away * ((d - reach) / d);
    }

    /// <summary>Build pointer for BuildManager: right-hand ray + trigger.
    /// <paramref name="overUI"/> is true while the ray is on the menu panel.</summary>
    public bool TryGetBuildPointer(out Ray ray, out bool press, out bool pressedNow,
        out bool releasedNow, out bool cancelNow, out bool overUI)
    {
        ray = default;
        press = trigger.IsPressed();
        pressedNow = trigger.WasPressedThisFrame();
        releasedNow = trigger.WasReleasedThisFrame();
        cancelNow = grip.WasPressedThisFrame();
        overUI = rightRay != null && rightRay.TryGetCurrentUIRaycastResult(out _);

        Transform o = rightRay != null && rightRay.curveOrigin != null ? rightRay.curveOrigin : rightHand;
        if (o == null || !o.gameObject.activeInHierarchy) return false;
        ray = new Ray(o.position, o.forward);
        return true;
    }

    // ---------------------------------------------------------------- UI

    /// <summary>GameUI builds a Screen Space Overlay canvas, which a headset can't
    /// show. Turn it into a HUD fixed in front of the eyes (it moves with the head,
    /// like a screen) and let the controller rays click it.</summary>
    IEnumerator SetupWorldSpaceUI()
    {
        yield return null; // GameUI.Start has created its canvas and EventSystem by now

        var canvasGo = GameObject.Find("GameCanvas");
        if (canvasGo != null)
        {
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = xrCam;
            var rt = (RectTransform)canvas.transform;
            // head-locked HUD: a child of the headset camera, like a screen in front of the eyes
            rt.SetParent(xrCam.transform, false);
            rt.sizeDelta = new Vector2(1600f, 900f); // GameUI's CanvasScaler reference resolution
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.localScale = Vector3.one * (hudWidth / 1600f);
            rt.localPosition = new Vector3(0f, 0f, hudDistance);
            rt.localRotation = Quaternion.identity;
            hudRt = rt;
            if (canvasGo.GetComponent<TrackedDeviceGraphicRaycaster>() == null)
                canvasGo.AddComponent<TrackedDeviceGraphicRaycaster>();

            // Submit and client-choice controls share the wrist panel in VR.
            var brief = FindFirstObjectByType<ClientBriefPanel>();
            if (brief != null && brief.Canvas != null)
            {
                var panel = (RectTransform)brief.Canvas.transform;
                panel.SetParent(rt, false);
                panel.anchorMin = Vector2.zero;
                panel.anchorMax = Vector2.one;
                panel.offsetMin = panel.offsetMax = Vector2.zero;
                panel.localScale = Vector3.one;
                brief.Canvas.worldCamera = xrCam;
                brief.Canvas.overrideSorting = true;
                brief.Canvas.sortingOrder = 50;
                if (panel.GetComponent<TrackedDeviceGraphicRaycaster>() == null)
                    panel.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
            }
        }

        var es = EventSystem.current;
        if (es != null && es.GetComponent<XRUIInputModule>() == null)
        {
            var old = es.GetComponent<InputSystemUIInputModule>();
            if (old != null) DestroyImmediate(old);
            var xrModule = es.gameObject.AddComponent<XRUIInputModule>();
            xrModule.enableXRInput = true;
            xrModule.enableMouseInput = true; // the desktop mirror stays clickable
        }
    }

    /// <summary>The menu room: a dark inside-out sphere with a floor disc, so the home
    /// screen, level select and studio pages feel like a quiet room with one big screen
    /// instead of a panel floating over the plot. Hidden during play.</summary>
    void LateUpdate()
    {
        if (hudRt == null) return;
        var ui = GameUI.Instance;
        bool menuPage = ui != null && (ui.MenuOpen || GameUI.StudioOpen);
        if (menuPage != menuPageShown)
        {
            menuPageShown = menuPage;
            if (menuPage)
            {
                EnterLobby();
                hudRt.SetParent(rig, false);
                hudRt.localScale = Vector3.one * (menuScreenWidth / 1600f);
                menuSettleUntil = Time.unscaledTime + 0.6f; // place it while tracking wakes up
            }
            else
            {
                LeaveLobby();
                // back to play: the same canvas becomes the head-locked HUD again
                hudRt.SetParent(xrCam.transform, false);
                hudRt.localScale = Vector3.one * (hudWidth / 1600f);
                hudRt.localPosition = new Vector3(0f, 0f, hudDistance);
                hudRt.localRotation = Quaternion.identity;
            }
        }
        if (menuPage && rightStickClick.WasPressedThisFrame())
            menuSettleUntil = Time.unscaledTime + 0.1f; // right stick click: bring the menu back in front
        if (menuPage) PlaceMenuScreen();
        else if (Time.unscaledTime >= nextDimScan)
        {
            nextDimScan = Time.unscaledTime + 0.25f;
            ClearScreenDims();
        }
    }

    /// <summary>Desktop popups (tutorial card, reset dialog, client report...) sit on a
    /// full-screen dark veil. In the headset the HUD covers only part of the view, so
    /// that veil shows up as a dark box with hard edges. Make such veils invisible;
    /// they keep blocking clicks, so the popup still works the same way. Popups are
    /// created on the fly, hence the light periodic scan.</summary>
    void ClearScreenDims()
    {
        hudRt.GetComponentsInChildren(true, dimScan);
        foreach (var img in dimScan)
        {
            if (img.sprite != null || img.color.a <= 0f || img.color.a > 0.9f) continue;
            var c = img.color;
            if (Mathf.Max(c.r, c.g, c.b) > 0.25f) continue; // only dark veils, not panels
            var r = img.rectTransform;
            if (r.anchorMin != Vector2.zero || r.anchorMax != Vector2.one
                || r.offsetMin != Vector2.zero || r.offsetMax != Vector2.zero) continue; // full-screen only
            c.a = 0f;
            img.color = c;
        }
        dimScan.Clear();
    }

    /// <summary>Park the player in empty space far below the scene, at 1:1 scale, with
    /// the camera's far plane just past the menu. Only the sky and the floating menu are
    /// left, however big the tabletop rig was.</summary>
    void EnterLobby()
    {
        if (inLobby) return;
        inLobby = true;
        savedRigPos = rig.position;
        savedRigRot = rig.rotation;
        savedLocomotion = locomotion != null && locomotion.activeSelf;
        savedCC = rigCC != null && rigCC.enabled;
        if (locomotion != null) locomotion.SetActive(false); // no gravity / moving in the lobby
        if (rigCC != null) rigCC.enabled = false;
        SetScale(1f);
        xrCam.farClipPlane = menuScreenDistance * 2f + 2f; // only the menu and the sky
        rig.position = LobbyPosition;
    }

    /// <summary>Back to the plot exactly as it was; in build mode the model is
    /// re-centred in front of wherever the player now faces.</summary>
    void LeaveLobby()
    {
        if (!inLobby) return;
        inLobby = false;
        rig.SetPositionAndRotation(savedRigPos, savedRigRot);
        if (rigCC != null) rigCC.enabled = savedCC;
        if (locomotion != null) locomotion.SetActive(savedLocomotion);
        if (tabletop) Recenter(); // also restores the tabletop scale and clip planes
        else SetScale(1f);
    }

    /// <summary>The menu screen hangs straight ahead at eye height, inside a round room
    /// around the player. It is placed while the menu settles (the headset pose may not be
    /// tracked on the very first frames) and then left completely still: moving it every
    /// frame after the head made it shake, because the head pose is refreshed again just
    /// before rendering, after this script has run. Right stick click places it again.</summary>
    void PlaceMenuScreen()
    {
        if (Time.unscaledTime >= menuSettleUntil) return; // locked in place

        Vector3 headLocal = rig.InverseTransformPoint(xrCam.transform.position);
        if (headLocal.y < 0.6f) headLocal.y = 1.5f; // pose not tracked yet: assume standing eye height
        Vector3 fwd = rig.InverseTransformDirection(xrCam.transform.forward);
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        Quaternion yaw = Quaternion.LookRotation(fwd.normalized, Vector3.up);

        hudRt.localPosition = headLocal + yaw * Vector3.forward * menuScreenDistance;
        hudRt.localRotation = yaw;
    }

    static Transform FindChildRecursive(Transform t, string name)
    {
        foreach (Transform c in t)
        {
            if (c.name == name) return c;
            var r = FindChildRecursive(c, name);
            if (r != null) return r;
        }
        return null;
    }
}
