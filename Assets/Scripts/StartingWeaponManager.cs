using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Lets every player pick their starting weapon. Weapons are grouped in TIERS (e.g. Common, Rare, Legendary),
/// each tier has a chance, and each card on the menu is rolled as: pick a tier by its chance, then a weapon from it.
/// Put it on an empty object in the game scene with a NetworkObject (placed in the scene, not a prefab),
/// like the PerkManager, and fill in the tiers.
///
/// Server: when a player joins, waits until their player and starting weapons exist, rolls the offered weapons,
/// sends them to that player only, and when the choice comes back checks it was really offered and gives the weapon.
/// The weapon replaces whatever is in the chosen slot (the default starting weapon of that slot).
/// </summary>
public class StartingWeaponManager : NetworkBehaviour
{
    public static StartingWeaponManager Instance { get; private set; }

    [Serializable]
    public class Entry
    {
        [Tooltip("The Weapon prefab given to the player (same as the wall buys).")]
        public Weapon weapon;
        [TextArea(1, 3)]
        [Tooltip("Optional line shown on the card.")]
        public string description;
        [Tooltip("Chance of this weapon relative to the others in the SAME tier (1 everywhere = all equally likely).")]
        [Min(0f)] public float weight = 1f;
    }

    [Serializable]
    public class Tier
    {
        public string name = "Tier";
        [Tooltip("Chance of this tier, in percent. They don't have to add up to 100, they are scaled to it.")]
        [Min(0f)] public float chance = 50f;
        [Tooltip("Filled in automatically: the real chance of this tier after scaling.")]
        public string effectiveChance;
        public Entry[] weapons;
    }

    [Header("Weapons")]
    public Tier[] tiers;
    [Tooltip("How many weapons each player is offered. 0 = all of them (chances are ignored).")]
    [Min(0)] public int choicesShown = 3;
    [Tooltip("Inventory slot the chosen weapon goes into (0 = the first slot).")]
    [Range(0, 2)] public int slot = 0;
    [Tooltip("Seconds after the player appears before the menu opens.")]
    public float showDelay = 1f;
    [Tooltip("Writes each step to the Console, to find out why the menu does not open.")]
    public bool debugLogs = true;

    /// <summary>Indices (see GetEntry) of the weapons offered to the local player.</summary>
    public static event Action<int[]> OffersReceived;

    // Every weapon of every tier in one list: this number is what travels over the network.
    // Built the same way on every machine from the same inspector data.
    private readonly List<Entry> flat = new List<Entry>();
    private readonly List<int> flatTier = new List<int>();

    // clientId -> indices offered to that player (server only)
    private readonly Dictionary<ulong, int[]> offers = new Dictionary<ulong, int[]>();
    private readonly HashSet<ulong> handled = new HashSet<ulong>();

    private void Awake()
    {
        Instance = this;
        BuildFlatList();
    }

    private void OnDestroy() { if (Instance == this) Instance = null; }

    private void BuildFlatList()
    {
        flat.Clear();
        flatTier.Clear();
        if (tiers == null) return;

        for (int t = 0; t < tiers.Length; t++)
        {
            if (tiers[t] == null || tiers[t].weapons == null) continue;
            foreach (Entry entry in tiers[t].weapons)
            {
                if (entry == null) continue;
                flat.Add(entry);
                flatTier.Add(t);
            }
        }
    }

    /// <summary>The entry behind an index received from the server (null if invalid).</summary>
    public Entry GetEntry(int index) => index >= 0 && index < flat.Count ? flat[index] : null;

    public override void OnNetworkSpawn()
    {
        // Each player asks for their own offer once their player exists. The menu then never opens before that
        // player's machine is ready to receive it (a push from the server right at join can arrive too early and get lost).
        if (IsClient) StartCoroutine(RequestWhenReady());
    }

