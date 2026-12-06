using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Categoria de um prop. A ordem conta (é o índice dos pesos).</summary>
public enum PropCategory : byte { Default = 0, Ammo = 1, Medicine = 2, Time = 3 }

/// <summary>
/// Um prop gerado. O servidor cria a lista; todos os jogadores (incluindo quem entra a meio)
/// criam os modelos a partir dela, por isso toda a gente vê exatamente o mesmo.
/// </summary>
public struct ChurchPropSpawn : INetworkSerializable, IEquatable<ChurchPropSpawn>
{
    public short model;      // índice na lista de modelos (default, ammo, medicine, time por esta ordem)
    public Vector3 position; // posição da raiz do modelo
    public Vector3 euler;    // rotação extra (graus) aplicada por cima da rotação original do modelo
    public float scale;      // multiplicador da escala original do modelo
    public bool solid;       // true = recebe collider + obstáculo de NavMesh
    public bool floating;    // true = flutua (sobe/desce e roda)

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref model);
        serializer.SerializeValue(ref position);
        serializer.SerializeValue(ref euler);
        serializer.SerializeValue(ref scale);
        serializer.SerializeValue(ref solid);
        serializer.SerializeValue(ref floating);
    }

    public bool Equals(ChurchPropSpawn other) =>
        model == other.model && position == other.position && euler == other.euler &&
        scale == other.scale && solid == other.solid && floating == other.floating;
}

/// <summary>
/// Geração procedimental do interior da igreja (sala mágica). Quando a porta é comprada, olha para o jogador
/// que a abriu: pouca munição → mais props de munição, pouca vida → mais medicina, muito tempo de jogo → mais
/// props "time". Ao fim de 'openDuration' segundos a igreja fecha: os jogadores lá dentro saem, os zombies
/// lá dentro são repostos, os props são apagados e a porta fecha (pode voltar a ser comprada).
/// </summary>
public class ChurchPropGenerator : NetworkBehaviour
{
    [Header("Porta que ativa a geração")]
    public BuyableDoor door;

    [Header("Área da igreja")]
    [Tooltip("Box Colliders que cobrem o interior (o fundo um pouco abaixo do chão, o topo abaixo do teto). São só para edição: o script desliga-os ao arrancar.")]
    public BoxCollider[] areas;
    [Tooltip("Box Colliders onde NÃO pode aparecer nada: centro (roda das armas), caminho da porta, altar...")]
    public BoxCollider[] exclusionZones;
    [Tooltip("Layers do cenário (chão, paredes, pilares, bancos, vigas). Os props não podem atravessar nada nestas layers.")]
    public LayerMask environmentMask = 1; // Default
    [Tooltip("O chão encontrado tem de estar no máximo a esta altura acima do fundo da caixa (evita pôr caixotes em cima dos bancos).")]
    public float floorHeightTolerance = 0.6f;
    [Tooltip("Espaço livre à volta dos spawn points (zombies e jogadores) que estejam dentro da igreja.")]
    public float spawnPointClearance = 1.5f;

    [Header("Fecho automático")]
    [Tooltip("Segundos depois de a porta abrir até a igreja fechar.")]
    public float openDuration = 30f;
    [Tooltip("Para onde vão os jogadores que estão dentro quando a igreja fecha (um ponto por jogador, em ciclo). Vazio = spawn inicial do mapa.")]
    public Transform[] exitPoints;
    [Tooltip("Caixas que contam como 'dentro da igreja' para tirar jogadores e zombies. Vazio = usa as Areas. Põe uma a cobrir a entrada para ninguém ficar preso na porta.")]
    public BoxCollider[] insideZones;
    [Tooltip("Vazio = procura sozinho.")]
    public ZombieSpawner zombieSpawner;

    [Header("Sons")]
    [Tooltip("Relógio. Toca para TODOS os jogadores enquanto a igreja está aberta (acaba no momento em que fecha).")]
    public AudioClip clockSound;
    [Range(0f, 1f)] public float clockVolume = 0.8f;
    [Tooltip("0 = ouve-se igual em todo o mapa (2D). 1 = só perto da igreja (3D).")]
    [Range(0f, 1f)] public float clockSpatialBlend = 0f;
    [Tooltip("Som do teleporte. Só o jogador que é teleportado o ouve.")]
    public AudioClip teleportSound;
    [Range(0f, 1f)] public float teleportVolume = 1f;

    [Header("Modelos por categoria (arrasta os .fbx / prefabs)")]
    public GameObject[] defaultModels;
    public GameObject[] ammoModels;
    public GameObject[] medicineModels;
    public GameObject[] timeModels;

    [Header("Regras especiais (opcional)")]
    [Tooltip("Pendurados na parede, a uma certa altura (ex: relógio de parede).")]
    public GameObject[] wallMounted;
    [Tooltip("No chão ficam sempre encostados a uma parede (ex: escada, vedação, cama, secretária).")]
    public GameObject[] againstWall;
    [Tooltip("Nunca servem de mesa para pôr coisas em cima (ex: baú com tampa curva, canhão).")]
    public GameObject[] neverSurface;
    [Tooltip("Modelos cuja frente é o -Z (ficam de costas para a sala quando encostados à parede). São rodados 180°.")]
    public GameObject[] facesBackwards;

    [Header("Quantidades")]
    [Tooltip("Quantos props tenta pôr no chão.")]
    public int floorProps = 60;
    [Tooltip("Quantos props tenta pôr a flutuar no ar.")]
    public int floatingProps = 90;
    [Tooltip("Quantos props tenta pendurar nas paredes.")]
    public int wallProps = 6;
    [Tooltip("Máximo de objetos pequenos em cima de cada 'mesa' (caixa, barril, mesa...).")]
    public int maxItemsPerSurface = 3;
    [Range(0f, 1f)] public float surfaceFillChance = 0.6f;
    [Tooltip("Tentativas por prop antes de desistir (sem espaço).")]
    public int attemptsPerProp = 30;

    [Header("Flutuar (sala mágica)")]
    [Tooltip("Altura mínima (m) acima do fundo da caixa para um prop flutuar (acima das cabeças).")]
    public float minFloatHeight = 2.2f;
    [Tooltip("Distância mínima (m) ao topo da caixa.")]
    public float topMargin = 0.5f;
    [Tooltip("Espaço livre (m) entre props a flutuar.")]
    public float floatGap = 0.3f;
    [Tooltip("As zonas proibidas também valem no ar (ex: nada a flutuar por cima da roda das armas).")]
    public bool exclusionBlocksFloating = true;
    [Tooltip("Os props a flutuar bloqueiam balas/jogadores? (normalmente não)")]
    public bool floatingColliders = false;
    public Vector2 bobAmplitudeRange = new Vector2(0.1f, 0.35f);
    public Vector2 bobSpeedRange = new Vector2(0.15f, 0.45f);
    public Vector2 spinSpeedRange = new Vector2(4f, 20f);

