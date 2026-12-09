using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Undo history: the Undo button opens a list of the plot's recent steps
/// (newest first). Tapping a step goes back to just before it, undoing it and
/// everything after it at once. Ctrl+Z still undoes a single step.
/// </summary>
public partial class GameUI
{
    RectTransform historyPanel;
    RectTransform historyContent;
    TMP_Text historyEmpty;
    int historyShownCount = -1;
    float historyRefreshAt;

    const float HistoryW = 440f, HistoryRowH = 40f, HistoryListH = 9 * HistoryRowH;

    bool HistoryOpen => historyPanel != null && historyPanel.gameObject.activeSelf;
    internal RectTransform HistoryPanel => historyPanel; // VR: re-centred in front of the eyes

    void BuildHistoryPanel(Transform root)
    {
        float h = 108f + HistoryListH + 16f;
        historyPanel = MakePanel(root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -150f), new Vector2(HistoryW, h));
        historyPanel.GetComponent<Image>().color = new Color(PanelColor.r, PanelColor.g, PanelColor.b, 0.92f);

        Label(historyPanel, "HISTORY", 15, new Vector2(18f, -14f), new Vector2(200f, 22f), new Color(1f, 1f, 1f, 0.55f)).characterSpacing = 8f;
        var close = MakeButton(historyPanel, "×", Vector2.zero, new Vector2(36f, 36f), () => SetHistoryVisible(false));
        PlaceTopLeft((RectTransform)close.transform, new Vector2(HistoryW - 46f, -8f));
        close.GetComponent<Image>().color = Color.clear;

        var undoLast = MakeButton(historyPanel, "Undo last step  (Ctrl+Z)", Vector2.zero, new Vector2(HistoryW - 36f, 40f), () => bm.Undo());
        PlaceTopLeft((RectTransform)undoLast.transform, new Vector2(18f, -42f));
        undoLast.GetComponentInChildren<TMP_Text>().fontSize = 20;

        Label(historyPanel, "Tap a step to go back to just before it.", 17, new Vector2(18f, -88f), new Vector2(HistoryW - 36f, 22f),
            new Color(1f, 1f, 1f, 0.6f), fontSerif);

        // scroll list
        var vpGo = new GameObject("List", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
        vpGo.transform.SetParent(historyPanel, false);
        var vp = (RectTransform)vpGo.transform;
        PlaceTopLeft(vp, new Vector2(18f, -116f));
        vp.sizeDelta = new Vector2(HistoryW - 36f, HistoryListH);
        vpGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.18f);
        historyContent = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
        historyContent.SetParent(vp, false);
        historyContent.anchorMin = new Vector2(0f, 1f);
        historyContent.anchorMax = new Vector2(1f, 1f);
        historyContent.pivot = new Vector2(0.5f, 1f);
        historyContent.offsetMin = historyContent.offsetMax = Vector2.zero;
        var sr = vpGo.GetComponent<ScrollRect>();
        sr.content = historyContent;
        sr.viewport = vp;
        sr.horizontal = false;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = 30f;

        historyEmpty = Label(vp, "No steps yet. Build something!", 18, new Vector2(12f, -10f), new Vector2(HistoryW - 60f, 26f),
            new Color(1f, 1f, 1f, 0.55f), fontSerif);

        historyPanel.gameObject.SetActive(false);
    }

    void ToggleHistory() => SetHistoryVisible(!HistoryOpen);

    void SetHistoryVisible(bool show)
    {
        if (historyPanel == null) return;
        if (show)
        {
            ShowBrief(false); // same corner
            historyShownCount = -1; // force a rebuild
        }
        historyPanel.gameObject.SetActive(show);
        if (show) historyPanel.SetAsLastSibling();
    }

    void UpdateHistory()
    {
        if (!HistoryOpen || bm == null) return;
        if (bm.UndoCount == historyShownCount && Time.unscaledTime < historyRefreshAt) return;
        historyShownCount = bm.UndoCount;
        historyRefreshAt = Time.unscaledTime + 1f; // "12s ago" stays current
        RebuildHistoryRows();
    }

    void RebuildHistoryRows()
    {
        for (int i = historyContent.childCount - 1; i >= 0; i--) Destroy(historyContent.GetChild(i).gameObject);
        int n = bm.UndoCount;
        historyEmpty.gameObject.SetActive(n == 0);
        float y = 0f;
        for (int i = n - 1; i >= 0; i--) // newest first
        {
            int step = i;
            var btn = MakeButton(historyContent, "", Vector2.zero, new Vector2(HistoryW - 44f, HistoryRowH - 4f), () => bm.UndoTo(step));
            var rt = (RectTransform)btn.transform;
            PlaceTopLeft(rt, new Vector2(4f, y - 2f));
            btn.GetComponent<Image>().color = i == n - 1 ? new Color(1f, 1f, 1f, 0.10f) : new Color(1f, 1f, 1f, 0.04f);
            var label = btn.GetComponentInChildren<TMP_Text>();
            label.fontSize = 18;
            label.alignment = TextAlignmentOptions.Left;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.rectTransform.sizeDelta = new Vector2(HistoryW - 72f, HistoryRowH - 4f);
            label.text = "<color=#8A939C>" + (i + 1).ToString("00") + "</color>  " + bm.UndoLabel(i)
                       + "<pos=78%><color=#8A939C>" + Ago(bm.UndoAge(i)) + "</color>";
            y -= HistoryRowH;
        }
        historyContent.sizeDelta = new Vector2(0f, -y);
    }

    static string Ago(float seconds) =>
        seconds < 5f ? "just now" : seconds < 60f ? (int)seconds + "s ago" : (int)(seconds / 60f) + "m ago";

    // ---- small layout helpers ----------------------------------------------------

    static void PlaceTopLeft(RectTransform rt, Vector2 offset)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = offset;
    }

    TMP_Text Label(Transform parent, string text, float size, Vector2 topLeft, Vector2 box, Color color, TMP_FontAsset face = null)
    {
        var t = MakeLabel(parent, text, size, Vector2.zero, box, face);
        PlaceTopLeft((RectTransform)t.transform, topLeft);
        t.alignment = TextAlignmentOptions.TopLeft;
        t.color = color;
        t.raycastTarget = false;
        return t;
    }
}
