using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.InputSystem;

/// <summary>
/// Tudo o que os clientes precisam para animar o giro da roda (igual ao da PrecoCertoWheel, com outro nome
/// para as duas roda poderem existir no mesmo projeto).
/// Perfil de velocidade: acelera (linear) -> velocidade constante -> desacelera (linear) até 0.
/// </summary>
public struct WheelSpinData2 : INetworkSerializable, System.IEquatable<WheelSpinData2>
{
    public double startTime;
    public float startAngle;
    public float direction;
    public float maxSpeed;
    public float accelTime;
    public float holdTime;
    public float decelTime;

    public bool HasSpun => maxSpeed > 0f;
    public float TotalTime => accelTime + holdTime + decelTime;
    public double EndTime => startTime + TotalTime;
    public float TotalTravel => maxSpeed * (accelTime * 0.5f + holdTime + decelTime * 0.5f);
    public float FinalAngle => startAngle + direction * TotalTravel;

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

    public bool Equals(WheelSpinData2 o) =>
        startTime == o.startTime && startAngle == o.startAngle && direction == o.direction &&
        maxSpeed == o.maxSpeed && accelTime == o.accelTime && holdTime == o.holdTime && decelTime == o.decelTime;
}

/// <summary>
/// Roda do Preço Certo, versão 2: cada fatia da roda tem o SEU prefab de arma (em vez de listas por categoria).
/// O jogador carrega em [F], a roda gira (de graça) e para numa fatia ao acaso (todas com a mesma probabilidade).
/// Ao interagir outra vez, o jogador que girou troca a arma que tem na mão pela arma dessa fatia.
///
/// Para alinhar com a textura: ver a secção "Debug / calibração" (pré-visualizar fatia no editor, modo
/// "uma fatia de cada vez" e painel no ecrã que mostra a fatia que o script acha que está debaixo da seta).
///
/// Multijogador: o servidor decide tudo; os clientes só animam.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public class PrecoCertoWheel2 : NetworkBehaviour
{
    [System.Serializable]
    public class Slot
    {
        [Tooltip("Número escrito nesta fatia da roda (só para mostrar e para te orientares).")]
        public int number;
        [Tooltip("A arma que sai quando a roda pára nesta fatia. Vazio = a fatia nunca sai.")]
        public Weapon weapon;
    }

    // ------------------------------------------------------------------ Fatias
    [Header("Fatias da roda (uma arma por fatia, pela ordem em que aparecem à volta da roda)")]
    [Tooltip("O Element 0 é a fatia que está debaixo da seta quando a roda está no 'First Slice Angle'. " +
             "Todas as fatias com arma têm a mesma probabilidade.")]
    public Slot[] slots = CreateDefaultSlots();
    [Tooltip("Rotação (graus) da roda para a fatia 0 ficar debaixo da seta. Usa 'Pré-visualizar fatia' para calibrar.")]
    public float firstSliceAngle = 0f;
    [Tooltip("Liga se os números seguintes (Element 1, 2...) estiverem no sentido contrário.")]
    public bool invertSliceOrder = false;
    [Tooltip("0 = pára sempre no centro da fatia. 1 = pode parar em qualquer ponto da fatia.")]
    [Range(0f, 0.9f)] public float landingJitter = 0.6f;

    // ------------------------------------------------------------------ Interação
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
    [Tooltip("Duração aproximada da desaceleração, em segundos (varia um pouco para a roda parar mesmo na fatia sorteada).")]
    public float decelerationTime = 6f;

    // ------------------------------------------------------------------ Som
    [Header("Som")]
    [Tooltip("Som tocado uma vez quando a roda é ativada.")]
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
    [Tooltip("Se ligado, o som do giro fica mais agudo quanto mais depressa a roda gira.")]
    public bool pitchFollowsSpeed = true;
    [Tooltip("Tom (pitch) do som com a roda quase parada (X) e à velocidade máxima (Y).")]
    public Vector2 pitchRange = new Vector2(0.6f, 1f);

    // ------------------------------------------------------------------ Textos
    [Header("Textos no ecrã")]
    [Tooltip("Custo em pontos de cada giro. 0 = grátis. Define-o na roda de cada cena.")]
    public int spinCost = 0;
    public string spinPromptText = "Prima [F] para girar a Roda";
    [Tooltip("{0} = nome da arma, {1} = número da fatia")]
    public string swapPrompt = "Saiu o {1}! Prima [F] para Trocar Arma: {0}";
    public string busyPrompt = "A roda está a ser usada";

    // ------------------------------------------------------------------ Debug / calibração
    [Header("Debug / calibração")]
    [Tooltip("Cada giro pára na fatia SEGUINTE (0, 1, 2...) em vez de ao acaso. Serve para verificar fatia a fatia se a roda pára no número que a textura mostra. Desliga para jogar a sério.")]
    public bool stepThroughSlices = false;
    [Tooltip("Fatia onde pára o primeiro giro no modo 'uma fatia de cada vez'.")]
    public int stepStartSlice = 0;
    [Tooltip("Mostra no ecrã a fatia que o script acha que está debaixo da seta (muda em tempo real enquanto a roda gira) e o último resultado.")]
    public bool showDebugOverlay = false;
    [Tooltip("Escreve na consola o resultado de cada giro.")]
    public bool debugLog = false;
    [Tooltip("Fatia a mostrar com os menus de contexto 'Pré-visualizar fatia'.")]
    public int previewSlice = 0;
    [SerializeField, HideInInspector] private Quaternion savedBaseRotation = Quaternion.identity;
    [SerializeField, HideInInspector] private bool hasSavedBase = false;

    // ------------------------------------------------------------------ Estado em rede
    private enum Phase { Idle = 0, Spinning = 1, PrizeReady = 2 }

    private readonly NetworkVariable<int> state = new NetworkVariable<int>((int)Phase.Idle);
    private readonly NetworkVariable<WheelSpinData2> spin = new NetworkVariable<WheelSpinData2>();
    private readonly NetworkVariable<int> resultSlice = new NetworkVariable<int>(-1);
    private readonly NetworkVariable<ulong> prizeOwner = new NetworkVariable<ulong>(0);

    private Phase CurrentPhase => (Phase)state.Value;

    private Quaternion baseRotation = Quaternion.identity;
    private float prizeReadyTime;          // só no servidor
    private int stepCursor;                // só no servidor
    private LocalPlayerHUD hud;
    private string shownPrompt;
    private float nextRequestTime;

    private AudioSource audioSrc;   // loop do giro
    private AudioSource sfxSrc;     // sons pontuais (ativar / parar), para não herdarem o pitch do loop
    private bool wasSpinning;
    private float lastSoundAngle;
    private GUIStyle overlayStyle;

    private const float SpinStartDelay = 0.15f; // dá tempo aos clientes de receber o giro antes de começar

    // ================================================================== Ciclo de vida
    private void Awake()
    {
        if (wheelPivot != null)
            baseRotation = hasSavedBase ? savedBaseRotation : wheelPivot.localRotation;

        SetupAudio();
    }

    public override void OnNetworkSpawn()
    {
        stepCursor = Mathf.Max(0, stepStartSlice);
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
    private float CurrentAngle => spin.Value.AngleAt(NetworkManager.Singleton.ServerTime.Time);

    private void UpdateWheelVisual()
    {
        if (wheelPivot == null) return;

        Vector3 axis = spinAxis.sqrMagnitude > 0.0001f ? spinAxis.normalized : Vector3.forward;
        wheelPivot.localRotation = baseRotation * Quaternion.AngleAxis(CurrentAngle, axis);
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

    // Segue o mesmo relógio da animação, por isso o som começa e acaba exatamente com a roda, em todos os clientes.
    private void UpdateSound()
    {
        if (audioSrc == null || sfxSrc == null) return;

        WheelSpinData2 data = spin.Value;
        double now = NetworkManager.Singleton.ServerTime.Time;
        bool spinning = data.HasSpun && now >= data.startTime && now < data.EndTime;

        if (spinning && !wasSpinning)
        {
            lastSoundAngle = data.AngleAt(now);

            // O limite de 1 s evita que quem entra a meio de um giro oiça o som de ativação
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

        if (CurrentPhase == Phase.Spinning)
        {
            if (nm.ServerTime.Time >= spin.Value.EndTime)
            {
                state.Value = (int)Phase.PrizeReady;
                prizeReadyTime = Time.time;
            }
        }
        else if (CurrentPhase == Phase.PrizeReady)
        {
            bool ownerGone = !nm.ConnectedClients.ContainsKey(prizeOwner.Value);
            bool expired = prizeTimeout > 0f && Time.time - prizeReadyTime >= prizeTimeout;
            if (ownerGone || expired) ResetWheel();
        }
    }

    private void ResetWheel()
    {
        state.Value = (int)Phase.Idle;
        resultSlice.Value = -1;
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void RequestSpinRpc(RpcParams rpcParams = default)
    {
        if (CurrentPhase != Phase.Idle) return;

        ulong sender = rpcParams.Receive.SenderClientId;
        if (!TryGetPlayer(sender, out NetworkObject player)) return;
        if (!IsInRange(player.transform.position, 1.5f)) return;

        if (!TryPickSlice(out int slice))
        {
            Debug.LogWarning("[PrecoCertoWheel2] Nenhuma fatia tem arma. Arrasta prefabs para 'Slots' no Inspector.", this);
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
        prizeOwner.Value = sender;
        state.Value = (int)Phase.Spinning;

        if (debugLog)
        {
            Weapon w = slots[slice].weapon;
            Debug.Log($"[PrecoCertoWheel2] Jogador {sender}: fatia {slice} (nº {slots[slice].number}) -> {(w != null ? w.name : "sem arma")}" +
                      $" | ângulo alvo {SliceAngle(slice):0.#}°{(stepThroughSlices ? " (modo uma fatia de cada vez)" : "")}", this);
        }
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
        if (weaponManager == null || prize == null) { ResetWheel(); return; }

        // Vai para o primeiro slot vazio; se estiverem todos ocupados, troca a arma que o jogador tem na mão
        weaponManager.GiveWeapon(prize, SlotForPrize(weaponManager));
        ResetWheel();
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
        if (!NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out NetworkClient client)) return false;
        player = client.PlayerObject;
        return player != null;
    }

    // ================================================================== Sorteio
    /// <summary>
    /// Todas as fatias com arma têm a mesma probabilidade. A raridade controla-se pelo número de fatias:
    /// põe a mesma arma em várias fatias para ela sair mais vezes.
    /// No modo "uma fatia de cada vez" (debug) vai pela ordem, mesmo que a fatia não tenha arma.
    /// </summary>
    private bool TryPickSlice(out int slice)
    {
        slice = -1;
        if (slots == null || slots.Length == 0) return false;

        if (stepThroughSlices)
        {
            slice = Mathf.Clamp(stepCursor, 0, slots.Length - 1) % slots.Length;
            stepCursor = (slice + 1) % slots.Length;
            return true;
        }

        var eligible = new List<int>();
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] != null && slots[i].weapon != null) eligible.Add(i);

        if (eligible.Count == 0) return false;

        slice = eligible[Random.Range(0, eligible.Count)];
        return true;
    }

    private Weapon GetPrizeWeapon()
    {
        int i = resultSlice.Value;
        return slots != null && i >= 0 && i < slots.Length && slots[i] != null ? slots[i].weapon : null;
    }

    // ================================================================== Perfil do giro
    private float DegreesPerSlice => (invertSliceOrder ? -1f : 1f) * 360f / Mathf.Max(1, slots != null ? slots.Length : 1);
    private float SliceAngle(int i) => firstSliceAngle + i * DegreesPerSlice;

    /// <summary>
    /// Acelera -> velocidade constante -> desacelera. A fase de desaceleração é calculada para que
    /// a roda pare exatamente na fatia sorteada (com a velocidade a ir continuamente até 0).
    /// </summary>
    private WheelSpinData2 BuildSpin(int sliceIndex)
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

        return new WheelSpinData2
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
            switch (CurrentPhase)
            {
                case Phase.Idle:
                    wanted = spinCost > 0 ? $"{spinPromptText} [{spinCost}]" : spinPromptText;
                    break;
                case Phase.Spinning:
                    wanted = isOwnerOfPrize ? null : busyPrompt;
                    break;
                case Phase.PrizeReady:
                    wanted = isOwnerOfPrize ? BuildSwapPrompt() : busyPrompt;
                    break;
            }
        }
        SetPrompt(wanted);

        if (!inRange || Time.time < nextRequestTime) return;

        var kb = Keyboard.current;
        if (kb == null || ChatBox.IsTyping || !kb.fKey.wasPressedThisFrame) return;

        if (CurrentPhase == Phase.Idle)
        {
            nextRequestTime = Time.time + 0.4f;
            RequestSpinRpc();
        }
        else if (CurrentPhase == Phase.PrizeReady && isOwnerOfPrize)
        {
            nextRequestTime = Time.time + 0.4f;
            ClaimPrizeRpc();
        }
    }

    private string BuildSwapPrompt()
    {
        Weapon prize = GetPrizeWeapon();
        string weaponName = prize != null
            ? (prize.BaseData != null && !string.IsNullOrEmpty(prize.BaseData.weaponName) ? prize.BaseData.weaponName : prize.name)
            : "(fatia sem arma)";

        int slice = resultSlice.Value;
        string number = slice >= 0 && slice < slots.Length ? slots[slice].number.ToString() : "?";
        return string.Format(swapPrompt, weaponName, number);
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

    // ================================================================== Debug no ecrã
    /// <summary>A fatia cujo ângulo está mais perto do ângulo atual da roda (a que o script acha que está debaixo da seta).</summary>
    private int SliceUnderArrow(float angle)
    {
        int best = 0;
        float bestDiff = float.MaxValue;
        for (int i = 0; i < slots.Length; i++)
        {
            float diff = Mathf.Abs(Mathf.DeltaAngle(angle, SliceAngle(i)));
            if (diff < bestDiff) { bestDiff = diff; best = i; }
        }
        return best;
    }

    private void OnGUI()
    {
        if (!showDebugOverlay || !IsSpawned || slots == null || slots.Length == 0) return;

        var nm = NetworkManager.Singleton;
        NetworkObject localPlayer = nm != null && nm.LocalClient != null ? nm.LocalClient.PlayerObject : null;
        if (localPlayer != null && !IsInRange(localPlayer.transform.position, 10f)) return; // só quando estás perto

        if (overlayStyle == null)
            overlayStyle = new GUIStyle(GUI.skin.box) { fontSize = 16, alignment = TextAnchor.UpperLeft, richText = true };

        float angle = CurrentAngle;
        int under = SliceUnderArrow(angle);

        string text = $"<b>PrecoCertoWheel2</b>  ({name})\n" +
                      $"Estado: {CurrentPhase}   Ângulo: {Mathf.Repeat(angle, 360f):0.0}°\n" +
                      $"Debaixo da seta: fatia {under}  (nº {slots[under].number})\n";

        int result = resultSlice.Value;
        text += result >= 0
            ? $"Resultado: fatia {result}  (nº {slots[result].number}, alvo {Mathf.Repeat(SliceAngle(result), 360f):0.#}°)\n"
            : "Resultado: -\n";

        text += stepThroughSlices ? "Modo: uma fatia de cada vez" : "Modo: aleatório";
        GUI.Box(new Rect(10f, 10f, 430f, 110f), text, overlayStyle);
    }

    // ================================================================== Defaults e ferramentas do editor
    private static Slot[] CreateDefaultSlots()
    {
        var result = new Slot[20];
        for (int i = 0; i < result.Length; i++) result[i] = new Slot { number = i + 1 };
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
        stepStartSlice = Mathf.Max(0, stepStartSlice);
        if (slots != null && slots.Length > 0)
        {
            previewSlice = Mathf.Clamp(previewSlice, 0, slots.Length - 1);
            stepStartSlice = Mathf.Min(stepStartSlice, slots.Length - 1);
        }
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.8f, 0.1f, 0.8f);
        Gizmos.DrawWireSphere((interactPoint != null ? interactPoint : transform).position, interactRadius);

#if UNITY_EDITOR
        // Mostra no editor qual a fatia que está a ser pré-visualizada
        if (wheelPivot != null && slots != null && previewSlice >= 0 && previewSlice < slots.Length)
        {
            Weapon w = slots[previewSlice].weapon;
            UnityEditor.Handles.Label(wheelPivot.position,
                $"Pré-visualização: fatia {previewSlice} (nº {slots[previewSlice].number})\n{(w != null ? w.name : "sem arma")}");
        }
#endif
    }

    /// <summary>Roda a roda (no editor) para a fatia 'previewSlice' ficar debaixo da seta. Serve para calibrar.</summary>
    [ContextMenu("Pré-visualizar fatia (calibrar)")]
    private void PreviewSliceNow()
    {
        if (wheelPivot == null || slots == null || slots.Length == 0) return;
        if (!hasSavedBase) { savedBaseRotation = wheelPivot.localRotation; hasSavedBase = true; }

        Vector3 axis = spinAxis.sqrMagnitude > 0.0001f ? spinAxis.normalized : Vector3.forward;
        wheelPivot.localRotation = savedBaseRotation * Quaternion.AngleAxis(SliceAngle(previewSlice), axis);
        MarkDirty();
    }

    /// <summary>Passa à fatia seguinte e pré-visualiza. Clica várias vezes para percorrer a roda e comparar com a textura.</summary>
    [ContextMenu("Pré-visualizar fatia SEGUINTE")]
    private void PreviewNextSlice()
    {
        if (slots == null || slots.Length == 0) return;
        previewSlice = (previewSlice + 1) % slots.Length;
        PreviewSliceNow();
    }

    [ContextMenu("Pré-visualizar fatia ANTERIOR")]
    private void PreviewPreviousSlice()
    {
        if (slots == null || slots.Length == 0) return;
        previewSlice = (previewSlice - 1 + slots.Length) % slots.Length;
        PreviewSliceNow();
    }

    [ContextMenu("Repor rotação da roda")]
    private void ResetPreview()
    {
        if (wheelPivot == null || !hasSavedBase) return;
        wheelPivot.localRotation = savedBaseRotation;
        hasSavedBase = false;
        MarkDirty();
    }

    /// <summary>Preenche os números das fatias com 1, 2, 3... pela ordem (útil se mudares o número de fatias).</summary>
    [ContextMenu("Numerar fatias 1, 2, 3...")]
    private void NumberSlices()
    {
        if (slots == null) return;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] == null) slots[i] = new Slot();
            slots[i].number = i + 1;
        }
        MarkDirty();
    }

    private void MarkDirty()
    {
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
        if (wheelPivot != null) UnityEditor.EditorUtility.SetDirty(wheelPivot);
#endif
    }
}