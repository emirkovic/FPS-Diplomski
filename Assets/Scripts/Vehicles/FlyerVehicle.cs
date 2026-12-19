using UnityEngine;

// A hover-flyer. With the pilot in, its engines cancel gravity and it flies towards where the
// pilot looks:
//  - Movement: each step picks the velocity the pilot is asking for (forwards along the view,
//    backing up, braking, or drifting to a stop) and accelerates towards it, no faster than a
//    limit.
//  - Ground cushion: it never goes below a minimum height over the ground, and when left alone
//    it settles down to a hover height.
//  - Ceiling (optional, for indoor levels): the climb rate shrinks to nothing as it nears it.
//  - Turning: a damped spring turns it to face the view, banked into the turn. Close to the
//    ground it levels its nose and wings so they don't dig in.
// Without power (nobody flying it) it is just a body that falls and lands.
public class FlyerVehicle : Vehicle
{
    [Header("Body")]
    [SerializeField] float mass = 3000f;
    [SerializeField] Vector3 centerOfMass = new Vector3(0f, 1.0f, -0.2f);

    [Header("Flight")]
    [Tooltip("m/s flying forwards.")]
    [SerializeField] float maximumSpeed = 24f;
    [Tooltip("m/s backing up (S).")]
    [SerializeField] float reverseSpeed = 6f;
    [Tooltip("m/s² speeding up.")]
    [SerializeField] float acceleration = 16f;
    [Tooltip("m/s² braking (Space) or reversing.")]
    [SerializeField] float braking = 20f;
    [Tooltip("m/s² drifting to a stop with no throttle.")]
    [SerializeField] float drift = 5f;
    [Tooltip("Seconds to close most of the gap to the wanted velocity.")]
    [SerializeField] float responseTime = 0.3f;
    [Tooltip("Steepest climb or dive while flying forwards (degrees).")]
    [SerializeField] float maximumPitch = 55f;
    [Tooltip("Steepest nose angle when not flying forwards (degrees).")]
    [SerializeField] float hoverPitch = 18f;

    [Header("Turning")]
    [Tooltip("How briskly it turns to the view (1/s).")]
    [SerializeField] float turnResponse = 4.5f;
    [Tooltip("Most it leans into a turn (degrees).")]
    [SerializeField] float maximumBank = 35f;
    [Tooltip("Degrees of lean for each degree per second of turning.")]
    [SerializeField] float bankPerTurnRate = 0.25f;
    [Tooltip("Above the minimum height, the full dive angle is allowed from this many metres up.")]
    [SerializeField] float fullDiveHeight = 8f;
    [Tooltip("Above the minimum height, the full bank is allowed from this many metres up.")]
    [SerializeField] float fullBankHeight = 3f;

    [Header("Ground cushion")]
    [Tooltip("Height over the ground it settles to when left alone (m).")]
    [SerializeField] float hoverHeight = 1.6f;
    [Tooltip("It never flies lower than this over the ground (m).")]
    [SerializeField] float minimumHeight = 0.9f;
    [Tooltip("m/s it sinks towards the hover height when left alone.")]
    [SerializeField] float settleSpeed = 1.5f;
    [Tooltip("How firmly the heights are held (1/s).")]
    [SerializeField] float heightResponse = 3f;
    [SerializeField] LayerMask groundLayers = ~0;

    [Header("Ceiling")]
    [SerializeField] bool useCeiling;
    [Tooltip("World height it won't climb above.")]
    [SerializeField] float ceiling = 7f;
    [Tooltip("Near the ceiling the climb is held to this many m/s for each metre of room left.")]
    [SerializeField] float ceilingApproachRate = 2.5f;

    [Header("Engine glow")]
    [SerializeField] Renderer[] engineGlows = new Renderer[0];
    [ColorUsage(false, true)]
    [SerializeField] Color engineGlowColor = new Color(0.2f, 0.9f, 1f) * 3f;
    [SerializeField] float idleGlow = 0.15f;
    [SerializeField] Light engineLight;
    [SerializeField] float engineLightIntensity = 3f;

    static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
    const float ProbeHeight = 1f;

    MaterialPropertyBlock glowBlock;
    float thrust;
    float height = float.PositiveInfinity; // over the ground, metres

    public float FlightSpeed => body ? body.linearVelocity.magnitude : 0f;
    public float Thrust => thrust;
    public override float EngineLoad => Mathf.Clamp01(Mathf.Max(FlightSpeed / maximumSpeed, thrust));
    public override string ControlsHint => "W: fly where you look   S: back up   Space: air brake   LMB: plasma   RMB: bomb   E: get out";

    public void SetCeiling(bool enabled, float worldHeight)
    {
        useCeiling = enabled;
        ceiling = worldHeight;
    }

    protected override void ConfigureBody(Rigidbody rigidbody)
    {
        rigidbody.mass = mass;
        rigidbody.centerOfMass = centerOfMass;
        rigidbody.linearDamping = 0.05f;
        rigidbody.angularDamping = 0.5f;
    }

    protected override void FixedUpdate()
    {
        base.FixedUpdate();
        float power = EnginePower;
        float wantedThrust = 0f;
        if (power > 0f)
        {
            if (body.IsSleeping()) body.WakeUp();
            wantedThrust = Fly(power);
            Turn(power);
        }
        thrust = Mathf.MoveTowards(thrust, wantedThrust * power, 3f * Time.fixedDeltaTime);
    }

