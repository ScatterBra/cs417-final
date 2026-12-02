using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// The one evaluator. The live checklist, Submit, the client tour and the
/// career payout all read a <see cref="CommissionResult"/> produced here, so
/// they cannot disagree. Deterministic and local: same plot + same brief →
/// same result.
/// <para>Satisfaction (0-100) = weighted mean of the components the brief
/// uses: must-haves 50, preferences 20, room quality 20, style 5, budget care
/// 5 (EvaluationConfig). A failed must-have always means "not accepted",
/// whatever the satisfaction.</para>
/// </summary>
public static class CommissionEvaluator
{
    public static CommissionResult Evaluate(GridSystem grid, Brief brief, EvaluationConfig cfg = null)
    {
        cfg = cfg ?? EvaluationConfig.Active;
        var style = brief != null && brief.styleTags != null ? brief.styleTags : new string[0];
        var space = new SpaceAnalysis(grid, cfg, style);
        return Evaluate(space, brief, cfg);
    }

    public static CommissionResult Evaluate(SpaceAnalysis space, Brief brief, EvaluationConfig cfg = null)
    {
        cfg = cfg ?? EvaluationConfig.Active;
        var grid = space.grid;
        space.ComputeHabitableStats();
        var res = new CommissionResult
        {
            commissionId = brief?.commissionId ?? "",
            title = brief?.title ?? "",
            buildingHash = StateHash(grid),
            cost = grid.ComputeTotalCost(),
            budget = brief?.budget ?? 0,
        };
        var specs = BriefRules.Resolve(brief);
        var ctx = new Ctx { space = space, brief = brief, cfg = cfg, specs = specs };
        foreach (var s in specs)
        {
            var r = Run(ctx, s);
            r.id = s.id;
            r.kind = s.Kind;
            r.category = s.mustHave ? RequirementCategory.MustHave : RequirementCategory.Preference;
            r.label = BriefRules.Label(s, brief);
            r.weight = s.weight;
            if (r.pass) { r.fraction = 1f; r.reason = ""; r.fix = ""; }
            r.fraction = Mathf.Clamp01(r.fraction);
            if (string.IsNullOrEmpty(r.progress)) r.progress = r.pass ? "OK" : r.actual;
            if (!r.focus.valid && r.problems.Count > 0) r.focus = r.problems[0];
            res.requirements.Add(r);
        }

        foreach (var room in space.rooms)
        {
            var rep = new RoomReport
            {
                id = room.id, level = room.level, type = room.type, label = room.Label, area = room.area,
                habitable = room.habitable, reachable = room.reachable, covered = room.covered,
                attributes = room.attributes, heart = room.heart,
            };
            rep.serves.AddRange(room.serves);
            if (!room.habitable) rep.issues.Add($"{room.cells.Count - room.flooredCells - room.stairwellCells} cell(s) without floor");
            if (!room.reachable) rep.issues.Add("can't be walked to from the front door");
            if (!room.covered) rep.issues.Add("open to the sky");
            if (room.habitable && room.serves.Count > 0 && room.attributes.brightness < cfg.tooDarkBelow) rep.issues.Add("too dark");
            if (room.straddling.Count > 0) rep.issues.Add("furniture sticks out of the room and doesn't count");
            res.rooms.Add(rep);
        }

        Score(ctx, res);
        return res;
    }

    class Ctx
    {
        public SpaceAnalysis space;
        public Brief brief;
        public EvaluationConfig cfg;
        public List<RequirementSpec> specs;
        public IEnumerable<SpaceRoom> Habitable => space.rooms.Where(r => r.habitable);
        public IEnumerable<SpaceRoom> Serving(string t) => space.rooms.Where(r => r.habitable && r.Serves(t));
    }

    static EvalFocus Focus(SpaceRoom r) => EvalFocus.At(r.level, r.heart, r.id, r.Where);

    static EvalFocus FocusCell(SpaceAnalysis s, int level, Vector2Int c, string label)
    {
        var room = s.RoomAt(level, c.x, c.y);
        return EvalFocus.At(level, c, room != null ? room.id : -1, label);
    }

    static EvalFocus FocusFurniture(SpaceAnalysis s, FurniturePiece f)
    {
        var c = new Vector2Int(Mathf.FloorToInt(f.sx / 4f), Mathf.FloorToInt(f.sz / 4f));
        return FocusCell(s, f.level, c, f.itemName);
    }

    static RequirementResult Run(Ctx c, RequirementSpec s)
    {
        switch (s.Kind)
        {
            case RuleKind.RoomCount: return RoomCount(c, s, s.value);
            case RuleKind.MinArea: return MinArea(c, s);
            case RuleKind.Daylight: return Daylight(c, s);
            case RuleKind.Connected: return Connected(c, s);
            case RuleKind.Reachable: return Reachable(c, s);
            case RuleKind.Entrance: return Entrance(c);
            case RuleKind.StairsConnect: return Stairs(c);
            case RuleKind.GroundFloorAccess: return GroundFloor(c, s);
            case RuleKind.NoStairs: return NoStairs(c);
            case RuleKind.MaxFloors: return MaxFloors(c, s);
            case RuleKind.Budget: return Budget(c);
            case RuleKind.RoofCoverage: return Roof(c);
            case RuleKind.Furnishing: return Furnishing(c, s);
            case RuleKind.RoomAttribute: return Attribute(c, s);
            case RuleKind.StyleMatch: return Style(c, s);
        }
        return new RequirementResult { pass = false, reason = "Unknown rule " + s.kind };
    }

