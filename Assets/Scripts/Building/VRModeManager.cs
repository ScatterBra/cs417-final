using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
using UnityEngine.XR.Management;

/// <summary>
/// VR front end for the builder. Two phases:
/// <list type="bullet">
/// <item><b>Tabletop (build)</b>: the XR Origin is scaled up, so the house reads as a
/// miniature model at waist height, seen from above like the desktop iso camera.
/// The world itself is never scaled, so all grid maths stays untouched.</item>
/// <item><b>Walk (interior)</b>: the rig returns to 1:1 inside the house. The left
/// stick moves the collision capsule relative to the headset; the right stick snap-turns.</item>
/// </list>
/// Bootstraps itself when the scene has an XR Origin and an XR loader is running;
/// without a headset the XR Origin is switched off and the desktop iso camera is used.
///
/// Controls — right trigger: build (same as a click/tap) · right grip: cancel ·
/// A: rotate · B: confirm · left menu: switch build / walk.
/// Tabletop — left stick: pan · right stick ←/→: orbit 30° · right stick ↑/↓: zoom.
/// X: toggle wall visibility · Y: toggle/recall controls · right stick click: recenter ·
/// left stick click: furniture catalog. The panel has floor up/down buttons.
/// </summary>
public partial class VRModeManager : MonoBehaviour
{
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
    public float zoomRate = 0.9f;
    [Tooltip("Pan speed in player metres per second.")]
    public float panSpeed = 0.45f;
    public float stickDeadzone = 0.18f;

    [Header("UI panel (player metres)")]
    public float uiWidth = 1.2f;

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
    bool orbitLatched;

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
        ConfigureQuestMotion();

        foreach (var nf in o.GetComponentsInChildren<NearFarInteractor>(true))
            if (nf.handedness == InteractorHandedness.Right || (rightRay == null && nf.name.Contains("Right")))
                rightRay = nf;
        var rh = FindChildRecursive(rig, "Right Controller");
        rightHand = rh != null ? rh : (rightRay != null ? rightRay.transform : null);

        foreach (var c in o.GetComponentsInChildren<CurveInteractionCaster>(true))
            casters.Add((c, c.castDistance));

        ConfigureUIInput();
        CacheRayVisuals();
        CreateActions();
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

