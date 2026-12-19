using System.Collections.Generic;
using UnityEngine;

// Base class for the drivable vehicles. It owns the seats, the driver's input, the engine
// starting and stopping, the guns the driver fires, righting a vehicle that has rolled over,
// damage to enemies it hits, and its own health: enemies can destroy it, which kills everyone
// inside (VehicleWreck turns it into a burning wreck). Subclasses (JeepVehicle, FlyerVehicle)
// move the Rigidbody.
[RequireComponent(typeof(Rigidbody))]
public abstract class Vehicle : MonoBehaviour
{
    static readonly List<Vehicle> all = new List<Vehicle>();
    public static IReadOnlyList<Vehicle> All => all;

    [SerializeField] string displayName = "Vehicle";

    [Header("Engine")]
    [Tooltip("Seconds from a driver getting in to full power.")]
    [SerializeField] float startUpTime = 0.8f;
    [Tooltip("Seconds from the driver getting out to the engine stopping.")]
    [SerializeField] float shutDownTime = 1.5f;

    [Header("Driver's weapons")]
    [Tooltip("Left mouse button.")]
    [SerializeField] protected VehicleGun primaryGun;
    [Tooltip("Right mouse button.")]
    [SerializeField] protected VehicleGun secondaryGun;

    [Header("Hitting enemies")]
    [Tooltip("Hits slower than this (m/s) do no damage.")]
    [SerializeField] float ramMinimumSpeed = 4f;
    [Tooltip("Damage for each m/s above the minimum.")]
    [SerializeField] float ramDamagePerMeterPerSecond = 1f;

    [Header("Health")]
    [Tooltip("Damage it takes before it blows up, in the same units as the player's health.")]
    [SerializeField] float maxHealth = 40f;
    [Tooltip("Explosions do this many times their damage to a vehicle.")]
    [SerializeField] float blastDamageMultiplier = 2f;
    [Tooltip("Speed (m/s) an explosion right beside the vehicle gives it.")]
    [SerializeField] float blastPush = 1.5f;

    [Header("Righting after a rollover")]
    [Tooltip("Upward kick (m/s) that lifts the vehicle off its roof first.")]
    [SerializeField] float rightingHop = 4.5f;
    [Tooltip("Seconds the hop gets before the vehicle starts turning, so it doesn't scrape along the ground.")]
    [SerializeField] float rightingDelay = 0.15f;
    [Tooltip("How briskly it turns upright (1/s).")]
    [SerializeField] float rightingSpeed = 6f;
    [Tooltip("Longest the righting lasts (s).")]
    [SerializeField] float rightingTime = 1.6f;

    protected Rigidbody body;
    VehicleSeat[] seats;
    Collider[] colliders;

    // Driver input, set every frame by PlayerVehicleController.
    protected float throttle;       // -1 backwards .. 1 forwards
    protected float steerInput;     // -1 left .. 1 right
    protected Vector3 lookDirection; // where the driver's camera points
    protected bool handbrake;

    bool primaryFireHeld;
    bool secondaryFireHeld;
    Vector3 aimPoint;
    float rightingTimer = -1f;
    float health;
    float lastRamTime = -10f;

    readonly Dictionary<EnemyHealth, float> lastHitTime = new Dictionary<EnemyHealth, float>();

    public string DisplayName => displayName;
    public Rigidbody Body => body;
    public IReadOnlyList<VehicleSeat> Seats => seats;
    public IReadOnlyList<Collider> Colliders => colliders;
    // 0 with the engine off, 1 at full power; it ramps up when a driver gets in and down after.
    public float EnginePower { get; private set; }
    public VehicleSeat DriverSeat { get; private set; }
    // Someone at the controls: in the driver seat and done climbing in.
    public bool HasDriver => DriverSeat && DriverSeat.IsManned;
    public bool HasOccupants
    {
        get
        {
            foreach (VehicleSeat seat in seats) if (!seat.IsFree) return true;
            return false;
        }
    }
    public bool IsFlipped => transform.up.y < 0.3f;
    public bool IsFlipping => rightingTimer >= 0f;
    public bool CanBeFlipped => IsFlipped && !HasOccupants && !IsFlipping;
    public Vector3 AimPoint => aimPoint;
    public float Speed => body ? body.linearVelocity.magnitude : 0f;
    public virtual string ControlsHint => "E: get out";

    public float Health => health;
    public float MaxHealth => maxHealth;
    public float HealthFraction => maxHealth > 0f ? Mathf.Clamp01(health / maxHealth) : 0f;
    // Blown up: a wreck that can't be driven or entered.
    public bool IsDestroyed { get; private set; }
    // Ran into an enemy a moment ago. A robot run over blows up without harming the vehicle.
    public bool JustRammed => Time.time - lastRamTime < 0.3f;
    // Where enemies aim: the middle of the vehicle's colliders.
    public Vector3 TargetPoint
    {
        get
        {
            bool any = false;
            Bounds bounds = default;
            foreach (Collider part in colliders)
            {
                if (!IsSolidPart(part)) continue;
                if (any) bounds.Encapsulate(part.bounds);
                else { bounds = part.bounds; any = true; }
            }
            return any ? bounds.center : transform.position;
        }
    }
    public event System.Action<Vehicle> Damaged;
    public event System.Action<Vehicle> Destroyed;
    // 0 idle .. 1 flat out, for the engine sound.
    public virtual float EngineLoad => 0f;

