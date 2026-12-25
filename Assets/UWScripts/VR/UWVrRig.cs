using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnderworldRevisited;
using UWDataImport.UWData;

/// <summary>
/// Bootstraps and manages the VR XR rig inside the UW_VR scene.
///
/// Underworld Revisited uses 64 Unity units per dungeon tile and ~41 units for eye height
/// (UWWorldScale.EyeHeight). OpenXR reports tracking poses in real-world meters (1 unit = 1m).
/// Scaling the VR Camera Offset by UnitsPerMeter (default 25 => 1 tile = 2.56m, 1.64m eye = 41 units)
/// aligns stereo IPD, head movement, and controller positions with the dungeon without modifying
/// the engine-free world coordinate math.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer - 20)]
public sealed class UWVrRig : MonoBehaviour
{
    [Header("World Scale")]
    [Tooltip("Dungeon world units per real-world meter. 25 makes a 64-unit tile 2.56m wide and 41-unit eye height 1.64m.")]
    [SerializeField]
    private float mfUnitsPerMeter = 25f;

    [Tooltip("Automatically calibrate your current standing or seated HMD height to match Underworld's exact eye height (43.75 world units) once tracking starts. Turn off to use raw physical floor height.")]
    [SerializeField]
    private bool mbAutoMatchGameEyeHeight = true;

    [Tooltip("Fallback eye height in meters when HMD uses Device/Eye-level origin (y near 0) or no HMD is active.")]
    [SerializeField]
    private float mfSeatedEyeHeightMeters = 1.75f;

    [Tooltip("Additional vertical height adjustment in meters (for seated comfort).")]
    [SerializeField]
    private float mfExtraHeightOffsetMeters = 0f;

    [Tooltip("Near clip plane in real-world meters (multiplied by UnitsPerMeter on the camera).")]
    [SerializeField]
    private float mfNearClipMeters = 0.06f;

    [Header("VR Defaults")]
    [Tooltip("Switch to Remastered URP render mode on startup (recommended for stereo VR).")]
    [SerializeField]
    private bool mbForceRemasteredOnStart = true;

    [Tooltip("Use Modern control scheme in VR so the 3D view is full stereo instead of a 4:3 border.")]
    [SerializeField]
    private bool mbForceModernScheme = true;

    [Tooltip("Optional explicit reference to UW/VrUiQuad shader so standalone/Quest builds never strip it.")]
    [SerializeField]
    private Shader mOVrUiQuadShader;

    [Tooltip("Optional explicit reference to UW/VrHand shader so standalone/Quest builds never strip it.")]
    [SerializeField]
    private Shader mOVrHandShader;

    [Header("Rig References (auto-created if empty)")]
    [SerializeField]
    private Transform mOCameraOffset;

    [SerializeField]
    private Camera mOXrCamera;

    [SerializeField]
    private Transform mOLeftHand;

    [SerializeField]
    private Transform mORightHand;

    private UWPlayerMovement mOMovement;
    private UWVrHandVisual mOLeftHandVisual;
    private UWVrHandVisual mORightHandVisual;
    private float mfSwimOffsetUnits;
    private float mfRecenterHeightOffsetMeters;
    private float mfCalibratedHmdY;
    private Vector2 mOTrackingOffsetXZ;
    private Vector2 mOLastTrackedHmdLocalXZ;
    private bool mbHasLastTrackedHmdXZ;
    private bool mbPendingOriginRecenter;
    private readonly List<XRInputSubsystem> mOXrInputSubsystems = new List<XRInputSubsystem>();
    private bool mbAppliedStartupDefaults;
    private bool mbAutoHeightChecked;
    private bool mbUserRecentered;
    private bool mbWeStartedXr;
    private bool mbPreviousRunInBackground;
    private bool mbSavedRunInBackground;

    public float UnitsPerMeter => Mathf.Max(1f, mfUnitsPerMeter);
    public Transform CameraOffset => mOCameraOffset;
    public Camera XrCamera => mOXrCamera;
    public Transform LeftHand => mOLeftHand;
    public Transform RightHand => mORightHand;
    public UWVrHandVisual LeftHandVisual => mOLeftHandVisual;
    public UWVrHandVisual RightHandVisual => mORightHandVisual;
    public Shader VrUiQuadShader => mOVrUiQuadShader;
    public Shader VrHandShader => mOVrHandShader;

