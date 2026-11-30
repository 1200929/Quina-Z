using UnityEngine;
using UnityEngine.Rendering;

public class BloodEffect : MonoBehaviour
{
    private static BloodEffect instance;

    /// <summary>Lança sangue no ponto indicado. A direção é a do tiro (ou do golpe/explosão).</summary>
    public static void Spawn(Vector3 point, Vector3 direction, bool headshot, bool kill)
    {
        if (instance == null)
            instance = new GameObject("BloodEffect").AddComponent<BloodEffect>();

        instance.Emit(point, direction, headshot, kill);
    }

    [Header("Quantidade de gotas")]
    public int hitCount = 8;
    public int headshotCount = 16;
    public int killCount = 28;

    [Header("Movimento")]
    [Tooltip("Velocidade inicial das gotas (m/s).")]
    public Vector2 speedRange = new Vector2(1.5f, 4.5f);
    [Tooltip("Dispersão do jato: 0 = tudo na mesma direção, 1 = para todos os lados.")]
    [Range(0f, 1f)] public float spread = 0.55f;
    [Tooltip("Fração das gotas que seguem a direção do tiro. O resto sai para trás, em direção a quem dispara.")]
    [Range(0f, 1f)] public float forwardFraction = 0.3f;
    [Tooltip("Força com que as gotas caem.")]
    public float gravity = 1.2f;

    [Header("Aspeto")]
    [Tooltip("Tamanho de cada gota, em metros.")]
    public Vector2 sizeRange = new Vector2(0.015f, 0.04f);
    [Tooltip("Segundos que cada gota dura.")]
    public Vector2 lifetimeRange = new Vector2(0.4f, 0.9f);
    public Color darkBlood = new Color(0.35f, 0f, 0f, 1f);
    public Color brightBlood = new Color(0.75f, 0.02f, 0.02f, 1f);
    [Tooltip("Opcional. Se ficar vazio, usa o shader Sprites/Default com uma gota desenhada por código.")]
    public Material bloodMaterial;

    [Header("Colisões")]
    [Tooltip("As gotas desaparecem ao bater nestas layers (paredes, chão).")]
    public bool collideWithWorld = true;
    public LayerMask collisionLayers = 1; // 1 = layer Default

    [Header("Limite")]
    public int maxParticles = 600;

    private ParticleSystem ps;
    private Material createdMaterial;
    private Texture2D dotTexture;

    private void Awake()
    {
        instance = this;

        ps = gameObject.AddComponent<ParticleSystem>();
        // Um sistema novo começa a emitir sozinho: pára-o antes de o configurar
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = maxParticles;
        main.gravityModifier = gravity;

        // Só emitimos gotas por código, quando há um acerto
        var emission = ps.emission;
        emission.enabled = false;
        var shape = ps.shape;
        shape.enabled = false;

        // As gotas desvanecem e encolhem um pouco no fim da vida
        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = gradient;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.4f));

        var collision = ps.collision;
        collision.enabled = collideWithWorld;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.quality = ParticleSystemCollisionQuality.Low;
        collision.collidesWith = collisionLayers;
        collision.bounce = 0f;
        collision.lifetimeLoss = 1f;   // a gota desaparece ao bater
        collision.radiusScale = 0.5f;

        var psr = GetComponent<ParticleSystemRenderer>();
        psr.renderMode = ParticleSystemRenderMode.Stretch;   // gotas ligeiramente alongadas na direção do movimento
        psr.velocityScale = 0.06f;
        psr.lengthScale = 1.3f;
        psr.shadowCastingMode = ShadowCastingMode.Off;
        psr.receiveShadows = false;
        psr.sharedMaterial = ResolveMaterial();

        ps.Play();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        if (dotTexture != null) Destroy(dotTexture);
        if (createdMaterial != null) Destroy(createdMaterial);
    }

    private Material ResolveMaterial()
    {
        if (bloodMaterial != null) return bloodMaterial;

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
        {
            Debug.LogWarning("BloodEffect: shader 'Sprites/Default' não encontrado. " +
                             "Cria um material com esse shader e arrasta-o para o campo Blood Material.");
            return null;
        }

        dotTexture = BuildDotTexture();
        createdMaterial = new Material(shader) { mainTexture = dotTexture };
        return createdMaterial;
    }

    private void Emit(Vector3 point, Vector3 direction, bool headshot, bool kill)
    {
        if (ps == null) return;

        if (direction.sqrMagnitude < 0.0001f) direction = Vector3.up;
        direction.Normalize();

        int count = kill ? killCount : (headshot ? headshotCount : hitCount);
        float speedMultiplier = kill ? 1.3f : (headshot ? 1.15f : 1f);
        float sizeMultiplier = headshot || kill ? 1.2f : 1f;

        var p = new ParticleSystem.EmitParams();
        p.applyShapeToPosition = false;

        for (int i = 0; i < count; i++)
        {
            // Maior parte para trás (em direção a quem dispara); algumas seguem o tiro
            Vector3 baseDir = Random.value < forwardFraction ? direction : -direction;
            Vector3 dir = Vector3.Slerp(baseDir, Random.onUnitSphere, spread).normalized;

            p.position = point + Random.insideUnitSphere * 0.03f;
            p.velocity = dir * (Random.Range(speedRange.x, speedRange.y) * speedMultiplier)
                         + Vector3.up * Random.Range(0f, 1f);   // um pouco para cima
            p.startLifetime = Random.Range(lifetimeRange.x, lifetimeRange.y);
            p.startSize = Random.Range(sizeRange.x, sizeRange.y) * sizeMultiplier;
            p.startColor = Color.Lerp(darkBlood, brightBlood, Random.value);

            ps.Emit(p, 1);
        }
        BloodStains.Spawn(point, direction, headshot, kill);
    }

    // Gota redonda com bordas suaves
    private static Texture2D BuildDotTexture()
    {
        const int size = 32;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f;
                float dy = (y + 0.5f) / size * 2f - 1f;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = 1f - Mathf.SmoothStep(0.5f, 1f, dist);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        tex.Apply();
        return tex;
    }

    // Para afinar sem inimigos: no Play, menu ⋮ do componente
    [ContextMenu("Testar sangue (acerto)")]
    private void TestHit() => Emit(transform.position + Vector3.forward * 2f, Vector3.forward, false, false);

    [ContextMenu("Testar sangue (headshot)")]
    private void TestHeadshot() => Emit(transform.position + Vector3.forward * 2f, Vector3.forward, true, false);

    [ContextMenu("Testar sangue (kill)")]
    private void TestKill() => Emit(transform.position + Vector3.forward * 2f, Vector3.forward, false, true);
}