using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Makes the two vehicles: their models (generated here, no imported art), materials, engine
// sounds, projectiles and prefabs, and puts them in a scene.
//   Tools > Vehicles > Build Vehicle Prefabs        (re)makes everything in Assets/Vehicles
//   Tools > Vehicles > Add Vehicles To Open Scene   places both near the player
// Ridgeback: an open-top 4x4 with a rear rotary gun (driver, passenger, gunner).
// Stingray:  a single-seat alien flyer with twin plasma cannons and a bomb launcher.
// Each also gets its damage smoke, its wrecked model and its explosion (VehicleWreckBuilder.cs).
public static partial class VehicleAssetBuilder
{
    const string Root = "Assets/Vehicles";
    const string MeshFolder = Root + "/Meshes";
    const string MaterialFolder = Root + "/Materials";
    const string AudioFolder = Root + "/Audio";
    const string ProjectileFolder = Root + "/Projectiles";
    public const string RidgebackPath = Root + "/Ridgeback.prefab";
    public const string StingrayPath = Root + "/Stingray.prefab";
    const string BoltPath = ProjectileFolder + "/Plasma Bolt.prefab";
    const string BombPath = ProjectileFolder + "/Fuel Bomb.prefab";
    public const string MainLevelPath = "Assets/ImportedAssets/GDTV Sharp Shooter Assets/Scenes/MainLevel.unity";

    // The game's own effects and sounds, reused.
    const string HitEffectPath = "Assets/Prefabs/HitVFX.prefab";
    const string RocketExplosionGuid = "a98b15aa948478849b54661e4d9a317e";
    const string ChaingunSoundPath = "Assets/ShootingSound/machine_gun.wav";
    const string PlasmaSoundPath = "Assets/ShootingSound/laser_02.wav";
    const string BombSoundPath = "Assets/ShootingSound/cannon_01.wav";

    class Palette
    {
        public Material paint, trim, rim, rubber, seat, headlight, taillight;
        public Material hull, underside, canopy, glow, engineGlow;
        public Material bolt, bomb, tracer, flashYellow, flashCyan;
    }

    // ---------- menu

    [MenuItem("Tools/Vehicles/Build Vehicle Prefabs")]
    public static void BuildAll()
    {
        foreach (string folder in new[] { MeshFolder, MaterialFolder, AudioFolder, ProjectileFolder }) EnsureFolder(folder);

        Palette palette = MakeMaterials();
        BuildWreckKit();
        Mesh sphere = SaveMesh(Ellipsoid("Unit Sphere", Vector3.zero, Vector3.one, 16, 10, 0));

        AudioClip jeepEngine = WriteSound("Jeep Engine", JeepEngineSignal);
        AudioClip flyerEngine = WriteSound("Flyer Engine", FlyerEngineSignal);

        GameObject bolt = BuildBolt(palette, sphere);
        GameObject bomb = BuildBomb(palette, sphere);
        BuildRidgeback(palette, jeepEngine);
        BuildStingray(palette, flyerEngine, bolt.GetComponent<VehicleProjectile>(), bomb.GetComponent<VehicleProjectile>());

        AssetDatabase.SaveAssets();
        Debug.Log("Vehicles built in " + Root);
    }

    [MenuItem("Tools/Vehicles/Add Vehicles To Open Scene")]
    public static void AddToOpenScene()
    {
        if (!AssetDatabase.LoadAssetAtPath<GameObject>(RidgebackPath) || !AssetDatabase.LoadAssetAtPath<GameObject>(StingrayPath)) BuildAll();
        Scene scene = SceneManager.GetActiveScene();
        Place(scene);
        EditorSceneManager.MarkSceneDirty(scene);
    }

    // Batch mode: Unity -batchmode -executeMethod VehicleAssetBuilder.BuildAndPlaceInMainLevel
    public static void BuildAndPlaceInMainLevel()
    {
        BuildAll();
        Scene scene = EditorSceneManager.OpenScene(MainLevelPath);
        Place(scene);
        EditorSceneManager.SaveScene(scene);
    }

    // ---------- placing

    // Spots picked for MainLevel's south corridor, clear of the weapon pickups: the Stingray
    // facing back down the corridor towards the player's start (a long open run to fly), the
    // Ridgeback further on, facing the gap under the walkway into the main hall.
    static readonly Pose MainLevelStingray = new Pose(new Vector3(1f, 0.5f, -18.5f), Quaternion.Euler(0f, 270f, 0f));
    static readonly Pose MainLevelRidgeback = new Pose(new Vector3(8f, 0.5f, -19.5f), Quaternion.Euler(0f, 0f, 0f));

    static readonly Vector3 RidgebackHalfExtents = new Vector3(1.55f, 1.2f, 3.0f);
    static readonly Vector3 StingrayHalfExtents = new Vector3(3.05f, 1.2f, 3.05f);

    static void Place(Scene scene)
    {
        GameObject jeepPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RidgebackPath);
        GameObject flyerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(StingrayPath);

