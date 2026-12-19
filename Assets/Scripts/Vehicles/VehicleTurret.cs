using UnityEngine;

// A gun the gunner aims with the camera: the yaw pivot turns about the vehicle's up axis, the
// pitch pivot tilts the gun.
public class VehicleTurret : MonoBehaviour
{
    [SerializeField] Transform yawPivot;
    [SerializeField] Transform pitchPivot;
    [Tooltip("Degrees per second.")]
    [SerializeField] float yawSpeed = 220f;
    [Tooltip("Degrees per second.")]
    [SerializeField] float pitchSpeed = 160f;
    [Tooltip("Degrees above level the gun can point.")]
    [SerializeField] float maximumElevation = 40f;
    [Tooltip("Degrees below level the gun can point.")]
    [SerializeField] float maximumDepression = 18f;
    [SerializeField] VehicleGun gun;

    Vehicle vehicle;
    bool manned;
    bool fireHeld;
    Vector3 aimPoint;
    float yaw;
    float pitch;

    public VehicleGun Gun => gun;

    void Awake()
    {
        vehicle = GetComponentInParent<Vehicle>();
    }

    public void SetControls(bool manned, bool fire, Vector3 aimPoint)
    {
        this.manned = manned;
        fireHeld = fire;
        this.aimPoint = aimPoint;
    }

    void Update()
    {
        if (manned && yawPivot && pitchPivot)
        {
            float deltaTime = Time.deltaTime;
            Transform mount = yawPivot.parent ? yawPivot.parent : transform;

            Vector3 local = mount.InverseTransformPoint(aimPoint) - yawPivot.localPosition;
            float targetYaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            yaw = Mathf.MoveTowardsAngle(yaw, targetYaw, yawSpeed * deltaTime);
            yawPivot.localRotation = Quaternion.Euler(0f, yaw, 0f);

            Vector3 fromPivot = yawPivot.InverseTransformPoint(aimPoint) - pitchPivot.localPosition;
            float targetPitch = -Mathf.Atan2(fromPivot.y, new Vector2(fromPivot.x, fromPivot.z).magnitude) * Mathf.Rad2Deg;
            targetPitch = Mathf.Clamp(targetPitch, -maximumElevation, maximumDepression);
            pitch = Mathf.MoveTowards(pitch, targetPitch, pitchSpeed * deltaTime);
            pitchPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        if (gun) gun.Tick(manned && fireHeld, aimPoint, vehicle);
    }
}