    private void Awake()
    {
        UWVrMode.CurrentRig = this;
        mOMovement = GetComponent<UWPlayerMovement>();

        mbPreviousRunInBackground = Application.runInBackground;
        mbSavedRunInBackground = true;
        Application.runInBackground = true;

        fStartXrIfNeeded();
        fSetupHierarchy();
        fEnsureSubsystems();
        UWQuestDataManager.EnsureFoldersCreated();
        fApplyAndroidOptimizations();
        fApplyCameraSettings();
        fUpdateCameraOffsetTransform();
    }

    private void OnEnable()
    {
        UWVrMode.CurrentRig = this;
        mOMovement = GetComponent<UWPlayerMovement>();
        Application.onBeforeRender += fApplyXrNodeFallback;
        fHookXrInputSubsystems();
    }

    private void OnDisable()
    {
        Application.onBeforeRender -= fApplyXrNodeFallback;
        fUnhookXrInputSubsystems();

        if (UWVrMode.CurrentRig == this)
            UWVrMode.CurrentRig = null;
    }

    private void OnDestroy()
    {
        fUnhookXrInputSubsystems();
        fStopXrIfOwned();

        if (mbSavedRunInBackground)
        {
            Application.runInBackground = mbPreviousRunInBackground;
            mbSavedRunInBackground = false;
        }

        if (UWVrMode.CurrentRig == this)
            UWVrMode.CurrentRig = null;
    }

    private void OnApplicationQuit()
    {
        fStopXrIfOwned();
    }

    private void fStartXrIfNeeded()
    {
        XRGeneralSettings lOSettings = XRGeneralSettings.Instance;
        XRManagerSettings lOManager = lOSettings != null ? lOSettings.Manager : null;

        if (lOManager == null)
        {
            Debug.LogWarning("[UWVrRig] XRGeneralSettings.Instance.Manager is null; cannot start OpenXR automatically.");
            return;
        }

        if (lOManager.activeLoader != null)
            return;

        lOManager.InitializeLoaderSync();

        if (lOManager.activeLoader != null)
        {
            lOManager.StartSubsystems();
            mbWeStartedXr = true;
        }
        else
        {
            Debug.LogWarning("[UWVrRig] OpenXR loader failed to initialize. Ensure your PCVR OpenXR runtime (Quest Link / Virtual Desktop / SteamVR) is running.");
        }
    }

    private void fStopXrIfOwned()
    {
        if (!mbWeStartedXr)
            return;

        mbWeStartedXr = false;

        XRGeneralSettings lOSettings = XRGeneralSettings.Instance;
        XRManagerSettings lOManager = lOSettings != null ? lOSettings.Manager : null;

        if (lOManager != null && lOManager.activeLoader != null)
        {
            lOManager.StopSubsystems();
            lOManager.DeinitializeLoader();
        }
    }

    private void Start()
    {
        fDisableSpectatorCamera();
        fApplyStartupDefaults();

        if (XRSettings.isDeviceActive)
            Debug.Log("[UWVrRig] OpenXR active: " + XRSettings.loadedDeviceName + " (eye tex " + XRSettings.eyeTextureWidth + "x" + XRSettings.eyeTextureHeight + ").");
        else
            Debug.LogWarning("[UWVrRig] No active XR display device detected. Ensure OpenXR is checked under Edit > Project Settings > XR Plug-in Management and your PCVR runtime (Meta Quest Link / SteamVR / Virtual Desktop) is set as the active OpenXR runtime.");
    }

    private void LateUpdate()
    {
        if (!mbAppliedStartupDefaults)
            fApplyStartupDefaults();

        if (mOXrInputSubsystems.Count == 0 && XRSettings.isDeviceActive)
            fHookXrInputSubsystems();

        fAutoDetectEyeLevelOrigin();
        fUpdateCameraOffsetTransform();
        fApplyXrNodeFallback();
        fApplyCameraSettings();
    }

    /// <summary>Called by UWPlayerTerrain in VR to lower the camera smoothly when swimming without rolling the HMD.</summary>
    public void SetSwimOffset(float pfWorldUnits)
    {
        mfSwimOffsetUnits = pfWorldUnits;
    }

