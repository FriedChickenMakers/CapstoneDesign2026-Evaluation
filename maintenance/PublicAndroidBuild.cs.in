using System;
using System.IO;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace CapstoneDesign.EditorTools
{
    // Evaluation builds always work offline, including on a release operator's machine.
    public sealed class TelemetryEnrollmentBuild : IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 1000;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            var asset = Path.Combine(path, "src", "main", "assets", "capstone-enrollment-config.json");
            if (File.Exists(asset)) File.Delete(asset);
        }
    }

    public static class PublicAndroidBuild
    {
        [MenuItem("Capstone/Evaluation/Build Android APK")]
        public static void Build()
        {
            var target = NamedBuildTarget.Android;
            PlayerSettings.SetApplicationIdentifier(target, "com.capstonedesign2026.evaluation");
            PlayerSettings.Android.useCustomKeystore = false;
            PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
            EditorUserBuildSettings.buildAppBundle = false;
            var output = Path.GetFullPath(Path.Combine("Builds", "mind-garden-evaluation.apk"));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/MockupMain.unity" },
                locationPathName = output,
                target = BuildTarget.Android,
                options = BuildOptions.None,
                extraScriptingDefines = new[] { "CAPSTONE_PLAY_DISTRIBUTION" }
            });
            if (result.summary.result != BuildResult.Succeeded || !File.Exists(output))
                throw new BuildFailedException("Android evaluation build failed: " + result.summary.result);
            UnityEngine.Debug.Log("PUBLIC_ANDROID_BUILD_PASS " + output);
        }
    }
}
