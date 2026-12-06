using UnityEngine;

/// <summary>
/// Caixa no fundo do poço. Quando uma explosão de granada sagrada a apanha, lança a recompensa.
/// As explosões só são calculadas no servidor, por isto também só corre no servidor.
/// </summary>
[RequireComponent(typeof(Collider))]
public class WellExplosionTarget : MonoBehaviour, IDamageable
{
    [Tooltip("A peça que sai do poço (SwordPartPickup com Start Hidden ligado).")]
    public SwordPartPickup reward;
    [Tooltip("Só explosões destas granadas contam (arrasta holygrenade). Vazio = qualquer explosão.")]
    public ProjectileData[] acceptedProjectiles;
    [Tooltip("A explosão tem de vir de cima (de dentro do poço). Ângulo máximo em relação à vertical.")]
    public float maxAngleFromAbove = 40f;

    public void TakeDamage(DamageInfo info)
    {
        if (info.type != DamageType.Explosion || reward == null) return; // balas, facas... não contam

        if (acceptedProjectiles != null && acceptedProjectiles.Length > 0)
        {
            var used = info.source != null ? info.source.BaseData as ProjectileData : null;
            if (used == null || System.Array.IndexOf(acceptedProjectiles, used) < 0) return;
        }

        bool fromAbove = info.direction == Vector3.up || Vector3.Angle(info.direction, Vector3.down) <= maxAngleFromAbove;
        if (!fromAbove) return;

        reward.LaunchServer();
    }
}