        // Replace any earlier copies instead of piling them up.
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(root);
            if (source == jeepPrefab || source == flyerPrefab) Undo.DestroyObjectImmediate(root);
        }
        Physics.SyncTransforms();

        StarterAssets.FirstPersonController player = Object.FindAnyObjectByType<StarterAssets.FirstPersonController>();
        Vector3 origin = player ? player.transform.position : Vector3.zero;
        Vector3 forward = player ? player.transform.forward : Vector3.forward;
        forward.y = 0f;
        forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;
        // Line the vehicles up with the level's walls when the player nearly faces along one.
        float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        float snapped = Mathf.Round(yaw / 90f) * 90f;
        if (Mathf.Abs(Mathf.DeltaAngle(yaw, snapped)) < 15f) forward = Quaternion.Euler(0f, snapped, 0f) * Vector3.forward;

        bool mainLevel = scene.path == MainLevelPath;
        Pose jeepPose;
        if (!(mainLevel && Fits(MainLevelRidgeback, RidgebackHalfExtents, 3f, out jeepPose)) &&
            !FindSpot(origin, forward, RidgebackHalfExtents, 7f, 30f, 3f, out jeepPose))
        {
            Debug.LogWarning("No open ground near the player for the Ridgeback.");
        }
        else
        {
            GameObject jeep = (GameObject)PrefabUtility.InstantiatePrefab(jeepPrefab, scene);
            jeep.transform.SetPositionAndRotation(jeepPose.position + Vector3.up * 0.1f, jeepPose.rotation);
            Undo.RegisterCreatedObjectUndo(jeep, "Add Ridgeback");
            Physics.SyncTransforms();
            Debug.Log("Ridgeback placed at " + jeep.transform.position);
        }

        Pose flyerPose;
        if (!(mainLevel && Fits(MainLevelStingray, StingrayHalfExtents, 7f, out flyerPose)) &&
            !FindSpot(origin, forward, StingrayHalfExtents, 14f, 45f, 7f, out flyerPose))
        {
            Debug.LogWarning("No open ground near the player for the Stingray.");
        }
        else
        {
            GameObject flyer = (GameObject)PrefabUtility.InstantiatePrefab(flyerPrefab, scene);
            flyer.transform.SetPositionAndRotation(flyerPose.position + Vector3.up * 0.05f, flyerPose.rotation);
            // Indoors, keep it under the roof, with room for its height.
            if (LowestRoof(flyerPose.position, 60f, out float roof))
            {
                FlyerVehicle flyerVehicle = flyer.GetComponent<FlyerVehicle>();
                flyerVehicle.SetCeiling(true, roof - 3.2f);
                PrefabUtility.RecordPrefabInstancePropertyModifications(flyerVehicle);
                Debug.Log($"Stingray ceiling set to {roof - 3.2f:F2} (lowest roof {roof:F2})");
            }
            Undo.RegisterCreatedObjectUndo(flyer, "Add Stingray");
            Physics.SyncTransforms();
            Debug.Log("Stingray placed at " + flyer.transform.position);
        }
    }

    // The lowest roof over the area: for each point of a grid the highest thing above the
    // floor (the roof, not a walkway under it), then the lowest of those. False outdoors.
    static bool LowestRoof(Vector3 center, float radius, out float roof)
    {
        roof = float.MaxValue;
        int covered = 0, total = 0;
        RaycastHit[] hits = new RaycastHit[32];
        for (float x = -radius; x <= radius; x += 2f)
        {
            for (float z = -radius; z <= radius; z += 2f)
            {
                Vector3 point = center + new Vector3(x, 0f, z);
                if (!GroundBelow(point, center.y, out Vector3 floor)) continue;
                total++;
                int count = Physics.RaycastNonAlloc(floor + Vector3.up * 0.3f, Vector3.up, hits, 300f, ~0, QueryTriggerInteraction.Ignore);
                if (count == 0) continue;
                float highest = float.MinValue;
                for (int i = 0; i < count; i++) highest = Mathf.Max(highest, hits[i].point.y);
                covered++;
                roof = Mathf.Min(roof, highest);
            }
        }
        // Mostly open sky: no ceiling.
        return covered > 0 && covered >= total * 0.8f;
    }

    // Is this pose clear (no walls, props or trigger volumes such as pickups) on flat ground?
    static bool Fits(Pose pose, Vector3 halfExtents, float headroom, out Pose result)
    {
        result = pose;
        if (!GroundBelow(pose.position, pose.position.y, out Vector3 ground)) return false;
        result.position = ground;
        for (int corner = 0; corner < 4; corner++)
        {
            Vector3 offset = pose.rotation * new Vector3((corner & 1) == 0 ? -halfExtents.x : halfExtents.x, 0f, (corner & 2) == 0 ? -halfExtents.z : halfExtents.z);
            if (!GroundBelow(ground + offset, ground.y, out Vector3 under) || Mathf.Abs(under.y - ground.y) > 0.2f) return false;
        }
        Vector3 center = ground + Vector3.up * (halfExtents.y + 0.2f);
        Collider[] blockers = Physics.OverlapBox(center, halfExtents, pose.rotation, ~0, QueryTriggerInteraction.Collide);
        foreach (Collider blocker in blockers)
        {
            Debug.Log($"Spot {ground} blocked by {blocker.name}");
            return false;
        }
        if (Physics.Raycast(ground + Vector3.up * 0.2f, Vector3.up, headroom, ~0, QueryTriggerInteraction.Ignore)) return false;
        return true;
    }

    // Open ground of the given size in front of the player, on the player's floor.
    static bool FindSpot(Vector3 origin, Vector3 forward, Vector3 halfExtents, float minimumDistance, float maximumDistance, float headroom, out Pose spot)
    {
        Quaternion rotation = Quaternion.LookRotation(forward);
        for (float distance = minimumDistance; distance <= maximumDistance; distance += 1f)
        {
            for (int step = 0; step <= 12; step++)
            {
                float angle = (step % 2 == 1 ? 1f : -1f) * ((step + 1) / 2) * 12f;
                Vector3 point = origin + Quaternion.Euler(0f, angle, 0f) * forward * distance;
                if (Fits(new Pose(point, rotation), halfExtents, headroom, out spot) && Mathf.Abs(spot.position.y - origin.y) < 1.5f) return true;
            }
        }
        spot = new Pose(origin, rotation);
        return false;
    }

    static bool GroundBelow(Vector3 point, float floorHeight, out Vector3 ground)
    {
        bool found = Physics.Raycast(new Vector3(point.x, floorHeight + 2f, point.z), Vector3.down, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore);
        ground = found ? hit.point : point;
        return found;
    }

    // ---------- materials

    static Palette MakeMaterials()
    {
        return new Palette
        {
            paint = Lit("Ridgeback Paint", new Color(0.37f, 0.42f, 0.25f), 0.1f, 0.35f),
            trim = Lit("Ridgeback Gunmetal", new Color(0.13f, 0.135f, 0.14f), 0.7f, 0.5f),
            rim = Lit("Ridgeback Rim", new Color(0.42f, 0.43f, 0.45f), 0.6f, 0.45f),
            rubber = Lit("Ridgeback Rubber", new Color(0.045f, 0.045f, 0.05f), 0f, 0.12f),
            seat = Lit("Ridgeback Seat", new Color(0.20f, 0.16f, 0.12f), 0f, 0.2f),
            headlight = Lit("Ridgeback Headlight", new Color(1f, 0.95f, 0.85f), 0f, 0.9f, new Color(1f, 0.92f, 0.75f) * 2.5f),
            taillight = Lit("Ridgeback Taillight", new Color(0.6f, 0.05f, 0.04f), 0f, 0.9f, new Color(1f, 0.08f, 0.05f) * 1.8f),

            hull = Lit("Stingray Hull", new Color(0.34f, 0.19f, 0.52f), 0.6f, 0.82f),
            underside = Lit("Stingray Underside", new Color(0.12f, 0.09f, 0.17f), 0.5f, 0.6f),
            canopy = Lit("Stingray Canopy", new Color(0.03f, 0.05f, 0.08f), 0.4f, 0.96f),
            glow = Lit("Stingray Glow", new Color(0.05f, 0.25f, 0.3f), 0f, 0.8f, new Color(0.2f, 0.9f, 1f) * 2.5f),
            engineGlow = Lit("Stingray Engine Glow", new Color(0.03f, 0.1f, 0.12f), 0f, 0.8f, Color.black),

            bolt = Unlit("Plasma Bolt", new Color(0.5f, 2.6f, 3.6f)),
            bomb = Unlit("Fuel Bomb", new Color(3.6f, 0.7f, 2.8f)),
            tracer = Unlit("Chaingun Tracer", new Color(3.2f, 2.3f, 0.9f)),
            flashYellow = GlowMaterial("Muzzle Flash Yellow", new Color(1f, 0.75f, 0.3f)),
            flashCyan = GlowMaterial("Muzzle Flash Cyan", new Color(0.35f, 0.9f, 1f)),
        };
    }

    static Material Lit(string name, Color color, float metallic, float smoothness, Color? emission = null)
    {
        Material material = LoadOrCreateMaterial(name, "Universal Render Pipeline/Lit");
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", smoothness);
        if (emission.HasValue)
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", emission.Value);
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        else
        {
            material.DisableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", Color.black);
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material Unlit(string name, Color color)
    {
        Material material = LoadOrCreateMaterial(name, "Universal Render Pipeline/Unlit");
        material.SetColor("_BaseColor", color);
        EditorUtility.SetDirty(material);
        return material;
    }

    // A soft additive glow for particles.
    static Material GlowMaterial(string name, Color color)
    {
        Material material = LoadOrCreateMaterial(name, "Universal Render Pipeline/Particles/Unlit");
        material.SetTexture("_BaseMap", GlowTexture());
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 2f);
        material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        material.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        material.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        material.SetFloat("_ZWrite", 0f);
        material.SetOverrideTag("RenderType", "Transparent");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        EditorUtility.SetDirty(material);
        return material;
    }

    static Texture2D GlowTexture()
    {
        string path = MaterialFolder + "/Soft Glow.png";
        Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (existing) return existing;
        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude / (size * 0.5f);
                float alpha = Mathf.Clamp01(1f - distance);
                alpha *= alpha;
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }
        File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path);
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static ParticleSystem AddFlash(Transform parent, Material material, float size)
    {
        GameObject flashObject = Child(parent, "Muzzle Flash", Vector3.zero);
        ParticleSystem particles = flashObject.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = particles.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.04f, 0.07f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 3f);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 64;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 14f;
        shape.radius = 0.03f;
        ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = particles.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.3f));
        ParticleSystemRenderer renderer = flashObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return particles;
    }

    static Material LoadOrCreateMaterial(string name, string shaderName)
    {
        string path = $"{MaterialFolder}/{name}.mat";
        Shader shader = Shader.Find(shaderName);
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material)
        {
            if (material.shader != shader) material.shader = shader;
            return material;
        }
        material = new Material(shader);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    // ---------- Ridgeback

    const int Paint = 0, Trim = 1, Seat = 2, Headlight = 3, Taillight = 4;

    static void BuildRidgeback(Palette palette, AudioClip engine)
    {
        GameObject root = new GameObject("Ridgeback");
        try
        {
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.mass = 2200f;
            JeepVehicle jeep = root.AddComponent<JeepVehicle>();

            Transform model = Child(root.transform, "Model", Vector3.zero).transform;
            Material[] bodyMaterials = { palette.paint, palette.trim, palette.seat, palette.headlight, palette.taillight };
            Visual(model, "Body", SaveMesh(RidgebackBody()), bodyMaterials, Vector3.zero, Quaternion.identity);

            // Wheels: a long wheelbase and wide track for a stable off-roader.
            Mesh wheelMesh = SaveMesh(RidgebackWheel());
            Material[] wheelMaterials = { palette.rubber, palette.rim };
            var wheels = new (string name, Vector3 hub, bool front)[]
            {
                ("Wheel Front Left", new Vector3(-1.16f, 0.58f, 2.04f), true),
                ("Wheel Front Right", new Vector3(1.16f, 0.58f, 2.04f), true),
                ("Wheel Back Left", new Vector3(-1.16f, 0.58f, -1.92f), false),
                ("Wheel Back Right", new Vector3(1.16f, 0.58f, -1.92f), false),
            };
            Transform[] steers = new Transform[4];
            Transform[] spins = new Transform[4];
            for (int i = 0; i < wheels.Length; i++)
            {
                steers[i] = Child(model, wheels[i].name, wheels[i].hub).transform;
                spins[i] = Child(steers[i], "Roll", Vector3.zero).transform;
                bool right = wheels[i].hub.x > 0f;
                Visual(spins[i], "Tire", wheelMesh, wheelMaterials, Vector3.zero, right ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f));
            }

            // The gun on the back.
            Transform turretRoot = Child(root.transform, "Turret", new Vector3(0f, 1.75f, -1.35f)).transform;
            VehicleTurret turret = turretRoot.gameObject.AddComponent<VehicleTurret>();
            Transform yaw = Child(turretRoot, "Yaw", Vector3.zero).transform;
            Visual(yaw, "Mount", SaveMesh(TurretMount()), bodyMaterials, Vector3.zero, Quaternion.identity);
            Transform pitch = Child(yaw, "Pitch", new Vector3(0f, 0.4f, 0f)).transform;
            Visual(pitch, "Gun", SaveMesh(TurretGun()), bodyMaterials, Vector3.zero, Quaternion.identity);
            Transform barrels = Child(pitch, "Barrels", new Vector3(0f, 0f, 0.55f)).transform;
            Visual(barrels, "Barrel Cluster", SaveMesh(TurretBarrels()), bodyMaterials, Vector3.zero, Quaternion.identity);
            Transform muzzle = Child(pitch, "Muzzle", new Vector3(0f, 0f, 1.65f)).transform;
            ParticleSystem flash = AddFlash(pitch, palette.flashYellow, 0.7f);
            AudioSource gunAudio = AddAudio(pitch.gameObject, AssetDatabase.LoadAssetAtPath<AudioClip>(ChaingunSoundPath), 0.55f, false);

            VehicleGun chaingun = pitch.gameObject.AddComponent<VehicleGun>();
            Set(chaingun, "muzzles", new Object[] { muzzle });
            Set(chaingun, "roundsPerSecond", 14f);
            Set(chaingun, "initialRoundsPerSecond", 5f);
            Set(chaingun, "spinUpTime", 0.6f);
            Set(chaingun, "aimCone", 4f);
            Set(chaingun, "spread", 0.8f);
            Set(chaingun, "damage", 1);
            Set(chaingun, "range", 250f);
            Set(chaingun, "impactEffect", AssetDatabase.LoadAssetAtPath<GameObject>(HitEffectPath));
            Set(chaingun, "tracerMaterial", palette.tracer);
            Set(chaingun, "tracerWidth", 0.07f);
            Set(chaingun, "fireAudio", gunAudio);
            Set(chaingun, "muzzleFlash", flash);
            Set(chaingun, "spinningPart", barrels);
            Set(chaingun, "spinningPartSpeed", 1500f);

            Set(turret, "yawPivot", yaw);
            Set(turret, "pitchPivot", pitch);
            Set(turret, "gun", chaingun);

            // The steering wheel, turned by the jeep as it steers.
            Vector3 column = new Vector3(0f, -0.42f, 0.9f).normalized;
            Transform steering = Child(model, "Steering Wheel", SteeringWheelCenter).transform;
            steering.localRotation = Quaternion.LookRotation(column, Vector3.up);
            Visual(steering, "Wheel", SaveMesh(SteeringWheel()), bodyMaterials, Vector3.zero, Quaternion.identity);
            Set(jeep, "steeringWheel", steering);

            // Seats. The player's body sits in them: each seat says where the hips, hands and feet
            // go, and where to step and hold on climbing in over the side.
            Transform seats = Child(root.transform, "Seats", Vector3.zero).transform;
            VehicleSeat driver = MakeSeat(seats, "Driver Seat", VehicleSeatRole.Driver, "drive", new Vector3(-0.42f, 1.02f, -0.05f), new Vector3(-2.0f, 0.1f, -0.15f), 2.2f,
                null, 2.6f, 8.5f);
            SitPose(driver, new Vector3(-0.42f, 1.02f, -0.18f), 10f,
                Hold(steering, "Driver Left Hand", RimPoint(-60f), WeaponGrip.HandRotation(RimTangent(-60f) * -1f, RimBack(-60f), true)),
                Hold(steering, "Driver Right Hand", RimPoint(60f), WeaponGrip.HandRotation(RimTangent(60f), RimBack(60f), false)),
                Hold(seats, "Driver Left Foot", new Vector3(-0.55f, 0.87f, 0.6f), Quaternion.Euler(-15f, 0f, 0f)),
                Hold(seats, "Driver Right Foot", new Vector3(-0.29f, 0.87f, 0.6f), Quaternion.Euler(-15f, 0f, 0f)));
            Boarding(driver, seats, new Vector3(-1.5f, 0f, -0.15f), new Vector3(-0.95f, 0.76f, -0.15f), new Vector3(-0.72f, 1.27f, -0.15f), 0.95f, 0.8f);

            VehicleSeat passenger = MakeSeat(seats, "Passenger Seat", VehicleSeatRole.Passenger, "ride in", new Vector3(0.42f, 1.02f, -0.05f), new Vector3(2.0f, 0.1f, -0.15f), 2.2f,
                null, 2.6f, 8.5f);
            SitPose(passenger, new Vector3(0.42f, 1.02f, -0.18f), 10f, null, null,
                Hold(seats, "Passenger Left Foot", new Vector3(0.28f, 0.87f, 0.56f), Quaternion.Euler(-5f, -6f, 0f)),
                Hold(seats, "Passenger Right Foot", new Vector3(0.56f, 0.87f, 0.56f), Quaternion.Euler(-5f, 6f, 0f)));
            Boarding(passenger, seats, new Vector3(1.5f, 0f, -0.15f), new Vector3(0.95f, 0.76f, -0.15f), new Vector3(0.72f, 1.27f, -0.15f), 0.95f, 0.8f);

            // The gunner stands in the bed and turns with the gun, hands on its spade grips; they
            // climb in over the tailgate from the tow hitch.
            VehicleSeat gunner = MakeSeat(seats, "Gunner Seat", VehicleSeatRole.Gunner, "man the gun of", new Vector3(0f, 1.05f, -2.05f), new Vector3(0f, 0.1f, -3.5f), 2.2f,
                turret, 3.6f, 7f);
            Transform gunnerAnchor = Child(yaw, "Gunner Stand", new Vector3(0f, -0.70f, -0.70f)).transform;
            Set(gunner, "posture", (int)SeatPosture.Standing);
            Set(gunner, "bodyAnchor", gunnerAnchor);
            Set(gunner, "leftHand", Hold(pitch, "Gunner Left Hand", new Vector3(-0.12f, -0.06f, -0.5f), WeaponGrip.HandRotation(Vector3.down, Vector3.left, true)));
            Set(gunner, "rightHand", Hold(pitch, "Gunner Right Hand", new Vector3(0.12f, -0.06f, -0.5f), WeaponGrip.HandRotation(Vector3.down, Vector3.right, false)));
            Boarding(gunner, seats, new Vector3(0f, 0f, -3.4f), new Vector3(0f, 0.80f, -2.6f), new Vector3(0f, 1.25f, -2.47f), 1.0f, 0.85f);

            // Headlights.
            Light[] headlights = new Light[2];
            for (int i = 0; i < 2; i++)
            {
                GameObject lightObject = Child(model, i == 0 ? "Headlight Left" : "Headlight Right", new Vector3(i == 0 ? -0.65f : 0.65f, 1.07f, 2.75f));
                lightObject.transform.localRotation = Quaternion.Euler(8f, 0f, 0f);
                Light light = lightObject.AddComponent<Light>();
                light.type = LightType.Spot;
                light.range = 35f;
                light.spotAngle = 70f;
                light.intensity = 8f;
                light.color = new Color(1f, 0.93f, 0.8f);
                light.shadows = LightShadows.None;
                headlights[i] = light;
            }

            // Collision: the body and wheel arches, and a roll cage box for when it rolls over.
            AddBox(root, new Vector3(0f, 1.12f, 0.12f), new Vector3(2.9f, 0.9f, 5.7f));
            AddBox(root, new Vector3(0f, 1.95f, 0.1f), new Vector3(1.6f, 0.7f, 1.5f));

            AudioSource engineAudio = AddAudio(root, engine, 0f, true);
            root.AddComponent<VehicleEngineAudio>();

            Set(jeep, "displayName", "Ridgeback");
            Set(jeep, "headlights", headlights);
            Set(jeep, "maxHealth", 45f);

            // Smoke and fire from the engine when damaged; a wreck when destroyed.
            VehicleWreck wreck = root.AddComponent<VehicleWreck>();
            AddDamageEffects(root, wreck, new Vector3(0f, 1.45f, 1.9f), new Vector3(0.9f, 0.2f, 0.8f));
            AddRidgebackWreck(root, wreck, model, turretRoot, wheels);
            SerializedObject so = new SerializedObject(jeep);
            SerializedProperty list = so.FindProperty("wheels");
            list.arraySize = 4;
            for (int i = 0; i < 4; i++)
            {
                SerializedProperty wheel = list.GetArrayElementAtIndex(i);
                bool front = wheels[i].front;
                wheel.FindPropertyRelative("steer").objectReferenceValue = steers[i];
                wheel.FindPropertyRelative("spin").objectReferenceValue = spins[i];
                wheel.FindPropertyRelative("front").boolValue = front;
                wheel.FindPropertyRelative("radius").floatValue = 0.79f;
                wheel.FindPropertyRelative("driven").boolValue = true;
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, RidgebackPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static Mesh RidgebackBody()
    {
        MeshKit k = new MeshKit(5);

        // The tub: floor with a bevelled underside, sides, back, raised bed and the walls of the cab.
        k.Hex(Paint,
            V(-0.70f, 0.62f, -2.55f), V(0.70f, 0.62f, -2.55f), V(0.70f, 0.62f, 1.25f), V(-0.70f, 0.62f, 1.25f),
            V(-0.82f, 0.86f, -2.55f), V(0.82f, 0.86f, -2.55f), V(0.82f, 0.86f, 1.25f), V(-0.82f, 0.86f, 1.25f));
        k.Box(Paint, V(-0.62f, 0.86f, -2.55f), V(0.62f, 1.25f, -2.38f));
        k.Box(Paint, V(-0.62f, 0.86f, -2.38f), V(0.62f, 1.05f, -0.62f));
        k.Box(Paint, V(-0.62f, 0.86f, -0.62f), V(0.62f, 1.42f, -0.48f));
        k.Box(Paint, V(-0.62f, 0.86f, 0.95f), V(0.62f, 1.25f, 1.05f));
        k.Box(Trim, V(-0.6f, 0.55f, -2.3f), V(0.6f, 0.63f, 2.5f));

        // Hood, sloping down to the nose, with a raised spine.
        k.Hex(Paint,
            V(-0.80f, 0.72f, 1.0f), V(0.80f, 0.72f, 1.0f), V(0.74f, 0.72f, 2.62f), V(-0.74f, 0.72f, 2.62f),
            V(-0.80f, 1.52f, 1.0f), V(0.80f, 1.52f, 1.0f), V(0.74f, 1.22f, 2.62f), V(-0.74f, 1.22f, 2.62f));
        k.Hex(Paint,
            V(-0.30f, 1.48f, 1.15f), V(0.30f, 1.48f, 1.15f), V(0.26f, 1.25f, 2.35f), V(-0.26f, 1.25f, 2.35f),
            V(-0.24f, 1.57f, 1.15f), V(0.24f, 1.57f, 1.15f), V(0.20f, 1.32f, 2.35f), V(-0.20f, 1.32f, 2.35f));

        // Grille, headlights and the push bar.
        k.Box(Trim, V(-0.54f, 0.78f, 2.6f), V(0.54f, 1.16f, 2.66f));
        for (int i = 0; i < 6; i++)
        {
            float x = -0.4f + i * 0.16f;
            k.Box(Trim, V(x - 0.025f, 0.8f, 2.66f), V(x + 0.025f, 1.14f, 2.7f));
        }
        for (int side = -1; side <= 1; side += 2)
        {
            k.Box(Headlight, V(side * 0.56f, 1.0f, 2.6f), V(side * 0.74f, 1.14f, 2.69f));
        }
        k.Box(Trim, V(-1.0f, 0.72f, 2.76f), V(1.0f, 0.9f, 2.92f));
        k.Box(Trim, V(-0.8f, 1.1f, 2.78f), V(0.8f, 1.2f, 2.9f));
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * 0.55f;
            k.Box(Trim, V(x - 0.05f, 0.72f, 2.78f), V(x + 0.05f, 1.2f, 2.9f));
            k.Box(Trim, V(x - 0.05f, 0.76f, 2.55f), V(x + 0.05f, 0.86f, 2.78f));
        }

        for (int side = -1; side <= 1; side += 2)
        {
            float s = side;
            // Cab sides.
            k.Box(Paint, V(s * 0.62f, 0.86f, -2.55f), V(s * 0.82f, 1.25f, 1.05f));
            // Front wing over the wheel, falling towards the nose.
            k.Hex(Paint,
                V(s * 0.80f, 1.52f, 1.12f), V(s * 1.50f, 1.46f, 1.12f), V(s * 1.50f, 1.26f, 2.92f), V(s * 0.80f, 1.26f, 2.92f),
                V(s * 0.80f, 1.66f, 1.12f), V(s * 1.50f, 1.60f, 1.12f), V(s * 1.50f, 1.40f, 2.92f), V(s * 0.80f, 1.40f, 2.92f));
            k.Box(Paint, V(s * 0.82f, 0.80f, 1.08f), V(s * 1.46f, 1.6f, 1.18f));
            // Lips down the outside of the wings, so they read as wheel arches.
            k.Hex(Paint,
                V(s * 1.44f, 1.30f, 1.12f), V(s * 1.52f, 1.30f, 1.12f), V(s * 1.52f, 1.06f, 2.92f), V(s * 1.44f, 1.06f, 2.92f),
                V(s * 1.44f, 1.52f, 1.12f), V(s * 1.52f, 1.52f, 1.12f), V(s * 1.52f, 1.28f, 2.92f), V(s * 1.44f, 1.28f, 2.92f));
            k.Hex(Paint,
                V(s * 1.44f, 1.24f, -1.02f), V(s * 1.52f, 1.24f, -1.02f), V(s * 1.52f, 1.18f, -2.82f), V(s * 1.44f, 1.18f, -2.82f),
                V(s * 1.44f, 1.44f, -1.02f), V(s * 1.52f, 1.44f, -1.02f), V(s * 1.52f, 1.38f, -2.82f), V(s * 1.44f, 1.38f, -2.82f));
            // Rear wing.
            k.Hex(Paint,
                V(s * 0.80f, 1.48f, -1.02f), V(s * 1.50f, 1.42f, -1.02f), V(s * 1.50f, 1.36f, -2.82f), V(s * 0.80f, 1.42f, -2.82f),
                V(s * 0.80f, 1.62f, -1.02f), V(s * 1.50f, 1.56f, -1.02f), V(s * 1.50f, 1.50f, -2.82f), V(s * 0.80f, 1.56f, -2.82f));
            k.Box(Paint, V(s * 0.82f, 0.80f, -1.10f), V(s * 1.46f, 1.56f, -1.0f));
            k.Box(Paint, V(s * 0.82f, 0.95f, -2.82f), V(s * 1.46f, 1.44f, -2.72f));
            // Step, tail light, storage box on the back.
            k.Box(Trim, V(s * 0.82f, 0.68f, -0.9f), V(s * 1.08f, 0.76f, 1.0f));
            k.Box(Taillight, V(s * 0.6f, 1.0f, -2.6f), V(s * 0.78f, 1.14f, -2.54f));
            k.Box(Trim, V(s * 0.12f, 0.9f, -2.78f), V(s * 0.5f, 1.38f, -2.56f));

            // Seats.
            float x = s * 0.42f;
            k.Box(Seat, V(x - 0.24f, 0.86f, -0.38f), V(x + 0.24f, 1.02f, 0.26f));
            k.Hex(Seat,
                V(x - 0.23f, 1.02f, -0.44f), V(x + 0.23f, 1.02f, -0.44f), V(x + 0.23f, 1.02f, -0.30f), V(x - 0.23f, 1.02f, -0.30f),
                V(x - 0.21f, 1.74f, -0.56f), V(x + 0.21f, 1.74f, -0.56f), V(x + 0.21f, 1.74f, -0.44f), V(x - 0.21f, 1.74f, -0.44f));

            // Windscreen frame (no glass) and the roll cage.
            k.Beam(Trim, V(s * 0.77f, 1.46f, 1.0f), V(s * 0.71f, 2.12f, 0.8f), 0.07f, 0.07f, Vector3.forward);
            k.Cylinder(Trim, V(s * 0.74f, 1.25f, -0.56f), V(s * 0.74f, 2.30f, -0.56f), 0.045f, 10);
            k.Cylinder(Trim, V(s * 0.74f, 2.30f, -0.56f), V(s * 0.71f, 2.12f, 0.80f), 0.04f, 10);
        }

        // Dashboard and the steering column (the wheel is a part of its own).
        k.Box(Trim, V(-0.78f, 1.25f, 0.92f), V(0.78f, 1.46f, 1.08f));
        Vector3 column = new Vector3(0f, -0.42f, 0.9f).normalized;
        k.Cylinder(Trim, SteeringWheelCenter + column * 0.03f, SteeringWheelCenter + column * 0.64f, 0.035f, 8);

        k.Beam(Trim, V(-0.72f, 2.12f, 0.80f), V(0.72f, 2.12f, 0.80f), 0.07f, 0.07f, Vector3.up);
        k.Cylinder(Trim, V(-0.74f, 2.30f, -0.56f), V(0.74f, 2.30f, -0.56f), 0.045f, 10);
        // Light bar on the cage.
        k.Box(Trim, V(-0.45f, 2.33f, -0.62f), V(0.45f, 2.43f, -0.50f));
        for (int i = 0; i < 4; i++)
        {
            float x = -0.36f + i * 0.24f;
            k.Box(Headlight, V(x - 0.08f, 2.35f, -0.50f), V(x + 0.08f, 2.41f, -0.485f));
        }

        // Gun pedestal and antenna.
        k.Cylinder(Trim, V(0f, 1.05f, -1.35f), V(0f, 1.11f, -1.35f), 0.34f, 16);
        k.Cylinder(Trim, V(0f, 1.05f, -1.35f), V(0f, 1.70f, -1.35f), 0.17f, 12);
        k.Cylinder(Trim, V(-0.72f, 1.25f, -2.45f), V(-0.72f, 1.35f, -2.45f), 0.04f, 8);
        k.Cylinder(Trim, V(-0.72f, 1.35f, -2.45f), V(-0.72f, 3.3f, -2.45f), 0.015f, 6, true, true, 0.008f);
        k.Box(Trim, V(-0.08f, 0.70f, -2.68f), V(0.08f, 0.80f, -2.5f));

        return k.Build("Ridgeback Body");
    }

    static Mesh RidgebackWheel()
    {
        MeshKit k = new MeshKit(2);
        k.Tread(0, Vector3.zero, Vector3.right, 0.79f, 0.035f, 0.52f, 32);
        k.Cylinder(1, V(0.24f, 0f, 0f), V(0.27f, 0f, 0f), 0.5f, 20);
        k.Cylinder(1, V(0.26f, 0f, 0f), V(0.29f, 0f, 0f), 0.36f, 16);
        k.Cylinder(1, V(0.29f, 0f, 0f), V(0.35f, 0f, 0f), 0.13f, 10, true, false, 0.1f);
        k.Cylinder(1, V(-0.27f, 0f, 0f), V(-0.24f, 0f, 0f), 0.3f, 12);
        for (int i = 0; i < 6; i++)
        {
            float angle = i * Mathf.PI / 3f;
            k.BoxCentered(1, new Vector3(0.3f, Mathf.Cos(angle) * 0.24f, Mathf.Sin(angle) * 0.24f), new Vector3(0.04f, 0.06f, 0.06f));
        }
        return k.Build("Ridgeback Wheel");
    }

    static Mesh TurretMount()
    {
        MeshKit k = new MeshKit(5);
        k.Cylinder(Trim, V(0f, 0f, 0f), V(0f, 0.1f, 0f), 0.30f, 16);
        for (int side = -1; side <= 1; side += 2)
            k.Box(Trim, V(side * 0.20f, 0.05f, -0.12f), V(side * 0.28f, 0.48f, 0.12f));
        k.Cylinder(Trim, V(-0.3f, 0.4f, 0f), V(0.3f, 0.4f, 0f), 0.05f, 8);
        return k.Build("Ridgeback Turret Mount");
    }

    static Mesh TurretGun()
    {
        MeshKit k = new MeshKit(5);
        k.Box(Trim, V(-0.16f, -0.15f, -0.42f), V(0.16f, 0.14f, 0.55f));
        k.Hex(Paint,
            V(-0.15f, 0.14f, -0.4f), V(0.15f, 0.14f, -0.4f), V(0.15f, 0.14f, 0.5f), V(-0.15f, 0.14f, 0.5f),
            V(-0.12f, 0.21f, -0.36f), V(0.12f, 0.21f, -0.36f), V(0.12f, 0.19f, 0.45f), V(-0.12f, 0.19f, 0.45f));
        k.Box(Paint, V(-0.44f, -0.22f, -0.28f), V(-0.17f, 0.10f, 0.18f));
        k.Box(Trim, V(-0.18f, -0.02f, -0.12f), V(-0.15f, 0.08f, 0.05f));
        for (int side = -1; side <= 1; side += 2)
            k.Cylinder(Trim, V(side * 0.12f, -0.16f, -0.5f), V(side * 0.12f, 0.04f, -0.5f), 0.03f, 8);
        k.Box(Trim, V(-0.14f, -0.05f, -0.48f), V(0.14f, -0.01f, -0.42f));
        // Armour plate in front of the gunner.
        k.Hex(Paint,
            V(-0.46f, -0.12f, 0.24f), V(0.46f, -0.12f, 0.24f), V(0.46f, -0.12f, 0.30f), V(-0.46f, -0.12f, 0.30f),
            V(-0.40f, 0.46f, 0.16f), V(0.40f, 0.46f, 0.16f), V(0.40f, 0.46f, 0.22f), V(-0.40f, 0.46f, 0.22f));
        return k.Build("Ridgeback Turret Gun");
    }

    static Mesh TurretBarrels()
    {
        MeshKit k = new MeshKit(5);
        for (int i = 0; i < 3; i++)
        {
            float angle = i * Mathf.PI * 2f / 3f;
            Vector3 offset = new Vector3(Mathf.Cos(angle) * 0.075f, Mathf.Sin(angle) * 0.075f, 0f);
            k.Cylinder(Trim, offset, offset + V(0f, 0f, 1.05f), 0.035f, 8);
        }
        k.Cylinder(Trim, V(0f, 0f, -0.05f), V(0f, 0f, 1.0f), 0.03f, 6);
        k.Cylinder(Trim, V(0f, 0f, 0.18f), V(0f, 0f, 0.24f), 0.13f, 12);
        k.Cylinder(Trim, V(0f, 0f, 0.86f), V(0f, 0f, 0.92f), 0.12f, 12);
        return k.Build("Ridgeback Turret Barrels");
    }

    // The steering wheel, in its own space: the rim round the Z axis, which points away from the
    // driver.
    static readonly Vector3 SteeringWheelCenter = new Vector3(-0.42f, 1.42f, 0.36f);
    const float SteeringWheelRadius = 0.19f;

    static Mesh SteeringWheel()
    {
        MeshKit k = new MeshKit(5);
        k.Ring(Trim, Vector3.zero, Vector3.forward, SteeringWheelRadius, 0.025f, 24, 6);
        k.Cylinder(Trim, V(0f, 0f, -0.025f), V(0f, 0f, 0.04f), 0.05f, 10);
        k.Beam(Trim, V(-0.04f, 0f, 0f), V(-SteeringWheelRadius, 0f, 0f), 0.035f, 0.015f, Vector3.forward);
        k.Beam(Trim, V(0.04f, 0f, 0f), V(SteeringWheelRadius, 0f, 0f), 0.035f, 0.015f, Vector3.forward);
        k.Beam(Trim, V(0f, -0.04f, 0f), V(0f, -SteeringWheelRadius, 0f), 0.035f, 0.015f, Vector3.forward);
        k.Disc(Paint, V(0f, 0f, -0.026f), Vector3.back, 0.04f, 10);
        return k.Build("Ridgeback Steering Wheel");
    }

    // A point on the rim, by its angle clockwise from the top as the driver sees it.
    static Vector3 RimPoint(float degrees)
    {
        float a = degrees * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0f) * SteeringWheelRadius;
    }

    // The rim's clockwise direction there, and the way the back of a hand holding it faces:
    // towards the driver and a little outwards.
    static Vector3 RimTangent(float degrees)
    {
        float a = degrees * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(a), -Mathf.Sin(a), 0f);
    }

    static Vector3 RimBack(float degrees) => RimPoint(degrees) / SteeringWheelRadius * 0.4f + Vector3.back;

    // ---------- Stingray

    const int Hull = 0, Underside = 1, Canopy = 2, Glow = 3;

    static void BuildStingray(Palette palette, AudioClip engine, VehicleProjectile bolt, VehicleProjectile bomb)
    {
        GameObject root = new GameObject("Stingray");
        try
        {
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.mass = 3000f;
            FlyerVehicle flyer = root.AddComponent<FlyerVehicle>();

            Transform model = Child(root.transform, "Model", Vector3.zero).transform;
            Material[] materials = { palette.hull, palette.underside, palette.canopy, palette.glow };
            Visual(model, "Body", SaveMesh(StingrayBody()), materials, Vector3.zero, Quaternion.identity);

            Mesh glowMesh = SaveMesh(EngineGlowMesh());
            Renderer[] glows = new Renderer[2];
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f;
                glows[i] = Visual(model, i == 0 ? "Engine Glow Left" : "Engine Glow Right", glowMesh, new[] { palette.engineGlow },
                    new Vector3(side * 2.62f, 0.36f, -1.36f), Quaternion.identity);
            }
            GameObject lightObject = Child(model, "Engine Light", new Vector3(0f, 0.6f, -1.8f));
            Light engineLight = lightObject.AddComponent<Light>();
            engineLight.type = LightType.Point;
            engineLight.range = 7f;
            engineLight.color = new Color(0.3f, 0.9f, 1f);
            engineLight.intensity = 0f;
            engineLight.shadows = LightShadows.None;

            // Guns: twin cannons under the nose and a bomb tube under the belly. The shots turn
            // towards the crosshair's aim point within each gun's aim cone.
            Transform guns = Child(root.transform, "Guns", Vector3.zero).transform;
            Transform muzzleLeft = Child(guns, "Plasma Muzzle Left", new Vector3(-0.32f, 0.6f, 2.35f)).transform;
            Transform muzzleRight = Child(guns, "Plasma Muzzle Right", new Vector3(0.32f, 0.6f, 2.35f)).transform;
            Transform bombMuzzle = Child(guns, "Bomb Muzzle", new Vector3(0f, 0.42f, 1.08f)).transform;

            VehicleGun plasma = guns.gameObject.AddComponent<VehicleGun>();
            Set(plasma, "muzzles", new Object[] { muzzleLeft, muzzleRight });
            Set(plasma, "roundsPerSecond", 8f);
            Set(plasma, "initialRoundsPerSecond", 8f);
            Set(plasma, "aimCone", 12f);
            Set(plasma, "spread", 0.4f);
            Set(plasma, "projectilePrefab", bolt);
            Set(plasma, "muzzleFlash", AddFlash(guns, palette.flashCyan, 0.55f));
            Set(plasma, "fireAudio", AddAudio(muzzleLeft.gameObject, AssetDatabase.LoadAssetAtPath<AudioClip>(PlasmaSoundPath), 0.45f, false));

            GameObject bombObject = Child(guns, "Bomb Launcher", Vector3.zero);
            VehicleGun bombLauncher = bombObject.AddComponent<VehicleGun>();
            Set(bombLauncher, "muzzles", new Object[] { bombMuzzle });
            Set(bombLauncher, "roundsPerSecond", 0.7f);
            Set(bombLauncher, "initialRoundsPerSecond", 0.7f);
            Set(bombLauncher, "aimCone", 20f);
            Set(bombLauncher, "spread", 0f);
            Set(bombLauncher, "projectilePrefab", bomb);
            Set(bombLauncher, "fireAudio", AddAudio(bombMuzzle.gameObject, AssetDatabase.LoadAssetAtPath<AudioClip>(BombSoundPath), 0.7f, false));

            // The canopy swings open to the right on a hinge along its edge; the pilot climbs in
            // from the left wing and sits low and leaning back, hands on two side sticks.
            Transform canopy = Child(model, "Canopy", CanopyHinge).transform;
            Visual(canopy, "Glass", SaveMesh(StingrayCanopy()), materials, Vector3.zero, Quaternion.identity);
            Transform seats = Child(root.transform, "Seats", Vector3.zero).transform;
            VehicleSeat pilot = MakeSeat(seats, "Pilot Seat", VehicleSeatRole.Driver, "fly", new Vector3(0f, 1.3f, -0.4f), new Vector3(-1.2f, 0.1f, -1.9f), 3f,
                null, 2.4f, 11f);
            SitPose(pilot, new Vector3(0f, PilotCushion, -0.42f), 28f,
                Hold(seats, "Pilot Left Hand", new Vector3(-StickX, StickGripY, StickZ), WeaponGrip.HandRotation(Vector3.down, Vector3.left, true)),
                Hold(seats, "Pilot Right Hand", new Vector3(StickX, StickGripY, StickZ), WeaponGrip.HandRotation(Vector3.down, Vector3.right, false)),
                Hold(seats, "Pilot Left Foot", new Vector3(-0.13f, CockpitFloor, 0.36f), Quaternion.Euler(-10f, 0f, 0f)),
                Hold(seats, "Pilot Right Foot", new Vector3(0.13f, CockpitFloor, 0.36f), Quaternion.Euler(-10f, 0f, 0f)));
            Boarding(pilot, seats, new Vector3(-1.15f, 0f, -1.8f), new Vector3(-0.95f, 1.15f, -0.85f), new Vector3(-0.45f, 1.64f, -0.6f), 1.2f, 0.95f);
            Set(pilot, "hatch", canopy);
            Set(pilot, "hatchOpenRotation", new Vector3(0f, 0f, -80f));
            Set(pilot, "hatchTime", 0.45f);

            // Collision.
            AddCapsule(root, new Vector3(0f, 1.02f, -0.2f), 0.65f, 5.4f);
            AddCapsule(root, new Vector3(-2.62f, 0.36f, 0.1f), 0.3f, 2.9f);
            AddCapsule(root, new Vector3(2.62f, 0.36f, 0.1f), 0.3f, 2.9f);
            AddBox(root, new Vector3(-1.55f, 0.95f, -0.15f), new Vector3(1.9f, 0.4f, 1.6f));
            AddBox(root, new Vector3(1.55f, 0.95f, -0.15f), new Vector3(1.9f, 0.4f, 1.6f));
            AddBox(root, new Vector3(0f, 1.75f, -0.2f), new Vector3(0.85f, 0.5f, 2.2f));

            AddAudio(root, engine, 0f, true);
            root.AddComponent<VehicleEngineAudio>();

            Set(flyer, "displayName", "Stingray");
            Set(flyer, "primaryGun", plasma);
            Set(flyer, "secondaryGun", bombLauncher);
            Set(flyer, "engineGlows", glows);
            Set(flyer, "engineLight", engineLight);
            Set(flyer, "maxHealth", 30f);

            VehicleWreck wreck = root.AddComponent<VehicleWreck>();
            AddDamageEffects(root, wreck, new Vector3(0f, 1.1f, -2.2f), new Vector3(0.6f, 0.2f, 0.5f));
            AddStingrayWreck(root, wreck, model, guns);

            PrefabUtility.SaveAsPrefabAsset(root, StingrayPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // With tip given, the right wing's outer panel and engine pod go into tip instead (the wreck
    // loses them).
    static Mesh StingrayBody(MeshKit tip = null)
    {
        MeshKit k = new MeshKit(4);

        // Fuselage, flattened underneath, with the cockpit opening cut in its top under the
        // canopy: the two top strips of the shell between the cockpit's back and front.
        MeshKit.Section[] fuselage =
        {
            new MeshKit.Section(-3.0f, 1.20f, 0.05f, 0.05f),
            new MeshKit.Section(-2.7f, 1.18f, 0.30f, 0.28f),
            new MeshKit.Section(-2.1f, 1.12f, 0.58f, 0.50f),
            new MeshKit.Section(-1.2f, 1.05f, 0.80f, 0.66f),
            new MeshKit.Section(CockpitBack, 1.0455f, 0.809f, 0.666f),
            new MeshKit.Section(-0.2f, 1.02f, 0.86f, 0.70f),
            new MeshKit.Section(CockpitFront, 0.98f, 0.76f, 0.60f),
            new MeshKit.Section(1.6f, 0.93f, 0.55f, 0.44f),
            new MeshKit.Section(2.2f, 0.88f, 0.30f, 0.25f),
            new MeshKit.Section(2.6f, 0.85f, 0.05f, 0.05f),
        };
        k.Loft(fuselage, 20, Hull, Underside, 0.78f, null,
            quad => quad.z > CockpitBack && quad.z < CockpitFront && quad.y > 1.4f && Mathf.Abs(quad.x) < 0.25f);
        Cockpit(k, new[] { fuselage[4], fuselage[5], fuselage[6] });

        for (int side = -1; side <= 1; side += 2)
        {
            float s = side;
            MeshKit outer = tip != null && side > 0 ? tip : k;
            // Gull wings: rising from the body, then bending down to the pods. Swept forward.
            Wing(k, s, 0.62f, -1.25f, 0.55f, 1.02f, 0.20f, 1.65f, -0.85f, 0.75f, 1.14f, 0.14f);
            Wing(outer, s, 1.65f, -0.85f, 0.75f, 1.14f, 0.14f, 2.45f, -0.45f, 0.85f, 0.56f, 0.10f);
            k.Beam(Glow, V(s * 0.75f, 1.13f, 0.40f), V(s * 1.62f, 1.22f, 0.62f), 0.06f, 0.02f, Vector3.up);
            outer.Beam(Glow, V(s * 1.62f, 1.22f, 0.62f), V(s * 2.40f, 0.62f, 0.74f), 0.06f, 0.02f, Vector3.up);

            // Engine pods on the wingtips.
            outer.Loft(new[]
            {
                new MeshKit.Section(-1.35f, 0f, 0.18f, 0.18f),
                new MeshKit.Section(-1.15f, 0f, 0.25f, 0.25f),
                new MeshKit.Section(-0.5f, 0f, 0.30f, 0.30f),
                new MeshKit.Section(0.4f, 0f, 0.29f, 0.29f),
                new MeshKit.Section(1.1f, 0f, 0.21f, 0.21f),
                new MeshKit.Section(1.45f, 0f, 0.10f, 0.10f),
                new MeshKit.Section(1.6f, 0f, 0.02f, 0.02f),
            }, 14, Hull, Underside, 1f, new Vector3(s * 2.62f, 0.36f, 0f));
            outer.Hex(Hull,
                V(s * 2.60f, 0.6f, -1.25f), V(s * 2.66f, 0.6f, -1.25f), V(s * 2.66f, 0.6f, -0.55f), V(s * 2.60f, 0.6f, -0.55f),
                V(s * 2.74f, 0.98f, -1.4f), V(s * 2.78f, 0.98f, -1.4f), V(s * 2.78f, 0.98f, -1.05f), V(s * 2.74f, 0.98f, -1.05f));

            // Canted tail fins with glowing leading edges.
            k.Hex(Hull,
                V(s * 0.22f, 1.5f, -2.45f), V(s * 0.28f, 1.5f, -2.45f), V(s * 0.28f, 1.5f, -1.5f), V(s * 0.22f, 1.5f, -1.5f),
                V(s * 0.60f, 2.2f, -2.8f), V(s * 0.65f, 2.2f, -2.8f), V(s * 0.65f, 2.2f, -2.25f), V(s * 0.60f, 2.2f, -2.25f));
            k.Beam(Glow, V(s * 0.25f, 1.52f, -1.5f), V(s * 0.63f, 2.2f, -2.25f), 0.04f, 0.04f, Vector3.right);

            // Gill vents behind the canopy.
            for (int i = 0; i < 3; i++)
            {
                float z = -1.75f + i * 0.3f;
                k.Beam(Glow, V(s * 0.76f, 1.02f, z), V(s * 0.70f, 1.32f, z - 0.12f), 0.04f, 0.05f, Vector3.right * s);
            }

            // Twin plasma cannons under the nose.
            k.Box(Underside, V(s * 0.22f, 0.52f, 1.0f), V(s * 0.42f, 0.72f, 1.8f));
            Vector3 start = V(s * 0.32f, 0.6f, 1.7f);
            Vector3 direction = Vector3.forward;
            k.Cylinder(Underside, start, start + direction * 0.6f, 0.06f, 10);
            k.Cylinder(Glow, start + direction * 0.56f, start + direction * 0.64f, 0.065f, 10);
        }

        // Bomb tube under the belly.
        k.Cylinder(Underside, V(0f, 0.42f, 0.0f), V(0f, 0.42f, 1.0f), 0.12f, 12);
        k.Cylinder(Glow, V(0f, 0.42f, 0.98f), V(0f, 0.42f, 1.04f), 0.125f, 12);

        return k.Build("Stingray Body");
    }

    // The cockpit: z range of the opening, the floor, the seat cushion and the side sticks.
    const float CockpitBack = -1.05f, CockpitFront = 0.8f, CockpitFloor = 0.74f, PilotCushion = 0.9f;
    const float StickX = 0.28f, StickGripY = 1.18f, StickZ = -0.18f;
    static readonly Vector3 CanopyHinge = new Vector3(0.36f, 1.64f, -0.1f);

    // Walls and floor of the cockpit tub, down from the edges of the opening (the fuselage shell's
    // ring vertices at 72 and 108 degrees), with the seat and sticks.
    static void Cockpit(MeshKit k, MeshKit.Section[] sections)
    {
        float edgeX = Mathf.Cos(72f * Mathf.Deg2Rad), edgeY = Mathf.Sin(72f * Mathf.Deg2Rad);
        const float floorHalfWidth = 0.40f;
        Vector3 Edge(MeshKit.Section section, float side) => section.center + new Vector3(side * edgeX * section.rx, edgeY * section.ry, 0f);
        Vector3 Floor(MeshKit.Section section, float side) => new Vector3(side * floorHalfWidth, CockpitFloor, section.center.z);

        for (int side = -1; side <= 1; side += 2)
        {
            for (int i = 0; i < sections.Length - 1; i++)
            {
                float z = (sections[i].center.z + sections[i + 1].center.z) * 0.5f;
                k.Face(Underside, V(side * 3f, 1.2f, z), Edge(sections[i], side), Edge(sections[i + 1], side), Floor(sections[i + 1], side), Floor(sections[i], side));
            }
        }
        MeshKit.Section back = sections[0], front = sections[sections.Length - 1];
        k.Face(Underside, V(0f, 1.2f, -4f), Edge(back, -1f), back.center + Vector3.up * back.ry, Edge(back, 1f), Floor(back, 1f), Floor(back, -1f));
        k.Face(Underside, V(0f, 1.2f, 4f), Edge(front, -1f), front.center + Vector3.up * front.ry, Edge(front, 1f), Floor(front, 1f), Floor(front, -1f));
        k.Face(Underside, V(0f, 0f, 0f), Floor(back, -1f), Floor(back, 1f), Floor(front, 1f), Floor(front, -1f));

        // Seat, leaning back.
        k.Box(Underside, V(-0.2f, CockpitFloor, -0.62f), V(0.2f, PilotCushion, -0.02f));
        k.Hex(Hull,
            V(-0.2f, PilotCushion, -0.7f), V(0.2f, PilotCushion, -0.7f), V(0.2f, PilotCushion, -0.58f), V(-0.2f, PilotCushion, -0.58f),
            V(-0.18f, 1.55f, -1.02f), V(0.18f, 1.55f, -1.02f), V(0.18f, 1.55f, -0.92f), V(-0.18f, 1.55f, -0.92f));
        k.Beam(Glow, V(-0.12f, 1.0f, -0.69f), V(-0.12f, 1.5f, -0.96f), 0.02f, 0.01f, Vector3.forward);
        k.Beam(Glow, V(0.12f, 1.0f, -0.69f), V(0.12f, 1.5f, -0.96f), 0.02f, 0.01f, Vector3.forward);

        // Side consoles with a stick each.
        for (int side = -1; side <= 1; side += 2)
        {
            k.Box(Underside, V(side * 0.24f, CockpitFloor, StickZ - 0.25f), V(side * 0.37f, 0.98f, StickZ + 0.2f));
            k.Cylinder(Hull, V(side * StickX, 0.98f, StickZ), V(side * StickX, StickGripY + 0.09f, StickZ), 0.016f, 8);
            k.Cylinder(Underside, V(side * StickX, StickGripY - 0.06f, StickZ), V(side * StickX, StickGripY + 0.06f, StickZ), 0.021f, 8);
            k.Box(Glow, V(side * StickX - 0.012f, StickGripY + 0.09f, StickZ - 0.012f), V(side * StickX + 0.012f, StickGripY + 0.105f, StickZ + 0.012f));
        }
    }

    // The canopy, a bubble with a flat underside, around its hinge.
    static Mesh StingrayCanopy()
    {
        MeshKit k = new MeshKit(4);
        k.Loft(new[]
        {
            new MeshKit.Section(-1.35f, 1.62f, 0.05f, 0.03f),
            new MeshKit.Section(-1.0f, 1.66f, 0.34f, 0.22f),
            new MeshKit.Section(-0.3f, 1.70f, 0.44f, 0.32f),
            new MeshKit.Section(0.4f, 1.62f, 0.40f, 0.28f),
            new MeshKit.Section(0.9f, 1.50f, 0.26f, 0.18f),
            new MeshKit.Section(1.15f, 1.42f, 0.05f, 0.03f),
        }, 16, Canopy, Canopy, 0.2f, -CanopyHinge);
        return k.Build("Stingray Canopy");
    }

    // One panel of a wing between an inner and an outer chord (x, trailing z, leading z, height, thickness).
    static void Wing(MeshKit k, float s, float x0, float trail0, float lead0, float y0, float t0, float x1, float trail1, float lead1, float y1, float t1)
    {
        Vector3[] c =
        {
            V(s * x0, y0 - t0 * 0.5f, trail0), V(s * x0, y0 - t0 * 0.5f, lead0), V(s * x1, y1 - t1 * 0.5f, lead1), V(s * x1, y1 - t1 * 0.5f, trail1),
            V(s * x0, y0 + t0 * 0.5f, trail0), V(s * x0, y0 + t0 * 0.5f, lead0), V(s * x1, y1 + t1 * 0.5f, lead1), V(s * x1, y1 + t1 * 0.5f, trail1),
        };
        Vector3 inside = Vector3.zero;
        foreach (Vector3 corner in c) inside += corner;
        inside /= 8f;
        k.Face(Underside, inside, c[0], c[1], c[2], c[3]);
        k.Face(Hull, inside, c[4], c[5], c[6], c[7]);
        k.Face(Hull, inside, c[0], c[1], c[5], c[4]);
        k.Face(Hull, inside, c[1], c[2], c[6], c[5]);
        k.Face(Hull, inside, c[2], c[3], c[7], c[6]);
        k.Face(Hull, inside, c[3], c[0], c[4], c[7]);
    }

    static Mesh EngineGlowMesh()
    {
        MeshKit k = new MeshKit(1);
        k.Disc(0, Vector3.zero, Vector3.back, 0.17f, 16);
        k.Cylinder(0, V(0f, 0f, 0.0f), V(0f, 0f, -0.12f), 0.08f, 12, true, false, 0.02f);
        return k.Build("Stingray Engine Glow");
    }

    static void AddEllipsoid(MeshKit k, Vector3 center, Vector3 radii, int segments, int rings, int submesh)
    {
        MeshKit.Section[] sections = new MeshKit.Section[rings + 1];
        for (int i = 0; i <= rings; i++)
        {
            float t = -1f + 2f * i / rings;
            float r = Mathf.Sqrt(Mathf.Max(0.0004f, 1f - t * t));
            sections[i] = new MeshKit.Section(center + new Vector3(0f, 0f, t * radii.z), radii.x * r, radii.y * r);
        }
        k.Loft(sections, segments, submesh, submesh);
    }

    static Mesh Ellipsoid(string name, Vector3 center, Vector3 radii, int segments, int rings, int submesh)
    {
        MeshKit k = new MeshKit(1);
        AddEllipsoid(k, center, radii, segments, rings, submesh);
        return k.Build(name);
    }

    // ---------- projectiles

    static GameObject BuildBolt(Palette palette, Mesh sphere)
    {
        GameObject root = new GameObject("Plasma Bolt");
        try
        {
            VehicleProjectile projectile = root.AddComponent<VehicleProjectile>();
            Set(projectile, "speed", 110f);
            Set(projectile, "gravityScale", 0f);
            Set(projectile, "lifetime", 3f);
            Set(projectile, "directDamage", 1);
            Set(projectile, "hitRadius", 0.12f);
            Set(projectile, "impactEffect", AssetDatabase.LoadAssetAtPath<GameObject>(HitEffectPath));
            Set(projectile, "impactEffectLifetime", 2f);
            Renderer glow = Visual(root.transform, "Glow", sphere, new[] { palette.bolt }, Vector3.zero, Quaternion.identity);
            glow.transform.localScale = new Vector3(0.16f, 0.16f, 0.75f);
            NoShadows(glow);
            AddTrail(root, palette.bolt, 0.1f, 0.18f);
            return PrefabUtility.SaveAsPrefabAsset(root, BoltPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static GameObject BuildBomb(Palette palette, Mesh sphere)
    {
        GameObject root = new GameObject("Fuel Bomb");
        try
        {
            VehicleProjectile projectile = root.AddComponent<VehicleProjectile>();
            Set(projectile, "speed", 55f);
            Set(projectile, "gravityScale", 0.35f);
            Set(projectile, "lifetime", 6f);
            Set(projectile, "directDamage", 2);
            Set(projectile, "hitRadius", 0.25f);
            Set(projectile, "explosionRadius", 5f);
            Set(projectile, "explosionDamage", 6);
            Set(projectile, "explosionDamagesPlayer", false);
            string explosionPath = AssetDatabase.GUIDToAssetPath(RocketExplosionGuid);
            Set(projectile, "impactEffect", AssetDatabase.LoadAssetAtPath<GameObject>(explosionPath));
            Set(projectile, "impactEffectLifetime", 5f);
            Renderer glow = Visual(root.transform, "Glow", sphere, new[] { palette.bomb }, Vector3.zero, Quaternion.identity);
            glow.transform.localScale = new Vector3(0.45f, 0.45f, 0.7f);
            NoShadows(glow);
            AddTrail(root, palette.bomb, 0.35f, 0.45f);
            Light light = root.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 7f;
            light.intensity = 5f;
            light.color = new Color(1f, 0.3f, 0.85f);
            light.shadows = LightShadows.None;
            return PrefabUtility.SaveAsPrefabAsset(root, BombPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static void AddTrail(GameObject target, Material material, float time, float width)
    {
        TrailRenderer trail = target.AddComponent<TrailRenderer>();
        trail.sharedMaterial = material;
        trail.time = time;
        trail.startWidth = width;
        trail.endWidth = 0f;
        trail.minVertexDistance = 0.2f;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
    }

    // ---------- engine sounds (made here: the project has none)

    static float JeepEngineSignal(float t, System.Random random, float[] noisePhases)
    {
        // A low firing note with harmonics, pulsing like cylinders, plus rumble. Every
        // frequency is a multiple of 0.5 Hz so the 2-second clip loops without a click.
        const float f = 40f;
        float saw = 2f * (f * t - Mathf.Floor(f * t + 0.5f));
        float tone = 0.55f * saw + 0.35f * Mathf.Sin(2f * Mathf.PI * 2f * f * t + 0.3f) + 0.2f * Mathf.Sin(2f * Mathf.PI * 3f * f * t + 1.1f);
        float pulse = 0.65f + 0.35f * Mathf.Sin(2f * Mathf.PI * (f * 0.5f) * t);
        return pulse * tone + 0.35f * Noise(t, noisePhases, 60f, 0.5f);
    }

    static float FlyerEngineSignal(float t, System.Random random, float[] noisePhases)
    {
        float hum = 0.5f * Mathf.Sin(2f * Mathf.PI * 85f * t) + 0.3f * Mathf.Sin(2f * Mathf.PI * 170f * t) + 0.15f * Mathf.Sin(2f * Mathf.PI * 255f * t);
        float whine = 0.1f * Mathf.Sin(2f * Mathf.PI * 1240f * t) * (0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * 3f * t));
        float tremolo = 0.85f + 0.15f * Mathf.Sin(2f * Mathf.PI * 6f * t);
        return tremolo * hum + whine + 0.45f * Noise(t, noisePhases, 300f, 1.5f);
    }

    // Noise that loops: many sines at multiples of 0.5 Hz with random phases.
    static float Noise(float t, float[] phases, float lowest, float spacing)
    {
        float sum = 0f;
        for (int i = 0; i < phases.Length; i++)
        {
            float frequency = lowest + i * spacing;
            sum += Mathf.Sin(2f * Mathf.PI * frequency * t + phases[i]) / Mathf.Sqrt(frequency / lowest);
        }
        return sum / Mathf.Sqrt(phases.Length);
    }

    static AudioClip WriteSound(string name, System.Func<float, System.Random, float[], float> signal)
    {
        const int rate = 44100;
        const float seconds = 2f;
        int count = (int)(rate * seconds);
        System.Random random = new System.Random(name.GetHashCode());
        float[] phases = new float[400];
        for (int i = 0; i < phases.Length; i++) phases[i] = (float)(random.NextDouble() * Mathf.PI * 2f);

        float[] samples = new float[count];
        float peak = 0.0001f;
        for (int i = 0; i < count; i++)
        {
            samples[i] = signal(i / (float)rate, random, phases);
            peak = Mathf.Max(peak, Mathf.Abs(samples[i]));
        }

        string path = $"{AudioFolder}/{name}.wav";
        using (BinaryWriter writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + count * 2);
            writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(rate);
            writer.Write(rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            writer.Write(count * 2);
            foreach (float sample in samples) writer.Write((short)Mathf.Clamp(sample / peak * 0.8f * 32767f, -32767f, 32767f));
        }
        AssetDatabase.ImportAsset(path);
        return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
    }

    // ---------- helpers

    static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    static Mesh SaveMesh(Mesh mesh)
    {
        string path = $"{MeshFolder}/{mesh.name}.asset";
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing)
        {
            existing.Clear();
            EditorUtility.CopySerialized(mesh, existing);
            Object.DestroyImmediate(mesh);
            EditorUtility.SetDirty(existing);
            return existing;
        }
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    static GameObject Child(Transform parent, string name, Vector3 localPosition)
    {
        GameObject child = new GameObject(name);
        if (parent) child.transform.SetParent(parent, false);
        child.transform.localPosition = localPosition;
        return child;
    }

    static Renderer Visual(Transform parent, string name, Mesh mesh, Material[] materials, Vector3 localPosition, Quaternion localRotation)
    {
        GameObject visual = Child(parent, name, localPosition);
        visual.transform.localRotation = localRotation;
        visual.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = visual.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = materials;
        return renderer;
    }

    static void NoShadows(Renderer renderer)
    {
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    static VehicleSeat MakeSeat(Transform parent, string name, VehicleSeatRole role, string verb, Vector3 position, Vector3 exit, float reach,
        VehicleTurret turret, float pivotHeight, float distance)
    {
        GameObject seatObject = Child(parent, name, position);
        Transform exitPoint = Child(parent, name + " Exit", exit).transform;
        VehicleSeat seat = seatObject.AddComponent<VehicleSeat>();
        Set(seat, "role", (int)role);
        Set(seat, "enterVerb", verb);
        Set(seat, "exitPoint", exitPoint);
        Set(seat, "enterRadius", reach);
        Set(seat, "turret", turret);
        Set(seat, "cameraPivotHeight", pivotHeight);
        Set(seat, "cameraDistance", distance);
        return seat;
    }

    // A point the rider's body holds or stands on.
    static Transform Hold(Transform parent, string name, Vector3 position, Quaternion rotation)
    {
        Transform point = Child(parent, name, position).transform;
        point.localRotation = rotation;
        return point;
    }

    // Where a sitting rider's hips go (the top of the cushion, under the hips), how far they lean
    // back, and what they hold and put their feet on (empty: hands on the knees, feet forwards).
    static void SitPose(VehicleSeat seat, Vector3 cushion, float recline, Transform leftHand, Transform rightHand, Transform leftFoot, Transform rightFoot)
    {
        Set(seat, "posture", (int)SeatPosture.Sitting);
        Set(seat, "bodyAnchor", Child(seat.transform.parent, seat.name + " Cushion", cushion).transform);
        Set(seat, "recline", recline);
        Set(seat, "leftHand", leftHand);
        Set(seat, "rightHand", rightHand);
        Set(seat, "leftFoot", leftFoot);
        Set(seat, "rightFoot", rightFoot);
    }

    // Getting in: where the rider stands beside the vehicle (the ground is found below it), the
    // foothold they step up on and the edge they hold while swinging in.
    static void Boarding(VehicleSeat seat, Transform parent, Vector3 stand, Vector3 step, Vector3 grab, float inTime, float outTime)
    {
        Set(seat, "standPoint", Child(parent, seat.name + " Stand", stand).transform);
        Set(seat, "stepPoint", Child(parent, seat.name + " Step", step).transform);
        Set(seat, "grabPoint", Child(parent, seat.name + " Grab", grab).transform);
        Set(seat, "climbInTime", inTime);
        Set(seat, "climbOutTime", outTime);
    }

    static AudioSource AddAudio(GameObject target, AudioClip clip, float volume, bool loop)
    {
        AudioSource source = target.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = volume;
        source.loop = loop;
        source.playOnAwake = false;
        source.spatialBlend = 0.8f;
        source.minDistance = 4f;
        source.maxDistance = 80f;
        source.dopplerLevel = 0f;
        return source;
    }

    static void AddBox(GameObject target, Vector3 center, Vector3 size)
    {
        BoxCollider box = target.AddComponent<BoxCollider>();
        box.center = center;
        box.size = size;
    }

    static void AddCapsule(GameObject target, Vector3 center, float radius, float height)
    {
        CapsuleCollider capsule = target.AddComponent<CapsuleCollider>();
        capsule.center = center;
        capsule.radius = radius;
        capsule.height = height;
        capsule.direction = 2;
    }

    // Sets a serialized (usually private) field.
    static void Set(Object target, string field, object value)
    {
        SerializedObject so = new SerializedObject(target);
        SerializedProperty property = so.FindProperty(field);
        if (property == null)
        {
            Debug.LogError($"{target.GetType().Name} has no field {field}");
            return;
        }
        switch (value)
        {
            case null: property.objectReferenceValue = null; break;
            case float f: property.floatValue = f; break;
            case int i when property.propertyType == SerializedPropertyType.Enum: property.enumValueIndex = i; break;
            case int i: property.intValue = i; break;
            case bool b: property.boolValue = b; break;
            case string s: property.stringValue = s; break;
            case Vector3 v: property.vector3Value = v; break;
            case Object[] array:
                property.arraySize = array.Length;
                for (int n = 0; n < array.Length; n++) property.GetArrayElementAtIndex(n).objectReferenceValue = array[n];
                break;
            case Object reference: property.objectReferenceValue = reference; break;
            default: Debug.LogError($"Can't set {field} to {value}"); break;
        }
        so.ApplyModifiedPropertiesWithoutUndo();
    }
}
