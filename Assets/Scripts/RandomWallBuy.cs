using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Arma na parede com uma lista de armas possíveis. Quando o mapa carrega, o servidor escolhe UMA delas
/// (à sorte, se 'randomizeEveryRun' estiver ligado) e essa fica à venda durante toda a partida, igual para todos os jogadores.
/// O nome vem do próprio script da arma (WeaponData.weaponName) e a imagem na parede muda com a arma escolhida.
///
/// Compra: [F] perto da parede, paga 'cost' pontos; vai para o primeiro slot vazio (e fica equipada, se
/// 'equipWhenBoughtInEmptySlot') ou, com os slots todos cheios, substitui a arma que o jogador tem na mão.
///
/// Põe no objeto da parede, com um NetworkObject (colocado na cena) e um collider trigger à frente da parede.
/// O servidor decide tudo; o cliente só pede para comprar.
/// </summary>
[ExecuteAlways]
public class RandomWallBuy : NetworkBehaviour
{
    [System.Serializable]
    public class Entry
    {
        [Tooltip("O prefab da arma.")]
        public Weapon weapon;
        [Tooltip("Quanto custa esta arma, em pontos.")]
        [Min(0)] public int cost = 1300;
    }

    [Header("Armas possíveis (cada uma com o seu custo)")]
    public Entry[] weapons;
    [Tooltip("Ligado: cada vez que o mapa carrega, sai uma arma diferente da lista (à sorte). " +
             "Desligado: fica sempre a arma do 'Fixed Index'.")]
    public bool randomizeEveryRun = true;
    [Tooltip("Só com 'Randomize Every Run' desligado: qual arma da lista fica à venda (0 = a primeira).")]
    public int fixedIndex = 0;

    [Tooltip("Dá o mesmo nome a todas as paredes que partilham a mesma lista de armas. Nessas, a mesma arma não sai duas vezes " +
             "(só muda a posição). Vazio = sem regra, podem repetir-se.")]
    public string group = "";

    [Header("Interação")]
    [Tooltip("Distância máxima (em metros) a que o jogador pode comprar. Já não depende do collider trigger.")]
    [Min(0.5f)] public float interactRadius = 2.5f;
    [Tooltip("De onde se mede a distância ao jogador. Se vazio, usa a posição deste objeto.")]
    public Transform interactPoint;

    [Header("Inventário")]
    [Tooltip("Ao comprar para um slot vazio, equipa logo a arma nova.")]
    public bool equipWhenBoughtInEmptySlot = true;
    [Tooltip("Se o jogador já tiver esta arma, não a deixa comprar outra vez (e não gasta pontos).")]
    public bool blockIfAlreadyOwned = true;

    [Header("Texto no ecrã")]
    [Tooltip("{0} = nome da arma (vem do WeaponData), {1} = custo")]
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

    [Header("Debug")]
    public bool debugLog = false;

    [Header("Editor (só no editor, nunca aparece no jogo nem na build)")]
    [Tooltip("Mostra na Scene view a imagem da arma tal como aparece no jogo (com o contorno), mesmo com os Gizmos desligados. " +
             "Precisa do 'Outline Material'.")]
    public bool showImagePreview = true;
    [Tooltip("Qual arma da lista mostrar na pré-visualização (0 = a primeira).")]
    [Min(0)] public int editorPreviewIndex = 0;
    [Tooltip("Desenha também o retângulo, a seta e o texto como Gizmos (só aparecem com os Gizmos ligados).")]
    public bool showGizmoGuides = true;

    private const int SlotCount = 3;            // o WeaponManager tem 3 slots
    private const float ServerRangeMargin = 1.5f;

    // Índice (na lista 'weapons') da arma à venda. -1 = ainda nenhuma. Sincronizado: entra quem entrar, vê a mesma arma.
    private readonly NetworkVariable<int> chosen = new NetworkVariable<int>(-1);

    // Todas as paredes aleatórias da cena (o servidor usa-a para não repetir armas dentro de um grupo)
    private static readonly List<RandomWallBuy> All = new List<RandomWallBuy>();

    private bool isLocalPlayerNearby;
    private LocalPlayerHUD localHUD;
    private WeaponManager localWeaponManager;
    private string shownPrompt;

    private GameObject imageObject;
    private Mesh imageMesh;
    private Material imageMaterial;
    private static readonly int OutlineColorId = Shader.PropertyToID("_OutlineColor");

    // ================================================================== Arma escolhida
    private Entry ChosenEntry
    {
        get
        {
            int i = chosen.Value;
            return weapons != null && i >= 0 && i < weapons.Length ? weapons[i] : null;
        }
    }

