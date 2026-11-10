using System;
using System.IO;
using System.Reflection;
using TowerStrategy.CameraControl;
using TowerStrategy.Citadel;
using TowerStrategy.Combat;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TowerStrategy.EditorTools
{
    // Smoke test of the playable build without entering Play mode: rebuilds the arena, drives CitadelGame.Tick,
    // builds a citadel through the same API the player uses, fights a few waves and renders screenshots.
    // Batch mode: -executeMethod TowerStrategy.EditorTools.CitadelTestRunner.RunFromCommandLine -citadelShots <dir>
    public static class CitadelTestRunner
    {
        const float Dt = 1f / 30f;

        public static void RunFromCommandLine()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-citadelShots");
                Run(i >= 0 && i + 1 < args.Length ? args[i + 1] : null);
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        static readonly ModuleType[] Guns = { ModuleType.Minigun, ModuleType.Autocannon, ModuleType.HeavyCannon };

        static void Run(string shots)
        {
            ArenaBuilder.Build();
            CheckAimGeometry();
            GunShowcase(shots);
            var game = Object.FindAnyObjectByType<CitadelGame>() ?? throw new InvalidOperationException("CitadelGame not in scene");
            game.Init();
            game.AutoWaves = false;
            game.AddMetal(20000);
            var sounds = (WeaponSounds)typeof(CitadelGame).GetField("sounds", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
            Expect(sounds.Autocannon.Length == 5 && sounds.HeavyCannon.Length == 5 && sounds.MinigunLoop != null && sounds.MinigunStop != null,
                "weapon sounds assigned", $"autocannon {sounds.Autocannon.Length}, heavy {sounds.HeavyCannon.Length}, loop {sounds.MinigunLoop?.length:0.00} s");
            CheckCover(game);

            Expect(!game.TryBuild(BuildTool.Block, 0, 0, out var msg), "outer ring must be locked at core 2", msg);
            Expect(!game.TryBuild(BuildTool.HeavyCannon, 1, 2, out msg), "module needs a block first", msg);
            Expect(game.TryRaiseCore(out msg), "raise core to 3", msg);
            Build(game, BuildTool.Block, 1, 2);
            Build(game, BuildTool.Block, 3, 2);
            Build(game, BuildTool.Block, 2, 3);
            Build(game, BuildTool.Block, 1, 1);
            Simulate(game, 15f);
            Build(game, BuildTool.Autocannon, 1, 2);
            Build(game, BuildTool.HeavyCannon, 3, 2);
            Build(game, BuildTool.Repair, 2, 3);
            Build(game, BuildTool.Minigun, 1, 1);
            Build(game, BuildTool.Block, 2, 1);
            Build(game, BuildTool.Block, 0, 2);
            Simulate(game, 18f);
            Build(game, BuildTool.Minigun, 0, 2);
            Build(game, BuildTool.Block, 3, 3);
            Simulate(game, 8f);
            Expect(game.Model.Height[2, 1] == 2, "machine gun column raised to 2", game.Model.Height[2, 1].ToString());
            Expect(game.Model.CoreLevel == 3, "core level 3", game.Model.CoreLevel.ToString());
            Log(game, "built");
            CrowdBenchmark(game, false);
            CrowdBenchmark(game, true);
            Shot(shots, "01_citadel", 35f, 30f, 42f);

            Build(game, BuildTool.Block, 1, 3);
            Build(game, BuildTool.HeavyCannon, 3, 3);
            game.TryRaiseCore(out _);
            Simulate(game, 2.2f);
            Shot(shots, "02_hologram", 60f, 24f, 30f);
            Simulate(game, 10f);

            game.SpawnSmall(30);
            game.SpawnHeavy(2);
            Simulate(game, 14f);
            Log(game, "battle 14s");
            Shot(shots, "03_battle", 20f, 26f, 55f);
            Simulate(game, 40f);
            Log(game, "battle 54s");

            // A close wave to catch the weapons firing.
            game.SpawnSmall(40, 36f);
            game.SpawnHeavy(2, 30f);
            Simulate(game, 1.5f);
            Shot(shots, "04_firing", 25f, 20f, 40f);
            Simulate(game, 0.7f);
            Shot(shots, "05_firing", 25f, 20f, 40f);
            Simulate(game, 4f);
            Shot(shots, "06_firing_close", 200f, 18f, 30f);
            Simulate(game, 40f);
            Log(game, "close wave 46s");
            Survivors(game);
            Shot(shots, "07_after", 35f, 30f, 60f);

            // Frames for a short clip: a wave walks in from the north-east, the camera looks over the citadel at it.
            game.SpawnSmall(30, 30f, 60f);
            game.SpawnHeavy(1, 28f, 70f);
            Simulate(game, 0.6f);
            for (int f = 0; f < 72; f++)
            {
                Shot(shots == null ? null : Path.Combine(shots, "clip"), $"f{f:000}", 110f, 14f, 20f, new Vector3(6f, 4f, 6f), 960, 540);
                Simulate(game, 1f / 15f);
            }
            Simulate(game, 30f);
            Log(game, "clip wave");
            Survivors(game);
            ReportAim(game);
        }

        // The starting minigun stands west of the core, which is taller than it: bugs right behind the core are
        // out of its sight, bugs in the open are not.
        static void CheckCover(CitadelGame game)
        {
            var cover = game.Turrets.Cover;
            cover.Rebuild(game.Model);
            int own = CitadelCover.Cell(2, 1);
            Vector3 pivot = CitadelModel.CellCenter(2, 1)
                            + Vector3.up * (CitadelModel.LevelHeight + CitadelParts.PlatformHeight + CitadelParts.PivotHeight(ModuleType.Minigun));
            Expect(cover.Blocked(pivot, new Vector3(14f, 0.7f, 0f), own), "core hides a bug behind it", "");
            Expect(!cover.Blocked(pivot, new Vector3(-20f, 0.7f, 0f), own), "open ground in front is visible", "");
            Expect(cover.Blocked(pivot, new Vector3(-5f, 0.7f, 0f), own), "own roof hides the foot of the column", "");

            int Shots() => game.Turrets.Stats.TryGetValue(ModuleType.Minigun, out var s) ? s.Shots : 0;
            game.SpawnSmall(4, 14f, 90f);
            Simulate(game, 2f);
            Expect(Shots() == 0, "minigun holds fire at bugs behind the core", $"shots {Shots()}, bugs {game.EnemyCount}");
            game.KillAllEnemies();
            game.SpawnSmall(4, 14f, 270f);
            Simulate(game, 3f);
            Expect(Shots() > 0, "minigun fires at bugs in the open", $"shots {Shots()}");
            game.KillAllEnemies();
            Simulate(game, 0.5f);
        }

        // Points every gun at random targets through the same angles the turret logic uses and checks that the
        // line out of the muzzle passes through the target: where the barrel looks, the shot goes.
        static void CheckAimGeometry()
        {
            var root = new GameObject("AimCheck").transform;
            root.position = new Vector3(200f, 9.38f, 0f);
            var palette = new CitadelPalette();
            var random = new System.Random(7);
            float Range(float a, float b) => a + (float)random.NextDouble() * (b - a);
            foreach (var type in Guns)
            {
                var rig = CitadelParts.Module(root, type, palette);
                var w = WeaponStats.Get(type);
                float worst = 0f;
                int checkedTargets = 0;
                for (int i = 0; i < 400; i++)
                {
                    var target = root.position + new Vector3(Range(-45f, 45f), Range(-9.4f, 25f), Range(-45f, 45f));
                    TurretSystem.AimAngles(rig, target, out float heading, out float elevation);
                    if (elevation < w.MinElevation || elevation > w.MaxElevation)
                        continue;
                    rig.Yaw.localRotation = Quaternion.Euler(0f, heading, 0f);
                    rig.Pitch.localRotation = Quaternion.Euler(-elevation, 0f, 0f);
                    Vector3 o = rig.Muzzle.position, d = rig.Muzzle.forward;
                    float miss = Vector3.Dot(target - o, d) > 0f ? Vector3.Cross(target - o, d).magnitude : float.MaxValue;
                    worst = Mathf.Max(worst, miss);
                    checkedTargets++;
                }
                Expect(worst < 0.005f && checkedTargets > 50, $"{type}: line from the muzzle passes through the aim point",
                    $"{checkedTargets} targets, worst miss {worst * 1000f:0.00} mm");
                Object.DestroyImmediate(rig.Root);
            }
            Object.DestroyImmediate(root.gameObject);
        }

        static void ReportAim(CitadelGame game)
        {
            foreach (var type in Guns)
            {
                Expect(game.Turrets.Stats.TryGetValue(type, out var s), $"{type} fired", "");
                Expect(s.MaxLaunchError < 0.01f && s.MaxAxisOffset < 0.001f, $"{type}: every shot left the muzzle along the barrel",
                    $"shots {s.Shots}, elevation {s.MinElevation:0.0}..{s.MaxElevation:0.0}°, launch error {s.MaxLaunchError:0.0000}°, muzzle off axis {s.MaxAxisOffset * 1000f:0.000} mm");
            }
            var p = game.Turrets.Projectiles;
            Debug.Log($"[CitadelTest] projectiles: launched {p.Launched}, direct hits {p.Hits} ({100f * p.Hits / Mathf.Max(1, p.Launched):0}%), hit the citadel {p.WallHits}, still flying {p.Flying}");
        }

        // Side view of the three guns on platforms at the lowest, level and highest barrel positions.
        static void GunShowcase(string shots)
        {
            if (shots == null)
                return;
            var game = Object.FindAnyObjectByType<CitadelGame>();
            var palette = (CitadelPalette)typeof(CitadelGame).GetField("palette", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
            var root = new GameObject("Showcase").transform;
            root.position = Vector3.zero;   // the citadel is not built yet, the centre of the arena is empty
            var rigs = new ModuleRig[Guns.Length];
            for (int i = 0; i < Guns.Length; i++)
            {
                var at = root.position + new Vector3(0f, 0f, 7f - i * 7f);
                CitadelParts.Block(root, palette).transform.position = at;
                CitadelParts.Platform(root, palette).transform.position = at + Vector3.up * CitadelModel.LevelHeight;
                rigs[i] = CitadelParts.Module(root, Guns[i], palette);
                rigs[i].Root.transform.position = at + Vector3.up * (CitadelModel.LevelHeight + CitadelParts.PlatformHeight);
                rigs[i].Yaw.localRotation = Quaternion.Euler(0f, 180f, 0f);
            }
            var cam = Camera.main;
            float fov = cam.fieldOfView;
            Render(cam, Path.Combine(shots, "warmup.png"), 320, 180);   // the first batch-mode render has unsettled lighting
            foreach (var (pose, name) in new[] { (-1, "lowest"), (0, "level"), (1, "highest") })
            {
                for (int i = 0; i < Guns.Length; i++)
                {
                    var w = WeaponStats.Get(Guns[i]);
                    float elevation = pose < 0 ? w.MinElevation : pose > 0 ? w.MaxElevation : 0f;
                    rigs[i].Pitch.localRotation = Quaternion.Euler(-elevation, 0f, 0f);
                }
                cam.fieldOfView = 24f;
                cam.transform.SetPositionAndRotation(root.position + new Vector3(-38f, 5.4f, -2.5f), Quaternion.Euler(3f, 90f, 0f));
                Render(cam, Path.Combine(shots, $"00_guns_{name}.png"), 1600, 700);
            }
            var eye = root.position + new Vector3(-16f, 9f, -20f);
            cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(root.position + new Vector3(0f, 4f, 0f) - eye));
            cam.fieldOfView = 40f;
            foreach (var rig in rigs)
                rig.Pitch.localRotation = Quaternion.Euler(-12f, 0f, 0f);
            Render(cam, Path.Combine(shots, "00_guns_three_quarter.png"), 1600, 900);
            cam.fieldOfView = fov;
            Object.DestroyImmediate(root.gameObject);
        }

        static void Build(CitadelGame game, BuildTool tool, int r, int c) =>
            Expect(game.TryBuild(tool, r, c, out var msg), $"{tool} at {r},{c}", msg);

        static void Simulate(CitadelGame game, float seconds)
        {
            for (float t = 0f; t < seconds; t += Dt)
                game.Tick(Dt);
        }

        static void Expect(bool ok, string what, string detail)
        {
            Debug.Log($"[CitadelTest] {(ok ? "OK  " : "FAIL")} {what} ({detail})");
            if (!ok)
                throw new InvalidOperationException("Citadel test failed: " + what);
        }

        // The same crowd (40 small bugs and one heavy, same seed) against the same citadel, with fire shared out
        // between the guns and without it. Walls are switched off here so only the choice of targets differs.
        static void CrowdBenchmark(CitadelGame game, bool smart)
        {
            var turrets = game.Turrets;
            game.KillAllEnemies();
            Simulate(game, 0.5f);
            turrets.SmartTargeting = smart;
            turrets.WallsBlockShots = false;
            game.RepairCore();
            int shotsBefore = TotalShots(game);
            UnityEngine.Random.InitState(4242);
            game.SpawnSmall(40, 12f, 200f);   // 12-24 m out: already inside every gun's reach
            game.SpawnHeavy(1, 14f, 206f);
            float core = game.CoreHealth, time = 0f, smallDone = -1f, heavyDone = -1f, halfDone = -1f;
            while (time < 90f && (smallDone < 0f || heavyDone < 0f))
            {
                game.Tick(Dt);
                time += Dt;
                int small = 0, heavy = 0;
                foreach (var e in game.Enemies)
                    if (!e.Dead)
                    {
                        if (e.Kind.Armor > 0f) heavy++;
                        else small++;
                    }
                if (small <= 20 && halfDone < 0f) halfDone = time;
                if (small == 0 && smallDone < 0f) smallDone = time;
                if (heavy == 0 && heavyDone < 0f) heavyDone = time;
            }
            Debug.Log($"[CitadelTest] crowd benchmark, sharing fire {(smart ? "ON " : "OFF")}: half of the small dead in {Done(halfDone)}, all 40 in {Done(smallDone)}, heavy dead in {Done(heavyDone)}, " +
                      $"core lost {core - game.CoreHealth:0}, shots {TotalShots(game) - shotsBefore}");
            game.KillAllEnemies();
            Simulate(game, 0.5f);
            turrets.SmartTargeting = true;
            turrets.WallsBlockShots = true;
            game.RepairCore();
        }

        static string Done(float t) => t < 0f ? "not within 90 s" : $"{t:0.0} s";

        static int TotalShots(CitadelGame game)
        {
            int n = 0;
            foreach (var s in game.Turrets.Stats.Values)
                n += s.Shots;
            return n;
        }

        static void Survivors(CitadelGame game)
        {
            foreach (var e in game.Enemies)
                if (!e.Dead)
                    Debug.Log($"[CitadelTest]   alive {e.Kind.Name} at ({e.Position.x:0.0}, {e.Position.z:0.0}), {e.CitadelDistance:0.0} m from walls, hp {e.Health:0}: {game.Turrets.Explain(e, game.Model)}");
        }

        static void Log(CitadelGame game, string stage) =>
            Debug.Log($"[CitadelTest] {stage}: metal {game.Metal}, core {game.CoreHealth:0}/{game.CoreMaxHealth:0}, kills {game.Kills}, alive {game.EnemyCount}, jobs {game.Jobs.Count}, gameOver {game.GameOver}");

        static void Shot(string dir, string name, float yaw, float pitch, float distance, Vector3? pivot = null, int width = 1600, int height = 900)
        {
            if (dir == null)
                return;
            Directory.CreateDirectory(dir);
            var cam = Camera.main;
            cam.GetComponent<OrbitCamera>().SetView(yaw, pitch, distance, pivot ?? Vector3.up * 3f);
            Render(cam, Path.Combine(dir, name + ".png"), width, height);
        }

        static void Render(Camera cam, string file, int width, int height)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(file, tex.EncodeToPNG());
            cam.targetTexture = null;
            RenderTexture.active = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
        }
    }
}
