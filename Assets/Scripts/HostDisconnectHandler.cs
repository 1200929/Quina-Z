using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Quando o host sai (ou a ligação ao host se perde) a meio do jogo, mostra uma mensagem a quem ficou
/// e leva-o de volta ao Menu Principal.
/// É criado sozinho pelo GameManager (como o PauseMenu e o ChatBox), não precisas de o pôr na cena.
/// </summary>
public class HostDisconnectHandler : MonoBehaviour
{
    public const string Message = "O Host abandonou a partida, regressando ao Menu Principal.";

    /// <summary>
    /// Põe a true antes de chamares Shutdown() por vontade própria (PauseMenu, NetworkMenu.BackToMenu),
    /// para a saída voluntária não ser tratada como "o host saiu".
    /// </summary>
    public static bool Suppress;

    [SerializeField] private string mainMenuScene = "MainMenu";
    [SerializeField] private float messageSeconds = 3f;

    private NetworkManager nm;
    private bool wasConnected;
    private bool leaving;
    private float leaveTime;
    private GUIStyle boxStyle;

    private void Awake()
    {
        Suppress = false;
    }

    private void OnEnable()
    {
        nm = NetworkManager.Singleton;
        if (nm == null) return;
        // Só interessa a clientes que já estavam ligados (uma ligação que falha tem o tratamento do NetworkMenu)
        wasConnected = nm.IsConnectedClient;
        nm.OnClientConnectedCallback += OnClientConnected;
        nm.OnClientDisconnectCallback += OnClientDisconnected;
    }

    private void OnDisable()
    {
        if (nm == null) return;
        nm.OnClientConnectedCallback -= OnClientConnected;
        nm.OnClientDisconnectCallback -= OnClientDisconnected;
    }

    private void OnClientConnected(ulong clientId)
    {
        if (nm != null && clientId == nm.LocalClientId) wasConnected = true;
    }

    private void OnClientDisconnected(ulong clientId)
    {
        if (leaving || Suppress || nm == null) return;
        if (nm.IsServer) return;                    // o host não é afetado
        if (clientId != nm.LocalClientId) return;   // outro cliente saiu: ignorar
        if (!wasConnected) return;                  // nunca chegou a estar ligado

        leaving = true;
        leaveTime = Time.unscaledTime;

        MenuLaunch.Clear();
        MenuLaunch.Error = Message; // fica também visível no Menu Principal

        if (nm.IsListening) nm.Shutdown();

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void Update()
    {
        if (!leaving) return;

        // Mantém o rato livre enquanto a mensagem aparece
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (Time.unscaledTime - leaveTime < messageSeconds) return;

        leaving = false;
        enabled = false;

        // O NetworkManager sobrevive a mudanças de cena; destruímos para a cena de jogo criar um novo limpo
        if (nm != null) Destroy(nm.gameObject);
        SceneManager.LoadScene(mainMenuScene);
    }

    private void OnGUI()
    {
        if (!leaving) return;

        if (boxStyle == null)
        {
            boxStyle = new GUIStyle(GUI.skin.box)
            {
                fontSize = 22,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                normal = { textColor = Color.white }
            };
        }

        const float w = 640f, h = 90f;
        GUI.depth = -1000;
        GUI.Box(new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h), Message, boxStyle);
    }
}
