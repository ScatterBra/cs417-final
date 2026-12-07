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
