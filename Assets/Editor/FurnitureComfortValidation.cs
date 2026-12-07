using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Batch Play Mode regression for the furniture/structure overview and live neighboring furniture.
public static class FurnitureComfortValidation
{
    const string Flag = "UIKEA.DecorComfortTest";
    static readonly (string first, string second)[] combinations =
    {
        ("Sofa","Lamp"), ("Table","Chair"), ("Bed","Wardrobe"),
        ("ReadingBench","Lamp"), ("Sofa","Table"), ("Bed","Lamp")
    };
    static readonly List<FurniturePiece> first = new(), second = new();
    static BuildManager builder;
    static FurniturePiece duplicate, upstairs;
    static int step;
    static double deadline;
    static float captureAfter;

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Use the batch editor.");
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        SessionState.SetBool(Flag,true);
        Watch();
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Watch()
    {
        if (!SessionState.GetBool(Flag,false)) return;
        deadline = EditorApplication.timeSinceStartup + 100;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Comfort step " + step);
            if (!EditorApplication.isPlaying || Time.frameCount < 4) return;
            switch (step)
            {
                case 0:
                    builder = UnityEngine.Object.FindFirstObjectByType<BuildManager>();
                    var folder = Path.Combine(Path.GetTempPath(),"decor-comfort-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(folder);
                    builder.saveSlot = Path.Combine(folder,"building_free");
                    builder.grid.ClearAll();
                    GameObject.Find("Btn_FREE BUILD").GetComponent<Button>().onClick.Invoke();
                    first.Clear(); second.Clear();
                    for (int i = 0; i < combinations.Length; i++)
                    {
                        int slot = (i + 4) % combinations.Length;
                        int x = 2 + slot % 3 * 24, z = 2 + slot / 3 * 24;
                        first.Add(Place(combinations[i].first,x,z));
                        second.Add(Place(combinations[i].second,x+8,z));
                    }
                    duplicate = Place("Lamp",26,32);
                    builder.grid.PlaceFloor(8,6,1);
                    builder.grid.PlaceFloor(8,7,1);
                    upstairs = Place("Lamp",34,26,1);
                    captureAfter = Time.unscaledTime + 5.4f;
                    step++;
                    break;
                case 1:
                    if (first.Any(p=>State(p).Bonus!=2) || second.Any(p=>State(p).Bonus!=2)) return;
                    if (Environment.GetEnvironmentVariable("UIKEA_COMFORT_CAPTURE") == "1" && Time.unscaledTime < captureAfter) return;
                    for (int i=0;i<first.Count;i++)
                    {
                        var a=first[i]; var b=second[i];
                        Inspect(a);
                        Inspect(b);
                        var baseStat=builder.grid.FindItem(a.itemName).stats.comfort;
                        Check(State(a).Current==baseStat+2 && State(a).TargetBonus==2 &&
                            State(a).Partners==builder.grid.FindItem(b.itemName).DisplayName, a.itemName + " + " + b.itemName);
                    }
                    Check(State(upstairs).Bonus==0 && State(duplicate).Bonus==2,"same-storey only, duplicate neighbors do not stack");
                    Inspect(first[0]);
                    Check(Shown("Sofa") && Shown("Lamp",true) && Shown("Comfort",true),"View mode furniture card has live comfort and partner");
                    if (Environment.GetEnvironmentVariable("UIKEA_COMFORT_CAPTURE") == "1")
                    {
                        var camera = Camera.main.GetComponent<IsoCameraController>();
                        camera.pivot.position = first[0].transform.position;
                        camera.startOrthoSize = 3.8f;
                        camera.ApplyTransform(true);
                    }
                    Capture("comfort-paired");
                    builder.grid.RemoveFurniture(duplicate);
                    Check(builder.grid.TryMoveFurniture(second[0],75,52,0,0),"valid furniture move");
                    step++;
                    break;
                case 2:
                    if (State(first[0]).Bonus!=1) return;
                    Check(State(first[0]).TargetBonus==0 && State(first[0]).Partners=="None","moved neighbor causes gradual loss");
                    step++;
                    break;
                case 3:
                    if (State(first[0]).Bonus!=0) return;
                    // Let the panel finish its regular refresh before capturing the comparison.
                    if (!Shown("Nearby</color><pos=34%>None", true) || !Shown($"Comfort</color><pos=34%>{State(first[0]).Current}  (base {State(first[0]).Current})", true)) return;
                    Check(State(first[0]).Current==builder.grid.FindItem("Sofa").stats.comfort,"unpaired sofa returns to its base stat");
                    Capture("comfort-separated");
                    var floor=builder.grid.PlaceFloor(10,10);
                    Inspect(floor);
                    Check(Shown("Support",true) && Shown("Uses",true),"structural View panel still shows support and supplies");
                    builder.EndSession();
                    Debug.Log("FURNITURE COMFORT PASS");
                    Finish(0);
                    break;
            }
        }
        catch(Exception e) { Debug.LogException(e); Finish(1); }
    }

    static FurniturePiece Place(string id,int x,int z,int level=0)
    {
        var p=builder.grid.PlaceFurniture(builder.grid.FindItem(id),x,z,0,level);
        if (p==null) throw new InvalidOperationException("Fixture placement failed for " + id);
        return p;
    }

    static FurnitureComfort State(FurniturePiece p) => p.GetComponent<FurnitureComfort>();
    static bool Shown(string value, bool substring=false) => UnityEngine.Object.FindObjectsByType<TMP_Text>()
        .Any(t => substring ? t.text.Contains(value) : t.text == value);

    static void Inspect(Component target)
    {
        if (!builder.OverviewOn) builder.ToggleOverviewMode();
        Physics.SyncTransforms();
        var collider = target.GetComponentsInChildren<Collider>().OrderByDescending(c => c.bounds.max.y).First();
        var ray = new Ray(collider.bounds.center + Vector3.up * (collider.bounds.extents.y + .08f), Vector3.down);
        const BindingFlags hidden = BindingFlags.NonPublic;
        var hit = (Component)typeof(BuildManager).GetMethod("PickPiece", hidden|BindingFlags.Static).Invoke(null,new object[]{ray, false});
        Check(hit == target,"regular overview ray selects " + target.name);
        typeof(BuildManager).GetField("inspected", hidden|BindingFlags.Instance).SetValue(builder,hit);
        typeof(GameUI).GetMethod("UpdateInspectPanel", hidden|BindingFlags.Instance).Invoke(GameUI.Instance,null);
    }

    static void Capture(string name)
    {
        if (Environment.GetEnvironmentVariable("UIKEA_COMFORT_CAPTURE") != "1") return;
        var canvas = GameObject.Find("GameCanvas").GetComponent<Canvas>();
        bool wasEnabled = canvas.enabled;
        try
        {
            canvas.enabled = true;
            AccessibilityPlayCheck.Capture(name);
        }
        finally { canvas.enabled = wasEnabled; }
    }

    static void Check(bool ok,string description)
    {
        if (!ok) throw new InvalidOperationException(description);
        Debug.Log("[Furniture comfort] " + description);
    }
    static void Finish(int result)
    {
        SessionState.EraseBool(Flag);
        EditorApplication.update-=Tick;
        EditorApplication.Exit(result);
    }
}
