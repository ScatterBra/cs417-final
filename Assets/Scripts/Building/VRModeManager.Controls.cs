using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.UI;

public partial class VRModeManager
{
    RectTransform controlPanel;
    CanvasGroup controlGroup;
    TMP_Text controllerLegend;
    bool previousModal, previousTabletop, headLocated;
    const float PanelDistance = 1.05f;
    const float PanelLiftSpeed = .7f; // player metres per second
    float panelHeightOffset = -.14f;
    bool adjustingPanelHeight;
    ClientBriefPanel brief;
    bool briefWasVisible, kitWasOpen, panelBeforeKit;
    readonly List<TrackedDeviceGraphicRaycaster> stowedRaycasters = new();
    NearFarInteractor[] uiPointers;
    QuestUIHover[] hoverFrames;
    readonly List<(NearFarInteractor ray, CurveVisualController visual, float maxLength, float restLength)> rayVisuals = new();

    public bool ControlPanelVisible => controlGroup != null && controlGroup.blocksRaycasts;
    bool PanelRequired => GameUI.InteriorPanelOpen || ClientBriefPanel.ModalOpen ||
        (GameUI.Instance != null && GameUI.Instance.MenuOpen);

    void ConfigureUIInput()
    {
        // XRI can create its module while the desktop event system still has its
        // own active module. Only one may dispatch pointer input on the headset.
        var es = EventSystem.current ?? FindFirstObjectByType<EventSystem>();
        if (es == null) es = new GameObject("EventSystem").AddComponent<EventSystem>();
        var xr = es.GetComponent<XRUIInputModule>();
        foreach (var module in es.GetComponents<BaseInputModule>())
            if (module != xr) module.enabled = false;
        if (xr == null) xr = es.gameObject.AddComponent<XRUIInputModule>();
        xr.uiCamera = xrCam;
        xr.enableXRInput = true;
        xr.enabled = true;
        foreach (var ray in origin.GetComponentsInChildren<NearFarInteractor>(true))
        {
            ray.enableUIInteraction = true;
            if (ray.isActiveAndEnabled) xr.RegisterInteractor(ray);
        }
    }

    void CacheRayVisuals()
    {
        foreach (var ray in origin.GetComponentsInChildren<NearFarInteractor>(true))
            foreach (var visual in ray.GetComponentsInChildren<CurveVisualController>(true))
                rayVisuals.Add((ray, visual, visual.maxVisualCurveDistance, visual.restingVisualLineLength));
    }

    void UpdateRayVisualScale(float rigScale)
    {
        foreach (var (ray, visual, maxLength, restLength) in rayVisuals)
        {
            float reach = maxLength * rigScale;
            if (ControlPanelVisible && ray.isActiveAndEnabled && ray.TryGetCurrentUIRaycastResult(out var hit))
            {
                var lineOrigin = visual.lineOriginTransform != null ? visual.lineOriginTransform : ray.curveOrigin;
                reach = Mathf.Max(reach, Vector3.Distance(lineOrigin.position, hit.worldPosition));
            }
            visual.maxVisualCurveDistance = reach;
            visual.restingVisualLineLength = Mathf.Max(0.7f, restLength) * rigScale;
        }
    }

