using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Per-piece comfort responds gradually to compatible furniture on the same storey.</summary>
[DisallowMultipleComponent]
public sealed class FurnitureComfort : MonoBehaviour
{
    public const float NeighborRange = 2.5f;
    const float TickSeconds = 1f;
    const int BonusPerPair = 2;

    static readonly (string first, string second)[] pairs =
    {
        ("Sofa", "Lamp"), ("Table", "Chair"), ("Bed", "Wardrobe"),
        ("ReadingBench", "Lamp"), ("Sofa", "Table"), ("Bed", "Lamp")
    };

    FurniturePiece piece;
    GridSystem grid;
    FurnitureItem item;
    float nextTick;
    int activePairs;
    public int Bonus { get; private set; }
    public int TargetBonus { get; private set; }
    public int Current => (item != null ? item.stats.comfort : 0) + Bonus;
    public string Partners { get; private set; } = "None";

    void Start()
    {
        piece = GetComponent<FurniturePiece>();
        grid = GetComponentInParent<GridSystem>();
        if (piece == null || grid == null || (item = grid.FindItem(piece.itemName)) == null)
        {
            enabled = false;
            return;
        }
        nextTick = Time.time + TickSeconds;
    }

    void Update()
    {
        if (Time.time < nextTick) return;
        nextTick = Time.time + TickSeconds;
        int mask = 0;
        foreach (var other in grid.EnumerateFurniture())
        {
            if (other == null || other == piece || other.level != piece.level) continue;
            Vector3 delta = other.transform.localPosition - piece.transform.localPosition;
            if (delta.x * delta.x + delta.z * delta.z > NeighborRange * NeighborRange) continue;
            for (int i = 0; i < pairs.Length; i++)
            {
                var (a, b) = pairs[i];
                if ((piece.itemName == a && other.itemName == b) || (piece.itemName == b && other.itemName == a))
                    mask |= 1 << i;
            }
        }

        if (mask != activePairs)
        {
            activePairs = mask;
            var partners = new List<string>();
            for (int i = 0; i < pairs.Length; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                var (a, b) = pairs[i];
                var partner = grid.FindItem(piece.itemName == a ? b : a);
                partners.Add(partner.DisplayName);
            }
            TargetBonus = BonusPerPair * partners.Count;
            Partners = partners.Count == 0 ? "None" : string.Join(", ", partners);
        }

        int change = Math.Sign(TargetBonus - Bonus);
        if (change == 0) return;
        Bonus += change;
        GameUI.Instance?.NotifyComfortChange(piece, item.DisplayName, Current, change);
    }
}
