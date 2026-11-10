using System.Collections.Generic;
using TowerStrategy.Citadel;
using TowerStrategy.Combat;
using TowerStrategy.Enemies;
using UnityEngine;

namespace TowerStrategy
{
    // Test build of the slice: the citadel with construction, automatic weapons and test waves of bugs.
    // All simulation runs through Tick(dt) so it can also be driven from editor tests.
    public sealed partial class CitadelGame : MonoBehaviour
    {
        const float SpawnRadius = 95f;
        const int MaxEnemies = 260;

        [SerializeField] CitadelPalette palette = new();
        [SerializeField] WeaponSounds sounds = new();
        [SerializeField] GameObject smallBugPrefab;
        [SerializeField] GameObject heavyBugPrefab;
        [SerializeField] int startMetal = 500;
        [SerializeField] float coreMaxHealth = 2000f;

        public CitadelModel Model { get; private set; }
        public int Metal { get; private set; }
        public float CoreHealth { get; private set; }
        public float CoreMaxHealth => coreMaxHealth;
        public int Kills { get; private set; }
        public bool GameOver { get; private set; }
        public int WaveNumber { get; private set; }
        public bool AutoWaves = true;
        public int EnemyCount => enemies.Alive.Count;
        public IReadOnlyList<BuildJob> Jobs => construction.Jobs;
        public TurretSystem Turrets => turrets;
        public IReadOnlyList<EnemyAgent> Enemies => enemies.Alive;

        CitadelView view;
        ConstructionSystem construction;
        EnemySystem enemies;
        TurretSystem turrets;
        FxSystem fx;
        EnemyKind smallKind, heavyKind;
        Transform runtimeRoot;
        float waveTimer = 5f;

        static readonly Color BuildFlash = new(0.6f, 1.6f, 3f, 0.8f);

        void Awake() => Init();

