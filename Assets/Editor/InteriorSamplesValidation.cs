using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// Run without -quit, with graphics. Uses a unique save folder and clicks the real shared-scene UI.
public static class InteriorSamplesValidation
{
    const string RunKey = "UIKEA.Test.InteriorSamples";
    static int stage, clearedFrame;
    static double deadline;
    static BuildManager builder;
    static string key;

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Use batch mode.");
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        SessionState.SetBool(RunKey,true);
        Watch();
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Watch()
    {
        if (!SessionState.GetBool(RunKey,false)) return;
        deadline = EditorApplication.timeSinceStartup + 125;
        stage = 0;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Sample case stage "+stage);
            if (!EditorApplication.isPlaying || Time.frameCount < 6) return;
            if (stage == 0)
            {
                ValidatePatterns();
                InteriorSampleOutlineValidation.Run();
                builder = UnityEngine.Object.FindFirstObjectByType<BuildManager>();
                string folder = Path.Combine(Path.GetTempPath(),"uikea-samples-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                builder.saveSlot = Path.Combine(folder,"building_free");
                key = "UIKEA.Interior.SampleCase.v1."+builder.saveSlot;
                var previousRun = new InteriorSampleCase { pinnedKind = InteriorSampleCase.Supplies };
                previousRun.samples.Add(new InteriorSampleCase.Sample { kind=InteriorSampleCase.Supplies, bench=-1 });
                PlayerPrefs.SetString(key, JsonUtility.ToJson(previousRun));
                Click("Btn_FREE BUILD");
                Check(InteriorSamples.QuickLabel(builder)==null, "old pinned swatch is absent before first opening the case");
                builder.grid.ClearAll();
                clearedFrame=Time.frameCount;
                stage=-1;
                return;
            }
            if (stage == -1)
            {
                // Destroyed opening-layout renderers disappear at the frame boundary.
                if (Time.frameCount<=clearedFrame) return;
                ValidateFurnitureModels(builder.grid);
                builder.grid.ClearAll();
                var chair = builder.grid.PlaceFurniture(builder.grid.FindItem("Chair"),4,4,0,0);
                Check(chair != null, "target chair placed");
                GameUI.Instance.ToggleCatalog();
                Click("Btn_Samples");
                Check(InteriorSamples.IsOpen && GameUI.InteriorModalOpen, "workbench reachable through furniture catalog with world input gated");
                CheckFreshCase();
                stage=1;
                return;
            }
            if (stage == 1)
            {
                var bench = UnityEngine.Object.FindFirstObjectByType<InteriorSampleBench>();
                var tray = (RectTransform)GameObject.Find("Physical supply tray").transform;
                var grid = (RectTransform)GameObject.Find("Case cells").transform;
                var from = Screen(tray,bench.SlotUV(0));
                var to = Screen(grid,new Vector2(.1f,.834f));
                Drag(tray,from,to);
                var c = builder.SampleCase;
                Check(c.Count(0)==1 && c.OnBench(0)==null,"ray selects the physical flax; dragging packs it in cell 1,1");
                ClickAt(tray,Screen(tray,bench.SlotUV(4)));
                Check(c.Count(4)==1, "wax collected from the tray on click");
                Drag(grid,to,Screen(grid,new Vector2(.90f,.13f)));
                Check(c.At(0,0)?.kind == 0,"invalid edge drop leaves tall flax in its original cells");
                Drag(grid,to,Screen(grid,new Vector2(.70f,.83f)));
                Check(c.At(3,0)?.kind == 0,"valid drag rearranges the same item");
                Click("Btn_Linen");
                Check(c.Count(0)==0 && c.Count(4)==0 && c.Count(5)==1,"button crafts exactly one linen from flax and wax");
                Click("Btn_Apply packed finish");
                Check(builder.grid.EnumerateFurniture().Single().finish==FurnitureFinish.Linen,"applied finish targets the placed chair");
                Click("Btn_Pin swatch");
                Check(InteriorSamples.QuickLabel(builder)=="Linen","crafted selection can be pinned");
                Click("Btn_Restock tray");
                stage++;
                return;
            }
            if (stage == 2)
            {
                if (Environment.GetEnvironmentVariable("UIKEA_SAMPLE_EVIDENCE")=="1")
                {
                    var camera = UnityEngine.Object.FindFirstObjectByType<InteriorSampleBench>().GetComponentInChildren<Camera>();
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = camera.targetTexture });
                    AccessibilityPlayCheck.Capture("sample-workbench");
                }
                Click("InteriorSamples/Upholstery workbench/Btn_Done");
                GameUI.Instance.ToggleCatalog(true);
                Click("Quick_PackedSwatch");
                Check(InteriorSamples.IsOpen,"pinned swatch reopens from the hotswap row");
                Click("Btn_Return to tray");
                var returned = builder.SampleCase;
                Check(returned.Count(5)==0 && returned.samples.Any(s=>!s.Packed && s.kind==5),"dropped crafted linen returns to the physical tray");
                int slot = returned.samples.Single(s=>!s.Packed && s.kind==5).bench;
                var bench = UnityEngine.Object.FindFirstObjectByType<InteriorSampleBench>();
                Click("InteriorSamples/Upholstery workbench/Btn_Done");
                var token = bench.transform.Find("Linen");
                Check(slot>=0 && token!=null && token.gameObject.activeInHierarchy &&
                    Vector3.Distance(bench.transform.position,builder.grid.transform.position)<40f &&
                    !bench.GetComponentInChildren<Camera>().enabled,"physical sample remains beside the plot with its preview camera stopped");
                var pickup=token.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable>();
                Check(pickup!=null,"world swatch exposes an XR selection target");
                pickup.selectEntered.Invoke(new UnityEngine.XR.Interaction.Toolkit.SelectEnterEventArgs());
                Check(returned.Count(5)==1 && returned.pinnedKind==5,"world selection recollects the dropped swatch and restores the shortcut");
                builder.SaveGame();
                builder.Undo();
                Check(builder.grid.EnumerateFurniture().Single().finish==FurnitureFinish.Original,"undo restores the chair finish");
                builder.LoadGame();
                Check(builder.grid.EnumerateFurniture().Single().finish==FurnitureFinish.Linen,"manual save reloads the crafted furniture finish");
                Check(InteriorSamples.QuickLabel(builder)=="Linen", "loading the plot during this session preserves the packed and pinned Linen");
                builder.EndSession();
                builder.BeginSession(true);
                Check(builder.LastSessionRestored && builder.grid.EnumerateFurniture().Single().finish==FurnitureFinish.Linen,
                    "restarting the same plot restores the chair with its applied finish");
                Check(InteriorSamples.QuickLabel(builder)==null, "the previous session's pin is gone before opening the workbench");
                InteriorSamples.Toggle(GameUI.Instance);
                CheckFreshCase();
                var fresh = builder.SampleCase;
                Check(fresh.Pack(fresh.OnBench(0)) && fresh.Pack(fresh.OnBench(4)), "packed fresh flax and wax");
                Click("Btn_Linen");
                Click("Btn_Pin swatch");
                Click("Btn_Reset bench");
                CheckFreshCase();
                Check(InteriorSamples.QuickLabel(builder)==null, "manual reset clears the pinned finish");
                builder.EndSession();
                Finish(true);
            }
        }
        catch(Exception e) { Debug.LogException(e); Finish(false); }
    }

    static void ValidatePatterns()
    {
        for (int i=InteriorSampleCase.Supplies; i<InteriorSampleCase.Patterns.Length; i++)
        {
            var c = new InteriorSampleCase();
            c.Restock();
            var p = InteriorSampleCase.Patterns[i];
            Check(!c.Craft(i,out _,out _) && c.samples.Count==5,p.name+" rejects missing ingredients");
            Check(c.Pack(c.OnBench(p.first)) && c.Pack(c.OnBench(p.second)),p.name+" ingredients fit in case");
            Check(c.Craft(i,out var result,out _) && result.kind==i && c.Valid() && c.Count(i)==1,p.name+" consumes two inputs to make one valid output");
        }
        var packed = new InteriorSampleCase();
        for(int y=0;y<3;y++) for(int x=0;x<5;x++) packed.samples.Add(new InteriorSampleCase.Sample { x=x,y=y,kind=2,bench=-1 });
        packed.Restock();
        Check(!packed.Pack(packed.OnBench(1)) && packed.Valid(),"full finite case refuses an additional sample without losing it");
        var other = packed.At(1,0);
        Check(!packed.Place(packed.At(0,0),1,0) && packed.At(1,0)==other,"overlap rejection preserves both occupied cells");
    }

    static void ValidateFurnitureModels(GridSystem grid)
    {
        var layout = new[] { ("Bed",10,19), ("Wardrobe",19,19), ("Lamp",25,18),
            ("Table",12,12), ("Chair",18,12), ("Sofa",22,12), ("ReadingBench",18,6) };
        Bounds sceneBounds = default;
        foreach (var (name,x,z) in layout)
        {
            var item = grid.FindItem(name);
            Check(item.prefab!=null && PrefabUtility.IsPartOfPrefabAsset(item.prefab),name+" references a Unity prefab asset");
            var piece = grid.PlaceFurniture(item,x,z,0,0);
            Check(piece!=null,name+" placed through the grid");
            var parts=piece.GetComponentsInChildren<MeshRenderer>();
            Check(parts.Length>=3 && parts.All(p=>p.sharedMaterial!=null && p.GetComponent<Collider>()!=null),name+" has rendered and selectable model parts");
            var bounds=parts[0].bounds;
            foreach(var part in parts) bounds.Encapsulate(part.bounds);
            var pos=piece.transform.position;
            Check(bounds.min.x>=pos.x-item.size.x*.5f-.005f && bounds.max.x<=pos.x+item.size.x*.5f+.005f &&
                bounds.min.z>=pos.z-item.size.z*.5f-.005f && bounds.max.z<=pos.z+item.size.z*.5f+.005f &&
                bounds.min.y>=pos.y-.005f && bounds.max.y<=pos.y+item.size.y+.005f,name+" fits its saved catalog dimensions");
            if(name==layout[0].Item1) sceneBounds=bounds;
            else sceneBounds.Encapsulate(bounds);
        }
        if (Environment.GetEnvironmentVariable("UIKEA_SAMPLE_EVIDENCE")!="1") return;
        var root=new GameObject("Furniture gallery proof",typeof(Camera));
        var camera=root.GetComponent<Camera>();
        camera.enabled=false;
        camera.stereoTargetEye=StereoTargetEyeMask.None;
        var urp=camera.GetUniversalAdditionalCameraData();
        urp.allowXRRendering=false;
        camera.orthographic=true;
        camera.orthographicSize=3.2f;
        camera.transform.position=sceneBounds.center+new Vector3(5f,4.5f,-7f);
        camera.transform.LookAt(sceneBounds.center);
        var texture=RenderTexture.GetTemporary(1100,720,24);
        var prior=RenderTexture.active;
        var pixels=new Texture2D(texture.width,texture.height,TextureFormat.RGB24,false);
        try
        {
            camera.targetTexture=texture;
            UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest {destination=texture});
            RenderTexture.active=texture;
            pixels.ReadPixels(new Rect(0,0,texture.width,texture.height),0,0);
            File.WriteAllBytes(Path.Combine("Logs","interior-furniture-gallery.png"),pixels.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture=null;
            RenderTexture.active=prior;
            RenderTexture.ReleaseTemporary(texture);
            UnityEngine.Object.Destroy(pixels);
            UnityEngine.Object.Destroy(root);
        }
    }

    static void CheckFreshCase()
    {
        var samples = builder.SampleCase;
        Check(samples.samples.Count==InteriorSampleCase.Supplies && samples.pinnedKind==-1 &&
            Enumerable.Range(0,InteriorSampleCase.Supplies).All(i=>samples.OnBench(i)?.kind==i),
            "the fresh tray has one of each raw material in its original slot");
        var cells = GameObject.Find("Case cells").transform;
        Check(!cells.Cast<Transform>().Any(t=>t.name=="Packed swatch" && t.gameObject.activeSelf),
            "the visible case has no packed swatches");
        var bench = UnityEngine.Object.FindFirstObjectByType<InteriorSampleBench>();
        Check(bench.GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable>().Length==InteriorSampleCase.Supplies,
            "the physical tray shows exactly five collectable samples");
    }
    static Vector2 Screen(RectTransform rect, Vector2 uv) => RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(Rect.NormalizedToPoint(rect.rect,uv)));
    static void ClickAt(RectTransform r,Vector2 pos)
    {
        var e = new PointerEventData(EventSystem.current){position=pos};
        ExecuteEvents.Execute(r.gameObject,e,ExecuteEvents.pointerClickHandler);
    }
    static void Drag(RectTransform r,Vector2 from,Vector2 to)
    {
        var e = new PointerEventData(EventSystem.current){position=from};
        ExecuteEvents.Execute(r.gameObject,e,ExecuteEvents.beginDragHandler);
        e.position=to;
        ExecuteEvents.Execute(r.gameObject,e,ExecuteEvents.dragHandler);
        ExecuteEvents.Execute(r.gameObject,e,ExecuteEvents.endDragHandler);
    }
    static void Click(string name)
    {
        var button=GameObject.Find(name)?.GetComponent<Button>();
        if (button==null || !button.IsInteractable()) throw new InvalidOperationException("Missing button "+name);
        button.onClick.Invoke();
    }
    static void Check(bool condition,string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        Debug.Log("Sample case: "+label);
    }
    static void Finish(bool passed)
    {
        if (key!=null) PlayerPrefs.DeleteKey(key);
        SessionState.SetBool(RunKey,false);
        EditorApplication.update-=Tick;
        if (passed) Debug.Log("INTERIOR_SAMPLES_PASS");
        EditorApplication.Exit(passed ? 0 : 1);
    }
}
