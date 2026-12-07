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

    // Ataque com animação (só se o prefab tiver um ZombieAnimation com animações de ataque)
    private ZombieAnimation zombieAnim;
    private bool attacking;
    private bool attackHitDone;
    private float attackHitTime;
    private float attackEndTime;
    private bool moveAnimPlaying = true;

    public override void OnNetworkSpawn()
    {
        agent = GetComponent<NavMeshAgent>();
        zombieAnim = GetComponent<ZombieAnimation>();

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

        // A meio de um ataque: fica parado até a animação acabar (o golpe acontece a meio dela)
        if (attacking)
        {
            UpdateAttack();
            return;
        }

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
            else ResumeMoveAnim(); // à espera do próximo ataque
        }
        else
        {
            ResumeMoveAnim();
            agent.isStopped = false;
            agent.SetDestination(target.transform.position);
        }
    }

    private void Attack()
    {
        nextAttackTime = Time.time + attackCooldown;

        // Sem animações de ataque (ex.: crawler): dano imediato, como antes
        if (zombieAnim == null || !zombieAnim.HasAttackAnimations)
        {
            target.TakeDamage(new DamageInfo { damage = attackDamage });
            return;
        }

        int index = zombieAnim.PickAttack();
        float length = zombieAnim.GetAttackLength(index);

        zombieAnim.PlayAttack(index); // o servidor manda tocar em todas as máquinas
        moveAnimPlaying = false;

        attacking = true;
        attackHitDone = false;
        attackHitTime = Time.time + zombieAnim.GetAttackHitDelay(index);
        attackEndTime = Time.time + length;

        // O cooldown nunca é menor do que a própria animação
        nextAttackTime = Mathf.Max(nextAttackTime, attackEndTime);
    }

    private void UpdateAttack()
    {
        if (agent.isOnNavMesh) agent.isStopped = true;
        FaceTarget();

        if (!attackHitDone && Time.time >= attackHitTime)
        {
            attackHitDone = true;

            // Só acerta se o jogador ainda estiver ao alcance (pode ter fugido ou caído durante o golpe)
            if (target != null && !target.IsDowned && FlatDistanceToTarget() <= attackRange * 1.3f)
                target.TakeDamage(new DamageInfo { damage = attackDamage });
        }

        if (Time.time >= attackEndTime) attacking = false;
    }

    /// <summary>Volta à animação de movimento (Run/Walk/Crawl) depois de um ataque.</summary>
    private void ResumeMoveAnim()
    {
        if (zombieAnim == null || moveAnimPlaying) return;
        moveAnimPlaying = true;
        zombieAnim.PlayMove();
    }

    private float FlatDistanceToTarget()
    {
        Vector3 d = target.transform.position - transform.position;
        d.y = 0f;
        return d.magnitude;
    }

    private void FaceTarget()
    {
        if (target == null) return;
        Vector3 d = target.transform.position - transform.position;
        d.y = 0f;
        if (d.sqrMagnitude < 0.0001f) return;

        Quaternion look = Quaternion.LookRotation(d.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, look, 360f * Time.deltaTime);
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
