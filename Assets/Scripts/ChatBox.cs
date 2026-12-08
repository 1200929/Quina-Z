using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// Chat do jogo. ENTER abre a caixa de texto, ENTER envia, ESC cancela.
/// As mensagens vão pelo servidor (GameManager.SendChat) e aparecem para todos os jogadores.
///
/// Enquanto escreves (ChatBox.IsTyping) o jogador local não anda, não olha, não dispara e não interage
/// (os scripts do jogador consultam ChatBox.IsTyping, tal como já fazem com PauseMenu.IsOpen e PerkMenu.IsOpen).
///
/// Não precisas de o pôr na cena: o GameManager cria-o sozinho. A interface é construída por código
/// (como no PauseMenu). Se preferires, podes pôr este script num objeto vazio da cena de jogo
/// para poderes mudar o font, as cores e a posição no Inspector.
/// </summary>
public class ChatBox : MonoBehaviour
{
    /// <summary>True enquanto o jogador local está a escrever. Os scripts do jogador usam isto para ignorar input.</summary>
    public static bool IsTyping { get; private set; }

    /// <summary>True no frame em que o chat acabou de fechar (o PauseMenu usa isto para não abrir com o mesmo ESC).</summary>
    public static bool ClosedThisFrame => Time.frameCount == closedFrame;

    private static int closedFrame = -10;

    [Header("Comportamento")]
    [Tooltip("Segundos que as mensagens ficam visíveis depois de chegarem (com o chat fechado).")]
    public float messageVisibleSeconds = 10f;
    [Tooltip("Quantas linhas se veem com o chat fechado.")]
    public int closedLines = 6;
    [Tooltip("Quantas linhas se veem com o chat aberto.")]
    public int openLines = 12;
    [Tooltip("Mensagens guardadas no histórico.")]
    public int maxStoredMessages = 60;
    public int maxMessageLength = 120;

    [Header("Visual")]
    [Tooltip("Opcional: um font asset do TextMeshPro. Vazio = o font por defeito.")]
    public TMP_FontAsset font;
    public float fontSize = 24f;
    public float boxWidth = 640f;
    public float messagesHeight = 330f;
    [Tooltip("Distância ao canto inferior esquerdo do ecrã (em píxeis do canvas 1920x1080).")]
    public Vector2 screenOffset = new Vector2(30f, 30f);
    public Color panelColor = new Color(0.04f, 0.035f, 0.03f, 0.55f);
    public Color inputColor = new Color(0.04f, 0.035f, 0.03f, 0.92f);
    public Color nameColor = new Color(0.80f, 0.52f, 0.24f, 1f);       // ferrugem
    public Color ownNameColor = new Color(0.95f, 0.78f, 0.35f, 1f);    // dourado
    public Color textColor = new Color(0.93f, 0.87f, 0.74f, 1f);       // pergaminho

    private struct Entry
    {
        public string name;
        public string text;
        public bool own;
        public float time;
    }

    private readonly List<Entry> entries = new List<Entry>();
    private readonly StringBuilder sb = new StringBuilder();

    private GameObject canvasGO;
    private GameObject messagesPanel;
    private TextMeshProUGUI messagesText;
    private TMP_InputField inputField;
    private int openedFrame;
    private bool dirty;
    private float lastRefreshTime;

    // ------------------------------------------------------------------ Ciclo de vida
    private void Awake()
    {
        IsTyping = false;
        BuildUI();
        inputField.gameObject.SetActive(false);
        messagesPanel.GetComponent<Image>().enabled = false;
    }

    private void OnEnable()
    {
        GameManager.ChatReceived += OnChatReceived;
    }

    private void OnDisable()
    {
        GameManager.ChatReceived -= OnChatReceived;
    }

    private void OnDestroy()
    {
        IsTyping = false;
    }

    private void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;

        bool enterPressed = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame;

        if (!IsTyping)
        {
            // closedFrame: o ENTER que acabou de enviar a mensagem não pode voltar a abrir o chat
            if (enterPressed && Time.frameCount - closedFrame > 1 && CanOpen())
                Open();
        }
        else
        {
            // Rede de segurança: se a caixa perdeu o foco (ex.: cena a mudar), fecha o chat
            if (Time.frameCount - openedFrame > 8 && !inputField.isFocused)
                Close(false);
        }

