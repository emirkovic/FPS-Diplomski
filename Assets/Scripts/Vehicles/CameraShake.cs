using UnityEngine;
using UnityEngine.Rendering;

// A short shake of the main camera, for explosions. It turns the camera just while it renders,
// so it works whatever moves the camera (Cinemachine, a vehicle camera) and never builds up.
public static class CameraShake
{
    const float DegreesPerStrength = 4f;

    static float strength;
    static float duration;
    static float startTime;
    static bool hooked;
    static Camera shaken;
    static Quaternion shakenFrom;

    public static void Shake(float amount, float seconds)
    {
        float remaining = Current();
        if (amount < remaining) return;
        strength = amount;
        duration = Mathf.Max(0.05f, seconds);
        startTime = Time.time;
        if (hooked) return;
        RenderPipelineManager.beginCameraRendering += BeforeRender;
        RenderPipelineManager.endCameraRendering += AfterRender;
        hooked = true;
    }

    static float Current()
    {
        float t = (Time.time - startTime) / Mathf.Max(0.05f, duration);
        if (t >= 1f || t < 0f) return 0f;
        float fade = 1f - t;
        return strength * fade * fade;
    }

    static void BeforeRender(ScriptableRenderContext context, Camera camera)
    {
        if (shaken || camera != Camera.main) return;
        float amount = Current();
        if (amount <= 0f) return;
        float time = Time.time * 30f;
        Vector3 angles = new Vector3(Mathf.PerlinNoise(time, 0.1f) - 0.5f, Mathf.PerlinNoise(0.7f, time) - 0.5f, (Mathf.PerlinNoise(time, 3.3f) - 0.5f) * 0.5f);
        shaken = camera;
        shakenFrom = camera.transform.localRotation;
        camera.transform.localRotation = shakenFrom * Quaternion.Euler(angles * (2f * DegreesPerStrength * amount));
    }

    static void AfterRender(ScriptableRenderContext context, Camera camera)
    {
        if (camera != shaken) return;
        if (shaken) shaken.transform.localRotation = shakenFrom;
        shaken = null;
    }

    // Play mode can start without a domain reload: start clean.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        if (hooked)
        {
            RenderPipelineManager.beginCameraRendering -= BeforeRender;
            RenderPipelineManager.endCameraRendering -= AfterRender;
        }
        hooked = false;
        strength = 0f;
        shaken = null;
    }
}
