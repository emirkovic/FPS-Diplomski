using System;
using StarterAssets;
using UnityEngine;
using UnityEngine.Rendering;

// The player's armoured body: legs, torso, arms and helmet as rigid pieces on a skeleton, posed in
// code every frame.
//  - On foot it stands where the player stands and is seen in first person: looking down shows the
//    legs and body, while the helmet and arms only cast shadows. The legs walk, run and sprint with
//    planted feet, follow steps, tuck up in a jump and dip on landing.
//  - In a vehicle it sits (or stands at the gun) with its hands and feet on the seat's holds, and
//    turns its head to where the player looks.
//  - Getting in, it walks to the vehicle, steps up, grabs hold and swings into the seat. Getting
//    out plays the climb in reverse.
// On foot it is scaled so its eyes are at the first-person camera. In vehicles, which were built
// around a rider of this size, it is full size; it grows or shrinks while climbing.
// When the player dies it lets go of the player and PlayerDeath takes over: a stagger, a ragdoll.
[DefaultExecutionOrder(100)] // after the player has moved, turned the camera and followed its seat
public class PlayerBody : MonoBehaviour
{
    [Serializable]
    public class Limb
    {
        public Transform upper;
        public Transform lower;
        public Transform end;
    }

    [Header("Skeleton")]
    [SerializeField] Transform hips;
    [SerializeField] Transform spine;
    [SerializeField] Transform chest;
    [SerializeField] Transform neck;
    [SerializeField] Transform head;
    [SerializeField] Limb leftLeg = new Limb();
    [SerializeField] Limb rightLeg = new Limb();
    [SerializeField] Limb leftArm = new Limb();
    [SerializeField] Limb rightArm = new Limb();
    [Tooltip("Height of the eyes above the soles, at scale 1.")]
    [SerializeField] float eyeHeight = 1.73f;
    [Tooltip("Height of the ankles above the soles, at scale 1.")]
    [SerializeField] float ankleHeight = 0.08f;

    [Header("First person")]
    [Tooltip("Parts that only cast shadows in first person: the helmet and the arms.")]
    [SerializeField] Renderer[] hiddenInFirstPerson = new Renderer[0];
    [Tooltip("Stand-in visuals the body replaces, such as a capsule. Hidden on start.")]
    [SerializeField] Renderer[] placeholders = new Renderer[0];
    [Tooltip("On foot, scale the body so its eyes are at the camera.")]
    [SerializeField] bool matchCameraHeight = true;
    [Tooltip("How far the body moves back when looking straight down, so the camera isn't inside the chest.")]
    [SerializeField] float lookDownShift = 0.26f;

    [Header("Moving")]
    [Tooltip("What the feet stand on.")]
    [SerializeField] LayerMask groundLayers = 1;
    [Tooltip("Distance of each foot from the middle, at scale 1.")]
    [SerializeField] float footSpacing = 0.11f;
    [Tooltip("Body speed (m/s at scale 1) from which the walk turns into a run.")]
    [SerializeField] float runFrom = 2.5f;

    enum Mode { OnFoot, Climbing, Seated }

    struct Pose
    {
        public Vector3 hips;
        public Quaternion rotation;
        public float lean;
        public Vector3 leftFoot, rightFoot;
        public Quaternion leftFootRotation, rightFootRotation;
        public Vector3 leftHand, rightHand;
        public Quaternion leftHandRotation, rightHandRotation;
    }

    class Climb
    {
        public VehicleSeat seat;
        public Transform frame;
        public bool gettingIn;
        public float startTime;
        public float walkTime;
        public float climbTime;
        public Vector3 walkFrom;
        public float walkFromYaw;
        public Vector3 stand;
        public float standYaw;
        public float fromScale;
        public float toScale;
        public float Duration => walkTime + climbTime;
    }

    static readonly RaycastHit[] hits = new RaycastHit[16];

    FirstPersonController firstPersonController;
    CharacterController characterController;
    PlayerVehicleController vehicles;
    FirstPersonArms arms;
    Transform cameraRoot;

    Mode mode;
    VehicleSeat seat;
    Climb climb;
    float onFootScale = 1f;
    float feetOffset;
    float hipRest;
    float hipJointDrop;
    float legLength;
    Quaternion leftHandRest, rightHandRest;
    bool firstPersonView;

    // Walking.
    Vector3 velocity;
    float phase, moveWeight, airWeight, run, twist;
    float landDip, landDipSpeed, lastVertical, hipDrop;
    bool wasGrounded = true;
    readonly float[] groundOffsets = new float[2];
    readonly Vector3[] feet = new Vector3[2];
    readonly float[] footPitch = new float[2];

