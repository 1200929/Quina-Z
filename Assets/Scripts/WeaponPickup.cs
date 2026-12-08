using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Arma para apanhar com F (ex: granada sagrada dentro da talha). Pode começar escondida e ser revelada.
/// Se o jogador já tiver esta arma, recebe munição em vez de outra cópia.
/// </summary>
public class WeaponPickup : NetworkBehaviour
{
    [Tooltip("Prefab da arma (ex: holygrenade.prefab).")]
    public Weapon weaponPrefab;
    public string displayName = "Holy Hand Grenade";
    [Tooltip("Modelo (filho). Vazio = primeiro filho.")]
    public GameObject model;
    public bool startHidden = true;
    public float maxPickupDistance = 3f;
    [Tooltip("Munição dada se o jogador já tiver esta arma.")]
    public int ammoIfOwned = 1;

    [Header("À espera de ser apanhada")]
    public float idleSpinSpeed = 60f;
    public float idleBob = 0.08f;

    private const byte Hidden = 0, Available = 1, Taken = 2;
    private readonly NetworkVariable<byte> state = new NetworkVariable<byte>(Hidden);

    private Vector3 restPosition;
    private Collider trigger;
    private Transform localPlayer;
    private LocalPlayerHUD localHUD;
    private bool promptShown;

    private void Awake()
    {
        if (model == null && transform.childCount > 0) model = transform.GetChild(0).gameObject;
        trigger = GetComponent<Collider>();
        restPosition = transform.position;
    }

    public override void OnNetworkSpawn()
    {
        state.OnValueChanged += OnStateChanged;
        if (IsServer && state.Value == Hidden && !startHidden) state.Value = Available;
        Apply();
    }

    public override void OnNetworkDespawn()
    {
        state.OnValueChanged -= OnStateChanged;
    }

    private void OnStateChanged(byte oldValue, byte newValue) => Apply();

    private void Apply()
    {
        bool visible = state.Value == Available;
        if (model != null) model.SetActive(visible);
        if (trigger != null) trigger.enabled = visible;
        if (!visible) HidePrompt();
    }

    /// <summary>Só no servidor: mostra a arma (ex: a talha partiu).</summary>
    public void RevealServer()
    {
        if (IsServer && state.Value == Hidden) state.Value = Available;
    }

    // ---------------------------------------------------------------- Animação + aviso (todos os PCs)
    private void Update()
    {
        if (!IsSpawned || state.Value != Available) return;

        transform.position = restPosition + Vector3.up * (Mathf.Sin(Time.time * 2f) * idleBob);
        transform.rotation = Quaternion.Euler(0f, Time.time * idleSpinSpeed, 0f);

        if (localPlayer != null && Vector3.Distance(localPlayer.position, transform.position) > maxPickupDistance + 1.5f)
            localPlayer = null; // teleportado: o OnTriggerExit pode não chegar

        bool show = localPlayer != null;
        if (show && !promptShown)
        {
            if (localHUD == null) localHUD = FindAnyObjectByType<LocalPlayerHUD>();
            if (localHUD != null) { localHUD.ShowPrompt($"Pressione [F] para apanhar {displayName}"); promptShown = true; }
        }
        else if (!show && promptShown) HidePrompt();

        var kb = Keyboard.current;
        if (show && kb != null && !ChatBox.IsTyping && kb.fKey.wasPressedThisFrame) PickUpRpc();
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

    // ---------------------------------------------------------------- Servidor
    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void PickUpRpc(RpcParams rpcParams = default)
    {
        if (state.Value != Available || weaponPrefab == null) return;

        ulong sender = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client) || client.PlayerObject == null) return;

        var health = client.PlayerObject.GetComponent<PlayerHealth>();
        if (health != null && health.IsDowned) return;
        if (Vector3.Distance(client.PlayerObject.transform.position, transform.position) > maxPickupDistance) return;

        var wm = client.PlayerObject.GetComponent<WeaponManager>();
        if (wm == null) return;

        // Já tem esta arma? → munição (a munição vive no PC do jogador, por isso é ele que a soma)
        for (int i = 0; i < 3; i++)
        {
            Weapon w = wm.GetWeapon(i);
            if (w != null && w.BaseData == weaponPrefab.BaseData)
            {
                GiveAmmoRpc(i, ammoIfOwned, RpcTarget.Single(sender, RpcTargetUse.Temp));
                state.Value = Taken;
                return;
            }
        }

        // Senão: primeiro slot vazio; se estiverem todos cheios, troca a arma que tem na mão
        int slot = -1;
        for (int i = 0; i < 3; i++)
            if (wm.GetWeapon(i) == null) { slot = i; break; }
        if (slot < 0) slot = wm.ActiveSlot;

        wm.GiveWeapon(weaponPrefab, slot);
        wm.activeSlotIndex.Value = slot;
        state.Value = Taken;
    }

    [Rpc(SendTo.SpecifiedInParams)]
    private void GiveAmmoRpc(int slot, int amount, RpcParams rpcParams)
    {
        var nm = NetworkManager.Singleton;
        var player = nm != null && nm.LocalClient != null ? nm.LocalClient.PlayerObject : null;
        if (player == null) return;

        var wm = player.GetComponent<WeaponManager>();
        Weapon w = wm != null ? wm.GetWeapon(slot) : null;
        if (w != null) w.AddAmmo(amount);
    }
}