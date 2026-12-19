using UnityEngine;

// A four-wheeled off-roader on raycast suspension.
//  - Suspension: each wheel casts down from its mount; a spring and damper push the body up,
//    with stiffness set from a bounce frequency so the wheel sits at its modelled height at rest.
//    An anti-roll bar evens out the left and right springs of each axle.
//  - Tires: at each contact the tire drives, brakes and resists sliding sideways, all limited
//    together by grip times the load on that tire (a friction circle).
//  - Steering: the front wheels turn towards where the driver looks, less at speed; the back
//    wheels turn a little the other way at low speed for a tighter turn.
public class JeepVehicle : Vehicle
{
    [System.Serializable]
    public class Wheel
    {
        [Tooltip("Moves with the suspension and turns to steer. Where it starts is where the wheel sits at rest.")]
        public Transform steer;
        [Tooltip("Child of steer that rolls.")]
        public Transform spin;
        [Tooltip("Front wheels steer; back wheels counter-steer a little at low speed.")]
        public bool front = true;
        [Tooltip("Metres.")]
        public float radius = 0.79f;
        [Tooltip("Takes engine power.")]
        public bool driven = true;

        [System.NonSerialized] public Vector3 rest;
        [System.NonSerialized] public bool grounded;
        [System.NonSerialized] public float compression;
        [System.NonSerialized] public float previousCompression;
        [System.NonSerialized] public float height;
        [System.NonSerialized] public float angle;
        [System.NonSerialized] public float rolled;
        [System.NonSerialized] public Vector3 mount;
    }

    [Header("Body")]
    [SerializeField] float mass = 2200f;
    [Tooltip("Kept low so it corners without tipping.")]
    [SerializeField] Vector3 centerOfMass = new Vector3(0f, 0.75f, 0.1f);

    [Header("Suspension")]
    [SerializeField] Wheel[] wheels = new Wheel[0];
    [Tooltip("How far a wheel can rise above where it sits at rest (m).")]
    [SerializeField] float bumpTravel = 0.22f;
    [Tooltip("How far a wheel can drop below where it sits at rest (m).")]
    [SerializeField] float droopTravel = 0.3f;
    [Tooltip("Bounce frequency of the springs (Hz). Lower is softer.")]
    [SerializeField] float springFrequency = 1.4f;
    [Tooltip("0 bounces freely, 1 doesn't bounce at all.")]
    [SerializeField] float dampingRatio = 0.45f;
    [Tooltip("Anti-roll bar stiffness, as a fraction of a spring's.")]
    [SerializeField] float antiRoll = 0.6f;
    [SerializeField] LayerMask groundLayers = ~0;

    [Header("Tires")]
    [Tooltip("The most a tire can push, as a multiple of the load on it.")]
    [SerializeField] float grip = 1.05f;
    [Tooltip("Sideways resistance per m/s of slide, as a multiple of the tire's load.")]
    [SerializeField] float corneringStiffness = 2.5f;
    [SerializeField] float rollingResistance = 0.015f;
    [Tooltip("Height above the ground the tire forces act at (m). Lower leans less in corners.")]
    [SerializeField] float tireForceHeight = 0.4f;

    [Header("Engine and brakes")]
    [Tooltip("m/s.")]
    [SerializeField] float topSpeed = 23f;
    [Tooltip("m/s.")]
    [SerializeField] float reverseSpeed = 9f;
    [Tooltip("m/s² from a standstill.")]
    [SerializeField] float acceleration = 7f;
    [Tooltip("m/s² with the brakes on (Space, or S while rolling forwards).")]
    [SerializeField] float braking = 10f;
    [Tooltip("Newtons per (m/s)².")]
    [SerializeField] float airDrag = 0.6f;

    [Header("Steering")]
    [Tooltip("Front wheel angle when slow (degrees).")]
    [SerializeField] float maximumSteerAngle = 34f;
    [Tooltip("Front wheel angle at top speed (degrees).")]
    [SerializeField] float topSpeedSteerAngle = 12f;
    [Tooltip("Degrees per second the wheels turn.")]
    [SerializeField] float steerSpeed = 140f;
    [Tooltip("Back wheels turn this fraction the other way when slow.")]
    [SerializeField] float rearSteer = 0.35f;

    [SerializeField] Light[] headlights = new Light[0];
    [Tooltip("Turns about its own Z axis (pointing away from the driver) as the wheels steer.")]
    [SerializeField] Transform steeringWheel;
    [Tooltip("Steering wheel degrees per degree of wheel angle.")]
    [SerializeField] float steeringRatio = 3f;

    Quaternion steeringWheelRest = Quaternion.identity;
    float steerAngle;
    float forwardSpeed;
    float drivePedal;
    float restTimer;
    int frontLeft = -1, frontRight = -1, backLeft = -1, backRight = -1;

