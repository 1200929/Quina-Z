using UnityEngine;
using UnityEngine.Rendering;

public class BulletHoles : MonoBehaviour
{
    private static BulletHoles instance;
    private static Material fallbackMaterial;

    /// <summary>Põe um buraco no ponto indicado, virado para fora da superfície.</summary>
    public static void Spawn(Vector3 point, Vector3 normal)
    {
        if (instance == null)
            instance = new GameObject("BulletHoles").AddComponent<BulletHoles>();

        instance.Place(point, normal);
    }

    [Header("Aspeto")]
    [Tooltip("Imagem do buraco. Se ficar vazio, é desenhado um buraco por código. " +
             "Se usares uma imagem tua, põe o Mesh Type do sprite em Full Rect.")]
    public Sprite holeSprite;
    [Tooltip("Tamanho total da imagem em metros (o buraco em si ocupa só uma parte dela).")]
    public Vector2 sizeRange = new Vector2(0.14f, 0.22f);
    public Color tint = Color.white;
    [Tooltip("Distância à parede, para o buraco não 'piscar' (z-fighting).")]
    public float surfaceOffset = 0.01f;
    [Tooltip("Opcional. Se ficar vazio, usa o shader Sprites/Default. " +
             "Num build é mais seguro criar um material com esse shader e arrastá-lo para aqui.")]
    public Material holeMaterial;

    [Header("Limite")]
    [Tooltip("Máximo de buracos ao mesmo tempo. Ao passar este número, o mais antigo é reutilizado.")]
    public int maxHoles = 100;

    private SpriteRenderer[] pool;
    private int next;
    private Sprite sprite;
    private Material material;
    private Texture2D generatedTexture;
    private float sizeMultiplier = 1f;

    private void Awake()
    {
        instance = this;

        if (holeSprite != null)
        {
            sprite = holeSprite;
        }
        else
        {
            generatedTexture = BuildHoleTexture();
            // pixelsPerUnit = largura, para o sprite ter exatamente 1 unidade de largura.
            // FullRect desenha o quadrado todo: o formato vem só da transparência da imagem.
            sprite = Sprite.Create(generatedTexture,
                new Rect(0, 0, generatedTexture.width, generatedTexture.height),
                new Vector2(0.5f, 0.5f), generatedTexture.width, 0, SpriteMeshType.FullRect);

            // O buraco gerado ocupa menos da imagem do que o teu, por isso ampliamos um pouco
            sizeMultiplier = 1.8f;
        }

        material = ResolveMaterial();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        if (generatedTexture != null) Destroy(generatedTexture);
    }

    private Material ResolveMaterial()
    {
        if (holeMaterial != null) return holeMaterial;

        // Material próprio, com mistura de transparência normal (o do URP 2D falha em 3D)
        if (fallbackMaterial == null)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null)
                fallbackMaterial = new Material(shader);
            else
                Debug.LogWarning("BulletHoles: shader 'Sprites/Default' não encontrado. " +
                                 "Cria um material com esse shader e arrasta-o para o campo Hole Material.");
        }
        return fallbackMaterial;
    }

    private void Place(Vector3 point, Vector3 normal)
    {
        if (pool == null) pool = new SpriteRenderer[Mathf.Max(1, maxHoles)];
        if (pool[next] == null) pool[next] = CreateHole();

        SpriteRenderer hole = pool[next];
        next = (next + 1) % pool.Length;

        Transform t = hole.transform;
        t.position = point + normal * surfaceOffset;
        // Vira a face visível do sprite para fora da parede, com uma rotação ao acaso
        t.rotation = Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));

        float size = Random.Range(sizeRange.x, sizeRange.y) * sizeMultiplier;
        t.localScale = Vector3.one * (size / sprite.bounds.size.x);

        hole.gameObject.SetActive(true);
    }

    private SpriteRenderer CreateHole()
    {
        var go = new GameObject("BulletHole");
        go.transform.SetParent(transform, false);

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        if (material != null) sr.sharedMaterial = material;
        sr.color = tint;
        sr.shadowCastingMode = ShadowCastingMode.Off;
        sr.receiveShadows = false;
        return sr;
    }

    // Buraco escuro de contorno irregular, com rachas e um halo cinzento à volta
    private static Texture2D BuildHoleTexture()
    {
        const int size = 256;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        var rng = new System.Random(7); // semente fixa: o desenho é sempre o mesmo

        // Ondas que deformam o contorno do buraco (frequência, amplitude, fase)
        int[] freq = { 3, 5, 8, 13, 21 };
        float[] amp = { 0.045f, 0.035f, 0.025f, 0.015f, 0.01f };
        float[] phase = new float[freq.Length];
        for (int i = 0; i < freq.Length; i++)
            phase[i] = (float)rng.NextDouble() * Mathf.PI * 2f;

        // Rachas que saem do buraco
        const int crackCount = 7;
        float[] crackAngle = new float[crackCount];
        float[] crackLength = new float[crackCount];
        for (int i = 0; i < crackCount; i++)
        {
            crackAngle[i] = (float)rng.NextDouble() * Mathf.PI * 2f;
            crackLength[i] = 0.4f + (float)rng.NextDouble() * 0.35f;
        }

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f;
                float dy = (y + 0.5f) / size * 2f - 1f;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float angle = Mathf.Atan2(dy, dx);

                // Contorno irregular
                float edge = 0.28f;
                for (int i = 0; i < freq.Length; i++)
                    edge += amp[i] * Mathf.Sin(angle * freq[i] + phase[i]);

                float core = 1f - Mathf.SmoothStep(edge - 0.04f, edge, dist);         // 1 no buraco, 0 fora
                float halo = (1f - Mathf.SmoothStep(edge, 0.85f, dist)) * 0.3f;       // marca de queimado

                // Rachas: linhas finas a sair do centro
                float crack = 0f;
                for (int i = 0; i < crackCount; i++)
                {
                    float d = Mathf.DeltaAngle(angle * Mathf.Rad2Deg, crackAngle[i] * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    if (Mathf.Abs(d) > Mathf.PI * 0.5f) continue;

                    float lateral = dist * Mathf.Abs(Mathf.Sin(d));   // distância à linha da racha
                    float along = dist * Mathf.Cos(d);                // posição ao longo da racha
                    float line = 1f - Mathf.SmoothStep(0.004f, 0.012f, lateral);
                    float reach = 1f - Mathf.SmoothStep(crackLength[i] * 0.6f, crackLength[i], along);
                    crack = Mathf.Max(crack, line * reach * 0.8f);
                }

                float alpha = Mathf.Max(core, Mathf.Max(halo, crack));
                float shade = Mathf.Lerp(0.18f, 0.02f, Mathf.Max(core, crack)); // cinzento no halo, quase preto no buraco

                tex.SetPixel(x, y, new Color(shade, shade, shade, alpha));
            }
        }

        tex.Apply(true);
        return tex;
    }
}