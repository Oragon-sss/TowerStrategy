using TowerStrategy.Citadel;
using TowerStrategy.Combat;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TowerStrategy
{
    // Temporary test HUD (IMGUI): resources, construction queue, build toolbar, health bars and test controls.
    public sealed partial class CitadelGame
    {
        const float RefHeight = 1080f;
        static readonly (BuildTool tool, string key, string name)[] Toolbar =
        {
            (BuildTool.Tower, "1", "Башня"), (BuildTool.Minigun, "2", "Миниган"), (BuildTool.Autocannon, "3", "Автопушка"),
            (BuildTool.HeavyCannon, "4", "Тяж. пушка"), (BuildTool.Wall, "5", "Стена"), (BuildTool.Demolish, "6", "Снести"),
            (BuildTool.RepairBay, "7", "Рем. дроны"), (BuildTool.Workshop, "8", "Мастерская"), (BuildTool.AirDefense, "9", "ПВО"),
        };

        float guiScale = 1f;
        GUIStyle label, small, big, button, center;
        Texture2D panelTexture;

        void OnGUI()
        {
            if (Fortress == null)
                return;
            guiScale = Screen.height / RefHeight;
            GUI.matrix = Matrix4x4.Scale(new Vector3(guiScale, guiScale, 1f));
            float width = Screen.width / guiScale;
            EnsureStyles();
            guiRects.Clear();

            DrawHealthBars();
            DrawStatus(new Rect(16f, 16f, 400f, 360f));
            DrawWavePanel(width);
            DrawTestPanel(new Rect(width - 296f, 16f, 280f, 540f));
            DrawToolbar(width);
            DrawHoverInfo();
            if (messageTime > 0f && !string.IsNullOrEmpty(message))
                GUI.Label(new Rect(width * 0.5f - 400f, RefHeight - 190f, 800f, 32f), message, center);
            if (GameOver)
                DrawGameOver(width);
            else if (Victory)
                DrawVictory(width);
        }

        // Top centre: which wave, the countdown to the next one with a button to call it early, or what is left.
        void DrawWavePanel(float width)
        {
            var rect = new Rect(width * 0.5f - 210f, 16f, 420f, WaveActive || Victory ? 74f : 112f);
            GUILayout.BeginArea(Panel(rect));
            string title = WaveNumber == 0 ? $"Волна 0 / {WaveCount}" : $"Волна {WaveNumber} / {WaveCount}";
            if (Victory)
                GUILayout.Label($"{title}  •  все волны отбиты", label);
            else if (WaveActive)
            {
                GUILayout.Label($"<b>{title}</b>  •  идёт бой", label);
                GUILayout.Label($"Жуков на поле {EnemyCount}, ещё подходит {BugsLeftToSpawn}", small);
            }
            else
            {
                int s = Mathf.CeilToInt(Mathf.Max(Countdown, 0f));
                GUILayout.Label($"<b>{title}</b>  •  до прибытия {s / 60}:{s % 60:00}", label);
                GUILayout.Label(Preview(WaveNumber + 1), small);
                if (GUILayout.Button($"Вызвать волну сейчас (N)  +{EarlyCallBonus} металла", button))
                    CallWave();
            }
            GUILayout.EndArea();
        }

        // What the next wave brings, so the player can prepare.
        static string Preview(int wave)
        {
            if (wave < 1 || wave > WaveCount)
                return "";
            int small = 0, medium = 0, heavy = 0, flyers = 0;
            foreach (var g in Plan[wave - 1])
                switch (g.Kind)
                {
                    case Bug.Small: small += g.Count; break;
                    case Bug.Medium: medium += g.Count; break;
                    case Bug.Heavy: heavy += g.Count; break;
                    default: flyers += g.Count; break;
                }
            var parts = new System.Collections.Generic.List<string>();
            if (small > 0) parts.Add($"мелких {small}");
            if (medium > 0) parts.Add($"средних {medium}");
            if (heavy > 0) parts.Add($"тяжёлых {heavy}");
            if (flyers > 0) parts.Add($"летающих {flyers}");
            return "Идут: " + string.Join(", ", parts);
        }

        void DrawVictory(float width)
        {
            var rect = new Rect(width * 0.5f - 240f, RefHeight * 0.5f - 100f, 480f, 200f);
            GUILayout.BeginArea(Panel(rect));
            GUILayout.Label("Победа!", big);
            GUILayout.Label($"Все {WaveCount} волн отбиты. Убито жуков: {Kills}", label);
            GUILayout.Label($"Донжон {Mathf.CeilToInt(Fortress.Keep.Health)} / {Mathf.CeilToInt(Fortress.Keep.MaxHealth)}, потеряно построек: {StructuresLost}", label);
            GUILayout.Space(10f);
            if (GUILayout.Button("Начать заново", button))
                Restart();
            GUILayout.EndArea();
        }

        Rect Panel(Rect rect)
        {
            GUI.DrawTexture(rect, panelTexture);
            guiRects.Add(rect);
            return new Rect(rect.x + 14f, rect.y + 10f, rect.width - 28f, rect.height - 20f);
        }

        static Color HealthColor(float k) =>
            k > 0.6f ? new Color(0.37f, 0.83f, 0.65f) : k > 0.3f ? new Color(1f, 0.76f, 0.29f) : new Color(1f, 0.42f, 0.42f);

        static void Bar(Rect bar, float k)
        {
            GUI.DrawTexture(bar, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0f, new Color(0f, 0f, 0f, 0.55f), 0f, 0f);
            var fill = new Rect(bar.x + 1f, bar.y + 1f, (bar.width - 2f) * Mathf.Clamp01(k), bar.height - 2f);
            GUI.DrawTexture(fill, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0f, HealthColor(k), 0f, 0f);
        }

        // A bar over every damaged structure.
        void DrawHealthBars()
        {
            if (cam == null)
                return;
            foreach (var s in Fortress.Structures)
            {
                if (!s.Built || s.Health >= s.MaxHealth - 0.5f)
                    continue;
                Vector3 p = cam.WorldToScreenPoint(s.Center + Vector3.up * (view.Top(s) + (s.Kind == StructureKind.Wall ? 0.6f : 3.4f)));
                if (p.z <= 0f)
                    continue;
                float w = s.Kind == StructureKind.Wall ? 26f : s.Kind == StructureKind.Keep ? 120f : 64f;
                Bar(new Rect(p.x / guiScale - w * 0.5f, (Screen.height - p.y) / guiScale, w, s.Kind == StructureKind.Wall ? 5f : 8f), s.Health / s.MaxHealth);
            }
        }

        void DrawStatus(Rect rect)
        {
            var keep = Fortress.Keep;
            GUILayout.BeginArea(Panel(rect));
            GUILayout.Label($"Металл  <b>{Metal}</b>", big);
            GUILayout.Label($"Прочность донжона  {Mathf.CeilToInt(keep.Health)} / {Mathf.CeilToInt(keep.MaxHealth)}", label);
            Bar(GUILayoutUtility.GetRect(320f, 12f), keep.Health / keep.MaxHealth);
            GUILayout.Space(6f);
            GUILayout.Label($"Уровень донжона  {keep.Levels} / {Fortress.MaxKeepLevel}", label);
            GUILayout.Label($"Территория  {Fortress.TerritoryRadius:0} м     Башни до  {Fortress.MaxTowerLevels} эт.", label);
            GUILayout.Label($"Модули  {Fortress.ModuleCount} / {Fortress.MaxModules}     Рем. дронов  {RepairDrones}", label);
            GUILayout.Label($"Жуков на поле  {EnemyCount}     Убито  {Kills}", label);
            GUILayout.Space(6f);
            GUILayout.Label($"Стройка ({construction.Parallel} одновременно)", small);
            if (Jobs.Count == 0)
                GUILayout.Label("—", small);
            for (int i = 0; i < Jobs.Count && i < 5; i++)
            {
                var j = Jobs[i];
                string state = i >= construction.Parallel ? "в очереди"
                    : j.Blocked ? $"{Mathf.RoundToInt(j.Progress * 100f)}%, мешает жук"
                    : !j.Attended ? $"{Mathf.RoundToInt(j.Progress * 100f)}%, летит дрон"
                    : $"{Mathf.RoundToInt(j.Progress * 100f)}%";
                GUILayout.Label($"  {j.Title} — {state}", small);
            }
            if (Jobs.Count > 5)
                GUILayout.Label($"  … и ещё {Jobs.Count - 5}", small);
            GUILayout.EndArea();
        }

        void DrawTestPanel(Rect rect)
        {
            GUILayout.BeginArea(Panel(rect));
            GUILayout.Label("Тест", label);
            if (GUILayout.Button(AutoWaves ? "Волны идут: вкл" : "Волны идут: выкл", button))
                AutoWaves = !AutoWaves;
            if (GUILayout.Button("+10 мелких жуков", button))
                SpawnSmall(10);
            if (GUILayout.Button("+3 средних жука", button))
                SpawnMedium(3);
            if (GUILayout.Button("+1 тяжёлый жук", button))
                SpawnHeavy(1);
            if (GUILayout.Button("+5 летающих жуков", button))
                SpawnFlying(5);
            if (GUILayout.Button("Рой: 12 летающих", button))
                SpawnFlying(12);
            if (GUILayout.Button("Убрать всех жуков", button))
                KillAllEnemies();
            if (GUILayout.Button(Turrets.WallsBlockShots ? "Стены закрывают: вкл" : "Стены закрывают: выкл", button))
                Turrets.WallsBlockShots = !Turrets.WallsBlockShots;
            if (GUILayout.Button(Turrets.SmartTargeting ? "Распределение целей: вкл" : "Распределение целей: выкл", button))
                Turrets.SmartTargeting = !Turrets.SmartTargeting;
            if (GUILayout.Button("+500 металла", button))
                AddMetal(500);
            if (GUILayout.Button($"Скорость ×{Time.timeScale:0}", button))
                Time.timeScale = Time.timeScale >= 4f ? 1f : Time.timeScale * 2f;
            if (GUILayout.Button("Начать заново", button))
                Restart();
            GUILayout.EndArea();
        }

        void DrawToolbar(float width)
        {
            const float w = 120f, h = 64f, gap = 8f;
            int count = Toolbar.Length + 1;
            float total = count * w + (count - 1) * gap;
            var area = new Rect(width * 0.5f - total * 0.5f - 12f, RefHeight - h - 40f, total + 24f, h + 24f);
            Panel(area);
            float x = area.x + 12f, y = area.y + 12f;
            var normal = GUI.backgroundColor;
            foreach (var (tool, key, name) in Toolbar)
            {
                string cost = tool switch
                {
                    BuildTool.Tower => $"от {Fortress.TowerCost(1)}",
                    BuildTool.Wall => $"{Fortress.WallCost} за метр",
                    BuildTool.Demolish => "возврат 50%",
                    BuildTool.RepairBay or BuildTool.Workshop => Fortress.ModuleCost(ModuleKind(tool)).ToString(),
                    _ => Fortress.GunCost(Fortress.ToGun(tool)).ToString(),
                };
                GUI.backgroundColor = Tool == tool ? new Color(0.4f, 0.75f, 1f) : normal;
                if (GUI.Button(new Rect(x, y, w, h), $"{key}  {name}\n<size=15>{cost}</size>", button))
                    SelectTool(Tool == tool ? BuildTool.None : tool);
                x += w + gap;
            }
            GUI.backgroundColor = normal;
            int level = Fortress.Keep.Levels;
            string keepCost = level >= Fortress.MaxKeepLevel ? "макс." : Fortress.KeepCost(level + 1).ToString();
            if (GUI.Button(new Rect(x, y, w, h), $"U  Донжон ↑\n<size=15>{keepCost}</size>", button))
                RaiseKeep();
            GUI.Label(new Rect(area.x - 200f, area.yMax + 2f, area.width + 400f, 24f),
                "ЛКМ — строить   стена: зажать и вести, Shift — прямая   R — повернуть мастерскую   ПКМ / Q E — вращать   колесо — зум   WASD — сдвиг   Esc — снять инструмент", center);
        }

        void DrawHoverInfo()
        {
            if (!hasHover)
                return;
            string text = "";
            var s = hoverStructure;
            if (s != null)
            {
                text = $"{Fortress.KindName(s.Kind)}  {Mathf.CeilToInt(s.Health)} / {Mathf.CeilToInt(s.MaxHealth)}";
                if (s.Kind == StructureKind.Tower)
                {
                    text += $"  •  {s.Levels} эт. из {Fortress.MaxTowerLevels}";
                    if (s.Gun != ModuleType.None && WeaponStats.Get(s.Gun).AirOnly)
                        text += $"  •  {Fortress.GunName(s.Gun)}: ракеты с неконтактным взрывателем по летающим, бьёт на {WeaponStats.Range(s.Gun, s.Levels):0} м";
                    else if (s.Gun != ModuleType.None)
                        text += $"  •  {Fortress.GunName(s.Gun)}, бьёт на {WeaponStats.Range(s.Gun, s.Levels):0} м, вплотную не достаёт ближе {WeaponStats.DeadZone(s.Gun, s.Levels):0} м";
                    int jammers = Turrets.Jammers(s);
                    if (jammers > 0)
                        text += $"  •  <color=#ff8a6a>мешают летающие: {jammers}</color>";
                }
                else if (s.Kind == StructureKind.Keep)
                    text += $"  •  уровень {s.Levels}";
            }
            string reason = null;
            int cost = 0;
            bool ok = true;
            switch (Tool)
            {
                case BuildTool.Tower:
                    ok = CanBuildTower(hoverCell.x, hoverCell.y, out reason, out cost);
                    break;
                case BuildTool.Minigun:
                case BuildTool.Autocannon:
                case BuildTool.HeavyCannon:
                case BuildTool.AirDefense:
                    ok = CanBuildGun(s, Fortress.ToGun(Tool), out reason);
                    cost = Fortress.GunCost(Fortress.ToGun(Tool));
                    break;
                case BuildTool.RepairBay:
                case BuildTool.Workshop:
                    ok = CanBuildModule(ModuleKind(Tool), hoverCell.x, hoverCell.y, moduleRotated, out reason, out _);
                    cost = Fortress.ModuleCost(ModuleKind(Tool));
                    text = Tool == BuildTool.Workshop ? "Мастерская: +1 стройка одновременно, стройка на четверть быстрее"
                        : "Отсек ремонтных дронов: 2 дрона чинят повреждённые постройки";
                    break;
                case BuildTool.Wall:
                    ok = CanBuildWallPath(WallPreview(), out reason, out var cells);
                    cost = cells.Count * Fortress.WallCost;
                    if (ok)
                        text = $"Стена {cells.Count} м";
                    break;
                default:
                    cost = -1;
                    break;
            }
            if (cost >= 0)
                text += (text.Length > 0 ? "  •  " : "") + (ok ? $"построить за {cost}" : reason);
            GUI.Label(new Rect(16f, RefHeight - 190f, 1300f, 30f), text, label);
        }

        void DrawGameOver(float width)
        {
            var rect = new Rect(width * 0.5f - 220f, RefHeight * 0.5f - 90f, 440f, 180f);
            GUILayout.BeginArea(Panel(rect));
            GUILayout.Label("Донжон разрушен", big);
            GUILayout.Label($"Дошли до волны {WaveNumber} из {WaveCount}, убито жуков: {Kills}", label);
            GUILayout.Space(10f);
            if (GUILayout.Button("Начать заново", button))
                Restart();
            GUILayout.EndArea();
        }

        void Restart()
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }

        void EnsureStyles()
        {
            if (label != null)
                return;
            panelTexture = new Texture2D(1, 1);
            panelTexture.SetPixel(0, 0, new Color(0.09f, 0.07f, 0.12f, 0.78f));
            panelTexture.Apply();
            label = new GUIStyle(GUI.skin.label) { fontSize = 19, richText = true };
            label.normal.textColor = new Color(0.96f, 0.94f, 0.92f);
            small = new GUIStyle(label) { fontSize = 16 };
            small.normal.textColor = new Color(0.8f, 0.77f, 0.85f);
            big = new GUIStyle(label) { fontSize = 28, richText = true };
            center = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter, fontSize = 18 };
            button = new GUIStyle(GUI.skin.button) { fontSize = 18, richText = true };
        }
    }
}
