using System.Collections.Generic;
using StarterAssets;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

// Lets the player get into a vehicle seat (E), drive, fly or man its gun from a third-person
// camera, and get out again (E). The camera follows the mouse and the driven vehicle heads
// where the camera looks. With a PlayerBody, getting in and out are animated: the body climbs
// in while the camera pulls out, and climbs out while it comes back. Seated, the vehicle takes
// the hits meant for the player, and if it is destroyed the player dies with it. The first
// vehicle in a scene adds this to the player by itself.
[DefaultExecutionOrder(-50)] // before the CinemachineBrain moves the main camera
[DisallowMultipleComponent]
public class PlayerVehicleController : MonoBehaviour
{
    [SerializeField] Key useKey = Key.E;
    [Tooltip("Above the player's camera (10), below the death camera (20).")]
    [SerializeField] int cameraPriority = 15;
    [Tooltip("Degrees per second A/D turn the view (and so the vehicle) while driving.")]
    [SerializeField] float keyboardTurnSpeed = 110f;
    [SerializeField] float maximumLookUp = 70f;
    [SerializeField] float maximumLookDown = 65f;
    [SerializeField] float cameraCollisionRadius = 0.35f;
    [SerializeField] LayerMask cameraCollisionLayers = ~0;
    [Tooltip("How far a vehicle may be flipped back over from.")]
    [SerializeField] float flipReach = 4.5f;
    [Tooltip("Seconds the camera takes to pull out to the vehicle camera, and to come back.")]
    [SerializeField] float cameraBlendIn = 1.1f;
    [SerializeField] float cameraBlendOut = 0.8f;

    const string VehicleCameraName = "Vehicle Camera";

    enum Phase { OnFoot, GettingIn, Seated, GettingOut }

    static readonly RaycastHit[] hits = new RaycastHit[32];

    FirstPersonController firstPersonController;
    CharacterController characterController;
    StarterAssetsInputs input;
    PlayerInput playerInput;
    ActiveWeapon activeWeapon;
    PlayerHealth health;
    readonly List<Collider> bodyColliders = new List<Collider>();
    readonly List<Renderer> bodyRenderers = new List<Renderer>();

    CinemachineCamera vehicleCamera;
    VehicleHud hud;
    PlayerBody body;
    VehicleSeat seat;
    Phase phase;
    float phaseEnd;
    VehicleSeat leftSeat;
    Vehicle leftVehicle;
    float yaw;
    float pitch;
    float cameraDistance;
    Vector3 aimPoint;

    // True from pressing E to get in until getting out begins.
    public bool IsInVehicle => seat != null;
    // Climbing in or out: the player has no control until it's done.
    public bool IsBoarding => phase == Phase.GettingIn || phase == Phase.GettingOut;
    // In the seat (not climbing): the vehicle shields the player and takes the damage.
    public bool IsSeated => phase == Phase.Seated && seat != null;
    public VehicleSeat Seat => seat;
    public Vehicle CurrentVehicle => seat ? seat.Vehicle : null;
    public Vector3 AimPoint => aimPoint;
    public VehicleSeat SeatInReach { get; private set; }
    public Vehicle FlipInReach { get; private set; }
    public CinemachineCamera VehicleCamera => vehicleCamera;

    public static PlayerVehicleController EnsureOnPlayer()
    {
        FirstPersonController player = FindAnyObjectByType<FirstPersonController>();
        if (!player) return null;
        PlayerVehicleController controller = player.GetComponent<PlayerVehicleController>();
        return controller ? controller : player.gameObject.AddComponent<PlayerVehicleController>();
    }

    void Awake()
    {
        firstPersonController = GetComponent<FirstPersonController>();
        characterController = GetComponent<CharacterController>();
        input = GetComponent<StarterAssetsInputs>();
        playerInput = GetComponent<PlayerInput>();
        activeWeapon = GetComponentInChildren<ActiveWeapon>(true);
        body = GetComponentInChildren<PlayerBody>(true);
        health = GetComponent<PlayerHealth>();

        // A placeholder body (a capsule) is hidden and out of the way while seated. The character
        // controller stays on so enemies can still hit the player. A PlayerBody looks after itself.
        foreach (Collider part in GetComponentsInChildren<Collider>(true))
        {
            if (part != characterController && !part.isTrigger && !IsWeaponPart(part.transform)) bodyColliders.Add(part);
        }
        foreach (Renderer part in GetComponentsInChildren<Renderer>(true))
        {
            if (part.enabled && !IsWeaponPart(part.transform) && !part.GetComponentInParent<PlayerBody>(true)) bodyRenderers.Add(part);
        }
    }

