using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>Batch Play Mode rendering check. Use a graphics device and omit -quit.</summary>
public static class FinishInspectionValidation
{
    const string RunKey = "UIKEA.Test.FinishInspection";
    const int TargetLayer = 30, PaneLayer = 29;
    static double deadline;
    static string output;
    static int stage;
    static BuildManager builder;
    static string folder;

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Run in Unity batch mode.");
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        SessionState.SetBool(RunKey,true);
        Watch();
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Watch()
    {
        if (!SessionState.GetBool(RunKey,false)) return;
        deadline = EditorApplication.timeSinceStartup + 130;
        stage = 0;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup < deadline && (!EditorApplication.isPlaying || Time.frameCount < 6)) return;
        try
        {
            if (EditorApplication.timeSinceStartup >= deadline) throw new TimeoutException("Finish inspection stage " + stage);
            if (stage == 0)
            {
                CheckRendering();
                builder = UnityEngine.Object.FindFirstObjectByType<BuildManager>();
                folder = Path.Combine(Path.GetTempPath(),"uikea-inspect-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                builder.saveSlot = Path.Combine(folder,"building_free");
                Click("Btn_FREE BUILD");
                GameUI.Instance.ToggleCatalog();
                Click("Btn_Inspect kit");
                Require(FinishInspectionKit.IsOpen && UnityEngine.Object.FindFirstObjectByType<WalkController>().Walking,"catalog opens the bench in the walkable scene");
                stage++;
                return;
            }
            if (stage == 1)
            {
                if (GameObject.Find("Finish inspection controls") == null) return;
                var kit = UnityEngine.Object.FindFirstObjectByType<FinishInspectionKit>();
                Require(!GameObject.Find("Btn_Wall").GetComponent<Button>().IsInteractable(),"construction toolbar cannot receive workbench input");
                if (!string.IsNullOrEmpty(output))
                {
                    var canvas = GameObject.Find("GameCanvas").GetComponent<Canvas>();
                    bool enabled = canvas.enabled;
                    var head = Camera.main.transform;
                    var previousPosition = head.position;
                    var previousRotation = head.rotation;
                    var worktop = kit.transform.TransformPoint(new Vector3(0,1.08f,0));
                    try
                    {
                        canvas.enabled = true;
                        AccessibilityPlayCheck.Capture(Path.Combine(output,"workbench-entry"));
                        // Frame the real bench and all three handles as a player looking down at the worktop.
                        head.position = kit.transform.TransformPoint(new Vector3(0,1.58f,-1.35f));
                        head.LookAt(worktop);
                        AccessibilityPlayCheck.Capture(Path.Combine(output,"workbench"));
                    }
                    finally { head.SetPositionAndRotation(previousPosition,previousRotation); canvas.enabled = enabled; }
                    var walker = UnityEngine.Object.FindFirstObjectByType<WalkController>().WalkerTransform;
                    foreach (var tool in kit.Tools)
                    {
                        var ray = tool.transform.position-head.position;
                        var hits = Physics.RaycastAll(head.position,ray.normalized,ray.magnitude-.08f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
                        foreach (var hit in hits)
                            Require(hit.transform.IsChildOf(kit.transform) || hit.transform.IsChildOf(walker),
                                tool.Type + " visibility from " + head.position + " to " + tool.transform.position + ", hit " + hit.transform.name + " at " + hit.point);
                        Debug.Log("Clear sightline to " + tool.Type);
                    }
                }
                Click("Btn_2 Lens");
                Click("Btn_Use (R)");
                Require(kit.Tools[1].DesktopHeld && kit.Tools[1].Magnification == 4,"desktop controls pick up the lens and change power");
                Click("Btn_Stow");
                Require(!kit.Tools[1].HandHeld,"stow returns lens to the bench");
                Click("Finish inspection controls/Btn_Close");
                stage++;
                return;
            }
            if (GameObject.Find("Finish inspection controls") != null) return;
            Require(!FinishInspectionKit.IsOpen && !UnityEngine.Object.FindFirstObjectByType<WalkController>().Walking &&
                GameObject.Find("Btn_Wall").GetComponent<Button>().IsInteractable(),"closing restores tabletop controls");
            Debug.Log("FINISH_INSPECTION_PASS");
            Finish(0);
        }
        catch (Exception ex) { Debug.LogException(ex); Finish(1); }
    }

    static void Click(string path) => GameObject.Find(path).GetComponent<Button>().onClick.Invoke();

    static void Finish(int status)
    {
        EditorApplication.update -= Tick;
        SessionState.SetBool(RunKey,false);
        if (builder != null && builder.SessionStarted) builder.EndSession();
        if (folder != null)
        {
            string autosave = Path.Combine(folder,"autosave_free.json");
            if (File.Exists(autosave)) File.Delete(autosave);
            if (Directory.GetFileSystemEntries(folder).Length == 0) Directory.Delete(folder);
        }
        EditorApplication.Exit(status);
    }

    public static void CheckRendering()
    {
        Require(SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null,"a real graphics device is available");
        output = Environment.GetEnvironmentVariable("UIKEA_FINISH_EVIDENCE");
        if (!string.IsNullOrEmpty(output)) Directory.CreateDirectory(output);
        var fixture = new GameObject("Temporary finish inspection rendering rig");
        fixture.transform.position = new Vector3(3000,3000,3000);
        var kit = fixture.AddComponent<FinishInspectionKit>();
        var red = GridSystem.CreateUnlitMaterial(Color.red);
        var blue = GridSystem.CreateUnlitMaterial(Color.blue);
        try
        {
            kit.BuildBench();
            var cameraObject = new GameObject("Inspection test eye");
            cameraObject.transform.SetParent(fixture.transform,false);
            var eye = cameraObject.AddComponent<Camera>();
            eye.enabled = false;
            eye.GetUniversalAdditionalCameraData().allowXRRendering = false;
            eye.clearFlags = CameraClearFlags.SolidColor;
            eye.backgroundColor = Color.black;
            eye.cullingMask = (1 << TargetLayer) | (1 << PaneLayer);
            eye.nearClipPlane = .015f;
            eye.farClipPlane = 10;
            eye.aspect = 1;
            eye.fieldOfView = 24;
            foreach (var tool in kit.Tools)
            {
                Require(tool.GetComponent<XRGrabInteractable>() != null && tool.GetComponent<Rigidbody>().isKinematic,
                    tool.Type + " is grabbable in XR");
                tool.Use();
                Require(!tool.Frozen && !tool.LampOn && tool.Magnification == 2,"action requires holding " + tool.Type);
            }

            var mirror = kit.Tools[0];
            mirror.transform.localPosition = new Vector3(0,3,0);
            mirror.Window.gameObject.layer = PaneLayer;
            Vector3 center = mirror.Window.transform.position;
            eye.transform.SetPositionAndRotation(center + Vector3.back * .48f,Quaternion.identity);
            var left = Target(fixture.transform,center + new Vector3(-.10f,0,-.88f),red);
            var right = Target(fixture.transform,center + new Vector3(.10f,0,-.88f),blue);
            mirror.SendMessage("TakeDesktop");
            mirror.Capture(eye);
            var seen = Read(eye,"mirror");
            float leftX = CenterOfColor(seen,true);
            float rightX = CenterOfColor(seen,false);
            Require(leftX >= 0 && rightX > leftX + 25,"reflected red and blue landmarks appear in mirror order");
            mirror.Use();
            Require(mirror.Frozen,"mirror trigger holds the reflection");
            mirror.Use();
            mirror.transform.Rotate(0,40,0);
            mirror.Capture(eye);
            var turned = ReadTexture(mirror.Image,null);
            Require(CenterOfColor(turned,true) < 0 && CenterOfColor(turned,false) < 0,"turning mirror changes what is reflected");
            mirror.Window.gameObject.layer = 0;
            left.SetActive(false);
            right.SetActive(false);

            var lens = kit.Tools[1];
            lens.transform.localPosition = new Vector3(0,3,0);
            center = lens.Window.transform.position;
            eye.transform.SetPositionAndRotation(center + Vector3.back * .48f,Quaternion.identity);
            var detail = Target(fixture.transform,center + Vector3.forward * .68f,blue);
            detail.transform.localScale = Vector3.one * .024f;
            lens.SendMessage("TakeDesktop");
            lens.Capture(eye);
            int low = BlueCount(ReadTexture(lens.Image,"lens-2x"));
            lens.Use();
            lens.Capture(eye);
            int high = BlueCount(ReadTexture(lens.Image,"lens-4x"));
            Require(low > 15 && high > low * 2,"real image grows with held lens power (" + low + " to " + high + " pixels)");
            detail.SetActive(false);

            CheckLabels(kit,eye);
            CheckNoren(fixture.transform,eye);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(fixture);
            UnityEngine.Object.DestroyImmediate(red);
            UnityEngine.Object.DestroyImmediate(blue);
        }
    }

    static void CheckNoren(Transform fixture, Camera eye)
    {
        var plot = new GameObject("Test window and curtain");
        plot.transform.SetParent(fixture,false);
        var grid = plot.AddComponent<GridSystem>();
        var item = grid.FindItem("Noren");
        Require(item != null && item.CatalogCategory == FurnitureCategory.Living && item.prefersWall,"Noren is an accessible Living catalog furnishing");
        var piece = grid.PlaceFurniture(item,4,4,0,0);
        Require(piece != null,"Noren placed through the furniture grid");
        var breeze = piece.GetComponentInChildren<NorenBreeze>();
        var fabric = breeze.transform.Find("Split linen").GetComponent<MeshRenderer>();
        fabric.gameObject.layer = TargetLayer;
        var block = new MaterialPropertyBlock();
        breeze.Refresh();
        fabric.GetPropertyBlock(block);
        float still = block.GetFloat("_Flutter");
        grid.TryGetCellAt(piece.transform.position,out int x,out int z);
        grid.PlaceWall(x,z,0,0,WallOpening.Window);
        breeze.Refresh();
        fabric.GetPropertyBlock(block);
        float draft = block.GetFloat("_Flutter");
        Require(still > 0 && draft > 2 * still,"adjacent same-level window increases breeze from " + still + " to " + draft);
        var center = fabric.bounds.center;
        LookAt(eye,center + Vector3.back * 2.0f,center);
        eye.cullingMask = 1 << TargetLayer;
        eye.fieldOfView = 46;
        var first = Read(eye,"noren-first");
        block.SetFloat("_Phase",3.25f);
        fabric.SetPropertyBlock(block);
        var second = Read(eye,"noren-second");
        int moving = ChangedPixels(first,second);
        block.SetFloat("_Flutter",0);
        fabric.SetPropertyBlock(block);
        first = Read(eye,null);
        block.SetFloat("_Phase",6.5f);
        fabric.SetPropertyBlock(block);
        int pinned = ChangedPixels(first,Read(eye,null));
        Require(moving > 400 && pinned < moving / 4,"scrolling noise distorts the printed pattern (" + moving + " changed pixels, " + pinned + " with flutter disabled)");
        grid.SetFurnitureFinish(piece,FurnitureFinish.Teal);
        breeze.Refresh();
        fabric.GetPropertyBlock(block);
        Require(block.GetColor("_BaseColor").g > block.GetColor("_BaseColor").r && block.GetFloat("_Flutter") == draft,"piece-specific dye and window flutter coexist");
        Read(eye,"noren-teal");
    }

    static int ChangedPixels(Color32[] a,Color32[] b)
    {
        int count = 0;
        for (int i=0; i<a.Length; i++)
            if (Mathf.Abs(a[i].r-b[i].r) + Mathf.Abs(a[i].g-b[i].g) + Mathf.Abs(a[i].b-b[i].b) > 65) count++;
        return count;
    }

    static void CheckLabels(FinishInspectionKit kit, Camera eye)
    {
        eye.cullingMask = 1 << TargetLayer;
        eye.fieldOfView = 38;
        var oil = kit.OilLabel;
        oil.gameObject.layer = TargetLayer;
        Vector3 spot = oil.transform.position;
        LookAt(eye,spot + Vector3.back * .65f,spot);
        int direct = Bright(Read(eye,"oak-front"));
        Vector3 rake = oil.sharedMaterial.GetVector("_ViewDirection");
        LookAt(eye,spot + rake * .68f,spot);
        int oblique = Bright(Read(eye,"oak-raking"));
        Require(direct < 20 && oblique > 100,"angle-sensitive letters hide frontally and appear at raking angle (" + direct + "/" + oblique + ")");
        oil.gameObject.layer = 0;
        var wax = kit.WaxLabel;
        wax.gameObject.layer = TargetLayer;
        spot = wax.transform.position;
        LookAt(eye,spot + Vector3.back * .70f,spot);
        var lamp = kit.Tools[2];
        lamp.SendMessage("TakeDesktop");
        lamp.transform.SetPositionAndRotation(spot + Vector3.back * .60f,Quaternion.identity);
        kit.UpdateInk();
        int off = Bright(Read(eye,"wax-off"));
        lamp.Use();
        kit.UpdateInk();
        int on = Bright(Read(eye,"wax-aimed"));
        lamp.transform.Rotate(0,65,0);
        kit.UpdateInk();
        int away = Bright(Read(eye,"wax-away"));
        Require(off < 20 && on > 100 && away < 20,"UV letters require a powered lamp pointed at the sample (" + off + "/" + on + "/" + away + ")");
    }

    static GameObject Target(Transform parent,Vector3 position,Material material)
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.transform.SetParent(parent,false);
        cube.transform.position = position;
        cube.transform.localScale = Vector3.one * .045f;
        cube.layer = TargetLayer;
        cube.GetComponent<Renderer>().sharedMaterial = material;
        return cube;
    }

