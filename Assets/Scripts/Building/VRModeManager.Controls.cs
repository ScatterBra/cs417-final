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
    ClientBriefPanel brief;
    bool briefWasVisible, kitWasOpen, panelBeforeKit;
    readonly List<TrackedDeviceGraphicRaycaster> stowedRaycasters = new();
    readonly List<(CurveVisualController visual, float maxLength, float restLength)> rayVisuals = new();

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
                rayVisuals.Add((visual, visual.maxVisualCurveDistance, visual.restingVisualLineLength));
    }

    void UpdateRayVisualScale(float rigScale)
    {
        foreach (var (visual, maxLength, restLength) in rayVisuals)
        {
            visual.maxVisualCurveDistance = maxLength * rigScale;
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
        controlPanel.SetParent(rig, false);
        controlPanel.sizeDelta = new Vector2(1600f, 900f);
        controlPanel.pivot = new Vector2(0.5f, 0.5f);
        controlPanel.localScale = Vector3.one * (uiWidth / 1600f);
        if (!canvas.TryGetComponent<TrackedDeviceGraphicRaycaster>(out _))
            canvas.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
        controlGroup = canvasGo.AddComponent<CanvasGroup>();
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
        controlPanel.SetPositionAndRotation(head.position + yaw * new Vector3(0f, -.14f, 1.05f) * playerScale,
            yaw * Quaternion.Euler(8f, 0f, 0f));
        RefreshControlLegend();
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
    }

    void RefreshControlLegend()
    {
        if (controllerLegend == null) return;
        string mode = tabletop ? "Left stick: pan   Right stick: orbit / zoom   Click right stick: recenter" :
            "Left stick: walk   Right stick: snap turn   Grip: grab tool   Trigger: use held tool";
        string walls = grid != null && grid.WallSeeThrough ? "see-through" : "solid";
        controllerLegend.text = "Trigger: point and select   A: rotate   B: place   Right grip: cancel\n" +
            $"Y: controls   X: walls ({walls})   Left Menu: build / walk   Click left stick: furniture\n" + mode;
    }
}
