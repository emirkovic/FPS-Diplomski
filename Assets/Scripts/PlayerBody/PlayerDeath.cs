using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// The player's death, played on the PlayerBody once it has let go of the player.
//  - Shot standing or walking, the body takes the hit: it jolts away from the shot, the arms fly
//    up and the gun drops, the knees give and it tips over away from the shooter, then goes limp.
//  - Limp is a ragdoll: hips, torso, head, thighs, shins, upper arms and forearms become
//    rigidbodies, joined within how far each joint bends, and fall onto whatever is there.
//  - A blast (a grenade, or the vehicle the player was in blowing up) throws the ragdoll at once,
//    charred black and smoking.
[DefaultExecutionOrder(100)]
public class PlayerDeath : MonoBehaviour
{
    const float StaggerTime = 0.6f;

    Transform hips, spine, chest, neck, head;
    PlayerBody.Limb leftLeg, rightLeg, leftArm, rightArm;
    Renderer[] renderers;
    readonly List<Rigidbody> parts = new List<Rigidbody>();
    readonly List<Collider> partColliders = new List<Collider>();
    readonly List<Collider> ignored = new List<Collider>();
    PhysicsMaterial grip;

    // Horizontal direction away from the hit, and the axis the body tips over around.
    Vector3 away;
    Vector3 tipAxis;

    bool staggering;
    float startTime;
    Vector3 hipsStart;
    Quaternion hipsStartRotation;
    Quaternion spineStart, chestStart, neckStart, headStart;
    readonly Quaternion[] armStart = new Quaternion[4];
    Vector3 leftFoot, rightFoot;
    Quaternion leftFootRotation, rightFootRotation;
    Vector3 kneeForward, side;

    // Where the bones were last frame, to hand the stagger's motion on to the ragdoll.
    Transform[] tracked;
    Vector3[] lastPositions;
    Quaternion[] lastRotations;
    float lastTime;

    public bool IsRagdoll => parts.Count > 0;
    public IReadOnlyList<Rigidbody> Parts => parts;

    public void Begin(PlayerBody owner, Vector3 from, bool blast, Vector3 velocity, bool stagger, Transform weapon, Vehicle vehicle, Transform player)
    {
        hips = owner.Hips;
        spine = owner.Spine;
        chest = owner.Chest;
        neck = owner.Neck;
        head = owner.Head;
        leftLeg = owner.LeftLeg;
        rightLeg = owner.RightLeg;
        leftArm = owner.LeftArm;
        rightArm = owner.RightArm;
        tracked = new[] { hips, spine, head, leftLeg.upper, leftLeg.lower, rightLeg.upper, rightLeg.lower, leftArm.upper, leftArm.lower, rightArm.upper, rightArm.lower };

        // Seen from outside now: every part casts shadows and is drawn.
        renderers = GetComponentsInChildren<Renderer>();
        foreach (Renderer part in renderers) part.shadowCastingMode = ShadowCastingMode.On;

        // Not knocked about by the vehicle it died in, or by the player it belonged to (about to go).
        if (vehicle) ignored.AddRange(vehicle.GetComponentsInChildren<Collider>(true));
        if (player) ignored.AddRange(player.GetComponentsInChildren<Collider>(true));

        away = hips.position - from;
        away.y = 0f;
        if (away.sqrMagnitude < 0.04f)
        {
            Vector2 random = Random.insideUnitCircle.normalized;
            away = new Vector3(random.x, 0f, random.y);
        }
        away.Normalize();
        tipAxis = Vector3.Cross(Vector3.up, away);

        // Shot, the gun slips out of the hands muzzle first; in a blast it is blown away.
        if (weapon)
        {
            if (blast) DropWeapon(weapon, velocity + away * 3f + Vector3.up * 3f, Random.insideUnitSphere * 5f);
            else DropWeapon(weapon, velocity + away * 0.5f + Vector3.up * 0.4f, weapon.right * 2.5f + Random.insideUnitSphere * 0.8f);
        }
        if (blast)
        {
            Char();
            Smoulder();
        }

        if (stagger)
        {
            StartStagger();
            return;
        }

        Vector3 throwVelocity = velocity;
        Vector3 spin = Vector3.zero;
        if (blast && vehicle)
        {
            // Thrown clear of the vehicle, tumbling.
            throwVelocity += away * 3f + Vector3.up * 2f;
            spin = tipAxis * 3f + Random.insideUnitSphere * 1.5f;
        }
        else if (blast)
        {
            throwVelocity += away * 3.5f + Vector3.up * 4.5f;
            spin = tipAxis * 3f + Random.insideUnitSphere * 2f;
        }
        else
        {
            throwVelocity += away * 1.2f;
            spin = tipAxis * 1.5f;
        }
        GoLimp(throwVelocity, spin);
    }

