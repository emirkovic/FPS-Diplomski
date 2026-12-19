using StarterAssets;
using UnityEngine;

// The player's arms in first person, holding whatever weapon ActiveWeapon has out. They live under
// ActiveWeapon on the weapon layer, so the weapon camera draws them with the gun, and they share
// the gun's recoil animation. The gun is carried on a sway pivot that adds breathing, a walking
// bob, lag behind the view, a lowered sprint pose, jump and landing kicks, a draw when a weapon is
// picked up or switched to, and a dip while the left hand throws a grenade. The hands reach for the
// gun's WeaponGrip points.
[DefaultExecutionOrder(90)] // after the camera has turned, before the body copies the hands
public class FirstPersonArms : MonoBehaviour
{
    [System.Serializable]
    public class Arm
    {
        public Transform upperArm;
        public Transform forearm;
        public Transform hand;
    }

    [SerializeField] Arm leftArm = new Arm();
    [SerializeField] Arm rightArm = new Arm();
    [Tooltip("Shoulder positions relative to the camera, in metres.")]
    [SerializeField] Vector3 leftShoulder = new Vector3(-0.2f, -0.3f, -0.08f);
    [SerializeField] Vector3 rightShoulder = new Vector3(0.2f, -0.3f, -0.08f);

    [Header("Motion")]
    [SerializeField] float bobAmount = 1f;
    [SerializeField] float swayAmount = 1f;
    [SerializeField] float drawTime = 0.45f;
    [SerializeField] float throwTime = 0.6f;
    [Tooltip("Where the gun goes while sprinting, relative to where it's held.")]
    [SerializeField] Vector3 sprintOffset = new Vector3(-0.03f, -0.07f, -0.05f);
    [SerializeField] Vector3 sprintRotation = new Vector3(24f, -32f, 16f);

    ActiveWeapon activeWeapon;
    StarterAssetsInputs input;
    FirstPersonController controller;
    CharacterController mover;
    PlayerBody body;
    GrenadeThrower grenades;
    Camera weaponCamera;
    float normalFieldOfView;
    Transform sway;
    Transform view;

    Weapon weapon;
    WeaponGrip grip;
    Vector3 pivot;
    Vector3 fallbackRight, fallbackLeft;
    Quaternion fallbackRightRotation, fallbackLeftRotation;
    Renderer[] renderers;
    bool shown = true;

    float drawTimer = 1f, throwTimer = 1f, sprintWeight, ownPhase;
    Vector3 offset, offsetSpeed, angles, anglesSpeed, lookRate;
    Quaternion lastView;
    bool hasLastView;
    float landKick, landKickSpeed, lastVertical;
    bool wasGrounded = true;

    Vector3 leftFist, rightFist;
    Quaternion leftFistRotation, rightFistRotation;
    bool handsPlaced;

    public bool HasWeapon => weapon && shown;
    // The gun in the hands, if one is out.
    public Transform WeaponModel => HasWeapon ? weapon.transform : null;

    // The fist poses the hands were given this frame, in world space.
    public bool TryGetHand(bool left, out Vector3 fist, out Quaternion rotation)
    {
        fist = left ? leftFist : rightFist;
        rotation = left ? leftFistRotation : rightFistRotation;
        return handsPlaced && isActiveAndEnabled;
    }

    public void SetScale(float scale) => transform.localScale = Vector3.one * scale;

    void Awake()
    {
        activeWeapon = GetComponentInParent<ActiveWeapon>();
        input = GetComponentInParent<StarterAssetsInputs>();
        controller = GetComponentInParent<FirstPersonController>();
        mover = GetComponentInParent<CharacterController>();
        grenades = GetComponentInParent<GrenadeThrower>();
        renderers = GetComponentsInChildren<Renderer>(true);
        if (!activeWeapon) return;

        sway = new GameObject("Weapon Sway").transform;
        sway.SetParent(activeWeapon.transform, false);
        view = activeWeapon.transform.parent ? activeWeapon.transform.parent : activeWeapon.transform;
        foreach (Camera candidate in view.GetComponentsInChildren<Camera>(true))
        {
            if ((candidate.cullingMask & (1 << gameObject.layer)) != 0) weaponCamera = candidate;
        }
        if (weaponCamera) normalFieldOfView = weaponCamera.fieldOfView;
        if (grenades) grenades.Thrown += OnGrenadeThrown;
    }

