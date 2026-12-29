using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

namespace Apus.AssetPort
{
    /// <summary>Values from the portal's project Settings page ("Cấu hình nhanh" JSON).</summary>
    public class PortalSetupConfig
    {
        public string Project = "";
        public string PortalUrl = "";
        public string CdnBaseUrl = "";
        public string EnvPathDev = "";
        public string EnvPathStaging = "";

        public const string EnvPathProd = "prod";

        static readonly Regex k_EnvPath = new Regex(@"^[a-z0-9][a-z0-9-]{0,39}\z", RegexOptions.CultureInvariant);

        public static PortalSetupConfig FromSettings(ApusAssetPortSettings s) => new PortalSetupConfig
        {
            Project = s.projectSlug ?? "",
            PortalUrl = s.portalUrl ?? "",
            CdnBaseUrl = s.cdnBaseUrl ?? "",
            EnvPathDev = s.envPathDev ?? "",
            EnvPathStaging = s.envPathStaging ?? "",
        };

        /// <summary>Parses the JSON copied from the portal. Throws <see cref="FormatException"/> with a readable message.</summary>
        public static PortalSetupConfig Parse(string json)
        {
            object root;
            try
            {
                root = Json.Parse(json ?? "");
            }
            catch (Exception e)
            {
                throw new FormatException("Không đọc được JSON: " + e.Message);
            }
            var o = Json.AsObject(root) ?? throw new FormatException("JSON phải là một object { … } copy từ trang Settings của portal.");
            var envPaths = Json.AsObject(o.TryGetValue("envPaths", out var ep) ? ep : null) ?? throw new FormatException("Thiếu envPaths.");
            return new PortalSetupConfig
            {
                Project = Json.GetString(o, "project") ?? "",
                PortalUrl = Json.GetString(o, "portalUrl") ?? "",
                CdnBaseUrl = Json.GetString(o, "cdnBaseUrl") ?? "",
                EnvPathDev = Json.GetString(envPaths, "dev") ?? "",
                EnvPathStaging = Json.GetString(envPaths, "staging") ?? "",
            };
        }

        public string EnvPath(string env) => env == "dev" ? EnvPathDev : env == "staging" ? EnvPathStaging : EnvPathProd;

        public string CdnBase => (CdnBaseUrl ?? "").Trim().TrimEnd('/');

        // Addressables bundle hashes ignore the Unity version: a rebuild with another Unity version keeps
        // the names but changes the bytes, so each Unity version gets its own folder on the CDN.
        public string BundleLoadPath => CdnBase + "/bundles/" + Project + "/[BuildTarget]/[UnityEngine.Application.unityVersion]";

        public string CatalogLoadPath(string env) =>
            CdnBase + "/live/" + Project + "/" + EnvPath(env) + "/[BuildTarget]/[UnityEngine.Application.version]";

        /// <summary>Problems that block Apply; empty means OK.</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (!ManifestValidator.IsValidSlug(Project)) errors.Add("Project slug không hợp lệ: '" + Project + "'.");
            // Usually https://cdn.<domain>; a path is allowed for the local dev CDN (http://127.0.0.1:8787/__dev_cdn).
            if (!Uri.TryCreate(CdnBase, UriKind.Absolute, out var cdn) || (cdn.Scheme != "https" && cdn.Scheme != "http") || !string.IsNullOrEmpty(cdn.Query))
                errors.Add("CDN base URL phải có dạng https://cdn.<domain>: '" + CdnBaseUrl + "'.");
            if (!k_EnvPath.IsMatch(EnvPathDev ?? "")) errors.Add("envPath dev không hợp lệ: '" + EnvPathDev + "'.");
            if (!k_EnvPath.IsMatch(EnvPathStaging ?? "")) errors.Add("envPath staging không hợp lệ: '" + EnvPathStaging + "'.");
            if (!string.IsNullOrEmpty(PortalUrl) && !Uri.TryCreate(PortalUrl, UriKind.Absolute, out _)) errors.Add("Portal URL không hợp lệ: '" + PortalUrl + "'.");
            return errors;
        }

