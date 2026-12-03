using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public partial class GameUI
{
    readonly HashSet<string> seenHints = new HashSet<string>();
    RectTransform lessonTip;

    internal void TeachPlacement(string id)
    {
        string message = id switch
        {
            "preview" => "Point at the floor to preview this piece.",
            "confirm" => "Rotate the preview, then press the check mark to place it.",
            "move" => "Pick a placed piece, choose its new spot, then confirm.",
            "finish" => "Touch a placed piece to change only its finish.",
            _ => null
        };
        if (message != null) TeachOnce(id, rootCanvas.transform as RectTransform, message, 0, true);
    }

    internal void TeachOnce(string id, RectTransform target, string message, float offset, bool besideTools = false)
    {
        if (!isActiveAndEnabled || !seenHints.Add(id)) return;
        if (lessonTip != null) Destroy(lessonTip.gameObject);
        Vector2 anchor = besideTools ? new Vector2(1, 0) : Vector2.one * .5f;
        Vector2 pivot = besideTools ? new Vector2(1, 0) : Vector2.one * .5f;
        Vector2 position = besideTools ? new Vector2(-156, 265) : new Vector2(0, offset);
        lessonTip = MakePanel(target, anchor, pivot, position, new Vector2(350, 62));
        lessonTip.name = "DecorationTip_" + id;
        var background = lessonTip.GetComponent<Image>();
        background.color = new Color(.08f,.15f,.17f,.98f);
        background.raycastTarget = false;
        MakeLabel(lessonTip, message, 18, Vector2.zero, new Vector2(330, 59)).raycastTarget = false;
        StartCoroutine(ExpireTip(lessonTip));
    }

    IEnumerator ExpireTip(RectTransform tip)
    {
        yield return new WaitForSecondsRealtime(4.5f);
        if (tip != null) Destroy(tip.gameObject);
    }
}
