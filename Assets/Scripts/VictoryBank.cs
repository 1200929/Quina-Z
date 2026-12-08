using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;


public class VictoryBank : NetworkBehaviour
{
    [Header("Objetivo")]
    [Min(1)] public int goal = 50000;

    [Header("Interação")]
    [Tooltip("Distância máxima ao centro do banco para depositar (o servidor confirma). O trigger deve caber dentro desta distância.")]
    public float maxUseDistance = 4f;

    [Header("Mostrador (opcional)")]
    [Tooltip("Texto 3D (TextMeshPro) em cima da caixa com o progresso.")]
    public TMP_Text progressText;

    [Header("Som (opcional)")]
    public AudioClip depositSound;
    [Range(0f, 1f)] public float volume = 1f;

    // Só o servidor escreve; todos veem o total
    private readonly NetworkVariable<int> banked = new NetworkVariable<int>(0);
    public int Banked => banked.Value;

    private Transform localPlayer;
    private PlayerPoints localPoints;
    private LocalPlayerHUD localHUD;
    private string shownPrompt; // null = nenhum aviso no ecrã

    public override void OnNetworkSpawn()
    {
        banked.OnValueChanged += OnBankedChanged;
        UpdateProgressText();
    }

    public override void OnNetworkDespawn()
    {
        banked.OnValueChanged -= OnBankedChanged;
        HidePrompt();
    }

    private void OnBankedChanged(int oldValue, int newValue)
    {
        UpdateProgressText();
        if (newValue > oldValue && depositSound != null)
            AudioSource.PlayClipAtPoint(depositSound, transform.position, volume);
    }

    private void UpdateProgressText()
    {
        if (progressText != null) progressText.text = $"Saída\n{banked.Value} / {goal}";
    }

    // ---------------------------------------------------------------- Jogador local
    private void OnTriggerEnter(Collider other)
    {
        var wm = other.GetComponentInParent<WeaponManager>();
        if (wm == null || !wm.IsOwner) return;
        localPlayer = wm.transform;
        localPoints = wm.GetComponentInParent<PlayerPoints>();
    }

    private void OnTriggerExit(Collider other)
    {
        var wm = other.GetComponentInParent<WeaponManager>();
        if (wm != null && wm.IsOwner) Leave();
    }

    private void Leave()
    {
        localPlayer = null;
        localPoints = null;
        HidePrompt();
    }

    private void Update()
    {
        if (localPlayer == null) return;

        // Se o jogador foi teleportado, o OnTriggerExit pode não chegar: confirma pela distância
        bool gameOver = GameManager.Instance != null && GameManager.Instance.IsGameOver;
        if (gameOver || Vector3.Distance(localPlayer.position, transform.position) > maxUseDistance + 1.5f)
        {
            Leave();
            return;
        }

        // Com menus abertos não mostra aviso nem aceita teclas
        if (PerkMenu.IsOpen || PauseMenu.IsOpen)
        {
            HidePrompt();
            return;
        }

        int points = localPoints != null ? localPoints.TotalPoints : 0;
        SetPrompt(points > 0
            ? $"Pressione [F] para contribuir {points} pontos para abrir aa grades [{banked.Value} / {goal}]"
            : $"Saída: {banked.Value} / {goal}. Não tem pontos para contribuir.");

        var kb = Keyboard.current;
        if (points > 0 && kb != null && !ChatBox.IsTyping && kb.fKey.wasPressedThisFrame)
            DepositRpc();
    }

    private void SetPrompt(string message)
    {
        if (message == shownPrompt) return; // só atualiza o HUD quando o texto muda
        if (localHUD == null) localHUD = FindAnyObjectByType<LocalPlayerHUD>();
        if (localHUD == null) return;
        localHUD.ShowPrompt(message);
        shownPrompt = message;
    }

    private void HidePrompt()
    {
        if (shownPrompt != null && localHUD != null) localHUD.HidePrompt();
        shownPrompt = null;
    }

    // ---------------------------------------------------------------- Servidor
    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void DepositRpc(RpcParams rpcParams = default)
    {
        if (banked.Value >= goal) return;
        if (GameManager.Instance != null && GameManager.Instance.IsGameOver) return;

        ulong sender = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client) || client.PlayerObject == null) return;

        var health = client.PlayerObject.GetComponent<PlayerHealth>();
        if (health != null && health.IsDowned) return;
        if (Vector3.Distance(client.PlayerObject.transform.position, transform.position) > maxUseDistance) return;

        var points = client.PlayerObject.GetComponent<PlayerPoints>();
        if (points == null) return;

        // Deposita tudo, mas só o que falta para o objetivo (o resto fica com o jogador)
        int amount = Mathf.Min(points.TotalPoints, goal - banked.Value);
        if (amount <= 0 || !points.TrySpendPoints(amount)) return;

        banked.Value += amount; // todos os PCs ficam a saber
        Debug.Log($"[Banco] Cliente {sender} depositou {amount}. Total: {banked.Value}/{goal}", this);

        if (banked.Value >= goal && GameManager.Instance != null)
            GameManager.Instance.WinGameServer();
    }
}