    // ---------------------------------------------------------------- rooms

    static RequirementResult RoomCount(Ctx c, RequirementSpec s, float minArea)
    {
        var def = RoomTypes.Get(s.room);
        var rooms = c.Serving(s.room).Where(r => minArea <= 0 || r.area + 1e-3f >= minArea).ToList();
        int have = rooms.Count;
        var res = new RequirementResult
        {
            pass = have >= s.count,
            fraction = have / (float)s.count,
            actual = RoomTypes.Count(s.room, have),
            target = RoomTypes.Count(s.room, s.count),
            progress = $"{have}/{s.count}",
        };
        foreach (var r in rooms) res.problems.Add(Focus(r)); // found rooms (shown green)
        if (res.pass) { if (rooms.Count > 0) res.focus = Focus(rooms[0]); return res; }
        res.problems.Clear();
        Explain(c, s.room, def, res, minArea);
        return res;
    }

    /// <summary>Why fewer rooms of a type count than asked, and where to look.</summary>
    static void Explain(Ctx c, string type, RoomTypes.Def def, RequirementResult res, float minArea)
    {
        string name = RoomTypes.Name(type).ToLowerInvariant();
        // a room that has this type's furniture but isn't finished
        foreach (var r in c.space.rooms)
        {
            if (r.habitable || def == null || !c.space.CoreMet(r, def)) continue;
            res.reason = $"The {name} on {Floor(r.level)} has {r.cells.Count - r.flooredCells - r.stairwellCells} cell(s) without floor.";
            res.fix = "Lay floor tiles over the whole room so it counts.";
            res.problems.Add(Focus(r));
            return;
        }
        // a small one
        if (minArea > 0)
            foreach (var r in c.Serving(type))
            {
                res.reason = $"The {name} on {Floor(r.level)} is {r.area:0.#} m²; it needs {minArea:0.#} m².";
                res.fix = "Move a wall out to make the room bigger.";
                res.problems.Add(Focus(r));
                return;
            }
        // a room that only lacks some furniture
        foreach (var r in c.space.rooms)
        {
            if (!r.habitable || r.Serves(type) || def == null) continue;
            var lack = new List<string>();
            int have = 0, need = 0;
            foreach (var n in def.core) { need += n.count; int m = c.space.NeedMet(r, n); have += m; if (m < n.count) lack.Add(n.label); }
            if (have == 0 || have >= need) continue;
            if (def.isPrivate && r.serves.Count > 0 && RoomTypes.Get(r.type).isPrivate)
            {
                res.reason = $"The {RoomTypes.Name(r.type).ToLowerInvariant()} on {Floor(r.level)} already counts as a {RoomTypes.Name(r.type).ToLowerInvariant()}.";
                res.fix = $"Give the {name} its own room.";
            }
            else
            {
                res.reason = $"The room on {Floor(r.level)} still needs {string.Join(" and ", lack)} to be a {name}.";
                res.fix = $"Add {string.Join(" and ", lack)} inside that room.";
            }
            res.problems.Add(Focus(r));
            return;
        }
        // its furniture standing outdoors / across a wall
        if (def != null)
        {
            foreach (var f in c.space.outdoorFurniture)
            {
                var item = c.space.grid.FindItem(f.itemName);
                if (item == null || !def.core.Any(n => RoomTypes.HasTag(RoomTypes.FunctionTags(item), n.tag))) continue;
                res.reason = $"The {item.DisplayName.ToLowerInvariant()} stands outside any room, so it doesn't make a {name}.";
                res.fix = "Close walls around it (with a door) and floor the room.";
                res.problems.Add(FocusFurniture(c.space, f));
                return;
            }
            foreach (var r in c.space.rooms)
                foreach (var f in r.straddling)
                {
                    var item = c.space.grid.FindItem(f.itemName);
                    if (item == null || !def.core.Any(n => RoomTypes.HasTag(RoomTypes.FunctionTags(item), n.tag))) continue;
                    res.reason = $"The {item.DisplayName.ToLowerInvariant()} sticks out of the room, so it doesn't count.";
                    res.fix = "Move it fully inside one room.";
                    res.problems.Add(FocusFurniture(c.space, f));
                    return;
                }
        }
        string core = def != null ? string.Join(" and ", def.core.Select(n => n.label)) : "the right furniture";
        res.reason = $"No {name} yet.";
        res.fix = $"Build a closed, floored room with a door and put {core} in it.";
    }