    void LateUpdate()
    {
        if (staggering) Stagger();
        UpdateVisibility();
    }

    // ---------- the stagger

    void StartStagger()
    {
        staggering = true;
        startTime = Time.time;
        hipsStart = hips.position;
        hipsStartRotation = hips.rotation;
        spineStart = spine.localRotation;
        chestStart = chest.localRotation;
        neckStart = neck.localRotation;
        headStart = head.localRotation;
        armStart[0] = leftArm.upper.localRotation;
        armStart[1] = leftArm.lower.localRotation;
        armStart[2] = rightArm.upper.localRotation;
        armStart[3] = rightArm.lower.localRotation;
        leftFoot = leftLeg.end.position;
        rightFoot = rightLeg.end.position;
        leftFootRotation = leftLeg.end.rotation;
        rightFootRotation = rightLeg.end.rotation;
        kneeForward = hips.forward;
        kneeForward.y = 0f;
        if (kneeForward.sqrMagnitude < 1e-4f) kneeForward = Vector3.forward;
        kneeForward.Normalize();
        side = Vector3.Cross(Vector3.up, kneeForward);
        Track();
    }

    void Stagger()
    {
        float u = Mathf.Clamp01((Time.time - startTime) / StaggerTime);
        float scale = transform.lossyScale.y;

        // Shoved away from the shot; then the knees give, faster and faster, and the hips go back past the
        // feet so that it topples over rather than sinking straight down.
        float tipping = Mathf.Clamp01((u - 0.3f) / 0.7f);
        float shove = 0.15f * EaseOut(Mathf.Clamp01(u / 0.35f)) + 0.2f * tipping * tipping;
        float sag = Mathf.Clamp01((u - 0.2f) / 0.8f);
        float drop = 0.3f * sag * sag;
        float tip = 8f * EaseOut(Mathf.Clamp01(u / 0.3f)) + 40f * tipping * tipping;
        float jolt = Bump(u, 0.12f, 0.3f);
        float whip = Bump(u, 0.2f, 0.3f);

        hips.SetPositionAndRotation(hipsStart + (away * shove + Vector3.down * drop) * scale, Quaternion.AngleAxis(tip, tipAxis) * hipsStartRotation);

        // The hit snaps the chest and head back; going down, the body folds over the hips.
        spine.localRotation = Quaternion.Slerp(spineStart, Quaternion.identity, u) * Quaternion.Euler(25f * sag, 0f, 0f);
        spine.rotation = Quaternion.AngleAxis(18f * jolt, tipAxis) * spine.rotation;
        chest.localRotation = Quaternion.Slerp(chestStart, Quaternion.identity, u) * Quaternion.Euler(10f * sag, 0f, 0f);
        neck.localRotation = Quaternion.Slerp(neckStart, Quaternion.identity, u);
        head.localRotation = Quaternion.Slerp(headStart, Quaternion.Euler(30f, 0f, 0f), sag);
        head.rotation = Quaternion.AngleAxis(30f * whip, tipAxis) * head.rotation;

        // The arms fly up with the hit, then hang.
        SwingArm(leftArm, armStart[0], armStart[1], u, jolt, -1f);
        SwingArm(rightArm, armStart[2], armStart[3], u, jolt, 1f);

        // The feet stay where they were; the knees bend forwards.
        LimbIK.Solve(leftLeg.upper, leftLeg.lower, leftLeg.end, leftFoot, kneeForward - side * 0.15f, true);
        LimbIK.Solve(rightLeg.upper, rightLeg.lower, rightLeg.end, rightFoot, kneeForward + side * 0.15f, true);
        leftLeg.end.rotation = leftFootRotation;
        rightLeg.end.rotation = rightFootRotation;

        if (u < 1f)
        {
            Track();
            return;
        }

        // Limp, carrying on the way it was going, still falling over about the feet.
        staggering = false;
        float deltaTime = Mathf.Max(1e-4f, Time.time - lastTime);
        Vector3 feet = (leftFoot + rightFoot) * 0.5f;
        Vector3[] velocities = new Vector3[tracked.Length];
        Vector3[] spins = new Vector3[tracked.Length];
        for (int i = 0; i < tracked.Length; i++)
        {
            velocities[i] = (tracked[i].position - lastPositions[i]) / deltaTime + Vector3.Cross(tipAxis * 1.8f, tracked[i].position - feet);
            (tracked[i].rotation * Quaternion.Inverse(lastRotations[i])).ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            spins[i] = (float.IsFinite(axis.x) ? axis * (angle * Mathf.Deg2Rad / deltaTime) : Vector3.zero) + tipAxis * 1.8f;
        }
        BuildRagdoll();
        for (int i = 0; i < tracked.Length; i++)
        {
            Rigidbody part = tracked[i].GetComponent<Rigidbody>();
            if (!part) continue;
            part.linearVelocity = velocities[i];
            part.angularVelocity = spins[i];
        }
    }

