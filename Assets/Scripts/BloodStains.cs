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
        Place(hit.point, hit.normal, size * Mathf.Lerp(1f, 0.55f, far), rng);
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