    // Returns how hard the engines work, 0..1, for the glow.
    float Fly(float power)
    {
        Vector3 velocity = body.linearVelocity;
        height = HeightOverGround();
        Vector3 aim = AimRotation(maximumPitch) * Vector3.forward;
        Vector3 flatForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;

        Vector3 wanted;
        float limit;
        bool flyingForwards = false;
        if (handbrake)
        {
            wanted = Vector3.zero;
            limit = braking;
        }
        else if (throttle > 0.05f)
        {
            wanted = aim * (maximumSpeed * throttle);
            limit = acceleration;
            flyingForwards = true;
        }
        else if (throttle < -0.05f)
        {
            wanted = -flatForward * (reverseSpeed * -throttle);
            limit = braking;
        }
        else
        {
            // Left alone it eases down to the hover height.
            wanted = Vector3.up * Mathf.Clamp((hoverHeight - height) * heightResponse, -settleSpeed, settleSpeed);
            limit = drift;
        }

        if (!flyingForwards && height < hoverHeight) wanted.y = Mathf.Max(wanted.y, (hoverHeight - height) * heightResponse);
        Vector3 change = Vector3.ClampMagnitude((wanted - velocity) / responseTime, limit);

        // The floor and ceiling are hard limits on the climb rate, enforced on their own and
        // fast enough (a quarter of the approach time) that the craft eases up to them without
        // overshooting.
        float floorRate = heightResponse * 2f;
        float lowestClimb = (minimumHeight - height) * floorRate;
        if (velocity.y < lowestClimb) change.y = Mathf.Max(change.y, (lowestClimb - velocity.y) * 4f * floorRate);
        if (useCeiling)
        {
            float highestClimb = (ceiling - body.position.y) * ceilingApproachRate;
            if (velocity.y > highestClimb) change.y = Mathf.Min(change.y, (highestClimb - velocity.y) * 4f * ceilingApproachRate);
        }
        body.AddForce((change - Physics.gravity) * power, ForceMode.Acceleration);
        return Mathf.Max(Mathf.Abs(throttle), change.magnitude / acceleration);
    }

    void Turn(float power)
    {
        float turnRate = body.angularVelocity.y * Mathf.Rad2Deg;
        float bankLimit = maximumBank * Mathf.Clamp01((height - minimumHeight) / fullBankHeight);
        float bank = Mathf.Clamp(-turnRate * bankPerTurnRate, -bankLimit, bankLimit);
        float pitchLimit = throttle > 0.05f ? maximumPitch : hoverPitch;
        Quaternion wanted = AimRotation(pitchLimit) * Quaternion.Euler(0f, 0f, bank);

        Quaternion error = wanted * Quaternion.Inverse(body.rotation);
        error.ToAngleAxis(out float angle, out Vector3 axis);
        if (angle > 180f) angle -= 360f;
        if (float.IsNaN(axis.x) || float.IsInfinity(axis.x)) axis = Vector3.zero;
        Vector3 spin = axis * (angle * Mathf.Deg2Rad * turnResponse * turnResponse) - body.angularVelocity * (2f * turnResponse);
        body.AddTorque(spin * power, ForceMode.Acceleration);
    }

    // The view's heading, with its pitch limited, and diving less the nearer the ground.
    Quaternion AimRotation(float pitchLimit)
    {
        Vector3 flat = new Vector3(lookDirection.x, 0f, lookDirection.z);
        float yaw = flat.sqrMagnitude > 0.0001f ? Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg : transform.eulerAngles.y;
        float climb = Mathf.Asin(Mathf.Clamp(lookDirection.y, -1f, 1f)) * Mathf.Rad2Deg;
        float diveLimit = pitchLimit * Mathf.Clamp01((height - minimumHeight) / fullDiveHeight);
        return Quaternion.Euler(-Mathf.Clamp(climb, -diveLimit, pitchLimit), yaw, 0f);
    }

    float HeightOverGround()
    {
        Vector3 origin = transform.position + Vector3.up * ProbeHeight;
        return CastGround(origin, Vector3.down, 60f, groundLayers, out RaycastHit hit) ? hit.distance - ProbeHeight : float.PositiveInfinity;
    }

    protected override void Update()
    {
        base.Update();
        float glow = EnginePower * Mathf.Lerp(idleGlow, 1f, thrust);
        if (glowBlock == null) glowBlock = new MaterialPropertyBlock();
        foreach (Renderer engineGlow in engineGlows)
        {
            if (!engineGlow) continue;
            engineGlow.GetPropertyBlock(glowBlock);
            glowBlock.SetColor(EmissionColor, engineGlowColor * glow);
            engineGlow.SetPropertyBlock(glowBlock);
        }
        if (engineLight) engineLight.intensity = engineLightIntensity * glow;
    }

    protected override void OnWrecked()
    {
        if (engineLight) engineLight.enabled = false;
        foreach (Renderer engineGlow in engineGlows)
        {
            if (engineGlow) engineGlow.SetPropertyBlock(null);
        }
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Vector3 below = transform.position;
        Gizmos.DrawLine(below, below + Vector3.down * hoverHeight);
        if (useCeiling)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireCube(new Vector3(transform.position.x, ceiling, transform.position.z), new Vector3(20f, 0f, 20f));
        }
    }
}
