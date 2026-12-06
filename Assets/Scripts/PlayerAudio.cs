using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Put this on the PLAYER prefab (next to PlayerHealth and PlayerMovement).
///
/// Footsteps: every player hears every player (own steps included), played from the distance walked.
/// Heavy breathing: only the local player hears it. A looping sound that fades in when health is low,
/// gets louder as it drops, and fades out when health recovers or the player is downed.
/// </summary>
public class PlayerAudio : NetworkBehaviour
{
    [Header("Footsteps")]
    public AudioClip[] footsteps;
    [Range(0f, 1f)] public float footstepVolume = 0.5f;
    [Tooltip("Metres between two steps. Sprinting steps faster by itself because you cover more ground.")]
    [Min(0.1f)] public float strideLength = 1.9f;
    public Vector2 footstepPitch = new Vector2(0.95f, 1.05f);
    [Min(1f)] public float footstepMaxDistance = 20f;

    [Header("Heavy breathing (local player only)")]
    [Tooltip("A clip that loops cleanly.")]
    public AudioClip breathingLoop;
    [Tooltip("Starts below this fraction of max health. Keep it BELOW the regeneration cap, " +
             "or the breathing never stops (regeneration stops at 30% + 5% per perk level).")]
    [Range(0f, 1f)] public float breathingStartFraction = 0.25f;
    [Range(0f, 1f)] public float breathingMinVolume = 0.35f;
    [Range(0f, 1f)] public float breathingMaxVolume = 1f;
    [Tooltip("Pitch at the lowest health (1 = no change). Slightly faster breathing sounds more panicked.")]
    [Range(0.5f, 1.5f)] public float breathingPitchAtLowest = 1.1f;
    [Tooltip("Seconds to fade in or out.")]
    [Min(0.05f)] public float breathingFadeTime = 1.2f;

    private PlayerHealth health;
    private PlayerMovement movement;
    private CharacterController controller;

    private AudioSource footSource;
    private AudioSource breathSource;

    private Vector3 lastPosition;
    private bool hasLastPosition;
    private float walked;
    private int lastFootstep = -1;

    private void Awake()
    {
        health = GetComponent<PlayerHealth>();
        movement = GetComponent<PlayerMovement>();
        controller = GetComponent<CharacterController>();

        footSource = gameObject.AddComponent<AudioSource>();
        footSource.playOnAwake = false;
        footSource.spatialBlend = 1f;
        footSource.rolloffMode = AudioRolloffMode.Linear;
        footSource.minDistance = 1.5f;
        footSource.maxDistance = footstepMaxDistance;
    }

    public override void OnNetworkSpawn()
    {
        lastPosition = transform.position;
        hasLastPosition = true;
        walked = 0f;

        if (!IsOwner) return;

        breathSource = gameObject.AddComponent<AudioSource>();
        breathSource.playOnAwake = false;
        breathSource.loop = true;
        breathSource.spatialBlend = 0f; // inside the player's head
        breathSource.clip = breathingLoop;
        breathSource.volume = 0f;

        if (health != null && breathingStartFraction >= health.RegenCapPercent)
            Debug.LogWarning($"{name}: breathingStartFraction ({breathingStartFraction}) is not below the health regeneration " +
                             $"cap ({health.RegenCapPercent}), so the breathing will keep going while regeneration is stuck at the cap.", this);
    }

    private void Update()
    {
        if (!IsSpawned) return;

        UpdateFootsteps();
        if (IsOwner) UpdateBreathing();
    }

    // ---------------------------------------------------------------- Footsteps (every machine)
    private void UpdateFootsteps()
    {
        Vector3 position = transform.position;
        if (!hasLastPosition)
        {
            lastPosition = position;
            hasLastPosition = true;
            return;
        }

        Vector3 delta = position - lastPosition;
        lastPosition = position;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        bool grounded;
        if (IsOwner)
        {
            // Own player: the CharacterController knows (it is off in noclip, so no steps while flying)
            grounded = controller != null && controller.enabled && controller.isGrounded;
            if (movement != null && movement.IsNoclip) grounded = false;
        }
        else
        {
            // Other players have no active CharacterController here: almost no vertical movement = on the ground
            grounded = Mathf.Abs(delta.y) / dt < 1.5f;
        }

        if (!grounded || (health != null && health.IsDowned)) return;

        delta.y = 0f;
        float distance = delta.magnitude;
        if (distance > 3f) return; // respawn / teleport

        walked += distance;
        if (walked < strideLength) return;

        walked = 0f;
        PlayFootstep();
    }

    private void PlayFootstep()
    {
        if (footsteps == null || footsteps.Length == 0) return;

        int index = -1;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            int i = Random.Range(0, footsteps.Length);
            if (footsteps[i] == null) continue;
            if (footsteps.Length > 1 && i == lastFootstep) continue;
            index = i;
            break;
        }
        if (index < 0) return;

        lastFootstep = index;
        footSource.pitch = Random.Range(footstepPitch.x, footstepPitch.y);
        footSource.PlayOneShot(footsteps[index], footstepVolume);
    }

    // ---------------------------------------------------------------- Heavy breathing (local player)
    private void UpdateBreathing()
    {
        if (breathSource == null || breathingLoop == null || health == null) return;

        float targetVolume = 0f;
        float lowness = 0f; // 0 at the start threshold, 1 near death

        bool gameOver = GameManager.Instance != null && GameManager.Instance.IsGameOver;
        if (!health.IsDowned && !gameOver)
        {
            float fraction = health.currentHealth.Value / Mathf.Max(1f, health.MaxHealth);
            if (fraction <= breathingStartFraction)
            {
                lowness = Mathf.InverseLerp(breathingStartFraction, 0.05f, fraction);
                targetVolume = Mathf.Lerp(breathingMinVolume, breathingMaxVolume, lowness);
            }
        }

        breathSource.volume = Mathf.MoveTowards(breathSource.volume, targetVolume, Time.deltaTime / breathingFadeTime);
        breathSource.pitch = Mathf.Lerp(1f, breathingPitchAtLowest, lowness);

        if (breathSource.volume > 0.001f)
        {
            if (!breathSource.isPlaying) breathSource.Play();
        }
        else if (breathSource.isPlaying)
        {
            breathSource.Stop();
        }
    }
}
