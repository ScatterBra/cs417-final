using System.Collections.Generic;
using UnityEngine;

// Append only: values are stored by name in saves and by index in scenes.
public enum WallOpening { None, Door, Window, Shoji, ArchedDoor, Tokonoma }

/// <summary>
/// Per-wall data riding on the wall GameObject. Edge occupancy stays binary in
/// GridSystem; style and opening are orthogonal attributes of an existing wall,
/// so new wall styles and new opening kinds never multiply into combined states.
/// </summary>
public class WallPiece : MonoBehaviour
{
    public int x;
    public int z;
    public int dir;
    public int level;
    public int styleId;      // legacy, unused
    public string styleName; // SurfaceStyle asset name within this piece's kind catalog
    public WallOpening opening = WallOpening.None;

    public bool IsDoorOpen { get; private set; }
    WallOpening builtDoorKind;
    Transform primaryLeaf, secondaryLeaf;
    Vector3 primaryClosed, secondaryClosed;
    float openingWidth, openingHeight, wallHeight, wallDepth, swingAngle;
    GameObject closedModel;
    MeshRenderer[] alternateRenderers;

    internal void BindDoor(Transform primary, Transform secondary, float width, float height,
        float totalHeight, float depth, GameObject closedDoorModel, MeshRenderer[] proceduralRenderers)
    {
        if (builtDoorKind != opening || primary == null) IsDoorOpen = false;
        builtDoorKind = opening;
        primaryLeaf = primary;
        secondaryLeaf = secondary;
        openingWidth = width;
        openingHeight = height;
        wallHeight = totalHeight;
        wallDepth = depth;
        closedModel = closedDoorModel;
        alternateRenderers = proceduralRenderers;
        if (primary == null) return;
        primaryClosed = primary.localPosition;
        if (secondary != null) secondaryClosed = secondary.localPosition;
        ApplyDoorPose();
    }

    public bool TryToggleDoor(Vector3 userPosition, CharacterController userCollider = null)
    {
        if (primaryLeaf == null || !GridSystem.IsDoorLike(opening)) return false;
        if (IsDoorOpen && userCollider != null && userCollider.enabled)
        {
            // Leave the passage open while the walking capsule straddles the closed leaf.
            var center = transform.InverseTransformPoint(userCollider.transform.TransformPoint(userCollider.center));
            var scale = transform.lossyScale;
            float radius = userCollider.radius * Mathf.Max(userCollider.transform.lossyScale.x, userCollider.transform.lossyScale.z);
            float halfHeight = userCollider.height * userCollider.transform.lossyScale.y * .5f;
            if (Mathf.Abs(center.x) <= openingWidth * .5f + radius / scale.x
                && Mathf.Abs(center.z) <= wallDepth * .5f + radius / scale.z
                && center.y + halfHeight / scale.y > -wallHeight * .5f
                && center.y - halfHeight / scale.y < openingHeight - wallHeight * .5f)
                return false;
        }

        // Swing away from the approaching player, on either side of the wall.
        if (!IsDoorOpen) swingAngle = transform.InverseTransformPoint(userPosition).z >= 0f ? 90f : -90f;
        IsDoorOpen = !IsDoorOpen;
        ApplyDoorPose();
        return true;
    }

    void ApplyDoorPose()
    {
        if (secondaryLeaf == null)
            primaryLeaf.localRotation = Quaternion.Euler(0f, IsDoorOpen ? swingAngle : 0f, 0f);
        else
        {
            // Slide both paper leaves clear of the centre on their own tracks.
            float travel = IsDoorOpen ? openingWidth * .5f + .02f : 0f;
            primaryLeaf.localPosition = primaryClosed - Vector3.right * travel;
            secondaryLeaf.localPosition = secondaryClosed + Vector3.right * travel;
        }
        if (closedModel == null) return;
        closedModel.SetActive(!IsDoorOpen);
        foreach (var surface in alternateRenderers) surface.enabled = IsDoorOpen;
    }

    // Cache per renderer so patterned models and multi-material frames restore exactly.
    Dictionary<Renderer, Material[]> originalMaterials;

    internal void SetPreviewMaterial(Material translucent)
    {
        if (translucent == null)
        {
            if (originalMaterials == null) return;
            foreach (var entry in originalMaterials)
                if (entry.Key != null) entry.Key.sharedMaterials = entry.Value;
            originalMaterials.Clear();
            return;
        }

        originalMaterials ??= new Dictionary<Renderer, Material[]>();
        foreach (var surface in GetComponentsInChildren<MeshRenderer>(true))
        {
            if (originalMaterials.ContainsKey(surface)) continue;
            var slots = surface.sharedMaterials;
            originalMaterials.Add(surface, slots);
            var preview = new Material[slots.Length];
            for (int i = 0; i < preview.Length; i++) preview[i] = translucent;
            surface.sharedMaterials = preview;
        }
    }
}
