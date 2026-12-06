using UnityEngine;
using UnityEngine.Audio;

[RequireComponent(typeof(Light))]
[RequireComponent(typeof(AudioSource))]
public class TorchFlicker : MonoBehaviour
{
    [Header("Cintilação")]
    public float intensityVariation = 0.4f;  // +/- sobre a intensidade base
    public float flickerSpeed = 6f;
    public float positionJitter = 0.03f;     // metros
    public Renderer emissiveRenderer;        // opcional: faz a chama "respirar"
    public float emissionBase = 2f;

    [Header("Som")]
    public AudioClip fireLoopClip;           // som de fogo em loop
    public AudioMixerGroup mixerGroup;       // opcional
    [Range(0f, 1f)] public float volume = 0.5f;
    public float minDistance = 1f;           // volume máximo até esta distância
    public float maxDistance = 10f;          // inaudível além desta distância
    public float pitchVariation = 0.1f;      // +/- aleatório, para cada tocha soar diferente
    public bool intensityAffectsVolume = true; // o som acompanha a cintilação

    private Light l;
    private AudioSource audioSrc;
    private float baseIntensity;
    private Vector3 basePos;
    private float seed;
    private Material mat;

    private void Awake()
    {
        l = GetComponent<Light>();
        baseIntensity = l.intensity;
        basePos = transform.localPosition;
        seed = Random.value * 100f;   // cada tocha cintila de forma diferente
        if (emissiveRenderer != null) mat = emissiveRenderer.material;

        SetupAudio();
    }

    private void SetupAudio()
    {
        audioSrc = GetComponent<AudioSource>();
        audioSrc.clip = fireLoopClip;
        audioSrc.outputAudioMixerGroup = mixerGroup;
        audioSrc.loop = true;
        audioSrc.playOnAwake = false;
        audioSrc.spatialBlend = 1f;                       // som 3D
        audioSrc.rolloffMode = AudioRolloffMode.Linear;
        audioSrc.minDistance = minDistance;
        audioSrc.maxDistance = maxDistance;
        audioSrc.volume = volume;
        audioSrc.pitch = 1f + Random.Range(-pitchVariation, pitchVariation);

        if (fireLoopClip != null)
        {
            // começa num ponto aleatório do clip para as tochas não soarem em sincronia
            audioSrc.time = Random.value * fireLoopClip.length;
            audioSrc.Play();
        }
    }

    private void Update()
    {
        float t = Time.time * flickerSpeed + seed;
        float n = Mathf.PerlinNoise(t, 0f);                 // 0..1
        l.intensity = baseIntensity + (n - 0.5f) * 2f * intensityVariation;

        transform.localPosition = basePos + new Vector3(
            (Mathf.PerlinNoise(t, 10f) - 0.5f),
            (Mathf.PerlinNoise(t, 20f) - 0.5f),
            (Mathf.PerlinNoise(t, 30f) - 0.5f)) * positionJitter;

        if (mat != null)
            mat.SetColor("_EmissionColor", Color.white * (emissionBase * (0.85f + n * 0.3f)));

        if (intensityAffectsVolume && audioSrc != null)
            audioSrc.volume = volume * (0.85f + n * 0.3f);
    }
}