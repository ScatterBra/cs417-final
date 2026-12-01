using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

public static class InteriorSnapshotBuild
{
    public static void Build()
    {
        if (!Application.isBatchMode || EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            throw new InvalidOperationException("Run Tools/BuildInteriorQuest.ps1 to build a separate Android project copy.");

        const BuildTargetGroup group = BuildTargetGroup.Android;
        var providers = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(
            "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
        if (providers == null) throw new InvalidOperationException("Project XR provider settings are missing.");
        if (providers.ManagerSettingsForBuildTarget(group) == null)
            providers.CreateDefaultManagerSettingsForBuildTarget(group);
        var general = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(group);
        general.InitManagerOnStart = true;
        if (!general.Manager.activeLoaders.OfType<OpenXRLoader>().Any() &&
            !XRPackageMetadataStore.AssignLoader(general.Manager, typeof(OpenXRLoader).FullName, group))
            throw new InvalidOperationException("Could not enable Android OpenXR loader.");
        var xr = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
        foreach (string name in new[] { "MetaQuestFeature", "OculusTouchControllerProfile", "MetaQuestTouchPlusControllerProfile" })
        {
            var feature = xr.GetFeatures().FirstOrDefault(f => f != null && f.GetType().Name == name);
            if (feature == null) throw new InvalidOperationException("Missing Android OpenXR feature " + name);
            feature.enabled = true;
            EditorUtility.SetDirty(feature);
        }

        EditorUtility.SetDirty(general);
        EditorUtility.SetDirty(general.Manager);
        AssetDatabase.SaveAssets();
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "edu.illinois.cs417.uikea.interiortest");
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)36;
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
        EditorUserBuildSettings.buildAppBundle = false;

        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
            target = BuildTarget.Android,
            locationPathName = "InteriorDecoration-test.apk",
            options = BuildOptions.None
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException("Quest APK build " + report.summary.result);
        Debug.Log("QUEST APK PASSED " + report.summary.totalSize + " bytes");
    }
}
