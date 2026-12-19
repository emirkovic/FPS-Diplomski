using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// The damaged and destroyed looks of the vehicles, part of VehicleAssetBuilder:
//  - charred materials, from generated soot, rust and ember textures;
//  - wrecked models: the intact meshes buckled, dented and burnt, with parts missing that fly off
//    as debris (a wheel, the gun's barrels, a wing tip, panels);
//  - smoke and fire from the engine when damaged, fires and smoke on the wreck;
//  - the explosion: fireball, smoke, sparks, burning debris, a flash, a boom.
public static partial class VehicleAssetBuilder
{
    const string EffectsFolder = Root + "/Effects";
    const string ExplosionPath = EffectsFolder + "/Vehicle Explosion.prefab";
    const string ExplosionSoundName = "Vehicle Explosion";
    const string RocketImpactSoundGuid = "07d86f38d24ec394398898718fd5e4fb";

    class WreckKit
    {
        public Material charredPaint, charredHull, charredUnderside, charredMetal, burntRubber, ash, deadGlass, deadGlow;
        public Material fire, smoke, spark;
        public Mesh chunk;
        public GameObject explosion;
    }

    static WreckKit wrecks;

    static void BuildWreckKit()
    {
        EnsureFolder(EffectsFolder);
        Texture2D soot = CharTexture();
        Texture2D embers = EmberTexture();
        Color ember = new Color(2.4f, 0.8f, 0.2f);
        wrecks = new WreckKit
        {
            charredPaint = Charred("Wreck Charred Paint", new Color(0.62f, 0.66f, 0.52f), 0.15f, 0.2f, soot, embers, ember),
            charredHull = Charred("Wreck Charred Hull", new Color(0.62f, 0.52f, 0.72f), 0.4f, 0.3f, soot, embers, ember),
            charredUnderside = Charred("Wreck Charred Underside", new Color(0.45f, 0.42f, 0.5f), 0.3f, 0.2f, soot, null, Color.black),
            charredMetal = Charred("Wreck Charred Metal", new Color(0.62f, 0.62f, 0.64f), 0.55f, 0.3f, soot, null, Color.black),
            burntRubber = Charred("Wreck Burnt Rubber", new Color(0.3f, 0.3f, 0.3f), 0f, 0.05f, soot, null, Color.black),
            ash = Charred("Wreck Ash", new Color(0.55f, 0.52f, 0.48f), 0f, 0.04f, soot, null, Color.black),
            deadGlass = Lit("Wreck Broken Glass", new Color(0.02f, 0.02f, 0.02f), 0.2f, 0.65f),
            deadGlow = Lit("Wreck Dead Glow", new Color(0.03f, 0.05f, 0.06f), 0.2f, 0.45f),
            fire = ParticleMaterial("Fire Particles", PuffTexture("Flame Puff", 11, 0.55f), true),
            smoke = ParticleMaterial("Smoke Particles", PuffTexture("Smoke Puff", 23, 0.8f), false),
            spark = ParticleMaterial("Spark Particles", GlowTexture(), true),
        };
        wrecks.chunk = SaveMesh(Wrecked(Chunk(), "Wreck Chunk", Matrix4x4.identity, p => Crumple(p, 0.03f, 5, 9f)));
        wrecks.explosion = BuildExplosion();
    }

    // ---------- materials and textures

