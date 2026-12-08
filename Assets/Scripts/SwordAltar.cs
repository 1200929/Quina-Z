using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;


public class SwordAltar : NetworkBehaviour
{
    [Header("Espada montada")]
    [Tooltip("Lâmina, guarda e punho (modelos na cena), filhos do MESMO objeto e já arrumados como a espada final.")]
    public Transform[] partModels = new Transform[3];
    [Tooltip("Arma que o jogador recebe (swordpuzzle.prefab).")]
    public Weapon swordWeapon;

    [Header("Animação")]
    public float assembleTime = 3f;
    [Tooltip("Distância a que as peças aparecem à volta do altar.")]
    public float scatterRadius = 1.5f;
    [Tooltip("Quanto abaixo da posição final as peças começam (a sair do altar).")]
    public float scatterDrop = 0.8f;
    public float partSpinSpeed = 540f;
    public float readySpinSpeed = 45f;
    public float readyBob = 0.1f;

    [Header("Clarão")]
    [Tooltip("Luz do clarão. Vazio = cria uma automaticamente.")]
    public Light flashLight;
    public float flashIntensity = 30f;
    public float flashRange = 15f;
    public Color flashColor = new Color(1f, 0.95f, 0.8f);
    public float flashDuration = 0.8f;
    [Tooltip("O ecrã fica branco (encandeia) para quem está perto.")]
    public bool screenFlash = true;
    [Tooltip("Até esta distância o ecrã fica totalmente branco.")]
    public float screenFlashFullDistance = 15f;
    [Tooltip("A partir desta distância já não se nota.")]
    public float screenFlashMaxDistance = 40f;
    [Tooltip("Segundos em branco total antes de começar a desaparecer.")]
    public float screenFlashHold = 0.25f;
    [Tooltip("O clarão começa estes segundos ANTES de as peças encaixarem (para esconder o encaixe).")]
    public float flashLead = 0.15f;
    public AudioClip flashSound;
    [Range(0f, 1f)] public float flashVolume = 1f;

    [Header("Avisos")]
    public float maxUseDistance = 4f;
    public string placePrompt = "Pressione [F] para colocar as partes da espada";
    public string missingPrompt = "O altar precisa das 3 peças da espada";
    public string takePrompt = "Pressione [F] para pegar a espada";

    private const byte Locked = 0, Assembling = 1, Ready = 2, Taken = 3;
    private readonly NetworkVariable<byte> state = new NetworkVariable<byte>(Locked);
    private readonly NetworkVariable<double> startTime = new NetworkVariable<double>(-1);

    private Transform swordRoot;
    private Vector3 rootLocalPos;
    private Quaternion rootLocalRot;
    private Vector3[] targetPos, scatterPos;
    private Quaternion[] targetRot;
    private Vector3[] spinAxis;
    private AudioSource source;
    private bool flashPlayed;
    private UnityEngine.UI.Image whiteout;

    private Transform localPlayer;
    private LocalPlayerHUD localHUD;
    private string shownPrompt;

    private bool TeamHasAllParts => SwordParts.Has(0) && SwordParts.Has(1) && SwordParts.Has(2);

    private void Awake()
    {
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.minDistance = 5f;
        source.maxDistance = 60f;

        if (partModels == null || partModels.Length == 0 || partModels[0] == null)
        {
            Debug.LogError("[Altar] Faltam as peças em 'Part Models'.", this);
            return;
        }

        swordRoot = partModels[0].parent;
        rootLocalPos = swordRoot.localPosition;
        rootLocalRot = swordRoot.localRotation;

        int n = partModels.Length;
        targetPos = new Vector3[n]; targetRot = new Quaternion[n];
        scatterPos = new Vector3[n]; spinAxis = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            if (partModels[i] == null) continue;
            if (partModels[i].parent != swordRoot)
                Debug.LogWarning($"[Altar] '{partModels[i].name}' não é filho do mesmo objeto que as outras peças.", partModels[i]);

            targetPos[i] = partModels[i].localPosition;   // posição final = como estão na cena
            targetRot[i] = partModels[i].localRotation;

            float a = i * Mathf.PI * 2f / n;
            scatterPos[i] = new Vector3(Mathf.Cos(a) * scatterRadius, -scatterDrop, Mathf.Sin(a) * scatterRadius);
            spinAxis[i] = new Vector3(Mathf.Cos(a + 1f), 1f, Mathf.Sin(a + 1f)).normalized;
        }

