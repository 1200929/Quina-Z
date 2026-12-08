using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;


public class QuestItemPickup : NetworkBehaviour
{
    [Tooltip("Identificador usado por outros scripts (ex: MetalBar).")]
    public string itemId = "MetalBar";
    public string displayName = "Metal Bar";
    [Tooltip("Modelo (filho). Vazio = primeiro filho.")]
    public GameObject model;
    public float maxPickupDistance = 4f;

    private static readonly List<QuestItemPickup> all = new List<QuestItemPickup>();

    private readonly NetworkVariable<bool> pickedUp = new NetworkVariable<bool>(false);
    private readonly NetworkVariable<bool> consumed = new NetworkVariable<bool>(false);

    /// <summary>A equipa tem este item (apanhado e ainda não gasto)?</summary>
    public static bool TeamHas(string id)
    {
        foreach (var p in all)
            if (p != null && p.itemId == id && p.pickedUp.Value && !p.consumed.Value) return true;
        return false;
    }

    /// <summary>Só no servidor: gasta o item (ex: a forja usa a barra). Devolve false se a equipa não o tinha.</summary>
    public static bool ConsumeServer(string id)
    {
        foreach (var p in all)
        {
            if (p == null || !p.IsServer || p.itemId != id || !p.pickedUp.Value || p.consumed.Value) continue;
            p.consumed.Value = true;
            return true;
        }
        return false;
    }

    private Collider trigger;
    private Transform localPlayer;
    private bool promptShown;
    private LocalPlayerHUD localHUD;

    private void Awake()
    {
        if (model == null && transform.childCount > 0) model = transform.GetChild(0).gameObject;
        trigger = GetComponent<Collider>();
    }

    public override void OnNetworkSpawn()
    {
        all.Add(this);
        pickedUp.OnValueChanged += OnPickedUpChanged;
        Apply();
    }

    public override void OnNetworkDespawn()
    {
        all.Remove(this);
        pickedUp.OnValueChanged -= OnPickedUpChanged;
    }

    private void OnPickedUpChanged(bool oldValue, bool newValue) => Apply();

    private void Apply()
    {
        bool available = !pickedUp.Value;
        if (model != null) model.SetActive(available);
        if (trigger != null) trigger.enabled = available;
        if (!available) HidePrompt();
    }

    private void Update()
    {
        if (localPlayer == null || pickedUp.Value) return;

        // Se o jogador foi teleportado (ex: a igreja fechou), o OnTriggerExit pode não chegar
        if (Vector3.Distance(localPlayer.position, transform.position) > maxPickupDistance + 1.5f)
        {
            localPlayer = null;
            HidePrompt();
            return;
        }

        if (!promptShown)
        {
            if (localHUD == null) localHUD = FindAnyObjectByType<LocalPlayerHUD>();
            if (localHUD != null) { localHUD.ShowPrompt($"Pressione [F] para apanhar {displayName}"); promptShown = true; }
        }

        var kb = Keyboard.current;
        if (kb != null && !ChatBox.IsTyping && kb.fKey.wasPressedThisFrame) PickUpRpc();
    }

    private void HidePrompt()
    {
        if (promptShown && localHUD != null) localHUD.HidePrompt();
        promptShown = false;
    }

    private void OnTriggerEnter(Collider other)
    {
        var wm = other.GetComponentInParent<WeaponManager>();
        if (wm != null && wm.IsOwner) localPlayer = wm.transform;
    }

    private void OnTriggerExit(Collider other)
    {
        var wm = other.GetComponentInParent<WeaponManager>();
        if (wm != null && wm.IsOwner) { localPlayer = null; HidePrompt(); }
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void PickUpRpc(RpcParams rpcParams = default)
    {
        if (pickedUp.Value) return;

        ulong sender = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client) || client.PlayerObject == null) return;

        var health = client.PlayerObject.GetComponent<PlayerHealth>();
        if (health != null && health.IsDowned) return;
        if (Vector3.Distance(client.PlayerObject.transform.position, transform.position) > maxPickupDistance) return;

        pickedUp.Value = true; // todos os PCs ficam a saber
        Debug.Log($"[Quest] {displayName} apanhado.", this);
    }
}