    public float StepPhase => phase;
    public bool IsClimbing => mode == Mode.Climbing;
    public float OnFootScale => onFootScale;
    public bool IsDead { get; private set; }
    public Transform Hips => hips;
    public Transform Spine => spine;
    public Transform Chest => chest;
    public Transform Neck => neck;
    public Transform Head => head;
    public Limb LeftLeg => leftLeg;
    public Limb RightLeg => rightLeg;
    public Limb LeftArm => leftArm;
    public Limb RightArm => rightArm;

    void Awake()
    {
        firstPersonController = GetComponentInParent<FirstPersonController>();
        characterController = GetComponentInParent<CharacterController>();
        if (firstPersonController && firstPersonController.CinemachineCameraTarget) cameraRoot = firstPersonController.CinemachineCameraTarget.transform;
        foreach (Renderer placeholder in placeholders)
        {
            if (placeholder) placeholder.enabled = false;
        }

        hipRest = hips.localPosition.y;
        hipJointDrop = -rightLeg.upper.localPosition.y;
        legLength = rightLeg.lower.localPosition.magnitude + rightLeg.end.localPosition.magnitude;
        rightHandRest = Quaternion.LookRotation(Vector3.down, Vector3.right);
        leftHandRest = Quaternion.LookRotation(Vector3.down, Vector3.left);
    }

    void Start()
    {
        if (characterController) feetOffset = characterController.center.y - characterController.height * 0.5f - characterController.skinWidth;
        if (matchCameraHeight && cameraRoot && transform.parent)
        {
            float eye = transform.parent.InverseTransformPoint(cameraRoot.position).y - feetOffset;
            onFootScale = Mathf.Clamp(eye / eyeHeight, 0.5f, 1.5f);
        }
        arms = transform.parent ? transform.parent.GetComponentInChildren<FirstPersonArms>(true) : null;
        if (arms) arms.SetScale(onFootScale);
    }

    void LateUpdate()
    {
        float deltaTime = Time.deltaTime;
        if (deltaTime <= 0f) return;
        if (!vehicles) vehicles = GetComponentInParent<PlayerVehicleController>();

        if (mode == Mode.Climbing) PoseClimbing(deltaTime);
        if (mode == Mode.Seated) PoseSeated();
        if (mode == Mode.OnFoot) PoseOnFoot(deltaTime);
        UpdateVisibility();
    }

    // ---------- dying (called by PlayerHealth)

    // The player died: the body leaves the player, which is about to be removed, and falls where it
    // is. from: where the killing hit came from. blast: thrown by an explosion there. Returns the
    // hips, for the death camera to follow.
    public Transform Die(Vector3 from, bool blast)
    {
        if (IsDead) return hips;
        IsDead = true;

        // How it was moving, and what it was riding in.
        Vehicle vehicle = null;
        if (mode == Mode.Seated && seat) vehicle = seat.Vehicle;
        else if (mode == Mode.Climbing && climb != null && climb.seat) vehicle = climb.seat.Vehicle;
        Vector3 velocity = Vector3.zero;
        if (vehicle && vehicle.Body) velocity = vehicle.Body.GetPointVelocity(hips.position);
        else if (mode == Mode.OnFoot && characterController && characterController.enabled) velocity = characterController.velocity;
        bool grounded = !firstPersonController || !firstPersonController.enabled || firstPersonController.Grounded;
        // Shot standing or walking, it staggers before it falls; anything else falls straight away.
        bool stagger = !blast && mode == Mode.OnFoot && grounded && velocity.magnitude < 3.5f;

        Transform weapon = arms && mode == Mode.OnFoot ? arms.WeaponModel : null;
        Transform player = transform.parent;
        if (firstPersonController) firstPersonController.enabled = false;
        if (characterController) characterController.enabled = false;
        transform.SetParent(null, true);
        enabled = false;

        PlayerDeath death = gameObject.AddComponent<PlayerDeath>();
        death.Begin(this, from, blast, velocity, stagger, weapon, vehicle, player);
        return hips;
    }

    // ---------- getting in and out (called by PlayerVehicleController)

