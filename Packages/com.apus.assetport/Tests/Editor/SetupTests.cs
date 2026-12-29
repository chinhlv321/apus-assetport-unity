using NUnit.Framework;

namespace Apus.AssetPort.Tests
{
    public class SetupTests
    {
        const string k_Staging = "https://cdn.example.com/live/skyrise/staging-abc123/Android/1.2.0";

        // Shape of Library/com.unity.addressables/aa/<platform>/settings.json.
        static string SettingsJson(string loadPath) =>
            "{\"m_CatalogLocations\":[{\"m_Keys\":[\"AddressablesMainContentCatalogRemoteHash\"],\"m_InternalId\":\"" + loadPath + "/catalog_content.hash\"}]}";

        [TestCase(k_Staging)]
        [TestCase("https://cdn.example.com/live/skyrise/prod/Android/1.2.0")]
        [TestCase("https://cdn.example.com/live/skyrise/staging-abc123/Android/1.3.0")]
        [TestCase("https://cdn.example.com/live/skyrise/prod/Android/1.3.0/")]
        public void Retarget_points_catalog_at_other_env_or_app_version(string wanted)
        {
            Assert.AreEqual(SettingsJson(wanted.TrimEnd('/')), ContentReuse.Retarget(SettingsJson(k_Staging), wanted, out var problem));
            Assert.IsNull(problem);
        }

        [TestCase("https://cdn.other.com/live/skyrise/staging-abc123/Android/1.2.0")]
        [TestCase("https://cdn.example.com/live/other/staging-abc123/Android/1.2.0")]
        [TestCase("https://cdn.example.com/live/skyrise/staging-abc123/iOS/1.2.0")]
        [TestCase("")]
        public void Retarget_refuses_other_cdn_project_or_platform(string wanted)
        {
            Assert.IsNull(ContentReuse.Retarget(SettingsJson(k_Staging), wanted, out var problem));
            StringAssert.Contains(k_Staging, problem);
        }

        [Test]
        public void Retarget_fails_without_built_content_or_remote_catalog()
        {
            Assert.IsNull(ContentReuse.Retarget(null, k_Staging, out var problem));
            Assert.IsNotNull(problem);
            Assert.IsNull(ContentReuse.Retarget("{\"m_CatalogLocations\":[]}", k_Staging, out problem));
            StringAssert.Contains("không có remote catalog", problem);
        }

        [TestCase("6000.0.75f1", "2.9.1", true)]
        [TestCase("6000.0.76f1", "2.9.1", false)]
        [TestCase("6000.3.16f1", "2.9.1", false)]
        [TestCase("6000.0.75f1", "2.9.2", false)]
        public void VersionProblem_accepts_exact_versions_only(string unity, string addressables, bool ok)
        {
            var manifest = new ApusManifest { unityVersion = "6000.0.75f1", addressablesVersion = "2.9.1" };
            Assert.AreEqual(ok, ContentReuse.VersionProblem(manifest, unity, addressables) == null);
            Assert.IsNotNull(ContentReuse.VersionProblem(null, unity, addressables));
        }

        [TestCase("https://cdn/bundles/x/Android/6000.0.76f1", "6000.0.75f1", "https://cdn/bundles/x/Android/6000.0.75f1")]
        [TestCase("https://cdn/bundles/x/Android", null, "https://cdn/bundles/x/Android")]
        [TestCase("https://cdn/bundles/x/Android", "6000.0.75f1", "https://cdn/bundles/x/Android")]
        public void Remote_bundle_links_use_the_unity_version_that_built_them(string loadPath, string subdir, string expected)
        {
            Assert.AreEqual(expected, RemoteBundlesWindow.LoadPathOf(loadPath, "6000.0.76f1", subdir));
        }

        [TestCase("baseline", "2.0.0", true)]
        [TestCase("update", "1.0.0", true)]
        [TestCase("update", "2.0.0", false)]
        public void KindProblem_refuses_an_update_for_another_version(string kind, string appVersion, bool ok)
        {
            Assert.AreEqual(ok, ContentReuse.KindProblem(new ApusManifest { kind = kind, appVersion = "1.0.0" }, appVersion) == null);
        }

        [Test]
        public void IsIgnored_matches_whole_id_only()
        {
            var ignored = new[] { " Bundle-Naming ", "" };
            Assert.IsTrue(ConfigChecker.IsIgnored(ignored, "bundle-naming"));
            Assert.IsFalse(ConfigChecker.IsIgnored(ignored, "bundle"));
            Assert.IsFalse(ConfigChecker.IsIgnored(ignored, "content-state-path"));
            Assert.IsFalse(ConfigChecker.IsIgnored(null, "bundle-naming"));
        }
    }
}
