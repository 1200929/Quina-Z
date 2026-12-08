using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.InputSystem;

// Os valores numéricos são fixos para não estragar o que já está gravado no prefab.
// O 0 era a categoria Medieval, que foi retirada da roda.
public enum WheelCategory { WorldWar = 1, ColdWar = 2, Modern = 3, Mythic = 4 }

/// <summary>Uma fatia da roda: o número que lá está escrito e a categoria de armas que lhe corresponde.</summary>
[System.Serializable]
public struct WheelSlice
{
    [Tooltip("Número escrito nesta fatia da roda.")]
    public int number;
    [Tooltip("Categoria de armas desta fatia. Ignorado na fatia do número místico (essa é sempre Mythic).")]
    public WheelCategory category;
}

public enum WheelState { Idle, Spinning, PrizeReady }

/// <summary>
/// Tudo o que os clientes precisam para animar o giro da roda. O servidor calcula-o uma vez
/// e cada cliente reproduz exatamente o mesmo movimento a partir do relógio do servidor.
/// Perfil de velocidade: acelera (linear) -> velocidade constante -> desacelera (linear) até 0.
/// </summary>
public struct WheelSpinData : INetworkSerializable, System.IEquatable<WheelSpinData>
{
    public double startTime;
    public float startAngle;   // ângulo (graus) onde a roda estava quando o giro começou
    public float direction;    // +1 ou -1
    public float maxSpeed;     // graus por segundo
    public float accelTime;
    public float holdTime;
    public float decelTime;

    public bool HasSpun => maxSpeed > 0f;
    public float TotalTime => accelTime + holdTime + decelTime;
    public double EndTime => startTime + TotalTime;
    public float TotalTravel => maxSpeed * (accelTime * 0.5f + holdTime + decelTime * 0.5f);
    public float FinalAngle => startAngle + direction * TotalTravel;

    /// <summary>Ângulo da roda (graus) num dado instante do relógio do servidor.</summary>
    public float AngleAt(double now)
    {
        if (!HasSpun) return startAngle;

        float t = (float)(now - startTime);
        if (t <= 0f) return startAngle;
        if (t >= TotalTime) return FinalAngle;

        float travelled;
        if (t < accelTime)
        {
            travelled = maxSpeed * t * t / (2f * accelTime);
        }
        else if (t < accelTime + holdTime)
        {
            travelled = maxSpeed * (accelTime * 0.5f + (t - accelTime));
        }
        else
        {
            float u = t - accelTime - holdTime;
            travelled = maxSpeed * (accelTime * 0.5f + holdTime + u - u * u / (2f * decelTime));
        }
        return startAngle + direction * travelled;
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref startTime);
        serializer.SerializeValue(ref startAngle);
        serializer.SerializeValue(ref direction);
        serializer.SerializeValue(ref maxSpeed);
        serializer.SerializeValue(ref accelTime);
        serializer.SerializeValue(ref holdTime);
        serializer.SerializeValue(ref decelTime);
    }

    public bool Equals(WheelSpinData o) =>
        startTime == o.startTime && startAngle == o.startAngle && direction == o.direction &&
        maxSpeed == o.maxSpeed && accelTime == o.accelTime && holdTime == o.holdTime && decelTime == o.decelTime;
}

