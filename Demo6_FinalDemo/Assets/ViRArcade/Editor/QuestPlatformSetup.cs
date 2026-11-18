using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;

namespace ViR.Editor
{
    /// <summary>Quest 3 player, XR and Meta settings. Everything Meta's Project Setup Tool would ask you to click.</summary>
    static class QuestPlatformSetup
    {
        public const string ApplicationId = "com.reaganpastor.virarcade";
        const BuildTargetGroup Android = BuildTargetGroup.Android;

        public static void ConfigurePlayer()
        {
            PlayerSettings.companyName = "Reagan Pastor";
            PlayerSettings.productName = "ViR Arcade";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, ApplicationId);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
            EditorUserBuildSettings.buildAppBundle = false;
            CliUtil.Log("Player configured: IL2CPP, ARM64, API 32+, Vulkan, Linear.");
        }

        public static void ConfigureXR()
        {
            EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget);
            if (perTarget == null)
            {
                CliUtil.EnsureFolder("Assets/XR");
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
            }
            if (!perTarget.HasManagerSettingsForBuildTarget(Android)) perTarget.CreateDefaultManagerSettingsForBuildTarget(Android);
            var general = perTarget.SettingsForBuildTarget(Android);
            general.InitManagerOnStart = true;
            if (!XRPackageMetadataStore.AssignLoader(general.Manager, typeof(OpenXRLoader).FullName, Android))
                CliUtil.Log("OpenXR loader already assigned for Android.");
            EditorUtility.SetDirty(perTarget);

            FeatureHelpers.RefreshFeatures(Android);
            var openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(Android);
            Enable<MetaQuestFeature>(openxr);
            Enable<Meta.XR.MetaXRFeature>(openxr);
            Enable<OculusTouchControllerProfile>(openxr);
            Enable<MetaQuestTouchPlusControllerProfile>(openxr);
            EditorUtility.SetDirty(openxr);

            var ovr = OVRProjectConfig.CachedProjectConfig;
            ovr.insightPassthroughSupport = OVRProjectConfig.FeatureSupport.Required;
            // Air hockey: grab with bare hands, and share one table between two headsets in the same room.
            ovr.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.ControllersAndHands;
            ovr.handTrackingFrequency = OVRProjectConfig.HandTrackingFrequency.HIGH;
            ovr.anchorSupport = OVRProjectConfig.AnchorSupport.Enabled;
            ovr.sharedAnchorSupport = OVRProjectConfig.FeatureSupport.Supported;
            ovr.colocationSessionSupport = OVRProjectConfig.FeatureSupport.Supported;
            if (!ovr.targetDeviceTypes.Contains(OVRProjectConfig.DeviceType.Quest3)) ovr.targetDeviceTypes.Add(OVRProjectConfig.DeviceType.Quest3);
            if (!ovr.targetDeviceTypes.Contains(OVRProjectConfig.DeviceType.Quest3S)) ovr.targetDeviceTypes.Add(OVRProjectConfig.DeviceType.Quest3S);
            OVRProjectConfig.CommitProjectConfig(ovr);

