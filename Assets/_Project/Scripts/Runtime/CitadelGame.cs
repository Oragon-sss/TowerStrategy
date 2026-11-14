using System.Collections.Generic;
using TowerStrategy.Citadel;
using TowerStrategy.Combat;
using TowerStrategy.Enemies;
using UnityEngine;

namespace TowerStrategy
{
    // Test build of the slice: a fortress-city around the keep, free building of defences, automatic weapons
    // and test waves of bugs that path around or gnaw through whatever is built.
    // All simulation runs through Tick(dt) so it can also be driven from editor tests.
    public sealed partial class CitadelGame : MonoBehaviour
    {
        const float SpawnRadius = 95f;
        const int MaxEnemies = 340;
        const float NavRefresh = 0.5f;   // the path field follows wall damage at most this often

        [SerializeField] CitadelPalette palette = new();
        [SerializeField] WeaponSounds sounds = new();
        [SerializeField] GameObject smallBugPrefab;
        [SerializeField] GameObject heavyBugPrefab;
        [SerializeField] GameObject mediumBugPrefab;
        [SerializeField] GameObject flyBugPrefab;
        [SerializeField] int startMetal = 500;

        public Fortress Fortress { get; private set; }
        public int Metal { get; private set; }
        public int Kills { get; private set; }
        public bool GameOver { get; private set; }
        public int WaveNumber { get; private set; }
        public bool AutoWaves = true;     // the wave director runs (tests switch it off)
        public bool GunsEnabled = true;   // test switch
        public int StartTowers = 2;       // minigun towers the game opens with (1 = west only, for older tests)
        public int EnemyCount => enemies.Alive.Count;
        public IReadOnlyList<BuildJob> Jobs => construction.Jobs;
        public ConstructionSystem Construction => construction;
        public TurretSystem Turrets => turrets;
        public NavField Nav => nav;
        public NavField ClimbNav => climbNav;
        public IReadOnlyList<EnemyAgent> Enemies => enemies.Alive;
        public ModuleRig GunRig(Structure tower) => view.Gun(tower);
        public int RepairDrones => drones.RepairDrones;
        public FortressDressing Dressing => dressing;

        FortressView view;
        ConstructionSystem construction;
        EnemySystem enemies;
        TurretSystem turrets;
        DroneSystem drones;
        FortressDressing dressing;
        FxSystem fx;
        NavField nav, climbNav;
        EnemyKind smallKind, mediumKind, heavyKind, flyKind;
        Transform runtimeRoot;
        int navVersion = -1;
        float navTimer;
        bool navDamaged;

        static readonly Color BuildFlash = new(0.6f, 1.6f, 3f, 0.8f);
        static readonly Color RubbleColor = new(0.6f, 0.55f, 0.5f, 0.7f);

        void Awake() => Init();

