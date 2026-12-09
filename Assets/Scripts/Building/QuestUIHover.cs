using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>A high-contrast frame around the UI control hit by one Quest pointer.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class QuestUIHover : MaskableGraphic, ILayoutIgnorer
{
    public bool ignoreLayout => true;

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

    public void Show(GameObject hit)
    {
        // Match XRUIInputModule's press routing. Labels/icons may be hit first;
        // an overlapping modal can also absorb the ray without offering an action.
        GameObject target = ExecuteEvents.GetEventHandler<IPointerDownHandler>(hit);
        if (target == null) target = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
        if (target == null || !target.activeInHierarchy ||
            (target.TryGetComponent<Selectable>(out var control) && !control.IsInteractable()))
        {
            if (gameObject.activeSelf) gameObject.SetActive(false);
            return;
        }

        if (rectTransform.parent != target.transform)
        {
            rectTransform.SetParent(target.transform, false);
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.offsetMin = rectTransform.offsetMax = Vector2.zero;
        }
        if (!gameObject.activeSelf) gameObject.SetActive(true);
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect rect = rectTransform.rect;
        float stroke = Mathf.Min(6f, Mathf.Min(rect.width, rect.height) * .12f);
        if (stroke <= 0f) return;

        // The fill identifies the entire target. Both light and dark borders stay
        // visible over selected buttons, custom tints, and the high contrast HUD.
        AddQuad(mesh, rect, new Color32(255, 219, 69, 38));
        AddFrame(mesh, rect, stroke, new Color32(25, 22, 16, 255));
        rect.xMin += stroke * .3f;
        rect.yMin += stroke * .3f;
        rect.xMax -= stroke * .3f;
        rect.yMax -= stroke * .3f;
        AddFrame(mesh, rect, stroke * .7f, new Color32(255, 223, 68, 255));
    }

    static void AddFrame(VertexHelper mesh, Rect r, float width, Color32 color)
    {
        AddQuad(mesh, Rect.MinMaxRect(r.xMin, r.yMin, r.xMax, r.yMin + width), color);
        AddQuad(mesh, Rect.MinMaxRect(r.xMin, r.yMax - width, r.xMax, r.yMax), color);
        AddQuad(mesh, Rect.MinMaxRect(r.xMin, r.yMin + width, r.xMin + width, r.yMax - width), color);
        AddQuad(mesh, Rect.MinMaxRect(r.xMax - width, r.yMin + width, r.xMax, r.yMax - width), color);
    }

    static void AddQuad(VertexHelper mesh, Rect rect, Color32 color)
    {
        int first = mesh.currentVertCount;
        mesh.AddVert(new Vector3(rect.xMin, rect.yMin), color, Vector2.zero);
        mesh.AddVert(new Vector3(rect.xMin, rect.yMax), color, Vector2.zero);
        mesh.AddVert(new Vector3(rect.xMax, rect.yMax), color, Vector2.zero);
        mesh.AddVert(new Vector3(rect.xMax, rect.yMin), color, Vector2.zero);
        mesh.AddTriangle(first, first + 1, first + 2);
        mesh.AddTriangle(first, first + 2, first + 3);
    }
}