    private Weapon ChosenWeapon => ChosenEntry != null ? ChosenEntry.weapon : null;

    /// <summary>O custo é o da arma que está à venda.</summary>
    private int ChosenCost => ChosenEntry != null ? ChosenEntry.cost : 0;

    /// <summary>O nome vem do script/dados da própria arma; se não houver, o nome do prefab.</summary>
    private string DisplayName
    {
        get
        {
            Weapon w = ChosenWeapon;
            if (w == null) return "weapon";
            if (w.BaseData != null && !string.IsNullOrEmpty(w.BaseData.weaponName)) return w.BaseData.weaponName;
            return w.name;
        }
    }

    // ================================================================== Setup
    public override void OnNetworkSpawn()
    {
        chosen.OnValueChanged += OnChosenChanged;
        if (!All.Contains(this)) All.Add(this);

        // O servidor escolhe uma vez, quando o mapa carrega
        if (IsServer && chosen.Value < 0) Roll();

        OnChosenChanged(-1, chosen.Value); // desenha a imagem de quem entra a meio
    }

    public override void OnNetworkDespawn()
    {
        chosen.OnValueChanged -= OnChosenChanged;
        All.Remove(this);
        ClearImage();
    }

    public override void OnDestroy()
    {
        ClearImage();
        base.OnDestroy();
    }

    private void OnChosenChanged(int previous, int current)
    {
        BuildWeaponImage();
        if (isLocalPlayerNearby)
        {
            SetOutlineNearby(true);
            shownPrompt = null;
            RefreshPrompt();
        }
    }

    // ================================================================== Sorteio (servidor)
    private void Roll()
    {
        if (!IsServer) return;

        var valid = new List<int>();
        if (weapons != null)
            for (int i = 0; i < weapons.Length; i++)
                if (weapons[i] != null && weapons[i].weapon != null) valid.Add(i);

        if (valid.Count == 0)
        {
            Debug.LogWarning($"[RandomWallBuy] {name}: nenhuma arma na lista. Arrasta prefabs para 'Weapons'.", this);
            return;
        }

        // Dentro do mesmo grupo, tira as armas que as outras paredes já escolheram
        if (!string.IsNullOrEmpty(group))
        {
            var free = new List<int>();
            foreach (int i in valid)
                if (!TakenInGroup(weapons[i].weapon)) free.Add(i);

            if (free.Count > 0) valid = free;
            else
                Debug.LogWarning($"[RandomWallBuy] {name}: o grupo '{group}' tem mais paredes do que armas diferentes, " +
                                 "por isso esta vai repetir uma arma. Adiciona mais armas à lista.", this);
        }

        int pick;
        if (randomizeEveryRun)
        {
            pick = valid[Random.Range(0, valid.Count)];
        }
        else
        {
            // Índice fixo; se apontar para uma entrada vazia, usa a primeira arma válida
            pick = valid.Contains(fixedIndex) ? fixedIndex : valid[0];
        }

        chosen.Value = pick;
        if (debugLog)
            Debug.Log($"[RandomWallBuy] {name}: saiu '{weapons[pick].weapon.name}' por {weapons[pick].cost} (índice {pick}, {(randomizeEveryRun ? "aleatório" : "fixo")})", this);
    }

    /// <summary>True se outra parede do mesmo grupo já tem esta arma à venda.</summary>
    private bool TakenInGroup(Weapon weapon)
    {
        foreach (RandomWallBuy other in All)
        {
            if (other == null || other == this || other.group != group) continue;

            Weapon theirs = other.ChosenWeapon;
            if (theirs == null) continue;
            if (theirs == weapon) return true;
            if (weapon.BaseData != null && theirs.BaseData == weapon.BaseData) return true; // outro prefab da mesma arma
        }
        return false;
    }

    /// <summary>Para testar: sorteia outra arma sem recarregar o mapa (só com o jogo a correr, no servidor/host).</summary>
    [ContextMenu("Sortear outra vez (em jogo, no host)")]
    private void RerollNow()
    {
        if (!Application.isPlaying || !IsServer) return;
        Roll();
    }

    // ================================================================== Imagem com contorno
    private void ClearImage()
    {
        if (imageObject != null) Destroy(imageObject);
        if (imageMesh != null) Destroy(imageMesh);
        if (imageMaterial != null) Destroy(imageMaterial);
        imageObject = null;
        imageMesh = null;
        imageMaterial = null;
    }

    private void BuildWeaponImage()
    {
        ClearImage();
        BuildImage(ChosenWeapon, "WeaponImage", out imageObject, out imageMesh, out imageMaterial);
    }