    /// <summary>
    /// Rotates the VR player rig around the HMD's current world XZ position rather than around the
    /// Guardian/tracking-space origin, so artificial turning (snap or smooth) never shifts the player's
    /// location in the dungeon even when standing off-center in room-scale Quest play.
    /// </summary>
    public void RotateAroundHead(float pfDeltaDegrees, bool pbSnap = true)
    {
        if (Mathf.Abs(pfDeltaDegrees) < 0.0001f)
            return;

        fCompensateTrackingOffsetForYawDelta(pfDeltaDegrees);

        if (mOMovement == null)
            mOMovement = GetComponent<UWPlayerMovement>();

        if (mOMovement != null)
            mOMovement.TurnBy(pfDeltaDegrees);
        else
            transform.Rotate(0f, pfDeltaDegrees, 0f, Space.World);

        fUpdateCameraOffsetTransform();

        if (UWVrMode.UiRig != null)
            UWVrMode.UiRig.NotifyRigYawDelta(pfDeltaDegrees, pbSnap);
    }

    /// <summary>
    /// Compensates the horizontal camera offset after an external system (such as easy-turn compass arrows)
    /// rotates First Person Controller's yaw, keeping the HMD pivoted in place.
    /// </summary>
    public void CompensateYawDeltaAroundHead(float pfDeltaDegrees, bool pbSnap = true)
    {
        if (Mathf.Abs(pfDeltaDegrees) < 0.0001f)
            return;

        fCompensateTrackingOffsetForYawDelta(pfDeltaDegrees);
        fUpdateCameraOffsetTransform();

        if (UWVrMode.UiRig != null)
            UWVrMode.UiRig.NotifyRigYawDelta(pfDeltaDegrees, pbSnap);
    }

    /// <summary>
    /// Aligns the HMD's current horizontal room-scale position with First Person Controller's origin
    /// (used on spawn, level load, save load, teleport, recenter, and Quest system recenter).
    /// </summary>
    public void CenterHeadOnBody()
    {
        if (mOXrCamera == null || !XRSettings.isDeviceActive)
            return;

        Vector3 lOHmdLocalPos = mOXrCamera.transform.localPosition;
        Quaternion lOHmdLocalRot = mOXrCamera.transform.localRotation;
        bool lbHasRealPose = lOHmdLocalPos.sqrMagnitude > 0.0001f || Quaternion.Angle(lOHmdLocalRot, Quaternion.identity) > 0.5f;

        if (!lbHasRealPose)
            return;

        float lfScale = UnitsPerMeter;
        mOTrackingOffsetXZ = new Vector2(-lOHmdLocalPos.x * lfScale, -lOHmdLocalPos.z * lfScale);
        mOLastTrackedHmdLocalXZ = new Vector2(lOHmdLocalPos.x, lOHmdLocalPos.z);
        mbHasLastTrackedHmdXZ = true;
        mbPendingOriginRecenter = false;
        fUpdateCameraOffsetTransform();
    }

    private void fCompensateTrackingOffsetForYawDelta(float pfDeltaDegrees)
    {
        if (mOXrCamera == null || !XRSettings.isDeviceActive)
            return;

        float lfScale = UnitsPerMeter;
        Vector3 lOHmdLocalPos = mOXrCamera.transform.localPosition;
        float lfHmdX = lOHmdLocalPos.x * lfScale;
        float lfHmdZ = lOHmdLocalPos.z * lfScale;

        // Keep H_world_xz = P_rig_xz + R(Y) * (O_xz + H_rig_xz) invariant as Y -> Y + delta:
        // O'_xz = R(-delta) * (O_xz + H_rig_xz) - H_rig_xz.
        Vector3 lOHeadFromRig = new Vector3(mOTrackingOffsetXZ.x + lfHmdX, 0f, mOTrackingOffsetXZ.y + lfHmdZ);
        Vector3 lORotated = Quaternion.Euler(0f, -pfDeltaDegrees, 0f) * lOHeadFromRig;
        mOTrackingOffsetXZ = new Vector2(lORotated.x - lfHmdX, lORotated.z - lfHmdZ);
    }

