using System;
using System.Collections.Generic;
using UnityEngine;


public class SpawnZone : MonoBehaviour
{
    [Tooltip("Desbloqueia quando QUALQUER uma destas portas abrir.")]
    public BuyableDoor[] unlockDoors;

    [Tooltip("Zonas ligadas Adjacentes.")]
    public SpawnZone[] adjacentZones;

    public static readonly List<SpawnZone> All = new List<SpawnZone>();

    private BoxCollider[] areas;
    private ZombieSpawnPoint[] points;
    public ZombieSpawnPoint[] Points => points;

    private void Awake()
    {
        areas = GetComponents<BoxCollider>();
        points = GetComponentsInChildren<ZombieSpawnPoint>(true);
        if (areas.Length == 0)
            Debug.LogWarning($"SpawnZone '{name}' não tem BoxCollider: nunca vai detetar jogadores.", this);
    }

    private void OnEnable() => All.Add(this);
    private void OnDisable() => All.Remove(this);

    // ---------------------------------------------------------------- Regras
    /// <summary>Sem portas = sempre. Com portas = basta uma estar aberta.</summary>
    public bool IsUnlocked
    {
        get
        {
            if (unlockDoors == null || unlockDoors.Length == 0) return true;
            foreach (BuyableDoor door in unlockDoors)
                if (door != null && door.IsOpen) return true;
            return false;
        }
    }

    // Verificar se algum jogador está dentro da zona
    public bool HasPlayerInside()
    {
        foreach (PlayerHealth player in PlayerHealth.All)
            if (player != null && !player.IsDowned && Contains(player.transform.position))
                return true;
        return false;
    }

    /// <summary>Desbloqueada e (ocupada, ou vizinha de uma zona ocupada).</summary>
    public bool IsActive()
    {
        if (!IsUnlocked) return false;
        if (HasPlayerInside()) return true;

        foreach (SpawnZone other in All)
            if (other != this && IsNeighbour(other) && other.HasPlayerInside())
                return true;
        return false;
    }

    /// <summary>Vizinhas se qualquer uma das duas tiver a outra na lista.</summary>
    public bool IsNeighbour(SpawnZone other) =>
        (adjacentZones != null && Array.IndexOf(adjacentZones, other) >= 0) ||
        (other.adjacentZones != null && Array.IndexOf(other.adjacentZones, this) >= 0);

    /// <summary>O ponto está dentro de alguma das caixas da zona? (funciona com caixas rodadas/escaladas)</summary>
    public bool Contains(Vector3 worldPos)
    {
        if (areas == null) return false;
        foreach (BoxCollider box in areas)
        {
            Vector3 local = box.transform.InverseTransformPoint(worldPos) - box.center;
            Vector3 half = box.size * 0.5f;
            if (Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z)
                return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- Gizmos
    // Verde = ativa | amarelo = desbloqueada | vermelho = bloqueada por porta | linhas azuis = vizinhas
    private void OnDrawGizmos()
    {
        bool playing = Application.isPlaying;
        bool unlocked = playing ? IsUnlocked : (unlockDoors == null || unlockDoors.Length == 0);
        Color c = !unlocked ? Color.red : (playing && IsActive()) ? Color.green : Color.yellow;

        foreach (BoxCollider box in GetComponents<BoxCollider>())
        {
            Gizmos.matrix = box.transform.localToWorldMatrix;
            Gizmos.color = new Color(c.r, c.g, c.b, 0.08f);
            Gizmos.DrawCube(box.center, box.size);
            Gizmos.color = c;
            Gizmos.DrawWireCube(box.center, box.size);
        }
        Gizmos.matrix = Matrix4x4.identity;

        if (adjacentZones == null) return;
        Gizmos.color = Color.cyan;
        foreach (SpawnZone z in adjacentZones)
            if (z != null) Gizmos.DrawLine(transform.position, z.transform.position);
    }
}