    IEnumerator SetupWorldSpaceUI()
    {
        yield return null; // GameUI and the client brief build their canvases in Start.
        var canvasGo = GameObject.Find("GameCanvas");
        if (canvasGo == null) yield break;
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = xrCam;
        controlPanel = (RectTransform)canvas.transform;
        foreach (var (caster, _) in casters)
            if (caster is QuestUIInteractionCaster uiCaster) uiCaster.Panel = controlPanel;
        controlPanel.SetParent(rig, false);
        controlPanel.sizeDelta = new Vector2(1600f, 900f);
        controlPanel.pivot = new Vector2(0.5f, 0.5f);
        controlPanel.localScale = Vector3.one * (uiWidth / 1600f);
        if (!canvas.TryGetComponent<TrackedDeviceGraphicRaycaster>(out _))
            canvas.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
        controlGroup = canvasGo.AddComponent<CanvasGroup>();
        uiPointers = origin.GetComponentsInChildren<NearFarInteractor>(true);
        hoverFrames = new QuestUIHover[uiPointers.Length];
        brief = FindFirstObjectByType<ClientBriefPanel>();
        if (brief != null && brief.Canvas != null) AttachToPanel(brief.Canvas);

        // Keep the button map outside the authored HUD, including on its title screen.
        controllerLegend = GameUI.Instance.MakeLabel(controlPanel, "", 23f,
            new Vector2(0f, 503f), new Vector2(1550f, 100f));
        controllerLegend.raycastTarget = false;
        controllerLegend.outlineWidth = .18f;
        controllerLegend.outlineColor = Color.black;
        previousModal = PanelRequired;
        previousTabletop = tabletop;
        briefWasVisible = brief != null && brief.Visible;
        headLocated = InputSystem.GetDevice<XRHMD>()?.isTracked.isPressed == true;
        ShowControlPanel();
    }

    // The brief and evaluation UI can also create their own canvases after startup.
    public void AttachToPanel(Canvas canvas)
    {
        var parent = controlPanel;
        if (parent == null)
        {
            var gameCanvas = GameObject.Find("GameCanvas");
            if (gameCanvas == null) return;
            parent = (RectTransform)gameCanvas.transform;
        }
        int order = canvas.sortingOrder;
        var rt = (RectTransform)canvas.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(.5f, .5f);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        rt.localRotation = Quaternion.identity;
        rt.anchoredPosition3D = Vector3.zero;
        rt.localScale = Vector3.one;
        canvas.worldCamera = xrCam;
        canvas.overrideSorting = true;
        canvas.sortingOrder = order;
        if (canvas.GetComponent<GraphicRaycaster>() != null &&
            !canvas.TryGetComponent<TrackedDeviceGraphicRaycaster>(out _))
            canvas.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
    }

    public void ShowControlPanel()
    {
        if (controlPanel == null) return;
        foreach (var caster in stowedRaycasters)
            if (caster != null) caster.enabled = true;
        stowedRaycasters.Clear();
        controlGroup.alpha = 1;
        controlGroup.interactable = controlGroup.blocksRaycasts = true;
        // Anchor when summoned. Turning the head now leaves the panel still, so
        // players can look at its edges and hold a ray steady on a small control.
        var head = xrCam.transform;
        var yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
        float playerScale = rig.lossyScale.x;
        controlPanel.SetPositionAndRotation(head.position + yaw * new Vector3(0f, panelHeightOffset, PanelDistance) * playerScale,
            Quaternion.Euler(PanelPitch(), head.eulerAngles.y, 0f));
        RefreshControlLegend();
    }

    float PanelPitch() => -Mathf.Atan2(panelHeightOffset, PanelDistance) * Mathf.Rad2Deg;

    // Tap Y to show/hide. Holding it makes the vertical stick move the panel
    // independently of walking, tabletop zoom, and the player's physical height.
    bool HandlePanelInput(bool modal, float dt)
    {
        if (controlPanel == null) return false;
        if (btnY.IsPressed())
        {
            float stick = rightStick.ReadValue<Vector2>().y;
            if (Mathf.Abs(stick) > stickDeadzone)
            {
                if (!adjustingPanelHeight) ShowControlPanel();
                adjustingPanelHeight = true;
                AdjustPanelHeight(stick, dt);
            }
            return true;
        }
        if (!btnY.WasReleasedThisFrame()) return false;
        if (adjustingPanelHeight) SuppressHeldSticks();
        else ToggleControlPanel(modal);
        adjustingPanelHeight = false;
        return true;
    }

