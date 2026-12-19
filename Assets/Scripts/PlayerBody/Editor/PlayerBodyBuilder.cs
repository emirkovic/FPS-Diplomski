using System.IO;
using StarterAssets;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Builds the player's armoured body (Tools > Player Body): the meshes, a full body prefab that goes
// under the player and a first-person arms prefab that goes under ActiveWeapon, and the hand grips
// on the four weapon prefabs. "Install" puts the body and the arms on the open scene's player.
public static class PlayerBodyBuilder
{
    const string Root = "Assets/PlayerBody";
    const string MeshFolder = Root + "/Meshes";
    const string MaterialFolder = Root + "/Materials";
    public const string BodyPath = Root + "/Player Body.prefab";
    public const string ArmsPath = Root + "/First Person Arms.prefab";
    const string MainLevelPath = "Assets/ImportedAssets/GDTV Sharp Shooter Assets/Scenes/MainLevel.unity";

    const int Armor = 0, Suit = 1, Visor = 2;
    const int PlayerLayer = 3, WeaponLayer = 7;

    // The skeleton at full size, feet at the origin. The eyes are at 1.73.
    static readonly Vector3 HipsAt = new Vector3(0f, 0.98f, 0f);
    static readonly Vector3 ThighAt = new Vector3(0.105f, -0.05f, 0f);
    const float ThighLength = 0.43f, ShinLength = 0.42f, AnkleHeight = 0.08f;
    static readonly Vector3 SpineAt = new Vector3(0f, 0.10f, 0f);
    static readonly Vector3 ChestAt = new Vector3(0f, 0.20f, 0f);
    static readonly Vector3 NeckAt = new Vector3(0f, 0.27f, -0.01f);
    static readonly Vector3 HeadAt = new Vector3(0f, 0.09f, 0.01f);
    static readonly Vector3 ShoulderAt = new Vector3(0.21f, 0.20f, -0.01f);
    const float UpperArmLength = 0.30f, ForearmLength = 0.27f;

    class Meshes
    {
        public Mesh pelvis, abdomen, chest, neck, head, upperArm, shoulderPadLeft, shoulderPadRight, forearm, handRight, handLeft, thigh, shin, foot;
    }

    [MenuItem("Tools/Player Body/Build Body And Grips")]
    public static void BuildAll()
    {
        foreach (string folder in new[] { MeshFolder, MaterialFolder }) EnsureFolder(folder);
        Material[] materials =
        {
            Lit("Player Armor", new Color(0.50f, 0.56f, 0.60f), 0.3f, 0.5f),
            Lit("Player Suit", new Color(0.14f, 0.14f, 0.15f), 0.1f, 0.3f),
            Lit("Player Visor", new Color(0.05f, 0.25f, 0.28f), 0.6f, 0.95f, new Color(0.1f, 0.6f, 0.65f) * 0.8f),
        };
        Meshes meshes = BuildMeshes();
        BuildBodyPrefab(meshes, materials);
        BuildArmsPrefab(meshes, materials);
        AddWeaponGrips();
        AssetDatabase.SaveAssets();
        Debug.Log("Player body built in " + Root);
    }

    [MenuItem("Tools/Player Body/Install On Player In Open Scene")]
    public static void InstallInOpenScene()
    {
        if (!AssetDatabase.LoadAssetAtPath<GameObject>(BodyPath)) BuildAll();
        Scene scene = SceneManager.GetActiveScene();
        Install(scene);
    }

    // Batch mode: Unity -batchmode -executeMethod PlayerBodyBuilder.BuildAndInstallInMainLevel
    public static void BuildAndInstallInMainLevel()
    {
        BuildAll();
        Scene scene = EditorSceneManager.OpenScene(MainLevelPath);
        Install(scene);
        EditorSceneManager.SaveScene(scene);
    }

    // ---------- installing

    static void Install(Scene scene)
    {
        FirstPersonController player = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            player = root.GetComponentInChildren<FirstPersonController>(true);
            if (player) break;
        }
        if (!player)
        {
            Debug.LogWarning("No FirstPersonController in " + scene.name);
            return;
        }

