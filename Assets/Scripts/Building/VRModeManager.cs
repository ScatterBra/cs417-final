using System.Collections;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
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
    public float menuRoomRadius = 4f;
    public Color menuRoomColor = new Color(0.07f, 0.08f, 0.10f, 1f);
    public Color menuFloorColor = new Color(0.13f, 0.15f, 0.18f, 1f);

    [Header("Turning")]
    [Tooltip("Tabletop orbit speed, degrees per second at full stick.")]
    public float orbitSpeed = 90f;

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
    GameObject menuRoom;
    RectTransform hudRt;
    bool menuPageShown, menuTurning;
    // menu lobby: while a menu page is open the player is parked far from the scene
    static readonly Vector3 LobbyPosition = new Vector3(0f, -20000f, 0f);
    bool inLobby, savedLocomotion, savedCC;
    Vector3 savedRigPos;
    Quaternion savedRigRot;
    CameraClearFlags savedClear;
    Color savedBackground;
    float menuYaw, menuSettleUntil;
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

        CreateActions();

        // walk mode: smooth (continuous) turning instead of the starter rig's snap turn
        foreach (var m in o.GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets.ControllerInputActionManager>(true))
            m.smoothTurnEnabled = true;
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
        if (GameUI.InteriorModalOpen) return;
        if (menu.WasPressedThisFrame() && walk != null && (bm == null || bm.SessionStarted))
            walk.Toggle(); // WalkController calls back into BeginWalk / BeginTabletop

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
            if (btnX.WasPressedThisFrame()) bm.StepLevel(-1);
            if (btnY.WasPressedThisFrame()) bm.StepLevel(1);
        }
        SyncPivotToLevel();

        if (rightStickClick.WasPressedThisFrame()) Recenter();

        // Right stick left/right: smooth orbit around the model centre.
        Vector2 rs = rightStick.ReadValue<Vector2>();
        if (Mathf.Abs(rs.x) > stickDeadzone && Mathf.Abs(rs.x) >= Mathf.Abs(rs.y))
        {
            float k = (Mathf.Abs(rs.x) - stickDeadzone) / (1f - stickDeadzone); // ease in from the deadzone
            rig.RotateAround(pivot, Vector3.up, -Mathf.Sign(rs.x) * k * orbitSpeed * dt);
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

            BuildMenuRoom();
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
    void BuildMenuRoom()
    {
        menuRoom = new GameObject("VR Menu Room");
        menuRoom.transform.SetParent(rig, false); // rig space = player metres at any scale

        var dome = Shape(PrimitiveType.Sphere, menuRoomColor, true);
        dome.SetParent(menuRoom.transform, false);
        dome.localScale = Vector3.one * (menuRoomRadius * 2f);

        var floor = Shape(PrimitiveType.Cylinder, menuFloorColor, false);
        floor.SetParent(menuRoom.transform, false);
        floor.localScale = new Vector3(menuRoomRadius * 1.9f, 0.005f, menuRoomRadius * 1.9f);
        menuRoom.SetActive(false);
    }

    static Transform Shape(PrimitiveType type, Color color, bool inside)
    {
        var go = GameObject.CreatePrimitive(type);
        Destroy(go.GetComponent<Collider>()); // never catches the controller ray or the walker
        var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        mat.SetColor("_BaseColor", color);
        if (inside) mat.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Front);
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return go.transform;
    }

    void LateUpdate()
    {
        if (menuRoom == null || hudRt == null) return;
        var ui = GameUI.Instance;
        bool menuPage = ui != null && (ui.MenuOpen || GameUI.StudioOpen);
        if (menuPage != menuPageShown)
        {
            menuPageShown = menuPage;
            menuRoom.SetActive(menuPage);
            if (menuPage)
            {
                EnterLobby();
                hudRt.SetParent(rig, false);
                hudRt.localScale = Vector3.one * (menuScreenWidth / 1600f);
                menuSettleUntil = Time.unscaledTime + 1.5f; // snap while tracking wakes up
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
    }

    /// <summary>Park the player in an empty lobby far below the scene, at 1:1 scale, with
    /// the camera's far plane just past the room. Nothing of the plot, the city or the
    /// sky can show through, however big the tabletop rig was.</summary>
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
        xrCam.farClipPlane = menuRoomRadius * 2f + 2f;
        savedClear = xrCam.clearFlags;
        savedBackground = xrCam.backgroundColor;
        xrCam.clearFlags = CameraClearFlags.SolidColor; // plain room colour even past the dome
        xrCam.backgroundColor = menuRoomColor;
        rig.position = LobbyPosition;
    }

    /// <summary>Back to the plot exactly as it was; in build mode the model is
    /// re-centred in front of wherever the player now faces.</summary>
    void LeaveLobby()
    {
        if (!inLobby) return;
        inLobby = false;
        rig.SetPositionAndRotation(savedRigPos, savedRigRot);
        xrCam.clearFlags = savedClear;
        xrCam.backgroundColor = savedBackground;
        if (rigCC != null) rigCC.enabled = savedCC;
        if (locomotion != null) locomotion.SetActive(savedLocomotion);
        if (tabletop) Recenter(); // also restores the tabletop scale and clip planes
        else SetScale(1f);
    }

    /// <summary>The menu screen hangs straight ahead at eye height, inside a room centred
    /// on the player. It holds still while you look around it (steady to read and to
    /// aim the ray at), and swings round only when you turn well away. During the first
    /// moments after it opens it snaps to the head, because the headset pose may not be
    /// tracked yet on the very first frames.</summary>
    void PlaceMenuScreen()
    {
        Vector3 headLocal = rig.InverseTransformPoint(xrCam.transform.position);
        if (headLocal.y < 0.6f) headLocal.y = 1.5f; // pose not tracked yet: assume standing eye height
        Vector3 fwd = rig.InverseTransformDirection(xrCam.transform.forward);
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        float headYaw = Quaternion.LookRotation(fwd.normalized).eulerAngles.y;

        // the room always surrounds the player (it is plain, so following is invisible)
        menuRoom.transform.localPosition = new Vector3(headLocal.x, 0f, headLocal.z);
        menuRoom.transform.GetChild(0).localPosition = Vector3.up * headLocal.y;

        bool settling = Time.unscaledTime < menuSettleUntil;
        float delta = Mathf.Abs(Mathf.DeltaAngle(menuYaw, headYaw));
        if (settling) { menuYaw = headYaw; menuTurning = false; }
        else
        {
            if (delta > 45f) menuTurning = true;
            if (menuTurning)
            {
                menuYaw = Mathf.LerpAngle(menuYaw, headYaw, 1f - Mathf.Exp(-5f * Time.unscaledDeltaTime));
                if (delta < 2f) menuTurning = false;
            }
        }
        Quaternion yaw = Quaternion.Euler(0f, menuYaw, 0f);
        Vector3 target = headLocal + yaw * Vector3.forward * menuScreenDistance;
        hudRt.localPosition = settling ? target
            : Vector3.Lerp(hudRt.localPosition, target, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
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
