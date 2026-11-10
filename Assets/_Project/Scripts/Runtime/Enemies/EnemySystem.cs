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
        public float AimHeight;
        public float WalkAnimSpeed = 1f;
        public int Reward;
        public Color DeathColor;
    }

    public sealed class EnemyAgent
    {
        public EnemyKind Kind;
        public GameObject GameObject;
        public Animator Animator;
        public float Health;
        public Vector3 Position;
        public Vector3 Velocity;
        public float CitadelDistance;
        public bool Attacking;
        public float AttackTimer;
        public bool Dead;
        // Fire planning (TurretSystem): damage already flying at this bug, damage per second of the guns
        // aiming at it, and how many other bugs crowd around it.
        public float Incoming, Assigned;
        public int Crowd;
        public Vector3 AimPoint => Position + Vector3.up * Kind.AimHeight;
    }

    // All enemies are simulated here in one loop: walk to the nearest built part of the citadel, push apart, attack.
    public sealed class EnemySystem
    {
        public readonly List<EnemyAgent> Alive = new();
        readonly Transform root;
        public event Action<EnemyAgent> Killed;

        public EnemySystem(Transform root) => this.root = root;

        public EnemyAgent Spawn(EnemyKind kind, Vector3 position)
        {
            var go = UnityEngine.Object.Instantiate(kind.Prefab, position, Quaternion.LookRotation(-new Vector3(position.x, 0f, position.z)), root);
            var agent = new EnemyAgent
            {
                Kind = kind,
                GameObject = go,
                Animator = go.GetComponentInChildren<Animator>(),
                Health = kind.MaxHealth,
                Position = position,
                AttackTimer = UnityEngine.Random.value * kind.AttackInterval,
            };
            if (agent.Animator != null)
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

        public void Tick(float dt, CitadelModel model, Action<float> damageCore, bool frozen)
        {
            Alive.RemoveAll(e => e.Dead);
            for (int i = 0; i < Alive.Count; i++)
            {
                var e = Alive[i];
                e.CitadelDistance = model.DistanceToCitadel(e.Position);
                Vector3 toCentre = -new Vector3(e.Position.x, 0f, e.Position.z);
                Vector3 dir = toCentre.sqrMagnitude > 1e-4f ? toCentre.normalized : Vector3.forward;
                Vector3 before = e.Position;

                bool inReach = e.CitadelDistance <= e.Kind.Radius + 0.2f;
                if (!inReach && !frozen)
                    e.Position += dir * Mathf.Min(e.Kind.Speed * dt, e.CitadelDistance - e.Kind.Radius);

                // Keep bodies from overlapping.
                for (int j = 0; j < Alive.Count; j++)
                {
                    if (j == i)
                        continue;
                    var o = Alive[j];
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
                // Never get pushed into the citadel.
                float after = model.DistanceToCitadel(e.Position);
                if (after < e.Kind.Radius * 0.8f)
                    e.Position = before;

                e.Velocity = dt > 0f ? (e.Position - before) / dt : Vector3.zero;
                e.Attacking = inReach && !frozen;
                if (e.Attacking)
                {
                    e.AttackTimer += dt;
                    if (e.AttackTimer >= e.Kind.AttackInterval)
                    {
                        e.AttackTimer -= e.Kind.AttackInterval;
                        damageCore(e.Kind.Damage);
                    }
                }

                var t = e.GameObject.transform;
                t.position = e.Position;
                t.rotation = Quaternion.RotateTowards(t.rotation, Quaternion.LookRotation(dir), 360f * dt);
                if (e.Animator != null)
                {
                    e.Animator.SetBool(EnemyAnimatorParams.AttackingHash, e.Attacking);
                    if (!Application.isPlaying)
                        e.Animator.Update(dt);
                }
            }
        }
    }
}
