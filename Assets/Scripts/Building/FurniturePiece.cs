using UnityEngine;

/// <summary>
/// A placed furniture instance. (sx, sz) is the min corner of the rotated
/// footprint in quarter-cell sub-grid units; rot 0..3 with forward = +Z
/// rotated by 90° * rot.
/// </summary>
public enum FurnitureFinish { Original, Amber, Teal, Linen, Denim, Terracotta, Saddle, Mulberry, Oat, Rosewood, Slate }

[RequireComponent(typeof(FurnitureComfort))]
public class FurniturePiece : MonoBehaviour
{
    public string itemName;
    public int sx;
    public int sz;
    public int rot;
    public int level;
    public FurnitureFinish finish;
}
