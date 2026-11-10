using System;
using UnityEngine;

namespace TowerStrategy.Citadel
{
    public enum ModuleType { None, Minigun, Autocannon, HeavyCannon, Repair }

    public enum BuildTool { None, Block, Minigun, Autocannon, HeavyCannon, Repair, Demolish }

    // Citadel layout and building rules: a 5x5 grid of columns around the core.
    // The core level is the citadel level: a column in ring r may be at most CoreLevel - r blocks tall.
    public sealed class CitadelModel
    {
        public const int Size = 5;
        public const int Center = 2;
        public const int MaxCoreLevel = 7;
        public const float CellSize = 4f;
        public const float LevelHeight = 3f;

        public int CoreLevel = 2;
        public readonly int[,] Height = new int[Size, Size];
        public readonly ModuleType[,] Module = new ModuleType[Size, Size];

        public static bool Inside(int r, int c) => r >= 0 && r < Size && c >= 0 && c < Size;
        public static int Ring(int r, int c) => Math.Max(Math.Abs(r - Center), Math.Abs(c - Center));
        public static bool IsCore(int r, int c) => r == Center && c == Center;
        public static Vector3 CellCenter(int r, int c) => new((c - Center) * CellSize, 0f, (r - Center) * CellSize);

        public int Cap(int r, int c) => CoreLevel - Ring(r, c);
        public bool IsBuilt(int r, int c) => Inside(r, c) && (IsCore(r, c) || Height[r, c] > 0);
        public float ColumnTop(int r, int c) => (IsCore(r, c) ? CoreLevel : Height[r, c]) * LevelHeight;

        public bool NearBuilt(int r, int c)
        {
            for (int dr = -1; dr <= 1; dr++)
            for (int dc = -1; dc <= 1; dc++)
                if ((dr != 0 || dc != 0) && IsBuilt(r + dr, c + dc))
                    return true;
            return false;
        }

        public static int BlockCost(int level) => 30 + 20 * level;
        public static int CoreCost(int level) => 150 * level;

        public static int ModuleCost(ModuleType type) => type switch
        {
            ModuleType.Minigun => 70,
            ModuleType.Autocannon => 90,
            ModuleType.HeavyCannon => 140,
            ModuleType.Repair => 90,
            _ => 0,
        };

        public static ModuleType ToModule(BuildTool tool) => tool switch
        {
            BuildTool.Minigun => ModuleType.Minigun,
            BuildTool.Autocannon => ModuleType.Autocannon,
            BuildTool.HeavyCannon => ModuleType.HeavyCannon,
            BuildTool.Repair => ModuleType.Repair,
            _ => ModuleType.None,
        };

        public static string ModuleName(ModuleType type) => type switch
        {
            ModuleType.Minigun => "Миниган",
            ModuleType.Autocannon => "Автопушка",
            ModuleType.HeavyCannon => "Тяжёлая пушка",
            ModuleType.Repair => "Ремонт",
            _ => "",
        };

        // Half-extent of the footprint of everything built, used by enemies to know where to stop.
        public float DistanceToCitadel(Vector3 position)
        {
            float best = float.MaxValue;
            const float half = CellSize * 0.5f;
            for (int r = 0; r < Size; r++)
            for (int c = 0; c < Size; c++)
            {
                if (!IsBuilt(r, c))
                    continue;
                Vector3 d = position - CellCenter(r, c);
                float dx = Mathf.Max(Mathf.Abs(d.x) - half, 0f);
                float dz = Mathf.Max(Mathf.Abs(d.z) - half, 0f);
                best = Mathf.Min(best, Mathf.Sqrt(dx * dx + dz * dz));
            }
            return best;
        }
    }
}
