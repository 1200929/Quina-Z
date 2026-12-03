using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Ecrã de carregamento com imagem de fundo e barra de progresso.
/// Não precisas de o pôr em nenhuma cena: chama LoadingScreen.Load("Castelo", imagem) e ele cria tudo por código.
/// O objeto sobrevive à mudança de cena (DontDestroyOnLoad) e só desaparece depois de a cena nova estar
/// ativa e a iluminação atualizada, por isso tapa também qualquer "flash" azul no arranque.
/// </summary>
public class LoadingScreen : MonoBehaviour
{
    private const float MinShowTime = 1.0f;     // tempo mínimo que o ecrã fica visível (s)
    private const float BarSpeed = 0.7f;        // velocidade máxima da barra (fração por segundo)
    private const float SettleTime = 0.4f;      // espera depois da cena ativa, antes de desvanecer (s)
    private const float FadeOutTime = 0.4f;

    private static LoadingScreen instance;

    private CanvasGroup group;
    private RectTransform fillRT;
    private TMP_Text label;
    private float shown;    // progresso mostrado (suavizado)
    private float target;   // progresso real

    public static void Load(string sceneName, Texture background = null, TMP_FontAsset font = null)
    {
        if (instance != null) return;

        var go = new GameObject("LoadingScreen", typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
        DontDestroyOnLoad(go);
        instance = go.AddComponent<LoadingScreen>();
        instance.Build(go, background, font);
        instance.StartCoroutine(instance.Run(sceneName));
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    // ------------------------------------------------------------------ Carregamento
    private IEnumerator Run(string sceneName)
    {
        float startTime = Time.unscaledTime;

        AsyncOperation op = SceneManager.LoadSceneAsync(sceneName);
        if (op == null)   // cena não está na Build Profiles > Scene List
        {
            Destroy(gameObject);
            yield break;
        }
        op.allowSceneActivation = false;

        // O Unity só vai até 0.9 e fica à espera de allowSceneActivation
        while (op.progress < 0.9f)
        {
            target = op.progress / 0.9f * 0.95f;
            yield return null;
        }
        target = 0.95f;

        // Deixa a barra chegar ao fim e garante um tempo mínimo de ecrã
        while (shown < 0.95f || Time.unscaledTime - startTime < MinShowTime)
            yield return null;

        op.allowSceneActivation = true;   // aqui corre o Awake/Start da cena (pode dar um soluço)
        while (!op.isDone) yield return null;

        // Cena nova ativa: força a iluminação ambiente/reflexos a atualizarem
        yield return null;
        yield return null;
        DynamicGI.UpdateEnvironment();

        target = 1f;
        float t = 0f;
        while (t < SettleTime || shown < 1f)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }

        t = 0f;
        while (t < FadeOutTime)
        {
            t += Time.unscaledDeltaTime;
            group.alpha = 1f - Mathf.Clamp01(t / FadeOutTime);
            yield return null;
        }
        Destroy(gameObject);
    }

    private void Update()
    {
        shown = Mathf.MoveTowards(shown, target, BarSpeed * Time.unscaledDeltaTime);
        if (fillRT == null) return;
        fillRT.anchorMax = new Vector2(shown, 1f);
        label.text = "A carregar... " + Mathf.RoundToInt(shown * 100f) + "%";
    }

    // ------------------------------------------------------------------ Interface
    private void Build(GameObject root, Texture background, TMP_FontAsset font)
    {
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;   // por cima de tudo

        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        group = root.GetComponent<CanvasGroup>();

        // Fundo preto opaco (esconde a cena anterior e a nova enquanto arranca)
        var backdrop = NewChild(root.transform, "Backdrop", typeof(Image));
        Stretch(backdrop);
        var backdropImg = backdrop.GetComponent<Image>();
        backdropImg.color = Color.black;
        backdropImg.raycastTarget = true;   // não deixa clicar no que está por baixo

        // Imagem: preenche o ecrã sem esticar (corta nas pontas se o formato for diferente)
        if (background != null)
        {
            var bg = NewChild(root.transform, "Background", typeof(RawImage), typeof(AspectRatioFitter));
            var raw = bg.GetComponent<RawImage>();
            raw.texture = background;
            raw.raycastTarget = false;
            var fit = bg.GetComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fit.aspectRatio = (float)background.width / background.height;
        }

        // Barra de progresso (em baixo, ao centro)
        var bar = NewChild(root.transform, "Bar", typeof(Image));
        var barRT = (RectTransform)bar.transform;
        barRT.anchorMin = barRT.anchorMax = new Vector2(0.5f, 0f);
        barRT.pivot = new Vector2(0.5f, 0f);
        barRT.sizeDelta = new Vector2(900f, 18f);
        barRT.anchoredPosition = new Vector2(0f, 80f);
        var barImg = bar.GetComponent<Image>();
        barImg.color = new Color(0.04f, 0.035f, 0.03f, 0.85f);
        barImg.raycastTarget = false;

        var fill = NewChild(bar.transform, "Fill", typeof(Image));
        fillRT = (RectTransform)fill.transform;
        fillRT.anchorMin = new Vector2(0f, 0f);
        fillRT.anchorMax = new Vector2(0f, 1f);
        fillRT.offsetMin = new Vector2(3f, 3f);    // pequena margem interior
        fillRT.offsetMax = new Vector2(-3f, -3f);
        var fillImg = fill.GetComponent<Image>();
        fillImg.color = new Color(0.80f, 0.52f, 0.24f, 1f);   // ferrugem, igual ao menu
        fillImg.raycastTarget = false;

        // Texto por cima da barra
        var text = NewChild(root.transform, "Label", typeof(TextMeshProUGUI));
        var textRT = (RectTransform)text.transform;
        textRT.anchorMin = textRT.anchorMax = new Vector2(0.5f, 0f);
        textRT.pivot = new Vector2(0.5f, 0f);
        textRT.sizeDelta = new Vector2(900f, 40f);
        textRT.anchoredPosition = new Vector2(0f, 105f);
        label = text.GetComponent<TextMeshProUGUI>();
        label.fontSize = 26;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.color = new Color(0.93f, 0.87f, 0.74f, 1f);   // pergaminho
        label.raycastTarget = false;
        if (font != null) label.font = font;
        label.text = "A carregar... 0%";
    }

    private static GameObject NewChild(Transform parent, string name, params System.Type[] components)
    {
        var types = new System.Type[components.Length + 1];
        types[0] = typeof(RectTransform);
        components.CopyTo(types, 1);
        var go = new GameObject(name, types);
        go.transform.SetParent(parent, false);
        return go;
    }

    private static void Stretch(GameObject go)
    {
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }
}
