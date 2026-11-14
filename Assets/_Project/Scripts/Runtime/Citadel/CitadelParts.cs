using System;
using UnityEngine;

namespace TowerStrategy.Citadel
{
    [Serializable]
    public sealed class CitadelPalette
    {
        public Material Panel;
        public Material Trim;
        public Material Frame;
        public Material Glow;
        public Material Teal;
        public Material Hologram;
        public Material FxAdditive;
        public Material FxAlpha;
    }

    // Moving parts of a module that the turret logic animates.
    // Yaw turns around the vertical axis, Pitch (a child of Yaw) raises and lowers the gun around its trunnions.
    // The bore axis runs along Pitch's local +Z through its origin, and Muzzle sits on that axis with the same
    // rotation, so aiming Pitch at a point makes the shot pass through that point.
    public sealed class ModuleRig
    {
        public ModuleType Type;
        public GameObject Root;
        public Transform Yaw;
        public Transform Pitch;
        public Transform Muzzle;
        public Transform[] Spinners = Array.Empty<Transform>();
        public Transform Barrel;
        public Vector3 BarrelRest;
        public float MuzzleDistance;
        public float PivotForward;   // trunnions sit this far in front of the turning axis

        // Missile launcher only: tube mouths (parallel to the bore axis, forward = launch direction), the missile
        // noses showing in them while loaded, and the search radar that spins on its mast.
        public Transform[] Tubes = Array.Empty<Transform>();
        public GameObject[] Loaded = Array.Empty<GameObject>();
        public Transform Radar;
    }

    // Builds citadel pieces from bevelled primitives in the style of the concept sheets:
    // white panels, orange trims, graphite frames, blue glow. Sizes follow the 4 x 4 x 3 m grid.
    public static class CitadelParts
    {
        public const float PlatformHeight = 0.38f;
        public const float PedestalTop = 1.28f;
        static readonly Quaternion AlongZ = Quaternion.Euler(90f, 0f, 0f);
        static readonly Quaternion AlongX = Quaternion.Euler(0f, 0f, 90f);

        // Trunnion axis relative to the top of the pedestal (y up, z forward from the turning axis).
        // Mounting it forward lets the barrel dip past the turntable instead of into it.
        public static Vector3 PivotOffset(ModuleType type) => type switch
        {
            ModuleType.Minigun => new Vector3(0f, 0.82f, 0.42f),
            ModuleType.Autocannon => new Vector3(0f, 0.85f, 0.35f),
            ModuleType.HeavyCannon => new Vector3(0f, 1.08f, 0.3f),
            ModuleType.AirDefense => new Vector3(0f, 0.95f, 0f),
            _ => Vector3.zero,
        };

        // Height of the trunnion axis above the module origin (the platform deck).
        public static float PivotHeight(ModuleType type) => PedestalTop + PivotOffset(type).y;

        static Mesh Box(float x, float y, float z, float r) => MeshFactory.RoundedBox(new Vector3(x, y, z), r);
        static Mesh Cyl(float r, float h) => MeshFactory.Frustum(r, r, h);

        public static GameObject Part(Transform parent, Mesh mesh, Material material, Vector3 position, Quaternion? rotation = null, string name = "Part")
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = rotation ?? Quaternion.identity;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        static Transform Group(Transform parent, string name, Vector3 position)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = position;
            return t;
        }

        // Places the same part on all four sides, `local` is the offset for the +Z side.
        static void FourSides(Transform parent, Mesh mesh, Material material, Vector3 local)
        {
            for (int i = 0; i < 4; i++)
            {
                var rot = Quaternion.Euler(0f, i * 90f, 0f);
                Part(parent, mesh, material, rot * local, rot);
            }
        }

        static void FourCorners(Transform parent, Mesh mesh, Material material, float offset, float y)
        {
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                Part(parent, mesh, material, new Vector3(sx * offset, y, sz * offset));
        }

        // One storey of a column; origin at the bottom centre.
        public static GameObject Block(Transform parent, CitadelPalette p)
        {
            var t = new GameObject("Block").transform;
            t.SetParent(parent, false);
            Part(t, Box(3.7f, 2.6f, 3.7f, 0.3f), p.Panel, new Vector3(0f, 1.45f, 0f));
            Part(t, Box(3.86f, 0.36f, 3.86f, 0.12f), p.Frame, new Vector3(0f, 0.18f, 0f));
            Part(t, Box(3.88f, 0.26f, 3.88f, 0.1f), p.Trim, new Vector3(0f, 2.86f, 0f));
            FourCorners(t, Box(0.55f, 2.3f, 0.55f, 0.15f), p.Trim, 1.62f, 1.5f);
            FourSides(t, Box(1.7f, 1.1f, 0.14f, 0.05f), p.Frame, new Vector3(0f, 1.2f, 1.84f));
            FourSides(t, Box(1.3f, 0.16f, 0.1f, 0.04f), p.Glow, new Vector3(0f, 1.98f, 1.86f));
            FourSides(t, Box(0.22f, 0.7f, 0.1f, 0.04f), p.Glow, new Vector3(0.6f, 1.2f, 1.92f));
            return t.gameObject;
        }