        public void Init()
        {
            if (Fortress != null)
                return;
            runtimeRoot = new GameObject("Runtime").transform;
            runtimeRoot.SetParent(transform, false);
            Transform Child(string name)
            {
                var t = new GameObject(name).transform;
                t.SetParent(runtimeRoot, false);
                return t;
            }
            var fortressRoot = Child("Fortress");
            var enemyRoot = Child("Enemies");
            var fxRoot = Child("Effects");

            Fortress = new Fortress(2);
            view = new FortressView(fortressRoot, palette, Fortress);
            construction = new ConstructionSystem();
            nav = new NavField();
            climbNav = new NavField();
            fx = new FxSystem(fxRoot, palette.FxAdditive, palette.FxAlpha);
            enemies = new EnemySystem(enemyRoot);
            enemies.Killed += OnKilled;
            turrets = new TurretSystem(fxRoot, palette, fx, sounds);
            drones = new DroneSystem(Child("Drones"), palette, fx);
            dressing = new FortressDressing(Child("Dressing"), palette);

            // The starting defence: a finished tower with a minigun on each side of the keep, west and east, so
            // nothing can sit unseen behind the keep in the first wave.
            float[] startTowerX = { -8f, 5f };
            for (int i = 0; i < StartTowers && i < startTowerX.Length; i++)
            {
                float x = startTowerX[i];
                var tower = Fortress.Add(StructureKind.Tower, Fortress.ToCell(x), Fortress.ToCell(-1f), Fortress.TowerSize, Fortress.TowerSize, 1);
                view.AddLevel(tower);
                view.SetTop(tower, tower.Top);
                Fortress.Finish(tower);
                tower.Gun = ModuleType.Minigun;
                tower.GunBuilt = true;
                turrets.Add(tower, view.AddGun(tower, tower.Gun));
            }

            Metal = startMetal;
            smallKind = new EnemyKind
            {
                Name = "Рядовой жук", Prefab = smallBugPrefab, Role = EnemyRole.Brawler, AggroRadius = 7f,
                MaxHealth = 30f, Armor = 0f, Speed = 4.5f, Radius = 1f,
                Damage = 5f, AttackInterval = 0.9f, AimHeight = 0.7f, WalkAnimSpeed = 1.4f, Reward = 3,
                DeathColor = new Color(0.85f, 0.25f, 0.3f, 0.8f),
            };
            heavyKind = new EnemyKind
            {
                Name = "Тяжёлый жук", Prefab = heavyBugPrefab, Role = EnemyRole.Ram,
                MaxHealth = 1100f, Armor = 5f, Speed = 1.6f, Radius = 2.1f,
                Damage = 60f, AttackInterval = 1.25f, AimHeight = 1.5f, WalkAnimSpeed = 1f, Reward = 40,
                DeathColor = new Color(0.8f, 0.45f, 0.3f, 0.8f),
            };
            // Walk clip at 1x covers 1.35 m/s at the prefab's scale of 3, so 3.2 m/s needs it 2.4 times as fast.
            mediumKind = new EnemyKind
            {
                Name = "Средний жук", Prefab = mediumBugPrefab, Role = EnemyRole.Climber,
                MaxHealth = 200f, Armor = 3f, Speed = 3.2f, Radius = 1.45f,
                Damage = 20f, AttackInterval = 1f, AimHeight = 0.95f, WalkAnimSpeed = 2.4f, Reward = 12,
                DeathColor = new Color(0.85f, 0.4f, 0.25f, 0.8f),
            };
            flyKind = new EnemyKind
            {
                Name = "Летающий жук", Prefab = flyBugPrefab, Role = EnemyRole.Harasser,
                MaxHealth = 60f, Armor = 0f, Speed = 7f, Radius = 1f,
                Damage = 8f, AttackInterval = 0.9f, AimHeight = 0.45f, Reward = 6, Flying = true,
                CruiseHeight = 9f, DiveSpeed = 13f,
                DeathColor = new Color(0.8f, 0.3f, 0.45f, 0.8f),
            };
            InitInput();
        }

        void Update()
        {
            Init();
            UpdateInput();
            Tick(Time.deltaTime);
        }

        public void Tick(float dt)
        {
            if (!GameOver && !Victory)
            {
                UpdateWorkshops();
                UpdateBlockedJobs();
                construction.Tick(dt, OnJobProgress, OnJobComplete);
                drones.Tick(dt, Fortress, construction, view.Top, Repair);
                TickWaves(dt);
            }
            RefreshNav(dt);
            dressing.Refresh(Fortress);
            view.Tick(dt);
            enemies.Tick(dt, Fortress, nav, climbNav, Damage, false);
            if (!GameOver && GunsEnabled)
                turrets.Tick(dt, Fortress, enemies);
            fx.Tick(dt);
        }

        // The path field is rebuilt at once when the layout changes and now and then while walls are being gnawed.
        void RefreshNav(float dt)
        {
            navTimer -= dt;
            if (navVersion == Fortress.Version && !(navDamaged && navTimer <= 0f))
                return;
            nav.Rebuild(Fortress);
            climbNav.Rebuild(Fortress, true);
            navVersion = Fortress.Version;
            navDamaged = false;
            navTimer = NavRefresh;
        }

        // ---------- building ----------

        bool Pay(int cost, out string message)
        {
            message = null;
            if (GameOver)
                message = "Крепость пала";
            else if (Metal < cost)
                message = $"Не хватает металла: нужно {cost}";
            if (message != null)
                return false;
            Metal -= cost;
            return true;
        }

