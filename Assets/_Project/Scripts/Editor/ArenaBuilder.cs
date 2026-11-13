using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TowerStrategy.CameraControl;
using TowerStrategy.Citadel;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace TowerStrategy.EditorTools
{
    // Builds the empty slice-1 arena (flat Mars-like plain, decor, sky, light, camera) from code,
    // so the whole location can be regenerated after tweaking the numbers below.
    public static class ArenaBuilder
    {
        const string Root = "Assets/_Project";
        const string ScenePath = Root + "/Scenes/Arena.unity";
        const string MaterialsDir = Root + "/Art/Materials";
        const string TerrainDir = Root + "/Art/Terrain";
        const string SettingsDir = Root + "/Settings";
        const string CitadelMaterialsDir = MaterialsDir + "/Citadel";
        const string EnemyPrefabsDir = Root + "/Prefabs/Enemies";
        const string SkyShaderName = "TowerStrategy/Sky";

        const string RocksDir = "Assets/ThirdParty/GameReady3D/Stylized_Rocks_and Cactus";
        const string StonesDir = "Assets/ThirdParty/PolyOne/Rocks Stylized";
        const string CrystalsDir = "Assets/ThirdParty/FinottiGames/LowPoly Crystals/Prefabs/Small_Cluster";
        const string GroundDir = "Assets/ThirdParty/Chromisu/Dirt";
        const string PipelineAssetPath = "Assets/Settings/PC_RPAsset.asset";

        const int Seed = 20261104;
        const float TerrainSize = 900f;
        const float ClearRadius = 46f;    // the fortress territory (up to 40 m), kept empty
        const float BattleRadius = 80f;   // enemies cross this ring, decor stays sparse
        const float EdgeRadius = 160f;    // dense rocks and crystals
        const float MesaInnerRadius = 230f;
        const float MesaOuterRadius = 400f;

        // Default view, also used for the sun and sky layout.
        const float ViewYaw = 35f;
        const float ViewPitch = 20f;
        const float ViewDistance = 100f;

        static readonly Color HorizonColor = new Color(0.95f, 0.68f, 0.56f);

        [MenuItem("TowerStrategy/Собрать арену")]
        public static void BuildFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            Build();
        }

        // Batch mode entry point: -executeMethod TowerStrategy.EditorTools.ArenaBuilder.BuildFromCommandLine [-arenaShots <dir>]
        public static void BuildFromCommandLine()
        {
            try
            {
                Build();
                string[] args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-arenaShots");
                if (i >= 0 && i + 1 < args.Length)
                    CaptureShots(args[i + 1]);
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        public static void Build()
        {
            foreach (string dir in new[] { Root + "/Scenes", MaterialsDir, TerrainDir, SettingsDir })
                EnsureFolder(dir);

            ConfigurePipeline();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            Light sun = CreateSun();
            Material sky = CreateSkyMaterial(sun.transform);
            ConfigureEnvironment(sky, sun);
            CreateVolume();
            CreateCamera();

            var arena = new GameObject("Arena").transform;
            CreateTerrain(arena);
            PlaceDecor(arena);
            CreateGame();

            EditorSceneManager.SaveScene(scene, ScenePath);
            AddSceneToBuild();
            AssetDatabase.SaveAssets();
            Debug.Log("[ArenaBuilder] Arena built: " + ScenePath);
        }

        static void ConfigurePipeline()
        {
            var asset = AssetDatabase.LoadAssetAtPath<Object>(PipelineAssetPath);
            if (asset == null)
                return;
            var so = new SerializedObject(asset);
            SetFloat(so, "m_ShadowDistance", 220f);
            SetInt(so, "m_ShadowCascadeCount", 3);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static Light CreateSun()
        {
            var go = new GameObject("Sun");
            go.transform.rotation = Quaternion.Euler(32f, ViewYaw + 45f, 0f);
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.86f, 0.72f);
            light.intensity = 1.6f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.8f;
            return light;
        }

        static Material CreateSkyMaterial(Transform sun)
        {
            var shader = Shader.Find(SkyShaderName);
            if (shader == null)
                throw new InvalidOperationException("Shader not found: " + SkyShaderName);
            var mat = new Material(shader) { name = "M_Sky" };

            Vector3 planetDir = Direction(ViewYaw + 30f, 14f);
            Vector3 right = Vector3.Cross(Vector3.up, planetDir).normalized;
            Vector3 axis = (Vector3.up - planetDir * 0.45f + right * 0.35f).normalized;

            mat.SetVector("_SunDirection", -sun.forward);
            mat.SetVector("_PlanetDirection", planetDir);
            mat.SetVector("_PlanetAxis", axis);
            mat.SetVector("_MoonDirection", Direction(ViewYaw - 24f, 6f));
            mat.SetColor("_HorizonColor", HorizonColor);
            return SaveMaterial(mat, MaterialsDir + "/M_Sky.mat");
        }

        static void ConfigureEnvironment(Material sky, Light sun)
        {
            RenderSettings.skybox = sky;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.86f, 0.64f, 0.7f);
            RenderSettings.ambientEquatorColor = new Color(0.93f, 0.66f, 0.54f);
            RenderSettings.ambientGroundColor = new Color(0.46f, 0.28f, 0.23f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = HorizonColor;
            RenderSettings.fogStartDistance = 180f;
            RenderSettings.fogEndDistance = 800f;

            var lighting = new LightingSettings { name = "ArenaLighting", bakedGI = false, realtimeGI = false };
            Lightmapping.lightingSettings = SaveAsset(lighting, SettingsDir + "/ArenaLighting.lighting");
        }

        static void CreateVolume()
        {
            string path = SettingsDir + "/ArenaVolumeProfile.asset";
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);

            var tonemapping = profile.Add<Tonemapping>(true);
            tonemapping.mode.Override(TonemappingMode.Neutral);
            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1f);
            bloom.intensity.Override(0.5f);
            bloom.scatter.Override(0.65f);
            var color = profile.Add<ColorAdjustments>(true);
            color.postExposure.Override(0.1f);
            color.contrast.Override(8f);
            color.saturation.Override(10f);
            var white = profile.Add<WhiteBalance>(true);
            white.temperature.Override(6f);
            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.18f);

            foreach (var component in profile.components)
            {
                component.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                AssetDatabase.AddObjectToAsset(component, profile);
            }
            EditorUtility.SetDirty(profile);

            var go = new GameObject("Global Volume");
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
        }

        static void CreateCamera()
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 58f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 1500f;
            cam.clearFlags = CameraClearFlags.Skybox;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = AntialiasingQuality.High;
            go.AddComponent<AudioListener>();
            go.AddComponent<OrbitCamera>().SetView(ViewYaw, ViewPitch, ViewDistance, Vector3.zero);
        }

        static void CreateTerrain(Transform parent)
        {
            var layers = new[]
            {
                Layer("Sand", "dirt_lighted", 18f, new Color(1f, 0.8f, 0.68f)),
                Layer("SandPebbles", "dirt_lighted_rocks", 18f, new Color(1f, 0.8f, 0.68f)),
                Layer("RedSand", "dirt_normal", 20f, new Color(1f, 0.74f, 0.62f)),
                Layer("Clay", "dirt_clay", 20f, new Color(1f, 0.9f, 0.85f)),
            };

            string path = TerrainDir + "/ArenaTerrain.asset";
            AssetDatabase.DeleteAsset(path);
            var data = new TerrainData { heightmapResolution = 129 };
            data.size = new Vector3(TerrainSize, 40f, TerrainSize);
            data.alphamapResolution = 1024;
            data.baseMapResolution = 1024;
            AssetDatabase.CreateAsset(data, path);
            data.terrainLayers = layers;
            data.SetAlphamaps(0, 0, PaintGround(data.alphamapResolution, layers.Length));

            var go = Terrain.CreateTerrainGameObject(data);
            go.name = "Ground";
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(-TerrainSize / 2f, 0f, -TerrainSize / 2f);
            var terrain = go.GetComponent<Terrain>();
            terrain.materialTemplate = GraphicsSettings.currentRenderPipeline.defaultTerrainMaterial
                ?? AssetDatabase.LoadAssetAtPath<Material>("Packages/com.unity.render-pipelines.universal/Runtime/Materials/TerrainLit.mat");
            terrain.basemapDistance = 2000f;
            terrain.drawInstanced = true;
            terrain.shadowCastingMode = ShadowCastingMode.Off;
            EditorUtility.SetDirty(data);
        }

        static TerrainLayer Layer(string name, string texture, float tile, Color tint)
        {
            string texPath = $"{GroundDir}/{texture}/{texture}_down.png";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex == null)
                throw new FileNotFoundException(texPath);
            var layer = new TerrainLayer
            {
                name = "TL_" + name,
                diffuseTexture = tex,
                tileSize = new Vector2(tile, tile),
                diffuseRemapMax = tint,
                smoothness = 0f,
                metallic = 0f,
            };
            return SaveAsset(layer, $"{TerrainDir}/TL_{name}.terrainlayer");
        }

        // Layer weights: 0 sand, 1 sand with pebbles, 2 redder sand patches, 3 clay accents.
        // Patches only tint the sand: dark layers at full weight read as shadows from a top-down camera.
        static float[,,] PaintGround(int res, int layerCount)
        {
            var maps = new float[res, res, layerCount];
            var rng = new Random(Seed);
            float ox = rng.Next(1000), oz = rng.Next(1000);
            for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                float wx = (x + 0.5f) / res * TerrainSize - TerrainSize / 2f;
                float wz = (y + 0.5f) / res * TerrainSize - TerrainSize / 2f;
                float dist = Mathf.Sqrt(wx * wx + wz * wz);

                float large = Mathf.PerlinNoise(ox + wx / 70f, oz + wz / 70f);
                float medium = Mathf.PerlinNoise(ox + 300 + wx / 22f, oz + wz / 22f);
                float small = Mathf.PerlinNoise(ox + 700 + wx / 8f, oz + wz / 8f);
                float calm = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ClearRadius * 0.9f, ClearRadius * 1.7f, dist));

                float patch = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f, 0.72f, large * 0.75f + medium * 0.25f)) * calm;
                float clay = patch * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 0.75f, medium)) * 0.35f;
                float pebbles = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f, 0.74f, small * 0.6f + medium * 0.4f))
                                * Mathf.Lerp(0.35f, 1f, Mathf.InverseLerp(BattleRadius, EdgeRadius, dist)) * calm;

                float w3 = clay;
                float w2 = patch * 0.85f - clay;
                float w1 = pebbles * (1f - patch);
                float w0 = Mathf.Max(0f, 1f - w1 - w2 - w3);
                float sum = w0 + w1 + w2 + w3;
                maps[y, x, 0] = w0 / sum;
                maps[y, x, 1] = w1 / sum;
                maps[y, x, 2] = w2 / sum;
                maps[y, x, 3] = w3 / sum;
            }
            return maps;
        }

        static void PlaceDecor(Transform parent)
        {
            var rng = new Random(Seed + 1);
            var rocks = Enumerable.Range(1, 5).Select(i => LoadModel($"{RocksDir}/StaticMesh/SM_Rock_{i}.fbx")).ToArray();
            var rockMats = Enumerable.Range(1, 5).Select(RockMaterial).ToArray();
            var stones = Enumerable.Range(1, 11).Select(i => LoadModel($"{StonesDir}/Model/SM_Rocks_{i:00}.fbx")).ToArray();
            var stoneMat = StoneMaterial();
            var redCrystals = LoadPrefabs("_Red.prefab");
            var purpleCrystals = LoadPrefabs("_Purple.prefab");

            var mesas = Group(parent, "Mesas");
            var formations = Group(parent, "Formations");
            var edge = Group(parent, "EdgeRocks");
            var battle = Group(parent, "BattleRing");
            var crystals = Group(parent, "Crystals");

            // Horizon mesas.
            const int mesaCount = 26;
            for (int i = 0; i < mesaCount; i++)
            {
                float angle = (i + Range(rng, -0.35f, 0.35f)) / mesaCount * 360f;
                Vector3 pos = Polar(angle, Range(rng, MesaInnerRadius, MesaOuterRadius));
                int r = rng.Next(rocks.Length);
                Place(mesas, rocks[r], rockMats[r], pos, Range(rng, 0, 360), Range(rng, 18f, 45f), 0.04f, true);
            }

            // Mid-distance formations between the edge and the mesas.
            for (int i = 0; i < 16; i++)
            {
                Vector3 pos = Polar(Range(rng, 0, 360), Range(rng, EdgeRadius + 25f, MesaInnerRadius - 15f));
                int r = rng.Next(rocks.Length);
                Place(formations, rocks[r], rockMats[r], pos, Range(rng, 0, 360), Range(rng, 8f, 16f), 0.04f, true);
            }

            // Edge clusters: one formation with stones, pebbles and sometimes crystals around it.
            for (int i = 0; i < 24; i++)
            {
                Vector3 centre = Polar(Range(rng, 0, 360), Range(rng, BattleRadius + 15f, EdgeRadius));
                var cluster = Group(edge, "Cluster_" + i);
                int r = rng.Next(rocks.Length);
                Place(cluster, rocks[r], rockMats[r], centre, Range(rng, 0, 360), Range(rng, 4f, 9f), 0.04f, true);
                int stoneCount = rng.Next(3, 7);
                for (int s = 0; s < stoneCount; s++)
                    Place(cluster, Pick(rng, stones), stoneMat, Around(rng, centre, 3f, 8f), Range(rng, 0, 360), Range(rng, 1f, 2.8f), 0.08f, true);
                ScatterPebbles(rng, cluster, stones, stoneMat, centre, rng.Next(6, 13), 2f, 10f);
                if (rng.NextDouble() < 0.55)
                    PlaceCrystal(rng, crystals, redCrystals, purpleCrystals, Around(rng, centre, 2.5f, 6f), Range(rng, 1.5f, 3.2f));
            }

            // Battle ring: sparse stones, pebble patches and small crystals so enemies stay readable.
            for (int i = 0; i < 18; i++)
                Place(battle, Pick(rng, stones), stoneMat, Polar(Range(rng, 0, 360), Range(rng, ClearRadius + 8f, BattleRadius)),
                    Range(rng, 0, 360), Range(rng, 0.8f, 2f), 0.1f, true);
            for (int i = 0; i < 30; i++)
                ScatterPebbles(rng, battle, stones, stoneMat, Polar(Range(rng, 0, 360), Range(rng, ClearRadius + 6f, BattleRadius)), rng.Next(4, 9), 0f, 3f);
            for (int i = 0; i < 8; i++)
                PlaceCrystal(rng, crystals, redCrystals, purpleCrystals, Polar(Range(rng, 0, 360), Range(rng, ClearRadius + 12f, BattleRadius)), Range(rng, 1.4f, 2.6f));
        }

        // The playable test: citadel, construction, weapons and test waves (see CitadelGame).
        static void CreateGame()
        {
            EnsureFolder(CitadelMaterialsDir);
            var game = new GameObject("CitadelGame").AddComponent<CitadelGame>();
            var so = new SerializedObject(game);
            void Set(string path, Object value) => so.FindProperty(path).objectReferenceValue = value;
            Set("palette.Panel", CitadelLit("M_Panel", new Color(0.9f, 0.88f, 0.84f), 0.35f, 0f));
            Set("palette.Trim", CitadelLit("M_Trim", new Color(0.96f, 0.5f, 0.13f), 0.4f, 0f));
            Set("palette.Frame", CitadelLit("M_Frame", new Color(0.19f, 0.19f, 0.22f), 0.35f, 0.3f));
            Set("palette.Glow", CitadelLit("M_Glow", new Color(0.35f, 0.72f, 1f), 0.6f, 0f, new Color(0.3f, 0.75f, 1f) * 2.2f));
            Set("palette.Teal", CitadelLit("M_Teal", new Color(0.25f, 0.85f, 0.7f), 0.6f, 0f, new Color(0.2f, 0.9f, 0.7f) * 2f));
            Set("palette.Hologram", SaveMaterial(new Material(FindShader("TowerStrategy/Hologram")) { name = "M_Hologram" }, CitadelMaterialsDir + "/M_Hologram.mat"));
            Set("palette.FxAdditive", FxMaterial("M_FxAdditive", true));
            Set("palette.FxAlpha", FxMaterial("M_FxAlpha", false));
            Set("smallBugPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefabsDir + "/SmallBug.prefab"));
            Set("heavyBugPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefabsDir + "/HeavyBug.prefab"));
            Set("mediumBugPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefabsDir + "/MediumBug.prefab"));
            Set("flyBugPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefabsDir + "/FlyBug.prefab"));
            AudioClip Clip(string name) => AssetDatabase.LoadAssetAtPath<AudioClip>($"{WeaponAudioDir}/SFX_{name}.wav");
            void SetClips(string path, string name)
            {
                var list = new System.Collections.Generic.List<AudioClip>();
                for (int i = 1; i <= 20 && Clip($"{name}_{i:00}") is { } clip; i++)
                    list.Add(clip);
                var p = so.FindProperty(path);
                p.arraySize = list.Count;
                for (int i = 0; i < list.Count; i++)
                    p.GetArrayElementAtIndex(i).objectReferenceValue = list[i];
            }
            SetClips("sounds.Autocannon", "Autocannon");
            SetClips("sounds.HeavyCannon", "HeavyCannon");
            Set("sounds.MinigunLoop", Clip("MinigunLoop"));
            Set("sounds.MinigunStop", Clip("MinigunStop"));
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        const string WeaponAudioDir = "Assets/_Project/Audio/Weapons";

        static Material CitadelLit(string name, Color color, float smoothness, float metallic, Color emission = default)
        {
            var mat = new Material(FindShader("Universal Render Pipeline/Lit")) { name = name };
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            if (emission.maxColorComponent > 0f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            mat.enableInstancing = true;
            return SaveMaterial(mat, $"{CitadelMaterialsDir}/{name}.mat");
        }

        static Material FxMaterial(string name, bool additive)
        {
            var mat = new Material(FindShader("TowerStrategy/Fx")) { name = name };
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_Softness", additive ? 0.5f : 0.8f);
            return SaveMaterial(mat, $"{CitadelMaterialsDir}/{name}.mat");
        }

        static Shader FindShader(string name) => Shader.Find(name) ?? throw new InvalidOperationException("Shader not found: " + name);

        static void ScatterPebbles(Random rng, Transform parent, GameObject[] stones, Material mat, Vector3 centre, int count, float minR, float maxR)
        {
            for (int i = 0; i < count; i++)
            {
                var go = Place(parent, Pick(rng, stones), mat, Around(rng, centre, minR, maxR), Range(rng, 0, 360), Range(rng, 0.2f, 0.55f), 0.15f, false);
                go.name = "Pebble";
            }
        }

        static void PlaceCrystal(Random rng, Transform parent, GameObject[] red, GameObject[] purple, Vector3 pos, float height)
        {
            var set = rng.NextDouble() < 0.8 ? red : purple;
            Place(parent, Pick(rng, set), null, pos, Range(rng, 0, 360), height, 0.06f, true);
        }

        // Instantiates a model or prefab, scales it to the target height and seats it on the ground (slightly sunk).
        static GameObject Place(Transform parent, GameObject source, Material material, Vector3 pos, float yaw, float height, float sink, bool castShadows)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(source, parent);
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * source.transform.rotation;
            go.transform.position = pos;
            var renderers = go.GetComponentsInChildren<Renderer>();
            foreach (var r in renderers)
            {
                if (material != null)
                    r.sharedMaterials = Enumerable.Repeat(material, r.sharedMaterials.Length).ToArray();
                r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            }

            Bounds b = WorldBounds(renderers);
            float scale = b.size.y > 1e-4f ? height / b.size.y : 1f;
            go.transform.localScale = source.transform.localScale * scale;
            b = WorldBounds(renderers);
            go.transform.position += Vector3.up * (-b.min.y - height * sink);

            foreach (var c in go.GetComponentsInChildren<Collider>())
                Object.DestroyImmediate(c);
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            return go;
        }

        static Material RockMaterial(int index)
        {
            var source = AssetDatabase.LoadAssetAtPath<Material>($"{RocksDir}/Materials/M_Rock_{index}.mat");
            var mat = new Material(source) { name = "M_Rock_" + index };
            mat.SetFloat("_Smoothness", 0.12f);
            mat.enableInstancing = true;
            return SaveMaterial(mat, $"{MaterialsDir}/M_Rock_{index}.mat");
        }

        static Material StoneMaterial()
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "M_Stone" };
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{StonesDir}/Texture/Rocks_Stylized_Color.png"));
            mat.SetColor("_BaseColor", new Color(0.8f, 0.47f, 0.37f));
            mat.SetFloat("_Smoothness", 0.08f);
            mat.enableInstancing = true;
            return SaveMaterial(mat, MaterialsDir + "/M_Stone.mat");
        }

        static GameObject LoadModel(string path)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null)
                throw new FileNotFoundException(path);
            return go;
        }

        static GameObject[] LoadPrefabs(string suffix) =>
            AssetDatabase.FindAssets("t:Prefab", new[] { CrystalsDir })
                .Select(guid => AssetDatabase.GUIDToAssetPath(guid))
                .Where(p => p.EndsWith(suffix))
                .Select(p => AssetDatabase.LoadAssetAtPath<GameObject>(p))
                .ToArray();

        static void CaptureShots(string dir)
        {
            Directory.CreateDirectory(dir);
            var cam = Camera.main;
            var orbit = cam.GetComponent<OrbitCamera>();
            var views = new (string name, float yaw, float pitch, float distance)[]
            {
                ("01_default", ViewYaw, ViewPitch, ViewDistance),
                ("02_high", ViewYaw, 55f, 140f),
                ("03_low_horizon", ViewYaw + 10f, 9f, 60f),
                ("04_opposite", ViewYaw + 180f, ViewPitch, ViewDistance),
            };
            var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            foreach (var v in views)
            {
                orbit.SetView(v.yaw, v.pitch, v.distance, Vector3.zero);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(dir, v.name + ".png"), tex.EncodeToPNG());
            }
            cam.targetTexture = null;
            RenderTexture.active = null;
            orbit.SetView(ViewYaw, ViewPitch, ViewDistance, Vector3.zero);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
        }

        static void AddSceneToBuild()
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        static Material SaveMaterial(Material mat, string path) => SaveAsset(mat, path);

        // Overwrites in place when the asset exists, so references and GUIDs stay stable between rebuilds.
        static T SaveAsset<T>(T obj, string path) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(obj, path);
                return obj;
            }
            EditorUtility.CopySerialized(obj, existing);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static Transform Group(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        static Bounds WorldBounds(IReadOnlyList<Renderer> renderers)
        {
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Count; i++)
                b.Encapsulate(renderers[i].bounds);
            return b;
        }

        static Vector3 Direction(float yaw, float elevation) => Quaternion.Euler(-elevation, yaw, 0f) * Vector3.forward;
        static Vector3 Polar(float angle, float radius) => Quaternion.Euler(0f, angle, 0f) * new Vector3(0f, 0f, radius);
        static Vector3 Around(Random rng, Vector3 centre, float minR, float maxR) => centre + Polar(Range(rng, 0, 360), Range(rng, minR, maxR));
        static float Range(Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);
        static T Pick<T>(Random rng, T[] items) => items[rng.Next(items.Length)];

        static void SetFloat(SerializedObject so, string name, float value)
        {
            var p = so.FindProperty(name);
            if (p != null) p.floatValue = value;
        }

        static void SetInt(SerializedObject so, string name, int value)
        {
            var p = so.FindProperty(name);
            if (p != null) p.intValue = value;
        }
    }
}