        /// <summary>Non-blocking remarks shown before Apply.</summary>
        public List<string> Warnings()
        {
            var warnings = new List<string>();
            if (CdnBase.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !ApusCredentials.IsLocalhost(CdnBase))
                warnings.Add("CDN dùng http: iOS chặn http (App Transport Security). Dùng https cho bản build thật.");
            if (EnvPathDev == "dev" || EnvPathStaging == "staging")
                warnings.Add("envPath dev/staging không có hậu tố ngẫu nhiên: người ngoài có thể đoán path và tải content chưa phát hành.");
            return warnings;
        }
    }

    /// <summary>
    /// Applies the required Addressables setup (README "Cấu hình Addressables"): 3 profiles dev/staging/prod,
    /// remote catalog paths, Player Version Override, update restrictions, and optionally the group rules.
    /// Idempotent: running it again only rewrites the values it owns.
    /// </summary>
    public static class AddressablesSetup
    {
        public const string CatalogLoadPathVar = "Apus.CatalogLoadPath";
        public const string RemoteBuildPathVar = "Remote.BuildPath";
        public const string RemoteLoadPathVar = "Remote.LoadPath";
        public const string RemoteBuildPathValue = "ServerData/[BuildTarget]";
        public static readonly string[] Envs = { "dev", "staging", "prod" };

        public struct Options
        {
            /// <summary>Profile left active after Apply (Editor play mode and player builds use it).</summary>
            public string ActiveProfile;
            /// <summary>Remote groups → Append Hash + Remote.BuildPath; local groups → Prevent Updates.</summary>
            public bool FixGroups;
            /// <summary>
            /// "Only update catalogs manually": Addressables.InitializeAsync keeps the cached catalog and the game decides
            /// when to call CheckForCatalogUpdates/UpdateCatalogs (shows progress, handles offline). Off = Addressables
            /// silently switches catalog during init and CheckForCatalogUpdates then finds nothing.
            /// </summary>
            public bool ManualCatalogUpdate;
            /// <summary>
            /// "Build Addressables on Player Build" off (default false = on, as before): player builds skip Addressables, so
            /// bumping the version code doesn't produce new bundles/catalog to upload; build content via Build &amp; Upload when it changes.
            /// </summary>
            public bool DoNotBuildWithPlayer;
            /// <summary>Group names left untouched by <see cref="FixGroups"/>.</summary>
            public ICollection<string> SkipGroups;
            /// <summary>Keep the current Content State Build Path instead of resetting it to the default.</summary>
            public bool KeepContentStatePath;
            /// <summary>Keep the current Check for Update Issues instead of forcing Fail Build.</summary>
            public bool KeepUpdateRestrictions;
        }

        /// <summary>Applies <paramref name="config"/>; returns a log of what changed. Throws on invalid config.</summary>
        public static List<string> Apply(PortalSetupConfig config, Options options)
        {
            var errors = config.Validate();
            if (errors.Count > 0) throw new ArgumentException(string.Join("\n", errors));

            var log = new List<string>();
            var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);

            var apus = ApusAssetPortSettings.instance;
            apus.projectSlug = config.Project;
            if (!string.IsNullOrEmpty(config.PortalUrl)) apus.portalUrl = ApusCredentials.NormalizeUrl(config.PortalUrl);
            apus.cdnBaseUrl = config.CdnBase;
            apus.envPathDev = config.EnvPathDev;
            apus.envPathStaging = config.EnvPathStaging;
            apus.setupSkipGroups = new List<string>(options.SkipGroups ?? Array.Empty<string>());
            apus.setupKeepContentStatePath = options.KeepContentStatePath;
            apus.setupKeepUpdateRestrictions = options.KeepUpdateRestrictions;
            apus.SaveSettings();
            log.Add("Project Settings > Apus Asset Port: slug " + config.Project + (string.IsNullOrEmpty(config.PortalUrl) ? "" : ", portal " + apus.portalUrl));

            ApplyProfiles(settings, config, string.IsNullOrEmpty(options.ActiveProfile) ? "staging" : options.ActiveProfile, log);
            ApplyCatalogSettings(settings, options, log);
            settings.DisableCatalogUpdateOnStartup = options.ManualCatalogUpdate;
            log.Add("Only update catalogs manually = " + (options.ManualCatalogUpdate ? "bật (game tự gọi CheckForCatalogUpdates)" : "tắt (Addressables tự cập nhật lúc khởi động)"));
            if (options.FixGroups) ApplyGroups(settings, options.SkipGroups, log);

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            return log;
        }

        static void ApplyProfiles(AddressableAssetSettings settings, PortalSetupConfig config, string active, List<string> log)
        {
            var profiles = settings.profileSettings;
            var names = profiles.GetVariableNames();
            foreach (var v in new[] { RemoteBuildPathVar, RemoteLoadPathVar, CatalogLoadPathVar })
            {
                if (names.Contains(v)) continue;
                profiles.CreateValue(v, "");
                log.Add("Tạo biến profile " + v);
            }

            var copyFrom = settings.activeProfileId;
            foreach (var env in Envs)
            {
                var id = profiles.GetProfileId(env);
                if (string.IsNullOrEmpty(id))
                {
                    id = profiles.AddProfile(env, copyFrom);
                    log.Add("Tạo profile " + env);
                }
                profiles.SetValue(id, RemoteBuildPathVar, RemoteBuildPathValue);
                profiles.SetValue(id, RemoteLoadPathVar, config.BundleLoadPath);
                profiles.SetValue(id, CatalogLoadPathVar, config.CatalogLoadPath(env));
                log.Add("Profile " + env + ": catalog " + config.CatalogLoadPath(env));
            }

            var activeId = profiles.GetProfileId(active);
            if (!string.IsNullOrEmpty(activeId))
            {
                settings.activeProfileId = activeId;
                log.Add("Profile đang dùng: " + active);
            }
        }

        static void ApplyCatalogSettings(AddressableAssetSettings settings, Options options, List<string> log)
        {
            settings.BuildRemoteCatalog = true;
            settings.RemoteCatalogBuildPath.SetVariableByName(settings, RemoteBuildPathVar);
            settings.RemoteCatalogLoadPath.SetVariableByName(settings, CatalogLoadPathVar);
            settings.OverridePlayerVersion = "content";
            var buildWithPlayer = !options.DoNotBuildWithPlayer;
            settings.BuildAddressablesWithPlayerBuild = buildWithPlayer
                ? AddressableAssetSettings.PlayerBuildOption.BuildWithPlayer
                : AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer;
            if (!options.KeepUpdateRestrictions) settings.CheckForContentUpdateRestrictionsOption = CheckForContentUpdateRestrictionsOptions.FailBuild;
            // A custom path would leave the existing content state behind: say so, the next update needs it.
            if (options.KeepContentStatePath)
                log.Add("Content State Build Path: giữ nguyên '" + settings.ContentStateBuildPath + "'");
            else if (!string.IsNullOrEmpty(settings.ContentStateBuildPath))
                log.Add("⚠ Content State Build Path '" + settings.ContentStateBuildPath + "' đổi về mặc định Assets/AddressableAssetsData/<platform>: " +
                        "chuyển addressables_content_state.bin sang đó (và commit) trước khi build content update, nếu không update sẽ báo thiếu content state.");
            if (!options.KeepContentStatePath) settings.ContentStateBuildPath = ""; // default: Assets/AddressableAssetsData/<platform>, commit it
            log.Add("Remote catalog: bật, Build Path = " + RemoteBuildPathVar + ", Load Path = " + CatalogLoadPathVar);
            log.Add("Player Version Override = content, Build Addressables on Player Build = " + (buildWithPlayer ? "bật" : "tắt") +
                    ", Check for Update Issues = " + (options.KeepUpdateRestrictions ? "giữ nguyên (" + settings.CheckForContentUpdateRestrictionsOption + ")" : "Fail Build"));
        }

        /// <summary>Groups that "fix groups" can touch: editable, with a BundledAssetGroupSchema.</summary>
        public static IEnumerable<AddressableAssetGroup> FixableGroups(AddressableAssetSettings settings)
        {
            if (settings == null) yield break;
            foreach (var group in settings.groups)
                if (group != null && !group.ReadOnly && group.GetSchema<BundledAssetGroupSchema>() != null) // ReadOnly: built-in "Built In Data"
                    yield return group;
        }

        static void ApplyGroups(AddressableAssetSettings settings, ICollection<string> skip, List<string> log)
        {
            foreach (var group in FixableGroups(settings).ToList())
            {
                if (skip != null && skip.Contains(group.Name))
                {
                    log.Add("Group " + group.Name + ": bỏ qua (giữ nguyên)");
                    continue;
                }
                var bundled = group.GetSchema<BundledAssetGroupSchema>();
                if (IsRemote(settings, bundled))
                {
                    var changed = false;
                    if (bundled.BundleNaming != BundledAssetGroupSchema.BundleNamingStyle.AppendHash)
                    {
                        bundled.BundleNaming = BundledAssetGroupSchema.BundleNamingStyle.AppendHash;
                        changed = true;
                    }
                    if (bundled.BuildPath.GetName(settings) != RemoteBuildPathVar)
                    {
                        bundled.BuildPath.SetVariableByName(settings, RemoteBuildPathVar);
                        changed = true;
                    }
                    if (bundled.LoadPath.GetName(settings) != RemoteLoadPathVar)
                    {
                        bundled.LoadPath.SetVariableByName(settings, RemoteLoadPathVar);
                        changed = true;
                    }
                    if (changed)
                    {
                        EditorUtility.SetDirty(bundled);
                        log.Add("Group remote " + group.Name + ": Append Hash, " + RemoteBuildPathVar + "/" + RemoteLoadPathVar);
                    }
                }
                else
                {
                    var cu = group.GetSchema<ContentUpdateGroupSchema>() ?? group.AddSchema<ContentUpdateGroupSchema>();
                    if (!cu.StaticContent)
                    {
                        cu.StaticContent = true;
                        // Schemas are separate assets: dirty them or the change is lost on save.
                        EditorUtility.SetDirty(cu);
                        log.Add("Group local " + group.Name + ": bật Prevent Updates");
                    }
                }
                EditorUtility.SetDirty(group);
            }
        }

        /// <summary>A group is remote when its load path points at a URL (or at the Remote.LoadPath variable).</summary>
        static bool IsRemote(AddressableAssetSettings settings, BundledAssetGroupSchema schema)
        {
            if (schema.LoadPath.GetName(settings) == RemoteLoadPathVar) return true;
            var load = schema.LoadPath.GetValue(settings) ?? "";
            return load.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || load.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Apus > Setup Addressables…: paste the portal JSON (or fill the fields) and apply.</summary>
    public class AddressablesSetupWindow : EditorWindow
    {
        PortalSetupConfig m_Config;
        string m_Paste = "";
        string m_PasteError;
        bool m_FixGroups = true;
        bool m_ManualCatalogUpdate = true;
        bool m_BuildWithPlayer = true;
        bool m_KeepContentStatePath;
        bool m_KeepUpdateRestrictions;
        HashSet<string> m_SkipGroups = new HashSet<string>();
        bool m_GroupsFoldout;
        int m_ActiveProfile = 1; // staging
        List<string> m_Log;
        Vector2 m_Scroll;

        [MenuItem("Apus/Setup Addressables…", priority = 10)]
        public static void Open()
        {
            var w = GetWindow<AddressablesSetupWindow>(true, "Apus · Setup Addressables");
            w.minSize = new Vector2(560, 520);
            w.Show();
        }

        void OnEnable()
        {
            m_Config = PortalSetupConfig.FromSettings(ApusAssetPortSettings.instance);
            var apus = ApusAssetPortSettings.instance;
            m_SkipGroups = new HashSet<string>(apus.setupSkipGroups ?? new List<string>());
            m_KeepContentStatePath = apus.setupKeepContentStatePath;
            m_KeepUpdateRestrictions = apus.setupKeepUpdateRestrictions;
            // Start from the project's current values so re-running Apply doesn't silently flip them.
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null) return;
            m_BuildWithPlayer = settings.BuildAddressablesWithPlayerBuild != AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer;
            // First setup (no Apus profiles yet): keep the recommended default instead of Addressables' own.
            if (!string.IsNullOrEmpty(settings.profileSettings.GetProfileId(AddressablesSetup.Envs[2])))
                m_ManualCatalogUpdate = settings.DisableCatalogUpdateOnStartup;
            var active = Array.IndexOf(AddressablesSetup.Envs, settings.profileSettings.GetProfileName(settings.activeProfileId));
            if (active >= 0) m_ActiveProfile = active;
        }

        void OnGUI()
        {
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            EditorGUILayout.HelpBox(
                "1. Mở portal > Project > Settings, bấm Copy ở khung \"Cấu hình nhanh cho Unity\".\n" +
                "2. Dán vào ô dưới, bấm \"Đọc cấu hình\" (hoặc nhập tay từng ô).\n" +
                "3. Bấm Apply: tạo/cập nhật 3 profile dev, staging, prod và cấu hình remote catalog theo chuẩn của portal.",
                MessageType.Info);

            EditorGUILayout.LabelField("Dán cấu hình từ portal", EditorStyles.boldLabel);
            m_Paste = EditorGUILayout.TextArea(m_Paste, GUILayout.MinHeight(70));
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(m_Paste)))
            {
                if (GUILayout.Button("Đọc cấu hình"))
                {
                    try
                    {
                        m_Config = PortalSetupConfig.Parse(m_Paste);
                        m_PasteError = null;
                        GUI.FocusControl(null);
                    }
                    catch (FormatException e)
                    {
                        m_PasteError = e.Message;
                    }
                }
            }
            if (m_PasteError != null) EditorGUILayout.HelpBox(m_PasteError, MessageType.Error);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Giá trị", EditorStyles.boldLabel);
            EditorGUIUtility.labelWidth = 140;
            m_Config.Project = EditorGUILayout.TextField("Project slug", m_Config.Project).Trim();
            m_Config.PortalUrl = EditorGUILayout.TextField("Portal URL", m_Config.PortalUrl).Trim();
            m_Config.CdnBaseUrl = EditorGUILayout.TextField("CDN base URL", m_Config.CdnBaseUrl).Trim();
            m_Config.EnvPathDev = EditorGUILayout.TextField("envPath dev", m_Config.EnvPathDev).Trim();
            m_Config.EnvPathStaging = EditorGUILayout.TextField("envPath staging", m_Config.EnvPathStaging).Trim();
            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.TextField("envPath prod", PortalSetupConfig.EnvPathProd);

            EditorGUILayout.Space();
            m_ActiveProfile = EditorGUILayout.Popup(new GUIContent("Profile đang dùng", "Profile dùng khi build player. Bản QA: staging; bản store: prod."), m_ActiveProfile, AddressablesSetup.Envs);
            m_FixGroups = EditorGUILayout.ToggleLeft(
                new GUIContent("Sửa group theo chuẩn (remote: Append Hash + Remote.*; local: Prevent Updates)",
                    "Không đổi asset nào, chỉ đổi schema của group."), m_FixGroups);
            if (m_FixGroups) DrawGroupList();
            m_ManualCatalogUpdate = EditorGUILayout.ToggleLeft(
                new GUIContent("Only update catalogs manually (game tự kiểm tra content mới lúc khởi động, xem README mục 7)",
                    "Bật: InitializeAsync dùng catalog đã cache, game gọi CheckForCatalogUpdates/UpdateCatalogs để hiện tiến trình và xử lý mất mạng. " +
                    "Tắt: Addressables tự đổi catalog trong InitializeAsync."), m_ManualCatalogUpdate);
            m_BuildWithPlayer = EditorGUILayout.ToggleLeft(
                new GUIContent("Build Addressables on Player Build",
                    "Bật: mỗi lần build player build luôn Addressables (lên version code là có catalog mới phải upload). " +
                    "Tắt: build player không đụng tới Addressables; build content bằng Build & Upload trước khi build player."), m_BuildWithPlayer);
            if (!m_BuildWithPlayer)
                EditorGUILayout.HelpBox("Build player sẽ dùng content đã build sẵn trong Library. Build lại content (Build & Upload) khi đổi asset hoặc script mà asset dùng. " +
                    "Đổi profile (env) hoặc app version thì không cần: build player tự sửa URL catalog. App version mới vẫn phải upload lại content (nút trong Build & Upload) rồi publish.", MessageType.None);
            m_KeepContentStatePath = EditorGUILayout.ToggleLeft(
                new GUIContent("Giữ nguyên Content State Build Path",
                    "Tắt: đổi về mặc định Assets/AddressableAssetsData/<platform> (commit được). Bật: giữ path riêng của project, tự đảm bảo addressables_content_state.bin không mất."), m_KeepContentStatePath);
            m_KeepUpdateRestrictions = EditorGUILayout.ToggleLeft(
                new GUIContent("Giữ nguyên Check for Update Issues",
                    "Tắt: ép Fail Build (chặn content update phá bản app đang chạy). Bật: giữ giá trị hiện tại."), m_KeepUpdateRestrictions);

            var errors = m_Config.Validate();
            foreach (var w in m_Config.Warnings()) EditorGUILayout.HelpBox(w, MessageType.Warning);
            if (errors.Count > 0) EditorGUILayout.HelpBox(string.Join("\n", errors), MessageType.Error);

            if (errors.Count == 0)
            {
                EditorGUILayout.LabelField("Sẽ đặt", EditorStyles.boldLabel);
                EditorGUILayout.SelectableLabel(Preview(m_Config), EditorStyles.textArea, GUILayout.MinHeight(86));
            }

            using (new EditorGUI.DisabledScope(errors.Count > 0))
            {
                if (GUILayout.Button("Apply", GUILayout.Height(28)))
                {
                    m_Log = AddressablesSetup.Apply(m_Config, new AddressablesSetup.Options
                    {
                        ActiveProfile = AddressablesSetup.Envs[m_ActiveProfile],
                        FixGroups = m_FixGroups,
                        ManualCatalogUpdate = m_ManualCatalogUpdate,
                        DoNotBuildWithPlayer = !m_BuildWithPlayer,
                        SkipGroups = m_SkipGroups,
                        KeepContentStatePath = m_KeepContentStatePath,
                        KeepUpdateRestrictions = m_KeepUpdateRestrictions,
                    });
                    Debug.Log("[Apus] Setup Addressables:\n" + string.Join("\n", m_Log));
                    ConfigChecker.RunAndLog(true);
                }
            }

            if (m_Log != null)
            {
                EditorGUILayout.HelpBox("Đã áp dụng. Kết quả kiểm tra cấu hình in ở Console.\n" + string.Join("\n", m_Log), MessageType.None);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Check Addressables Config")) ConfigChecker.RunAndLog(true);
                if (GUILayout.Button("Mở Build & Upload")) BuildAndUploadWindow.Open();
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        void DrawGroupList()
        {
            var groups = AddressablesSetup.FixableGroups(AddressableAssetSettingsDefaultObject.Settings).ToList();
            if (groups.Count == 0) return;
            EditorGUI.indentLevel++;
            m_GroupsFoldout = EditorGUILayout.Foldout(m_GroupsFoldout,
                "Group được sửa (" + groups.Count(g => !m_SkipGroups.Contains(g.Name)) + "/" + groups.Count + ")", true);
            if (m_GroupsFoldout)
            {
                foreach (var g in groups)
                {
                    var on = !m_SkipGroups.Contains(g.Name);
                    if (EditorGUILayout.ToggleLeft(g.Name, on) == on) continue;
                    if (on) m_SkipGroups.Add(g.Name);
                    else m_SkipGroups.Remove(g.Name);
                }
            }
            EditorGUI.indentLevel--;
        }

        static string Preview(PortalSetupConfig c)
        {
            var lines = new List<string>
            {
                AddressablesSetup.RemoteBuildPathVar + " = " + AddressablesSetup.RemoteBuildPathValue,
                AddressablesSetup.RemoteLoadPathVar + " = " + c.BundleLoadPath,
            };
            foreach (var env in AddressablesSetup.Envs) lines.Add(AddressablesSetup.CatalogLoadPathVar + " [" + env + "] = " + c.CatalogLoadPath(env));
            return string.Join("\n", lines);
        }
    }
}
