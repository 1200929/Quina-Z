using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;
using System;
using System.Collections.Generic;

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

    [Header("Caído / Revive")]
    [Tooltip("Segundos caído até morrer de vez, se ninguém o reanimar.")]
    public float bleedOutTime = 45f;
    [Tooltip("Distância máxima para reanimar um colega caído (metros).")]
    public float reviveRange = 2.5f;
    [Tooltip("Vida com que o jogador volta, em fração da vida máxima (0.5 = 50%).")]
    [Range(0.05f, 1f)] public float reviveHealthPercent = 0.5f;

    [Header("Cheats")]
    public bool godMode = false;

    // NetworkVariable syncs
    public NetworkVariable<float> currentHealth = new NetworkVariable<float>(100f);

    // Hora do servidor (NetworkManager.ServerTime) a que o jogador caído morre de vez
    private NetworkVariable<double> bleedOutAt = new NetworkVariable<double>(0);
    // Sangrou até ao fim: morto de vez, já não pode ser reanimado
    private NetworkVariable<bool> isDead = new NetworkVariable<bool>(false);

    /// <summary>Todos os jogadores em jogo (usado pelos zombies e pelo revive), em todos os PCs.</summary>
    public static readonly List<PlayerHealth> All = new List<PlayerHealth>();

    /// <summary>Vida a 0 (caído OU morto de vez). Os zombies ignoram-no.</summary>
    public bool IsDowned => currentHealth.Value <= 0f;
    /// <summary>Morreu de vez (o tempo de sangrar acabou).</summary>
    public bool IsDead => isDead.Value;
    /// <summary>Caído e ainda a tempo de ser reanimado.</summary>
    public bool CanBeRevived => IsDowned && !isDead.Value;
    /// <summary>Segundos que faltam até morrer de vez (igual em todos os PCs, usa o relógio do servidor).</summary>
    public float BleedOutSecondsLeft =>
        Mathf.Max(0f, (float)(bleedOutAt.Value - NetworkManager.ServerTime.Time));

    private PlayerPerks perks;
    private float lastDamageTime = -999f;
    private float nextRegenTick;
    private const float RegenTickSeconds = 0.25f;   // não escreve a NetworkVariable todos os frames

    // Só usados no dono
    private LocalPlayerHUD hud;
    private string shownPrompt;          // texto que ESTE script pôs no ecrã (null = nenhum)
    private float downedYaw;             // para onde estava virado quando caiu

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
        All.Add(this);

        // Whenever the server changes the health, update the HUD on all screens
        currentHealth.OnValueChanged += (oldHealth, newHealth) => 
        {
            OnHealthChanged?.Invoke();

            if (!IsOwner) return;
            if (oldHealth > 0f && newHealth <= 0f) Die();         // caiu
            else if (oldHealth <= 0f && newHealth > 0f) Revive(); // foi reanimado
        };

        isDead.OnValueChanged += (wasDead, nowDead) =>
        {
            if (!IsOwner || !wasDead || nowDead) return;

            var movement = GetComponent<PlayerMovement>();
            if (movement != null) movement.MoveToSpawnPoint();
        };
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
        if (IsOwner) SetPrompt(null);
    }

    public void TakeDamage(DamageInfo info)
    {
        if (!IsServer) return; 

        if (godMode) return;

        if (currentHealth.Value > 0)
        {
            currentHealth.Value = Mathf.Max(0f, currentHealth.Value - info.damage);
            lastDamageTime = Time.time;

            // Acabou de cair: começa a contagem para morrer
            if (currentHealth.Value <= 0f)
                 if (All.Count <= 1) // último jogador vivo: morre 
                    isDead.Value = true;
                else
                    bleedOutAt.Value = NetworkManager.ServerTime.Time + bleedOutTime;
        }
    }

    private void Update()
    {
        if (IsOwner) UpdateLocalPlayer();
        if (IsServer)
        {
            UpdateBleedOut();
            UpdateRegen();
        }
    }

    // ---------------------------------------------------------------- Servidor
    private void UpdateBleedOut()
    {
        if (!CanBeRevived) return;
        if (NetworkManager.ServerTime.Time >= bleedOutAt.Value)
            isDead.Value = true; // ninguém chegou a tempo
    }

    private void UpdateRegen()
    {
        if (currentHealth.Value <= 0f) return;                 // caído/morto não regenera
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

    [Rpc(SendTo.Server)]
    private void RequestReviveRpc(NetworkObjectReference targetRef)
    {
        if (IsDowned) return; // quem reanima tem de estar de pé
        if (!targetRef.TryGet(out NetworkObject targetObj)) return;

        var target = targetObj.GetComponent<PlayerHealth>();
        if (target == null || target == this || !target.CanBeRevived) return;

        // O servidor confirma a distância (com 1 m de folga para o atraso da rede)
        if (Vector3.Distance(transform.position, target.transform.position) > reviveRange + 1f) return;

        target.currentHealth.Value = target.MaxHealth * target.reviveHealthPercent;
        target.lastDamageTime = Time.time; // não começa logo a regenerar
    }

    // ---------------------------------------------------------------- Jogador local
    private void UpdateLocalPlayer()
    {

        if (GameManager.Instance != null && GameManager.Instance.IsGameOver)
        {
            SetPrompt(null);
            return;
        }
        
        if (IsDowned)
        {
            SetPrompt(IsDead
                ? "Morreste! Espera pela próxima ronda"
                : $"Estás a sangrar! Tempo até morreres {Mathf.CeilToInt(BleedOutSecondsLeft)}s");
            return;
        }

        // De pé: procura o colega caído mais próximo que ainda possa ser reanimado
        PlayerHealth target = null;
        float bestDist = reviveRange * reviveRange;
        foreach (PlayerHealth other in All)
        {
            if (other == null || other == this || !other.CanBeRevived) continue;
            float d = (other.transform.position - transform.position).sqrMagnitude;
            if (d <= bestDist) { bestDist = d; target = other; }
        }

        SetPrompt(target != null
            ? $"Pressione [F] para reanimar ({Mathf.CeilToInt(target.BleedOutSecondsLeft)}s)"
            : null);

        if (target != null && !PerkMenu.IsOpen && !PauseMenu.IsOpen && !ChatBox.IsTyping)
        {
            var kb = Keyboard.current;
            if (kb != null && kb.fKey.wasPressedThisFrame)
                RequestReviveRpc(target.NetworkObject);
        }
    }

    /// <summary>Só mexe no HUD quando o texto muda (não apaga os textos das portas/armas a cada frame).</summary>
    private void SetPrompt(string text)
    {
        if (text == shownPrompt) return;
        shownPrompt = text;

        if (hud == null) hud = FindAnyObjectByType<LocalPlayerHUD>();
        if (hud == null) return;

        if (text != null) hud.ShowPrompt(text);
        else hud.HidePrompt();
    }

    // Corre no PC do jogador reanimado: desfaz o Die()
    private void Revive()
    {
        Debug.Log("PLAYER REVIVED!");

        // Levanta-se, virado para onde estava
        transform.rotation = Quaternion.Euler(0f, downedYaw, 0f);

        var controller = GetComponent<CharacterController>();
        if (controller != null) controller.enabled = true;

        var movementScript = GetComponent<PlayerMovement>();
        if (movementScript != null) movementScript.enabled = true;

        foreach (Weapon w in GetComponentsInChildren<Weapon>(true))
            w.enabled = true;

        var weaponManager = GetComponent<WeaponManager>();
        if (weaponManager != null)
        {
            weaponManager.enabled = true;
            weaponManager.RefreshVisuals(); // volta a ligar só a arma que estava na mão
        }
    }

    public void RespawnIfDead()
    {
        if (!IsServer || !isDead.Value) return;

        isDead.Value = false;
        currentHealth.Value = MaxHealth; 
        lastDamageTime = Time.time;
    }

    private void Die()
    {
        Debug.Log("PLAYER DOWNED!");
        downedYaw = transform.eulerAngles.y;

        var movementScript = GetComponent<PlayerMovement>(); 
        if (movementScript != null) movementScript.enabled = false;

        var controller = GetComponent<CharacterController>();
        if (controller != null) controller.enabled = false;

        var weaponManager = GetComponent<WeaponManager>();
        if (weaponManager != null) weaponManager.enabled = false;

        foreach (Weapon w in GetComponentsInChildren<Weapon>(true))
        {
            w.enabled = false;
            w.gameObject.SetActive(false);
        }
        transform.Rotate(new Vector3(0, 0, 90));
    }
}