using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Android;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;
using System.Reflection;

namespace PartyQuest.Editor
{
    public static class ProjectSetup
    {
        private const string ScenePath = "Assets/PartyQuest/Scenes/House.unity";
        private const string XrPath = "Assets/PartyQuest/Settings/XRGeneralSettingsPerBuildTarget.asset";
        private const string ApkPath = "Builds/PartyQuest.apk";

        // Draw the house and Q mark once, before the existing export workflow.
        private static void ConfigureIcon()
        {
            const string path = "Assets/PartyQuest/Settings/HouseMark.asset";
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (icon == null)
            {
                const int size = 512;
                icon = new Texture2D(size,size,TextureFormat.RGBA32,false);
                var pixels = new Color32[size*size];
                for (int i=0;i<pixels.Length;i++)
                {
                    float x=(i%size+0.5f)/size-0.5f, y=(i/size+0.5f)/size-0.5f;
                    float radius=Mathf.Sqrt(x*x+(y+0.042f)*(y+0.042f));
                    float roof=Mathf.Abs(y+Mathf.Abs(x)*0.71f-0.292f);
                    bool tail=x>0.058f && x<0.215f && Mathf.Abs(x+y+0.042f)<0.037f;
                    Color c=Color.Lerp(new Color(0.018f,0.047f,0.11f),new Color(0.065f,0.24f,0.34f),y+0.5f);
                    if (Mathf.Abs(radius-0.157f)<0.034f || tail) c=new Color(0.96f,1f,0.98f);
                    if (roof<0.036f && Mathf.Abs(x)<0.285f) c=new Color(0.24f,0.94f,0.76f);
                    pixels[i]=c;
                }
                icon.SetPixels32(pixels);
                icon.Apply();
                AssetDatabase.CreateAsset(icon,path);
            }
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown,new[] {icon},IconKind.Any);
        }

        [MenuItem("PartyQuest/Configure project")]
        public static void Configure()
        {
            EnableInputSystem();
            Directory.CreateDirectory("Assets/PartyQuest/Scenes");
            Directory.CreateDirectory("Assets/PartyQuest/Settings");
            AssetDatabase.Refresh();

            if (!File.Exists(ScenePath))
            {
                if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    return;
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }

            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.companyName = "PartyQuest";
            PlayerSettings.productName = "PartyQuest";
            PlayerSettings.bundleVersion = "PartyQuest";
            PlayerSettings.Android.bundleVersionCode = 29;
            ConfigureIcon();
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "org.partyquest.vr");
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });

            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey,
                    out XRGeneralSettingsPerBuildTarget general) || general == null)
            {
                general = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(XrPath);
                if (general == null)
                {
                    general = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                    AssetDatabase.CreateAsset(general, XrPath);
                }
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, general, true);
            }
            const BuildTargetGroup group = BuildTargetGroup.Android;
            if (!general.HasSettingsForBuildTarget(group)) general.CreateDefaultSettingsForBuildTarget(group);
            if (!general.HasManagerSettingsForBuildTarget(group)) general.CreateDefaultManagerSettingsForBuildTarget(group);
            var manager = general.ManagerSettingsForBuildTarget(group);
            if (!manager.activeLoaders.Any(loader => loader != null && loader.GetType().FullName == "UnityEngine.XR.OpenXR.OpenXRLoader"))
            {
                if (!XRPackageMetadataStore.AssignLoader(manager, "UnityEngine.XR.OpenXR.OpenXRLoader", group))
                    throw new InvalidOperationException("Could not assign the OpenXR loader.");
            }
            FeatureHelpers.RefreshFeatures(group);
            var xr = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (xr == null) throw new InvalidOperationException("Android OpenXR settings are unavailable.");
            bool profileFound = false;
            bool metaFound = false;
            foreach (var feature in xr.GetFeatures())
            {
                if (feature is MetaQuestFeature)
                {
                    feature.enabled = true;
                    EditorUtility.SetDirty(feature);
                    metaFound = true;
                }
                if (feature is MetaQuestTouchPlusControllerProfile || feature is OculusTouchControllerProfile)
                {
                    feature.enabled = true;
                    EditorUtility.SetDirty(feature);
                    profileFound = true;
                }
            }
            if (!metaFound || !profileFound)
                throw new InvalidOperationException("Meta Quest OpenXR features or controller profiles were not found.");
            EditorUtility.SetDirty(xr);
            EditorUtility.SetDirty(general);
            AssetDatabase.SaveAssets();
            Debug.Log("PartyQuest project configured.");
        }

        private static void EnableInputSystem()
        {
            var helper = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("UnityEngine.InputSystem.Editor.EditorPlayerSettingHelpers"))
                .FirstOrDefault(type => type != null);
            var property = helper?.GetProperty("newSystemBackendsEnabled",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (property == null)
                throw new InvalidOperationException("Input System editor settings helper is unavailable.");
            if (!(bool)property.GetValue(null)) property.SetValue(null, true);
        }
        [MenuItem("PartyQuest/Build Quest APK")]
        public static void BuildQuest()
        {
            Configure();
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                if (Application.isBatchMode)
                    throw new InvalidOperationException("Launch Unity with -buildTarget Android.");
                if (!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
                    throw new InvalidOperationException("Android Build Support is not installed.");
            }
#if !ENABLE_INPUT_SYSTEM
            throw new InvalidOperationException("Enable Input System Package (New) in Player settings and restart Unity.");
#else
            Directory.CreateDirectory("Builds");
            string previousGradleHome = AndroidExternalToolsSettings.Gradle.userHomePath;
            BuildReport report;
            try
            {
                string gradleHome = Path.GetFullPath(".cache/gradle");
                Directory.CreateDirectory(gradleHome);
                AndroidExternalToolsSettings.Gradle.userHomePath = gradleHome;
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = ApkPath,
                    target = BuildTarget.Android,
                    options = BuildOptions.CompressWithLz4
                });
            }
            finally
            {
                AndroidExternalToolsSettings.Gradle.userHomePath = previousGradleHome;
            }
            if (report.summary.result != BuildResult.Succeeded)
                throw new Exception("Quest APK build failed. See the Unity log.");
            Debug.Log("Quest APK created at " + ApkPath);
#endif
        }

        public static void ExportQuestProject()
        {
            HandSystemChecks.Run();
            SandboxChecks.Run();
            VariantChecks.Run();
            Configure();
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new InvalidOperationException("Launch Unity with -buildTarget Android.");
            bool previous = EditorUserBuildSettings.exportAsGoogleAndroidProject;
            try
            {
                EditorUserBuildSettings.exportAsGoogleAndroidProject = true;
                string work = Environment.GetEnvironmentVariable("PARTYQUEST_BUILD_WORK") ?? ".cache";
                Directory.CreateDirectory(work);
                string output = Path.GetFullPath(Path.Combine(work, "android-export-current"));
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = output,
                    target = BuildTarget.Android,
                    options = BuildOptions.CompressWithLz4 | BuildOptions.CleanBuildCache
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new Exception("Quest Android project export failed.");
                Debug.Log("Quest Android project exported to " + output);
            }
            finally { EditorUserBuildSettings.exportAsGoogleAndroidProject = previous; }
        }
    }
}
