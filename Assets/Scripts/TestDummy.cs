using Unity.Netcode;
using UnityEngine;
using TMPro;

/// <summary>
/// A target that takes damage like a zombie (same headshot rule, same headshot perk bonus) but never dies,
/// and shows the damage dealt as a number that floats up above it.
///
/// Setup: a NetworkObject placed in the scene on the target (so every player sees the numbers), this script,
/// and a collider. Shots only count if the weapon's ray can hit that collider (leave it on the Default layer).
/// For headshots, either drag a collider into 'Head Collider' or give a child collider a name containing
/// 'Head Name' (same rule as ZombieHealth).
/// </summary>
public class TestDummy : NetworkBehaviour, IDamageable
{
    [Header("Headshots (same rule as ZombieHealth)")]
    [Tooltip("Optional: the collider that counts as the head.")]
    public Collider headCollider;
    [Tooltip("Also counts as a head if the collider's name contains this.")]
    public string headName = "spine.005";
    public float headMultiplier = 2.5f;

    [Header("Damage numbers")]
    [Tooltip("Where the numbers appear. Empty = above the top of the dummy's colliders.")]
    public Transform numberAnchor;
    public float heightAboveAnchor = 0.3f;
    public float numberSize = 2f;
    public Color normalColor = Color.white;
    public Color headshotColor = new Color(1f, 0.85f, 0.1f);
    [Tooltip("Keeps the number the same size on screen at any distance (instead of shrinking when far away).")]
    public bool constantScreenSize = true;
    [Tooltip("Distance (metres) at which the number has exactly 'Number Size'. Closer or farther it keeps that same screen size.")]
    [Min(0.5f)] public float referenceDistance = 5f;
    [Tooltip("Metres the number rises.")]
    public float riseDistance = 0.8f;
    public float lifetime = 1.2f;
    [Tooltip("Random sideways spread, so shotgun pellets don't stack on one spot.")]
    public float spread = 0.25f;
    [Tooltip("Also show one decimal (12.5 instead of 13).")]
    public bool showDecimal = false;

    [Header("Feedback")]
    [Tooltip("Show the hit marker to whoever shot (like a zombie).")]
    public bool hitMarker = true;
    public bool debugLog = false;

    // Server: applies the zombie damage rules, then tells every machine to show the number
    public void TakeDamage(DamageInfo info)
    {
        if (IsSpawned && !IsServer) return;

        bool bodyPartHit = info.type != DamageType.Explosion; // explosions never headshot, same as ZombieHealth
        bool headshot = bodyPartHit && IsHead(info.collider);

        float multiplier = 1f;
        if (headshot)
        {
            PlayerPerks perks = info.source != null ? info.source.GetComponentInParent<PlayerPerks>() : null;
            multiplier = headMultiplier * (perks != null ? perks.HeadshotDamageMultiplier : 1f);
        }

        float dealt = info.damage * multiplier;
        if (debugLog) Debug.Log($"[TestDummy] {dealt:0.##} ({info.type}{(headshot ? ", head" : "")}) on {(info.collider != null ? info.collider.name : "?")}", this);

        if (IsSpawned) ShowNumberRpc(dealt, headshot);
        else ShowNumber(dealt, headshot); // not a network object: local only

        if (hitMarker && info.source != null && info.source.IsSpawned)
            HitConfirmedRpc(headshot, RpcTarget.Single(info.source.OwnerClientId, RpcTargetUse.Temp));
    }

    private bool IsHead(Collider col)
    {
        if (col == null) return false;
        if (headCollider != null && col == headCollider) return true;
        return !string.IsNullOrEmpty(headName) && col.name.ToLowerInvariant().Contains(headName.ToLowerInvariant());
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void ShowNumberRpc(float amount, bool headshot) => ShowNumber(amount, headshot);

    [Rpc(SendTo.SpecifiedInParams)]
    private void HitConfirmedRpc(bool headshot, RpcParams rpcParams = default) => HitMarker.Show(headshot, false);

    // ---------------------------------------------------------------- Floating number
    private Vector3 AnchorPosition()
    {
        if (numberAnchor != null) return numberAnchor.position + Vector3.up * heightAboveAnchor;

        var colliders = GetComponentsInChildren<Collider>();
        if (colliders.Length == 0) return transform.position + Vector3.up * (1f + heightAboveAnchor);

        Bounds b = colliders[0].bounds;
        foreach (Collider c in colliders) b.Encapsulate(c.bounds);
        return new Vector3(b.center.x, b.max.y + heightAboveAnchor, b.center.z);
    }

    private void ShowNumber(float amount, bool headshot)
    {
        var go = new GameObject("DamageNumber");
        go.transform.position = AnchorPosition();

        var text = go.AddComponent<TextMeshPro>();
        text.text = showDecimal ? amount.ToString("0.#") : Mathf.RoundToInt(amount).ToString();
        text.fontSize = numberSize * 10f; // TMP world text: fontSize 10 is about 1 unit tall at scale 1
        text.alignment = TextAlignmentOptions.Center;
        text.color = headshot ? headshotColor : normalColor;
        text.fontStyle = FontStyles.Bold;
        text.outlineWidth = 0.2f;
        text.outlineColor = Color.black;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        go.transform.localScale = Vector3.one * 0.1f;

        var floater = go.AddComponent<DamageNumberFloat>();
        floater.Begin(text, riseDistance, lifetime, new Vector3(Random.Range(-spread, spread), 0f, Random.Range(-spread, spread)),
                      constantScreenSize, referenceDistance, 0.1f);
    }
}

/// <summary>Moves a damage number up, turns it towards the camera and fades it out.</summary>
public class DamageNumberFloat : MonoBehaviour
{
    private TextMeshPro text;
    private Vector3 start, offset;
    private float rise, life, age;
    private Color baseColor;
    private bool constantSize;
    private float refDistance, baseScale;

    public void Begin(TextMeshPro t, float riseDistance, float lifetime, Vector3 sideOffset,
                      bool constantScreenSize, float referenceDistance, float scaleAtReference)
    {
        constantSize = constantScreenSize;
        refDistance = Mathf.Max(0.5f, referenceDistance);
        baseScale = scaleAtReference;
        text = t;
        rise = riseDistance;
        life = Mathf.Max(0.1f, lifetime);
        offset = sideOffset;
        start = transform.position;
        baseColor = t.color;
    }

    private void LateUpdate()
    {
        age += Time.deltaTime;
        float k = age / life;
        if (k >= 1f) { Destroy(gameObject); return; }

        transform.position = start + offset + Vector3.up * (rise * (1f - (1f - k) * (1f - k))); // eases out

        Camera cam = Camera.main;
        if (cam != null)
        {
            Vector3 away = transform.position - cam.transform.position;
            transform.rotation = Quaternion.LookRotation(away);

            // Scale with the distance so it covers the same part of the screen near or far
            if (constantSize) transform.localScale = Vector3.one * (baseScale * away.magnitude / refDistance);
        }

        Color c = baseColor;
        c.a = k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f;
        text.color = c;
    }
}