    // Starts the walk to the seat and the climb into it; returns how long it takes.
    public float GetIn(VehicleSeat newSeat)
    {
        Transform frame = newSeat.Vehicle ? newSeat.Vehicle.transform : newSeat.transform;
        if (frame.up.y < 0.7f)
        {
            SitDown(newSeat);
            return 0f;
        }
        Vector3 feetNow = transform.parent ? transform.parent.TransformPoint(0f, feetOffset, 0f) : transform.position;
        Vector3 forwardNow = transform.parent ? transform.parent.forward : transform.forward;
        Vector3 stand = StandPoint(newSeat);
        Vector3 step = newSeat.StepPoint ? newSeat.StepPoint.position : newSeat.BodyAnchor.position;
        Vector3 towards = Vector3.ProjectOnPlane(step - stand, frame.up);
        if (towards.sqrMagnitude < 1e-4f) towards = Vector3.ProjectOnPlane(newSeat.BodyAnchor.position - stand, frame.up);

        float distance = Vector3.ProjectOnPlane(stand - feetNow, frame.up).magnitude;
        climb = new Climb
        {
            seat = newSeat,
            frame = frame,
            gettingIn = true,
            startTime = Time.time,
            walkTime = distance < 0.15f ? 0.25f : Mathf.Clamp(distance / 2.6f, 0.35f, 1.3f),
            climbTime = newSeat.ClimbInTime,
            walkFrom = frame.InverseTransformPoint(feetNow),
            walkFromYaw = Yaw(frame, forwardNow),
            stand = frame.InverseTransformPoint(stand),
            standYaw = Yaw(frame, towards),
            fromScale = onFootScale,
            toScale = 1f,
        };
        seat = newSeat;
        mode = Mode.Climbing;
        return climb.Duration;
    }

    // Starts the climb out to where the player will stand; returns how long it takes.
    public float GetOut(VehicleSeat oldSeat, Vector3 playerPosition, float yaw)
    {
        Transform frame = oldSeat.Vehicle ? oldSeat.Vehicle.transform : oldSeat.transform;
        Vector3 feetThen = playerPosition + Vector3.up * feetOffset;
        // Jumping out of something moving, tipped over or in the air, or out the other side:
        // no climb, the player is simply out.
        bool moving = oldSeat.Vehicle && oldSeat.Vehicle.Speed > 3f;
        if (moving || frame.up.y < 0.7f || Vector3.Distance(feetThen, StandPoint(oldSeat)) > 2.5f)
        {
            StandUp();
            return 0f;
        }
        climb = new Climb
        {
            seat = oldSeat,
            frame = frame,
            gettingIn = false,
            startTime = Time.time,
            walkTime = 0f,
            climbTime = oldSeat.ClimbOutTime,
            stand = frame.InverseTransformPoint(feetThen),
            standYaw = Yaw(frame, Quaternion.Euler(0f, yaw, 0f) * Vector3.forward),
            fromScale = 1f,
            toScale = onFootScale,
        };
        seat = oldSeat;
        mode = Mode.Climbing;
        return climb.Duration;
    }

    // Straight into the seat, without climbing.
    void SitDown(VehicleSeat newSeat)
    {
        seat = newSeat;
        climb = null;
        mode = Mode.Seated;
    }

    // Back on foot at once (for example if the vehicle is gone).
    public void StandUp()
    {
        mode = Mode.OnFoot;
        seat = null;
        climb = null;
    }