    static RequirementResult MinArea(Ctx c, RequirementSpec s)
    {
        var rooms = c.Serving(s.room).OrderByDescending(r => r.area).ToList();
        int ok = rooms.Count(r => r.area + 1e-3f >= s.value);
        float biggest = rooms.Count > 0 ? rooms[0].area : 0f;
        var res = new RequirementResult
        {
            pass = ok >= s.count,
            fraction = rooms.Count == 0 ? 0f : Mathf.Min(ok / (float)s.count, 1f) * 0.5f + 0.5f * Mathf.Clamp01(biggest / Mathf.Max(0.01f, s.value)),
            actual = rooms.Count == 0 ? "none" : $"{biggest:0.#} m²",
            target = $"{s.value:0.#} m²",
            progress = rooms.Count == 0 ? "-" : $"{biggest:0.#}/{s.value:0} m²",
        };
        if (rooms.Count > 0) res.focus = Focus(rooms[0]);
        if (res.pass) return res;
        if (rooms.Count == 0) Explain(c, s.room, RoomTypes.Get(s.room), res, 0f);
        else
        {
            res.reason = $"The largest {RoomTypes.Name(s.room).ToLowerInvariant()} is {biggest:0.#} m²; it needs {s.value:0.#} m².";
            res.fix = $"Move a wall out by {Mathf.CeilToInt((s.value - biggest) / (c.space.cellSize * c.space.cellSize))} cell(s) or more.";
            res.problems.Add(Focus(rooms[0]));
        }
        return res;
    }

    static RequirementResult Daylight(Ctx c, RequirementSpec s)
    {
        string facing = string.IsNullOrEmpty(s.facing) ? "any" : s.facing.ToLowerInvariant();
        int Windows(SpaceRoom r) => facing == "any" ? r.exteriorWindows
            : (r.exteriorWindowsByFacing.TryGetValue(facing, out var n) ? n : 0);
        var rooms = c.Serving(s.room).ToList();
        int lit = rooms.Count(r => Windows(r) > 0);
        bool each = s.scope == "each";
        var res = new RequirementResult
        {
            pass = rooms.Count > 0 && (each ? lit == rooms.Count : lit > 0),
            fraction = rooms.Count == 0 ? 0f : each ? lit / (float)rooms.Count : (lit > 0 ? 1f : 0.25f),
            actual = rooms.Count == 0 ? "no " + RoomTypes.Name(s.room).ToLowerInvariant() : $"{lit} of {rooms.Count} lit",
            target = facing == "any" ? "outside window" : facing + " window",
        };
        res.progress = rooms.Count == 0 ? "-" : (each ? $"{lit}/{rooms.Count}" : (lit > 0 ? "OK" : "0"));
        if (res.pass) { res.focus = Focus(rooms.First(r => Windows(r) > 0)); return res; }
        if (rooms.Count == 0)
        {
            res.reason = $"There is no {RoomTypes.Name(s.room).ToLowerInvariant()} yet.";
            res.fix = $"Build the {RoomTypes.Name(s.room).ToLowerInvariant()} first.";
            return res;
        }
        var dark = rooms.First(r => Windows(r) == 0);
        res.problems.Add(Focus(dark));
        string where = facing == "any" ? "an outside wall" : $"the {facing} outside wall";
        if (dark.interiorWindows > 0 && dark.exteriorWindows == 0)
            res.reason = $"The {dark.Label.ToLowerInvariant()}'s window looks into another room, not outside.";
        else if (facing != "any" && dark.exteriorWindows > 0)
            res.reason = $"The {dark.Label.ToLowerInvariant()} has windows, but none facing {facing}.";
        else res.reason = $"The {dark.Label.ToLowerInvariant()} on {Floor(dark.level)} has no window to the outside.";
        res.fix = $"Put a window in {where} of that room.";
        return res;
    }

