using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Menu principal do Quina-Z. Poe num objeto vazio de uma cena nova chamada "MainMenu" (sem NetworkManager).
/// A interface é construída por código ao arrancar: não precisas de criar Canvas, botões nem campos à mão.
///
/// Fluxo: o jogador escolhe Host ou Join -> guardamos a escolha em MenuLaunch -> carregamos a cena de jogo ->
/// o NetworkMenu (na cena de jogo) lê MenuLaunch e arranca o host/cliente.
/// </summary>
public class MainMenu : MonoBehaviour
{
    [Header("Cenas")]
    [Tooltip("Nome exato da cena de jogo (tem de estar em File > Build Profiles > Scene List).")]
    public string gameSceneName = "Castelo";

    [Header("Visual")]
    [Tooltip("Arrasta aqui o QuinaZ_banner.jpg.")]
    public Texture backgroundImage;
    [Tooltip("Opcional: um font asset do TextMeshPro (ex.: de estilo medieval). Vazio = o font por defeito.")]
    public TMP_FontAsset font;
    public enum BackgroundMode { Fill, Fit }
    [Tooltip("Fill = preenche o ecrã todo e corta nas pontas (mais zoom). Fit = mostra a imagem inteira, com barras escuras se o ecrã não for do mesmo formato.")]
    public BackgroundMode backgroundMode = BackgroundMode.Fit;
    [Tooltip("Zoom extra por cima do modo acima. 1 = normal, 0.9 = afasta 10%, 1.1 = aproxima 10%. Abaixo de 1 aparece a cor de fundo nas margens.")]
    [Range(0.5f, 1.5f)] public float backgroundScale = 1f;
    [Tooltip("Cor atrás da imagem (visível nas barras do modo Fit ou quando a escala é menor que 1).")]
    public Color backdropColor = new Color(0.07f, 0.06f, 0.055f, 1f);
    [Tooltip("Largura do painel à direita, em píxeis de referência (1920x1080).")]
    public float panelWidth = 440f;
    public Color panelColor = new Color(0.04f, 0.035f, 0.03f, 0.80f);
    public Color accentColor = new Color(0.80f, 0.52f, 0.24f, 1f);   // ferrugem
    public Color textColor = new Color(0.93f, 0.87f, 0.74f, 1f);     // pergaminho

    private TMP_InputField nameField;
    private TMP_InputField addressField;
    private TMP_Text addressLabel;
    private TMP_Text addressPlaceholder;
    private TMP_Text modeLabel;
    private TMP_Text statusText;
    private Button hostButton;
    private Button joinButton;
    private Button modeButton;

    private bool lanMode;
    private bool loading;
    private string onlineCode = "";
    private string lanIp = "127.0.0.1";

    // ------------------------------------------------------------------ Arranque
    private void Start()
    {
        // Ao voltar da cena de jogo o cursor pode estar preso
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        Time.timeScale = 1f;

        EnsureCamera();
        EnsureEventSystem();
        BuildUI();

        if (!string.IsNullOrEmpty(MenuLaunch.Error))
        {
            SetStatus(MenuLaunch.Error, true);
            MenuLaunch.Error = "";
        }
    }

    private static void EnsureCamera()
    {
        if (FindFirstObjectByType<Camera>() != null) return;
        var go = new GameObject("MenuCamera", typeof(Camera));
        var cam = go.GetComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.tag = "MainCamera";
    }

