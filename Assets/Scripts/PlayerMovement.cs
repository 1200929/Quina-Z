using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : NetworkBehaviour
{
    private CharacterController controller;
    private PlayerInputActions inputActions;

    [Header("Movimento")]
    [Tooltip("Velocidade a andar (antes era 6).")]
    public float walkSpeed = 4.5f;
    public float gravity = -9.81f;
    private Vector2 moveInput;
    private Vector3 velocity;

    [Header("Jump (Space)")]
    [Tooltip("How high a jump goes, in meters.")]
    public float jumpHeight = 1.1f;
    [Tooltip("Seconds after walking off an edge during which you can still jump.")]
    public float coyoteTime = 0.1f;

    [Header("Fall damage")]
    public bool fallDamageEnabled = true;
    [Tooltip("Falls up to this many meters do no damage (a jump is about 1 m).")]
    public float safeFallDistance = 3f;
    [Tooltip("A fall of this many meters or more kills from full health. Between the two, damage grows evenly.")]
    public float lethalFallDistance = 12f;

    [Header("Body")]
    [Tooltip("The player1 model child. On the local player it only casts shadows.")]
    [SerializeField] private Transform bodyRoot;

    private PlayerHealth health;
    private bool wasGrounded = true;
    private float peakY;
    private float coyoteTimer;

    [Header("Sprint (Shift esquerdo)")]
    [Tooltip("Multiplicador da velocidade a correr (4.5 x 1.6 = 7.2).")]
    public float sprintMultiplier = 1.6f;
    public float maxStamina = 100f;
    [Tooltip("Stamina gasta por segundo a correr (25 = cerca de 4 s de sprint).")]
    public float staminaDrainPerSecond = 25f;
    [Tooltip("Stamina recuperada por segundo quando não corres.")]
    public float staminaRegenPerSecond = 15f;
    [Tooltip("Segundos sem correr antes de a stamina começar a recuperar.")]
    public float staminaRegenDelay = 1f;
    [Tooltip("Depois de esgotar a stamina, só voltas a correr quando ela chegar a este valor.")]
    public float minStaminaToResume = 20f;

    private float stamina;
    private bool isSprinting;
    private bool exhausted;
    private float regenTimer;
    private StaminaHUD staminaHUD;

    [Header("Camara / Olhar")]
    public Transform playerCamera;
    public float mouseSensitivity = 0.1f;
    private Vector2 lookInput;
    private float xRotation = 0f;

    [Header("Cheats")]
    [Tooltip("Ligado = a tecla N liga/desliga o noclip (atravessar paredes, voar, sem HUD).")]
    public bool allowNoclip = false;
    [Tooltip("Velocidade a voar em noclip (m/s).")]
    public float noclipSpeed = 10f;
    [Tooltip("Multiplicador com Shift esquerdo em noclip.")]
    public float noclipFastMultiplier = 3f;

    private bool noclip;
    private readonly List<Camera> hiddenCameras = new List<Camera>();
        private readonly List<Canvas> hiddenCanvases = new List<Canvas>();
    public bool IsNoclip => noclip;

    private WeaponManager weaponManager;
    private PlayerPerks perks;
    private float MaxStamina => maxStamina * (perks != null ? perks.MaxStaminaMultiplier : 1f);
    private float StaminaRegen => staminaRegenPerSecond * (perks != null ? perks.StaminaRegenMultiplier : 1f);
    private Weapon ActiveWeapon => weaponManager != null ? weaponManager.ActiveWeapon : null;

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        weaponManager = GetComponent<WeaponManager>();
        perks = GetComponent<PlayerPerks>();
        health = GetComponent<PlayerHealth>();
        stamina = maxStamina;
    }

    private void OnEnable()
    {
        if (inputActions == null)
        {
            inputActions = new PlayerInputActions();

            inputActions.Player.Move.performed += ctx => moveInput = ctx.ReadValue<Vector2>();
            inputActions.Player.Move.canceled += ctx => moveInput = Vector2.zero;

            inputActions.Player.Look.performed += ctx => lookInput = ctx.ReadValue<Vector2>();
            inputActions.Player.Look.canceled += ctx => lookInput = Vector2.zero;
        }

        inputActions.Player.Enable();
    }

    private void OnDisable()
    {
        if (inputActions != null)
        {
            inputActions.Player.Disable();
        }

        // Se o script for desligado em noclip (ex: morte), volta tudo ao normal
        if (noclip) SetNoclip(false);

        // Se o jogador morrer a correr, a barra não fica presa no ecrã
        if (staminaHUD != null) staminaHUD.Show(false);
    }

    public override void OnNetworkSpawn()
    {
        if (IsOwner)
        {
            MoveToSpawnPoint();
            // A barra de sprint é só do jogador local
            staminaHUD = FindAnyObjectByType<StaminaHUD>();
            HideOwnBody();
            return;
        }

        // Este jogador pertence a outra pessoa: sem input, sem câmara, sem arma
        enabled = false;
        GetComponent<CharacterController>().enabled = false;
        // Every camera of other players (including a viewmodel camera, if you add one)
        foreach (var cam in GetComponentsInChildren<Camera>(true))
            cam.enabled = false;

        var listener = playerCamera.GetComponent<AudioListener>();
        if (listener != null) listener.enabled = false;

        var weapon = GetComponentInChildren<Weapon>();
        if (weapon != null) weapon.enabled = false;
    }

    private void Start()
    {
        //CURSOR NO MEIO E INVISIVEL
        Cursor.lockState = CursorLockMode.Locked;
        //Cursor.visible = false;
    }

    private void Update()
    {
        // Tell the equipped weapon whether we're moving (moving accuracy)
        Weapon activeWeapon = ActiveWeapon;
        if (activeWeapon != null) activeWeapon.IsMoving = moveInput.sqrMagnitude > 0.01f;

        // A escrever no chat: WASD não mexe o jogador
        if (ChatBox.IsTyping) moveInput = Vector2.zero;

        HandleNoclipToggle();
        HandleLook();

        if (noclip)
        {
            HandleNoclipMovement();
            return;
        }

        HandleSprint();
        HandleMovement();
    }

    // ---------------------------------------------------------------- Noclip (cheat)
    private void HandleNoclipToggle()
    {
        if (!allowNoclip || PerkMenu.IsOpen || PauseMenu.IsOpen || ChatBox.IsTyping) return;

        var kb = Keyboard.current;
        if (kb != null && kb.nKey.wasPressedThisFrame) SetNoclip(!noclip);
    }

    private void SetNoclip(bool on)
    {
        noclip = on;

        // Sem CharacterController o jogador não colide com nada (atravessa paredes)
        controller.enabled = !on;
        velocity = Vector3.zero;

        if (on)
        {
            isSprinting = false;
            if (staminaHUD != null) staminaHUD.Show(false);

                        // Esconde todos os canvas do ecrã (HUD, mira, stamina...) e guarda quais eram
            hiddenCanvases.Clear();
            foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (!canvas.enabled || !canvas.isRootCanvas) continue;
                if (canvas.renderMode == RenderMode.WorldSpace) continue; // UI no mundo fica
                canvas.enabled = false;
                hiddenCanvases.Add(canvas);
            }

            hiddenCameras.Clear();
            Camera mainCam = playerCamera.GetComponent<Camera>();
            foreach (Camera cam in GetComponentsInChildren<Camera>())
            {
                if (cam == mainCam || !cam.enabled) continue;
                cam.enabled = false;
                hiddenCameras.Add(cam);
            }

            // Sem a sombra do próprio corpo no chão
            SetBodyShadows(false);
        }
        else
        {
            foreach (Canvas canvas in hiddenCanvases)
            {
                if (canvas != null) canvas.enabled = true;
            }
            hiddenCanvases.Clear();
            
            // Volta a mostrar só os que estavam visíveis antes
            foreach (Camera cam in hiddenCameras)
                if (cam != null) cam.enabled = true;
            hiddenCameras.Clear();

            SetBodyShadows(true);

            // Sem dano de queda por sair do noclip no ar: a queda conta a partir daqui
            peakY = transform.position.y;
            wasGrounded = false;
            coyoteTimer = 0f;
        }
    }

    /// <summary>Voar para onde a câmara aponta. Space sobe, Ctrl esquerdo desce, Shift esquerdo mais rápido.</summary>
    private void HandleNoclipMovement()
    {
        var kb = Keyboard.current;
        Vector3 move = playerCamera.forward * moveInput.y + playerCamera.right * moveInput.x;

        if (kb != null && !PerkMenu.IsOpen && !PauseMenu.IsOpen && !ChatBox.IsTyping)
        {
            if (kb.spaceKey.isPressed) move += Vector3.up;
            if (kb.leftCtrlKey.isPressed) move += Vector3.down;
        }

        float speed = noclipSpeed;
        if (kb != null && kb.leftShiftKey.isPressed) speed *= noclipFastMultiplier;

        transform.position += Vector3.ClampMagnitude(move, 1f) * speed * Time.deltaTime;
    }

    private void HandleLook()
    {
        if (PerkMenu.IsOpen || PauseMenu.IsOpen || ChatBox.IsTyping) return; // menu de perks / menu ESC aberto: a camara fica quieta

        float mouseX = lookInput.x * mouseSensitivity;
        float mouseY = lookInput.y * mouseSensitivity;

        // Weapon recoil kicks the view (x = degrees up, y = degrees to the right)
        Weapon weapon = ActiveWeapon;
        Vector2 recoil = weapon != null ? weapon.ConsumeRecoil() : Vector2.zero;
        mouseX += recoil.y;
        mouseY += recoil.x;

        //MOVER CAMARA COM RATO
        xRotation -= mouseY;
        xRotation = Mathf.Clamp(xRotation, -90f, 90f);

        playerCamera.localRotation = Quaternion.Euler(xRotation, 0f, 0f);
        transform.Rotate(Vector3.up * mouseX);
    }

    private void HandleSprint()
    {
        var kb = Keyboard.current;
        bool wantsSprint = kb != null && kb.leftShiftKey.isPressed;
        bool movingForward = moveInput.y > 0.1f; // só corres para a frente

        // Esgotaste a stamina: só voltas a correr quando recuperares um mínimo
        if (exhausted && stamina >= minStaminaToResume) exhausted = false;

        isSprinting = wantsSprint && movingForward && !exhausted && stamina > 0f;

        if (isSprinting)
        {
            stamina = Mathf.Max(0f, stamina - staminaDrainPerSecond * Time.deltaTime);
            regenTimer = staminaRegenDelay;

            if (stamina <= 0f) exhausted = true;
        }
        else
        {
            if (regenTimer > 0f)
                regenTimer -= Time.deltaTime;
            else
                stamina = Mathf.Min(MaxStamina, stamina + StaminaRegen * Time.deltaTime);
        }

        // A barra fica visível enquanto corres ou a recuperar, e só desaparece quando está cheia
        if (staminaHUD != null)
        {
            staminaHUD.SetValue(stamina / MaxStamina);
            staminaHUD.Show(isSprinting || stamina < MaxStamina);
        }
    }

    private void HandleMovement()
    {
        // Read before the horizontal Move below: this is the result of last frame's downward move
        bool grounded = controller.isGrounded;

        Vector3 move = transform.right * moveInput.x + transform.forward * moveInput.y;
        Weapon weapon = ActiveWeapon;
        float weaponSpeed = weapon != null ? weapon.MovementSpeedMultiplier : 1f; // heavier weapons slow you down
        float moveMult = perks != null ? perks.MoveSpeedMultiplier : 1f;
        float sprintMult = isSprinting
            ? sprintMultiplier * (perks != null ? perks.SprintSpeedMultiplier : 1f)
            : 1f;
        float currentSpeed = walkSpeed * moveMult * sprintMult;
        controller.Move(move * currentSpeed * weaponSpeed * Time.deltaTime);

        HandleLanding(grounded);

        //GRAVIDADE
        if (grounded && velocity.y < 0)
        {
            velocity.y = -2f;
        }

        // SALTO
        coyoteTimer = grounded ? coyoteTime : coyoteTimer - Time.deltaTime;
        var kb = Keyboard.current;
        if (kb != null && kb.spaceKey.wasPressedThisFrame && coyoteTimer > 0f && !PerkMenu.IsOpen && !PauseMenu.IsOpen && !ChatBox.IsTyping)
        {
            velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
            coyoteTimer = 0f; // no double jump
        }

        velocity.y += gravity * Time.deltaTime;
        controller.Move(velocity * Time.deltaTime);
    }

    // ---------------------------------------------------------------- Fall damage
    /// <summary>Tracks the highest point of the current fall and applies damage when touching the ground again.</summary>
    private void HandleLanding(bool grounded)
    {
        if (grounded)
        {
            if (!wasGrounded)
            {
                float fallDistance = peakY - transform.position.y;
                if (fallDistance > safeFallDistance) ApplyFallDamage(fallDistance);
            }
            peakY = transform.position.y;
        }
        else
        {
            if (wasGrounded) peakY = transform.position.y; // just left the ground
            peakY = Mathf.Max(peakY, transform.position.y);
        }

        wasGrounded = grounded;
    }

    private void ApplyFallDamage(float fallDistance)
    {
        if (!fallDamageEnabled || health == null) return;

        float t = Mathf.InverseLerp(safeFallDistance, lethalFallDistance, fallDistance);
        float damage = t * health.maxHealth;
        if (damage <= 0f) return;

        // Movement is controlled by the owner, so the owner reports the fall and the server applies the damage
        if (IsServer) DealFallDamage(damage);
        else FallDamageServerRpc(damage);
    }

    [Rpc(SendTo.Server)]
    private void FallDamageServerRpc(float damage)
    {
        DealFallDamage(damage);
    }

    private void DealFallDamage(float damage)
    {
        if (health == null || float.IsNaN(damage)) return;

        health.TakeDamage(new DamageInfo
        {
            damage = Mathf.Clamp(damage, 0f, health.maxHealth),
            point = transform.position,
            direction = Vector3.down,
            type = DamageType.Fall
        });
    }

    /// <summary>
    /// Chamado quando o jogador se levanta depois de caído: apaga a velocidade e a altura de queda antigas,
    /// para não levar dano de queda nem arrancar com a velocidade de quando caiu.
    /// </summary>
    public void ResetMotionState()
    {
        velocity = Vector3.zero;
        peakY = transform.position.y;
        wasGrounded = false;
        coyoteTimer = 0f;
    }

    public void MoveToSpawnPoint()
    {
        var points = FindObjectsByType<PlayerSpawnPoint>(FindObjectsSortMode.InstanceID);
        if (points.Length == 0) return; 

        Transform p = points[(int)(OwnerClientId % (ulong)points.Length)].transform;

        var cc = GetComponent<CharacterController>();
        cc.enabled = false;
        transform.SetPositionAndRotation(p.position, p.rotation);
        cc.enabled = !noclip; // em noclip continua sem colisões

        peakY = transform.position.y;
    }

    private void HideOwnBody()
    {
       if (bodyRoot == null) return;

        foreach (var r in bodyRoot.GetComponentsInChildren<Renderer>(true))
             r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
    }

    private void SetBodyShadows(bool on)
    {
        if (bodyRoot == null) return;

        // Desligar o renderer esconde o corpo E a sombra; ligar volta ao normal (só sombra, ver HideOwnBody)
        foreach (var r in bodyRoot.GetComponentsInChildren<Renderer>(true))
            r.enabled = on;
    }
}