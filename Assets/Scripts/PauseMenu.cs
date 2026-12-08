using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Menu de ESC do Quina-Z. NÃO pausa o jogo: o tempo continua a correr (Time.timeScale não é tocado),
/// por isso os zombies continuam a mover-se e a atacar enquanto o menu está aberto.
///
/// O jogador local fica sem poder olhar, disparar, trocar de arma ou saltar enquanto o menu está aberto
/// (os scripts do jogador consultam PauseMenu.IsOpen, tal como já fazem com PerkMenu.IsOpen).
///
/// Não precisas de o pôr na cena: o GameManager cria-o sozinho. A interface é construída por código
/// (como no MainMenu). Se preferires, podes também pôr este script num objeto vazio da cena de jogo
/// para poderes escolher o font e as cores no Inspector.
/// </summary>
public class PauseMenu : MonoBehaviour
{
    /// <summary>True enquanto o menu de ESC está aberto. Os scripts do jogador usam isto para ignorar input.</summary>
    public static bool IsOpen { get; private set; }

    [Header("Cenas")]
    [Tooltip("Nome exato da cena do menu principal (tem de estar em Build Profiles > Scene List).")]
    public string mainMenuScene = "MainMenu";

    [Header("Visual")]
    [Tooltip("Opcional: um font asset do TextMeshPro. Vazio = o font por defeito.")]
    public TMP_FontAsset font;
    public Color dimColor = new Color(0f, 0f, 0f, 0.55f);
    public Color panelColor = new Color(0.04f, 0.035f, 0.03f, 0.92f);
    public Color accentColor = new Color(0.80f, 0.52f, 0.24f, 1f);   // ferrugem
    public Color textColor = new Color(0.93f, 0.87f, 0.74f, 1f);     // pergaminho
    public float panelWidth = 520f;

    private GameObject canvasGO;
    private Button restartButton;
    private Button menuButton;
    private bool leaving;

    // ------------------------------------------------------------------ Ciclo de vida
    private void Awake()
    {
        IsOpen = false;
        BuildUI();
        canvasGO.SetActive(false);
    }

    private void OnEnable()
    {
        GameManager.GameOver += OnGameOver;
    }

    private void OnDisable()
    {
        GameManager.GameOver -= OnGameOver;
    }

    private void OnDestroy()
    {
        IsOpen = false;
    }

    private void Update()
    {
        var kb = Keyboard.current;
        if (kb == null || !kb.escapeKey.wasPressedThisFrame || leaving) return;
        if (ChatBox.IsTyping || ChatBox.ClosedThisFrame) return; // este ESC é para fechar o chat

        if (IsOpen) Close(true);
        else Open();
    }

    private void LateUpdate()
    {
        if (!IsOpen) return;

        // Outros scripts (ex.: o PerkMenu ao fechar) voltam a prender o cursor: aqui garantimos que fica livre
        if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
        if (!Cursor.visible) Cursor.visible = true;
    }

    // ------------------------------------------------------------------ Abrir / fechar
    private void Open()
    {
        // No fim da partida quem trata do rato é o ecrã de game over
        if (GameManager.Instance != null && GameManager.Instance.IsGameOver) return;

        EnsureEventSystem();

        IsOpen = true;
        canvasGO.SetActive(true);
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void Close(bool relockCursor)
    {
        IsOpen = false;
        if (canvasGO != null) canvasGO.SetActive(false);

        // Se o menu de perks estiver aberto, o rato tem de continuar livre para ele
        if (relockCursor && !PerkMenu.IsOpen)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    // A partida acabou com o menu aberto: fecha-o e deixa o rato livre para o ecrã de game over
    private void OnGameOver(int kills, int round, float seconds)
    {
        if (IsOpen) Close(false);
    }

    // ------------------------------------------------------------------ Botões
    private void OnRestartClicked()
    {
        if (leaving || GameManager.Instance == null) return;

        SetButtonsInteractable(false); // evita cliques duplos
        Close(true);
        // O servidor recarrega a cena para todos (igual ao botão do ecrã de game over)
        GameManager.Instance.RequestRestart();
    }

    private void OnBackToMenuClicked()
    {
        if (leaving) return;
        leaving = true;
        SetButtonsInteractable(false);

        MenuLaunch.Clear();
        MenuLaunch.Error = ""; // voltar por vontade própria não é um erro de ligação

        HostDisconnectHandler.Suppress = true; // saída voluntária: não mostrar "o host abandonou"

        var nm = NetworkManager.Singleton;
        if (nm != null)
        {
            nm.Shutdown();
            // O NetworkManager sobrevive a mudanças de cena; destruímos para a cena de jogo criar um novo limpo
            Destroy(nm.gameObject);
        }

        IsOpen = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        SceneManager.LoadScene(mainMenuScene);
    }

    private void SetButtonsInteractable(bool value)
    {
        if (restartButton != null) restartButton.interactable = value;
        if (menuButton != null) menuButton.interactable = value;
    }

    // ------------------------------------------------------------------ Interface
    private static void EnsureEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() != null) return;
        // O projeto usa o novo Input System, por isso o módulo tem de ser o InputSystemUIInputModule
        new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
    }