/// <summary>
/// Roda do Preço Certo. Põe este script na raiz do prefab "precocerto_wheel".
/// O jogador carrega em [F], a roda gira (de graça), e para num número (aleatório).
/// Cada número tem uma categoria de armas; sai uma arma à sorte dessa categoria.
/// Ao interagir outra vez, o jogador que girou recebe o prémio num slot livre (se não houver, troca a arma que tem na mão).
///
/// Multijogador: o servidor decide tudo (pagamento, número, arma); os clientes só animam.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public class PrecoCertoWheel : NetworkBehaviour
{
    // ------------------------------------------------------------------ Armas por categoria
    [Header("Armas por categoria (arrasta os prefabs das armas para aqui)")]
    public Weapon[] worldWar;
    public Weapon[] coldWar;
    public Weapon[] modern;
    [Tooltip("Só sai quando a roda pára no número místico.")]
    public Weapon[] mythic;

    // ------------------------------------------------------------------ Custo e interação
    [Header("Interação")]
    [Tooltip("De onde se mede a distância ao jogador. Se vazio, usa a posição deste objeto.")]
    public Transform interactPoint;
    [Tooltip("Distância máxima (em metros) a que o jogador pode interagir com a roda.")]
    public float interactRadius = 3f;
    [Tooltip("Segundos até o prémio desaparecer se o jogador não o trocar. 0 = nunca desaparece.")]
    public float prizeTimeout = 0f;

    // ------------------------------------------------------------------ Movimento
    [Header("Movimento da roda")]
    [Tooltip("A parte que roda (o filho 'wheel'). A origem (pivot) tem de estar no centro da roda.")]
    public Transform wheelPivot;
    [Tooltip("Eixo de rotação, no espaço local do wheelPivot. Ajusta (X, Y ou Z, com sinal) até rodar no sentido certo.")]
    public Vector3 spinAxis = Vector3.forward;
    public bool reverseSpin = false;
    [Tooltip("Velocidade máxima, em graus por segundo (360 = uma volta por segundo).")]
    public float maxSpeed = 300f;
    [Tooltip("Segundos a acelerar até à velocidade máxima.")]
    public float accelerationTime = 3f;
    [Tooltip("Segundos a rodar à velocidade máxima.")]
    public float constantSpeedTime = 2f;
    [Tooltip("Duração aproximada da desaceleração, em segundos (varia um pouco para a roda parar mesmo no número sorteado).")]
    public float decelerationTime = 6f;

    // ------------------------------------------------------------------ Fatias (avançado)
    [Header("Fatias da roda (avançado)")]
    [Tooltip("Pela ordem em que aparecem à volta da roda. O Element 0 é a fatia que está debaixo da seta quando a roda está no 'First Slice Angle'.")]
    public WheelSlice[] slices = CreateDefaultSlices();
    [Tooltip("Este número da roda é sempre Mythic (e só ele).")]
    public int mythicNumber = 20;
    [Tooltip("Rotação (graus) da roda para a fatia 0 ficar debaixo da seta. Usa 'Pré-visualizar fatia' para calibrar.")]
    public float firstSliceAngle = 0f;
    [Tooltip("Liga se os números seguintes (Element 1, 2...) estiverem no sentido contrário.")]
    public bool invertSliceOrder = false;
    [Tooltip("0 = pára sempre no centro da fatia. 1 = pode parar em qualquer ponto da fatia.")]
    [Range(0f, 0.9f)] public float landingJitter = 0.6f;

    // ------------------------------------------------------------------ Som
    [Header("Som")]
    [Tooltip("Som tocado uma vez quando a roda é ativada (o jogador carrega em [F] e a roda começa a girar).")]
    public AudioClip activateClip;
    [Tooltip("Som em loop enquanto a roda gira. Tem de ser um clip que faça loop sem cortes.")]
    public AudioClip spinLoopClip;
    [Tooltip("Som tocado uma vez quando a roda pára.")]
    public AudioClip stopClip;
    [Tooltip("Opcional: grupo do AudioMixer (efeitos, ambiente...).")]
    public AudioMixerGroup mixerGroup;
    [Range(0f, 1f)] public float activateVolume = 0.8f;
    [Range(0f, 1f)] public float spinVolume = 0.6f;
    [Range(0f, 1f)] public float stopVolume = 0.8f;
    [Tooltip("Até esta distância (metros) o som está ao volume máximo.")]
    public float soundMinDistance = 2f;
    [Tooltip("Além desta distância (metros) o som já não se ouve.")]
    public float soundMaxDistance = 20f;
    [Tooltip("Se ligado, o som do giro fica mais agudo quanto mais depressa a roda gira (e vai ficando grave ao travar).")]
    public bool pitchFollowsSpeed = true;
    [Tooltip("Tom (pitch) do som com a roda quase parada (X) e à velocidade máxima (Y).")]
    public Vector2 pitchRange = new Vector2(0.6f, 1f);

    // ------------------------------------------------------------------ Textos
    [Header("Textos no ecrã")]
    [Tooltip("Custo em pontos de cada giro. 0 = grátis. Define-o na roda de cada cena.")]
    public int spinCost = 0;
    public string spinPromptText = "Prima [F] para girar a Roda";
    [Tooltip("Arma nova. {0} = nome da arma, {1} = categoria")]
    public string prizePrompt = "Saiu {1}! Prima [F] para Apanhar: {0}";
    [Tooltip("Arma repetida. {0} = nome da arma, {1} = categoria")]
    public string ammoPrompt = "Saiu {1}! Prima [F] para receber Munição: {0}";
    [Tooltip("Arma corpo-a-corpo repetida (não usa munição). {0} = nome da arma, {1} = categoria")]
    public string ownedMeleePrompt = "Saiu {1}! Já tens {0}. Prima [F] para a equipar";
    public string busyPrompt = "A roda está a ser usada";

    // ------------------------------------------------------------------ Debug / calibração
    [Header("Debug / calibração")]
    public bool debugLog = false;
    [Tooltip("Fatia a mostrar com o menu de contexto 'Pré-visualizar fatia'.")]
    public int previewSlice = 0;
    [SerializeField, HideInInspector] private Quaternion savedBaseRotation = Quaternion.identity;
    [SerializeField, HideInInspector] private bool hasSavedBase = false;

    // ------------------------------------------------------------------ Estado em rede
    private NetworkVariable<WheelState> state = new NetworkVariable<WheelState>(WheelState.Idle);
    private NetworkVariable<WheelSpinData> spin = new NetworkVariable<WheelSpinData>();
    private NetworkVariable<int> resultSlice = new NetworkVariable<int>(-1);
    private NetworkVariable<int> prizeCategory = new NetworkVariable<int>(-1);
    private NetworkVariable<int> prizeIndex = new NetworkVariable<int>(-1);
    private NetworkVariable<ulong> prizeOwner = new NetworkVariable<ulong>(0);

    private Quaternion baseRotation = Quaternion.identity;
    private float prizeReadyTime;          // só no servidor
    private LocalPlayerHUD hud;
    private string shownPrompt;
    private float nextRequestTime;

    private AudioSource audioSrc;   // loop do giro
    private AudioSource sfxSrc;     // sons pontuais (ativar / parar), para não herdarem o pitch do loop
    private bool wasSpinning;
    private float lastSoundAngle;

    private const float SpinStartDelay = 0.15f; // dá tempo aos clientes de receber o giro antes de começar

    // ================================================================== Ciclo de vida
    private void Awake()
    {
        if (wheelPivot != null)
            baseRotation = hasSavedBase ? savedBaseRotation : wheelPivot.localRotation;

        SetupAudio();
    }

    public override void OnNetworkDespawn()
    {
        SetPrompt(null);
        if (audioSrc != null) audioSrc.Stop();
        if (sfxSrc != null) sfxSrc.Stop();
        wasSpinning = false;
    }

    private void Update()
    {
        if (!IsSpawned) return;

        UpdateWheelVisual();
        UpdateSound();
        if (IsServer) ServerTick();
        LocalInteraction();
    }

    // ================================================================== Visual
    private void UpdateWheelVisual()
    {
        if (wheelPivot == null) return;

        float angle = spin.Value.AngleAt(NetworkManager.Singleton.ServerTime.Time);
        Vector3 axis = spinAxis.sqrMagnitude > 0.0001f ? spinAxis.normalized : Vector3.forward;
        wheelPivot.localRotation = baseRotation * Quaternion.AngleAxis(angle, axis);
    }

    // ================================================================== Som
    private void SetupAudio()
    {
        audioSrc = gameObject.AddComponent<AudioSource>();
        sfxSrc = gameObject.AddComponent<AudioSource>();
        ConfigureSource(audioSrc);
        ConfigureSource(sfxSrc);
    }

    private void ConfigureSource(AudioSource src)
    {
        src.playOnAwake = false;
        src.loop = false;
        src.spatialBlend = 1f; // som 3D
        src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = soundMinDistance;
        src.maxDistance = soundMaxDistance;
        src.outputAudioMixerGroup = mixerGroup;
    }

    // Segue o mesmo relógio da animação, por isso o som começa e acaba exatamente com a roda,
    // em todos os clientes.
    private void UpdateSound()
    {
        if (audioSrc == null || sfxSrc == null) return;

        WheelSpinData data = spin.Value;
        double now = NetworkManager.Singleton.ServerTime.Time;
        bool spinning = data.HasSpun && now >= data.startTime && now < data.EndTime;

        if (spinning && !wasSpinning)
        {
            lastSoundAngle = data.AngleAt(now);

            // Som de ativação. O limite de 1 s evita que quem entra a meio de um giro o ouça.
            if (activateClip != null && now - data.startTime < 1.0)
                sfxSrc.PlayOneShot(activateClip, activateVolume);

            if (spinLoopClip != null)
            {
                audioSrc.clip = spinLoopClip;
                audioSrc.loop = true;
                audioSrc.volume = spinVolume;
                audioSrc.pitch = pitchFollowsSpeed ? pitchRange.x : 1f;
                audioSrc.Play();
            }
        }
        else if (!spinning && wasSpinning)
        {
            audioSrc.Stop();
            audioSrc.loop = false;
            if (stopClip != null) sfxSrc.PlayOneShot(stopClip, stopVolume);
        }

        if (spinning && pitchFollowsSpeed && spinLoopClip != null)
        {
            float angle = data.AngleAt(now);
            float speed = Mathf.Abs(angle - lastSoundAngle) / Mathf.Max(Time.deltaTime, 0.0001f);
            lastSoundAngle = angle;
            audioSrc.pitch = Mathf.Lerp(pitchRange.x, pitchRange.y, Mathf.Clamp01(speed / Mathf.Max(1f, data.maxSpeed)));
        }

        wasSpinning = spinning;
    }

    // ================================================================== Servidor
    private void ServerTick()
    {
        var nm = NetworkManager.Singleton;

        if (state.Value == WheelState.Spinning)
        {
            if (nm.ServerTime.Time >= spin.Value.EndTime)
            {
                state.Value = WheelState.PrizeReady;
                prizeReadyTime = Time.time;
            }
        }
        else if (state.Value == WheelState.PrizeReady)
        {
            bool ownerGone = !nm.ConnectedClients.ContainsKey(prizeOwner.Value);
            bool expired = prizeTimeout > 0f && Time.time - prizeReadyTime >= prizeTimeout;
            if (ownerGone || expired) ResetWheel();
        }
    }

    private void ResetWheel()
    {
        state.Value = WheelState.Idle;
        prizeCategory.Value = -1;
        prizeIndex.Value = -1;
        resultSlice.Value = -1;
    }

    [Rpc(SendTo.Server)]
    private void RequestSpinRpc(RpcParams rpcParams = default)
    {
        if (state.Value != WheelState.Idle) return;

        ulong sender = rpcParams.Receive.SenderClientId;
        if (!TryGetPlayer(sender, out NetworkObject player)) return;
        if (!IsInRange(player.transform.position, 1.5f)) return;

        if (!TryPickPrize(out int slice, out WheelCategory category, out int weaponIndex))
        {
            Debug.LogWarning("[PrecoCertoWheel] Nenhuma categoria tem armas. Arrasta prefabs para as listas no Inspector.", this);
            return;
        }

        // Cobra o giro (só o servidor mexe nos pontos). Sem pontos suficientes, a roda não gira.
        if (spinCost > 0)
        {
            var points = player.GetComponent<PlayerPoints>();
            if (points == null || !points.TrySpendPoints(spinCost)) return;
        }

        spin.Value = BuildSpin(slice);
        resultSlice.Value = slice;
        prizeCategory.Value = (int)category;
        prizeIndex.Value = weaponIndex;
        prizeOwner.Value = sender;
        state.Value = WheelState.Spinning;

        if (debugLog)
            Debug.Log($"[PrecoCertoWheel] Jogador {sender}: número {slices[slice].number} -> {category} -> {GetList(category)[weaponIndex].name}", this);
    }

    [Rpc(SendTo.Server)]
    private void ClaimPrizeRpc(RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (state.Value != WheelState.PrizeReady || sender != prizeOwner.Value) return;
        if (!TryGetPlayer(sender, out NetworkObject player)) return;
        if (!IsInRange(player.transform.position, 1.5f)) return;

        var weaponManager = player.GetComponent<WeaponManager>();
        Weapon prize = GetPrizeWeapon();
        if (weaponManager == null || prize == null) { ResetWheel(); return; }

        // Slot livre primeiro; com os slots todos cheios, troca a arma que o jogador tem na mão
        weaponManager.PickUpWeapon(prize);
        ResetWheel();
    }

    private bool TryGetPlayer(ulong clientId, out NetworkObject player)
    {
        player = null;
        if (!NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out NetworkClient client)) return false;
        player = client.PlayerObject;
        return player != null;
    }

    // ================================================================== Sorteio
    /// <summary>
    /// Todas as fatias têm a mesma probabilidade de sair (a roda é justa). A raridade vem de quantas fatias
    /// cada categoria ocupa: por defeito World War 9, Cold War 7, Modern 3, Mythic 1 (de 20).
    /// Fatias cuja categoria não tem armas são ignoradas.
    /// </summary>
    private bool TryPickPrize(out int slice, out WheelCategory category, out int weaponIndex)
    {
        slice = -1; category = WheelCategory.WorldWar; weaponIndex = -1;

        var eligible = new List<int>();
        for (int i = 0; i < slices.Length; i++)
            if (CountWeapons(GetList(ResolveCategory(i))) > 0) eligible.Add(i);

        if (eligible.Count == 0) return false;

        slice = eligible[Random.Range(0, eligible.Count)];
        category = ResolveCategory(slice);

        Weapon[] list = GetList(category);
        var valid = new List<int>();
        for (int i = 0; i < list.Length; i++)
            if (list[i] != null) valid.Add(i);

        weaponIndex = valid[Random.Range(0, valid.Count)];
        return true;
    }

    private WheelCategory ResolveCategory(int sliceIndex)
    {
        WheelSlice s = slices[sliceIndex];
        if (s.number == mythicNumber) return WheelCategory.Mythic;
        // Mythic só pode sair no número místico. Valores inválidos (ex.: o antigo Medieval = 0) contam como World War.
        if (s.category == WheelCategory.ColdWar || s.category == WheelCategory.Modern) return s.category;
        return WheelCategory.WorldWar;
    }

    private Weapon[] GetList(WheelCategory c)
    {
        switch (c)
        {
            case WheelCategory.WorldWar: return worldWar ?? System.Array.Empty<Weapon>();
            case WheelCategory.ColdWar: return coldWar ?? System.Array.Empty<Weapon>();
            case WheelCategory.Modern: return modern ?? System.Array.Empty<Weapon>();
            default: return mythic ?? System.Array.Empty<Weapon>();
        }
    }

    private static int CountWeapons(Weapon[] list)
    {
        int n = 0;
        foreach (var w in list) if (w != null) n++;
        return n;
    }

    private Weapon GetPrizeWeapon()
    {
        if (prizeCategory.Value < 0 || prizeIndex.Value < 0) return null;
        Weapon[] list = GetList((WheelCategory)prizeCategory.Value);
        return prizeIndex.Value < list.Length ? list[prizeIndex.Value] : null;
    }

    // ================================================================== Perfil do giro
    private float DegreesPerSlice => (invertSliceOrder ? -1f : 1f) * 360f / Mathf.Max(1, slices.Length);
    private float SliceAngle(int i) => firstSliceAngle + i * DegreesPerSlice;

    /// <summary>
    /// Acelera -> velocidade constante -> desacelera. A fase de desaceleração é calculada para que
    /// a roda pare exatamente na fatia sorteada (com a velocidade a ir continuamente até 0).
    /// </summary>
    private WheelSpinData BuildSpin(int sliceIndex)
    {
        float dir = reverseSpin ? -1f : 1f;
        float v = Mathf.Max(1f, maxSpeed);
        float a = Mathf.Max(0.1f, accelerationTime);
        float h = Mathf.Max(0f, constantSpeedTime);

        float startAngle = spin.Value.HasSpun ? Mathf.Repeat(spin.Value.FinalAngle, 360f) : 0f;

        float jitter = Random.Range(-1f, 1f) * landingJitter * 0.5f * Mathf.Abs(DegreesPerSlice);
        float targetAngle = SliceAngle(sliceIndex) + jitter;

        // Distância percorrida antes de começar a travar
        float beforeBrake = v * (a * 0.5f + h);

        // Quanto falta (mod 360) durante a travagem para a roda ficar no ângulo alvo
        float needed = Mathf.Repeat(dir * (targetAngle - startAngle) - beforeBrake, 360f);

        // Voltas extra para a travagem durar perto de decelerationTime
        float desired = v * Mathf.Max(0.5f, decelerationTime) * 0.5f;
        float extraTurns = Mathf.Max(0f, Mathf.Round((desired - needed) / 360f));
        float brakeDistance = needed + 360f * extraTurns;
        if (brakeDistance < 90f) brakeDistance += 360f; // evita uma paragem demasiado brusca

        return new WheelSpinData
        {
            startTime = NetworkManager.Singleton.ServerTime.Time + SpinStartDelay,
            startAngle = startAngle,
            direction = dir,
            maxSpeed = v,
            accelTime = a,
            holdTime = h,
            decelTime = 2f * brakeDistance / v
        };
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
            switch (state.Value)
            {
                case WheelState.Idle:
                    wanted = spinCost > 0 ? $"{spinPromptText} [{spinCost}]" : spinPromptText;
                    break;
                case WheelState.Spinning:
                    wanted = isOwnerOfPrize ? null : busyPrompt;
                    break;
                case WheelState.PrizeReady:
                    wanted = isOwnerOfPrize ? BuildSwapPrompt() : busyPrompt;
                    break;
            }
        }
        SetPrompt(wanted);

        if (!inRange || Time.time < nextRequestTime) return;

        var kb = Keyboard.current;
        if (kb == null || ChatBox.IsTyping || !kb.fKey.wasPressedThisFrame) return;

        if (state.Value == WheelState.Idle)
        {
            nextRequestTime = Time.time + 0.4f;
            RequestSpinRpc();
        }
        else if (state.Value == WheelState.PrizeReady && isOwnerOfPrize)
        {
            nextRequestTime = Time.time + 0.4f;
            ClaimPrizeRpc();
        }
    }

    private string BuildSwapPrompt()
    {
        Weapon prize = GetPrizeWeapon();
        string weaponName = prize != null
            ? (prize.BaseData != null ? prize.BaseData.weaponName : prize.name)
            : "?";

        string category = prizeCategory.Value >= 0 ? CategoryDisplayName((WheelCategory)prizeCategory.Value) : "?";

        // Escolhe o texto conforme o jogador local já tenha ou não esta arma
        var nm = NetworkManager.Singleton;
        NetworkObject player = nm.LocalClient != null ? nm.LocalClient.PlayerObject : null;
        var weaponManager = player != null ? player.GetComponent<WeaponManager>() : null;

        string format = prizePrompt;
        if (weaponManager != null && weaponManager.FindOwnedSlot(prize) >= 0)
            format = prize is WeaponMelee ? ownedMeleePrompt : ammoPrompt;

        return string.Format(format, weaponName, category);
    }

    private static string CategoryDisplayName(WheelCategory c)
    {
        switch (c)
        {
            case WheelCategory.WorldWar: return "Guerra Mundial";
            case WheelCategory.ColdWar: return "Guerra Fria";
            case WheelCategory.Modern: return "Arma Moderna";
            case WheelCategory.Mythic: return "Arma Mítica";
            default: return c.ToString();
        }
    }

    // Só mexe no HUD quando o texto muda, e só esconde se foi esta roda que o mostrou.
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

    // ================================================================== Defaults e ferramentas do editor
    private static WheelSlice[] CreateDefaultSlices()
    {
        // 19 fatias normais espalhadas por raridade + o número 20 (Mythic):
        // World War 9, Cold War 7, Modern 3.  W=WorldWar C=ColdWar X=Modern
        const string pattern = "WCXWCWCWXWCWCWCWXCW";
        var result = new WheelSlice[20];
        for (int i = 0; i < 19; i++)
        {
            WheelCategory c;
            switch (pattern[i])
            {
                case 'C': c = WheelCategory.ColdWar; break;
                case 'X': c = WheelCategory.Modern; break;
                default: c = WheelCategory.WorldWar; break;
            }
            result[i] = new WheelSlice { number = i + 1, category = c };
        }
        result[19] = new WheelSlice { number = 20, category = WheelCategory.Mythic };
        return result;
    }

    private void OnValidate()
    {
        interactRadius = Mathf.Max(0.5f, interactRadius);
        maxSpeed = Mathf.Max(1f, maxSpeed);
        accelerationTime = Mathf.Max(0.1f, accelerationTime);
        constantSpeedTime = Mathf.Max(0f, constantSpeedTime);
        decelerationTime = Mathf.Max(0.5f, decelerationTime);
        soundMinDistance = Mathf.Max(0.1f, soundMinDistance);
        soundMaxDistance = Mathf.Max(soundMinDistance + 0.1f, soundMaxDistance);
        if (slices != null && slices.Length > 0) previewSlice = Mathf.Clamp(previewSlice, 0, slices.Length - 1);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.8f, 0.1f, 0.8f);
        Gizmos.DrawWireSphere((interactPoint != null ? interactPoint : transform).position, interactRadius);
    }

    /// <summary>Roda a roda (no editor) para a fatia 'previewSlice' ficar debaixo da seta. Serve para calibrar.</summary>
    [ContextMenu("Pré-visualizar fatia (calibrar)")]
    private void PreviewSlice()
    {
        if (wheelPivot == null || slices == null || slices.Length == 0) return;
        if (!hasSavedBase) { savedBaseRotation = wheelPivot.localRotation; hasSavedBase = true; }

        Vector3 axis = spinAxis.sqrMagnitude > 0.0001f ? spinAxis.normalized : Vector3.forward;
        wheelPivot.localRotation = savedBaseRotation * Quaternion.AngleAxis(SliceAngle(previewSlice), axis);
        MarkDirty();
    }

    [ContextMenu("Repor rotação da roda")]
    private void ResetPreview()
    {
        if (wheelPivot == null || !hasSavedBase) return;
        wheelPivot.localRotation = savedBaseRotation;
        hasSavedBase = false;
        MarkDirty();
    }

    /// <summary>Redistribui as categorias pelas fatias por raridade (World War > Cold War > Modern), sem mexer no número místico.</summary>
    [ContextMenu("Redistribuir categorias por raridade")]
    private void RedistributeCategories()
    {
        var idx = new List<int>();
        for (int i = 0; i < slices.Length; i++)
            if (slices[i].number != mythicNumber) idx.Add(i);

        int m = idx.Count;
        if (m == 0) return;

        // Pesos: World War 9, Cold War 7, Modern 3 (de 19)
        float[] weights = { 9f, 7f, 3f };
        WheelCategory[] cats = { WheelCategory.WorldWar, WheelCategory.ColdWar, WheelCategory.Modern };
        const int n = 3;
        float sum = 19f;

        // Maior resto para chegar a m fatias
        int[] target = new int[n];
        float[] frac = new float[n];
        int assignedTotal = 0;
        for (int c = 0; c < n; c++)
        {
            float exact = weights[c] / sum * m;
            target[c] = Mathf.FloorToInt(exact);
            frac[c] = exact - target[c];
            assignedTotal += target[c];
        }
        while (assignedTotal < m)
        {
            int best = 0;
            for (int c = 1; c < n; c++) if (frac[c] > frac[best]) best = c;
            target[best]++; frac[best] = -1f; assignedTotal++;
        }

        // Espalha: em cada posição escolhe a categoria mais "atrasada", evitando repetir a anterior
        int[] given = new int[n];
        int prev = -1;
        for (int p = 0; p < m; p++)
        {
            int best = -1;
            float bestScore = float.MinValue;
            for (int c = 0; c < n; c++)
            {
                if (given[c] >= target[c]) continue;
                float score = target[c] * (p + 1f) / m - given[c];
                if (c == prev) score -= 0.5f;
                if (score > bestScore) { bestScore = score; best = c; }
            }
            given[best]++;
            prev = best;

            WheelSlice s = slices[idx[p]];
            s.category = cats[best];
            slices[idx[p]] = s;
        }
        MarkDirty();
    }

    /// <summary>Simula 10 000 giros e mostra na consola a % de cada categoria (ignora as listas de armas).</summary>
    [ContextMenu("Simular 10000 giros (consola)")]
    private void SimulateSpins()
    {
        var counts = new Dictionary<WheelCategory, int>();
        const int runs = 10000;
        for (int r = 0; r < runs; r++)
        {
            var c = ResolveCategory(Random.Range(0, slices.Length));
            counts[c] = counts.TryGetValue(c, out int n) ? n + 1 : 1;
        }

        var sb = new System.Text.StringBuilder("[PrecoCertoWheel] Simulação de 10000 giros:\n");
        foreach (WheelCategory c in System.Enum.GetValues(typeof(WheelCategory)))
        {
            counts.TryGetValue(c, out int n);
            sb.AppendLine($"  {CategoryDisplayName(c)}: {n / (float)runs * 100f:0.0}%");
        }
        Debug.Log(sb.ToString(), this);
    }

    private void MarkDirty()
    {
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
        if (wheelPivot != null) UnityEditor.EditorUtility.SetDirty(wheelPivot);
#endif
    }
}
