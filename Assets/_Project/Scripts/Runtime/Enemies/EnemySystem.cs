using System;
using System.Collections.Generic;
using TowerStrategy.Citadel;
using UnityEngine;

namespace TowerStrategy.Enemies
{
    public sealed class EnemyKind
    {
        public string Name;
        public GameObject Prefab;
        public float MaxHealth, Armor, Speed, Radius;
        public float Damage, AttackInterval;
        public float AimHeight;          // middle of the body above the feet, along the body's up
        public float WalkAnimSpeed = 1f;
        public int Reward;
        public Color DeathColor;
        public bool Flying;              // flies over the walls, dives at a structure and latches on to it
        public float CruiseHeight = 9f;
        public float DiveSpeed = 13f;
    }

    public enum FlightState { Cruise, Dive, Latch, Attack, TakeOff }

    public sealed class EnemyAgent
    {
        public EnemyKind Kind;
        public GameObject GameObject;
        public Animator Animator;
        public float Health;
        public Vector3 Position;         // the feet (for a flyer clinging to a wall: where its claws hold)
        public Vector3 Velocity;
        public Vector3 Facing;
        public Vector3 Up = Vector3.up;  // the body's up: a flyer on a wall has its back to the open air
        public float CitadelDistance;   // path distance to the nearest thing it would attack: how dangerous it is
        public bool Attacking;
        public float AttackTimer;
        public Structure Target;        // what it is gnawing at
        public bool Dead;
        // Fire planning (TurretSystem): damage already flying at this bug, damage per second of the guns
        // aiming at it, and how many other bugs crowd around it.
        public float Incoming, Assigned;
        public int Crowd;
        public Vector3 AimPoint => Position + Up * Kind.AimHeight;

        // Flyers only (see EnemySystem.Flyers.cs).
        public FlightState Flight;
        public float StateTime;
        public float Scale = 1f;          // prefab scale: metres per model unit
        public float Altitude;
        public Quaternion Rotation = Quaternion.identity;
        public Landing Landing;
        public Vector3 LatchFrom;
        public Quaternion LatchFromRotation;
        public string State;              // animator state now playing
    }

    // All enemies are simulated here in one loop: walkers follow the path field downhill, push apart, and attack
    // whatever structure stands in the way (a wall across the path, a tower, a module, the keep); flyers ignore
    // the path field and dive straight at a structure.
    public sealed partial class EnemySystem
    {
        public readonly List<EnemyAgent> Alive = new();
        readonly Transform root;
        public event Action<EnemyAgent> Killed;

        public EnemySystem(Transform root) => this.root = root;

        public EnemyAgent Spawn(EnemyKind kind, Vector3 position)
        {
            Vector3 facing = -new Vector3(position.x, 0f, position.z).normalized;
            float altitude = kind.Flying ? kind.CruiseHeight + UnityEngine.Random.Range(0f, 3f) : 0f;
            position.y = altitude;
            var go = UnityEngine.Object.Instantiate(kind.Prefab, position, Quaternion.LookRotation(facing), root);
            var agent = new EnemyAgent
            {
                Kind = kind,
                GameObject = go,
                Animator = go.GetComponentInChildren<Animator>(),
                Health = kind.MaxHealth,
                Position = position,
                Facing = facing,
                Rotation = Quaternion.LookRotation(facing),
                AttackTimer = UnityEngine.Random.value * kind.AttackInterval,
                Scale = kind.Prefab.transform.localScale.x,
                Altitude = altitude,
                State = kind.Flying ? FlyerStates.Fly : null,
            };
            if (agent.Animator != null && !kind.Flying)
                agent.Animator.SetFloat(EnemyAnimatorParams.WalkSpeedHash, kind.WalkAnimSpeed);
            Alive.Add(agent);
            return agent;
        }

        // Returns true if the hit killed the enemy. Armour reduces every hit unless it pierces.
        public bool Damage(EnemyAgent enemy, float amount, bool pierce)
        {
            if (enemy.Dead)
                return false;
            enemy.Health -= pierce ? amount : Mathf.Max(1f, amount - enemy.Kind.Armor);
            if (enemy.Health > 0f)
                return false;
            enemy.Dead = true;
            Killed?.Invoke(enemy);
            Util.Destroy(enemy.GameObject);
            return true;
        }

        public void Tick(float dt, Fortress fortress, NavField nav, Action<Structure, float> damage, bool frozen)
        {
            Alive.RemoveAll(e => e.Dead);
            for (int i = 0; i < Alive.Count; i++)
            {
                var e = Alive[i];
                if (e.Kind.Flying)
                    TickFlyer(i, dt, fortress, damage, frozen);
                else
                    TickWalker(i, dt, fortress, nav, damage, frozen);
            }
        }

        void TickWalker(int i, float dt, Fortress fortress, NavField nav, Action<Structure, float> damage, bool frozen)
        {
            var e = Alive[i];
            Vector3 before = e.Position;
            e.CitadelDistance = nav.DistanceAt(e.Position);

            // What is in the way? The structure it stands in (built over it), or the first one ahead.
            Vector3 dir = nav.Direction(e.Position);
            Structure blocker = fortress.SolidAt(e.Position);
            float reach = e.Kind.Radius * 0.5f + 0.6f;
            for (float d = 0.5f; blocker == null && d <= reach; d += 0.5f)
                blocker = fortress.SolidAt(e.Position + dir * d);
            if (blocker != null && blocker.Destroyed)
                blocker = null;

            if (blocker == null && !frozen)
                e.Position += dir * (e.Kind.Speed * dt);

            // Keep bodies from overlapping (flyers are above it all, or hanging on a wall).
            for (int j = 0; j < Alive.Count; j++)
            {
                var o = Alive[j];
                if (j == i || o.Kind.Flying)
                    continue;
                Vector3 d = e.Position - o.Position;
                d.y = 0f;
                float min = (e.Kind.Radius + o.Kind.Radius) * 0.85f;
                float sq = d.sqrMagnitude;
                if (sq >= min * min || sq < 1e-6f)
                    continue;
                float dist = Mathf.Sqrt(sq);
                float push = (min - dist) * (o.Kind.Radius / (e.Kind.Radius + o.Kind.Radius));
                e.Position += d / dist * Mathf.Min(push, 0.5f);
            }
            // Never get pushed into a structure.
            if (fortress.SolidAt(e.Position) != null && fortress.SolidAt(before) == null)
                e.Position = before;

            e.Velocity = dt > 0f ? Vector3.Lerp(e.Velocity, (e.Position - before) / dt, 1f - Mathf.Exp(-10f * dt)) : Vector3.zero;
            e.Target = blocker;
            e.Attacking = blocker != null && !frozen;
            if (e.Attacking)
                Bite(e, dt, damage);

            e.Facing = Vector3.RotateTowards(e.Facing, dir, Mathf.PI * 2f * dt, 0f);
            var t = e.GameObject.transform;
            t.position = e.Position;
            if (e.Facing.sqrMagnitude > 1e-4f)
                t.rotation = Quaternion.LookRotation(e.Facing);
            if (e.Animator != null)
            {
                e.Animator.SetBool(EnemyAnimatorParams.AttackingHash, e.Attacking);
                if (!Application.isPlaying)
                    e.Animator.Update(dt);
            }
        }

        static void Bite(EnemyAgent e, float dt, Action<Structure, float> damage)
        {
            e.AttackTimer += dt;
            if (e.AttackTimer < e.Kind.AttackInterval)
                return;
            e.AttackTimer -= e.Kind.AttackInterval;
            damage(e.Target, e.Kind.Damage);
        }
    }
}
