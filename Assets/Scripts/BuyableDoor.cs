using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using Unity.Netcode;

public class BuyableDoor : NetworkBehaviour
{
    [Header("Door Settings")]
    public int cost = 750;
    public string doorName = "Door";

    [Header("References")]
    public Animator animator;        
    public Collider blocker;        
    public NavMeshObstacle navObstacle;

    private NetworkVariable<bool> isOpen = new NetworkVariable<bool>(false);

    public bool IsOpen => isOpen.Value;

    private bool isLocalPlayerNearby;
    private LocalPlayerHUD localHUD;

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

    private void OnTriggerEnter(Collider other)
    {
        if (isOpen.Value) return;
        var weaponManager = other.GetComponentInParent<WeaponManager>();
        if (weaponManager != null && weaponManager.IsOwner)
        {
            isLocalPlayerNearby = true;
            localHUD = FindAnyObjectByType<LocalPlayerHUD>();
            if (localHUD != null) localHUD.ShowPrompt($"Press [F] to open {doorName} [{cost}]");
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

        var kb = Keyboard.current;
        if (kb != null && kb.fKey.wasPressedThisFrame)
            RequestOpenServerRpc(NetworkManager.Singleton.LocalClientId);
    }

    [Rpc(SendTo.Server)]
    private void RequestOpenServerRpc(ulong clientId)
    {
        if (isOpen.Value) return; // two players pressed at the same time

        if (NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out NetworkClient client))
        {
            var points = client.PlayerObject.GetComponent<PlayerPoints>();
            if (points != null && points.TrySpendPoints(cost))
                isOpen.Value = true; // syncs to everyone → OnOpenChanged runs on all
        }
    }
}