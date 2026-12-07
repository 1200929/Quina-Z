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

    /// <summary>
    /// Descrição do que o perk melhora, em português, mostrada no menu.
    /// Vem do tipo do perk, por isso não depende do texto guardado no asset (statLabel).
    /// </summary>
    public string DisplayStatLabel
    {
        get
        {
            switch (type)
            {
                case PerkType.MaxHealth:      return "Vida máxima";
                case PerkType.HealthRegen:    return "Regeneração de vida";
                case PerkType.MaxStamina:     return "Stamina máxima";
                case PerkType.StaminaRegen:   return "Regeneração de stamina";
                case PerkType.MeleeDamage:    return "Dano corpo a corpo";
                case PerkType.MovementSpeed:  return "Velocidade de movimento";
                case PerkType.SprintSpeed:    return "Velocidade de corrida";
                case PerkType.MagazineSize:   return "Tamanho do carregador";
                case PerkType.MaxReserveAmmo: return "Munição de reserva máxima";
                case PerkType.RoundEndHeal:   return "Cura no fim da ronda";
                case PerkType.HeadshotDamage: return "Dano de tiro na cabeça";
                case PerkType.RoundEndAmmo:   return "Munição no fim da ronda";
                default:                      return statLabel;
            }
        }
    }
}
