using System.Collections.Generic;
using TowerStrategy.Enemies;
using UnityEngine;

namespace TowerStrategy
{
    public enum Bug { Small, Medium, Heavy, Flyer }

    // One group of a wave: so many bugs of a kind from one direction (degrees from the wave's own random
    // heading), starting `Delay` seconds into the wave and trickling in over `Spread` seconds.
    public readonly struct WaveGroup
    {
        public readonly Bug Kind;
        public readonly int Count;
        public readonly float Angle, Delay, Spread;

        public WaveGroup(Bug kind, int count, float angle, float delay = 0f, float spread = 6f)
        {
            Kind = kind;
            Count = count;
            Angle = angle;
            Delay = delay;
            Spread = spread;
        }
    }

    // The slice's eight waves and the pauses between them. Before the first wave and after each one there is a
    // countdown for building; the player can call the next wave early and gets metal for every second saved.
    // A wave is over when its last bug is dead. It also ends in a stalemate: everyone has had time to arrive and
    // nothing has died for a while (bugs gnawing where no gun reaches them), so a stuck bug cannot stall the game.
    // Clearing a wave pays a bonus. Surviving the eighth wins.
    public sealed partial class CitadelGame
    {
        public const int WaveCount = 8;
        public const float FirstPrepTime = 60f;
        public const float PauseTime = 40f;
        public const float EarlyCallPerSecond = 2f;   // metal for each second of the countdown skipped
        const float ArrivalTime = 75f;                // the slowest bug needs about this long to walk in
        const float StalemateTime = 30f;              // nothing has died for this long: the fight is going nowhere

        public static int ClearBonus(int wave) => 50 + 15 * wave;

        static WaveGroup G(Bug kind, int count, float angle, float delay = 0f, float spread = 6f) => new(kind, count, angle, delay, spread);

        // Wave by wave: 1 learn the horde, 2 two sides, 3 first flyers, 4 first climbers, 5 mixed from three sides,
        // 6 first rams, 7 everything, 8 the great horde in two pulses.
        public static readonly WaveGroup[][] Plan =
        {
            new[] { G(Bug.Small, 18, 0f) },
            new[] { G(Bug.Small, 16, 0f), G(Bug.Small, 14, 150f, 8f) },
            new[] { G(Bug.Small, 20, 0f), G(Bug.Small, 14, 120f, 6f), G(Bug.Flyer, 14, 60f, 10f, 4f) },
            new[] { G(Bug.Small, 26, 0f), G(Bug.Small, 18, 180f, 5f), G(Bug.Medium, 10, 30f, 12f) },
            new[] { G(Bug.Small, 30, 0f), G(Bug.Small, 28, 120f, 6f), G(Bug.Medium, 12, 240f, 10f), G(Bug.Flyer, 16, 60f, 16f, 4f) },
            new[]
            {
                G(Bug.Small, 30, 0f), G(Bug.Small, 28, 180f, 4f), G(Bug.Medium, 12, 90f, 8f),
                G(Bug.Heavy, 5, 20f, 14f, 8f), G(Bug.Flyer, 10, 270f, 18f, 4f),
            },
            new[]
            {
                G(Bug.Small, 50, 0f, 0f, 8f), G(Bug.Small, 46, 90f, 5f, 8f), G(Bug.Medium, 20, 180f, 10f),
                G(Bug.Flyer, 26, 270f, 12f, 5f), G(Bug.Heavy, 8, 45f, 16f, 8f),
            },
            new[]
            {
                G(Bug.Small, 60, 0f, 0f, 10f), G(Bug.Small, 50, 120f, 3f, 10f), G(Bug.Medium, 18, 240f, 6f),
                G(Bug.Flyer, 22, 60f, 10f, 5f), G(Bug.Heavy, 7, 180f, 12f, 6f),
                G(Bug.Small, 60, 60f, 35f, 10f), G(Bug.Medium, 16, 180f, 35f), G(Bug.Flyer, 20, 300f, 40f, 5f), G(Bug.Heavy, 8, 0f, 42f, 6f),
            },
        };

        public bool WaveActive { get; private set; }
        public float Countdown { get; private set; } = FirstPrepTime;
        public bool Victory { get; private set; }
        public int StructuresLost { get; private set; }
        public int Stragglers { get; private set; }   // bugs still alive when the last wave timed out
        public readonly List<string> StragglerLog = new();   // for balance runs: who was left behind, and where
        public int WaveSeed = -1;   // fixed seed for reproducible balance runs; -1 = random

