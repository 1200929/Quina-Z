using UnityEngine;
using Unity.Netcode;
using UnityEngine.InputSystem;

/// <summary>
/// Arma na parede (estilo Call of Duty). O jogador chega perto, prime [F], paga 'cost' pontos e:
///   - se tiver um slot vazio, a arma vai para esse slot (e fica equipada, se 'equipWhenBoughtInEmptySlot');
///   - se os slots estiverem todos cheios, substitui a arma que tem na mão.
/// A imagem da arma (WeaponData.icon) é mostrada na parede com um contorno (shader WallBuyOutline).
/// O servidor decide tudo; o cliente só pede para comprar.
/// </summary>
public class WallBuy : NetworkBehaviour
{
    // Nomes dos campos antigos mantidos, para não perderes o que já configuraste nas wallbuys existentes.
    [Header("Weapon Settings")]
    public Weapon weaponPrefab;
    [Tooltip("Nome mostrado no aviso. Se estiver vazio, usa o nome que está no WeaponData da arma.")]
    public string weaponName = "";
    public int cost = 1300;

    [Header("Inventário")]
    [Tooltip("Ao comprar para um slot vazio, equipa logo a arma nova.")]
    public bool equipWhenBoughtInEmptySlot = true;
    [Tooltip("Se o jogador já tiver esta arma, não a deixa comprar outra vez (e não gasta pontos).")]
    public bool blockIfAlreadyOwned = true;

    [Header("Texto no ecrã")]
    [Tooltip("{0} = nome da arma, {1} = custo")]
    public string buyPrompt = "Pressione [F] para comprar {0} [{1}]";
    [Tooltip("{0} = nome da arma")]
    public string ownedPrompt = "Já tens {0}";

    [Header("Imagem da arma na parede")]
    public bool showWeaponImage = true;
    [Tooltip("Material criado a partir do shader 'Custom/WallBuyOutline'. Sem ele a imagem não aparece.")]
    public Material outlineMaterial;
    [Tooltip("Largura da imagem, em metros. A altura segue a proporção do ícone.")]
    public float imageWidth = 1.2f;
    [Tooltip("Posição da imagem em relação a este objeto (espaço local). A imagem fica virada para a frente (seta azul) do objeto.")]
    public Vector3 imageOffset = Vector3.zero;
    public Color imageTint = Color.white;
    public Color outlineColor = new Color(0.25f, 0.75f, 1f, 1f);
    [Tooltip("Cor do contorno quando o jogador local está perto.")]
    public Color outlineColorNearby = new Color(1f, 0.85f, 0.2f, 1f);
    [Tooltip("Espessura do contorno, em metros.")]
    [Min(0f)] public float outlineWidth = 0.03f;
    [Tooltip("Liga se a imagem aparecer espelhada.")]
    public bool flipImageHorizontally = false;

    private const int SlotCount = 3;            // o WeaponManager tem 3 slots
    private const float ServerRangeMargin = 1.5f;

    private bool isLocalPlayerNearby = false;
    private LocalPlayerHUD localHUD;
    private WeaponManager localWeaponManager;
    private string shownPrompt;

    private Collider[] triggerColliders;
    private Material imageMaterial;
    private static readonly int OutlineColorId = Shader.PropertyToID("_OutlineColor");

    // ================================================================== Setup
    private void Awake()
    {
        var all = GetComponentsInChildren<Collider>(true);
        var triggers = new System.Collections.Generic.List<Collider>();
        foreach (var c in all) if (c.isTrigger) triggers.Add(c);
        triggerColliders = triggers.ToArray();

        BuildWeaponImage();
    }

    private void OnDestroy()
    {
        if (imageMaterial != null) Destroy(imageMaterial);
    }

    private string DisplayName
    {
        get
        {
            if (!string.IsNullOrEmpty(weaponName)) return weaponName;
            if (weaponPrefab != null && weaponPrefab.BaseData != null) return weaponPrefab.BaseData.weaponName;
            return "weapon";
        }
    }

