using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform))]
public class Crosshair : MonoBehaviour
{
    [Header("Aspeto")]
    public Color color = Color.white;
    [Tooltip("Cor do contorno escuro, para a mira se ver em fundos claros.")]
    public Color outlineColor = new Color(0f, 0f, 0f, 0.8f);
    [Tooltip("Comprimento de cada traço, em pixels.")]
    public float lineLength = 10f;
    [Tooltip("Espessura dos traços, em pixels.")]
    public float lineThickness = 2f;
    [Tooltip("Distância do centro ao início de cada traço.")]
    public float gap = 6f;
    [Tooltip("Espessura do contorno escuro (0 = sem contorno).")]
    public float outline = 1f;

    [Header("Ponto central")]
    public bool showDot = false;
    public float dotSize = 2f;

    private void Awake()
    {
        // Centrado no ecrã, com tamanho zero
        var rt = (RectTransform)transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = Vector2.zero;

        Build();
    }

    private void Build()
    {
        // O contorno desenha-se primeiro, para ficar por trás dos traços
        if (outline > 0f) BuildBars("Outline", outlineColor, outline);
        BuildBars("Bar", color, 0f);

        if (showDot)
        {
            if (outline > 0f)
                CreateRect("DotOutline", Vector2.zero, Vector2.one * (dotSize + outline * 2f), outlineColor);
            CreateRect("Dot", Vector2.zero, Vector2.one * dotSize, color);
        }
    }

    private void BuildBars(string prefix, Color c, float grow)
    {
        float offset = gap + lineLength * 0.5f;
        Vector2 horizontal = new Vector2(lineLength + grow * 2f, lineThickness + grow * 2f);
        Vector2 vertical = new Vector2(lineThickness + grow * 2f, lineLength + grow * 2f);

        CreateRect(prefix + "Left", new Vector2(-offset, 0f), horizontal, c);
        CreateRect(prefix + "Right", new Vector2(offset, 0f), horizontal, c);
        CreateRect(prefix + "Up", new Vector2(0f, offset), vertical, c);
        CreateRect(prefix + "Down", new Vector2(0f, -offset), vertical, c);
    }

    private void CreateRect(string objName, Vector2 position, Vector2 size, Color c)
    {
        var go = new GameObject(objName, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(transform, false);

        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = position;
        rt.sizeDelta = size;

        var img = go.GetComponent<Image>();
        img.color = c;
        img.raycastTarget = false; // não bloqueia cliques
    }

    // Para afinares no Play: muda os valores e usa o menu ⋮ do componente -> "Reconstruir"
    [ContextMenu("Reconstruir")]
    public void Rebuild()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
            Destroy(transform.GetChild(i).gameObject);
        Build();
    }
}