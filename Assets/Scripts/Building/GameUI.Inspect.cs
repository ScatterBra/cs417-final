using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Structure HUD additions: the building-supplies counter under the budget
/// (TDD 1e) and the inspect panel that lists a piece's stats in View mode (TDD 1d).
/// </summary>
public partial class GameUI
{
    TMP_Text suppliesText;
    RectTransform inspectPanel;
    TMP_Text inspectTitle, inspectBody;
    Image inspectSwatch;
    Component inspectShown;
    float inspectRefreshAt, showComfortUntil;
    string comfortNotice;
    int comfortNoticeFrame = -1;
    MaterialPropertyBlock inspectedFinish;

    static readonly string[] StatNames = { "Cost", "Material", "Color", "Height", "Floor", "Rotation", "Width", "Support" };

    // ---- supplies (1e) ---------------------------------------------------------

    /// <summary>Top-left column under the Save/Load/Reset row, one supply per line.</summary>
    void BuildSuppliesLabel(Transform dyn)
    {
        suppliesText = MakeLabel(dyn, "", 22, Vector2.zero, new Vector2(300f, 150f));
        suppliesText.raycastTarget = false;
        suppliesText.alignment = TextAlignmentOptions.TopLeft;
        suppliesText.lineSpacing = 12f;
        var rt = (RectTransform)suppliesText.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(30f, -158f); // the button row ends ~146 px down
    }

    /// <summary>Wood / Plaster / Glass / Roof tile, "left / stock": the left amount
    /// shrinks as you build and turns orange then red as it runs out. Hidden while
    /// the inspect panel or the brief (same corner) is open.</summary>
    void UpdateSupplies(bool menuOpen)
    {
        if (suppliesText == null) return;
        var b = mission != null && mission.HasBrief ? mission.Current : null;
        bool covered = (inspectPanel != null && inspectPanel.gameObject.activeSelf)
                       || (clientBrief != null && clientBrief.Visible)
                       || HistoryOpen;
        if (menuOpen || covered || b == null || !b.HasSupplies || bm == null || bm.grid == null)
        {
            suppliesText.text = "";
            return;
        }
        var used = bm.grid.ComputeMaterialUse();
        suppliesText.text = Supply("Wood", b.wood - used.wood, b.wood) + "\n"
                          + Supply("Plaster", b.plaster - used.plaster, b.plaster) + "\n"
                          + Supply("Glass", b.glass - used.glass, b.glass) + "\n"
                          + Supply("Roof tile", b.roofTile - used.tile, b.roofTile);
    }

    static string Supply(string name, int left, int stock)
    {
        string col = left <= 0 ? "#FF6A5A" : left < stock * 0.15f ? "#FFC266" : "#FFFFFF";
        return "<color=#B8C2CC>" + name + "</color><pos=48%><color=" + col + ">" + left
             + "</color><color=#8A939C> / " + stock + "</color>";
    }

    // ---- inspect panel (1d) ------------------------------------------------------

    void BuildInspectPanel(Transform root)
    {
        inspectPanel = MakePanel(root, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(20f, 20f), new Vector2(400f, 420f));
        inspectPanel.GetComponent<Image>().color = new Color(PanelColor.r, PanelColor.g, PanelColor.b, 0.9f);

        // same left edge as the title below it (both 320 wide, centred at x = -20)
        var tag = MakeLabel(inspectPanel, "INSPECT", 15, new Vector2(-20f, 186f), new Vector2(320f, 22f));
        tag.alignment = TextAlignmentOptions.Left;
        tag.color = new Color(1f, 1f, 1f, 0.55f);
        tag.characterSpacing = 8f;

        inspectTitle = MakeLabel(inspectPanel, "", 30, new Vector2(-20f, 154f), new Vector2(320f, 40f));
        inspectTitle.alignment = TextAlignmentOptions.Left;
        inspectTitle.fontStyle = FontStyles.Bold;

        var swGo = new GameObject("Swatch", typeof(Image));
        swGo.transform.SetParent(inspectPanel, false);
        inspectSwatch = swGo.GetComponent<Image>();
        var srt = (RectTransform)swGo.transform;
        srt.anchorMin = srt.anchorMax = srt.pivot = new Vector2(0.5f, 0.5f);
        srt.anchoredPosition = new Vector2(150f, 154f);
        srt.sizeDelta = new Vector2(44f, 44f);

        inspectBody = MakeLabel(inspectPanel, "", 20, new Vector2(0f, -36f), new Vector2(360f, 330f), fontSerif);
        inspectBody.alignment = TextAlignmentOptions.TopLeft;
        inspectBody.lineSpacing = 10f;
        inspectBody.raycastTarget = false;

        var close = MakeButton(inspectPanel, "×", new Vector2(176f, 190f), new Vector2(36f, 36f), () => { if (bm != null) bm.CloseInspect(); });
        close.GetComponent<Image>().color = Color.clear;

        inspectPanel.gameObject.SetActive(false);
    }

