using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Menu de escolha de perk + contador + lista de perks e itens (TAB). Poe este script no CANVAS (como o GameOverScreen).
/// O interface é criado por código: não precisas de montar nada na cena.
///
///  - No fim de cada ronda aparecem 3 cartas (icone, "Nome Lvl N", bonus atual e bonus depois de escolher).
///    Também se pode escolher com as teclas 1, 2 e 3.
///  - Um contador no meio, no topo do ecra, mostra quanto tempo falta para a próxima ronda.
///  - Segurar TAB, a qualquer altura, mostra os perks que tens (à esquerda) e os itens da equipa (em baixo).
/// </summary>
public class PerkMenu : MonoBehaviour
{
    /// <summary>True enquanto o menu está aberto: o rato livre, sem disparar nem rodar a câmara.</summary>
    private static bool perkSelectionOpen;
    public static bool IsOpen
    {
        // Also true while the starting weapon menu is open, so every script that checks PerkMenu.IsOpen stops input
        get => perkSelectionOpen || StartingWeaponMenu.IsOpen;
        private set => perkSelectionOpen = value;
    }

    [Header("Aspeto")]
    public Color dimColor = new Color(0f, 0f, 0f, 0.65f);
    public Color cardColor = new Color(0.16f, 0.11f, 0.08f, 0.96f);
    public Color cardHoverColor = new Color(0.30f, 0.20f, 0.12f, 1f);
    public Color accentColor = new Color(1f, 0.78f, 0.3f, 1f);
    public Vector2 cardSize = new Vector2(280f, 400f);
    public float iconSize = 150f;

    [Header("Inventário (TAB)")]
    [Tooltip("Ícone todo preto: a equipa ainda não tem a chave.")]
    public Sprite keyLockedIcon;
    [Tooltip("Ícone castanho com contorno: a equipa já tem a chave.")]
    public Sprite keyOwnedIcon;
    public Color itemBoxColor = new Color(0.35f, 0.35f, 0.35f, 0.9f); // caixa cinzenta

    [Tooltip("Peças da espada, por esta ordem: 0 lâmina, 1 guarda, 2 punho.")]
    public Sprite[] swordEmptyIcons = new Sprite[3];
    public Sprite[] swordFullIcons = new Sprite[3];

    private Image keyImage;

    private readonly Image[] swordImages = new Image[3];
    private static readonly string[] SwordPartNames = { "Lâmina", "Guarda", "Punho" };

    private class PerkRow
    {
        public GameObject root;
        public Image icon;
        public TextMeshProUGUI label;
    }

    [Header("Aparecer")]
    [Tooltip("Segundos de espera antes de o menu aparecer.")]
    public float openDelay = 0.5f;
    [Tooltip("Duração do fade in do menu, em segundos.")]
    public float fadeDuration = 0.35f;

    private GameObject panel;
    private CanvasGroup panelGroup;
    private Coroutine openRoutine;
    private Button[] cardButtons = new Button[0];
    private int[] currentOffers = new int[0];

    // Contador no topo do ecra
    private TextMeshProUGUI countdownText;
    private bool selectionActive;   // da abertura até ao fecho enviado pelo servidor
    private float closeAt;

    // Lista de perks e itens (TAB)
    private GameObject tabPanel;
    private GameObject itemsPanel;
    private TextMeshProUGUI tabEmptyText;
    private PerkRow[] tabRows = new PerkRow[0];

    private void Awake()
    {
        BuildUI();
        panel.SetActive(false);
        countdownText.gameObject.SetActive(false);
        tabPanel.SetActive(false);
        itemsPanel.SetActive(false);
        IsOpen = false;
    }

    private void OnEnable()
    {
        PerkManager.OffersReceived += Open;
        PerkManager.SelectionClosed += CloseFromServer;
        GameManager.GameOver += OnGameOver;
    }

    private void OnDisable()
    {
        PerkManager.OffersReceived -= Open;
        PerkManager.SelectionClosed -= CloseFromServer;
        GameManager.GameOver -= OnGameOver;
        IsOpen = false;
    }