    static RequirementResult Connected(Ctx c, RequirementSpec s)
    {
        var a = c.Serving(s.room).ToList();
        var b = c.Serving(s.otherRoom).ToList();
        string mode = string.IsNullOrEmpty(s.connection) ? "doorOrOpen" : s.connection;
        string an = RoomTypes.Name(s.room).ToLowerInvariant(), bn = RoomTypes.Name(s.otherRoom).ToLowerInvariant();
        var res = new RequirementResult { target = mode == "door" ? "door between" : mode == "open" ? "one open space" : mode == "shared" ? "next to each other" : "door or open plan" };
        if (a.Count == 0 || b.Count == 0)
        {
            res.actual = a.Count == 0 ? "no " + an : "no " + bn;
            res.progress = "-";
            res.reason = $"The {(a.Count == 0 ? an : bn)} isn't built yet.";
            res.fix = $"Build the {an} and the {bn} next to each other.";
            return res;
        }
        SpaceRoom ba = null, bb = null; string best = "apart";
        int Rank(string k) => k == "open" ? 3 : k == "door" ? 2 : k == "shared" ? 1 : 0;
        foreach (var x in a)
            foreach (var y in b)
            {
                string k = x == y ? "open" : c.space.LinkBetween(x, y) == LinkKind.Door ? "door" : c.space.LinkBetween(x, y) != null ? "shared" : "apart";
                bool ok = mode == "open" ? k == "open" : mode == "door" ? k == "door" : mode == "shared" ? k != "apart" : (k == "open" || k == "door");
                if (ok) { res.pass = true; ba = x; bb = y; best = k; break; }
                if (Rank(k) > Rank(best) || ba == null) { ba = x; bb = y; best = k; }
            }
        res.actual = best == "open" ? "open plan" : best == "door" ? "door between" : best == "shared" ? "wall between, no door" : "apart";
        res.progress = res.pass ? "OK" : "--";
        res.fraction = res.pass ? 1f : best == "shared" ? 0.5f : 0f;
        res.focus = Focus(ba);
        if (res.pass) return res;
        res.problems.Add(Focus(ba));
        if (bb != ba) res.problems.Add(Focus(bb));
        if (best == "shared")
        {
            res.reason = $"The {an} and {bn} share a wall but there is no door between them.";
            res.fix = "Put a door in the wall between them, or remove the wall to make one open space.";
        }
        else
        {
            res.reason = $"The {an} and {bn} are not next to each other.";
            res.fix = $"Rebuild so the {an} borders the {bn}, with a door between them.";
        }
        return res;
    }

    // ---------------------------------------------------------------- movement

    static IEnumerable<(string type, int count)> RequiredTypes(Ctx c)
    {
        var map = new Dictionary<string, int>();
        foreach (var s in c.specs)
        {
            if (!s.mustHave) continue;
            if (s.Kind == RuleKind.RoomCount || s.Kind == RuleKind.MinArea)
            {
                map.TryGetValue(s.room, out int n);
                map[s.room] = Mathf.Max(n, s.count);
            }
            else if (s.Kind == RuleKind.GroundFloorAccess && s.rooms != null)
                foreach (var t in s.rooms) { map.TryGetValue(t, out int n); map[t] = Mathf.Max(n, 1); }
        }
        foreach (var kv in map) yield return (kv.Key, kv.Value);
    }

    static string WhyUnreachable(Ctx c, SpaceRoom r)
    {
        if (r.doors.Count == 0) return $"The {r.Label.ToLowerInvariant()} on {Floor(r.level)} has no door.";
        if (r.level > 0 && !c.space.storeyReached[r.level])
        {
            var st = c.space.stairs.FirstOrDefault(s => s.piece.level == r.level - 1);
            return st == null ? $"Nothing leads up to {Floor(r.level)}: there are no stairs."
                : $"The stairs to {Floor(r.level)} can't be used: {st.problem}.";
        }
        if (r.reachable) return "";
        if (c.space.usableEntrances.Count == 0) return "Nobody can get into the house: there is no usable front door.";
        return $"The way into the {r.Label.ToLowerInvariant()} on {Floor(r.level)} is blocked (a door or passage is cut off by furniture or walls).";
    }

    static RequirementResult Reachable(Ctx c, RequirementSpec s)
    {
        var res = new RequirementResult { target = "all reachable" };
        int need = 0, got = 0;
        foreach (var (type, count) in RequiredTypes(c))
        {
            var rooms = c.Serving(type).ToList();
            int reach = rooms.Count(r => r.reachable);
            need += count;
            got += Mathf.Min(count, reach);
            foreach (var r in rooms.Where(r => !r.reachable))
            {
                res.problems.Add(Focus(r));
                if (string.IsNullOrEmpty(res.reason)) res.reason = WhyUnreachable(c, r);
            }
        }
        // rooms of required types that don't exist yet are the room rules' job
        int unreachable = res.problems.Count;
        res.pass = unreachable == 0 && c.space.usableEntrances.Count > 0 && c.Habitable.Any();
        res.fraction = need == 0 ? (res.pass ? 1f : 0f) : got / (float)need;
        res.actual = unreachable == 0 ? (c.space.usableEntrances.Count > 0 ? "all reachable" : "no way in") : $"{unreachable} unreachable";
        res.progress = need == 0 ? (res.pass ? "OK" : "--") : $"{got}/{need}";
        if (!c.Habitable.Any()) { res.reason = "There are no finished rooms yet."; res.fix = "Build closed, floored rooms with doors."; }
        else if (c.space.usableEntrances.Count == 0 && string.IsNullOrEmpty(res.reason))
        { res.reason = "Nobody can get into the house: there is no usable front door."; }
        if (!res.pass && string.IsNullOrEmpty(res.fix))
            res.fix = "Add or clear a door so the client can walk in; check stairs and furniture in the way.";
        return res;
    }

