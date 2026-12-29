using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.AddressableAssets.Initialization;

namespace Apus.AssetPort
{
    /// <summary>
    /// Lets content built once serve another env (profile) or app version. Bundles and catalog are the same for all of
    /// them; only the remote catalog URL differs, and it is stored in the player's settings.json, in the content state
    /// and (as appVersion) in apus-manifest.json.
    /// </summary>
    public static class ContentReuse
    {
        const string k_Rebuild = " Build lại content (Apus > Build & Upload) rồi thử lại.";
        // JsonUtility writes "/" unescaped, "\/" is accepted too.
        static readonly Regex k_RemoteHash = new Regex("\"(https?:[^\"]+?)(\\\\?/catalog_[^\"/\\\\]*\\.hash)\"");

        /// <summary>
        /// Points the remote catalog URL in a built settings.json at <paramref name="loadPath"/>. Returns the new JSON, or
        /// null with <paramref name="problem"/> set when the content cannot be reused there.
        /// </summary>
        public static string Retarget(string settingsJson, string loadPath, out string problem)
        {
            problem = null;
            var match = settingsJson == null ? Match.Empty : k_RemoteHash.Match(settingsJson);
            if (settingsJson == null) problem = "Chưa có content Addressables đã build cho platform này." + k_Rebuild;
            else if (!match.Success) problem = "Content đã build không có remote catalog." + k_Rebuild;
            else problem = UrlProblem(match.Groups[1].Value.Replace("\\/", "/"), loadPath);
            if (problem != null) return null;
            var url = match.Groups[1];
            return settingsJson.Substring(0, url.Index) + loadPath.TrimEnd('/') + settingsJson.Substring(url.Index + url.Length);
        }

        /// <summary>
        /// Null when content built for catalog folder <paramref name="built"/> also fits <paramref name="wanted"/>: both are
        /// &lt;cdn&gt;/live/&lt;project&gt;/&lt;env&gt;/&lt;platform&gt;/&lt;version&gt; and differ in env and version only. Another CDN or project
        /// also changes the bundle URLs inside the catalog.
        /// </summary>
        public static string UrlProblem(string built, string wanted)
        {
            var a = (built ?? "").TrimEnd('/').Split('/');
            var b = (wanted ?? "").TrimEnd('/').Split('/');
            if (a.SequenceEqual(b)) return null;
            if (a.Length == b.Length && a.Length > 3 && a[a.Length - 2] == b[b.Length - 2] &&
                a.Take(a.Length - 3).SequenceEqual(b.Take(b.Length - 3))) return null;
            return "Content đã build dùng catalog '" + built + "', cấu hình hiện tại cần '" + wanted + "': khác CDN, project hoặc platform." + k_Rebuild;
        }

        /// <summary>
        /// Null when the content described by <paramref name="manifest"/> was built with exactly the given versions. Unity only
        /// calls bundles of older versions "usually" compatible, so any difference, and unknown content (null), means rebuild.
        /// </summary>
        public static string VersionProblem(ApusManifest manifest, string unityVersion, string addressablesVersion)
        {
            if (manifest == null)
                return "Không xác định được content đã build bằng Unity version nào (thiếu apus-manifest.json của lần build đó)." + k_Rebuild +
                       " Build content bằng cửa sổ Addressables Groups thì bật Generate manifest trong Project Settings > Apus Asset Port.";
            if (manifest.unityVersion == unityVersion && manifest.addressablesVersion == addressablesVersion) return null;
            return "Content được build bằng Unity " + manifest.unityVersion + " / Addressables " + manifest.addressablesVersion +
                   ", project đang dùng Unity " + unityVersion + " / Addressables " + addressablesVersion + "." + k_Rebuild;
        }

        /// <summary>
        /// Null when the content may ship as app version <paramref name="appVersion"/>. The catalog of a Content Update can
        /// point at bundles of its baseline that are no longer in the build output (Addressables reverts Prevent Updates
        /// groups, shader and MonoScript bundles), so a new app version needs a New Build.
        /// </summary>
        public static string KindProblem(ApusManifest manifest, string appVersion)
        {
            if (manifest == null || manifest.kind != PortalConstants.KindUpdate || manifest.appVersion == appVersion) return null;
            return "Lần build content gần nhất là Content Update của version " + manifest.appVersion + ", không dùng cho version " + appVersion +
                   " được: build lại content với kind Baseline (Apus > Build & Upload) rồi thử lại.";
        }

