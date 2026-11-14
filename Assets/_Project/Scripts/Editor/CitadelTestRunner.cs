using System;
using System.IO;
using System.Reflection;
using TowerStrategy.CameraControl;
using TowerStrategy.Citadel;
using TowerStrategy.Combat;
using TowerStrategy.Enemies;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TowerStrategy.EditorTools
{
    // Smoke test of the playable build without entering Play mode: rebuilds the arena, drives CitadelGame.Tick,
    // builds a fortress through the same API the player uses, fights, checks the rules and renders screenshots.
    // Batch mode: -executeMethod TowerStrategy.EditorTools.CitadelTestRunner.RunFromCommandLine -citadelShots <dir>
    public static class CitadelTestRunner
    {
        const float Dt = 1f / 30f;
        static readonly ModuleType[] Guns = { ModuleType.Minigun, ModuleType.Autocannon, ModuleType.HeavyCannon };
        static readonly ModuleType[] AllGuns = { ModuleType.Minigun, ModuleType.Autocannon, ModuleType.HeavyCannon, ModuleType.AirDefense };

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

        static void Run(string shots)
        {
            Combat.WeaponSounds.Muted = true;   // tests run in the background and must stay silent
            AudioListener.volume = 0f;
            ArenaBuilder.Build();
            CheckAimGeometry();
            CheckDiagonalWalls();
            GunShowcase(shots);
            var game = Object.FindAnyObjectByType<CitadelGame>() ?? throw new InvalidOperationException("CitadelGame not in scene");
            game.StartTowers = 1;   // these tests were laid out around the single west tower
            game.Init();
            WavesTest(game);
            game.AutoWaves = false;
            game.AddMetal(20000);
            var f = game.Fortress;
            var sounds = (WeaponSounds)typeof(CitadelGame).GetField("sounds", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
            Expect(sounds.Autocannon.Length == 5 && sounds.HeavyCannon.Length == 5 && sounds.MinigunLoop != null && sounds.MinigunStop != null,
                "weapon sounds assigned", $"autocannon {sounds.Autocannon.Length}, heavy {sounds.HeavyCannon.Length}");

            // Building rules.
            var west = At(f, -6.5f, 0.5f);
            Expect(west != null && west.Kind == StructureKind.Tower && west.GunBuilt, "starting tower with a minigun", "");
            Expect(!game.TryBuildTower(C(30f), C(0f), out var msg), "no building outside the territory", msg);
            Expect(!game.TryBuildTower(C(0.5f), C(0.5f), out msg), "the keep's ground is taken", msg);
            Expect(!game.TryBuildTower(C(-6.5f), C(0.5f), out msg), "towers limited by keep level", msg);
            Expect(game.TryRaiseKeep(out msg), "raise the keep to 3", msg);
            Tower(game, 7.5f, 0.5f);
            Tower(game, 0.5f, 8.5f);
            Tower(game, 0.5f, -8.5f);
            FinishJobs(game);
            Expect(f.Keep.Levels == 3 && Mathf.Approximately(f.TerritoryRadius, 20f), "keep level 3 widens the territory", $"{f.TerritoryRadius} m");
            Gun(game, At(f, 7.5f, 0.5f), ModuleType.Autocannon);
            Gun(game, At(f, 0.5f, 8.5f), ModuleType.HeavyCannon);
            Gun(game, At(f, 0.5f, -8.5f), ModuleType.Minigun);
            Expect(game.TryBuildTower(C(-6.5f), C(0.5f), out msg), "second storey under the starting gun", msg);
            FinishJobs(game);
            Expect(west.Levels == 2 && At(f, 7.5f, 0.5f).GunBuilt && game.Jobs.Count == 0, "towers and guns finished", $"west tower {west.Levels} storeys");
            float gunY = game.GunRig(At(f, 7.5f, 0.5f)).Root.transform.position.y;
            Expect(Mathf.Abs(gunY - (Fortress.LevelHeight + CitadelParts.PlatformHeight)) < 0.01f, "a gun stands on the roof of a newly built tower", $"gun at {gunY:0.00} m");
            Expect(Mathf.Approximately(game.Dressing.MarkedRadius, f.TerritoryRadius) && game.Dressing.Pipes == 4,
                "beacons mark the territory edge, every finished tower has an energy pipe", $"marked {game.Dressing.MarkedRadius} m, pipes {game.Dressing.Pipes}");
            Log(game, "built");
            Shot(shots, "01_fortress", 35f, 30f, 48f);

            CheckCover(game, west);
            GradualWallTest(game);
            BugInTheWayTest(game);
            ModuleTest(game, west, shots);
            NewBugsTest(game, shots);
            AirDefenseTest(game, shots);
            RolesTest(game);
            CrowdBenchmark(game, false);
            CrowdBenchmark(game, true);

            game.SpawnSmall(30);
            game.SpawnHeavy(2);
            Simulate(game, 16f);
            Shot(shots, "02b_battle", 20f, 26f, 60f);
            Simulate(game, 50f);
            Log(game, "battle 66s");
            Survivors(game);

            WallTest(game, shots);
            DefeatTest(game, shots);
            ReportAim(game);
        }

        static int C(float world) => Fortress.ToCell(world);
        static Structure At(Fortress f, float x, float z) => f.At(new Vector3(x, 0f, z));

        static void Tower(CitadelGame game, float x, float z) =>
            Expect(game.TryBuildTower(C(x), C(z), out var msg), $"tower at {x},{z}", msg);

        static void Gun(CitadelGame game, Structure tower, ModuleType type) =>
            Expect(game.TryBuildGun(tower, type, out var msg), $"{type} on tower {tower?.Id}", msg);

        // The keep is taller than the west tower: bugs right behind the keep are out of its gun's sight.
        static void CheckCover(CitadelGame game, Structure tower)
        {
            var cover = game.Turrets.Cover;
            cover.Rebuild(game.Fortress);
            Vector3 pivot = tower.Center + Vector3.up * (tower.Top + CitadelParts.PlatformHeight + CitadelParts.PivotHeight(ModuleType.Minigun));
            Expect(cover.Blocked(pivot, new Vector3(5f, 0.7f, 0.5f), tower.Id), "keep hides a bug behind it", "");
            Expect(!cover.Blocked(pivot, new Vector3(-22f, 0.7f, 0.5f), tower.Id), "open ground in front is visible", "");
            Expect(cover.Blocked(pivot, new Vector3(-8.6f, 0.7f, 0.5f), tower.Id), "own roof hides the foot of the tower", "");
        }

        // The same crowd (40 small bugs and one heavy, same seed) against the same fortress, with fire shared out
        // between the guns and without it. Cover is switched off here so only the choice of targets differs.
        static void CrowdBenchmark(CitadelGame game, bool smart)
        {
            var turrets = game.Turrets;
            game.KillAllEnemies();
            Simulate(game, 0.5f);
            turrets.SmartTargeting = smart;
            turrets.WallsBlockShots = false;
            game.RepairKeep();
            int shotsBefore = TotalShots(game);
            UnityEngine.Random.InitState(4242);
            game.SpawnSmall(40, 14f, 200f);
            game.SpawnHeavy(1, 16f, 206f);
            float keep = game.Fortress.Keep.Health, time = 0f, smallDone = -1f, heavyDone = -1f, halfDone = -1f;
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
            Debug.Log($"[CitadelTest] crowd benchmark, sharing fire {(smart ? "ON " : "OFF")}: half of the small dead in {Done(halfDone)}, all 40 in {Done(smallDone)}, " +
                      $"heavy dead in {Done(heavyDone)}, keep lost {keep - game.Fortress.Keep.Health:0}, shots {TotalShots(game) - shotsBefore}");
            game.KillAllEnemies();
            Simulate(game, 0.5f);
            turrets.SmartTargeting = true;
            turrets.WallsBlockShots = true;
            game.RepairKeep();
        }

        // A wall rises metre by metre, and drawing alongside something built does not add a second layer.
        static void GradualWallTest(CitadelGame game)
        {
            var f = game.Fortress;
            var from = new Vector2Int(C(-12.5f), C(-13.5f));
            var to = new Vector2Int(C(1.5f), C(-13.5f));
            Expect(game.TryBuildWall(from, to, out var msg), "a 15 m wall", msg);
            Simulate(game, 3f);
            int done = 0, total = 0;
            foreach (var c in Fortress.WallLine(from, to))
            {
                total++;
                if (f.At(c.x, c.y) is { Built: true })
                    done++;
            }
            Expect(done > 2 && done < total - 2, "the wall rises metre by metre, not all at once", $"{done} of {total} m standing half-way");
            FinishJobs(game);

            // A stroke right beside it, then away from it: only the joining metres are added next to the old wall.
            var beside = Fortress.WallLine(new Vector2Int(C(-12.5f), C(-12.5f)), new Vector2Int(C(-2.5f), C(-12.5f)));
            beside.AddRange(Fortress.WallLine(new Vector2Int(C(-2.5f), C(-11.5f)), new Vector2Int(C(-2.5f), C(-9.5f))));
            Expect(game.CanBuildWallPath(beside, out msg, out var kept), "a stroke alongside an existing wall", msg);
            int second = 0;
            foreach (var c in kept)
                if (c.y == C(-12.5f))
                    second++;
            Expect(second <= 2, "no second layer beside an existing wall", $"{second} of 11 metres of the parallel run kept, {kept.Count} in all");

            foreach (var c in Fortress.WallLine(from, to))
                Expect(game.TryDemolish(f.At(c.x, c.y), out msg), "clear the test wall", msg);
        }

        // Building waits for its drone, and a hologram does not become real while a bug stands in it.
        static void BugInTheWayTest(CitadelGame game)
        {
            var f = game.Fortress;
            game.GunsEnabled = false;
            game.SpawnSmall(3, 9f, 135f);   // from the south-east, where nothing is built
            Simulate(game, 7f);
            Expect(game.EnemyCount == 3 && game.Enemies[0].Attacking, "bugs reached the keep and stand gnawing at it", $"{game.EnemyCount} bugs");
            Vector3 bug = game.Enemies[0].Position;
            var spot = new Vector2Int(C(bug.x), C(bug.z));
            Expect(game.TryBuildWall(spot, spot, out var msg), "a wall may be planned on top of a bug", msg);
            var tower = f.At(bug);
            Simulate(game, 12f);
            Expect(!tower.Built && game.Jobs.Count == 1 && game.Jobs[0].Blocked && game.Enemies[0].Attacking,
                "the wall does not rise while a bug stands in it, and the bug ignores the hologram", $"progress {game.Jobs[0].Progress:0.00}");
            game.KillAllEnemies();
            FinishJobs(game);
            Expect(tower.Built, "the wall rises once the bug is gone", "");
            game.GunsEnabled = true;
            game.RepairKeep();
            Expect(game.TryDemolish(tower, out msg), "clear the test wall metre", msg);

            // The drone has to fly out first: a job far from the keep does not move in its first half second.
            Expect(game.TryBuildTower(C(-14.5f), C(-10.5f), out msg), "a tower far from the keep", msg);
            Simulate(game, 0.5f);
            Expect(game.Jobs[0].Progress < 0.01f && !game.Jobs[0].Attended, "building waits for the drone to arrive", $"progress {game.Jobs[0].Progress:0.00}");
            FinishJobs(game);
            Expect(game.TryDemolish(f.At(new Vector3(-14.5f, 0f, -10.5f)), out msg), "clear the far tower", msg);
            foreach (var st in f.Structures)   // the bugs gnawed at whatever was nearest
                game.Repair(st, st.MaxHealth);
        }

        // The wave director: a countdown first, calling the wave early pays, the wave brings what the plan says,
        // and clearing it pays the bonus and starts the pause.
        static void WavesTest(CitadelGame game)
        {
            game.WaveSeed = 5;
            Expect(!game.WaveActive && game.WaveNumber == 0 && Mathf.Approximately(game.Countdown, CitadelGame.FirstPrepTime),
                "the game opens with a countdown to wave 1", $"{game.Countdown:0} s");
            Simulate(game, 10f);
            Expect(game.Countdown < CitadelGame.FirstPrepTime - 9f && game.EnemyCount == 0, "the countdown runs and no bugs come yet", $"{game.Countdown:0.0} s left");
            int metal = game.Metal, early = game.EarlyCallBonus;
            Expect(game.CallNextWave(out _) && game.Metal == metal + early && early >= 90, "calling the wave early pays for the seconds saved", $"+{early} metal");
            Simulate(game, 0.2f);
            Expect(game.WaveActive && game.WaveNumber == 1, "wave 1 starts", "");
            Simulate(game, 8f);
            Expect(game.EnemyCount == 18 && game.BugsLeftToSpawn == 0, "wave 1 brings its 18 small bugs", $"{game.EnemyCount} on the field");
            metal = game.Metal;
            game.KillAllEnemies();
            Simulate(game, 0.5f);
            int earned = game.Metal - metal;
            Expect(!game.WaveActive && earned == 18 * 3 + CitadelGame.ClearBonus(1) && Mathf.Abs(game.Countdown - CitadelGame.PauseTime) < 1f,
                "clearing the wave pays for the kills and the bonus, and the pause begins", $"+{earned} metal, {game.Countdown:0} s to wave 2");
            Expect(CitadelGame.Plan.Length == CitadelGame.WaveCount, "eight waves are planned", "");
        }

        // What each kind of bug goes for.
        static void RolesTest(CitadelGame game)
        {
            var f = game.Fortress;
            game.KillAllEnemies();
            Simulate(game, 0.5f);
            game.GunsEnabled = false;
            UnityEngine.Random.InitState(31);

            // Climbers: a long wall across the way from the south (walking round its end would take longer than
            // going over). Medium bugs climb it and leave it standing.
            var from = new Vector2Int(C(-14.5f), C(-13.5f));
            var to = new Vector2Int(C(14.5f), C(-13.5f));
            Expect(game.TryBuildWall(from, to, out var msg), "a wall in the way of the medium bugs", msg);
            FinishJobs(game);
            int walls = Count(f, StructureKind.Wall);
            game.SpawnMedium(3, 22f, 180f);
            bool onTop = false;
            for (float t = 0f; t < 20f; t += Dt)
            {
                game.Tick(Dt);
                foreach (var e in game.Enemies)
                    onTop |= e.Position.y > 2f;
            }
            int crossed = 0;
            foreach (var e in game.Enemies)
                if (e.Position.z > -12f && e.Position.y < 0.1f)
                    crossed++;
            Expect(onTop && crossed >= 2 && Count(f, StructureKind.Wall) == walls, "medium bugs climb over a wall and leave it standing",
                $"{crossed} of 3 across, wall intact");
            game.KillAllEnemies();
            Simulate(game, 0.5f);

            // Rams: a heavy bug makes for the nearest wall or tower and batters it down.
            game.SpawnHeavy(1, 22f, 180f);
            float waited = 0f;
            while (waited < 60f && Count(f, StructureKind.Wall) == walls)
            {
                game.Tick(Dt);
                waited += Dt;
            }
            Expect(Count(f, StructureKind.Wall) < walls, "a heavy bug rams down the wall in front of it", $"after {waited:0.0} s");
            game.KillAllEnemies();
            Simulate(game, 0.5f);
            foreach (var c in Fortress.WallLine(from, to))
                if (f.At(c.x, c.y) is { Kind: StructureKind.Wall } metre)
                    game.TryDemolish(metre, out _);

            // Harassers: flyers go for towers with guns, and a gun with flyers on its tower fires slower.
            game.SpawnFlying(5, 30f, 0f);
            Simulate(game, 12f);
            int onGuns = 0;
            foreach (var e in game.Enemies)
                if (e.Flight == FlightState.Attack && e.Target is { Kind: StructureKind.Tower, GunBuilt: true })
                    onGuns++;
            game.GunsEnabled = true;
            game.Tick(Dt);
            int jammed = 0;
            foreach (var st in f.Structures)
                if (st.Kind == StructureKind.Tower && st.GunBuilt)
                    jammed += game.Turrets.Jammers(st);
            Expect(onGuns >= 3 && jammed == onGuns, "flyers go for towers with guns and get in the guns' way", $"{onGuns} of 5 on gun towers, {jammed} counted as jamming");

            // The heavy cannon leaves flyers alone.
            int HeavyShots() => game.Turrets.Stats.TryGetValue(ModuleType.HeavyCannon, out var hs) ? hs.Shots : 0;
            int before = HeavyShots();
            game.SpawnFlying(6, 40f, 0f);
            Simulate(game, 6f);
            Expect(HeavyShots() == before, "the heavy cannon does not shoot at flyers", $"{HeavyShots() - before} shots");
            game.KillAllEnemies();
            Simulate(game, 0.5f);
            foreach (var st in f.Structures)
                game.Repair(st, st.MaxHealth);
        }

        // Keep modules: they must grow from the keep, the keep level limits their number, the workshop adds a
        // build slot, repair drones mend damage, and a destroyed module takes its function with it.
        static void ModuleTest(CitadelGame game, Structure tower, string shots)
        {
            var f = game.Fortress;
            Expect(!game.TryBuildModule(StructureKind.RepairBay, C(-12f), C(-12f), false, out var msg), "a module cannot stand apart from the keep", msg);
            Expect(game.TryBuildModule(StructureKind.RepairBay, C(4f), C(0f), false, out msg), "repair bay against the keep's east side", msg);
            Expect(game.TryBuildModule(StructureKind.Workshop, C(0f), C(4f), true, out msg), "workshop (turned) against the keep's north side", msg);
            Expect(!game.TryBuildModule(StructureKind.RepairBay, C(-4f), C(-4f), false, out msg), "keep level 3 carries two modules", msg);
            FinishJobs(game);
            var bay = At(f, 4f, 0f);
            var workshop = At(f, 0f, 4f);
            Expect(bay.Built && workshop.Built && game.Construction.Parallel == 3 && game.Construction.Speed > 1.2f && game.RepairDrones == 2,
                "modules finished: three build slots, two repair drones", $"slots {game.Construction.Parallel}, speed x{game.Construction.Speed:0.00}");
            Shot(shots, "02_modules", 235f, 30f, 30f);
            Expect(game.Dressing.Junctions == 2, "modules are joined to the keep", $"junctions {game.Dressing.Junctions}");

            game.Damage(tower, 300f);
            game.Damage(f.Keep, 400f);
            float towerBefore = tower.Health, keepBefore = f.Keep.Health;
            Simulate(game, 12f);
            Expect(tower.Health >= tower.MaxHealth - 1f && f.Keep.Health > keepBefore + 100f, "repair drones mend the tower, then the keep",
                $"tower {towerBefore:0} -> {tower.Health:0}/{tower.MaxHealth:0}, keep {keepBefore:0} -> {f.Keep.Health:0}");

            game.Damage(workshop, 9999f);
            game.Damage(bay, 9999f);
            Simulate(game, 0.5f);
            Expect(workshop.Destroyed && bay.Destroyed && game.Construction.Parallel == 2 && game.RepairDrones == 0,
                "destroyed modules take their function with them", $"slots {game.Construction.Parallel}, repair drones {game.RepairDrones}");
            game.RepairKeep();
        }

        // Medium bugs walk and gnaw like the others. Flyers cross the territory in the air, dive at the nearest
        // structure and hold on: hanging on the side of a tower or the keep, or standing on the ground in front of a
        // wall. When their target falls they take off and look for another; the guns can shoot them in the air.
        // The missile launcher ignores bugs on the ground, fires at a swarm of flyers, its missiles burst next to
        // them without touching (proximity fuse) and one burst hurts several flyers; the tubes reload.
        static void AirDefenseTest(CitadelGame game, string shots)
        {
            var f = game.Fortress;
            game.KillAllEnemies();
            game.GunsEnabled = true;
            UnityEngine.Random.InitState(91);
            Tower(game, 9.5f, -9.5f);
            FinishJobs(game);
            var tower = At(f, 9.5f, -9.5f);
            Gun(game, tower, ModuleType.AirDefense);
            FinishJobs(game);
            var rig = game.GunRig(tower);
            var missiles = game.Turrets.Missiles;
            Expect(rig != null && rig.Tubes.Length == 6 && rig.Radar != null, "air defence built: six tubes and a radar", "");

            float radar0 = rig.Radar.localEulerAngles.y;
            game.SpawnSmall(8, 30f, 135f);
            Simulate(game, 6f);
            Expect(missiles.Launched == 0, "air defence ignores bugs on the ground", $"launched {missiles.Launched}");
            Expect(Mathf.Abs(Mathf.DeltaAngle(radar0, rig.Radar.localEulerAngles.y)) > 1f, "search radar turns", "");
            Simulate(game, 20f);
            game.KillAllEnemies();

            // A swarm of flyers coming in over the launcher's side of the fortress.
            game.SpawnFlying(12, 46f, 135f);
            bool shotFlight = false, shotBurst = false;
            int bursts = 0;
            for (float t = 0f; t < 22f; t += Dt)
            {
                game.Tick(Dt);
                if (!shotFlight && missiles.Flying >= 2)
                {
                    shotFlight = true;
                    Vector3 c = tower.Center + Vector3.up * 8f;
                    Close(shots, "06a_air_defence_launch", c + new Vector3(-12f, 2f, -14f), c + new Vector3(5f, 2f, -5f));
                }
                if (!shotBurst && missiles.Bursts > bursts && missiles.Bursts >= 3)
                {
                    shotBurst = true;
                    Shot(shots, "06b_air_defence_bursts", 330f, 18f, 44f, tower.Center + Vector3.up * 8f);
                }
                bursts = missiles.Bursts;
            }
            Debug.Log($"[CitadelTest] air defence: launched {missiles.Launched}, bursts {missiles.Bursts} (proximity {missiles.ProximityBursts}, " +
                      $"past target {missiles.PassBursts}, self-destruct {missiles.SelfDestructs}), bugs hit {missiles.BugsHit}, " +
                      $"bursts hitting 2+ {missiles.MultiHitBursts}, most in one burst {missiles.MaxHitsPerBurst}, kills {missiles.Kills}");
            Expect(missiles.Launched >= 4 && missiles.ProximityBursts > 0, "missiles fly and the proximity fuse bursts them next to flyers",
                $"launched {missiles.Launched}, proximity bursts {missiles.ProximityBursts}");
            Expect(missiles.MultiHitBursts > 0 && missiles.BugsHit > missiles.Bursts, "one burst hurts several flyers of the swarm",
                $"{missiles.MultiHitBursts} bursts hit 2+, {missiles.BugsHit} hits from {missiles.Bursts} bursts");
            Expect(missiles.Kills >= 4, "missiles kill flyers", $"kills {missiles.Kills}");
            Expect(game.Turrets.Stats[ModuleType.AirDefense].MaxLaunchError < 0.01f, "missiles leave the tubes along the launcher axis",
                $"{game.Turrets.Stats[ModuleType.AirDefense].MaxLaunchError:0.0000}°");

            game.KillAllEnemies();
            Simulate(game, 8f);
            int loaded = 0;
            foreach (var m in rig.Loaded)
                if (m.activeSelf)
                    loaded++;
            Expect(loaded == 6, "all six tubes reloaded", $"{loaded} loaded");
            foreach (var s in f.Structures)
                game.Repair(s, s.MaxHealth);
        }

        static void NewBugsTest(CitadelGame game, string shots)
        {
            var f = game.Fortress;
            game.KillAllEnemies();
            game.GunsEnabled = false;
            UnityEngine.Random.InitState(77);
            int towers = Count(f, StructureKind.Tower);
            void RepairAll()
            {
                foreach (var s in f.Structures)
                    game.Repair(s, s.MaxHealth);
            }

            game.SpawnMedium(3, 14f, 135f);
            game.SpawnFlying(6, 40f, 45f);
            // Close-ups of the first flyer to dive and to latch on.
            float waited = 0f;
            bool dived = false, latched = false;
            while (waited < 10.5f)
            {
                game.Tick(Dt);
                waited += Dt;
                foreach (var e in game.Enemies)
                {
                    if (!e.Kind.Flying)
                        continue;
                    Vector3 side = Vector3.Cross(Vector3.up, e.Facing).normalized;
                    if (!dived && e.Flight == FlightState.Dive && e.StateTime > 0.25f)
                    {
                        dived = true;
                        Close(shots, "05a_flyer_dive", e.AimPoint + side * 6f + Vector3.up * 0.5f, e.AimPoint);
                    }
                    if (!latched && e.Flight == FlightState.Latch && e.StateTime > 0.3f)
                    {
                        latched = true;
                        Close(shots, "05b_flyer_latch", e.Position + e.Landing.Normal * 4f + side * 3f + Vector3.up * 1f, e.AimPoint);
                    }
                }
            }
            int medium = 0, mediumGnawing = 0, clinging = 0, onFace = 0;
            foreach (var e in game.Enemies)
            {
                if (e.Kind.Flying)
                {
                    if (e.Flight != FlightState.Attack || !e.Landing.OnWall)
                        continue;
                    clinging++;
                    var s = e.Landing.Target;
                    Vector3 c = s.Center;
                    float face = Mathf.Abs(e.Landing.Normal.x) > 0.5f ? Mathf.Abs(e.Position.x - c.x) - s.SizeX * 0.5f : Mathf.Abs(e.Position.z - c.z) - s.SizeZ * 0.5f;
                    if (Mathf.Abs(face) < 0.3f && Mathf.Abs(e.Up.y) < 0.05f && e.Position.y > 0.9f && e.Position.y < s.Top)
                        onFace++;
                    Debug.Log($"[CitadelTest]   flyer on {s.Kind} {s.Id}: at ({e.Position.x:0.0}, {e.Position.y:0.0}, {e.Position.z:0.0}), up {e.Up}, face offset {face:0.00}");
                }
                else
                {
                    medium++;
                    if (e.Attacking)
                        mediumGnawing++;
                }
            }
            Expect(medium == 3 && mediumGnawing >= 2, "medium bugs reach the fortress and gnaw", $"{mediumGnawing} of {medium} gnawing");
            Expect(clinging >= 4 && onFace == clinging, "flyers dive in and hang on the sides of tall structures", $"{clinging} hanging, {onFace} on a face with their backs to the air");
            foreach (var e in game.Enemies)
                if (e.Kind.Flying && e.Flight == FlightState.Attack)
                {
                    Vector3 along = Vector3.Cross(Vector3.up, e.Landing.Normal);
                    Close(shots, "05c_flyer_cling", e.Position + e.Landing.Normal * 4.5f + along * 2.5f + Vector3.up * 1.2f, e.AimPoint);
                    break;
                }

            // A lone wall: flyers land on the ground in front of it; knocking it down sends them up again.
            game.KillAllEnemies();
            RepairAll();
            Wall(game, C(10.5f), C(-14.5f), C(12.5f), C(-14.5f));
            FinishJobs(game);
            var wall = At(f, 11.5f, -14.5f);
            EnemySystem.GunLure = 0f;   // here the flyers should take what is nearest, not go looking for guns
            game.SpawnFlying(4, 30f, 150f);
            Simulate(game, 9f);
            int grounded = 0;
            foreach (var e in game.Enemies)
                if (e.Flight == FlightState.Attack && !e.Landing.OnWall && e.Landing.Target.Kind == StructureKind.Wall && Mathf.Abs(e.Position.y) < 0.01f)
                    grounded++;
            Expect(grounded >= 2, "flyers land on the ground in front of a wall", $"{grounded} of {game.EnemyCount} standing at the wall");
            foreach (var e in game.Enemies)
                if (e.Flight == FlightState.Attack && !e.Landing.OnWall)
                {
                    Vector3 along = Vector3.Cross(Vector3.up, e.Landing.Normal);
                    Close(shots, "05d_flyers_at_wall", e.Position + e.Landing.Normal * 5f + along * 3f + Vector3.up * 2.5f, e.Position + Vector3.up * 0.6f);
                    break;
                }
            for (int x = 10; x <= 12; x++)
                if (At(f, x + 0.5f, -14.5f) is { } metre)
                    game.Damage(metre, 9999f);
            Simulate(game, 0.2f);
            int pushing = 0;
            foreach (var e in game.Enemies)
                if (e.Flight == FlightState.TakeOff && e.State == FlyerStates.TakeOffGround && Mathf.Abs(e.Position.y) < 0.01f)
                    pushing++;
            Expect(wall.Destroyed && pushing == game.EnemyCount, "flyers start the take-off clip and push off from the spot when their wall falls",
                $"{pushing} of {game.EnemyCount} crouching on the ground");
            Close(shots, "05e_flyers_takeoff_push", wall.Center + new Vector3(2.5f, 2f, -5f), wall.Center + new Vector3(0f, 0.5f, -1f));
            Simulate(game, 0.5f);
            Close(shots, "05f_flyers_takeoff_air", wall.Center + new Vector3(3f, 2.5f, -6f), wall.Center + new Vector3(0f, 1.5f, -2f));
            Simulate(game, 0.3f);
            int up = 0;
            foreach (var e in game.Enemies)
                if (e.Flight == FlightState.Cruise && e.State == FlyerStates.Fly && e.Position.y > 1.5f)
                    up++;
            Expect(up == game.EnemyCount, "then fly off", $"{up} of {game.EnemyCount} in the air and flying");
            Simulate(game, 10f);
            int again = 0;
            foreach (var e in game.Enemies)
                if (e.Flight == FlightState.Attack)
                    again++;
            Expect(again >= 2, "and land on another structure", $"{again} attacking again");
            EnemySystem.GunLure = 30f;

            // With the guns on, flyers are shot down in the air.
            game.KillAllEnemies();
            RepairAll();
            game.GunsEnabled = true;
            int kills = game.Kills;
            game.SpawnFlying(8, 60f, 300f);
            Simulate(game, 25f);
            Expect(game.Kills - kills >= 6, "the guns shoot flyers down", $"{game.Kills - kills} of 8 killed, {game.EnemyCount} left");
            Survivors(game);
            game.KillAllEnemies();
            Simulate(game, 0.5f);
            RepairAll();
            Expect(Count(f, StructureKind.Tower) == towers, "no tower was lost in the flyer test", $"{Count(f, StructureKind.Tower)} of {towers}");
        }

        // A closed ring: towers with miniguns on the four corners, walls between them.
        // 1. The corner towers stand out of the wall line, so their guns look along the wall and reach its foot.
        // 2. With the guns silent and one badly damaged metre on the east side, bugs from the east break through
        //    exactly there, and bugs from the north walk round to the breach instead of gnawing a second hole.
        static void WallTest(CitadelGame game, string shots)
        {
            var f = game.Fortress;
            game.KillAllEnemies();
            Simulate(game, 0.5f);
            int a = C(-12.5f), b = C(12.5f);
            var corners = new Structure[4];
            for (int i = 0; i < 4; i++)
                Tower(game, i < 2 ? 12.5f : -12.5f, i % 2 == 0 ? 12.5f : -12.5f);
            FinishJobs(game);
            for (int i = 0; i < 4; i++)
                Gun(game, corners[i] = At(f, i < 2 ? 12.5f : -12.5f, i % 2 == 0 ? 12.5f : -12.5f), ModuleType.Minigun);
            Wall(game, a, a, b, a);
            Wall(game, b, a, b, b);
            Wall(game, b, b, a, b);
            Wall(game, a, b, a, a);
            var stroke = new System.Collections.Generic.List<Vector2Int>();
            stroke.AddRange(Fortress.WallLine(new Vector2Int(C(-9.5f), C(-9.5f)), new Vector2Int(C(-5.5f), C(-10.5f))));
            stroke.AddRange(Fortress.WallLine(new Vector2Int(C(-5.5f), C(-10.5f)), new Vector2Int(C(-7.5f), C(-6.5f))));
            stroke.AddRange(Fortress.WallLine(new Vector2Int(C(-7.5f), C(-6.5f)), new Vector2Int(C(-7.5f), C(-10.5f))));
            Expect(game.TryBuildWallPath(stroke, out var strokeMsg), "a freehand wall stroke that bends and crosses itself", strokeMsg);
            FinishJobs(game);
            int strokeWalls = 0;
            foreach (var c in new System.Collections.Generic.HashSet<Vector2Int>(stroke))
                if (f.At(c.x, c.y) is { Kind: StructureKind.Wall, Built: true } piece)
                {
                    strokeWalls++;
                    game.TryDemolish(piece, out _);
                }
            Expect(strokeWalls >= 10 && game.Jobs.Count == 0, "the freehand wall is built in full", $"{strokeWalls} m");
            int walls = Count(f, StructureKind.Wall);
            Expect(game.Jobs.Count == 0 && walls == 88, "ring built: corner towers and walls between them", $"{walls} m of wall");
            Expect(float.IsFinite(game.Nav.Dist[C(40f), C(0.5f)]), "an enclosed keep is still reachable: through a wall", "");
            Shot(shots, "03_walls", 35f, 38f, 62f);
            Shot(shots, "03b_walls_close", 215f, 22f, 34f, new Vector3(4f, 3f, 4f));

            // Every metre of the east wall's foot must be in sight of the north-east or south-east corner gun.
            var cover = game.Turrets.Cover;
            cover.Rebuild(f);
            var minigun = WeaponStats.Get(ModuleType.Minigun);
            int hidden = 0;
            for (float z = -10f; z <= 10f; z += 1f)
            {
                var foot = new Vector3(14.2f, 0.7f, z);
                bool seen = false;
                for (int i = 0; i < 2 && !seen; i++)
                {
                    var rig = game.GunRig(corners[i]);
                    TurretSystem.AimAngles(rig, foot, out float heading, out float elevation);
                    Vector3 pivot = rig.Yaw.position + Quaternion.Euler(0f, heading, 0f) * Vector3.forward * rig.PivotForward;
                    pivot.y = rig.Pitch.position.y;
                    seen = elevation >= minigun.MinElevation && !cover.Blocked(pivot, foot, corners[i].Id);
                }
                if (!seen)
                    hidden++;
            }
            Expect(hidden == 0, "corner towers see the whole foot of the wall between them", $"hidden metres: {hidden} of 21");

            UnityEngine.Random.InitState(2024);   // the same crowd whatever the earlier tests left behind
            game.SpawnSmall(24, 16f, 90f);
            float time = 0f;
            while (time < 40f && game.EnemyCount > 0)
            {
                game.Tick(Dt);
                time += Dt;
            }
            Expect(game.EnemyCount == 0 && Count(f, StructureKind.Wall) == walls, "flanking guns kill bugs gnawing the wall before it breaks",
                $"all dead in {time:0.0} s, walls intact");

            // With the guns silent, small bugs gnaw through the wall they come to.
            game.GunsEnabled = false;
            game.SpawnSmall(12, 34f, 90f);
            time = 0f;
            while (time < 60f && Count(f, StructureKind.Wall) == walls)
            {
                game.Tick(Dt);
                time += Dt;
            }
            Expect(Count(f, StructureKind.Wall) == walls - 1, "small bugs gnaw through the wall in front of them", $"after {time:0.0} s, walls left {Count(f, StructureKind.Wall)}");
            Shot(shots, "04_breach", 110f, 34f, 46f);

            // Small bugs attack whatever they come to: a group from the north gnaws the north wall in front of it
            // instead of walking round to the breach, and the ones that got in gnaw at what stands inside.
            float InnerHealth()
            {
                float sum = 0f;
                foreach (var st in f.Structures)
                    if (st.Kind != StructureKind.Wall)
                        sum += st.Health;
                return sum;
            }
            float innerBefore = InnerHealth();
            game.SpawnSmall(8, 34f, 0f);
            Simulate(game, 30f);
            int northHurt = 0;
            for (int x = a; x <= b; x++)
                if (f.At(x, b) is not { } metre || metre.Health < metre.MaxHealth - 1f)
                    northHurt++;
            Expect(northHurt > 0, "small bugs attack the wall they come to instead of walking round", $"{northHurt} m of the north wall damaged or gone");
            Expect(InnerHealth() < innerBefore, "bugs that got in through the breach gnaw at what stands inside", $"{innerBefore - InnerHealth():0} damage inside");
            game.GunsEnabled = true;
            game.KillAllEnemies();
            Simulate(game, 0.5f);
        }

        // A closed diamond of walls is all diagonals, its metres touch only by their corners.
        // The path field must not leak between them: the way in still costs breaking a wall.
        static void CheckDiagonalWalls()
        {
            // A shaky freehand stroke stays one metre thick: no cell of it has more than two neighbours.
            var shaky = new System.Collections.Generic.List<Vector2Int>();
            foreach (var c in new[] { (0, 0), (1, 0), (1, 1), (2, 1), (2, 0), (3, 0), (3, 1), (4, 1), (4, 0), (5, 0), (4, 0), (5, 1), (6, 1), (6, 2), (7, 2), (7, 1), (8, 1) })
                Fortress.ExtendStroke(shaky, new Vector2Int(c.Item1, c.Item2));
            int thick = 0;
            foreach (var c in shaky)
            {
                int near = 0;
                foreach (var o in shaky)
                    if (o != c && Mathf.Max(Mathf.Abs(o.x - c.x), Mathf.Abs(o.y - c.y)) <= 1)
                        near++;
                if (near > 2)
                    thick++;
            }
            Expect(thick == 0 && shaky[0] == Vector2Int.zero && shaky[^1] == new Vector2Int(8, 1), "a shaky stroke is thinned to a single line of metres",
                $"{shaky.Count} m kept of 17 drawn");

            // A wall at any angle has one cell per step and no gaps.
            var slanted = Fortress.WallLine(new Vector2Int(10, 10), new Vector2Int(22, 15));
            bool joined = slanted.Count == 13;
            for (int i = 1; i < slanted.Count; i++)
                joined &= Mathf.Abs(slanted[i].x - slanted[i - 1].x) <= 1 && Mathf.Abs(slanted[i].y - slanted[i - 1].y) <= 1 && slanted[i] != slanted[i - 1];
            Expect(joined, "a wall at any angle is one unbroken chain of metres", $"{slanted.Count} m for a 12 x 5 m line");

            var f = new Fortress(Fortress.MaxKeepLevel);
            var nav = new NavField();
            nav.Rebuild(f);
            int far = C(20.5f), mid = C(0.5f);
            float open = nav.Dist[far, mid];
            const int r = 10;
            for (int i = -r; i <= r; i++)
            {
                int j = r - Mathf.Abs(i);
                foreach (int z in new[] { j, -j })
                    if (f.At(Fortress.Half + i, Fortress.Half + z) == null)
                        f.Finish(f.Add(StructureKind.Wall, Fortress.Half + i, Fortress.Half + z, 1, 1, 1));
            }
            nav.Rebuild(f);
            float closed = nav.Dist[far, mid];
            float wall = Fortress.MaxHealth(StructureKind.Wall, 1) * NavField.CostPerHealth;
            Expect(closed > open + wall * 0.6f, "diagonal walls do not leak: the way in costs a wall (a diagonal wall is 0.7 m thick)", $"open {open:0.0}, closed {closed:0.0}, wall {wall:0.0}");
        }

        // A tower standing across the only way in is gnawed down, and losing the keep ends the game.
        static void DefeatTest(CitadelGame game, string shots)
        {
            var f = game.Fortress;
            game.GunsEnabled = false;
            game.SpawnHeavy(6, 30f, 90f);
            game.SpawnSmall(70, 30f, 90f);
            game.SpawnMedium(10, 30f, 270f);
            float time = 0f;
            while (time < 600f && !game.GameOver)
            {
                game.Tick(Dt);
                time += Dt;
            }
            Expect(game.GameOver && f.Keep.Health <= 0f, "the keep falls when undefended: game over", $"after {time:0} s");
            Shot(shots, "05_defeat", 35f, 30f, 60f);
            game.GunsEnabled = true;
        }

        static void Wall(CitadelGame game, int ax, int az, int bx, int bz) =>
            Expect(game.TryBuildWall(new Vector2Int(ax, az), new Vector2Int(bx, bz), out var msg), $"wall {ax},{az} -> {bx},{bz}", msg);

        static int Count(Fortress f, StructureKind kind)
        {
            int n = 0;
            foreach (var s in f.Structures)
                if (s.Kind == kind)
                    n++;
            return n;
        }

        static string Done(float t) => t < 0f ? "not within 90 s" : $"{t:0.0} s";

        static int TotalShots(CitadelGame game)
        {
            int n = 0;
            foreach (var s in game.Turrets.Stats.Values)
                n += s.Shots;
            return n;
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
            foreach (var type in AllGuns)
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
            Debug.Log($"[CitadelTest] projectiles: launched {p.Launched}, direct hits {p.Hits} ({100f * p.Hits / Mathf.Max(1, p.Launched):0}%), hit the fortress {p.WallHits}, still flying {p.Flying}");
        }

        // Side view of the three guns on towers at the lowest, level and highest barrel positions.
        static void GunShowcase(string shots)
        {
            if (shots == null)
                return;
            var game = Object.FindAnyObjectByType<CitadelGame>();
            var palette = (CitadelPalette)typeof(CitadelGame).GetField("palette", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
            var root = new GameObject("Showcase").transform;
            root.position = Vector3.zero;   // the fortress is not built yet, the centre of the arena is empty
            var rigs = new ModuleRig[AllGuns.Length];
            for (int i = 0; i < AllGuns.Length; i++)
            {
                var at = root.position + new Vector3(0f, 0f, 7f - i * 7f);
                CitadelParts.TowerBlock(root, palette).transform.position = at;
                CitadelParts.TowerPlatform(root, palette).transform.position = at + Vector3.up * Fortress.LevelHeight;
                rigs[i] = CitadelParts.Module(root, AllGuns[i], palette);
                rigs[i].Root.transform.position = at + Vector3.up * (Fortress.LevelHeight + CitadelParts.PlatformHeight);
                rigs[i].Yaw.localRotation = Quaternion.Euler(0f, 180f, 0f);
            }
            var cam = Camera.main;
            float fov = cam.fieldOfView;
            Render(cam, Path.Combine(shots, "warmup.png"), 320, 180);   // the first batch-mode render has unsettled lighting
            foreach (var (pose, name) in new[] { (-1, "lowest"), (0, "level"), (1, "highest") })
            {
                for (int i = 0; i < AllGuns.Length; i++)
                {
                    var w = WeaponStats.Get(AllGuns[i]);
                    float elevation = pose < 0 ? w.MinElevation : pose > 0 ? w.MaxElevation : 0f;
                    rigs[i].Pitch.localRotation = Quaternion.Euler(-elevation, 0f, 0f);
                }
                cam.fieldOfView = 24f;
                cam.transform.SetPositionAndRotation(root.position + new Vector3(-38f, 5.4f, -2.5f), Quaternion.Euler(3f, 90f, 0f));
                Render(cam, Path.Combine(shots, $"00_guns_{name}.png"), 1600, 700);
            }
            cam.fieldOfView = fov;
            Object.DestroyImmediate(root.gameObject);
        }

        // Simulates until the build queue is empty.
        static void FinishJobs(CitadelGame game, float limit = 180f)
        {
            for (float t = 0f; t < limit && game.Jobs.Count > 0; t += Dt)
                game.Tick(Dt);
            Simulate(game, 0.2f);
        }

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

        static void Survivors(CitadelGame game)
        {
            foreach (var e in game.Enemies)
                if (!e.Dead)
                    Debug.Log($"[CitadelTest]   alive {e.Kind.Name} at ({e.Position.x:0.0}, {e.Position.z:0.0}), path {e.CitadelDistance:0.0} m, hp {e.Health:0}: {game.Turrets.Explain(e)}");
        }

        static void Log(CitadelGame game, string stage)
        {
            var keep = game.Fortress.Keep;
            Debug.Log($"[CitadelTest] {stage}: metal {game.Metal}, keep {keep.Health:0}/{keep.MaxHealth:0}, kills {game.Kills}, alive {game.EnemyCount}, jobs {game.Jobs.Count}, gameOver {game.GameOver}");
        }

        static void Shot(string dir, string name, float yaw, float pitch, float distance, Vector3? pivot = null, int width = 1600, int height = 900)
        {
            if (dir == null)
                return;
            Directory.CreateDirectory(dir);
            var cam = Camera.main;
            cam.GetComponent<OrbitCamera>().SetView(yaw, pitch, distance, pivot ?? Vector3.up * 3f);
            Render(cam, Path.Combine(dir, name + ".png"), width, height);
        }

        // A close shot from an exact eye position (the orbit camera keeps at least 20 m away).
        static void Close(string dir, string name, Vector3 eye, Vector3 at)
        {
            if (dir == null)
                return;
            Directory.CreateDirectory(dir);
            var cam = Camera.main;
            var (position, rotation) = (cam.transform.position, cam.transform.rotation);
            cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye));
            Render(cam, Path.Combine(dir, name + ".png"), 1600, 900);
            cam.transform.SetPositionAndRotation(position, rotation);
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