    static Material Charred(string name, Color tint, float metallic, float smoothness, Texture2D soot, Texture2D embers, Color ember)
    {
        Material material = Lit(name, tint, metallic, smoothness, embers ? ember : (Color?)null);
        material.SetTexture("_BaseMap", soot);
        material.SetTexture("_EmissionMap", embers);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material ParticleMaterial(string name, Texture2D texture, bool additive)
    {
        Material material = LoadOrCreateMaterial(name, "Universal Render Pipeline/Particles/Unlit");
        material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", additive ? 2f : 0f);
        material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
        material.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        material.SetFloat("_DstBlendAlpha", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
        material.SetFloat("_ZWrite", 0f);
        material.SetOverrideTag("RenderType", "Transparent");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        EditorUtility.SetDirty(material);
        return material;
    }

    // Soot with patches of burnt paint, rust and grey ash; it tiles.
    static Texture2D CharTexture()
    {
        return MakeTexture("Char", 256, true, (x, y, size) =>
        {
            float paint = Smooth01(0.56f, 0.7f, Fbm(x, y, size, 4f, 4, 101));
            float rust = Smooth01(0.6f, 0.74f, Fbm(x, y, size, 6f, 3, 202));
            float streak = Smooth01(0.5f, 0.65f, Fbm(x, y * 0.35f, size, 8f, 3, 303));
            float grain = Fbm(x, y, size, 64f, 2, 404);
            Color color = new Color(0.035f, 0.032f, 0.03f);
            color = Color.Lerp(color, new Color(0.2f, 0.19f, 0.18f), streak * 0.45f);
            color = Color.Lerp(color, new Color(0.5f, 0.5f, 0.5f), paint * 0.85f);
            color = Color.Lerp(color, new Color(0.34f, 0.15f, 0.06f), rust * 0.8f);
            color *= 0.8f + 0.4f * grain;
            color.a = 1f;
            return color;
        });
    }

    // Thin glowing cracks where the metal is still hot.
    static Texture2D EmberTexture()
    {
        return MakeTexture("Embers", 256, true, (x, y, size) =>
        {
            float ridge = 1f - Mathf.Abs(2f * Fbm(x, y, size, 5f, 4, 505) - 1f);
            float crack = Smooth01(0.86f, 0.96f, ridge);
            float patch = Smooth01(0.45f, 0.62f, Fbm(x, y, size, 3f, 3, 606));
            float glow = crack * patch + 0.15f * patch * Smooth01(0.6f, 0.9f, Fbm(x, y, size, 16f, 2, 707));
            return new Color(glow, glow * 0.55f, glow * 0.25f, 1f);
        });
    }

    // A soft round puff with a ragged edge, for fire and smoke particles.
    static Texture2D PuffTexture(string name, int seed, float softness)
    {
        return MakeTexture(name, 128, false, (x, y, size) =>
        {
            Vector2 offset = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f) / (size * 0.5f);
            float noise = Fbm(x, y, size, 4f, 4, seed);
            float distance = offset.magnitude + (noise - 0.5f) * 0.45f;
            float alpha = Mathf.Clamp01((1f - distance) / softness);
            alpha = alpha * alpha * (3f - 2f * alpha);
            float shade = 0.75f + 0.25f * Fbm(x, y, size, 8f, 3, seed + 1);
            return new Color(shade, shade, shade, alpha);
        });
    }

    static Texture2D MakeTexture(string name, int size, bool tiles, System.Func<int, int, int, Color> pixel)
    {
        string path = $"{MaterialFolder}/{name}.png";
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++) texture.SetPixel(x, y, pixel(x, y, size));
        }
        File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path);
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.alphaIsTransparency = !tiles;
        importer.wrapMode = tiles ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
        importer.mipmapEnabled = true;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // ---------- noise

    static float Hash(int x, int y, int z, int seed)
    {
        unchecked
        {
            int h = x * 374761393 + y * 668265263 + z * 1274126177 + seed * 1442695041;
            h = (h ^ (h >> 13)) * 1103515245;
            h ^= h >> 16;
            return (h & 0xffffff) / (float)0xffffff;
        }
    }

    // Value noise that repeats every period cells (period 0: doesn't repeat), 0..1.
    static float ValueNoise(float x, float y, float z, int period, int seed)
    {
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y), z0 = Mathf.FloorToInt(z);
        float fx = x - x0, fy = y - y0, fz = z - z0;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        fz = fz * fz * (3f - 2f * fz);
        float Corner(int dx, int dy, int dz)
        {
            int cx = x0 + dx, cy = y0 + dy, cz = z0 + dz;
            if (period > 0)
            {
                cx = ((cx % period) + period) % period;
                cy = ((cy % period) + period) % period;
            }
            return Hash(cx, cy, cz, seed);
        }
        float a = Mathf.Lerp(Corner(0, 0, 0), Corner(1, 0, 0), fx);
        float b = Mathf.Lerp(Corner(0, 1, 0), Corner(1, 1, 0), fx);
        float c = Mathf.Lerp(Corner(0, 0, 1), Corner(1, 0, 1), fx);
        float d = Mathf.Lerp(Corner(0, 1, 1), Corner(1, 1, 1), fx);
        return Mathf.Lerp(Mathf.Lerp(a, b, fy), Mathf.Lerp(c, d, fy), fz);
    }

    // Layered noise over a size-pixel square that tiles, cells: the coarsest layer's cells across it.
    static float Fbm(float x, float y, int size, float cells, int octaves, int seed)
    {
        float sum = 0f, weight = 0f, amplitude = 1f;
        for (int i = 0; i < octaves; i++)
        {
            int period = Mathf.RoundToInt(cells) << i;
            float scale = period / (float)size;
            sum += ValueNoise(x * scale, y * scale, 0f, period, seed + i * 31) * amplitude;
            weight += amplitude;
            amplitude *= 0.5f;
        }
        return sum / weight;
    }

    static float Smooth01(float from, float to, float value)
    {
        float t = Mathf.Clamp01((value - from) / (to - from));
        return t * t * (3f - 2f * t);
    }

    // ---------- wrecking meshes

    // A smooth random push of up to amount (metres), about frequency bumps per metre.
    static Vector3 Crumple(Vector3 p, float amount, int seed, float frequency = 2.3f)
    {
        Vector3 q = p * frequency;
        Vector3 coarse = new Vector3(ValueNoise(q.x, q.y, q.z, 0, seed), ValueNoise(q.x, q.y, q.z, 0, seed + 1), ValueNoise(q.x, q.y, q.z, 0, seed + 2));
        q *= 3.1f;
        Vector3 fine = new Vector3(ValueNoise(q.x, q.y, q.z, 0, seed + 3), ValueNoise(q.x, q.y, q.z, 0, seed + 4), ValueNoise(q.x, q.y, q.z, 0, seed + 5));
        return (coarse - Vector3.one * 0.5f) * (2f * amount) + (fine - Vector3.one * 0.5f) * (0.7f * amount);
    }

    // A dent: points within radius of center moved by push, most at the middle.
    static Vector3 Dent(Vector3 p, Vector3 center, float radius, Vector3 push)
    {
        float distance = (p - center).magnitude;
        if (distance >= radius) return Vector3.zero;
        float t = 1f - distance / radius;
        return push * (t * t * (3f - 2f * t));
    }

    // A copy of a mesh pushed out of shape (shape gives the push for a point in vehicle space),
    // with texture coordinates projected from the sides for the soot texture.
    static Mesh Wrecked(Mesh source, string name, Matrix4x4 toVehicle, System.Func<Vector3, Vector3> shape)
    {
        Matrix4x4 fromVehicle = toVehicle.inverse;
        Vector3[] vertices = source.vertices;
        Vector3[] normals = source.normals;
        Vector2[] uvs = new Vector2[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 world = toVehicle.MultiplyPoint3x4(vertices[i]);
            Vector3 normal = normals.Length == vertices.Length ? toVehicle.MultiplyVector(normals[i]) : Vector3.up;
            Vector3 moved = world + shape(world);
            vertices[i] = fromVehicle.MultiplyPoint3x4(moved);
            Vector3 n = new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
            Vector2 uv = n.x > n.y && n.x > n.z ? new Vector2(moved.z, moved.y) : n.y > n.z ? new Vector2(moved.x, moved.z) : new Vector2(moved.x, moved.y);
            uvs[i] = uv / 1.4f;
        }
        Mesh mesh = new Mesh { name = name };
        mesh.indexFormat = source.indexFormat;
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.subMeshCount = source.subMeshCount;
        for (int s = 0; s < source.subMeshCount; s++) mesh.SetTriangles(source.GetTriangles(s), s);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }

    // A jagged lump of metal, for debris particles.
    static Mesh Chunk()
    {
        MeshKit k = new MeshKit(1);
        k.Hex(0,
            V(-0.5f, -0.4f, -0.45f), V(0.45f, -0.5f, -0.5f), V(0.5f, -0.35f, 0.4f), V(-0.4f, -0.45f, 0.5f),
            V(-0.35f, 0.45f, -0.5f), V(0.5f, 0.3f, -0.35f), V(0.3f, 0.5f, 0.5f), V(-0.5f, 0.35f, 0.3f));
        return k.Build("Chunk Source");
    }

    // A torn-off body panel, bent.
    static Mesh Panel(string name, float width, float length)
    {
        MeshKit k = new MeshKit(1);
        k.Box(0, V(-width * 0.5f, -0.02f, -length * 0.5f), V(width * 0.5f, 0.02f, length * 0.5f));
        Mesh flat = k.Build(name + " Source");
        Mesh bent = Wrecked(flat, name, Matrix4x4.identity, p => Crumple(p, 0.06f, name.Length, 4f) + Vector3.up * (0.12f * Mathf.Abs(p.x) / width * 2f) - Vector3.up * 0.15f * (p.z / length + 0.5f) * (p.z / length + 0.5f));
        Object.DestroyImmediate(flat);
        return SaveMesh(bent);
    }

    // ---------- pieces of a wreck

    static Renderer WreckVisual(Transform parent, string name, Mesh mesh, Material[] materials, Vector3 position, Quaternion rotation)
    {
        Renderer renderer = Visual(parent, name, mesh, materials, position, rotation);
        return renderer;
    }

    // A piece that comes off when the vehicle blows up, with its own collider.
    static Transform Debris(Transform wreck, string name, Mesh mesh, Material[] materials, Vector3 position, Quaternion rotation)
    {
        GameObject piece = Child(wreck, "Debris - " + name, position);
        piece.transform.localRotation = rotation;
        piece.AddComponent<MeshFilter>().sharedMesh = mesh;
        piece.AddComponent<MeshRenderer>().sharedMaterials = materials;
        BoxCollider box = piece.AddComponent<BoxCollider>();
        box.center = mesh.bounds.center;
        box.size = Vector3.Max(mesh.bounds.size, Vector3.one * 0.08f);
        return piece.transform;
    }

    static Light FireLight(Transform parent, Vector3 position, float range, float intensity)
    {
        GameObject lightObject = Child(parent, "Fire Light", position);
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.55f, 0.22f);
        light.range = range;
        light.intensity = intensity;
        light.shadows = LightShadows.None;
        return light;
    }

    static void Add(List<ParticleSystem> list, ParticleSystem system) => list.Add(system);

    // ---------- particle systems

    static ParticleSystem NewParticles(Transform parent, string name, Vector3 position, Material material)
    {
        GameObject particleObject = Child(parent, name, position);
        ParticleSystem system = particleObject.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = system.main;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        ParticleSystemRenderer renderer = particleObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return system;
    }

    static Gradient Fade(Color start, Color middle, Color end, float peak = 0.1f, float hold = 0.5f, float holdAlpha = 0.8f)
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(start, 0f), new GradientColorKey(middle, 0.4f), new GradientColorKey(end, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, peak), new GradientAlphaKey(holdAlpha, hold), new GradientAlphaKey(0f, 1f) });
        return gradient;
    }

    static void Grow(ParticleSystem system, float from, float to)
    {
        ParticleSystem.SizeOverLifetimeModule size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, from, 1f, to));
    }

    static void Spin(ParticleSystem system, float radiansPerSecond)
    {
        ParticleSystem.RotationOverLifetimeModule rotation = system.rotationOverLifetime;
        rotation.enabled = true;
        rotation.z = new ParticleSystem.MinMaxCurve(-radiansPerSecond, radiansPerSecond);
    }

    static void Rise(ParticleSystem system, float spread, float from, float to)
    {
        ParticleSystem.VelocityOverLifetimeModule velocity = system.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(-spread, spread);
        velocity.y = new ParticleSystem.MinMaxCurve(from, to);
        velocity.z = new ParticleSystem.MinMaxCurve(-spread, spread);
    }

    static void Burst(ParticleSystem system, float time, int count)
    {
        ParticleSystem.EmissionModule emission = system.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(time, (short)count) });
    }

    // Flames licking up from a box-shaped area, in world space whichever way the wreck lies.
    static ParticleSystem Flames(Transform parent, string name, Vector3 position, Vector3 area, float rate, float size)
    {
        ParticleSystem system = NewParticles(parent, name, position, wrecks.fire);
        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.playOnAwake = true;
        main.duration = 5f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.9f, 0.65f), new Color(1f, 0.7f, 0.4f));
        main.gravityModifier = -0.35f;
        main.maxParticles = 400;
        ParticleSystem.EmissionModule emission = system.emission;
        emission.rateOverTime = rate;
        ParticleSystem.ShapeModule shape = system.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = area;
        shape.randomDirectionAmount = 1f;
        Grow(system, 0.7f, 0.15f);
        ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
        color.enabled = true;
        color.color = Fade(new Color(1f, 0.95f, 0.75f), new Color(1f, 0.5f, 0.15f), new Color(0.55f, 0.1f, 0.03f), 0.12f, 0.55f, 0.75f);
        Spin(system, 1.6f);
        ParticleSystem.NoiseModule noise = system.noise;
        noise.enabled = true;
        noise.strength = 0.5f;
        noise.frequency = 1.4f;
        noise.scrollSpeed = 1.5f;
        return system;
    }

    // A column of smoke rising from a point.
    static ParticleSystem SmokeColumn(Transform parent, string name, Vector3 position, float radius, float rate, float size, Color tone, float lifetime, float rise)
    {
        ParticleSystem system = NewParticles(parent, name, position, wrecks.smoke);
        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.playOnAwake = true;
        main.duration = 5f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime * 0.65f, lifetime);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size);
        main.startColor = tone;
        main.maxParticles = 500;
        ParticleSystem.EmissionModule emission = system.emission;
        emission.rateOverTime = rate;
        ParticleSystem.ShapeModule shape = system.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = radius;
        Rise(system, 0.25f, rise * 0.7f, rise);
        Grow(system, 0.5f, 2.4f);
        ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
        color.enabled = true;
        color.color = Fade(Color.white, Color.white, Color.white, 0.08f, 0.45f, 0.7f);
        Spin(system, 0.35f);
        ParticleSystem.NoiseModule noise = system.noise;
        noise.enabled = true;
        noise.strength = 0.35f;
        noise.frequency = 0.35f;
        noise.scrollSpeed = 0.3f;
        return system;
    }

    // Engine smoke and fire on an intact vehicle; VehicleWreck turns them up as health drops.
    static void AddDamageEffects(GameObject root, VehicleWreck wreck, Vector3 engine, Vector3 engineArea)
    {
        Transform parent = Child(root.transform, "Damage", Vector3.zero).transform;
        ParticleSystem smoke = SmokeColumn(parent, "Damage Smoke", engine + Vector3.up * 0.1f, 0.3f, 26f, 1.2f, new Color(0.1f, 0.1f, 0.1f, 0.85f), 2.8f, 1.8f);
        ParticleSystem fire = Flames(parent, "Damage Fire", engine, engineArea, 45f, 0.85f);
        Set(wreck, "damageSmoke", smoke);
        Set(wreck, "damageFire", fire);
    }

    // ---------- the explosion

    static GameObject BuildExplosion()
    {
        GameObject root = new GameObject("Vehicle Explosion");
        try
        {
            Transform t = root.transform;

            // A white-hot core, the fireball rolling out and up, and burning chunks with smoke trails.
            ParticleSystem core = NewParticles(t, "Core Flash", Vector3.zero, wrecks.spark);
            ParticleSystem.MainModule main = core.main;
            main.loop = false;
            main.playOnAwake = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.22f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(6f, 8f);
            main.startColor = new Color(1f, 0.92f, 0.75f);
            Burst(core, 0f, 5);
            Grow(core, 0.6f, 1.3f);

            ParticleSystem fireball = NewParticles(t, "Fireball", Vector3.zero, wrecks.fire);
            main = fireball.main;
            main.loop = false;
            main.playOnAwake = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 9f);
            main.startSize = new ParticleSystem.MinMaxCurve(2f, 4.2f);
            main.gravityModifier = -0.3f;
            main.maxParticles = 200;
            Burst(fireball, 0f, 80);
            ParticleSystem.ShapeModule shape = fireball.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 1.1f;
            Grow(fireball, 0.5f, 1.5f);
            ParticleSystem.ColorOverLifetimeModule color = fireball.colorOverLifetime;
            color.enabled = true;
            Gradient burn = new Gradient();
            burn.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.95f, 0.8f), 0f), new GradientColorKey(new Color(1f, 0.55f, 0.15f), 0.25f), new GradientColorKey(new Color(0.38f, 0.13f, 0.035f), 0.6f), new GradientColorKey(Color.black, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.3f), new GradientAlphaKey(0.3f, 0.65f), new GradientAlphaKey(0f, 1f) });
            color.color = burn;
            ParticleSystem.LimitVelocityOverLifetimeModule drag = fireball.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.limit = 1.5f;
            drag.dampen = 0.12f;
            Spin(fireball, 1.2f);

            ParticleSystem smoke = NewParticles(t, "Smoke", Vector3.up * 0.3f, wrecks.smoke);
            main = smoke.main;
            main.loop = false;
            main.playOnAwake = true;
            main.duration = 1.5f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3f, 6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 5f);
            main.startSize = new ParticleSystem.MinMaxCurve(2f, 3.8f);
            main.startColor = new Color(0.085f, 0.08f, 0.075f, 0.8f);
            main.maxParticles = 200;
            ParticleSystem.EmissionModule emission = smoke.emission;
            emission.rateOverTime = 18f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0.05f, 26) });
            shape = smoke.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 1.2f;
            Rise(smoke, 0.3f, 0.8f, 1.6f);
            drag = smoke.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.limit = 1.2f;
            drag.dampen = 0.1f;
            Grow(smoke, 0.6f, 2.5f);
            color = smoke.colorOverLifetime;
            color.enabled = true;
            color.color = Fade(Color.white, Color.white, Color.white, 0.06f, 0.5f, 0.6f);
            Spin(smoke, 0.4f);

            ParticleSystem sparks = NewParticles(t, "Sparks", Vector3.zero, wrecks.spark);
            main = sparks.main;
            main.loop = false;
            main.playOnAwake = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(8f, 22f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.09f);
            main.startColor = new Color(1f, 0.75f, 0.35f);
            main.gravityModifier = 1f;
            main.maxParticles = 200;
            Burst(sparks, 0f, 90);
            shape = sparks.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.6f;
            ParticleSystemRenderer sparkRenderer = sparks.GetComponent<ParticleSystemRenderer>();
            sparkRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            sparkRenderer.velocityScale = 0.04f;
            sparkRenderer.lengthScale = 1f;
            Bounce(sparks, 0.3f, 0.4f);

            ParticleSystem chunks = NewParticles(t, "Chunks", Vector3.zero, wrecks.charredMetal);
            main = chunks.main;
            main.loop = false;
            main.playOnAwake = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3f, 5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 13f);
            main.startSize3D = false;
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.32f);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 1.3f;
            Burst(chunks, 0f, 18);
            shape = chunks.shape;
            shape.shapeType = ParticleSystemShapeType.Hemisphere;
            shape.radius = 0.8f;
            shape.rotation = new Vector3(-90f, 0f, 0f);
            ParticleSystem.RotationOverLifetimeModule tumble = chunks.rotationOverLifetime;
            tumble.enabled = true;
            tumble.separateAxes = true;
            tumble.x = new ParticleSystem.MinMaxCurve(-6f, 6f);
            tumble.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
            tumble.z = new ParticleSystem.MinMaxCurve(-6f, 6f);
            ParticleSystem.SizeOverLifetimeModule shrink = chunks.sizeOverLifetime;
            shrink.enabled = true;
            shrink.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.85f, 1f), new Keyframe(1f, 0f)));
            ParticleSystemRenderer chunkRenderer = chunks.GetComponent<ParticleSystemRenderer>();
            chunkRenderer.renderMode = ParticleSystemRenderMode.Mesh;
            chunkRenderer.mesh = wrecks.chunk;
            chunkRenderer.alignment = ParticleSystemRenderSpace.World;
            chunkRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            Bounce(chunks, 0.25f, 0.5f);

            ParticleSystem burning = NewParticles(t, "Burning Bits", Vector3.zero, wrecks.fire);
            main = burning.main;
            main.loop = false;
            main.playOnAwake = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(6f, 12f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.3f, 0.5f);
            main.startColor = new Color(1f, 0.7f, 0.35f);
            main.gravityModifier = 0.9f;
            Burst(burning, 0f, 14);
            shape = burning.shape;
            shape.shapeType = ParticleSystemShapeType.Hemisphere;
            shape.radius = 0.6f;
            shape.rotation = new Vector3(-90f, 0f, 0f);
            Grow(burning, 1f, 0.3f);
            ParticleSystem.TrailModule trails = burning.trails;
            trails.enabled = true;
            trails.ratio = 1f;
            trails.lifetime = 0.45f;
            trails.minVertexDistance = 0.12f;
            trails.dieWithParticles = false;
            trails.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
            trails.colorOverTrail = new ParticleSystem.MinMaxGradient(new Color(0.12f, 0.11f, 0.1f, 0.6f));
            trails.inheritParticleColor = false;
            burning.GetComponent<ParticleSystemRenderer>().trailMaterial = wrecks.smoke;

            ParticleSystem dust = NewParticles(t, "Dust Ring", Vector3.down * 0.6f, wrecks.smoke);
            main = dust.main;
            main.loop = false;
            main.playOnAwake = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(7f, 11f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.5f, 3f);
            main.startColor = new Color(0.36f, 0.33f, 0.29f, 0.5f);
            Burst(dust, 0f, 36);
            shape = dust.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 1.2f;
            shape.radiusThickness = 0f;
            shape.rotation = new Vector3(90f, 0f, 0f);
            drag = dust.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.limit = 0.5f;
            drag.dampen = 0.25f;
            Grow(dust, 0.7f, 1.6f);
            color = dust.colorOverLifetime;
            color.enabled = true;
            color.color = Fade(Color.white, Color.white, Color.white, 0.05f, 0.3f, 0.6f);

            // The fuel going up: a slower plume that rolls upwards out of the fireball and darkens into the smoke.
            ParticleSystem plume = NewParticles(t, "Fire Plume", Vector3.up * 0.5f, wrecks.fire);
            main = plume.main;
            main.loop = false;
            main.playOnAwake = true;
            main.duration = 0.4f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 1.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 2f);
            main.startSize = new ParticleSystem.MinMaxCurve(2.2f, 3.6f);
            main.maxParticles = 100;
            emission = plume.emission;
            emission.rateOverTime = 50f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 12) });
            shape = plume.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.9f;
            Rise(plume, 0.4f, 2.5f, 4.5f);
            Grow(plume, 0.6f, 1.5f);
            color = plume.colorOverLifetime;
            color.enabled = true;
            Gradient rolling = new Gradient();
            rolling.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.85f, 0.55f), 0f), new GradientColorKey(new Color(1f, 0.45f, 0.1f), 0.3f), new GradientColorKey(new Color(0.32f, 0.11f, 0.03f), 0.65f), new GradientColorKey(Color.black, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.4f, 0.55f), new GradientAlphaKey(0f, 1f) });
            color.color = rolling;
            Spin(plume, 0.9f);

            Light flash = FireLight(t, Vector3.up * 0.5f, 24f, 30f);
            flash.name = "Flash";
            flash.color = new Color(1f, 0.62f, 0.3f);

            AudioClip boom = WriteExplosionSound();
            AudioSource boomSource = root.AddComponent<AudioSource>();
            boomSource.clip = boom;
            boomSource.volume = 1f;
            boomSource.playOnAwake = true;
            boomSource.spatialBlend = 0.85f;
            boomSource.minDistance = 10f;
            boomSource.maxDistance = 150f;
            boomSource.dopplerLevel = 0f;
            AudioClip impact = AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(RocketImpactSoundGuid));
            if (impact)
            {
                AudioSource crack = root.AddComponent<AudioSource>();
                crack.clip = impact;
                crack.volume = 0.8f;
                crack.pitch = 0.7f;
                crack.playOnAwake = true;
                crack.spatialBlend = 0.85f;
                crack.minDistance = 10f;
                crack.maxDistance = 150f;
                crack.dopplerLevel = 0f;
            }

            ExplosionEffect effect = root.AddComponent<ExplosionEffect>();
            Set(effect, "flash", flash);
            Set(effect, "lifetime", 9f);

            return PrefabUtility.SaveAsPrefabAsset(root, ExplosionPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static void Bounce(ParticleSystem system, float bounce, float dampen)
    {
        ParticleSystem.CollisionModule collision = system.collision;
        collision.enabled = true;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.quality = ParticleSystemCollisionQuality.Medium;
        collision.bounce = bounce;
        collision.dampen = dampen;
        collision.lifetimeLoss = 0.1f;
        collision.collidesWith = 1;
    }

    // A deep boom: a crack, a falling low thump, a long rumble and crackling debris.
    static AudioClip WriteExplosionSound()
    {
        const int rate = 44100;
        const float seconds = 3.5f;
        int count = (int)(rate * seconds);
        System.Random random = new System.Random(1234);
        float[] samples = new float[count];
        float rumble = 0f, rumble2 = 0f, crackle = 0f, phase = 0f, peak = 0.0001f;
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)rate;
            float white = (float)(random.NextDouble() * 2.0 - 1.0);
            // Two one-pole low passes make a dark rumble.
            rumble += (white - rumble) * 0.02f;
            rumble2 += (rumble - rumble2) * 0.05f;
            float frequency = Mathf.Lerp(28f, 62f, Mathf.Exp(-t * 4f));
            phase += 2f * Mathf.PI * frequency / rate;
            float thump = Mathf.Sin(phase) * Mathf.Exp(-t * 2.6f);
            float crack = white * Mathf.Exp(-t * 45f);
            if (random.NextDouble() < 0.0025 * Mathf.Exp(-t * 1.2f)) crackle = (float)(random.NextDouble() * 0.6 + 0.2);
            crackle *= 0.93f;
            float body = rumble2 * 14f * Mathf.Exp(-t * 1.1f) * (1f - Mathf.Exp(-t * 60f));
            samples[i] = 0.9f * thump + 0.55f * crack + body + crackle * white * 0.5f;
            peak = Mathf.Max(peak, Mathf.Abs(samples[i]));
        }
        // Fade the very end to silence.
        int fade = rate / 4;
        for (int i = 0; i < fade; i++) samples[count - 1 - i] *= i / (float)fade;

        string path = $"{AudioFolder}/{ExplosionSoundName}.wav";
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
            foreach (float sample in samples) writer.Write((short)Mathf.Clamp(sample / peak * 0.9f * 32767f, -32767f, 32767f));
        }
        AssetDatabase.ImportAsset(path);
        return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
    }

    // ---------- the Ridgeback's wreck

    static readonly Vector3 LostWheelHub = new Vector3(1.16f, 0.58f, 2.04f);

    // The body's dents: the front right corner (where the wheel came off) crushed, the hood buckled,
    // a door and the bed corner stoved in, everything crumpled a little.
    static Vector3 RidgebackDamage(Vector3 p)
    {
        return Crumple(p, 0.03f, 11)
             + Dent(p, new Vector3(0.85f, 0.95f, 2.4f), 1.0f, new Vector3(-0.16f, -0.16f, -0.2f))
             + Dent(p, new Vector3(0.1f, 1.5f, 1.7f), 0.75f, new Vector3(0f, 0.12f, 0f))
             + Dent(p, new Vector3(-0.9f, 1.05f, -0.1f), 0.65f, new Vector3(0.14f, -0.03f, 0f))
             + Dent(p, new Vector3(0.75f, 1.15f, -2.45f), 0.6f, new Vector3(-0.1f, -0.1f, 0.12f))
             + Dent(p, new Vector3(0f, 2.3f, 0.1f), 0.9f, new Vector3(0.1f, -0.2f, 0f));
    }

    // Burnt tyres, flat where they sit.
    static Vector3 FlatTyre(Vector3 p, Vector3 hub)
    {
        Vector3 local = p - hub;
        Vector3 push = Crumple(p, 0.02f, 21, 5f);
        if (local.y < -0.5f) push.y += (-0.5f - local.y) * 0.55f;
        return push;
    }

    static void AddRidgebackWreck(GameObject root, VehicleWreck wreckComponent, Transform model, Transform turretRoot,
        (string name, Vector3 hub, bool front)[] wheels)
    {
        GameObject wreckObject = Child(root.transform, "Wreck", Vector3.zero);
        Transform wreck = wreckObject.transform;
        Material[] bodyMaterials = { wrecks.charredPaint, wrecks.charredMetal, wrecks.ash, wrecks.deadGlass, wrecks.deadGlass };
        Material[] wheelMaterials = { wrecks.burntRubber, wrecks.charredMetal };

        Mesh body = RidgebackBody();
        Renderer bodyRenderer = WreckVisual(wreck, "Body", SaveMesh(Wrecked(body, "Ridgeback Wreck Body", Matrix4x4.identity, RidgebackDamage)), bodyMaterials, Vector3.zero, Quaternion.identity);
        Object.DestroyImmediate(body);

        Mesh wheel = RidgebackWheel();
        Mesh wreckWheel = SaveMesh(Wrecked(wheel, "Ridgeback Wreck Wheel", Matrix4x4.identity, p => FlatTyre(p, Vector3.zero)));
        Mesh looseWheel = SaveMesh(Wrecked(wheel, "Ridgeback Loose Wheel", Matrix4x4.identity, p => Crumple(p, 0.03f, 31, 4f)));
        Object.DestroyImmediate(wheel);
        foreach ((string name, Vector3 hub, bool front) in wheels)
        {
            if (Vector3.Distance(hub, LostWheelHub) < 0.01f) continue;
            bool right = hub.x > 0f;
            Quaternion camber = Quaternion.Euler(0f, front ? (right ? -12f : 9f) : 0f, right ? -7f : 6f);
            WreckVisual(wreck, name, wreckWheel, wheelMaterials, hub, camber * (right ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f)));
            AddBox(wreckObject, hub, new Vector3(0.52f, 1.36f, 1.36f));
        }

        // The gun: still on its mount, turned aside and sagging, its barrels blown off.
        Mesh mount = TurretMount();
        WreckVisual(wreck, "Gun Mount", SaveMesh(Wrecked(mount, "Ridgeback Wreck Gun Mount", Matrix4x4.identity, p => Crumple(p, 0.02f, 41, 5f))), bodyMaterials, turretRoot.localPosition, Quaternion.Euler(0f, 35f, 0f));
        Object.DestroyImmediate(mount);
        Mesh gun = TurretGun();
        Quaternion gunTurn = Quaternion.Euler(0f, 35f, 0f) * Quaternion.Euler(24f, 0f, 9f);
        WreckVisual(wreck, "Gun", SaveMesh(Wrecked(gun, "Ridgeback Wreck Gun", Matrix4x4.identity, p => Crumple(p, 0.025f, 43, 5f) + Dent(p, new Vector3(0.2f, 0.3f, 0.25f), 0.35f, new Vector3(-0.05f, -0.06f, -0.04f)))),
            bodyMaterials, turretRoot.localPosition + Quaternion.Euler(0f, 35f, 0f) * new Vector3(0f, 0.4f, 0f), gunTurn);
        Object.DestroyImmediate(gun);

        Mesh steering = SteeringWheel();
        Quaternion column = Quaternion.LookRotation(new Vector3(0f, -0.42f, 0.9f).normalized, Vector3.up);
        WreckVisual(wreck, "Steering Wheel", SaveMesh(Wrecked(steering, "Ridgeback Wreck Steering Wheel", Matrix4x4.identity, p => Crumple(p, 0.02f, 47, 6f) + Vector3.forward * (0.06f * Mathf.Max(0f, p.x)))), bodyMaterials, SteeringWheelCenter, column * Quaternion.Euler(0f, 0f, 25f));
        Object.DestroyImmediate(steering);

        // Collision: the body and cage as before, and the three wheels left. The corner without a
        // wheel rests on the body, so the wreck sits tipped over to it.
        AddBox(wreckObject, new Vector3(0f, 1.12f, 0.12f), new Vector3(2.9f, 0.9f, 5.7f));
        AddBox(wreckObject, new Vector3(0f, 1.95f, 0.1f), new Vector3(1.6f, 0.7f, 1.5f));

        // Pieces that fly off: the lost wheel, burning, the gun's barrels and a panel off the bed.
        List<Transform> debris = new List<Transform>();
        List<ParticleSystem> flames = new List<ParticleSystem>();
        List<ParticleSystem> smoke = new List<ParticleSystem>();
        Transform lost = Debris(wreck, "Wheel", looseWheel, wheelMaterials, LostWheelHub, Quaternion.identity);
        Add(flames, Flames(lost, "Flames", Vector3.zero, new Vector3(0.4f, 0.9f, 0.9f), 16f, 0.5f));
        Add(smoke, SmokeColumn(lost, "Smoke", Vector3.zero, 0.3f, 3f, 0.8f, new Color(0.07f, 0.065f, 0.06f, 0.6f), 3f, 1.2f));
        debris.Add(lost);
        Mesh barrels = TurretBarrels();
        debris.Add(Debris(wreck, "Gun Barrels", SaveMesh(Wrecked(barrels, "Ridgeback Wreck Gun Barrels", Matrix4x4.identity, p => Crumple(p, 0.015f, 53, 5f) + Vector3.right * (0.12f * p.z * p.z))),
            bodyMaterials, turretRoot.localPosition + new Vector3(0.1f, 0.4f, 0.55f), Quaternion.Euler(0f, 35f, 0f)));
        Object.DestroyImmediate(barrels);
        debris.Add(Debris(wreck, "Panel", Panel("Ridgeback Wreck Panel", 1.1f, 0.8f), new[] { wrecks.charredPaint }, new Vector3(-0.5f, 1.3f, -1.6f), Quaternion.Euler(10f, 20f, 0f)));

        // Fires in the cab, the engine and the bed, with smoke rising from them.
        Add(flames, Flames(wreck, "Fire Cab", new Vector3(0f, 1.2f, -0.1f), new Vector3(1.2f, 0.3f, 0.9f), 55f, 1.1f));
        Add(flames, Flames(wreck, "Fire Engine", new Vector3(0.2f, 1.45f, 1.8f), new Vector3(1.1f, 0.25f, 1.0f), 45f, 1.0f));
        Add(flames, Flames(wreck, "Fire Bed", new Vector3(0f, 1.15f, -1.6f), new Vector3(1.0f, 0.25f, 1.2f), 30f, 0.85f));
        Add(smoke, SmokeColumn(wreck, "Smoke", new Vector3(0f, 2.1f, 0.4f), 0.7f, 9f, 2.0f, new Color(0.06f, 0.055f, 0.05f, 0.7f), 6f, 1.6f));
        Add(smoke, SmokeColumn(wreck, "Smoke Engine", new Vector3(0.2f, 2.0f, 1.8f), 0.5f, 5f, 1.6f, new Color(0.08f, 0.075f, 0.07f, 0.6f), 5f, 1.4f));
        Light fireLight = FireLight(wreck, new Vector3(0f, 2.0f, 0.4f), 11f, 5f);

        Set(wreckComponent, "intactParts", new Object[] { model.gameObject, turretRoot.gameObject });
        Set(wreckComponent, "wreck", wreckObject);
        Set(wreckComponent, "debris", debris.ToArray());
        Set(wreckComponent, "flames", flames.ToArray());
        Set(wreckComponent, "smoke", smoke.ToArray());
        Set(wreckComponent, "fireLight", fireLight);
        Set(wreckComponent, "embers", new Object[] { bodyRenderer });
        Set(wreckComponent, "explosionEffect", wrecks.explosion);
        wreckObject.SetActive(false);
    }

    // ---------- the Stingray's wreck

    // Nose crushed, the left wing bent down, the right wing broken off near the root with a jagged
    // edge, a tail fin bent, everything crumpled.
    static Vector3 StingrayDamage(Vector3 p)
    {
        Vector3 push = Crumple(p, 0.035f, 61)
            + Dent(p, new Vector3(0f, 0.95f, 2.5f), 0.9f, new Vector3(0.05f, -0.14f, -0.28f))
            + Dent(p, new Vector3(0.6f, 2.15f, -2.6f), 0.55f, new Vector3(0.18f, -0.12f, 0f))
            + Dent(p, new Vector3(-0.8f, 1.0f, 1.0f), 0.6f, new Vector3(0.1f, 0.05f, 0f));
        if (p.x < -1.5f) push.y -= 0.2f * Smooth01(1.5f, 2.7f, -p.x);
        if (p.x > 1.2f) push += Crumple(p, 0.09f, 67, 6f) * Smooth01(1.2f, 1.65f, p.x);
        return push;
    }

    static void AddStingrayWreck(GameObject root, VehicleWreck wreckComponent, Transform model, Transform guns)
    {
        GameObject wreckObject = Child(root.transform, "Wreck", Vector3.zero);
        Transform wreck = wreckObject.transform;
        Material[] materials = { wrecks.charredHull, wrecks.charredUnderside, wrecks.deadGlass, wrecks.deadGlow };

        MeshKit tip = new MeshKit(4);
        Mesh body = StingrayBody(tip);
        Mesh tipSource = tip.Build("Stingray Wing Tip Source");
        Renderer bodyRenderer = WreckVisual(wreck, "Body", SaveMesh(Wrecked(body, "Stingray Wreck Body", Matrix4x4.identity, StingrayDamage)), materials, Vector3.zero, Quaternion.identity);
        Object.DestroyImmediate(body);

        // The broken-off wing tip and pod fly away, burning; so does a piece of hull.
        List<Transform> debris = new List<Transform>();
        List<ParticleSystem> flames = new List<ParticleSystem>();
        List<ParticleSystem> smoke = new List<ParticleSystem>();
        Vector3 tipCenter = new Vector3(2.2f, 0.7f, 0f);
        // Built where it sits on the flyer, then moved to be centred on the piece; its broken inner
        // edge is jagged.
        Mesh tipMesh = Wrecked(tipSource, "Stingray Wreck Wing Tip", Matrix4x4.identity, p => Crumple(p, 0.04f, 71) + Crumple(p, 0.08f, 73, 6f) * (1f - Smooth01(1.65f, 2.0f, p.x)));
        Object.DestroyImmediate(tipSource);
        Vector3[] vertices = tipMesh.vertices;
        for (int i = 0; i < vertices.Length; i++) vertices[i] -= tipCenter;
        tipMesh.vertices = vertices;
        tipMesh.RecalculateBounds();
        tipMesh = SaveMesh(tipMesh);
        Transform wingTip = Debris(wreck, "Wing Tip", tipMesh, materials, tipCenter, Quaternion.identity);
        Add(flames, Flames(wingTip, "Flames", new Vector3(-0.5f, 0.3f, 0f), new Vector3(0.3f, 0.3f, 0.9f), 18f, 0.6f));
        Add(smoke, SmokeColumn(wingTip, "Smoke", new Vector3(-0.5f, 0.4f, 0f), 0.3f, 3f, 0.9f, new Color(0.07f, 0.065f, 0.06f, 0.6f), 3.5f, 1.2f));
        debris.Add(wingTip);
        debris.Add(Debris(wreck, "Panel", Panel("Stingray Wreck Panel", 0.9f, 1.1f), new[] { wrecks.charredHull }, new Vector3(0.3f, 1.55f, -1.3f), Quaternion.Euler(-12f, 0f, 15f)));

        // Collision: the fuselage, the left wing and pod (bent down), the stump of the right wing.
        CapsuleCollider fuselage = wreckObject.AddComponent<CapsuleCollider>();
        fuselage.center = new Vector3(0f, 1.0f, -0.2f);
        fuselage.radius = 0.62f;
        fuselage.height = 5.3f;
        fuselage.direction = 2;
        CapsuleCollider pod = wreckObject.AddComponent<CapsuleCollider>();
        pod.center = new Vector3(-2.62f, 0.18f, 0.1f);
        pod.radius = 0.3f;
        pod.height = 2.9f;
        pod.direction = 2;
        AddBox(wreckObject, new Vector3(-1.55f, 0.88f, -0.15f), new Vector3(1.9f, 0.4f, 1.6f));
        AddBox(wreckObject, new Vector3(1.1f, 1.05f, -0.15f), new Vector3(1.0f, 0.35f, 1.4f));

        // The cockpit burns, and the broken wing root and the left engine.
        Add(flames, Flames(wreck, "Fire Cockpit", new Vector3(0f, 1.25f, -0.2f), new Vector3(0.6f, 0.3f, 1.4f), 50f, 1.0f));
        Add(flames, Flames(wreck, "Fire Wing Root", new Vector3(1.45f, 1.1f, 0f), new Vector3(0.3f, 0.3f, 1.1f), 30f, 0.8f));
        Add(flames, Flames(wreck, "Fire Engine", new Vector3(-2.62f, 0.3f, -0.9f), new Vector3(0.4f, 0.3f, 0.6f), 20f, 0.7f));
        Add(smoke, SmokeColumn(wreck, "Smoke", new Vector3(0f, 2.0f, -0.2f), 0.6f, 9f, 2.0f, new Color(0.06f, 0.055f, 0.05f, 0.7f), 6f, 1.6f));
        Add(smoke, SmokeColumn(wreck, "Smoke Wing", new Vector3(1.45f, 1.7f, 0f), 0.4f, 5f, 1.5f, new Color(0.08f, 0.075f, 0.07f, 0.6f), 5f, 1.4f));
        Light fireLight = FireLight(wreck, new Vector3(0f, 1.9f, -0.2f), 11f, 5f);

        Set(wreckComponent, "intactParts", new Object[] { model.gameObject, guns.gameObject });
        Set(wreckComponent, "wreck", wreckObject);
        Set(wreckComponent, "debris", debris.ToArray());
        Set(wreckComponent, "flames", flames.ToArray());
        Set(wreckComponent, "smoke", smoke.ToArray());
        Set(wreckComponent, "fireLight", fireLight);
        Set(wreckComponent, "embers", new Object[] { bodyRenderer });
        Set(wreckComponent, "explosionEffect", wrecks.explosion);
        wreckObject.SetActive(false);
    }
}
