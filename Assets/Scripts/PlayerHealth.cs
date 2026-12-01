using UnityEngine;
using Unity.Netcode;
using System;

// Inherit from NetworkBehaviour AND your existing IDamageable interface
public class PlayerHealth : NetworkBehaviour, IDamageable 
{
    [Header("Stats")]
    [Tooltip("Vida base. A vida máxima real inclui o bonus do perk Pastel de Nata (usa MaxHealth).")]
    public float maxHealth = 100f;

    [Header("Regeneração")]
    [Tooltip("A regeneração durante a ronda só sobe a vida até esta fração da vida máxima (0.30 = 30%), sem perks.")]
    [Range(0f, 1f)] public float regenCapPercent = 0.30f;
    [Tooltip("Quanto o limite sobe por cada nível do perk Bolinho de Bacalhau (0.05 = +5 pontos percentuais).")]
    [Range(0f, 1f)] public float regenCapPerLevel = 0.05f;
    [Tooltip("Vida por segundo (base). O perk Bolinho de Bacalhau aumenta isto.")]
    public float regenPerSecond = 1f;
    [Tooltip("Segundos sem levar dano antes de começar a regenerar.")]
    public float regenDelay = 3f;
    [Tooltip("Vida recebida no fim de cada ronda, em fração da vida máxima (0.25 = 25%).")]
    [Range(0f, 1f)] public float roundEndHealPercent = 0.25f;

    [Header("Cheats")]
    public bool godMode = false;

    // NetworkVariable syncs
    public NetworkVariable<float> currentHealth = new NetworkVariable<float>(100f);

    private PlayerPerks perks;
    private float lastDamageTime = -999f;
    private float nextRegenTick;
    private const float RegenTickSeconds = 0.25f;   // não escreve a NetworkVariable todos os frames

    /// <summary>Vida máxima real: a base mais o bonus do perk.</summary>
    public float MaxHealth => maxHealth * (perks != null ? perks.MaxHealthMultiplier : 1f);

    /// <summary>
    /// Até que fração da vida máxima a regeneração sobe: 30% de base, mais 5% por cada nível
    /// do perk Bolinho de Bacalhau. Nunca passa de 100%.
    /// </summary>
    public float RegenCapPercent =>
        Mathf.Clamp01(regenCapPercent + regenCapPerLevel * (perks != null ? perks.GetLevel(PerkType.HealthRegen) : 0));

    // Event for the HUD to update the health bar when the health changes
    public event Action OnHealthChanged;

    public override void OnNetworkSpawn()
    {
        perks = GetComponent<PlayerPerks>();

        // Whenever the server changes the health, update the HUD on all screens
        currentHealth.OnValueChanged += (oldHealth, newHealth) => 
        {
            OnHealthChanged?.Invoke();
            
            if (newHealth <= 0 && IsOwner) 
            {
                Die();
            }
        };
    }

    public void TakeDamage(DamageInfo info)
    {
        if (!IsServer) return; 

        if (godMode) return;

        if (currentHealth.Value > 0)
        {
            currentHealth.Value -= info.damage;
            lastDamageTime = Time.time;
        }
    }

    private void Update()
    {
        if (!IsServer) return;
        if (currentHealth.Value <= 0f) return;                 // morto não regenera
        if (Time.time < nextRegenTick) return;
        nextRegenTick = Time.time + RegenTickSeconds;

        if (Time.time - lastDamageTime < regenDelay) return;

        float cap = MaxHealth * RegenCapPercent;
        if (currentHealth.Value >= cap) return;                // só regenera até ao limite

        float rate = regenPerSecond * (perks != null ? perks.HealthRegenMultiplier : 1f);
        currentHealth.Value = Mathf.Min(cap, currentHealth.Value + rate * RegenTickSeconds);
    }

    /// <summary>Cura uma quantidade fixa, sem passar da vida máxima. Só no servidor.</summary>
    public void Heal(float amount)
    {
        if (!IsServer || currentHealth.Value <= 0f) return;
        currentHealth.Value = Mathf.Min(MaxHealth, currentHealth.Value + amount);
    }

    /// <summary>Chamado no fim de cada ronda: dá 25% da vida máxima, mais o bónus do perk Caldo Verde.</summary>
    public void HealRoundEnd() =>
        Heal(MaxHealth * roundEndHealPercent * (perks != null ? perks.RoundEndHealMultiplier : 1f));

    private void Die()
    {
        Debug.Log("PLAYER DIED! Game Over.");

        // Desativar todos os controaldores do jogador
        var movementScript = GetComponent<PlayerMovement>(); 
        if (movementScript != null) movementScript.enabled = false;

        var controller = GetComponent<CharacterController>();
        if (controller != null) controller.enabled = false;

        var weaponManager = GetComponent<WeaponManager>();
        if (weaponManager != null) weaponManager.enabled = false;

        Weapon[] allWeapons = GetComponentsInChildren<Weapon>(true);
        foreach (Weapon w in allWeapons)
        {
            w.enabled = false;
            w.gameObject.SetActive(false);
        }
        transform.Rotate(new Vector3(0, 0, 90));
    }
}