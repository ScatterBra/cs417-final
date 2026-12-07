using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>A furniture finish workbench opened from the decor catalog, at walk scale.</summary>
public sealed class FinishInspectionKit : MonoBehaviour
{
    static FinishInspectionKit active;
    public static bool IsOpen => active != null;
    public FinishInspectionTool[] Tools { get; private set; }
    public Renderer OilLabel { get; private set; }
    public Renderer WaxLabel { get; private set; }
    readonly List<Material> owned = new();
    readonly List<(CanvasGroup group, bool added, float alpha, bool interactable, bool rays)> hudState = new();
    GameUI ui;
    WalkController walk;
    Camera eye;
    RectTransform hud;
    TMP_Text hint;
    FinishInspectionTool desktop;
    bool enteredWalk;
    bool movedWalker;
    Vector3 previousFeet;
    const float BenchDistance = 1.18f;
    float handAngle;
    float previousNear;
    Canvas briefCanvas;
    bool briefVisible;

    public static void Toggle(GameUI ui)
    {
        if (active != null) { active.Close(); return; }
        if (ui == null) return;
        var walk = FindFirstObjectByType<WalkController>();
        var camera = Camera.main;
        if (walk == null || camera == null) return;
        bool enter = !walk.Walking;
        if (enter) walk.Toggle();
        if (!walk.Walking) return;
        var kit = new GameObject("Furniture Finish Workbench").AddComponent<FinishInspectionKit>();
        active = kit;
        kit.ui = ui;
        kit.walk = walk;
        kit.eye = camera;
        kit.enteredWalk = enter;
        kit.previousNear = camera.nearClipPlane;
        if (!VRModeManager.Active) camera.nearClipPlane = Mathf.Min(.045f,camera.nearClipPlane);
        kit.StartCoroutine(kit.Open());
    }

    IEnumerator Open()
    {
        // Desktop walking sets the camera in Update. Anchor the bench to the floor, so
        // the brief drop after entering a level cannot leave tools suspended in midair.
        yield return null;
        if (!walk.Walking) { Close(); yield break; }
        var forward = Quaternion.Euler(0f, eye.transform.eulerAngles.y, 0f);
        var build = FindFirstObjectByType<BuildManager>();
        if (build == null || build.grid == null) { Close(); yield break; }
        var grid = build.grid;
        int level = build.currentLevel;
        Vector3 feet = eye.transform.position;
        feet.y = grid.transform.position.y + grid.LevelBaseY(level);
        Physics.SyncTransforms();
        if (!FindClearSpace(grid,level,feet,forward,out var station))
        {
            ui.ShowToast("Make room for the finish bench on this floor.");
            Close();
            yield break;
        }
        previousFeet = walk.WalkerTransform.position;
        if (VRModeManager.Active) previousFeet = new Vector3(feet.x,previousFeet.y,feet.z);
        if ((station-feet).sqrMagnitude > .001f || enteredWalk)
        {
            MoveWalker(VRModeManager.Active ? station : station + Vector3.up * .02f);
            movedWalker = true;
        }
        var pos = station + forward * Vector3.forward * BenchDistance;
        transform.SetPositionAndRotation(pos, forward);
        BuildBench();
        var canvas = GameObject.Find("GameCanvas");
        if (canvas != null) BuildHud(canvas.transform);
    }