    internal void NotifyComfortChange(FurniturePiece piece, string item, int value, int change)
    {
        if (bm == null || !bm.SessionStarted || piece.level != bm.currentLevel ||
            MenuOpen || InteriorModalOpen || (bm.tool != BuildManager.Tool.Furniture && !bm.OverviewOn)) return;
        if (bm.Inspected != null && bm.Inspected != piece) return;
        if (comfortNoticeFrame == Time.frameCount) return;
        comfortNoticeFrame = Time.frameCount;
        showComfortUntil = Time.unscaledTime + 2.2f;
        comfortNotice = $"{item} comfort {value} ({(change > 0 ? "+1" : "-1")})";
    }

    void InspectFurniture(FurniturePiece piece)
    {
        var item = bm.grid.FindItem(piece.itemName);
        if (item == null) return;
        var comfort = piece.GetComponent<FurnitureComfort>();
        var size = GridSystem.FurnFootprint(item, piece.rot);
        var stats = item.stats;
        inspectTitle.text = item.DisplayName;
        inspectSwatch.color = item.color;
        if (piece.finish != FurnitureFinish.Original && piece.GetComponentInChildren<Renderer>() is Renderer renderer)
        {
            inspectedFinish ??= new MaterialPropertyBlock();
            renderer.GetPropertyBlock(inspectedFinish);
            if (inspectedFinish.HasColor("_BaseColor")) inspectSwatch.color = inspectedFinish.GetColor("_BaseColor");
        }
        var lines = new System.Text.StringBuilder();
        void Row(string name, string value) => lines.Append("<color=#9AA6B2>").Append(name)
            .Append("</color><pos=34%>").Append(value).Append('\n');
        Row("Cost", "$" + item.price.ToString("N0"));
        Row("Footprint", $"{size.x:0.##} x {size.y:0.##} m");
        Row("Floor / angle", $"{piece.level + 1}  /  {piece.rot * 90}°");
        Row("Finish", piece.finish.ToString());
        Row("Comfort", $"{stats.comfort + (comfort != null ? comfort.Bonus : 0)}  (base {stats.comfort})");
        Row("Utility", stats.utility.ToString());
        Row("Design", stats.design.ToString());
        Row("Trend", stats.trendiness.ToString());
        Row("Nearby", comfort != null ? comfort.Partners : "None");
        inspectBody.text = lines.ToString();
    }

    void UpdateInspectPanel()
    {
        if (inspectPanel == null || bm == null || bm.grid == null) return;
        var piece = bm.OverviewOn ? bm.Inspected : null;
        var furniture = piece as FurniturePiece;
        GridSystem.PieceInfo info = default;
        bool show = furniture != null || (piece != null && bm.grid.TryDescribe(piece, out info));
        if (inspectPanel.gameObject.activeSelf != show) inspectPanel.gameObject.SetActive(show);
        if (!show) { inspectShown = null; return; }

        // refresh on a new selection, then a few times a second (support can change)
        if (piece == inspectShown && Time.unscaledTime < inspectRefreshAt) return;
        inspectShown = piece;
        inspectRefreshAt = Time.unscaledTime + 0.3f;
        if (furniture != null) { InspectFurniture(furniture); return; }

        inspectTitle.text = info.title;
        inspectSwatch.color = new Color(info.color.r, info.color.g, info.color.b, 1f);
        string colorHex = "#" + ColorUtility.ToHtmlStringRGB(info.color);
        string[] values =
        {
            "$" + info.cost.ToString("N0"),
            info.material,
            "<color=" + colorHex + ">■</color> " + colorHex,
            info.height.ToString("0.0#") + " m",
            (info.level + 1) + (info.level == 0 ? " (ground)" : ""),
            info.rotation,
            info.width,
            info.supported ? info.support : "<color=#FF6A5A>" + info.support + "</color>",
        };
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < StatNames.Length; i++)
            sb.Append("<color=#9AA6B2>").Append(StatNames[i]).Append("</color><pos=34%>").Append(values[i]).Append('\n');
        sb.Append("\n<color=#9AA6B2>Uses</color><pos=34%>").Append(info.supplies.ToString());
        inspectBody.text = sb.ToString();
    }
}