    // Degrees, positive to the right.
    public float SteeringAngle => steerAngle;
    public float ForwardSpeed => forwardSpeed;
    public int GroundedWheels { get; private set; }
    public override float EngineLoad => Mathf.Clamp01(Mathf.Abs(forwardSpeed) / topSpeed * 0.85f + Mathf.Abs(drivePedal) * 0.25f);
    public override string ControlsHint => "W/S: drive   Mouse or A/D: steer   Space: handbrake   E: get out";

    protected override void ConfigureBody(Rigidbody rigidbody)
    {
        rigidbody.mass = mass;
        rigidbody.centerOfMass = centerOfMass;
        rigidbody.linearDamping = 0f;
        rigidbody.angularDamping = 0.3f;

        for (int i = 0; i < wheels.Length; i++)
        {
            Wheel wheel = wheels[i];
            if (!wheel.steer) continue;
            wheel.rest = wheel.steer.localPosition;
            wheel.height = 0f;
            bool left = wheel.rest.x < 0f;
            if (wheel.front) { if (left) frontLeft = i; else frontRight = i; }
            else { if (left) backLeft = i; else backRight = i; }
        }
    }

    protected override void FixedUpdate()
    {
        base.FixedUpdate();
        float deltaTime = Time.fixedDeltaTime;
        forwardSpeed = Vector3.Dot(body.linearVelocity, transform.forward);

        if (ParkedAndAsleep(deltaTime)) return;

        // Pedals: S brakes while rolling forwards and reverses once stopped; W the same way round.
        float brakePedal = 0f;
        drivePedal = 0f;
        if (!HasDriver)
        {
            brakePedal = 1f; // parking brake
        }
        else if (handbrake)
        {
            brakePedal = 1f;
        }
        else if (throttle > 0.05f)
        {
            if (forwardSpeed < -1f) brakePedal = throttle; else drivePedal = throttle;
        }
        else if (throttle < -0.05f)
        {
            if (forwardSpeed > 1f) brakePedal = -throttle; else drivePedal = throttle;
        }
        drivePedal *= EnginePower;

        UpdateSteering(deltaTime);

        Vector3 up = transform.up;
        int driven = 0;
        foreach (Wheel wheel in wheels) if (wheel.driven) driven++;
        float share = body.mass / Mathf.Max(1, wheels.Length);
        float omega = 2f * Mathf.PI * springFrequency;
        float stiffness = share * omega * omega;
        float damping = 2f * dampingRatio * Mathf.Sqrt(stiffness * share);
        // The spring's free length: squeezed by the wheel's share of the weight, it holds the
        // wheel at its rest position.
        float freeLength = bumpTravel + Physics.gravity.magnitude / (omega * omega);

        GroundedWheels = 0;
        foreach (Wheel wheel in wheels)
        {
            if (!wheel.steer) continue;
            wheel.angle = wheel.front ? steerAngle : -steerAngle * rearSteer * (1f - SpeedFraction);
            Transform frame = wheel.steer.parent;
            wheel.mount = frame.TransformPoint(wheel.rest + Vector3.up * bumpTravel);

            float reach = bumpTravel + droopTravel + wheel.radius;
            if (!CastGround(wheel.mount, -up, reach, groundLayers, out RaycastHit hit))
            {
                wheel.grounded = false;
                wheel.compression = 0f;
                wheel.previousCompression = 0f;
                wheel.height = -droopTravel;
                if (wheel.driven) wheel.rolled += drivePedal * 720f * deltaTime;
                continue;
            }

            wheel.grounded = true;
            GroundedWheels++;
            float length = hit.distance - wheel.radius; // mount to hub
            wheel.height = Mathf.Clamp(bumpTravel - length, -droopTravel, bumpTravel);

            // Spring and damper.
            float compression = freeLength - length;
            float compressionSpeed = (compression - wheel.previousCompression) / deltaTime;
            wheel.previousCompression = compression;
            wheel.compression = compression;
            float load = stiffness * compression + damping * compressionSpeed;
            if (length < 0f) load += stiffness * 4f * -length; // bump stop
            load = Mathf.Max(0f, load);
            body.AddForceAtPosition(up * load, wheel.mount);

            // Tire.
            Vector3 normal = hit.normal;
            Vector3 heading = Quaternion.AngleAxis(wheel.angle, up) * transform.forward;
            Vector3 rolling = Vector3.ProjectOnPlane(heading, normal).normalized;
            Vector3 sideways = Vector3.Cross(normal, rolling);
            Vector3 velocity = body.GetPointVelocity(hit.point);
            float along = Vector3.Dot(velocity, rolling);
            float across = Vector3.Dot(velocity, sideways);
            float tireLoad = Mathf.Min(load, share * Physics.gravity.magnitude * 3f);

            float push = 0f;
            if (wheel.driven && drivePedal != 0f)
            {
                float limit = drivePedal > 0f ? topSpeed : reverseSpeed;
                bool sameWay = along * drivePedal >= 0f;
                float pull = sameWay ? Mathf.Clamp01(1f - Mathf.Abs(along) / limit) : 1f;
                push = drivePedal * body.mass * acceleration / driven * pull;
            }
            if (brakePedal > 0f)
            {
                float strongest = brakePedal * body.mass * braking / wheels.Length;
                push += Mathf.Clamp(-along * share / deltaTime, -strongest, strongest);
            }
            push -= Mathf.Clamp(along, -1f, 1f) * tireLoad * rollingResistance;

            float slide = -across * corneringStiffness * tireLoad;
            float stopSlide = Mathf.Abs(across) * share / deltaTime;
            slide = Mathf.Clamp(slide, -stopSlide, stopSlide);

            Vector2 force = new Vector2(push, slide);
            float available = grip * tireLoad;
            if (force.sqrMagnitude > available * available) force *= available / force.magnitude;
            body.AddForceAtPosition(rolling * force.x + sideways * force.y, hit.point + up * tireForceHeight);

            wheel.rolled += along / Mathf.Max(0.05f, wheel.radius) * Mathf.Rad2Deg * deltaTime;
        }

        AntiRollBar(frontLeft, frontRight, stiffness, up);
        AntiRollBar(backLeft, backRight, stiffness, up);

        Vector3 airVelocity = body.linearVelocity;
        body.AddForce(-airVelocity * airVelocity.magnitude * airDrag);
    }

