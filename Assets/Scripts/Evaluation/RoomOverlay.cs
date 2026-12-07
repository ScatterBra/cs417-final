using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// In-world read-out of the live evaluation: a floating label over every room
/// on the storey being edited (type, area, OK / problem), a pulsing marker
/// where the player asked to look (locate) or where a requirement was just
/// met, and the room inspect card (I key) listing the eight room attributes.
/// Labels show while the brief is open; everything reads EvaluationService.
/// </summary>
public class RoomOverlay : MonoBehaviour
{
    public static RoomOverlay Instance { get; private set; }

    public bool labelsVisible;
    readonly List<TextMeshPro> labels = new List<TextMeshPro>();
    int shownHash = int.MinValue, shownLevel = -1;
    bool shownVisible;
    BuildManager bm;
    GridSystem grid;

    static readonly Color Good = new Color(0.55f, 0.88f, 0.62f);
    static readonly Color Bad = new Color(0.95f, 0.50f, 0.45f);
    static readonly Color Plain = new Color(0.96f, 0.92f, 0.84f);

    public static RoomOverlay Ensure()
    {
        if (Instance != null) return Instance;
        var host = EvaluationService.Ensure().gameObject;
        var c = host.GetComponent<RoomOverlay>();
        return c != null ? c : host.AddComponent<RoomOverlay>();
    }

    void Awake() => Instance = this;

    void Update()
    {
        if (bm == null) bm = FindAnyObjectByType<BuildManager>();
        if (grid == null) grid = FindAnyObjectByType<GridSystem>();
        var svc = EvaluationService.Instance;
        var res = svc != null ? svc.Live : null;
        bool show = labelsVisible && res != null && !TourCamera.Active && !ClientTourDirector.Active;
        int level = bm != null ? bm.currentLevel : 0;
        int hash = res != null ? res.GetHashCode() : 0;
        if (show != shownVisible || hash != shownHash || level != shownLevel) Rebuild(show ? res : null, level);
        FaceCamera();
        UpdateInspect(res, level);
    }

    void Rebuild(CommissionResult res, int level)
    {
        shownVisible = res != null;
        shownHash = res != null ? res.GetHashCode() : 0;
        shownLevel = level;
        foreach (var l in labels) if (l != null) Destroy(l.gameObject);
        labels.Clear();
        if (res == null || grid == null) return;
        var flagged = new HashSet<int>();
        foreach (var r in res.requirements)
            if (!r.pass) foreach (var p in r.problems) if (p.roomId >= 0) flagged.Add(p.roomId);
        foreach (var room in res.rooms)
        {
            if (room.level != level) continue;
            bool problem = flagged.Contains(room.id) || room.issues.Count > 0 || !room.reachable;
            string name = string.IsNullOrEmpty(room.type) ? "Room (no use yet)" : room.label;
            string state = problem ? "<color=#F08070>needs work</color>" : string.IsNullOrEmpty(room.type) ? "" : "<color=#8CE09E>ok</color>";
            var go = new GameObject("RoomLabel_" + room.id);
            go.transform.SetParent(transform, false);
            go.transform.position = EvaluationService.Instance.WorldOf(level, room.heart) + Vector3.up * (grid.wallHeight + 0.4f); // just above the walls, so each label sits over its own room
            var t = go.AddComponent<TextMeshPro>();
            t.text = $"<b>{name}</b>\n{room.area:0} m²  {state}";
            t.fontSize = 3.8f;   // neighbouring rooms' labels no longer run into each other
            t.isOverlay = true;  // never hidden behind a wall
            t.alignment = TextAlignmentOptions.Center;
            t.color = problem ? Bad : string.IsNullOrEmpty(room.type) ? Plain : Good;
            t.outlineWidth = 0.18f;
            t.outlineColor = new Color32(30, 24, 18, 255);
            t.rectTransform.sizeDelta = new Vector2(12f, 3.5f);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            labels.Add(t);
        }
    }

    void FaceCamera()
    {
        var cam = Camera.main;
        if (cam == null) return;
        foreach (var l in labels) if (l != null) l.transform.rotation = cam.transform.rotation;
    }

    // ---------------------------------------------------------------- locate / flash marker

