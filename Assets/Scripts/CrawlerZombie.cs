using UnityEngine;

/// <summary>
/// Marca o zombie como "crawler": o ZombieSpawner usa isto para o repor como crawler
/// se ele for reciclado (perdido/preso).
///
/// Os stats ficam no próprio prefab:
///   NavMeshAgent    -> Speed
///   ZombieAnimation -> Move State = Crawl, Attack States vazio
/// </summary>
public class CrawlerZombie : MonoBehaviour
{
}
