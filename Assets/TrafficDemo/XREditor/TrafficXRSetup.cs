#if TRAFFIC_VIVE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

namespace TrafficDemo.EditorTools
{
    // XR configuration for VIVE Focus 3, kept out of the desktop target:
    //  * Android: OpenXR loader + VIVE XR Support + VIVE XR Interaction Group (VIVE XR Tracker) + VIVE XR Hand Tracking.
    //  * Standalone (Windows/Editor) keeps NO XR loader so the desktop rehearsal is unchanged.
    //    The optional streaming build enables Standalone XR only for the duration of that build.
    public static class TrafficXRSetup
    {
        const string Loader = "UnityEngine.XR.OpenXR.OpenXRLoader";
        static readonly string ReportDir = Path.GetFullPath("Logs/TrafficDemo");

        // Feature type -> enabled. Type names verified against VIVE OpenXR 2.5.1 and XR Hands 1.7.3 sources.
        static readonly Dictionary<string, bool> AndroidFeatures = new Dictionary<string, bool>
        {
            { "VIVE.OpenXR.VIVEFocus3Feature", true },                 // "VIVE XR Support"
            { "VIVE.OpenXR.VIVEFocus3Profile", true },                 // Focus 3 controller profile (an interaction profile must exist)
            { "VIVE.OpenXR.Interaction.ViveInteractions", true },      // "VIVE XR - Interaction Group"
            { "VIVE.OpenXR.Tracker.ViveXRTracker", true },             // XR_HTC_vive_xr_tracker_interaction (Ultimate Tracker)
            { "VIVE.OpenXR.VivePathEnumeration", true },               // enabled by the interaction group with the tracker
            { "VIVE.OpenXR.Hand.ViveHandTracking", true },             // "VIVE XR Hand Tracking" (provides the XR Hands subsystem)
            { "UnityEngine.XR.Hands.OpenXR.HandTracking", false },     // Unity's generic provider: replaced by VIVE's per HTC guide
        };
        static readonly Dictionary<string, bool> StreamingFeatures = new Dictionary<string, bool>
        {
            { "UnityEngine.XR.OpenXR.Features.Interactions.HTCViveTrackerProfile", true }, // XR_HTCX_vive_tracker_interaction (SteamVR route)
            { "VIVE.OpenXR.Interaction.ViveInteractions", true },
            { "VIVE.OpenXR.Tracker.ViveXRTracker", true },
            { "VIVE.OpenXR.VivePathEnumeration", true },
            { "VIVE.OpenXR.Hand.ViveHandTracking", true },
            { "UnityEngine.XR.Hands.OpenXR.HandTracking", false },
        };

        [MenuItem("XR Labs/Traffic Demo/Configure Focus 3 (Android OpenXR)")]
        public static void ConfigureFocus3Android()
        {
            var sb = new StringBuilder($"XR configuration report {DateTime.Now:yyyy-MM-dd HH:mm:ss}  Unity {Application.unityVersion}\n");
            AppendPackages(sb);
            EnableLoader(BuildTargetGroup.Android, true, sb);
            SetFeatures(BuildTargetGroup.Android, AndroidFeatures, sb);
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.xrlabs.trafficcontrolvr");
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            AssetDatabase.SaveAssets();
            Validate(BuildTargetGroup.Android, sb, applyAutomaticFixes: true);
            AssetDatabase.SaveAssets();
            AppendState(BuildTargetGroup.Android, sb);
            AppendState(BuildTargetGroup.Standalone, sb);
            Directory.CreateDirectory(ReportDir);
            File.WriteAllText(Path.Combine(ReportDir, "xr_config_android.txt"), sb.ToString());
            Debug.Log("[TrafficDemo] " + sb);
        }

        public static void ConfigureFocus3AndroidBatch() => Run(ConfigureFocus3Android);

        // Configure, then build the standalone Focus 3 APK at its own path.
        public static void BuildFocus3Batch() => Run(() =>
        {
            ConfigureFocus3Android();
            RoadPoliceSceneBuilder.BuildPlayer(BuildTarget.Android, "Builds/Focus3/TrafficControlVR_Focus3.apk", RoadPoliceSceneBuilder.LightScene); // the game, light city variant
        });

        // PC streaming candidate (only if Sam confirms a Windows OpenXR route). Standalone XR is restored to "no loader" afterwards.
        public static void BuildWindowsStreamingBatch() => Run(() =>
        {
            var sb = new StringBuilder("Windows streaming build\n");
            AppendPackages(sb);
            EnableLoader(BuildTargetGroup.Standalone, true, sb);
            SetFeatures(BuildTargetGroup.Standalone, StreamingFeatures, sb);
            AssetDatabase.SaveAssets();
            Validate(BuildTargetGroup.Standalone, sb, applyAutomaticFixes: false);
            try { TrafficSceneBuilder.Build(BuildTarget.StandaloneWindows64, "Builds/WindowsXR/TrafficControlVR_XR.exe"); }
            finally
            {
                EnableLoader(BuildTargetGroup.Standalone, false, sb); // keep the desktop rehearsal free of XR
                AssetDatabase.SaveAssets();
                AppendState(BuildTargetGroup.Standalone, sb);
                File.WriteAllText(Path.Combine(ReportDir, "xr_config_windows_streaming.txt"), sb.ToString());
            }
        });