        void Enqueue(BuildJob job)
        {
            job.Duration = ConstructionSystem.Duration(job);
            foreach (var piece in job.Pieces)
            {
                Hologram.Apply(piece, palette.Hologram);
                Hologram.SetProgress(piece, 0f, Hologram.BuildColor);
            }
            construction.Jobs.Add(job);
        }

        // A new tower centred on the cell, or one more storey if a tower already stands there.
        public bool CanBuildTower(int cx, int cz, out string reason, out int cost)
        {
            var s = Fortress.At(cx, cz);
            cost = Fortress.TowerCost(s == null ? 1 : s.Levels + 1);
            if (s == null)
                return Fortress.CanPlace(cx - 1, cz - 1, Fortress.TowerSize, Fortress.TowerSize, out reason);
            reason = null;
            if (s.Kind != StructureKind.Tower)
                reason = "Место занято";
            else if (!s.Built || construction.IsBusy(s))
                reason = "Здесь уже идёт стройка";
            else if (s.Levels >= Fortress.MaxTowerLevels)
                reason = $"Башня не может быть выше {Fortress.MaxTowerLevels} эт.: поднимите донжон";
            return reason == null;
        }

        public bool TryBuildTower(int cx, int cz, out string message)
        {
            if (!CanBuildTower(cx, cz, out message, out int cost) || !Pay(cost, out message))
                return false;
            var s = Fortress.At(cx, cz);
            var job = new BuildJob();
            if (s == null)
            {
                s = Fortress.Add(StructureKind.Tower, cx - 1, cz - 1, Fortress.TowerSize, Fortress.TowerSize, 1);
                job.Kind = JobKind.Tower;
                job.Pieces.Add(view.AddLevel(s));
                job.Pieces.Add(view.Roof(s));
                view.RefreshWallsAround(s);
            }
            else
            {
                job.Kind = JobKind.TowerLevel;
                job.StartTop = s.Top;
                job.Pieces.Add(view.AddLevel(s));
            }
            job.Targets.Add(s);
            Enqueue(job);
            message = $"{job.Title}: строится";
            return true;
        }

        public bool CanBuildGun(Structure s, ModuleType type, out string reason)
        {
            reason = null;
            if (s == null || s.Kind != StructureKind.Tower)
                reason = "Орудие ставится на башню";
            else if (!s.Built || construction.IsBusy(s))
                reason = "Здесь ещё идёт стройка";
            else if (s.Gun != ModuleType.None)
                reason = "На этой башне уже есть орудие";
            return reason == null;
        }

        public bool TryBuildGun(Structure s, ModuleType type, out string message)
        {
            if (!CanBuildGun(s, type, out message) || !Pay(Fortress.GunCost(type), out message))
                return false;
            s.Gun = type;
            var job = new BuildJob { Kind = JobKind.Gun, Gun = type };
            job.Targets.Add(s);
            job.Pieces.Add(view.AddGun(s, type).Root);
            Enqueue(job);
            message = $"{job.Title}: строится";
            return true;
        }

        // A straight wall from a to b at any angle.
        public bool CanBuildWall(Vector2Int a, Vector2Int b, out string reason, out List<Vector2Int> cells) =>
            CanBuildWallPath(Fortress.WallLine(a, b), out reason, out cells);

        public bool TryBuildWall(Vector2Int a, Vector2Int b, out string message) => TryBuildWallPath(Fortress.WallLine(a, b), out message);

        // A wall along any path of cells (a straight line or a freehand stroke). Metres that are already
        // occupied are skipped, so a wall can be drawn right up to and across towers, and may cross itself.
        public bool CanBuildWallPath(IReadOnlyList<Vector2Int> path, out string reason, out List<Vector2Int> cells)
        {
            cells = new List<Vector2Int>();
            var seen = new HashSet<Vector2Int>();
            foreach (var c in path)
                if (seen.Add(c) && Fortress.At(c.x, c.y) == null)
                    cells.Add(c);
            // No second layer: where the stroke runs alongside something already built, only the first and the
            // last metre of that stretch are kept (they join the new wall to the old), the middle is dropped.
            for (int i = 0; i < cells.Count; i++)
            {
                if (!Fortress.TouchesBuilt(cells[i]))
                    continue;
                int end = i;
                while (end + 1 < cells.Count && Fortress.TouchesBuilt(cells[end + 1]))
                    end++;
                if (end - i >= 2)
                {
                    cells.RemoveRange(i + 1, end - i - 1);
                    end = i + 1;
                }
                i = end;
            }
            reason = null;
            if (cells.Count == 0)
                reason = "Место занято";
            foreach (var c in cells)
                if (reason == null)
                    Fortress.CanPlace(c.x, c.y, 1, 1, out reason);
            return reason == null;
        }

