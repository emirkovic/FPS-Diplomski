using UnityEngine;

// A looping engine sound that starts with the driver and rises in pitch and volume with load.
[RequireComponent(typeof(AudioSource))]
public class VehicleEngineAudio : MonoBehaviour
{
    [SerializeField] float idleVolume = 0.25f;
    [SerializeField] float fullVolume = 0.7f;
    [SerializeField] float idlePitch = 0.75f;
    [SerializeField] float fullPitch = 1.6f;
    [Tooltip("How quickly the sound follows the engine.")]
    [SerializeField] float response = 3f;

    Vehicle vehicle;
    AudioSource source;
    float level;

    void Awake()
    {
        vehicle = GetComponentInParent<Vehicle>();
        source = GetComponent<AudioSource>();
        source.loop = true;
        source.volume = 0f;
    }

    void Update()
    {
        if (!vehicle || !source.clip) return;
        if (vehicle.IsDestroyed)
        {
            if (source.isPlaying) source.Stop();
            enabled = false;
            return;
        }
        level = Mathf.MoveTowards(level, vehicle.EngineLoad, response * Time.deltaTime);
        float power = vehicle.EnginePower;
        source.volume = power * Mathf.Lerp(idleVolume, fullVolume, level);
        source.pitch = Mathf.Lerp(idlePitch, fullPitch, level);
        if (power > 0f && !source.isPlaying) source.Play();
        else if (power <= 0f && source.isPlaying) source.Stop();
    }
}
