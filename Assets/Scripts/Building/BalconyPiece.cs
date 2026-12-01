using UnityEngine;

/// <summary>
/// An outdoor deck slab on one cell of an upper storey (level 1+). Kept apart
/// from floor tiles: a balcony is not part of a room and never counts as a
/// floor for walls, but railings and half-walls may stand on its edges.
/// Needs a pillar on the storey below at one of its four corners.
/// </summary>
public class BalconyPiece : MonoBehaviour
{
    public int x;
    public int z;
    public int level;
    public string styleName; // SurfaceStyle asset name in Resources/BalconyStyles
}