        RefreshMessages();
    }

    // ------------------------------------------------------------------ Abrir / fechar
    private static bool CanOpen()
    {
        if (PauseMenu.IsOpen) return false; // com o menu ESC aberto não se escreve
        return true;
    }

    private void Open()
    {
        EnsureEventSystem();

        IsTyping = true;
        openedFrame = Time.frameCount;

        messagesPanel.GetComponent<Image>().enabled = true;
        inputField.gameObject.SetActive(true);
        inputField.text = "";
        dirty = true;

        // Ativa a caixa 2 frames depois: assim o ENTER que abriu o chat não chega à caixa e não a fecha logo
        StartCoroutine(ActivateInputNextFrames());
    }

    private IEnumerator ActivateInputNextFrames()
    {
        yield return null;
        yield return null;
        if (!IsTyping) yield break;
        inputField.ActivateInputField();
        inputField.Select();
    }

    private void Close(bool send)
    {
        if (!IsTyping) return;

        StopAllCoroutines();
        string text = inputField.text;
        IsTyping = false;
        closedFrame = Time.frameCount;

        inputField.DeactivateInputField();
        inputField.text = "";
        inputField.gameObject.SetActive(false);
        messagesPanel.GetComponent<Image>().enabled = false;
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        dirty = true;

        if (send) Send(text);
    }

    // O TMP_InputField termina a edição com ENTER, ESC ou ao perder o foco: tudo passa por aqui
    private void OnEndEdit(string text)
    {
        if (!IsTyping) return;

        // Fim de edição logo a seguir a abrir = foi o ENTER de abertura: volta a ativar a caixa
        if (Time.frameCount - openedFrame <= 4)
        {
            inputField.ActivateInputField();
            return;
        }

        var kb = Keyboard.current;
        bool enter = kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame);
        Close(enter); // ESC = cancela, ENTER = envia
    }

    // ------------------------------------------------------------------ Mensagens
    private void Send(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        if (text.Length > maxMessageLength) text = text.Substring(0, maxMessageLength);

        if (GameManager.Instance != null)
            GameManager.Instance.SendChat(text);
        else
            OnChatReceived(PlayerProfile.Name, text.Replace("<", "").Replace(">", ""), 0); // sem rede: só aparece para ti
    }

    private void OnChatReceived(string senderName, string message, ulong senderId)
    {
        var nm = NetworkManager.Singleton;
        bool own = nm != null && nm.IsListening && senderId == nm.LocalClientId;

        entries.Add(new Entry { name = senderName, text = message, own = own, time = Time.time });
        while (entries.Count > maxStoredMessages) entries.RemoveAt(0);
        dirty = true;
    }

    private void RefreshMessages()
    {
        // Com o chat fechado as mensagens desaparecem com o tempo, por isso atualiza 4x por segundo
        if (!dirty && Time.time - lastRefreshTime < 0.25f) return;
        dirty = false;
        lastRefreshTime = Time.time;

        int maxLines = IsTyping ? openLines : closedLines;
        int start = Mathf.Max(0, entries.Count - maxLines);

        sb.Clear();
        for (int i = start; i < entries.Count; i++)
        {
            Entry e = entries[i];
            if (!IsTyping && Time.time - e.time > messageVisibleSeconds) continue;

            Color nc = e.own ? ownNameColor : nameColor;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(nc)).Append("><b>")
              .Append(e.name).Append(":</b></color> ").Append(e.text);
        }
        messagesText.text = sb.ToString();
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
        canvasGO = new GameObject("ChatCanvas", typeof(Canvas), typeof(CanvasScaler));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 900; // por cima do HUD, por baixo do menu ESC (1000)
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        // Sem GraphicRaycaster de propósito: o chat nunca apanha cliques do rato

        const float inputHeight = 46f;
        const float gap = 6f;

        // Painel das mensagens (o fundo só aparece com o chat aberto)
        messagesPanel = new GameObject("Messages", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
        messagesPanel.transform.SetParent(canvasGO.transform, false);
        var mrt = (RectTransform)messagesPanel.transform;
        mrt.anchorMin = mrt.anchorMax = mrt.pivot = Vector2.zero;
        mrt.sizeDelta = new Vector2(boxWidth, messagesHeight);
        mrt.anchoredPosition = screenOffset + new Vector2(0f, inputHeight + gap);
        var bg = messagesPanel.GetComponent<Image>();
        bg.color = panelColor;
        bg.raycastTarget = false;

        var textGO = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        textGO.transform.SetParent(messagesPanel.transform, false);
        var trt = (RectTransform)textGO.transform;
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(10f, 6f);
        trt.offsetMax = new Vector2(-10f, -6f);
        messagesText = textGO.GetComponent<TextMeshProUGUI>();
        messagesText.fontSize = fontSize;
        messagesText.color = textColor;
        messagesText.alignment = TextAlignmentOptions.BottomLeft; // mensagens novas em baixo, as velhas sobem
        messagesText.overflowMode = TextOverflowModes.Overflow;   // o RectMask2D corta o que sobe para fora
        messagesText.richText = true;
        messagesText.raycastTarget = false;
        messagesText.outlineWidth = 0.2f;                         // legível sem fundo
        messagesText.outlineColor = Color.black;
        if (font != null) messagesText.font = font;

        // Caixa de texto
        GameObject inputGO = TMP_DefaultControls.CreateInputField(new TMP_DefaultControls.Resources());
        inputGO.name = "Input";
        inputGO.transform.SetParent(canvasGO.transform, false);
        var irt = (RectTransform)inputGO.transform;
        irt.anchorMin = irt.anchorMax = irt.pivot = Vector2.zero;
        irt.sizeDelta = new Vector2(boxWidth, inputHeight);
        irt.anchoredPosition = screenOffset;
        inputGO.GetComponent<Image>().color = inputColor;

        inputField = inputGO.GetComponent<TMP_InputField>();
        inputField.lineType = TMP_InputField.LineType.SingleLine;
        inputField.characterLimit = maxMessageLength;
        inputField.richText = false;                 // o que escreves é texto simples
        inputField.restoreOriginalTextOnEscape = true;
        inputField.onEndEdit.AddListener(OnEndEdit);

        var navigation = inputField.navigation;
        navigation.mode = Navigation.Mode.None;
        inputField.navigation = navigation;

        var input = inputField.textComponent;
        input.fontSize = fontSize;
        input.color = textColor;
        input.alignment = TextAlignmentOptions.MidlineLeft;
        if (font != null) input.font = font;

        var placeholder = inputField.placeholder as TMP_Text;
        if (placeholder != null)
        {
            placeholder.text = "Escreve uma mensagem e carrega em ENTER...";
            placeholder.fontSize = fontSize * 0.85f;
            placeholder.fontStyle = FontStyles.Italic;
            placeholder.color = new Color(textColor.r, textColor.g, textColor.b, 0.45f);
            placeholder.alignment = TextAlignmentOptions.MidlineLeft;
            if (font != null) placeholder.font = font;
        }

        inputField.caretColor = textColor;
        inputField.customCaretColor = true;
        inputField.selectionColor = new Color(nameColor.r, nameColor.g, nameColor.b, 0.45f);
    }
}
