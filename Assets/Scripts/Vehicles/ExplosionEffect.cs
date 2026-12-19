using UnityEngine;

// A one-off effect, such as a vehicle blowing up: its flash of light fades quickly, and the
// whole thing removes itself once its particles are done.
public class ExplosionEffect : MonoBehaviour
{
    [SerializeField] float lifetime = 10f;
    [SerializeField] Light flash;
    [Tooltip("Seconds the flash takes to fade.")]
    [SerializeField] float flashTime = 0.7f;
    [Tooltip("Camera shake strength at the centre, fading out at shakeRadius (m).")]
    [SerializeField] float shake = 0.35f;
    [SerializeField] float shakeRadius = 25f;

    float flashIntensity;
    float startTime;

    void Awake()
    {
        startTime = Time.time;
        if (flash) flashIntensity = flash.intensity;
        Destroy(gameObject, lifetime);
    }

    void Start()
    {
        Camera view = Camera.main;
        if (!view || shake <= 0f) return;
        float distance = Vector3.Distance(view.transform.position, transform.position);
        float strength = shake * (1f - Mathf.Clamp01(distance / shakeRadius));
        if (strength > 0.01f) CameraShake.Shake(strength, 0.6f);
    }

    void Update()
    {
        if (!flash || !flash.enabled) return;
        float t = (Time.time - startTime) / Mathf.Max(0.01f, flashTime);
        float fade = Mathf.Clamp01(1f - t);
        flash.intensity = flashIntensity * fade * fade;
        if (t >= 1f) flash.enabled = false;
    }
}