    static RequirementResult Entrance(Ctx c)
    {
        var sp = c.space;
        var res = new RequirementResult
        {
            pass = sp.usableEntrances.Count > 0,
            actual = sp.usableEntrances.Count > 0 ? $"{sp.usableEntrances.Count} usable" : sp.entrances.Count > 0 ? "blocked" : "none",
            target = "1 usable",
        };
        res.progress = res.pass ? "OK" : "--";
        if (res.pass)
        {
            var d = sp.usableEntrances[0];
            res.focus = FocusCell(sp, 0, new Vector2Int(d.x, d.z), "Front door");
            return res;
        }
        if (sp.entrances.Count > 0)
        {
            var d = sp.entrances[0];
            res.reason = "The front door is blocked: furniture or a fence stands in the doorway.";
            res.fix = "Clear at least half a metre on both sides of the door.";
            res.problems.Add(FocusCell(sp, 0, new Vector2Int(d.x, d.z), "Front door"));
        }
        else
        {
            res.reason = "There is no door from the street into a ground-floor room.";
            res.fix = "Put a door in an outside wall of a ground-floor room.";
            var r = sp.rooms.FirstOrDefault(x => x.level == 0);
            if (r != null) res.problems.Add(Focus(r));
        }
        return res;
    }

    static RequirementResult Stairs(Ctx c)
    {
        var sp = c.space;
        var res = new RequirementResult { target = "every floor" };
        int floors = 0, ok = 0;
        for (int l = 1; l < sp.storeysUsed; l++)
        {
            if (!sp.grid.LevelHasContent(l)) continue;
            floors++;
            if (sp.storeyReached[l]) { ok++; continue; }
            var st = sp.stairs.FirstOrDefault(s => s.piece.level == l - 1 && s.problem != "")
                     ?? sp.stairs.FirstOrDefault(s => s.piece.level == l - 1);
            if (st == null)
            {
                if (string.IsNullOrEmpty(res.reason)) res.reason = $"No staircase leads up to {Floor(l)}.";
                var r = sp.rooms.FirstOrDefault(x => x.level == l - 1);
                if (r != null) res.problems.Add(Focus(r));
            }
            else
            {
                if (string.IsNullOrEmpty(res.reason))
                    res.reason = st.problem != "" ? $"The stairs to {Floor(l)} can't be used: {st.problem}."
                        : $"The stairs to {Floor(l)} start somewhere the client can't reach.";
                res.problems.Add(FocusCell(sp, l - 1, new Vector2Int(st.piece.x, st.piece.z), "Stairs"));
            }
        }
        res.pass = ok == floors;
        res.fraction = floors == 0 ? 1f : ok / (float)floors;
        res.actual = floors == 0 ? "single storey" : $"{ok} of {floors} reached";
        res.progress = floors == 0 ? "OK" : $"{ok}/{floors}";
        if (!res.pass) res.fix = "Keep the cell before the bottom step and after the top step clear, with floor and no wall.";
        return res;
    }

    static RequirementResult GroundFloor(Ctx c, RequirementSpec s)
    {
        var res = new RequirementResult { target = "on ground floor" };
        var list = s.rooms ?? new List<string>();
        int ok = 0;
        foreach (var t in list)
        {
            var good = c.Serving(t).FirstOrDefault(r => r.level == 0 && r.reachableWithoutStairs);
            if (good != null) { ok++; continue; }
            string n = RoomTypes.Name(t).ToLowerInvariant();
            var up = c.Serving(t).FirstOrDefault();
            if (up != null && up.level > 0)
            {
                if (string.IsNullOrEmpty(res.reason)) res.reason = $"The {n} is on {Floor(up.level)}; this client can't climb stairs.";
                res.problems.Add(Focus(up));
            }
            else if (up != null)
            {
                if (string.IsNullOrEmpty(res.reason)) res.reason = $"The ground-floor {n} can't be reached from the front door without stairs.";
                res.problems.Add(Focus(up));
            }
            else if (string.IsNullOrEmpty(res.reason)) res.reason = $"There is no {n} on the ground floor.";
        }
        res.pass = list.Count > 0 && ok == list.Count;
        res.fraction = list.Count == 0 ? 0f : ok / (float)list.Count;
        res.actual = $"{ok} of {list.Count}";
        res.progress = $"{ok}/{list.Count}";
        if (!res.pass) res.fix = "Put these rooms on the ground floor with a step-free path from the front door.";
        return res;
    }

    static RequirementResult NoStairs(Ctx c)
    {
        var sp = c.space;
        var res = new RequirementResult { target = "no stairs" };
        int stairs = sp.stairs.Count;
        res.pass = stairs == 0 && sp.storeysUsed <= 1;
        res.fraction = res.pass ? 1f : 0f;
        res.actual = stairs > 0 ? $"{stairs} staircase(s)" : sp.storeysUsed > 1 ? $"{sp.storeysUsed} floors" : "single level";
        res.progress = res.pass ? "OK" : "--";
        if (res.pass) return res;
        if (stairs > 0)
        {
            var st = sp.stairs[0].piece;
            res.reason = "This client can't use stairs, and there is a staircase.";
            res.fix = "Erase the stairs and keep every room on the ground floor.";
            res.problems.Add(FocusCell(sp, st.level, new Vector2Int(st.x, st.z), "Stairs"));
        }
        else
        {
            res.reason = $"The house uses {sp.storeysUsed} floors; the client wants one level.";
            res.fix = "Move the upper rooms down to the ground floor.";
        }
        return res;
    }