    private static void EnsureEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() != null) return;
        // O projeto usa o novo Input System, por isso o módulo tem de ser o InputSystemUIInputModule
        new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
    }

    // ------------------------------------------------------------------ Interface
    private void BuildUI()
    {
        var canvasGO = new GameObject("MainMenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        // Cor de base atrás da imagem (aparece nas margens quando a imagem não cobre o ecrã todo)
        var backdrop = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
        backdrop.transform.SetParent(canvasGO.transform, false);
        var brt = (RectTransform)backdrop.transform;
        brt.anchorMin = Vector2.zero;
        brt.anchorMax = Vector2.one;
        brt.offsetMin = Vector2.zero;
        brt.offsetMax = Vector2.zero;
        var backdropImage = backdrop.GetComponent<Image>();
        backdropImage.color = backdropColor;
        backdropImage.raycastTarget = false;

        // Fundo: nunca esticado; Fill corta nas pontas, Fit mostra a imagem inteira
        var bg = new GameObject("Background", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
        bg.transform.SetParent(canvasGO.transform, false);
        bg.transform.localScale = new Vector3(backgroundScale, backgroundScale, 1f);
        var raw = bg.GetComponent<RawImage>();
        raw.raycastTarget = false;
        if (backgroundImage != null) raw.texture = backgroundImage;
        else raw.color = new Color(0.08f, 0.07f, 0.06f, 1f);
        var fit = bg.GetComponent<AspectRatioFitter>();
        fit.aspectMode = backgroundMode == BackgroundMode.Fill
            ? AspectRatioFitter.AspectMode.EnvelopeParent
            : AspectRatioFitter.AspectMode.FitInParent;
        fit.aspectRatio = backgroundImage != null ? (float)backgroundImage.width / backgroundImage.height : 16f / 9f;

        // Painel à direita, por cima do fundo
        var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
        panel.transform.SetParent(canvasGO.transform, false);
        var prt = (RectTransform)panel.transform;
        prt.anchorMin = new Vector2(1f, 0f);
        prt.anchorMax = new Vector2(1f, 1f);
        prt.pivot = new Vector2(1f, 0.5f);
        prt.sizeDelta = new Vector2(panelWidth, 0f);
        prt.anchoredPosition = Vector2.zero;
        panel.GetComponent<Image>().color = panelColor;

        var vlg = panel.GetComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(36, 36, 36, 36);
        vlg.spacing = 12f;
        vlg.childAlignment = TextAnchor.MiddleCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        Transform p = panel.transform;

        // --- Nome
        AddLabel(p, "O TEU NOME", 22, accentColor, FontStyles.Bold, 28f);
        nameField = AddInputField(p, "Escreve o teu nome", PlayerProfile.MaxNameLength);
        nameField.text = PlayerProfile.Name;
        nameField.onEndEdit.AddListener(SaveName);

        AddSpacer(p, 18f);

        // --- Modo e host
        AddLabel(p, "MULTIJOGADOR", 22, accentColor, FontStyles.Bold, 28f);
        modeButton = AddButton(p, "", ToggleMode, ButtonStyle.Secondary);
        modeLabel = modeButton.GetComponentInChildren<TMP_Text>();
        hostButton = AddButton(p, "CRIAR JOGO (HOST)", OnHost, ButtonStyle.Primary);

        AddSpacer(p, 8f);

        // --- Join
        addressLabel = AddLabel(p, "", 22, accentColor, FontStyles.Bold, 28f);
        addressField = AddInputField(p, "", 45);
        addressPlaceholder = (TMP_Text)addressField.placeholder;
        addressField.onValidateInput = (text, index, ch) => lanMode ? ch : char.ToUpperInvariant(ch);
        addressField.onValueChanged.AddListener(text => { if (lanMode) lanIp = text; else onlineCode = text; });
        addressField.onSubmit.AddListener(_ => OnJoin());
        joinButton = AddButton(p, "ENTRAR (JOIN)", OnJoin, ButtonStyle.Primary);

        // --- Estado / erros
        statusText = AddLabel(p, "", 20, textColor, FontStyles.Italic, 60f, TextAlignmentOptions.Center);

        AddSpacer(p, 8f);
        AddButton(p, "SAIR", OnQuit, ButtonStyle.Secondary);

        RefreshMode();
    }

    // ------------------------------------------------------------------ Ações
    private void SaveName(string value)
    {
        PlayerProfile.Name = value;
        // Se deixou vazio, mostra o nome gerado automaticamente
        nameField.text = PlayerProfile.Name;
    }

    private void ToggleMode()
    {
        lanMode = !lanMode;
        RefreshMode();
        SetStatus("", false);
    }

    private void RefreshMode()
    {
        modeLabel.text = lanMode ? "MODO: REDE LOCAL (LAN)" : "MODO: ONLINE (CÓDIGO)";
        addressLabel.text = lanMode ? "ENTRAR POR IP" : "ENTRAR COM CÓDIGO";
        addressPlaceholder.text = lanMode ? "IP do anfitrião (ex.: 192.168.1.5)" : "Código do jogo";
        addressField.SetTextWithoutNotify(lanMode ? lanIp : onlineCode);
    }

    private void OnHost()
    {
        if (loading) return;
        SaveName(nameField.text);
        MenuLaunch.Mode = lanMode ? LaunchMode.HostLan : LaunchMode.HostOnline;
        MenuLaunch.Address = "";
        LoadGame();
    }

    private void OnJoin()
    {
        if (loading) return;
        SaveName(nameField.text);

        string address = addressField.text.Trim();
        if (address.Length == 0)
        {
            SetStatus(lanMode ? "Escreve o IP do anfitrião." : "Escreve o código do jogo.", true);
            return;
        }

        MenuLaunch.Mode = lanMode ? LaunchMode.JoinLan : LaunchMode.JoinOnline;
        MenuLaunch.Address = address;
        LoadGame();
    }

    private void LoadGame()
    {
        loading = true;
        hostButton.interactable = false;
        joinButton.interactable = false;
        modeButton.interactable = false;
        SetStatus("A carregar...", false);
        SceneManager.LoadScene(gameSceneName);
    }

    private void OnQuit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void SetStatus(string message, bool isError)
    {
        if (statusText == null) return;
        statusText.text = message;
        statusText.color = isError ? new Color(0.95f, 0.45f, 0.35f, 1f) : textColor;
    }

    // ------------------------------------------------------------------ Helpers de UI
    private enum ButtonStyle { Primary, Secondary }

    private TMP_Text AddLabel(Transform parent, string text, float size, Color color, FontStyles style,
                              float height, TextAlignmentOptions align = TextAlignmentOptions.Left)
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
        return t;
    }

    private void AddSpacer(Transform parent, float height)
    {
        var go = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        go.GetComponent<LayoutElement>().preferredHeight = height;
    }

    private Button AddButton(Transform parent, string text, UnityAction onClick, ButtonStyle style)
    {
        GameObject go = TMP_DefaultControls.CreateButton(new TMP_DefaultControls.Resources());
        go.transform.SetParent(parent, false);
        go.AddComponent<LayoutElement>().preferredHeight = 56f;

        Color baseColor = style == ButtonStyle.Primary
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
        button.onClick.AddListener(onClick);

        var label = go.GetComponentInChildren<TMP_Text>();
        label.text = text;
        label.fontSize = 24;
        label.color = textColor;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        if (font != null) label.font = font;
        return button;
    }

    private TMP_InputField AddInputField(Transform parent, string placeholder, int characterLimit)
    {
        GameObject go = TMP_DefaultControls.CreateInputField(new TMP_DefaultControls.Resources());
        go.transform.SetParent(parent, false);
        go.AddComponent<LayoutElement>().preferredHeight = 52f;
        go.GetComponent<Image>().color = new Color(0.02f, 0.02f, 0.02f, 0.85f);

        var field = go.GetComponent<TMP_InputField>();
        field.characterLimit = characterLimit;
        field.textComponent.fontSize = 24;
        field.textComponent.color = textColor;
        if (font != null) field.textComponent.font = font;

        var ph = (TMP_Text)field.placeholder;
        ph.text = placeholder;
        ph.fontSize = 22;
        ph.fontStyle = FontStyles.Italic;
        ph.color = new Color(textColor.r, textColor.g, textColor.b, 0.4f);
        if (font != null) ph.font = font;

        field.caretColor = accentColor;
        field.selectionColor = new Color(accentColor.r, accentColor.g, accentColor.b, 0.4f);
        return field;
    }
}