    float SpeedFraction => Mathf.Clamp01(Mathf.Abs(forwardSpeed) / topSpeed);

    void UpdateSteering(float deltaTime)
    {
        float target = 0f;
        if (HasDriver)
        {
            Vector3 look = Vector3.ProjectOnPlane(lookDirection, transform.up);
            if (look.sqrMagnitude > 0.0001f) target = Vector3.SignedAngle(transform.forward, look, transform.up);
            // Backing up, the nose swings the other way: turn the wheels so it still heads for the view.
            if (forwardSpeed < -0.5f && throttle < 0f) target = -target;
        }
        float limit = Mathf.Lerp(maximumSteerAngle, topSpeedSteerAngle, SpeedFraction);
        steerAngle = Mathf.MoveTowards(steerAngle, Mathf.Clamp(target, -limit, limit), steerSpeed * deltaTime);
    }

    void AntiRollBar(int left, int right, float stiffness, Vector3 up)
    {
        if (left < 0 || right < 0) return;
        Wheel a = wheels[left], b = wheels[right];
        if (!a.grounded && !b.grounded) return;
        float force = (a.compression - b.compression) * stiffness * antiRoll;
        if (a.grounded) body.AddForceAtPosition(up * force, a.mount);
        if (b.grounded) body.AddForceAtPosition(up * -force, b.mount);
    }

    // An empty vehicle that has come to rest goes to sleep instead of balancing on its springs
    // forever. Anything that bumps it, or a driver getting in, wakes it.
    bool ParkedAndAsleep(float deltaTime)
    {
        if (HasDriver || IsFlipping)
        {
            restTimer = 0f;
            return false;
        }
        if (body.IsSleeping()) return true;
        bool still = body.linearVelocity.sqrMagnitude < 0.01f && body.angularVelocity.sqrMagnitude < 0.01f && GroundedWheels == wheels.Length;
        restTimer = still ? restTimer + deltaTime : 0f;
        if (restTimer < 0.5f) return false;
        body.Sleep();
        return true;
    }

    protected override void Awake()
    {
        base.Awake();
        if (steeringWheel) steeringWheelRest = steeringWheel.localRotation;
    }

    protected override void Update()
    {
        base.Update();
        // Clockwise as the driver sees it to go right.
        if (steeringWheel) steeringWheel.localRotation = steeringWheelRest * Quaternion.Euler(0f, 0f, -steerAngle * steeringRatio);
        foreach (Wheel wheel in wheels)
        {
            if (!wheel.steer) continue;
            wheel.steer.localPosition = wheel.rest + Vector3.up * wheel.height;
            wheel.steer.localRotation = Quaternion.Euler(0f, wheel.angle, 0f);
            if (wheel.spin) wheel.spin.localRotation = Quaternion.Euler(Mathf.Repeat(wheel.rolled, 360f), 0f, 0f);
        }
        bool lightsOn = HasDriver;
        foreach (Light headlight in headlights)
        {
            if (headlight && headlight.enabled != lightsOn) headlight.enabled = lightsOn;
        }
    }

    protected override void OnWrecked()
    {
        foreach (Light headlight in headlights)
        {
            if (headlight) headlight.enabled = false;
        }
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        foreach (Wheel wheel in wheels)
        {
            if (!wheel.steer) continue;
            Vector3 hub = wheel.steer.position;
            Gizmos.DrawWireSphere(hub, wheel.radius);
            Gizmos.DrawLine(hub + transform.up * bumpTravel, hub - transform.up * (droopTravel + wheel.radius));
        }
    }
}
