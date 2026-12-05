using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using TMPro;
using UnityEngine.AI;

public class ZombieSpawner : NetworkBehaviour
{
    [Header("Wave Settings")]
    [Tooltip("Index 0 is Wave 1. If wave exceeds list, it uses the last number.")]
    public int[] zombiesPerWave = new int[] { 6, 8, 12, 15, 23, 25, 26, 31 };

    public GameObject zombiePrefab;
    [Tooltip("Prefab do camelo (tem de estar nos Network Prefabs). Vazio = so zombies.")]
    public GameObject camelPrefab;
    [Range(0f, 1f)] public float camelChance = 0.2f;
    public int maxZombiesOnMap = 10;
    public float timeBetweenWaves = 5f;
    [Tooltip("Segundos que os jogadores têm, no fim de cada ronda, para escolher o perk.")]
    public float perkSelectionTime = 15f;
    public float spawnDelay = 1.5f;

    [Header("Spawn Locations & UI")]
    public Transform[] spawnPoints;
    public TextMeshProUGUI waveText;

    [Header("Zombies perdidos (como no COD)")]
    [Tooltip("Mais longe do que isto de TODOS os jogadores = perdido.")]
    public float lostDistance = 45f;
    [Tooltip("Sem caminho até ao jogador e mais longe do que isto = preso (metros).")]
    public float stuckDistance = 12f;
    [Tooltip("Segundos seguidos perdido/preso até ser reposto numa zona ativa.")]
    public float lostTime = 8f;

    private float nextLostCheck;

    // Ronda partilhada: só o servidor escreve, todos leem
    private NetworkVariable<int> currentWave = new NetworkVariable<int>(0);

    private int zombiesLeftToSpawnInWave = 0;
    private float spawnTimer;
    private bool isWaitingForNextWave = false;
    public int CurrentWave => currentWave.Value;

    private List<GameObject> activeZombies = new List<GameObject>();

    public override void OnNetworkSpawn()
    {
        currentWave.OnValueChanged += OnWaveChanged;
        OnWaveChanged(0, currentWave.Value); // para quem entra a meio da partida

        if (IsServer) StartCoroutine(StartNextWave());
    }

    public override void OnNetworkDespawn()
    {
        currentWave.OnValueChanged -= OnWaveChanged;
    }