    static void SwingArm(PlayerBody.Limb arm, Quaternion upperStart, Quaternion lowerStart, float u, float jolt, float side)
    {
        Quaternion hanging = Quaternion.Euler(-8f, 0f, side * 12f);
        Quaternion flung = Quaternion.Euler(-70f, 0f, side * 45f);
        Quaternion upper = Quaternion.Slerp(upperStart, hanging, EaseOut(u));
        arm.upper.localRotation = Quaternion.Slerp(upper, flung, 0.7f * jolt);
        arm.lower.localRotation = Quaternion.Slerp(lowerStart, Quaternion.Euler(-20f, 0f, 0f), EaseOut(u));
    }

    void Track()
    {
        if (lastPositions == null)
        {
            lastPositions = new Vector3[tracked.Length];
            lastRotations = new Quaternion[tracked.Length];
        }
        for (int i = 0; i < tracked.Length; i++)
        {
            lastPositions[i] = tracked[i].position;
            lastRotations[i] = tracked[i].rotation;
        }
        lastTime = Time.time;
    }

    // ---------- the ragdoll

    void GoLimp(Vector3 velocity, Vector3 spin)
    {
        staggering = false;
        BuildRagdoll();
        Vector3 center = hips.position;
        foreach (Rigidbody part in parts)
        {
            part.linearVelocity = velocity + Vector3.Cross(spin, part.worldCenterOfMass - center);
            part.angularVelocity = spin;
        }
    }