        // Roof of a column that carries a module; origin at the top of the column.
        // Kept low at the edges so a lowered barrel never sinks into it.
        public static GameObject Platform(Transform parent, CitadelPalette p)
        {
            var t = new GameObject("Platform").transform;
            t.SetParent(parent, false);
            Part(t, Box(3.9f, 0.3f, 3.9f, 0.1f), p.Frame, new Vector3(0f, 0.15f, 0f));
            Part(t, Box(3.4f, 0.1f, 3.4f, 0.04f), p.Panel, new Vector3(0f, 0.33f, 0f));
            FourSides(t, Box(3.0f, 0.12f, 0.16f, 0.05f), p.Trim, new Vector3(0f, 0.41f, 1.8f));
            FourCorners(t, Box(0.42f, 0.2f, 0.42f, 0.08f), p.Frame, 1.74f, 0.42f);
            Part(t, MeshFactory.Torus(1.15f, 0.06f), p.Glow, new Vector3(0f, 0.39f, 0f));
            return t.gameObject;
        }

        public static ModuleRig Module(Transform parent, ModuleType type, CitadelPalette p)
        {
            var rig = new ModuleRig { Type = type };
            var t = new GameObject(Fortress.GunName(type)).transform;
            t.SetParent(parent, false);
            rig.Root = t.gameObject;

            // Pedestal shared by all guns: a narrow column so the barrel can dip over it.
            Part(t, MeshFactory.Frustum(1.05f, 0.95f, 0.24f), p.Frame, new Vector3(0f, 0.12f, 0f));
            FourCorners(t, Box(0.34f, 0.3f, 0.34f, 0.1f), p.Trim, 0.6f, 0.36f);
            Part(t, MeshFactory.Frustum(0.62f, 0.5f, 0.9f), p.Panel, new Vector3(0f, 0.69f, 0f));
            Part(t, MeshFactory.Torus(0.54f, 0.05f), p.Glow, new Vector3(0f, 0.9f, 0f));
            Part(t, Cyl(0.58f, 0.14f), p.Trim, new Vector3(0f, 1.21f, 0f));

            rig.Yaw = Group(t, "Yaw", new Vector3(0f, PedestalTop, 0f));
            rig.Pitch = Group(rig.Yaw, "Pitch", PivotOffset(type));
            rig.PivotForward = PivotOffset(type).z;
            switch (type)
            {
                case ModuleType.Minigun: Minigun(rig, p); break;
                case ModuleType.Autocannon: Autocannon(rig, p); break;
                case ModuleType.HeavyCannon: HeavyCannon(rig, p); break;
                case ModuleType.AirDefense: AirDefense(rig, p); break;
            }
            rig.MuzzleDistance = rig.Pitch.InverseTransformPoint(rig.Muzzle.position).z;
            return rig;
        }

        // Six-barrel rotary gun: short, light, turns fast, dips steeply.
        static void Minigun(ModuleRig rig, CitadelPalette p)
        {
            Transform yaw = rig.Yaw, pitch = rig.Pitch;
            Part(yaw, Cyl(0.48f, 0.14f), p.Frame, new Vector3(0f, 0.07f, 0f));
            Part(yaw, Box(1.14f, 0.12f, 0.6f, 0.04f), p.Panel, new Vector3(0f, 0.2f, 0f));
            for (int s = -1; s <= 1; s += 2)
                Part(yaw, Box(0.14f, 0.86f, 0.5f, 0.05f), p.Frame, new Vector3(s * 0.5f, 0.69f, 0.42f));

            Part(pitch, Box(0.78f, 0.6f, 0.85f, 0.18f), p.Trim, Vector3.zero);
            Part(pitch, Box(0.6f, 0.08f, 0.62f, 0.03f), p.Panel, new Vector3(0f, 0.32f, -0.02f));
            Part(pitch, Box(0.8f, 0.14f, 0.28f, 0.04f), p.Frame, new Vector3(0f, -0.05f, 0.2f));
            Part(pitch, Box(0.14f, 0.18f, 0.3f, 0.05f), p.Frame, new Vector3(0.18f, 0.42f, 0.02f));
            Part(pitch, Cyl(0.3f, 0.26f), p.Frame, new Vector3(-0.74f, 0f, 0f), AlongX);
            Part(pitch, Cyl(0.16f, 0.28f), p.Glow, new Vector3(-0.74f, 0f, 0f), AlongX);
            Part(pitch, Cyl(0.16f, 0.1f), p.Frame, new Vector3(0.62f, 0f, 0f), AlongX);

            var spinner = Group(pitch, "Spinner", new Vector3(0f, 0f, 0.43f));
            Part(spinner, Cyl(0.26f, 0.2f), p.Frame, new Vector3(0f, 0f, 0.1f), AlongZ);
            Part(spinner, Cyl(0.06f, 1.3f), p.Panel, new Vector3(0f, 0f, 0.8f), AlongZ);
            for (int b = 0; b < 6; b++)
            {
                float a = b * Mathf.PI / 3f;
                Part(spinner, Cyl(0.045f, 1.45f), p.Frame, new Vector3(Mathf.Cos(a) * 0.14f, Mathf.Sin(a) * 0.14f, 0.85f), AlongZ);
            }
            Part(spinner, Cyl(0.22f, 0.07f), p.Trim, new Vector3(0f, 0f, 0.95f), AlongZ);
            Part(spinner, Cyl(0.22f, 0.09f), p.Frame, new Vector3(0f, 0f, 1.5f), AlongZ);
            rig.Spinners = new[] { spinner };
            rig.Muzzle = Group(pitch, "Muzzle", new Vector3(0f, 0f, 2.03f));
        }