    /// <summary>Pulse a ring on the cell for a couple of seconds.</summary>
    public void Flash(EvalFocus f, bool good)
    {
        if (!f.valid || EvaluationService.Instance == null || grid == null) return;
        var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring.name = "EvalMarker";
        Destroy(ring.GetComponent<Collider>());
        ring.transform.SetParent(transform, false);
        ring.transform.position = EvaluationService.Instance.WorldOf(f.level, f.cell) + Vector3.up * 0.05f;
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        var mat = shader != null ? new Material(shader) : new Material(ring.GetComponent<Renderer>().sharedMaterial);
        var c = good ? Good : Bad;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c); else mat.color = c;
        ring.GetComponent<Renderer>().sharedMaterial = mat;
        // a beam up through the roof, so the spot is visible from the build camera
        var beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        beam.name = "EvalBeam";
        Destroy(beam.GetComponent<Collider>());
        beam.transform.SetParent(transform, false);
        float h = grid.wallHeight * 2f;
        beam.transform.position = ring.transform.position + Vector3.up * h * 0.5f;
        beam.transform.localScale = new Vector3(0.12f, h * 0.5f, 0.12f);
        beam.GetComponent<Renderer>().sharedMaterial = mat;
        StartCoroutine(Pulse(ring.transform, mat, grid.cellSize, beam));
    }

    // ring, beam and their shared material go together on real time, so a slowed or paused
    // game never leaves the beam drawing with a destroyed (magenta) material
    System.Collections.IEnumerator Pulse(Transform t, Material m, float size, GameObject beam)
    {
        float start = Time.unscaledTime, dur = 2.2f;
        while (t != null && Time.unscaledTime - start < dur)
        {
            float k = (Time.unscaledTime - start) / dur;
            float s = size * (0.6f + 0.35f * Mathf.Abs(Mathf.Sin(k * Mathf.PI * 3f)));
            t.localScale = new Vector3(s, 0.02f + 0.6f * (1f - k), s);
            yield return null;
        }
        if (t != null) Destroy(t.gameObject);
        if (beam != null) Destroy(beam);
        yield return null;
        Destroy(m);
    }

    // ---------------------------------------------------------------- inspect card (I)

    RectTransform card;
    TextMeshProUGUI cardText;
    int cardRoom = -1;

    void UpdateInspect(CommissionResult res, int level)
    {
        var kb = Keyboard.current;
        if (res == null || GameUI.StudioOpen || ClientBriefPanel.ModalOpen || ClientTourDirector.Active)
        { HideCard(); return; } // the submit dialog, the report and the tour own the screen
        if (VRModeManager.Active)
        {
            if (bm == null || !bm.OverviewOn) HideCard();
            return;
        }
        if (kb == null) return;
        if (kb.iKey.wasPressedThisFrame)
        {
            var room = RoomUnderMouse(res, level);
            if (room == null || room.id == cardRoom)
            {
                if (cardRoom >= 0) Click(null, 0.9f); // closing the open card
                HideCard();
                return;
            }
            ShowCard(room);
            Click(room, 1.4f);
        }
        if (kb.escapeKey.wasPressedThisFrame && cardRoom >= 0) { Click(null, 0.9f); HideCard(); }
    }

    public void InspectFloor(FloorPiece floor)
    {
        var service = EvaluationService.Instance;
        var room = floor != null ? service?.Space?.RoomAt(floor.level, floor.x, floor.z) : null;
        var report = room != null ? service.Live?.rooms.Find(r => r.id == room.id && r.level == floor.level) : null;
        if (report == null || report.id == cardRoom)
        {
            HideCard();
            return;
        }
        ShowCard(report);
        if (!VRModeManager.Instance.ControlPanelVisible) VRModeManager.Instance.ShowControlPanel();
        Click(report, 1.4f);
    }

    /// <summary>Confirmation sound for the inspect card, heard from the room when there is one.</summary>
    void Click(RoomReport room, float pitch)
    {
        if (FeedbackFX.I == null || EvaluationService.Instance == null) return;
        var cam = Camera.main;
        var at = room != null ? EvaluationService.Instance.WorldOf(room.level, room.heart)
                              : cam != null ? cam.transform.position + cam.transform.forward * 2f : Vector3.zero;
        FeedbackFX.I.Chime(at, pitch);
    }

    RoomReport RoomUnderMouse(CommissionResult res, int level)
    {
        var cam = Camera.main; var mouse = Mouse.current;
        if (cam == null || mouse == null || grid == null || EvaluationService.Instance?.Space == null) return null;
        var ray = cam.ScreenPointToRay(mouse.position.ReadValue());
        var plane = new Plane(grid.transform.up, grid.transform.TransformPoint(new Vector3(0, grid.LevelBaseY(level), 0)));
        if (!plane.Raycast(ray, out float d)) return null;
        var local = grid.transform.InverseTransformPoint(ray.GetPoint(d));
        var sr = EvaluationService.Instance.Space.RoomAt(level, Mathf.FloorToInt(local.x / grid.cellSize), Mathf.FloorToInt(local.z / grid.cellSize));
        if (sr == null) return null;
        return res.rooms.Find(r => r.id == sr.id && r.level == level);
    }

    void ShowCard(RoomReport room)
    {
        if (card == null) BuildCard();
        cardRoom = room.id;
        var a = room.attributes;
        string Bar(float v) { int n = Mathf.RoundToInt(Mathf.Clamp(v, 0, 100) / 10f); return new string('|', n) + "<color=#5A5048>" + new string('|', 10 - n) + "</color>"; }
        string L(string name, float v, string note = "") => $"{name}<pos=36%>{Bar(v)}<pos=62%>{v:0}<size=13>{note}</size>\n";
        var sb = new System.Text.StringBuilder();
        sb.Append($"<b><size=22>{(string.IsNullOrEmpty(room.type) ? "Room (no use yet)" : room.label)}</size></b>\n");
        sb.Append(room.level == 0 ? "Ground floor" : "Floor " + (room.level + 1)).Append(room.reachable ? "" : "  <color=#F08070>not reachable</color>").Append("\n\n");
        sb.Append($"Area<pos=62%>{a.area:0.#} m²\n");
        sb.Append(L("Comfort", a.comfort, $"  ({a.comfortRaw} +{a.comfortPairBonus} pairs)"));
        sb.Append(L("Brightness", a.brightness, $"  ({a.exteriorWindows} win, {a.lamps} lamp)"));
        sb.Append(L("Privacy", a.privacy));
        sb.Append(L("Function", a.function));
        sb.Append(L("Accessibility", a.accessibility));
        sb.Append(L("Noise", a.noise, "  (low = quiet)"));
        if (a.style >= 0) sb.Append(L("Style match", a.style)); else sb.Append("Style match<pos=62%>no preference\n");
        if (room.issues.Count > 0) sb.Append("\n<color=#F08070>").Append(string.Join("\n", room.issues)).Append("</color>");
        sb.Append(VRModeManager.Active
            ? "\n<size=13><color=#A89C8C>Point at a floor and tap the trigger. Tap again to close.</color></size>"
            : "\n<size=13><color=#A89C8C>I on another room to switch, Esc to close</color></size>");
        cardText.text = sb.ToString();
        const float cardWidth = 420f;
        float textH = cardText.GetPreferredValues(cardText.text, cardWidth - 32f, 0f).y; // measure at the final width
        card.sizeDelta = new Vector2(cardWidth, Mathf.Min(textH + 30f, 560f));
        card.gameObject.SetActive(true);
    }

    void HideCard()
    {
        cardRoom = -1;
        if (card != null) card.gameObject.SetActive(false);
    }

    void BuildCard()
    {
        var canvasGo = new GameObject("RoomInspectCanvas", typeof(RectTransform));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 55;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        if (VRModeManager.Active) VRModeManager.Instance.AttachToPanel(canvas);
        var go = new GameObject("RoomInspectCard", typeof(RectTransform));
        go.transform.SetParent(canvasGo.transform, false);
        card = (RectTransform)go.transform;
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(1, 0);
        card.anchoredPosition = new Vector2(-20, 90);
        var background = go.AddComponent<Image>();
        background.color = new Color(0.17f, 0.15f, 0.13f, 0.94f);
        background.raycastTarget = false;
        var tgo = new GameObject("Text", typeof(RectTransform));
        tgo.transform.SetParent(card, false);
        var rt = (RectTransform)tgo.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(16, 12); rt.offsetMax = new Vector2(-16, -14);
        cardText = tgo.AddComponent<TextMeshProUGUI>();
        cardText.fontSize = 16;
        cardText.color = new Color(0.92f, 0.89f, 0.84f);
        cardText.alignment = TextAlignmentOptions.TopLeft;
        cardText.textWrappingMode = TextWrappingModes.NoWrap;
        cardText.raycastTarget = false;
    }
}
