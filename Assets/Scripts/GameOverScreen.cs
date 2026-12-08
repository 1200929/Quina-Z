using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

/// <summary>
/// The end game screen. Put this script on the CANVAS (which stays active) and assign the panel,
/// which is hidden at start and shown when the game is over.
/// </summary>
public class GameOverScreen : MonoBehaviour
{
    [Header("Panel (a child of the canvas, hidden until game over)")]
    public GameObject panel;

    [Header("Texts")]
    public TextMeshProUGUI killsText;
    public TextMeshProUGUI roundText;
    public TextMeshProUGUI timeText;

    [Header("Restart")]
    public Button restartButton;

    [Header("Vitória (mesmo ecrã, mas verde)")]
    [Tooltip("O texto grande 'Game Over'.")]
    public TextMeshProUGUI titleText;
    [Tooltip("A imagem de fundo do painel. Vazio = a ImageM do próprio painel.")]
    public Image panelBackground;
    public string winTitle = "Ganharam!";
    public Color winTitleColor = new Color(0.2f, 0.9f, 0.2f, 1f);
    public Color winPanelColor = new Color(0f, 0.3f, 0.05f, 0.81f);

    private void Awake()
    {
        if (panelBackground == null && panel != null) panelBackground = panel.GetComponent<Image>();
        if (panel != null) panel.SetActive(false);
    }

    private void OnEnable()
    {
        GameManager.GameOver += Show;
        if (restartButton != null) restartButton.onClick.AddListener(OnRestartClicked);
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        GameManager.GameOver -= Show;
        if (restartButton != null) restartButton.onClick.RemoveListener(OnRestartClicked);
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    private void Show(int zombiesKilled, int round, float secondsSurvived)
    {
        if (GameManager.Instance != null && GameManager.Instance.PlayersWon)
        {
            if (titleText != null) { titleText.text = winTitle; titleText.color = winTitleColor; }
            if (panelBackground != null) panelBackground.color = winPanelColor;
        }
        if (killsText != null) killsText.text = "Zombies mortos : " + zombiesKilled;
        if (roundText != null) roundText.text = "Ronda alcançada: " + round;
        if (timeText != null) timeText.text = "Tempo sobrevivido: " + FormatTime(secondsSurvived);

        if (panel != null) panel.SetActive(true);

        // The player script locks the cursor, so free it to be able to click the button
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void OnRestartClicked()
    {
        if (restartButton != null) restartButton.interactable = false; // avoid double clicks
        if (GameManager.Instance != null) GameManager.Instance.RequestRestart();
    }
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        Hide();
        if (gameObject.scene.name == "DontDestroyOnLoad") Destroy(gameObject);
    }

    private void Hide()
    {
        if (panel != null) panel.SetActive(false);
        if (restartButton != null) restartButton.interactable = true; // pronto para a próxima vez
    }

    private static string FormatTime(float seconds)
    {
        TimeSpan t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }
}