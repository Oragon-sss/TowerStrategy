using System;
using System.Collections.Generic;
using TowerStrategy.Citadel;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TowerStrategy.EditorTools
{
    // Runs the real Play mode for a few seconds and builds through the game's own API. Catches what the
    // edit-mode smoke test cannot: in Play mode Destroy is deferred to the end of the frame, Awake/Start/Update
    // run for real, and any exception shows up in the console.
    // Batch mode: -executeMethod TowerStrategy.EditorTools.PlayModeSmokeTest.RunFromCommandLine
    public static class PlayModeSmokeTest
    {
        const string Flag = "TowerStrategy.PlayModeSmokeTest";
        static readonly List<string> errors = new();
        static double started;
        static int step;
        static float stepTime;
        static int wallsExpected;
        static bool sawPartial;

        public static void RunFromCommandLine()
        {
            SessionState.SetBool(Flag, true);
            Combat.WeaponSounds.Muted = true;   // tests run in the background and must stay silent
            AudioListener.volume = 0f;
            EditorSceneManager.OpenScene("Assets/_Project/Scenes/Arena.unity");
            Hook();
            EditorApplication.EnterPlaymode();
        }

        // Survives a domain reload on entering Play mode, if the project has it enabled.
        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(Flag, false))
                return;
            started = EditorApplication.timeSinceStartup;
            step = 0;
            sawPartial = false;
            errors.Clear();
            Application.logMessageReceived -= OnLog;
            Application.logMessageReceived += OnLog;
            EditorApplication.update -= Update;
            EditorApplication.update += Update;
        }

        static void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                errors.Add(message + "\n" + stack);
        }

        static void Update()
        {
            if (EditorApplication.timeSinceStartup - started > 120.0)
                Finish(false, "timed out");
            if (!EditorApplication.isPlaying)
                return;
            Combat.WeaponSounds.Muted = true;
            AudioListener.volume = 0f;
            var game = Object.FindAnyObjectByType<CitadelGame>();
            if (game == null || game.Fortress == null)
                return;
            var f = game.Fortress;
            switch (step)
            {
                case 0:
                    Time.timeScale = 4f;
                    game.AutoWaves = false;
                    game.AddMetal(5000);
                    // A long wall with a bend, a tower built against it afterwards, a gun and a module: every kind
                    // of job, with wall spans being rebuilt while their posts are still holograms.
                    var stroke = Fortress.WallLine(new Vector2Int(Fortress.ToCell(-8.5f), Fortress.ToCell(7.5f)), new Vector2Int(Fortress.ToCell(1.5f), Fortress.ToCell(9.5f)));
                    stroke.AddRange(Fortress.WallLine(new Vector2Int(Fortress.ToCell(1.5f), Fortress.ToCell(9.5f)), new Vector2Int(Fortress.ToCell(7.5f), Fortress.ToCell(5.5f))));
                    Check(game.TryBuildWallPath(stroke, out var msg), "wall stroke: " + msg);
                    wallsExpected = Count(f, StructureKind.Wall);
                    Check(game.TryBuildTower(Fortress.ToCell(-10.5f), Fortress.ToCell(7.5f), out msg), "tower beside the wall: " + msg);
                    Check(game.TryBuildTower(Fortress.ToCell(8.5f), Fortress.ToCell(-8.5f), out msg), "tower for the air defence: " + msg);
                    Check(game.TryBuildModule(StructureKind.RepairBay, Fortress.ToCell(0f), Fortress.ToCell(-4f), false, out msg), "repair bay: " + msg);
                    Next();
                    break;
                case 1:
                    if (!sawPartial)
                    {
                        int standing = 0;
                        foreach (var w in f.Structures)
                            if (w.Kind == StructureKind.Wall && w.Built)
                                standing++;
                        sawPartial = standing > 0 && standing < wallsExpected;
                    }
                    if (game.Jobs.Count > 0 && Time.time - stepTime < 60f)
                        break;
                    Check(sawPartial, "the wall never stood partly built: it should rise metre by metre");
                    int built = 0;
                    foreach (var s in f.Structures)
                        if (s.Kind == StructureKind.Wall && s.Built)
                            built++;
                    Check(game.Jobs.Count == 0, $"build queue stuck with {game.Jobs.Count} jobs");
                    Check(built == wallsExpected && built > 15, $"walls finished {built} of {wallsExpected}");
                    Check(game.TryBuildGun(f.At(new Vector3(-10.5f, 0f, 7.5f)), ModuleType.Autocannon, out var gunMsg), "gun on the new tower: " + gunMsg);
                    Check(game.TryBuildGun(f.At(new Vector3(8.5f, 0f, -8.5f)), ModuleType.AirDefense, out gunMsg), "air defence on its tower: " + gunMsg);
                    game.SpawnSmall(12, 30f, 270f);
                    Next();
                    break;
                case 2:
                    if ((game.Jobs.Count > 0 || game.EnemyCount > 0) && Time.time - stepTime < 40f)
                        break;
                    // A bug or two may end up behind the keep, out of sight of the two guns: that is layout, not a fault.
                    Check(game.Jobs.Count == 0 && game.Kills >= 9, $"battle: jobs {game.Jobs.Count}, bugs left {game.EnemyCount}, kills {game.Kills}");
                    game.KillAllEnemies();
                    // A swarm of flyers once the air defence stands: missiles, proximity bursts, fragments.
                    game.SpawnFlying(8, 45f, 135f);
                    Next();
                    break;
                case 3:
                    if (game.EnemyCount > 0 && Time.time - stepTime < 40f)
                        break;
                    var missiles = game.Turrets.Missiles;
                    Check(missiles.Launched > 0 && missiles.Bursts > 0, $"air defence: launched {missiles.Launched}, bursts {missiles.Bursts}");
                    Finish(errors.Count == 0, errors.Count == 0 ? $"walls {wallsExpected} m built, {game.Kills} bugs killed, {missiles.Launched} missiles, {missiles.Bursts} bursts, no errors" : $"{errors.Count} console errors, first: {errors[0]}");
                    break;
            }
        }

        static void Next()
        {
            step++;
            stepTime = Time.time;
        }

        static void Check(bool ok, string what)
        {
            if (!ok)
                errors.Add("check failed: " + what);
        }

        static int Count(Fortress f, StructureKind kind)
        {
            int n = 0;
            foreach (var s in f.Structures)
                if (s.Kind == kind)
                    n++;
            return n;
        }

        static void Finish(bool ok, string detail)
        {
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Update;
            Debug.Log($"[PlayModeTest] {(ok ? "OK  " : "FAIL")} {detail}");
            EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