    private IEnumerator RequestWhenReady()
    {
        float waited = 0f;
        while (NetworkManager != null && (NetworkManager.LocalClient == null || NetworkManager.LocalClient.PlayerObject == null))
        {
            waited += Time.deltaTime;
            if (waited > 30f)
            {
                Debug.LogWarning($"{name}: the local player object never appeared, so no weapon menu was requested.", this);
                yield break;
            }
            yield return null;
        }

        Log("local player ready, asking the server for the weapon offer");
        RequestOfferRpc();
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void RequestOfferRpc(RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        Log($"offer requested by client {sender}");
        if (handled.Add(sender)) Offer(sender);
    }

    private void Log(string message)
    {
        if (debugLogs) Debug.Log($"[StartingWeapon] {message}", this);
    }

    // ---------------------------------------------------------------- Server
    /// <summary>Opens the menu for this player (again). Server only, e.g. for a restart.</summary>
    public void Offer(ulong clientId)
    {
        if (IsServer) StartCoroutine(OfferRoutine(clientId));
    }

    public void OfferToAll()
    {
        if (!IsServer) return;
        foreach (NetworkClient client in NetworkManager.ConnectedClientsList) Offer(client.ClientId);
    }

    private IEnumerator OfferRoutine(ulong clientId)
    {
        // Wait for the player object
        float waited = 0f;
        NetworkClient client;
        while (true)
        {
            if (!NetworkManager.ConnectedClients.TryGetValue(clientId, out client)) yield break;
            if (client.PlayerObject != null) break;

            waited += Time.deltaTime;
            if (waited > 15f) yield break;
            yield return null;
        }

        yield return new WaitForSeconds(showDelay);

        // Wait until the default starting weapon exists, so the chosen one replaces it (and not the other way round)
        if (!NetworkManager.ConnectedClients.TryGetValue(clientId, out client) || client.PlayerObject == null) yield break;
        WeaponManager weaponManager = client.PlayerObject.GetComponent<WeaponManager>();
        waited = 0f;
        while (weaponManager != null && weaponManager.GetWeapon(slot) == null && waited < 5f)
        {
            waited += Time.deltaTime;
            yield return null;
        }

        int[] roll = RollChoices();
        if (roll.Length == 0)
        {
            Debug.LogWarning($"{name}: nothing to offer. Add weapons to a tier with a chance above 0.", this);
            yield break;
        }

        offers[clientId] = roll;
        Log($"offering {roll.Length} weapons to client {clientId}");
        ShowOffersRpc(roll, RpcTarget.Single(clientId, RpcTargetUse.Temp));
    }

    private bool Usable(int flatIndex)
    {
        Entry entry = flat[flatIndex];
        return entry.weapon != null && entry.weight > 0f;
    }

    /// <summary>One weapon per card: a tier by its chance, then a weapon of that tier. No weapon appears twice.</summary>
    private int[] RollChoices()
    {
        // The weapons still available in each tier
        var available = new List<int>[tiers != null ? tiers.Length : 0];
        for (int t = 0; t < available.Length; t++) available[t] = new List<int>();

        int total = 0;
        for (int i = 0; i < flat.Count; i++)
        {
            int t = flatTier[i];
            if (tiers[t].chance <= 0f || !Usable(i)) continue;
            available[t].Add(i);
            total++;
        }

        int count = choicesShown <= 0 ? total : Mathf.Min(choicesShown, total);
        var result = new List<int>();

        if (choicesShown <= 0)
        {
            foreach (List<int> list in available) result.AddRange(list);
            return result.ToArray();
        }

        for (int n = 0; n < count; n++)
        {
            int tier = PickTier(available);
            if (tier < 0) break;

            int pick = PickWeapon(available[tier]);
            result.Add(available[tier][pick]);
            available[tier].RemoveAt(pick); // a tier that runs out simply stops being picked
        }
        return result.ToArray();
    }

    private int PickTier(List<int>[] available)
    {
        float sum = 0f;
        for (int t = 0; t < available.Length; t++)
            if (available[t].Count > 0) sum += tiers[t].chance;
        if (sum <= 0f) return -1;

        float roll = UnityEngine.Random.value * sum;
        int last = -1;
        for (int t = 0; t < available.Length; t++)
        {
            if (available[t].Count == 0) continue;
            last = t;
            roll -= tiers[t].chance;
            if (roll <= 0f) return t;
        }
        return last;
    }

    private int PickWeapon(List<int> candidates)
    {
        float sum = 0f;
        foreach (int i in candidates) sum += flat[i].weight;

        float roll = UnityEngine.Random.value * sum;
        for (int k = 0; k < candidates.Count; k++)
        {
            roll -= flat[candidates[k]].weight;
            if (roll <= 0f) return k;
        }
        return candidates.Count - 1;
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    public void ChooseRpc(int index, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;

        // Only counts if that weapon was really offered to this player, and only once
        if (!offers.TryGetValue(sender, out int[] offered)) return;
        if (Array.IndexOf(offered, index) < 0) return;

        Entry entry = GetEntry(index);
        if (entry == null || entry.weapon == null) return;

        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client) || client.PlayerObject == null)
            return;

        var weaponManager = client.PlayerObject.GetComponent<WeaponManager>();
        if (weaponManager == null) return;

        offers.Remove(sender);
        weaponManager.GiveWeapon(entry.weapon, slot);
    }

    // ---------------------------------------------------------------- Client
    [Rpc(SendTo.SpecifiedInParams)]
    private void ShowOffersRpc(int[] weaponIndices, RpcParams rpcParams = default)
    {
        Log($"received {weaponIndices.Length} offers");
        if (OffersReceived == null)
            Debug.LogWarning($"{name}: offers arrived but nothing is listening. Is StartingWeaponMenu on an active object in the scene (the Canvas)?", this);
        OffersReceived?.Invoke(weaponIndices);
    }

    // ---------------------------------------------------------------- Editor
#if UNITY_EDITOR
    private void OnValidate()
    {
        if (tiers == null) return;

        // Only tiers that can actually give a weapon take part in the chances
        float sum = 0f;
        foreach (Tier tier in tiers)
            if (tier != null && tier.chance > 0f && HasUsableWeapon(tier)) sum += tier.chance;

        foreach (Tier tier in tiers)
        {
            if (tier == null) continue;
            tier.effectiveChance = sum > 0f && tier.chance > 0f && HasUsableWeapon(tier)
                ? $"{tier.chance / sum * 100f:0.#}%"
                : (HasUsableWeapon(tier) ? "0% (chance is 0)" : "0% (no weapons)");
        }
    }

    private static bool HasUsableWeapon(Tier tier)
    {
        if (tier.weapons == null) return false;
        foreach (Entry entry in tier.weapons)
            if (entry != null && entry.weapon != null && entry.weight > 0f) return true;
        return false;
    }
#endif
}