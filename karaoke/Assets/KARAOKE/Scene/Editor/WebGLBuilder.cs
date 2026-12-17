using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Video;

namespace Karaoke.EditorTools
{
    /// <summary>
    /// GitHub Pages で配信できる WebGL ビルドを作る。
    /// - GitHub Pages は .gz/.br を Content-Encoding 付きで返さないので、圧縮ファイルはブラウザ側で展開する（decompressionFallback）
    /// - WebGL は VideoClip を再生できないので、動画ファイルを StreamingAssets/Videos にコピーする（ScreenBackgroundView が URL で読む）
    /// - Jekyll にファイルを無視されないよう .nojekyll を置く
    /// </summary>
    public static class WebGLBuilder
    {
        /// <summary>出力先（プロジェクトからの相対パス。Builds/ は .gitignore 済み）。</summary>
        public const string OutputPath = "Builds/WebGL";

        /// <summary>
        /// GitHub Pages の公開先（プロジェクトからの相対パス＝リポジトリ直下の docs/）。
        /// Pages の設定は「main ブランチの /docs」。ビルド後にここへ丸ごとコピーするので、コミットして push すれば公開される。
        /// </summary>
        public const string PagesPath = "../docs";

        [MenuItem("KARAOKE/WebGL ビルド（GitHub Pages 用）", priority = 100)]
        static void BuildFromMenu()
        {
            string result = Build();
            EditorUtility.DisplayDialog("WebGL ビルド", result, "OK");
        }

        /// <summary>ビルドして結果の説明を返す。CLI からも呼べる。</summary>
        public static string Build()
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0) return "Build Settings に有効なシーンがありません。";

            ApplyPlayerSettings();

            string output = Path.GetFullPath(OutputPath);
            if (Directory.Exists(output)) Directory.Delete(output, true);

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = output,
                target = BuildTarget.WebGL,
                targetGroup = BuildTargetGroup.WebGL,
                options = BuildOptions.None,
            };
            var originalTarget = EditorUserBuildSettings.activeBuildTarget;
            var originalGroup = BuildPipeline.GetBuildTargetGroup(originalTarget);
            var swapped = SwapVideoClipsForUrls();
            BuildReport report;
            try
            {
                report = BuildPipeline.BuildPlayer(options);
            }
            finally
            {
                RestoreVideoClips(swapped);
                // ビルドで WebGL に切り替わったビルド対象を元に戻す
                if (EditorUserBuildSettings.activeBuildTarget != originalTarget)
                    EditorUserBuildSettings.SwitchActiveBuildTarget(originalGroup, originalTarget);
            }
            if (report.summary.result != BuildResult.Succeeded)
            {
                var errors = report.steps.SelectMany(s => s.messages)
                    .Where(m => m.type == LogType.Error || m.type == LogType.Exception)
                    .Select(m => m.content).Take(10);
                return $"ビルド失敗: {report.summary.result}\n" + string.Join("\n", errors);
            }

            int videos = CopyVideos(output);
            File.WriteAllText(Path.Combine(output, ".nojekyll"), "");
            string pages = CopyToPages(output);

            long bytes = Directory.GetFiles(output, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            return $"ビルド成功: {output}\n合計 {bytes / (1024f * 1024f):F1} MB、動画 {videos} 本をコピー、" +
                   $"所要 {report.summary.totalTime.TotalSeconds:F0} 秒\n公開用にコピー: {pages}（コミットして push すると Pages に反映）";
        }

        /// <summary>ビルド結果を PagesPath に作り直してコピーし、コピー先の絶対パスを返す。</summary>
        static string CopyToPages(string output)
        {
            string pages = Path.GetFullPath(PagesPath);
            if (Directory.Exists(pages)) Directory.Delete(pages, true);
            foreach (string file in Directory.GetFiles(output, "*", SearchOption.AllDirectories))
            {
                string dest = Path.Combine(pages, Path.GetRelativePath(output, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(file, dest);
            }
            return pages;
        }

        static void ApplyPlayerSettings()
        {
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.defaultWebScreenWidth = 1280;
            PlayerSettings.defaultWebScreenHeight = 720;
            PlayerSettings.runInBackground = true;
        }

        /// <summary>
        /// 曲データの VideoClip を、ビルドの間だけ StreamingAssets の URL に差し替える。
        /// VideoClip を参照したままだと、WebGL では再生しない動画がデータに入って読み込みが重くなるため。
        /// </summary>
        static List<(KaraokeSongData song, VideoClip clip, string url)> SwapVideoClipsForUrls()
        {
            var swapped = new List<(KaraokeSongData, VideoClip, string)>();
            foreach (var guid in AssetDatabase.FindAssets("t:KaraokeSongData", new[] { "Assets" }))
            {
                var song = AssetDatabase.LoadAssetAtPath<KaraokeSongData>(AssetDatabase.GUIDToAssetPath(guid));
                if (song == null || song.backgroundVideo == null) continue;
                swapped.Add((song, song.backgroundVideo, song.backgroundVideoUrl));
                if (string.IsNullOrEmpty(song.backgroundVideoUrl))
                    song.backgroundVideoUrl = ScreenBackgroundView.WebGLVideoFolder + "/" + song.backgroundVideo.name +
                                              ScreenBackgroundView.WebGLVideoExtension;
                song.backgroundVideo = null;
                EditorUtility.SetDirty(song);
                AssetDatabase.SaveAssetIfDirty(song);
            }
            return swapped;
        }

        static void RestoreVideoClips(List<(KaraokeSongData song, VideoClip clip, string url)> swapped)
        {
            foreach (var (song, clip, url) in swapped)
            {
                if (song == null) continue;
                song.backgroundVideo = clip;
                song.backgroundVideoUrl = url;
                EditorUtility.SetDirty(song);
                AssetDatabase.SaveAssetIfDirty(song);
            }
        }

        /// <summary>プロジェクト内の動画（mp4）を StreamingAssets/Videos/&lt;名前&gt;.mp4 にコピーする。</summary>
        static int CopyVideos(string output)
        {
            string dir = Path.Combine(output, "StreamingAssets", ScreenBackgroundView.WebGLVideoFolder);
            int count = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:VideoClip", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var clip = AssetDatabase.LoadAssetAtPath<VideoClip>(path);
                if (clip == null) continue;
                if (!path.EndsWith(ScreenBackgroundView.WebGLVideoExtension, System.StringComparison.OrdinalIgnoreCase))
                {
                    Debug.LogWarning($"[Karaoke] WebGL では mp4 以外の動画は再生できないのでコピーしません: {path}");
                    continue;
                }
                Directory.CreateDirectory(dir);
                File.Copy(path, Path.Combine(dir, clip.name + ScreenBackgroundView.WebGLVideoExtension), true);
                count++;
            }
            return count;
        }
    }
}
