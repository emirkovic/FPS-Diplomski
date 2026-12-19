using UnityEngine;

// A vehicle-mounted gun: instant-hit bullets with tracers (the jeep's chaingun) or projectiles
// (the flyer's plasma cannons and bomb). Several muzzles take turns.
public class VehicleGun : MonoBehaviour
{
    [SerializeField] Transform[] muzzles = new Transform[0];
    [Tooltip("Rounds per second once the gun has spun up.")]
    [SerializeField] float roundsPerSecond = 8f;
    [Tooltip("Rounds per second when the trigger is first pulled.")]
    [SerializeField] float initialRoundsPerSecond = 8f;
    [Tooltip("Seconds to spin up from the initial rate to the full rate.")]
    [SerializeField] float spinUpTime;
    [Tooltip("Degrees a shot may bend away from the muzzle's facing towards the crosshair.")]
    [SerializeField] float aimCone = 10f;
    [Tooltip("Degrees of random spread.")]
    [SerializeField] float spread = 0.5f;
    [SerializeField] LayerMask hitLayers = ~0;

    [Header("Projectile (leave empty for instant-hit bullets)")]
    [SerializeField] VehicleProjectile projectilePrefab;

    [Header("Instant-hit bullets")]
    [SerializeField] int damage = 1;
    [SerializeField] float range = 250f;
    [SerializeField] GameObject impactEffect;
    [SerializeField] Material tracerMaterial;
    [SerializeField] float tracerWidth = 0.07f;

    [Header("Effects")]
    [SerializeField] AudioSource fireAudio;
    [Tooltip("Emitted at whichever muzzle fired.")]
    [SerializeField] ParticleSystem muzzleFlash;
    [SerializeField] int muzzleFlashParticles = 4;
    [Tooltip("Spins while firing, e.g. a rotary barrel cluster (about its forward axis).")]
    [SerializeField] Transform spinningPart;
    [SerializeField] float spinningPartSpeed = 1500f;

    static readonly RaycastHit[] hits = new RaycastHit[32];

    float spin;
    float cooldown;
    int nextMuzzle;

    public int ShotsFired { get; private set; }

    public void Tick(bool triggerHeld, Vector3 aimPoint, Vehicle owner)
    {
        float deltaTime = Time.deltaTime;
        spin = spinUpTime > 0f
            ? Mathf.MoveTowards(spin, triggerHeld ? 1f : 0f, deltaTime / spinUpTime)
            : (triggerHeld ? 1f : 0f);
        if (spinningPart) spinningPart.Rotate(0f, 0f, spin * spinningPartSpeed * deltaTime, Space.Self);

        cooldown -= deltaTime;
        if (!triggerHeld || muzzles.Length == 0)
        {
            cooldown = Mathf.Max(cooldown, 0f);
            return;
        }

        float rate = Mathf.Max(0.01f, Mathf.Lerp(initialRoundsPerSecond, roundsPerSecond, spin));
        int safety = 0;
        while (cooldown <= 0f && safety++ < 8)
        {
            Fire(aimPoint, owner);
            cooldown += 1f / rate;
        }
    }

    void Fire(Vector3 aimPoint, Vehicle owner)
    {
        Transform muzzle = muzzles[nextMuzzle];
        nextMuzzle = (nextMuzzle + 1) % muzzles.Length;
        if (!muzzle) return;

        Vector3 origin = muzzle.position;
        Vector3 toAim = aimPoint - origin;
        Vector3 direction = toAim.sqrMagnitude > 1f
            ? Vector3.RotateTowards(muzzle.forward, toAim.normalized, aimCone * Mathf.Deg2Rad, 0f)
            : muzzle.forward;
        direction = (direction + Random.insideUnitSphere * Mathf.Tan(spread * Mathf.Deg2Rad)).normalized;

        if (projectilePrefab)
        {
            VehicleProjectile projectile = Instantiate(projectilePrefab, origin, Quaternion.LookRotation(direction));
            projectile.Launch(owner, owner && owner.Body ? owner.Body.linearVelocity : Vector3.zero);
        }
        else
        {
            FireBullet(origin, direction, owner);
        }

        ShotsFired++;
        if (muzzleFlash)
        {
            muzzleFlash.transform.SetPositionAndRotation(origin, muzzle.rotation);
            muzzleFlash.Emit(muzzleFlashParticles);
        }
        if (fireAudio && fireAudio.clip) fireAudio.PlayOneShot(fireAudio.clip);
    }

    void FireBullet(Vector3 origin, Vector3 direction, Vehicle owner)
    {
        Vector3 end = origin + direction * range;
        int count = Physics.RaycastNonAlloc(origin, direction, hits, range, hitLayers, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        RaycastHit hit = default;
        for (int i = 0; i < count; i++)
        {
            if (hits[i].distance >= nearest || (owner && owner.Owns(hits[i].collider))) continue;
            nearest = hits[i].distance;
            hit = hits[i];
        }

        if (hit.collider)
        {
            end = hit.point;
            EnemyHealth enemy = hit.collider.GetComponentInParent<EnemyHealth>();
            if (enemy && damage > 0) enemy.TakeDamage(damage);
            if (impactEffect) Destroy(Instantiate(impactEffect, hit.point, Quaternion.LookRotation(hit.normal)), 2f);
        }

        if (tracerMaterial) VehicleTracer.Spawn(origin, end, tracerMaterial, tracerWidth);
    }
}