        sealed class PendingGroup
        {
            public EnemyKind Kind;
            public int Left;
            public float Angle, Next, Interval;
        }

        readonly List<PendingGroup> pending = new();
        System.Random waveRandom;
        float waveClock, lastSpawn, lastKill;

        public int BugsLeftToSpawn
        {
            get
            {
                int n = 0;
                foreach (var g in pending)
                    n += g.Left;
                return n;
            }
        }

        public int EarlyCallBonus => WaveActive || Victory ? 0 : Mathf.FloorToInt(Countdown * EarlyCallPerSecond);

        // Starts the next wave now instead of waiting for the countdown, and pays for the time saved.
        public bool CallNextWave(out string message)
        {
            message = null;
            if (GameOver || Victory || WaveActive || WaveNumber >= WaveCount)
                return false;
            int bonus = EarlyCallBonus;
            Metal += bonus;
            Countdown = 0f;
            message = bonus > 0 ? $"Волна вызвана раньше: +{bonus} металла" : null;
            return true;
        }

        void TickWaves(float dt)
        {
            if (!AutoWaves || Victory)
                return;
            waveRandom ??= WaveSeed >= 0 ? new System.Random(WaveSeed) : new System.Random();
            if (!WaveActive)
            {
                Countdown -= dt;
                if (Countdown <= 0f && WaveNumber < WaveCount)
                    StartWave();
                return;
            }

            waveClock += dt;
            foreach (var g in pending)
                while (g.Left > 0 && waveClock >= g.Next)
                {
                    SpawnOne(g.Kind, g.Angle);
                    g.Left--;
                    g.Next += g.Interval;
                    lastSpawn = waveClock;
                }
            if (BugsLeftToSpawn > 0)
                return;
            bool cleared = enemies.Alive.Count == 0;
            if (!cleared && (waveClock - lastSpawn < ArrivalTime || waveClock - lastKill < StalemateTime))
                return;
            foreach (var e in enemies.Alive)
                if (!e.Dead && StragglerLog.Count < 40)
                    StragglerLog.Add($"волна {WaveNumber}: {e.Kind.Name} в ({e.Position.x:0.0}, {e.Position.y:0.0}, {e.Position.z:0.0}), " +
                                     $"{(e.Attacking ? "грызёт " + Citadel.Fortress.KindName(e.Target.Kind) : "не атакует")}, здоровье {e.Health:0}");

            WaveActive = false;
            int bonus = ClearBonus(WaveNumber);
            Metal += bonus;
            if (WaveNumber >= WaveCount)
            {
                // The horde is broken: whoever is still out there (stuck somewhere, out of reach) runs off.
                Stragglers = enemies.Alive.Count;
                KillAllEnemies();
                Victory = true;
                ShowMessage("Восьмая волна отбита. Победа!");
                return;
            }
            Countdown = WaveNumber >= WaveCount ? 0f : PauseTime;
            ShowMessage($"Волна {WaveNumber} отбита: +{bonus} металла");
        }

        void StartWave()
        {
            WaveNumber++;
            WaveActive = true;
            waveClock = lastSpawn = lastKill = 0f;
            pending.Clear();
            float heading = (float)waveRandom.NextDouble() * 360f;
            foreach (var g in Plan[WaveNumber - 1])
                pending.Add(new PendingGroup
                {
                    Kind = KindOf(g.Kind), Left = g.Count, Angle = heading + g.Angle,
                    Next = g.Delay, Interval = g.Count > 1 ? g.Spread / (g.Count - 1) : 0f,
                });
            ShowMessage($"Волна {WaveNumber} из {WaveCount}");
        }

        EnemyKind KindOf(Bug bug) => bug switch
        {
            Bug.Small => smallKind,
            Bug.Medium => mediumKind,
            Bug.Heavy => heavyKind,
            _ => flyKind,
        };

        void SpawnOne(EnemyKind kind, float angle)
        {
            if (kind.Prefab == null || enemies.Alive.Count >= MaxEnemies)
                return;
            float a = angle + (float)(waveRandom.NextDouble() * 16.0 - 8.0);
            float radius = SpawnRadius + (float)(waveRandom.NextDouble() * 12.0);
            enemies.Spawn(kind, Quaternion.Euler(0f, a, 0f) * new Vector3(0f, 0f, radius));
        }
    }
}
