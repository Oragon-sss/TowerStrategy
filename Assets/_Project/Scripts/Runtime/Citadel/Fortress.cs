using System.Collections.Generic;
using UnityEngine;

namespace TowerStrategy.Citadel
{
    public enum ModuleType { None, Minigun, Autocannon, HeavyCannon, AirDefense }

    public enum BuildTool { None, Tower, Minigun, Autocannon, HeavyCannon, Wall, RepairBay, Workshop, Demolish, AirDefense }

    public enum StructureKind { Keep, Tower, Wall, RepairBay, Workshop }

    // Anything built on the ground: it occupies grid cells, has storeys and its own health.
    public sealed class Structure
    {
        public int Id;
        public StructureKind Kind;
        public int X, Z, SizeX, SizeZ;   // footprint in grid cells, (X, Z) is the min corner
        public int Levels;               // storeys; for the keep this is its level
        public float Health, MaxHealth;
        public bool Built;               // false while the first storey is still a hologram
        public ModuleType Gun;           // tower only
        public bool GunBuilt;
        public bool Destroyed;

        public Vector3 Center => new(X - Fortress.Half + SizeX * 0.5f, 0f, Z - Fortress.Half + SizeZ * 0.5f);
        public float Top => Levels * Fortress.LevelHeight;
        public bool IsModule => Kind == StructureKind.RepairBay || Kind == StructureKind.Workshop;
    }

    // The fortress-city: a keep in the middle, defences built freely on an invisible 1 m grid inside the
    // territory, and (later) modules growing from the keep. The keep level sets the territory radius and
    // how tall towers may be.
    public sealed class Fortress
    {
        public const int Size = 128;          // grid cells, 1 m each, centred on the keep
        public const int Half = Size / 2;
        public const float LevelHeight = 3f;
        public const float WallHeight = 2.7f;
        public const int MaxKeepLevel = 8;
        public const int TowerSize = 3;
        public const int KeepSize = 4;

        public readonly Structure[,] Occupant = new Structure[Size, Size];
        public readonly List<Structure> Structures = new();
        public Structure Keep { get; private set; }
        public int Version { get; private set; }   // bumps whenever the layout changes
        int nextId = 1;

        public float TerritoryRadius => 12f + 4f * (Keep.Levels - 1);
        public int MaxModules => Keep.Levels - 1;   // how many modules the keep can carry

        public int ModuleCount
        {
            get
            {
                int n = 0;
                foreach (var s in Structures)
                    if (s.IsModule)
                        n++;
                return n;
            }
        }

        // Footprint of a module in metres; the workshop can be turned.
        public static Vector2Int ModuleSize(StructureKind kind, bool rotated) =>
            kind == StructureKind.Workshop ? (rotated ? new Vector2Int(6, 4) : new Vector2Int(4, 6)) : new Vector2Int(4, 4);
        public int MaxTowerLevels => Mathf.Max(1, Keep.Levels - 1);

        public Fortress(int keepLevel)
        {
            Keep = Add(StructureKind.Keep, Half - KeepSize / 2, Half - KeepSize / 2, KeepSize, KeepSize, keepLevel);
            Keep.Built = true;
            Keep.Health = Keep.MaxHealth;
        }

        public static int ToCell(float world) => Mathf.FloorToInt(world) + Half;
        public static float CellMid(int cell) => cell - Half + 0.5f;
        public static bool InGrid(int x, int z) => x >= 0 && z >= 0 && x < Size && z < Size;
        public static Vector3 CellCenter(int x, int z) => new(CellMid(x), 0f, CellMid(z));

        public Structure At(int x, int z) => InGrid(x, z) ? Occupant[x, z] : null;

        public Structure At(Vector3 world) => At(ToCell(world.x), ToCell(world.z));

        // The finished structure standing here. A building site is only a hologram: bugs walk through it.
        public Structure SolidAt(Vector3 world)
        {
            var s = At(world);
            return s != null && s.Built ? s : null;
        }

        public static float MaxHealth(StructureKind kind, int levels) => kind switch
        {
            StructureKind.Keep => 1500f + 500f * levels,
            StructureKind.Tower => 250f + 150f * levels,
            StructureKind.Wall => 200f,
            _ => 500f,
        };

        public static int TowerCost(int level) => 30 + 20 * level;
        public static int KeepCost(int level) => 150 * level;
        public const int WallCost = 6;   // per metre

        public static int GunCost(ModuleType type) => type switch
        {
            ModuleType.Minigun => 70,
            ModuleType.Autocannon => 90,
            ModuleType.HeavyCannon => 140,
            ModuleType.AirDefense => 160,
            _ => 0,
        };

        public static int ModuleCost(StructureKind kind) => kind == StructureKind.Workshop ? 150 : 120;

        public static ModuleType ToGun(BuildTool tool) => tool switch
        {
            BuildTool.Minigun => ModuleType.Minigun,
            BuildTool.Autocannon => ModuleType.Autocannon,
            BuildTool.HeavyCannon => ModuleType.HeavyCannon,
            BuildTool.AirDefense => ModuleType.AirDefense,
            _ => ModuleType.None,
        };