    static RequirementResult MaxFloors(Ctx c, RequirementSpec s)
    {
        int used = c.space.storeysUsed;
        var res = new RequirementResult
        {
            pass = used >= 1 && used <= Mathf.Max(1, s.count),
            actual = used == 0 ? "nothing built" : $"{used} floor(s)",
            target = $"max {s.count}",
            progress = $"{used}/{s.count}",
        };
        res.fraction = res.pass ? 1f : 0f;
        if (!res.pass)
        {
            res.reason = used == 0 ? "Nothing is built yet." : $"The house uses {used} floors; the limit is {s.count}.";
            res.fix = used == 0 ? "Start with floor tiles and walls." : "Remove the top floor or move its rooms down.";
        }
        return res;
    }

    static RequirementResult Budget(Ctx c)
    {
        int budget = c.brief?.budget ?? 0;
        int cost = c.space.grid.ComputeTotalCost();
        int left = budget - cost;
        var res = new RequirementResult
        {
            pass = budget > 0 && cost < budget,
            actual = left >= 0 ? $"${left:N0} left" : $"${-left:N0} over",
            target = "keep some money",
            progress = left >= 0 ? $"${left:N0}" : $"-${-left:N0}",
        };
        res.fraction = res.pass ? 1f : 0f;
        if (!res.pass)
        {
            res.reason = left == 0 ? "The budget is spent to the last dollar; the client wants money left over."
                : $"The house costs ${cost:N0}, ${-left:N0} over the ${budget:N0} budget.";
            res.fix = "Erase something costly (stairs, large furniture, extra walls) until money is left.";
        }
        return res;
    }

    static RequirementResult Roof(Ctx c)
    {
        var rooms = c.Habitable.ToList();
        var open = rooms.Where(r => !r.covered).ToList();
        var res = new RequirementResult
        {
            pass = rooms.Count > 0 && open.Count == 0,
            fraction = rooms.Count == 0 ? 0f : 1f - open.Count / (float)rooms.Count,
            actual = rooms.Count == 0 ? "no rooms" : open.Count == 0 ? "all covered" : $"{open.Count} open to the sky",
            target = "all covered",
            progress = rooms.Count == 0 ? "-" : $"{rooms.Count - open.Count}/{rooms.Count}",
        };
        foreach (var r in open) res.problems.Add(Focus(r));
        if (res.pass) return res;
        if (rooms.Count == 0) { res.reason = "There are no finished rooms to cover yet."; res.fix = "Build rooms first, then a roof."; }
        else
        {
            var r = open[0];
            res.reason = $"The {r.Label.ToLowerInvariant()} on {Floor(r.level)} has {r.uncoveredCells} cell(s) open to the sky.";
            res.fix = "Go up one floor and add a roof (it covers the closed walls below), or a floor above.";
        }
        return res;
    }

    static int Stat(FurnitureStats st, string a)
    {
        switch (a)
        {
            case "comfort": return st.comfort;
            case "utility": return st.utility;
            case "design": return st.design;
            case "trendiness": return st.trendiness;
            default: return 0;
        }
    }

    static RequirementResult Furnishing(Ctx c, RequirementSpec s)
    {
        int have = Stat(c.space.habitableStats, s.attribute);
        int all = Stat(c.space.allStats, s.attribute);
        int target = Mathf.RoundToInt(s.value);
        var res = new RequirementResult
        {
            pass = have >= target,
            fraction = target <= 0 ? 1f : have / (float)target,
            actual = have.ToString(),
            target = target.ToString(),
            progress = $"{have}/{target}",
        };
        if (res.pass) return res;
        if (all > have)
        {
            res.reason = $"{all - have} {BriefRules.StatName(s.attribute).ToLowerInvariant()} comes from furniture outside finished rooms and doesn't count.";
            res.fix = "Move that furniture into a closed, floored room.";
            var f = c.space.outdoorFurniture.FirstOrDefault();
            if (f != null) res.problems.Add(FocusFurniture(c.space, f));
        }
        else
        {
            res.reason = $"Furniture in the rooms adds up to {have} {BriefRules.StatName(s.attribute).ToLowerInvariant()}; the client wants {target}.";
            res.fix = $"Add furniture with more {BriefRules.StatName(s.attribute).ToLowerInvariant()} (see the catalog stats).";
        }
        return res;
    }

    public static float AttributeValue(RoomAttributes a, string name)
    {
        switch ((name ?? "").ToLowerInvariant())
        {
            case "area": return a.area;
            case "comfort": return a.comfort;
            case "brightness": return a.brightness;
            case "privacy": return a.privacy;
            case "function": return a.function;
            case "accessibility": return a.accessibility;
            case "noise": return a.noise;
            case "style": return a.style;
            default: return 0f;
        }
    }

