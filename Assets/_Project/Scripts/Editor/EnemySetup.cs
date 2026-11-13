using System;
using System.IO;
using System.Linq;
using TowerStrategy.CameraControl;
using TowerStrategy.Enemies;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TowerStrategy.EditorTools
{
    // Builds enemy prefabs from the imported GLBs: an Animator controller and a prefab with game scale. Walkers get
    // Walk <-> attacks driven by parameters; flyers get one state per clip that the flight code cross-fades between.
    public static class EnemySetup
    {
        const string ArtDir = "Assets/_Project/Art/Enemies";
        const string PrefabDir = "Assets/_Project/Prefabs/Enemies";
        const string ArenaScenePath = "Assets/_Project/Scenes/Arena.unity";

        // Scale turns the ~1 m Tripo model into game size (metres along the body). The medium bug and the flyer were
        // rigged and animated in Blender: _Source/MediumBug and _Source/FlyBug.
        static readonly EnemyDefinition[] Enemies =
        {
            new EnemyDefinition("SmallBug", 2f, false, "Bite"),
            new EnemyDefinition("HeavyBug", 4f, false, "AttackSlam", "AttackRam"),
            new EnemyDefinition("MediumBug", 3f, false, "Attack"),
            new EnemyDefinition("FlyBug", 2.4f, true),
        };

        readonly struct EnemyDefinition
        {
            public readonly string Name;
            public readonly float Scale;
            public readonly bool Flying;
            public readonly string[] Attacks;

            public EnemyDefinition(string name, float scale, bool flying, params string[] attacks)
            {
                Name = name;
                Scale = scale;
                Flying = flying;
                Attacks = attacks;
            }

            public string ModelPath => $"{ArtDir}/{Name}/{Name}.glb";
            public string ControllerPath => $"{ArtDir}/{Name}/{Name}.controller";
            public string PrefabPath => $"{PrefabDir}/{Name}.prefab";
        }

        [MenuItem("TowerStrategy/Собрать префабы врагов")]
        public static void BuildFromMenu() => BuildAll();

        // Batch mode: -executeMethod TowerStrategy.EditorTools.EnemySetup.BuildFromCommandLine [-enemyShots <dir>]
        public static void BuildFromCommandLine()
        {
            try
            {
                BuildAll();
                string[] args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-enemyShots");
                if (i >= 0 && i + 1 < args.Length)
                    CaptureArenaPreview(args[i + 1]);
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        public static void BuildAll()
        {
            EnsureFolder(PrefabDir);
            foreach (var enemy in Enemies)
                Build(enemy);
            AssetDatabase.SaveAssets();
        }

        static void Build(EnemyDefinition enemy)
        {
            var clips = AssetDatabase.LoadAllAssetsAtPath(enemy.ModelPath).OfType<AnimationClip>().ToDictionary(c => c.name);
            AnimationClip Clip(string name) =>
                clips.TryGetValue(name, out var clip) ? clip : throw new InvalidOperationException($"Clip '{name}' not found in {enemy.ModelPath}");

            AssetDatabase.DeleteAsset(enemy.ControllerPath);
            var controller = AnimatorController.CreateAnimatorControllerAtPath(enemy.ControllerPath);
            if (enemy.Flying)
                BuildFlyerStates(controller, Clip);
            else
                BuildWalkerStates(controller, enemy, Clip);
            SavePrefab(enemy, controller, clips);
        }

        static void BuildFlyerStates(AnimatorController controller, Func<string, AnimationClip> clip)
        {
            var machine = controller.layers[0].stateMachine;
            foreach (string name in FlyerStates.All)
            {
                var state = machine.AddState(name);
                state.motion = clip(name);
                if (name == FlyerStates.Fly)
                    machine.defaultState = state;
            }
        }

        static void BuildWalkerStates(AnimatorController controller, EnemyDefinition enemy, Func<string, AnimationClip> Clip)
        {
            controller.AddParameter(EnemyAnimatorParams.Attacking, AnimatorControllerParameterType.Bool);
            controller.AddParameter(new AnimatorControllerParameter
                { name = EnemyAnimatorParams.WalkSpeed, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            bool variants = enemy.Attacks.Length > 1;
            if (variants)
                controller.AddParameter(EnemyAnimatorParams.AttackIndex, AnimatorControllerParameterType.Int);

            var machine = controller.layers[0].stateMachine;
            var walk = machine.AddState("Walk");
            walk.motion = Clip("Walk");
            walk.speedParameterActive = true;
            walk.speedParameter = EnemyAnimatorParams.WalkSpeed;
            machine.defaultState = walk;

            for (int i = 0; i < enemy.Attacks.Length; i++)
            {
                var attack = machine.AddState(enemy.Attacks[i]);
                attack.motion = Clip(enemy.Attacks[i]);

                var toAttack = walk.AddTransition(attack);
                toAttack.AddCondition(AnimatorConditionMode.If, 0, EnemyAnimatorParams.Attacking);
                if (variants)
                    toAttack.AddCondition(AnimatorConditionMode.Equals, i, EnemyAnimatorParams.AttackIndex);
                toAttack.hasExitTime = false;
                toAttack.hasFixedDuration = true;
                toAttack.duration = 0.12f;

                // An attack always plays to the end. With one attack it repeats while Attacking stays on;
                // with several, it returns to Walk so the next (randomly picked) variant can start.
                var toWalk = attack.AddTransition(walk);
                if (variants)
                    attack.AddStateMachineBehaviour<RandomAttackVariant>();
                else
                    toWalk.AddCondition(AnimatorConditionMode.IfNot, 0, EnemyAnimatorParams.Attacking);
                toWalk.hasExitTime = true;
                toWalk.exitTime = 1f;
                toWalk.hasFixedDuration = true;
                toWalk.duration = 0.15f;
            }
        }

        static void SavePrefab(EnemyDefinition enemy, AnimatorController controller, System.Collections.Generic.Dictionary<string, AnimationClip> clips)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(enemy.ModelPath);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
            instance.name = enemy.Name;
            instance.transform.localScale = Vector3.one * enemy.Scale;
            foreach (var legacy in instance.GetComponentsInChildren<Animation>())
                Object.DestroyImmediate(legacy);
            var animator = instance.GetComponent<Animator>() ?? instance.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            foreach (var skinned in instance.GetComponentsInChildren<SkinnedMeshRenderer>())
                skinned.updateWhenOffscreen = false;

            PrefabUtility.SaveAsPrefabAsset(instance, enemy.PrefabPath);
            Object.DestroyImmediate(instance);
            Debug.Log($"[EnemySetup] {enemy.PrefabPath}: scale {enemy.Scale}, clips {string.Join(", ", clips.Values.Select(c => $"{c.name} {c.length:0.00}s{(c.isLooping ? " loop" : "")}"))}");
        }

        // Places walking and attacking enemies on the arena (scene is not saved) and renders a few shots.
        static void CaptureArenaPreview(string dir)
        {
            Directory.CreateDirectory(dir);
            EditorSceneManager.OpenScene(ArenaScenePath);
            var rng = new System.Random(7);

            void Spawn(EnemyDefinition enemy, int count, float minRadius, float maxRadius, float attackRadius)
            {
                string walk = enemy.Flying ? FlyerStates.Fly : "Walk";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(enemy.PrefabPath);
                var clips = AssetDatabase.LoadAllAssetsAtPath(enemy.ModelPath).OfType<AnimationClip>().ToDictionary(c => c.name);
                for (int i = 0; i < count; i++)
                {
                    float angle = (float)rng.NextDouble() * 360f;
                    float radius = minRadius + (float)rng.NextDouble() * (maxRadius - minRadius);
                    var pos = Quaternion.Euler(0f, angle, 0f) * new Vector3(0f, 0f, radius);
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(-pos.normalized));
                    if (enemy.Flying)
                        go.transform.position += Vector3.up * (5f + (float)rng.NextDouble() * 5f);
                    var clip = radius < attackRadius && !enemy.Flying ? clips[enemy.Attacks[rng.Next(enemy.Attacks.Length)]] : clips[walk];
                    clip.SampleAnimation(go, (float)rng.NextDouble() * clip.length);
                }
            }

            Spawn(Enemies[0], 40, 9f, 55f, 12f);
            Spawn(Enemies[1], 6, 10f, 45f, 14f);
            Spawn(Enemies[2], 12, 10f, 50f, 13f);
            Spawn(Enemies[3], 10, 12f, 40f, 0f);

            var cam = Camera.main;
            var orbit = cam.GetComponent<OrbitCamera>();
            var views = new (string name, float yaw, float pitch, float distance)[]
            {
                ("enemies_01_overview", 35f, 26f, 70f),
                ("enemies_02_close", 20f, 22f, 26f),
                ("enemies_03_top", 35f, 60f, 45f),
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
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
