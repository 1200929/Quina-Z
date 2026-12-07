using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Peça da espada (0 lâmina, 1 guarda, 2 punho) que se apanha com F. Pode começar escondida e ser
/// lançada (ex: a guarda sai do poço quando uma granada sagrada rebenta lá dentro).
/// </summary>
public class SwordPartPickup : NetworkBehaviour
{
    [Header("Peça")]
    [Tooltip("0 = lâmina (Blade), 1 = guarda (Guard), 2 = punho (Handle).")]
    [Range(0, 2)] public int part = 1;
    public string partName = "Sword Guard";
    [Tooltip("Filho com o modelo da peça (arrasta o FILHO da Hierarchy, não o .fbx da pasta Project).")]
    public GameObject model;
    [Tooltip("Centra o modelo neste objeto (o pivot dos .fbx da espada está longe da peça).")]
    public bool centerModel = true;
    public float maxPickupDistance = 4f;

    [Header("Escondida até ser lançada")]
    public bool startHidden = false;
    [Tooltip("De onde sai (ex: fundo do poço).")]
    public Transform launchFrom;
    [Tooltip("Onde cai (a altura não importa: assenta no chão por baixo). Vazio = onde este objeto está.")]
    public Transform landAt;
    [Tooltip("Ligado = assenta na superfície por baixo do Land At. Desligado = fica exatamente no Land At.")]
    public bool snapToSurface = true;
    public float launchHeight = 4f;
    public float launchDuration = 1.4f;
    public float launchSpinSpeed = 720f;
    public AudioClip launchSound;

    [Header("À espera de ser apanhada")]
    [Tooltip("Espaço entre o chão e o fundo da peça.")]
    public float idleHeight = 0.1f;
    public float idleBob = 0.12f;
    public float idleSpinSpeed = 60f;

    private const byte Hidden = 0, Available = 1, PickedUp = 2;
    private readonly NetworkVariable<byte> state = new NetworkVariable<byte>(Hidden);
    private readonly NetworkVariable<double> launchTime = new NetworkVariable<double>(-1);

    private static readonly List<SwordPartPickup> all = new List<SwordPartPickup>();

    /// <summary>A equipa já apanhou esta peça?</summary>
    public static bool TeamHas(int part)
    {
        foreach (var p in all)
            if (p != null && p.part == part && p.state.Value == PickedUp) return true;
        return false;
    }

    private Vector3 restPosition;
    private Collider trigger;
    private bool localInside;
    private bool promptShown;
    private LocalPlayerHUD localHUD;

    private bool Landed => launchTime.Value < 0 || NetworkManager.ServerTime.Time >= launchTime.Value + launchDuration;
    private bool CanPick => state.Value == Available && Landed;
    private Vector3 StartPoint => launchFrom != null ? launchFrom.position : restPosition - Vector3.up * 3f;

    private void Awake()
    {
        // O Model tem de ser um objeto da cena (o filho), nunca o .fbx da pasta Project
        if (model != null && !model.scene.IsValid())
        {
            Debug.LogError($"[SwordPart] '{name}': o campo Model aponta para o ficheiro {model.name} (Project). " +
                           "Arrasta o FILHO da Hierarchy para o campo Model.", this);
            model = null;
        }

        trigger = GetComponent<Collider>();

        float halfHeight = 0f;
        if (model != null && TryGetModelBounds(out Bounds b))
        {
            if (centerModel) model.transform.position += transform.position - b.center; // centro do modelo = este objeto
            halfHeight = b.extents.y;
        }
        restPosition = FindRestPosition(halfHeight);
    }

