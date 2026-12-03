using UnityEngine;

[RequireComponent(typeof(Light))]
public class ExplosionLight : MonoBehaviour
{
    public float duration = 0.4f;
    private Light l;
    private float startIntensity, t;

    private void Awake()
    {
        l = GetComponent<Light>();
        startIntensity = l.intensity;
    }

    private void Start()
    {
        l.range *= transform.lossyScale.x; // acompanha a escala dada pelo Projectile
    }

    private void Update()
    {
        t += Time.deltaTime;
        l.intensity = Mathf.Lerp(startIntensity, 0f, t / duration);
        if (t >= duration) l.enabled = false;
    }
}