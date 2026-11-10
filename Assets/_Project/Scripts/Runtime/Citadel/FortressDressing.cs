using UnityEngine;

namespace TowerStrategy.Citadel
{
    // Everything that makes the fortress read as one place rather than separate buildings, rebuilt whenever the
    // layout changes: the paved territory with beacons on its edge, glowing energy pipes from the keep to every
    // finished tower, and the junctions where modules grow into the keep and into each other.
    public sealed class FortressDressing
    {
        const float PipeY = 0.2f;
        readonly Transform root;
        readonly CitadelPalette palette;
        int version = -1;

        public float PavedRadius { get; private set; }
        public int Pipes { get; private set; }
        public int Junctions { get; private set; }

        public FortressDressing(Transform root, CitadelPalette palette)
        {
            this.root = root;
            this.palette = palette;
        }

        public void Refresh(Fortress f)
        {
            if (version == f.Version)
                return;
            version = f.Version;
            for (int i = root.childCount - 1; i >= 0; i--)
                Util.Destroy(root.GetChild(i).gameObject);
            Pipes = Junctions = 0;
            Paving(f.TerritoryRadius);
            foreach (var s in f.Structures)
            {
                if (!s.Built)
                    continue;
                if (s.Kind == StructureKind.Tower)
                    Pipe(s.Center);
                else if (s.IsModule)
                    Join(f, s);
            }
        }

        void Paving(float radius)
        {
            PavedRadius = radius;
            var p = palette;
            CitadelParts.Part(root, MeshFactory.Frustum(radius, radius, 0.12f, 72), p.Paving, new Vector3(0f, 0.06f, 0f), null, "Paving");
            CitadelParts.Part(root, MeshFactory.Torus(radius, 0.16f, 72, 8), p.Frame, new Vector3(0f, 0.1f, 0f), null, "Curb");
            for (float r = 6f; r < radius - 1f; r += 6f)
                CitadelParts.Part(root, MeshFactory.Torus(r, 0.05f, 64, 6), p.Frame, new Vector3(0f, 0.115f, 0f), null, "Seam");
            int beacons = Mathf.Max(8, Mathf.RoundToInt(radius * 0.6f));
            for (int i = 0; i < beacons; i++)
            {
                float a = i / (float)beacons * Mathf.PI * 2f;
                var at = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius;
                CitadelParts.Part(root, MeshFactory.Frustum(0.22f, 0.14f, 0.9f), p.Frame, at + Vector3.up * 0.45f, null, "Beacon");
                CitadelParts.Part(root, MeshFactory.Sphere(0.3f), i % 2 == 0 ? p.Glow : p.Trim, at + Vector3.up * 1.0f);
            }
        }

        // An L-shaped conduit on the ground: out from the keep along x, then along z to the tower.
        void Pipe(Vector3 tower)
        {
            Pipes++;
            var corner = new Vector3(tower.x, 0f, 0f);
            Segment(Vector3.zero, corner);
            Segment(corner, new Vector3(tower.x, 0f, tower.z));
            CitadelParts.Part(root, MeshFactory.Frustum(0.34f, 0.28f, 0.3f), palette.Frame, corner + Vector3.up * (PipeY + 0.02f), null, "PipeJoint");
        }

        void Segment(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float length = d.magnitude;
            if (length < 0.5f)
                return;
            var rot = Quaternion.LookRotation(d);
            Vector3 mid = (a + b) * 0.5f;
            CitadelParts.Part(root, MeshFactory.RoundedBox(new Vector3(0.36f, 0.16f, length + 0.3f), 0.06f), palette.Frame, mid + Vector3.up * PipeY, rot, "Pipe");
            CitadelParts.Part(root, MeshFactory.RoundedBox(new Vector3(0.14f, 0.1f, length), 0.04f), palette.Glow, mid + Vector3.up * (PipeY + 0.08f), rot, "PipeGlow");
        }

        // A collar on every side where this module touches the keep or a module with a larger id (so each
        // shared wall gets exactly one).
        void Join(Fortress f, Structure s)
        {
            JoinSide(f, s, 1, 0);
            JoinSide(f, s, -1, 0);
            JoinSide(f, s, 0, 1);
            JoinSide(f, s, 0, -1);
        }

        void JoinSide(Fortress f, Structure s, int dx, int dz)
        {
            Structure other = null;
            Vector3 sum = Vector3.zero;
            int count = 0;
            for (int x = s.X; x < s.X + s.SizeX; x++)
            for (int z = s.Z; z < s.Z + s.SizeZ; z++)
            {
                bool onSide = dx > 0 ? x == s.X + s.SizeX - 1 : dx < 0 ? x == s.X : dz > 0 ? z == s.Z + s.SizeZ - 1 : z == s.Z;
                if (!onSide)
                    continue;
                var n = f.At(x + dx, z + dz);
                if (n == null || n == s || !n.Built || !(n.Kind == StructureKind.Keep || (n.IsModule && n.Id > s.Id)))
                    continue;
                if (other != null && other != n)
                    continue;
                other = n;
                sum += Fortress.CellCenter(x, z) + new Vector3(dx, 0f, dz) * 0.5f;
                count++;
            }
            if (count < 2)   // a one-metre touch at a corner is not worth a collar
                return;
            Junctions++;
            Vector3 at = sum / count;
            var rot = Quaternion.LookRotation(new Vector3(dx, 0f, dz));
            float width = Mathf.Min(count, 3) - 0.6f;
            CitadelParts.Part(root, MeshFactory.RoundedBox(new Vector3(width, 2.3f, 0.7f), 0.18f), palette.Frame, at + Vector3.up * 1.25f, rot, "Junction");
            CitadelParts.Part(root, MeshFactory.RoundedBox(new Vector3(width + 0.1f, 0.2f, 0.76f), 0.07f), palette.Trim, at + Vector3.up * 2.45f, rot);
            CitadelParts.Part(root, MeshFactory.RoundedBox(new Vector3(width - 0.5f, 0.12f, 0.8f), 0.04f), palette.Glow, at + Vector3.up * 1.7f, rot);
        }
    }
}