    bool IsWeaponPart(Transform part) => activeWeapon && part.IsChildOf(activeWeapon.transform);

    void Start()
    {
        hud = VehicleHud.Create();
        AddCameraBlends();
    }

    // Blend times to and from the vehicle camera, on top of any the scene already has.
    void AddCameraBlends()
    {
        CinemachineBrain brain = Camera.main ? Camera.main.GetComponent<CinemachineBrain>() : null;
        if (!brain) brain = FindAnyObjectByType<CinemachineBrain>();
        if (!brain) return;
        List<CinemachineBlenderSettings.CustomBlend> blends = new List<CinemachineBlenderSettings.CustomBlend>();
        if (brain.CustomBlends && brain.CustomBlends.CustomBlends != null)
        {
            foreach (CinemachineBlenderSettings.CustomBlend blend in brain.CustomBlends.CustomBlends)
            {
                if (blend.From != VehicleCameraName && blend.To != VehicleCameraName) blends.Add(blend);
            }
        }
        const string any = "**ANY CAMERA**"; // Cinemachine's name for any camera in a custom blend
        blends.Add(new CinemachineBlenderSettings.CustomBlend
        {
            From = any,
            To = VehicleCameraName,
            Blend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, cameraBlendIn),
        });
        blends.Add(new CinemachineBlenderSettings.CustomBlend
        {
            From = VehicleCameraName,
            To = any,
            Blend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, cameraBlendOut),
        });
        CinemachineBlenderSettings settings = ScriptableObject.CreateInstance<CinemachineBlenderSettings>();
        settings.name = "Blends With Vehicle Camera";
        settings.CustomBlends = blends.ToArray();
        brain.CustomBlends = settings;
    }

    void OnDestroy()
    {
        if (seat)
        {
            if (seat.Turret) seat.Turret.SetControls(false, false, aimPoint);
            seat.SetOccupant(null);
            seat = null;
        }
        // Left where it is for a moment: when the player dies in a vehicle, the view blends from it
        // to the death camera.
        if (vehicleCamera) Destroy(vehicleCamera.gameObject, 3f);
        if (hud) Destroy(hud.gameObject);
    }

    // The vehicle blew up with the player inside.
    public void KilledInVehicle(Vehicle vehicle, Vector3 blastCenter)
    {
        if (health && !health.IsDead)
        {
            health.Kill(blastCenter, true);
            return;
        }
        if (seat && seat.Vehicle == vehicle) LeaveVanishedVehicle();
    }

    // Dead (until the player object goes at the end of the frame): nothing more to do.
    bool Dead => health && health.IsDead;

    void Update()
    {
        if (Dead) return;
        if (phase == Phase.GettingIn && (Time.time >= phaseEnd || !seat || !seat.Vehicle)) FinishGettingIn();
        if (phase == Phase.GettingOut)
        {
            if (Time.time >= phaseEnd) FinishGettingOut();
            else
            {
                if (hud) hud.Show(null, null);
                return;
            }
        }

        bool controlsEnabled = input && input.enabled;
        bool use = controlsEnabled && UsePressed();

        if (IsInVehicle)
        {
            if (!seat.Vehicle || seat.Vehicle.IsDestroyed)
            {
                LeaveVanishedVehicle();
                return;
            }
            if (use && phase == Phase.Seated) Exit();
            return;
        }

        if (hud) hud.ShowHealth(null);
        FindInReach();
        if (use)
        {
            if (SeatInReach) Enter(SeatInReach);
            else if (FlipInReach) FlipInReach.Flip();
        }
        if (!hud) return;
        if (!controlsEnabled) hud.Show(null, null);
        else if (SeatInReach) hud.Show($"Press {useKey} to {SeatInReach.EnterVerb} the {SeatInReach.Vehicle.DisplayName}", null);
        else if (FlipInReach) hud.Show($"Press {useKey} to flip the {FlipInReach.DisplayName}", null);
        else hud.Show(null, null);
    }

    void LateUpdate()
    {
        if (!IsInVehicle || Dead) return;
        Vehicle vehicle = seat.Vehicle;
        bool controlsEnabled = input && input.enabled;

        if (!vehicle) return;
        bool seated = phase == Phase.Seated;

        if (controlsEnabled) Look();
        // Until the body has climbed in, the player stays where it was (and so does the first-person
        // camera the view is blending away from).
        if (seated) FollowSeat();
        PlaceCamera();
        UpdateAimPoint();
        SendControls(vehicle, controlsEnabled && seated);

        if (hud)
        {
            hud.Show(null, controlsEnabled && seated ? ControlsHint(vehicle) : null);
            hud.ShowHealth(controlsEnabled ? vehicle : null);
        }
    }

    // ---------- getting in and out

    void FindInReach()
    {
        SeatInReach = null;
        FlipInReach = null;
        float nearestSeat = float.MaxValue;
        float nearestFlip = flipReach * flipReach;
        Vector3 position = transform.position;

        foreach (Vehicle vehicle in Vehicle.All)
        {
            if (vehicle.IsDestroyed) continue;
            if (vehicle.CanBeFlipped)
            {
                float distance = (vehicle.Body.worldCenterOfMass - position).sqrMagnitude;
                if (distance < nearestFlip) { nearestFlip = distance; FlipInReach = vehicle; }
                continue;
            }
            if (vehicle.IsFlipped) continue;

            foreach (VehicleSeat candidate in vehicle.Seats)
            {
                if (!candidate.IsFree || !candidate.InReach(position)) continue;
                float distance = (candidate.EntryPoint - position).sqrMagnitude;
                if (distance < nearestSeat) { nearestSeat = distance; SeatInReach = candidate; }
            }
        }
        if (SeatInReach) FlipInReach = null;
    }

    public bool TryEnterNearest()
    {
        FindInReach();
        if (!SeatInReach) return false;
        Enter(SeatInReach);
        return true;
    }

    public void Enter(VehicleSeat newSeat)
    {
        if (IsInVehicle || IsBoarding || !newSeat || !newSeat.IsFree) return;
        if (!newSeat.Vehicle || newSeat.Vehicle.IsDestroyed) return;
        seat = newSeat;
        seat.SetOccupant(this);
        Vehicle vehicle = seat.Vehicle;

        if (firstPersonController) firstPersonController.enabled = false;
        if (activeWeapon) activeWeapon.gameObject.SetActive(false);
        SetBodyActive(false);
        if (input)
        {
            input.jump = false;
            input.sprint = false;
        }

        // Start the camera looking where the player looked.
        Camera view = Camera.main;
        Vector3 look = view ? view.transform.forward : transform.forward;
        yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
        pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(look.y, -1f, 1f)) * Mathf.Rad2Deg, -maximumLookUp, maximumLookDown);
        cameraDistance = seat.CameraDistance;
        vehicle.IgnoreCollisions(new Collider[] { characterController }, true);

        EnsureCamera();
        if (view) vehicleCamera.Lens = LensSettings.FromCamera(view);
        vehicleCamera.Priority = cameraPriority;
        vehicleCamera.gameObject.SetActive(true);
        PlaceCamera();
        UpdateAimPoint();
        if (hud) hud.Show(null, null);

        float climb = body ? body.GetIn(seat) : 0f;
        seat.SetHatchOpen(true);
        if (climb > 0f)
        {
            phase = Phase.GettingIn;
            phaseEnd = Time.time + climb;
        }
        else FinishGettingIn();
    }

    void FinishGettingIn()
    {
        phase = seat ? Phase.Seated : Phase.OnFoot;
        if (!seat) return;
        Teleport(seat.transform.position, FlatRotation(seat.transform.forward));
        seat.SetHatchOpen(false);
        seat.SetOccupant(this); // tells the vehicle its driver is now at the controls
    }

    public void Exit()
    {
        if (!IsInVehicle || IsBoarding) return;
        VehicleSeat oldSeat = seat;
        Vehicle vehicle = oldSeat.Vehicle;
        Vector3 exitPosition = FindExitPosition(oldSeat);

        if (oldSeat.Turret) oldSeat.Turret.SetControls(false, false, aimPoint);
        seat = null;
        oldSeat.SetOccupant(null);

        // The player is put where it will stand, so the camera blends back to it there while the
        // body climbs out.
        Teleport(exitPosition, Quaternion.Euler(0f, yaw, 0f));
        if (vehicleCamera) vehicleCamera.gameObject.SetActive(false);
        if (hud) hud.Show(null, null);

        leftSeat = oldSeat;
        leftVehicle = vehicle;
        float climb = body ? body.GetOut(oldSeat, exitPosition, yaw) : 0f;
        oldSeat.SetHatchOpen(true);
        if (climb > 0f)
        {
            phase = Phase.GettingOut;
            phaseEnd = Time.time + climb;
        }
        else FinishGettingOut();
    }

    void FinishGettingOut()
    {
        phase = Phase.OnFoot;
        if (leftVehicle) leftVehicle.IgnoreCollisions(new Collider[] { characterController }, false);
        if (leftSeat) leftSeat.SetHatchOpen(false);
        leftSeat = null;
        leftVehicle = null;

        SetBodyActive(true);
        if (activeWeapon) activeWeapon.gameObject.SetActive(true);
        if (firstPersonController) firstPersonController.enabled = true;
        if (input)
        {
            input.jump = false;
            input.shoot = false;
        }
    }

    // The vehicle vanished (or was wrecked) under a player who lives on.
    void LeaveVanishedVehicle()
    {
        if (seat && seat.Vehicle) seat.Vehicle.IgnoreCollisions(new Collider[] { characterController }, false);
        if (seat) seat.SetOccupant(null);
        seat = null;
        phase = Phase.OnFoot;
        if (hud) hud.ShowHealth(null);
        if (body) body.StandUp();
        if (vehicleCamera) vehicleCamera.gameObject.SetActive(false);
        SetBodyActive(true);
        if (activeWeapon) activeWeapon.gameObject.SetActive(true);
        if (firstPersonController) firstPersonController.enabled = true;
    }

    void SetBodyActive(bool active)
    {
        foreach (Renderer part in bodyRenderers) if (part) part.enabled = active;
        foreach (Collider part in bodyColliders) if (part) part.enabled = active;
    }

    void Teleport(Vector3 position, Quaternion rotation)
    {
        // A character controller has to be off to be moved by hand.
        bool wasEnabled = characterController && characterController.enabled;
        if (wasEnabled) characterController.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        if (wasEnabled) characterController.enabled = true;
    }

    // The player isn't parented to the vehicle (its colliders would join the vehicle's
    // rigidbody); it is moved onto the seat every frame instead.
    void FollowSeat()
    {
        transform.SetPositionAndRotation(seat.transform.position, FlatRotation(seat.transform.forward));
    }

    static Quaternion FlatRotation(Vector3 forward)
    {
        forward.y = 0f;
        return forward.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(forward) : Quaternion.identity;
    }

    Vector3 FindExitPosition(VehicleSeat from)
    {
        Vehicle vehicle = from.Vehicle;
        Transform frame = vehicle.transform;
        Vector3 exit = from.EntryPoint;
        Vector3 local = frame.InverseTransformPoint(exit);
        Vector3[] candidates =
        {
            exit,
            frame.TransformPoint(new Vector3(-local.x, local.y, local.z)),
            frame.position - frame.forward * 4.5f,
            frame.position + frame.forward * 4.5f,
            frame.position + Vector3.up * 3.5f,
        };

        foreach (Vector3 candidate in candidates)
        {
            Vector3 position = candidate;
            if (FindGround(candidate + Vector3.up * 1.5f, 4f, vehicle, out Vector3 ground)) position = ground + Vector3.up * 0.05f;
            if (StandingRoom(position)) return position;
        }
        return candidates[candidates.Length - 1];
    }

    bool FindGround(Vector3 from, float length, Vehicle ignore, out Vector3 ground)
    {
        ground = from;
        int count = Physics.RaycastNonAlloc(from, Vector3.down, hits, length, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            if (hits[i].distance >= best || IsMine(hits[i].collider)) continue;
            best = hits[i].distance;
            ground = hits[i].point;
        }
        return best < float.MaxValue;
    }

    bool StandingRoom(Vector3 feet)
    {
        float radius = characterController.radius;
        float bottom = characterController.center.y - characterController.height * 0.5f + radius + 0.05f;
        float top = characterController.center.y + characterController.height * 0.5f - radius;
        int count = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * bottom, feet + Vector3.up * top, radius, overlaps, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (!IsMine(overlaps[i])) return false;
        }
        return true;
    }

    static readonly Collider[] overlaps = new Collider[32];

    bool IsMine(Collider other) => other && other.transform.IsChildOf(transform);

    // ---------- in the seat

    bool UsePressed()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard[useKey].wasPressedThisFrame) return true;
        Gamepad gamepad = Gamepad.current;
        return gamepad != null && gamepad.buttonWest.wasPressedThisFrame;
    }

    static bool BrakeHeld()
    {
        // Jump latches in StarterAssetsInputs, so read the button itself.
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.spaceKey.isPressed) return true;
        Gamepad gamepad = Gamepad.current;
        return gamepad != null && gamepad.buttonSouth.isPressed;
    }

    void Look()
    {
        bool mouse = !playerInput || playerInput.currentControlScheme == "KeyboardMouse";
        float multiplier = mouse ? 1f : Time.deltaTime;
        float sensitivity = firstPersonController ? firstPersonController.RotationSpeed : 1f;
        yaw += input.look.x * sensitivity * multiplier;
        pitch += input.look.y * sensitivity * multiplier;
        if (seat.Role == VehicleSeatRole.Driver) yaw += input.move.x * keyboardTurnSpeed * Time.deltaTime;
        yaw = Mathf.Repeat(yaw, 360f);
        pitch = Mathf.Clamp(pitch, -maximumLookUp, maximumLookDown);
    }

    public void SetView(float newYaw, float newPitch)
    {
        yaw = Mathf.Repeat(newYaw, 360f);
        pitch = Mathf.Clamp(newPitch, -maximumLookUp, maximumLookDown);
    }

    Quaternion ViewRotation => Quaternion.Euler(pitch, yaw, 0f);
    public Vector3 ViewDirection => ViewRotation * Vector3.forward;

    Vector3 CameraPivot => seat.Vehicle.transform.position + Vector3.up * seat.CameraPivotHeight;

    void PlaceCamera()
    {
        if (!vehicleCamera) return;
        Vehicle vehicle = seat.Vehicle;
        Quaternion rotation = ViewRotation;
        Vector3 back = rotation * Vector3.back;
        Vector3 pivot = CameraPivot;
        float wanted = seat.CameraDistance;

        // Keep the camera out of walls and ceilings.
        float room = wanted;
        int count = Physics.SphereCastNonAlloc(pivot, cameraCollisionRadius, back, hits, wanted, cameraCollisionLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (vehicle.Owns(hits[i].collider) || IsMine(hits[i].collider)) continue;
            if (hits[i].distance <= 0f) continue;
            room = Mathf.Min(room, hits[i].distance - 0.1f);
        }
        room = Mathf.Max(0.6f, room);
        cameraDistance = room < cameraDistance ? room : Mathf.MoveTowards(cameraDistance, room, 6f * Time.deltaTime);

        vehicleCamera.transform.SetPositionAndRotation(pivot + back * cameraDistance, rotation);
    }

    void UpdateAimPoint()
    {
        if (!vehicleCamera) return;
        Vehicle vehicle = seat.Vehicle;
        Vector3 direction = ViewDirection;
        // Start level with the vehicle so nothing between it and the camera catches the aim.
        Vector3 origin = vehicleCamera.transform.position + direction * cameraDistance;
        const float range = 500f;
        aimPoint = origin + direction * range;
        int count = Physics.RaycastNonAlloc(origin, direction, hits, range, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            if (hits[i].distance >= best || vehicle.Owns(hits[i].collider) || IsMine(hits[i].collider)) continue;
            best = hits[i].distance;
            aimPoint = hits[i].point;
        }
    }

    void SendControls(Vehicle vehicle, bool controlsEnabled)
    {
        switch (seat.Role)
        {
            case VehicleSeatRole.Driver:
                if (controlsEnabled)
                {
                    vehicle.SetDriverControls(input.move.y, input.move.x, ViewDirection, BrakeHeld());
                    vehicle.SetFireControls(input.shoot, input.zoom, aimPoint);
                }
                else
                {
                    vehicle.SetDriverControls(0f, 0f, ViewDirection, true);
                    vehicle.SetFireControls(false, false, aimPoint);
                }
                break;
            case VehicleSeatRole.Gunner:
                if (seat.Turret) seat.Turret.SetControls(true, controlsEnabled && input.shoot, aimPoint);
                break;
        }
    }

    string ControlsHint(Vehicle vehicle)
    {
        switch (seat.Role)
        {
            case VehicleSeatRole.Driver: return vehicle.ControlsHint;
            case VehicleSeatRole.Gunner: return "Mouse: aim   LMB: fire   E: get out";
            default: return "Mouse: look around   E: get out";
        }
    }

    void EnsureCamera()
    {
        if (vehicleCamera) return;
        GameObject cameraObject = new GameObject("Vehicle Camera");
        cameraObject.SetActive(false);
        vehicleCamera = cameraObject.AddComponent<CinemachineCamera>();
        vehicleCamera.Priority = cameraPriority;
    }
}