    static string AttributeFix(string attr)
    {
        switch ((attr ?? "").ToLowerInvariant())
        {
            case "brightness": return "Add windows in its outside walls, a skylight, or a lamp.";
            case "noise": return "Keep it away from the kitchen and living room: a solid wall instead of a door, or move the room.";
            case "privacy": return "Avoid a door straight from the street and rooms people must walk through.";
            case "comfort": return "Add comfy furniture; pairs like bed + lamp add a bonus.";
            case "function": return "Add the missing pieces listed in the room's inspector card.";
            case "accessibility": return "Keep it reachable on the ground floor with clear floor space.";
            case "area": return "Move a wall out to enlarge it.";
            default: return "Improve the room.";
        }
    }

    static RequirementResult Attribute(Ctx c, RequirementSpec s)
    {
        bool lower = string.Equals(s.attribute, "noise", System.StringComparison.OrdinalIgnoreCase);
        var rooms = c.Serving(s.room).ToList();
        var res = new RequirementResult { target = (lower ? "max " : "min ") + s.value.ToString("0") };
        if (rooms.Count == 0)
        {
            res.actual = "no " + RoomTypes.Name(s.room).ToLowerInvariant();
            res.progress = "-";
            res.reason = $"There is no {RoomTypes.Name(s.room).ToLowerInvariant()} yet.";
            res.fix = $"Build the {RoomTypes.Name(s.room).ToLowerInvariant()} first.";
            return res;
        }
        var best = lower ? rooms.OrderBy(r => AttributeValue(r.attributes, s.attribute)).First()
                         : rooms.OrderByDescending(r => AttributeValue(r.attributes, s.attribute)).First();
        float v = AttributeValue(best.attributes, s.attribute);
        res.pass = lower ? v <= s.value + 1e-3f : v + 1e-3f >= s.value;
        res.fraction = lower ? (v <= s.value ? 1f : Mathf.Clamp01(1f - (v - s.value) / Mathf.Max(1f, 100f - s.value)))
                             : Mathf.Clamp01(v / Mathf.Max(1f, s.value));
        res.actual = v.ToString("0");
        res.progress = $"{v:0}/{s.value:0}";
        res.focus = Focus(best);
        if (res.pass) return res;
        res.reason = $"The {best.Label.ToLowerInvariant()}'s {BriefRules.AttributeName(s.attribute).ToLowerInvariant()} is {v:0} (wanted {(lower ? "at most" : "at least")} {s.value:0}).";
        res.fix = AttributeFix(s.attribute);
        res.problems.Add(Focus(best));
        return res;
    }

    static RequirementResult Style(Ctx c, RequirementSpec s)
    {
        var rooms = c.Habitable.Where(r => r.attributes.style >= 0f).ToList();
        float v = rooms.Count == 0 ? 0f : rooms.Average(r => r.attributes.style);
        var res = new RequirementResult
        {
            pass = rooms.Count > 0 && v + 1e-3f >= s.value,
            fraction = Mathf.Clamp01(v / Mathf.Max(1f, s.value)),
            actual = $"{v:0}%",
            target = $"{s.value:0}%",
            progress = $"{v:0}/{s.value:0}",
        };
        if (!res.pass)
        {
            string words = c.brief?.styleTags != null ? string.Join(" / ", c.brief.styleTags) : "their style";
            res.reason = $"Only {v:0}% of the furniture and floors match the client's taste ({words}).";
            res.fix = "Pick furniture and floor styles tagged with the client's style.";
            var worst = rooms.OrderBy(r => r.attributes.style).FirstOrDefault();
            if (worst != null) res.problems.Add(Focus(worst));
        }
        return res;
    }

    // ---------------------------------------------------------------- scoring

