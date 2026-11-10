using System.Collections.Generic;
using TowerStrategy.CameraControl;
using TowerStrategy.Citadel;
using TowerStrategy.Combat;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace TowerStrategy
{
    // Mouse/keyboard building: hover a cell to see a ghost (green = allowed, red = not), left click to build.
    public sealed partial class CitadelGame
    {
        static readonly (Key key, BuildTool tool)[] ToolKeys =
        {
            (Key.Digit1, BuildTool.Block), (Key.Digit2, BuildTool.Minigun), (Key.Digit3, BuildTool.Autocannon),
            (Key.Digit4, BuildTool.HeavyCannon), (Key.Digit5, BuildTool.Repair), (Key.Digit6, BuildTool.Demolish),
        };

        public BuildTool Tool { get; private set; } = BuildTool.Block;
        string message;
        float messageTime;
        int hoverRow = -1, hoverCol = -1;
        readonly Dictionary<BuildTool, GameObject> ghosts = new();
        readonly List<Rect> guiRects = new();
        LineRenderer rangeCircle, deadZoneCircle;
        Camera cam;

        void InitInput()
        {
            if (!Application.isPlaying)
                return;
            cam = Camera.main;
            rangeCircle = Circle("RangeCircle", new Color(0.4f, 0.85f, 1.6f, 0.9f));
            deadZoneCircle = Circle("DeadZoneCircle", new Color(1.6f, 0.45f, 0.3f, 0.8f));
        }

        LineRenderer Circle(string name, Color color)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(runtimeRoot, false);
            line.loop = true;
            line.positionCount = 96;
            line.widthMultiplier = 0.25f;
            line.useWorldSpace = true;
            line.sharedMaterial = palette.FxAdditive;
            line.startColor = line.endColor = color;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.enabled = false;
            return line;
        }

        // After every Awake, so the orbit camera's own initial view does not override this one.
        void Start()
        {
            if (cam != null && cam.TryGetComponent(out OrbitCamera orbit))
                orbit.SetView(35f, 32f, 62f, Vector3.zero);
        }

        public void SelectTool(BuildTool tool)
        {
            Tool = tool;
            ShowMessage(null);
        }

        void ShowMessage(string text)
        {
            message = text;
            messageTime = 3.5f;
        }

        void RaiseCore()
        {
            TryRaiseCore(out var text);
            ShowMessage(text);
        }

        void UpdateInput()
        {
            messageTime -= Time.unscaledDeltaTime;
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard != null)
            {
                foreach (var (key, tool) in ToolKeys)
                    if (keyboard[key].wasPressedThisFrame)
                        SelectTool(tool);
                if (keyboard.uKey.wasPressedThisFrame)
                    RaiseCore();
                if (keyboard.escapeKey.wasPressedThisFrame)
                    SelectTool(BuildTool.None);
            }

            UpdateHover(mouse);
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && hoverRow >= 0 && !PointerOverGui(mouse))
            {
                if (CitadelModel.IsCore(hoverRow, hoverCol))
                    RaiseCore();
                else if (Tool != BuildTool.None)
                {
                    TryBuild(Tool, hoverRow, hoverCol, out var text);
                    ShowMessage(text);
                }
            }
        }

        bool PointerOverGui(Mouse mouse)
        {
            Vector2 p = mouse.position.ReadValue();
            var gui = new Vector2(p.x, Screen.height - p.y) / guiScale;
            foreach (var r in guiRects)
                if (r.Contains(gui))
                    return true;
            return false;
        }

        void UpdateHover(Mouse mouse)
        {
            hoverRow = hoverCol = -1;
            foreach (var g in ghosts.Values)
                g.SetActive(false);
            if (rangeCircle != null)
                rangeCircle.enabled = deadZoneCircle.enabled = false;
            if (cam == null || mouse == null || PointerOverGui(mouse))
                return;

            Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
            float best = float.MaxValue;
            for (int r = 0; r < CitadelModel.Size; r++)
            for (int c = 0; c < CitadelModel.Size; c++)
                if (view.ColumnBounds(r, c).IntersectRay(ray, out float d) && d < best)
                {
                    best = d;
                    hoverRow = r;
                    hoverCol = c;
                }
            if (hoverRow < 0)
                return;

            UpdateGhost();
            UpdateRangeCircle();
        }

        void UpdateGhost()
        {
            if (Tool == BuildTool.None || Tool == BuildTool.Demolish || CitadelModel.IsCore(hoverRow, hoverCol))
                return;
            bool ok = CanBuild(Tool, hoverRow, hoverCol, out _);
            var ghost = Ghost(Tool);
            Vector3 top = CitadelModel.CellCenter(hoverRow, hoverCol) + Vector3.up * view.ColumnTop(hoverRow, hoverCol);
            ghost.transform.position = Tool == BuildTool.Block ? top : top + Vector3.up * CitadelParts.PlatformHeight;
            var yaw = ghost.transform.Find("Yaw");
            if (yaw != null)
                yaw.localRotation = CitadelView.Outward(hoverRow, hoverCol);
            ghost.SetActive(true);
            Hologram.SetProgress(ghost, 1f, ok ? Hologram.AllowedColor : Hologram.DeniedColor);
        }

        GameObject Ghost(BuildTool tool)
        {
            if (ghosts.TryGetValue(tool, out var ghost))
                return ghost;
            ghost = tool == BuildTool.Block
                ? CitadelParts.Block(runtimeRoot, palette)
                : CitadelParts.Module(runtimeRoot, CitadelModel.ToModule(tool), palette).Root;
            ghost.name = "Ghost_" + tool;
            Hologram.Apply(ghost, palette.Hologram);
            ghosts[tool] = ghost;
            return ghost;
        }

        // Shows how far the hovered weapon (or the one about to be built) reaches, and the ring right around
        // the column it cannot hit because its barrel does not dip that low.
        void UpdateRangeCircle()
        {
            int r = hoverRow, c = hoverCol;
            if (CitadelModel.IsCore(r, c))
                return;
            var module = Model.Module[r, c];
            int height = Model.Height[r, c];
            var toolModule = CitadelModel.ToModule(Tool);
            if (toolModule != ModuleType.None && module == ModuleType.None)
                module = toolModule;
            else if (Tool == BuildTool.Block && module != ModuleType.None)
                height++;
            float range = WeaponStats.Range(module, height);
            if (range <= 0f)
                return;
            Vector3 centre = CitadelModel.CellCenter(r, c) + Vector3.up * 0.25f;
            SetCircle(rangeCircle, centre, range);
            SetCircle(deadZoneCircle, centre, WeaponStats.DeadZone(module, height));
        }

        static void SetCircle(LineRenderer line, Vector3 centre, float radius)
        {
            for (int i = 0; i < line.positionCount; i++)
            {
                float a = i / (float)line.positionCount * Mathf.PI * 2f;
                line.SetPosition(i, centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius);
            }
            line.enabled = true;
        }
    }
}
