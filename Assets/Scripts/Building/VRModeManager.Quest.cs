using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Pieces brought over from Zonglin's quest-vr-controls branch, wired into this
/// branch's controls (trigger / wrist menu / tool palette):
/// <list type="bullet">
/// <item>A yellow frame around the UI control each controller ray is on
/// (<see cref="QuestUIHover"/>), and rays that reach the whole HUD panel even past
/// their normal cast distance (<see cref="QuestUIInteractionCaster"/>, set on the
/// Starter Assets near-far interactor prefab).</item>
/// <item>A clear spot to stand when walking in: a furnished room's centre may be
/// taken (<see cref="TryFindWalkEntry"/>, called by WalkController).</item>
/// </list>
/// </summary>
public partial class VRModeManager
{
    const float WalkEntryRadius = 0.20f; // body radius used to test a standing spot

    NearFarInteractor[] hoverPointers;
    QuestUIHover[] hoverFrames;
    RectTransform hoverRoot;

    void SetupQuestPointing(RectTransform hud)
    {
        hoverRoot = hud;
        foreach (var caster in origin.GetComponentsInChildren<QuestUIInteractionCaster>(true))
            caster.Panel = hud;
        hoverPointers = origin.GetComponentsInChildren<NearFarInteractor>(true);
        hoverFrames = new QuestUIHover[hoverPointers.Length];
    }

    /// <summary>Each ray's frame follows the control it would press (LateUpdate).</summary>
    void UpdateQuestUIHover()
    {
        if (hoverPointers == null || hoverRoot == null) return;
        for (int i = 0; i < hoverPointers.Length; i++)
        {
            var pointer = hoverPointers[i];
            GameObject hit = pointer != null && pointer.isActiveAndEnabled &&
                pointer.TryGetCurrentUIRaycastResult(out var result) ? result.gameObject : null;
            if (hoverFrames[i] == null)
            {
                if (hit == null) continue;
                var frame = new GameObject("Controller hover", typeof(RectTransform), typeof(CanvasRenderer), typeof(QuestUIHover));
                frame.transform.SetParent(hoverRoot, false);
                hoverFrames[i] = frame.GetComponent<QuestUIHover>();
            }
            hoverFrames[i].Show(hit);
        }
    }

    // Floor cells may contain furniture, especially at the centre of a furnished room.
    internal bool TryFindWalkEntry(Vector3 preferred, int level, out Vector3 entry)
    {
        entry = preferred;
        if (grid == null) return true;
        Physics.SyncTransforms();
        bool CanStand(Vector3 cell, out Vector3 feet)
        {
            feet = cell;
            if (!grid.TryGetCellAt(cell, out int x, out int z)) return false;
            bool tile = grid.HasFloor(x, z, level);
            if (level > 0 && !tile) return false;
            if (tile) feet.y = grid.FloorCenterWorld(x, z, level).y + grid.FloorScale().y * .5f;
            feet.y += .025f;
            float height = Mathf.Clamp(rig.InverseTransformPoint(xrCam.transform.position).y + .08f, .65f, 2.4f);
            return !Physics.CheckCapsule(feet + Vector3.up * (WalkEntryRadius + .02f),
                feet + Vector3.up * (height - WalkEntryRadius), WalkEntryRadius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }
        if (CanStand(preferred, out entry)) return true;
        float best = float.PositiveInfinity;
        for (int x = 0; x < grid.width; x++)
        for (int z = 0; z < grid.height; z++)
        {
            Vector3 cell = grid.FloorCenterWorld(x, z, level);
            cell.y = grid.transform.position.y + grid.LevelBaseY(level);
            float distance = (cell - preferred).sqrMagnitude;
            if (distance >= best || !CanStand(cell, out var feet)) continue;
            entry = feet;
            best = distance;
        }
        return !float.IsPositiveInfinity(best);
    }
}