    Vector3 StandPoint(VehicleSeat target)
    {
        Vector3 point = target.StandPoint ? target.StandPoint.position : target.EntryPoint;
        Vehicle vehicle = target.Vehicle;
        int count = Physics.RaycastNonAlloc(point + Vector3.up * 1.5f, Vector3.down, hits, 4f, groundLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        Vector3 ground = point;
        for (int i = 0; i < count; i++)
        {
            if (hits[i].distance >= best || (vehicle && vehicle.Owns(hits[i].collider))) continue;
            best = hits[i].distance;
            ground = hits[i].point;
        }
        return ground;
    }

    static float Yaw(Transform frame, Vector3 worldDirection)
    {
        Vector3 local = frame.InverseTransformDirection(worldDirection);
        return Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
    }

    // ---------- on foot

    void PoseOnFoot(float deltaTime)
    {
        if (!transform.parent) return;
        float pitch = CameraPitch();
        transform.localScale = Vector3.one * onFootScale;
        transform.localRotation = Quaternion.identity;
        // Looking steeply down, the body steps back so the camera sees the legs rather than the
        // inside of the chest.
        transform.localPosition = new Vector3(0f, feetOffset, -lookDownShift * onFootScale * Smooth((pitch - 20f) / 60f));

        Vector3 worldVelocity = characterController && characterController.enabled ? characterController.velocity : Vector3.zero;
        bool grounded = !firstPersonController || !firstPersonController.enabled || firstPersonController.Grounded;
        Locomote(worldVelocity, grounded, deltaTime);
        PoseTorso(run * 8f * moveWeight, pitch * 0.2f);
        LookAlong(cameraRoot ? cameraRoot.forward : transform.forward);

        if (arms && arms.HasWeapon && arms.TryGetHand(false, out Vector3 right, out Quaternion rightRotation) && arms.TryGetHand(true, out Vector3 left, out Quaternion leftRotation))
        {
            Reach(rightArm, right, rightRotation, false);
            Reach(leftArm, left, leftRotation, true);
        }
        else SwingArms();
    }

    float CameraPitch()
    {
        if (!cameraRoot) return 0f;
        float pitch = cameraRoot.localEulerAngles.x;
        return pitch > 180f ? pitch - 360f : pitch;
    }

    // Legs and hips for moving at a velocity, with the body's root already placed.
    void Locomote(Vector3 worldVelocity, bool grounded, float deltaTime)
    {
        float scale = Mathf.Max(0.01f, transform.lossyScale.y);
        Vector3 local = transform.InverseTransformDirection(worldVelocity) / scale;
        float vertical = local.y;
        local.y = 0f;
        velocity = Vector3.Lerp(velocity, local, 1f - Mathf.Exp(-10f * deltaTime));
        float speed = velocity.magnitude;

        // A dip on landing that springs back up.
        if (grounded && !wasGrounded && lastVertical < -2f) landDipSpeed -= Mathf.Min(-lastVertical * 0.07f, 1f);
        wasGrounded = grounded;
        lastVertical = vertical;
        landDipSpeed += (-landDip * 150f - landDipSpeed * 20f) * deltaTime;
        landDip = Mathf.Clamp(landDip + landDipSpeed * deltaTime, -0.25f, 0.05f);

        airWeight = Mathf.MoveTowards(airWeight, grounded ? 0f : 1f, deltaTime * (grounded ? 10f : 3.5f));
        moveWeight = Mathf.MoveTowards(moveWeight, speed > 0.3f ? 1f : 0f, deltaTime * 4f);
        run = Mathf.InverseLerp(runFrom, runFrom + 4f, speed);

        // One cycle is two steps. The faster, the longer the strides and the less time on the ground.
        float cycle = Mathf.Lerp(1.4f, 4.6f, Mathf.InverseLerp(1f, 9f, speed));
        phase = Mathf.Repeat(phase + speed * deltaTime / cycle, 1f);
        // A planted foot moves back under the body exactly as far as the body moves forwards.
        float stance = Mathf.Clamp(Mathf.Min(0.6f * cycle, Mathf.Lerp(0.6f, 0.8f, run)) / cycle, 0.22f, 0.62f);
        float travel = stance * cycle;
        Vector3 direction = speed > 0.05f ? velocity / speed : Vector3.forward;
        float lift = Mathf.Lerp(0.1f, 0.3f, run);
        float striding = moveWeight * (1f - airWeight);

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -footSpacing : footSpacing;
            Vector3 idle = new Vector3(side, ankleHeight, i == 0 ? -0.03f : 0.03f);
            Vector3 stride = Stride(Mathf.Repeat(phase + i * 0.5f, 1f), stance, travel, direction, side, lift, out float stridePitch);
            Vector3 tucked = new Vector3(side, ankleHeight + (i == 0 ? 0.3f : 0.16f), i == 0 ? 0.14f : -0.1f);
            Vector3 foot = Vector3.Lerp(Vector3.Lerp(idle, stride, moveWeight), tucked, airWeight);
            foot.y += GroundOffset(i, foot, scale, deltaTime) * (1f - airWeight);
            feet[i] = foot;
            footPitch[i] = Mathf.Lerp(stridePitch * moveWeight, 20f, airWeight);
        }

        float bob = Mathf.Lerp(0.02f, -0.035f, run) * striding * Mathf.Cos(2f * Mathf.PI * (2f * phase - stance));
        float hipsHeight = hipRest - 0.05f * run * striding + bob + landDip;

        // Lower the hips when a foot would be out of reach: long strides, a step down.
        float drop = 0f;
        for (int i = 0; i < 2; i++)
        {
            Vector3 joint = new Vector3(i == 0 ? -footSpacing : footSpacing, hipsHeight - hipJointDrop, 0f);
            Vector3 offset = feet[i] - joint;
            float across = new Vector2(offset.x, offset.z).magnitude;
            float reach = legLength * 0.985f;
            drop = Mathf.Max(drop, -offset.y - Mathf.Sqrt(Mathf.Max(0f, reach * reach - across * across)));
        }
        hipDrop = Mathf.Clamp(Mathf.Max(drop, Mathf.Lerp(hipDrop, drop, 1f - Mathf.Exp(-12f * deltaTime))), 0f, 0.4f);

        twist = Mathf.Cos(2f * Mathf.PI * phase) * 8f * striding;
        hips.localPosition = new Vector3(0f, hipsHeight - hipDrop, 0f);
        hips.localRotation = Quaternion.Euler(0f, twist, 0f);

        for (int i = 0; i < 2; i++)
        {
            Limb leg = i == 0 ? leftLeg : rightLeg;
            Vector3 knee = transform.forward + transform.right * (i == 0 ? -0.15f : 0.15f);
            LimbIK.Solve(leg.upper, leg.lower, leg.end, transform.TransformPoint(feet[i]), knee, true);
            leg.end.rotation = transform.rotation * Quaternion.Euler(footPitch[i], 0f, 0f);
        }
    }

