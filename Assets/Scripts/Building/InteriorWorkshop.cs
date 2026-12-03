using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Optional furniture lessons and the unlocks earned by playing them.</summary>
public sealed class InteriorWorkshop : MonoBehaviour
{
    enum Lesson
    {
        Available, Place, RevealMove, PracticeMove, ArrangePair,
        RevealFinish, PracticeFinish, MatchFinishes, RevealPremium, PracticePremium, Complete
    }

    public static InteriorWorkshop Instance { get; private set; }
    public event Action UnlocksChanged;
    public bool MoveUnlocked => SessionOpen && lesson >= Lesson.PracticeMove;
    public bool FinishUnlocked => SessionOpen && lesson >= Lesson.PracticeFinish;
    public bool PremiumUnlocked => SessionOpen && lesson >= Lesson.PracticePremium;
    bool SessionOpen => manager != null && manager.SessionStarted && profile == manager.saveSlot;
    string ProfileKey => "UIKEA.Workshop.v1." + profile;

    GameUI ui;
    BuildManager manager;
    Lesson lesson;
    string profile;
    RectTransform lessonsHud, tab, card;
    TMP_Text tabTitle, title, score, instruction, rewardText, actionText;
    Button action;
    int earned;
    float nextLayoutCheck;
    readonly List<FurniturePiece> pieces = new List<FurniturePiece>();
    InteriorWorkshopTrophies trophies;

