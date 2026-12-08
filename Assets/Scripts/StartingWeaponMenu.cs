using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// The starting weapon menu: one card per offered weapon (icon, name, description). Click a card or press its number.
/// Put it on the CANVAS (next to the PerkMenu). The interface is built by code, nothing to set up in the scene.
/// While it is open PerkMenu.IsOpen is true too (see the PerkMenu patch), so the player can't shoot or look around.
/// </summary>
public class StartingWeaponMenu : MonoBehaviour
{
    public static bool IsOpen { get; private set; }

    [Header("Text")]
    public string title = "ESCOLHE A TUA ARMA";

    [Header("Look (same as the PerkMenu)")]
    public Color dimColor = new Color(0f, 0f, 0f, 0.65f);
    public Color cardColor = new Color(0.16f, 0.11f, 0.08f, 0.96f);
    public Color cardHoverColor = new Color(0.30f, 0.20f, 0.12f, 1f);
    public Color accentColor = new Color(1f, 0.78f, 0.3f, 1f);
    public Vector2 cardSize = new Vector2(280f, 400f);
    public float iconSize = 170f;
    [Tooltip("Cards get narrower when there are many, so they always fit on screen.")]
    public float maxRowWidth = 1600f;

    private GameObject panel;
    private RectTransform cardsRow;
    private readonly List<GameObject> cards = new List<GameObject>();
    private int[] currentOffers = new int[0];

    private void Awake()
    {
        BuildUI();
        panel.SetActive(false);
        IsOpen = false;
    }

    private void OnEnable()
    {
        StartingWeaponManager.OffersReceived += Open;
        GameManager.GameOver += OnGameOver;
    }

    private void OnDisable()
    {
        StartingWeaponManager.OffersReceived -= Open;
        GameManager.GameOver -= OnGameOver;
        IsOpen = false;
    }

    private void Update()
    {
        if (!IsOpen) return;

        var kb = Keyboard.current;
        if (kb == null) return;

        for (int i = 0; i < currentOffers.Length && i < 9; i++)
            if (kb[(Key)((int)Key.Digit1 + i)].wasPressedThisFrame) Choose(i);
    }

    // ---------------------------------------------------------------- Open / close
    private void Open(int[] offers)
    {
        var manager = StartingWeaponManager.Instance;
        if (manager == null || offers == null || offers.Length == 0) return;

        foreach (GameObject old in cards) Destroy(old);
        cards.Clear();

        currentOffers = offers;

        const float spacing = 30f;
        float width = Mathf.Min(cardSize.x, (maxRowWidth - spacing * (offers.Length - 1)) / offers.Length);
        cardsRow.sizeDelta = new Vector2(width * offers.Length + spacing * (offers.Length - 1), cardSize.y);

        for (int i = 0; i < offers.Length; i++)
        {
            var entry = manager.GetEntry(offers[i]);
            cards.Add(BuildCard(i, entry, width));
        }

        panel.SetActive(true);
        IsOpen = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void OnGameOver(int kills, int round, float seconds)
    {
        Close(false); // the game over screen handles the mouse
    }

    private void Close(bool relockCursor)
    {
        if (!IsOpen && !panel.activeSelf) return;

        panel.SetActive(false);
        IsOpen = false;

        if (relockCursor)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    private void Choose(int slot)
    {
        if (!IsOpen || slot < 0 || slot >= currentOffers.Length) return;

        StartingWeaponManager.Instance.ChooseRpc(currentOffers[slot]);
        Close(true);
    }

    // ---------------------------------------------------------------- UI
    private void BuildUI()
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();

        panel = new GameObject("StartingWeaponPanel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvas.transform, false);
        var rt = (RectTransform)panel.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        panel.GetComponent<Image>().color = dimColor; // also blocks clicks on the rest of the screen

        var titleText = MakeText(panel.transform, "Title", title, 44, accentColor);
        var titleRt = titleText.rectTransform;
        titleRt.anchorMin = titleRt.anchorMax = new Vector2(0.5f, 0.5f);
        titleRt.anchoredPosition = new Vector2(0f, cardSize.y * 0.5f + 60f);
        titleRt.sizeDelta = new Vector2(900f, 70f);

        var row = new GameObject("Cards", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        row.transform.SetParent(panel.transform, false);
        cardsRow = (RectTransform)row.transform;
        cardsRow.anchorMin = cardsRow.anchorMax = new Vector2(0.5f, 0.5f);
        var layout = row.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 30f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
    }

    private GameObject BuildCard(int slot, StartingWeaponManager.Entry entry, float width)
    {
        var card = new GameObject("Card" + (slot + 1), typeof(RectTransform), typeof(Image), typeof(Button), typeof(VerticalLayoutGroup));
        card.transform.SetParent(cardsRow, false);
        ((RectTransform)card.transform).sizeDelta = new Vector2(width, cardSize.y);

        var image = card.GetComponent<Image>();
        image.color = Color.white;

        var button = card.GetComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.normalColor = cardColor;
        colors.highlightedColor = cardHoverColor;
        colors.pressedColor = accentColor;
        colors.selectedColor = cardColor;
        button.colors = colors;
        int captured = slot;
        button.onClick.AddListener(() => Choose(captured));

        var v = card.GetComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(16, 16, 20, 16);
        v.spacing = 8f;
        v.childAlignment = TextAnchor.UpperCenter;
        v.childControlWidth = v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;

        Weapon weapon = entry != null ? entry.weapon : null;
        var data = weapon != null ? weapon.BaseData : null;

        // Icon
        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        iconGo.transform.SetParent(card.transform, false);
        var icon = iconGo.GetComponent<Image>();
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        icon.sprite = data != null ? data.icon : null;
        icon.enabled = icon.sprite != null;
        iconGo.GetComponent<LayoutElement>().preferredHeight = iconSize;

        string weaponName = data != null && !string.IsNullOrEmpty(data.weaponName) ? data.weaponName
                          : weapon != null ? weapon.name : "?";
        AddLine(card.transform, weaponName, 30, accentColor, 44f, FontStyles.Bold, 0f);

        string description = entry != null ? entry.description : "";
        AddLine(card.transform, description, 20, new Color(0.85f, 0.85f, 0.85f), 90f, FontStyles.Normal, 1f);

        AddLine(card.transform, $"[{slot + 1}]", 18, new Color(1f, 1f, 1f, 0.45f), 28f, FontStyles.Normal, 0f);

        return card;
    }

    private static TextMeshProUGUI AddLine(Transform parent, string value, float size, Color color,
                                           float height, FontStyles style, float flexibleHeight)
    {
        var text = MakeText(parent, "Line", value, size, color);
        text.fontStyle = style;
        text.raycastTarget = false;
        var le = text.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.flexibleHeight = flexibleHeight;
        return text;
    }

    private static TextMeshProUGUI MakeText(Transform parent, string name, string value, float size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<TextMeshProUGUI>();
        text.text = value;
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.Normal;
        return text;
    }
}