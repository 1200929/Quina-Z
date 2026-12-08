using Unity.Netcode;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.InputSystem;

/// <summary>
/// Poço de água: o jogador paga pontos com [F], toca um som, espera uns segundos e sai uma arma à sorte da lista.
/// Depois o jogador que pagou carrega em [F] outra vez para trocar a arma que tem na mão pelo prémio.
/// O modelo é estático: este script só trata do som, da espera e do prémio.
/// Põe-no na raiz do objeto do poço, que tem de ter um NetworkObject (colocado na cena).
///
/// Multijogador: o servidor decide tudo (pagamento, arma, tempo); os clientes só tocam os sons e mostram os textos.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public class WaterWell : NetworkBehaviour
{
    [System.Serializable]
    public class Entry
    {
        [Tooltip("O prefab da arma.")]
        public Weapon weapon;
        [Tooltip("Probabilidade desta arma relativa às outras (1 em todas = todas iguais; 3 = três vezes mais provável que uma com 1).")]
        [Min(0f)] public float weight = 1f;
        [Tooltip("Preenchido automaticamente: a probabilidade real desta arma.")]
        public string chance;
    }

    [Header("Armas (arrasta os prefabs das armas explosivas para aqui)")]
    public Entry[] weapons;

    [Header("Custo e tempo")]
    [Tooltip("Pontos que custa usar o poço.")]
    public int cost = 950;
    [Tooltip("Segundos entre pagar e o prémio ficar pronto.")]
    public float waitTime = 4f;
    [Tooltip("Segundos até o prémio desaparecer se o jogador não o trocar. 0 = nunca desaparece.")]
    public float prizeTimeout = 20f;

    [Header("Interação")]
    [Tooltip("De onde se mede a distância ao jogador. Se vazio, usa a posição deste objeto.")]
    public Transform interactPoint;
    [Tooltip("Distância máxima (em metros) a que o jogador pode interagir com o poço.")]
    public float interactRadius = 3f;

    [Header("Som")]
    [Tooltip("Tocado em todas as máquinas quando o jogador paga (ex.: balde a cair na água).")]
    public AudioClip useClip;
    [Tooltip("Opcional: tocado quando o prémio fica pronto.")]
    public AudioClip readyClip;
    [Tooltip("Opcional: grupo do AudioMixer (efeitos, ambiente...).")]
    public AudioMixerGroup mixerGroup;
    [Range(0f, 1f)] public float useVolume = 0.8f;
    [Range(0f, 1f)] public float readyVolume = 0.8f;
    [Tooltip("Até esta distância (metros) o som está ao volume máximo.")]
    public float soundMinDistance = 2f;
    [Tooltip("Além desta distância (metros) o som já não se ouve.")]
    public float soundMaxDistance = 20f;

    [Header("Textos no ecrã")]
    [Tooltip("{0} = custo")]
    public string usePrompt = "Prima [F] para usar o Poço [{0}]";
    public string waitingPrompt = "A tirar água...";
    [Tooltip("{0} = nome da arma")]
    public string takePrompt = "Prima [F] para Trocar Arma: {0}";
    public string busyPrompt = "O poço está a ser usado";

    public bool debugLog = false;

    private enum Phase { Idle = 0, Working = 1, PrizeReady = 2 }

    // ---- estado em rede ----
    private readonly NetworkVariable<int> state = new NetworkVariable<int>((int)Phase.Idle);
    private readonly NetworkVariable<int> prizeIndex = new NetworkVariable<int>(-1);
    private readonly NetworkVariable<ulong> prizeOwner = new NetworkVariable<ulong>(0);

    private Phase CurrentPhase => (Phase)state.Value;

    private float workEndTime;     // só no servidor
    private float prizeReadyTime;  // só no servidor

    private AudioSource sfxSrc;
    private LocalPlayerHUD hud;
    private string shownPrompt;
    private float nextRequestTime;

    // ================================================================== Ciclo de vida
    private void Awake()
    {
        sfxSrc = gameObject.AddComponent<AudioSource>();
        sfxSrc.playOnAwake = false;
        sfxSrc.loop = false;
        sfxSrc.spatialBlend = 1f; // som 3D
        sfxSrc.rolloffMode = AudioRolloffMode.Linear;
        sfxSrc.minDistance = soundMinDistance;
        sfxSrc.maxDistance = soundMaxDistance;
        sfxSrc.outputAudioMixerGroup = mixerGroup;
    }

    public override void OnNetworkSpawn()
    {
        state.OnValueChanged += OnStateChanged;
    }

    public override void OnNetworkDespawn()
    {
        state.OnValueChanged -= OnStateChanged;
        SetPrompt(null);
        if (sfxSrc != null) sfxSrc.Stop();
    }

    private void Update()
    {
        if (!IsSpawned) return;

        if (IsServer) ServerTick();
        LocalInteraction();
    }

    // Corre em todas as máquinas quando o estado muda: é aqui que os sons tocam
    private void OnStateChanged(int previous, int current)
    {
        if ((Phase)current == Phase.Working && useClip != null)
            sfxSrc.PlayOneShot(useClip, useVolume);
        else if ((Phase)current == Phase.PrizeReady && readyClip != null)
            sfxSrc.PlayOneShot(readyClip, readyVolume);
    }

    // ================================================================== Servidor
    private void ServerTick()
    {
        if (CurrentPhase == Phase.Working)
        {
            if (Time.time >= workEndTime)
            {
                state.Value = (int)Phase.PrizeReady;
                prizeReadyTime = Time.time;
            }
        }
        else if (CurrentPhase == Phase.PrizeReady)
        {
            bool ownerGone = !NetworkManager.ConnectedClients.ContainsKey(prizeOwner.Value);
            bool expired = prizeTimeout > 0f && Time.time - prizeReadyTime >= prizeTimeout;
            if (ownerGone || expired) ResetWell();
        }
    }

    private void ResetWell()
    {
        state.Value = (int)Phase.Idle;
        prizeIndex.Value = -1;
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void RequestUseRpc(RpcParams rpcParams = default)
    {
        if (CurrentPhase != Phase.Idle) return;

        ulong sender = rpcParams.Receive.SenderClientId;
        if (!TryGetPlayer(sender, out NetworkObject player)) return;
        if (!IsInRange(player.transform.position, 1.5f)) return;

        var points = player.GetComponent<PlayerPoints>();
        if (points == null) return;

        // Escolhe antes de cobrar, para ninguém pagar por um poço sem armas
        int index = PickWeapon();
        if (index < 0)
        {
            Debug.LogWarning("[WaterWell] Nenhuma arma na lista (com peso acima de 0). Arrasta prefabs para 'Weapons' no Inspector.", this);
            return;
        }

        if (!points.TrySpendPoints(cost)) return;

        prizeIndex.Value = index;
        prizeOwner.Value = sender;
        workEndTime = Time.time + waitTime;
        state.Value = (int)Phase.Working;

        if (debugLog)
            Debug.Log($"[WaterWell] Jogador {sender} pagou {cost} -> {weapons[index].weapon.name}", this);
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void ClaimPrizeRpc(RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (CurrentPhase != Phase.PrizeReady || sender != prizeOwner.Value) return;
        if (!TryGetPlayer(sender, out NetworkObject player)) return;
        if (!IsInRange(player.transform.position, 1.5f)) return;

        var weaponManager = player.GetComponent<WeaponManager>();
        Weapon prize = GetPrizeWeapon();
        if (weaponManager == null || prize == null) { ResetWell(); return; }

        // Vai para o primeiro slot vazio; se estiverem todos ocupados, troca a arma que o jogador tem na mão
        weaponManager.GiveWeapon(prize, SlotForPrize(weaponManager));
        ResetWell();
    }

    /// <summary>Primeiro slot vazio; se os três estiverem ocupados, o slot da arma que está na mão.</summary>
    private static int SlotForPrize(WeaponManager weaponManager)
    {
        for (int i = 0; i < 3; i++)
            if (weaponManager.GetWeapon(i) == null) return i;
        return weaponManager.activeSlotIndex.Value;
    }

    private bool TryGetPlayer(ulong clientId, out NetworkObject player)
    {
        player = null;
        if (!NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client)) return false;
        player = client.PlayerObject;
        return player != null;
    }

    private int PickWeapon()
    {
        if (weapons == null) return -1;

        float total = 0f;
        foreach (Entry e in weapons)
            if (Usable(e)) total += e.weight;
        if (total <= 0f) return -1;

        float roll = Random.value * total;
        int last = -1;
        for (int i = 0; i < weapons.Length; i++)
        {
            if (!Usable(weapons[i])) continue;
            last = i;
            roll -= weapons[i].weight;
            if (roll <= 0f) return i;
        }
        return last; // arredondamentos
    }

    private static bool Usable(Entry e) => e != null && e.weapon != null && e.weight > 0f;

    private Weapon GetPrizeWeapon()
    {
        int i = prizeIndex.Value;
        return weapons != null && i >= 0 && i < weapons.Length && weapons[i] != null ? weapons[i].weapon : null;
    }

    // ================================================================== Jogador local
    private bool IsInRange(Vector3 position, float margin = 0f)
    {
        Vector3 center = (interactPoint != null ? interactPoint : transform).position;
        return Vector3.Distance(position, center) <= interactRadius + margin;
    }

    private void LocalInteraction()
    {
        var nm = NetworkManager.Singleton;
        NetworkObject localPlayer = nm.LocalClient != null ? nm.LocalClient.PlayerObject : null;
        if (localPlayer == null) { SetPrompt(null); return; }

        bool inRange = IsInRange(localPlayer.transform.position);
        bool isOwnerOfPrize = prizeOwner.Value == nm.LocalClientId;

        string wanted = null;
        if (inRange)
        {
            switch (CurrentPhase)
            {
                case Phase.Idle:
                    wanted = string.Format(usePrompt, cost);
                    break;
                case Phase.Working:
                    wanted = isOwnerOfPrize ? waitingPrompt : busyPrompt;
                    break;
                case Phase.PrizeReady:
                    wanted = isOwnerOfPrize ? BuildTakePrompt() : busyPrompt;
                    break;
            }
        }
        SetPrompt(wanted);

        if (!inRange || Time.time < nextRequestTime) return;
        if (PerkMenu.IsOpen) return;

        var kb = Keyboard.current;
        if (kb == null || ChatBox.IsTyping || !kb.fKey.wasPressedThisFrame) return;

        if (CurrentPhase == Phase.Idle)
        {
            nextRequestTime = Time.time + 0.4f;
            RequestUseRpc();
        }
        else if (CurrentPhase == Phase.PrizeReady && isOwnerOfPrize)
        {
            nextRequestTime = Time.time + 0.4f;
            ClaimPrizeRpc();
        }
    }

    private string BuildTakePrompt()
    {
        Weapon prize = GetPrizeWeapon();
        string weaponName = prize != null
            ? (prize.BaseData != null && !string.IsNullOrEmpty(prize.BaseData.weaponName) ? prize.BaseData.weaponName : prize.name)
            : "?";
        return string.Format(takePrompt, weaponName);
    }

    // Só mexe no HUD quando o texto muda
    private void SetPrompt(string text)
    {
        if (text == shownPrompt) return;

        if (hud == null) hud = FindAnyObjectByType<LocalPlayerHUD>();
        if (hud != null)
        {
            if (text == null) hud.HidePrompt();
            else hud.ShowPrompt(text);
        }
        shownPrompt = text;
    }

    // ================================================================== Editor
    private void OnValidate()
    {
        cost = Mathf.Max(0, cost);
        waitTime = Mathf.Max(0f, waitTime);
        interactRadius = Mathf.Max(0.5f, interactRadius);
        soundMinDistance = Mathf.Max(0.1f, soundMinDistance);
        soundMaxDistance = Mathf.Max(soundMinDistance + 0.1f, soundMaxDistance);

        // Mostra a probabilidade real de cada arma ao lado do peso
        if (weapons == null) return;
        float total = 0f;
        foreach (Entry e in weapons) if (Usable(e)) total += e.weight;
        foreach (Entry e in weapons)
        {
            if (e == null) continue;
            e.chance = Usable(e) && total > 0f ? $"{e.weight / total * 100f:0.#}%" : "0%";
        }
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.8f);
        Gizmos.DrawWireSphere((interactPoint != null ? interactPoint : transform).position, interactRadius);
    }
}