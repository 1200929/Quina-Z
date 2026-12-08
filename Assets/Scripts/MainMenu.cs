using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Audio;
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

    [System.Serializable]
    public class MapOption
    {
        [Tooltip("Texto mostrado no botão do menu.")]
        public string displayName;
        [Tooltip("Nome exato da cena (tem de estar em Build Profiles > Scene List).")]
        public string sceneName;
    }

    [Tooltip("Mapas que o host pode escolher. O Join usa gameSceneName como cena inicial e o host decide o mapa real.")]
    public MapOption[] maps =
    {
        new MapOption { displayName = "CASTELO",      sceneName = "Castelo" },
        new MapOption { displayName = "CAMPO DE TIRO", sceneName = "SampleScene" },
    };

    [Header("Visual")]
    [Tooltip("Arrasta aqui o QuinaZ_banner.jpg.")]
    public Texture backgroundImage;
    [Tooltip("Arrasta aqui o loading_screen.png (ecrã de carregamento antes da cena de jogo).")]
    public Texture loadingImage;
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

    [Header("Intro (logo no centro que desliza para o sítio do logo do banner)")]
    [Tooltip("Arrasta aqui o QuinaZ_logo.jpg. Vazio = sem intro (o menu aparece logo).")]
    public Texture logoImage;
    [Tooltip("Se ligado, a intro só passa na primeira vez que o menu abre (ao voltar do jogo aparece logo o menu).")]
    public bool playIntroOnlyOnce = true;
    [Tooltip("Cor de fundo durante a intro. Deve ser igual ao fundo do logo para não se ver o quadrado (o QuinaZ_logo.jpg tem ~0.098 de cinzento).")]
    public Color introBackdropColor = new Color(0.098f, 0.098f, 0.098f, 1f);
    [Tooltip("Altura do logo no centro do ecrã, como fração da altura do ecrã.")]
    [Range(0.2f, 1.2f)] public float introLogoHeight = 0.8f;
    [Tooltip("Onde o logo aterra, como posição na imagem de fundo (0,0 = canto inferior esquerdo; 1,1 = canto superior direito). Ajusta até coincidir com o logo do banner.")]
    public Vector2 logoTargetCenter = new Vector2(0.293f, 0.47f);
    [Tooltip("Largura do quadrado do logo no destino, como fração da largura da imagem de fundo. Ajusta até coincidir com o logo do banner.")]
    [Range(0.1f, 1f)] public float logoTargetWidth = 0.516f;
    [Tooltip("Pausa inicial antes do logo começar a aparecer (s).")]
    public float introDelay = 0.4f;
    [Tooltip("Duração do fade-in do logo no centro (s).")]
    public float logoFadeInTime = 1.0f;
    [Tooltip("Quanto tempo o logo fica parado no centro (s).")]
    public float logoHoldTime = 1.0f;
    [Tooltip("Duração do deslize do centro até ao destino (s).")]
    public float logoSlideTime = 1.3f;
    [Tooltip("Duração do fade do resto do menu (fundo + painel) (s).")]
    public float menuFadeTime = 1.0f;

    [Header("Música")]
    [Tooltip("Música do menu principal. Arrasta aqui um AudioClip. Vazio = sem música.")]
    public AudioClip menuMusic;
    [Range(0f, 1f)] public float musicVolume = 0.5f;
    public bool musicLoop = true;
    [Tooltip("Tempo (s) que a música demora a subir ao volume final. 0 = começa logo.")]
    public float musicFadeInTime = 2f;
    [Tooltip("Opcional: Audio Mixer Group (por exemplo o grupo de Música).")]
    public AudioMixerGroup musicMixerGroup;

    private AudioSource musicSource;

    private TMP_InputField nameField;
    private TMP_InputField addressField;
    private TMP_Text addressLabel;
    private TMP_Text addressPlaceholder;
    private TMP_Text modeLabel;
    private TMP_Text statusText;
    private Button hostButton;
    private Button joinButton;
    private Button modeButton;
    private Button mapButton;
    private TMP_Text mapLabel;
    private int selectedMap;

    // Intro
    private static bool introAlreadyPlayed;
    private bool introActive;
    private bool introRunning;
    private bool skipIntro;
    private RectTransform canvasRT;
    private RectTransform bgRT;
    private RectTransform logoRT;
    private CanvasGroup bgGroup;
    private CanvasGroup panelGroup;
    private CanvasGroup logoGroup;
    private Image backdropImg;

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
        StartMusic();

        introActive = logoImage != null && !(playIntroOnlyOnce && introAlreadyPlayed);
        BuildUI();

        if (introActive) StartCoroutine(IntroRoutine());
        else ShowMenuInstantly();

        if (!string.IsNullOrEmpty(MenuLaunch.Error))
        {
            SetStatus(MenuLaunch.Error, true);
            MenuLaunch.Error = "";
        }
    }

    private void StartMusic()
    {
        if (menuMusic == null) return;

        // Sem AudioListener na cena não se ouve nada
        if (FindFirstObjectByType<AudioListener>() == null)
        {
            Camera cam = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
            if (cam != null) cam.gameObject.AddComponent<AudioListener>();
        }

        musicSource = gameObject.AddComponent<AudioSource>();
        musicSource.clip = menuMusic;
        musicSource.loop = musicLoop;
        musicSource.playOnAwake = false;
        musicSource.spatialBlend = 0f; // 2D
        musicSource.outputAudioMixerGroup = musicMixerGroup;
        musicSource.volume = musicFadeInTime > 0f ? 0f : musicVolume;
        musicSource.Play();

        if (musicFadeInTime > 0f) StartCoroutine(FadeInMusic());
    }

    private IEnumerator FadeInMusic()
    {
        float t = 0f;
        while (t < musicFadeInTime)
        {
            t += Time.unscaledDeltaTime;
            if (musicSource != null) musicSource.volume = Mathf.Lerp(0f, musicVolume, t / musicFadeInTime);
            yield return null;
        }
        if (musicSource != null) musicSource.volume = musicVolume;
    }

    private static void EnsureCamera()
    {
        if (FindFirstObjectByType<Camera>() != null) return;
        var go = new GameObject("MenuCamera", typeof(Camera), typeof(AudioListener));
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

    // ------------------------------------------------------------------ Intro
    private void Update()
    {
        if (!introRunning) return;

        // Qualquer tecla ou clique salta a intro
        var kb = UnityEngine.InputSystem.Keyboard.current;
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if ((kb != null && kb.anyKey.wasPressedThisFrame) ||
            (mouse != null && mouse.leftButton.wasPressedThisFrame))
            skipIntro = true;
    }

    private IEnumerator IntroRoutine()
    {
        introRunning = true;
        introAlreadyPlayed = true;

        // Espera um frame para o layout (AspectRatioFitter) calcular o retângulo do fundo
        yield return null;
        Canvas.ForceUpdateCanvases();

        Vector2 endPos;
        float endSize;
        ComputeLogoTarget(out endPos, out endSize);
        float startSize = canvasRT.rect.height * introLogoHeight;

        logoRT.sizeDelta = new Vector2(startSize, startSize);
        logoRT.anchoredPosition = Vector2.zero;

        // 1) pausa + fade-in do logo no centro
        yield return Wait(introDelay);
        yield return Tween(logoFadeInTime, t => logoGroup.alpha = t);

        // 2) o logo fica parado um bocado
        yield return Wait(logoHoldTime);

        // 3) desliza (e ajusta o tamanho) até ao sítio do logo do banner
        yield return Tween(logoSlideTime, t =>
        {
            float e = Mathf.SmoothStep(0f, 1f, t);
            logoRT.anchoredPosition = Vector2.Lerp(Vector2.zero, endPos, e);
            float size = Mathf.Lerp(startSize, endSize, e);
            logoRT.sizeDelta = new Vector2(size, size);
        });

        // 4) o banner aparece por baixo, o logo desvanece-se e o painel entra
        yield return Tween(menuFadeTime, t =>
        {
            bgGroup.alpha = t;
            logoGroup.alpha = 1f - t;
            backdropImg.color = Color.Lerp(introBackdropColor, backdropColor, t);
            panelGroup.alpha = Mathf.Clamp01((t - 0.4f) / 0.6f);
        });

        ShowMenuInstantly();
        introRunning = false;
    }

    private IEnumerator Wait(float duration)
    {
        float t = 0f;
        while (t < duration && !skipIntro)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private IEnumerator Tween(float duration, System.Action<float> step)
    {
        if (duration <= 0f) yield break;
        float t = 0f;
        while (t < duration && !skipIntro)
        {
            t += Time.unscaledDeltaTime;
            step(Mathf.Clamp01(t / duration));
            yield return null;
        }
    }

    // Converte o destino (posição/largura na imagem de fundo) para coordenadas do canvas
    private void ComputeLogoTarget(out Vector2 pos, out float size)
    {
        var corners = new Vector3[4];
        bgRT.GetWorldCorners(corners);
        Vector2 bl = canvasRT.InverseTransformPoint(corners[0]);
        Vector2 tr = canvasRT.InverseTransformPoint(corners[2]);
        Vector2 bgSize = tr - bl;

        Vector2 local = new Vector2(bl.x + bgSize.x * logoTargetCenter.x,
                                    bl.y + bgSize.y * logoTargetCenter.y);
        pos = local - canvasRT.rect.center;   // o logo está ancorado ao centro do canvas
        size = bgSize.x * logoTargetWidth;
    }

    private void ShowMenuInstantly()
    {
        bgGroup.alpha = 1f;
        logoGroup.alpha = 0f;
        logoGroup.gameObject.SetActive(false);
        backdropImg.color = backdropColor;
        panelGroup.alpha = 1f;
        panelGroup.interactable = true;
        panelGroup.blocksRaycasts = true;
        introRunning = false;
    }

    // ------------------------------------------------------------------ Interface
    private void BuildUI()
    {
        var canvasGO = new GameObject("MainMenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasRT = (RectTransform)canvasGO.transform;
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
        backdropImg = backdrop.GetComponent<Image>();
        backdropImg.color = introActive ? introBackdropColor : backdropColor;
        backdropImg.raycastTarget = false;

        // Fundo: nunca esticado; Fill corta nas pontas, Fit mostra a imagem inteira
        var bg = new GameObject("Background", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter), typeof(CanvasGroup));
        bg.transform.SetParent(canvasGO.transform, false);
        bgRT = (RectTransform)bg.transform;
        bgGroup = bg.GetComponent<CanvasGroup>();
        bgGroup.alpha = introActive ? 0f : 1f;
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
        var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(CanvasGroup));
        panel.transform.SetParent(canvasGO.transform, false);
        panelGroup = panel.GetComponent<CanvasGroup>();
        panelGroup.alpha = introActive ? 0f : 1f;
        panelGroup.interactable = !introActive;
        panelGroup.blocksRaycasts = !introActive;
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
        mapButton = AddButton(p, "", CycleMap, ButtonStyle.Secondary);
        mapLabel = mapButton.GetComponentInChildren<TMP_Text>();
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

        // Logo da intro: fica por cima de tudo (desligado se não houver intro)
        var logo = new GameObject("IntroLogo", typeof(RectTransform), typeof(RawImage), typeof(CanvasGroup));
        logo.transform.SetParent(canvasGO.transform, false);
        logoRT = (RectTransform)logo.transform;
        logoRT.anchorMin = logoRT.anchorMax = logoRT.pivot = new Vector2(0.5f, 0.5f);
        logoRT.anchoredPosition = Vector2.zero;
        var logoRaw = logo.GetComponent<RawImage>();
        logoRaw.texture = logoImage;
        logoRaw.raycastTarget = false;
        logoGroup = logo.GetComponent<CanvasGroup>();
        logoGroup.alpha = 0f;
        logoGroup.blocksRaycasts = false;
        logoGroup.interactable = false;
        logo.SetActive(introActive);

        RefreshMode();
        RefreshMap();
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

    private string SelectedScene =>
        (maps != null && maps.Length > 0) ? maps[selectedMap].sceneName : gameSceneName;

    private void CycleMap()
    {
        if (maps == null || maps.Length == 0) return;
        selectedMap = (selectedMap + 1) % maps.Length;
        RefreshMap();
    }

    private void RefreshMap()
    {
        if (mapLabel == null) return;
        mapLabel.text = (maps != null && maps.Length > 0)
            ? "MAPA: " + maps[selectedMap].displayName
            : "MAPA: " + gameSceneName;
    }

    private void OnHost()
    {
        if (loading) return;
        SaveName(nameField.text);
        MenuLaunch.Mode = lanMode ? LaunchMode.HostLan : LaunchMode.HostOnline;
        MenuLaunch.Address = "";
        LoadGame(SelectedScene);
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
        LoadGame(gameSceneName);
    }

    private void LoadGame(string sceneName)
    {
        loading = true;
        hostButton.interactable = false;
        joinButton.interactable = false;
        modeButton.interactable = false;
        mapButton.interactable = false;
        SetStatus("A carregar...", false);
        LoadingScreen.Load(sceneName, loadingImage, font);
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