        // Single long barrel with a muzzle brake, a top magazine and ammo boxes on the sides; recoils on every shot.
        static void Autocannon(ModuleRig rig, CitadelPalette p)
        {
            Transform yaw = rig.Yaw, pitch = rig.Pitch;
            Part(yaw, Cyl(0.5f, 0.15f), p.Frame, new Vector3(0f, 0.075f, 0f));
            Part(yaw, Box(1.28f, 0.12f, 0.6f, 0.04f), p.Panel, new Vector3(0f, 0.21f, 0f));
            for (int s = -1; s <= 1; s += 2)
            {
                Part(yaw, Box(0.16f, 0.93f, 0.7f, 0.06f), p.Frame, new Vector3(s * 0.56f, 0.735f, 0.35f));
                Part(yaw, Box(0.18f, 0.14f, 0.72f, 0.04f), p.Trim, new Vector3(s * 0.56f, 1.0f, 0.35f));
                Part(yaw, Box(0.28f, 0.4f, 0.62f, 0.08f), p.Trim, new Vector3(s * 0.8f, 0.45f, 0.3f));
                Part(yaw, Box(0.3f, 0.08f, 0.4f, 0.03f), p.Frame, new Vector3(s * 0.8f, 0.68f, 0.3f));
            }

            Part(pitch, Box(0.86f, 0.66f, 1.0f, 0.2f), p.Panel, Vector3.zero);
            Part(pitch, Box(0.9f, 0.16f, 0.36f, 0.05f), p.Trim, new Vector3(0f, 0.04f, 0.2f));
            Part(pitch, Box(0.46f, 0.28f, 0.56f, 0.08f), p.Frame, new Vector3(0f, 0.47f, -0.1f));
            Part(pitch, Box(0.56f, 0.5f, 0.2f, 0.1f), p.Frame, new Vector3(0f, 0f, 0.6f));
            for (int s = -1; s <= 1; s += 2)
                Part(pitch, Cyl(0.14f, 0.1f), p.Frame, new Vector3(s * 0.69f, 0f, 0f), AlongX);

            var barrel = Group(pitch, "Barrel", new Vector3(0f, 0f, 0.7f));
            Part(barrel, Cyl(0.15f, 0.55f), p.Trim, new Vector3(0f, 0f, 0.27f), AlongZ);
            Part(barrel, MeshFactory.Frustum(0.1f, 0.085f, 1.8f), p.Frame, new Vector3(0f, 0f, 1.15f), AlongZ);
            Part(barrel, Cyl(0.12f, 0.08f), p.Trim, new Vector3(0f, 0f, 1.5f), AlongZ);
            Part(barrel, Box(0.32f, 0.26f, 0.4f, 0.08f), p.Frame, new Vector3(0f, 0f, 2.18f));
            rig.Barrel = barrel;
            rig.BarrelRest = barrel.localPosition;
            rig.Muzzle = Group(barrel, "Muzzle", new Vector3(0f, 0f, 2.4f));
        }

