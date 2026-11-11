using System.Collections.Generic;
using UnityEngine;

namespace TowerStrategy.Citadel
{
    // Scene objects of the fortress, one visual per structure. Also holds pieces still under construction.
    public sealed class FortressView
    {
        sealed class Visual
        {
            public GameObject Root;
            public readonly List<GameObject> Levels = new();
            public GameObject Roof;      // tower platform or keep spire
            public ModuleRig Gun;
            public float Top;
        }

        static readonly Vector2Int[] Around =
        {
            new(1, 0), new(-1, 0), new(0, 1), new(0, -1), new(1, 1), new(1, -1), new(-1, 1), new(-1, -1),
        };

        readonly Transform root;
        readonly CitadelPalette palette;
        readonly Fortress fortress;
        readonly Dictionary<Structure, Visual> visuals = new();
        readonly List<Transform> spinners = new();

        public FortressView(Transform root, CitadelPalette palette, Fortress fortress)
        {
            this.root = root;
            this.palette = palette;
            this.fortress = fortress;
            var keep = fortress.Keep;
            var v = Create(keep);
            for (int i = 0; i < keep.Levels; i++)
                AddLevel(keep);
            v.Roof = CitadelParts.Spire(v.Root.transform, palette);
            spinners.Add(v.Roof.transform.Find("Spin"));
            SetTop(keep, keep.Top);
        }

        // Small things that move on their own: the radar on the keep.
        public void Tick(float dt)
        {
            foreach (var s in spinners)
                if (s != null)
                    s.Rotate(0f, 50f * dt, 0f, Space.Self);
        }

        Visual Create(Structure s)
        {
            var v = new Visual { Root = new GameObject($"{s.Kind}_{s.Id}") };
            v.Root.transform.SetParent(root, false);
            v.Root.transform.position = s.Center;
            visuals[s] = v;
            return v;
        }

        Visual Get(Structure s) => visuals.TryGetValue(s, out var v) ? v : Create(s);

        // Adds one storey (keep or tower) at the current height and returns it so it can be shown as a hologram.
        public GameObject AddLevel(Structure s)
        {
            var v = Get(s);
            int n = v.Levels.Count;
            GameObject part;
            if (s.Kind == StructureKind.Keep)
                part = n == 0 ? CitadelParts.CoreBase(v.Root.transform, palette) : CitadelParts.CoreSegment(v.Root.transform, palette);
            else
                part = CitadelParts.TowerBlock(v.Root.transform, palette);
            part.transform.localPosition = Vector3.up * (n * Fortress.LevelHeight);
            if (s.Kind == StructureKind.Keep && n >= 1)
                CitadelParts.KeepRing(part.transform, palette);
            else if (s.Kind == StructureKind.Tower && n == 0)
                CitadelParts.TowerBase(part.transform, palette);
            v.Levels.Add(part);
            if (s.Kind == StructureKind.Tower && v.Roof == null)
            {
                v.Roof = CitadelParts.TowerPlatform(v.Root.transform, palette);
                SetTop(s, v.Top);
            }
            return part;
        }

        public GameObject Roof(Structure s) => Get(s).Roof;

        // Moves the roof (and the gun on it) to a height; used while a storey is rising underneath.
        public void SetTop(Structure s, float top)
        {
            var v = Get(s);
            v.Top = top;
            if (v.Roof != null)
                v.Roof.transform.localPosition = Vector3.up * top;
            if (v.Gun != null)
                v.Gun.Root.transform.localPosition = Vector3.up * (top + CitadelParts.PlatformHeight);
        }

        public float Top(Structure s) => Get(s).Top;

        public void RemoveTopLevel(Structure s)
        {
            var v = Get(s);
            if (v.Levels.Count == 0)
                return;
            Util.Destroy(v.Levels[^1]);
            v.Levels.RemoveAt(v.Levels.Count - 1);
            SetTop(s, v.Levels.Count * Fortress.LevelHeight);
        }

        public ModuleRig AddGun(Structure s, ModuleType type)
        {
            var v = Get(s);
            v.Gun = CitadelParts.Module(v.Root.transform, type, palette);
            v.Gun.Yaw.localRotation = Outward(s.Center);
            SetTop(s, v.Top);
            return v.Gun;
        }

        public ModuleRig Gun(Structure s) => Get(s).Gun;

        public void RemoveGun(Structure s)
        {
            var v = Get(s);
            if (v.Gun == null)
                return;
            Util.Destroy(v.Gun.Root);
            v.Gun = null;
        }

        // New turrets face away from the keep.
        public static Quaternion Outward(Vector3 position) =>
            Quaternion.Euler(0f, position.sqrMagnitude > 0.01f ? Mathf.Atan2(position.x, position.z) * Mathf.Rad2Deg : 0f, 0f);

