using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.SceneManagement;

/// <summary>
/// Editor utilities for Underworld Revisited VR:
/// - Opens or rebuilds Assets/UW_VR.unity from Assets/UW.unity
/// - Configures XR Plug-in Management + OpenXR for both PCVR (Standalone) and Meta Quest (Android)
///   with Single Pass Instanced stereo and standard controller interaction profiles.
///
/// Uses reflection for XR Management / OpenXR editor types so this script always compiles cleanly
/// even before Unity finishes importing the XR packages.
/// </summary>
public static class UWVrSetup
{
    private const string BaseScenePath = "Assets/UW.unity";
    private const string VrScenePath = "Assets/UW_VR.unity";
    private const string VrUiQuadShaderPath = "Assets/UWShaders/UWVrUiQuad.shader";
    private const string VrHandShaderPath = "Assets/UWShaders/UWVrHand.shader";

    [MenuItem("Underworld Revisited/VR/Open UW_VR Scene")]
    public static void OpenVrScene()
    {
        if (!File.Exists(VrScenePath))
            RebuildVrScene();
        else if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            EditorSceneManager.OpenScene(VrScenePath);
    }

    [MenuItem("Underworld Revisited/VR/Rebuild UW_VR Scene")]
    public static void RebuildVrScene()
    {
        if (!File.Exists(BaseScenePath))
        {
            Debug.LogError("[UWVrSetup] Base scene not found at " + BaseScenePath);
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        if (!AssetDatabase.CopyAsset(BaseScenePath, VrScenePath))
        {
            File.Copy(BaseScenePath, VrScenePath, true);
            AssetDatabase.ImportAsset(VrScenePath, ImportAssetOptions.ForceUpdate);
        }

        Scene lOScene = EditorSceneManager.OpenScene(VrScenePath, OpenSceneMode.Single);
        GameObject lOPlayer = GameObject.Find(UWScene.PlayerObjectName);

        if (lOPlayer == null)
        {
            Debug.LogError("[UWVrSetup] Could not find '" + UWScene.PlayerObjectName + "' in " + VrScenePath);
            return;
        }

        UWVrRig lORig = lOPlayer.GetComponent<UWVrRig>();

        if (lORig == null)
            lORig = lOPlayer.AddComponent<UWVrRig>();

        if (lOPlayer.GetComponent<UWVrUiRig>() == null)
            lOPlayer.AddComponent<UWVrUiRig>();

        if (lOPlayer.GetComponent<UWVrInput>() == null)
            lOPlayer.AddComponent<UWVrInput>();

        // Create visible XR rig hierarchy directly in the scene (VR Camera Offset, Left/Right Controllers)
        // so the controllers and TrackedPoseDrivers are immediately visible and editable in Unity Editor.
        Transform lOCameraOffset = lOPlayer.transform.Find("VR Camera Offset");

        if (lOCameraOffset == null)
        {
            GameObject lOOffsetGo = new GameObject("VR Camera Offset");
            lOCameraOffset = lOOffsetGo.transform;
            lOCameraOffset.SetParent(lOPlayer.transform, false);
        }

        lOCameraOffset.localPosition = new Vector3(0f, -UWPlayerMovement.FeetBelowOrigin, 0f);
        lOCameraOffset.localRotation = Quaternion.identity;
        lOCameraOffset.localScale = Vector3.one * 25f;

        Shader lOHandShader = AssetDatabase.LoadAssetAtPath<Shader>(VrHandShaderPath);
        Transform lOLeftController = fEnsureEditorController(lOCameraOffset, "Left Controller", new Vector3(-0.25f, 1.15f, 0.35f), true, lOHandShader);
        Transform lORightController = fEnsureEditorController(lOCameraOffset, "Right Controller", new Vector3(0.25f, 1.15f, 0.35f), false, lOHandShader);

        Camera lOMainCam = lOPlayer.GetComponentInChildren<Camera>(true);

        if (lOMainCam != null)
            fEnsureEditorHmdDriver(lOMainCam.gameObject);

        // Wire shader & rig references so standalone/Quest builds never strip UW/VrUiQuad
        // and UWVrRig uses the scene's visible controllers directly.
        Shader lOQuadShader = AssetDatabase.LoadAssetAtPath<Shader>(VrUiQuadShaderPath);
        SerializedObject lORigSo = new SerializedObject(lORig);

        if (lOQuadShader != null)
        {
            SerializedProperty lOShaderProp = lORigSo.FindProperty("mOVrUiQuadShader");
            if (lOShaderProp != null)
                lOShaderProp.objectReferenceValue = lOQuadShader;
        }

        if (lOHandShader != null)
        {
            SerializedProperty lOHandShaderProp = lORigSo.FindProperty("mOVrHandShader");
            if (lOHandShaderProp != null)
                lOHandShaderProp.objectReferenceValue = lOHandShader;
        }

        SerializedProperty lOOffsetProp = lORigSo.FindProperty("mOCameraOffset");
        if (lOOffsetProp != null)
            lOOffsetProp.objectReferenceValue = lOCameraOffset;

        SerializedProperty lOCamProp = lORigSo.FindProperty("mOXrCamera");
        if (lOCamProp != null && lOMainCam != null)
            lOCamProp.objectReferenceValue = lOMainCam;

        SerializedProperty lOLeftProp = lORigSo.FindProperty("mOLeftHand");
        if (lOLeftProp != null)
            lOLeftProp.objectReferenceValue = lOLeftController;

        SerializedProperty lORightProp = lORigSo.FindProperty("mORightHand");
        if (lORightProp != null)
            lORightProp.objectReferenceValue = lORightController;

        lORigSo.ApplyModifiedPropertiesWithoutUndo();

        // Default to Modern control scheme in VR.
        UWControlScheme lOScheme = lOPlayer.GetComponent<UWControlScheme>();

        if (lOScheme != null)
        {
            SerializedObject lOSchemeSo = new SerializedObject(lOScheme);
            SerializedProperty lODefaultProp = lOSchemeSo.FindProperty("meDefaultScheme");

            if (lODefaultProp != null)
            {
                lODefaultProp.enumValueIndex = (int)UWControlScheme.SchemeEnum.Modern;
                lOSchemeSo.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        // Disable SpectatorCamera in VR scene so it does not compete with XR rendering.
        GameObject lOSpectator = GameObject.FindGameObjectWithTag(UWScene.SpectatorCameraTag);

        if (lOSpectator != null)
            lOSpectator.SetActive(false);

        EditorSceneManager.MarkSceneDirty(lOScene);
        EditorSceneManager.SaveScene(lOScene);
        AssetDatabase.SaveAssets();

        Debug.Log("[UWVrSetup] Rebuilt and saved " + VrScenePath + " successfully.");
    }

    [MenuItem("Underworld Revisited/VR/Configure OpenXR (PCVR + Quest)")]
    public static void ConfigureOpenXr()
    {
        bool lbStandalone = fConfigurePlatform(BuildTargetGroup.Standalone, "PCVR (Standalone)");
        bool lbAndroid = fConfigurePlatform(BuildTargetGroup.Android, "Meta Quest (Android)");

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        if (!lbStandalone && !lbAndroid)
        {
            Debug.LogWarning("[UWVrSetup] XR Plug-in Management / OpenXR assemblies were not found yet. " +
                "Wait for Package Manager to finish importing com.unity.xr.management & com.unity.xr.openxr, then run this menu item again.");
            return;
        }

        Debug.Log("[UWVrSetup] OpenXR configuration complete. Verify settings under Edit > Project Settings > XR Plug-in Management > OpenXR.");
    }

    private static bool fConfigurePlatform(BuildTargetGroup peGroup, string psLabel)
    {
        Type lOPerTargetType = fFindType("UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget");
        Type lOAssignHelper = fFindType("UnityEditor.XR.Management.Metadata.XRPackageMetadataStore");
        Type lOOpenXrLoaderType = fFindType("UnityEngine.XR.OpenXR.OpenXRLoader");
        Type lOOpenXrSettingsType = fFindType("UnityEngine.XR.OpenXR.OpenXRSettings");
        Type lOFeatureHelpersType = fFindType("UnityEditor.XR.OpenXR.Features.FeatureHelpers");

        if (lOPerTargetType == null || lOOpenXrLoaderType == null || lOOpenXrSettingsType == null)
            return false;

        // Ensure XRGeneralSettingsPerBuildTarget asset exists.
        MethodInfo lOGetOrCreate = lOPerTargetType.GetMethod("GetOrCreate", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        object lOPerTarget = lOGetOrCreate != null ? lOGetOrCreate.Invoke(null, null) : null;

        if (lOPerTarget == null)
        {
            EditorBuildSettings.TryGetConfigObject("com.unity.xr.management.loader_settings", out UnityEngine.Object lOObj);
            lOPerTarget = lOObj;
        }

        if (lOPerTarget != null)
        {
            MethodInfo lOCreateDefault = lOPerTargetType.GetMethod("CreateDefaultManagerSettingsForBuildTarget",
                BindingFlags.Public | BindingFlags.Instance);

            if (lOCreateDefault != null)
                lOCreateDefault.Invoke(lOPerTarget, new object[] { peGroup });

            MethodInfo lOManagerForTarget = lOPerTargetType.GetMethod("ManagerSettingsForBuildTarget",
                BindingFlags.Public | BindingFlags.Instance);
            object lOManager = lOManagerForTarget != null ? lOManagerForTarget.Invoke(lOPerTarget, new object[] { peGroup }) : null;

            // Keep Initialize XR on Startup OFF for Standalone so flat-screen UW.unity never starts OpenXR;
            // UWVrRig starts/stops OpenXR on demand in UW_VR.unity. Keep ON for Android (Quest).
            MethodInfo lOSettingsForTarget = lOPerTargetType.GetMethod("SettingsForBuildTarget",
                BindingFlags.Public | BindingFlags.Instance);
            object lOGeneral = lOSettingsForTarget != null ? lOSettingsForTarget.Invoke(lOPerTarget, new object[] { peGroup }) : null;

            if (lOGeneral != null)
            {
                PropertyInfo lOInitProp = lOGeneral.GetType().GetProperty("InitManagerOnStart", BindingFlags.Public | BindingFlags.Instance);

                if (lOInitProp != null && lOInitProp.CanWrite)
                {
                    lOInitProp.SetValue(lOGeneral, peGroup == BuildTargetGroup.Android);
                    EditorUtility.SetDirty((UnityEngine.Object)lOGeneral);
                }
            }

            if (lOManager != null && lOAssignHelper != null)
            {
                MethodInfo lOAssignLoader = lOAssignHelper.GetMethod("AssignLoader",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { lOManager.GetType(), typeof(string), typeof(BuildTargetGroup) },
                    null);

                if (lOAssignLoader != null)
                    lOAssignLoader.Invoke(null, new object[] { lOManager, lOOpenXrLoaderType.FullName, peGroup });
            }
        }

        // Configure OpenXRSettings: Single Pass Instanced stereo + common interaction profiles.
        MethodInfo lOGetSettings = lOOpenXrSettingsType.GetMethod("GetSettingsForBuildTargetGroup",
            BindingFlags.Public | BindingFlags.Static);
        object lOOpenXrSettings = lOGetSettings != null ? lOGetSettings.Invoke(null, new object[] { peGroup }) : null;

        if (lOOpenXrSettings != null)
        {
            PropertyInfo lORenderModeProp = lOOpenXrSettingsType.GetProperty("renderMode", BindingFlags.Public | BindingFlags.Instance);

            if (lORenderModeProp != null && lORenderModeProp.PropertyType.IsEnum)
            {
                // SinglePassInstanced = 1 in OpenXRSettings.RenderMode
                object lOSinglePass = Enum.Parse(lORenderModeProp.PropertyType, "SinglePassInstanced");
                lORenderModeProp.SetValue(lOOpenXrSettings, lOSinglePass);
            }

            EditorUtility.SetDirty((UnityEngine.Object)lOOpenXrSettings);
        }

        // Enable standard PCVR + Meta Quest interaction profiles & Meta Quest feature group when available.
        if (lOFeatureHelpersType != null)
        {
            MethodInfo lORefresh = lOFeatureHelpersType.GetMethod("RefreshFeatures", BindingFlags.Public | BindingFlags.Static);

            if (lORefresh != null)
                lORefresh.Invoke(null, new object[] { peGroup });

            string[] lsFeatureIds =
            {
                "com.unity.openxr.feature.input.oculustouch",
                "com.unity.openxr.feature.input.metaquestpro",
                "com.unity.openxr.feature.input.metaquestplus",
                "com.unity.openxr.feature.input.valveindex",
                "com.unity.openxr.feature.input.htcvive",
                "com.unity.openxr.feature.input.khrsimpleprofile",
                "com.unity.openxr.feature.metaquest"
            };

            MethodInfo lOGetFeature = lOFeatureHelpersType.GetMethod("GetFeatureWithIdForBuildTarget",
                BindingFlags.Public | BindingFlags.Static);

            if (lOGetFeature != null)
            {
                for (int i = 0; i < lsFeatureIds.Length; i++)
                {
                    object lOFeature = lOGetFeature.Invoke(null, new object[] { peGroup, lsFeatureIds[i] });

                    if (lOFeature is UnityEngine.Object lOFeatureObj)
                    {
                        PropertyInfo lOEnabledProp = lOFeature.GetType().GetProperty("enabled", BindingFlags.Public | BindingFlags.Instance);

                        if (lOEnabledProp != null && lOEnabledProp.CanWrite)
                        {
                            lOEnabledProp.SetValue(lOFeature, true);
                            EditorUtility.SetDirty(lOFeatureObj);
                        }
                    }
                }
            }
        }

        Debug.Log("[UWVrSetup] Configured OpenXR for " + psLabel + ".");
        return true;
    }

    private static Transform fEnsureEditorController(Transform pOParent, string psName, Vector3 pOLocalPos, bool pbLeft, Shader pOHandShader)
    {
        Transform lOHand = pOParent.Find(psName);

        if (lOHand == null)
        {
            GameObject lOGo = new GameObject(psName);
            lOHand = lOGo.transform;
            lOHand.SetParent(pOParent, false);
        }

        lOHand.localPosition = pOLocalPos;
        lOHand.localRotation = Quaternion.identity;
        lOHand.localScale = Vector3.one;

        TrackedPoseDriver lODriver = lOHand.GetComponent<TrackedPoseDriver>();

        if (lODriver == null)
            lODriver = lOHand.gameObject.AddComponent<TrackedPoseDriver>();

        lODriver.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
        lODriver.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;

        string lsUsage = pbLeft ? "{LeftHand}" : "{RightHand}";

        InputAction lOPos = new InputAction(pbLeft ? "VR Left Position" : "VR Right Position", InputActionType.Value, expectedControlType: "Vector3");
        lOPos.AddBinding("<XRController>" + lsUsage + "/pointerPosition");
        lOPos.AddBinding("<XRController>" + lsUsage + "/devicePosition");

        InputAction lORot = new InputAction(pbLeft ? "VR Left Rotation" : "VR Right Rotation", InputActionType.Value, expectedControlType: "Quaternion");
        lORot.AddBinding("<XRController>" + lsUsage + "/pointerRotation");
        lORot.AddBinding("<XRController>" + lsUsage + "/deviceRotation");

        InputAction lOState = new InputAction(pbLeft ? "VR Left Tracking State" : "VR Right Tracking State", InputActionType.Value, expectedControlType: "Integer");
        lOState.AddBinding("<XRController>" + lsUsage + "/trackingState");

        lODriver.positionInput = new InputActionProperty(lOPos);
        lODriver.rotationInput = new InputActionProperty(lORot);
        lODriver.trackingStateInput = new InputActionProperty(lOState);

        Transform lOLegacyCube = lOHand.Find("ControllerVisual");

        if (lOLegacyCube != null)
            UnityEngine.Object.DestroyImmediate(lOLegacyCube.gameObject);

        UWVrHandVisual lOHandVisual = lOHand.GetComponent<UWVrHandVisual>();

        if (lOHandVisual == null)
            lOHandVisual = lOHand.gameObject.AddComponent<UWVrHandVisual>();

        SerializedObject lOHandSo = new SerializedObject(lOHandVisual);
        SerializedProperty lOLeftProp = lOHandSo.FindProperty("mbIsLeftHand");
        if (lOLeftProp != null)
            lOLeftProp.boolValue = pbLeft;

        SerializedProperty lOShaderProp = lOHandSo.FindProperty("mOHandShaderOverride");
        if (lOShaderProp != null && pOHandShader != null)
            lOShaderProp.objectReferenceValue = pOHandShader;

        lOHandSo.ApplyModifiedPropertiesWithoutUndo();
        lOHandVisual.Configure(pbLeft, pOHandShader);

        return lOHand;
    }

    private static void fEnsureEditorHmdDriver(GameObject pOCameraGo)
    {
        TrackedPoseDriver lODriver = pOCameraGo.GetComponent<TrackedPoseDriver>();

        if (lODriver == null)
            lODriver = pOCameraGo.AddComponent<TrackedPoseDriver>();

        lODriver.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
        lODriver.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;

        InputAction lOPos = new InputAction("VR HMD Position", InputActionType.Value, expectedControlType: "Vector3");
        lOPos.AddBinding("<XRHMD>/centerEyePosition");
        lOPos.AddBinding("<XRHMD>/devicePosition");

        InputAction lORot = new InputAction("VR HMD Rotation", InputActionType.Value, expectedControlType: "Quaternion");
        lORot.AddBinding("<XRHMD>/centerEyeRotation");
        lORot.AddBinding("<XRHMD>/deviceRotation");

        InputAction lOState = new InputAction("VR HMD Tracking State", InputActionType.Value, expectedControlType: "Integer");
        lOState.AddBinding("<XRHMD>/trackingState");

        lODriver.positionInput = new InputActionProperty(lOPos);
        lODriver.rotationInput = new InputActionProperty(lORot);
        lODriver.trackingStateInput = new InputActionProperty(lOState);
    }

    private static Type fFindType(string psFullName)
    {
        UnityEditor.Compilation.Assembly[] lOAssemblies = UnityEditor.Compilation.CompilationPipeline.GetAssemblies();

        for (int i = 0; i < lOAssemblies.Length; i++)
        {
            Type lOType = Type.GetType(psFullName + ", " + lOAssemblies[i].name, false);

            if (lOType != null)
                return lOType;
        }

        return Type.GetType(psFullName, false);
    }
}
