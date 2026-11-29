using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform))]
public class HitMarker : MonoBehaviour
{
    private static HitMarker instance;

    /// <summary>Chamado no jogador que disparou, quando o servidor confirma o acerto.</summary>
    public static void Show(bool headshot, bool kill)
    {
        if (instance != null) instance.Play(headshot, kill);
    }

    [Header("Cores")]
    public Color hitColor = Color.white;
    public Color headshotColor = new Color(1f, 0.25f, 0.2f, 1f);
    public Color outlineColor = new Color(0f, 0f, 0f, 0.8f);

    [Header("Forma (pixels)")]
    [Tooltip("Distância do centro ao início de cada traço.")]
    public float gap = 8f;
    public float length = 9f;
    public float thickness = 2f;
    [Tooltip("Espessura do contorno escuro (0 = sem contorno).")]
    public float outline = 1f;

    [Header("Animação")]
    [Tooltip("Segundos que o marcador demora a desaparecer.")]
    public float duration = 0.25f;
    [Tooltip("O marcador começa maior e encolhe até ao tamanho normal.")]
    public float popScale = 1.25f;
    [Tooltip("Tamanho do marcador num headshot (1 = igual ao normal).")]
    public float headshotScale = 1.35f;
    [Tooltip("Tamanho do marcador quando o acerto mata o zombie. Dura 50 % mais.")]
    public float killScale = 1.6f;

    [Header("Som (opcional)")]
    public AudioClip hitSound;
    public AudioClip headshotSound;
    [Range(0f, 1f)] public float soundVolume = 0.6f;

    private static readonly Vector2[] Diagonals =
    {
        new Vector2(1f, 1f), new Vector2(-1f, 1f), new Vector2(-1f, -1f), new Vector2(1f, -1f)
    };

    private RectTransform marker;      // agrupa os traços, para escalar tudo junto
    private CanvasGroup group;
    private Image[] bars = new Image[4];
    private AudioSource audioSource;

    private float timer;
    private float currentDuration;
    private float baseScale = 1f;

    private void Awake()
    {
        instance = this;

        // Centrado no ecrã, com tamanho zero
        var rt = (RectTransform)transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = Vector2.zero;

        group = gameObject.GetComponent<CanvasGroup>();
        if (group == null) group = gameObject.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;

        var markerGo = new GameObject("Marker", typeof(RectTransform));
        markerGo.transform.SetParent(transform, false);
        marker = (RectTransform)markerGo.transform;
        marker.anchorMin = marker.anchorMax = marker.pivot = new Vector2(0.5f, 0.5f);
        marker.anchoredPosition = Vector2.zero;
        marker.sizeDelta = Vector2.zero;

        Build();

        if (hitSound != null || headshotSound != null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f; // som 2D
        }
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void Build()
    {
        // O contorno desenha-se primeiro, para ficar por trás dos traços
        if (outline > 0f) CreateBars("Outline", outlineColor, outline, null);
        CreateBars("Bar", Color.white, 0f, bars);
    }

    private void CreateBars(string prefix, Color color, float grow, Image[] store)
    {
        float distance = gap + length * 0.5f;

        for (int i = 0; i < 4; i++)
        {
            Vector2 dir = Diagonals[i].normalized;

            var go = new GameObject(prefix + i, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(marker, false);

            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = dir * distance;
            rt.sizeDelta = new Vector2(length + grow * 2f, thickness + grow * 2f);
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);

            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false; // não bloqueia cliques

            if (store != null) store[i] = img;
        }
    }

    private void Play(bool headshot, bool kill)
    {
        Color color = headshot ? headshotColor : hitColor;
        foreach (var bar in bars) bar.color = color;

        baseScale = kill ? killScale : (headshot ? headshotScale : 1f);
        currentDuration = kill ? duration * 1.5f : duration;
        timer = currentDuration;

        AudioClip clip = headshot && headshotSound != null ? headshotSound : hitSound;
        if (audioSource != null && clip != null) audioSource.PlayOneShot(clip, soundVolume);
    }

    private void Update()
    {
        if (timer <= 0f) return;

        timer -= Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(timer / currentDuration); // 1 -> 0

        group.alpha = t;
        marker.localScale = Vector3.one * (baseScale * Mathf.Lerp(1f, popScale, t));

        if (timer <= 0f) group.alpha = 0f;
    }

    // Para afinar sem inimigos: no Play, menu ⋮ do componente
    [ContextMenu("Testar acerto")]
    private void TestHit() => Play(false, false);

    [ContextMenu("Testar headshot")]
    private void TestHeadshot() => Play(true, false);

    [ContextMenu("Testar kill")]
    private void TestKill() => Play(false, true);
}