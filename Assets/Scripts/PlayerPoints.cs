using Unity.Netcode;
using UnityEngine;
using TMPro;

public class PlayerPoints : NetworkBehaviour
{
    [Header("UI")]
    public TextMeshProUGUI pointsText;

    [Header("Debug")]
    [Tooltip("Pontos a dar com o menu ⋮ do componente → \"Debug: dar pontos\" (só em Play, no host).")]
    public int debugPoints = 10000;

    // Só o servidor escreve; o dono do jogador lê o resultado
    private NetworkVariable<int> cachedPoints = new NetworkVariable<int>(0); // pontos desta ronda
    private NetworkVariable<int> totalPoints = new NetworkVariable<int>(0);  // só sobem no fim da ronda

    public int CachedPoints => cachedPoints.Value;
    public int TotalPoints => totalPoints.Value;

    public override void OnNetworkSpawn()
    {
        totalPoints.OnValueChanged += OnTotalChanged;
        UpdateUI();
    }

    public override void OnNetworkDespawn()
    {
        totalPoints.OnValueChanged -= OnTotalChanged;
    }

    private void OnTotalChanged(int oldValue, int newValue)
    {
        UpdateUI();
    }

    public void AddPoints(int amount, bool useZoneMultiplier = true)
    {
        if (!IsServer) return;
        if (useZoneMultiplier && amount > 0)
            amount = Mathf.RoundToInt(amount * PointsZone.MultiplierAt(transform.position));
        cachedPoints.Value += amount;
    }

    public void CommitPoints()
    {
        if (!IsServer) return;

        if (cachedPoints.Value > 0)
        {
            totalPoints.Value += cachedPoints.Value;
            cachedPoints.Value = 0;
        }
    }

    // Chamado pelo LocalPlayerHUD para o jogador local
    public void SetText(TextMeshProUGUI text)
    {
        pointsText = text;
        UpdateUI();
    }
public bool TrySpendPoints(int cost)
    {
        if (!IsServer) return false;

        if (totalPoints.Value >= cost)
        {
            // Deduct only from current points (mecanica invisivel)
            if (totalPoints.Value >= cost)
            {
                totalPoints.Value -= cost; 
                return true;
            }
        }
        return false;
    }
    [ContextMenu("Debug: dar pontos")]
    private void DebugGivePoints()
    {
        if (!Application.isPlaying || !IsServer)
        {
            Debug.LogWarning("[Pontos] Só funciona em Play, no host.", this);
            return;
        }
        totalPoints.Value += debugPoints; // vai direto para os pontos gastáveis (sem multiplicador de zona)
        Debug.Log($"[Pontos] +{debugPoints} (debug). Total: {totalPoints.Value}", this);
    }
    private void UpdateUI()
    {
        if (pointsText != null)
            pointsText.text = $"Pontos: {totalPoints.Value}";
    }
}