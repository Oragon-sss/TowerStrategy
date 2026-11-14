using System.Collections.Generic;
using TowerStrategy.CameraControl;
using TowerStrategy.Citadel;
using TowerStrategy.Combat;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace TowerStrategy
{
    // Mouse/keyboard building. Towers go on any free ground inside the territory (click an existing tower to add
    // a storey), guns go on tower roofs. Walls are drawn: hold the button and the wall follows the cursor along
    // any path; hold Shift for a straight line at any angle. A ghost shows what will be built: green = allowed,
    // red = not.
    public sealed partial class CitadelGame
    {
        static readonly (Key key, BuildTool tool)[] ToolKeys =
        {
            (Key.Digit1, BuildTool.Tower), (Key.Digit2, BuildTool.Minigun), (Key.Digit3, BuildTool.Autocannon),
            (Key.Digit4, BuildTool.HeavyCannon), (Key.Digit5, BuildTool.Wall), (Key.Digit6, BuildTool.Demolish),
            (Key.Digit7, BuildTool.RepairBay), (Key.Digit8, BuildTool.Workshop), (Key.Digit9, BuildTool.AirDefense),
        };

        public BuildTool Tool { get; private set; } = BuildTool.Tower;
        string message;
        float messageTime;
        Structure hoverStructure;
        Vector2Int hoverCell;
        bool hasHover;
        readonly List<Vector2Int> wallPath = new();   // the stroke being drawn
        bool drawingWall;
        bool moduleRotated;
        readonly Dictionary<BuildTool, GameObject> ghosts = new();
        readonly List<GameObject> wallGhosts = new();
        readonly List<Rect> guiRects = new();
        LineRenderer rangeCircle, deadZoneCircle, territoryCircle;
        Camera cam;

        void InitInput()
        {
            if (!Application.isPlaying)
                return;
            cam = Camera.main;
            rangeCircle = Line("RangeCircle", new Color(0.4f, 0.85f, 1.6f, 0.9f), 96, true);
            deadZoneCircle = Line("DeadZoneCircle", new Color(1.6f, 0.45f, 0.3f, 0.8f), 96, true);
            territoryCircle = Line("TerritoryCircle", new Color(1.2f, 1.0f, 0.5f, 0.6f), 128, true);
        }

        LineRenderer Line(string name, Color color, int points, bool loop)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(runtimeRoot, false);
            line.loop = loop;
            line.positionCount = points;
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
                orbit.SetView(35f, 34f, 70f, Vector3.zero);
        }

        public void SelectTool(BuildTool tool)
        {
            Tool = tool;
            drawingWall = false;
            ShowMessage(null);
        }

        void ShowMessage(string text)
        {
            message = text;
            messageTime = 3.5f;
        }

        void CallWave()
        {
            if (CallNextWave(out var text) && text != null)
                ShowMessage(text);
        }

        void RaiseKeep()
        {
            TryRaiseKeep(out var text);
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
                    RaiseKeep();
                if (keyboard.nKey.wasPressedThisFrame)
                    CallWave();
                if (keyboard.rKey.wasPressedThisFrame)
                    moduleRotated = !moduleRotated;
                if (keyboard.escapeKey.wasPressedThisFrame)
                    SelectTool(BuildTool.None);
            }

            UpdateHover(mouse);
            if (mouse != null && !hasHover && mouse.leftButton.wasReleasedThisFrame)
                drawingWall = false;   // the stroke ended off the ground: drop it
            if (mouse == null || !hasHover)
                return;
            string text = null;
            if (Tool == BuildTool.Wall)
            {
                if (mouse.leftButton.wasPressedThisFrame && !PointerOverGui(mouse))
                {
                    drawingWall = true;
                    wallPath.Clear();
                    wallPath.Add(hoverCell);
                }
                if (drawingWall)
                    ExtendWall(keyboard != null && keyboard.shiftKey.isPressed);
                if (mouse.leftButton.wasReleasedThisFrame && drawingWall)
                {
                    TryBuildWallPath(wallPath, out text);
                    drawingWall = false;
                    ShowMessage(text);
                }
                return;
            }
            if (!mouse.leftButton.wasPressedThisFrame || PointerOverGui(mouse))
                return;
            switch (Tool)
            {
                case BuildTool.Tower:
                    TryBuildTower(hoverCell.x, hoverCell.y, out text);
                    break;
                case BuildTool.Minigun:
                case BuildTool.Autocannon:
                case BuildTool.HeavyCannon:
                case BuildTool.AirDefense:
                    TryBuildGun(hoverStructure, Fortress.ToGun(Tool), out text);
                    break;
                case BuildTool.Demolish:
                    TryDemolish(hoverStructure, out text);
                    break;
                case BuildTool.RepairBay:
                case BuildTool.Workshop:
                    TryBuildModule(ModuleKind(Tool), hoverCell.x, hoverCell.y, moduleRotated, out text);
                    break;
                default:
                    return;
            }
            ShowMessage(text);
        }

        // The stroke follows the cursor; with Shift it is one straight line from where the stroke began.
        void ExtendWall(bool straight)
        {
            var last = wallPath[^1];
            if (straight)
            {
                var first = wallPath[0];
                wallPath.Clear();
                wallPath.AddRange(Fortress.WallLine(first, hoverCell));
            }
            else if (last != hoverCell && wallPath.Count < 400)
            {
                var step = Fortress.WallLine(last, hoverCell);
                for (int i = 1; i < step.Count; i++)
                    Fortress.ExtendStroke(wallPath, step[i]);
            }
        }

        // What the wall tool would build right now: the stroke in progress, or the single metre under the cursor.
        List<Vector2Int> WallPreview() => drawingWall ? wallPath : new List<Vector2Int> { hoverCell };

        static bool IsModuleTool(BuildTool tool) => tool == BuildTool.RepairBay || tool == BuildTool.Workshop;
        static StructureKind ModuleKind(BuildTool tool) => tool == BuildTool.Workshop ? StructureKind.Workshop : StructureKind.RepairBay;

        bool PointerOverGui(Mouse mouse)
        {
            Vector2 p = mouse.position.ReadValue();
            var gui = new Vector2(p.x, Screen.height - p.y) / guiScale;
            foreach (var r in guiRects)
                if (r.Contains(gui))
                    return true;
            return false;
        }

        // What is under the cursor: the nearest structure the ray hits, otherwise the ground cell.
        void UpdateHover(Mouse mouse)
        {
            hoverStructure = null;
            hasHover = false;
            foreach (var g in ghosts.Values)
                g.SetActive(false);
            foreach (var g in wallGhosts)
                g.SetActive(false);
            if (rangeCircle == null)
                return;
            rangeCircle.enabled = deadZoneCircle.enabled = false;
            territoryCircle.enabled = Tool != BuildTool.None && Tool != BuildTool.Demolish;
            if (territoryCircle.enabled)
                SetCircle(territoryCircle, Vector3.up * 0.2f, Fortress.TerritoryRadius);
            if (cam == null || mouse == null || PointerOverGui(mouse))
                return;

            Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
            float best = float.MaxValue;
            foreach (var s in Fortress.Structures)
                if (view.Bounds(s).IntersectRay(ray, out float d) && d < best)
                {
                    best = d;
                    hoverStructure = s;
                }
            if (hoverStructure != null && Tool != BuildTool.Wall && !IsModuleTool(Tool))
            {
                hoverCell = new Vector2Int(hoverStructure.X + hoverStructure.SizeX / 2, hoverStructure.Z + hoverStructure.SizeZ / 2);
                hasHover = true;
            }
            else if (ray.direction.y < -1e-4f)
            {
                Vector3 p = ray.origin + ray.direction * (-ray.origin.y / ray.direction.y);
                hoverCell = new Vector2Int(Fortress.ToCell(p.x), Fortress.ToCell(p.z));
                hasHover = Fortress.InGrid(hoverCell.x, hoverCell.y);
            }
            if (!hasHover)
                return;
            UpdateGhost();
            UpdateRangeCircle();
        }

        void UpdateGhost()
        {
            Vector3 cell = Fortress.CellCenter(hoverCell.x, hoverCell.y);
            if (Tool == BuildTool.Wall)
            {
                // A ghost post on every metre that would be built; the whole line in red if it cannot be.
                var path = WallPreview();
                bool ok = CanBuildWallPath(path, out _, out var cells);
                if (!ok)
                    cells = path;
                for (int i = 0; i < cells.Count; i++)
                {
                    if (i == wallGhosts.Count)
                    {
                        var post = CitadelParts.WallPost(runtimeRoot, palette);
                        CitadelParts.WallPillar(post.transform.Find("Body"), palette, false);
                        post.name = "Ghost_Wall";
                        Hologram.Apply(post, palette.Hologram);
                        wallGhosts.Add(post);
                    }
                    wallGhosts[i].transform.position = Fortress.CellCenter(cells[i].x, cells[i].y);
                    wallGhosts[i].SetActive(true);
                    Hologram.SetProgress(wallGhosts[i], 1f, ok ? Hologram.AllowedColor : Hologram.DeniedColor);
                }
                return;
            }
            if (IsModuleTool(Tool))
            {
                bool can = CanBuildModule(ModuleKind(Tool), hoverCell.x, hoverCell.y, moduleRotated, out _, out var rect);
                var building = Ghost(Tool);
                building.transform.position = new Vector3(rect.x - Fortress.Half + rect.width * 0.5f, 0f, rect.y - Fortress.Half + rect.height * 0.5f);
                building.transform.rotation = rect.width > rect.height ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
                building.SetActive(true);
                Hologram.SetProgress(building, 1f, can ? Hologram.AllowedColor : Hologram.DeniedColor);
                return;
            }
            var gun = Fortress.ToGun(Tool);
            if (Tool != BuildTool.Tower && gun == ModuleType.None)
                return;
            bool allowed;
            Vector3 at;
            if (Tool == BuildTool.Tower)
            {
                allowed = CanBuildTower(hoverCell.x, hoverCell.y, out _, out _);
                at = hoverStructure != null ? hoverStructure.Center + Vector3.up * view.Top(hoverStructure) : cell;
            }
            else
            {
                if (hoverStructure == null || hoverStructure.Kind != StructureKind.Tower)
                    return;
                allowed = CanBuildGun(hoverStructure, gun, out _);
                at = hoverStructure.Center + Vector3.up * (view.Top(hoverStructure) + CitadelParts.PlatformHeight);
            }
            var ghost = Ghost(Tool);
            ghost.transform.position = at;
            var yaw = ghost.transform.Find("Yaw");
            if (yaw != null)
                yaw.localRotation = FortressView.Outward(at);
            ghost.SetActive(true);
            Hologram.SetProgress(ghost, 1f, allowed ? Hologram.AllowedColor : Hologram.DeniedColor);
        }

        GameObject Ghost(BuildTool tool)
        {
            if (ghosts.TryGetValue(tool, out var ghost))
                return ghost;
            ghost = tool == BuildTool.Tower ? CitadelParts.TowerBlock(runtimeRoot, palette)
                : IsModuleTool(tool) ? CitadelParts.ModuleBuilding(runtimeRoot, ModuleKind(tool), palette)
                : CitadelParts.Module(runtimeRoot, Fortress.ToGun(tool), palette).Root;
            ghost.name = "Ghost_" + tool;
            Hologram.Apply(ghost, palette.Hologram);
            ghosts[tool] = ghost;
            return ghost;
        }

        // Shows how far the hovered gun (or the one about to be built) reaches, and the ring right around
        // the tower it cannot hit because its barrel does not dip that low.
        void UpdateRangeCircle()
        {
            var s = hoverStructure;
            if (s == null || s.Kind != StructureKind.Tower)
                return;
            var gun = s.Gun != ModuleType.None ? s.Gun : Fortress.ToGun(Tool);
            int levels = s.Levels + (Tool == BuildTool.Tower && s.Gun != ModuleType.None ? 1 : 0);
            float range = WeaponStats.Range(gun, levels);
            if (range <= 0f)
                return;
            Vector3 centre = s.Center + Vector3.up * 0.25f;
            SetCircle(rangeCircle, centre, range);
            SetCircle(deadZoneCircle, centre, WeaponStats.DeadZone(gun, levels));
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
