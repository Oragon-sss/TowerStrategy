using UnityEngine;
using UnityEngine.Rendering;

namespace TowerStrategy.Citadel
{
    // Swaps a piece's materials to the hologram shader while it is being built (or previewed) and back.
    public static class Hologram
    {
        public static readonly Color BuildColor = new(0.2f, 0.6f, 1f, 1f);
        public static readonly Color AllowedColor = new(0.25f, 1f, 0.5f, 0.85f);
        public static readonly Color DeniedColor = new(1f, 0.25f, 0.2f, 0.85f);

        static readonly int ProgressId = Shader.PropertyToID("_Progress");
        static readonly int BottomId = Shader.PropertyToID("_BottomY");
        static readonly int TopId = Shader.PropertyToID("_TopY");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static MaterialPropertyBlock block;

        public static void Apply(GameObject go, Material hologram)
        {
            if (!go.TryGetComponent(out HologramState state))
                state = go.AddComponent<HologramState>();
            if (state.Active)
                return;
            state.Renderers = go.GetComponentsInChildren<Renderer>();
            state.Materials = new Material[state.Renderers.Length][];
            for (int i = 0; i < state.Renderers.Length; i++)
            {
                var r = state.Renderers[i];
                state.Materials[i] = r.sharedMaterials;
                var holo = new Material[r.sharedMaterials.Length];
                for (int m = 0; m < holo.Length; m++)
                    holo[m] = hologram;
                r.sharedMaterials = holo;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            state.Active = true;
        }

        // progress 0..1 fills the piece bottom-up in world space.
        public static void SetProgress(GameObject go, float progress, Color color)
        {
            if (!go.TryGetComponent(out HologramState state) || !state.Active || state.Renderers.Length == 0)
                return;
            // Parts can be replaced while a piece is a hologram (wall spans are rebuilt when a neighbour appears),
            // and in play mode a destroyed part lingers until the end of the frame: skip the dead ones.
            Bounds bounds = default;
            bool any = false;
            foreach (var r in state.Renderers)
            {
                if (r == null)
                    continue;
                if (any)
                    bounds.Encapsulate(r.bounds);
                else
                    bounds = r.bounds;
                any = true;
            }
            if (!any)
                return;
            block ??= new MaterialPropertyBlock();
            block.Clear();
            block.SetFloat(ProgressId, progress);
            block.SetFloat(BottomId, bounds.min.y);
            block.SetFloat(TopId, bounds.max.y);
            block.SetColor(ColorId, color);
            foreach (var r in state.Renderers)
                if (r != null)
                    r.SetPropertyBlock(block);
        }

        public static void Restore(GameObject go)
        {
            if (!go.TryGetComponent(out HologramState state) || !state.Active)
                return;
            for (int i = 0; i < state.Renderers.Length; i++)
            {
                var r = state.Renderers[i];
                if (r == null)
                    continue;
                r.sharedMaterials = state.Materials[i];
                r.shadowCastingMode = ShadowCastingMode.On;
                r.SetPropertyBlock(null);
            }
            state.Active = false;
        }
    }

    public sealed class HologramState : MonoBehaviour
    {
        public bool Active;
        public Renderer[] Renderers;
        public Material[][] Materials;
    }
}
