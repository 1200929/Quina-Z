using UnityEngine;

/// <summary>
/// Marca o zombie como "armored" (o ZombieSpawner usa isto para o repor se ele for reciclado)
/// e ajusta a animação à velocidade mais baixa, para os pés não deslizarem.
///
/// Os stats ficam no próprio prefab:
///   ZombieHealth  -> Max Health, Head Multiplier
///   NavMeshAgent  -> Speed
/// </summary>
public class ArmoredZombie : MonoBehaviour
{
    [Tooltip("Velocidade da animação de andar. Regra: Speed do NavMeshAgent do armored / Speed do zombie normal (3.5).")]
    [Range(0.3f, 1f)] public float animationSpeed = 0.65f;

    private void Awake()
    {
        // Corre em todas as máquinas (a animação não depende do agente, que nos clientes está desligado)
        foreach (Animator anim in GetComponentsInChildren<Animator>())
            anim.speed = animationSpeed;
    }
}