        public bool TryBuildWallPath(IReadOnlyList<Vector2Int> path, out string message)
        {
            if (!CanBuildWallPath(path, out message, out var cells) || !Pay(cells.Count * Fortress.WallCost, out message))
                return false;
            var job = new BuildJob { Kind = JobKind.Wall };
            foreach (var c in cells)
            {
                var s = Fortress.Add(StructureKind.Wall, c.x, c.y, 1, 1, 1);
                job.Targets.Add(s);
                job.Pieces.Add(view.AddWall(s));
            }
            Enqueue(job);
            foreach (var s in job.Targets)
                view.RefreshWallsAround(s);
            message = $"{job.Title}: строится";
            return true;
        }

        // A hologram cannot turn into a real structure while a bug stands in it: the job waits until the bug
        // walks on or is killed. For a wall only the metre that is rising right now matters.
        void UpdateBlockedJobs()
        {
            for (int i = 0; i < construction.Jobs.Count; i++)
            {
                var job = construction.Jobs[i];
                var site = job.Kind == JobKind.Wall
                    ? job.Targets[Mathf.Min(job.Targets.Count - 1, (int)(job.Progress * job.Targets.Count))]
                    : job.Target;
                job.Blocked = i < construction.Parallel && !site.Built && BugOn(site);
            }
        }

        bool BugOn(Structure s)
        {
            float x0 = s.X - Fortress.Half, z0 = s.Z - Fortress.Half;
            foreach (var e in enemies.Alive)
            {
                if (e.Dead || e.Position.y > 0.6f)   // a flyer in the air or hanging on a wall
                    continue;
                float dx = e.Position.x - Mathf.Clamp(e.Position.x, x0, x0 + s.SizeX);
                float dz = e.Position.z - Mathf.Clamp(e.Position.z, z0, z0 + s.SizeZ);
                float body = e.Kind.Radius * 0.6f;
                if (dx * dx + dz * dz < body * body)
                    return true;
            }
            return false;
        }

        // Every finished workshop adds a build slot and speeds all building up by a quarter.
        void UpdateWorkshops()
        {
            int workshops = 0;
            foreach (var s in Fortress.Structures)
                if (s.Kind == StructureKind.Workshop && s.Built)
                    workshops++;
            construction.Parallel = ConstructionSystem.BaseParallel + workshops;
            construction.Speed = 1f + 0.25f * workshops;
        }

        // A keep module centred on the cell. It must share a side with the keep or with another module,
        // and the keep level limits how many there can be.
        public bool CanBuildModule(StructureKind kind, int cx, int cz, bool rotated, out string reason, out RectInt rect)
        {
            var size = Fortress.ModuleSize(kind, rotated);
            rect = new RectInt(cx - size.x / 2, cz - size.y / 2, size.x, size.y);
            if (Fortress.ModuleCount >= Fortress.MaxModules)
            {
                reason = $"Донжон {Fortress.Keep.Levels} ур. держит модулей: {Fortress.MaxModules}. Поднимите донжон";
                return false;
            }
            if (!Fortress.CanPlace(rect.x, rect.y, rect.width, rect.height, out reason))
                return false;
            if (!Fortress.TouchesHeart(rect.x, rect.y, rect.width, rect.height))
                reason = "Модуль должен примыкать стороной к донжону или к другому модулю";
            return reason == null;
        }

        public bool TryBuildModule(StructureKind kind, int cx, int cz, bool rotated, out string message)
        {
            if (!CanBuildModule(kind, cx, cz, rotated, out message, out var rect) || !Pay(Fortress.ModuleCost(kind), out message))
                return false;
            var s = Fortress.Add(kind, rect.x, rect.y, rect.width, rect.height, 1);
            var job = new BuildJob { Kind = JobKind.Module };
            job.Targets.Add(s);
            job.Pieces.Add(view.AddModule(s));
            view.RefreshWallsAround(s);
            Enqueue(job);
            message = $"{job.Title}: строится";
            return true;
        }

