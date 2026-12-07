using UnityEngine;

/// <summary>
/// Marca o zombie como "armored": o ZombieSpawner usa isto para o repor como armored
/// se ele for reciclado (perdido/preso).
///
/// Os stats ficam no próprio prefab:
///   ZombieHealth    -> Max Health, Head Multiplier
///   NavMeshAgent    -> Speed
///   ZombieAnimation -> Move State = Walk
/// </summary>
public class ArmoredZombie : MonoBehaviour
{
}