        scale = startScale;
        BeginTabletop();
        StartCoroutine(SetupWorldSpaceUI());
    }

    void OnDestroy()
    {
        if (grid != null && grid.WallSeeThrough) grid.SetWallSeeThrough(false);
        foreach (var a in new[] { trigger, grip, leftStick, rightStick, rightStickClick, catalogToggle, btnA, btnB, btnX, btnY, menu })
            a?.Dispose();
        if (Instance == this) Instance = null;
    }

    // ---------------------------------------------------------------- phases

    /// <summary>Build phase: giant rig over a miniature house.</summary>
    public void BeginTabletop()
    {
        tabletop = true;
        if (rigCC != null) rigCC.enabled = false;
        SuppressHeldSticks();
        Recenter();
    }

    /// <summary>Interior phase: 1:1 rig standing on <paramref name="floorPoint"/>.</summary>
    public void BeginWalk(Vector3 floorPoint)
    {
        tabletop = false;
        if (rigCC != null) rigCC.enabled = false;
        SetScale(1f);
        PlaceHead(floorPoint, floorPoint.y);
        if (rigCC != null)
        {
            UpdateWalkCapsule();
            rigCC.enabled = true;
        }
        fallSpeed = 0f;
        lastWalkEntry = floorPoint;
        SuppressHeldSticks();
    }

    /// <summary>The rig root (feet) — WalkController exposes this as the walker.</summary>
    public Transform RigTransform => rig;

    /// <summary>Put the model straight in front of the player at table height.</summary>
    void Recenter()
    {
        pivot = grid != null
            ? grid.transform.TransformPoint(new Vector3(grid.width * grid.cellSize * 0.5f,
                grid.LevelBaseY(bm != null ? bm.currentLevel : 0), grid.height * grid.cellSize * 0.5f))
            : rig.position;
        pivotLevelY = pivot.y;
        SetScale(scale);
        float headYaw = xrCam.transform.eulerAngles.y;
        Vector3 fwd = Quaternion.Euler(0f, headYaw, 0f) * Vector3.forward;
        float eyeHeight = rig.InverseTransformPoint(xrCam.transform.position).y;
        // Leave a seated viewer room to look down on the model, too.
        float surfaceHeight = eyeHeight > .3f ? Mathf.Min(tableHeight, eyeHeight - .3f) : tableHeight;
        PlaceHead(pivot - fwd * (viewDistance * scale), pivot.y - surfaceHeight * scale);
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
        UpdateRayVisualScale(s);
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
        float dt = Mathf.Min(Time.deltaTime, .05f);
        bool modal = PanelRequired;
        if (HandlePanelInput(modal, Mathf.Min(Time.unscaledDeltaTime, .05f))) return;
        if (bm != null && bm.SessionStarted && btnX.WasPressedThisFrame() && grid != null)
        {
            grid.SetWallSeeThrough(!grid.WallSeeThrough);
            GameUI.Instance?.ShowToast(grid.WallSeeThrough ? "Wall X-ray on" : "Walls solid");
            RefreshControlLegend();
        }
        if (ClientTourDirector.Active)
        {
            if (btnB.WasPressedThisFrame()) ClientTourDirector.Instance.Skip();
            return;
        }
        if (modal || TourCamera.Active) return;
        if (FinishInspectionKit.IsOpen)
        {
            // The inspection bench is physical. Players can walk up to the
            // tools, grab them with grip and operate them with the trigger.
            if (btnB.WasPressedThisFrame()) FinishInspectionKit.Toggle(GameUI.Instance);
            else if (!tabletop) UpdateWalkMotion(dt);
            return;
        }
        if (menu.WasPressedThisFrame() && walk != null && bm != null && bm.SessionStarted)
            walk.Toggle(); // WalkController calls back into BeginWalk / BeginTabletop

        if (bm != null && bm.SessionStarted)
        {
            if (catalogToggle.WasPressedThisFrame() && GameUI.Instance != null)
            {
                bool hiddenCatalog = !ControlPanelVisible && GameUI.Instance.FurnitureCatalogVisible;
                ShowControlPanel();
                if (!hiddenCatalog) GameUI.Instance.ToggleCatalog(true);
            }
            if (bm.ShowPlacementControls && (rightRay == null || (!rightRay.hasSelection && !rightRay.hasHover)))
            {
                if (btnA.WasPressedThisFrame()) bm.RotatePlacement();
                if (btnB.WasPressedThisFrame()) bm.ConfirmPlacement();
                if (grip.WasPressedThisFrame()) bm.CancelPlacement();
            }
        }

        if (ControlPanelVisible && rightRay != null && rightRay.TryGetCurrentUIRaycastResult(out var uiHit) &&
            uiHit.gameObject.GetComponentInParent<UnityEngine.UI.ScrollRect>() != null)
            return;

        if (!tabletop)
        {
            UpdateWalkMotion(dt);
            return;
        }

        SyncPivotToLevel();

        if (rightStickClick.WasPressedThisFrame()) RecenterTable();

        UpdateTabletopMotion(dt);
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
        overUI = PanelRequired || FinishInspectionKit.IsOpen || (rightRay != null && (rightRay.hasSelection ||
            rightRay.hasHover || (ControlPanelVisible && rightRay.TryGetCurrentUIRaycastResult(out _))));

        Transform o = rightRay != null && rightRay.curveOrigin != null ? rightRay.curveOrigin : rightHand;
        var controller = UnityEngine.InputSystem.XR.XRController.rightHand;
        if (controller == null || !controller.isTracked.isPressed || o == null || !o.gameObject.activeInHierarchy)
            return false;
        ray = new Ray(o.position, o.forward);
        return true;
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
