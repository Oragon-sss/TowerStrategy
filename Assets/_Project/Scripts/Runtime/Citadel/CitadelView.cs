using System.Collections.Generic;
using UnityEngine;

namespace TowerStrategy.Citadel
{
    // Scene objects of the citadel. Mirrors CitadelModel but also holds pieces that are still under construction.
    public sealed class CitadelView
    {
        sealed class Column
        {
            public readonly List<GameObject> Blocks = new();
            public GameObject Platform;
            public ModuleRig Module;
            public float Top;
        }

        readonly Transform root;
        readonly CitadelPalette palette;
        readonly Column[,] columns = new Column[CitadelModel.Size, CitadelModel.Size];
        readonly List<GameObject> coreParts = new();
        GameObject spire;

        public CitadelView(Transform root, CitadelPalette palette, CitadelModel model)
        {
            this.root = root;
            this.palette = palette;
            for (int r = 0; r < CitadelModel.Size; r++)
            for (int c = 0; c < CitadelModel.Size; c++)
                columns[r, c] = new Column();

            for (int i = 0; i < model.CoreLevel; i++)
                AddCoreSegment();
            spire = CitadelParts.Spire(root, palette);
            SetCoreTop(model.CoreLevel * CitadelModel.LevelHeight);

            for (int r = 0; r < CitadelModel.Size; r++)
            for (int c = 0; c < CitadelModel.Size; c++)
            {
                if (CitadelModel.IsCore(r, c))
                    continue;
                for (int i = 0; i < model.Height[r, c]; i++)
                    AddBlock(r, c);
                SetColumnTop(r, c, model.Height[r, c] * CitadelModel.LevelHeight);
                if (model.Module[r, c] != ModuleType.None)
                    AddModule(r, c, model.Module[r, c]);
            }
        }

        public GameObject AddBlock(int r, int c)
        {
            var col = columns[r, c];
            var block = CitadelParts.Block(root, palette);
            block.name = $"Block_{r}_{c}_{col.Blocks.Count + 1}";
            block.transform.position = CitadelModel.CellCenter(r, c) + Vector3.up * (col.Blocks.Count * CitadelModel.LevelHeight);
            col.Blocks.Add(block);
            if (col.Platform == null)
            {
                col.Platform = CitadelParts.Platform(root, palette);
                col.Platform.name = $"Platform_{r}_{c}";
                SetColumnTop(r, c, col.Top);
            }
            return block;
        }

        // The platform is created together with the first block; returns it so it can share the hologram.
        public GameObject Platform(int r, int c) => columns[r, c].Platform;

        public void SetColumnTop(int r, int c, float top)
        {
            var col = columns[r, c];
            col.Top = top;
            Vector3 at = CitadelModel.CellCenter(r, c) + Vector3.up * top;
            if (col.Platform != null)
                col.Platform.transform.position = at;
            if (col.Module != null)
                col.Module.Root.transform.position = at + Vector3.up * CitadelParts.PlatformHeight;
        }

        public float ColumnTop(int r, int c) => columns[r, c].Top;

        public void RemoveTopBlock(int r, int c)
        {
            var col = columns[r, c];
            if (col.Blocks.Count == 0)
                return;
            Util.Destroy(col.Blocks[^1]);
            col.Blocks.RemoveAt(col.Blocks.Count - 1);
            if (col.Blocks.Count == 0)
            {
                RemoveModule(r, c);
                Util.Destroy(col.Platform);
                col.Platform = null;
            }
            SetColumnTop(r, c, col.Blocks.Count * CitadelModel.LevelHeight);
        }

        public ModuleRig AddModule(int r, int c, ModuleType type)
        {
            var col = columns[r, c];
            col.Module = CitadelParts.Module(root, type, palette);
            col.Module.Root.name = $"{type}_{r}_{c}";
            if (col.Module.Yaw != null)
                col.Module.Yaw.localRotation = Outward(r, c);
            SetColumnTop(r, c, col.Top);
            return col.Module;
        }

        public ModuleRig Module(int r, int c) => columns[r, c].Module;

        // New turrets face away from the core.
        public static Quaternion Outward(int r, int c)
        {
            Vector3 d = CitadelModel.CellCenter(r, c);
            return Quaternion.Euler(0f, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 0f);
        }

        public void RemoveModule(int r, int c)
        {
            var col = columns[r, c];
            if (col.Module == null)
                return;
            Util.Destroy(col.Module.Root);
            col.Module = null;
        }

        public GameObject AddCoreSegment()
        {
            var part = coreParts.Count == 0 ? CitadelParts.CoreBase(root, palette) : CitadelParts.CoreSegment(root, palette);
            part.transform.position = Vector3.up * (coreParts.Count * CitadelModel.LevelHeight);
            coreParts.Add(part);
            return part;
        }

        public void SetCoreTop(float top) => spire.transform.position = Vector3.up * top;

        // World-space box of a column (used for mouse picking).
        public Bounds ColumnBounds(int r, int c)
        {
            float top = CitadelModel.IsCore(r, c) ? spire.transform.position.y + 1.5f : Mathf.Max(columns[r, c].Top, 0.05f);
            if (columns[r, c].Module != null)
                top += 2.9f;
            Vector3 centre = CitadelModel.CellCenter(r, c);
            return new Bounds(centre + Vector3.up * top * 0.5f, new Vector3(CitadelModel.CellSize, top, CitadelModel.CellSize));
        }
    }

    public static class Util
    {
        public static void Destroy(Object obj)
        {
            if (obj == null)
                return;
            if (Application.isPlaying)
                Object.Destroy(obj);
            else
                Object.DestroyImmediate(obj);
        }
    }
}