    private void fHookXrInputSubsystems()
    {
        fUnhookXrInputSubsystems();
        SubsystemManager.GetSubsystems(mOXrInputSubsystems);

        for (int i = 0; i < mOXrInputSubsystems.Count; i++)
        {
            if (mOXrInputSubsystems[i] != null)
                mOXrInputSubsystems[i].trackingOriginUpdated += fOnTrackingOriginUpdated;
        }
    }

    private void fUnhookXrInputSubsystems()
    {
        for (int i = 0; i < mOXrInputSubsystems.Count; i++)
        {
            if (mOXrInputSubsystems[i] != null)
                mOXrInputSubsystems[i].trackingOriginUpdated -= fOnTrackingOriginUpdated;
        }

        mOXrInputSubsystems.Clear();
    }

    private void fOnTrackingOriginUpdated(XRInputSubsystem pOSubsystem)
    {
        mbPendingOriginRecenter = true;
    }

    /// <summary>Target eye height above the dungeon floor in real-world meters (UWWorldScale.EyeHeight + ViewOffsetUp = 43.75 units).</summary>
    private float TargetGameEyeHeightMeters => (UWWorldScale.EyeHeight + UWWorldScale.ViewOffsetUp) / UnitsPerMeter;

    /// <summary>Recenters eye height and horizontal head alignment to match Underworld's player body, and snaps the floating VR UI panel.</summary>
    public void Recenter()
    {
        if (mOXrCamera != null)
        {
            float lfHmdLocalY = mOXrCamera.transform.localPosition.y;
            mfRecenterHeightOffsetMeters = TargetGameEyeHeightMeters - lfHmdLocalY;
            mfCalibratedHmdY = lfHmdLocalY;
            mbAutoHeightChecked = true;
            mbUserRecentered = true;
            CenterHeadOnBody();
            Debug.Log("[UWVrRig] Recentered VR pose (HMD localY=" + lfHmdLocalY.ToString("F2") + "m, offset=" + mfRecenterHeightOffsetMeters.ToString("F2") + "m).");
        }

        if (UWVrMode.UiRig != null)
            UWVrMode.UiRig.SnapInFrontOfPlayer();
    }

    private void fSetupHierarchy()
    {
        if (mOXrCamera == null)
            mOXrCamera = GetComponentInChildren<Camera>(true);

        if (mOXrCamera == null)
            mOXrCamera = Camera.main;

        if (mOCameraOffset == null)
        {
            Transform lOExisting = transform.Find("VR Camera Offset");

            if (lOExisting != null)
            {
                mOCameraOffset = lOExisting;
            }
            else
            {
                GameObject lOOffsetGo = new GameObject("VR Camera Offset");
                mOCameraOffset = lOOffsetGo.transform;
                mOCameraOffset.SetParent(transform, false);
            }
        }

        mOCameraOffset.localRotation = Quaternion.identity;
        mOCameraOffset.localScale = Vector3.one * UnitsPerMeter;

        if (mOXrCamera != null)
        {
            if (mOXrCamera.transform.parent != mOCameraOffset)
                mOXrCamera.transform.SetParent(mOCameraOffset, false);

            mOXrCamera.transform.localPosition = Vector3.zero;
            mOXrCamera.transform.localRotation = Quaternion.identity;
            mOXrCamera.transform.localScale = Vector3.one;

            fAttachHmdPoseDriver(mOXrCamera.gameObject);
        }

        mOLeftHand = fEnsureHand(mOLeftHand, "Left Controller", "VR Left Hand", true);
        mORightHand = fEnsureHand(mORightHand, "Right Controller", "VR Right Hand", false);
    }

    private Transform fEnsureHand(Transform pOExisting, string psPrimaryName, string psLegacyName, bool pbLeft)
    {
        Transform lOHand = pOExisting;

        if (lOHand == null && mOCameraOffset != null)
            lOHand = mOCameraOffset.Find(psPrimaryName) ?? mOCameraOffset.Find(psLegacyName);

        if (lOHand == null)
        {
            GameObject lOGo = new GameObject(psPrimaryName);
            lOHand = lOGo.transform;
            lOHand.SetParent(mOCameraOffset, false);
            lOHand.localPosition = new Vector3(pbLeft ? -0.25f : 0.25f, 1.15f, 0.35f);
            lOHand.localRotation = Quaternion.identity;
            lOHand.localScale = Vector3.one;
        }
        else if (lOHand.parent != mOCameraOffset)
        {
            lOHand.SetParent(mOCameraOffset, false);
        }

        fAttachControllerPoseDriver(lOHand.gameObject, pbLeft);
        fEnsureHandVisual(lOHand, pbLeft);

        return lOHand;
    }

