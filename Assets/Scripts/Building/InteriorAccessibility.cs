using UnityEngine;
using UnityEngine.UI;

// Change the submitted vertex colors, so producers can continue updating their normal
// colors every frame. Reverting the setting always reveals the current selection state.
[DisallowMultipleComponent]
public class InteriorAccessibility : BaseMeshEffect
{
    public override void ModifyMesh(VertexHelper vertices)
    {
        if (!IsActive() || vertices.currentVertCount == 0) return;
        var source = graphic.color;
        Color tint;
        if (graphic is RawImage)
            tint = new Color(.12f, .12f, .12f, source.a);
        else if (graphic is Image image && image.preserveAspect)
            tint = source == GameUI.AccentColor ? new Color(1f, .85f, .1f) : source;
        else if (source == GameUI.AccentColor)
            tint = new Color(.40f, .20f, .01f); // white type stays legible on a selected button
        else if (source == GameUI.ButtonColor || (source.a == 0f && TryGetComponent<Button>(out _)))
            tint = new Color(.13f, .16f, .20f);
        else if (source.a > 0f && source.a < 1f && graphic is Image fill && fill.sprite == null &&
                 transform.childCount > 0 && !TryGetComponent<Button>(out _) &&
                 (source.grayscale < .28f || Mathf.Max(source.r, source.g, source.b) -
                                              Mathf.Min(source.r, source.g, source.b) < .12f))
            tint = Color.black;
        else
            return; // Keep material swatches, pictograms, progress bars, masks and accessibility cues.
        var vertex = new UIVertex();
        for (int i = 0; i < vertices.currentVertCount; i++)
        {
            vertices.PopulateUIVertex(ref vertex, i);
            vertex.color = tint;
            vertices.SetUIVertex(vertex, i);
        }
    }
}
