using System.Collections.Generic;
using TowerStrategy.Citadel;
using TowerStrategy.Enemies;
using UnityEngine;
using UnityEngine.Rendering;

namespace TowerStrategy.Combat
{
    // Guided anti-air missiles with a proximity fuse.
    //
    // A missile leaves its tube along the launcher axis at LaunchSpeed, the motor brings it up to cruise speed,
    // and after GuideDelay the seeker steers it (limited turn rate) at the lead point of its target. If the target
    // dies or lands, the seeker takes the nearest flyer still in the air ahead of it.
    //
    // The fuse is safe for ArmTime, then the missile bursts as soon as any flyer in the air comes within
    // FuseRadius of its path, or when it has passed its target (the distance starts to grow again) close enough,
    // or when it runs into the ground or the citadel, or when its motor time runs out. It does not need to touch
    // anything: the fragments hurt every bug within SplashRadius, full damage at the centre and SplashFraction
    // at the edge, so one burst inside a swarm hits several flyers.
    public sealed class MissileSystem
    {
        sealed class Missile
        {
            public WeaponDef Weapon;
            public Vector3 Position, Direction;
            public float Speed, Age, Closest = float.MaxValue;
            public int OwnCell;
            public EnemyAgent Target;
            public readonly List<(EnemyAgent bug, float amount)> Booked = new();
            public Transform Visual;
            public Renderer Flame;
            public float SmokeTimer;
        }

        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly Color FlameColor = new(5f, 2.6f, 0.9f, 1f);
        static readonly Color SmokeColor = new(0.78f, 0.74f, 0.72f, 0.42f);
        static readonly Color BurstColor = new(5f, 3f, 1.3f, 0.95f);
        static readonly Color BurstSmoke = new(0.3f, 0.28f, 0.27f, 0.75f);
        static readonly Color FragmentColor = new(5f, 3.4f, 1.6f, 1f);
        const float SmokeInterval = 0.025f;
        const float ReacquireRange = 18f;

        readonly List<Missile> flying = new();
        readonly Stack<Missile> pool = new();
        readonly Transform root;
        readonly CitadelPalette palette;
        readonly FxSystem fx;
        readonly MaterialPropertyBlock block = new();

        // Statistics for tests and tuning.
        public int Launched { get; private set; }
        public int Bursts { get; private set; }
        public int ProximityBursts { get; private set; }   // the fuse sensed a flyer next to its path
        public int PassBursts { get; private set; }        // burst at the closest approach to its target
        public int SelfDestructs { get; private set; }
        public int MultiHitBursts { get; private set; }    // bursts that hurt two or more bugs
        public int MaxHitsPerBurst { get; private set; }
        public int BugsHit { get; private set; }
        public int Kills { get; private set; }
        public int Flying => flying.Count;

        public MissileSystem(Transform root, CitadelPalette palette, FxSystem fx)
        {
            this.root = root;
            this.palette = palette;
            this.fx = fx;
        }

        // A flyer in the open air: cruising, diving or taking off. Clinging to a structure does not count.
        public static bool Airborne(EnemyAgent e) =>
            !e.Dead && e.Kind.Flying && (e.Flight == FlightState.Cruise || e.Flight == FlightState.Dive || e.Flight == FlightState.TakeOff);

        public void Launch(WeaponDef w, Vector3 tube, Vector3 direction, EnemyAgent target, int ownCell, EnemySystem enemies, bool book)
        {
            var m = pool.Count > 0 ? pool.Pop() : NewMissile();
            m.Weapon = w;
            m.Position = tube;
            m.Direction = direction.normalized;
            m.Speed = w.LaunchSpeed;
            m.Age = 0f;
            m.Closest = float.MaxValue;
            m.OwnCell = ownCell;
            m.Target = target;
            m.SmokeTimer = 0f;
            m.Visual.gameObject.SetActive(true);
            // Book the damage this burst is expected to do, on the target and on the flyers around it, so other
            // launchers leave a swarm that is already covered.
            m.Booked.Clear();
            if (book && target != null)
                foreach (var e in enemies.Alive)
                {
                    if (!Airborne(e))
                        continue;
                    float d = (e.AimPoint - target.AimPoint).magnitude;
                    if (e != target && d > w.SplashRadius * 0.6f)
                        continue;
                    float amount = e == target ? w.Damage * 0.8f : w.Damage * w.SplashFraction;
                    e.Incoming += amount;
                    m.Booked.Add((e, amount));
                }
            UpdateVisual(m, 0f);
            flying.Add(m);
            Launched++;
        }