    [Header("Input do jogador → pesos")]
    [Tooltip("Peso fixo dos props normais (pasta default).")]
    public float defaultWeight = 1f;
    [Tooltip("Peso mínimo de cada tema (ammo/medicine/time) mesmo quando o jogador não precisa.")]
    public float themeBaseWeight = 0.15f;
    [Tooltip("Quanto o peso de um tema sobe quando a necessidade é máxima (1.0).")]
    public float themeBoost = 3f;
    [Tooltip("Com necessidade máxima, este número de props do tema aparece garantido (chão + ar).")]
    public int maxGuaranteedPerTheme = 12;
    [Tooltip("Minutos de jogo para o tema 'time' chegar ao máximo.")]
    public float longPlayMinutes = 20f;

    [Header("Tamanhos")]
    public Vector2 scaleRange = new Vector2(0.9f, 1.1f);
    [Tooltip("Abaixo disto (metros) um modelo é 'pequeno': no chão vai para cima de mesas/caixas.")]
    public float smallItemSize = 0.45f;
    [Tooltip("Altura (m) que um modelo tem de ter para servir de mesa.")]
    public Vector2 surfaceHeightRange = new Vector2(0.35f, 1.3f);
    [Tooltip("Lado mínimo (m) do topo para servir de mesa.")]
    public float minSurfaceSide = 0.35f;
    [Tooltip("Modelos mais altos do que isto são ignorados.")]
    public float maxPropHeight = 3.5f;
    [Tooltip("Modelos mais compridos/largos do que isto são ignorados (ex: ambulância).")]
    public float maxPropFootprint = 4f;
    [Tooltip("Espaço livre entre props no chão, para os jogadores passarem.")]
    public float walkGap = 0.4f;
    public float wallSearchDistance = 5f;
    public float wallMountHeight = 2.2f;

    [Header("Física dos props")]
    public bool addColliders = true;
    [Tooltip("Os zombies contornam os props do chão (NavMeshObstacle com carve).")]
    public bool carveNavMesh = true;

    [Header("Aleatoriedade")]
    [Tooltip("0 = resultado diferente cada jogo. Outro número = sempre igual para os mesmos inputs (bom para testar).")]
    public int fixedSeed = 0;

    [Header("Teste (Play como host → botão direito no componente)")]
    [Range(0f, 1f)] public float testAmmo = 0.2f;
    [Range(0f, 1f)] public float testHealth = 1f;
    public float testMinutes = 5f;

    // ---------------------------------------------------------------- Tipos internos
    private struct Needs { public float ammo, medicine, time; } // 0..1 (1 = precisa muito)

    private class ModelInfo
    {
        public GameObject prefab;
        public PropCategory category;
        public Vector3 center;   // centro dos bounds relativo à raiz (já inclui rotação/escala da raiz)
        public Vector3 extents;  // meio tamanho
        public bool valid, small, surface, wallMounted, againstWall, backwards;
    }

    private struct Footprint // retângulo rodado no plano XZ
    {
        public Vector2 c, ax, az, half;
    }

    private struct Placed
    {
        public int model; public Vector3 root; public float yaw; public float scale; public Footprint fp;
    }

    private struct Sphere
    {
        public Vector3 c; public float r;
    }

    // ---------------------------------------------------------------- Estado
    private NetworkList<ChurchPropSpawn> spawns;
    // Hora do servidor a que a igreja fecha (0 = não está aberta). Todos leem: é o que põe o relógio a tocar.
    private NetworkVariable<double> closeAt = new NetworkVariable<double>(0);

    private List<ModelInfo> models;
    private readonly List<GameObject> spawnedObjects = new List<GameObject>();
    private Transform container;
    private AudioSource clockSource;   // relógio (todos)
    private AudioSource localSource;   // sons só deste PC (teleporte)

    // Só no servidor
    private System.Random rng;
    private bool generated;
    private bool closing;
    private ulong pendingClient = ulong.MaxValue;
    private Coroutine waitRoutine;
    private Coroutine closeRoutine;
    private readonly Dictionary<ulong, double> joinTime = new Dictionary<ulong, double>();
    private readonly List<Placed> floorPlaced = new List<Placed>();
    private readonly List<Footprint> wallPlaced = new List<Footprint>();
    private readonly List<Sphere> volumes = new List<Sphere>(); // chão + ar, para os do ar não atravessarem nada
    private readonly List<Vector3> keepClear = new List<Vector3>();
    private readonly List<ChurchPropSpawn> result = new List<ChurchPropSpawn>();
    private readonly List<int>[] byCategory = { new List<int>(), new List<int>(), new List<int>(), new List<int>() };

    // ---------------------------------------------------------------- Ciclo de vida
    private void Awake()
    {
        spawns = new NetworkList<ChurchPropSpawn>();

        // As caixas servem só para desenhar no editor: não podem bloquear balas nem jogadores
        DisableBoxes(areas);
        DisableBoxes(exclusionZones);
        DisableBoxes(insideZones);

        // Fontes de som criadas aqui, para não teres de adicionar nada no Inspector
        clockSource = gameObject.AddComponent<AudioSource>();
        clockSource.playOnAwake = false;
        clockSource.loop = false;
        clockSource.clip = clockSound;
        clockSource.volume = clockVolume;
        clockSource.spatialBlend = clockSpatialBlend;

        localSource = gameObject.AddComponent<AudioSource>();
        localSource.playOnAwake = false;
        localSource.spatialBlend = 0f; // 2D: só quem foi teleportado, ouve-se "dentro da cabeça"
    }

    private static void DisableBoxes(BoxCollider[] boxes)
    {
        if (boxes == null) return;
        foreach (var b in boxes) if (b != null) b.enabled = false;
    }

    public override void OnNetworkSpawn()
    {
        spawns.OnListChanged += OnSpawnsChanged;
        RebuildAll(); // quem entra a meio vê logo os props

        closeAt.OnValueChanged += OnCloseAtChanged;
        UpdateClock(closeAt.Value); // quem entra a meio ouve o relógio a partir do sítio certo

        if (IsServer)
        {
            double now = NetworkManager.ServerTime.Time;
            foreach (ulong id in NetworkManager.ConnectedClientsIds) joinTime[id] = now;
            NetworkManager.OnClientConnectedCallback += OnClientConnected;
            if (door != null) door.OpenedByServer += OnDoorOpened;
            else Debug.LogWarning("[ChurchProps] Falta ligar a porta (campo Door).", this);
            generated = spawns.Count > 0;
            if (zombieSpawner == null) zombieSpawner = FindAnyObjectByType<ZombieSpawner>();
        }
    }

    public override void OnNetworkDespawn()
    {
        spawns.OnListChanged -= OnSpawnsChanged;
        closeAt.OnValueChanged -= OnCloseAtChanged;
        if (clockSource != null) clockSource.Stop();

        if (IsServer)
        {
            if (NetworkManager != null) NetworkManager.OnClientConnectedCallback -= OnClientConnected;
            if (door != null) door.OpenedByServer -= OnDoorOpened;
        }
        DestroyAll();
    }