        // Armoured housing with a thick barrel and recoil cylinders above it: slow to turn and to lift,
        // short dip, big recoil.
        static void HeavyCannon(ModuleRig rig, CitadelPalette p)
        {
            Transform yaw = rig.Yaw, pitch = rig.Pitch;
            Part(yaw, Cyl(0.72f, 0.16f), p.Frame, new Vector3(0f, 0.08f, 0f));
            Part(yaw, Box(2.0f, 0.12f, 0.9f, 0.05f), p.Panel, new Vector3(0f, 0.22f, 0f));
            for (int s = -1; s <= 1; s += 2)
            {
                Part(yaw, Box(0.24f, 1.22f, 1.05f, 0.08f), p.Frame, new Vector3(s * 0.86f, 0.89f, 0.3f));
                Part(yaw, Box(0.26f, 0.18f, 1.07f, 0.05f), p.Trim, new Vector3(s * 0.86f, 1.3f, 0.3f));
            }

            Part(pitch, Box(1.3f, 0.95f, 1.24f, 0.26f), p.Panel, Vector3.zero);
            Part(pitch, Box(1.34f, 0.22f, 0.28f, 0.06f), p.Trim, new Vector3(0f, 0f, 0.3f));
            Part(pitch, Box(1.34f, 0.22f, 0.28f, 0.06f), p.Trim, new Vector3(0f, 0f, -0.3f));
            Part(pitch, Box(0.9f, 0.8f, 0.3f, 0.12f), p.Frame, new Vector3(0f, 0f, 0.76f));
            Part(pitch, Box(0.42f, 0.18f, 0.5f, 0.08f), p.Frame, new Vector3(0.3f, 0.52f, -0.12f));
            for (int s = -1; s <= 1; s += 2)
            {
                Part(pitch, Cyl(0.26f, 0.14f), p.Frame, new Vector3(s * 1.05f, 0f, 0f), AlongX);
                Part(pitch, Cyl(0.12f, 0.15f), p.Glow, new Vector3(s * 1.05f, 0f, 0f), AlongX);
                Part(pitch, Cyl(0.085f, 1.15f), p.Panel, new Vector3(s * 0.16f, 0.44f, 1.45f), AlongZ);
            }
            Part(pitch, Box(0.52f, 0.22f, 0.14f, 0.05f), p.Frame, new Vector3(0f, 0.44f, 1.95f));

            var barrel = Group(pitch, "Barrel", new Vector3(0f, 0f, 0.9f));
            Part(barrel, Cyl(0.34f, 0.75f), p.Trim, new Vector3(0f, 0f, 0.37f), AlongZ);
            Part(barrel, MeshFactory.Frustum(0.24f, 0.2f, 2.6f), p.Frame, new Vector3(0f, 0f, 1.4f), AlongZ);
            Part(barrel, Cyl(0.26f, 0.12f), p.Trim, new Vector3(0f, 0f, 2.15f), AlongZ);
            Part(barrel, Box(0.62f, 0.42f, 0.5f, 0.12f), p.Frame, new Vector3(0f, 0f, 2.8f));
            rig.Barrel = barrel;
            rig.BarrelRest = barrel.localPosition;
            rig.Muzzle = Group(barrel, "Muzzle", new Vector3(0f, 0f, 3.07f));
        }