        foreach (PlayerBody old in player.GetComponentsInChildren<PlayerBody>(true)) Undo.DestroyObjectImmediate(old.gameObject);
        foreach (FirstPersonArms old in player.GetComponentsInChildren<FirstPersonArms>(true)) Undo.DestroyObjectImmediate(old.gameObject);

        CharacterController controller = player.GetComponent<CharacterController>();
        float feet = controller ? controller.center.y - controller.height * 0.5f - controller.skinWidth : 0f;
        GameObject body = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(BodyPath), player.transform);
        body.transform.localPosition = new Vector3(0f, feet, 0f);
        body.transform.localRotation = Quaternion.identity;
        Undo.RegisterCreatedObjectUndo(body, "Add Player Body");

        // The capsule the body replaces: hidden for good, and listed so the body hides it if it's
        // switched back on.
        Transform capsule = player.transform.Find("Capsule");
        if (capsule && capsule.TryGetComponent(out MeshRenderer capsuleRenderer))
        {
            Undo.RecordObject(capsuleRenderer, "Hide Capsule");
            capsuleRenderer.enabled = false;
            Set(body.GetComponent<PlayerBody>(), "placeholders", new Object[] { capsuleRenderer });
        }

        ActiveWeapon activeWeapon = player.GetComponentInChildren<ActiveWeapon>(true);
        if (activeWeapon)
        {
            GameObject arms = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ArmsPath), activeWeapon.transform);
            arms.transform.localPosition = Vector3.zero;
            arms.transform.localRotation = Quaternion.identity;
            Undo.RegisterCreatedObjectUndo(arms, "Add First Person Arms");
        }
        EditorSceneManager.MarkSceneDirty(scene);
    }

    // ---------- prefabs

    static void BuildBodyPrefab(Meshes m, Material[] materials)
    {
        GameObject root = new GameObject("Player Body");
        try
        {
            Transform hips = Bone(root.transform, "Hips", HipsAt);
            Part(hips, "Pelvis", m.pelvis, materials);
            Transform spine = Bone(hips, "Spine", SpineAt);
            Part(spine, "Abdomen", m.abdomen, materials);
            Transform chest = Bone(spine, "Chest", ChestAt);
            Renderer torso = Part(chest, "Torso", m.chest, materials);
            Transform neck = Bone(chest, "Neck", NeckAt);
            Renderer neckPart = Part(neck, "Neck", m.neck, materials);
            Transform head = Bone(neck, "Head", HeadAt);
            Renderer helmet = Part(head, "Helmet", m.head, materials);

            Transform[] legs = new Transform[6];
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f;
                string suffix = i == 0 ? " L" : " R";
                Transform thigh = Bone(hips, "Thigh" + suffix, new Vector3(side * ThighAt.x, ThighAt.y, ThighAt.z));
                Part(thigh, "Thigh Armor" + suffix, m.thigh, materials);
                Transform shin = Bone(thigh, "Shin" + suffix, new Vector3(0f, -ThighLength, 0f));
                Part(shin, "Shin Armor" + suffix, m.shin, materials);
                Transform foot = Bone(shin, "Foot" + suffix, new Vector3(0f, -ShinLength, 0f));
                Part(foot, "Boot" + suffix, m.foot, materials);
                legs[i * 3] = thigh;
                legs[i * 3 + 1] = shin;
                legs[i * 3 + 2] = foot;
            }

            Transform[] arms = new Transform[6];
            Renderer[] armParts = new Renderer[8];
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f;
                string suffix = i == 0 ? " L" : " R";
                Transform upper = Bone(chest, "Upper Arm" + suffix, new Vector3(side * ShoulderAt.x, ShoulderAt.y, ShoulderAt.z));
                armParts[i * 4] = Part(upper, "Sleeve" + suffix, m.upperArm, materials);
                armParts[i * 4 + 1] = Part(upper, "Shoulder Pad" + suffix, i == 0 ? m.shoulderPadLeft : m.shoulderPadRight, materials);
                Transform forearm = Bone(upper, "Forearm" + suffix, new Vector3(0f, -UpperArmLength, 0f));
                armParts[i * 4 + 2] = Part(forearm, "Bracer" + suffix, m.forearm, materials);
                Transform hand = Bone(forearm, "Hand" + suffix, new Vector3(0f, -ForearmLength, 0f));
                hand.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.right * side);
                armParts[i * 4 + 3] = Part(hand, "Glove" + suffix, i == 0 ? m.handLeft : m.handRight, materials);
                arms[i * 3] = upper;
                arms[i * 3 + 1] = forearm;
                arms[i * 3 + 2] = hand;
            }

            SetLayer(root, PlayerLayer);
            PlayerBody body = root.AddComponent<PlayerBody>();
            Set(body, "hips", hips);
            Set(body, "spine", spine);
            Set(body, "chest", chest);
            Set(body, "neck", neck);
            Set(body, "head", head);
            SetLimb(body, "leftLeg", "upper", "lower", "end", legs[0], legs[1], legs[2]);
            SetLimb(body, "rightLeg", "upper", "lower", "end", legs[3], legs[4], legs[5]);
            SetLimb(body, "leftArm", "upper", "lower", "end", arms[0], arms[1], arms[2]);
            SetLimb(body, "rightArm", "upper", "lower", "end", arms[3], arms[4], arms[5]);
            Set(body, "eyeHeight", HipsAt.y + SpineAt.y + ChestAt.y + NeckAt.y + HeadAt.y + 0.09f);
            Set(body, "ankleHeight", AnkleHeight);
            // The parts right around the first-person camera only cast shadows there; the legs and
            // the belly stay to be seen looking down.
            Object[] hidden = new Object[armParts.Length + 3];
            hidden[0] = helmet;
            hidden[1] = neckPart;
            hidden[2] = torso;
            for (int i = 0; i < armParts.Length; i++) hidden[i + 3] = armParts[i];
            Set(body, "hiddenInFirstPerson", hidden);

            PrefabUtility.SaveAsPrefabAsset(root, BodyPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static void BuildArmsPrefab(Meshes m, Material[] materials)
    {
        GameObject root = new GameObject("First Person Arms");
        try
        {
            Transform[] arms = new Transform[6];
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f;
                string suffix = i == 0 ? " L" : " R";
                Transform upper = Bone(root.transform, "Upper Arm" + suffix, new Vector3(side * 0.2f, -0.3f, -0.08f));
                NoShadows(Part(upper, "Sleeve" + suffix, m.upperArm, materials));
                Transform forearm = Bone(upper, "Forearm" + suffix, new Vector3(0f, -UpperArmLength, 0f));
                NoShadows(Part(forearm, "Bracer" + suffix, m.forearm, materials));
                Transform hand = Bone(forearm, "Hand" + suffix, new Vector3(0f, -ForearmLength, 0f));
                NoShadows(Part(hand, "Glove" + suffix, i == 0 ? m.handLeft : m.handRight, materials));
                arms[i * 3] = upper;
                arms[i * 3 + 1] = forearm;
                arms[i * 3 + 2] = hand;
            }
            SetLayer(root, WeaponLayer);
            FirstPersonArms component = root.AddComponent<FirstPersonArms>();
            SetLimb(component, "leftArm", "upperArm", "forearm", "hand", arms[0], arms[1], arms[2]);
            SetLimb(component, "rightArm", "upperArm", "forearm", "hand", arms[3], arms[4], arms[5]);
            PrefabUtility.SaveAsPrefabAsset(root, ArmsPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // ---------- weapon grips

    // Where each weapon is held, in the space of the ActiveWeapon it hangs from (metres; x right,
    // y up, z forward from the camera). Fists go round the grips: the grip axis runs from the
    // index finger to the little finger, and the back of the hand faces the given way.
    struct Hold
    {
        public Vector3 position, gripAxis, backOfHand;
        public Hold(Vector3 position, Vector3 gripAxis, Vector3 backOfHand)
        {
            this.position = position;
            this.gripAxis = gripAxis;
            this.backOfHand = backOfHand;
        }
    }

    static void AddWeaponGrips()
    {
        // Pistol, turned 8 degrees left: right hand on the grip, left hand cupped round it.
        Vector3 pistolForward = new Vector3(-0.143f, 0f, 0.990f);
        Vector3 pistolRight = new Vector3(0.990f, 0f, 0.143f);
        Vector3 pistolGrip = (Vector3.down * 0.905f - pistolForward * 0.425f).normalized;
        AddGrip("Assets/Prefabs/Pistol.prefab",
            new Hold(new Vector3(0.213f, -0.177f, 0.383f), pistolGrip, pistolRight),
            new Hold(new Vector3(0.186f, -0.198f, 0.395f), pistolGrip, (-pistolRight - Vector3.up * 0.6f + pistolForward * 0.3f).normalized));

        // Machine gun, turned 12 degrees right: right hand on the grip, left hand under the handguard.
        Vector3 gunForward = new Vector3(0.211f, 0f, 0.977f);
        Vector3 gunRight = new Vector3(0.977f, 0f, -0.211f);
        AddGrip("Assets/Prefabs/MachineGun.prefab",
            new Hold(new Vector3(0.296f, -0.209f, 0.464f), (Vector3.down * 0.924f - gunForward * 0.383f).normalized, gunRight),
            new Hold(new Vector3(0.352f, -0.196f, 0.745f), -gunForward, (Vector3.down - gunRight * 0.5f).normalized));

        // Sniper rifle: right hand on the grip, left hand under the fore-end.
        AddGrip("Assets/Prefabs/Sniper.prefab",
            new Hold(new Vector3(0.271f, -0.259f, 0.507f), new Vector3(0f, -0.949f, -0.316f), Vector3.right),
            new Hold(new Vector3(0.271f, -0.215f, 0.80f), Vector3.back, (Vector3.down - Vector3.right * 0.5f).normalized));

        // Rocket launcher on the shoulder: right hand on the rear grip, left hand on the front one.
        AddGrip("Assets/Prefabs/RocketLauncher.prefab",
            new Hold(new Vector3(0.25f, -0.318f, 0.252f), new Vector3(0f, -0.970f, 0.243f), Vector3.right),
            new Hold(new Vector3(0.25f, -0.292f, 0.407f), new Vector3(0f, -0.986f, -0.164f), Vector3.left));
    }

    static void AddGrip(string path, Hold right, Hold left)
    {
        if (!AssetDatabase.LoadAssetAtPath<GameObject>(path))
        {
            Debug.LogWarning("No weapon prefab at " + path);
            return;
        }
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            foreach (string name in new[] { "Right Hand", "Left Hand" })
            {
                Transform old = root.transform.Find(name);
                if (old) Object.DestroyImmediate(old.gameObject);
            }
            WeaponGrip grip = root.GetComponent<WeaponGrip>();
            if (!grip) grip = root.AddComponent<WeaponGrip>();

            // The prefab's root sits where it will in ActiveWeapon, so its world space here is
            // ActiveWeapon's space.
            Set(grip, "rightHand", HandPoint(root.transform, "Right Hand", right, false));
            Set(grip, "leftHand", HandPoint(root.transform, "Left Hand", left, true));
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static Transform HandPoint(Transform weapon, string name, Hold hold, bool leftHand)
    {
        Transform point = new GameObject(name).transform;
        point.SetParent(weapon, false);
        point.SetPositionAndRotation(hold.position, WeaponGrip.HandRotation(hold.gripAxis, hold.backOfHand, leftHand));
        return point;
    }

    // ---------- meshes

    static Meshes BuildMeshes()
    {
        return new Meshes
        {
            pelvis = SaveMesh(Pelvis()),
            abdomen = SaveMesh(Abdomen()),
            chest = SaveMesh(Chest()),
            neck = SaveMesh(Neck()),
            head = SaveMesh(Helmet()),
            upperArm = SaveMesh(UpperArm()),
            shoulderPadLeft = SaveMesh(ShoulderPad(-1f, "Shoulder Pad L")),
            shoulderPadRight = SaveMesh(ShoulderPad(1f, "Shoulder Pad R")),
            forearm = SaveMesh(Forearm()),
            handRight = SaveMesh(Hand(false)),
            handLeft = SaveMesh(Hand(true)),
            thigh = SaveMesh(Thigh()),
            shin = SaveMesh(Shin()),
            foot = SaveMesh(Boot()),
        };
    }

    static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

    // A tapered block: bottom and top rectangles (half widths and depths) at two heights.
    static void Block(MeshKit k, int submesh, float y0, float halfWidth0, float halfDepth0, float y1, float halfWidth1, float halfDepth1, float z = 0f)
    {
        k.Hex(submesh,
            V(-halfWidth0, y0, z - halfDepth0), V(halfWidth0, y0, z - halfDepth0), V(halfWidth0, y0, z + halfDepth0), V(-halfWidth0, y0, z + halfDepth0),
            V(-halfWidth1, y1, z - halfDepth1), V(halfWidth1, y1, z - halfDepth1), V(halfWidth1, y1, z + halfDepth1), V(-halfWidth1, y1, z + halfDepth1));
    }

    static void Ellipsoid(MeshKit k, int submesh, Vector3 center, Vector3 radii, int segments = 12, int rings = 8)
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

    static Mesh Pelvis()
    {
        MeshKit k = new MeshKit(3);
        Block(k, Suit, -0.14f, 0.14f, 0.10f, 0.07f, 0.17f, 0.115f);
        Block(k, Armor, 0.0f, 0.185f, 0.125f, 0.07f, 0.18f, 0.12f);
        // Codpiece and a plate over each hip.
        k.Hex(Armor,
            V(-0.04f, -0.13f, 0.10f), V(0.04f, -0.13f, 0.10f), V(0.04f, -0.13f, 0.125f), V(-0.04f, -0.13f, 0.125f),
            V(-0.08f, 0.0f, 0.11f), V(0.08f, 0.0f, 0.11f), V(0.08f, 0.0f, 0.14f), V(-0.08f, 0.0f, 0.14f));
        for (int side = -1; side <= 1; side += 2)
        {
            k.Hex(Armor,
                V(side * 0.15f, -0.12f, -0.08f), V(side * 0.19f, -0.11f, -0.08f), V(side * 0.19f, -0.11f, 0.08f), V(side * 0.15f, -0.12f, 0.08f),
                V(side * 0.17f, 0.0f, -0.1f), V(side * 0.2f, 0.0f, -0.1f), V(side * 0.2f, 0.0f, 0.1f), V(side * 0.17f, 0.0f, 0.1f));
            Ellipsoid(k, Suit, V(side * ThighAt.x, ThighAt.y, 0f), V(0.085f, 0.085f, 0.085f), 10, 6);
        }
        return k.Build("Player Pelvis");
    }

    static Mesh Abdomen()
    {
        MeshKit k = new MeshKit(3);
        Block(k, Suit, -0.03f, 0.15f, 0.10f, 0.23f, 0.165f, 0.11f);
        // Ribbed plates over the belly.
        for (int i = 0; i < 3; i++)
        {
            float y = 0.0f + i * 0.065f;
            Block(k, Armor, y, 0.10f, 0.012f, y + 0.05f, 0.11f, 0.012f, 0.105f);
        }
        return k.Build("Player Abdomen");
    }

    static Mesh Chest()
    {
        MeshKit k = new MeshKit(3);
        Block(k, Suit, -0.05f, 0.16f, 0.11f, 0.25f, 0.20f, 0.12f);
        // Chest plate, angled forwards at the top, and the back plate with a power pack.
        k.Hex(Armor,
            V(-0.15f, 0.0f, 0.09f), V(0.15f, 0.0f, 0.09f), V(0.15f, 0.0f, 0.13f), V(-0.15f, 0.0f, 0.13f),
            V(-0.19f, 0.24f, 0.10f), V(0.19f, 0.24f, 0.10f), V(0.19f, 0.24f, 0.155f), V(-0.19f, 0.24f, 0.155f));
        k.Hex(Armor,
            V(-0.16f, 0.0f, -0.13f), V(0.16f, 0.0f, -0.13f), V(0.16f, 0.0f, -0.10f), V(-0.16f, 0.0f, -0.10f),
            V(-0.19f, 0.25f, -0.14f), V(0.19f, 0.25f, -0.14f), V(0.19f, 0.25f, -0.10f), V(-0.19f, 0.25f, -0.10f));
        k.BoxCentered(Armor, V(0f, 0.12f, -0.17f), V(0.24f, 0.2f, 0.07f));
        k.BoxCentered(Visor, V(0f, 0.12f, -0.205f), V(0.12f, 0.03f, 0.01f));
        // Collar.
        k.Cylinder(Armor, V(0f, 0.22f, -0.01f), V(0f, 0.29f, -0.01f), 0.105f, 12, true, false, 0.085f);
        return k.Build("Player Chest");
    }

    static Mesh Neck()
    {
        MeshKit k = new MeshKit(3);
        k.Cylinder(Suit, V(0f, -0.02f, 0f), V(0f, 0.11f, 0.01f), 0.062f, 10);
        return k.Build("Player Neck");
    }

    static Mesh Helmet()
    {
        MeshKit k = new MeshKit(3);
        Ellipsoid(k, Armor, V(0f, 0.11f, 0f), V(0.15f, 0.16f, 0.18f), 16, 10);
        Ellipsoid(k, Visor, V(0f, 0.10f, 0.10f), V(0.12f, 0.065f, 0.09f), 14, 8);
        // Brow ridge and a chin guard.
        k.Beam(Armor, V(-0.11f, 0.19f, 0.13f), V(0.11f, 0.19f, 0.13f), 0.04f, 0.03f, Vector3.up);
        k.Hex(Armor,
            V(-0.07f, -0.01f, 0.08f), V(0.07f, -0.01f, 0.08f), V(0.05f, -0.01f, 0.16f), V(-0.05f, -0.01f, 0.16f),
            V(-0.09f, 0.04f, 0.07f), V(0.09f, 0.04f, 0.07f), V(0.07f, 0.04f, 0.17f), V(-0.07f, 0.04f, 0.17f));
        return k.Build("Player Helmet");
    }

    // Limb pieces run down their bone's -Y.
    static Mesh UpperArm()
    {
        MeshKit k = new MeshKit(3);
        Ellipsoid(k, Suit, Vector3.zero, V(0.068f, 0.068f, 0.068f), 10, 6);
        k.Cylinder(Suit, Vector3.zero, V(0f, -UpperArmLength, 0f), 0.058f, 10, false, false, 0.05f);
        k.Cylinder(Armor, V(0f, -0.07f, 0f), V(0f, -0.21f, 0f), 0.066f, 10, true, false, 0.06f);
        Ellipsoid(k, Suit, V(0f, -UpperArmLength, 0f), V(0.05f, 0.05f, 0.05f), 10, 6);
        return k.Build("Player Upper Arm");
    }

    static Mesh ShoulderPad(float side, string name)
    {
        MeshKit k = new MeshKit(3);
        Ellipsoid(k, Armor, V(side * 0.025f, 0.01f, 0f), V(0.1f, 0.07f, 0.115f), 12, 8);
        k.Beam(Armor, V(side * 0.09f, -0.02f, -0.09f), V(side * 0.09f, -0.02f, 0.09f), 0.03f, 0.05f, Vector3.up);
        return k.Build(name);
    }

    static Mesh Forearm()
    {
        MeshKit k = new MeshKit(3);
        k.Cylinder(Suit, Vector3.zero, V(0f, -ForearmLength, 0f), 0.05f, 10, false, false, 0.042f);
        k.Cylinder(Armor, V(0f, -0.05f, 0f), V(0f, -0.23f, 0f), 0.058f, 10, true, false, 0.05f);
        k.BoxCentered(Visor, V(0f, -0.14f, -0.058f), V(0.03f, 0.06f, 0.006f));
        return k.Build("Player Forearm");
    }

    // A gloved fist. Wrist at the origin, fingers along +Z, the palm towards -Y; the right hand's
    // thumb is on the -X side. It closes round a grip at WeaponGrip.FistCenter. The left hand is
    // the mirror image.
    static Mesh Hand(bool left)
    {
        MeshKit k = new MeshKit(3);
        k.Cylinder(Armor, V(0f, 0f, -0.035f), V(0f, -0.004f, 0.015f), 0.046f, 10, true, false, 0.043f);
        // Palm and the plate over the knuckles.
        k.Hex(Suit,
            V(-0.042f, -0.032f, 0.0f), V(0.04f, -0.032f, 0.0f), V(0.04f, -0.03f, 0.085f), V(-0.044f, -0.03f, 0.085f),
            V(-0.042f, 0.018f, 0.0f), V(0.04f, 0.018f, 0.0f), V(0.04f, 0.018f, 0.085f), V(-0.044f, 0.018f, 0.085f));
        k.Hex(Armor,
            V(-0.038f, 0.018f, 0.015f), V(0.036f, 0.018f, 0.015f), V(0.036f, 0.018f, 0.088f), V(-0.04f, 0.018f, 0.088f),
            V(-0.032f, 0.03f, 0.02f), V(0.03f, 0.03f, 0.02f), V(0.03f, 0.028f, 0.08f), V(-0.034f, 0.028f, 0.08f));

        // Four fingers curled round the grip: forwards from the knuckle, down, and back under.
        Vector3 center = WeaponGrip.FistCenter;
        float[] across = { -0.029f, -0.0095f, 0.0095f, 0.028f };
        float[] size = { 1f, 1.05f, 1f, 0.85f };
        for (int i = 0; i < 4; i++)
        {
            float x = across[i];
            float s = size[i];
            Vector3 knuckle = V(x, -0.002f, 0.08f);
            Vector3 joint1 = V(x, -0.01f, 0.08f + 0.036f * s);
            Vector3 joint2 = V(x, center.y - 0.022f * s, center.z + 0.038f * s);
            Vector3 tip = V(x, center.y - 0.036f * s, center.z + 0.005f);
            float width = 0.019f * Mathf.Lerp(1f, s, 0.5f);
            Ellipsoid(k, Suit, knuckle, V(0.0105f, 0.0105f, 0.0105f), 8, 4);
            k.Cylinder(Suit, knuckle, joint1, width * 0.55f, 8, false);
            Ellipsoid(k, Suit, joint1, V(width * 0.55f, width * 0.55f, width * 0.55f), 8, 4);
            k.Cylinder(Suit, joint1, joint2, width * 0.52f, 8, false);
            Ellipsoid(k, Suit, joint2, V(width * 0.5f, width * 0.5f, width * 0.5f), 8, 4);
            k.Cylinder(Suit, joint2, tip, width * 0.48f, 8, true);
        }
        // Thumb: from the side of the palm, round the grip, resting on the middle of the fingers.
        Vector3 thumbBase = V(-0.045f, -0.02f, 0.02f);
        Vector3 thumbJoint = V(-0.05f, -0.05f, 0.055f);
        Vector3 thumbTip = V(-0.022f, -0.068f, 0.092f);
        Ellipsoid(k, Suit, thumbBase, V(0.016f, 0.016f, 0.02f), 8, 4);
        k.Cylinder(Suit, thumbBase, thumbJoint, 0.013f, 8, false);
        Ellipsoid(k, Suit, thumbJoint, V(0.0125f, 0.0125f, 0.0125f), 8, 4);
        k.Cylinder(Suit, thumbJoint, thumbTip, 0.0115f, 8, true);

        Mesh mesh = k.Build(left ? "Player Hand L" : "Player Hand R");
        if (left) MirrorX(mesh);
        return mesh;
    }

    static Mesh Thigh()
    {
        MeshKit k = new MeshKit(3);
        k.Cylinder(Suit, Vector3.zero, V(0f, -ThighLength, 0f), 0.085f, 12, false, false, 0.064f);
        k.Cylinder(Armor, V(0f, -0.06f, 0.008f), V(0f, -0.33f, 0.006f), 0.092f, 12, true, false, 0.074f);
        Ellipsoid(k, Suit, V(0f, -ThighLength, 0f), V(0.064f, 0.064f, 0.064f), 10, 6);
        return k.Build("Player Thigh");
    }

    static Mesh Shin()
    {
        MeshKit k = new MeshKit(3);
        k.Cylinder(Suit, Vector3.zero, V(0f, -ShinLength, 0f), 0.062f, 12, false, false, 0.048f);
        Ellipsoid(k, Armor, V(0f, -0.015f, 0.05f), V(0.066f, 0.075f, 0.045f), 10, 6);
        k.Beam(Armor, V(0f, -0.09f, 0.046f), V(0f, -0.35f, 0.038f), 0.105f, 0.04f, Vector3.forward);
        k.Cylinder(Armor, V(0f, -0.1f, -0.004f), V(0f, -0.33f, -0.002f), 0.068f, 12, true, false, 0.054f);
        return k.Build("Player Shin");
    }

    // A boot. The ankle is at the origin and the sole 8 cm below it.
    static Mesh Boot()
    {
        MeshKit k = new MeshKit(3);
        float sole = -AnkleHeight;
        k.Cylinder(Suit, V(0f, 0.05f, 0f), V(0f, sole + 0.03f, 0f), 0.056f, 12, true);
        k.Hex(Suit,
            V(-0.058f, sole, -0.075f), V(0.058f, sole, -0.075f), V(0.054f, sole, 0.175f), V(-0.054f, sole, 0.175f),
            V(-0.056f, sole + 0.07f, -0.07f), V(0.056f, sole + 0.07f, -0.07f), V(0.05f, sole + 0.05f, 0.15f), V(-0.05f, sole + 0.05f, 0.15f));
        k.Hex(Armor,
            V(-0.06f, sole, 0.07f), V(0.06f, sole, 0.07f), V(0.056f, sole, 0.185f), V(-0.056f, sole, 0.185f),
            V(-0.058f, sole + 0.065f, 0.06f), V(0.058f, sole + 0.065f, 0.06f), V(0.052f, sole + 0.045f, 0.165f), V(-0.052f, sole + 0.045f, 0.165f));
        k.Box(Armor, V(-0.062f, sole - 0.006f, -0.08f), V(0.062f, sole + 0.012f, 0.19f));
        k.Hex(Armor,
            V(-0.05f, sole + 0.03f, -0.085f), V(0.05f, sole + 0.03f, -0.085f), V(0.05f, sole + 0.03f, -0.04f), V(-0.05f, sole + 0.03f, -0.04f),
            V(-0.05f, 0.04f, -0.075f), V(0.05f, 0.04f, -0.075f), V(0.05f, 0.04f, -0.035f), V(-0.05f, 0.04f, -0.035f));
        return k.Build("Player Boot");
    }

    static void MirrorX(Mesh mesh)
    {
        Vector3[] vertices = mesh.vertices;
        Vector3[] normals = mesh.normals;
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i].x = -vertices[i].x;
            normals[i].x = -normals[i].x;
        }
        mesh.vertices = vertices;
        mesh.normals = normals;
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            int[] triangles = mesh.GetTriangles(s);
            for (int i = 0; i < triangles.Length; i += 3) (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
            mesh.SetTriangles(triangles, s);
        }
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
    }

    // ---------- helpers

    static Transform Bone(Transform parent, string name, Vector3 localPosition)
    {
        Transform bone = new GameObject(name).transform;
        bone.SetParent(parent, false);
        bone.localPosition = localPosition;
        return bone;
    }

    static Renderer Part(Transform bone, string name, Mesh mesh, Material[] materials)
    {
        GameObject part = new GameObject(name);
        part.transform.SetParent(bone, false);
        part.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = part.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = materials;
        return renderer;
    }

    static void NoShadows(Renderer renderer)
    {
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    static void SetLayer(GameObject root, int layer)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = layer;
    }

    static Material Lit(string name, Color color, float metallic, float smoothness, Color? emission = null)
    {
        string path = $"{MaterialFolder}/{name}.mat";
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!material)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        else if (material.shader != shader) material.shader = shader;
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

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    static void SetLimb(Object target, string limb, string upperName, string lowerName, string endName, Transform upper, Transform lower, Transform end)
    {
        Set(target, limb + "." + upperName, upper);
        Set(target, limb + "." + lowerName, lower);
        Set(target, limb + "." + endName, end);
    }

    // Sets a serialized (usually private) field; nested fields as "limb.field".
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
            case int i: property.intValue = i; break;
            case bool b: property.boolValue = b; break;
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