    void AdjustPanelHeight(float stick, float dt)
    {
        float speed = Mathf.Sign(stick) * Mathf.InverseLerp(stickDeadzone, 1f, Mathf.Abs(stick));
        float next = Mathf.Clamp(panelHeightOffset + speed * PanelLiftSpeed * dt, -1.5f, 2f);
        controlPanel.position += Vector3.up * ((next - panelHeightOffset) * rig.lossyScale.x);
        panelHeightOffset = next;
        controlPanel.rotation = Quaternion.Euler(PanelPitch(), controlPanel.eulerAngles.y, 0f);
    }

    void ToggleControlPanel(bool modal)
    {
        if (controlPanel == null) return;
        if (modal || !ControlPanelVisible ||
            Vector3.Angle(xrCam.transform.forward, controlPanel.position - xrCam.transform.position) > 50f)
        {
            ShowControlPanel();
            return;
        }
        StowControlPanel();
    }

    void StowControlPanel()
    {
        controlGroup.alpha = 0;
        controlGroup.interactable = controlGroup.blocksRaycasts = false;
        // Sorting-override canvases stop uGUI's ancestor-filter walk. Stow
        // their raycasters too, so an invisible brief cannot receive a click.
        foreach (var caster in controlPanel.GetComponentsInChildren<TrackedDeviceGraphicRaycaster>(true))
            if (caster.enabled)
            {
                caster.enabled = false;
                stowedRaycasters.Add(caster);
            }
    }

    void LateUpdate()
    {
        if (controlPanel == null) return;
        bool modal = PanelRequired;
        bool briefVisible = brief != null && brief.Visible;
        bool kitOpen = FinishInspectionKit.IsOpen;
        bool tracked = InputSystem.GetDevice<XRHMD>()?.isTracked.isPressed == true;
        if (kitOpen && !kitWasOpen)
        {
            panelBeforeKit = ControlPanelVisible;
            StowControlPanel();
        }
        else if ((!kitOpen && kitWasOpen && panelBeforeKit) || (!previousModal && modal) ||
            (!briefWasVisible && briefVisible && !kitOpen) ||
            ((tracked && !headLocated || previousTabletop != tabletop) && ControlPanelVisible))
            ShowControlPanel();
        kitWasOpen = kitOpen;
        briefWasVisible = briefVisible;
        headLocated = tracked;
        previousModal = modal;
        previousTabletop = tabletop;
        UpdateUIHover();
        UpdateRayVisualScale(rig.lossyScale.x);
    }

    void UpdateUIHover()
    {
        if (uiPointers == null) return;
        for (int i = 0; i < uiPointers.Length; i++)
        {
            var pointer = uiPointers[i];
            GameObject hit = ControlPanelVisible && pointer != null && pointer.isActiveAndEnabled &&
                pointer.TryGetCurrentUIRaycastResult(out var result) ? result.gameObject : null;
            if (hoverFrames[i] == null)
            {
                if (hit == null) continue;
                var frame = new GameObject("Controller hover", typeof(RectTransform), typeof(CanvasRenderer), typeof(QuestUIHover));
                frame.transform.SetParent(controlPanel, false);
                hoverFrames[i] = frame.GetComponent<QuestUIHover>();
            }
            hoverFrames[i].Show(hit);
        }
    }

    void RefreshControlLegend()
    {
        if (controllerLegend == null) return;
        string mode = tabletop ? "Left stick: pan   Right stick: orbit / zoom   Click right stick: recenter" :
            "Left stick: walk   Right stick: snap turn   Trigger: door / held tool   Grip: grab tool";
        string walls = grid != null && grid.WallSeeThrough ? "see-through" : "solid";
        controllerLegend.text = "Trigger: point and select   A: rotate   B: place   Right grip: cancel\n" +
            $"Y: controls   Hold Y + right stick up/down: panel height   X: walls ({walls})\n" +
            "Left Menu: build / walk   Click left stick: furniture   " + mode;
    }
}
