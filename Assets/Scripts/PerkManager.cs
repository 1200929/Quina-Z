using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Gere a escolha de perks no fim de cada ronda. Poe num objeto vazio da cena de jogo, com um NetworkObject
/// (colocado na cena, não é prefab) — igual ao GameManager.
///
/// Servidor: sorteia 3 perks para cada jogador vivo, recebe a escolha e, quando o tempo acaba, escolhe ao acaso
///           (entre os 3 oferecidos) por quem não escolheu.
/// Clientes: recebem as opcoes (evento OffersReceived) e o fecho do menu (evento SelectionClosed).
/// </summary>
public class PerkManager : NetworkBehaviour
{
    public static PerkManager Instance { get; private set; }

    [Tooltip("Todos os perks do jogo (5 assets PerkData).")]
    public PerkData[] catalog;
    [Tooltip("Quantas opcoes aparecem no menu.")]
    public int choicesPerRound = 3;

    /// <summary>Indices do catalogo oferecidos ao jogador local, e segundos que tem para escolher.</summary>
    public static event Action<int[], float> OffersReceived;
    /// <summary>O tempo acabou (ou o servidor fechou o menu).</summary>
    public static event Action SelectionClosed;

    // clientId -> indices do catalogo que lhe foram oferecidos (só no servidor)
    private readonly Dictionary<ulong, int[]> offers = new Dictionary<ulong, int[]>();

    private void Awake() { Instance = this; }
    private void OnDestroy() { if (Instance == this) Instance = null; }

    public static float BonusPerLevel(PerkType type)
    {
        if (Instance == null || Instance.catalog == null) return 0f;
        foreach (var perk in Instance.catalog)
            if (perk != null && perk.type == type) return perk.bonusPerLevel;
        return 0f;
    }

    // ---------------------------------------------------------------- Servidor
    /// <summary>Chamado pelo ZombieSpawner quando a ronda acaba.</summary>
    public void BeginSelection(float duration)
    {
        if (!IsServer || catalog == null || catalog.Length == 0) return;

        offers.Clear();

        foreach (var client in NetworkManager.Singleton.ConnectedClientsList)
        {
            var player = client.PlayerObject;
            if (player == null) continue;

            var health = player.GetComponent<PlayerHealth>();
            if (health != null && health.currentHealth.Value <= 0f) continue; // morto não escolhe

            int[] roll = RollChoices();
            offers[client.ClientId] = roll;
            ShowOffersRpc(roll, duration, RpcTarget.Single(client.ClientId, RpcTargetUse.Temp));
        }
    }

    /// <summary>Chamado pelo ZombieSpawner quando a próxima ronda vai começar.</summary>
    public void EndSelection()
    {
        if (!IsServer) return;

        // Quem não escolheu recebe um dos perks que lhe foram oferecidos, ao acaso
        foreach (var entry in new List<KeyValuePair<ulong, int[]>>(offers))
            Apply(entry.Key, entry.Value[UnityEngine.Random.Range(0, entry.Value.Length)]);

        offers.Clear();
        CloseMenuRpc();
    }

    private int[] RollChoices()
    {
        var pool = new List<int>();
        for (int i = 0; i < catalog.Length; i++)
            if (catalog[i] != null) pool.Add(i);

        int count = Mathf.Min(choicesPerRound, pool.Count);
        var result = new int[count];
        for (int i = 0; i < count; i++)
        {
            int pick = UnityEngine.Random.Range(0, pool.Count);
            result[i] = pool[pick];
            pool.RemoveAt(pick);
        }
        return result;
    }

    private void Apply(ulong clientId, int catalogIndex)
    {
        if (!NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out var client)) return;
        if (client.PlayerObject == null) return;

        var perks = client.PlayerObject.GetComponent<PlayerPerks>();
        if (perks == null)
        {
            Debug.LogWarning("PerkManager: o jogador não tem o componente PlayerPerks. " +
                             "Adiciona-o ao Player Prefab que o NetworkManager usa.", this);
            return;
        }
        if (catalogIndex < 0 || catalogIndex >= catalog.Length || catalog[catalogIndex] == null) return;

        perks.AddLevel(catalog[catalogIndex].type);
        Debug.Log($"Perk '{catalog[catalogIndex].perkName}' -> nível {perks.GetLevel(catalog[catalogIndex].type)} (jogador {clientId})");
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    public void ChoosePerkRpc(int catalogIndex, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;

        // Só vale se o perk estava mesmo entre os oferecidos e ainda não escolheu
        if (!offers.TryGetValue(sender, out int[] offered)) return;
        if (Array.IndexOf(offered, catalogIndex) < 0) return;

        offers.Remove(sender);
        Apply(sender, catalogIndex);
    }

    // ---------------------------------------------------------------- Clientes
    [Rpc(SendTo.SpecifiedInParams)]
    private void ShowOffersRpc(int[] catalogIndices, float duration, RpcParams rpcParams = default)
    {
        OffersReceived?.Invoke(catalogIndices, duration);
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void CloseMenuRpc()
    {
        SelectionClosed?.Invoke();
    }
}