    private void OnClientConnected(ulong clientId) => joinTime[clientId] = NetworkManager.ServerTime.Time;

    // ---------------------------------------------------------------- Relógio (todos os PCs)
    private void OnCloseAtChanged(double oldValue, double newValue) => UpdateClock(newValue);

    /// <summary>Começa/para o relógio. O fim do som fica alinhado com o momento em que a igreja fecha.</summary>
    private void UpdateClock(double end)
    {
        if (clockSource == null) return;
        clockSource.Stop();
        if (clockSound == null || end <= 0) return;

        float remaining = (float)(end - NetworkManager.ServerTime.Time);
        if (remaining <= 0f) return;

        clockSource.clip = clockSound;
        clockSource.volume = clockVolume;
        clockSource.spatialBlend = clockSpatialBlend;

        float offset = clockSound.length - remaining; // > 0: já passou tempo (entrou a meio / atraso da rede)
        if (offset >= 0f)
        {
            if (offset >= clockSound.length) return;
            clockSource.time = offset;
            clockSource.Play();
        }
        else
        {
            clockSource.PlayDelayed(-offset); // som mais curto do que o tempo: começa mais tarde para acabar no fecho
        }
    }

    // ---------------------------------------------------------------- Porta aberta (servidor)
    private void OnDoorOpened(ulong clientId)
    {
        if (!IsServer) return;

        StartCloseTimer();

        if (generated) return;
        generated = true;

        if (clientId == NetworkManager.LocalClientId) // foi o host: os dados estão aqui
        {
            GenerateFor(clientId, LocalAmmoFraction());
            return;
        }

        // A munição só existe no PC de cada jogador, por isso o servidor pergunta-lhe
        pendingClient = clientId;
        AskStatsRpc(RpcTarget.Single(clientId, RpcTargetUse.Temp));
        waitRoutine = StartCoroutine(WaitForStats(clientId));
    }

    private void StartCloseTimer()
    {
        closeAt.Value = NetworkManager.ServerTime.Time + openDuration; // todos os PCs começam o relógio
        if (closeRoutine != null) StopCoroutine(closeRoutine);
        closeRoutine = StartCoroutine(CloseWhenTimeIsUp());
    }

    private IEnumerator CloseWhenTimeIsUp()
    {
        while (NetworkManager.ServerTime.Time < closeAt.Value) yield return null;
        yield return CloseChurch();
        closeRoutine = null;
    }

    /// <summary>Fim do tempo: jogadores para fora, zombies repostos, props apagados, porta fechada.</summary>
    private IEnumerator CloseChurch()
    {
        if (closing) yield break;
        closing = true;

        // Se ainda estava à espera dos dados do jogador, já não interessa
        pendingClient = ulong.MaxValue;
        if (waitRoutine != null) { StopCoroutine(waitRoutine); waitRoutine = null; }

        // 1) Jogadores dentro da igreja → pontos de saída
        int moved = 0;
        foreach (PlayerHealth player in PlayerHealth.All)
        {
            if (player == null || !IsInsideChurch(player.transform.position)) continue;

            Transform exit = PickExitPoint(moved);
            Vector3 position = exit != null ? exit.position : Vector3.zero;
            Quaternion rotation = exit != null ? Quaternion.Euler(0f, exit.eulerAngles.y, 0f) : Quaternion.identity;

            // O movimento é do dono (NetworkTransform do jogador): é ele que se teleporta (e ouve o som)
            TeleportRpc(exit != null, position, rotation, RpcTarget.Single(player.OwnerClientId, RpcTargetUse.Temp));
            moved++;
        }

        // 2) Dar tempo ao teleporte antes de fechar a porta (para ninguém ficar dentro do bloqueio)
        yield return new WaitForSeconds(0.5f);

        // 3) Zombies dentro → desaparecem e voltam a nascer noutra zona (como os perdidos)
        int recycled = zombieSpawner != null ? zombieSpawner.RecycleZombiesWhere(IsInsideChurch) : 0;

        // 4) Apagar os props em todos os PCs, parar o relógio e fechar a porta
        int props = spawns.Count;
        spawns.Clear();
        generated = false;
        closeAt.Value = 0;
        if (door != null) door.CloseServer();

        Debug.Log($"[ChurchProps] Igreja fechou: {moved} jogador(es) movido(s), {recycled} zombie(s) reposto(s), {props} prop(s) apagado(s).", this);
        closing = false;
    }

    private Transform PickExitPoint(int index)
    {
        if (exitPoints == null || exitPoints.Length == 0) return null;
        for (int i = 0; i < exitPoints.Length; i++)
        {
            Transform t = exitPoints[(index + i) % exitPoints.Length];
            if (t != null) return t;
        }
        return null;
    }

    /// <summary>Só corre no PC do jogador que é teleportado: move-o e toca o som (só ele ouve).</summary>
    [Rpc(SendTo.SpecifiedInParams)]
    private void TeleportRpc(bool useExit, Vector3 position, Quaternion rotation, RpcParams rpcParams)
    {
        var nm = NetworkManager.Singleton;
        var player = nm != null && nm.LocalClient != null ? nm.LocalClient.PlayerObject : null;
        if (player == null) return;

        if (useExit)
        {
            var cc = player.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            player.transform.SetPositionAndRotation(position, rotation);
            if (cc != null) cc.enabled = true;
        }
        else
        {
            // Sem pontos de saída: volta ao spawn inicial do mapa
            var movement = player.GetComponent<PlayerMovement>();
            if (movement != null) movement.MoveToSpawnPoint();
        }

        if (teleportSound != null && localSource != null)
            localSource.PlayOneShot(teleportSound, teleportVolume);
    }

    /// <summary>Este ponto conta como "dentro da igreja"? (Inside Zones, ou as Areas se estiver vazio)</summary>
    private bool IsInsideChurch(Vector3 position)
    {
        BoxCollider[] zones = insideZones != null && insideZones.Length > 0 ? insideZones : areas;
        if (zones == null) return false;
        foreach (var b in zones)
            if (b != null && InsideBox(b, position)) return true;
        return false;
    }

