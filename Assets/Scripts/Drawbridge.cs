using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

// Ponte levadiça: o jogador puxa a alavanca com F, a alavanca roda e depois a ponte desce
// até encaixar na ponte fixa. Vai no objeto pai (PonteMovel), que precisa de um NetworkObject.
// Os pivots não precisam de estar em baixo: a dobradiça é calculada a partir da malha.
public class Drawbridge : NetworkBehaviour
{
    [Header("Objetos")]
    [Tooltip("A ponte que desce.")]
    public Transform bridge;
    [Tooltip("A alavanca (a parte que roda, não a base).")]
    public Transform lever;
    [Tooltip("Desligados quando a ponte acaba de descer (ex: a InvisibleWall no início da ponte fixa).")]
    public GameObject[] disableWhenLowered;

    [Header("Ponte")]
    [Tooltip("Graus em Z. Negativo = o topo cai para +X, positivo = cai para -X.")]
    public float bridgeAngle = -90f;
    public float bridgeDuration = 3f;
    [Tooltip("Roda à volta da aresta de baixo da malha, do lado do castelo. Desliga se o pivot já estiver na dobradiça.")]
    public bool bridgeHingeAtBottom = true;

    [Header("Alavanca")]
    [Tooltip("Graus em Z somados à rotação que tem na cena. Está a -45: com 90 acaba em 45.")]
    public float leverAngle = 90f;
    public float leverDuration = 0.6f;
    [Tooltip("Roda à volta do fundo da malha (onde encaixa na base). Desliga se o pivot já estiver em baixo.")]
    public bool leverHingeAtBottom = true;

    [Header("Interação")]
    public float maxUseDistance = 3f;
    public string prompt = "Pressione [F] para baixar a ponte";

    [Header("NavMesh")]
    [Tooltip("Cria um NavMeshObstacle (carve) no sítio onde a ponte fica deitada, ligado enquanto ela está levantada. " +
             "O NavMesh tem de ser baked com a ponte DESCIDA: botão direito no componente > Baixar ponte (para o bake do NavMesh).")]
    public bool blockNavMeshWhileRaised = true;

    [Header("Sons (opcionais)")]
    public AudioClip leverSound;
    public AudioClip bridgeSound;
    [Range(0f, 1f)] public float volume = 1f;

    private struct Hinge
    {
        public Quaternion startRot;
        public Vector3 offset;   // do pivot do objeto até à dobradiça (espaço local, já com escala)
        public Vector3 pivot;    // a dobradiça, no espaço do pai
    }

    private readonly NetworkVariable<bool> lowered = new NetworkVariable<bool>(false);

    private Hinge bridgeHinge, leverHinge;
    private NavMeshObstacle navBlocker;
    private float animTime;
    private bool animating, bridgeSoundPlayed;
    private bool promptShown;
    private LocalPlayerHUD localHUD;

    // Guardado pelo menu "Baixar ponte (para o bake)" para a conseguir pôr de volta
    [SerializeField, HideInInspector] private bool editorLowered;
    [SerializeField, HideInInspector] private Vector3 editorRaisedPos;
    [SerializeField, HideInInspector] private Quaternion editorRaisedRot;

    private float TotalTime => leverDuration + bridgeDuration;

    private void Awake()
    {
        if (editorLowered && bridge != null)
        {
            Debug.LogWarning("[Drawbridge] A ponte ficou descida no editor (faltou o 'Levantar ponte'). Pus de volta.", this);
            bridge.localPosition = editorRaisedPos;
            bridge.localRotation = editorRaisedRot;
            editorLowered = false;
        }

        if (bridge != null) bridgeHinge = MakeHinge(bridge, bridgeAngle, bridgeHingeAtBottom, true);
        if (lever != null) leverHinge = MakeHinge(lever, leverAngle, leverHingeAtBottom, false);

        if (blockNavMeshWhileRaised && bridge != null && TryGetLoweredBounds(bridgeHinge, out Bounds b))
        {
            var go = new GameObject("NavBlocker (ponte levantada)");
            go.transform.SetParent(transform, true);
            go.transform.SetPositionAndRotation(b.center, Quaternion.identity);
            navBlocker = go.AddComponent<NavMeshObstacle>();
            navBlocker.shape = NavMeshObstacleShape.Box;
            navBlocker.size = b.size + Vector3.up; // um pouco mais alto para apanhar o NavMesh por cima
            navBlocker.carving = true;
        }
    }