    private void BuildUI()
    {
        canvasGO = new GameObject("PauseMenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000; // por cima de todo o HUD
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        // Escurece o ecrã (continua a ver-se o jogo por trás)
        var dim = new GameObject("Dim", typeof(RectTransform), typeof(Image));
        dim.transform.SetParent(canvasGO.transform, false);
        var drt = (RectTransform)dim.transform;
        drt.anchorMin = Vector2.zero;
        drt.anchorMax = Vector2.one;
        drt.offsetMin = Vector2.zero;
        drt.offsetMax = Vector2.zero;
        dim.GetComponent<Image>().color = dimColor;

        // Painel no centro
        var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image),
                                   typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        panel.transform.SetParent(canvasGO.transform, false);
        var prt = (RectTransform)panel.transform;
        prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0.5f, 0.5f);
        prt.sizeDelta = new Vector2(panelWidth, 0f);
        prt.anchoredPosition = Vector2.zero;
        panel.GetComponent<Image>().color = panelColor;

        var fitter = panel.GetComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

        var vlg = panel.GetComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(40, 40, 36, 36);
        vlg.spacing = 14f;
        vlg.childAlignment = TextAnchor.MiddleCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        Transform p = panel.transform;

        AddLabel(p, "MENU", 34, accentColor, FontStyles.Bold, 48f, TextAlignmentOptions.Center);
        AddLabel(p, "O jogo continua a correr", 20, textColor, FontStyles.Italic, 28f, TextAlignmentOptions.Center);
        AddSpacer(p, 10f);

        restartButton = AddButton(p, "RECOMEÇAR PARTIDA", OnRestartClicked, true);
        menuButton = AddButton(p, "VOLTAR AO MENU", OnBackToMenuClicked, false);

        AddSpacer(p, 6f);
        AddLabel(p, "ESC para fechar", 18,
                 new Color(textColor.r, textColor.g, textColor.b, 0.55f),
                 FontStyles.Normal, 26f, TextAlignmentOptions.Center);
    }

    private void AddLabel(Transform parent, string text, float size, Color color, FontStyles style,
                          float height, TextAlignmentOptions align)
    {
        var go = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<TextMeshProUGUI>();
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.fontStyle = style;
        t.alignment = align;
        t.raycastTarget = false;
        if (font != null) t.font = font;
        go.GetComponent<LayoutElement>().preferredHeight = height;
    }

    private void AddSpacer(Transform parent, float height)
    {
        var go = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        go.GetComponent<LayoutElement>().preferredHeight = height;
    }

    private Button AddButton(Transform parent, string text, UnityEngine.Events.UnityAction onClick, bool primary)
    {
        GameObject go = TMP_DefaultControls.CreateButton(new TMP_DefaultControls.Resources());
        go.transform.SetParent(parent, false);
        go.AddComponent<LayoutElement>().preferredHeight = 60f;

        Color baseColor = primary
            ? new Color(0.45f, 0.24f, 0.09f, 0.95f)
            : new Color(0.15f, 0.12f, 0.10f, 0.95f);

        go.GetComponent<Image>().color = Color.white; // a cor vem do ColorBlock do botão

        var button = go.GetComponent<Button>();
        var colors = button.colors;
        colors.normalColor = baseColor;
        colors.highlightedColor = new Color(0.62f, 0.36f, 0.15f, 1f);
        colors.pressedColor = new Color(0.35f, 0.20f, 0.08f, 1f);
        colors.selectedColor = baseColor;
        colors.disabledColor = new Color(0.12f, 0.12f, 0.12f, 0.6f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.1f;
        button.colors = colors;

        // Sem navegação por teclado: o Espaço (saltar) não pode "clicar" num botão selecionado
        var nav = button.navigation;
        nav.mode = Navigation.Mode.None;
        button.navigation = nav;

        button.onClick.AddListener(onClick);

        var label = go.GetComponentInChildren<TMP_Text>();
        label.text = text;
        label.fontSize = 26;
        label.color = textColor;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        if (font != null) label.font = font;
        return button;
    }
}