    // ---------------------------------------------------------------- Input do jogador
    [Rpc(SendTo.SpecifiedInParams)]
    private void AskStatsRpc(RpcParams rpcParams)
    {
        ReportStatsRpc(LocalAmmoFraction());
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void ReportStatsRpc(float ammoFraction, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (sender != pendingClient) return;

        pendingClient = ulong.MaxValue;
        if (waitRoutine != null) { StopCoroutine(waitRoutine); waitRoutine = null; }
        GenerateFor(sender, Mathf.Clamp01(ammoFraction));
    }

    private IEnumerator WaitForStats(ulong clientId)
    {
        yield return new WaitForSecondsRealtime(2f);
        if (pendingClient != clientId) yield break;

        pendingClient = ulong.MaxValue;
        waitRoutine = null;
        Debug.LogWarning("[ChurchProps] O jogador não respondeu: a gerar sem dados de munição.", this);
        GenerateFor(clientId, 1f);
    }

    /// <summary>Munição do jogador local: balas/itens que tem ÷ máximo (armas de fogo e de arremesso). 1 = cheio.</summary>
    private static float LocalAmmoFraction()
    {
        var nm = NetworkManager.Singleton;
        var player = nm != null && nm.LocalClient != null ? nm.LocalClient.PlayerObject : null;
        if (player == null) return 1f;

        var wm = player.GetComponent<WeaponManager>();
        if (wm == null) return 1f;

        int have = 0, max = 0;
        for (int i = 0; i < 8; i++) // GetWeapon devolve null fora do inventário
        {
            Weapon w = wm.GetWeapon(i);
            if (w is WeaponFirearm gun)
            {
                have += gun.AmmoInMagazine + gun.ReserveAmmo;
                max += gun.MagazineSize + gun.MaxReserveAmmo;
            }
            else if (w is WeaponProjectile thrown && thrown.BaseData is ProjectileData data)
            {
                // MaxAmmo é privado no WeaponProjectile: usamos o valor base dos dados
                have += thrown.AmmoInMagazine + thrown.ReserveAmmo;
                max += data.maxAmmo;
            }
        }
        return max > 0 ? Mathf.Clamp01((float)have / max) : 1f;
    }

    private void GenerateFor(ulong clientId, float ammoFraction)
    {
        float health = 1f;
        if (NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client) && client.PlayerObject != null)
        {
            var ph = client.PlayerObject.GetComponent<PlayerHealth>();
            if (ph != null && ph.MaxHealth > 0f) health = Mathf.Clamp01(ph.currentHealth.Value / ph.MaxHealth);
        }

        double joined = joinTime.TryGetValue(clientId, out double t) ? t : 0.0;
        float minutes = (float)((NetworkManager.ServerTime.Time - joined) / 60.0);

        var needs = new Needs
        {
            ammo = 1f - ammoFraction,
            medicine = 1f - health,
            time = longPlayMinutes > 0f ? Mathf.Clamp01(minutes / longPlayMinutes) : 0f
        };

        Debug.Log($"[ChurchProps] Porta aberta pelo jogador {clientId}: munição {ammoFraction:P0}, vida {health:P0}, {minutes:0.0} min de jogo", this);
        RunGeneration(needs);
    }

    // ---------------------------------------------------------------- Geração (servidor)
    private void RunGeneration(Needs needs)
    {
        if (areas == null || areas.Length == 0)
        {
            Debug.LogError("[ChurchProps] Não há caixas em 'Areas'.", this);
            return;
        }

        EnsureModels();
        int seed = fixedSeed != 0 ? fixedSeed : Environment.TickCount;
        rng = new System.Random(seed);
        floorPlaced.Clear();
        wallPlaced.Clear();
        volumes.Clear();
        result.Clear();
        CollectKeepClearPoints();

        float[] w =
        {
            defaultWeight,
            themeBaseWeight + needs.ammo * themeBoost,
            themeBaseWeight + needs.medicine * themeBoost,
            themeBaseWeight + needs.time * themeBoost
        };
        int[] counts = new int[4];
        int floorCount = 0, floatCount = 0, wallCount = 0, surfaceCount = 0;

        // 1) Plano: primeiro os garantidos pelo input, depois aleatórios pelos pesos (-1 = qualquer categoria).
        //    Baralha-se tudo e os primeiros vão para o ar, o resto para o chão.
        var plan = new List<int>();
        AddGuaranteed(plan, PropCategory.Ammo, needs.ammo);
        AddGuaranteed(plan, PropCategory.Medicine, needs.medicine);
        AddGuaranteed(plan, PropCategory.Time, needs.time);
        while (plan.Count < floorProps + floatingProps) plan.Add(-1);
        Shuffle(plan);

        int airSlots = Mathf.RoundToInt(plan.Count * (floatingProps / (float)Mathf.Max(1, floorProps + floatingProps)));

        // O chão primeiro (os do ar depois evitam-nos)
        for (int i = airSlots; i < plan.Count; i++)
        {
            int forced = plan[i];
            int idx;
            if (forced >= 0)
            {
                PropCategory cat = (PropCategory)forced;
                idx = PickModel(w, m => m.category == cat && IsFloorModel(m));
                // Se o tema só tiver coisas pequenas, essas vão para o chão
                if (idx < 0) idx = PickModel(w, m => m.category == cat && m.valid && m.small);
            }
            else idx = PickModel(w, IsFloorModel);

            if (idx >= 0 && TryPlaceOnFloor(idx)) { counts[(int)models[idx].category]++; floorCount++; }
        }

        // 2) Paredes
        for (int i = 0; i < wallProps; i++)
        {
            int idx = PickModel(w, m => m.valid && m.wallMounted);
            if (idx < 0) break;
            if (TryPlaceOnWall(idx)) { counts[(int)models[idx].category]++; wallCount++; }
        }

        // 3) Coisas pequenas em cima das "mesas"
        int placedOnFloor = floorPlaced.Count;
        for (int i = 0; i < placedOnFloor; i++)
        {
            Placed p = floorPlaced[i];
            if (!models[p.model].surface || rng.NextDouble() > surfaceFillChance) continue;
            surfaceCount += FillSurface(p, w, counts);
        }

        // 4) No ar
        for (int i = 0; i < airSlots; i++)
        {
            int forced = plan[i];
            int idx = forced >= 0
                ? PickModel(w, m => m.valid && m.category == (PropCategory)forced)
                : PickModel(w, m => m.valid);
            if (idx >= 0 && TryPlaceFloating(idx)) { counts[(int)models[idx].category]++; floatCount++; }
        }

        // 5) Enviar para todos os jogadores
        spawns.Clear();
        foreach (ChurchPropSpawn s in result) spawns.Add(s);

        Debug.Log($"[ChurchProps] seed {seed} | pesos D {w[0]:0.00} A {w[1]:0.00} M {w[2]:0.00} T {w[3]:0.00} | " +
                  $"default {counts[0]}, ammo {counts[1]}, medicine {counts[2]}, time {counts[3]} | " +
                  $"chão {floorCount}, ar {floatCount}, paredes {wallCount}, em cima de mesas {surfaceCount} (total {result.Count})", this);
    }

    private void AddGuaranteed(List<int> plan, PropCategory category, float need)
    {
        int n = Mathf.FloorToInt(need * maxGuaranteedPerTheme);
        for (int i = 0; i < n; i++) plan.Add((int)category);
    }