    void BuildRagdoll()
    {
        if (parts.Count > 0) return;
        grip = new PhysicsMaterial("Ragdoll")
        {
            dynamicFriction = 0.8f,
            staticFriction = 0.9f,
            bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Maximum,
            bounceCombine = PhysicsMaterialCombine.Minimum,
        };

        // A joint's limits count from the pose it is made in, so the joints are made with the body
        // upright and the limbs straight, and then the body goes back to how it fell.
        Transform[] jointed = { spine, head, leftLeg.upper, leftLeg.lower, rightLeg.upper, rightLeg.lower, leftArm.upper, leftArm.lower, rightArm.upper, rightArm.lower };
        Quaternion[] pose = new Quaternion[jointed.Length];
        for (int i = 0; i < jointed.Length; i++)
        {
            pose[i] = jointed[i].localRotation;
            jointed[i].localRotation = Quaternion.identity;
        }
        Physics.SyncTransforms();

        // Twist is the main bend, positive swinging a hanging limb forwards; swing 1 is to the
        // side, swing 2 turns the limb about its length.
        Rigidbody pelvis = Part(hips, 14f, null, 0f, 0f, 0f, 0f);
        Box(hips, new Vector3(0f, -0.03f, 0f), new Vector3(0.34f, 0.24f, 0.24f));
        Rigidbody torso = Part(spine, 20f, pelvis, -50f, 20f, 25f, 25f);
        Box(spine, new Vector3(0f, 0.25f, 0f), new Vector3(0.40f, 0.50f, 0.26f));
        Rigidbody skull = Part(head, 6f, torso, -45f, 35f, 30f, 45f);
        SphereCollider helmet = head.gameObject.AddComponent<SphereCollider>();
        helmet.center = new Vector3(0f, 0.1f, 0.02f);
        helmet.radius = 0.13f;
        Collect(helmet);

        foreach (PlayerBody.Limb leg in new[] { leftLeg, rightLeg })
        {
            Rigidbody thigh = Part(leg.upper, 9f, pelvis, -25f, 100f, 35f, 15f);
            Capsule(leg.upper, new Vector3(0f, -0.215f, 0f), 0.085f, 0.45f);
            Part(leg.lower, 5f, thigh, -130f, 0f, 3f, 3f);
            Capsule(leg.lower, new Vector3(0f, -0.2f, 0f), 0.065f, 0.44f);
            Box(leg.end, new Vector3(0f, -0.035f, 0.05f), new Vector3(0.11f, 0.09f, 0.27f));
        }
        foreach (PlayerBody.Limb arm in new[] { leftArm, rightArm })
        {
            Rigidbody upper = Part(arm.upper, 3f, torso, -50f, 140f, 80f, 30f);
            Capsule(arm.upper, new Vector3(0f, -0.15f, 0f), 0.06f, 0.34f);
            Part(arm.lower, 2f, upper, 0f, 140f, 3f, 3f);
            Capsule(arm.lower, new Vector3(0f, -0.17f, 0f), 0.05f, 0.38f);
        }

        for (int i = 0; i < jointed.Length; i++) jointed[i].localRotation = pose[i];
        Physics.SyncTransforms();

        // The body's own parts don't collide with each other; the joints hold it together.
        for (int i = 0; i < partColliders.Count; i++)
        {
            for (int j = i + 1; j < partColliders.Count; j++) Physics.IgnoreCollision(partColliders[i], partColliders[j]);
            foreach (Collider other in ignored)
            {
                if (other) Physics.IgnoreCollision(partColliders[i], other);
            }
        }
    }

    Rigidbody Part(Transform bone, float mass, Rigidbody connectedTo, float lowTwist, float highTwist, float swing1, float swing2)
    {
        Rigidbody part = bone.gameObject.AddComponent<Rigidbody>();
        part.mass = mass;
        part.linearDamping = 0.05f;
        part.angularDamping = 0.6f;
        part.interpolation = RigidbodyInterpolation.Interpolate;
        part.collisionDetectionMode = mass >= 6f ? CollisionDetectionMode.ContinuousSpeculative : CollisionDetectionMode.Discrete;
        part.solverIterations = 15;
        part.solverVelocityIterations = 5;
        part.maxDepenetrationVelocity = 2f;
        parts.Add(part);
        if (!connectedTo) return part;

        CharacterJoint joint = bone.gameObject.AddComponent<CharacterJoint>();
        joint.anchor = Vector3.zero;
        joint.axis = Vector3.right;
        joint.swingAxis = Vector3.forward;
        joint.autoConfigureConnectedAnchor = true;
        joint.connectedBody = connectedTo;
        joint.lowTwistLimit = new SoftJointLimit { limit = lowTwist };
        joint.highTwistLimit = new SoftJointLimit { limit = highTwist };
        joint.swing1Limit = new SoftJointLimit { limit = swing1 };
        joint.swing2Limit = new SoftJointLimit { limit = swing2 };
        joint.enableProjection = true;
        joint.projectionDistance = 0.05f;
        joint.projectionAngle = 10f;
        joint.enablePreprocessing = false;
        return part;
    }

