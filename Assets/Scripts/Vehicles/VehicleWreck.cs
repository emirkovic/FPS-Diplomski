using System.Collections.Generic;
using UnityEngine;

// What a vehicle looks like as it takes damage and when it is destroyed.
//  - Hurt: smoke pours from the engine below half health, and flames below a quarter.
//  - Destroyed (Vehicle calls Wreck): an explosion that hurts what is around it, the intact model
//    swapped for a burnt and buckled wreck that is thrown into the air, pieces flying off, and
//    fires on the wreck that burn down to smoke and go out.
[RequireComponent(typeof(Vehicle))]
public class VehicleWreck : MonoBehaviour
{
    [Header("Models")]
    [Tooltip("Hidden when destroyed: the intact model, guns and lights.")]
    [SerializeField] GameObject[] intactParts = new GameObject[0];
    [Tooltip("Shown when destroyed: the wrecked model, its colliders and its fires.")]
    [SerializeField] GameObject wreck;
    [Tooltip("Pieces of the wreck that come off and fly away.")]
    [SerializeField] Transform[] debris = new Transform[0];
    [SerializeField] float debrisSpeed = 7f;
    [SerializeField] float debrisMass = 40f;

    [Header("Explosion")]
    [SerializeField] GameObject explosionEffect;
    [SerializeField] float explosionRadius = 7f;
    [Tooltip("Damage to enemies, the player on foot and other vehicles in the radius.")]
    [SerializeField] int explosionDamage = 6;
    [Tooltip("How fast the wreck is thrown upwards (m/s).")]
    [SerializeField] float launchSpeed = 5f;
    [Tooltip("How fast it tumbles (rad/s).")]
    [SerializeField] float launchSpin = 0.8f;

    [Header("Damaged")]
    [SerializeField] ParticleSystem damageSmoke;
    [Tooltip("Health fraction below which it smokes.")]
    [SerializeField] float smokeBelow = 0.5f;
    [SerializeField] ParticleSystem damageFire;
    [Tooltip("Health fraction below which it burns.")]
    [SerializeField] float fireBelow = 0.25f;

    [Header("Burning wreck")]
    [SerializeField] ParticleSystem[] flames = new ParticleSystem[0];
    [SerializeField] ParticleSystem[] smoke = new ParticleSystem[0];
    [SerializeField] Light fireLight;
    [Tooltip("Parts whose emission is the glow of hot metal, fading as the wreck cools.")]
    [SerializeField] Renderer[] embers = new Renderer[0];
    [Tooltip("Seconds the flames burn.")]
    [SerializeField] float burnTime = 30f;
    [Tooltip("Seconds until the last smoke.")]
    [SerializeField] float smokeTime = 60f;

    static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");

    Vehicle vehicle;
    Rigidbody body;
    bool wrecked;
    float wreckTime;
    float damageSmokeRate, damageFireRate;
    float[] flameRates, smokeRates;
    float fireLightIntensity;
    MaterialPropertyBlock emberBlock;
    Color[] emberColors;

    public bool IsWrecked => wrecked;
    public GameObject WreckModel => wreck;

    void Awake()
    {
        vehicle = GetComponent<Vehicle>();
        body = GetComponent<Rigidbody>();
        damageSmokeRate = Rate(damageSmoke);
        damageFireRate = Rate(damageFire);
        SetRate(damageSmoke, 0f);
        SetRate(damageFire, 0f);
        flameRates = Rates(flames);
        smokeRates = Rates(smoke);
        if (fireLight) fireLightIntensity = fireLight.intensity;
        if (wreck) wreck.SetActive(false);
    }

    void Update()
    {
        if (wrecked) Burn(Time.time - wreckTime);
        else ShowDamage(vehicle.HealthFraction);
    }

    // ---------- before it blows

    void ShowDamage(float health)
    {
        SetRate(damageSmoke, health < smokeBelow ? damageSmokeRate * Mathf.Lerp(1f, 0.45f, health / smokeBelow) : 0f);
        SetRate(damageFire, health < fireBelow ? damageFireRate * Mathf.Lerp(1f, 0.5f, health / fireBelow) : 0f);
    }

    // ---------- blowing up

