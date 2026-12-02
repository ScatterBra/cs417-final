using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>One hand-held finish inspection tool, with the same action on desktop and XR.</summary>
public sealed class FinishInspectionTool : MonoBehaviour
{
    public enum Kind { Mirror, Lens, Ultraviolet }

    public Kind Type { get; private set; }
    public bool HandHeld => DesktopHeld || (grab != null && grab.isSelected);
    public bool DesktopHeld { get; private set; }
    public bool LampOn { get; private set; }
    public bool Frozen { get; private set; }
    public int Magnification { get; private set; } = 2;
    public RenderTexture Image { get; private set; }
    public Renderer Window { get; private set; }

    FinishInspectionKit kit;
    XRGrabInteractable grab;
    Camera optics;
    Material glass;
    Vector3 mount;
    float nextCapture;
    bool returnPending;
    bool hasFrame;

    internal void SetUp(FinishInspectionKit owner, Kind kind, Vector3 restPosition, Renderer window)
    {
        kit = owner;
        Type = kind;
        Window = window;
        mount = restPosition;
        var rb = gameObject.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        var handle = gameObject.AddComponent<BoxCollider>();
        handle.center = new Vector3(0f, 0.045f, 0f);
        handle.size = kind == Kind.Ultraviolet ? new Vector3(.075f,.09f,.17f) : new Vector3(.19f,.28f,.055f);
        grab = gameObject.AddComponent<XRGrabInteractable>();
        grab.movementType = XRGrabInteractable.MovementType.Kinematic;
        grab.throwOnDetach = false;
        grab.useDynamicAttach = true;
        grab.selectEntered.AddListener(_ => { returnPending = false; nextCapture = 0; kit.Describe(this); });
        grab.selectExited.AddListener(_ => returnPending = true);
        grab.activated.AddListener(_ => Use());
        if (Window != null)
        {
            glass = GridSystem.CreateUnlitMaterial(Color.white);
            Window.sharedMaterial = glass;
        }
        Stow();
    }

    internal void TakeDesktop()
    {
        DesktopHeld = true;
        returnPending = false;
        nextCapture = 0;
        kit.Describe(this);
    }

    public void Use()
    {
        if (!HandHeld) return;
        switch (Type)
        {
            case Kind.Mirror: Frozen = !Frozen; break;
            case Kind.Lens: Magnification = Magnification == 2 ? 4 : 2; break;
            case Kind.Ultraviolet: LampOn = !LampOn; break;
        }
        nextCapture = 0f;
        kit.Describe(this);
    }

    internal void Stow()
    {
        if (grab != null && grab.isSelected) return;
        DesktopHeld = false;
        returnPending = false;
        LampOn = Frozen = false;
        transform.SetLocalPositionAndRotation(mount, Quaternion.identity);
    }

    internal void Tick(Camera eye)
    {
        if (returnPending && !HandHeld) Stow();
        if (Window == null || (Frozen && hasFrame) || Time.unscaledTime < nextCapture) return;
        if (!HandHeld && Vector3.SqrMagnitude(Window.transform.position - eye.transform.position) > 4f) return;
        float shelfInterval = Type == Kind.Mirror ? .85f : 1.1f;
        nextCapture = Time.unscaledTime + (HandHeld ? 1f/18f : shelfInterval);
        Capture(eye);
    }

    // A mirror is a window viewed from a reflected eye. The asymmetric frustum keeps
    // a reflection fixed to the room when the player's head moves off the mirror axis.
    public void Capture(Camera eye)
    {
        if (Window == null || eye == null) return;
        Transform pane = Window.transform;
        Vector3 front = -pane.forward;
        Vector3 toEye = eye.transform.position - pane.position;
        float distance = Vector3.Dot(toEye, front);
        if (distance <= .015f) return;
        if (optics == null) CreateCamera();
        optics.cullingMask = eye.cullingMask & ~(1 << 5);
        optics.clearFlags = eye.clearFlags == CameraClearFlags.Skybox ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
        optics.backgroundColor = eye.backgroundColor;
        float halfWidth = .5f * Mathf.Abs(pane.lossyScale.x);
        float halfHeight = .5f * Mathf.Abs(pane.lossyScale.y);
        float far = Mathf.Max(eye.farClipPlane, distance + 5f);
        float near = distance + .002f;
        if (Type == Kind.Mirror)
        {
            Vector3 virtualEye = eye.transform.position - 2f * distance * front;
            optics.transform.SetPositionAndRotation(virtualEye, Quaternion.LookRotation(front, pane.up));
            Vector3 center = optics.transform.InverseTransformPoint(pane.position);
            float scale = near / distance;
            optics.projectionMatrix = Matrix4x4.Frustum((center.x - halfWidth) * scale, (center.x + halfWidth) * scale,
                (center.y - halfHeight) * scale, (center.y + halfHeight) * scale, near, far);
        }
        else
        {
            // Restrict the source field of view to the aperture divided by the optical power.
            optics.transform.SetPositionAndRotation(eye.transform.position, Quaternion.LookRotation(pane.position - eye.transform.position, pane.up));
            near = toEye.magnitude + .002f;
            optics.projectionMatrix = Matrix4x4.Perspective(2f * Mathf.Atan(halfHeight / (toEye.magnitude * Magnification)) * Mathf.Rad2Deg,
                halfWidth / halfHeight, near, far);
        }
        kit.HideGlass(true);
        try
        {
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = Image };
            RenderPipeline.SubmitRenderRequest(optics, request);
            hasFrame = true;
        }
        finally { kit.HideGlass(false); }
    }

    void CreateCamera()
    {
        var cameraObject = new GameObject("Finish " + Type + " camera");
        cameraObject.transform.SetParent(kit.transform, false);
        optics = cameraObject.AddComponent<Camera>();
        optics.enabled = false;
        optics.allowHDR = optics.allowMSAA = false;
        var data = optics.GetUniversalAdditionalCameraData();
        data.allowXRRendering = data.renderShadows = false;
        data.requiresColorTexture = data.requiresDepthTexture = false;
        Image = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32) { name = "Finish " + Type };
        Image.Create();
        optics.targetTexture = Image;
        glass.SetTexture("_BaseMap", Image);
        if (Type == Kind.Mirror)
        {
            glass.SetTextureScale("_BaseMap", new Vector2(-1f, 1f));
            glass.SetTextureOffset("_BaseMap", new Vector2(1f, 0f));
        }
    }

    void OnDestroy()
    {
        if (optics != null) optics.targetTexture = null;
        if (Image != null) { Image.Release(); FinishInspectionKit.Dispose(Image); }
        if (glass != null) FinishInspectionKit.Dispose(glass);
    }
}
