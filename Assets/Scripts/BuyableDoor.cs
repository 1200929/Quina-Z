using System;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using Unity.Netcode;

public class BuyableDoor : NetworkBehaviour
{
    [Header("Door Settings")]
    public int cost = 750;
    public string doorName = "Door";

    [Header("Chave")]
    [Tooltip("Se estiver ligado, a porta só pode ser comprada depois de alguém da equipa apanhar a chave.")]
    public bool requiresKey = false;

    [Header("References")]
    public Animator animator;
    public Collider blocker;
    public NavMeshObstacle navObstacle;

    private NetworkVariable<bool> isOpen = new NetworkVariable<bool>(false);

    public bool IsOpen => isOpen.Value;

    //Só no servidor: avisa quem abriu a porta (para ChurchPropGenerator).
    public event Action<ulong> OpenedByServer;

    private bool isLocalPlayerNearby;
    private LocalPlayerHUD localHUD;
    private bool promptShowedKey; // o aviso que está no ecrã já é o "com chave"?

    /// <summary>True se a porta não precisa de chave, ou se a equipa já a tem.</summary>
    private bool HasRequiredKey => !requiresKey || KeyPickup.TeamHasKey;

    public override void OnNetworkSpawn()
    {
        isOpen.OnValueChanged += OnOpenChanged;
        if (isOpen.Value) ApplyOpen(instant: true); // someone joined after it was opened
    }

    public override void OnNetworkDespawn()
    {
        isOpen.OnValueChanged -= OnOpenChanged;
    }

    private void OnOpenChanged(bool oldValue, bool newValue)
    {
        if (newValue) ApplyOpen(instant: false);
    }

    private void ApplyOpen(bool instant)
    {
        if (instant) animator.Play("DoorsOpen", 0, 1f); // jump straight to the end of the animation
        else animator.SetTrigger("Open");

        if (blocker != null) blocker.enabled = false;
        if (navObstacle != null) navObstacle.enabled = false;

        if (isLocalPlayerNearby && localHUD != null) localHUD.HidePrompt();
        isLocalPlayerNearby = false;
    }

    // ---------------------------------------------------------------- Aviso no ecrã
    private void ShowPrompt()
    {
        if (localHUD == null) return;

        promptShowedKey = HasRequiredKey;
        if (promptShowedKey)
            localHUD.ShowPrompt($"Press [F] to open {doorName} [{cost}]");
        else
            localHUD.ShowPrompt($"{doorName} is locked. Find the Key");
    }

    private void OnTriggerEnter(Collider other)
    {
        if (isOpen.Value) return;
        var weaponManager = other.GetComponentInParent<WeaponManager>();
        if (weaponManager != null && weaponManager.IsOwner)
        {
            isLocalPlayerNearby = true;
            localHUD = FindAnyObjectByType<LocalPlayerHUD>();
            ShowPrompt();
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
        if (!isLocalPlayerNearby || isOpen.Value) return;

        // Alguém apanhou a chave enquanto estás à porta: o aviso muda logo
        if (promptShowedKey != HasRequiredKey) ShowPrompt();

        var kb = Keyboard.current;
        if (kb != null && kb.fKey.wasPressedThisFrame && HasRequiredKey)
            RequestOpenServerRpc(NetworkManager.Singleton.LocalClientId);
    }

    [Rpc(SendTo.Server)]
    private void RequestOpenServerRpc(ulong clientId)
    {
        if (isOpen.Value) return;          // two players pressed at the same time
        if (!HasRequiredKey) return;       // o servidor confirma: sem chave não abre

        if (NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out NetworkClient client))
        {
            var points = client.PlayerObject.GetComponent<PlayerPoints>();
            if (points != null && points.TrySpendPoints(cost))
            {
                isOpen.Value = true;               // syncs to everyone → OnOpenChanged runs on all
                OpenedByServer?.Invoke(clientId);  // ex: a igreja gera os props para este jogador
            }
        }
    }
}