    private void OnWaveChanged(int oldValue, int newValue)
    {
        if (waveText != null) waveText.text = newValue > 0 ? newValue.ToString() : "";
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void PlayRoundSoundRpc(bool roundStart)
    {
        if (GameAudio.Instance == null) return;
        if (roundStart) GameAudio.Instance.PlayRoundStart();
        else GameAudio.Instance.PlayRoundEnd();
    }
    void Update()
    {
        if (!IsServer) return; // clientes não decidem nada

        activeZombies.RemoveAll(z => z == null);

        if (Time.time >= nextLostCheck)
        {
            nextLostCheck = Time.time + 1f;
            RecycleLostZombies();
        }

        // Começa a ronda seguinte quando a atual está toda limpa
        if (zombiesLeftToSpawnInWave <= 0 && activeZombies.Count == 0 && !isWaitingForNextWave && currentWave.Value > 0)
        {
            StartCoroutine(StartNextWave());
        }

        // Cria zombies ao longo do tempo
        if (zombiesLeftToSpawnInWave > 0 && activeZombies.Count < maxZombiesOnMap && !isWaitingForNextWave)
        {
            spawnTimer += Time.deltaTime;
            if (spawnTimer >= spawnDelay)
            {
                if (SpawnZombie()) zombiesLeftToSpawnInWave--;
                spawnTimer = 0f;
            }
        }
    }

    IEnumerator StartNextWave()
    {
        isWaitingForNextWave = true;

        PlayerPoints[] allPlayers = FindObjectsByType<PlayerPoints>(FindObjectsInactive.Exclude);
        foreach (PlayerPoints player in allPlayers)
        {
            player.CommitPoints();
        }

        // Fim de uma ronda (não na primeira): cura 25%, dá munição e abre a escolha de perks
        bool roundJustEnded = currentWave.Value > 0;
        float wait = timeBetweenWaves;
        if (roundJustEnded)
        {
            PlayRoundSoundRpc(false); // NEW: som de fim de ronda, logo que morre o último zombie

            foreach (PlayerHealth health in FindObjectsByType<PlayerHealth>(FindObjectsSortMode.None))
            {
                health.RespawnIfDead(); // quem sangrou até morrer volta antes da cura/munição/perks

                health.HealRoundEnd();

                // Munição de fim de ronda (só para quem está vivo)
                WeaponManager weapons = health.GetComponent<WeaponManager>();
                if (weapons != null && health.currentHealth.Value > 0f)
                    weapons.GiveRoundEndAmmo();
            }

            if (PerkManager.Instance != null)
            {
                PerkManager.Instance.BeginSelection(perkSelectionTime);
                wait = perkSelectionTime;
            }
        }

        yield return new WaitForSeconds(wait);

        if (GameManager.Instance != null && GameManager.Instance.IsGameOver) yield break;

        // Quem não escolheu recebe um perk ao acaso e o menu fecha
        if (roundJustEnded && PerkManager.Instance != null)
            PerkManager.Instance.EndSelection();

        currentWave.Value++;

        int waveIndex = currentWave.Value - 1; // Wave 1 is Index 0
        if (waveIndex < zombiesPerWave.Length)
            zombiesLeftToSpawnInWave = zombiesPerWave[waveIndex];
        else
            zombiesLeftToSpawnInWave = zombiesPerWave[zombiesPerWave.Length - 1];

        PlayRoundSoundRpc(true);
        isWaitingForNextWave = false;
    }

    private readonly List<ZombieSpawnPoint> candidates = new List<ZombieSpawnPoint>();

    /// <summary>Cria um zombie num ponto de uma zona ativa. Devolve false se não havia onde o pôr.</summary>
    bool SpawnZombie()
    {
        if (zombiePrefab == null) return false;

        ZombieSpawnPoint point = PickSpawnPoint();
        if (point == null) return false;

        // Espalha um pouco e encosta à NavMesh (para não nascer dentro de uma parede)
        Vector2 offset = Random.insideUnitCircle * point.spreadRadius;
        Vector3 spawnPosition = point.transform.position + new Vector3(offset.x, 0f, offset.y);
        if (NavMesh.SamplePosition(spawnPosition, out NavMeshHit hit, 2f, NavMesh.AllAreas))
            spawnPosition = hit.position;

        GameObject prefab = (camelPrefab != null && Random.value < camelChance) ? camelPrefab : zombiePrefab;
        GameObject newZombie = Instantiate(prefab, spawnPosition, point.transform.rotation);
        newZombie.GetComponent<NetworkObject>().Spawn(); // aparece em todos os jogadores
        activeZombies.Add(newZombie);
        return true;
    }

    private ZombieSpawnPoint PickSpawnPoint()
    {
        candidates.Clear();
        foreach (SpawnZone zone in SpawnZone.All)
        {
            if (!zone.IsActive()) continue;
            foreach (ZombieSpawnPoint p in zone.Points)
                if (p != null && p.isActiveAndEnabled && p.IsFarFromPlayers())
                    candidates.Add(p);
        }

        if (candidates.Count > 0)
            return candidates[Random.Range(0, candidates.Count)];

        // Plano B
        ZombieSpawnPoint best = null;
        float bestDist = float.MaxValue;
        foreach (SpawnZone zone in SpawnZone.All)
        {
            if (!zone.IsUnlocked) continue;
            foreach (ZombieSpawnPoint p in zone.Points)
            {
                if (p == null || !p.isActiveAndEnabled) continue;
                float d = p.DistanceToClosestPlayer();
                if (d < bestDist) { bestDist = d; best = p; }
            }
        }

        if (best == null)
            Debug.LogWarning("ZombieSpawner: não há nenhuma SpawnZone desbloqueada com pontos na cena.", this);
        return best;
    }

     private void RecycleLostZombies()
    {
        for (int i = activeZombies.Count - 1; i >= 0; i--)
        {
            GameObject zombie = activeZombies[i];
            var ai = zombie.GetComponent<ZombieAI>();
            if (ai == null) continue;

            if (!IsLost(zombie)) { ai.lostSince = -1f; continue; }     // encontrou o caminho: reset
            if (ai.lostSince < 0f) { ai.lostSince = Time.time; continue; } // começou agora a contar
            if (Time.time - ai.lostSince < lostTime) continue;              // ainda não chegou aos 8 s

            activeZombies.RemoveAt(i);
            zombie.GetComponent<NetworkObject>().Despawn(); // desaparece em todos, sem contar como kill nem dar pontos
            zombiesLeftToSpawnInWave++;                    // o spawner volta a criá-lo numa zona ativa
        }
    }

    private bool IsLost(GameObject zombie)
    {
        var health = zombie.GetComponent<ZombieHealth>();
        if (health != null && health.IsDead) return false;

        float closest = float.MaxValue;
        foreach (PlayerHealth player in PlayerHealth.All)
        {
            if (player == null || player.IsDowned) continue;
            closest = Mathf.Min(closest, Vector3.Distance(player.transform.position, zombie.transform.position));
        }
        if (closest == float.MaxValue) return false; // ninguém de pé (fim de jogo / todos caídos): não mexe

        if (closest > lostDistance) return true;      // ficou para trás

        // Preso: o caminho até ao jogador não está completo e ainda está longe dele
        var agent = zombie.GetComponent<NavMeshAgent>();
        return agent != null && agent.enabled && !agent.pathPending
            && agent.pathStatus != NavMeshPathStatus.PathComplete
            && closest > stuckDistance;
    }
}