    private void Update()
    {
        HandleTabList();

        if (selectionActive)
        {
            float left = Mathf.Max(0f, closeAt - Time.time);
            countdownText.text = $"Próxima ronda em {Mathf.CeilToInt(left)}s";
            countdownText.color = left <= 5f ? new Color(1f, 0.35f, 0.3f) : Color.white;
        }

<<<<<<< Updated upstream
<<<<<<< Updated upstream
        if (!IsOpen || ChatBox.IsTyping) return; // a escrever no chat, 1/2/3 não escolhem perks
=======
        if (!perkSelectionOpen) return;
>>>>>>> Stashed changes
=======
        if (!perkSelectionOpen) return;
>>>>>>> Stashed changes

        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.digit1Key.wasPressedThisFrame) Choose(0);
        if (kb.digit2Key.wasPressedThisFrame) Choose(1);
        if (kb.digit3Key.wasPressedThisFrame) Choose(2);
    }

    // ---------------------------------------------------------------- Abrir / fechar
    private void Open(int[] offers, float duration)
    {
        var manager = PerkManager.Instance;
        if (manager == null) return;

        currentOffers = offers;
        closeAt = Time.time + duration;
        selectionActive = true;
        countdownText.gameObject.SetActive(true);

        PlayerPerks perks = LocalPerks();
        if (perks == null)
            Debug.LogWarning("PerkMenu: o jogador local não tem o componente PlayerPerks. " +
                             "Adiciona-o ao Player Prefab que o NetworkManager usa, senão os níveis ficam sempre em 1.", this);

        for (int i = 0; i < cardButtons.Length; i++)
        {
            bool used = i < offers.Length;
            cardButtons[i].gameObject.SetActive(used);
            if (used) FillCard(cardButtons[i].transform, manager.catalog[offers[i]], perks);
        }

        if (openRoutine != null) StopCoroutine(openRoutine);
        openRoutine = StartCoroutine(ShowAfterDelay());
    }

    private System.Collections.IEnumerator ShowAfterDelay()
    {
        // Espera sem o menu estar aberto: o jogador continua a jogar normalmente
        yield return new WaitForSecondsRealtime(openDelay);

        panelGroup.alpha = 0f;
        panel.SetActive(true);
        IsOpen = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        // Fade in
        float t = 0f;
        while (t < fadeDuration)
        {
            t += Time.unscaledDeltaTime;
            panelGroup.alpha = Mathf.Clamp01(t / fadeDuration);
            yield return null;
        }
        panelGroup.alpha = 1f;
        openRoutine = null;
    }

    // O servidor acabou a fase de escolha: esconde tudo e volta ao jogo
    private void CloseFromServer()
    {
        selectionActive = false;
        countdownText.gameObject.SetActive(false);
        Close(true);
    }

    private void OnGameOver(int kills, int round, float seconds)
    {
        selectionActive = false;
        countdownText.gameObject.SetActive(false);
        Close(false); // o ecra de game over trata do rato
    }

    private void Close(bool relockCursor)
    {
        if (openRoutine != null)
        {
            StopCoroutine(openRoutine);
            openRoutine = null;
        }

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
        if (!perkSelectionOpen || slot < 0 || slot >= currentOffers.Length) return;

        PerkManager.Instance.ChoosePerkRpc(currentOffers[slot]);
        Close(true);   // o contador continua até a próxima ronda começar
    }

    private static PlayerPerks LocalPerks()
    {
        var nm = NetworkManager.Singleton;
        var player = nm != null && nm.LocalClient != null ? nm.LocalClient.PlayerObject : null;
        return player != null ? player.GetComponent<PlayerPerks>() : null;
    }

    // ---------------------------------------------------------------- Conteudo das cartas
    private void FillCard(Transform card, PerkData perk, PlayerPerks perks)
    {
        int level = perks != null ? perks.GetLevel(perk.type) : 0;   // niveis que já tens
        float current = perk.BonusAt(level);
        float next = perk.BonusAt(level + 1);

        var icon = card.Find("Icon").GetComponent<Image>();
        icon.sprite = perk.icon;
        icon.enabled = perk.icon != null;   // sem sprite não desenha o quadrado branco
        card.Find("Name").GetComponent<TextMeshProUGUI>().text = $"{perk.perkName} Lvl {level + 1}";
        card.Find("Stat").GetComponent<TextMeshProUGUI>().text = perk.DisplayStatLabel;
        card.Find("Current").GetComponent<TextMeshProUGUI>().text = $"Atual: {Format(current)}";
        card.Find("Next").GetComponent<TextMeshProUGUI>().text = $"Depois: {Format(next)}";
    }

    private static string Format(float bonus) => $"+{bonus * 100f:0.#}%";

    // ---------------------------------------------------------------- Lista de perks e itens (TAB)
    private void HandleTabList()
    {
        var kb = Keyboard.current;
        bool held = kb != null && !ChatBox.IsTyping && kb.tabKey.isPressed;

        if (held && !tabPanel.activeSelf)
        {
            RefreshTabList();
            tabPanel.SetActive(true);
            itemsPanel.SetActive(true);
        }
        else if (!held && tabPanel.activeSelf)
        {
            tabPanel.SetActive(false);
            itemsPanel.SetActive(false);
        }

        // Troca o ícone enquanto o TAB está aberto (se alguém apanhar a chave nesse momento, muda logo)
        if (itemsPanel.activeSelf && keyImage != null)
        {
            keyImage.sprite = KeyPickup.TeamHasKey ? keyOwnedIcon : keyLockedIcon;
            for (int i = 0; i < swordImages.Length; i++)
                if (swordImages[i] != null)
                    swordImages[i].sprite = SwordParts.Has(i) ? swordFullIcons[i] : swordEmptyIcons[i];
        }

    }

    private void RefreshTabList()
    {
        var manager = PerkManager.Instance;
        if (manager == null || manager.catalog == null) return;

        PlayerPerks perks = LocalPerks();
        EnsureTabRows(manager.catalog.Length);

        int shown = 0;
        for (int i = 0; i < manager.catalog.Length; i++)
        {
            PerkData perk = manager.catalog[i];
            int level = perk != null && perks != null ? perks.GetLevel(perk.type) : 0;
            bool has = level > 0;

            tabRows[i].root.SetActive(has);
            if (!has) continue;

            tabRows[i].icon.sprite = perk.icon;
            tabRows[i].icon.enabled = perk.icon != null;
            tabRows[i].label.text =
                $"{perk.perkName} Lvl {level}   <color=#8CFF8C>{Format(perk.BonusAt(level))}</color> {perk.DisplayStatLabel}";
            shown++;
        }

        tabEmptyText.gameObject.SetActive(shown == 0);
    }

    private void EnsureTabRows(int count)
    {
        if (tabRows.Length >= count) return;

        var rows = new PerkRow[count];
        for (int i = 0; i < count; i++)
            rows[i] = i < tabRows.Length ? tabRows[i] : BuildTabRow(i);
        tabRows = rows;
    }

    private PerkRow BuildTabRow(int index)
    {
        var row = new GameObject("Row" + index, typeof(RectTransform), typeof(HorizontalLayoutGroup));
        row.transform.SetParent(tabPanel.transform, false);
        row.transform.SetSiblingIndex(1 + index);   // por baixo do titulo
        var h = row.GetComponent<HorizontalLayoutGroup>();
        h.spacing = 12f;
        h.childAlignment = TextAnchor.MiddleLeft;
        h.childControlWidth = h.childControlHeight = true;
        h.childForceExpandWidth = h.childForceExpandHeight = false;

        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        iconGo.transform.SetParent(row.transform, false);
        var icon = iconGo.GetComponent<Image>();
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        var le = iconGo.GetComponent<LayoutElement>();
        le.preferredWidth = le.preferredHeight = 48f;

        var label = MakeText(row.transform, "Label", "", 24, Color.white);
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;

        return new PerkRow { root = row, icon = icon, label = label };
    }

    // ---------------------------------------------------------------- Interface por código
    private void BuildUI()
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();

        // ---- Menu de escolha: fundo escurecido que tambem bloqueia cliques no resto do ecra
        panel = new GameObject("PerkMenuPanel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvas.transform, false);
        panelGroup = panel.AddComponent<CanvasGroup>();
        var rt = (RectTransform)panel.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        panel.GetComponent<Image>().color = dimColor;

        var title = MakeText(panel.transform, "Title", "ESCOLHE UM PERK", 44, accentColor);
        var titleRt = title.rectTransform;
        titleRt.anchorMin = titleRt.anchorMax = new Vector2(0.5f, 0.5f);
        titleRt.anchoredPosition = new Vector2(0f, cardSize.y * 0.5f + 60f);
        titleRt.sizeDelta = new Vector2(900f, 70f);

        var row = new GameObject("Cards", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        row.transform.SetParent(panel.transform, false);
        var rowRt = (RectTransform)row.transform;
        rowRt.anchorMin = rowRt.anchorMax = new Vector2(0.5f, 0.5f);
        rowRt.sizeDelta = new Vector2(cardSize.x * 3f + 80f, cardSize.y);
        var layout = row.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 30f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        cardButtons = new Button[3];
        for (int i = 0; i < 3; i++)
            cardButtons[i] = BuildCard(row.transform, i);

        // ---- Contador: meio do ecra, no topo. Fica por cima do fundo escuro do menu
        countdownText = MakeText(canvas.transform, "PerkCountdown", "", 40, Color.white);
        countdownText.fontStyle = FontStyles.Bold;
        countdownText.raycastTarget = false;
        var cdRt = countdownText.rectTransform;
        cdRt.anchorMin = cdRt.anchorMax = cdRt.pivot = new Vector2(0.5f, 1f);
        cdRt.anchoredPosition = new Vector2(0f, -30f);
        cdRt.sizeDelta = new Vector2(700f, 60f);

        // ---- Lista de perks (TAB): à esquerda, ao meio
        tabPanel = new GameObject("PerkListPanel", typeof(RectTransform), typeof(Image),
                                  typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        tabPanel.transform.SetParent(canvas.transform, false);
        var tabRt = (RectTransform)tabPanel.transform;
        tabRt.anchorMin = tabRt.anchorMax = tabRt.pivot = new Vector2(0f, 0.5f);
        tabRt.anchoredPosition = new Vector2(30f, 0f);
        var tabImage = tabPanel.GetComponent<Image>();
        tabImage.color = new Color(0f, 0f, 0f, 0.72f);
        tabImage.raycastTarget = false;
        var tabLayout = tabPanel.GetComponent<VerticalLayoutGroup>();
        tabLayout.padding = new RectOffset(20, 20, 16, 16);
        tabLayout.spacing = 10f;
        tabLayout.childAlignment = TextAnchor.UpperLeft;
        tabLayout.childControlWidth = tabLayout.childControlHeight = true;
        tabLayout.childForceExpandWidth = tabLayout.childForceExpandHeight = false;
        var fitter = tabPanel.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var tabTitle = MakeText(tabPanel.transform, "Title", "OS TEUS PERKS", 28, accentColor);
        tabTitle.fontStyle = FontStyles.Bold;
        tabTitle.alignment = TextAlignmentOptions.MidlineLeft;
        tabTitle.textWrappingMode = TextWrappingModes.NoWrap;
        tabTitle.raycastTarget = false;

        tabEmptyText = MakeText(tabPanel.transform, "Empty", "Ainda não escolheste nenhum perk.", 22,
                                new Color(1f, 1f, 1f, 0.6f));
        tabEmptyText.alignment = TextAlignmentOptions.MidlineLeft;
        tabEmptyText.textWrappingMode = TextWrappingModes.NoWrap;
        tabEmptyText.raycastTarget = false;

        // ---- Menu de itens (TAB): em baixo, ao centro, separado dos perks
        itemsPanel = new GameObject("ItemsPanel", typeof(RectTransform), typeof(Image),
                                    typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        itemsPanel.transform.SetParent(canvas.transform, false);
        var itemsRt = (RectTransform)itemsPanel.transform;
        itemsRt.anchorMin = itemsRt.anchorMax = itemsRt.pivot = new Vector2(0.5f, 0f); // centro, em baixo
        itemsRt.anchoredPosition = new Vector2(0f, 50f);   // 50 px acima do fundo do ecrã
        var itemsImage = itemsPanel.GetComponent<Image>();
        itemsImage.color = new Color(0f, 0f, 0f, 0.72f);   // mesmo fundo do painel dos perks
        itemsImage.raycastTarget = false;
        var itemsLayout = itemsPanel.GetComponent<VerticalLayoutGroup>();
        itemsLayout.padding = new RectOffset(20, 20, 16, 16);
        itemsLayout.spacing = 10f;
        itemsLayout.childAlignment = TextAnchor.UpperCenter;
        itemsLayout.childControlWidth = itemsLayout.childControlHeight = true;
        itemsLayout.childForceExpandWidth = itemsLayout.childForceExpandHeight = false;
        var itemsFitter = itemsPanel.GetComponent<ContentSizeFitter>();
        itemsFitter.horizontalFit = itemsFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var itemsTitle = MakeText(itemsPanel.transform, "Title", "ITENS", 28, accentColor);
        itemsTitle.fontStyle = FontStyles.Bold;
        itemsTitle.textWrappingMode = TextWrappingModes.NoWrap;
        itemsTitle.raycastTarget = false;

        // ---- Caixa cinzenta "Key", dentro do menu de itens
        var itemsRow = new GameObject("ItemsRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        itemsRow.transform.SetParent(itemsPanel.transform, false);
        var rowLayout = itemsRow.GetComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 10f;
        rowLayout.childAlignment = TextAnchor.UpperCenter;
        rowLayout.childControlWidth = rowLayout.childControlHeight = true;
        rowLayout.childForceExpandWidth = rowLayout.childForceExpandHeight = false;

        keyImage = BuildItemBox(itemsRow.transform, "Key", keyLockedIcon);
        for (int i = 0; i < swordImages.Length; i++)
            swordImages[i] = BuildItemBox(itemsRow.transform, SwordPartNames[i],
                                          i < swordEmptyIcons.Length ? swordEmptyIcons[i] : null);
    }

    private Button BuildCard(Transform parent, int slot)
    {
        var card = new GameObject("Card" + (slot + 1), typeof(RectTransform), typeof(Image), typeof(Button), typeof(VerticalLayoutGroup));
        card.transform.SetParent(parent, false);
        ((RectTransform)card.transform).sizeDelta = cardSize;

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
        v.childControlWidth = true; v.childControlHeight = false;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;

        // Icone
        var icon = new GameObject("Icon", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        icon.transform.SetParent(card.transform, false);
        var iconImage = icon.GetComponent<Image>();
        iconImage.preserveAspect = true;
        iconImage.raycastTarget = false;
        icon.GetComponent<LayoutElement>().preferredHeight = iconSize;

        AddLine(card.transform, "Name", 30, accentColor, 44f, FontStyles.Bold);
        AddLine(card.transform, "Stat", 22, new Color(0.85f, 0.85f, 0.85f), 34f, FontStyles.Normal);
        AddLine(card.transform, "Current", 24, new Color(0.8f, 0.8f, 0.8f), 34f, FontStyles.Normal);
        AddLine(card.transform, "Next", 28, new Color(0.55f, 1f, 0.55f), 40f, FontStyles.Bold);

        // Dica da tecla
        var hint = AddLine(card.transform, "Hint", 18, new Color(1f, 1f, 1f, 0.45f), 28f, FontStyles.Normal);
        hint.text = $"[{slot + 1}]";

        return button;
    }

    private TextMeshProUGUI AddLine(Transform parent, string name, float size, Color color, float height, FontStyles style)
    {
        var text = MakeText(parent, name, "", size, color);
        text.fontStyle = style;
        text.raycastTarget = false;
        text.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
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

    private Image BuildItemBox(Transform parent, string title, Sprite startIcon)
    {
        var box = new GameObject(title + "Box", typeof(RectTransform), typeof(Image),
                                 typeof(VerticalLayoutGroup), typeof(LayoutElement));
        box.transform.SetParent(parent, false);

        var boxImage = box.GetComponent<Image>();
        boxImage.color = itemBoxColor;
        boxImage.raycastTarget = false;
        var boxLayout = box.GetComponent<VerticalLayoutGroup>();
        boxLayout.padding = new RectOffset(10, 10, 6, 10);
        boxLayout.spacing = 4f;
        boxLayout.childAlignment = TextAnchor.UpperCenter;
        boxLayout.childControlWidth = boxLayout.childControlHeight = true;
        boxLayout.childForceExpandWidth = boxLayout.childForceExpandHeight = false;
        box.GetComponent<LayoutElement>().preferredWidth = 110f;

        var titleText = MakeText(box.transform, "Title", title, 22, Color.white);
        titleText.fontStyle = FontStyles.Bold;
        titleText.textWrappingMode = TextWrappingModes.NoWrap;
        titleText.raycastTarget = false;

        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        iconGo.transform.SetParent(box.transform, false);
        var icon = iconGo.GetComponent<Image>();
        icon.sprite = startIcon;
        icon.color = Color.white;          // mostra o PNG com as cores originais
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        var le = iconGo.GetComponent<LayoutElement>();
        le.preferredWidth = le.preferredHeight = 64f;

        return icon;
    }
}