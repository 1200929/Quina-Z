using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Forja: com a barra de metal, F → som do ferro a queimar → som do martelo → a lâmina sai da mesa.
/// </summary>
public class ForgeStation : NetworkBehaviour
{
    [Header("Requisito")]
    [Tooltip("Item Id do QuestItemPickup que é gasto (a barra).")]
    public string requiredItemId = "MetalBar";

    [Header("Resultado")]
    [Tooltip("A lâmina (SwordPartPickup com Start Hidden ligado).")]
    public SwordPartPickup blade;

    [Header("Sons")]
    public AudioClip burnSound;
    public AudioClip hammerSound;
    [Range(0f, 1f)] public float volume = 1f;
    [Tooltip("Segundos de ferro a queimar antes do martelo. 0 = duração do som.")]
    public float burnDuration = 0f;
    [Tooltip("Segundos de martelo antes de a lâmina aparecer. 0 = duração do som.")]
    public float hammerDuration = 0f;

    [Header("Avisos")]
    public string forgePrompt = "Pressione [F] para forjar a lâmina";
    public string missingPrompt = "Precisa de uma Barra de Ferro";
    public float maxUseDistance = 4f;

    private const byte Idle = 0, Forging = 1, Done = 2;
    private readonly NetworkVariable<byte> state = new NetworkVariable<byte>(Idle);

    private AudioSource source;
    private Transform localPlayer;
    private LocalPlayerHUD localHUD;
    private string shownPrompt; // null = nada no ecrã

    private void Awake()
    {
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;   // 3D: ouve-se perto da forja
        source.minDistance = 3f;
        source.maxDistance = 40f;
    }

    // ---------------------------------------------------------------- Aviso + tecla (cada PC)
    private void Update()
    {
        string wanted = null;

        if (localPlayer != null)
        {
            if (Vector3.Distance(localPlayer.position, transform.position) > maxUseDistance + 1.5f)
                localPlayer = null; // teleportado: o OnTriggerExit pode não chegar
            else if (state.Value == Idle)
                wanted = QuestItemPickup.TeamHas(requiredItemId) ? forgePrompt : missingPrompt;
        }

        if (wanted != shownPrompt)
        {
            if (localHUD == null) localHUD = FindAnyObjectByType<LocalPlayerHUD>();
            if (localHUD != null)
            {
                if (wanted == null) localHUD.HidePrompt();
                else localHUD.ShowPrompt(wanted);
            }
            shownPrompt = wanted;
        }

        var kb = Keyboard.current;
        if (wanted == forgePrompt && kb != null && !ChatBox.IsTyping && kb.fKey.wasPressedThisFrame) ForgeRpc();
    }

    private void OnTriggerEnter(Collider other)
    {
        var wm = other.GetComponentInParent<WeaponManager>();
        if (wm != null && wm.IsOwner) localPlayer = wm.transform;
    }

    private void OnTriggerExit(Collider other)
    {
        var wm = other.GetComponentInParent<WeaponManager>();
        if (wm != null && wm.IsOwner) localPlayer = null;
    }

    // ---------------------------------------------------------------- Servidor
    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void ForgeRpc(RpcParams rpcParams = default)
    {
        if (state.Value != Idle) return;

        ulong sender = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client) || client.PlayerObject == null) return;

        var health = client.PlayerObject.GetComponent<PlayerHealth>();
        if (health != null && health.IsDowned) return;
        if (Vector3.Distance(client.PlayerObject.transform.position, transform.position) > maxUseDistance) return;

        if (!QuestItemPickup.ConsumeServer(requiredItemId)) return; // sem barra

        state.Value = Forging;
        StartCoroutine(ForgeRoutine());
    }

    private IEnumerator ForgeRoutine()
    {
        PlaySoundRpc(0);
        yield return new WaitForSeconds(burnDuration > 0f ? burnDuration : (burnSound != null ? burnSound.length : 2f));

        PlaySoundRpc(1);
        yield return new WaitForSeconds(hammerDuration > 0f ? hammerDuration : (hammerSound != null ? hammerSound.length : 2f));

        state.Value = Done;
        if (blade != null) blade.LaunchServer();
        else Debug.LogWarning("[Forge] Falta ligar a lâmina (campo Blade).", this);
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void PlaySoundRpc(int which)
    {
        AudioClip clip = which == 0 ? burnSound : hammerSound;
        if (clip != null) source.PlayOneShot(clip, volume);
    }
}