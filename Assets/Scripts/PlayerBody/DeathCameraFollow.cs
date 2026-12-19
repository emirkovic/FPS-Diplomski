using UnityEngine;

// Turns the death camera onto the player's body as it falls: it pulls back from where the player
// was looking to a spot behind and above the body, a little to the side it falls to, keeps it in
// view, and slowly circles it. Added by PlayerHealth when the player dies.
[DefaultExecutionOrder(-40)] // before the CinemachineBrain places the main camera
public class DeathCameraFollow : MonoBehaviour
{
    [SerializeField] float startDistance = 2.6f;
    [SerializeField] float endDistance = 4.2f;
    [SerializeField] float height = 1.7f;
    [Tooltip("Degrees per second it circles the body.")]
    [SerializeField] float orbitSpeed = 7f;
    [SerializeField] float wallMargin = 0.3f;

    static readonly RaycastHit[] hits = new RaycastHit[16];

    Transform target;
    Vector3 focus;
    float yaw;
    float startTime;
    int mask;

    public static DeathCameraFollow Follow(Component deathCamera, Transform target, Vector3 lookingAlong)
    {
        DeathCameraFollow follow = deathCamera.GetComponent<DeathCameraFollow>();
        if (!follow) follow = deathCamera.gameObject.AddComponent<DeathCameraFollow>();
        follow.Begin(target, lookingAlong);
        return follow;
    }

    void Begin(Transform body, Vector3 lookingAlong)
    {
        target = body;
        focus = body.position;
        startTime = Time.time;
        lookingAlong.y = 0f;
        if (lookingAlong.sqrMagnitude < 1e-4f) lookingAlong = Vector3.forward;
        // Behind where the player looked, turned a little to see the fall from the side.
        yaw = Mathf.Atan2(lookingAlong.x, lookingAlong.z) * Mathf.Rad2Deg + 35f;
        // Only the level gets in the camera's way, not the body or other loose things.
        mask = ~(1 << 3);
        Place(0f);
    }

    void LateUpdate()
    {
        if (!target) return;
        Place(Time.deltaTime);
    }

    void Place(float deltaTime)
    {
        focus = deltaTime > 0f ? Vector3.Lerp(focus, target.position, 1f - Mathf.Exp(-5f * deltaTime)) : target.position;
        yaw += orbitSpeed * deltaTime;
        float t = Mathf.Clamp01((Time.time - startTime) / 3f);
        float distance = Mathf.Lerp(startDistance, endDistance, t * t * (3f - 2f * t));

        Vector3 pivot = focus + Vector3.up * 0.4f;
        Vector3 offset = Quaternion.Euler(0f, yaw, 0f) * Vector3.back * distance + Vector3.up * height;
        float length = offset.magnitude;
        Vector3 direction = offset / length;

        // Keep out of walls and ceilings.
        float room = length;
        int count = Physics.SphereCastNonAlloc(pivot, 0.25f, direction, hits, length, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (hits[i].collider.attachedRigidbody || hits[i].distance <= 0f) continue;
            room = Mathf.Min(room, hits[i].distance - wallMargin);
        }
        Vector3 position = pivot + direction * Mathf.Max(0.8f, room);
        transform.SetPositionAndRotation(position, Quaternion.LookRotation(pivot - position));
    }
}
