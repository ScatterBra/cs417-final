using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
using UnityEngine.XR.Interaction.Toolkit.UI;

public sealed class QuestUIInteractionCaster : CurveInteractionCaster, IUIModelUpdater
{
    public RectTransform Panel { get; set; }
    readonly Vector3[] corners = new Vector3[4];

    bool IUIModelUpdater.UpdateUIModel(ref TrackedDeviceModel model, bool isSelectActive, in Vector2 scrollDelta)
    {
        if (!base.UpdateUIModel(ref model, isSelectActive, scrollDelta)) return false;
        if (Panel == null) return true;

        // XRI copies the stabilized physics samples into the UI model. Extend just
        // the last UI segment, so doors and other world targets keep their reach.
        var points = model.raycastPoints;
        int last = points.Count - 1;
        if (last < 1) return true;
        var start = points[last - 1];
        var segment = points[last] - start;
        float segmentLength = segment.magnitude;
        if (segmentLength <= Mathf.Epsilon) return true;

        Panel.GetWorldCorners(corners);
        float reachSquared = 0f;
        foreach (var corner in corners)
            reachSquared = Mathf.Max(reachSquared, (corner - start).sqrMagnitude);
        // Pass the farthest corner slightly so edge hits survive float rounding.
        float reach = Mathf.Sqrt(reachSquared) * 1.001f;
        if (reach > segmentLength)
            points[last] = start + segment * (reach / segmentLength);
        return true;
    }
}