    // Called by Vehicle when its health runs out. from: where the killing hit came from.
    public void Wreck(Vector3 from)
    {
        if (wrecked) return;
        wrecked = true;
        wreckTime = Time.time;
        Vector3 center = body.worldCenterOfMass;

        // The intact shape goes; the wreck brings its own colliders.
        Transform wreckRoot = wreck ? wreck.transform : null;
        foreach (Collider part in GetComponentsInChildren<Collider>(true))
        {
            if (!wreckRoot || !part.transform.IsChildOf(wreckRoot)) part.enabled = false;
        }
        foreach (GameObject part in intactParts)
        {
            if (part) part.SetActive(false);
        }
        if (damageSmoke) damageSmoke.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (damageFire) damageFire.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (wreck) wreck.SetActive(true);
        emberColors = new Color[embers.Length];
        for (int i = 0; i < embers.Length; i++)
        {
            if (embers[i] && embers[i].sharedMaterial && embers[i].sharedMaterial.HasColor(EmissionColor)) emberColors[i] = embers[i].sharedMaterial.GetColor(EmissionColor);
        }

        // Thrown up, away from the hit, tumbling a little.
        Vector3 velocityBefore = body.linearVelocity;
        body.useGravity = true;
        body.linearDamping = 0.05f;
        body.angularDamping = 0.6f;
        body.ResetCenterOfMass();
        body.ResetInertiaTensor();
        Vector3 away = center - from;
        away.y = 0f;
        away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.zero;
        body.linearVelocity = velocityBefore + Vector3.up * launchSpeed + away * launchSpeed * 0.3f;
        Vector3 spin = new Vector3(Random.Range(-1f, 1f), Random.Range(-0.5f, 0.5f), Random.Range(-1f, 1f));
        body.angularVelocity += transform.TransformDirection(spin.normalized) * launchSpin;
        body.WakeUp();

        List<Collider> wreckColliders = new List<Collider>();
        if (wreck) wreck.GetComponentsInChildren(true, wreckColliders);
        foreach (Transform piece in debris)
        {
            if (piece) Fling(piece, center, velocityBefore, wreckColliders);
        }

        if (explosionEffect) Instantiate(explosionEffect, center, Quaternion.identity);
        // Enemies, the player on foot and other vehicles nearby are caught in it.
        AreaDamage.Apply(center, explosionRadius, explosionDamage, true);
    }

    void Fling(Transform piece, Vector3 center, Vector3 velocity, List<Collider> wreckColliders)
    {
        piece.SetParent(null, true);
        piece.gameObject.SetActive(true);
        Rigidbody pieceBody = piece.GetComponent<Rigidbody>();
        if (!pieceBody) pieceBody = piece.gameObject.AddComponent<Rigidbody>();
        pieceBody.mass = debrisMass;
        pieceBody.interpolation = RigidbodyInterpolation.Interpolate;
        pieceBody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        pieceBody.angularDamping = 0.3f;

        foreach (Collider own in piece.GetComponentsInChildren<Collider>())
        {
            foreach (Collider other in wreckColliders)
            {
                if (other) Physics.IgnoreCollision(own, other);
            }
        }

        Vector3 outward = piece.position - center;
        outward.y = 0f;
        outward = outward.sqrMagnitude > 0.01f ? outward.normalized : Random.insideUnitSphere;
        pieceBody.linearVelocity = velocity + outward * debrisSpeed * Random.Range(0.7f, 1.2f) + Vector3.up * Random.Range(4f, 8f);
        pieceBody.angularVelocity = Random.insideUnitSphere * 9f;
    }

    // ---------- burning down

    void Burn(float time)
    {
        // A surge just after the blast, steady flames, then they die down and the smoke thins out.
        float surge = 1f + 1.5f * Mathf.Exp(-time * 1.2f);
        float flame = 1f - Smooth((time - burnTime * 0.5f) / (burnTime * 0.5f));
        float smoking = 1f - Smooth((time - burnTime) / Mathf.Max(0.01f, smokeTime - burnTime));
        for (int i = 0; i < flames.Length; i++) SetRate(flames[i], flameRates[i] * flame * surge);
        for (int i = 0; i < smoke.Length; i++) SetRate(smoke[i], smokeRates[i] * smoking * Mathf.Lerp(0.4f, 1f, flame));

        if (fireLight)
        {
            float flicker = 0.75f + 0.25f * Mathf.PerlinNoise(time * 9f, 0.37f) + 0.1f * Mathf.Sin(time * 23f);
            fireLight.intensity = fireLightIntensity * flame * Mathf.Min(surge, 1.6f) * flicker;
            fireLight.enabled = flame > 0f;
        }

        // The metal glows where it burns and cools to black.
        float glow = 1f - Smooth(time / (burnTime * 0.8f));
        if (emberBlock == null) emberBlock = new MaterialPropertyBlock();
        for (int i = 0; i < embers.Length; i++)
        {
            if (!embers[i]) continue;
            embers[i].GetPropertyBlock(emberBlock);
            emberBlock.SetColor(EmissionColor, emberColors[i] * glow * (0.85f + 0.15f * Mathf.PerlinNoise(time * 2f, i)));
            embers[i].SetPropertyBlock(emberBlock);
        }

        if (time > smokeTime) enabled = false;
    }

    // ---------- particle helpers

    static float Rate(ParticleSystem system) => system ? system.emission.rateOverTimeMultiplier : 0f;

    static float[] Rates(ParticleSystem[] systems)
    {
        float[] rates = new float[systems.Length];
        for (int i = 0; i < systems.Length; i++) rates[i] = Rate(systems[i]);
        return rates;
    }

    static void SetRate(ParticleSystem system, float rate)
    {
        if (!system) return;
        ParticleSystem.EmissionModule emission = system.emission;
        if (Mathf.Abs(emission.rateOverTimeMultiplier - rate) > 0.01f) emission.rateOverTimeMultiplier = rate;
        if (rate > 0f && !system.isPlaying) system.Play();
    }

    static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }
}
