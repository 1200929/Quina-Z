using UnityEngine;

public class PlayerSpawnPoint : MonoBehaviour
{
    // Draws a marker in the Scene view so you can see where the spawns are
    void OnDrawGizmos()
    {
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(transform.position, 0.5f);
        Gizmos.DrawRay(transform.position, transform.forward);
    }
}