using UnityEngine;

public class ZombieSpawnPoint : MonoBehaviour
{
    [Tooltip("Não nasce nenhum zombie aqui se algum jogador de pé estiver mais perto do que isto.")]
    public float minPlayerDistance = 5f;
    [Tooltip("Os zombies nascem espalhados num círculo com este raio.")]
    public float spreadRadius = 1f;

    public bool IsFarFromPlayers() => DistanceToClosestPlayer() >= minPlayerDistance;

    /// <summary>Distância ao jogador de pé mais próximo (infinito se não houver nenhum).</summary>
    public float DistanceToClosestPlayer()
    {
        float best = float.MaxValue;
        foreach (PlayerHealth player in PlayerHealth.All)
        {
            if (player == null || player.IsDowned) continue;
            best = Mathf.Min(best, Vector3.Distance(player.transform.position, transform.position));
        }
        return best;
    }

    private void OnDrawGizmos()
    {
        var zone = GetComponentInParent<SpawnZone>();
        Gizmos.color = zone == null ? Color.magenta                       // magenta = esqueceste-te da zona
                     : Application.isPlaying && zone.IsActive() ? Color.green
                     : Color.white;
        Gizmos.DrawSphere(transform.position + Vector3.up * 0.25f, 0.3f);
        Gizmos.DrawWireSphere(transform.position, spreadRadius);
        Gizmos.DrawRay(transform.position + Vector3.up * 0.25f, transform.forward); // para onde o zombie olha
    }
}