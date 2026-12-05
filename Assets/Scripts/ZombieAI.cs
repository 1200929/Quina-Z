using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

public class ZombieAI : NetworkBehaviour
{
    [System.NonSerialized] public float lostSince = -1f;
    
    [Header("Stats")]
    public float attackDamage = 30f;
    public float attackRange = 2f;
    public float attackCooldown = 1.5f;

    protected NavMeshAgent agent;
    private PlayerHealth target;
    private float nextRetarget;
    private float nextAttackTime;

    public override void OnNetworkSpawn()
    {
        agent = GetComponent<NavMeshAgent>();

        if (!IsServer)
        {
            // nos clientes quem move o zombie é o NetworkTransform
            agent.enabled = false;
            enabled = false;
        }
    }

    protected virtual void Update()
    {
        if (agent == null || !agent.enabled) return;

        // escolhe o jogador vivo mais próximo, 2 vezes por segundo,
        // ou logo que o alvo atual caia
        if (Time.time >= nextRetarget || (target != null && target.IsDowned))
        {
            target = FindClosestPlayer();
            nextRetarget = Time.time + 0.5f;
        }

        if (target == null)
        {
            // ninguém de pé para perseguir: fica parado
            if (agent.isOnNavMesh) agent.isStopped = true;
            return;
        }

        float distance = Vector3.Distance(transform.position, target.transform.position);

        if (distance <= attackRange)
        {
            agent.isStopped = true;
            if (Time.time >= nextAttackTime) Attack();
        }
        else
        {
            agent.isStopped = false;
            agent.SetDestination(target.transform.position);
        }
    }

    private void Attack()
    {
        nextAttackTime = Time.time + attackCooldown;
        target.TakeDamage(new DamageInfo { damage = attackDamage });
    }

    /// <summary>Jogador mais próximo que não esteja caído.</summary>
    protected PlayerHealth FindClosestPlayer()
    {
        PlayerHealth best = null;
        float bestDist = float.MaxValue;

        foreach (PlayerHealth player in PlayerHealth.All)
        {
            if (player == null || player.IsDowned) continue;

            float d = (player.transform.position - transform.position).sqrMagnitude;
            if (d < bestDist)
            {
                bestDist = d;
                best = player;
            }
        }
        return best;
    }
}