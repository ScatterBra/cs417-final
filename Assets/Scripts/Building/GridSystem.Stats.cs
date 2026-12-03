using UnityEngine;

/// <summary>
/// Statted instances (TDD 1d): every structural piece reports Cost, Material,
/// Color, Height, Floor Level, Rotation, Width and Support for the inspect panel.
/// Support uses the same checks as the placement rules, so a piece whose
/// foundation was erased afterwards shows up as unsupported.
/// </summary>
public partial class GridSystem
{
    public struct PieceInfo
    {
        public string title;
        public int cost;
        public string material;
        public Color color;
        public float height;
        public int level;
        public string rotation;
        public string width;
        public string support;
        public bool supported;
        public MaterialBill supplies;
    }

    /// <summary>The placed piece a collider belongs to (null for anything else).</summary>
    public static Component PieceOf(Collider col)
    {
        if (col == null) return null;
        return (Component)col.GetComponentInParent<FurniturePiece>()
            ?? (Component)col.GetComponentInParent<WallPiece>()
            ?? (Component)col.GetComponentInParent<EdgePiece>()
            ?? (Component)col.GetComponentInParent<PillarPiece>()
            ?? (Component)col.GetComponentInParent<BalconyPiece>()
            ?? (Component)col.GetComponentInParent<PlatformPiece>()
            ?? (Component)col.GetComponentInParent<RoofFixturePiece>()
            ?? (Component)col.GetComponentInParent<StairPiece>()
            ?? (Component)col.GetComponentInParent<RoofPiece>()
            ?? col.GetComponentInParent<FloorPiece>();
    }

    static string StyleLabel(SurfaceStyle s, string fallback) =>
        s == null ? fallback : string.IsNullOrEmpty(s.displayName) ? s.name : s.displayName;

    static Color ColorOf(SurfaceStyle s, Material fallback)
    {
        if (s != null) return s.color;
        if (fallback != null && fallback.HasProperty("_BaseColor")) return fallback.GetColor("_BaseColor");
        return Color.gray;
    }

    static string Metres(float v) => v.ToString("0.0#") + " m";
    static string Facing(int dir) => dir == 0 ? "0° (runs along X)" : "90° (runs along Z)";