    // ================================================================== Imagem com contorno
    private void BuildWeaponImage()
    {
        if (!showWeaponImage || outlineMaterial == null || weaponPrefab == null) return;

        Sprite icon = weaponPrefab.BaseData != null ? weaponPrefab.BaseData.icon : null;
        if (icon == null || icon.texture == null) return;

        // Zona do ícone dentro da textura (0..1)
        Rect r;
        if (!icon.packed) r = icon.rect;
        else if (icon.packingMode == SpritePackingMode.Rectangle) r = icon.textureRect;
        else
        {
            Debug.LogWarning($"[WallBuy] O ícone de '{DisplayName}' está num Sprite Atlas com packing Tight. Usa Rectangle ou tira-o do atlas.", this);
            return;
        }
        Texture2D tex = icon.texture;
        var uvRect = new Vector4(r.x / tex.width, r.y / tex.height, r.width / tex.width, r.height / tex.height);

        float w = Mathf.Max(0.01f, imageWidth);
        float h = w * (r.height / r.width);

        // O quad é maior que a imagem para o contorno caber (u e v: 0..1 é a imagem; fora disso é margem)
        float padU = outlineWidth * 1.25f / w;
        float padV = outlineWidth * 1.25f / h;
        float[] us = { -padU, 1f + padU, 1f + padU, -padU };
        float[] vs = { -padV, -padV, 1f + padV, 1f + padV };

        // Visto do lado da seta azul (frente) a imagem lê-se normalmente; 'flip' inverte isto.
        float sign = flipImageHorizontally ? 1f : -1f;
        var verts = new Vector3[4];
        var uvs = new Vector2[4];
        for (int i = 0; i < 4; i++)
        {
            verts[i] = new Vector3(sign * (us[i] - 0.5f) * w, (vs[i] - 0.5f) * h, 0f);
            uvs[i] = new Vector2(us[i], vs[i]);
        }

        var mesh = new Mesh { name = "WallBuyImage" };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        imageMaterial = new Material(outlineMaterial) { name = "WallBuyImage (instance)" };
        imageMaterial.SetTexture("_MainTex", tex);
        imageMaterial.SetVector("_UVRect", uvRect);
        imageMaterial.SetColor("_Color", imageTint);
        imageMaterial.SetColor(OutlineColorId, outlineColor);
        imageMaterial.SetVector("_OutlineUV", new Vector4(outlineWidth / w, outlineWidth / h, 0f, 0f));

        var go = new GameObject("WeaponImage");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = imageOffset;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = imageMaterial;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    private void SetOutlineNearby(bool nearby)
    {
        if (imageMaterial != null)
            imageMaterial.SetColor(OutlineColorId, nearby ? outlineColorNearby : outlineColor);
    }

    // Ajuda a posicionar: retângulo da imagem e seta para onde ela está virada
    private void OnDrawGizmosSelected()
    {
        float aspect = 0.5f;
        if (weaponPrefab != null && weaponPrefab.BaseData != null && weaponPrefab.BaseData.icon != null)
        {
            Rect rr = weaponPrefab.BaseData.icon.rect;
            aspect = rr.height / rr.width;
        }
        float w = Mathf.Max(0.01f, imageWidth);

        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = outlineColor;
        Gizmos.DrawWireCube(imageOffset, new Vector3(w, w * aspect, 0.01f));
        Gizmos.color = Color.blue;
        Gizmos.DrawLine(imageOffset, imageOffset + Vector3.forward * 0.4f);
    }

    // ================================================================== Jogador local
    private void OnTriggerEnter(Collider other)
    {
        var weaponManager = other.GetComponentInParent<WeaponManager>();

        if (weaponManager != null && weaponManager.IsOwner)
        {
            isLocalPlayerNearby = true;
            localWeaponManager = weaponManager;
            localHUD = FindAnyObjectByType<LocalPlayerHUD>();
            SetOutlineNearby(true);
            RefreshPrompt();
        }
    }

    private void OnTriggerExit(Collider other)
    {
        var weaponManager = other.GetComponentInParent<WeaponManager>();

        if (weaponManager != null && weaponManager.IsOwner)
        {
            isLocalPlayerNearby = false;
            localWeaponManager = null;
            SetOutlineNearby(false);

            if (localHUD != null)
            {
                localHUD.HidePrompt();
                localHUD = null;
            }
            shownPrompt = null;
        }
    }

    private void Update()
    {
        if (!isLocalPlayerNearby) return;

        RefreshPrompt(); // muda sozinho para "já tens esta arma" quando for o caso

        var kb = Keyboard.current;
        if (kb != null && !ChatBox.IsTyping && kb.fKey.wasPressedThisFrame)
        {
            if (blockIfAlreadyOwned && OwnsWeapon(localWeaponManager)) return;
            RequestBuyServerRpc();
        }
    }

    private void RefreshPrompt()
    {
        if (localHUD == null) localHUD = FindAnyObjectByType<LocalPlayerHUD>();
        if (localHUD == null) return;

        string wanted = (blockIfAlreadyOwned && OwnsWeapon(localWeaponManager))
            ? string.Format(ownedPrompt, DisplayName)
            : string.Format(buyPrompt, DisplayName, cost);

        if (wanted == shownPrompt) return;
        localHUD.ShowPrompt(wanted);
        shownPrompt = wanted;
    }

    // ================================================================== Servidor
    [Rpc(SendTo.Server)]
    private void RequestBuyServerRpc(RpcParams rpcParams = default)
    {
        if (weaponPrefab == null) return;

        // O id vem da rede (não pode ser forjado pelo cliente)
        ulong clientId = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out NetworkClient client)) return;