        /// <summary>Manifest of the content build that wrote <paramref name="settingsPath"/>; null when missing or left by another build.</summary>
        internal static ApusManifest ManifestOf(string settingsPath, string platform)
        {
            var dir = ManifestWriter.RemoteBuildDir();
            // The manifest is written at the end of a content build, after settings.json.
            if (File.GetLastWriteTimeUtc(Path.Combine(dir, PortalConstants.ManifestFileName)) < File.GetLastWriteTimeUtc(settingsPath)) return null;
            var manifest = ReadManifest(dir);
            return manifest != null && manifest.platform == platform ? manifest : null;
        }

        /// <summary>Keeps the write time, which <see cref="ManifestOf"/> compares.</summary>
        internal static void Rewrite(string path, string text)
        {
            var time = File.GetLastWriteTimeUtc(path);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            File.SetLastWriteTimeUtc(path, time);
        }

        /// <summary>
        /// Catalog URL for the active profile and the current app version. Addressables caches [Application.version] until
        /// the next content build or domain reload: without clearing, a version just changed in Player Settings is missed.
        /// </summary>
        internal static string CatalogLoadPath(AddressableAssetSettings settings)
        {
            AddressablesRuntimeProperties.ClearCachedPropertyValues();
            return settings.RemoteCatalogLoadPath.GetValue(settings);
        }

        /// <summary>
        /// Addressables refuses a content update when the catalog URL differs from the one in the content state. When only
        /// env/version differ, returns a temporary copy of the state with the current URL; the committed file is not touched.
        /// </summary>
        internal static string StateForCurrentCatalog(AddressableAssetSettings settings, string statePath)
        {
            var wanted = CatalogLoadPath(settings);
            var state = ContentUpdateScript.LoadContentState(statePath);
            if (state == null || string.IsNullOrEmpty(state.remoteCatalogLoadPath) || state.remoteCatalogLoadPath == wanted ||
                UrlProblem(state.remoteCatalogLoadPath, wanted) != null) return statePath;
            Debug.Log("[Apus] Content state được tạo cho " + state.remoteCatalogLoadPath + ", dùng lại cho " + wanted + ".");
            state.remoteCatalogLoadPath = wanted;
            var copy = FileUtil.GetUniqueTempPathInProject();
            // Same format as ContentUpdateScript.SaveContentState, which only accepts raw build data.
            using (var stream = File.Create(copy)) new BinaryFormatter().Serialize(stream, state);
            return copy;
        }

        /// <summary>
        /// Relabels the content already in ServerData/&lt;platform&gt; as the baseline of the current app version and returns
        /// that folder, ready to upload. Throws when there is none or it cannot be reused.
        /// </summary>
        internal static string PrepareReupload(string platform)
        {
            var dir = PlatformDir(platform);
            var manifest = ReadManifest(dir);
            if (manifest == null) throw new InvalidOperationException("Không có content đã build trong " + dir + "." + k_Rebuild);
            var slug = ApusAssetPortSettings.instance.projectSlug;
            if (manifest.platform != platform || manifest.project != slug)
                throw new InvalidOperationException("Content trong " + dir + " là của " + manifest.project + " " + manifest.platform + ", cần " + slug + " " + platform + "." + k_Rebuild);
            var problem = VersionProblem(manifest, Application.unityVersion, ManifestWriter.AddressablesVersion()) ??
                          KindProblem(manifest, PlayerSettings.bundleVersion);
            if (problem != null) throw new InvalidOperationException(problem);
            if (manifest.kind == PortalConstants.KindUpdate)
                throw new InvalidOperationException("Content trong " + dir + " là Content Update của version " + manifest.appVersion + ", không upload làm baseline được.");
            manifest.appVersion = PlayerSettings.bundleVersion;
            Rewrite(Path.Combine(dir, PortalConstants.ManifestFileName), manifest.ToJson());
            return dir;
        }

        internal static ApusManifest ReadManifest(string dir)
        {
            var path = Path.Combine(dir, PortalConstants.ManifestFileName);
            return File.Exists(path) ? ApusManifest.FromJson(File.ReadAllText(path)) : null;
        }

        /// <summary>Remote build folder of <paramref name="platform"/>, without switching the build target.</summary>
        static string PlatformDir(string platform)
        {
            var dir = Path.GetFullPath(ManifestWriter.RemoteBuildDir()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var active = EditorUserBuildSettings.activeBuildTarget.ToString();
            if (platform == active) return dir;
            if (Path.GetFileName(dir) != active)
                throw new InvalidOperationException("Remote.BuildPath không kết thúc bằng [BuildTarget]: switch sang " + platform + " rồi upload lại.");
            return Path.Combine(Path.GetDirectoryName(dir), platform);
        }
    }
}
