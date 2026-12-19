using UnityEngine;

// Where the player's hands hold a weapon. Each hand transform marks the centre of the closed fist;
// its forward is the way the fingers point, its up the back of the hand, and its right runs from
// the index finger to the little finger (from the little finger to the index on the left hand).
// The first-person arms reach for these; move them in the prefab to change the grip.
public class WeaponGrip : MonoBehaviour
{
    // The centre of the fist in a hand's own space: the wrist is at the origin.
    public static readonly Vector3 FistCenter = new Vector3(0f, -0.035f, 0.075f);

    [SerializeField] Transform rightHand;
    [Tooltip("Empty: the left hand stays off the weapon.")]
    [SerializeField] Transform leftHand;

    public Transform RightHand => rightHand;
    public Transform LeftHand => leftHand;

    // A hand's rotation from the line its fingers wrap around (index to little finger) and the
    // way the back of the hand faces.
    public static Quaternion HandRotation(Vector3 indexToLittleFinger, Vector3 backOfHand, bool leftHand)
    {
        Vector3 x = (leftHand ? -indexToLittleFinger : indexToLittleFinger).normalized;
        Vector3 y = backOfHand - x * Vector3.Dot(backOfHand, x);
        if (y.sqrMagnitude < 1e-8f) y = Vector3.Cross(x, Vector3.forward);
        y.Normalize();
        return Quaternion.LookRotation(Vector3.Cross(x, y), y);
    }

    void OnDrawGizmosSelected()
    {
        DrawHand(rightHand, new Color(1f, 0.6f, 0.2f));
        DrawHand(leftHand, new Color(0.2f, 0.7f, 1f));
    }

    static void DrawHand(Transform hand, Color color)
    {
        if (!hand) return;
        Gizmos.color = color;
        Gizmos.DrawWireSphere(hand.position, 0.02f);
        Vector3 wrist = hand.position - hand.rotation * FistCenter;
        Gizmos.DrawLine(wrist, hand.position);
        Gizmos.DrawLine(hand.position, hand.position + hand.forward * 0.05f);
        Gizmos.DrawLine(hand.position, hand.position + hand.up * 0.04f);
    }
}