    static void Score(Ctx c, CommissionResult res)
    {
        var cfg = c.cfg;
        float W(IEnumerable<RequirementResult> rs) => rs.Sum(r => r.weight);
        float F(IEnumerable<RequirementResult> rs) => rs.Sum(r => r.weight * r.fraction);
        var must = res.requirements.Where(r => r.MustHave).ToList();
        var pref = res.requirements.Where(r => !r.MustHave).ToList();
        res.mustTotal = must.Count; res.mustMet = must.Count(r => r.pass);
        res.prefTotal = pref.Count; res.prefMet = pref.Count(r => r.pass);

        var parts = new List<(string name, float weight, float value)>();
        if (must.Count > 0) parts.Add(("Must-haves", cfg.weightMustHave, F(must) / Mathf.Max(0.0001f, W(must))));
        if (pref.Count > 0) parts.Add(("Wishes", cfg.weightPreference, F(pref) / Mathf.Max(0.0001f, W(pref))));

        var types = new HashSet<string>(RequiredTypes(c).Select(t => t.type));
        var qualityRooms = c.Habitable.Where(r => r.serves.Any(types.Contains)).ToList();
        if (qualityRooms.Count == 0) qualityRooms = c.Habitable.Where(r => r.serves.Count > 0).ToList();
        bool styled = c.brief?.styleTags != null && c.brief.styleTags.Length > 0;
        parts.Add(("Room quality", cfg.weightQuality,
            qualityRooms.Count == 0 ? 0f : qualityRooms.Average(r => r.attributes.QualityIndex(false)) / 100f));
        if (styled)
        {
            var sr = c.Habitable.Where(r => r.attributes.style >= 0f).ToList();
            parts.Add(("Style", cfg.weightStyle, sr.Count == 0 ? 0f : sr.Average(r => r.attributes.style) / 100f));
        }
        if (res.budget > 0)
        {
            float left = (res.budget - res.cost) / (float)res.budget;
            parts.Add(("Budget care", cfg.weightBudget, left <= 0f ? 0f : Mathf.Clamp01(left / Mathf.Max(0.001f, cfg.budgetComfortShare))));
        }
        float totalW = parts.Sum(p => p.weight);
        float sat = 0f;
        foreach (var p in parts)
        {
            float max = 100f * p.weight / Mathf.Max(0.0001f, totalW);
            float got = max * Mathf.Clamp01(p.value);
            sat += got;
            res.breakdown.Add(new ScoreLine { name = p.name, earned = got, max = max });
        }
        res.satisfaction = Mathf.Clamp(sat, 0f, 100f);
        res.score = Mathf.FloorToInt(res.satisfaction + 0.5f);  // the number players see; every verdict uses it
        res.maxScore = 100;
        bool mustOk = res.mustMet == res.mustTotal;
        res.passed = mustOk && res.score >= cfg.passThreshold;
        res.rank = !mustOk ? RoomRank.None : cfg.RankFor(res.score);
        res.stars = res.passed ? cfg.StarsFor(res.score) : 0;
    }

    // ---------------------------------------------------------------- helpers

    public static string Floor(int level) => level == 0 ? "the ground floor" : "floor " + (level + 1);

    /// <summary>Fingerprint of everything that can change the evaluation. Cheap
    /// enough to poll a few times a second; undo, load, erase and level changes
    /// all change it, so caches invalidate without hooks in the build code.</summary>
    public static int StateHash(GridSystem g)
    {
        unchecked
        {
            int h = 17;
            void Mix(int v) { h = h * 31 + v; }
            int Sum(int x, int z, int l, int extra) => ((x * 73856093) ^ (z * 19349663) ^ (l * 83492791)) + extra * 7919;
            int acc = 0, n = 0;
            foreach (var w in g.EnumerateWalls()) { acc += Sum(w.x, w.z, w.level, w.dir * 10 + (int)w.opening + 1); n++; }
            Mix(acc); Mix(n); acc = 0; n = 0;
            foreach (var f in g.EnumerateFloors()) { acc += Sum(f.x, f.z, f.level, (f.styleName ?? "").GetHashCode() & 0xFF); n++; }
            Mix(acc); Mix(n); acc = 0; n = 0;
            foreach (var s in g.EnumerateStairs()) { acc += Sum(s.x, s.z, s.level, s.rot + 3); n++; }
            Mix(acc); Mix(n); acc = 0; n = 0;
            foreach (var r in g.EnumerateRoofs()) { acc += Sum(r.level, 0, 0, (int)r.shape + 5); n++; }
            Mix(acc); Mix(n); Mix(g.RoofCount); acc = 0; n = 0;
            foreach (var f in g.EnumerateFurniture()) { if (f == null) continue; acc += Sum(f.sx, f.sz, f.level, f.rot + (f.itemName ?? "").GetHashCode()); n++; }
            Mix(acc); Mix(n); acc = 0; n = 0;
            foreach (var e in g.EnumerateEdges()) { acc += Sum(e.x, e.z, e.level, e.dir * 10 + (int)e.kind + 11); n++; }
            foreach (var p in g.EnumeratePillars()) { acc += Sum(p.x, p.z, p.level, 101); n++; }
            foreach (var b in g.EnumerateBalconies()) { acc += Sum(b.x, b.z, b.level, 103); n++; }
            foreach (var p in g.EnumeratePlatforms()) { acc += Sum(p.x, p.z, p.level, 107 + (int)p.kind); n++; }
            foreach (var f in g.EnumerateFixtures()) { acc += Sum(f.x, f.z, f.level, 109 + (int)f.kind); n++; }
            Mix(acc); Mix(n);
            Mix(g.ComputeTotalCost());
            return h;
        }
    }

    /// <summary>Legacy checklist rows for callers that still want CheckResult.</summary>
    public static List<CheckResult> ToCheckResults(CommissionResult res)
    {
        var list = new List<CheckResult>();
        foreach (var r in res.requirements)
            list.Add(new CheckResult
            {
                item = r.label, pass = r.pass, required = r.MustHave, progress = r.progress,
                detail = r.pass ? r.actual : (string.IsNullOrEmpty(r.reason) ? r.actual : r.reason),
                points = Mathf.RoundToInt(r.fraction * 10f), maxPoints = 10,
            });
        return list;
    }
}