        public void Tick(float dt, EnemySystem enemies, CitadelCover cover)
        {
            for (int i = flying.Count - 1; i >= 0; i--)
            {
                var m = flying[i];
                var w = m.Weapon;
                m.Age += dt;
                m.Speed = Mathf.Lerp(w.LaunchSpeed, w.ProjectileSpeed, Mathf.Clamp01(m.Age / w.BoostTime));

                if (m.Age > w.GuideDelay)
                {
                    if (m.Target == null || !Airborne(m.Target))
                    {
                        m.Target = Reacquire(m, enemies);
                        m.Closest = float.MaxValue;
                    }
                    if (m.Target != null)
                    {
                        Vector3 aim = m.Target.AimPoint;
                        float time = (aim - m.Position).magnitude / Mathf.Max(m.Speed, 1f);
                        Vector3 lead = aim + m.Target.Velocity * time;
                        m.Direction = Vector3.RotateTowards(m.Direction, (lead - m.Position).normalized, w.TurnRate * Mathf.Deg2Rad * dt, 0f);
                    }
                }

                Vector3 from = m.Position;
                float step = m.Speed * dt, travel = step;
                bool solid = false;
                if (m.Direction.y < 0f && from.y + m.Direction.y * step <= 0.05f)
                {
                    travel = Mathf.Max((from.y - 0.05f) / -m.Direction.y, 0f);
                    solid = true;
                }
                if (cover.Raycast(from, m.Direction, travel, m.OwnCell, out float tw))
                {
                    travel = tw;
                    solid = true;
                }
                m.Position = from + m.Direction * travel;

                bool burst = false;
                Vector3 at = m.Position;
                if (m.Age >= w.ArmTime)
                {
                    // Proximity fuse: the nearest flyer to the path flown this tick.
                    float best = w.FuseRadius;
                    foreach (var e in enemies.Alive)
                    {
                        if (!Airborne(e))
                            continue;
                        Vector3 c = ClosestOnSegment(from, m.Position, e.AimPoint);
                        float d = (e.AimPoint - c).magnitude - e.Kind.Radius * 0.5f;
                        if (d <= best)
                        {
                            best = d;
                            at = c;
                            burst = true;
                        }
                    }
                    if (burst)
                        ProximityBursts++;
                    else if (m.Target != null)
                    {
                        float d = (m.Target.AimPoint - m.Position).magnitude;
                        if (d > m.Closest + 0.05f && m.Closest < w.FuseRadius * 2f)
                        {
                            burst = true;     // it has just flown past: burst now rather than fly away
                            PassBursts++;
                        }
                        m.Closest = Mathf.Min(m.Closest, d);
                    }
                }
                if (!burst && (solid || m.Age >= w.Lifetime))
                {
                    burst = true;
                    if (!solid)
                        SelfDestructs++;
                }

                if (burst)
                {
                    Burst(m, at, enemies);
                    Release(m);
                    flying.RemoveAt(i);
                    continue;
                }
                UpdateVisual(m, dt);
            }
        }

        void Burst(Missile m, Vector3 at, EnemySystem enemies)
        {
            var w = m.Weapon;
            int hits = 0;
            foreach (var e in enemies.Alive)
            {
                if (e.Dead)
                    continue;
                float d = Mathf.Max((e.AimPoint - at).magnitude - e.Kind.Radius * 0.5f, 0f);
                if (d > w.SplashRadius)
                    continue;
                hits++;
                if (enemies.Damage(e, w.Damage * Mathf.Lerp(1f, w.SplashFraction, d / w.SplashRadius), w.Pierce))
                    Kills++;
            }
            Bursts++;
            BugsHit += hits;
            if (hits >= 2)
                MultiHitBursts++;
            MaxHitsPerBurst = Mathf.Max(MaxHitsPerBurst, hits);

            fx.Burst(at, BurstColor, 0.6f, w.ImpactSize * 0.8f, 0.2f, true);
            fx.Burst(at, BurstSmoke, 1f, w.ImpactSize * 1.15f, 1.1f, false);
            for (int k = 0; k < 12; k++)
            {
                Vector3 d = Random.onUnitSphere;
                fx.Tracer(at + d * 0.5f, at + d * w.SplashRadius * Random.Range(0.6f, 1f), FragmentColor, 0.05f, 0.12f);
            }
        }

        // The seeker picks the nearest flyer in the air ahead of the missile.
        EnemyAgent Reacquire(Missile m, EnemySystem enemies)
        {
            EnemyAgent best = null;
            float bestD = ReacquireRange;
            foreach (var e in enemies.Alive)
            {
                if (!Airborne(e))
                    continue;
                Vector3 to = e.AimPoint - m.Position;
                float d = to.magnitude;
                if (d < bestD && Vector3.Dot(to, m.Direction) > d * 0.2f)
                {
                    bestD = d;
                    best = e;
                }
            }
            return best;
        }

        void Release(Missile m)
        {
            foreach (var (bug, amount) in m.Booked)
                bug.Incoming = Mathf.Max(0f, bug.Incoming - amount);
            m.Booked.Clear();
            m.Target = null;
            m.Visual.gameObject.SetActive(false);
            pool.Push(m);
        }

        // Body along the flight path, a flame behind it (bright while the motor boosts) and a trail of smoke puffs.
        void UpdateVisual(Missile m, float dt)
        {
            var rotation = Quaternion.LookRotation(m.Direction);
            m.Visual.SetPositionAndRotation(m.Position, rotation);
            bool boost = m.Age < m.Weapon.BoostTime;
            float flicker = Random.Range(0.85f, 1.15f);
            m.Flame.transform.localScale = new Vector3(0.22f, 0.22f, boost ? 1.1f : 0.6f) * flicker;
            m.SmokeTimer -= dt;
            if (m.SmokeTimer <= 0f)
            {
                m.SmokeTimer = SmokeInterval;
                fx.Burst(m.Position - m.Direction * 0.7f, SmokeColor, 0.18f, boost ? 1.1f : 0.8f, 0.9f, false);
            }
        }

        Missile NewMissile()
        {
            var go = CitadelParts.Missile(root, palette);
            var flame = CitadelParts.Part(go.transform, MeshFactory.Sphere(1f), palette.FxAdditive, new Vector3(0f, 0f, -0.75f), null, "Flame");
            var r = flame.GetComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            block.SetColor(ColorId, FlameColor);
            r.SetPropertyBlock(block);
            foreach (var mr in go.GetComponentsInChildren<MeshRenderer>())
                mr.shadowCastingMode = ShadowCastingMode.Off;
            return new Missile { Visual = go.transform, Flame = r };
        }

        static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float len2 = ab.sqrMagnitude;
            if (len2 < 1e-8f)
                return a;
            return a + ab * Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);
        }
    }
}
