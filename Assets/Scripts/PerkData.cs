using UnityEngine;

public enum PerkType
{
    MaxHealth,
    HealthRegen,
    MaxStamina,
    StaminaRegen,
    MeleeDamage,
    MovementSpeed,   // novos perks: sempre no fim do enum
    SprintSpeed,
    MagazineSize,
    MaxReserveAmmo,
    RoundEndHeal,
    HeadshotDamage,
    RoundEndAmmo
}

/// <summary>
/// Um perk do roguelike. Cria um por perk: Create > Perks > Perk Data.
/// O bonus cresce em linha reta, sem limite: nivel x bonusPerLevel.
/// </summary>
[CreateAssetMenu(fileName = "NewPerk", menuName = "Perks/Perk Data")]
public class PerkData : ScriptableObject
{
    public PerkType type;
    [Tooltip("Nome mostrado no menu, ex.: Pastel de Nata.")]
    public string perkName = "Perk";
    [Tooltip("O que o perk melhora, ex.: Vida máxima.")]
    public string statLabel = "Vida máxima";
    public Sprite icon;
    [Tooltip("Bonus por nivel, em fracao: 0.05 = +5% por nivel.")]
    public float bonusPerLevel = 0.05f;

    public float BonusAt(int level) => level * bonusPerLevel;
}
