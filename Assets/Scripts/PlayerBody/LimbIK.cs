using UnityEngine;

// Two-bone limb solver for the player's body and first-person arms. Limb bones run along their
// local -Y from their pivot, and their local +Z is the front of the limb.
public static class LimbIK
{
    // Turns a bone so it points at a position, with its front turned towards a direction.
    public static void Aim(Transform bone, Vector3 towards, Vector3 front)
    {
        Vector3 up = bone.position - towards;
        if (up.sqrMagnitude < 1e-10f) return;
        up.Normalize();
        Vector3 forward = front - up * Vector3.Dot(front, up);
        if (forward.sqrMagnitude < 1e-8f) forward = Vector3.Cross(bone.right, up);
        bone.rotation = Quaternion.LookRotation(forward.normalized, up);
    }

    // Bends a limb so its end reaches the target, or gets as close as the limb is long. The middle
    // joint bends towards bendDirection: a knee forwards, an elbow backwards. Legs have their
    // fronts on the knee's side (frontTowardsBend), arms on the side away from the elbow.
    public static void Solve(Transform upper, Transform lower, Transform end, Vector3 target, Vector3 bendDirection, bool frontTowardsBend)
    {
        Vector3 root = upper.position;
        float upperLength = Vector3.Distance(root, lower.position);
        float lowerLength = Vector3.Distance(lower.position, end.position);
        if (upperLength < 1e-5f || lowerLength < 1e-5f) return;

        Vector3 toTarget = target - root;
        float distance = toTarget.magnitude;
        Vector3 direction = distance > 1e-5f ? toTarget / distance : -upper.up;
        distance = Mathf.Clamp(distance, Mathf.Abs(upperLength - lowerLength) + 1e-4f, (upperLength + lowerLength) * 0.9999f);

        // Law of cosines: the angle between the upper bone and the line to the target.
        float cos = (upperLength * upperLength + distance * distance - lowerLength * lowerLength) / (2f * upperLength * distance);
        cos = Mathf.Clamp(cos, -1f, 1f);
        float sin = Mathf.Sqrt(1f - cos * cos);

        Vector3 bend = bendDirection - direction * Vector3.Dot(bendDirection, direction);
        if (bend.sqrMagnitude < 1e-8f) bend = Vector3.Cross(direction, upper.right);
        bend.Normalize();

        Vector3 middle = root + (direction * cos + bend * sin) * upperLength;
        Vector3 reached = root + direction * distance;
        Vector3 front = frontTowardsBend ? bend : -bend;
        Aim(upper, middle, front);
        Aim(lower, reached, front);
    }
}