        // Air defence: a six-tube missile container on a yoke, a fire-control dish on its roof looking along the
        // tubes, and a search radar spinning on a mast behind it. The trunnions sit near the container's rear and
        // the mast stands far enough back that the container can rise to 85° past the turning antenna.
        static void AirDefense(ModuleRig rig, CitadelPalette p)
        {
            Transform yaw = rig.Yaw, pitch = rig.Pitch;
            Part(yaw, Cyl(0.66f, 0.16f), p.Frame, new Vector3(0f, 0.08f, 0f));
            Part(yaw, Box(1.5f, 0.12f, 1.2f, 0.04f), p.Panel, new Vector3(0f, 0.22f, 0f));
            for (int s = -1; s <= 1; s += 2)
            {
                Part(yaw, Box(0.16f, 0.9f, 0.55f, 0.06f), p.Frame, new Vector3(s * 0.74f, 0.7f, 0f));
                Part(yaw, Box(0.18f, 0.14f, 0.57f, 0.04f), p.Trim, new Vector3(s * 0.74f, 1.12f, 0f));
                Part(yaw, Box(0.2f, 0.3f, 0.44f, 0.07f), p.Trim, new Vector3(s * 0.75f, 0.43f, 0.6f));
            }
            // Search radar: bracket, mast, spinning antenna panel tilted back.
            Part(yaw, Box(0.32f, 0.16f, 0.5f, 0.05f), p.Frame, new Vector3(0f, 0.26f, -0.78f));
            Part(yaw, Cyl(0.075f, 1.5f), p.Frame, new Vector3(0f, 0.95f, -0.95f));
            Part(yaw, Cyl(0.13f, 0.1f), p.Trim, new Vector3(0f, 1.62f, -0.95f));
            var radar = Group(yaw, "Radar", new Vector3(0f, 1.68f, -0.95f));
            Part(radar, Cyl(0.1f, 0.14f), p.Frame, new Vector3(0f, 0.07f, 0f));
            var dish = Group(radar, "Antenna", new Vector3(0f, 0.28f, 0f));
            dish.localRotation = Quaternion.Euler(-15f, 0f, 0f);
            Part(dish, Box(1.0f, 0.4f, 0.08f, 0.03f), p.Panel, Vector3.zero);
            Part(dish, Box(1.04f, 0.06f, 0.12f, 0.02f), p.Trim, new Vector3(0f, 0.22f, 0f));
            Part(dish, Box(1.04f, 0.06f, 0.12f, 0.02f), p.Trim, new Vector3(0f, -0.22f, 0f));
            Part(dish, Box(0.8f, 0.05f, 0.03f, 0.01f), p.Glow, new Vector3(0f, 0.05f, 0.05f));
            Part(dish, Box(0.8f, 0.05f, 0.03f, 0.01f), p.Glow, new Vector3(0f, -0.07f, 0.05f));
            Part(dish, Box(0.14f, 0.3f, 0.14f, 0.04f), p.Frame, new Vector3(0f, -0.12f, -0.08f));
            rig.Radar = radar;

            // Container with six tubes.
            Part(pitch, Box(1.2f, 0.74f, 1.95f, 0.08f), p.Panel, new Vector3(0f, 0f, 0.5f));
            Part(pitch, Box(1.24f, 0.78f, 0.12f, 0.04f), p.Trim, new Vector3(0f, 0f, 0.02f));
            Part(pitch, Box(1.24f, 0.78f, 0.12f, 0.04f), p.Trim, new Vector3(0f, 0f, 1.12f));
            Part(pitch, Box(1.0f, 0.52f, 0.06f, 0.02f), p.Frame, new Vector3(0f, 0f, -0.48f));
            Part(pitch, Box(1.16f, 0.7f, 0.05f, 0.02f), p.Frame, new Vector3(0f, 0f, 1.47f));
            for (int s = -1; s <= 1; s += 2)
            {
                Part(pitch, Cyl(0.17f, 0.14f), p.Frame, new Vector3(s * 0.66f, 0f, 0f), AlongX);
                Part(pitch, Cyl(0.08f, 0.15f), p.Glow, new Vector3(s * 0.66f, 0f, 0f), AlongX);
            }
            // Fire-control dish on the roof, looking along the tubes.
            Part(pitch, Box(0.34f, 0.16f, 0.32f, 0.05f), p.Frame, new Vector3(0f, 0.45f, 0.2f));
            Part(pitch, MeshFactory.Frustum(0.07f, 0.22f, 0.12f), p.Panel, new Vector3(0f, 0.5f, 0.42f), AlongZ);
            Part(pitch, MeshFactory.Sphere(0.08f), p.Glow, new Vector3(0f, 0.5f, 0.5f));

            rig.Tubes = new Transform[6];
            rig.Loaded = new GameObject[6];
            for (int i = 0; i < 6; i++)
            {
                var at = new Vector3((i % 3 - 1) * 0.36f, i < 3 ? 0.18f : -0.18f, 1.5f);
                Part(pitch, Cyl(0.15f, 0.06f), p.Frame, at - Vector3.forward * 0.02f, AlongZ);
                var nose = Group(pitch, "Missile" + i, at);
                Part(nose, Cyl(0.1f, 0.05f), p.Panel, new Vector3(0f, 0f, -0.01f), AlongZ);
                Part(nose, MeshFactory.Frustum(0.1f, 0.02f, 0.24f), p.Trim, new Vector3(0f, 0f, 0.12f), AlongZ);
                rig.Loaded[i] = nose.gameObject;
                rig.Tubes[i] = Group(pitch, "Tube" + i, at);
            }
            rig.Muzzle = Group(pitch, "Muzzle", new Vector3(0f, 0f, 1.5f));
        }

        // A guided missile in flight: white body, orange nose, four fins; origin at its middle, forward = flight.
        public static GameObject Missile(Transform parent, CitadelPalette p)
        {
            var t = new GameObject("Missile").transform;
            t.SetParent(parent, false);
            Part(t, Cyl(0.09f, 0.9f), p.Panel, Vector3.zero, AlongZ);
            Part(t, MeshFactory.Frustum(0.09f, 0.015f, 0.26f), p.Trim, new Vector3(0f, 0f, 0.58f), AlongZ);
            Part(t, Cyl(0.095f, 0.06f), p.Trim, new Vector3(0f, 0f, -0.2f), AlongZ);
            for (int i = 0; i < 4; i++)
                Part(t, Box(0.02f, 0.3f, 0.22f, 0.008f), p.Frame, Quaternion.Euler(0f, 0f, 45f + i * 90f) * new Vector3(0f, 0.15f, 0f) + new Vector3(0f, 0f, -0.36f),
                    Quaternion.Euler(0f, 0f, 45f + i * 90f));
            return t.gameObject;
        }

        // A balcony belt round an upper keep storey; origin at the storey's bottom.
        public static void KeepRing(Transform storey, CitadelPalette p)
        {
            Part(storey, Box(4.6f, 0.28f, 4.6f, 0.1f), p.Trim, new Vector3(0f, 2.9f, 0f));
            FourSides(storey, Box(2.4f, 0.12f, 0.1f, 0.04f), p.Glow, new Vector3(0f, 2.9f, 2.32f));
            FourCorners(storey, Box(0.3f, 0.5f, 0.3f, 0.08f), p.Frame, 2.15f, 3.2f);
        }