    /// <summary>Cria a imagem (quad com o ícone e o contorno) de uma arma, filha deste objeto. Usado no jogo e na pré-visualização do editor.</summary>
    private bool BuildImage(Weapon weapon, string objectName, out GameObject go, out Mesh mesh, out Material material)
    {
        go = null; mesh = null; material = null;
        if (!showWeaponImage || outlineMaterial == null || weapon == null) return false;

        Sprite icon = weapon.BaseData != null ? weapon.BaseData.icon : null;
        if (icon == null || icon.texture == null) return false;

        // Zona do ícone dentro da textura (0..1)
        Rect r;
        if (!icon.packed) r = icon.rect;
        else if (icon.packingMode == SpritePackingMode.Rectangle) r = icon.textureRect;
        else
        {
            Debug.LogWarning($"[RandomWallBuy] O ícone de '{weapon.name}' está num Sprite Atlas com packing Tight. Usa Rectangle ou tira-o do atlas.", this);
            return false;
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

        mesh = new Mesh { name = "RandomWallBuyImage" };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        material = new Material(outlineMaterial) { name = "RandomWallBuyImage (instance)" };
        material.SetTexture("_MainTex", tex);
        material.SetVector("_UVRect", uvRect);
        material.SetColor("_Color", imageTint);
        material.SetColor(OutlineColorId, outlineColor);
        material.SetVector("_OutlineUV", new Vector4(outlineWidth / w, outlineWidth / h, 0f, 0f));

        go = new GameObject(objectName);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = imageOffset;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return true;
    }

    private void SetOutlineNearby(bool nearby)
    {
        if (imageMaterial != null)
            imageMaterial.SetColor(OutlineColorId, nearby ? outlineColorNearby : outlineColor);
    }

    // Guias na Scene view (só com os Gizmos ligados): retângulo da imagem, seta para onde está virada, nome e custo
    private void OnDrawGizmos()
    {
        if (!showGizmoGuides) return;

        Entry sample = PreviewEntry();
        Sprite icon = sample != null && sample.weapon.BaseData != null ? sample.weapon.BaseData.icon : null;
        float aspect = icon != null && icon.rect.width > 0f ? icon.rect.height / icon.rect.width : 0.5f;
        float w = Mathf.Max(0.01f, imageWidth);
        float h = w * aspect;

        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = outlineColor;
        Gizmos.DrawWireCube(imageOffset, new Vector3(w, h, 0.01f));
        Gizmos.color = Color.blue;
        Gizmos.DrawLine(imageOffset, imageOffset + Vector3.forward * 0.4f);

        // Raio de interação
        Gizmos.matrix = Matrix4x4.identity;
        Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.6f);
        Gizmos.DrawWireSphere(InteractCenter, interactRadius);

#if UNITY_EDITOR
        Gizmos.matrix = Matrix4x4.identity;
        string weaponLabel = sample == null ? "(sem armas na lista)"
            : (sample.weapon.BaseData != null && !string.IsNullOrEmpty(sample.weapon.BaseData.weaponName)
                ? sample.weapon.BaseData.weaponName : sample.weapon.name) + $"  [{sample.cost}]";
        string groupLabel = string.IsNullOrEmpty(group) ? "" : $"\ngrupo: {group}";
        string hint = outlineMaterial == null ? "\n(põe o Outline Material para ver a imagem)" : "";
        UnityEditor.Handles.Label(transform.TransformPoint(imageOffset + Vector3.up * (h * 0.5f + 0.1f)),
            $"Parede aleatória: {weaponLabel}{groupLabel}{hint}");
#endif
    }

    /// <summary>A arma de exemplo para o editor: a de 'editorPreviewIndex', ou a primeira válida.</summary>
    private Entry PreviewEntry()
    {
        if (weapons == null) return null;
        if (editorPreviewIndex < weapons.Length && weapons[editorPreviewIndex] != null && weapons[editorPreviewIndex].weapon != null)
            return weapons[editorPreviewIndex];
        foreach (Entry candidate in weapons)
            if (candidate != null && candidate.weapon != null) return candidate;
        return null;
    }

    // ================================================================== Jogador local
    private Vector3 InteractCenter => (interactPoint != null ? interactPoint : transform).position;

    private bool IsInRange(Vector3 position, float margin = 0f)
    {
        return Vector3.Distance(position, InteractCenter) <= interactRadius + margin;
    }

