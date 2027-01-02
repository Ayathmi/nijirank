using System;
using System.IO;
using HybridCLR.Settings;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Nijirank.Editor.Build
{
    public static class DesktopBuildPolicy
    {
        public const string Profiles = "Assets/Nijirank/Settings/Build Profiles/";

        public static ScriptingImplementation BackendFor(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.StandaloneWindows64:
                case BuildTarget.StandaloneLinux64:
                    return ScriptingImplementation.IL2CPP;
                case BuildTarget.StandaloneOSX:
                    return ScriptingImplementation.CoreCLR;
                default:
                    throw new BuildFailedException($"Unsupported nijirank desktop target {target}.");
            }
        }

        // Unity 6.7 stores profile overrides in a separate Player Settings subasset.
        // The static PlayerSettings API only describes the active configuration.
        private static SerializedProperty StandaloneValue(SerializedObject settings, string field)
        {
            var map = settings.FindProperty(field);
            if (map == null || !map.isArray)
                throw new BuildFailedException($"Missing Player Settings map {field}.");
            for (int i = 0; i < map.arraySize; i++)
            {
                var entry = map.GetArrayElementAtIndex(i);
                if (entry.FindPropertyRelative("first").stringValue == "Standalone")
                    return entry.FindPropertyRelative("second");
            }
            return null;
        }

        [MenuItem("Nijirank/Build/Validate Desktop Profiles")]
        public static void ValidateProfiles()
        {
            ValidateProfile("WindowsMain", BuildTarget.StandaloneWindows64);
            ValidateProfile("LinuxMain", BuildTarget.StandaloneLinux64);
            ValidateProfile("macOSMain", BuildTarget.StandaloneOSX);
        }

        private static void ValidateProfile(string name, BuildTarget expected)
        {
            var path = Profiles + name + ".asset";
            var profile = AssetDatabase.LoadAssetAtPath<BuildProfile>(path);
            if (!profile) throw new BuildFailedException($"Missing build profile {path}.");
            using var serialized = new SerializedObject(profile);
            var target = serialized.FindProperty("m_BuildTarget");
            if (target == null || (BuildTarget)target.intValue != expected)
                throw new BuildFailedException($"{name} must target {expected}.");
            if (expected == BuildTarget.StandaloneWindows64)
            {
                var arch = serialized.FindProperty("m_PlatformBuildProfile.m_Architecture");
                if (arch == null || arch.propertyType != SerializedPropertyType.Enum ||
                    arch.enumValueIndex < 0 || arch.enumNames[arch.enumValueIndex] != "x64")
                    throw new BuildFailedException($"{name} requires Windows x64.");
            }
            var component = profile.GetComponent<BuildProfilePlayerSettings>();
            if (!component) throw new BuildFailedException($"{name} lacks profile-specific Player Settings.");
            using var settings = new SerializedObject(component);
            var backend = BackendFor(expected);
            if (StandaloneValue(settings, "scriptingBackend")?.intValue != (int)backend)
                throw new BuildFailedException($"{name} requires {backend} in Player Settings.");
            string id = StandaloneValue(settings, "applicationIdentifier")?.stringValue;
            if (expected == BuildTarget.StandaloneOSX && string.IsNullOrWhiteSpace(id))
                throw new BuildFailedException($"{name} is missing the application identifier.");
            Debug.Log($"[nijirank] {name} | {expected} | {backend} | {id}");
        }

        // Invoked before HybridCLR 10's CheckSettings (order 0). Disabling the
        // integration bypasses both its forced backend and its hot DLL filter.
        // CoreCLR still runs managed code. All player assemblies travel together.
        public static IDisposable EnterBuild(BuildTarget target, ScriptingImplementation backend)
        {
            var expected = BackendFor(target);
            if (backend != expected)
                throw new BuildFailedException($"{target} requires {expected}. Select the matching nijirank build profile.");
            return target == BuildTarget.StandaloneOSX ? new MacScope() : null;
        }

        private sealed class MacScope : IDisposable
        {
            private const string Variable = "UNITY_IL2CPP_PATH";
            private readonly string previousPath = Environment.GetEnvironmentVariable(Variable);
            private readonly HybridCLRSettings settings = HybridCLRSettings.instance;
            private readonly bool wasEnabled;
            private bool disposed;

            public MacScope()
            {
                wasEnabled = settings.enable;
                // In-memory only. Do not call HybridCLRSettings.Save or clear
                // the configured assembly lists used by Windows and Linux.
                settings.enable = false;
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                settings.enable = wasEnabled;
                // CheckSettings clears this process-level override when disabled.
                Environment.SetEnvironmentVariable(Variable, previousPath);
            }
        }
    }

    internal sealed class DesktopPrebuild : IPreprocessBuildWithReport
    {
        private static IDisposable macScope;
        public int callbackOrder => -1000;

        public void OnPreprocessBuild(BuildReport report)
        {
            Restore();
            if (report.summary.platformGroup != BuildTargetGroup.Standalone) return;
            if (report.summary.platform == BuildTarget.StandaloneWindows64 &&
                EditorUserBuildSettings.GetPlatformSettings("Standalone", "Architecture") != "x64")
                throw new BuildFailedException("Only Windows x64 is supported.");
            if (report.summary.platform == BuildTarget.StandaloneLinux64)
            {
                // Inference pulls in App UI for its editor tools. The uGUI Player never
                // uses these libraries, and preloading TextMate can crash before scene load.
                const string appUi = "Packages/com.unity.dt.app-ui/Runtime/Core/Platform/Linux/Plugins/x86_64/";
                foreach (var plugin in PluginImporter.GetImporters(BuildTarget.StandaloneLinux64))
                {
                    if (plugin.assetPath == appUi + "libAppUITextMateLib.so" ||
                        plugin.assetPath == appUi + "libAppUINativePlugin.so")
                        plugin.SetIncludeInBuildDelegate(_ => false);
                }
            }
            macScope = DesktopBuildPolicy.EnterBuild(report.summary.platform,
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone));
            if (macScope == null) return;

            // Unity can skip postprocessors on a cancelled or failed build.
            EditorApplication.update += RestoreWhenIdle;
            AssemblyReloadEvents.beforeAssemblyReload += Restore;
            EditorApplication.quitting += Restore;
        }

        private static void RestoreWhenIdle()
        {
            if (!BuildPipeline.isBuildingPlayer) Restore();
        }

        internal static void Restore()
        {
            if (macScope == null) return;
            EditorApplication.update -= RestoreWhenIdle;
            AssemblyReloadEvents.beforeAssemblyReload -= Restore;
            EditorApplication.quitting -= Restore;
            macScope.Dispose();
            macScope = null;
        }
    }

    internal sealed class DesktopPostbuild : IPostprocessBuildWithReport
    {
        // Keep HybridCLR off until its scripting-assembly patcher has returned.
        public int callbackOrder => int.MaxValue;
        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform == BuildTarget.StandaloneOSX) DesktopPrebuild.Restore();
            if (report.summary.platformGroup != BuildTargetGroup.Standalone) return;

            // Keep the tools next to the Player (outside the signed .app on macOS).
            var project = Path.GetDirectoryName(Application.dataPath);
            var folder = Path.Combine(Path.GetDirectoryName(report.summary.outputPath), "cli");
            var docs = Path.Combine(folder, "Docs");
            Directory.CreateDirectory(docs);
            string[] launchers = report.summary.platform == BuildTarget.StandaloneWindows64
                ? new[] { "nijirank.py", "nijirank.ps1", "nijirank.cmd" }
                : new[] { "nijirank.py", "nijirank" };
            foreach (string file in launchers)
                File.Copy(Path.Combine(project, "Tools", "Cli", file), Path.Combine(folder, file), true);
            foreach (string file in new[] { "Cli.md", "CliModels.md", "CliTracking.md", "Room.md" })
                File.Copy(Path.Combine(project, "Docs", file), Path.Combine(docs, file), true);
        }
    }
}
