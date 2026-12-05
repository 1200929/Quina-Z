using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class BloodStains : MonoBehaviour
{
    private static BloodStains instance;
    private static Material fallbackMaterial;

    /// <summary>Espalha manchas de sangue nas superfícies à volta do ponto de impacto.</summary>
    public static void Spawn(Vector3 point, Vector3 direction, bool headshot, bool kill)
    {
        if (instance == null)
            instance = new GameObject("BloodStains").AddComponent<BloodStains>();

        instance.Splatter(point, direction, headshot, kill);
    }

    [Header("Manchas por acerto")]
    public int hitStains = 4;
    public int headshotStains = 8;
    public int killStains = 14;
    [Tooltip("Quando o zombie morre, deixa uma poça grande no chão por baixo do impacto.")]
    public bool poolOnKill = true;

    [Header("Alcance")]
    [Tooltip("Distância máxima, em metros, a que o sangue mancha uma superfície.")]
    public float maxDistance = 3f;
    [Tooltip("Layers que podem ficar manchadas (paredes, chão, objetos). 1 = layer Default.")]
    public LayerMask surfaceLayers = 1;

    [Header("Evitar manchas fora das superfícies")]
    [Tooltip("Liga a verificação: a mancha só fica se tiver superfície por baixo em toda a sua área. Se passar de um canto, beira ou fim de parede, encolhe ou não aparece.")]
    public bool clipToSurface = true;
    [Tooltip("Que parte da mancha é verificada (0.5 = metade do raio da imagem). Os PNGs têm espaço vazio à volta, por isso não precisa de ser 1. Sobe se ainda vires sangue no ar; desce se faltarem manchas junto a paredes e cantos.")]
    [Range(0.1f, 1f)] public float edgeCheckFraction = 0.5f;
    [Tooltip("Pontos verificados à volta da mancha. Mais = mais exato, um pouco mais pesado.")]
    [Range(6, 16)] public int edgeCheckSamples = 8;
    [Tooltip("Se a mancha não couber, tenta com tamanhos menores até este (fração do tamanho original). Abaixo disto, não aparece.")]
    [Range(0.1f, 1f)] public float minFitScale = 0.35f;
    [Tooltip("Desnível, em metros, a partir do qual o chão/parede conta como 'acabou'. Sobe se superfícies irregulares ficarem sem sangue.")]
    public float surfaceTolerance = 0.05f;

    [Header("Aspeto")]
    [Tooltip("Tamanho das manchas em metros (largura da imagem).")]
    public Vector2 sizeRange = new Vector2(0.25f, 0.6f);
    [Tooltip("Largura da imagem em metros quando usas Stain Sprites (os PNGs têm muito espaço vazio à volta, por isso têm de ser bem maiores).")]
    public Vector2 customSpriteSizeRange = new Vector2(1.2f, 2.2f);
    [Tooltip("Tamanho da poça deixada quando o zombie morre.")]
    public float poolSize = 1.1f;
    [Tooltip("Largura da imagem da poça quando usas Stain Sprites.")]
    public float customPoolSize = 3.5f;
    public Color darkBlood = new Color(0.3f, 0f, 0f, 0.9f);
    public Color brightBlood = new Color(0.6f, 0.02f, 0.02f, 0.9f);
    [Tooltip("Distância à superfície, para a mancha não 'piscar' (z-fighting).")]
    public float surfaceOffset = 0.012f;
    [Tooltip("Opcional. Imagens tuas de manchas (com Mesh Type em Full Rect). Se ficar vazio, são desenhadas 4 variantes por código.")]
    public Sprite[] stainSprites;
    [Tooltip("Opcional. Se ficar vazio, usa o shader Sprites/Default.")]
    public Material stainMaterial;

    [Header("Limite")]
    [Tooltip("Máximo de manchas ao mesmo tempo. Ao passar este número, a mais antiga é reutilizada.")]
    public int maxStains = 250;

    private SpriteRenderer[] pool;
    private int next;
    private Sprite[] sprites;
    private bool usingCustomSprites;
    private Material material;
    private readonly List<Texture2D> generatedTextures = new List<Texture2D>();

    private void Awake()
    {
        instance = this;

        if (stainSprites != null && stainSprites.Length > 0)
        {
            sprites = stainSprites;
        }
        else
        {
            sprites = new Sprite[4];
            for (int i = 0; i < sprites.Length; i++)
            {
                Texture2D tex = BuildSplatTexture(11 + i * 7);
                generatedTextures.Add(tex);
                sprites[i] = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f), tex.width, 0, SpriteMeshType.FullRect);
            }
        }

        usingCustomSprites = stainSprites != null && stainSprites.Length > 0;
        material = ResolveMaterial();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        foreach (var tex in generatedTextures)
            if (tex != null) Destroy(tex);
    }

    private Material ResolveMaterial()
    {
        if (stainMaterial != null) return stainMaterial;

        if (fallbackMaterial == null)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null)
                fallbackMaterial = new Material(shader);
            else
                Debug.LogWarning("BloodStains: shader 'Sprites/Default' não encontrado. " +
                                 "Cria um material com esse shader e arrasta-o para o campo Stain Material.");
        }
        return fallbackMaterial;
    }

    private void Splatter(Vector3 point, Vector3 direction, bool headshot, bool kill)
    {
        if (direction.sqrMagnitude < 0.0001f) direction = Vector3.up;
        direction.Normalize();

        // Mesma semente em todas as máquinas: as manchas ficam nos mesmos sítios
        var rng = new System.Random(point.GetHashCode());

        int count = kill ? killStains : (headshot ? headshotStains : hitStains);
        float scale = kill ? 1.3f : (headshot ? 1.15f : 1f);
        Vector2 range = usingCustomSprites ? customSpriteSizeRange : sizeRange;

        for (int i = 0; i < count; i++)
        {
            double roll = rng.NextDouble();
            Vector3 dir;
            if (roll < 0.4)       dir = Cone(rng, Vector3.down, 0.6f);   // chão à volta
            else if (roll < 0.75) dir = Cone(rng, direction, 0.5f);      // parede ou objeto atrás do zombie
            else                  dir = RandomDirection(rng);            // paredes e objetos à volta

            float size = Mathf.Lerp(range.x, range.y, (float)rng.NextDouble()) * scale;
            TryStain(point, dir, size, rng);
        }

        // Poça grande no chão quando o zombie morre
        if (kill && poolOnKill)
            TryStain(point, Vector3.down, usingCustomSprites ? customPoolSize : poolSize, rng);
    }

    private void TryStain(Vector3 origin, Vector3 dir, float size, System.Random rng)
    {
        if (!Physics.Raycast(origin, dir, out RaycastHit hit, maxDistance, surfaceLayers, QueryTriggerInteraction.Ignore))
            return;

        // Nada de manchas em objetos que se movem (a mancha ficava parada no ar)
        if (hit.collider.attachedRigidbody != null) return;

        // Manchas mais longe do impacto ficam mais pequenas
        float far = hit.distance / maxDistance;
        float finalSize = size * Mathf.Lerp(1f, 0.55f, far);

        // Não deixa a mancha sair da beira do chão, do fim de uma parede, etc.
        if (clipToSurface && !FitToSurface(hit.point, hit.normal, ref finalSize)) return;

        Place(hit.point, hit.normal, finalSize, rng);
    }

    private static readonly float[] FitScales = { 1f, 0.7f, 0.5f, 0.35f, 0.25f };
    private const float CheckHeight = 0.15f;

    /// <summary>Encolhe a mancha até caber na superfície. Devolve false se nem a mais pequena couber.</summary>
    private bool FitToSurface(Vector3 point, Vector3 normal, ref float size)
    {
        Vector3 tangent = Vector3.Cross(normal, Mathf.Abs(normal.y) > 0.9f ? Vector3.forward : Vector3.up).normalized;
        Vector3 bitangent = Vector3.Cross(normal, tangent);

        foreach (float scale in FitScales)
        {
            if (scale < minFitScale) break;

            float s = size * scale;
            float radius = s * 0.5f * edgeCheckFraction;
            if (CoversSurface(point, normal, tangent, bitangent, radius))
            {
                size = s;
                return true;
            }
        }
        return false;
    }

    /// <summary>True se à volta do ponto (num círculo) há sempre superfície por baixo da mancha.</summary>
    private bool CoversSurface(Vector3 point, Vector3 normal, Vector3 tangent, Vector3 bitangent, float radius)
    {
        int samples = Mathf.Max(6, edgeCheckSamples);
        float reach = CheckHeight + surfaceTolerance + radius * 0.08f; // um pouco mais folga em manchas grandes

        for (int i = 0; i < samples; i++)
        {
            float a = i / (float)samples * Mathf.PI * 2f;
            Vector3 p = point + (tangent * Mathf.Cos(a) + bitangent * Mathf.Sin(a)) * radius;

            // Atira do ar para a superfície: se apanha qualquer coisa, a mancha tem onde assentar
            if (Physics.Raycast(p + normal * CheckHeight, -normal, reach, surfaceLayers, QueryTriggerInteraction.Ignore))
                continue;

            // Nada apanhado: ou o ponto está dentro de uma parede (canto interior, a mancha fica escondida) ou está no ar (beira)
            if (Physics.CheckSphere(p + normal * 0.02f, 0.015f, surfaceLayers, QueryTriggerInteraction.Ignore))
                continue;

            return false;
        }
        return true;
    }

    private void Place(Vector3 point, Vector3 normal, float size, System.Random rng)
    {
        if (pool == null) pool = new SpriteRenderer[Mathf.Max(1, maxStains)];
        if (pool[next] == null) pool[next] = CreateStain();

        SpriteRenderer sr = pool[next];
        next = (next + 1) % pool.Length;

        Sprite s = sprites[rng.Next(sprites.Length)];
        sr.sprite = s;
        sr.flipX = rng.NextDouble() < 0.5;
        // Os PNGs já são vermelhos: multiplicar pelo vermelho escuro deixava-os quase pretos.
        // Só variamos o brilho (cinzento -> branco) e mantemos a transparência.
        sr.color = usingCustomSprites
            ? new Color(1f, 1f, 1f, 1f) * Mathf.Lerp(0.6f, 1f, (float)rng.NextDouble())
            : Color.Lerp(darkBlood, brightBlood, (float)rng.NextDouble());
        if (usingCustomSprites) sr.color = new Color(sr.color.r, sr.color.g, sr.color.b, 0.95f);

        Transform t = sr.transform;
        t.position = point + normal * surfaceOffset;
        t.rotation = Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, (float)rng.NextDouble() * 360f);
        t.localScale = Vector3.one * (size / s.bounds.size.x);

        sr.gameObject.SetActive(true);
    }

    private SpriteRenderer CreateStain()
    {
        var go = new GameObject("BloodStain");
        go.transform.SetParent(transform, false);

        var sr = go.AddComponent<SpriteRenderer>();
        if (material != null) sr.sharedMaterial = material;
        sr.shadowCastingMode = ShadowCastingMode.Off;
        sr.receiveShadows = false;
        return sr;
    }

    private static Vector3 RandomDirection(System.Random rng)
    {
        float z = (float)(rng.NextDouble() * 2.0 - 1.0);
        float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
        float r = Mathf.Sqrt(1f - z * z);
        return new Vector3(r * Mathf.Cos(a), r * Mathf.Sin(a), z);
    }

    // Direção à volta de um eixo: 0 = sempre o eixo, 1 = qualquer direção
    private static Vector3 Cone(System.Random rng, Vector3 axis, float spread)
    {
        return Vector3.Slerp(axis, RandomDirection(rng), spread).normalized;
    }

    // Mancha de sangue: círculo deformado, esguichos a sair do centro e gotas à volta
    private static Texture2D BuildSplatTexture(int seed)
    {
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        var rng = new System.Random(seed);

        // Ondas que deformam o contorno da mancha principal
        int[] freq = { 2, 3, 5, 8, 12 };
        float[] amp = { 0.07f, 0.06f, 0.05f, 0.03f, 0.02f };
        float[] phase = new float[freq.Length];
        for (int i = 0; i < freq.Length; i++)
            phase[i] = (float)rng.NextDouble() * Mathf.PI * 2f;

        // Esguichos que saem do centro
        const int spikeCount = 7;
        float[] spikeAngle = new float[spikeCount];
        float[] spikeLength = new float[spikeCount];
        for (int i = 0; i < spikeCount; i++)
        {
            spikeAngle[i] = (float)rng.NextDouble() * Mathf.PI * 2f;
            spikeLength[i] = 0.5f + (float)rng.NextDouble() * 0.35f;
        }

        // Gotas à volta (x, y, raio)
        const int dropCount = 10;
        var drops = new Vector3[dropCount];
        for (int i = 0; i < dropCount; i++)
        {
            float a = (float)rng.NextDouble() * Mathf.PI * 2f;
            float d = 0.5f + (float)rng.NextDouble() * 0.4f;
            float r = 0.025f + (float)rng.NextDouble() * 0.06f;
            drops[i] = new Vector3(Mathf.Cos(a) * d, Mathf.Sin(a) * d, r);
        }

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f;
                float dy = (y + 0.5f) / size * 2f - 1f;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float angle = Mathf.Atan2(dy, dx);

                float edge = 0.28f;
                for (int i = 0; i < freq.Length; i++)
                    edge += amp[i] * Mathf.Sin(angle * freq[i] + phase[i]);

                float alpha = 1f - Mathf.SmoothStep(edge - 0.05f, edge, dist);

                for (int i = 0; i < spikeCount; i++)
                {
                    float d = Mathf.DeltaAngle(angle * Mathf.Rad2Deg, spikeAngle[i] * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    if (Mathf.Abs(d) > Mathf.PI * 0.5f) continue;

                    float lateral = dist * Mathf.Abs(Mathf.Sin(d));
                    float along = dist * Mathf.Cos(d);
                    float line = 1f - Mathf.SmoothStep(0.02f, 0.06f, lateral);
                    float reach = 1f - Mathf.SmoothStep(spikeLength[i] * 0.5f, spikeLength[i], along);
                    alpha = Mathf.Max(alpha, line * reach);
                }

                for (int i = 0; i < dropCount; i++)
                {
                    float d = Vector2.Distance(new Vector2(dx, dy), new Vector2(drops[i].x, drops[i].y));
                    alpha = Mathf.Max(alpha, 1f - Mathf.SmoothStep(drops[i].z * 0.6f, drops[i].z, d));
                }

                tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        tex.Apply(true);
        return tex;
    }
}