    public void Initialize(GameUI owner, BuildManager builder, Transform canvas)
    {
        if (ui != null) return;
        ui = owner;
        manager = builder;
        Instance = this;
        lessonsHud = GameUI.MakeBar(canvas, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
        lessonsHud.name = "FurnitureLessons";
        lessonsHud.anchorMax = Vector2.one;
        tab = GameUI.MakeBar(lessonsHud, Vector2.zero, Vector2.zero, new Vector2(14, 198), new Vector2(210, 50));
        tab.name = "StudioWorkshop";
        var button = ui.MakeButton(tab, "Furniture lessons", Vector2.zero, tab.sizeDelta, ToggleCard);
        tabTitle = button.GetComponentInChildren<TMP_Text>();
        tabTitle.fontSize = 20;
        card = GameUI.MakePanel(lessonsHud, Vector2.zero, Vector2.zero, new Vector2(14, 258), new Vector2(322, 292));
        card.name = "StudioLesson";
        card.GetComponent<Image>().color = new Color(.1f, .12f, .14f, .97f);
        title = Label(110, 22, 36);
        score = Label(77, 16, 28);
        instruction = Label(18, 19, 88);
        rewardText = Label(-54, 16, 50);
        action = ui.MakeButton(card, "", new Vector2(0, -111), new Vector2(270, 48), ClickAction);
        actionText = action.GetComponentInChildren<TMP_Text>();
        actionText.fontSize = 20;
        card.gameObject.SetActive(false);
        tab.gameObject.SetActive(false);
    }

    TMP_Text Label(int y, int size, int height)
    {
        var label = ui.MakeLabel(card, "", size, new Vector2(0, y), new Vector2(300, height));
        label.raycastTarget = false;
        return label;
    }

    void Update()
    {
        if (ui == null || manager == null) return;
        bool show = manager.SessionStarted && ui.CanShowFurnitureLessons;
        if (lessonsHud.gameObject.activeSelf != show) lessonsHud.gameObject.SetActive(show);
        if (!manager.SessionStarted)
        {
            if (profile != null) CloseSession();
            return;
        }
        EnsureSession();
        if (lesson != Lesson.Available && Time.unscaledTime >= nextLayoutCheck)
        {
            nextLayoutCheck = Time.unscaledTime + .6f;
            if (earned != 7 || lesson == Lesson.ArrangePair || lesson == Lesson.MatchFinishes)
                CheckLayout();
        }
    }

    void EnsureSession()
    {
        if (profile == manager.saveSlot) return;
        profile = manager.saveSlot;
        int saved = PlayerPrefs.GetInt(ProfileKey, 0);
        lesson = (Lesson)Mathf.Clamp(saved & 255, 0, (int)Lesson.Complete);
        earned = (saved >> 8) & 7;
        tab.gameObject.SetActive(true);
        card.gameObject.SetActive(IsReveal);
        if (trophies == null) trophies = new InteriorWorkshopTrophies(manager.grid);
        trophies.Display(earned);
        Refresh();
        UnlocksChanged?.Invoke();
    }

    void CloseSession()
    {
        profile = null;
        earned = 0;
        lesson = Lesson.Available;
        tab.gameObject.SetActive(false);
        card.gameObject.SetActive(false);
        trophies?.Display(0);
        UnlocksChanged?.Invoke();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        trophies?.Dispose();
    }

    bool IsReveal => lesson == Lesson.RevealMove || lesson == Lesson.RevealFinish || lesson == Lesson.RevealPremium;

    void ToggleCard()
    {
        card.gameObject.SetActive(!card.gameObject.activeSelf);
        Refresh();
    }

    void ClickAction()
    {
        switch (lesson)
        {
            case Lesson.Available: Advance(Lesson.Place); break;
            case Lesson.RevealMove: Advance(Lesson.PracticeMove); break;
            case Lesson.RevealFinish: Advance(Lesson.PracticeFinish); break;
            case Lesson.RevealPremium: Advance(Lesson.PracticePremium); break;
            default: card.gameObject.SetActive(false); break;
        }
    }

    void Save()
    {
        PlayerPrefs.SetInt(ProfileKey, (int)lesson | (earned << 8));
        PlayerPrefs.Save();
    }

    void Advance(Lesson next)
    {
        bool move = MoveUnlocked, finish = FinishUnlocked, premium = PremiumUnlocked;
        lesson = next;
        Save();
        card.gameObject.SetActive(true);
        Refresh();
        if (move != MoveUnlocked || finish != FinishUnlocked || premium != PremiumUnlocked)
            UnlocksChanged?.Invoke();
    }

    bool ReadyFor(Lesson target)
    {
        if (manager == null || !manager.SessionStarted) return false;
        EnsureSession();
        return lesson == target;
    }

    public void RecordPlaced(FurniturePiece piece, bool premium)
    {
        if (piece == null) return;
        if (ReadyFor(Lesson.Place))
            Advance(Lesson.RevealMove);
        else if (premium && ReadyFor(Lesson.PracticePremium))
        {
            Advance(Lesson.Complete);
            ui.ShowToast("Studio complete! Your accent light is on display.");
        }
    }

    public void RecordMoved(FurniturePiece piece)
    {
        if (piece == null || !ReadyFor(Lesson.PracticeMove)) return;
        Advance(Lesson.ArrangePair);
        ui.ShowToast("Move recorded. Your furniture kept its value.");
    }

    public void RecordFinished(FurniturePiece piece)
    {
        if (piece == null || piece.finish == FurnitureFinish.Original || !ReadyFor(Lesson.PracticeFinish)) return;
        Advance(Lesson.MatchFinishes);
        ui.ShowToast("Finish applied to this piece.");
    }

    static bool Nearby(FurniturePiece a, FurniturePiece b)
    {
        if (a == b || a.level != b.level) return false;
        Vector3 offset = a.transform.localPosition - b.transform.localPosition;
        return offset.x * offset.x + offset.z * offset.z <= 2.5f * 2.5f;
    }

    int Neighbors(FurniturePiece anchor, string type)
    {
        int count = 0;
        foreach (var piece in pieces)
            if (piece.itemName == type && Nearby(anchor, piece)) count++;
        return count;
    }

    void CheckLayout()
    {
        if (manager.grid == null) return;
        pieces.Clear();
        foreach (var piece in manager.grid.EnumerateFurniture())
            if (piece != null) pieces.Add(piece);

        bool dining = false, matched = false;
        int currentAwards = earned;
        foreach (var piece in pieces)
        {
            if (piece.itemName == "Table")
            {
                int chairs = Neighbors(piece, "Chair");
                dining |= chairs >= 1;
                if (chairs >= 2) currentAwards |= 2;
            }
            else if ((earned & 1) == 0 && piece.itemName == "Bed" && Neighbors(piece, "Lamp") > 0)
                currentAwards |= 1;
            else if (PremiumUnlocked && (earned & 4) == 0 && piece.itemName == "Sofa" && Neighbors(piece, "ArcLamp") > 0)
                currentAwards |= 4;
            if (lesson == Lesson.MatchFinishes && !matched && piece.finish != FurnitureFinish.Original)
                foreach (var other in pieces)
                    if (other.itemName != piece.itemName && other.level == piece.level && other.finish == piece.finish)
                    {
                        matched = true;
                        break;
                    }
        }
        if (currentAwards != earned)
        {
            int added = currentAwards & ~earned;
            earned = currentAwards;
            trophies.Display(earned);
            Save();
            Refresh();
            string names = InteriorWorkshopTrophies.Names(added);
            ui.ShowToast("Studio trophy: " + names);
        }
        if (lesson == Lesson.ArrangePair && dining) Advance(Lesson.RevealFinish);
        else if (lesson == Lesson.MatchFinishes && matched) Advance(Lesson.RevealPremium);
    }

    void Refresh()
    {
        int unlocked = lesson >= Lesson.RevealPremium ? 3 : lesson >= Lesson.RevealFinish ? 2 : lesson >= Lesson.RevealMove ? 1 : 0;
        tabTitle.text = lesson == Lesson.Available ? "Furniture lessons" : $"Lessons  {unlocked}/3";
        title.text = "Furniture workshop";
        score.text = $"{unlocked} of 3 milestones";
        rewardText.text = earned == 0 ? "" : InteriorWorkshopTrophies.Names(earned);
        actionText.text = "Hide guide";
        switch (lesson)
        {
            case Lesson.Available:
                instruction.text = "Learn to move, refinish and display furniture on your plot.";
                actionText.text = "Start workshop";
                break;
            case Lesson.Place:
                instruction.text = "Open Furn and choose a piece. Preview it on the grid, then confirm.";
                break;
            case Lesson.RevealMove:
                title.text = "Move unlocked";
                instruction.text = "Move picks up a placed piece so you can reposition it without buying it again.";
                actionText.text = "Try Move";
                break;
            case Lesson.PracticeMove:
                instruction.text = "Try Move in Furn. Pick a placed piece and confirm a different spot.";
                break;
            case Lesson.ArrangePair:
                title.text = "Set a place";
                instruction.text = "To unlock finishes, arrange a Chair within 2.5 m of a Table on the same floor.";
                break;
            case Lesson.RevealFinish:
                title.text = "Finishes unlocked";
                instruction.text = "Amber and Teal change the finish of just the piece you touch.";
                actionText.text = "Try a finish";
                break;
            case Lesson.PracticeFinish:
                instruction.text = "In Furn, choose Amber or Teal. Touch one piece to try its new finish.";
                break;
            case Lesson.MatchFinishes:
                title.text = "Match a palette";
                instruction.text = "To unlock accent lighting, give two different furniture types the same finish on one floor.";
                break;
            case Lesson.RevealPremium:
                title.text = "Studio Arc Lamp";
                instruction.text = "Your free accent light is ready. Look for the Studio Arc Lamp under Living.";
                actionText.text = "Open lamp access";
                break;
            case Lesson.PracticePremium:
                title.text = "Light the room";
                instruction.text = "Choose Studio Arc Lamp under Living. Place it to complete your studio display.";
                break;
            case Lesson.Complete:
                title.text = "Studio complete";
                instruction.text = "Trophies: Bed + Lamp, Table + 2 Chairs, Sofa + Arc Lamp. Keep pairs within 2.5 m.";
                break;
        }
    }
}
