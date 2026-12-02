using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Game.UnityClient.Editor
{
    /// <summary>
    /// Builds the development player for the Editor's active platform: Windows (64-bit) or Android. In batch mode:
    /// <c>-buildTarget Win64 -executeMethod Game.UnityClient.Editor.MegatonBuild.BuildFromCommandLine
    /// [-buildOutput &lt;path&gt;] [-MetaplayActiveEnvironmentId &lt;id&gt;]</c>, or <c>-buildTarget Android</c>. The SDK's
    /// build step bakes the environment named by <c>-MetaplayActiveEnvironmentId</c>, or the Editor's active one, into
    /// the player; it refuses an Android build for an environment on localhost.
    /// </summary>
    public static class MegatonBuild
    {
        /// <summary>
        /// Build the development player for the active platform into <paramref name="outputPath"/>, by default
        /// <c>Builds/Win64/Megaton.exe</c> or <c>Builds/Android/Megaton.apk</c> in the project. Throws when the build
        /// fails.
        /// </summary>
        /// <remarks>
        /// Only the active platform: the SDK names the player's generated serializer after the platform the Editor's
        /// scripts were compiled for, and a platform switch inside a build recompiles them only after it returns, so a
        /// player built across a switch fails to start.
        /// </remarks>
        static void BuildActivePlatform(string outputPath)
        {
            BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
            string defaultOutput = target switch
            {
                BuildTarget.StandaloneWindows64 => "Builds/Win64/Megaton.exe",
                BuildTarget.Android             => "Builds/Android/Megaton.apk",
                _ => throw new BuildFailedException($"Megaton builds for Windows (64-bit) and Android, not {target}. Start Unity with -buildTarget Win64 or -buildTarget Android."),
            };
            if (target == BuildTarget.Android)
                EditorUserBuildSettings.buildAppBundle = false;

            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes           = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                locationPathName = Path.GetFullPath(string.IsNullOrEmpty(outputPath) ? defaultOutput : outputPath),
                target           = target,
                targetGroup      = BuildPipeline.GetBuildTargetGroup(target),
                options          = BuildOptions.Development,
            };

            BuildSummary summary = BuildPipeline.BuildPlayer(options).summary;
            string result = $"{summary.result}: {summary.outputPath}, {summary.totalTime.TotalSeconds:0} s, {summary.totalErrors} errors, {summary.totalWarnings} warnings";
            Debug.Log($"[Megaton] Build {result}");
            if (summary.result != BuildResult.Succeeded)
                throw new BuildFailedException(result);
        }

        /// <summary>For <c>-executeMethod</c> in batch mode: exits the Editor with 0 on success and 1 on failure.</summary>
        public static void BuildFromCommandLine()
        {
            try
            {
                BuildActivePlatform(ReadCommandLineValue("-buildOutput"));
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>The command-line value after <paramref name="name"/>, or null when it is not given.</summary>
        static string ReadCommandLineValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int ndx = 0; ndx < args.Length - 1; ndx++)
            {
                if (string.Equals(args[ndx], name, StringComparison.OrdinalIgnoreCase))
                    return args[ndx + 1];
            }
            return null;
        }
    }
}
