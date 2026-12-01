using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Guarda o nivel de cada perk deste jogador. Poe no PLAYER PREFAB.
/// Só o servidor altera os niveis; todos os clientes leem (NetworkList).
/// </summary>
public class PlayerPerks : NetworkBehaviour
{
    private NetworkList<int> levels = new NetworkList<int>();

    /// <summary>Dispara em todas as máquinas quando um nivel muda.</summary>
    public event Action OnPerksChanged;

    private static readonly int PerkCount = Enum.GetValues(typeof(PerkType)).Length;

    public override void OnNetworkSpawn()
    {
        levels.OnListChanged += HandleListChanged;

        if (IsServer && levels.Count == 0)
            for (int i = 0; i < PerkCount; i++) levels.Add(0);
    }

    public override void OnNetworkDespawn()
    {
        levels.OnListChanged -= HandleListChanged;
    }

    private void HandleListChanged(NetworkListEvent<int> e) => OnPerksChanged?.Invoke();

    public int GetLevel(PerkType type)
    {
        int i = (int)type;
        return i >= 0 && i < levels.Count ? levels[i] : 0;
    }

    /// <summary>Bonus atual em fração (0.15 = +15%).</summary>
    public float GetBonus(PerkType type) => GetLevel(type) * PerkManager.BonusPerLevel(type);

    public float MaxHealthMultiplier => 1f + GetBonus(PerkType.MaxHealth);
    public float HealthRegenMultiplier => 1f + GetBonus(PerkType.HealthRegen);
    public float MaxStaminaMultiplier => 1f + GetBonus(PerkType.MaxStamina);
    public float StaminaRegenMultiplier => 1f + GetBonus(PerkType.StaminaRegen);
    public float MeleeDamageMultiplier => 1f + GetBonus(PerkType.MeleeDamage);
    public float MoveSpeedMultiplier => 1f + GetBonus(PerkType.MovementSpeed);
    public float SprintSpeedMultiplier => 1f + GetBonus(PerkType.SprintSpeed);
    public float MagazineSizeMultiplier => 1f + GetBonus(PerkType.MagazineSize);
    public float MaxReserveAmmoMultiplier => 1f + GetBonus(PerkType.MaxReserveAmmo);
    public float RoundEndHealMultiplier => 1f + GetBonus(PerkType.RoundEndHeal);
    public float HeadshotDamageMultiplier => 1f + GetBonus(PerkType.HeadshotDamage);
    public float RoundEndAmmoMultiplier => 1f + GetBonus(PerkType.RoundEndAmmo);

    /// <summary>Só no servidor.</summary>
    public void AddLevel(PerkType type)
    {
        if (!IsServer) return;

        int i = (int)type;
        while (levels.Count <= i) levels.Add(0);
        levels[i] = levels[i] + 1;

        // Mais vida máxima também dá essa vida extra logo (senão a barra ficava "vazia" a mais)
        if (type == PerkType.MaxHealth)
        {
            var health = GetComponent<PlayerHealth>();
            if (health != null) health.Heal(health.maxHealth * PerkManager.BonusPerLevel(type));
        }
    }
}