        var player = client.PlayerObject;
        if (player == null) return;

        var points = player.GetComponent<PlayerPoints>();
        var weaponManager = player.GetComponent<WeaponManager>();
        if (points == null || weaponManager == null) return;

        if (!IsPlayerInRange(player.transform.position)) return;
        if (blockIfAlreadyOwned && OwnsWeapon(weaponManager)) return;

        // Slot vazio primeiro; se não houver, troca a arma que o jogador tem na mão
        int slot = FindEmptySlot(weaponManager);
        bool usedEmptySlot = slot >= 0;
        if (!usedEmptySlot) slot = weaponManager.activeSlotIndex.Value;

        if (!points.TrySpendPoints(cost)) return;

        weaponManager.GiveWeapon(weaponPrefab, slot);

        if (usedEmptySlot && equipWhenBoughtInEmptySlot)
            weaponManager.activeSlotIndex.Value = slot;
    }

    private static int FindEmptySlot(WeaponManager weaponManager)
    {
        for (int i = 0; i < SlotCount; i++)
            if (weaponManager.GetWeapon(i) == null) return i;
        return -1;
    }

    private bool OwnsWeapon(WeaponManager weaponManager)
    {
        if (weaponManager == null || weaponPrefab == null || weaponPrefab.BaseData == null) return false;

        for (int i = 0; i < SlotCount; i++)
        {
            Weapon w = weaponManager.GetWeapon(i);
            if (w != null && w.BaseData == weaponPrefab.BaseData) return true;
        }
        return false;
    }

    // Confirma no servidor que o jogador está mesmo perto desta wallbuy
    private bool IsPlayerInRange(Vector3 position)
    {
        if (triggerColliders == null || triggerColliders.Length == 0) return true;

        foreach (var c in triggerColliders)
        {
            if (c == null) continue;
            if (Vector3.Distance(c.bounds.ClosestPoint(position), position) <= ServerRangeMargin) return true;
        }
        return false;
    }
}