    public bool TryDescribe(Component piece, out PieceInfo info)
    {
        info = default;
        switch (piece)
        {
            case WallPiece w:
            {
                var style = FindWallKindStyle(w.opening, w.styleName);
                string label = OpeningLabel(w.opening);
                info.title = char.ToUpperInvariant(label[0]) + label.Substring(1);
                info.cost = wallPrice + OpeningPrice(w.opening);
                info.material = StyleLabel(style, "Plaster");
                info.color = ColorOf(style, w.opening == WallOpening.None ? wallMaterial : frameMaterial);
                info.height = wallHeight;
                info.level = w.level;
                info.rotation = Facing(w.dir);
                info.width = w.opening == WallOpening.None ? Metres(cellSize)
                    : w.opening == WallOpening.Tokonoma ? Metres(cellSize) + " (alcove " + Metres(cellSize * 0.9f) + " × 0.45 m)"
                    : Metres(cellSize) + " (opening " + Metres(cellSize * (w.opening == WallOpening.Window ? 0.7f : 0.85f)) + ")";
                info.supported = w.opening != WallOpening.None || EdgeHasFloor(w.x, w.z, w.dir, w.level);
                info.support = w.opening != WallOpening.None ? "Set into a wall"
                    : info.supported ? "Stands on a floor tile" : "No floor under it!";
                info.supplies = BillForWall(w.opening);
                return true;
            }
            case EdgePiece e:
            {
                var style = FindEdgeStyle(e.kind, e.styleName);
                string label = EdgeLabel(e.kind);
                info.title = char.ToUpperInvariant(label[0]) + label.Substring(1);
                info.cost = EdgePrice(e.kind);
                info.material = StyleLabel(style, IsMasonryEdge(e.kind) ? "Plaster" : "Wood");
                info.color = ColorOf(style, frameMaterial);
                info.height = EdgeHeight(e.kind);
                info.level = e.level;
                info.rotation = Facing(e.dir);
                info.width = Metres(cellSize);
                switch (e.kind)
                {
                    case EdgeKind.Fence:
                        info.supported = e.level == 0;
                        info.support = "Posts in the ground";
                        break;
                    case EdgeKind.FenceGate:
                        info.supported = EdgeHasFenceInLine(e.x, e.z, e.dir, e.level);
                        info.support = info.supported ? "Hung in a fence" : "No fence beside it!";
                        break;
                    default:
                        info.supported = EdgeHasDeck(e.x, e.z, e.dir, e.level);
                        info.support = info.supported ? "Stands on a floor or balcony" : "Nothing under it!";
                        break;
                }
                info.supplies = BillForEdge(e.kind);
                return true;
            }
            case FloorPiece f:
            {
                var style = FindFloorStyle(f.styleName);
                info.title = "Floor tile";
                info.cost = floorPrice;
                info.material = StyleLabel(style, "Wood");
                info.color = ColorOf(style, floorMaterial);
                info.height = 0.12f;
                info.level = f.level;
                info.rotation = "0° (square)";
                info.width = Metres(cellSize) + " × " + Metres(cellSize);
                info.supported = LevelHasStairAccess(f.level);
                info.support = f.level == 0 ? "On the ground"
                    : info.supported ? "Upper floor, reached by stairs" : "No stairs reach this floor!";
                info.supplies = BillForFloor();
                return true;
            }
            case StairPiece s:
            {
                int tx = s.x + StairDX[s.rot], tz = s.z + StairDZ[s.rot];
                info.title = "Staircase";
                info.cost = stairPrice;
                info.material = "Wood";
                info.color = ColorOf(null, floorMaterial);
                info.height = wallHeight;
                info.level = s.level;
                info.rotation = (s.rot * 90) + "° (climbs " + (s.rot == 0 ? "+X" : s.rot == 1 ? "+Z" : s.rot == 2 ? "−X" : "−Z") + ")";
                info.width = Metres(cellSize) + " × " + Metres(cellSize * 2f);
                info.supported = s.level == 0 || (HasFloor(s.x, s.z, s.level) && HasFloor(tx, tz, s.level));
                info.support = s.level == 0 ? "On the ground"
                    : info.supported ? "Stands on floor tiles" : "No floor under it!";
                info.supplies = BillForStair();
                return true;
            }
            case RoofPiece r:
            {
                int cells = 0;
                foreach (var kv in roofs) if (kv.Value == r) cells++;
                float h = 0f;
                foreach (var rend in r.GetComponentsInChildren<Renderer>()) h = Mathf.Max(h, rend.bounds.size.y);
                info.title = r.shape + " roof";
                info.cost = cells * roofPricePerCell;
                info.material = r.shape == RoofShape.Flat ? "Plaster slab" : "Clay roof tile";
                info.color = ColorOf(null, r.shape == RoofShape.Flat ? flatRoofMaterial : roofMaterial);
                info.height = h;
                info.level = r.level;
                info.rotation = r.shape == RoofShape.Gable ? "Ridge along the long side" : "—";
                info.width = cells + " cells (" + (cells * cellSize * cellSize).ToString("0") + " m²)";
                info.supported = cells > 0;
                info.support = "Walls of " + Storey(r.level - 1);
                info.supplies = BillForRoofCell(r.shape) * cells;
                return true;
            }
            case PillarPiece p:
            {
                var style = FindSupportStyle(pillarStyles, p.styleName);
                info.title = "Pillar";
                info.cost = pillarPrice;
                info.material = StyleLabel(style, "Wood");
                info.color = ColorOf(style, frameMaterial);
                info.height = wallHeight;
                info.level = p.level;
                info.rotation = "0° (square)";
                info.width = Metres(pillarWidth) + " × " + Metres(pillarWidth);
                info.supported = p.level == 0 || PillarRuleStands(p.x, p.z, p.level);
                info.support = p.level == 0 ? "On the ground"
                    : info.supported ? "Stands on a floor or balcony" : "Nothing under it!";
                info.supplies = BillForPillar();
                return true;
            }
            case RoofFixturePiece fx:
            {
                var style = FindSupportStyle(fixtureStyles[fx.kind], fx.styleName);
                string label = FixtureLabel(fx.kind);
                info.title = char.ToUpperInvariant(label[0]) + label.Substring(1);
                info.cost = FixturePrice(fx.kind);
                info.material = StyleLabel(style, fx.kind == RoofFixtureKind.Skylight ? "Glass and timber" : "Brick");
                info.color = ColorOf(style, frameMaterial);
                info.height = fx.kind == RoofFixtureKind.Chimney ? chimneyRise : 0.12f;
                info.level = fx.level;
                info.rotation = fx.kind == RoofFixtureKind.Skylight
                    ? Mathf.RoundToInt(Vector3.Angle(Vector3.up, fx.seatNormal)) + "° (follows the roof slope)"
                    : "0° (plumb)";
                info.width = fx.kind == RoofFixtureKind.Skylight ? Metres(cellSize * 0.7f) + " × " + Metres(cellSize * 0.7f) : "0.5 m × 0.5 m";
                info.supported = CellHasRoof(fx.x, fx.z, fx.level);
                info.support = info.supported ? "Set in the roof" : "No roof under it!";
                info.supplies = BillForFixture(fx.kind);
                return true;
            }
            case PlatformPiece pf:
            {
                var style = FindSupportStyle(platformStyles[pf.kind], pf.styleName);
                string label = PlatformLabel(pf.kind);
                info.title = char.ToUpperInvariant(label[0]) + label.Substring(1);
                info.cost = PlatformPrice(pf.kind);
                info.material = StyleLabel(style, "Wood deck");
                info.color = ColorOf(style, floorMaterial);
                info.height = pf.kind == PlatformKind.Engawa ? engawaHeight : splitLevelRise;
                info.level = pf.level;
                info.rotation = "0° (square)";
                info.width = Metres(cellSize) + " × " + Metres(cellSize);
                if (pf.kind == PlatformKind.Engawa)
                {
                    info.supported = CellTouchesFloor(pf.x, pf.z, pf.level);
                    info.support = info.supported ? "Runs along the floor edge" : "Not attached to the house!";
                }
                else
                {
                    info.supported = HasFloor(pf.x, pf.z, pf.level);
                    info.support = info.supported ? "Raised on a floor tile" : "No floor under it!";
                }
                info.supplies = BillForPlatform(pf.kind);
                return true;
            }
            case BalconyPiece b:
            {
                var style = FindSupportStyle(balconyStyles, b.styleName);
                info.title = "Balcony";
                info.cost = balconyPrice;
                info.material = StyleLabel(style, "Wood deck");
                info.color = ColorOf(style, floorMaterial);
                info.height = balconyThickness;
                info.level = b.level;
                info.rotation = "0° (square)";
                info.width = Metres(cellSize) + " × " + Metres(cellSize);
                info.supported = CellHasPillarBelow(b.x, b.z, b.level);
                info.support = info.supported ? "Held up by a pillar below" : "UNSUPPORTED: no pillar below!";
                info.supplies = BillForBalcony();
                return true;
            }
        }
        return false;
    }

    bool PillarRuleStands(int x, int z, int level) =>
        HasDeck(x, z, level) || HasDeck(x - 1, z, level) || HasDeck(x, z - 1, level) || HasDeck(x - 1, z - 1, level);
}
