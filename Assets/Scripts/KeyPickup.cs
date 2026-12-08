using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;


public class KeyPickup : NetworkBehaviour
{
    [Tooltip("Nome mostrado no aviso.")]
    public string keyName = "Key";
    [Tooltip("O modelo da chave. É destruído quando alguém a apanha.")]
    public GameObject model;
    [Tooltip("Distância máxima para apanhar.")]
    public float maxPickupDistance = 4f;

    private static readonly List<KeyPickup> all = new List<KeyPickup>();

    //True quando alguém da equipa já apanhou a chave.
    public static bool TeamHasKey
    {
        get
        {
            foreach (KeyPickup key in all)
                if (key != null && key.pickedUp.Value) return true;
            return false;
        }
    }

    private readonly NetworkVariable<bool> pickedUp = new NetworkVariable<bool>(false);

    private bool isLocalPlayerNearby;
    private LocalPlayerHUD localHUD;
    private Collider trigger;

    private void Awake()
    {
        trigger = GetComponent<Collider>();
    }

    public override void OnNetworkSpawn()
    {
        all.Add(this);
        pickedUp.OnValueChanged += OnPickedUpChanged;
        if (pickedUp.Value) RemoveKey(); // entrou depois de a chave ser apanhada
    }

    public override void OnNetworkDespawn()
    {
        all.Remove(this);
        pickedUp.OnValueChanged -= OnPickedUpChanged;
    }

    private void OnPickedUpChanged(bool oldValue, bool newValue)
    {
        if (newValue) RemoveKey();
    }

    // Corre em todos os jogadres  
    private void RemoveKey()
    {
        if (model != null) Destroy(model);
        if (trigger != null) trigger.enabled = false; // com o trigger desligado o OnTriggerExit não chega
        if (isLocalPlayerNearby && localHUD != null) localHUD.HidePrompt();
        isLocalPlayerNearby = false;
    }

    // ---------------------------------------------------------------- Aviso "Press F"
    private void OnTriggerEnter(Collider other)
    {
        if (pickedUp.Value) return;
        var weaponManager = other.GetComponentInParent<WeaponManager>();
        if (weaponManager != null && weaponManager.IsOwner)
        {
            isLocalPlayerNearby = true;
            localHUD = FindAnyObjectByType<LocalPlayerHUD>();
            if (localHUD != null) localHUD.ShowPrompt($"Pressione [F] para apanhar {keyName}");
        }
    }

    private void OnTriggerExit(Collider other)
    {
        var weaponManager = other.GetComponentInParent<WeaponManager>();
        if (weaponManager != null && weaponManager.IsOwner)
        {
            isLocalPlayerNearby = false;
            if (localHUD != null) { localHUD.HidePrompt(); localHUD = null; }
        }
    }

    private void Update()
    {
        if (!isLocalPlayerNearby || pickedUp.Value) return;

        var kb = Keyboard.current;
        if (kb != null && !ChatBox.IsTyping && kb.fKey.wasPressedThisFrame)
            PickUpRpc();
    }

    // ---------------------------------------------------------------- Servidor
    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void PickUpRpc(RpcParams rpcParams = default)
    {
        if (pickedUp.Value) return; // dois jogadores ao mesmo tempo

        ulong sender = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client)) return;
        if (client.PlayerObject == null) return;

        var health = client.PlayerObject.GetComponent<PlayerHealth>();
        if (health != null && health.IsDowned) return;

        if (Vector3.Distance(client.PlayerObject.transform.position, transform.position) > maxPickupDistance) return;

        pickedUp.Value = true; // sincroniza para todos 
    }
}