    protected virtual void Awake()
    {
        body = GetComponent<Rigidbody>();
        seats = GetComponentsInChildren<VehicleSeat>(true);
        colliders = GetComponentsInChildren<Collider>(true);
        foreach (VehicleSeat seat in seats)
        {
            if (seat.Role == VehicleSeatRole.Driver && !DriverSeat) DriverSeat = seat;
        }
        lookDirection = transform.forward;
        aimPoint = transform.position + transform.forward * 100f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        ConfigureBody(body);
        health = maxHealth;
    }

    protected virtual void OnEnable() => all.Add(this);
    protected virtual void OnDisable() => all.Remove(this);

    protected virtual void Start()
    {
        // Vehicles work in any scene: the player gets what it needs to use them.
        PlayerVehicleController.EnsureOnPlayer();
    }

    // Mass, centre of mass and damping for this kind of vehicle.
    protected abstract void ConfigureBody(Rigidbody rigidbody);

    public void SetDriverControls(float throttle, float steer, Vector3 lookDirection, bool handbrake)
    {
        this.throttle = Mathf.Clamp(throttle, -1f, 1f);
        steerInput = Mathf.Clamp(steer, -1f, 1f);
        if (lookDirection.sqrMagnitude > 0.0001f) this.lookDirection = lookDirection.normalized;
        this.handbrake = handbrake;
    }

    public void SetFireControls(bool primary, bool secondary, Vector3 aimPoint)
    {
        primaryFireHeld = primary;
        secondaryFireHeld = secondary;
        this.aimPoint = aimPoint;
    }

    internal virtual void OnSeatChanged(VehicleSeat seat)
    {
        if (seat != DriverSeat || IsDestroyed) return;
        if (seat.IsFree)
        {
            throttle = 0f;
            steerInput = 0f;
            handbrake = false;
            primaryFireHeld = false;
            secondaryFireHeld = false;
            lookDirection = transform.forward;
        }
        else body.WakeUp();
    }

    protected virtual void Update()
    {
        bool driving = HasDriver;
        if (primaryGun) primaryGun.Tick(driving && primaryFireHeld, aimPoint, this);
        if (secondaryGun) secondaryGun.Tick(driving && secondaryFireHeld, aimPoint, this);
    }

    protected virtual void FixedUpdate()
    {
        float deltaTime = Time.fixedDeltaTime;
        float seconds = HasDriver ? startUpTime : shutDownTime;
        EnginePower = Mathf.MoveTowards(EnginePower, HasDriver ? 1f : 0f, deltaTime / Mathf.Max(0.01f, seconds));
        if (!HasDriver) lookDirection = transform.forward;
        UpdateRighting(deltaTime);
    }

    // ---------- damage

    // A hit from a bullet, a projectile or anything else that isn't a blast. from: where it came from.
    public void TakeDamage(float amount, Vector3 from)
    {
        if (IsDestroyed || amount <= 0f) return;
        health = Mathf.Max(0f, health - amount);
        Damaged?.Invoke(this);
        if (health <= 0f) Explode(from);
    }

    // An explosion at center: more damage than a bullet, and a shove away from it.
    public void TakeBlastDamage(float amount, Vector3 center, float radius)
    {
        if (IsDestroyed || amount <= 0f) return;
        Vector3 nearest = ClosestPoint(center);
        float strength = blastPush * (1f - Mathf.Clamp01(Vector3.Distance(nearest, center) / Mathf.Max(0.1f, radius)));
        Vector3 away = body.worldCenterOfMass - center;
        away.y = Mathf.Max(away.y, 0f);
        if (strength > 0f && away.sqrMagnitude > 1e-4f)
        {
            Vector3 push = (away.normalized + Vector3.up * 0.4f).normalized * strength;
            body.AddForceAtPosition(push * body.mass, nearest, ForceMode.Impulse);
        }
        TakeDamage(amount * blastDamageMultiplier, center);
    }

    // Blows the vehicle up at once.
    public void Explode() => Explode(transform.position);

    void Explode(Vector3 from)
    {
        if (IsDestroyed) return;
        IsDestroyed = true;
        health = 0f;
        rightingTimer = -1f;
        throttle = 0f;
        steerInput = 0f;
        handbrake = false;
        primaryFireHeld = false;
        secondaryFireHeld = false;
        EnginePower = 0f;
        if (primaryGun) primaryGun.Tick(false, aimPoint, this);
        if (secondaryGun) secondaryGun.Tick(false, aimPoint, this);
        OnWrecked();

        // The wreck first, so whoever was inside is thrown clear of its new shape.
        Vector3 center = body.worldCenterOfMass;
        VehicleWreck wreck = GetComponent<VehicleWreck>();
        if (wreck) wreck.Wreck(from);
        else
        {
            body.linearVelocity += Vector3.up * 5f;
            body.angularVelocity += Random.onUnitSphere * 1.5f;
        }

        // Nobody inside survives.
        foreach (VehicleSeat seat in seats)
        {
            if (seat.Occupant) seat.Occupant.KilledInVehicle(this, center);
        }

        Destroyed?.Invoke(this);
        // From here on it is just a rigidbody: no driving, hovering or righting.
        enabled = false;
    }

