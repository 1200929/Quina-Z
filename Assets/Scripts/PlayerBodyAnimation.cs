using UnityEngine;


[RequireComponent(typeof(Animator))]
public class PlayerBodyAnimator : MonoBehaviour
{
    [Header("Estados do Animator")]
    public string idleState = "Idle";
    public string runState = "Run";
    [Tooltip("Segundos de mistura entre Idle e Run.")]
    public float crossFade = 0.15f;

    [Header("Velocidade")]
    [Tooltip("Acima desta velocidade (m/s) passa a correr.")]
    public float moveThreshold = 0.5f;
    [Tooltip("Velocidade (m/s) a que a animação Run fica à velocidade normal. Sprint = 4.5 x 1.6 = 7.2.")]
    public float runAnimSpeed = 7.2f;
    [Tooltip("Limites da velocidade da animação Run (a andar não fica em câmara lenta).")]
    public float minRunPlayback = 0.6f;
    public float maxRunPlayback = 1.3f;
    [Tooltip("Suavização da velocidade medida (maior = reage mais depressa).")]
    public float smoothing = 10f;

    private Animator animator;
    private Transform root;      // o objeto do jogador (é ele que se mexe)
    private Vector3 lastPosition;
    private float speed;
    private bool running;

    private void Awake()
    {
        animator = GetComponent<Animator>();
        animator.applyRootMotion = false;

        var movement = GetComponentInParent<PlayerMovement>();
        root = movement != null ? movement.transform : transform.root;
    }

    private void OnEnable()
    {
        lastPosition = root.position;
        speed = 0f;
        running = false;
    }

    // LateUpdate: lê a posição final do frame (depois do movimento / da interpolação da rede)
    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        // Só a velocidade horizontal (saltar/cair não conta como correr)
        Vector3 delta = root.position - lastPosition;
        delta.y = 0f;
        lastPosition = root.position;

        float measured = delta.magnitude / dt;
        if (measured > 30f) measured = 0f; // teleporte (spawn, igreja...): ignora

        speed = Mathf.Lerp(speed, measured, 1f - Mathf.Exp(-smoothing * dt));

        // Histerese: para parar tem de descer abaixo de 60% do limite (evita piscar entre Idle e Run)
        bool moving = running ? speed > moveThreshold * 0.6f : speed > moveThreshold;
        if (moving != running)
        {
            running = moving;
            animator.CrossFadeInFixedTime(running ? runState : idleState, crossFade);
        }

        // A correr, a animação acompanha a velocidade (andar = mais lenta, sprint = normal)
        animator.speed = running ? Mathf.Clamp(speed / runAnimSpeed, minRunPlayback, maxRunPlayback) : 1f;
    }
}