        // Heavy plinth and corner buttresses under a tower; `block` is the squeezed first storey, so the base
        // undoes its scale to keep true proportions.
        public static void TowerBase(Transform block, CitadelPalette p)
        {
            var t = Group(block, "Base", Vector3.zero);
            t.localScale = new Vector3(1f / TowerScale, 1f, 1f / TowerScale);
            Part(t, Box(3.3f, 0.5f, 3.3f, 0.14f), p.Frame, new Vector3(0f, 0.25f, 0f));
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Part(t, Box(0.6f, 1.5f, 0.6f, 0.16f), p.Frame, new Vector3(sx * 1.32f, 0.75f, sz * 1.32f));
                Part(t, Box(0.46f, 0.7f, 0.46f, 0.14f), p.Trim, new Vector3(sx * 1.3f, 1.7f, sz * 1.3f));
            }
        }

        // A tower storey and roof: the 4 m block art squeezed onto the 3 m tower footprint.
        public const float TowerScale = Fortress.TowerSize / 4f;

        public static GameObject TowerBlock(Transform parent, CitadelPalette p)
        {
            var block = Block(parent, p);
            block.transform.localScale = new Vector3(TowerScale, 1f, TowerScale);
            return block;
        }

        public static GameObject TowerPlatform(Transform parent, CitadelPalette p)
        {
            var platform = Platform(parent, p);
            platform.transform.localScale = new Vector3(TowerScale, 1f, TowerScale);
            return platform;
        }

        // One metre of wall; origin at the ground in the middle of its cell. The root only carries a "Body"
        // group: what the metre looks like depends on what stands around it, so FortressView fills the body in
        // from spans, a joint or a pillar.
        public static GameObject WallPost(Transform parent, CitadelPalette p)
        {
            var t = new GameObject("Wall").transform;
            t.SetParent(parent, false);
            Group(t, "Body", Vector3.zero);
            return t.gameObject;
        }

        // Half a wall slab, from the middle of the cell to its edge towards a neighbour `length` metres away.
        // The two halves of a metre and the halves of its neighbours meet flush, so a run of wall reads as one
        // long slab. `style` varies the face (0 plain, 1 light slit, 2 dark plate, 3 orange band); `merlon`
        // adds a tooth on top.
        public static void WallSpan(Transform body, CitadelPalette p, Vector3 direction, float length, int style, bool merlon)
        {
            var rot = Quaternion.LookRotation(direction);
            float half = length * 0.5f + 0.01f;
            Vector3 mid = direction * (half * 0.5f);
            Part(body, Box(0.6f, 2.1f, half, 0.03f), p.Panel, mid + Vector3.up * 1.3f, rot);
            Part(body, Box(0.76f, 0.3f, half, 0.05f), p.Frame, mid + Vector3.up * 0.15f, rot);
            Part(body, Box(0.8f, 0.16f, half, 0.05f), p.Frame, mid + Vector3.up * 2.43f, rot);
            switch (style)
            {
                case 1: Part(body, Box(0.66f, 0.55f, 0.1f, 0.03f), p.Glow, mid + Vector3.up * 1.5f, rot); break;
                case 2: Part(body, Box(0.68f, 1.2f, half * 0.72f, 0.04f), p.Frame, mid + Vector3.up * 1.25f, rot); break;
                case 3: Part(body, Box(0.66f, 0.22f, half, 0.04f), p.Trim, mid + Vector3.up * 1.95f, rot); break;
            }
            if (merlon)
                Part(body, Box(0.5f, 0.34f, half * 0.62f, 0.06f), p.Trim, mid + Vector3.up * 2.66f, rot);
        }

        // Round filler in the middle of a metre whose two spans meet at an angle.
        public static void WallJoint(Transform body, CitadelPalette p)
        {
            Part(body, Cyl(0.3f, 2.1f), p.Panel, new Vector3(0f, 1.3f, 0f));
            Part(body, Cyl(0.38f, 0.3f), p.Frame, new Vector3(0f, 0.15f, 0f));
            Part(body, Cyl(0.4f, 0.16f), p.Frame, new Vector3(0f, 2.43f, 0f));
        }

        // A pillar. Big: wall ends, sharp corners and junctions, with a lantern. Small: an orange pilaster with a
        // lamp that breaks up a long straight run.
        public static void WallPillar(Transform body, CitadelPalette p, bool big)
        {
            if (big)
            {
                Part(body, Box(1.04f, 0.34f, 1.04f, 0.1f), p.Frame, new Vector3(0f, 0.17f, 0f));
                Part(body, Box(0.9f, 2.5f, 0.9f, 0.14f), p.Panel, new Vector3(0f, 1.45f, 0f));
                Part(body, Box(0.94f, 0.3f, 0.94f, 0.1f), p.Trim, new Vector3(0f, 2.0f, 0f));
                Part(body, Box(1.14f, 0.4f, 1.14f, 0.12f), p.Frame, new Vector3(0f, 2.85f, 0f));
                Part(body, MeshFactory.Sphere(0.4f), p.Glow, new Vector3(0f, 3.25f, 0f));
            }
            else
            {
                Part(body, Box(0.86f, 2.6f, 0.86f, 0.12f), p.Trim, new Vector3(0f, 1.4f, 0f));
                Part(body, Box(0.98f, 0.2f, 0.98f, 0.08f), p.Frame, new Vector3(0f, 2.76f, 0f));
                Part(body, MeshFactory.Sphere(0.24f), p.Glow, new Vector3(0f, 3.0f, 0f));
            }
        }

        // Keep modules: one-storey buildings that grow from the keep. Origin at the ground in the middle of the
        // footprint; the workshop is modelled 4 m wide (x) by 6 m long (z) and turned by the view when rotated.
        public static GameObject ModuleBuilding(Transform parent, StructureKind kind, CitadelPalette p)
        {
            var t = new GameObject(kind.ToString()).transform;
            t.SetParent(parent, false);
            if (kind == StructureKind.RepairBay)
            {
                Part(t, Box(3.8f, 0.3f, 3.8f, 0.1f), p.Frame, new Vector3(0f, 0.15f, 0f));
                Part(t, Box(3.5f, 2.1f, 3.5f, 0.3f), p.Panel, new Vector3(0f, 1.35f, 0f));
                Part(t, Box(3.7f, 0.24f, 3.7f, 0.1f), p.Trim, new Vector3(0f, 2.5f, 0f));
                FourCorners(t, Box(0.5f, 2.0f, 0.5f, 0.14f), p.Trim, 1.55f, 1.3f);
                FourSides(t, Box(1.4f, 1.2f, 0.14f, 0.05f), p.Frame, new Vector3(0f, 1.1f, 1.78f));
                FourSides(t, Box(1.0f, 0.14f, 0.1f, 0.04f), p.Teal, new Vector3(0f, 1.9f, 1.8f));
                Part(t, Cyl(1.3f, 0.12f), p.Frame, new Vector3(0f, 2.68f, 0f));
                Part(t, MeshFactory.Torus(1.05f, 0.07f), p.Teal, new Vector3(0f, 2.76f, 0f));
                Part(t, Cyl(0.06f, 1.3f), p.Frame, new Vector3(1.4f, 3.25f, 1.4f));
                Part(t, MeshFactory.Sphere(0.26f), p.Teal, new Vector3(1.4f, 3.95f, 1.4f));
                return t.gameObject;
            }
            Part(t, Box(3.8f, 0.3f, 5.8f, 0.1f), p.Frame, new Vector3(0f, 0.15f, 0f));
            Part(t, Box(3.5f, 2.3f, 5.5f, 0.3f), p.Panel, new Vector3(0f, 1.45f, 0f));
            Part(t, Box(3.7f, 0.24f, 5.7f, 0.1f), p.Trim, new Vector3(0f, 2.7f, 0f));
            for (int i = -1; i <= 1; i++)
                Part(t, Box(3.66f, 2.2f, 0.3f, 0.1f), p.Trim, new Vector3(0f, 1.4f, i * 1.9f));
            for (int s = -1; s <= 1; s += 2)
            {
                Part(t, Box(2.0f, 1.8f, 0.16f, 0.06f), p.Frame, new Vector3(0f, 1.2f, s * 2.8f));
                Part(t, Box(1.6f, 0.14f, 0.1f, 0.04f), p.Glow, new Vector3(0f, 2.25f, s * 2.82f));
                Part(t, Cyl(0.28f, 1.0f), p.Frame, new Vector3(s * 1.0f, 3.3f, -1.8f));
                Part(t, Cyl(0.33f, 0.14f), p.Trim, new Vector3(s * 1.0f, 3.85f, -1.8f));
                Part(t, Box(0.2f, 0.9f, 0.2f, 0.06f), p.Frame, new Vector3(s * 1.5f, 3.25f, 1.0f));
            }
            Part(t, Box(3.3f, 0.2f, 0.24f, 0.06f), p.Trim, new Vector3(0f, 3.72f, 1.0f));
            Part(t, Box(0.5f, 0.3f, 0.4f, 0.08f), p.Glow, new Vector3(0.4f, 3.5f, 1.0f));
            return t.gameObject;
        }

        // A small quadcopter: teal light for repair drones, blue for build drones.
        public static GameObject Drone(Transform parent, CitadelPalette p, bool builder)
        {
            var t = new GameObject(builder ? "BuildDrone" : "RepairDrone").transform;
            t.SetParent(parent, false);
            Part(t, MeshFactory.Sphere(0.5f), p.Frame, Vector3.zero);
            Part(t, Box(1.2f, 0.06f, 0.12f, 0.03f), p.Trim, Vector3.zero, Quaternion.Euler(0f, 45f, 0f));
            Part(t, Box(1.2f, 0.06f, 0.12f, 0.03f), p.Trim, Vector3.zero, Quaternion.Euler(0f, -45f, 0f));
            FourCorners(t, Cyl(0.22f, 0.04f), p.Panel, 0.42f, 0.06f);
            Part(t, MeshFactory.Sphere(0.22f), builder ? p.Glow : p.Teal, new Vector3(0f, -0.26f, 0f));
            return t.gameObject;
        }

        // Ground floor of the core; origin at the ground.
        public static GameObject CoreBase(Transform parent, CitadelPalette p)
        {
            var t = new GameObject("CoreBase").transform;
            t.SetParent(parent, false);
            Part(t, Box(3.8f, 2.7f, 3.8f, 0.32f), p.Panel, new Vector3(0f, 1.5f, 0f));
            Part(t, Box(3.95f, 0.4f, 3.95f, 0.12f), p.Frame, new Vector3(0f, 0.2f, 0f));
            Part(t, Box(3.95f, 0.28f, 3.95f, 0.1f), p.Trim, new Vector3(0f, 2.86f, 0f));
            FourCorners(t, Box(0.6f, 2.5f, 0.6f, 0.15f), p.Trim, 1.65f, 1.45f);
            FourSides(t, Box(2.1f, 2.1f, 0.16f, 0.08f), p.Frame, new Vector3(0f, 1.25f, 1.9f));
            FourSides(t, Box(1.6f, 1.7f, 0.1f, 0.05f), p.Glow, new Vector3(0f, 1.2f, 1.96f));
            return t.gameObject;
        }

        // One storey of the core above the base; origin at its bottom.
        public static GameObject CoreSegment(Transform parent, CitadelPalette p)
        {
            var t = new GameObject("CoreSegment").transform;
            t.SetParent(parent, false);
            FourCorners(t, Box(0.75f, 2.9f, 0.75f, 0.2f), p.Panel, 1.45f, 1.5f);
            Part(t, Box(3.6f, 0.35f, 3.6f, 0.12f), p.Frame, new Vector3(0f, 0.18f, 0f));
            Part(t, Box(3.6f, 0.3f, 3.6f, 0.1f), p.Trim, new Vector3(0f, 2.85f, 0f));
            Part(t, Cyl(0.55f, 2.6f), p.Frame, new Vector3(0f, 1.5f, 0f));
            FourCorners(t, Cyl(0.26f, 2.4f), p.Glow, 0.72f, 1.5f);
            FourSides(t, Box(2.0f, 0.22f, 0.22f, 0.08f), p.Trim, new Vector3(0f, 1.5f, 1.62f));
            return t.gameObject;
        }

        // Top of the core; origin at the top of the highest storey.
        public static GameObject Spire(Transform parent, CitadelPalette p)
        {
            var t = new GameObject("Spire").transform;
            t.SetParent(parent, false);
            Part(t, Box(4.7f, 0.3f, 4.7f, 0.12f), p.Frame, new Vector3(0f, 0.05f, 0f));
            Part(t, MeshFactory.Torus(2.05f, 0.07f), p.Glow, new Vector3(0f, 0.24f, 0f));
            FourCorners(t, Box(0.5f, 0.8f, 0.5f, 0.14f), p.Trim, 2.05f, 0.6f);
            FourCorners(t, MeshFactory.Sphere(0.3f), p.Glow, 2.05f, 1.15f);
            FourSides(t, Box(1.6f, 0.3f, 0.14f, 0.05f), p.Trim, new Vector3(0f, 0.35f, 2.28f));
            var radar = Group(t, "Spin", new Vector3(1.25f, 0.2f, -1.25f));
            Part(radar, Cyl(0.07f, 1.5f), p.Frame, new Vector3(0f, 0.75f, 0f));
            Part(radar, MeshFactory.Frustum(0.2f, 0.85f, 0.26f), p.Panel, new Vector3(0f, 1.6f, 0.12f), Quaternion.Euler(62f, 0f, 0f));
            Part(radar, MeshFactory.Sphere(0.2f), p.Trim, new Vector3(0f, 1.62f, 0.3f));
            Part(t, MeshFactory.Frustum(1.7f, 1.2f, 0.9f), p.Panel, new Vector3(0f, 0.45f, 0f));
            Part(t, Cyl(1.25f, 0.25f), p.Trim, new Vector3(0f, 1.0f, 0f));
            Part(t, MeshFactory.Frustum(1.0f, 0.55f, 1.1f), p.Panel, new Vector3(0f, 1.65f, 0f));
            Part(t, MeshFactory.Frustum(0.14f, 0.1f, 3.0f), p.Glow, new Vector3(0f, 3.6f, 0f));
            Part(t, MeshFactory.Sphere(0.55f), p.Glow, new Vector3(0f, 5.2f, 0f));
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI * 2f / 3f + 0.4f;
                var at = new Vector3(Mathf.Cos(a) * 0.75f, 0f, Mathf.Sin(a) * 0.75f);
                Part(t, MeshFactory.Frustum(0.06f, 0.04f, 2.6f), p.Frame, at + Vector3.up * 2.9f);
                Part(t, MeshFactory.Sphere(0.18f), p.Glow, at + Vector3.up * 4.25f);
            }
            return t.gameObject;
        }
    }
}
