using System.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Talha que parte com um tiro, golpe ou explosão: os pedaços voam e somem,
/// e revela o que estava lá dentro (ex: granada sagrada).
/// Pode usar só o modelo partido (talha rachada) como modelo visível.
/// </summary>
public class BreakableJar : NetworkBehaviour, IDamageable
{
    [Header("Modelos (filhos)")]
    [Tooltip("Opcional. Vazio = usa só o modelo partido (talha rachada).")]
    public GameObject intactModel;
    [Tooltip("vinho_de_talha_broken. É a talha visível e os pedaços que voam quando parte.")]
    public GameObject brokenModel;

    [Header("Partir")]
    [Tooltip("Dano para partir. 1 = qualquer tiro parte.")]
    public float health = 1f;
    public float breakForce = 4f;
    public float upwardsModifier = 0.5f;
    [Tooltip("Segundos até os pedaços começarem a afundar no chão.")]
    public float pieceLifetime = 5f;
    [Tooltip("Segundos a afundar antes de desaparecerem.")]
    public float pieceSinkTime = 2f;
    public AudioClip breakSound;
    [Range(0f, 1f)] public float breakVolume = 1f;

    [Header("Recompensa")]
    [Tooltip("O que está lá dentro (WeaponPickup com Start Hidden). NÃO pode ser filho da talha.")]
    public WeaponPickup reward;

    // Declarados ANTES de 'broken': o Netcode atualiza-os por esta ordem, por isso já estão certos quando 'broken' muda
    private readonly NetworkVariable<Vector3> hitPoint = new NetworkVariable<Vector3>();
    private readonly NetworkVariable<Vector3> hitDirection = new NetworkVariable<Vector3>();
    private readonly NetworkVariable<bool> broken = new NetworkVariable<bool>(false);

    private float hp;

    private void Awake()
    {
        hp = health;
        // Sem modelo inteiro, a talha rachada É o modelo visível: só se esconde se houver um modelo inteiro
        if (brokenModel != null && intactModel != null) brokenModel.SetActive(false);
    }

    public override void OnNetworkSpawn()
    {
        broken.OnValueChanged += OnBrokenChanged;
        if (broken.Value) ApplyBroken(false); // quem entra depois: já está partida, sem pedaços
    }

    public override void OnNetworkDespawn()
    {
        broken.OnValueChanged -= OnBrokenChanged;
    }

    private void OnBrokenChanged(bool oldValue, bool newValue)
    {
        if (newValue) ApplyBroken(true);
    }

    // ---------------------------------------------------------------- Dano (só servidor)
    public void TakeDamage(DamageInfo info)
    {
        if (!IsServer || broken.Value) return;

        hp -= info.damage;
        if (hp > 0f) return;

        hitPoint.Value = info.point;
        hitDirection.Value = info.direction.sqrMagnitude > 0.0001f ? info.direction.normalized : Vector3.down;
        broken.Value = true;

        if (reward != null) reward.RevealServer();
    }

    // ---------------------------------------------------------------- Partir (todos os PCs)
    private void ApplyBroken(bool animate)
    {
        // Desliga os colliders da talha (menos os pedaços e a recompensa)
        foreach (Collider c in GetComponentsInChildren<Collider>(true))
        {
            if (brokenModel != null && c.transform.IsChildOf(brokenModel.transform)) continue;
            if (reward != null && c.transform.IsChildOf(reward.transform)) continue;
            c.enabled = false;
        }
        if (intactModel != null) intactModel.SetActive(false);

        if (!animate)
        {
            if (brokenModel != null) brokenModel.SetActive(false); // quem entra depois: os pedaços já desapareceram
            return;
        }
        if (brokenModel == null) return;

        if (breakSound != null) AudioSource.PlayClipAtPoint(breakSound, transform.position, breakVolume);

        brokenModel.SetActive(true);
        Vector3 center = hitPoint.Value - hitDirection.Value * 0.3f; // um pouco do lado de quem disparou

        foreach (MeshFilter mf in brokenModel.GetComponentsInChildren<MeshFilter>())
        {
            GameObject piece = mf.gameObject;

            var col = piece.GetComponent<MeshCollider>();
            if (col == null) col = piece.AddComponent<MeshCollider>();
            col.sharedMesh = mf.sharedMesh;
            col.convex = true;

            var rb = piece.GetComponent<Rigidbody>();
            if (rb == null) rb = piece.AddComponent<Rigidbody>();
            rb.mass = 0.5f;
            rb.AddExplosionForce(breakForce, center, 10f, upwardsModifier, ForceMode.Impulse);
            rb.AddTorque(Random.insideUnitSphere * breakForce * 0.3f, ForceMode.Impulse);
        }

        StartCoroutine(RemovePieces());
    }

    /// <summary>Depois de uns segundos os pedaços atravessam o chão e desaparecem.</summary>
    private IEnumerator RemovePieces()
    {
        yield return new WaitForSeconds(pieceLifetime);

        foreach (Collider c in brokenModel.GetComponentsInChildren<Collider>()) c.enabled = false; // caem pelo chão
        yield return new WaitForSeconds(pieceSinkTime);

        brokenModel.SetActive(false);
    }
}