    private void fEnsureHandVisual(Transform pOHand, bool pbLeft)
    {
        // Remove the legacy placeholder cube visual if present in an older UW_VR.unity scene.
        Transform lOLegacyCube = pOHand.Find("ControllerVisual");

        if (lOLegacyCube != null)
            Destroy(lOLegacyCube.gameObject);

        UWVrHandVisual lOHandVisual = pOHand.GetComponent<UWVrHandVisual>();

        if (lOHandVisual == null)
            lOHandVisual = pOHand.gameObject.AddComponent<UWVrHandVisual>();

        lOHandVisual.Configure(pbLeft, mOVrHandShader);

        UWVrWeaponVisual lOWeaponVisual = pOHand.GetComponent<UWVrWeaponVisual>();

        if (lOWeaponVisual == null)
            lOWeaponVisual = pOHand.gameObject.AddComponent<UWVrWeaponVisual>();

        lOWeaponVisual.Configure(pbLeft, lOHandVisual, mOVrHandShader);

        if (pbLeft)
            mOLeftHandVisual = lOHandVisual;
        else
            mORightHandVisual = lOHandVisual;
    }

    private static void fAttachHmdPoseDriver(GameObject pOTarget)
    {
        TrackedPoseDriver lODriver = pOTarget.GetComponent<TrackedPoseDriver>();

        if (lODriver == null)
            lODriver = pOTarget.AddComponent<TrackedPoseDriver>();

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

    private static void fAttachControllerPoseDriver(GameObject pOTarget, bool pbLeft)
    {
        TrackedPoseDriver lODriver = pOTarget.GetComponent<TrackedPoseDriver>();

        if (lODriver == null)
            lODriver = pOTarget.AddComponent<TrackedPoseDriver>();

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
    }

    /// <summary>
    /// Fallback pose sync via UnityEngine.XR.InputDevices in case an OpenXR profile does not
    /// immediately expose pointerPosition/devicePosition through Input System bindings.
    /// </summary>
    private void fApplyXrNodeFallback()
    {
        if (!XRSettings.isDeviceActive)
            return;

        fSyncHandFromXrNode(mOLeftHand, XRNode.LeftHand);
        fSyncHandFromXrNode(mORightHand, XRNode.RightHand);
    }

    private static void fSyncHandFromXrNode(Transform pOHand, XRNode peNode)
    {
        if (pOHand == null)
            return;

        TrackedPoseDriver lODriver = pOHand.GetComponent<TrackedPoseDriver>();

        if (lODriver != null && lODriver.positionInput.action != null && lODriver.positionInput.action.controls.Count > 0)
            return;

        UnityEngine.XR.InputDevice lODevice = InputDevices.GetDeviceAtXRNode(peNode);

        if (!lODevice.isValid)
            return;

        if (lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.devicePosition, out Vector3 lOPos))
            pOHand.localPosition = lOPos;

        if (lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.deviceRotation, out Quaternion lORot))
            pOHand.localRotation = lORot;
    }

    private void fEnsureSubsystems()
    {
        UWVrUiRig lOUiRig = GetComponent<UWVrUiRig>();

        if (lOUiRig == null)
            lOUiRig = gameObject.AddComponent<UWVrUiRig>();

        UWVrMode.UiRig = lOUiRig;

        UWVrInput lOInput = GetComponent<UWVrInput>();

        if (lOInput == null)
            lOInput = gameObject.AddComponent<UWVrInput>();

        UWVrMode.Input = lOInput;

        if (GetComponent<UWVrCombatReticle>() == null)
            gameObject.AddComponent<UWVrCombatReticle>();

        if (GetComponent<UWVrWorldTooltip>() == null)
            gameObject.AddComponent<UWVrWorldTooltip>();

        if (GetComponent<UWVrInProgressUi>() == null)
            gameObject.AddComponent<UWVrInProgressUi>();

        if (GetComponent<UWVrOverheadCompass>() == null)
            gameObject.AddComponent<UWVrOverheadCompass>();

        if (GetComponent<UWVrWristVitals>() == null)
            gameObject.AddComponent<UWVrWristVitals>();

        UWVrMessageScroll lOScroll = GetComponent<UWVrMessageScroll>();

        if (lOScroll == null)
            lOScroll = gameObject.AddComponent<UWVrMessageScroll>();

        UWVrMode.MessageScroll = lOScroll;

        UWVrRuneTablet lORuneTablet = GetComponent<UWVrRuneTablet>();

        if (lORuneTablet == null)
            lORuneTablet = gameObject.AddComponent<UWVrRuneTablet>();

        UWVrMode.RuneTablet = lORuneTablet;

        UWVrInventoryBoard lOInventoryBoard = GetComponent<UWVrInventoryBoard>();

        if (lOInventoryBoard == null)
            lOInventoryBoard = gameObject.AddComponent<UWVrInventoryBoard>();

        UWVrMode.InventoryBoard = lOInventoryBoard;

        UWVrQuickWheel lOQuickWheel = GetComponent<UWVrQuickWheel>();

        if (lOQuickWheel == null)
            lOQuickWheel = gameObject.AddComponent<UWVrQuickWheel>();

        UWVrMode.QuickWheel = lOQuickWheel;

        UWVrQuestSetupScreen lOQuestSetup = GetComponent<UWVrQuestSetupScreen>();

        if (lOQuestSetup == null)
            lOQuestSetup = gameObject.AddComponent<UWVrQuestSetupScreen>();

        UWVrMode.QuestSetupScreen = lOQuestSetup;

        if (GetComponent<UWVrComfortVignette>() == null)
            gameObject.AddComponent<UWVrComfortVignette>();
    }

    private void fApplyAndroidOptimizations()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        // Disable heavy desktop fullscreen SSAO on Quest 3 mobile GPU to maintain 72/90 Hz stereo framing.
        if (mOXrCamera != null)
        {
            UniversalAdditionalCameraData lOUrp = mOXrCamera.GetComponent<UniversalAdditionalCameraData>();

            if (lOUrp != null)
                lOUrp.renderPostProcessing = false;
        }
