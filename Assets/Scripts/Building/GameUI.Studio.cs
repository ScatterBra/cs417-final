using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public partial class GameUI
{
    RectTransform studioLayer;
    StudioAudio studioAudio;
    public static bool StudioOpen => Instance != null && Instance.studioLayer != null;
    static readonly Vector2 Middle = new Vector2(.5f, .5f);

    void BuildStudioMenu()
    {
        studioAudio = GetComponent<StudioAudio>() ?? gameObject.AddComponent<StudioAudio>();
        studioAudio.SetStage(MissionManager.SavedCareerXP());
        void Entry(string title, float y, UnityAction action)
        {
            // same rows and size as STORY MODE / FREE BUILD / QUIT on the left (GameUI.BuildMainMenu)
            var button = MakePillButton(menuPanel, title, new Vector2(375, y), MenuButtonSize, action);
            menuMainItems.Add(button.gameObject);
        }
        Entry("CUSTOM WORKSHOP", MenuRowY[0], () => OpenWorkshop(0));
        Entry("CAREER STUDIO", MenuRowY[1], () => OpenCareer(0));
        Entry("AUDIO SETTINGS", MenuRowY[2], OpenAudio);
    }

    RectTransform StudioSheet(string title)
    {
        CloseStudio();
        studioLayer = MakePanel(rootCanvas.transform, Middle, Middle, Vector2.zero, Vector2.zero);
        studioLayer.name = title;
        studioLayer.anchorMin = Vector2.zero;
        studioLayer.anchorMax = Vector2.one;
        studioLayer.offsetMin = studioLayer.offsetMax = Vector2.zero;
        studioLayer.GetComponent<Image>().color = new Color(.06f,.08f,.10f,.96f);
        var canvas = studioLayer.gameObject.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 150;
        if (rootCanvas.renderMode == RenderMode.WorldSpace)
        {
            canvas.worldCamera = rootCanvas.worldCamera;
            studioLayer.gameObject.AddComponent<UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster>();
        }
        studioLayer.gameObject.AddComponent<GraphicRaycaster>();
        var sheet = MakePanel(studioLayer, Middle, Middle, Vector2.zero, new Vector2(870, 700));
        var bounds = ((RectTransform)rootCanvas.transform).rect.size;
        sheet.localScale = Vector3.one * Mathf.Min(1, bounds.x / 890, bounds.y / 720);
        var heading = StudioLine(sheet, title, 295, 38);
        heading.fontStyle = FontStyles.Bold;
        return sheet;
    }

    void CloseStudio()
    {
        if (studioLayer == null) return;
        studioLayer.gameObject.SetActive(false);
        Destroy(studioLayer.gameObject);
        studioLayer = null;
    }

    TMP_Text StudioLine(Transform sheet, string text, float y, float size = 22)
    {
        var label = MakeLabel(sheet, text, size, new Vector2(0,y), new Vector2(808,56));
        label.raycastTarget = false;
        return label;
    }

    Button StudioButton(Transform sheet, string label, float x, float y, float width, UnityAction action)
        => MakeButton(sheet, label, new Vector2(x,y), new Vector2(width,48), action);

    void StudioHint(RectTransform sheet, string key, string text, float y)
    {
        string pref = "career.tutorial." + key;
        if (PlayerPrefs.HasKey(pref)) return;
        StudioLine(sheet, text, y, 18).color = PassedColor;
        PlayerPrefs.SetInt(pref, 1);
        PlayerPrefs.Save();
    }

    void OpenWorkshop(int slot)
    {
        var draft = WorkshopChallenge.Load(slot);
        var sheet = StudioSheet("Custom workshop");
        StudioLine(sheet, "Choose a plot. Click the room name to change its type.", 239);
        for (int i = 0; i < 3; i++)
        {
            int id = i;
            var button = StudioButton(sheet, "Plot " + (i + 1), (i - 1) * 220, 175, 192, () =>
            {
                draft.Save(slot);
                OpenWorkshop(id);
            });
            if (slot == id) button.GetComponent<Image>().color = AccentColor;
        }
        void Field(string label, int row, Func<int> get, Action<int> set, int step, int max, int min = 0)
        {
            float y = 112 - row * 49;
            var line = StudioLine(sheet, "", y);
            if (row == 1) line.rectTransform.anchoredPosition += Vector2.right * 119;
            void UpdateValue(int delta)
            {
                set(Mathf.Clamp(get() + delta, min, max));
                line.text = label + "     " + get().ToString("N0");
            }
            UpdateValue(0);
            StudioButton(sheet, "-", -290, y, 70, () => UpdateValue(-step));
            StudioButton(sheet, "+", 290, y, 70, () => UpdateValue(step));
        }
        Field("Budget   $", 0, () => draft.budget, v => draft.budget = v, 5000, 200000, 10000);
        var roomTypes = System.Array.ConvertAll(RoomTypes.All, d => d.id);
        TMP_Text roomName = null;
        var roomButton = StudioButton(sheet, RoomTypes.Name(draft.roomType), -93, 63, 240, () =>
        {
            draft.roomType = roomTypes[(Array.IndexOf(roomTypes, RoomTypes.Normalize(draft.roomType)) + 1) % roomTypes.Length];
            roomName.text = RoomTypes.Name(draft.roomType);
        });
        roomName = roomButton.GetComponentInChildren<TMP_Text>();
        Field("Count", 1, () => draft.roomCount, v => draft.roomCount = v, 1, 6, 1);
        roomButton.transform.SetAsLastSibling();
        Field("Floor limit", 2, () => draft.floors, v => draft.floors = v, 1, bm.grid.maxLevels, 1);
        Field("Comfort", 3, () => draft.goals.comfort, v => draft.goals.comfort = v, 1, 50);
        Field("Utility", 4, () => draft.goals.utility, v => draft.goals.utility = v, 1, 50);
        Field("Design", 5, () => draft.goals.design, v => draft.goals.design = v, 1, 50);
        Field("Trendiness", 6, () => draft.goals.trendiness, v => draft.goals.trendiness = v, 1, 50);
        StudioButton(sheet, "Save & back", -170, -285, 250, () => { draft.Save(slot); CloseStudio(); });
        StudioButton(sheet, "Build this plot", 150, -285, 290, () =>
        {
            draft.Save(slot);
            CloseStudio();
            clientBrief.SetVerdict(null, false, false);
            menuPanel.gameObject.SetActive(false);
            bm.BeginSession(false, -1, slot);
            mission.BeginWorkshop(draft);
            ShowBrief(true);
        });
    }

    void OpenRouteChoice(int first)
    {
        var sheet = StudioSheet("Choose your next client");
        StudioHint(sheet, "branch", "Pick either invitation. The other job stays on the story board.", 208);
        for (int i = 0; i < 2; i++)
        {
            int index = first + i;
            var job = MissionManager.Levels[index];
            float y = 120 - 175 * i;
            StudioButton(sheet, job.name, 0, y, 430, () => AcceptJob(index));
            StudioLine(sheet, job.blurb + "  /  " + GoalText(job.goals), y - 58, 18);
        }
        StudioButton(sheet, "Back", 0, -285, 200, CloseStudio);
    }

    void OpenPause()
    {
        var sheet = StudioSheet("Studio menu");
        StudioButton(sheet, "Resume building", 0, 138, 380, CloseStudio);
        StudioButton(sheet, "Audio settings", 0, 56, 380, OpenAudio);
        StudioButton(sheet, "Save & main menu", 0, -26, 380, () => { CloseStudio(); ReturnToMenu(); });
        StudioButton(sheet, "Save & quit", 0, -108, 380, () =>
        {
            bm.EndSession();
            PlayerPrefs.Save();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        });
    }

    void OpenAudio()
    {
        var sheet = StudioSheet("Audio settings");
        int row = 0;
        foreach (StudioChannel channel in Enum.GetValues(typeof(StudioChannel)))
        {
            float y = 160 - row++ * 80;
            var label = MakeLabel(sheet, channel.ToString(), 24, new Vector2(-232,y), new Vector2(240,48));
            label.raycastTarget = false;
            var track = MakePanel(sheet, Middle, Middle, new Vector2(64,y), new Vector2(345,38));
            track.GetComponent<Image>().color = ButtonColor;
            var slider = track.gameObject.AddComponent<Slider>();
            var handleArea = new GameObject("Travel", typeof(RectTransform)).GetComponent<RectTransform>();
            handleArea.SetParent(track, false);
            handleArea.anchorMin = Vector2.zero; handleArea.anchorMax = Vector2.one;
            handleArea.offsetMin = new Vector2(9,0); handleArea.offsetMax = new Vector2(-9,0);
            var handle = MakePanel(handleArea, Middle, Middle, Vector2.zero, new Vector2(18,0));
            handle.GetComponent<Image>().color = AccentColor;
            slider.handleRect = handle;
            slider.targetGraphic = handle.GetComponent<Image>();
            var percent = MakeLabel(sheet, "", 22, new Vector2(305,y), new Vector2(115,48));
            float gain = StudioAudio.Gain(channel);
            slider.SetValueWithoutNotify(gain);
            percent.text = Mathf.RoundToInt(gain * 100) + "%";
            slider.onValueChanged.AddListener(value =>
            {
                studioAudio.SetGain(channel,value);
                percent.text = Mathf.RoundToInt(value * 100) + "%";
            });
        }
        StudioButton(sheet, "Back", 0, -285, 220, () =>
        {
            PlayerPrefs.Save();
            if (bm.SessionStarted) OpenPause(); else CloseStudio();
        });
    }
}