        if (flashLight == null)
        {
            var go = new GameObject("FlashLight");
            go.transform.SetParent(swordRoot, false);
            flashLight = go.AddComponent<Light>();
            flashLight.type = LightType.Point;
            flashLight.shadows = LightShadows.None;
        }
        flashLight.color = flashColor;
        flashLight.range = flashRange;
        flashLight.intensity = 0f;
        flashLight.enabled = false;
    }

    public override void OnNetworkSpawn()
    {
        state.OnValueChanged += OnStateChanged;
        ApplyVisibility();
        // Quem entra depois do clarão não o vê outra vez
        if (state.Value != Locked) flashPlayed = true;
    }

    public override void OnNetworkDespawn()
    {
        state.OnValueChanged -= OnStateChanged;
    }

    private void OnStateChanged(byte oldValue, byte newValue) => ApplyVisibility();

    private void ApplyVisibility()
    {
        bool visible = state.Value == Assembling || state.Value == Ready;
        foreach (var p in partModels) if (p != null) p.gameObject.SetActive(visible);
    }

    // ---------------------------------------------------------------- Animação + aviso (todos os PCs)
    private void Update()
    {
        if (!IsSpawned || swordRoot == null) return;

        if (state.Value == Assembling || state.Value == Ready)
        {
            float t = Mathf.Clamp01((float)(NetworkManager.ServerTime.Time - startTime.Value) / assembleTime);
            AnimateParts(t);

            if (t >= 1f - flashLead / assembleTime && !flashPlayed)
            {
                flashPlayed = true;
                StartCoroutine(Flash());
            }
        }

        UpdatePrompt();
    }

    private void AnimateParts(float t)
    {
        float e = t * t * (3f - 2f * t); // suaviza o início e o fim

        for (int i = 0; i < partModels.Length; i++)
        {
            if (partModels[i] == null) continue;
            Vector3 p = Vector3.Lerp(scatterPos[i], targetPos[i], e);
            p.y += Mathf.Sin(t * Mathf.PI) * 0.6f;                       // sobe em arco
            partModels[i].localPosition = p;
            float spin = (1f - e) * partSpinSpeed * t;                    // gira cada vez menos até encaixar
            partModels[i].localRotation = Quaternion.AngleAxis(spin, spinAxis[i]) * targetRot[i];
        }

        // Montada: a espada inteira flutua e roda devagar
        if (t >= 1f)
        {
            swordRoot.localPosition = rootLocalPos + Vector3.up * (Mathf.Sin(Time.time * 2f) * readyBob);
            swordRoot.localRotation = rootLocalRot * Quaternion.Euler(0f, Time.time * readySpinSpeed, 0f);
        }
    }

    private IEnumerator Flash()
    {
        if (flashSound != null) source.PlayOneShot(flashSound, flashVolume);

        // Força do branco no ecrã: 1 perto do altar, 0 longe
        float strength = 0f;
        if (screenFlash)
        {
            var player = NetworkManager.LocalClient != null ? NetworkManager.LocalClient.PlayerObject : null;
            if (player != null)
            {
                float d = Vector3.Distance(player.transform.position, swordRoot.position);
                strength = 1f - Mathf.InverseLerp(screenFlashFullDistance, screenFlashMaxDistance, d);
            }
        }
        var white = strength > 0f ? GetWhiteout() : null;

        flashLight.enabled = true;
        float total = screenFlashHold + flashDuration, time = 0f;
        while (time < total)
        {
            time += Time.deltaTime;
            float k = time < screenFlashHold ? 1f : 1f - (time - screenFlashHold) / flashDuration;
            flashLight.intensity = flashIntensity * k * k;
            if (white != null) white.color = new Color(1f, 1f, 1f, strength * k);
            yield return null;
        }

        flashLight.intensity = 0f;
        flashLight.enabled = false;
        if (white != null) white.color = new Color(1f, 1f, 1f, 0f);
    }

    /// <summary>Imagem branca por cima de tudo (incluindo o HUD), criada só quando é precisa.</summary>
    private UnityEngine.UI.Image GetWhiteout()
    {
        if (whiteout != null) return whiteout;

        var canvasGo = new GameObject("AltarFlash", typeof(Canvas));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;

        var imgGo = new GameObject("White", typeof(RectTransform), typeof(UnityEngine.UI.Image));
        imgGo.transform.SetParent(canvasGo.transform, false);
        var rt = (RectTransform)imgGo.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;

        whiteout = imgGo.GetComponent<UnityEngine.UI.Image>();
        whiteout.color = new Color(1f, 1f, 1f, 0f);
        whiteout.raycastTarget = false;
        return whiteout;
    }

    private void UpdatePrompt()
    {
        string wanted = null;
        if (localPlayer != null)
        {
            if (Vector3.Distance(localPlayer.position, transform.position) > maxUseDistance + 1.5f)
                localPlayer = null; // teleportado: o OnTriggerExit pode não chegar
            else if (state.Value == Locked)
                wanted = TeamHasAllParts ? placePrompt : missingPrompt;
            else if (state.Value == Ready)
                wanted = takePrompt;
        }

        if (wanted != shownPrompt)
        {
            if (localHUD == null) localHUD = FindAnyObjectByType<LocalPlayerHUD>();
            if (localHUD != null)
            {
                if (wanted == null) localHUD.HidePrompt();
                else localHUD.ShowPrompt(wanted);
            }
            shownPrompt = wanted;
        }

        var kb = Keyboard.current;
        if ((wanted == placePrompt || wanted == takePrompt) && kb != null && !ChatBox.IsTyping && kb.fKey.wasPressedThisFrame)
            UseRpc();
    }

    private void OnTriggerEnter(Collider other)
    {
        var wm = other.GetComponentInParent<WeaponManager>();
        if (wm != null && wm.IsOwner) localPlayer = wm.transform;
    }

    private void OnTriggerExit(Collider other)
    {
        var wm = other.GetComponentInParent<WeaponManager>();
        if (wm != null && wm.IsOwner) localPlayer = null;
    }

    // ---------------------------------------------------------------- Servidor
    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void UseRpc(RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client) || client.PlayerObject == null) return;

        var health = client.PlayerObject.GetComponent<PlayerHealth>();
        if (health != null && health.IsDowned) return;
        if (Vector3.Distance(client.PlayerObject.transform.position, transform.position) > maxUseDistance) return;

        if (state.Value == Locked)
        {
            if (!SwordPartPickup.TeamHas(0) || !SwordPartPickup.TeamHas(1) || !SwordPartPickup.TeamHas(2)) return;
            startTime.Value = NetworkManager.ServerTime.Time;
            state.Value = Assembling;
            StartCoroutine(FinishAssembly());
        }
        else if (state.Value == Ready)
        {
            GiveSword(client.PlayerObject.GetComponent<WeaponManager>());
        }
    }

    private IEnumerator FinishAssembly()
    {
        yield return new WaitForSeconds(assembleTime);
        state.Value = Ready;
    }

    private void GiveSword(WeaponManager wm)
    {
        if (wm == null || swordWeapon == null)
        {
            Debug.LogWarning("[Altar] Falta a arma (Sword Weapon) ou o jogador não tem WeaponManager.", this);
            return;
        }

        // Primeiro slot vazio; se estiverem todos cheios, troca a arma que tem na mão
        int slot = -1;
        for (int i = 0; i < 3; i++)
            if (wm.GetWeapon(i) == null) { slot = i; break; }
        if (slot < 0) slot = wm.ActiveSlot;

        wm.GiveWeapon(swordWeapon, slot);
        wm.activeSlotIndex.Value = slot; // já fica com a espada na mão
        state.Value = Taken;
        Debug.Log("[Altar] Espada entregue.", this);
    }
}