        public static string GunName(ModuleType type) => type switch
        {
            ModuleType.Minigun => "Миниган",
            ModuleType.Autocannon => "Автопушка",
            ModuleType.HeavyCannon => "Тяжёлая пушка",
            ModuleType.AirDefense => "ПВО",
            _ => "",
        };

        public static string KindName(StructureKind kind) => kind switch
        {
            StructureKind.Keep => "Донжон",
            StructureKind.Tower => "Башня",
            StructureKind.Wall => "Стена",
            StructureKind.RepairBay => "Отсек ремонтных дронов",
            StructureKind.Workshop => "Мастерская",
            _ => "",
        };

        // Free ground inside the territory?
        public bool CanPlace(int x, int z, int sx, int sz, out string reason)
        {
            reason = null;
            float r2 = TerritoryRadius * TerritoryRadius;
            for (int i = x; i < x + sx; i++)
            for (int j = z; j < z + sz; j++)
            {
                if (!InGrid(i, j) || CellCenter(i, j).sqrMagnitude > r2)
                {
                    reason = "За границей территории. Поднимите донжон, чтобы её расширить";
                    return false;
                }
                if (Occupant[i, j] != null)
                {
                    reason = "Место занято";
                    return false;
                }
            }
            return true;
        }

        // Does the footprint share a side with the keep or a module? (Modules must grow from the keep.)
        public bool TouchesHeart(int x, int z, int sx, int sz)
        {
            for (int i = x; i < x + sx; i++)
            for (int j = z; j < z + sz; j++)
            {
                if (IsHeart(At(i - 1, j)) || IsHeart(At(i + 1, j)) || IsHeart(At(i, j - 1)) || IsHeart(At(i, j + 1)))
                    return true;
            }
            return false;
        }

        static bool IsHeart(Structure s) => s != null && (s.Kind == StructureKind.Keep || s.IsModule);

        public Structure Add(StructureKind kind, int x, int z, int sx, int sz, int levels)
        {
            var s = new Structure { Id = nextId++, Kind = kind, X = x, Z = z, SizeX = sx, SizeZ = sz, Levels = levels };
            s.MaxHealth = MaxHealth(kind, levels);
            s.Health = s.MaxHealth * 0.3f;   // a building site is fragile until it is finished
            for (int i = x; i < x + sx; i++)
            for (int j = z; j < z + sz; j++)
                Occupant[i, j] = s;
            Structures.Add(s);
            Version++;
            return s;
        }

        public void Remove(Structure s)
        {
            s.Destroyed = true;
            for (int i = s.X; i < s.X + s.SizeX; i++)
            for (int j = s.Z; j < s.Z + s.SizeZ; j++)
                if (Occupant[i, j] == s)
                    Occupant[i, j] = null;
            Structures.Remove(s);
            Version++;
        }

        // Call after changing levels, health totals or anything the path field and cover depend on.
        public void Touch() => Version++;

        // Finishes a storey: the structure grows to its new full health, keeping the damage it has taken.
        public void SetLevels(Structure s, int levels)
        {
            float before = s.MaxHealth;
            s.Levels = levels;
            s.MaxHealth = MaxHealth(s.Kind, levels);
            s.Health = Mathf.Min(s.MaxHealth, s.Health + (s.MaxHealth - before));
            Version++;
        }

        public void Finish(Structure s)
        {
            if (s.Built)
                return;
            s.Built = true;
            s.Health = Mathf.Min(s.MaxHealth, s.Health + s.MaxHealth * 0.7f);
            Version++;
        }

        // Adds a cell to a freehand stroke and keeps the stroke one metre thick: if the new cell touches a cell
        // drawn a few steps earlier, everything in between was a wobble of the hand (or a step back) and is
        // dropped, so the wall never doubles up into a second layer.
        public static void ExtendStroke(List<Vector2Int> path, Vector2Int cell)
        {
            for (int k = Mathf.Max(0, path.Count - 10); k < path.Count - 1; k++)
            {
                if (Mathf.Max(Mathf.Abs(path[k].x - cell.x), Mathf.Abs(path[k].y - cell.y)) > 1)
                    continue;
                path.RemoveRange(k + 1, path.Count - k - 1);
                break;
            }
            if (path.Count == 0 || path[^1] != cell)
                path.Add(cell);
        }

        // Is anything already built on one of the eight cells around this one?
        public bool TouchesBuilt(Vector2Int c)
        {
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
                if ((dx != 0 || dz != 0) && At(c.x + dx, c.y + dz) != null)
                    return true;
            return false;
        }

        // Cells of a straight wall from a to b at any angle: one cell per step along the longer axis, so
        // neighbouring cells always touch by a side or a corner and the wall has no gaps.
        public static List<Vector2Int> WallLine(Vector2Int a, Vector2Int b)
        {
            int dx = b.x - a.x, dz = b.y - a.y;
            int n = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz));
            var cells = new List<Vector2Int>(n + 1);
            for (int i = 0; i <= n; i++)
            {
                float t = n == 0 ? 0f : i / (float)n;
                cells.Add(new Vector2Int(a.x + Mathf.RoundToInt(dx * t), a.y + Mathf.RoundToInt(dz * t)));
            }
            return cells;
        }
    }
}
