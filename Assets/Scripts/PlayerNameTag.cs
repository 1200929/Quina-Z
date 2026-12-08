using TMPro;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Nome por cima dos OUTROS jogadores. O dono nunca vê a sua própria tag.
/// Fica vermelha quando o jogador está caído/morto.
/// Põe este script no Player Prefab (junto do NetworkObject e do PlayerHealth).
/// </summary>
[RequireComponent(typeof(PlayerHealth))]
public class PlayerNameTag : NetworkBehaviour
{
    [Header("Aspeto")]
    [SerializeField] private float heightOffset = 2.3f;   // metros acima dos pés
    [SerializeField] private float fontSize = 3f;
    [SerializeField] private Color aliveColor = Color.white;
    [SerializeField] private Color deadColor = Color.red;
    [SerializeField] private float maxDistance = 40f;     // esconde a tag para lá disto

    // FixedString64: nomes com acentos (ã, ç...) ocupam 2 bytes por letra.
    // Só o dono escreve; todos leem.
    private readonly NetworkVariable<FixedString64Bytes> playerName =
        new NetworkVariable<FixedString64Bytes>(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

    /// <summary>Nome deste jogador (o servidor usa-o para assinar as mensagens do chat).</summary>
    public string PlayerName => playerName.Value.ToString();

    private PlayerHealth health;
    private TextMeshPro label;
    private Camera cam;
    private bool shownAsDead;

    public override void OnNetworkSpawn()
    {
        health = GetComponent<PlayerHealth>();

        if (IsOwner)
        {
            // Publica o meu nome para os outros. Não crio tag nenhuma para mim.
            playerName.Value = PlayerProfile.Name;
            return;
        }

        CreateLabel();
        playerName.OnValueChanged += OnNameChanged;
        label.text = playerName.Value.ToString(); // para quem entra depois de outros já lá estarem
    }

    public override void OnNetworkDespawn()
    {
        playerName.OnValueChanged -= OnNameChanged;
        if (label != null) Destroy(label.gameObject);
    }

    private void OnNameChanged(FixedString64Bytes oldName, FixedString64Bytes newName)
    {
        if (label != null) label.text = newName.ToString();
    }

    private void CreateLabel()
    {
        // Objeto separado (não é filho do jogador): quando o jogador cai, o
        // PlayerHealth roda-o 90º e a tag ia tombar com ele.
        var go = new GameObject("NameTag_" + OwnerClientId);
        label = go.AddComponent<TextMeshPro>();
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = fontSize;
        label.color = aliveColor;
        label.fontStyle = FontStyles.Bold;
        label.outlineWidth = 0.2f;
        label.outlineColor = Color.black;
        label.textWrappingMode = TextWrappingModes.NoWrap; // TMP 3.2+/Unity 6; em versões antigas usa: label.enableWordWrapping = false;
    }

    private void LateUpdate()
    {
        if (label == null) return;

        if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
        if (cam == null) return;

        // Posição por cima da cabeça, sempre no "mundo" (ignora a rotação do corpo)
        Vector3 pos = transform.position + Vector3.up * heightOffset;
        label.transform.position = pos;

        // Billboard: vira-se para a câmara
        label.transform.rotation = cam.transform.rotation;

        // Esconde se estiver longe
        bool inRange = (pos - cam.transform.position).sqrMagnitude <= maxDistance * maxDistance;
        if (label.enabled != inRange) label.enabled = inRange;

        // Vermelho quando caído/morto
        bool dead = health != null && health.IsDowned;
        if (dead != shownAsDead)
        {
            shownAsDead = dead;
            label.color = dead ? deadColor : aliveColor;
        }
    }
}
