using System.Collections.Generic;
using UnityEngine;


public class PointsZone : MonoBehaviour
{
    [Tooltip("Multiplicador dos pontos ganhos dentro desta zona (2 = dobro, 0.5 = metade).")]
    [Min(0f)] public float multiplier = 2f;
    [Tooltip("Se o jogador estiver em várias zonas ao mesmo tempo, ganha a de prioridade mais alta " +
             "(em empate, o maior multiplicador).")]
    public int priority = 0;

    private static readonly List<PointsZone> all = new List<PointsZone>();
    private BoxCollider[] areas;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetOnPlay() => all.Clear();

    private void Awake()
    {
        areas = GetComponents<BoxCollider>();
        // As caixas só servem para medir: desligadas não bloqueiam jogadores, balas nem granadas
        foreach (BoxCollider box in areas) box.enabled = false;
        if (areas.Length == 0)
            Debug.LogWarning($"PointsZone '{name}' não tem BoxCollider: nunca vai multiplicar nada.", this);
    }

    private void OnEnable() => all.Add(this);
    private void OnDisable() => all.Remove(this);

    /// <summary>Multiplicador de pontos nesta posição (1 fora de qualquer zona).</summary>
    public static float MultiplierAt(Vector3 worldPos)
    {
        PointsZone best = null;
        foreach (PointsZone zone in all)
        {
            if (zone == null || !zone.Contains(worldPos)) continue;
            if (best == null || zone.priority > best.priority ||
                (zone.priority == best.priority && zone.multiplier > best.multiplier))
                best = zone;
        }
        return best != null ? best.multiplier : 1f;
    }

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

    private void OnDrawGizmos()
    {
        Color c = multiplier >= 1f ? new Color(0.2f, 1f, 0.3f) : new Color(1f, 0.3f, 0.2f);
        foreach (BoxCollider box in GetComponents<BoxCollider>())
        {
            Gizmos.matrix = box.transform.localToWorldMatrix;
            Gizmos.color = new Color(c.r, c.g, c.b, 0.08f);
            Gizmos.DrawCube(box.center, box.size);
            Gizmos.color = c;
            Gizmos.DrawWireCube(box.center, box.size);
        }
        Gizmos.matrix = Matrix4x4.identity;
#if UNITY_EDITOR
        UnityEditor.Handles.Label(transform.position, $"Pontos x{multiplier:0.##}");
#endif
    }
}