        static void EnableLoader(BuildTargetGroup group, bool on, StringBuilder sb)
        {
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
                throw new Exception("XRGeneralSettingsPerBuildTarget asset missing (open Project Settings > XR Plug-in Management once).");
            if (!perTarget.HasSettingsForBuildTarget(group)) perTarget.CreateDefaultSettingsForBuildTarget(group);
            if (!perTarget.HasManagerSettingsForBuildTarget(group)) perTarget.CreateDefaultManagerSettingsForBuildTarget(group);
            var gs = perTarget.SettingsForBuildTarget(group);
            gs.InitManagerOnStart = on;
            bool ok = on ? XRPackageMetadataStore.AssignLoader(gs.Manager, Loader, group) : XRPackageMetadataStore.RemoveLoader(gs.Manager, Loader, group);
            EditorUtility.SetDirty(gs); EditorUtility.SetDirty(gs.Manager); EditorUtility.SetDirty(perTarget);
            sb.AppendLine($"{group}: OpenXR loader {(on ? "assigned" : "removed")} ok={ok}, initialize on startup={on}");
        }

        static void SetFeatures(BuildTargetGroup group, Dictionary<string, bool> wanted, StringBuilder sb)
        {
            var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (settings == null) throw new Exception("OpenXR settings missing for " + group);
            var found = new HashSet<string>();
            foreach (var f in settings.GetFeatures())
            {
                string type = f.GetType().FullName;
                if (!wanted.TryGetValue(type, out bool on)) continue;
                f.enabled = on; found.Add(type); EditorUtility.SetDirty(f);
                if (type == "VIVE.OpenXR.Interaction.ViveInteractions")
                {
                    var so = new SerializedObject(f);
                    var p = so.FindProperty("m_ViveXRTracker");
                    if (p == null) throw new Exception("ViveInteractions.m_ViveXRTracker not found: VIVE package version changed");
                    p.boolValue = true; so.ApplyModifiedPropertiesWithoutUndo();
                }
                sb.AppendLine($"{group}: feature {type} enabled={on}");
            }
            foreach (var missing in wanted.Keys.Where(k => !found.Contains(k))) sb.AppendLine($"{group}: feature {missing} NOT FOUND");
        }

        static void Validate(BuildTargetGroup group, StringBuilder sb, bool applyAutomaticFixes)
        {
            var issues = new List<OpenXRFeature.ValidationRule>();
            OpenXRProjectValidation.GetCurrentValidationIssues(issues, group);
            sb.AppendLine($"{group}: validation issues before fixes: {issues.Count}");
            foreach (var i in issues) sb.AppendLine($"  [{(i.error ? "ERROR" : "warn")}] {i.message}{(i.fixItAutomatic && i.fixIt != null ? " (auto-fix available)" : "")}");
            if (!applyAutomaticFixes) return;
            foreach (var i in issues.Where(i => i.fixItAutomatic && i.fixIt != null)) { try { i.fixIt(); } catch (Exception e) { sb.AppendLine("  fix failed: " + i.message + " " + e.Message); } }
            OpenXRProjectValidation.GetCurrentValidationIssues(issues, group);
            sb.AppendLine($"{group}: validation issues after automatic fixes: {issues.Count}");
            foreach (var i in issues) sb.AppendLine($"  [{(i.error ? "ERROR" : "warn")}] {i.message}");
        }

        static void AppendState(BuildTargetGroup group, StringBuilder sb)
        {
            var gs = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(group);
            var loaders = gs?.Manager != null ? string.Join(",", gs.Manager.activeLoaders.Select(l => l.GetType().Name)) : "none";
            sb.AppendLine($"STATE {group}: loaders=[{loaders}] initOnStart={gs?.InitManagerOnStart}");
            var s = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (s != null) sb.AppendLine($"STATE {group}: enabled features = {string.Join(", ", s.GetFeatures().Where(f => f.enabled).Select(f => f.GetType().Name))}");
        }

        static void AppendPackages(StringBuilder sb)
        {
            var req = UnityEditor.PackageManager.Client.List(true, true);
            while (!req.IsCompleted) System.Threading.Thread.Sleep(50);
            if (req.Result == null) return;
            foreach (var p in req.Result.Where(p => p.name.Contains("xr") || p.name.Contains("htc") || p.name.Contains("inputsystem")))
                sb.AppendLine($"package {p.name} {p.version} ({p.source}) {(p.source == UnityEditor.PackageManager.PackageSource.Git ? p.git?.hash : "")}");
        }

        static void Run(Action a)
        {
            try { a(); EditorApplication.Exit(0); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }
    }
}
#endif
