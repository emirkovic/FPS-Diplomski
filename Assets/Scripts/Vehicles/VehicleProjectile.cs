using UnityEngine;

// A bolt or bomb fired by a vehicle. It moves itself and checks its path each frame (fast
// projectiles would pass through thin walls with a rigidbody), ignoring the vehicle and its riders.
public class VehicleProjectile : MonoBehaviour
{
    [SerializeField] float speed = 90f;
    [Tooltip("1 = falls like anything else.")]
    [SerializeField] float gravityScale;
    [SerializeField] float lifetime = 4f;
    [Tooltip("Damage to the enemy it hits.")]
    [SerializeField] int directDamage = 1;
    [SerializeField] float hitRadius = 0.1f;
    [SerializeField] LayerMask hitLayers = ~0;

    [Header("Explosion (radius 0 for none)")]
    [SerializeField] float explosionRadius;
    [SerializeField] int explosionDamage;
    [SerializeField] bool explosionDamagesPlayer;

    [Header("Effects")]
    [SerializeField] GameObject impactEffect;
    [SerializeField] float impactEffectLifetime = 3f;

    static readonly RaycastHit[] hits = new RaycastHit[16];

    Vector3 velocity;
    Vehicle owner;
    float age;
    bool launched;
    bool finished;

    public void Launch(Vehicle owner, Vector3 inheritedVelocity)
    {
        this.owner = owner;
        velocity = transform.forward * speed + inheritedVelocity;
        launched = true;
    }

    void Start()
    {
        if (!launched) Launch(null, Vector3.zero);
    }

    void Update()
    {
        if (finished) return;
        float deltaTime = Time.deltaTime;
        age += deltaTime;
        velocity += Physics.gravity * (gravityScale * deltaTime);
        Vector3 step = velocity * deltaTime;

        if (Cast(transform.position, step, out RaycastHit hit))
        {
            transform.position = hit.point;
            Finish(hit.collider, hit.point, hit.normal);
            return;
        }

        transform.position += step;
        if (velocity.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(velocity);

        if (age >= lifetime) Finish(null, transform.position, -velocity.normalized);
    }

    bool Cast(Vector3 from, Vector3 step, out RaycastHit nearest)
    {
        nearest = default;
        float length = step.magnitude;
        if (length <= 0f) return false;
        int count = Physics.SphereCastNonAlloc(from, hitRadius, step / length, hits, length, hitLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            Collider other = hits[i].collider;
            if (hits[i].distance >= best || (owner && owner.Owns(other))) continue;
            // A sphere cast that starts inside a collider reports distance 0 and no point.
            if (hits[i].distance <= 0f && hits[i].point == Vector3.zero) hits[i].point = from;
            best = hits[i].distance;
            nearest = hits[i];
        }
        return best < float.MaxValue;
    }

    void Finish(Collider other, Vector3 point, Vector3 normal)
    {
        finished = true;

        if (other && directDamage > 0)
        {
            EnemyHealth enemy = other.GetComponentInParent<EnemyHealth>();
            if (enemy) enemy.TakeDamage(directDamage);
        }
        if (explosionRadius > 0f) AreaDamage.Apply(point, explosionRadius, explosionDamage, explosionDamagesPlayer);
        if (impactEffect)
        {
            Quaternion rotation = normal.sqrMagnitude > 0.01f ? Quaternion.LookRotation(normal) : Quaternion.identity;
            Destroy(Instantiate(impactEffect, point + normal * 0.05f, rotation), impactEffectLifetime);
        }

        // Hide the projectile but let its trail fade out.
        float linger = 0f;
        foreach (Renderer part in GetComponentsInChildren<Renderer>())
        {
            if (part is TrailRenderer trail)
            {
                trail.emitting = false;
                linger = Mathf.Max(linger, trail.time);
            }
            else
            {
                part.enabled = false;
            }
        }
        foreach (Light glow in GetComponentsInChildren<Light>()) glow.enabled = false;
        Destroy(gameObject, linger);
    }
}