    void Box(Transform bone, Vector3 center, Vector3 size)
    {
        BoxCollider box = bone.gameObject.AddComponent<BoxCollider>();
        box.center = center;
        box.size = size;
        Collect(box);
    }

    void Capsule(Transform bone, Vector3 center, float radius, float height)
    {
        CapsuleCollider capsule = bone.gameObject.AddComponent<CapsuleCollider>();
        capsule.center = center;
        capsule.radius = radius;
        capsule.height = height;
        capsule.direction = 1;
        Collect(capsule);
    }

    void Collect(Collider part)
    {
        part.sharedMaterial = grip;
        partColliders.Add(part);
    }

    // ---------- the gun, the burns, the view

    // The gun in its hands falls to the ground: a copy of how it looks, with a rigidbody.
    void DropWeapon(Transform weapon, Vector3 velocity, Vector3 spin)
    {
        GameObject dropped = new GameObject(weapon.name + " (Dropped)");
        dropped.transform.SetPositionAndRotation(weapon.position, weapon.rotation);
        Bounds bounds = default;
        bool any = false;
        foreach (Renderer source in weapon.GetComponentsInChildren<Renderer>())
        {
            if (!source.enabled || !source.gameObject.activeInHierarchy) continue;
            Mesh mesh = null;
            if (source is MeshRenderer)
            {
                MeshFilter filter = source.GetComponent<MeshFilter>();
                if (filter) mesh = filter.sharedMesh;
            }
            else if (source is SkinnedMeshRenderer skinned)
            {
                mesh = new Mesh();
                skinned.BakeMesh(mesh, true);
            }
            if (!mesh) continue;

            GameObject piece = new GameObject(source.name);
            piece.layer = 0;
            piece.transform.SetParent(dropped.transform, false);
            piece.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            piece.transform.localScale = source.transform.lossyScale;
            piece.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer copy = piece.AddComponent<MeshRenderer>();
            copy.sharedMaterials = source.sharedMaterials;

            Bounds local = mesh.bounds;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = local.center + Vector3.Scale(local.extents, new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f));
                Vector3 inDropped = dropped.transform.InverseTransformPoint(piece.transform.TransformPoint(point));
                if (any) bounds.Encapsulate(inDropped);
                else { bounds = new Bounds(inDropped, Vector3.zero); any = true; }
            }
        }
        if (!any)
        {
            Destroy(dropped);
            return;
        }

        BoxCollider box = dropped.AddComponent<BoxCollider>();
        box.center = bounds.center;
        box.size = Vector3.Max(bounds.size, Vector3.one * 0.05f);
        Rigidbody gun = dropped.AddComponent<Rigidbody>();
        gun.mass = 5f;
        gun.interpolation = RigidbodyInterpolation.Interpolate;
        gun.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        gun.linearVelocity = velocity;
        gun.angularVelocity = spin;
        ignored.Add(box);
    }

    // Burnt black by the blast.
    void Char()
    {
        Dictionary<Material, Material> charred = new Dictionary<Material, Material>();
        foreach (Renderer part in renderers)
        {
            Material[] materials = part.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                Material original = materials[i];
                if (!original) continue;
                if (!charred.TryGetValue(original, out Material burnt))
                {
                    burnt = new Material(original) { name = original.name + " (Charred)" };
                    if (burnt.HasColor("_BaseColor"))
                    {
                        Color color = burnt.GetColor("_BaseColor");
                        burnt.SetColor("_BaseColor", new Color(color.r * 0.16f + 0.02f, color.g * 0.14f + 0.015f, color.b * 0.12f + 0.01f, color.a));
                    }
                    if (burnt.HasFloat("_Smoothness")) burnt.SetFloat("_Smoothness", 0.12f);
                    if (burnt.HasFloat("_Metallic")) burnt.SetFloat("_Metallic", 0.2f);
                    if (burnt.HasColor("_EmissionColor")) burnt.SetColor("_EmissionColor", Color.black);
                    charred[original] = burnt;
                }
                materials[i] = burnt;
            }
            part.sharedMaterials = materials;
        }
    }

    // Smoke curling off the body for a while.
    void Smoulder()
    {
        GameObject smokeObject = new GameObject("Smoulder");
        smokeObject.transform.SetParent(chest, false);
        ParticleSystem smoke = smokeObject.AddComponent<ParticleSystem>();
        smoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = smoke.main;
        main.duration = 10f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.5f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new Color(0.13f, 0.12f, 0.11f, 0.55f);
        main.gravityModifier = -0.06f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 120;
        ParticleSystem.EmissionModule emission = smoke.emission;
        emission.rateOverTime = new ParticleSystem.MinMaxCurve(14f, AnimationCurve.Linear(0f, 1f, 1f, 0f));
        ParticleSystem.ShapeModule shape = smoke.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.25f;
        ParticleSystem.SizeOverLifetimeModule size = smoke.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.8f));
        ParticleSystem.ColorOverLifetimeModule color = smoke.colorOverLifetime;
        color.enabled = true;
        Gradient fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                     new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
        color.color = fade;
        ParticleSystemRenderer smokeRenderer = smokeObject.GetComponent<ParticleSystemRenderer>();
        smokeRenderer.sharedMaterial = SmokeMaterial();
        smokeRenderer.shadowCastingMode = ShadowCastingMode.Off;
        smokeRenderer.receiveShadows = false;
        smoke.Play();
    }

    static Material smokeMaterial;

    static Material SmokeMaterial()
    {
        if (smokeMaterial) return smokeMaterial;
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (!shader) shader = Shader.Find("Sprites/Default");
        const int size = 64;
        Texture2D puff = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude / (size * 0.5f);
                float alpha = Mathf.Clamp01(1f - distance);
                alpha *= alpha * (0.75f + 0.25f * Mathf.PerlinNoise(x * 0.15f, y * 0.15f));
                puff.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }
        puff.Apply();
        smokeMaterial = new Material(shader) { name = "Body Smoke" };
        smokeMaterial.SetTexture("_BaseMap", puff);
        smokeMaterial.mainTexture = puff;
        smokeMaterial.SetFloat("_Surface", 1f);
        smokeMaterial.SetFloat("_Blend", 0f);
        smokeMaterial.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        smokeMaterial.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        smokeMaterial.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        smokeMaterial.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        smokeMaterial.SetFloat("_ZWrite", 0f);
        smokeMaterial.SetOverrideTag("RenderType", "Transparent");
        smokeMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        smokeMaterial.renderQueue = (int)RenderQueue.Transparent;
        return smokeMaterial;
    }

    // Parts the camera is inside (it starts in the helmet) are hidden until it moves away.
    void UpdateVisibility()
    {
        Camera view = Camera.main;
        if (!view) return;
        Vector3 eye = view.transform.position;
        foreach (Renderer part in renderers)
        {
            if (!part) continue;
            Bounds bounds = part.bounds;
            bounds.Expand(0.3f);
            ShadowCastingMode wanted = bounds.Contains(eye) ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
            if (part.shadowCastingMode != wanted) part.shadowCastingMode = wanted;
        }
    }

    static float EaseOut(float t) => 1f - (1f - t) * (1f - t);

    // 0 at 0, up to 1 at peak, back to 0 width after the peak.
    static float Bump(float u, float peak, float width)
    {
        if (u <= 0f || u >= peak + width) return 0f;
        float t = u < peak ? u / peak : 1f - (u - peak) / width;
        return t * t * (3f - 2f * t);
    }
}
