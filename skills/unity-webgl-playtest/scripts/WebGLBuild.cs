// REPLACE before use: __GAME_NAMESPACE__ (game namespace, every occurrence) and __TEMPLATE_NAME__ (folder name under Assets/WebGLTemplates).
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace __GAME_NAMESPACE__.EditorTools
{
    /// <summary>
    /// webgl-playtest: a private browser build for remote playtest, never shipped. Run in Unity batch mode on a separate worktree or rsync copy (own Library):
    ///   Unity -batchmode -nographics -quit -projectPath &lt;worktree&gt; -buildTarget WebGL -executeMethod __GAME_NAMESPACE__.EditorTools.WebGLBuild.Build -webglOut &lt;dir&gt; -logFile &lt;log&gt;
    /// (Tools/build_webgl.sh does exactly that). Only WebGL player settings are touched; the Android / iOS settings are never read or written.
    /// Brotli + Decompression Fallback (the page decompresses, the host needs no Content-Encoding), Data Caching, the __TEMPLATE_NAME__ template
    /// (config.autoSyncPersistentDataPath = true: saves flush to IndexedDB). Exit code 0 = built, 2 = build failed, 3 = bad arguments.
    /// </summary>
    public static class WebGLBuild
    {
        public const string Template = "PROJECT:__TEMPLATE_NAME__";

        public static void Build()
        {
            string outDir = Arg("-webglOut");
            if (string.IsNullOrEmpty(outDir)) { Debug.LogError("WebGLBuild: -webglOut <dir> is required"); EditorApplication.Exit(3); return; }
            Directory.CreateDirectory(outDir);
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.template = Template;
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes, locationPathName = outDir, target = BuildTarget.WebGL, targetGroup = BuildTargetGroup.WebGL, options = BuildOptions.None,
            });
            var s2 = report.summary;
            Debug.Log("WEBGL BUILD: " + s2.result + " size=" + s2.totalSize + " time=" + s2.totalTime + " errors=" + s2.totalErrors + " out=" + outDir);
            EditorApplication.Exit(s2.result == BuildResult.Succeeded ? 0 : 2);
        }

        private static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return null;
        }
    }
}