    public override void OnNetworkSpawn()
    {
        lowered.OnValueChanged += OnLoweredChanged;
        if (lowered.Value) SnapLowered(); // entrou depois de a ponte descer
    }

    public override void OnNetworkDespawn()
    {
        lowered.OnValueChanged -= OnLoweredChanged;
        HidePrompt();
    }

    private void OnLoweredChanged(bool oldValue, bool newValue)
    {
        if (!newValue) return;
        HidePrompt();
        animTime = 0f;
        animating = true;
        bridgeSoundPlayed = false;
        if (lever != null) Play(leverSound, lever.position);
    }

    private void Update()
    {
        if (animating)
        {
            animTime += Time.deltaTime;
            if (!bridgeSoundPlayed && animTime >= leverDuration)
            {
                bridgeSoundPlayed = true;
                if (bridge != null) Play(bridgeSound, bridge.position);
            }
            ApplyPose(animTime);
            if (animTime >= TotalTime) { animating = false; OnFullyLowered(); }
            return;
        }

        if (!IsSpawned || lowered.Value) return;
        UpdateLocalPrompt();
    }

    // ---------------------------------------------------------------- Animação
    private void ApplyPose(float time)
    {
        float l = leverDuration > 0f ? Mathf.Clamp01(time / leverDuration) : 1f;
        float b = bridgeDuration > 0f ? Mathf.Clamp01((time - leverDuration) / bridgeDuration)
                                      : (time >= leverDuration ? 1f : 0f);
        if (lever != null) Rotate(lever, leverHinge, leverAngle * Mathf.SmoothStep(0f, 1f, l));
        if (bridge != null) Rotate(bridge, bridgeHinge, bridgeAngle * Mathf.SmoothStep(0f, 1f, b));
    }

    private void SnapLowered()
    {
        animating = false;
        ApplyPose(TotalTime);
        OnFullyLowered();
    }

    private void OnFullyLowered()
    {
        if (disableWhenLowered != null)
            foreach (var go in disableWhenLowered) if (go != null) go.SetActive(false);
        if (navBlocker != null) navBlocker.enabled = false; // os zombies já podem atravessar
    }

    private static void Rotate(Transform t, Hinge h, float angle)
    {
        Quaternion r = h.startRot * Quaternion.AngleAxis(angle, Vector3.forward);
        t.localRotation = r;
        t.localPosition = h.pivot - r * h.offset;
    }

    private static Hinge MakeHinge(Transform t, float angle, bool atBottom, bool sideOfFall)
    {
        Vector3 local = Vector3.zero;
        var mf = t.GetComponent<MeshFilter>();
        if (atBottom && mf != null && mf.sharedMesh != null)
        {
            Bounds mb = mf.sharedMesh.bounds;
            local = new Vector3(mb.center.x, mb.min.y, mb.center.z);
            // ao rodar em Z o topo vai para (-sin, cos): a dobradiça fica na aresta desse lado
            if (sideOfFall) local.x = -Mathf.Sin(angle * Mathf.Deg2Rad) >= 0f ? mb.min.x : mb.max.x;
        }
        var h = new Hinge { startRot = t.localRotation, offset = Vector3.Scale(local, t.localScale) };
        h.pivot = t.localPosition + h.startRot * h.offset;
        return h;
    }