#endif
    }

    private void fApplyCameraSettings()
    {
        if (mOXrCamera == null)
            return;

        mOXrCamera.nearClipPlane = Mathf.Max(0.5f, mfNearClipMeters * UnitsPerMeter);
        mOXrCamera.farClipPlane = Mathf.Max(mOXrCamera.farClipPlane, 5000f);
        mOXrCamera.cullingMask &= ~(1 << UWVrUiRig.UiLayer);

        UniversalAdditionalCameraData lOUrp = mOXrCamera.GetComponent<UniversalAdditionalCameraData>();

        if (lOUrp != null)
            lOUrp.allowXRRendering = true;
    }

    private void fAutoDetectEyeLevelOrigin()
    {
        if (mOXrCamera == null)
            return;

        bool lbXrRunning = XRSettings.isDeviceActive;

        // When no headset is active (e.g. Editor flat preview), place camera at Underworld's exact eye height.
        if (!lbXrRunning)
        {
            mfRecenterHeightOffsetMeters = TargetGameEyeHeightMeters;
            mOTrackingOffsetXZ = Vector2.zero;
            mbAutoHeightChecked = false;
            mbUserRecentered = false;
            mbHasLastTrackedHmdXZ = false;
            mbPendingOriginRecenter = false;
            return;
        }

        Vector3 lOHmdLocalPos = mOXrCamera.transform.localPosition;
        Quaternion lOHmdLocalRot = mOXrCamera.transform.localRotation;
        bool lbHasRealPose = lOHmdLocalPos.sqrMagnitude > 0.0001f || Quaternion.Angle(lOHmdLocalRot, Quaternion.identity) > 0.5f;

        // Do NOT lock in height on Frame 0 before OpenXR delivers its first real HMD pose;
        // otherwise Floor-origin HMDs get +1.64m added on top of their real floor height (double tall!).
        if (!lbHasRealPose)
        {
            mfRecenterHeightOffsetMeters = TargetGameEyeHeightMeters;
            return;
        }

        float lfHmdY = lOHmdLocalPos.y;
        Vector2 lOHmdLocalXZ = new Vector2(lOHmdLocalPos.x, lOHmdLocalPos.z);

        // Detect Quest system recenter (holding the Meta button) or tracking-origin jump (>0.45m in one frame).
        bool lbOriginReset = mbPendingOriginRecenter
            || (mbHasLastTrackedHmdXZ && (lOHmdLocalXZ - mOLastTrackedHmdLocalXZ).sqrMagnitude > 0.2025f);

        // If OpenXR initially delivered a Device/0m pose and later switched to a Floor-level pose (>0.35m),
        // re-calibrate automatically so the player never ends up double height.
        bool lbOriginShiftedToFloor = mbAutoHeightChecked && !mbUserRecentered && mfCalibratedHmdY < 0.35f && lfHmdY >= 0.35f;

        if (!mbAutoHeightChecked || lbOriginShiftedToFloor || lbOriginReset)
        {
            if (!mbAutoHeightChecked || lbOriginShiftedToFloor || (lbOriginReset && mbAutoMatchGameEyeHeight))
            {
                if (mbAutoMatchGameEyeHeight)
                {
                    // Calibrate current standing or seated eye level directly to Underworld's eye height (43.75 units).
                    mfRecenterHeightOffsetMeters = TargetGameEyeHeightMeters - lfHmdY;
                }
                else
                {
                    // Raw physical height: only add seated height when tracking origin is Device-level (y near 0).
                    mfRecenterHeightOffsetMeters = lfHmdY < 0.35f ? (mfSeatedEyeHeightMeters - lfHmdY) : 0f;
                }

                mfCalibratedHmdY = lfHmdY;
                mbAutoHeightChecked = true;
            }

            float lfScale = UnitsPerMeter;
            mOTrackingOffsetXZ = new Vector2(-lOHmdLocalXZ.x * lfScale, -lOHmdLocalXZ.y * lfScale);
            mbPendingOriginRecenter = false;
            Debug.Log("[UWVrRig] Calibrated VR pose (HMD localY=" + lfHmdY.ToString("F2") + "m, offsetY=" + mfRecenterHeightOffsetMeters.ToString("F2")
                + "m, offsetXZ=(" + mOTrackingOffsetXZ.x.ToString("F1") + "," + mOTrackingOffsetXZ.y.ToString("F1") + ")).");
        }

        mOLastTrackedHmdLocalXZ = lOHmdLocalXZ;
        mbHasLastTrackedHmdXZ = true;
    }

    private void fUpdateCameraOffsetTransform()
    {
        if (mOCameraOffset == null)
            return;

        float lfScale = UnitsPerMeter;
        mOCameraOffset.localRotation = Quaternion.identity;
        mOCameraOffset.localScale = Vector3.one * lfScale;

        // First Person Controller sits at Feet + UWPlayerMovement.FeetBelowOrigin.
        // Place VR Camera Offset at the player's feet + height adjustments + gentle swim sink,
        // preserving horizontal tracking-space compensation so turning pivots strictly around the HMD.
        float lfOffsetY = -UWPlayerMovement.FeetBelowOrigin
            + ((mfRecenterHeightOffsetMeters + mfExtraHeightOffsetMeters + UWVrSettings.HeightOffsetMeters) * lfScale)
            + mfSwimOffsetUnits;

        mOCameraOffset.localPosition = new Vector3(mOTrackingOffsetXZ.x, lfOffsetY, mOTrackingOffsetXZ.y);
    }

    private void fDisableSpectatorCamera()
    {
        GameObject lOSpectator = UWScene.SpectatorCamera;

        if (lOSpectator != null && lOSpectator.activeSelf)
            lOSpectator.SetActive(false);
    }

    private void fApplyStartupDefaults()
    {
        if (mbForceModernScheme && UWControlScheme.Shared != null && !UWControlScheme.IsModern)
            UWControlScheme.Shared.Apply(UWControlScheme.SchemeEnum.Modern);

        if (mbForceRemasteredOnStart && UWRenderPathHost.Current != null)
        {
            if (UWRenderPathHost.Mode != UWSettings.RenderModeEnum.Remastered)
                UWRenderPathHost.Switch(UWSettings.RenderModeEnum.Remastered);

            mbAppliedStartupDefaults = true;
        }
        else if (!mbForceRemasteredOnStart)
        {
            mbAppliedStartupDefaults = true;
        }
    }
}