    void Start()
    {
        body = controller ? controller.GetComponentInChildren<PlayerBody>(true) : null;
    }

    void OnDestroy()
    {
        if (grenades) grenades.Thrown -= OnGrenadeThrown;
    }

    void OnGrenadeThrown() => throwTimer = 0f;

    void LateUpdate()
    {
        handsPlaced = false;
        float deltaTime = Time.deltaTime;
        if (deltaTime <= 0f || !sway) return;

        TrackWeapon();
        bool zoomed = weaponCamera && weaponCamera.fieldOfView < normalFieldOfView * 0.7f;
        SetShown(weapon && !zoomed);
        if (!weapon)
        {
            sway.localPosition = Vector3.zero;
            sway.localRotation = Quaternion.identity;
            return;
        }
        Animate(deltaTime);
        if (shown) PlaceHands();
    }

    // A weapon ActiveWeapon has just made goes onto the sway pivot.
    void TrackWeapon()
    {
        Transform holder = activeWeapon.transform;
        for (int i = 0; i < holder.childCount; i++)
        {
            Transform child = holder.GetChild(i);
            if (child == sway || child == transform) continue;
            Weapon found = child.GetComponent<Weapon>();
            if (!found) continue;
            child.SetParent(sway, false);
            weapon = found;
            grip = found.GetComponent<WeaponGrip>();
            if (!grip) GuessGrips(found);
            pivot = sway.InverseTransformPoint(grip && grip.RightHand ? grip.RightHand.position : sway.TransformPoint(fallbackRight));
            drawTimer = 0f;
            break;
        }
    }

    // For a weapon without a WeaponGrip: hands under its back and front, from its size.
    void GuessGrips(Weapon target)
    {
        Bounds bounds = new Bounds();
        bool first = true;
        foreach (Renderer part in target.GetComponentsInChildren<Renderer>())
        {
            if (part is ParticleSystemRenderer) continue;
            Bounds local = TransformBounds(part.bounds);
            if (first) bounds = local; else bounds.Encapsulate(local);
            first = false;
        }
        fallbackRight = new Vector3(bounds.center.x, bounds.min.y + bounds.size.y * 0.3f, bounds.min.z + bounds.size.z * 0.3f);
        fallbackLeft = new Vector3(bounds.center.x, bounds.min.y + bounds.size.y * 0.25f, bounds.min.z + bounds.size.z * 0.65f);
        fallbackRightRotation = WeaponGrip.HandRotation(new Vector3(0f, -1f, -0.3f), Vector3.right, false);
        fallbackLeftRotation = WeaponGrip.HandRotation(Vector3.back, new Vector3(-0.5f, -1f, 0f), true);
    }

