using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class InteriorSamples : MonoBehaviour
{
    const float CellW = 80f, CellH = 42f;
    static readonly Vector2 Center = Vector2.one * .5f;
    static InteriorSamples active;
    public static bool IsOpen => active != null && active.overlay != null && active.overlay.gameObject.activeInHierarchy;

    GameUI ui;
    BuildManager builder;
    RectTransform overlay, sheet, grid, tray, ghost;
    InteriorSampleBench bench;
    InteriorSampleCase contents;
    InteriorSampleCase.Sample selected;
    string storageKey, plotSlot;
    TMP_Text supplies, trayLabel, hint, targetLabel, ghostName;
    readonly TMP_Text[] recipes = new TMP_Text[8];
    readonly Image[] cells = new Image[15];
    readonly RectTransform[] tags = new RectTransform[15];
    readonly TMP_Text[] names = new TMP_Text[15];
    int targetIndex;

    static string Key(BuildManager manager) => "UIKEA.Interior.SampleCase.v1." + manager.saveSlot;

    static InteriorSampleCase Read(string key)
    {
        string json = PlayerPrefs.GetString(key, "");
        if (json.Length == 0) return null;
        try
        {
            var saved = JsonUtility.FromJson<InteriorSampleCase>(json);
            return saved != null && saved.Valid() ? saved : null;
        }
        catch (ArgumentException) { return null; }
    }

    public static string QuickLabel(BuildManager manager)
    {
        if (manager == null || !manager.SessionStarted) return null;
        var key = Key(manager);
        var saved = active != null && active.storageKey == key ? active.contents : Read(key);
        if (saved == null || saved.pinnedKind < InteriorSampleCase.Supplies ||
            saved.pinnedKind >= InteriorSampleCase.Patterns.Length || saved.Count(saved.pinnedKind) == 0) return null;
        return InteriorSampleCase.Patterns[saved.pinnedKind].name;
    }

    public static void OpenPinned(GameUI ui)
    {
        if (!IsOpen) Toggle(ui);
        if (!IsOpen) return;
        active.selected = active.contents.samples.Find(s => s.Packed && s.kind == active.contents.pinnedKind);
        active.Sync("Pinned finish ready. Choose a furniture piece and apply.");
    }

    public static void Toggle(GameUI ui)
    {
        if (ui == null) return;
        if (active == null) active = ui.GetComponent<InteriorSamples>() ?? ui.gameObject.AddComponent<InteriorSamples>();
        if (IsOpen) { active.Close(); return; }
        active.ui = ui;
        active.builder = FindFirstObjectByType<BuildManager>();
        if (active.builder == null || !active.builder.SessionStarted) return;
        active.Open();
    }

    void Open()
    {
        string key = Key(builder);
        if (contents == null || key != storageKey)
        {
            storageKey = key;
            plotSlot = builder.saveSlot;
            contents = Read(key);
            if (contents == null) { contents = new InteriorSampleCase(); contents.Restock(); }
            selected = null;
            targetIndex = 0;
        }
        if (overlay == null) Build();
        overlay.gameObject.SetActive(true);
        overlay.SetAsLastSibling();
        bench.gameObject.SetActive(true);
        bench.ShowPreview(true);
        Sync("Pick a supply from the tray. Drag packed samples to rearrange them.");
    }

    void Close()
    {
        bool wasOpen = IsOpen;
        if (overlay != null) overlay.gameObject.SetActive(false);
        if (bench != null) bench.ShowPreview(false);
        if (ghost != null) ghost.gameObject.SetActive(false);
        if (wasOpen && ui != null)
            FindFirstObjectByType<InteriorDecorationCatalog>()?.RefreshIfOpen();
    }

    void OnDisable()
    {
        Close();
        if (bench != null) bench.gameObject.SetActive(false);
    }

    void LateUpdate()
    {
        if (active != this || bench == null || builder == null) return;
        bool samePlot = builder.SessionStarted && builder.saveSlot == plotSlot;
        if (bench.gameObject.activeSelf != samePlot) bench.gameObject.SetActive(samePlot);
        if (!IsOpen)
        {
            if (samePlot && !GameUI.InteriorModalOpen && !VRModeManager.Active &&
                UnityEngine.InputSystem.Mouse.current?.leftButton.wasPressedThisFrame == true &&
                (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject()))
            {
                var cam = Camera.main;
                if (cam != null && Physics.Raycast(cam.ScreenPointToRay(UnityEngine.InputSystem.Mouse.current.position.ReadValue()),out var hit))
                    if (hit.transform.IsChildOf(bench.transform))
                        CollectInWorld(bench.Pick(cam.ScreenPointToRay(UnityEngine.InputSystem.Mouse.current.position.ReadValue())));
            }
            return;
        }
        if (!builder.SessionStarted) { Close(); return; }
        var size = overlay.rect.size;
        float scale = Mathf.Min(1f, size.x / 1150f, size.y / 696f);
        if (scale > 0) sheet.localScale = Vector3.one * scale;
    }

    void OnDestroy()
    {
        if (overlay != null) Destroy(overlay.gameObject);
        if (bench != null) Destroy(bench.gameObject);
        if (active == this) active = null;
    }

    TMP_Text Label(Transform parent, string text, float font, float x, float y, float width, float height)
    {
        var label = ui.MakeLabel(parent, text, font, new Vector2(x,y), new Vector2(width,height));
        label.raycastTarget = false;
        return label;
    }

    Button Button(string label, float x, float y, float w, float h, Action action)
    {
        var result = ui.MakeButton(sheet, label, new Vector2(x,y), new Vector2(w,h), () => action());
        result.GetComponentInChildren<TMP_Text>().fontSize = 18;
        return result;
    }

    static RectTransform Surface(Transform parent, string name, Vector2 pos, Vector2 size, Color color)
    {
        var result = GameUI.MakePanel(parent, Center, Center, pos, size);
        result.name = name;
        result.GetComponent<Image>().color = color;
        return result;
    }

    void Build()
    {
        var root = GameObject.Find("GameCanvas").transform;
        overlay = GameUI.MakePanel(root, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
        overlay.name = "InteriorSamples";
        overlay.anchorMax = Vector2.one;
        overlay.offsetMax = overlay.offsetMin = Vector2.zero;
        overlay.GetComponent<Image>().color = new Color(.02f,.025f,.035f,.76f);
        sheet = Surface(overlay,"Upholstery workbench",Vector2.zero,new Vector2(1130,678),new Color(.105f,.13f,.15f,1));
        Label(sheet, "Finish workbench", 34, -307, 294, 440, 52);
        Button("Done", 479, 294, 112, 46, Close);
        trayLabel = Label(sheet, "Supply tray", 21, -392, 238, 250, 35);
        Button("Restock tray", -110, 238, 160, 36, () => { contents.Restock(); Changed("Missing raw supplies refilled in available tray slots."); });

        var image = new GameObject("Physical supply tray", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        tray = (RectTransform)image.transform;
        tray.SetParent(sheet, false);
        tray.sizeDelta = new Vector2(486,216);
        tray.anchoredPosition = new Vector2(-270,100);
        var benchRoot = new GameObject("Interior finish sample tray");
        bench = benchRoot.AddComponent<InteriorSampleBench>();
        bench.Initialize(image);
        bench.PlaceByPlot(builder.grid);
        bench.WorldPickup = CollectInWorld;
        tray.gameObject.AddComponent<InteriorSamplePointer>().Init(this, true);

        supplies = Label(sheet, "", 16, -270,-26, 520,35);
        Label(sheet, "Sample case", 20, -446, -71, 142,32);
        Button("Pin swatch", -292,-71,144,36, () =>
        {
            if (selected == null || !selected.Packed || selected.kind < InteriorSampleCase.Supplies) { Sync("Choose a packed finish to pin to the quick bar."); return; }
            contents.pinnedKind = selected.kind;
            Changed("Pinned " + InteriorSampleCase.Patterns[selected.kind].name + " to your furniture quick bar.");
        });
        Button("Return to tray", -114,-71,165,36, ReturnSelected);
        grid = Surface(sheet,"Case cells",new Vector2(-270,-161),new Vector2(5*CellW,3*CellH),new Color(.12f,.16f,.18f));
        grid.gameObject.AddComponent<InteriorSamplePointer>().Init(this, false);
        for (int i = 0; i < cells.Length; i++)
        {
            var pos = CellPosition(i % 5, i / 5, Vector2Int.one);
            var cell = Surface(grid,"Cell",pos,new Vector2(CellW-2,CellH-2),new Color(.22f,.26f,.28f));
            cells[i] = cell.GetComponent<Image>();
            cells[i].raycastTarget = false;
        }
        for (int i = 0; i < tags.Length; i++)
        {
            tags[i] = Surface(grid,"Packed swatch",Vector2.zero,Vector2.one,Color.white);
            tags[i].GetComponent<Image>().raycastTarget = false;
            names[i] = Label(tags[i],"",15,0,0,76,36);
        }
        Label(sheet, "Finish patterns", 26, 268,239,480,44);
        for (int i = 0; i < recipes.Length; i++)
        {
            int kind = InteriorSampleCase.Supplies + i;
            var pattern = InteriorSampleCase.Patterns[kind];
            var button = Button(pattern.name,148 + 243*(i%2),184 - 61*(i/2),232,53,() => Make(kind));
            recipes[i] = button.GetComponentInChildren<TMP_Text>();
            recipes[i].fontSize = 16;
        }
        Label(sheet, "Try the selected swatch on furniture", 20, 267,-55,510,35);
        Button("Prev", 86,-100,80,38,() => Cycle(-1));
        Button("Next", 454,-100,80,38,() => Cycle(1));
        targetLabel = Label(sheet,"",16,270,-100,275,42);
        Button("Apply packed finish",268,-162,316,51,Apply);
        Slider("Supply outline",false,-269,-258);
        Slider("Finish outline",true,266,-258);
        hint = Label(sheet,"",18,0,-308,1050,42);
        ghost = Surface(sheet,"Dragging sample",Vector2.zero,new Vector2(140,43),new Color(.23f,.32f,.37f,.92f));
        ghost.GetComponent<Image>().raycastTarget = false;
        ghostName = Label(ghost,"",17,0,0,138,40);
        ghost.gameObject.SetActive(false);
    }

    void Slider(string name, bool crafted, float x, float y)
    {
        Label(sheet,name,16,x-111,y,180,35);
        var track = Surface(sheet,name+" slider",new Vector2(x+94,y),new Vector2(188,28),new Color(.19f,.23f,.26f));
        var handle = Surface(track,"Handle",Vector2.zero,new Vector2(18,26),crafted ? new Color(1,.72f,.25f) : new Color(.42f,.84f,1));
        var slider = track.gameObject.AddComponent<Slider>();
        slider.handleRect = handle;
        slider.targetGraphic = handle.GetComponent<Image>();
        slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
        string key = "UIKEA.Samples.Outline." + name;
        slider.value = PlayerPrefs.GetFloat(key,.5f);
        InteriorSampleOutline.SetIntensity(crafted, slider.value);
        slider.onValueChanged.AddListener(v => { InteriorSampleOutline.SetIntensity(crafted, v); PlayerPrefs.SetFloat(key, v); });
    }

    static Vector2 CellPosition(int x, int y, Vector2Int size) =>
        new Vector2((x + size.x * .5f - 2.5f)*CellW, (1.5f - y - size.y*.5f)*CellH);

    void Make(int kind)
    {
        if (contents.Craft(kind,out var made,out var message)) { selected = made; Changed(message); }
        else Sync(message);
    }

    void ReturnSelected()
    {
        if (selected != null && contents.ReturnToBench(selected)) { selected = null; Changed("Swatch returned to the physical tray."); }
        else Sync(selected == null ? "Select a packed sample first." : "Tray full. Pick up a sample before returning one.");
    }

    void CollectInWorld(int slot)
    {
        if (slot < 0 || GameUI.InteriorModalOpen || builder == null || !builder.SessionStarted || Key(builder) != storageKey) return;
        var sample = contents.OnBench(slot);
        if (sample == null) return;
        if (!contents.Pack(sample)) { ui.ShowToast("Sample case full. Rearrange it in Furn > Samples."); return; }
        selected = sample;
        string message = InteriorSampleCase.Patterns[sample.kind].name + " collected in your sample case.";
        Changed(message);
        ui.ShowToast(message);
        FindFirstObjectByType<InteriorDecorationCatalog>()?.RefreshIfOpen();
    }

    List<FurniturePiece> Targets() => builder.grid.EnumerateFurniture().Where(p => p != null).ToList();
    void Cycle(int direction)
    {
        int count = Targets().Count;
        targetIndex = count > 0 ? (targetIndex + direction + count) % count : 0;
        Sync(null);
    }

    void Apply()
    {
        if (selected == null || !selected.Packed || selected.kind < InteriorSampleCase.Supplies) { Sync("Select a crafted swatch in the case first."); return; }
        var pieces = Targets();
        if (pieces.Count == 0) { Sync("Place a furniture piece on your plot first."); return; }
        var target = pieces[Mathf.Clamp(targetIndex,0,pieces.Count-1)];
        var finish = (FurnitureFinish)((int)FurnitureFinish.Linen + selected.kind - InteriorSampleCase.Supplies);
        bool changed = builder.ApplySampleFinish(target,finish);
        Sync(changed ? target.itemName + " now has the " + finish + " finish. Close the case to view it." : "This piece already has that finish.");
    }

    void Sync(string message)
    {
        bench.Sync(contents);
        var counts = new string[InteriorSampleCase.Supplies];
        for (int i = 0; i < counts.Length; i++) counts[i] = InteriorSampleCase.Patterns[i].name+" "+contents.Count(i);
        supplies.text = string.Join("   ",counts);
        for (int i = 0; i < recipes.Length; i++)
        {
            int k = InteriorSampleCase.Supplies + i;
            var p = InteriorSampleCase.Patterns[k];
            recipes[i].text = p.name+" ("+contents.Count(k)+")\n"+InteriorSampleCase.Patterns[p.first].name+" + "+InteriorSampleCase.Patterns[p.second].name;
        }
        for (int i = 0; i < tags.Length; i++) tags[i].gameObject.SetActive(false);
        foreach (var s in contents.samples)
        {
            if (!s.Packed) continue;
            int i = s.y * InteriorSampleCase.Columns + s.x;
            var p = InteriorSampleCase.Patterns[s.kind];
            tags[i].gameObject.SetActive(true);
            tags[i].anchoredPosition = CellPosition(s.x,s.y,p.size);
            tags[i].sizeDelta = new Vector2(p.size.x*CellW-4,p.size.y*CellH-4);
            tags[i].GetComponent<Image>().color = Color.Lerp(p.color,Color.black,.50f);
            names[i].text = (s == selected ? "> " : "") + p.name;
        }
        var pieces = Targets();
        targetIndex = Mathf.Clamp(targetIndex,0,Mathf.Max(0,pieces.Count-1));
        targetLabel.text = pieces.Count == 0 ? "No furniture on this plot" : pieces[targetIndex].itemName+" "+(targetIndex+1)+"/"+pieces.Count+"  L"+(pieces[targetIndex].level+1);
        if (message != null) hint.text = message;
    }

    void Changed(string message)
    {
        PlayerPrefs.SetString(storageKey,JsonUtility.ToJson(contents));
        PlayerPrefs.Save();
        Sync(message);
    }

    static bool Local(RectTransform area, PointerEventData e, out Vector2 point)
    {
        // Tracked XR pointers carry the actual world-space hit on the panel.
        var ray = e.pointerCurrentRaycast;
        if (ray.gameObject != null && ray.worldPosition != Vector3.zero &&
            area.GetComponentInParent<Canvas>().renderMode == RenderMode.WorldSpace)
        {
            point = area.InverseTransformPoint(ray.worldPosition);
            return area.rect.Contains(point);
        }
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(area,e.position,e.pressEventCamera,out point) && area.rect.Contains(point);
    }

    bool Cell(PointerEventData e, out int x, out int y)
    {
        bool inside = Local(grid,e,out var p);
        x = Mathf.FloorToInt((p.x - grid.rect.xMin)/CellW);
        y = Mathf.FloorToInt((grid.rect.yMax - p.y)/CellH);
        return inside && x >= 0 && y >= 0 && x < InteriorSampleCase.Columns && y < InteriorSampleCase.Rows;
    }

    InteriorSampleCase.Sample Hit(bool isTray, PointerEventData e)
    {
        if (!isTray) return Cell(e,out int x,out int y) ? contents.At(x,y) : null;
        if (!Local(tray,e,out var p)) return null;
        int slot = bench.Pick(Rect.PointToNormalized(tray.rect,p));
        return slot >= 0 ? contents.OnBench(slot) : null;
    }

    internal void Tap(bool isTray, PointerEventData e)
    {
        var hit = Hit(isTray,e);
        if (isTray && hit != null)
        {
            if (contents.Pack(hit)) { selected = hit; Changed("Packed "+InteriorSampleCase.Patterns[hit.kind].name+"."); }
            else Sync("No space in the case for this sample.");
        }
        else if (!isTray && hit != null) { selected = hit; Sync(InteriorSampleCase.Patterns[hit.kind].name+" selected. Drag it, or tap an empty cell."); }
        else if (!isTray && selected != null) Drop(e);
        else if (isTray && selected != null) ReturnSelected();
    }

    internal void HoverTray(PointerEventData e)
    {
        var hit = e == null ? null : Hit(true,e);
        if (hit == null) { trayLabel.text = "Supply tray"; return; }
        var item = InteriorSampleCase.Patterns[hit.kind];
        trayLabel.text = item.name + "  " + item.size.x + " x " + item.size.y;
    }

    internal bool StartDrag(bool fromTray, PointerEventData e)
    {
        var hit = Hit(fromTray,e);
        if (hit == null) return false;
        selected = hit;
        ghostName.text = InteriorSampleCase.Patterns[hit.kind].name;
        ghost.gameObject.SetActive(true);
        Drag(e);
        return true;
    }
    internal void Drag(PointerEventData e)
    {
        if (Local(sheet,e,out var p)) ghost.anchoredPosition = p;
    }
    internal void Drop(PointerEventData e)
    {
        ghost.gameObject.SetActive(false);
        if (selected == null) return;
        if (Cell(e,out int x,out int y))
        {
            if (contents.Place(selected,x,y)) Changed("Sample packed at "+(x+1)+", "+(y+1)+".");
            else Sync("Sample overlaps another item or the edge of the case.");
        }
        else if (Local(tray,e,out _) && selected.Packed) ReturnSelected();
        else Sync("Drop on the case or the supply tray.");
    }
}

public sealed class InteriorSamplePointer : MonoBehaviour, IPointerClickHandler, IPointerMoveHandler, IPointerExitHandler,
    IBeginDragHandler, IDragHandler, IEndDragHandler
{
    InteriorSamples owner;
    bool tray, dragging;
    public void Init(InteriorSamples owner, bool tray) { this.owner = owner; this.tray = tray; }
    public void OnPointerClick(PointerEventData e) { if (!e.dragging) owner.Tap(tray,e); }
    public void OnPointerMove(PointerEventData e) { if (tray && !dragging) owner.HoverTray(e); }
    public void OnPointerExit(PointerEventData e) { if (tray) owner.HoverTray(null); }
    public void OnBeginDrag(PointerEventData e) { dragging = owner.StartDrag(tray,e); e.eligibleForClick = false; }
    public void OnDrag(PointerEventData e) { if (dragging) owner.Drag(e); }
    public void OnEndDrag(PointerEventData e) { if (dragging) owner.Drop(e); dragging = false; }
}
