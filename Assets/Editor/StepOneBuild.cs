using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarPlan
{
    public static class StepOneBuild
    {
        const string ScenePath = "Assets/Scenes/Start.unity";
        const string BuildVersion = "0.1.0";
        const string WindowsIcon = "Assets/Resources/StarUI/star_gold.png";

        public static void Initialize()
        {
            if (!File.Exists(ScenePath))
            {
                Directory.CreateDirectory("Assets/Scenes");
                AssetDatabase.Refresh();
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                    throw new BuildFailedException("Could not save the start scene.");
            }

            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "StarPlan";
            PlayerSettings.productName = "Star Plan";
            PlayerSettings.bundleVersion = BuildVersion;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            var time = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TimeManager.asset")[0]);
            SerializedProperty fixedStep = time.FindProperty("Fixed Timestep");
            if (fixedStep != null)
            {
                fixedStep.floatValue = 1f / 30f;
                time.ApplyModifiedPropertiesWithoutUndo();
            }

            AddRuntimeShaders();
            AssetDatabase.SaveAssets();
        }

        public static void Windows() => BuildWindows(BuildOptions.Development);

        public static void WindowsRelease() => BuildWindows(BuildOptions.None);

        static void BuildWindows(BuildOptions options)
        {
            Initialize();
            bool release = options == BuildOptions.None;
            if (release) SetWindowsIcon();
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "--output");
            if (index < 0 || index + 1 >= args.Length)
                throw new BuildFailedException("Supply --output followed by the Windows EXE path.");
            string output = Path.GetFullPath(args[index + 1]);
            Directory.CreateDirectory(Path.GetDirectoryName(output));

            bool priorPlayerLog = PlayerSettings.usePlayerLog;
            try
            {
                if (release) PlayerSettings.usePlayerLog = false;
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    target = BuildTarget.StandaloneWindows64,
                    scenes = new[] { ScenePath },
                    locationPathName = output,
                    options = options
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException($"Build result: {report.summary.result} ({report.summary.totalErrors} errors)");
                Debug.Log($"[StarPlan] Build succeeded — {output} ({report.summary.totalSize} bytes)");
            }
            finally
            {
                if (release)
                {
                    PlayerSettings.usePlayerLog = priorPlayerLog;
                    AssetDatabase.SaveAssets();
                }
            }
        }

        static void SetWindowsIcon()
        {
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(WindowsIcon);
            if (!icon) throw new BuildFailedException("Missing Windows icon: " + WindowsIcon);
            foreach (var target in new[] { BuildTargetGroup.Unknown, BuildTargetGroup.Standalone })
            {
                var sizes = PlayerSettings.GetIconSizesForTargetGroup(target);
                if (sizes.Length == 0) continue;
                var icons = new Texture2D[sizes.Length];
                for (int i = 0; i < icons.Length; i++) icons[i] = icon;
                PlayerSettings.SetIconsForTargetGroup(target, icons);
            }
            AssetDatabase.SaveAssets();
        }

        static void AddRuntimeShaders()
        {
            var graphics = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
            var shaders = graphics.FindProperty("m_AlwaysIncludedShaders");
            string[] names = { "Standard", "glTF/PbrMetallicRoughness", "glTF/PbrSpecularGlossiness", "glTF/Unlit" };
            foreach (string name in names)
            {
                var shader = Shader.Find(name);
                if (!shader)
                    throw new BuildFailedException("Missing runtime shader: " + name);
                bool contains = false;
                for (int i = 0; i < shaders.arraySize; i++)
                    contains |= shaders.GetArrayElementAtIndex(i).objectReferenceValue == shader;
                if (contains) continue;
                int index = shaders.arraySize;
                shaders.InsertArrayElementAtIndex(index);
                shaders.GetArrayElementAtIndex(index).objectReferenceValue = shader;
            }
            graphics.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