    // Caixa (no mundo) que a ponte ocupa quando está deitada
    private bool TryGetLoweredBounds(Hinge h, out Bounds result)
    {
        result = default;
        var mf = bridge.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return false;

        Quaternion r = h.startRot * Quaternion.AngleAxis(bridgeAngle, Vector3.forward);
        Vector3 p = h.pivot - r * h.offset;
        Matrix4x4 m = (bridge.parent != null ? bridge.parent.localToWorldMatrix : Matrix4x4.identity)
                      * Matrix4x4.TRS(p, r, bridge.localScale);

        Bounds mb = mf.sharedMesh.bounds;
        result = new Bounds(m.MultiplyPoint3x4(mb.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
            result.Encapsulate(m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, corner)));
        }
        return true;
    }

    // ---------------------------------------------------------------- Aviso "Pressione F"
    private void UpdateLocalPrompt()
    {
        var player = NetworkManager.LocalClient != null ? NetworkManager.LocalClient.PlayerObject : null;
        bool canUse = player != null && lever != null && !PerkMenu.IsOpen && !PauseMenu.IsOpen && !ChatBox.IsTyping
                      && Vector3.Distance(player.transform.position, lever.position) <= maxUseDistance;
        if (canUse && player.TryGetComponent(out PlayerHealth health) && health.IsDowned) canUse = false;

        if (!canUse) { HidePrompt(); return; }

        if (!promptShown)
        {
            if (localHUD == null) localHUD = FindAnyObjectByType<LocalPlayerHUD>();
            if (localHUD != null) { localHUD.ShowPrompt(prompt); promptShown = true; }
        }

        var kb = Keyboard.current;
        if (kb != null && !ChatBox.IsTyping && kb.fKey.wasPressedThisFrame) PullRpc();
    }

    private void HidePrompt()
    {
        if (promptShown && localHUD != null) localHUD.HidePrompt();
        promptShown = false;
    }

    // ---------------------------------------------------------------- Servidor
    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void PullRpc(RpcParams rpcParams = default)
    {
        if (lowered.Value || lever == null) return;

        ulong sender = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client) || client.PlayerObject == null) return;

        var health = client.PlayerObject.GetComponent<PlayerHealth>();
        if (health != null && health.IsDowned) return;
        if (Vector3.Distance(client.PlayerObject.transform.position, lever.position) > maxUseDistance + 1f) return; // folga pela latência

        lowered.Value = true; // todos os PCs animam
    }

    private void Play(AudioClip clip, Vector3 pos)
    {
        if (clip != null) AudioSource.PlayClipAtPoint(clip, pos, volume);
    }

    // ---------------------------------------------------------------- Editor
    [ContextMenu("Baixar agora (em Play, como host)")]
    private void DebugLower() { if (IsServer) lowered.Value = true; }

    [ContextMenu("Baixar ponte (para o bake do NavMesh)")]
    private void EditorLower()
    {
        if (Application.isPlaying || editorLowered || bridge == null) return;
#if UNITY_EDITOR
        UnityEditor.Undo.RecordObjects(new Object[] { bridge, this }, "Baixar ponte");
#endif
        editorRaisedPos = bridge.localPosition;
        editorRaisedRot = bridge.localRotation;
        Rotate(bridge, MakeHinge(bridge, bridgeAngle, bridgeHingeAtBottom, true), bridgeAngle);
        editorLowered = true;
    }

    [ContextMenu("Levantar ponte (depois do bake)")]
    private void EditorRaise()
    {
        if (Application.isPlaying || !editorLowered || bridge == null) return;
#if UNITY_EDITOR
        UnityEditor.Undo.RecordObjects(new Object[] { bridge, this }, "Levantar ponte");
#endif
        bridge.localPosition = editorRaisedPos;
        bridge.localRotation = editorRaisedRot;
        editorLowered = false;
    }

    private void OnDrawGizmosSelected()
    {
        if (bridge == null || Application.isPlaying || editorLowered) return;

        var bh = MakeHinge(bridge, bridgeAngle, bridgeHingeAtBottom, true);
        Gizmos.color = Color.yellow;
        Gizmos.DrawSphere(ToWorld(bridge, bh.pivot), 0.3f);
        if (TryGetLoweredBounds(bh, out Bounds b))
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireCube(b.center, b.size);
        }

        if (lever != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawSphere(ToWorld(lever, MakeHinge(lever, leverAngle, leverHingeAtBottom, false).pivot), 0.08f);
        }
    }

    private static Vector3 ToWorld(Transform t, Vector3 parentSpacePoint) =>
        t.parent != null ? t.parent.TransformPoint(parentSpacePoint) : parentSpacePoint;
}