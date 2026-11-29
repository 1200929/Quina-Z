using UnityEngine;
using UnityEngine.Rendering;

public class BulletHoles : MonoBehaviour
{
    private static BulletHoles instance;

    /// <summary>Põe um buraco no ponto indicado, virado para fora da superfície.</summary>
    public static void Spawn(Vector3 point, Vector3 normal)
    {
        if (instance == null)
            instance = new GameObject("BulletHoles").AddComponent<BulletHoles>();

        instance.Place(point, normal);
    }

    [Header("Aspeto")]
    [Tooltip("Imagem do buraco. Se ficar vazio, é desenhado um buraco simples por código.")]
    public Sprite holeSprite;
    [Tooltip("Tamanho do buraco em metros (escolhido ao acaso entre estes dois valores).")]
    public Vector2 sizeRange = new Vector2(0.06f, 0.1f);
    public Color tint = Color.white;
    [Tooltip("Distância à parede, para o buraco não 'piscar' (z-fighting).")]
    public float surfaceOffset = 0.01f;

    [Header("Limite")]
    [Tooltip("Máximo de buracos ao mesmo tempo. Ao passar este número, o mais antigo é reutilizado.")]
    public int maxHoles = 100;

    private SpriteRenderer[] pool;
    private int next;
    private Sprite sprite;
    private Texture2D generatedTexture;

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
            // pixelsPerUnit = largura, para o sprite ter exatamente 1 unidade de largura
            sprite = Sprite.Create(generatedTexture,
                new Rect(0, 0, generatedTexture.width, generatedTexture.height),
                new Vector2(0.5f, 0.5f), generatedTexture.width);
        }
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        if (generatedTexture != null) Destroy(generatedTexture);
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
        t.localScale = Vector3.one * (Random.Range(sizeRange.x, sizeRange.y) / sprite.bounds.size.x);

        hole.gameObject.SetActive(true);
    }

    private SpriteRenderer CreateHole()
    {
        var go = new GameObject("BulletHole");
        go.transform.SetParent(transform, false);

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = tint;
        sr.shadowCastingMode = ShadowCastingMode.Off;
        sr.receiveShadows = false;
        return sr;
    }

    // Buraco escuro de contorno irregular, com um halo cinzento à volta
    private static Texture2D BuildHoleTexture()
    {
        const int size = 128;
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
                float angle = Mathf.Atan2(dy, dx);

                // Contorno irregular, para não parecer um círculo perfeito
                float edge = 0.3f + 0.05f * Mathf.Sin(angle * 5f + 1f) + 0.03f * Mathf.Sin(angle * 11f + 2f);

                float core = 1f - Mathf.SmoothStep(edge - 0.1f, edge, dist);          // 1 no buraco, 0 fora
                float halo = (1f - Mathf.SmoothStep(edge, 0.95f, dist)) * 0.35f;      // marca de queimado
                float alpha = Mathf.Max(core, halo);
                float shade = Mathf.Lerp(0.25f, 0.02f, core);                         // cinzento no halo, quase preto no centro

                tex.SetPixel(x, y, new Color(shade, shade, shade, alpha));
            }
        }

        tex.Apply();
        return tex;
    }
}