        public bool CanRaiseKeep(out string reason)
        {
            reason = null;
            if (GameOver)
                reason = "Крепость пала";
            else if (construction.IsBusy(Fortress.Keep))
                reason = "Донжон уже строится";
            else if (Fortress.Keep.Levels >= Fortress.MaxKeepLevel)
                reason = "Донжон уже максимальной высоты";
            else if (Metal < Fortress.KeepCost(Fortress.Keep.Levels + 1))
                reason = $"Не хватает металла: нужно {Fortress.KeepCost(Fortress.Keep.Levels + 1)}";
            return reason == null;
        }

        public bool TryRaiseKeep(out string message)
        {
            if (!CanRaiseKeep(out message))
                return false;
            var keep = Fortress.Keep;
            Metal -= Fortress.KeepCost(keep.Levels + 1);
            var job = new BuildJob { Kind = JobKind.Keep, StartTop = keep.Top };
            job.Targets.Add(keep);
            job.Pieces.Add(view.AddLevel(keep));
            Enqueue(job);
            message = $"Донжон: строится уровень {keep.Levels + 1}";
            return true;
        }

        // Takes off the gun, then the top storey, then the tower itself; walls go a metre at a time.
        // Half the price comes back.
        public bool TryDemolish(Structure s, out string message)
        {
            message = null;
            if (s == null)
                message = "Здесь нечего сносить";
            else if (s.Kind == StructureKind.Keep)
                message = "Донжон снести нельзя";
            else if (construction.IsBusy(s))
                message = "Сначала дождитесь конца стройки";
            if (message != null)
                return false;

            int refund;
            string what;
            Vector3 at = s.Center + Vector3.up * (view.Top(s) + 1f);
            if (s.Kind == StructureKind.Tower && s.Gun != ModuleType.None)
            {
                refund = Fortress.GunCost(s.Gun) / 2;
                what = Fortress.GunName(s.Gun);
                turrets.Remove(s);
                view.RemoveGun(s);
                s.Gun = ModuleType.None;
                s.GunBuilt = false;
                Fortress.Touch();
            }
            else if (s.Kind == StructureKind.Tower && s.Levels > 1)
            {
                refund = Fortress.TowerCost(s.Levels) / 2;
                what = "Этаж башни";
                view.RemoveTopLevel(s);
                Fortress.SetLevels(s, s.Levels - 1);
            }
            else
            {
                refund = s.Kind switch
                {
                    StructureKind.Tower => Fortress.TowerCost(1),
                    StructureKind.Wall => Fortress.WallCost,
                    _ => Fortress.ModuleCost(s.Kind),
                } / 2;
                what = Fortress.KindName(s.Kind);
                RemoveStructure(s);
            }
            Metal += refund;
            fx.Burst(at, RubbleColor, 1.5f, 4f, 0.5f, false);
            message = $"{what}: снесено, возвращено {refund} металла";
            return true;
        }

        void RemoveStructure(Structure s)
        {
            turrets.Remove(s);
            construction.Forget(s, _ => { });
            view.Remove(s);
            Fortress.Remove(s);
            view.RefreshWallsAround(s);
        }

        void OnJobProgress(BuildJob job)
        {
            if (job.Kind == JobKind.Wall)
            {
                // A wall rises metre by metre in the order it was drawn; every finished metre is real at once.
                int n = job.Targets.Count;
                for (int i = 0; i < n && i < job.Pieces.Count; i++)
                {
                    var target = job.Targets[i];
                    var post = job.Pieces[i];
                    if (target.Built || post == null)
                        continue;
                    float local = Mathf.Clamp01(job.Progress * n - i);
                    if (local >= 1f)
                    {
                        Hologram.Restore(post);
                        Fortress.Finish(target);
                    }
                    else
                        Hologram.SetProgress(post, local, Hologram.BuildColor);
                }
                return;
            }
            float top = job.StartTop + job.Progress * Fortress.LevelHeight;
            if (job.Kind == JobKind.Tower || job.Kind == JobKind.TowerLevel || job.Kind == JobKind.Keep)
                view.SetTop(job.Target, top);   // the roof (and a gun on it) rides up on the rising storey
            foreach (var piece in job.Pieces)
                if (piece != null)
                    Hologram.SetProgress(piece, job.Progress, Hologram.BuildColor);
        }

