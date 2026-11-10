using System.Collections.Generic;
using TowerStrategy.Citadel;
using UnityEngine;

namespace TowerStrategy.Combat
{
    // The finished citadel as solid boxes: column bodies up to their roof deck, the core with the base of its
    // spire, and the guns standing on the roofs. Shots stop when they run into them, and a gun only picks targets
    // it has a clear line to. Parts still under construction (holograms) do not block.
    public sealed class CitadelCover
    {
        struct Box
        {
            public Vector3 Min, Max;
            public int Cell;
            public bool Module;
        }

        public const float ColumnHalf = 1.95f;
        const float CoreHalf = 1.9f, SpireBaseHalf = 1.5f, SpireTopHalf = 0.8f, ModuleHalf = 0.75f;
        readonly List<Box> boxes = new();

        public static int Cell(int r, int c) => r * CitadelModel.Size + c;

        public void Clear() => boxes.Clear();

        public void Rebuild(CitadelModel model)
        {
            boxes.Clear();
            for (int r = 0; r < CitadelModel.Size; r++)
            for (int c = 0; c < CitadelModel.Size; c++)
            {
                Vector3 centre = CitadelModel.CellCenter(r, c);
                int cell = Cell(r, c);
                if (CitadelModel.IsCore(r, c))
                {
                    float top = model.CoreLevel * CitadelModel.LevelHeight;
                    Add(centre, CoreHalf, 0f, top, cell, false);
                    Add(centre, SpireBaseHalf, top, top + 1.1f, cell, false);
                    Add(centre, SpireTopHalf, top + 1.1f, top + 2.2f, cell, false);
                    continue;
                }
                int h = model.Height[r, c];
                if (h == 0)
                    continue;
                float deck = h * CitadelModel.LevelHeight + CitadelParts.PlatformHeight;
                Add(centre, ColumnHalf, 0f, deck, cell, false);
                var module = model.Module[r, c];
                if (module != ModuleType.None)
                {
                    float height = module == ModuleType.Repair ? 2.7f : CitadelParts.PivotHeight(module) + 0.45f;
                    Add(centre, ModuleHalf, deck, deck + height, cell, true);
                }
            }
        }

        void Add(Vector3 centre, float half, float bottom, float top, int cell, bool module) => boxes.Add(new Box
        {
            Min = new Vector3(centre.x - half, bottom, centre.z - half),
            Max = new Vector3(centre.x + half, top, centre.z + half),
            Cell = cell, Module = module,
        });

        // Distance along the ray (unit direction) to the first box it enters within `length`.
        // The gun standing on `ownCell` does not block its own shots.
        public bool Raycast(Vector3 from, Vector3 dir, float length, int ownCell, out float distance)
        {
            distance = length;
            bool hit = false;
            foreach (var b in boxes)
            {
                if (b.Module && b.Cell == ownCell)
                    continue;
                if (Slab(from, dir, b.Min, b.Max, out float t) && t < distance)
                {
                    distance = t;
                    hit = true;
                }
            }
            return hit;
        }

        public bool Blocked(Vector3 from, Vector3 to, int ownCell)
        {
            Vector3 d = to - from;
            float length = d.magnitude;
            return length > 1e-4f && Raycast(from, d / length, length, ownCell, out _);
        }

        // Ray against an axis-aligned box; a ray starting inside counts as hitting at 0.
        static bool Slab(Vector3 o, Vector3 d, Vector3 min, Vector3 max, out float enter)
        {
            float t0 = 0f, t1 = float.MaxValue;
            enter = 0f;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(d[i]) < 1e-8f)
                {
                    if (o[i] < min[i] || o[i] > max[i])
                        return false;
                    continue;
                }
                float inv = 1f / d[i];
                float a = (min[i] - o[i]) * inv, b = (max[i] - o[i]) * inv;
                if (a > b)
                    (a, b) = (b, a);
                t0 = Mathf.Max(t0, a);
                t1 = Mathf.Min(t1, b);
                if (t0 > t1)
                    return false;
            }
            enter = t0;
            return true;
        }
    }
}
