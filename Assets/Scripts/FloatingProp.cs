using UnityEngine;

public class FloatingProp : MonoBehaviour
{
    public float bobAmplitude = 0.2f;    // metros para cima/baixo
    public float bobSpeed = 0.5f;        // ciclos por segundo
    public Vector3 spinAxis = Vector3.up;
    public float spinSpeed = 15f;        // graus por segundo
    public float phase;                  // para não flutuarem todos ao mesmo tempo

    private Vector3 basePosition;

    private void Start()
    {
        basePosition = transform.position;
    }

    private void Update()
    {
        float t = Time.time * bobSpeed * Mathf.PI * 2f + phase;
        transform.position = basePosition + Vector3.up * (Mathf.Sin(t) * bobAmplitude);
        transform.Rotate(spinAxis, spinSpeed * Time.deltaTime, Space.World);
    }
}