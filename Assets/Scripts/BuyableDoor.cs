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

    /// <summary>Só no servidor: avisa quem abriu a porta (ex: ChurchPropGenerator).</summary>
    public event Action<ulong> OpenedByServer;

    private bool localInTrigger;       // o jogador local está no trigger da porta (aberta ou fechada)
    private Transform localPlayer;
    private Collider interactTrigger;  // o trigger desta porta, para confirmar que ainda estás perto
    private LocalPlayerHUD localHUD;
    private bool promptShowing;
    private bool promptShowedKey;      // o aviso que está no ecrã já é o "com chave"?

    /// <summary>True se a porta não precisa de chave, ou se a equipa já a tem.</summary>
    private bool HasRequiredKey => !requiresKey || KeyPickup.TeamHasKey;

    private void Awake()
    {
        foreach (Collider c in GetComponentsInChildren<Collider>(true))
            if (c.isTrigger) { interactTrigger = c; break; }
    }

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
        else ApplyClose();
    }

    private void ApplyOpen(bool instant)
    {
        if (animator != null)
        {
            if (instant) animator.Play("DoorsOpen", 0, 1f); // jump straight to the end of the animation
            else animator.SetTrigger("Open");
        }

        if (blocker != null) blocker.enabled = false;
        if (navObstacle != null) navObstacle.enabled = false;

        HidePrompt();
    }

    private void ApplyClose()
    {
        if (animator != null)
        {
            if (HasParameter(animator, "Close"))
            {
                animator.ResetTrigger("Open");
                animator.SetTrigger("Close");
            }
            else animator.Play("DefaultLocked", 0, 0f); // sem animação de fechar: fecha de repente
        }

        if (blocker != null) blocker.enabled = true;
        if (navObstacle != null) navObstacle.enabled = true;

        if (localInTrigger) ShowPrompt(); // quem está à porta pode voltar a comprar
    }

    /// <summary>Só no servidor: fecha a porta outra vez (volta a poder ser comprada).</summary>
    public void CloseServer()
    {
        if (!IsServer || !isOpen.Value) return;
        isOpen.Value = false; // syncs to everyone → ApplyClose runs on all
    }

    private static bool HasParameter(Animator a, string parameterName)
    {
        foreach (AnimatorControllerParameter p in a.parameters)
            if (p.name == parameterName) return true;
        return false;
    }

    // ---------------------------------------------------------------- Aviso no ecrã
    private void ShowPrompt()
    {
        if (localHUD == null) localHUD = FindAnyObjectByType<LocalPlayerHUD>();
        if (localHUD == null) return;

        promptShowedKey = HasRequiredKey;
        if (promptShowedKey)
            localHUD.ShowPrompt($"Pressione [F] para abrir {doorName} [{cost}]");
        else
            localHUD.ShowPrompt($"{doorName} está trancada. Encontre a Chave para abrir.");
        promptShowing = true;
    }

    private void HidePrompt()
    {
        if (promptShowing && localHUD != null) localHUD.HidePrompt();
        promptShowing = false;
    }

    private void OnTriggerEnter(Collider other)
    {
        var weaponManager = other.GetComponentInParent<WeaponManager>();
        if (weaponManager == null || !weaponManager.IsOwner) return;

        localInTrigger = true;
        localPlayer = weaponManager.transform;
        if (!isOpen.Value) ShowPrompt();
    }

    private void OnTriggerExit(Collider other)
    {
        var weaponManager = other.GetComponentInParent<WeaponManager>();
        if (weaponManager != null && weaponManager.IsOwner) LeaveTrigger();
    }

    private void LeaveTrigger()
    {
        localInTrigger = false;
        localPlayer = null;
        HidePrompt();
    }

    /// <summary>Se o jogador for teleportado, o OnTriggerExit pode não chegar: confirma pela distância.</summary>
    private bool StillNear(Vector3 position)
    {
        if (interactTrigger == null) return true;
        Vector3 closest = interactTrigger.ClosestPoint(position);
        return (closest - position).sqrMagnitude < 1.5f * 1.5f;
    }

    private void Update()
    {
        if (!localInTrigger) return;

        if (localPlayer == null || !StillNear(localPlayer.position))
        {
            LeaveTrigger();
            return;
        }

        if (isOpen.Value) return;

        // Alguém apanhou a chave enquanto estás à porta: o aviso muda logo
        if (!promptShowing || promptShowedKey != HasRequiredKey) ShowPrompt();

        var kb = Keyboard.current;
        if (kb != null && !ChatBox.IsTyping && kb.fKey.wasPressedThisFrame && HasRequiredKey)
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