    /// <summary>Tamanho do modelo a partir das meshes (funciona mesmo com o modelo desligado).</summary>
    private bool TryGetModelBounds(out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds mb = mf.sharedMesh.bounds;
            Matrix4x4 m = mf.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mb.center + Vector3.Scale(mb.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 p = m.MultiplyPoint3x4(corner);
                if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; }
                else bounds.Encapsulate(p);
            }
        }
        return any;
    }

    private Vector3 FindRestPosition(float halfHeight)
    {
        Vector3 p = landAt != null ? landAt.position : transform.position;
         if (snapToSurface && Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 10f, ~0, QueryTriggerInteraction.Ignore))
            p.y = hit.point.y;
        return p + Vector3.up * (halfHeight + idleHeight);
    }

    public override void OnNetworkSpawn()
    {
        all.Add(this);
        state.OnValueChanged += OnStateChanged;
        launchTime.OnValueChanged += OnLaunchTimeChanged;
        if (IsServer && state.Value == Hidden && !startHidden) state.Value = Available;
        ApplyState();
    }

    public override void OnNetworkDespawn()
    {
        all.Remove(this);
        state.OnValueChanged -= OnStateChanged;
        launchTime.OnValueChanged -= OnLaunchTimeChanged;
    }

    private void OnStateChanged(byte oldValue, byte newValue) => ApplyState();

    private void OnLaunchTimeChanged(double oldValue, double newValue)
    {
        // Som só para quem viu o lançamento agora (não para quem entra a meio)
        if (launchSound != null && newValue >= 0 && NetworkManager.ServerTime.Time - newValue < 1.0)
            AudioSource.PlayClipAtPoint(launchSound, StartPoint);
    }

    private void ApplyState()
    {
        bool visible = state.Value == Available;
        if (model != null) model.SetActive(visible);
        if (trigger != null) trigger.enabled = visible;
        if (state.Value == PickedUp) SwordParts.Owned[part] = true; // TAB mostra o ícone cheio
        if (!visible) HidePrompt();
    }

    // ---------------------------------------------------------------- Movimento + aviso (todos os PCs)
    private void Update()
    {
        if (!IsSpawned || state.Value != Available) return;

        if (!Landed)
        {
            // Arco do poço até ao sítio onde cai, sempre a rodar
            float t = Mathf.Clamp01((float)(NetworkManager.ServerTime.Time - launchTime.Value) / launchDuration);
            Vector3 p = Vector3.Lerp(StartPoint, restPosition, t);
            p.y += 4f * launchHeight * t * (1f - t);
            transform.position = p;
            transform.rotation = Quaternion.Euler(t * launchSpinSpeed, t * launchSpinSpeed * 0.6f, 0f);
        }
        else
        {
            // À espera: sobe/desce e roda devagar para se ver bem
            transform.position = restPosition + Vector3.up * (Mathf.Sin(Time.time * 2f) * idleBob);
            transform.rotation = Quaternion.Euler(0f, Time.time * idleSpinSpeed, 0f);
        }

        // Aviso "Press F"
        bool show = localInside && CanPick;
        if (show && !promptShown)
        {
            if (localHUD == null) localHUD = FindAnyObjectByType<LocalPlayerHUD>();
            if (localHUD != null) { localHUD.ShowPrompt($"Pressione [F] para apanhar {partName}"); promptShown = true; }
        }
        else if (!show && promptShown) HidePrompt();

        var kb = Keyboard.current;
        if (show && kb != null && !ChatBox.IsTyping && kb.fKey.wasPressedThisFrame) PickUpRpc();
    }

    private void HidePrompt()
    {
        if (promptShown && localHUD != null) localHUD.HidePrompt();
        promptShown = false;
    }

    private void OnTriggerEnter(Collider other)
    {
        var wm = other.GetComponentInParent<WeaponManager>();
        if (wm != null && wm.IsOwner) localInside = true;
    }

    private void OnTriggerExit(Collider other)
    {
        var wm = other.GetComponentInParent<WeaponManager>();
        if (wm != null && wm.IsOwner) { localInside = false; HidePrompt(); }
    }

    // ---------------------------------------------------------------- Servidor
    /// <summary>Faz a peça sair (ex: do poço). Só no servidor, só uma vez.</summary>
    public void LaunchServer()
    {
        if (!IsServer || state.Value != Hidden) return;
        launchTime.Value = NetworkManager.ServerTime.Time;
        state.Value = Available;
        Debug.Log($"[SwordPart] {partName} lançada!", this);
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void PickUpRpc(RpcParams rpcParams = default)
    {
        if (!CanPick) return; // escondida, ainda a voar, ou já apanhada

        ulong sender = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client) || client.PlayerObject == null) return;

        var health = client.PlayerObject.GetComponent<PlayerHealth>();
        if (health != null && health.IsDowned) return;
        if (Vector3.Distance(client.PlayerObject.transform.position, transform.position) > maxPickupDistance) return;

        state.Value = PickedUp; // sincroniza para todos → SwordParts.Owned no HUD
    }
}