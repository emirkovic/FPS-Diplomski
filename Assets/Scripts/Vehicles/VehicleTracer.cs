using UnityEngine;

// A short glowing streak that races along a bullet's path.
[RequireComponent(typeof(LineRenderer))]
public class VehicleTracer : MonoBehaviour
{
    const float Speed = 400f;
    const float Length = 9f;

    LineRenderer line;
    Vector3 start;
    Vector3 direction;
    float distance;
    float travelled;

    public static void Spawn(Vector3 start, Vector3 end, Material material, float width)
    {
        GameObject tracer = new GameObject("Tracer");
        LineRenderer line = tracer.AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.positionCount = 2;
        line.useWorldSpace = true;
        line.startWidth = width;
        line.endWidth = width * 0.4f;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.numCapVertices = 2;
        tracer.AddComponent<VehicleTracer>().Init(start, end);
    }

    void Init(Vector3 start, Vector3 end)
    {
        line = GetComponent<LineRenderer>();
        this.start = start;
        Vector3 path = end - start;
        distance = path.magnitude;
        direction = distance > 0f ? path / distance : Vector3.forward;
        Draw();
    }

    void Update()
    {
        travelled += Speed * Time.deltaTime;
        if (travelled - Length >= distance)
        {
            Destroy(gameObject);
            return;
        }
        Draw();
    }

    void Draw()
    {
        float head = Mathf.Min(travelled + Length * 0.5f, distance);
        float tail = Mathf.Clamp(travelled - Length * 0.5f, 0f, distance);
        line.SetPosition(0, start + direction * head);
        line.SetPosition(1, start + direction * tail);
    }
}
