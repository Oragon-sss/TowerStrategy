using TowerStrategy.Citadel;
using TowerStrategy.Combat;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TowerStrategy
{
    // Temporary test HUD (IMGUI): resources, construction queue, build toolbar and test controls.
    public sealed partial class CitadelGame
    {
        const float RefHeight = 1080f;
        static readonly (BuildTool tool, string key, string name)[] Toolbar =
        {
            (BuildTool.Block, "1", "Блок"), (BuildTool.Minigun, "2", "Миниган"), (BuildTool.Autocannon, "3", "Автопушка"),
            (BuildTool.HeavyCannon, "4", "Тяж. пушка"), (BuildTool.Repair, "5", "Ремонт"), (BuildTool.Demolish, "6", "Снести"),
        };

        float guiScale = 1f;
        GUIStyle label, small, big, button, center;
        Texture2D panelTexture;

        void OnGUI()
        {
            if (Model == null)
                return;
            guiScale = Screen.height / RefHeight;
            GUI.matrix = Matrix4x4.Scale(new Vector3(guiScale, guiScale, 1f));
            float width = Screen.width / guiScale;
            EnsureStyles();
            guiRects.Clear();

            DrawStatus(new Rect(16f, 16f, 380f, 300f));
            DrawTestPanel(new Rect(width - 296f, 16f, 280f, 456f));
            DrawToolbar(width);
            DrawHoverInfo();
            if (messageTime > 0f && !string.IsNullOrEmpty(message))
                GUI.Label(new Rect(width * 0.5f - 400f, RefHeight - 190f, 800f, 32f), message, center);
            if (GameOver)
                DrawGameOver(width);
        }

        Rect Panel(Rect rect)
        {
            GUI.DrawTexture(rect, panelTexture);
            guiRects.Add(rect);
            return new Rect(rect.x + 14f, rect.y + 10f, rect.width - 28f, rect.height - 20f);
        }

        void DrawStatus(Rect rect)
        {
            GUILayout.BeginArea(Panel(rect));
            GUILayout.Label($"Металл  <b>{Metal}</b>", big);
            GUILayout.Label($"Прочность ядра  {Mathf.CeilToInt(CoreHealth)} / {Mathf.CeilToInt(CoreMaxHealth)}", label);
            Rect bar = GUILayoutUtility.GetRect(320f, 12f);
            GUI.DrawTexture(bar, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0f, new Color(1f, 1f, 1f, 0.15f), 0f, 0f);
            float k = CoreHealth / CoreMaxHealth;
            var fill = new Rect(bar.x, bar.y, bar.width * k, bar.height);
            var color = k > 0.6f ? new Color(0.37f, 0.83f, 0.65f) : k > 0.3f ? new Color(1f, 0.76f, 0.29f) : new Color(1f, 0.42f, 0.42f);
            GUI.DrawTexture(fill, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0f, color, 0f, 0f);
            GUILayout.Space(6f);
            GUILayout.Label($"Уровень ядра  {Model.CoreLevel} / {CitadelModel.MaxCoreLevel}", label);
            GUILayout.Label($"Жуков на поле  {EnemyCount}     Убито  {Kills}", label);
            GUILayout.Space(6f);
            GUILayout.Label($"Стройка ({ConstructionSystem.Parallel} одновременно)", small);
            if (Jobs.Count == 0)
                GUILayout.Label("—", small);
            for (int i = 0; i < Jobs.Count && i < 5; i++)
            {
                var j = Jobs[i];
                string state = i < ConstructionSystem.Parallel ? $"{Mathf.RoundToInt(j.Progress * 100f)}%" : "в очереди";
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
            GUILayout.Label($"Волна {WaveNumber}", small);
            if (GUILayout.Button(AutoWaves ? "Авто-волны: вкл" : "Авто-волны: выкл", button))
                AutoWaves = !AutoWaves;
            if (GUILayout.Button("+10 мелких жуков", button))
                SpawnSmall(10);
            if (GUILayout.Button("+1 тяжёлый жук", button))
                SpawnHeavy(1);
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
                    BuildTool.Block => $"от {CitadelModel.BlockCost(1)}",
                    BuildTool.Demolish => "возврат 50%",
                    _ => CitadelModel.ModuleCost(CitadelModel.ToModule(tool)).ToString(),
                };
                GUI.backgroundColor = Tool == tool ? new Color(0.4f, 0.75f, 1f) : normal;
                if (GUI.Button(new Rect(x, y, w, h), $"{key}  {name}\n<size=15>{cost}</size>", button))
                    SelectTool(Tool == tool ? BuildTool.None : tool);
                x += w + gap;
            }
            GUI.backgroundColor = normal;
            string coreCost = Model.CoreLevel >= CitadelModel.MaxCoreLevel ? "макс." : CitadelModel.CoreCost(Model.CoreLevel + 1).ToString();
            if (GUI.Button(new Rect(x, y, w, h), $"U  Ядро ↑\n<size=15>{coreCost}</size>", button))
                RaiseCore();
            GUI.Label(new Rect(area.x, area.yMax + 2f, area.width, 24f),
                "ЛКМ — строить   ПКМ / Q E — вращать   колесо — зум   WASD — сдвиг   Esc — снять инструмент", center);
        }

        void DrawHoverInfo()
        {
            if (hoverRow < 0)
                return;
            int r = hoverRow, c = hoverCol;
            string text;
            if (CitadelModel.IsCore(r, c))
                text = $"Ядро, уровень {Model.CoreLevel}. Клик — поднять ядро";
            else
            {
                int h = Model.Height[r, c];
                text = $"Колонна: высота {h} из {Mathf.Max(0, Model.Cap(r, c))}";
                var module = Model.Module[r, c];
                if (module != ModuleType.None)
                {
                    text += $"  •  {CitadelModel.ModuleName(module)}";
                    float range = WeaponStats.Range(module, h);
                    if (range > 0f)
                        text += $", бьёт на {range:0} м, вплотную не достаёт ближе {WeaponStats.DeadZone(module, h):0} м";
                }
                if (Tool != BuildTool.None && Tool != BuildTool.Demolish)
                {
                    bool ok = CanBuild(Tool, r, c, out var reason);
                    text += ok ? $"  •  построить за {Cost(Tool, r, c)}" : $"  •  {reason}";
                }
            }
            var rect = new Rect(16f, RefHeight - 190f, 1100f, 30f);
            GUI.Label(rect, text, label);
        }

        void DrawGameOver(float width)
        {
            var rect = new Rect(width * 0.5f - 220f, RefHeight * 0.5f - 90f, 440f, 180f);
            GUILayout.BeginArea(Panel(rect));
            GUILayout.Label("Цитадель пала", big);
            GUILayout.Label($"Продержались {WaveNumber} волн, убито жуков: {Kills}", label);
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