        void OnJobComplete(BuildJob job)
        {
            foreach (var piece in job.Pieces)
                if (piece != null)
                    Hologram.Restore(piece);
            var s = job.Target;
            switch (job.Kind)
            {
                case JobKind.TowerLevel:
                case JobKind.Keep:
                    Fortress.SetLevels(s, s.Levels + 1);
                    view.SetTop(s, s.Top);
                    break;
                case JobKind.Gun:
                    s.GunBuilt = true;
                    Fortress.Touch();
                    turrets.Add(s, view.Gun(s));
                    break;
                default:
                    foreach (var t in job.Targets)
                        Fortress.Finish(t);
                    if (job.Kind == JobKind.Tower)
                        view.SetTop(s, s.Top);
                    break;
            }
            fx.Burst(s.Center + Vector3.up * (view.Top(s) + 1f), BuildFlash, 1.5f, 5f, 0.45f, true);
        }

        // ---------- combat ----------

        // Bugs gnaw at structures; a structure at zero health is gone, and losing the keep loses the game.
        public void Damage(Structure s, float amount)
        {
            if (s == null || s.Destroyed || GameOver)
                return;
            s.Health -= amount;
            navDamaged = true;
            if (s.Health > 0f)
                return;
            s.Health = 0f;
            Vector3 at = s.Center + Vector3.up * (view.Top(s) * 0.5f + 0.5f);
            float size = Mathf.Max(s.SizeX, s.SizeZ);
            fx.Burst(at, new Color(3f, 1.4f, 0.5f, 1f), size * 0.6f, size * 2.2f, 0.4f, true);
            fx.Burst(at, RubbleColor, size, size * 3f, 0.9f, false);
            StructuresLost++;
            if (s.Kind == StructureKind.Keep)
            {
                GameOver = true;
                fx.Burst(Vector3.up * s.Top, new Color(3f, 1.2f, 0.4f, 1f), 3f, 18f, 1.2f, true);
                return;
            }
            RemoveStructure(s);
        }

        public void Repair(Structure s, float amount)
        {
            if (s != null && !s.Destroyed)
                s.Health = Mathf.Min(s.MaxHealth, s.Health + amount);
        }

        void OnKilled(EnemyAgent e)
        {
            Kills++;
            lastKill = waveClock;
            Metal += e.Kind.Reward;
            fx.Burst(e.AimPoint, e.Kind.DeathColor, e.Kind.Radius * 0.6f, e.Kind.Radius * 2.2f, 0.5f, false);
        }

        // ---------- test spawning (the waves themselves are in CitadelGame.Waves.cs) ----------

        public void SpawnSmall(int count, float distance = SpawnRadius, float? angle = null) =>
            SpawnGroup(smallKind, count, angle ?? Random.value * 360f, distance);
        public void SpawnHeavy(int count, float distance = SpawnRadius, float? angle = null) =>
            SpawnGroup(heavyKind, count, angle ?? Random.value * 360f, distance);
        public void SpawnMedium(int count, float distance = SpawnRadius, float? angle = null) =>
            SpawnGroup(mediumKind, count, angle ?? Random.value * 360f, distance);
        public void SpawnFlying(int count, float distance = SpawnRadius, float? angle = null) =>
            SpawnGroup(flyKind, count, angle ?? Random.value * 360f, distance);
        public void AddMetal(int amount) => Metal += amount;
        public void RepairKeep() => Fortress.Keep.Health = Fortress.Keep.MaxHealth;

        public void KillAllEnemies()
        {
            foreach (var e in enemies.Alive)
                enemies.Damage(e, float.MaxValue, true);
        }

        void SpawnGroup(EnemyKind kind, int count, float angle, float distance = SpawnRadius)
        {
            if (kind.Prefab == null)
                return;
            for (int i = 0; i < count && enemies.Alive.Count < MaxEnemies; i++)
            {
                float a = angle + Random.Range(-8f, 8f);
                float radius = distance + Random.Range(0f, 12f);
                enemies.Spawn(kind, Quaternion.Euler(0f, a, 0f) * new Vector3(0f, 0f, radius));
            }
        }
    }
}
