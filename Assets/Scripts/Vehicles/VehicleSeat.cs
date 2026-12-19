using UnityEngine;

public enum VehicleSeatRole
{
    Driver,
    Gunner,
    Passenger,
}

public enum SeatPosture
{
    Sitting,
    Standing,
}

// A place on a vehicle the player can sit in. The exit point is both where the player has to stand
// to get in and where they are put when they get out. The rest describes how the player's body
// sits here and how it climbs in.
public class VehicleSeat : MonoBehaviour
{
    [SerializeField] VehicleSeatRole role = VehicleSeatRole.Driver;
    [Tooltip("Shown in the prompt: \"Press E to <verb> the <vehicle>\".")]
    [SerializeField] string enterVerb = "drive";
    [SerializeField] Transform exitPoint;
    [Tooltip("How close to the exit point the player has to be to get in.")]
    [SerializeField] float enterRadius = 2.2f;
    [Tooltip("The gun this seat controls (gunner seats only).")]
    [SerializeField] VehicleTurret turret;

    [Header("Third-person camera")]
    [Tooltip("Height above the vehicle the camera orbits around.")]
    [SerializeField] float cameraPivotHeight = 2.4f;
    [SerializeField] float cameraDistance = 8f;

    [Header("Rider's body")]
    [SerializeField] SeatPosture posture = SeatPosture.Sitting;
    [Tooltip("Sitting: the top of the seat cushion. Standing: the floor between the feet. Facing forwards. Empty: this transform.")]
    [SerializeField] Transform bodyAnchor;
    [Tooltip("Where the hands hold on: the centre of the fist, fingers forwards, back of the hand up (see WeaponGrip). Empty: on the knees.")]
    [SerializeField] Transform leftHand;
    [SerializeField] Transform rightHand;
    [Tooltip("Where the feet rest: under the ankle, toes forwards. Empty: in front of the seat.")]
    [SerializeField] Transform leftFoot;
    [SerializeField] Transform rightFoot;
    [Tooltip("Degrees the rider's back leans back (negative: forwards).")]
    [SerializeField] float recline = 5f;

    [Header("Getting in")]
    [Tooltip("Where the rider stands before climbing in. Its height comes from the ground.")]
    [SerializeField] Transform standPoint;
    [Tooltip("What the leading foot steps on.")]
    [SerializeField] Transform stepPoint;
    [Tooltip("What the hands hold while climbing.")]
    [SerializeField] Transform grabPoint;
    [SerializeField] float climbInTime = 0.95f;
    [SerializeField] float climbOutTime = 0.8f;
    [Tooltip("A canopy or door that swings open while the rider climbs in or out.")]
    [SerializeField] Transform hatch;
    [Tooltip("The hatch's local rotation when open, added to its closed rotation.")]
    [SerializeField] Vector3 hatchOpenRotation = new Vector3(-50f, 0f, 0f);
    [SerializeField] float hatchTime = 0.4f;

    Vehicle vehicle;
    Quaternion hatchClosed;
    float hatchOpen;
    bool hatchWanted;

    public VehicleSeatRole Role => role;
    public string EnterVerb => enterVerb;
    public VehicleTurret Turret => turret;
    public float CameraPivotHeight => cameraPivotHeight;
    public float CameraDistance => cameraDistance;
    public PlayerVehicleController Occupant { get; private set; }
    public bool IsFree => Occupant == null;
    // Taken and with its rider in place, not still climbing in.
    public bool IsManned => Occupant != null && !Occupant.IsBoarding;
    public Vehicle Vehicle => vehicle ? vehicle : vehicle = GetComponentInParent<Vehicle>();
    public Vector3 EntryPoint => exitPoint ? exitPoint.position : transform.position;
    public Transform ExitPoint => exitPoint;

    public SeatPosture Posture => posture;
    public Transform BodyAnchor => bodyAnchor ? bodyAnchor : transform;
    public Transform LeftHand => leftHand;
    public Transform RightHand => rightHand;
    public Transform LeftFoot => leftFoot;
    public Transform RightFoot => rightFoot;
    public float Recline => recline;
    public Transform StandPoint => standPoint;
    public Transform StepPoint => stepPoint;
    public Transform GrabPoint => grabPoint;
    public float ClimbInTime => climbInTime;
    public float ClimbOutTime => climbOutTime;

    void Awake()
    {
        vehicle = GetComponentInParent<Vehicle>();
        if (hatch) hatchClosed = hatch.localRotation;
    }

    public bool InReach(Vector3 position)
    {
        return (position - EntryPoint).sqrMagnitude <= enterRadius * enterRadius;
    }

    internal void SetOccupant(PlayerVehicleController occupant)
    {
        Occupant = occupant;
        if (Vehicle) Vehicle.OnSeatChanged(this);
    }

    // Opens or closes the hatch, if the seat has one.
    public void SetHatchOpen(bool open) => hatchWanted = open;

    void Update()
    {
        if (!hatch) return;
        float target = hatchWanted ? 1f : 0f;
        if (Mathf.Approximately(hatchOpen, target)) return;
        hatchOpen = Mathf.MoveTowards(hatchOpen, target, Time.deltaTime / Mathf.Max(0.01f, hatchTime));
        float eased = hatchOpen * hatchOpen * (3f - 2f * hatchOpen);
        hatch.localRotation = hatchClosed * Quaternion.Euler(hatchOpenRotation * eased);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, 0.25f);
        if (exitPoint)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(exitPoint.position, enterRadius);
            Gizmos.DrawLine(transform.position, exitPoint.position);
        }
        Gizmos.color = Color.green;
        foreach (Transform point in new[] { standPoint, stepPoint, grabPoint, leftHand, rightHand, leftFoot, rightFoot })
        {
            if (point) Gizmos.DrawWireSphere(point.position, 0.06f);
        }
    }
}