        public void Init()
        {
            if (Model != null)
                return;
            runtimeRoot = new GameObject("Runtime").transform;
            runtimeRoot.SetParent(transform, false);
            Transform Child(string name)
            {
                var t = new GameObject(name).transform;
                t.SetParent(runtimeRoot, false);
                return t;
            }
            var citadelRoot = Child("Citadel");
            var enemyRoot = Child("Enemies");
            var fxRoot = Child("Effects");

            Model = new CitadelModel { CoreLevel = 2 };
            Model.Height[2, 1] = 1;
            Model.Module[2, 1] = ModuleType.Minigun;
            view = new CitadelView(citadelRoot, palette, Model);
            construction = new ConstructionSystem();
            fx = new FxSystem(fxRoot, palette.FxAdditive, palette.FxAlpha);
            enemies = new EnemySystem(enemyRoot);
            enemies.Killed += OnKilled;
            turrets = new TurretSystem(fxRoot, palette, fx, sounds);
            for (int r = 0; r < CitadelModel.Size; r++)
            for (int c = 0; c < CitadelModel.Size; c++)
                if (Model.Module[r, c] != ModuleType.None)
                    turrets.Add(r, c, view.Module(r, c));

            Metal = startMetal;
            CoreHealth = coreMaxHealth;
            smallKind = new EnemyKind
            {
                Name = "Рядовой жук", Prefab = smallBugPrefab, MaxHealth = 30f, Armor = 0f, Speed = 4.5f, Radius = 1f,
                Damage = 5f, AttackInterval = 0.9f, AimHeight = 0.7f, WalkAnimSpeed = 1.4f, Reward = 3,
                DeathColor = new Color(0.85f, 0.25f, 0.3f, 0.8f),
            };
            heavyKind = new EnemyKind
            {
                Name = "Тяжёлый жук", Prefab = heavyBugPrefab, MaxHealth = 900f, Armor = 5f, Speed = 1.6f, Radius = 2.1f,
                Damage = 60f, AttackInterval = 1.25f, AimHeight = 1.5f, WalkAnimSpeed = 1f, Reward = 35,
                DeathColor = new Color(0.8f, 0.45f, 0.3f, 0.8f),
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
            if (!GameOver)
            {
                construction.Tick(dt, OnJobProgress, OnJobComplete);
                TickWaves(dt);
            }
            enemies.Tick(dt, Model, DamageCore, false);
            if (!GameOver)
                turrets.Tick(dt, Model, enemies, HealCore);
            fx.Tick(dt);
        }

        // ---------- building ----------

        public int Cost(BuildTool tool, int r, int c) => tool switch
        {
            BuildTool.Block => CitadelModel.BlockCost(Model.Height[r, c] + 1),
            BuildTool.Demolish => 0,
            _ => CitadelModel.ModuleCost(CitadelModel.ToModule(tool)),
        };

        public bool CanBuild(BuildTool tool, int r, int c, out string reason)
        {
            reason = null;
            if (GameOver)
                reason = "Цитадель пала";
            else if (!CitadelModel.Inside(r, c))
                reason = "Вне сетки цитадели";
            else if (CitadelModel.IsCore(r, c))
                reason = "Ядро поднимается кнопкой «Ядро ↑» (клавиша U)";
            else if (construction.IsBusy(r, c))
                reason = "Здесь уже идёт стройка";
            if (reason != null)
                return false;

            int h = Model.Height[r, c];
            switch (tool)
            {
                case BuildTool.Block:
                    if (h >= Model.Cap(r, c))
                        reason = Model.Cap(r, c) <= 0
                            ? "Внешнее кольцо откроется, когда ядро станет выше"
                            : "Выше нельзя: колонна не может быть выше ядра минус кольцо. Поднимите ядро";
                    else if (h == 0 && !NearBuiltOrPending(r, c))
                        reason = "Новая колонна ставится только рядом с постройками";
                    break;
                case BuildTool.Minigun:
                case BuildTool.Autocannon:
                case BuildTool.HeavyCannon:
                case BuildTool.Repair:
                    if (h < 1)
                        reason = "Модуль ставится на платформу: сначала постройте блок";
                    else if (Model.Module[r, c] != ModuleType.None)
                        reason = "На этой платформе уже есть модуль";
                    break;
                case BuildTool.Demolish:
                    if (h == 0)
                        reason = "Здесь нечего сносить";
                    return reason == null;
                default:
                    reason = "Выберите, что строить";
                    break;
            }
            if (reason == null && Metal < Cost(tool, r, c))
                reason = $"Не хватает металла: нужно {Cost(tool, r, c)}";
            return reason == null;
        }

        public bool TryBuild(BuildTool tool, int r, int c, out string message)
        {
            if (!CanBuild(tool, r, c, out message))
                return false;
            if (tool == BuildTool.Demolish)
            {
                message = Demolish(r, c);
                return true;
            }

            Metal -= Cost(tool, r, c);
            var job = new BuildJob { Row = r, Col = c };
            if (tool == BuildTool.Block)
            {
                job.Kind = JobKind.Block;
                job.StartTop = Model.Height[r, c] * CitadelModel.LevelHeight;
                bool first = Model.Height[r, c] == 0;
                job.Pieces.Add(view.AddBlock(r, c));
                if (first)
                    job.Pieces.Add(view.Platform(r, c));
            }
            else
            {
                job.Kind = JobKind.Module;
                job.Module = CitadelModel.ToModule(tool);
                job.Pieces.Add(view.AddModule(r, c, job.Module).Root);
            }
            Enqueue(job);
            message = $"{job.Title}: строится";
            return true;
        }

        public bool CanRaiseCore(out string reason)
        {
            reason = null;
            if (GameOver)
                reason = "Цитадель пала";
            else if (construction.IsBusy(CitadelModel.Center, CitadelModel.Center))
                reason = "Ядро уже строится";
            else if (Model.CoreLevel >= CitadelModel.MaxCoreLevel)
                reason = "Ядро уже максимальной высоты";
            else if (Metal < CitadelModel.CoreCost(Model.CoreLevel + 1))
                reason = $"Не хватает металла: нужно {CitadelModel.CoreCost(Model.CoreLevel + 1)}";
            return reason == null;
        }

        public bool TryRaiseCore(out string message)
        {
            if (!CanRaiseCore(out message))
                return false;
            Metal -= CitadelModel.CoreCost(Model.CoreLevel + 1);
            var job = new BuildJob
            {
                Kind = JobKind.Core, Row = CitadelModel.Center, Col = CitadelModel.Center,
                StartTop = Model.CoreLevel * CitadelModel.LevelHeight,
            };
            job.Pieces.Add(view.AddCoreSegment());
            Enqueue(job);
            message = $"Ядро: строится уровень {Model.CoreLevel + 1}";
            return true;
        }

        void Enqueue(BuildJob job)
        {
            job.Duration = ConstructionSystem.Duration(job.Kind);
            foreach (var piece in job.Pieces)
            {
                Hologram.Apply(piece, palette.Hologram);
                Hologram.SetProgress(piece, 0f, Hologram.BuildColor);
            }
            construction.Jobs.Add(job);
        }

        string Demolish(int r, int c)
        {
            int refund;
            string what;
            if (Model.Module[r, c] != ModuleType.None)
            {
                refund = CitadelModel.ModuleCost(Model.Module[r, c]) / 2;
                what = CitadelModel.ModuleName(Model.Module[r, c]);
                view.RemoveModule(r, c);
                turrets.Remove(r, c);
                Model.Module[r, c] = ModuleType.None;
            }
            else
            {
                refund = CitadelModel.BlockCost(Model.Height[r, c]) / 2;
                what = "Блок";
                view.RemoveTopBlock(r, c);
                Model.Height[r, c]--;
            }
            Metal += refund;
            fx.Burst(CitadelModel.CellCenter(r, c) + Vector3.up * (view.ColumnTop(r, c) + 1f), new Color(0.6f, 0.55f, 0.5f, 0.7f), 1.5f, 4f, 0.5f, false);
            return $"{what} снесён, возвращено {refund} металла";
        }

        bool NearBuiltOrPending(int r, int c)
        {
            if (Model.NearBuilt(r, c))
                return true;
            foreach (var j in construction.Jobs)
                if (j.Kind == JobKind.Block && Mathf.Abs(j.Row - r) <= 1 && Mathf.Abs(j.Col - c) <= 1)
                    return true;
            return false;
        }

        void OnJobProgress(BuildJob job)
        {
            float top = job.StartTop + job.Progress * CitadelModel.LevelHeight;
            if (job.Kind == JobKind.Block)
                view.SetColumnTop(job.Row, job.Col, top);
            else if (job.Kind == JobKind.Core)
                view.SetCoreTop(top);
            foreach (var piece in job.Pieces)
                Hologram.SetProgress(piece, job.Progress, Hologram.BuildColor);
        }

        void OnJobComplete(BuildJob job)
        {
            foreach (var piece in job.Pieces)
                Hologram.Restore(piece);
            switch (job.Kind)
            {
                case JobKind.Block:
                    Model.Height[job.Row, job.Col]++;
                    view.SetColumnTop(job.Row, job.Col, Model.Height[job.Row, job.Col] * CitadelModel.LevelHeight);
                    break;
                case JobKind.Module:
                    Model.Module[job.Row, job.Col] = job.Module;
                    turrets.Add(job.Row, job.Col, view.Module(job.Row, job.Col));
                    break;
                case JobKind.Core:
                    Model.CoreLevel++;
                    view.SetCoreTop(Model.CoreLevel * CitadelModel.LevelHeight);
                    break;
            }
            Vector3 at = CitadelModel.CellCenter(job.Row, job.Col) + Vector3.up * (Model.ColumnTop(job.Row, job.Col) + 1f);
            fx.Burst(at, BuildFlash, 1.5f, 5f, 0.45f, true);
        }

        // ---------- combat ----------

        void DamageCore(float amount)
        {
            if (GameOver)
                return;
            CoreHealth -= amount;
            if (CoreHealth > 0f)
                return;
            CoreHealth = 0f;
            GameOver = true;
            fx.Burst(Vector3.up * Model.CoreLevel * CitadelModel.LevelHeight, new Color(3f, 1.2f, 0.4f, 1f), 3f, 18f, 1.2f, true);
        }

        void HealCore(float amount) => CoreHealth = Mathf.Min(coreMaxHealth, CoreHealth + amount);

        void OnKilled(EnemyAgent e)
        {
            Kills++;
            Metal += e.Kind.Reward;
            fx.Burst(e.AimPoint, e.Kind.DeathColor, e.Kind.Radius * 0.6f, e.Kind.Radius * 2.2f, 0.5f, false);
        }

        // ---------- test waves ----------

        void TickWaves(float dt)
        {
            if (!AutoWaves)
                return;
            waveTimer -= dt;
            if (waveTimer > 0f)
                return;
            WaveNumber++;
            waveTimer = 9f;
            float angle = Random.value * 360f;
            SpawnGroup(smallKind, 4 + WaveNumber, angle);
            if (WaveNumber % 4 == 0)
                SpawnGroup(heavyKind, 1 + WaveNumber / 12, angle + 40f);
        }

        public void SpawnSmall(int count, float distance = SpawnRadius, float? angle = null) =>
            SpawnGroup(smallKind, count, angle ?? Random.value * 360f, distance);
        public void SpawnHeavy(int count, float distance = SpawnRadius, float? angle = null) =>
            SpawnGroup(heavyKind, count, angle ?? Random.value * 360f, distance);
        public void AddMetal(int amount) => Metal += amount;

        public void RepairCore() => CoreHealth = coreMaxHealth;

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
