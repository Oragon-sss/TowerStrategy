using System.Collections.Generic;
using TowerStrategy.Citadel;
using TowerStrategy.Enemies;
using UnityEngine;
using UnityEngine.Rendering;

namespace TowerStrategy.Combat
{
    // Shots fly in a straight line from the muzzle along the barrel and hit whatever is first on their way:
    // a bug (a sphere around its body), the citadel itself or the ground. Explosive shells also hurt everyone
    // around the impact, so a shell that hits a wall still catches the bugs gnawing at it.
    public sealed class ProjectileSystem
    {
        sealed class Projectile
        {
            public WeaponDef Weapon;
            public Vector3 Position, Direction;
            public float Travelled, MaxDistance;
            public int OwnCell;
            public EnemyAgent Target;   // the bug this shot was meant for and the damage booked on it
            public float Expected;
            public Transform Visual;
        }

        public const float HitRadius = 0.85f;    // share of the enemy radius that counts as its body
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly Color SparkColor = new(4f, 2.4f, 1f, 1f);
        static readonly Color ExplosionColor = new(3.5f, 1.4f, 0.4f, 0.9f);
        static readonly Color DustColor = new(0.72f, 0.45f, 0.32f, 0.55f);

        readonly List<Projectile> flying = new();
        readonly Stack<Transform> pool = new();
        readonly Transform root;
        readonly Material material;
        readonly FxSystem fx;
        readonly MaterialPropertyBlock block = new();
        readonly Mesh mesh = MeshFactory.Sphere(1f);

        public int Launched { get; private set; }
        public int Hits { get; private set; }
        public int WallHits { get; private set; }
        public int Flying => flying.Count;

        public ProjectileSystem(Transform root, Material material, FxSystem fx)
        {
            this.root = root;
            this.material = material;
            this.fx = fx;
        }

        public void Launch(WeaponDef weapon, Vector3 muzzle, Vector3 direction, float maxDistance, int ownCell,
            EnemyAgent target = null, float expected = 0f)
        {
            var p = new Projectile
            {
                Weapon = weapon, Position = muzzle, Direction = direction.normalized, MaxDistance = maxDistance,
                OwnCell = ownCell, Target = target, Expected = expected, Visual = Take(),
            };
            if (target != null)
                target.Incoming += expected;
            block.SetColor(ColorId, weapon.TracerColor);
            p.Visual.GetComponent<Renderer>().SetPropertyBlock(block);
            UpdateVisual(p);
            flying.Add(p);
            Launched++;
        }

        public void Tick(float dt, EnemySystem enemies, CitadelCover cover)
        {
            for (int i = flying.Count - 1; i >= 0; i--)
            {
                var p = flying[i];
                float step = p.Weapon.ProjectileSpeed * dt;
                float hitAt = step;
                EnemyAgent hit = null;
                foreach (var e in enemies.Alive)
                    if (!e.Dead && SegmentSphere(p.Position, p.Direction, e.AimPoint, e.Kind.Radius * HitRadius, out float t) && t < hitAt)
                    {
                        hitAt = t;
                        hit = e;
                    }
                bool ground = false;
                if (p.Direction.y < 0f)
                {
                    float t = -p.Position.y / p.Direction.y;
                    if (t < hitAt)
                    {
                        hitAt = Mathf.Max(t, 0f);
                        hit = null;
                        ground = true;
                    }
                }

                bool wall = false;
                if (cover.Raycast(p.Position, p.Direction, hitAt, p.OwnCell, out float tw))
                {
                    hitAt = tw;
                    hit = null;
                    ground = false;
                    wall = true;
                    WallHits++;
                }

                p.Position += p.Direction * hitAt;
                p.Travelled += hitAt;
                if (hit != null || ground || wall)
                    Impact(p, hit, wall, enemies);
                else if (p.Travelled < p.MaxDistance)
                {
                    UpdateVisual(p);
                    continue;
                }
                if (p.Target != null)
                    p.Target.Incoming = Mathf.Max(0f, p.Target.Incoming - p.Expected);
                p.Visual.gameObject.SetActive(false);
                pool.Push(p.Visual);
                flying.RemoveAt(i);
            }
        }

        void Impact(Projectile p, EnemyAgent hit, bool wall, EnemySystem enemies)
        {
            var w = p.Weapon;
            if (hit != null)
            {
                Hits++;
                enemies.Damage(hit, w.Damage, w.Pierce);
            }
            if (w.SplashRadius > 0f)
            {
                foreach (var e in enemies.Alive)
                    if (e != hit && !e.Dead && (e.AimPoint - p.Position).magnitude <= w.SplashRadius + e.Kind.Radius * 0.5f)
                        enemies.Damage(e, w.Damage * w.SplashFraction, w.Pierce);
                fx.Burst(p.Position, ExplosionColor, w.ImpactSize * 0.35f, w.ImpactSize, 0.28f, true);
                fx.Burst(p.Position, DustColor, w.ImpactSize * 0.4f, w.ImpactSize * 1.5f, 0.6f, false);
            }
            else if (hit != null || wall)
                fx.Burst(p.Position, SparkColor, w.ImpactSize * 0.3f, w.ImpactSize, 0.1f, true);
            else
                fx.Burst(p.Position, DustColor, w.ImpactSize * 0.4f, w.ImpactSize * 1.6f, 0.35f, false);
        }

        // A glowing streak whose head is the shot itself; it never reaches back behind the muzzle.
        void UpdateVisual(Projectile p)
        {
            float length = Mathf.Max(Mathf.Min(p.Weapon.TracerLength, p.Travelled), p.Weapon.TracerWidth);
            p.Visual.SetPositionAndRotation(p.Position - p.Direction * (length * 0.5f), Quaternion.LookRotation(p.Direction));
            p.Visual.localScale = new Vector3(p.Weapon.TracerWidth, p.Weapon.TracerWidth, length);
        }

        // Distance along the ray (origin o, unit direction d) to the sphere, if it is crossed at all.
        static bool SegmentSphere(Vector3 o, Vector3 d, Vector3 centre, float radius, out float t)
        {
            Vector3 m = o - centre;
            float b = Vector3.Dot(m, d);
            float c = m.sqrMagnitude - radius * radius;
            t = 0f;
            if (c > 0f && b > 0f)
                return false;
            float disc = b * b - c;
            if (disc < 0f)
                return false;
            t = Mathf.Max(-b - Mathf.Sqrt(disc), 0f);
            return true;
        }

        Transform Take()
        {
            if (pool.Count > 0)
            {
                var t = pool.Pop();
                t.gameObject.SetActive(true);
                return t;
            }
            var go = CitadelParts.Part(root, mesh, material, Vector3.zero, null, "Shot");
            var r = go.GetComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }
    }
}