        public GameObject AddWall(Structure s)
        {
            var v = Get(s);
            var post = CitadelParts.WallPost(v.Root.transform, palette);
            v.Levels.Add(post);
            v.Top = Fortress.WallHeight;
            return post;
        }

        // Rebuilds what one metre of wall looks like from what stands next to it. Call for a wall and its
        // neighbours whenever something is built or removed beside them.
        //  - spans run towards every neighbour, so a run of wall is one continuous slab;
        //  - a pillar with a lantern stands only where it means something: at an end, a sharp corner or a junction;
        //  - a long straight run gets an orange pilaster every fourth metre, and the plain metres between vary
        //    (light slit, dark plate, orange band, teeth on top).
        public void RefreshWallLinks(Structure s)
        {
            if (s.Kind != StructureKind.Wall || !visuals.TryGetValue(s, out var v) || v.Levels.Count == 0)
                return;
            var post = v.Levels[0];
            bool hologram = post.TryGetComponent(out HologramState state) && state.Active;
            if (hologram)
                Hologram.Restore(post);
            // Detach before destroying: in play mode Destroy waits for the end of the frame, and the hologram
            // re-applied below must not pick the old parts up again.
            var body = post.transform.Find("Body");
            for (int i = body.childCount - 1; i >= 0; i--)
            {
                var old = body.GetChild(i);
                old.SetParent(null, false);
                Util.Destroy(old.gameObject);
            }

            var links = new List<Vector2Int>();
            foreach (var d in Around)
            {
                var n = fortress.At(s.X + d.x, s.Z + d.y);
                if (n == null || n == s)
                    continue;
                // diagonally only wall to wall, and not where a straight neighbour already closes the corner
                if (d.x != 0 && d.y != 0 && (n.Kind != StructureKind.Wall || IsWall(s.X + d.x, s.Z) || IsWall(s.X, s.Z + d.y)))
                    continue;
                links.Add(d);
            }

            // Two spans that continue each other (straight or a gentle 135-degree bend) make plain wall.
            float turn = links.Count == 2 ? Vector2.Dot(((Vector2)links[0]).normalized, ((Vector2)links[1]).normalized) : 1f;
            bool pillar = links.Count != 2 || turn > -0.5f;
            int along = Mod(links.Count > 0 && links[0].x != 0 ? s.X : s.Z, 4);
            bool pilaster = !pillar && turn < -0.99f && along == 0;
            int style = pillar || pilaster ? 0 : (s.X * 7 + s.Z * 13) & 3;
            foreach (var d in links)
                CitadelParts.WallSpan(body, palette, new Vector3(d.x, 0f, d.y).normalized, d.x != 0 && d.y != 0 ? 1.4142f : 1f, style, !pillar && !pilaster && along == 2);
            if (pillar)
                CitadelParts.WallPillar(body, palette, true);
            else if (pilaster)
                CitadelParts.WallPillar(body, palette, false);
            else
                CitadelParts.WallJoint(body, palette);
            if (hologram)
                Hologram.Apply(post, palette.Hologram);
        }

        static int Mod(int a, int m) => ((a % m) + m) % m;

        bool IsWall(int x, int z) => fortress.At(x, z) is { Kind: StructureKind.Wall };

        public void RefreshWallsAround(Structure s)
        {
            for (int x = s.X - 1; x <= s.X + s.SizeX; x++)
            for (int z = s.Z - 1; z <= s.Z + s.SizeZ; z++)
            {
                var n = fortress.At(x, z);
                if (n != null && n.Kind == StructureKind.Wall)
                    RefreshWallLinks(n);
            }
        }

        public GameObject AddModule(Structure s)
        {
            var v = Get(s);
            var part = CitadelParts.ModuleBuilding(v.Root.transform, s.Kind, palette);
            if (s.SizeX > s.SizeZ)
                part.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            v.Levels.Add(part);
            v.Top = s.Top;
            return part;
        }

        public GameObject RootOf(Structure s) => Get(s).Root;

        public void Remove(Structure s)
        {
            if (!visuals.TryGetValue(s, out var v))
                return;
            Util.Destroy(v.Root);
            visuals.Remove(s);
        }

        // World-space box of a structure (mouse picking, health bars).
        public Bounds Bounds(Structure s)
        {
            float top = Mathf.Max(Get(s).Top, 0.3f);
            if (s.Kind == StructureKind.Keep)
                top += 2f;
            else if (s.Kind == StructureKind.Tower)
                top += Get(s).Gun != null ? 3.2f : 0.5f;
            return new Bounds(s.Center + Vector3.up * top * 0.5f, new Vector3(s.SizeX, top, s.SizeZ));
        }
    }

    public static class Util
    {
        public static void Destroy(Object obj)
        {
            if (obj == null)
                return;
            if (Application.isPlaying)
                Object.Destroy(obj);
            else
                Object.DestroyImmediate(obj);
        }
    }
}
