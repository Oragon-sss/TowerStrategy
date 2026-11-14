using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using TowerStrategy.Citadel;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace TowerStrategy.EditorTools
{
    // Plays the whole slice (eight waves) without a human, for balance: a scripted "player" follows a build plan,
    // building the next step as soon as it can afford it. Several players are compared:
    //   Idle     - never builds anything: the start alone must lose, otherwise building does not matter;
    //   Towers   - a sensible player with towers, guns, modules and keep levels, no walls;
    //   Fortress - the same plus a ring of walls once the keep is level 3.
    // Writes a report with keep health, metal and losses at the end of every wave.
    // Batch mode: -executeMethod TowerStrategy.EditorTools.BalanceSimulator.RunFromCommandLine
    //             -balanceOut <report.md> [-balanceOnly Idle|Towers|Fortress] [-balanceSeed 7]
    public static class BalanceSimulator
    {
        const float Dt = 1f / 30f;
        const float TimeLimit = 2400f;

        sealed class Step
        {
            public string Name;
            public Func<CitadelGame, bool> Done;    // already true: skip it
            public Func<CitadelGame, bool> Ready;   // can be done now apart from the metal
            public Func<CitadelGame, int> Cost;
            public Func<CitadelGame, bool> Do;
        }

        public static void RunFromCommandLine()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string Arg(string name, string fallback)
                {
                    int i = Array.IndexOf(args, name);
                    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
                }
                string output = Arg("-balanceOut", "balance.md");
                string only = Arg("-balanceOnly", null);
                int seed = int.Parse(Arg("-balanceSeed", "7"));
                var report = new StringBuilder();
                report.AppendLine($"# Баланс: 8 волн, сид {seed}\n");
                foreach (var (name, plan) in Players())
                    if (only == null || only == name)
                        Play(name, plan, seed, report);
                File.WriteAllText(output, report.ToString());
                Debug.Log("[Balance] report written to " + output);
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        static IEnumerable<(string, List<Step>)> Players()
        {
            yield return ("Idle", new List<Step>());
            yield return ("Towers", Plan(false));
            yield return ("Fortress", Plan(true));
        }

        // A sensible order: guns on all sides first, a repair bay, air defence before the first flyers, the keep
        // to level 3 for taller towers and a second module, a heavy cannon before the first rams, then height.
        static List<Step> Plan(bool walls)
        {
            var p = new List<Step>
            {
                Tower(0.5f, 9.5f), Gun(0.5f, 9.5f, ModuleType.Autocannon),
                Tower(0.5f, -9.5f), Gun(0.5f, -9.5f, ModuleType.Minigun),
                Module(StructureKind.RepairBay, 0f, -4f, false),
                Tower(7.5f, 7.5f), Gun(7.5f, 7.5f, ModuleType.AirDefense),
                Keep(3),
                Tower(-7.5f, -7.5f), Gun(-7.5f, -7.5f, ModuleType.Autocannon),
                Tower(7.5f, -7.5f), Gun(7.5f, -7.5f, ModuleType.HeavyCannon),
                Module(StructureKind.Workshop, 0f, 4f, true),
                Level(6.5f, 0.5f, 2), Level(0.5f, 9.5f, 2), Level(0.5f, -9.5f, 2), Level(-6.5f, 0.5f, 2),
            };
            if (walls)
                p.AddRange(new[]
                {
                    Wall(-12.5f, -12.5f, 12.5f, -12.5f), Wall(12.5f, -12.5f, 12.5f, 12.5f),
                    Wall(12.5f, 12.5f, -12.5f, 12.5f), Wall(-12.5f, 12.5f, -12.5f, -12.5f),
                });
            p.AddRange(new[]
            {
                Tower(-7.5f, 7.5f), Gun(-7.5f, 7.5f, ModuleType.HeavyCannon),
                Tower(-11.5f, 0.5f), Gun(-11.5f, 0.5f, ModuleType.AirDefense),
                Keep(4),
                Level(6.5f, 0.5f, 3), Level(0.5f, 9.5f, 3), Level(0.5f, -9.5f, 3), Level(-6.5f, 0.5f, 3),
                Level(7.5f, -7.5f, 2), Level(-7.5f, 7.5f, 2), Level(-7.5f, -7.5f, 2),
                Tower(14.5f, -6.5f), Gun(14.5f, -6.5f, ModuleType.Minigun),
                Tower(-14.5f, 6.5f), Gun(-14.5f, 6.5f, ModuleType.Minigun),
            });
            return p;
        }

        static int C(float world) => Fortress.ToCell(world);
        static Structure TowerAt(CitadelGame g, float x, float z) => g.Fortress.At(new Vector3(x, 0f, z)) is { Kind: StructureKind.Tower } s ? s : null;
        static bool Idle(CitadelGame g, Structure s) => s != null && s.Built && !g.Construction.IsBusy(s);

        static Step Tower(float x, float z) => new()
        {
            Name = $"башня ({x}, {z})",
            Done = g => TowerAt(g, x, z) != null,
            Ready = g => g.CanBuildTower(C(x), C(z), out _, out _),
            Cost = g => Fortress.TowerCost(1),
            Do = g => g.TryBuildTower(C(x), C(z), out _),
        };

        static Step Level(float x, float z, int level) => new()
        {
            Name = $"этаж {level} ({x}, {z})",
            Done = g => TowerAt(g, x, z) is { } s && s.Levels >= level,
            Ready = g => TowerAt(g, x, z) is { } s && Idle(g, s) && s.Levels == level - 1 && level <= g.Fortress.MaxTowerLevels,
            Cost = g => Fortress.TowerCost(level),
            Do = g => g.TryBuildTower(C(x), C(z), out _),
        };

        static Step Gun(float x, float z, ModuleType type) => new()
        {
            Name = $"{Fortress.GunName(type)} ({x}, {z})",
            Done = g => TowerAt(g, x, z) is { } s && s.Gun != ModuleType.None,
            Ready = g => TowerAt(g, x, z) is { } s && Idle(g, s),
            Cost = g => Fortress.GunCost(type),
            Do = g => g.TryBuildGun(TowerAt(g, x, z), type, out _),
        };

        static Step Module(StructureKind kind, float x, float z, bool rotated) => new()
        {
            Name = Fortress.KindName(kind),
            Done = g => g.Fortress.At(new Vector3(x, 0f, z)) is { } s && s.Kind == kind,
            Ready = g => g.CanBuildModule(kind, C(x), C(z), rotated, out _, out _),
            Cost = g => Fortress.ModuleCost(kind),
            Do = g => g.TryBuildModule(kind, C(x), C(z), rotated, out _),
        };

        static Step Keep(int level) => new()
        {
            Name = $"донжон {level}",
            Done = g => g.Fortress.Keep.Levels >= level,
            Ready = g => g.Fortress.Keep.Levels == level - 1 && !g.Construction.IsBusy(g.Fortress.Keep),
            Cost = g => Fortress.KeepCost(level),
            Do = g => g.TryRaiseKeep(out _),
        };

        static Step Wall(float x0, float z0, float x1, float z1)
        {
            var a = new Vector2Int(C(x0), C(z0));
            var b = new Vector2Int(C(x1), C(z1));
            return new Step
            {
                Name = $"стена ({x0}, {z0}) - ({x1}, {z1})",
                Done = g => { g.CanBuildWall(a, b, out _, out var cells); return cells.Count == 0; },
                Ready = g => g.CanBuildWall(a, b, out _, out _),
                Cost = g => g.CanBuildWall(a, b, out _, out var cells) ? cells.Count * Fortress.WallCost : 0,
                Do = g => g.TryBuildWall(a, b, out _),
            };
        }

        static void Play(string name, List<Step> plan, int seed, StringBuilder report)
        {
            Combat.WeaponSounds.Muted = true;   // tests run in the background and must stay silent
            AudioListener.volume = 0f;
            ArenaBuilder.Build();
            var game = Object.FindAnyObjectByType<CitadelGame>() ?? throw new InvalidOperationException("CitadelGame not in scene");
            game.WaveSeed = seed;
            game.Init();
            UnityEngine.Random.InitState(seed);

            report.AppendLine($"## {name}\n");
            report.AppendLine("| Волна | Конец, с | Донжон | Металл | Убито | Потеряно построек | Построек | Жуков осталось |");
            report.AppendLine("|---|---|---|---|---|---|---|---|");
            var log = new List<string>();
            var watch = Stopwatch.StartNew();
            float time = 0f, nextAct = 0f;
            int built = 0, peak = 0;
            bool wasActive = false;
            while (time < TimeLimit && !game.GameOver && !game.Victory)
            {
                game.Tick(Dt);
                time += Dt;
                peak = Mathf.Max(peak, game.EnemyCount);
                if (time >= nextAct)
                {
                    // The plan is a list of things that should stand, most important first. Take the first one
                    // that is missing (never built yet, or destroyed since): build it if it can be built and paid
                    // for; if it only lacks metal, save up for it; if it cannot be built yet, look further down.
                    nextAct = time + 0.25f;
                    foreach (var s in plan)
                    {
                        if (s.Done(game) || !s.Ready(game))
                            continue;
                        int cost = s.Cost(game);
                        if (game.Metal >= cost && s.Do(game))
                        {
                            built++;
                            log.Add($"{time:0} с (волна {game.WaveNumber}): {s.Name} за {cost}");
                        }
                        break;
                    }
                }
                if (wasActive && !game.WaveActive)
                    Row(report, game, time);
                wasActive = game.WaveActive;
            }
            if (game.GameOver)
                Row(report, game, time);
            var keep = game.Fortress.Keep;
            string result = game.Victory ? "**ПОБЕДА**" : game.GameOver ? $"**поражение на волне {game.WaveNumber}**" : "не закончилось за отведённое время";
            if (game.Stragglers > 0)
                result += $" (после последней волны так и не дошли {game.Stragglers} жуков)";
            report.AppendLine($"\n{result}. Донжон {keep.Health:0}/{keep.MaxHealth:0}, уровень {keep.Levels}; металл в конце {game.Metal}; " +
                              $"построено и отстроено {built} раз; пик жуков одновременно {peak}; " +
                              $"симуляция {time:0} с игры за {watch.Elapsed.TotalSeconds:0} с реального времени.\n");
            if (log.Count > 0)
            {
                report.AppendLine("<details><summary>Стройка</summary>\n");
                foreach (var line in log)
                    report.AppendLine("- " + line);
                report.AppendLine("\n</details>\n");
            }
            if (game.StragglerLog.Count > 0)
            {
                report.AppendLine("Застряли после волны:\n");
                foreach (var line in game.StragglerLog)
                    report.AppendLine("- " + line);
                report.AppendLine();
            }
            Debug.Log($"[Balance] {name}: {result.Replace("*", "")}, keep {keep.Health:0}/{keep.MaxHealth:0}, builds {built}, {watch.Elapsed.TotalSeconds:0} s real");
        }

        static void Row(StringBuilder report, CitadelGame game, float time)
        {
            var keep = game.Fortress.Keep;
            report.AppendLine($"| {game.WaveNumber} | {time:0} | {keep.Health:0}/{keep.MaxHealth:0} | {game.Metal} | {game.Kills} | {game.StructuresLost} | {game.Fortress.Structures.Count} | {game.EnemyCount} |");
        }
    }
}