    Bounds TransformBounds(Bounds world)
    {
        Bounds local = new Bounds(sway.InverseTransformPoint(world.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = world.center + Vector3.Scale(world.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            local.Encapsulate(sway.InverseTransformPoint(corner));
        }
        return local;
    }

    void SetShown(bool show)
    {
        if (show == shown) return;
        shown = show;
        foreach (Renderer part in renderers)
        {
            if (part) part.enabled = show;
        }
    }

    void Animate(float deltaTime)
    {
        Vector3 velocity = mover && mover.enabled ? mover.velocity : Vector3.zero;
        float speed = new Vector2(velocity.x, velocity.z).magnitude;
        bool grounded = !controller || controller.Grounded;
        float walkSpeed = controller ? controller.MoveSpeed : 4f;
        bool shooting = input && input.shoot;
        bool sprinting = input && input.sprint && grounded && speed > walkSpeed + 0.5f && !shooting;
        sprintWeight = Mathf.MoveTowards(sprintWeight, sprinting ? 1f : 0f, deltaTime * (sprinting ? 3.5f : 6f));
        float move = grounded ? Mathf.Clamp01(speed / Mathf.Max(1f, walkSpeed)) : 0f;
        ownPhase = Mathf.Repeat(ownPhase + speed * deltaTime / 3.5f, 1f);
        float a = (body ? body.StepPhase : ownPhase) * Mathf.PI * 2f;

        Vector3 position = Vector3.zero;
        Vector3 rotation = Vector3.zero;

        // Breathing.
        float breath = Mathf.Sin(Time.time * 1.7f);
        position.y += breath * 0.0025f;
        rotation.x += breath * 0.35f;

        // Walking: a figure of eight, side to side once every two steps, dipping on each step.
        float bob = move * bobAmount;
        position.x += Mathf.Cos(a) * 0.012f * bob;
        position.y -= Mathf.Abs(Mathf.Sin(a)) * 0.014f * bob;
        rotation.y += Mathf.Cos(a) * 0.8f * bob;
        rotation.z += Mathf.Cos(a) * 1.5f * bob;

        // Lagging behind the view as it turns.
        Quaternion viewRotation = view.rotation;
        if (hasLastView)
        {
            Vector3 turned = (Quaternion.Inverse(lastView) * viewRotation).eulerAngles;
            Vector3 rate = new Vector3(Signed(turned.x), Signed(turned.y), 0f) / deltaTime;
            lookRate = Vector3.Lerp(lookRate, rate, 1f - Mathf.Exp(-12f * deltaTime));
        }
        lastView = viewRotation;
        hasLastView = true;
        rotation.x += Mathf.Clamp(-lookRate.x * 0.012f, -4f, 4f) * swayAmount;
        rotation.y += Mathf.Clamp(-lookRate.y * 0.012f, -5f, 5f) * swayAmount;
        rotation.z += Mathf.Clamp(lookRate.y * 0.008f, -4f, 4f) * swayAmount;

        // Jumping and landing.
        if (grounded && !wasGrounded && lastVertical < -2f) landKickSpeed -= Mathf.Min(-lastVertical * 0.012f, 0.15f);
        wasGrounded = grounded;
        lastVertical = velocity.y;
        landKickSpeed += (-landKick * 200f - landKickSpeed * 22f) * deltaTime;
        landKick += landKickSpeed * deltaTime;
        float air = grounded ? 0f : Mathf.Clamp(-velocity.y * 0.004f, -0.025f, 0.025f);
        position.y += air + landKick;
        rotation.x -= (air + landKick) * 150f;

        // Sprinting: the gun comes down and across.
        float sprint = Smooth(sprintWeight);
        position += sprintOffset * sprint;
        rotation += sprintRotation * sprint;
        position.x += Mathf.Cos(a) * 0.02f * sprint * move;
        position.y -= Mathf.Abs(Mathf.Sin(a)) * 0.02f * sprint * move;

        // Throwing a grenade: the gun dips to the right.
        if (throwTimer < 1f) throwTimer = Mathf.Min(1f, throwTimer + deltaTime / throwTime);
        float dip = throwTimer < 1f ? Mathf.Sin(throwTimer * Mathf.PI) : 0f;
        position += new Vector3(0.025f, -0.045f, -0.02f) * dip;
        rotation += new Vector3(10f, 0f, -14f) * dip;

        offset = Vector3.SmoothDamp(offset, position, ref offsetSpeed, 0.06f, Mathf.Infinity, deltaTime);
        angles = Vector3.SmoothDamp(angles, rotation, ref anglesSpeed, 0.06f, Mathf.Infinity, deltaTime);

        // Drawing: the new weapon comes up from below.
        if (drawTimer < 1f) drawTimer = Mathf.Min(1f, drawTimer + deltaTime / drawTime);
        float lowered = Mathf.Pow(1f - drawTimer, 3f);
        Vector3 drawOffset = new Vector3(0f, -0.2f, -0.05f) * lowered;
        Vector3 drawAngles = new Vector3(55f, -10f, 10f) * lowered;

        // Turn about the hand on the grip rather than the gun's origin.
        Quaternion turn = Quaternion.Euler(angles + drawAngles);
        sway.localRotation = turn;
        sway.localPosition = pivot - turn * pivot + offset + drawOffset;
    }

    void PlaceHands()
    {
        Transform frame = activeWeapon.transform;
        if (grip && grip.RightHand)
        {
            rightFist = grip.RightHand.position;
            rightFistRotation = grip.RightHand.rotation;
        }
        else
        {
            rightFist = sway.TransformPoint(fallbackRight);
            rightFistRotation = sway.rotation * fallbackRightRotation;
        }

        if (grip && grip.LeftHand)
        {
            leftFist = grip.LeftHand.position;
            leftFistRotation = grip.LeftHand.rotation;
        }
        else if (grip)
        {
            // No place for the left hand on this weapon: it rests low by the side.
            leftFist = frame.TransformPoint(new Vector3(-0.22f, -0.42f, 0.12f));
            leftFistRotation = frame.rotation * Quaternion.LookRotation(Vector3.forward, Vector3.left);
        }
        else
        {
            leftFist = sway.TransformPoint(fallbackLeft);
            leftFistRotation = sway.rotation * fallbackLeftRotation;
        }

        if (throwTimer < 1f) ThrowingHand(frame);

        Reach(rightArm, rightShoulder, rightFist, rightFistRotation, false);
        Reach(leftArm, leftShoulder, leftFist, leftFistRotation, true);
        handsPlaced = true;
    }

    // The left hand lets go, flings the grenade forwards and comes back to the gun.
    void ThrowingHand(Transform frame)
    {
        Vector3 released = frame.TransformPoint(new Vector3(-0.1f, -0.05f, 0.55f));
        Vector3 following = frame.TransformPoint(new Vector3(-0.16f, -0.2f, 0.42f));
        Quaternion open = frame.rotation * Quaternion.Euler(-20f, 10f, 0f);
        float t = throwTimer;
        if (t < 0.15f)
        {
            float u = Smooth(t / 0.15f);
            leftFist = Vector3.Lerp(leftFist, released, u);
            leftFistRotation = Quaternion.Slerp(leftFistRotation, open, u);
        }
        else if (t < 0.45f)
        {
            float u = Smooth((t - 0.15f) / 0.3f);
            leftFist = Vector3.Lerp(released, following, u);
            leftFistRotation = open;
        }
        else
        {
            float u = Smooth((t - 0.45f) / 0.55f);
            leftFist = Vector3.Lerp(following, leftFist, u);
            leftFistRotation = Quaternion.Slerp(open, leftFistRotation, u);
        }
    }

    void Reach(Arm arm, Vector3 shoulderLocal, Vector3 fist, Quaternion rotation, bool left)
    {
        if (!arm.upperArm || !arm.forearm || !arm.hand) return;
        // Shoulders stay with the camera; recoil only moves the hands with the gun.
        Transform frame = view;
        float scale = transform.lossyScale.x;
        Vector3 wrist = fist - rotation * WeaponGrip.FistCenter * scale;
        Vector3 shoulder = frame.TransformPoint(shoulderLocal);

        // Keep the arm a little bent: if the hand is far out, the shoulder comes forwards (it is
        // off screen) rather than the arm stretching.
        float length = (arm.forearm.localPosition.magnitude + arm.hand.localPosition.magnitude) * scale * 0.96f;
        Vector3 reach = wrist - shoulder;
        if (reach.magnitude > length) shoulder = wrist - reach.normalized * length;

        arm.upperArm.position = shoulder;
        Vector3 elbow = frame.TransformDirection(new Vector3(left ? -0.7f : 0.7f, -0.7f, -0.15f));
        LimbIK.Solve(arm.upperArm, arm.forearm, arm.hand, wrist, elbow, false);
        arm.hand.rotation = rotation;
    }

    static float Signed(float angle) => angle > 180f ? angle - 360f : angle;

    static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }
}