    // A foot's place in the stride: on the ground sliding back under the body and rolling onto its
    // toes, then swinging forwards through the air.
    Vector3 Stride(float p, float stance, float travel, Vector3 direction, float side, float lift, out float pitch)
    {
        float heelHeight = Mathf.Lerp(0.03f, 0.1f, run);
        float heelPitch = Mathf.Lerp(15f, 40f, run);
        float back = travel * 0.1f * run; // running feet land closer under the body
        float along, height;
        if (p < stance)
        {
            float s = p / stance;
            along = Mathf.Lerp(travel * 0.5f, -travel * 0.5f, s) - back;
            float heel = Smooth((s - 0.6f) / 0.4f);
            height = heel * heelHeight;
            pitch = heel * heelPitch;
        }
        else
        {
            float u = (p - stance) / (1f - stance);
            float eased = Smooth(u);
            along = Mathf.Lerp(-travel * 0.5f, travel * 0.5f, eased) - back - run * 0.2f * Mathf.Sin(u * Mathf.PI) * (1f - u);
            height = Mathf.Lerp(heelHeight, 0f, u) + lift * Mathf.Sin(Mathf.Pow(u, 0.8f) * Mathf.PI);
            pitch = Mathf.Lerp(heelPitch, 0f, eased) - 18f * Mathf.Sin(eased * Mathf.PI) * eased;
        }
        return new Vector3(side, ankleHeight + height, 0f) + direction * along;
    }

    // How far the ground under a foot is above (or below) the body's soles.
    float GroundOffset(int foot, Vector3 local, float scale, float deltaTime)
    {
        Vector3 world = transform.TransformPoint(new Vector3(local.x, 0f, local.z));
        float target = 0f;
        if (Physics.Raycast(world + Vector3.up * 0.6f * scale, Vector3.down, out RaycastHit hit, 1.2f * scale, groundLayers, QueryTriggerInteraction.Ignore))
            target = Mathf.Clamp((hit.point.y - transform.position.y) / scale, -0.4f, 0.4f);
        groundOffsets[foot] = Mathf.Lerp(groundOffsets[foot], target, 1f - Mathf.Exp(-20f * deltaTime));
        return groundOffsets[foot];
    }

    void PoseTorso(float lean, float chestPitch)
    {
        spine.localRotation = Quaternion.Euler(lean * 0.5f, -twist * 0.5f, 0f);
        chest.localRotation = Quaternion.Euler(lean * 0.5f + chestPitch, -twist * 0.5f, 0f);
    }

