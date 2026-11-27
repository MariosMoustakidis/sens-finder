using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SensFinder.EditorTools
{
    /// <summary>
    /// One-click Windows build: SensFinder > Build Windows.
    /// Command line (with the editor closed):
    ///   Unity.exe -batchmode -quit -projectPath . -executeMethod SensFinder.EditorTools.SensFinderBuild.BuildFromCommandLine -logFile Logs/build.log
    /// </summary>
    public static class SensFinderBuild
    {
        const string ScenePath = "Assets/Scenes/Main.unity";
        const string OutputDir = "Build/SensFinder";
        const string ExeName = "SensFinder.exe";

        static string ExePath { get { return Path.Combine(OutputDir, ExeName); } }

        [MenuItem("SensFinder/Build Windows")]
        public static void BuildFromMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("SensFinder", "Stop Play mode first, then build.", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var report = Build();
            if (report.summary.result == BuildResult.Succeeded)
            {
                EditorUtility.RevealInFinder(Path.GetFullPath(ExePath));
            }
            else
            {
                EditorUtility.DisplayDialog("SensFinder build failed",
                    "Result: " + report.summary.result + ", errors: " + report.summary.totalErrors +
                    "\nSee the Console for details.", "OK");
            }
        }

        public static void BuildFromCommandLine()
        {
            var report = Build();
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        [MenuItem("SensFinder/Open Build Folder")]
        public static void OpenBuildFolder()
        {
            if (File.Exists(ExePath)) EditorUtility.RevealInFinder(Path.GetFullPath(ExePath));
            else EditorUtility.DisplayDialog("SensFinder", "No build yet. Use SensFinder > Build Windows.", "OK");
        }

        /// <summary>Must match Arena.MaterialResource.</summary>
        const string MaterialPath = "Assets/Resources/SensFinderLit.mat";

        static BuildReport Build()
        {
            EnsureScene();
            EnsureMaterial();

            PlayerSettings.productName = "SensFinder";
            PlayerSettings.fullScreenMode = FullScreenMode.ExclusiveFullScreen;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = false;
            PlayerSettings.visibleInBackground = false;
            // Mono keeps game code as managed DLLs; IL2CPP would produce a new unsigned native DLL,
            // which Smart App Control blocks.
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);

            Directory.CreateDirectory(OutputDir);
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = ExePath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log("SensFinder build: " + report.summary.result + " -> " + Path.GetFullPath(ExePath) +
                      " (" + (report.summary.totalSize / (1024 * 1024)) + " MB, " + report.summary.totalErrors + " errors)");
            return report;
        }

        /// <summary>
        /// The arena's objects are created at runtime, so nothing references the Standard shader and the
        /// build strips it (everything renders pink). A material in Resources is always shipped, along
        /// with the shader variants it uses.
        /// </summary>
        [MenuItem("SensFinder/Create Arena Material")]
        public static void EnsureMaterial()
        {
            if (AssetDatabase.LoadAssetAtPath<Material>(MaterialPath) != null) return;
            var shader = Shader.Find("Standard");
            if (shader == null)
            {
                Debug.LogError("SensFinder: Standard shader not found; arena will render pink in builds.");
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(MaterialPath));
            var mat = new Material(shader) { name = "SensFinderLit" };
            mat.SetFloat("_Glossiness", 0.1f);
            AssetDatabase.CreateAsset(mat, MaterialPath);
            AssetDatabase.SaveAssets();
            Debug.Log("SensFinder: created " + MaterialPath);
        }

        /// <summary>The app builds its own range at runtime; the build just needs one scene with a camera.</summary>
        static void EnsureScene()
        {
            if (!File.Exists(ScenePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
                var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
                AssetDatabase.Refresh();
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }
    }
}