            CliUtil.Log("XR configured: OpenXR (Android) + Meta Quest Support + Meta XR Feature + Touch profiles; passthrough required, hands, shared anchors, colocation.");
            EnsureNetworking();
        }

        /// <summary>Two-headset air hockey talks over Wi-Fi, so the app must keep the INTERNET permission.</summary>
        public static void EnsureNetworking()
        {
            PlayerSettings.Android.forceInternetPermission = true;
            var quest = OpenXRSettings.GetSettingsForBuildTargetGroup(Android)?.GetFeature<MetaQuestFeature>();
            if (quest != null && quest.ForceRemoveInternetPermission)
            {
                quest.ForceRemoveInternetPermission = false;
                EditorUtility.SetDirty(quest);
            }
        }

        /// <summary>
        /// Meta's Project Setup Tool "Fix All", run synchronously so it works headless.
        /// The blocking overload is internal, so it's called through reflection.
        /// </summary>
        public static void RunMetaFixes()
        {
            var setup = typeof(OVRProjectConfig).Assembly.GetType("OVRProjectSetup");
            var fix = setup?.GetMethod("FixTasks", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (fix == null) { CliUtil.Log("OVRProjectSetup.FixTasks not found; skipping Meta fixes."); return; }
            var ps = fix.GetParameters();
            var args = new object[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                if (ps[i].ParameterType == typeof(BuildTargetGroup)) args[i] = Android;
                else if (ps[i].Name == "blocking") args[i] = true;
                else if (ps[i].Name == "logMessages" && ps[i].ParameterType.IsEnum) args[i] = Enum.ToObject(ps[i].ParameterType, 2);
                else args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : null;
            }
            for (int pass = 0; pass < 3; pass++) fix.Invoke(null, args);
            CliUtil.Log("Meta Project Setup Tool fixes applied.");
        }

        static void Enable<T>(OpenXRSettings settings) where T : OpenXRFeature
        {
            var feature = settings.GetFeature<T>();
            if (feature == null) { CliUtil.Error($"OpenXR feature {typeof(T).Name} not found."); return; }
            if (!feature.enabled)
            {
                feature.enabled = true;
                EditorUtility.SetDirty(feature);
            }
        }

        public static List<string> Check()
        {
            var problems = new List<string>();
            if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android) != ScriptingImplementation.IL2CPP) problems.Add("Android scripting backend is not IL2CPP");
            if (PlayerSettings.Android.targetArchitectures != AndroidArchitecture.ARM64) problems.Add("Android target architecture is not ARM64 only");
            var apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            if (apis.Length == 0 || apis[0] != GraphicsDeviceType.Vulkan) problems.Add("Android graphics API is not Vulkan");
            if (PlayerSettings.colorSpace != ColorSpace.Linear) problems.Add("Color space is not Linear");

            EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget);
            var manager = perTarget?.ManagerSettingsForBuildTarget(Android);
            bool hasOpenXR = false;
            if (manager != null) foreach (var l in manager.activeLoaders) if (l is OpenXRLoader) hasOpenXR = true;
            if (!hasOpenXR) problems.Add("OpenXR loader is not assigned for Android");

            var openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(Android);
            if (openxr == null) problems.Add("No OpenXR settings for Android");
            else
            {
                if (openxr.GetFeature<MetaQuestFeature>()?.enabled != true) problems.Add("Meta Quest Support feature disabled");
                if (openxr.GetFeature<Meta.XR.MetaXRFeature>()?.enabled != true) problems.Add("Meta XR Feature disabled");
                if (openxr.GetFeature<OculusTouchControllerProfile>()?.enabled != true) problems.Add("Oculus Touch controller profile disabled");
            }
            var ovrCfg = OVRProjectConfig.CachedProjectConfig;
            if (ovrCfg.insightPassthroughSupport == OVRProjectConfig.FeatureSupport.None)
                problems.Add("Passthrough support is off in the Meta project config");
            if (ovrCfg.handTrackingSupport == OVRProjectConfig.HandTrackingSupport.ControllersOnly) problems.Add("Hand tracking is off (air hockey needs it)");
            if (ovrCfg.anchorSupport != OVRProjectConfig.AnchorSupport.Enabled) problems.Add("Spatial anchors are off (shared table needs them)");
            if (ovrCfg.colocationSessionSupport == OVRProjectConfig.FeatureSupport.None) problems.Add("Colocation sessions are off");
            if (ovrCfg.sharedAnchorSupport == OVRProjectConfig.FeatureSupport.None) problems.Add("Shared anchors are off");
            if (!PlayerSettings.Android.forceInternetPermission) problems.Add("INTERNET permission is not forced (two-headset play needs Wi-Fi)");
            return problems;
        }
    }
}
