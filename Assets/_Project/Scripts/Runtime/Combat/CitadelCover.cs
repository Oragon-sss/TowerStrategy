using TowerStrategy.Citadel;
using UnityEngine;

namespace TowerStrategy.Combat
{
    // What blocks shots, as a height map on the fortress grid: every cell knows how tall the finished structure
    // standing on it is, and tower tops also know the height of the gun standing there. Shots stop when they
    // run into it, and a gun only picks targets it has a clear line to. Rays are marched in short steps, so
    // the cost does not grow with the number of walls. Building sites (holograms) do not block.
    public sealed class CitadelCover
    {
        const int N = Fortress.Size;
        public const float ColumnHalf = Fortress.TowerSize * 0.5f;   // half-width of a tower roof
        const float Step = 0.4f;

        readonly float[,] top = new float[N, N];
        readonly float[,] gunTop = new float[N, N];
        readonly int[,] gunOwner = new int[N, N];
        int version = -1;
        bool empty = true;

        public void Clear()
        {
            if (empty)
                return;
            System.Array.Clear(top, 0, top.Length);
            System.Array.Clear(gunOwner, 0, gunOwner.Length);
            empty = true;
            version = -1;
        }

        public void Rebuild(Fortress f)
        {
            if (version == f.Version)
                return;
            version = f.Version;
            System.Array.Clear(top, 0, top.Length);
            System.Array.Clear(gunOwner, 0, gunOwner.Length);
            empty = false;
            foreach (var s in f.Structures)
            {
                if (!s.Built)
                    continue;
                float height = s.Kind switch
                {
                    StructureKind.Wall => Fortress.WallHeight,
                    StructureKind.Tower => s.Top + CitadelParts.PlatformHeight,
                    _ => s.Top,
                };
                for (int x = s.X; x < s.X + s.SizeX; x++)
                for (int z = s.Z; z < s.Z + s.SizeZ; z++)
                    top[x, z] = height;
                if (s.Kind == StructureKind.Keep)
                {
                    // the base of the spire over the middle of the keep
                    for (int x = s.X + 1; x < s.X + s.SizeX - 1; x++)
                    for (int z = s.Z + 1; z < s.Z + s.SizeZ - 1; z++)
                        top[x, z] = height + 2.2f;
                }
                else if (s.Kind == StructureKind.Tower && s.GunBuilt)
                {
                    int cx = s.X + s.SizeX / 2, cz = s.Z + s.SizeZ / 2;
                    gunOwner[cx, cz] = s.Id;
                    gunTop[cx, cz] = height + CitadelParts.PivotHeight(s.Gun) + 0.45f;
                }
            }
        }

        // Distance along the ray (unit direction) to the first solid thing within `length`.
        // The gun of structure `ownId` does not block its own shots.
        public bool Raycast(Vector3 from, Vector3 dir, float length, int ownId, out float distance)
        {
            distance = length;
            if (empty)
                return false;
            for (float t = Step * 0.5f; t < length; t += Step)
            {
                float x = from.x + dir.x * t, z = from.z + dir.z * t;
                int cx = Mathf.FloorToInt(x) + Fortress.Half, cz = Mathf.FloorToInt(z) + Fortress.Half;
                if ((uint)cx >= N || (uint)cz >= N)
                    continue;
                float y = from.y + dir.y * t;
                if (y < top[cx, cz] || (gunOwner[cx, cz] != 0 && gunOwner[cx, cz] != ownId && y < gunTop[cx, cz]))
                {
                    distance = Mathf.Max(t - Step * 0.5f, 0f);
                    return true;
                }
            }
            return false;
        }

        public bool Blocked(Vector3 from, Vector3 to, int ownId)
        {
            Vector3 d = to - from;
            float length = d.magnitude;
            return length > 1e-4f && Raycast(from, d / length, length, ownId, out _);
        }
    }
}
