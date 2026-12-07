using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class InteriorDecorationCatalog : MonoBehaviour
{
    GameUI ui;
    BuildManager bm;
    TMP_FontAsset fontSerif;
    bool initialized;
    const int CatalogPageSize = 6;
    const int QuickBarCapacity = 4;
    readonly List<FurnitureItem> filteredFurniture = new List<FurnitureItem>();
    readonly List<FurnitureItem> pinnedFurniture = new List<FurnitureItem>();
    readonly List<(FurnitureCategory category, Image image)> categoryButtons =
        new List<(FurnitureCategory, Image)>();
    [SerializeField] RectTransform catalogPanel;
    [SerializeField] RectTransform catalogBody;
    [SerializeField] RectTransform catalogCards;
    [SerializeField] RectTransform quickBar;
    TMP_Text catalogPageLabel;
    TMP_Text catalogSortLabel;
    Button catalogPrevious;
    Button catalogNext;
    FurnitureCategory catalogCategory;
    bool catalogSortByPrice;
    int catalogPage;
    Button move, amber, teal;
    InteriorWorkshop workshop;

    /// <summary>Join the shared canvas so desktop and VR use the same catalog.</summary>
    public void Initialize(GameUI owner, BuildManager manager, Transform canvasRoot, TMP_FontAsset secondaryFont)
    {
        if (initialized) return;
        ui = owner;
        bm = manager;
        fontSerif = secondaryFont;
        if (bm == null || bm.grid == null)
        {
            Debug.LogError("InteriorDecorationCatalog requires a BuildManager with a GridSystem.", this);
            return;
        }
        transform.SetParent(canvasRoot, false);
        CreateLayout();
        initialized = true;
        workshop = InteriorWorkshop.Instance;
        BuildControls();
        if (workshop != null) workshop.UnlocksChanged += RefreshUnlocks;
    }

    /// <summary>Serialized layout containers are also visible when editing the prefab.</summary>
    public void CreateLayout()
    {
        var root = (RectTransform)transform;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = root.offsetMax = Vector2.zero;
        if (catalogPanel != null) return;
        catalogPanel = GameUI.MakeBar(root, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 124f), new Vector2(760f, 72f));
        catalogPanel.name = "FurnitureCatalog";
        quickBar = GameUI.MakePanel(catalogPanel, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            Vector2.zero, new Vector2(760f, 72f));
        quickBar.name = "QuickBar";
        catalogBody = GameUI.MakePanel(catalogPanel, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 80f), new Vector2(760f, 342f));
        catalogBody.name = "Browser";
        var catalogColor = GameUI.PanelColor;
        catalogColor.a = 0.96f;
        quickBar.GetComponent<Image>().color = catalogColor;
        catalogBody.GetComponent<Image>().color = catalogColor;
        catalogCards = GameUI.MakeBar(catalogBody, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, -22f), new Vector2(736f, 174f));
        catalogCards.name = "Cards";
        catalogPanel.gameObject.SetActive(false);
    }

    void BuildControls()
    {
        ui.MakeLabel(catalogBody, "Furniture", 24, new Vector2(-240f, 143f), new Vector2(250f, 32f));
        var sort = ui.MakeButton(catalogBody, "Sort: Name", new Vector2(190f, 143f), new Vector2(180f, 36f), () =>
        {
            catalogSortByPrice = !catalogSortByPrice;
            catalogPage = 0;
            RefreshCatalog();
        });
        catalogSortLabel = sort.GetComponentInChildren<TMP_Text>();
        catalogSortLabel.fontSize = 18;
        ui.MakeButton(catalogBody, "Hide", new Vector2(326f, 143f), new Vector2(80f, 36f),
            () => catalogBody.gameObject.SetActive(false)).GetComponentInChildren<TMP_Text>().fontSize = 18;

        var categories = (FurnitureCategory[])System.Enum.GetValues(typeof(FurnitureCategory));
        for (int i = 0; i < categories.Length; i++)
        {
            var category = categories[i];
            string label = category == FurnitureCategory.Auto ? "All" : category.ToString();
            var button = ui.MakeButton(catalogBody, label, new Vector2(-318f + i * 106f, 94f),
                new Vector2(100f, 38f), () => FilterFurniture(category));
            button.GetComponentInChildren<TMP_Text>().fontSize = 16;
            categoryButtons.Add((category, button.GetComponent<Image>()));
        }

        catalogPageLabel = ui.MakeLabel(catalogBody, "", 17, new Vector2(0f, -143f), new Vector2(430f, 30f));
        catalogPrevious = ui.MakeButton(catalogBody, "Prev", new Vector2(-308f, -143f), new Vector2(110f, 34f), () =>
        {
            catalogPage--;
            RefreshCatalog();
        });
        catalogNext = ui.MakeButton(catalogBody, "Next", new Vector2(308f, -143f), new Vector2(110f, 34f), () =>
        {
            catalogPage++;
            RefreshCatalog();
        });
        catalogPrevious.GetComponentInChildren<TMP_Text>().fontSize = 18;
        catalogNext.GetComponentInChildren<TMP_Text>().fontSize = 18;
        ui.MakeButton(catalogBody, "Inspect kit", new Vector2(-296, 199), new Vector2(144, 50),
            () => { FinishInspectionKit.Toggle(ui); if (FinishInspectionKit.IsOpen) SetVisible(false); }).GetComponentInChildren<TMP_Text>().fontSize = 19;
        ui.MakeButton(catalogBody, "Samples", new Vector2(296, 199), new Vector2(144, 50),
            () => { InteriorSamples.Toggle(ui); if (InteriorSamples.IsOpen) SetVisible(false); }).GetComponentInChildren<TMP_Text>().fontSize = 19;
        move = EditButton("Move", -144, FurnitureFinish.Original);
        amber = EditButton("Amber", 0, FurnitureFinish.Amber);
        teal = EditButton("Teal", 144, FurnitureFinish.Teal);
        RefreshUnlocks();
        catalogPanel.gameObject.SetActive(false);
    }

    Button EditButton(string label, float x, FurnitureFinish finish)
    {
        var button = ui.MakeButton(catalogBody, label, new Vector2(x, 199), new Vector2(136, 50), () =>
        {
            bm.BeginFurnitureEdit(finish);
            SetVisible(false);
            ui.TeachPlacement(finish == FurnitureFinish.Original ? "move" : "finish");
        });
        return button;
    }

    void RefreshUnlocks()
    {
        bool canMove = workshop != null && workshop.MoveUnlocked;
        bool canFinish = workshop != null && workshop.FinishUnlocked;
        move.gameObject.SetActive(canMove);
        amber.gameObject.SetActive(canFinish);
        teal.gameObject.SetActive(canFinish);
        if (workshop == null || !workshop.PremiumUnlocked)
            pinnedFurniture.RemoveAll(item => item.workshopReward);
        RefreshCatalog();
        RefreshQuickBar();
    }

    void OnDestroy()
    {
        if (workshop != null) workshop.UnlocksChanged -= RefreshUnlocks;
    }

    void FilterFurniture(FurnitureCategory category)
    {
        catalogCategory = category;
        catalogPage = 0;
        RefreshCatalog();
    }

    void RefreshCatalog()
    {
        filteredFurniture.Clear();
        foreach (var item in bm.grid.GetCatalog())
            if (item != null && (!item.workshopReward || (workshop != null && workshop.PremiumUnlocked))
                && (catalogCategory == FurnitureCategory.Auto || item.CatalogCategory == catalogCategory))
                filteredFurniture.Add(item);
        filteredFurniture.Sort((a, b) =>
        {
            int result = catalogSortByPrice ? a.price.CompareTo(b.price) : 0;
            if (result == 0) result = System.StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName);
            if (result == 0) result = System.StringComparer.Ordinal.Compare(a.name, b.name);
            return result;
        });

        int pages = Mathf.Max(1, Mathf.CeilToInt(filteredFurniture.Count / (float)CatalogPageSize));
        catalogPage = Mathf.Clamp(catalogPage, 0, pages - 1);
        catalogSortLabel.text = catalogSortByPrice ? "Sort: Price" : "Sort: Name";
        string xp = bm.WorkshopMode ? "   |   Workshop: XP unlocked" : bm.FreeMode ? "" : $"   |   {bm.FurnitureXP} XP";
        catalogPageLabel.text = $"{filteredFurniture.Count} items   |   {catalogPage + 1} / {pages}{xp}";
        catalogPrevious.interactable = catalogPage > 0;
        catalogNext.interactable = catalogPage + 1 < pages;
        foreach (var (category, image) in categoryButtons)
            image.color = category == catalogCategory ? GameUI.AccentColor : GameUI.ButtonColor;

        ClearCatalogChildren(catalogCards);
        int start = catalogPage * CatalogPageSize;
        int end = Mathf.Min(start + CatalogPageSize, filteredFurniture.Count);
        for (int i = start; i < end; i++)
        {
            var item = filteredFurniture[i];
            int slot = i - start;
            var card = GameUI.MakePanel(catalogCards, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(-246f + slot % 3 * 246f, 45f - slot / 3 * 90f), new Vector2(236f, 82f));
            card.name = "Item_" + item.name;
            var select = ui.MakeButton(card, "", new Vector2(-36f, 0f), new Vector2(158f, 78f), () => ChooseFurniture(item));
            bool available = bm.FurnitureUnlocked(item);
            select.name = "Select_" + item.name;
            select.interactable = available;
            var swatch = GameUI.MakePanel(select.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(5f, 0f), new Vector2(5f, 64f));
            swatch.GetComponent<Image>().color = item.color;
            swatch.GetComponent<Image>().raycastTarget = false;
            var title = ui.MakeLabel(select.transform, item.DisplayName, 20, new Vector2(6f, 21f), new Vector2(136f, 26f), fontSerif);
            title.enableAutoSizing = true;
            title.fontSizeMin = 13;
            title.fontSizeMax = 20;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.overflowMode = TextOverflowModes.Ellipsis;
            title.raycastTarget = false;
            string price = available ? $"${item.price:N0}  {item.size.x:0.##} x {item.size.z:0.##} m" : $"Unlock: {item.unlockXP} XP";
            var stats = item.stats;
            var details = ui.MakeLabel(select.transform,
                $"{price}\nComfort {stats.comfort} / Utility {stats.utility}\nDesign {stats.design} / Trend {stats.trendiness}",
                13, new Vector2(6f, -12f), new Vector2(146f, 51f));
            details.enableAutoSizing = true;
            details.fontSizeMin = 10;
            details.fontSizeMax = 13;
            details.raycastTarget = false;
            bool pinned = pinnedFurniture.Contains(item);
            var pin = ui.MakeButton(card, pinned ? "Unpin" : "Pin", new Vector2(82f, 0f), new Vector2(64f, 58f),
                () => ToggleFurniturePin(item));
            pin.interactable = available || pinned;
            pin.GetComponentInChildren<TMP_Text>().fontSize = 15;
            pin.GetComponent<Image>().color = pinned ? GameUI.AccentColor : GameUI.ButtonColor;
        }
        if (filteredFurniture.Count == 0)
            ui.MakeLabel(catalogCards, "No furniture in this category yet.", 22, Vector2.zero, new Vector2(700f, 50f), fontSerif);
    }

    void ToggleFurniturePin(FurnitureItem item)
    {
        bool adding = !pinnedFurniture.Contains(item);
        if (!adding)
        {
            pinnedFurniture.Remove(item);
            ui.ShowToast(item.DisplayName + " unpinned");
        }
        else
        {
            if (pinnedFurniture.Count >= QuickBarCapacity)
            {
                ui.ShowToast("Quick bar is full. Unpin an item first.");
                return;
            }
            pinnedFurniture.Add(item);
            ui.ShowToast(item.DisplayName + " pinned to quick bar");
        }
        RefreshCatalog();
        RefreshQuickBar();
        if (adding) ui.TeachOnce("quick", quickBar, "Pinned pieces stay on this row while you decorate.", -57);
    }

    void RefreshQuickBar()
    {
        ClearCatalogChildren(quickBar);
        ui.MakeButton(quickBar, "Browse", new Vector2(300f, 0f), new Vector2(132f, 52f), () =>
        {
            bool open = !catalogBody.gameObject.activeSelf;
            catalogBody.gameObject.SetActive(open);
            if (open) ui.TeachOnce("catalog", catalogBody, "Choose a category, then select a piece or pin a favorite.", 252);
        }).GetComponentInChildren<TMP_Text>().fontSize = 20;
        string sample = InteriorSamples.QuickLabel(bm);
        if (!string.IsNullOrEmpty(sample))
        {
            var packed = ui.MakeButton(quickBar, sample, new Vector2(455f, 0f), new Vector2(148f, 52f), () =>
            {
                InteriorSamples.OpenPinned(ui);
                if (InteriorSamples.IsOpen) SetVisible(false);
            });
            packed.name = "Quick_PackedSwatch";
            var label = packed.GetComponentInChildren<TMP_Text>();
            label.enableAutoSizing = true;
            label.fontSizeMin = 13f;
            label.fontSizeMax = 20f;
        }
        // Show starter choices on first use. The player's first pin replaces the suggestions.
        var shortcuts = pinnedFurniture;
        if (shortcuts.Count == 0)
        {
            shortcuts = new List<FurnitureItem>();
            foreach (var starter in new[] { "Chair", "Table", "Lamp" })
            {
                var candidate = bm.grid.FindItem(starter);
                if (candidate != null) shortcuts.Add(candidate);
            }
        }
        for (int i = 0; i < shortcuts.Count; i++)
        {
            var item = shortcuts[i];
            var button = ui.MakeButton(quickBar, item.DisplayName, new Vector2(-298f + i * 146f, 0f),
                new Vector2(138f, 52f), () => ChooseFurniture(item), fontSerif);
            button.name = "Quick_" + item.name;
            button.interactable = bm.FurnitureUnlocked(item);
            var label = button.GetComponentInChildren<TMP_Text>();
            label.enableAutoSizing = true;
            label.fontSizeMin = 13;
            label.fontSizeMax = 22;
            label.overflowMode = TextOverflowModes.Ellipsis;
        }
    }

    void ChooseFurniture(FurnitureItem item)
    {
        if (!bm.FurnitureUnlocked(item)) return;
        bm.SelectFurniture(item);
        ui.TeachPlacement("preview");
        catalogBody.gameObject.SetActive(false);
        ui.ShowToast(item.DisplayName + ": tap to preview.");
    }

    static void ClearCatalogChildren(Transform parent)
    {
        foreach (Transform child in parent)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
    }

    public bool Visible => catalogPanel != null && catalogPanel.gameObject.activeSelf;

    public void RefreshIfOpen()
    {
        if (catalogPanel == null || !catalogPanel.gameObject.activeSelf) return;
        RefreshCatalog();
        RefreshQuickBar();
    }

    public void ToggleVisible(bool quickAccess = false)
    {
        if (catalogPanel == null) return;
        bool opening = !catalogPanel.gameObject.activeSelf;
        if (opening && quickAccess)
        {
            catalogPanel.gameObject.SetActive(true);
            catalogBody.gameObject.SetActive(false);
            RefreshIfOpen();
            ui.TeachOnce("quick-open", quickBar, "Choose a shortcut, or open Browse for the full catalog.", 62);
        }
        else SetVisible(opening);
    }

    public void SetVisible(bool visible)
    {
        if (catalogPanel == null) return;
        catalogPanel.gameObject.SetActive(visible);
        if (visible)
        {
            catalogBody.gameObject.SetActive(true);
            RefreshIfOpen();
            ui.TeachOnce("catalog", catalogBody, "Choose a category, then select a piece or pin a favorite.", 252);
        }
    }
}