    // Turns the neck and head towards a direction, as far as a neck turns.
    void LookAlong(Vector3 direction)
    {
        Vector3 local = Quaternion.Inverse(chest.rotation) * direction;
        float yaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -75f, 75f);
        float pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(local.normalized.y, -1f, 1f)) * Mathf.Rad2Deg, -50f, 60f);
        neck.localRotation = Quaternion.Euler(pitch * 0.4f, yaw * 0.4f, 0f);
        head.localRotation = Quaternion.Euler(pitch * 0.6f, yaw * 0.6f, 0f);
    }

    // Empty-handed arms swinging against the legs.
    void SwingArms()
    {
        float swing = Mathf.Cos(2f * Mathf.PI * phase) * Mathf.Lerp(18f, 40f, run) * moveWeight * (1f - airWeight);
        float elbow = Mathf.Lerp(15f, 85f, run * moveWeight) + airWeight * 40f;
        float raise = airWeight * 30f;
        PoseArm(leftArm, -swing + raise, -8f, elbow, leftHandRest);
        PoseArm(rightArm, swing + raise, 8f, elbow, rightHandRest);
    }

    static void PoseArm(Limb arm, float forwards, float outwards, float elbow, Quaternion hand)
    {
        arm.upper.localRotation = Quaternion.Euler(-forwards, 0f, outwards);
        arm.lower.localRotation = Quaternion.Euler(-elbow, 0f, 0f);
        arm.end.localRotation = hand;
    }

    // Puts a hand's fist on a point, bending the arm to reach it.
    void Reach(Limb arm, Vector3 fist, Quaternion rotation, bool left)
    {
        float scale = transform.lossyScale.y;
        Vector3 wrist = fist - rotation * WeaponGrip.FistCenter * scale;
        Vector3 elbow = chest.rotation * new Vector3(left ? -0.6f : 0.6f, -0.7f, -0.4f);
        LimbIK.Solve(arm.upper, arm.lower, arm.end, wrist, elbow, false);
        arm.end.rotation = rotation;
    }

    // ---------- in a seat

    void PoseSeated()
    {
        if (!seat || !seat.Vehicle)
        {
            StandUp();
            return;
        }
        ApplyPose(SeatPose(seat, 1f), 1f, vehicles && vehicles.IsInVehicle ? vehicles.ViewDirection : seat.BodyAnchor.forward);
    }

    Pose SeatPose(VehicleSeat target, float scale)
    {
        Transform anchor = target.BodyAnchor;
        Quaternion rotation = anchor.rotation;
        bool sitting = target.Posture == SeatPosture.Sitting;
        Pose pose = new Pose { rotation = rotation };
        if (sitting)
        {
            pose.hips = anchor.position + rotation * new Vector3(0f, 0.11f, 0.02f) * scale;
            pose.lean = -target.Recline;
        }
        else
        {
            pose.hips = anchor.position + rotation * new Vector3(0f, hipRest - 0.03f, 0f) * scale;
            pose.lean = 6f;
        }

        Foot(target.LeftFoot, anchor, sitting ? new Vector3(-0.13f, -0.3f, 0.55f) : new Vector3(-0.14f, ankleHeight, 0f), scale, out pose.leftFoot, out pose.leftFootRotation);
        Foot(target.RightFoot, anchor, sitting ? new Vector3(0.13f, -0.3f, 0.55f) : new Vector3(0.14f, ankleHeight, 0f), scale, out pose.rightFoot, out pose.rightFootRotation);
        Hand(target.LeftHand, anchor, new Vector3(-0.16f, sitting ? 0.28f : 1.0f, sitting ? 0.36f : 0.2f), scale, out pose.leftHand, out pose.leftHandRotation);
        Hand(target.RightHand, anchor, new Vector3(0.16f, sitting ? 0.28f : 1.0f, sitting ? 0.36f : 0.2f), scale, out pose.rightHand, out pose.rightHandRotation);
        return pose;
    }

    void Foot(Transform target, Transform anchor, Vector3 fallback, float scale, out Vector3 ankle, out Quaternion rotation)
    {
        if (target)
        {
            ankle = target.position + target.up * ankleHeight * scale;
            rotation = target.rotation;
        }
        else
        {
            ankle = anchor.position + anchor.rotation * fallback * scale;
            rotation = anchor.rotation;
        }
    }

    static void Hand(Transform target, Transform anchor, Vector3 fallback, float scale, out Vector3 fist, out Quaternion rotation)
    {
        if (target)
        {
            fist = target.position;
            rotation = target.rotation;
        }
        else
        {
            fist = anchor.position + anchor.rotation * fallback * scale;
            rotation = anchor.rotation;
        }
    }

    void ApplyPose(Pose pose, float scale, Vector3 look)
    {
        transform.SetPositionAndRotation(pose.hips - pose.rotation * Vector3.up * hipRest * scale, pose.rotation);
        transform.localScale = Vector3.one * scale;
        hips.position = pose.hips;
        hips.localRotation = Quaternion.identity;
        twist = 0f;
        spine.localRotation = Quaternion.Euler(pose.lean * 0.5f, 0f, 0f);
        chest.localRotation = Quaternion.Euler(pose.lean * 0.5f, 0f, 0f);
        LookAlong(look);

        Vector3 knee = pose.rotation * new Vector3(0f, 0.5f, 1f);
        LimbIK.Solve(leftLeg.upper, leftLeg.lower, leftLeg.end, pose.leftFoot, knee - transform.right * 0.15f, true);
        LimbIK.Solve(rightLeg.upper, rightLeg.lower, rightLeg.end, pose.rightFoot, knee + transform.right * 0.15f, true);
        leftLeg.end.rotation = pose.leftFootRotation;
        rightLeg.end.rotation = pose.rightFootRotation;
        Reach(leftArm, pose.leftHand, pose.leftHandRotation, true);
        Reach(rightArm, pose.rightHand, pose.rightHandRotation, false);
    }

    // ---------- climbing in and out

    void PoseClimbing(float deltaTime)
    {
        if (climb == null || !climb.seat || !climb.frame)
        {
            StandUp();
            return;
        }
        float time = Time.time - climb.startTime;
        if (time >= climb.Duration)
        {
            if (climb.gettingIn) mode = Mode.Seated;
            else StandUp();
            climb = null;
            return;
        }

        if (climb.gettingIn && time < climb.walkTime)
        {
            WalkToVehicle(time / climb.walkTime, deltaTime);
            return;
        }
        float c = climb.gettingIn ? (time - climb.walkTime) / climb.climbTime : 1f - time / climb.climbTime;
        float grown = Smooth(climb.gettingIn ? c : 1f - c);
        float scale = Mathf.Lerp(climb.fromScale, climb.toScale, grown);
        Pose pose = ClimbPose(Mathf.Clamp01(c), scale);
        ApplyPose(pose, scale, pose.rotation * Vector3.forward);
    }

    void WalkToVehicle(float u, float deltaTime)
    {
        Transform frame = climb.frame;
        Vector3 from = frame.TransformPoint(climb.walkFrom);
        Vector3 to = frame.TransformPoint(climb.stand);
        float eased = Smooth(u);
        Vector3 worldVelocity = (to - from) * (6f * u * (1f - u) / climb.walkTime);

        Quaternion facingFrom = frame.rotation * Quaternion.Euler(0f, climb.walkFromYaw, 0f);
        Quaternion facingStand = frame.rotation * Quaternion.Euler(0f, climb.standYaw, 0f);
        Vector3 path = Vector3.ProjectOnPlane(to - from, Vector3.up);
        Quaternion facingPath = path.sqrMagnitude > 0.09f ? Quaternion.LookRotation(path, Vector3.up) : facingFrom;
        Quaternion facing = u < 0.25f ? Quaternion.Slerp(facingFrom, facingPath, Smooth(u / 0.25f))
            : u > 0.55f ? Quaternion.Slerp(facingPath, facingStand, Smooth((u - 0.55f) / 0.45f)) : facingPath;

        transform.SetPositionAndRotation(Vector3.Lerp(from, to, eased), Quaternion.Euler(0f, facing.eulerAngles.y, 0f));
        transform.localScale = Vector3.one * climb.fromScale;
        Locomote(worldVelocity, true, deltaTime);
        PoseTorso(run * 8f * moveWeight, 0f);
        LookAlong(transform.forward);
        SwingArms();
    }

    // The body at a point of the climb: 0 standing beside the vehicle, 1 in the seat.
    Pose ClimbPose(float c, float scale)
    {
        Transform frame = climb.frame;
        VehicleSeat target = climb.seat;
        Vector3 up = frame.up;
        Pose final = SeatPose(target, 1f);

        Vector3 stand = frame.TransformPoint(climb.stand);
        Quaternion standFacing = frame.rotation * Quaternion.Euler(0f, climb.standYaw, 0f);
        Vector3 step = target.StepPoint ? target.StepPoint.position : Vector3.Lerp(stand, final.hips, 0.5f);
        Vector3 grab = target.GrabPoint ? target.GrabPoint.position : Vector3.Lerp(stand, final.hips, 0.7f) + up * 0.5f;
        Vector3 towards = Vector3.ProjectOnPlane(step - stand, up);
        towards = towards.sqrMagnitude > 1e-4f ? towards.normalized : standFacing * Vector3.forward;
        Vector3 across = Vector3.Cross(up, towards);
        Vector3 standSide = standFacing * Vector3.right;

        Pose pose = new Pose();
        // Hips: up onto the step, over the side (above the edge held on to), down into the seat.
        Vector3 hips0 = stand + up * hipRest * scale;
        Vector3 hips1 = step + up * hipRest * 0.8f * scale - towards * 0.2f * scale;
        Vector3 hips2 = Vector3.Lerp(grab, final.hips, 0.4f);
        float overHeight = Mathf.Max(Vector3.Dot(grab - hips2, up) + 0.4f * scale, Vector3.Dot(final.hips - hips2, up) + 0.2f * scale);
        hips2 += up * overHeight;
        pose.hips = Path(c, hips0, hips1, hips2, final.hips, 0.35f, 0.68f);

        Quaternion facing = standFacing;
        pose.rotation = c < 0.3f ? facing : Quaternion.Slerp(facing, final.rotation, Smooth(Mathf.InverseLerp(0.3f, 0.92f, c)));
        pose.lean = c < 0.35f ? Mathf.Lerp(0f, 25f, Smooth(c / 0.35f))
            : c < 0.68f ? Mathf.Lerp(25f, 15f, Smooth((c - 0.35f) / 0.33f))
            : Mathf.Lerp(15f, final.lean, Smooth((c - 0.68f) / 0.32f));

        // Feet: the right foot goes up onto the step first and the left follows; both swing in
        // over the edge.
        float ankle = ankleHeight * scale;
        Vector3 leftStand = stand - standSide * footSpacing * scale + up * ankle;
        Vector3 rightStand = stand + standSide * footSpacing * scale + up * ankle;
        Vector3 leftStep = step + up * ankle - across * 0.07f * scale;
        Vector3 rightStep = step + up * ankle + across * 0.07f * scale;
        Vector3 over = grab + up * (0.14f + ankle) + towards * 0.08f * scale;
        Vector3 leftOver = over - across * 0.09f * scale;
        Vector3 rightOver = over + across * 0.09f * scale;
        pose.rightFoot = Track(c, up, 0.16f * scale, (0f, rightStand), (0.08f, rightStand), (0.33f, rightStep), (0.5f, rightStep), (0.65f, rightOver), (0.84f, final.rightFoot), (1f, final.rightFoot));
        pose.leftFoot = Track(c, up, 0.16f * scale, (0f, leftStand), (0.34f, leftStand), (0.56f, leftStep), (0.64f, leftStep), (0.78f, leftOver), (0.95f, final.leftFoot), (1f, final.leftFoot));
        pose.leftFootRotation = c < 0.82f ? pose.rotation : Quaternion.Slerp(pose.rotation, final.leftFootRotation, (c - 0.82f) / 0.18f);
        pose.rightFootRotation = c < 0.82f ? pose.rotation : Quaternion.Slerp(pose.rotation, final.rightFootRotation, (c - 0.82f) / 0.18f);

        // Hands: hanging, then on the grab point, then on the seat's holds.
        Vector3 shoulder = pose.hips + pose.rotation * new Vector3(0f, 0.5f, 0f) * scale;
        Vector3 forwards = pose.rotation * Vector3.forward;
        Vector3 right = pose.rotation * Vector3.right;
        Vector3 leftHang = shoulder - right * 0.25f * scale - up * 0.55f * scale + forwards * 0.08f * scale;
        Vector3 rightHang = shoulder + right * 0.25f * scale - up * 0.55f * scale + forwards * 0.08f * scale;
        Vector3 leftGrab = grab - across * 0.17f * scale;
        Vector3 rightGrab = grab + across * 0.17f * scale;
        pose.leftHand = Track(c, up, 0.06f * scale, (0f, leftHang), (0.12f, leftHang), (0.3f, leftGrab), (0.7f, leftGrab), (0.92f, final.leftHand), (1f, final.leftHand));
        pose.rightHand = Track(c, up, 0.06f * scale, (0f, rightHang), (0.1f, rightHang), (0.27f, rightGrab), (0.72f, rightGrab), (0.92f, final.rightHand), (1f, final.rightHand));

        Quaternion grabbing = Quaternion.LookRotation(towards, up);
        pose.leftHandRotation = HandTurn(c, pose.rotation * leftHandRest, grabbing, final.leftHandRotation);
        pose.rightHandRotation = HandTurn(c, pose.rotation * rightHandRest, grabbing, final.rightHandRotation);
        return pose;
    }

    static Quaternion HandTurn(float c, Quaternion hanging, Quaternion grabbing, Quaternion final)
    {
        if (c < 0.3f) return Quaternion.Slerp(hanging, grabbing, Smooth(Mathf.InverseLerp(0.1f, 0.3f, c)));
        if (c < 0.7f) return grabbing;
        return Quaternion.Slerp(grabbing, final, Smooth(Mathf.InverseLerp(0.7f, 0.92f, c)));
    }

    // A smooth curve through four points reached at times 0, t1, t2 and 1.
    static Vector3 Path(float c, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t1, float t2)
    {
        if (c < t1) return CatmullRom(p0, p0, p1, p2, c / t1);
        if (c < t2) return CatmullRom(p0, p1, p2, p3, (c - t1) / (t2 - t1));
        return CatmullRom(p1, p2, p3, p3, (c - t2) / (1f - t2));
    }

    static Vector3 CatmullRom(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return 0.5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * t2 + (3f * b - a - 3f * c + d) * t3);
    }

    // A point moving between keyed positions, lifted in an arc while it moves.
    static Vector3 Track(float c, Vector3 up, float arc, params (float time, Vector3 point)[] keys)
    {
        if (c <= keys[0].time) return keys[0].point;
        for (int i = 1; i < keys.Length; i++)
        {
            if (c > keys[i].time) continue;
            (float time, Vector3 point) from = keys[i - 1];
            (float time, Vector3 point) to = keys[i];
            float u = to.time > from.time ? (c - from.time) / (to.time - from.time) : 1f;
            Vector3 position = Vector3.Lerp(from.point, to.point, Smooth(u));
            if ((to.point - from.point).sqrMagnitude > 0.0025f) position += up * arc * Mathf.Sin(u * Mathf.PI);
            return position;
        }
        return keys[keys.Length - 1].point;
    }

    static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    // ---------- first person

    // With the camera in the helmet (first person, in any pose), the helmet and arms only cast shadows.
    void UpdateVisibility()
    {
        Camera view = Camera.main;
        bool firstPerson = view && (view.transform.position - head.position).sqrMagnitude < 0.35f * 0.35f;
        if (firstPerson == firstPersonView) return;
        firstPersonView = firstPerson;
        foreach (Renderer part in hiddenInFirstPerson)
        {
            if (part) part.shadowCastingMode = firstPerson ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
        }
    }
}
