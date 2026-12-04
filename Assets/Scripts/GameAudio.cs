using UnityEngine;


[RequireComponent(typeof(AudioSource))]
public class GameAudio : MonoBehaviour
{
    public static GameAudio Instance { get; private set; }

    [Header("Clips")]
    public AudioClip roundStartSound;
    public AudioClip roundEndSound;

    [Header("Volume")]
    [Range(0f, 1f)] public float volume = 1f;

    private AudioSource source;

    private void Awake()
    {
        Instance = this;
        source = GetComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f; // 2D: ouve-se igual em todo o lado
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public void PlayRoundStart() => Play(roundStartSound);
    public void PlayRoundEnd()   => Play(roundEndSound);

    private void Play(AudioClip clip)
    {
        if (clip != null) source.PlayOneShot(clip, volume);
    }
}