    // One of the vehicle's own colliders that is in use (not a piece blown off it).
    bool IsSolidPart(Collider part)
    {
        return part && part.enabled && !part.isTrigger && part.gameObject.activeInHierarchy && part.attachedRigidbody == body;
    }

    // Lights, glows and anything else the subclass runs go off when it is destroyed.
    protected virtual void OnWrecked() { }

    Vector3 ClosestPoint(Vector3 point)
    {
        Vector3 best = body.worldCenterOfMass;
        float bestDistance = float.MaxValue;
        foreach (Collider part in colliders)
        {
            if (!IsSolidPart(part)) continue;
            Vector3 candidate = part.ClosestPoint(point);
            float distance = (candidate - point).sqrMagnitude;
            if (distance < bestDistance) { bestDistance = distance; best = candidate; }
        }
        return best;
    }

    // ---------- righting a vehicle that has rolled over

    public void Flip()
    {
        if (!CanBeFlipped || IsDestroyed) return;
        body.WakeUp();
        body.AddForce(Vector3.up * rightingHop, ForceMode.VelocityChange);
        rightingTimer = 0f;
    }

    void UpdateRighting(float deltaTime)
    {
        if (rightingTimer < 0f) return;
        rightingTimer += deltaTime;
        bool upright = transform.up.y > 0.95f && body.angularVelocity.sqrMagnitude < 1f;
        if (rightingTimer > rightingTime || (rightingTimer > rightingDelay && upright))
        {
            rightingTimer = -1f;
            return;
        }
        if (rightingTimer < rightingDelay) return;

        // A damped spring that turns the vehicle's up towards the sky.
        Vector3 axis = Vector3.Cross(transform.up, Vector3.up);
        if (axis.sqrMagnitude < 0.0001f) axis = transform.forward; // exactly upside down: roll sideways
        float angle = Vector3.Angle(transform.up, Vector3.up) * Mathf.Deg2Rad;
        Vector3 turn = axis.normalized * (angle * rightingSpeed * rightingSpeed) - body.angularVelocity * (2f * rightingSpeed);
        body.AddTorque(Vector3.ClampMagnitude(turn, 40f), ForceMode.Acceleration);
    }

    // ---------- collisions

    public void IgnoreCollisions(IEnumerable<Collider> others, bool ignore)
    {
        foreach (Collider other in others)
        {
            if (!other) continue;
            foreach (Collider own in colliders)
            {
                if (own) Physics.IgnoreCollision(own, other, ignore);
            }
        }
    }

    // True for the vehicle's own colliders and for the player riding in it.
    public bool Owns(Collider collider)
    {
        if (!collider) return false;
        if (collider.attachedRigidbody == body || collider.transform.IsChildOf(transform)) return true;
        PlayerVehicleController rider = collider.GetComponentInParent<PlayerVehicleController>();
        return rider && rider.CurrentVehicle == this;
    }

    static readonly RaycastHit[] castHits = new RaycastHit[16];

    // The nearest hit along a ray that isn't this vehicle or its riders.
    protected bool CastGround(Vector3 origin, Vector3 direction, float length, LayerMask mask, out RaycastHit nearest)
    {
        int count = Physics.RaycastNonAlloc(origin, direction, castHits, length, mask, QueryTriggerInteraction.Ignore);
        nearest = default;
        float best = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            if (castHits[i].distance >= best || Owns(castHits[i].collider)) continue;
            best = castHits[i].distance;
            nearest = castHits[i];
        }
        return best < float.MaxValue;
    }

    // Collision messages also reach a disabled component, so these check for a wreck.
    void OnCollisionEnter(Collision collision)
    {
        if (IsDestroyed) return;
        HitEnemy(collision.collider, collision.relativeVelocity.magnitude);
    }

    void OnTriggerEnter(Collider other)
    {
        if (IsDestroyed) return;
        // Robots also carry a large trigger around them.
        HitEnemy(other, body.GetPointVelocity(other.bounds.center).magnitude);
    }

    void HitEnemy(Collider other, float speed)
    {
        if (speed < ramMinimumSpeed) return;
        EnemyHealth enemy = other.GetComponentInParent<EnemyHealth>();
        if (!enemy) return;
        lastRamTime = Time.time;

        if (lastHitTime.TryGetValue(enemy, out float time) && Time.time - time < 0.5f) return;
        if (lastHitTime.Count > 64) lastHitTime.Clear();
        lastHitTime[enemy] = Time.time;

        int damage = Mathf.Max(1, Mathf.CeilToInt((speed - ramMinimumSpeed) * ramDamagePerMeterPerSecond));
        enemy.TakeDamage(damage);
    }
}
