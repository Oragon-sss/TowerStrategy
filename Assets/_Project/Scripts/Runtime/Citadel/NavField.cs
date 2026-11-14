using UnityEngine;

namespace TowerStrategy.Citadel
{
    // One path field for the whole horde. Every cell knows how "far" it is from the keep and which way is
    // downhill. The keep is the only goal. Everything else that is built (walls, towers, modules) is ground that
    // takes as long to cross as it takes to gnaw through it, so the horde walks around a structure when the
    // detour is shorter and otherwise breaks through where it is cheapest: the thinnest, weakest, most damaged
    // spot. A wall (little health) gives way long before a tower does.
    // Distances are solved with fast marching, so they are close to straight-line distances and bugs do not
    // walk in the 8-direction staircase a plain grid search would give.
    public sealed class NavField
    {
        const int N = Fortress.Size;
        public const float CostPerHealth = 0.35f;   // metres of detour one point of a structure's health is worth
        public const float ClimbCost = 6f;          // a climber crosses a metre of wall as if it were this long

        public readonly float[,] Dist = new float[N, N];
        readonly Vector2[,] flow = new Vector2[N, N];
        readonly float[,] cost = new float[N, N];
        readonly byte[,] state = new byte[N, N];   // 0 far, 1 accepted, 2 goal
        float[] heapKey = new float[N * N * 2];
        int[] heapCell = new int[N * N * 2];
        int heapCount;

        // climbers: walls are ground that takes a little longer to cross (they go over), not something to gnaw.
        public void Rebuild(Fortress f, bool climbers = false)
        {
            heapCount = 0;
            for (int x = 0; x < N; x++)
            for (int z = 0; z < N; z++)
            {
                var s = f.Occupant[x, z];
                Dist[x, z] = float.PositiveInfinity;
                state[x, z] = 0;
                cost[x, z] = 1f;
                if (s == null || !s.Built)   // a hologram is not in anybody's way
                    continue;
                if (s.Kind != StructureKind.Keep)
                {
                    cost[x, z] = climbers && s.Kind == StructureKind.Wall ? ClimbCost : 1f + s.Health * CostPerHealth;
                    continue;
                }
                Dist[x, z] = 0f;
                state[x, z] = 2;
                Push(0f, x * N + z);
            }

            while (heapCount > 0)
            {
                Pop(out float key, out int cell);
                int x = cell / N, z = cell % N;
                if (state[x, z] == 1 || key > Dist[x, z])
                    continue;
                if (state[x, z] == 0)
                    state[x, z] = 1;
                Relax(x - 1, z);
                Relax(x + 1, z);
                Relax(x, z - 1);
                Relax(x, z + 1);
            }

            for (int x = 0; x < N; x++)
            for (int z = 0; z < N; z++)
                flow[x, z] = Downhill(x, z);
        }

        void Relax(int x, int z)
        {
            if (!Fortress.InGrid(x, z) || state[x, z] != 0)
                return;
            float a = Mathf.Min(Accepted(x - 1, z), Accepted(x + 1, z));
            float b = Mathf.Min(Accepted(x, z - 1), Accepted(x, z + 1));
            if (a > b)
                (a, b) = (b, a);
            float c = cost[x, z];
            float d = float.IsInfinity(b) || b - a >= c ? a + c : (a + b + Mathf.Sqrt(2f * c * c - (b - a) * (b - a))) * 0.5f;
            if (d < Dist[x, z])
            {
                Dist[x, z] = d;
                Push(d, x * N + z);
            }
        }

        float Accepted(int x, int z) => Fortress.InGrid(x, z) && state[x, z] != 0 ? Dist[x, z] : float.PositiveInfinity;

        // Upwind slope: towards the lower neighbour on each axis, weighted by how much lower it is.
        Vector2 Downhill(int x, int z)
        {
            float d = Dist[x, z];
            if (float.IsInfinity(d))
                return Vector2.zero;
            float l = x > 0 ? Dist[x - 1, z] : d, r = x < N - 1 ? Dist[x + 1, z] : d;
            float b = z > 0 ? Dist[x, z - 1] : d, t = z < N - 1 ? Dist[x, z + 1] : d;
            var g = new Vector2(
                Mathf.Min(l, r) < d ? (l < r ? -(d - l) : d - r) : 0f,
                Mathf.Min(b, t) < d ? (b < t ? -(d - b) : d - t) : 0f);
            return g.sqrMagnitude > 1e-8f ? g.normalized : Vector2.zero;
        }

        public static bool Inside(Vector3 p) => Mathf.Abs(p.x) < Fortress.Half - 1 && Mathf.Abs(p.z) < Fortress.Half - 1;

        public float DistanceAt(Vector3 p)
        {
            if (!Inside(p))
                return new Vector2(p.x, p.z).magnitude;
            return Dist[Fortress.ToCell(p.x), Fortress.ToCell(p.z)];
        }

        // Walking direction at a point: the flow of the four nearest cells blended together.
        public Vector3 Direction(Vector3 p)
        {
            Vector3 home = -new Vector3(p.x, 0f, p.z);
            if (!Inside(p))
                return home.normalized;
            float fx = p.x + Fortress.Half - 0.5f, fz = p.z + Fortress.Half - 0.5f;
            int x0 = Mathf.FloorToInt(fx), z0 = Mathf.FloorToInt(fz);
            float tx = fx - x0, tz = fz - z0;
            Vector2 v = Flow(x0, z0) * ((1f - tx) * (1f - tz)) + Flow(x0 + 1, z0) * (tx * (1f - tz))
                        + Flow(x0, z0 + 1) * ((1f - tx) * tz) + Flow(x0 + 1, z0 + 1) * (tx * tz);
            if (v.sqrMagnitude < 1e-4f)
                v = flow[Fortress.ToCell(p.x), Fortress.ToCell(p.z)];
            return v.sqrMagnitude < 1e-4f ? home.normalized : new Vector3(v.x, 0f, v.y).normalized;
        }

        Vector2 Flow(int x, int z) => Fortress.InGrid(x, z) ? flow[x, z] : Vector2.zero;

        void Push(float key, int cell)
        {
            if (heapCount == heapKey.Length)
            {
                System.Array.Resize(ref heapKey, heapCount * 2);
                System.Array.Resize(ref heapCell, heapCount * 2);
            }
            int i = heapCount++;
            while (i > 0)
            {
                int parent = (i - 1) / 2;
                if (heapKey[parent] <= key)
                    break;
                heapKey[i] = heapKey[parent];
                heapCell[i] = heapCell[parent];
                i = parent;
            }
            heapKey[i] = key;
            heapCell[i] = cell;
        }

        void Pop(out float key, out int cell)
        {
            key = heapKey[0];
            cell = heapCell[0];
            heapCount--;
            float lastKey = heapKey[heapCount];
            int lastCell = heapCell[heapCount];
            int i = 0;
            while (true)
            {
                int child = i * 2 + 1;
                if (child >= heapCount)
                    break;
                if (child + 1 < heapCount && heapKey[child + 1] < heapKey[child])
                    child++;
                if (heapKey[child] >= lastKey)
                    break;
                heapKey[i] = heapKey[child];
                heapCell[i] = heapCell[child];
                i = child;
            }
            heapKey[i] = lastKey;
            heapCell[i] = lastCell;
        }
    }
}
