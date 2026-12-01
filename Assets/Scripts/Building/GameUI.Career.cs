using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class GameUI
{
    static readonly (MissionManager.Trophy id, string title, string description)[] Honors =
    {
        (MissionManager.Trophy.FirstHome, "First keys", "Complete your first home."),
        (MissionManager.Trophy.Excellence, "Distinction", "Score at least 90% on a passing inspection."),
        (MissionManager.Trophy.Daylight, "Daylight designer", "Pass with a window in every enclosed room."),
        (MissionManager.Trophy.Budget, "Close estimate", "Pass with at most 1% of the budget left."),
        (MissionManager.Trophy.AllClients, "Housewarming", "Complete every story client commission.")
    };

    static string GoalText(FurnitureStats s)
        => $"Comfort {s.comfort}   Utility {s.utility}   Design {s.design}   Trend {s.trendiness}";

    FurnitureItem[] CareerItems() => bm.grid.GetCatalog()
        .Where(item => item != null && item.unlockXP > 0)
        .OrderBy(item => item.unlockXP).ThenBy(item => item.DisplayName).ToArray();

    void OpenCareer(int page)
    {
        var sheet = StudioSheet("Career studio");
        int xp = MissionManager.SavedCareerXP();
        StudioLine(sheet, $"{xp:N0} career XP   /   Furniture unlocks", 225, 25);
        StudioHint(sheet, "studio", "Preview your next unlock here. Money saved on a story job earns XP.", 175);
        var items = CareerItems();
        const int perPage = 5;
        for (int i = page * perPage; i < Mathf.Min(items.Length, (page + 1) * perPage); i++)
        {
            var item = items[i];
            string status = xp >= item.unlockXP ? "Unlocked" : $"{item.unlockXP - xp:N0} XP to go";
            float y = 105 - (i % perPage) * 69;
            StudioLine(sheet, $"{item.DisplayName}   /   {item.unlockXP:N0} XP   /   {status}", y);
            StudioLine(sheet, $"Shop ${item.price:N0}   /   {GoalText(item.stats)}", y - 28, 16).color = PassedColor;
        }
        if (page > 0) StudioButton(sheet, "<", -320, -227, 84, () => OpenCareer(page - 1));
        if ((page + 1) * perPage < items.Length) StudioButton(sheet, ">", 320, -227, 84, () => OpenCareer(page + 1));
        StudioButton(sheet, "Trophy shelf", -145, -285, 250, OpenTrophies);
        StudioButton(sheet, "Back", 145, -285, 210, CloseStudio);
    }

    void OpenTrophies()
    {
        var sheet = StudioSheet("Trophy shelf");
        var awards = MissionManager.Trophies;
        for (int i = 0; i < Honors.Length; i++)
        {
            var award = Honors[i];
            bool earned = (awards & award.id) != 0;
            float y = 175 - i * 85;
            var title = StudioLine(sheet, award.title + (earned ? "   /   Earned" : "   /   Locked"), y, 25);
            if (earned) title.color = PassedColor;
            StudioLine(sheet, award.description, y - 34, 19);
        }
        StudioButton(sheet, "Back", 0, -285, 220, () => OpenCareer(0));
    }

    void ShowCareerResult(int previousXP)
    {
        var sheet = StudioSheet("Commission complete");
        var unlocked = CareerItems().Where(item => item.unlockXP > previousXP && item.unlockXP <= mission.CareerXP).ToArray();
        var trophyNames = Honors.Where(h => (h.id & mission.NewTrophies) != 0).Select(h => h.title);
        string trophies = string.Join("  /  ", trophyNames);
        StudioLine(sheet, MissionManager.Levels[mission.LevelIndex].name, 220, 27);
        int remaining = mission.Current.budget - bm.grid.ComputeTotalCost();
        var tally = StudioLine(sheet, "", 132, 24);
        var track = MakePanel(sheet, Middle, Middle, new Vector2(0,80), new Vector2(550,12));
        var fill = MakePanel(track, new Vector2(0,.5f), new Vector2(0,.5f), Vector2.zero, Vector2.zero);
        fill.GetComponent<Image>().color = AccentColor;
        var next = CareerItems().FirstOrDefault(item => item.unlockXP > mission.CareerXP);
        int target = next == null ? Mathf.Max(mission.CareerXP,1) : next.unlockXP;
        StartCoroutine(CountSettlement(tally, fill, previousXP, mission.CareerXP, remaining, target));
        StudioLine(sheet, next == null ? "All catalog milestones reached" : $"Coming up: {next.DisplayName} at {target:N0} XP", 37, 20);
        if (trophies.Length > 0) StudioLine(sheet, "New trophies: " + trophies, -42, 19).color = PassedColor;
        if (mission.HasNextLevel)
        {
            var jobs = MissionManager.Levels;
            int first = mission.LevelIndex + 1;
            string invites = jobs[first].name;
            if (first + 1 < jobs.Length) invites += " or " + jobs[first + 1].name;
            StudioLine(sheet, "Client invitation: " + invites, -185, 19).color = AccentColor;
        }
        if (unlocked.Length > 0)
        {
            StudioLine(sheet, $"{unlocked.Length} new furniture unlock(s)", -122, 24);
            if (FeedbackFX.I != null && Camera.main != null)
                FeedbackFX.I.Chime(Camera.main.transform.position + Camera.main.transform.forward * 2, 1.25f);
            StudioButton(sheet, "Reveal furniture", 0, -264, 320, () => RevealItem(unlocked, 0));
        }
        else StudioButton(sheet, "Continue", 0, -264, 250, CloseStudio);
    }

    IEnumerator CountSettlement(TMP_Text tally, RectTransform fill, int start, int end, int cash, int target)
    {
        float t = 0;
        while (tally != null && tally.gameObject.activeInHierarchy)
        {
            t = Mathf.Min(1, t + Time.unscaledDeltaTime);
            float eased = 1 - (1-t)*(1-t);
            int current = Mathf.RoundToInt(Mathf.Lerp(start,end,eased));
            int countingCash = Mathf.RoundToInt(Mathf.Lerp(cash, 0, eased));
            tally.text = t >= 1 ? $"${cash:N0} saved    +{end-start:N0} XP    {end:N0} total"
                : $"${countingCash:N0} remaining    +{current-start:N0} XP    {current:N0} total";
            fill.sizeDelta = new Vector2(550 * Mathf.Clamp01(current/(float)target),12);
            if (t >= 1) yield break;
            yield return null;
        }
    }

    IEnumerator UnlockConfetti(RectTransform sheet)
    {
        const int count = 18;
        var pieces = new RectTransform[count];
        for (int i = 0; i < count; i++)
        {
            pieces[i] = MakePanel(sheet, Middle, Middle, Vector2.zero, new Vector2(7,13));
            var image = pieces[i].GetComponent<Image>();
            image.raycastTarget = false;
            image.color = i % 2 == 0 ? PassedColor : AccentColor;
        }
        float t = 0;
        while (t < 1 && sheet != null && sheet.gameObject.activeInHierarchy)
        {
            t += Time.unscaledDeltaTime;
            for (int i = 0; i < count; i++)
            {
                float side = i % 2 == 0 ? 1 : -1;
                float spread = (i / 2) / 8f;
                pieces[i].anchoredPosition = new Vector2(side * (110 + 250 * spread * t),
                    115 + (180 + 85 * spread) * t - 370 * t * t);
                pieces[i].localRotation = Quaternion.Euler(0,0, side * 260 * t);
            }
            yield return null;
        }
        foreach (var piece in pieces) if (piece != null) Destroy(piece.gameObject);
    }

    void RevealItem(FurnitureItem[] items, int index)
    {
        var item = items[index];
        var sheet = StudioSheet($"Furniture unlocked   {index+1}/{items.Length}");
        StudioHint(sheet, "unlock", "This item is now available in the catalog on every story job.", 210);
        StartCoroutine(UnlockConfetti(sheet));
        var swatch = MakePanel(sheet, Middle, Middle, new Vector2(0,115), new Vector2(125,60));
        swatch.GetComponent<Image>().color = item.color;
        StudioLine(sheet, item.DisplayName, 24, 36);
        StudioLine(sheet, $"{item.unlockXP:N0} XP milestone   /   ${item.price:N0}", -40, 23);
        StudioLine(sheet, GoalText(item.stats), -115, 22);
        bool last = index + 1 == items.Length;
        StudioButton(sheet, last ? "Continue" : "Next unlock", 0, -264, 270, () =>
        {
            if (last) CloseStudio(); else RevealItem(items,index+1);
        });
    }
}