    private void Shuffle(List<int> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private static bool IsFloorModel(ModelInfo m) => m.valid && !m.small && !m.wallMounted;

    /// <summary>Escolhe a categoria pelos pesos (só entre as que têm candidatos) e depois um modelo dessa categoria.</summary>
    private int PickModel(float[] weights, Func<ModelInfo, bool> filter)
    {
        float total = 0f;
        for (int c = 0; c < 4; c++)
        {
            byCategory[c].Clear();
            for (int i = 0; i < models.Count; i++)
                if ((int)models[i].category == c && filter(models[i])) byCategory[c].Add(i);
            if (byCategory[c].Count > 0) total += Mathf.Max(0f, weights[c]);
        }
        if (total <= 0f) return -1;

        float r = Rand() * total;
        for (int c = 0; c < 4; c++)
        {
            if (byCategory[c].Count == 0) continue;
            r -= Mathf.Max(0f, weights[c]);
            if (r <= 0f) return byCategory[c][rng.Next(byCategory[c].Count)];
        }
        for (int c = 3; c >= 0; c--)
            if (byCategory[c].Count > 0) return byCategory[c][rng.Next(byCategory[c].Count)];
        return -1;
    }

    private bool TryPlaceOnFloor(int idx)
    {
        ModelInfo m = models[idx];
        for (int a = 0; a < attemptsPerProp; a++)
        {
            float s = RandomRange(scaleRange.x, scaleRange.y);
            Vector2 c;
            float yaw, floorY;

            if (m.againstWall)
            {
                if (!FindWall(1f, out Vector3 hit, out Vector3 normal, out floorY)) continue;
                yaw = Mathf.Atan2(normal.x, normal.z) * Mathf.Rad2Deg; // frente do modelo (+Z) virada para a sala
                if (m.backwards) yaw += 180f;
                Vector3 centre = hit + normal * (m.extents.z * s + 0.03f);
                c = new Vector2(centre.x, centre.z);
                if (!FloorAt(new Vector3(c.x, floorY + 1f, c.y), 1.5f, out float y2) || Mathf.Abs(y2 - floorY) > 0.3f) continue;
                floorY = y2;
            }
            else
            {
                if (!RandomFloorPoint(out Vector3 p)) continue;
                c = new Vector2(p.x, p.z);
                floorY = p.y;
                yaw = RandomRange(0f, 360f); // completamente aleatório
            }

            Footprint fp = MakeFootprint(c, yaw, m.extents, s);
            if (!FootprintIsFree(fp, floorY, walkGap)) continue;

            Quaternion yawRot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 worldCenter = new Vector3(c.x, floorY + m.extents.y * s, c.y);
            if (HitsEnvironment(worldCenter, m.extents * s, yawRot, 0.05f)) continue;

            Vector3 root = RootFromCenter(m, worldCenter, yawRot, s);
            root.y = floorY - (m.center.y - m.extents.y) * s; // base do modelo assente no chão
            AddResult(idx, root, new Vector3(0f, yaw, 0f), s, !m.small, false);
            floorPlaced.Add(new Placed { model = idx, root = root, yaw = yaw, scale = s, fp = fp });
            volumes.Add(new Sphere { c = worldCenter, r = m.extents.magnitude * s });
            return true;
        }
        return false;
    }

    private bool TryPlaceOnWall(int idx)
    {
        ModelInfo m = models[idx];
        for (int a = 0; a < attemptsPerProp; a++)
        {
            float s = RandomRange(scaleRange.x, scaleRange.y);
            if (!FindWall(wallMountHeight, out Vector3 hit, out Vector3 normal, out float floorY)) continue;

            float yaw = Mathf.Atan2(normal.x, normal.z) * Mathf.Rad2Deg;
            if (m.backwards) yaw += 180f;
            Quaternion yawRot = Quaternion.Euler(0f, yaw, 0f);

            Vector3 centre = hit + normal * (m.extents.z * s + 0.02f);
            centre.y = floorY + wallMountHeight;
            if (!InsideAnyArea(centre)) continue;

            Footprint fp = MakeFootprint(new Vector2(centre.x, centre.z), yaw, m.extents, s);
            if (TouchesExclusion(fp)) continue;

            bool clash = false;
            foreach (Footprint other in wallPlaced)
                if (Overlap(Grow(fp, 0.5f), other)) { clash = true; break; }
            if (clash) continue;

            if (HitsEnvironment(centre, m.extents * s, yawRot, 0f)) continue;

            // A parede tem de continuar atrás do modelo (não pendurar por cima de uma porta/janela)
            Vector3 probe = centre + Vector3.up * (m.extents.y * s * 0.8f);
            if (!Physics.Raycast(probe, -normal, m.extents.z * s + 0.3f, environmentMask, QueryTriggerInteraction.Ignore)) continue;

            Vector3 root = RootFromCenter(m, centre, yawRot, s);
            AddResult(idx, root, new Vector3(0f, yaw, 0f), s, false, false);
            wallPlaced.Add(fp);
            volumes.Add(new Sphere { c = centre, r = m.extents.magnitude * s });
            return true;
        }
        return false;
    }

    /// <summary>Põe objetos pequenos em cima de uma "mesa". Devolve quantos pôs.</summary>
    private int FillSurface(Placed surface, float[] w, int[] counts)
    {
        ModelInfo sm = models[surface.model];
        float topY = surface.root.y + (sm.center.y + sm.extents.y) * surface.scale;
        int wanted = 1 + rng.Next(Mathf.Max(1, maxItemsPerSurface));
        var onTop = new List<Footprint>();
        int placed = 0;

        for (int k = 0; k < wanted; k++)
        {
            int idx = PickModel(w, m => m.valid && m.small);
            if (idx < 0) return placed;
            ModelInfo m = models[idx];

            for (int a = 0; a < 8; a++)
            {
                float s = RandomRange(scaleRange.x, scaleRange.y);
                float yaw = RandomRange(0f, 360f);
                float radius = Mathf.Max(m.extents.x, m.extents.z) * s;
                float freeX = surface.fp.half.x - radius - 0.03f;
                float freeZ = surface.fp.half.y - radius - 0.03f;
                if (freeX < 0f || freeZ < 0f) break; // não cabe nesta mesa

                Vector2 c = surface.fp.c + surface.fp.ax * RandomRange(-freeX, freeX) + surface.fp.az * RandomRange(-freeZ, freeZ);
                Footprint fp = MakeFootprint(c, yaw, m.extents, s);

                bool clash = false;
                foreach (Footprint other in onTop)
                    if (Overlap(fp, other)) { clash = true; break; }
                if (clash) continue;

                Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
                Vector3 centre = new Vector3(c.x, topY + m.extents.y * s + 0.005f, c.y);
                Vector3 root = RootFromCenter(m, centre, rot, s);
                AddResult(idx, root, new Vector3(0f, yaw, 0f), s, false, false);
                onTop.Add(fp);
                counts[(int)m.category]++;
                placed++;
                break;
            }
        }
        return placed;
    }

    /// <summary>Prop a flutuar num ponto aleatório do volume, com rotação 3D aleatória.</summary>
    private bool TryPlaceFloating(int idx)
    {
        ModelInfo m = models[idx];
        for (int a = 0; a < attemptsPerProp; a++)
        {
            float s = RandomRange(scaleRange.x, scaleRange.y);
            float radius = m.extents.magnitude * s; // esfera que envolve o modelo em qualquer rotação

            BoxCollider box = RandomArea();
            if (box == null) return false;

            // Altura em coordenadas locais da caixa: entre (fundo + minFloatHeight) e (topo - topMargin)
            float scaleY = Mathf.Max(0.0001f, Mathf.Abs(box.transform.lossyScale.y));
            float bottom = box.center.y - box.size.y * 0.5f;
            float top = box.center.y + box.size.y * 0.5f;
            float minY = bottom + (minFloatHeight + radius) / scaleY;
            float maxY = top - (topMargin + radius) / scaleY;
            if (maxY <= minY) continue; // caixa baixa demais para este modelo

            Vector3 local = new Vector3(
                box.center.x + (Rand() - 0.5f) * box.size.x,
                RandomRange(minY, maxY),
                box.center.z + (Rand() - 0.5f) * box.size.z);
            Vector3 centre = box.transform.TransformPoint(local);

            if (exclusionBlocksFloating)
            {
                Footprint around = MakeFootprint(new Vector2(centre.x, centre.z), 0f, new Vector3(radius, 0f, radius), 1f);
                if (TouchesExclusion(around)) continue;
            }

            Quaternion rot = RandomRotation();
            if (Physics.CheckBox(centre, m.extents * s, rot, environmentMask, QueryTriggerInteraction.Ignore)) continue; // vigas, paredes, teto

            bool clash = false;
            foreach (Sphere other in volumes)
                if ((other.c - centre).sqrMagnitude < Sq(other.r + radius + floatGap)) { clash = true; break; }
            if (clash) continue;

            Vector3 root = RootFromCenter(m, centre, rot, s);
            AddResult(idx, root, rot.eulerAngles, s, floatingColliders, true);
            volumes.Add(new Sphere { c = centre, r = radius });
            return true;
        }
        return false;
    }

    private void AddResult(int idx, Vector3 root, Vector3 euler, float scale, bool solid, bool floating)
    {
        result.Add(new ChurchPropSpawn
        {
            model = (short)idx, position = root, euler = euler, scale = scale, solid = solid, floating = floating
        });
    }

    private void CollectKeepClearPoints()
    {
        keepClear.Clear();
        foreach (var z in FindObjectsByType<ZombieSpawnPoint>(FindObjectsSortMode.None))
            if (InsideAnyArea(z.transform.position + Vector3.up * 0.1f)) keepClear.Add(z.transform.position);
        foreach (var p in FindObjectsByType<PlayerSpawnPoint>(FindObjectsSortMode.None))
            if (InsideAnyArea(p.transform.position + Vector3.up * 0.1f)) keepClear.Add(p.transform.position);
    }

    // ---------------------------------------------------------------- Testes de espaço
    private bool FootprintIsFree(Footprint fp, float floorY, float gap)
    {
        // 1) Os 4 cantos dentro da igreja
        foreach (Vector2 corner in Corners(fp))
            if (!InsideAnyArea(new Vector3(corner.x, floorY + 0.1f, corner.y))) return false;

        // 2) Fora das zonas proibidas
        if (TouchesExclusion(fp)) return false;

        // 3) Longe dos spawn points
        foreach (Vector3 sp in keepClear)
            if (InsideFootprint(fp, new Vector2(sp.x, sp.z), spawnPointClearance)) return false;

        // 4) Não sobrepõe outros props (com espaço para passar)
        Footprint grown = Grow(fp, gap * 0.5f);
        foreach (Placed p in floorPlaced)
            if (Overlap(grown, Grow(p.fp, gap * 0.5f))) return false;

        return true;
    }

    private bool HitsEnvironment(Vector3 center, Vector3 half, Quaternion rot, float lift)
    {
        Vector3 h = new Vector3(Mathf.Max(0.01f, half.x - 0.03f), Mathf.Max(0.01f, half.y - lift), Mathf.Max(0.01f, half.z - 0.03f));
        return Physics.CheckBox(center + Vector3.up * lift, h, rot, environmentMask, QueryTriggerInteraction.Ignore);
    }

    private bool RandomFloorPoint(out Vector3 point)
    {
        point = default;
        BoxCollider box = RandomArea();
        if (box == null) return false;

        Vector3 local = box.center + Vector3.Scale(box.size, new Vector3(Rand() - 0.5f, 0.5f, Rand() - 0.5f)); // topo da caixa
        Vector3 top = box.transform.TransformPoint(local);
        float height = Mathf.Abs(box.size.y * box.transform.lossyScale.y);
        if (!FloorAt(top, height + 0.5f, out float y)) return false;

        float bottomY = box.transform.TransformPoint(box.center - Vector3.up * box.size.y * 0.5f).y;
        if (y > bottomY + floorHeightTolerance) return false; // bateu em cima de um banco/mesa/viga, não no chão

        point = new Vector3(top.x, y, top.z);
        return InsideAnyArea(point + Vector3.up * 0.1f);
    }

    private bool FloorAt(Vector3 from, float distance, out float y)
    {
        y = 0f;
        if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, distance, environmentMask, QueryTriggerInteraction.Ignore)) return false;
        if (hit.normal.y < 0.75f) return false; // inclinado demais
        y = hit.point.y;
        return true;
    }

    private bool FindWall(float probeHeight, out Vector3 hitPoint, out Vector3 normal, out float floorY)
    {
        hitPoint = default; normal = default; floorY = 0f;
        if (!RandomFloorPoint(out Vector3 p)) return false;
        floorY = p.y;

        float angle = Rand() * Mathf.PI * 2f;
        Vector3 dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        if (!Physics.Raycast(p + Vector3.up * probeHeight, dir, out RaycastHit hit, wallSearchDistance, environmentMask, QueryTriggerInteraction.Ignore))
            return false;
        if (Mathf.Abs(hit.normal.y) > 0.3f) return false; // não é uma parede

        normal = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
        hitPoint = new Vector3(hit.point.x, p.y, hit.point.z);
        return true;
    }

    private BoxCollider RandomArea()
    {
        float total = 0f;
        foreach (var b in areas) if (b != null) total += AreaSize(b);
        if (total <= 0f) return null;

        float r = Rand() * total;
        BoxCollider last = null;
        foreach (var b in areas)
        {
            if (b == null) continue;
            last = b;
            r -= AreaSize(b);
            if (r <= 0f) return b;
        }
        return last;
    }

    private static float AreaSize(BoxCollider b)
    {
        Vector3 s = Vector3.Scale(b.size, b.transform.lossyScale);
        return Mathf.Abs(s.x * s.z);
    }

    private bool InsideAnyArea(Vector3 p)
    {
        foreach (var b in areas) if (b != null && InsideBox(b, p)) return true;
        return false;
    }

    private static bool InsideBox(BoxCollider b, Vector3 p)
    {
        Vector3 l = b.transform.InverseTransformPoint(p) - b.center;
        Vector3 h = b.size * 0.5f;
        return Mathf.Abs(l.x) <= h.x && Mathf.Abs(l.y) <= h.y && Mathf.Abs(l.z) <= h.z;
    }

    private bool TouchesExclusion(Footprint fp)
    {
        if (exclusionZones == null) return false;
        foreach (var b in exclusionZones)
            if (b != null && Overlap(fp, BoxFootprint(b))) return true;
        return false;
    }

    // ---------------------------------------------------------------- Geometria
    private static Footprint MakeFootprint(Vector2 c, float yaw, Vector3 extents, float s)
    {
        Quaternion q = Quaternion.Euler(0f, yaw, 0f);
        Vector3 r = q * Vector3.right, f = q * Vector3.forward;
        return new Footprint
        {
            c = c,
            ax = new Vector2(r.x, r.z),
            az = new Vector2(f.x, f.z),
            half = new Vector2(extents.x * s, extents.z * s)
        };
    }

    private static Footprint BoxFootprint(BoxCollider b)
    {
        Vector3 c = b.transform.TransformPoint(b.center);
        Vector3 r = b.transform.right, f = b.transform.forward, ls = b.transform.lossyScale;
        return new Footprint
        {
            c = new Vector2(c.x, c.z),
            ax = new Vector2(r.x, r.z).normalized,
            az = new Vector2(f.x, f.z).normalized,
            half = new Vector2(Mathf.Abs(b.size.x * ls.x) * 0.5f, Mathf.Abs(b.size.z * ls.z) * 0.5f)
        };
    }

    private static Footprint Grow(Footprint fp, float amount)
    {
        fp.half += new Vector2(amount, amount);
        return fp;
    }

    private static Vector2[] Corners(Footprint fp)
    {
        Vector2 x = fp.ax * fp.half.x, z = fp.az * fp.half.y;
        return new[] { fp.c + x + z, fp.c + x - z, fp.c - x + z, fp.c - x - z };
    }

    private static bool InsideFootprint(Footprint fp, Vector2 p, float margin)
    {
        Vector2 d = p - fp.c;
        return Mathf.Abs(Vector2.Dot(d, fp.ax)) <= fp.half.x + margin &&
               Mathf.Abs(Vector2.Dot(d, fp.az)) <= fp.half.y + margin;
    }

    /// <summary>Teste dos eixos separadores entre dois retângulos rodados.</summary>
    private static bool Overlap(Footprint a, Footprint b)
    {
        Vector2 d = b.c - a.c;
        Vector2[] axes = { a.ax, a.az, b.ax, b.az };
        foreach (Vector2 axis in axes)
        {
            float ra = a.half.x * Mathf.Abs(Vector2.Dot(a.ax, axis)) + a.half.y * Mathf.Abs(Vector2.Dot(a.az, axis));
            float rb = b.half.x * Mathf.Abs(Vector2.Dot(b.ax, axis)) + b.half.y * Mathf.Abs(Vector2.Dot(b.az, axis));
            if (Mathf.Abs(Vector2.Dot(d, axis)) > ra + rb) return false;
        }
        return true;
    }

    /// <summary>Posição da raiz do modelo para que o CENTRO dos bounds fique em 'centre' (o pivot pode não estar no centro).</summary>
    private static Vector3 RootFromCenter(ModelInfo m, Vector3 centre, Quaternion rot, float s)
    {
        return centre - rot * (m.center * s);
    }

    /// <summary>Rotação 3D uniformemente aleatória (usa o rng da geração, para a seed funcionar).</summary>
    private Quaternion RandomRotation()
    {
        float u1 = Rand(), u2 = Rand() * Mathf.PI * 2f, u3 = Rand() * Mathf.PI * 2f;
        float a = Mathf.Sqrt(1f - u1), b = Mathf.Sqrt(u1);
        return new Quaternion(a * Mathf.Sin(u2), a * Mathf.Cos(u2), b * Mathf.Sin(u3), b * Mathf.Cos(u3));
    }

    private static float Sq(float x) => x * x;
    private float Rand() => (float)rng.NextDouble();
    private float RandomRange(float a, float b) => a + (b - a) * Rand();

    // ---------------------------------------------------------------- Modelos
    private void EnsureModels()
    {
        if (models != null) return;
        models = new List<ModelInfo>();
        AddModels(defaultModels, PropCategory.Default);
        AddModels(ammoModels, PropCategory.Ammo);
        AddModels(medicineModels, PropCategory.Medicine);
        AddModels(timeModels, PropCategory.Time);
    }

    private void AddModels(GameObject[] list, PropCategory category)
    {
        if (list == null) return;
        foreach (GameObject prefab in list)
        {
            var m = new ModelInfo { prefab = prefab, category = category };
            models.Add(m); // mesmo se for inválido, para os índices serem iguais em todos os PCs
            if (prefab == null || !ComputeBounds(prefab, out Bounds b)) continue;

            m.center = b.center;
            m.extents = b.extents;
            Vector3 size = b.size;
            float footprint = Mathf.Max(size.x, size.z);

            m.wallMounted = InList(wallMounted, prefab);
            m.againstWall = InList(againstWall, prefab);
            m.backwards = InList(facesBackwards, prefab);
            m.valid = size.y > 0.01f && size.y <= maxPropHeight && footprint <= maxPropFootprint;
            m.small = !m.wallMounted && !m.againstWall && footprint <= smallItemSize && size.y <= smallItemSize;
            m.surface = !m.small && !m.wallMounted && !InList(neverSurface, prefab)
                        && size.y >= surfaceHeightRange.x && size.y <= surfaceHeightRange.y
                        && Mathf.Min(size.x, size.z) >= minSurfaceSide;

            if (!m.valid)
                Debug.LogWarning($"[ChurchProps] '{prefab.name}' ignorado: {size.x:0.0} x {size.y:0.0} x {size.z:0.0} m (grande demais ou sem mesh).", prefab);
        }
    }

    private static bool InList(GameObject[] list, GameObject go) => list != null && Array.IndexOf(list, go) >= 0;

    /// <summary>Bounds de todas as meshes, relativos à raiz (inclui a rotação/escala da raiz, como o .fbx vem).</summary>
    private static bool ComputeBounds(GameObject prefab, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        Vector3 rootPos = prefab.transform.position;

        foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            if (mf.sharedMesh != null) Encapsulate(ref bounds, ref any, mf.transform.localToWorldMatrix, mf.sharedMesh.bounds, rootPos);
        foreach (SkinnedMeshRenderer sk in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (sk.sharedMesh != null) Encapsulate(ref bounds, ref any, sk.transform.localToWorldMatrix, sk.sharedMesh.bounds, rootPos);

        return any;
    }

    private static void Encapsulate(ref Bounds b, ref bool any, Matrix4x4 m, Bounds local, Vector3 rootPos)
    {
        Vector3 c = local.center, e = local.extents;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
            Vector3 p = m.MultiplyPoint3x4(corner) - rootPos;
            if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
            else b.Encapsulate(p);
        }
    }

    // ---------------------------------------------------------------- Criar os modelos (todos os PCs)
    private void OnSpawnsChanged(NetworkListEvent<ChurchPropSpawn> e)
    {
        if (e.Type == NetworkListEvent<ChurchPropSpawn>.EventType.Add) Create(e.Value);
        else RebuildAll();
    }

    private void RebuildAll()
    {
        DestroyAll();
        for (int i = 0; i < spawns.Count; i++) Create(spawns[i]);
    }

    private void DestroyAll()
    {
        foreach (GameObject go in spawnedObjects) if (go != null) Destroy(go);
        spawnedObjects.Clear();
    }

    private void Create(ChurchPropSpawn s)
    {
        EnsureModels();
        if (s.model < 0 || s.model >= models.Count) return;
        ModelInfo m = models[s.model];
        if (m.prefab == null) return;

        if (container == null) container = new GameObject("ChurchProps (gerado)").transform;

        Quaternion extra = Quaternion.Euler(s.euler);
        Transform parent = container;

        if (s.floating)
        {
            // Pivot no CENTRO do modelo, para rodar sobre si próprio (o pivot do .fbx pode estar num canto)
            var pivot = new GameObject(m.prefab.name + " (flutua)");
            pivot.transform.SetParent(container, false);
            pivot.transform.position = s.position + extra * (m.center * s.scale);

            // Valores da animação a partir da posição: iguais em todos os PCs
            var r = new System.Random(s.position.GetHashCode() ^ s.model);
            var floater = pivot.AddComponent<FloatingProp>();
            floater.bobAmplitude = Mathf.Lerp(bobAmplitudeRange.x, bobAmplitudeRange.y, (float)r.NextDouble());
            floater.bobSpeed = Mathf.Lerp(bobSpeedRange.x, bobSpeedRange.y, (float)r.NextDouble());
            floater.spinSpeed = Mathf.Lerp(spinSpeedRange.x, spinSpeedRange.y, (float)r.NextDouble()) * (r.NextDouble() < 0.5 ? -1f : 1f);
            floater.spinAxis = new Vector3((float)r.NextDouble() - 0.5f, 1f, (float)r.NextDouble() - 0.5f).normalized;
            floater.phase = (float)r.NextDouble() * Mathf.PI * 2f;

            spawnedObjects.Add(pivot);
            parent = pivot.transform;
        }

        GameObject go = Instantiate(m.prefab, s.position, extra * m.prefab.transform.rotation, parent);
        go.transform.localScale = m.prefab.transform.localScale * s.scale;

        // Alguns modelos do Sketchfab trazem câmaras/luzes lá dentro
        foreach (Camera cam in go.GetComponentsInChildren<Camera>(true)) cam.enabled = false;
        foreach (Light lightComp in go.GetComponentsInChildren<Light>(true)) lightComp.enabled = false;
        foreach (AudioListener listener in go.GetComponentsInChildren<AudioListener>(true)) listener.enabled = false;
        if (!s.floating) spawnedObjects.Add(go); // os que flutuam são apagados com o pivot

        if (!s.solid) return;

        Vector3 center = m.center * s.scale, size = m.extents * 2f * s.scale;

        if (s.floating)
        {
            // Collider dentro do modelo, para acompanhar a animação
            if (addColliders && go.GetComponentInChildren<Collider>() == null)
            {
                var col = new GameObject("collider");
                col.transform.SetParent(parent, false);
                col.transform.SetPositionAndRotation(s.position, extra);
                var bc = col.AddComponent<BoxCollider>();
                bc.center = center;
                bc.size = size;
            }
            return;
        }

        if (!addColliders && !carveNavMesh) return;

        // Chão: collider/obstáculo numa caixa à parte, alinhada com o modelo
        var blockerObj = new GameObject(go.name + " (collider)");
        blockerObj.transform.SetParent(container, false);
        blockerObj.transform.SetPositionAndRotation(s.position, extra);

        if (addColliders && go.GetComponentInChildren<Collider>() == null)
        {
            var bc = blockerObj.AddComponent<BoxCollider>();
            bc.center = center;
            bc.size = size;
        }
        if (carveNavMesh)
        {
            var obstacle = blockerObj.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = center;
            obstacle.size = size;
            obstacle.carving = true;
            obstacle.carveOnlyStationary = true;
        }
        spawnedObjects.Add(blockerObj);
    }

    // ---------------------------------------------------------------- Teste no editor
    [ContextMenu("Testar geração (em Play, como host)")]
    private void TestGenerate()
    {
        if (!IsServer) { Debug.LogWarning("[ChurchProps] Entra em Play como Host primeiro.", this); return; }

        var n = new Needs
        {
            ammo = 1f - testAmmo,
            medicine = 1f - testHealth,
            time = longPlayMinutes > 0f ? Mathf.Clamp01(testMinutes / longPlayMinutes) : 0f
        };
        Debug.Log($"[ChurchProps] TESTE: munição {testAmmo:P0}, vida {testHealth:P0}, {testMinutes:0} min", this);
        StartCoroutine(Regenerate(n));
    }

    [ContextMenu("Limpar props (em Play, como host)")]
    private void TestClear()
    {
        if (!IsServer) return;
        spawns.Clear();
        generated = false;
    }

    [ContextMenu("Fechar a igreja agora (em Play, como host)")]
    private void TestCloseNow()
    {
        if (!IsServer) return;
        if (closeRoutine != null) { StopCoroutine(closeRoutine); closeRoutine = null; }
        StartCoroutine(CloseChurch());
    }

    private IEnumerator Regenerate(Needs n)
    {
        spawns.Clear();
        yield return null;                     // os colliders antigos desaparecem no fim do frame
        yield return new WaitForFixedUpdate();
        generated = true;
        RunGeneration(n);
    }

    // ---------------------------------------------------------------- Gizmos
    private void OnDrawGizmos()
    {
        DrawBoxes(areas, new Color(0f, 0.8f, 1f));            // azul = onde pode gerar
        DrawBoxes(exclusionZones, new Color(1f, 0.2f, 0.2f));   // vermelho = proibido
        DrawBoxes(insideZones, new Color(1f, 0.85f, 0f));       // amarelo = conta como "dentro"

        if (exitPoints == null) return;
        Gizmos.color = Color.green;                             // verde = saída dos jogadores
        foreach (Transform t in exitPoints)
        {
            if (t == null) continue;
            Gizmos.DrawWireSphere(t.position + Vector3.up * 0.5f, 0.5f);
            Gizmos.DrawRay(t.position + Vector3.up * 0.5f, t.forward * 1.5f);
        }
    }

    private static void DrawBoxes(BoxCollider[] boxes, Color color)
    {
        if (boxes == null) return;
        foreach (var b in boxes)
        {
            if (b == null) continue;
            Gizmos.matrix = b.transform.localToWorldMatrix;
            Gizmos.color = new Color(color.r, color.g, color.b, 0.08f);
            Gizmos.DrawCube(b.center, b.size);
            Gizmos.color = color;
            Gizmos.DrawWireCube(b.center, b.size);
        }
        Gizmos.matrix = Matrix4x4.identity;
    }
}