    // Furnished rooms can have walls between the camera and the intended table.
    // Prefer the player's current position, then the nearest unobstructed standing area.
    bool FindClearSpace(GridSystem grid,int level,Vector3 desired,Quaternion facing,out Vector3 station)
    {
        var hits = new Collider[24];
        bool RoomAt(Vector3 feet)
        {
            Vector3 bench = feet + facing * Vector3.forward * BenchDistance;
            bool OnFloor(Vector3 p) => grid.TryGetCellAt(p,out int x,out int z) && (level == 0 || grid.HasFloor(x,z,level));
            if (!OnFloor(feet) || !OnFloor(bench) || !OnFloor(bench+facing*Vector3.right*.62f) ||
                !OnFloor(bench-facing*Vector3.right*.62f)) return false;
            Vector3 center = (feet + bench) * .5f + Vector3.up * 1.08f;
            int count = Physics.OverlapBoxNonAlloc(center,new Vector3(.92f,.78f,1.05f),hits,facing,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return false;
            for (int i=0; i<count; i++)
                if (!hits[i].transform.IsChildOf(walk.WalkerTransform)) return false;
            return true;
        }
        station = desired;
        if (RoomAt(desired)) return true;
        float closest = float.PositiveInfinity;
        for (int x=0; x<grid.width; x++)
            for (int z=0; z<grid.height; z++)
            {
                var p = grid.transform.TransformPoint(new Vector3((x+.5f)*grid.cellSize,grid.LevelBaseY(level),(z+.5f)*grid.cellSize));
                float distance = (p-desired).sqrMagnitude;
                if (distance >= closest || !RoomAt(p)) continue;
                closest = distance;
                station = p;
            }
        return !float.IsInfinity(closest);
    }

    void MoveWalker(Vector3 feet)
    {
        if (VRModeManager.Active) { VRModeManager.Instance.BeginWalk(feet); return; }
        var walker = walk.WalkerTransform;
        var controller = walker.GetComponent<CharacterController>();
        eye.transform.position += feet - walker.position;
        controller.enabled = false;
        walker.position = feet;
        controller.enabled = true;
    }

    public void BuildBench()
    {
        var wood = Finish(new Color(.43f,.26f,.14f));
        var metal = Finish(new Color(.16f,.22f,.23f));
        var brass = Finish(new Color(.83f,.60f,.33f));
        var oak = Finish(new Color(.55f,.34f,.19f));
        var walnut = Finish(new Color(.27f,.16f,.11f));
        var grain = Resources.Load<Texture2D>("InspectionWoodgrain");
        oak.SetTexture("_BaseMap",grain);
        walnut.SetTexture("_BaseMap",grain);
        walnut.SetTextureOffset("_BaseMap",new Vector2(.21f,.31f));
        var purple = Finish(new Color(.57f,.34f,.84f));
        Box(transform,"Worktop",new Vector3(0,.93f,0),new Vector3(1.18f,.055f,.48f),wood);
        foreach (float x in new[]{-.49f,.49f})
            Box(transform,"Trestle",new Vector3(x,.46f,.04f),new Vector3(.055f,.92f,.36f),metal);
        Box(transform,"Panel support",new Vector3(0,1.10f,.14f),new Vector3(.94f,.31f,.04f),brass);
        Box(transform,"Oak sample",new Vector3(-.23f,1.15f,.104f),new Vector3(.45f,.28f,.032f),oak);
        Box(transform,"Waxed walnut sample",new Vector3(.23f,1.15f,.104f),new Vector3(.45f,.28f,.032f),walnut);
        OilLabel = Ink("InspectionRaking",-.23f,false);
        WaxLabel = Ink("InspectionUV",.23f,true);
        if (VRModeManager.Active)
        {
            var instructions = new GameObject("Quest tool controls").AddComponent<TextMeshPro>();
            instructions.transform.SetParent(transform, false);
            instructions.transform.localPosition = new Vector3(0f, 1.4f, .1f);
            instructions.rectTransform.sizeDelta = new Vector2(1.25f, .18f);
            instructions.fontSize = .36f;
            instructions.alignment = TextAlignmentOptions.Center;
            instructions.text = "Grip to pick up    Trigger to use\nY: controls    B: leave bench";
        }
        Tools = new FinishInspectionTool[3];
        for (int i = 0; i < Tools.Length; i++)
        {
            var type = (FinishInspectionTool.Kind)i;
            var root = new GameObject(type.ToString());
            root.transform.SetParent(transform,false);
            Renderer pane = null;
            if (type == FinishInspectionTool.Kind.Ultraviolet)
            {
                Box(root.transform,"Torch handle",Vector3.zero,new Vector3(.058f,.065f,.15f),metal);
                Box(root.transform,"UV emitter",new Vector3(0,0,.08f),new Vector3(.070f,.073f,.016f),purple);
            }
            else
            {
                Box(root.transform,"Handle",new Vector3(0,-.024f,0),new Vector3(.027f,.15f,.028f),wood);
                Box(root.transform,"Bezel",new Vector3(0,.10f,0),new Vector3(.184f,.166f,.024f),type == FinishInspectionTool.Kind.Mirror ? brass : metal);
                pane = Shape(root.transform,PrimitiveType.Quad,"Glass",new Vector3(0,.10f,-.013f),new Vector3(.165f,.146f,1f),metal);
            }
            var tool = root.AddComponent<FinishInspectionTool>();
            tool.SetUp(this,type,new Vector3((i-1)*.33f, type == FinishInspectionTool.Kind.Ultraviolet ? .994f : 1.05f,-.16f),pane);
            Tools[i] = tool;
        }
    }

    Renderer Ink(string resource, float x, bool uv)
    {
        var ink = new Material(Resources.Load<Shader>("Shaders/InspectionInk"));
        owned.Add(ink);
        ink.mainTexture = Resources.Load<Texture2D>(resource);
        ink.SetColor("_InkColor",uv ? new Color(.61f,1f,.86f) : new Color(1f,.86f,.50f));
        ink.SetFloat("_UVInk",uv ? 1f : 0f);
        ink.SetVector("_ViewDirection", transform.TransformDirection(new Vector3(.85f,.4f,-.55f).normalized));
        return Shape(transform,PrimitiveType.Quad,resource,new Vector3(x,1.15f,.086f),new Vector3(.42f,.104f,1f),ink);
    }

    Material Finish(Color color)
    {
        var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        mat.SetColor("_BaseColor",color);
        owned.Add(mat);
        return mat;
    }

    static void Box(Transform parent,string name, Vector3 pos, Vector3 scale, Material mat)
        => Shape(parent,PrimitiveType.Cube,name,pos,scale,mat);

    static Renderer Shape(Transform parent,PrimitiveType primitive,string name,Vector3 pos,Vector3 scale,Material mat)
    {
        var part = GameObject.CreatePrimitive(primitive);
        part.name = name;
        part.transform.SetParent(parent,false);
        part.transform.localPosition = pos;
        part.transform.localScale = scale;
        var collider = part.GetComponent<Collider>();
        collider.enabled = false;
        Dispose(collider);
        var renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = mat;
        return renderer;
    }

    void BuildHud(Transform canvas)
    {
        foreach (Transform child in canvas)
        {
            var group = child.GetComponent<CanvasGroup>();
            bool added = group == null;
            if (added) group = child.gameObject.AddComponent<CanvasGroup>();
            hudState.Add((group,added,group.alpha,group.interactable,group.blocksRaycasts));
            group.alpha = 0f;
            group.interactable = group.blocksRaycasts = false;
        }
        briefCanvas = FindFirstObjectByType<ClientBriefPanel>()?.Canvas;
        if (briefCanvas != null)
        {
            briefVisible = briefCanvas.enabled;
            briefCanvas.enabled = false;
        }
        hud = GameUI.MakePanel(canvas,new Vector2(.5f,0),new Vector2(.5f,0),new Vector2(0,18),new Vector2(1040,112));
        hud.name = "Finish inspection controls";
        bool xr = VRModeManager.Active;
        hint = ui.MakeLabel(hud,xr ? "Grip a tool, then trigger to use. Lean right to read the oak." :
            "Choose a tool. WASD moves, hold right mouse to look. View the oak from the right.",19,new Vector2(0,28),new Vector2(1016,36));
        hint.raycastTarget = false;
        if (!xr)
        {
            string[] names = {"1 Mirror","2 Lens","3 UV lamp"};
            for (int i = 0; i < Tools.Length; i++)
            {
                int index = i;
                ui.MakeButton(hud,names[i],new Vector2(-399 + 175*i,-20),new Vector2(165,49),()=>Take(index));
            }
            ui.MakeButton(hud,"Use (R)",new Vector2(124,-20),new Vector2(160,49),()=>desktop?.Use());
            ui.MakeButton(hud,"Stow",new Vector2(288,-20),new Vector2(144,49),()=>Take(-1));
        }
        ui.MakeButton(hud,"Close",new Vector2(xr ? 0 : 432,-20),new Vector2(130,49),Close);
    }

    void Take(int index)
    {
        desktop?.Stow();
        desktop = index < 0 ? null : Tools[index];
        handAngle = 0f;
        desktop?.TakeDesktop();
        if (desktop == null && hint != null) hint.text = "Tools returned. Move to the right of the oak to catch the hidden grain mark.";
    }

    internal void Describe(FinishInspectionTool tool)
    {
        if (hint == null) return;
        string action = VRModeManager.Active ? "Trigger" : "R";
        switch (tool.Type)
        {
            case FinishInspectionTool.Kind.Mirror:
                hint.text = tool.Frozen ? "Reflection held. " + action + " releases it." :
                    "Live mirror. " + action + " holds this reflection." + (VRModeManager.Active ? "" : " Q/E tilts it.");
                break;
            case FinishInspectionTool.Kind.Lens:
                hint.text = tool.Magnification + "x lens. Aim at a wood sample. " + action + " changes magnification.";
                break;
            case FinishInspectionTool.Kind.Ultraviolet:
                hint.text = "UV lamp " + (tool.LampOn ? "on" : "off") + ". Aim at the walnut on the right. " + action + " switches power.";
                break;
        }
    }

    void Update()
    {
        if (Tools == null) return;
        if (walk != null && !walk.Walking) { Close(); return; }
        var kb = Keyboard.current;
        if (kb == null || VRModeManager.Active) return;
        if (kb.escapeKey.wasPressedThisFrame) { Close(); return; }
        if (kb.digit1Key.wasPressedThisFrame) Take(0);
        if (kb.digit2Key.wasPressedThisFrame) Take(1);
        if (kb.digit3Key.wasPressedThisFrame) Take(2);
        if (kb.rKey.wasPressedThisFrame) desktop?.Use();
        if (desktop != null && desktop.Type == FinishInspectionTool.Kind.Mirror)
            handAngle = Mathf.Clamp(handAngle + ((kb.eKey.isPressed ? 1 : 0) - (kb.qKey.isPressed ? 1 : 0)) * 70f * Time.deltaTime,-70f,70f);
    }

    void LateUpdate()
    {
        if (Tools == null || eye == null) return;
        if (desktop != null)
        {
            Transform head = eye.transform;
            bool torch = desktop.Type == FinishInspectionTool.Kind.Ultraviolet;
            Vector3 hand = head.TransformPoint(torch ? new Vector3(.13f,-.13f,.28f) : new Vector3(0,-.102f,.36f));
            Quaternion orientation = torch ? Quaternion.LookRotation(head.position + head.forward - hand,head.up)
                : head.rotation * Quaternion.Euler(0,handAngle,0);
            desktop.transform.SetPositionAndRotation(hand,orientation);
        }
        UpdateInk();
        foreach (var tool in Tools) tool.Tick(eye);
    }

    public void UpdateInk()
    {
        var lamp = Tools[(int)FinishInspectionTool.Kind.Ultraviolet];
        var ink = WaxLabel.sharedMaterial;
        ink.SetFloat("_LampOn", lamp.HandHeld && lamp.LampOn ? 1f : 0f);
        ink.SetVector("_LampPosition",lamp.transform.TransformPoint(Vector3.forward * .09f));
        ink.SetVector("_LampDirection",lamp.transform.forward);
    }

    internal void HideGlass(bool hide)
    {
        foreach (var tool in Tools)
            if (tool != null && tool.Window != null) tool.Window.forceRenderingOff = hide;
    }

    void Close()
    {
        if (active == this) active = null;
        if (enteredWalk && walk != null && walk.Walking) walk.ExitWalk();
        else if (movedWalker && walk != null && walk.Walking) MoveWalker(previousFeet);
        gameObject.SetActive(false);
        Dispose(gameObject);
    }

    void OnDestroy()
    {
        if (active == this) active = null;
        if (eye != null && !VRModeManager.Active) eye.nearClipPlane = previousNear;
        if (hud != null) Dispose(hud.gameObject);
        foreach (var state in hudState)
        {
            if (state.group == null) continue;
            state.group.alpha = state.alpha;
            state.group.interactable = state.interactable;
            state.group.blocksRaycasts = state.rays;
            if (state.added) Dispose(state.group);
        }
        if (briefCanvas != null) briefCanvas.enabled = briefVisible;
        foreach (var material in owned) if (material != null) Dispose(material);
    }

    internal static void Dispose(Object item)
    {
        if (Application.isPlaying) Destroy(item);
        else DestroyImmediate(item);
    }
}