    // Vê todos os frames se o jogador local está dentro do raio (substitui o collider trigger)
    private void UpdateNearby()
    {
        var nm = NetworkManager.Singleton;
        NetworkObject player = nm != null && nm.LocalClient != null ? nm.LocalClient.PlayerObject : null;
        WeaponManager weaponManager = player != null ? player.GetComponent<WeaponManager>() : null;

        bool nearby = weaponManager != null && IsInRange(player.transform.position);
        if (nearby == isLocalPlayerNearby) return;

        isLocalPlayerNearby = nearby;
        SetOutlineNearby(nearby);
        shownPrompt = null;

        if (nearby)
        {
            localWeaponManager = weaponManager;
            localHUD = FindAnyObjectByType<LocalPlayerHUD>();
            RefreshPrompt();
        }
        else
        {
            localWeaponManager = null;
            if (localHUD != null)
            {
                localHUD.HidePrompt();
                localHUD = null;
            }
        }
    }

    private void Update()
    {
        if (!IsSpawned) return;

        UpdateNearby();
        if (!isLocalPlayerNearby || ChosenWeapon == null) return;

        RefreshPrompt(); // muda sozinho para "já tens esta arma" quando for o caso

        if (PerkMenu.IsOpen) return;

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
        if (localHUD == null || ChosenWeapon == null) return;

        string wanted = (blockIfAlreadyOwned && OwnsWeapon(localWeaponManager))
            ? string.Format(ownedPrompt, DisplayName)
            : string.Format(buyPrompt, DisplayName, ChosenCost);

        if (wanted == shownPrompt) return;
        localHUD.ShowPrompt(wanted);
        shownPrompt = wanted;
    }

    // ================================================================== Servidor
    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void RequestBuyServerRpc(RpcParams rpcParams = default)
    {
        Weapon weaponPrefab = ChosenWeapon;
        if (weaponPrefab == null) return;

        // O id vem da rede (não pode ser forjado pelo cliente)
        ulong clientId = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client)) return;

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

        if (!points.TrySpendPoints(ChosenCost)) return;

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
        Weapon weaponPrefab = ChosenWeapon;
        if (weaponManager == null || weaponPrefab == null || weaponPrefab.BaseData == null) return false;

        for (int i = 0; i < SlotCount; i++)
        {
            Weapon w = weaponManager.GetWeapon(i);
            if (w != null && w.BaseData == weaponPrefab.BaseData) return true;
        }
        return false;
    }

    // Confirma no servidor que o jogador está mesmo perto desta parede (com folga para o atraso da rede)
    private bool IsPlayerInRange(Vector3 position) => IsInRange(position, ServerRangeMargin);

    // ================================================================== Pré-visualização no editor
#if UNITY_EDITOR
    // A imagem real (a mesma do jogo) num objeto escondido que NÃO é guardado na cena nem vai para a build.
    private const string PreviewName = "__EditorPreview (RandomWallBuy)";
    private bool previewQueued;

    private void OnEnable() { RequestEditorPreview(); }
    private void OnDisable() { DestroyEditorPreview(); }

    private void RequestEditorPreview()
    {
        if (previewQueued) return;
        previewQueued = true;

        // Criar objetos dentro do OnValidate/OnEnable não é permitido: faz-se logo a seguir
        UnityEditor.EditorApplication.delayCall += () =>
        {
            previewQueued = false;
            if (this != null) RefreshEditorPreview();
        };
    }

    private void RefreshEditorPreview()
    {
        DestroyEditorPreview();
        if (Application.isPlaying || !showImagePreview) return;
        if (UnityEditor.EditorUtility.IsPersistent(this)) return; // o prefab no Project, não um objeto aberto

        Entry entry = PreviewEntry();
        if (entry == null) return;

        if (BuildImage(entry.weapon, PreviewName, out GameObject go, out Mesh mesh, out Material material))
        {
            go.hideFlags = HideFlags.HideAndDontSave;
            mesh.hideFlags = HideFlags.HideAndDontSave;
            material.hideFlags = HideFlags.HideAndDontSave;
        }
    }

    private void DestroyEditorPreview()
    {
        // Procura pelo nome, porque depois de recompilar o script perde-se a referência
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child != null && child.name == PreviewName)
            {
                var filter = child.GetComponent<MeshFilter>();
                var renderer = child.GetComponent<MeshRenderer>();
                if (filter != null && filter.sharedMesh != null) DestroyImmediate(filter.sharedMesh);
                if (renderer != null && renderer.sharedMaterial != null) DestroyImmediate(renderer.sharedMaterial);
                DestroyImmediate(child.gameObject);
            }
        }
    }
#endif

    // ================================================================== Editor
    private void OnValidate()
    {
        fixedIndex = Mathf.Max(0, fixedIndex);
        editorPreviewIndex = Mathf.Max(0, editorPreviewIndex);
#if UNITY_EDITOR
        RequestEditorPreview();
#endif
        if (weapons != null && weapons.Length > 0) fixedIndex = Mathf.Min(fixedIndex, weapons.Length - 1);
    }
}