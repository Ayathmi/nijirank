using System;
using System.IO;
using HybridCLR.Settings;
using Nijirank.Editor.Build;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;

namespace Nijirank.Tests.Editor
{
    public sealed class BuildPolicyTests
    {
        [Test]
        public void DesktopProfilesMatchTheirBackendsWithoutSwitchingTarget()
        {
            var active = BuildProfile.GetActiveBuildProfile();
            var target = EditorUserBuildSettings.activeBuildTarget;
            var backend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);
            DesktopBuildPolicy.ValidateProfiles();
            Assert.AreEqual(active, BuildProfile.GetActiveBuildProfile());
            Assert.AreEqual(target, EditorUserBuildSettings.activeBuildTarget);
            Assert.AreEqual(backend, PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone));
        }

        [TestCase(BuildTarget.StandaloneWindows64)]
        [TestCase(BuildTarget.StandaloneLinux64)]
        public void Il2CppLeavesHybridClrUnchanged(BuildTarget target)
        {
            var settings = HybridCLRSettings.instance;
            string original = EditorJsonUtility.ToJson(settings);
            using (DesktopBuildPolicy.EnterBuild(target, ScriptingImplementation.IL2CPP))
                Assert.AreEqual(original, EditorJsonUtility.ToJson(settings));
            Assert.Throws<BuildFailedException>(() =>
                DesktopBuildPolicy.EnterBuild(target, ScriptingImplementation.CoreCLR));
            Assert.AreEqual(original, EditorJsonUtility.ToJson(settings));
        }

        [Test]
        public void RejectsWin32AndMismatchedMacBackend()
        {
            Assert.Throws<BuildFailedException>(() =>
                DesktopBuildPolicy.EnterBuild(BuildTarget.StandaloneWindows, ScriptingImplementation.IL2CPP));
            Assert.Throws<BuildFailedException>(() =>
                DesktopBuildPolicy.EnterBuild(BuildTarget.StandaloneOSX, ScriptingImplementation.IL2CPP));
        }

        [Test]
        public void MacSuppressesAssemblyFilteringAndRestoresAfterCancellation()
        {
            const string path = "ProjectSettings/HybridCLRSettings.asset";
            const string variable = "UNITY_IL2CPP_PATH";
            var originalBytes = File.ReadAllBytes(path);
            var settings = HybridCLRSettings.instance;
            var previousNames = settings.hotUpdateAssemblies;
            var previousEnable = settings.enable;
            var previousPath = Environment.GetEnvironmentVariable(variable);
            var names = new[] { "Nijirank.Features" };
            try
            {
                settings.hotUpdateAssemblies = names;
                settings.enable = true;
                Environment.SetEnvironmentVariable(variable, "test-only");
                Assert.Throws<OperationCanceledException>(() =>
                {
                    using (DesktopBuildPolicy.EnterBuild(BuildTarget.StandaloneOSX, ScriptingImplementation.CoreCLR))
                    {
                        Assert.IsFalse(settings.enable);
                        Assert.AreSame(names, settings.hotUpdateAssemblies);
                        // Exercise the installed integration even with a future hot-update list.
                        var type = typeof(HybridCLRSettings).Assembly.GetType(
                            "HybridCLR.BuildProcessors.FilterHotFixAssemblies", throwOnError: true);
                        var filter = (IFilterBuildAssemblies)Activator.CreateInstance(type, nonPublic: true);
                        var assemblies = new[] { "Nijirank.Host.dll", "Nijirank.Features.dll" };
                        CollectionAssert.AreEqual(assemblies, filter.OnFilterAssemblies(BuildOptions.None, assemblies));
                        Environment.SetEnvironmentVariable(variable, null);
                        throw new OperationCanceledException();
                    }
                });
                Assert.IsTrue(settings.enable);
                Assert.AreSame(names, settings.hotUpdateAssemblies);
                Assert.AreEqual("test-only", Environment.GetEnvironmentVariable(variable));
                Assert.AreEqual(originalBytes, File.ReadAllBytes(path));
            }
            finally
            {
                settings.hotUpdateAssemblies = previousNames;
                settings.enable = previousEnable;
                Environment.SetEnvironmentVariable(variable, previousPath);
            }
        }
    }
}
