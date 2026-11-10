using System.Collections.Generic;
using TowerStrategy.Citadel;
using UnityEngine;
using UnityEngine.Rendering;

namespace TowerStrategy.Combat
{
    // Pooled short-lived effects: flashes, explosions, puffs (expanding spheres) and tracers (stretched boxes).
    public sealed class FxSystem
    {
        sealed class Effect
        {
            public Transform Transform;
            public Renderer Renderer;
            public float Age, Life;
            public Vector3 Size0, Size1;
            public Color Color;
            public bool Busy;
        }

        static readonly int ColorId = Shader.PropertyToID("_Color");
        readonly Transform root;
        readonly Material additive, alpha;
        readonly List<Effect> pool = new();
        readonly MaterialPropertyBlock block = new();
        readonly Mesh sphere = MeshFactory.Sphere(1f);
        readonly Mesh box = MeshFactory.RoundedBox(Vector3.one, 0.2f, 1);

        public FxSystem(Transform root, Material additive, Material alpha)
        {
            this.root = root;
            this.additive = additive;
            this.alpha = alpha;
        }

        public void Burst(Vector3 position, Color color, float size0, float size1, float life, bool glow)
        {
            var fx = Take(sphere, glow ? additive : alpha);
            fx.Transform.SetPositionAndRotation(position, Quaternion.identity);
            fx.Size0 = Vector3.one * size0;
            fx.Size1 = Vector3.one * size1;
            Start(fx, color, life);
        }

        public void Tracer(Vector3 from, Vector3 to, Color color, float width = 0.09f, float life = 0.05f)
        {
            Vector3 d = to - from;
            if (d.sqrMagnitude < 1e-4f)
                return;
            var fx = Take(box, additive);
            fx.Transform.SetPositionAndRotation((from + to) * 0.5f, Quaternion.LookRotation(d));
            fx.Size0 = fx.Size1 = new Vector3(width, width, d.magnitude);
            Start(fx, color, life);
        }

        public void Tick(float dt)
        {
            foreach (var fx in pool)
            {
                if (!fx.Busy)
                    continue;
                fx.Age += dt;
                float t = fx.Age / fx.Life;
                if (t >= 1f)
                {
                    fx.Busy = false;
                    fx.Renderer.enabled = false;
                    continue;
                }
                fx.Transform.localScale = Vector3.Lerp(fx.Size0, fx.Size1, 1f - (1f - t) * (1f - t));
                var c = fx.Color;
                c.a *= 1f - t;
                block.SetColor(ColorId, c);
                fx.Renderer.SetPropertyBlock(block);
            }
        }

        void Start(Effect fx, Color color, float life)
        {
            fx.Age = 0f;
            fx.Life = life;
            fx.Color = color;
            fx.Busy = true;
            fx.Transform.localScale = fx.Size0;
            fx.Renderer.enabled = true;
            block.SetColor(ColorId, color);
            fx.Renderer.SetPropertyBlock(block);
        }

        Effect Take(Mesh mesh, Material material)
        {
            foreach (var fx in pool)
            {
                if (fx.Busy)
                    continue;
                fx.Transform.GetComponent<MeshFilter>().sharedMesh = mesh;
                fx.Renderer.sharedMaterial = material;
                return fx;
            }
            var go = CitadelParts.Part(root, mesh, material, Vector3.zero, null, "Fx");
            var r = go.GetComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            var created = new Effect { Transform = go.transform, Renderer = r };
            pool.Add(created);
            return created;
        }
    }
}