    static void LookAt(Camera eye,Vector3 position,Vector3 target)
        => eye.transform.SetPositionAndRotation(position,Quaternion.LookRotation(target-position));

    static Color32[] Read(Camera eye,string name)
    {
        var image = RenderTexture.GetTemporary(256,256,24,RenderTextureFormat.ARGB32);
        try
        {
            RenderPipeline.SubmitRenderRequest(eye,new UniversalRenderPipeline.SingleCameraRequest { destination = image });
            return ReadTexture(image,name);
        }
        finally { RenderTexture.ReleaseTemporary(image); }
    }

    static Color32[] ReadTexture(RenderTexture image,string name)
    {
        var prior = RenderTexture.active;
        var frame = new Texture2D(image.width,image.height,TextureFormat.RGB24,false);
        try
        {
            RenderTexture.active = image;
            frame.ReadPixels(new Rect(0,0,image.width,image.height),0,0);
            frame.Apply();
            if (name != null && !string.IsNullOrEmpty(output)) File.WriteAllBytes(Path.Combine(output,name + ".png"),frame.EncodeToPNG());
            return frame.GetPixels32();
        }
        finally { RenderTexture.active = prior; UnityEngine.Object.DestroyImmediate(frame); }
    }

    static int Bright(Color32[] pixels) => Array.FindAll(pixels,p => p.g > 70).Length;
    static bool Blue(Color32 p) => p.b > 70 && p.b > p.r * 2;
    static int BlueCount(Color32[] pixels) => Array.FindAll(pixels,Blue).Length;
    static float CenterOfColor(Color32[] pixels,bool red)
    {
        int count = 0, sum = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            if (!(red ? p.r > 70 && p.r > p.b*2 : Blue(p))) continue;
            sum += i % 256;
            count++;
        }
        return count < 8 ? -1 : (float)sum/count;
    }

    static void Require(bool condition,string message)
    {
        if (!condition) throw new InvalidOperationException("Finish inspection: " + message);
        Debug.Log("Finish inspection: " + message);
    }
}
