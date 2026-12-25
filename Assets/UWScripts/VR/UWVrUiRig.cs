using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Renders all of Underworld Revisited's uGUI canvases (main menu, character creation,
/// modern/classic HUD, inventory bags, conversations, automap, help window, setup bar)
/// through a dedicated offscreen orthographic UI camera onto a floating World Space Quad
/// in front of the VR player.
///
/// Because the orthographic UI camera spans (0..Screen.width, 0..Screen.height) in world XY,
/// all existing RectTransformUtility.RectangleContainsScreenPoint / ScreenPointToLocalPointInRectangle
/// calls with camera == null continue to work pixel-accurately with zero per-screen rewrites.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer - 15)]
public sealed class UWVrUiRig : MonoBehaviour
{
    /// <summary>Unity built-in UI layer (layer 5).</summary>
    public const int UiLayer = 5;

    /// <summary>
    /// Gameplay HUD display states cycled by the VR UI toggle button (Left X / F8).
    /// Modal screens (main menu, pause menu, conversations, cutscenes, automap, prompts)
    /// always show the original overlay temporarily and restore the selected mode when closed.
    /// </summary>
    public enum UiModeEnum
    {
        /// <summary>Original floating 2D screen-space UI overlay quad (fallback).</summary>
        OriginalOverlay = 0,

        /// <summary>New VR-native UI currently in development.</summary>
        InProgress = 1,

        /// <summary>No gameplay HUD overlay for an unobstructed dungeon view.</summary>
        Blank = 2
    }

    [Header("VR UI Mode")]
    [Tooltip("Initial gameplay HUD state on startup (cycled with Left X / F8).")]
    [SerializeField]
    private UiModeEnum meDefaultUiMode = UiModeEnum.InProgress;

    [Header("Floating Panel Layout (real-world meters)")]
    [Tooltip("Distance of the floating UI panel in front of the player's eyes (meters).")]
    [SerializeField]
    private float mfPanelDistanceMeters = 1.65f;

    [Tooltip("Vertical height of the floating UI panel (meters). Width follows the screen aspect ratio.")]
    [SerializeField]
    private float mfPanelHeightMeters = 1.15f;

    [Tooltip("Vertical offset relative to eye level (meters). Slightly below center feels comfortable.")]
    [SerializeField]
    private float mfPanelVerticalOffsetMeters = -0.05f;

    [Tooltip("Yaw angle (degrees) before the panel gently lazy-follows the player's gaze.")]
    [SerializeField]
    private float mfLazyFollowAngleDegrees = 48f;

    [Tooltip("How fast the panel smoothly catches up when lazy-following.")]
    [SerializeField]
    private float mfFollowSmoothSpeed = 6f;

    private UWVrRig mORig;
    private Transform mOCanvasRoot;
    private Camera mOUiCamera;
    private RenderTexture mOUiTexture;
    private GameObject mOPanelQuad;
    private Material mOPanelMaterial;

    private readonly List<Canvas> mOAttachedCanvases = new List<Canvas>();
    private float mfTargetYaw;
    private bool mbYawInitialized;
    private float mfCurrentDistMeters;
    private bool mbDistInitialized;
    private UiModeEnum meUiMode = UiModeEnum.InProgress;
    private bool mbTempOverlayForBags;
    private bool mbWasModal;
    private int miLastWidth;
    private int miLastHeight;
    private float mfNextLayerSweepTime;

    public UiModeEnum UiMode => meUiMode;

    public bool IsPanelVisible => mOPanelQuad != null && mOPanelQuad.activeSelf;

    /// <summary>True when the in-progress VR UI state is active and not temporarily covered by a modal or bags overlay.</summary>
    public bool IsInProgressUiActive => meUiMode == UiModeEnum.InProgress && !mbTempOverlayForBags && !fMustShowPanel();

    /// <summary>Fired whenever the gameplay VR UI mode changes via ToggleOrSummonPanel or SetUiMode.</summary>
    public event Action<UiModeEnum> OnUiModeChanged;

    /// <summary>Offscreen orthographic UI camera used by ScreenSpaceCamera canvases in VR.</summary>
    public Camera UiCamera => mOUiCamera;

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        meUiMode = UWVrSettings.UiMode;
        UWVrMode.UiRig = this;

        fCreateOffscreenUiCamera();
        fCreateWorldSpacePanel();
        fAttachExistingCanvases();
    }

    private void OnEnable()
    {
        UWVrMode.UiRig = this;
    }

    private void OnDisable()
    {
        if (UWVrMode.UiRig == this)
            UWVrMode.UiRig = null;
    }

    private void OnDestroy()
    {
        if (mOUiTexture != null)
        {
            mOUiTexture.Release();
            Destroy(mOUiTexture);
            mOUiTexture = null;
        }

        if (mOPanelMaterial != null)
            Destroy(mOPanelMaterial);

        if (mOCanvasRoot != null)
            Destroy(mOCanvasRoot.gameObject);

        if (mOPanelQuad != null)
            Destroy(mOPanelQuad);

        if (UWVrMode.UiRig == this)
            UWVrMode.UiRig = null;
    }

    private void LateUpdate()
    {
        fEnsureRenderTextureMatchesScreen();
        fUpdatePanelVisibility();
        fUpdatePanelTransform();

        if (Time.unscaledTime >= mfNextLayerSweepTime)
        {
            mfNextLayerSweepTime = Time.unscaledTime + 0.25f;
            fSweepCanvasLayers();
        }
    }

    /// <summary>Redirects a ScreenSpaceOverlay canvas into the VR offscreen orthographic UI camera.</summary>
    public void AttachCanvas(Canvas pOCanvas)
    {
        if (pOCanvas == null || mOUiCamera == null)
            return;

        // Nested overrideSorting canvases inherit their root canvas's camera; only redirect root canvases.
        if (pOCanvas.isRootCanvas)
        {
            // Keep canvases out of the 25x-scaled VR Camera Offset hierarchy.
            if (mOCanvasRoot != null && mORig != null && mORig.CameraOffset != null
                && pOCanvas.transform.IsChildOf(mORig.CameraOffset))
            {
                pOCanvas.transform.SetParent(mOCanvasRoot, false);
            }

            pOCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            pOCanvas.worldCamera = mOUiCamera;
            pOCanvas.planeDistance = 10f;
        }

        fSetLayerRecursively(pOCanvas.gameObject, UiLayer);

        if (pOCanvas.GetComponent<UWVrCanvasLayerSync>() == null)
            pOCanvas.gameObject.AddComponent<UWVrCanvasLayerSync>();

        if (!mOAttachedCanvases.Contains(pOCanvas))
            mOAttachedCanvases.Add(pOCanvas);
    }

    /// <summary>Snaps the floating UI panel directly in front of the player's current gaze without changing the selected UI mode.</summary>
    public void SnapInFrontOfPlayer()
    {
        Camera lOCam = (mORig != null && mORig.XrCamera != null) ? mORig.XrCamera : Camera.main;

        if (lOCam != null)
        {
            mfTargetYaw = lOCam.transform.eulerAngles.y;
            mbYawInitialized = true;
        }

        fUpdatePanelVisibility();
        fUpdatePanelTransform(pbImmediate: true);
    }

    /// <summary>
    /// Rotates the floating UI panel's target yaw alongside artificial VR rig turns (snap or smooth turn)
    /// so the HUD/panel stays comfortably oriented in front of the player instead of lagging behind.
    /// </summary>
    public void NotifyRigYawDelta(float pfDeltaDegrees, bool pbImmediate = true)
    {
        if (!mbYawInitialized || Mathf.Abs(pfDeltaDegrees) < 0.0001f)
            return;

        mfTargetYaw = Mathf.Repeat(mfTargetYaw + pfDeltaDegrees, 360f);

        if (mOPanelQuad != null && (pbImmediate || mOPanelQuad.activeSelf))
        {
            float lfNextYaw = Mathf.Repeat(mOPanelQuad.transform.eulerAngles.y + pfDeltaDegrees, 360f);
            mOPanelQuad.transform.rotation = Quaternion.Euler(0f, lfNextYaw, 0f);
        }
    }

    /// <summary>
    /// Temporarily shows the original overlay panel while modern bags are open from Blank or InProgress mode,
    /// restoring the player's chosen mode automatically once bags close.
    /// </summary>
    public void SummonTemporaryOverlayForBags()
    {
        if (meUiMode != UiModeEnum.OriginalOverlay)
            mbTempOverlayForBags = true;

        SnapInFrontOfPlayer();
    }

    /// <summary>Sets the active gameplay VR UI mode and optionally notifies listeners / feedback.</summary>
    public void SetUiMode(UiModeEnum peMode, bool pbNotify = true)
    {
        mbTempOverlayForBags = false;
        meUiMode = peMode;
        UWVrSettings.UiMode = peMode;

        if (meUiMode == UiModeEnum.OriginalOverlay)
            SnapInFrontOfPlayer();
        else
            fUpdatePanelVisibility();

        if (pbNotify)
        {
            UWVrMode.SendHaptic(true, 0.14f, 0.035f);
            OnUiModeChanged?.Invoke(meUiMode);
        }
    }

    /// <summary>Human-readable label for a VR UI mode.</summary>
    public static string GetUiModeLabel(UiModeEnum peMode)
    {
        switch (peMode)
        {
            case UiModeEnum.OriginalOverlay:
                return "Original Overlay";
            case UiModeEnum.InProgress:
                return "VR UI";
            case UiModeEnum.Blank:
                return "Blank";
            default:
                return peMode.ToString();
        }
    }

    /// <summary>
    /// During gameplay, cycles the VR UI mode: Original Overlay -> In Progress -> Blank -> Original Overlay.
    /// While a modal menu/conversation/cutscene is open, snaps the floating overlay panel in front of gaze.
    /// </summary>
    public void ToggleOrSummonPanel()
    {
        if (fMustShowPanel())
        {
            SnapInFrontOfPlayer();
            return;
        }

        UiModeEnum leNext = (UiModeEnum)(((int)meUiMode + 1) % 3);
        SetUiMode(leNext, pbNotify: true);
    }

    /// <summary>
    /// Analytically intersects a world-space VR laser ray against the floating UI panel quad
    /// and converts the hit UV into virtual screen coordinates (0..width, 0..height, y up).
    /// Analytic intersection works identically even when Time.timeScale == 0 (Main Menu / Pause)
    /// and Physics.autoSyncTransforms is false.
    /// </summary>
    public bool TryRaycastPanel(Ray pOWorldRay, float pfMaxDistance, out Vector2 pOScreenPos, out Vector3 pOHitPoint)
    {
        pOScreenPos = default;
        pOHitPoint = default;

        if (mOPanelQuad == null || !mOPanelQuad.activeInHierarchy)
            return false;

        Transform lOT = mOPanelQuad.transform;
        Vector3 lONormal = lOT.forward;

        if (Vector3.Dot(lONormal, pOWorldRay.direction) > 0f)
            lONormal = -lONormal;

        Plane lOPlane = new Plane(lONormal, lOT.position);

        if (!lOPlane.Raycast(pOWorldRay, out float lfEnter) || lfEnter < 0f || lfEnter > pfMaxDistance)
            return false;

        Vector3 lOHitWorld = pOWorldRay.GetPoint(lfEnter);
        Vector3 lOLocal = lOT.InverseTransformPoint(lOHitWorld);

        if (Mathf.Abs(lOLocal.x) > 0.5f || Mathf.Abs(lOLocal.y) > 0.5f)
            return false;

        int liWidth = miLastWidth > 0 ? miLastWidth : Mathf.Max(320, Screen.width);
        int liHeight = miLastHeight > 0 ? miLastHeight : Mathf.Max(200, Screen.height);

        float lfU = Mathf.Clamp01(lOLocal.x + 0.5f);
        float lfV = Mathf.Clamp01(lOLocal.y + 0.5f);

        pOScreenPos = new Vector2(lfU * liWidth, lfV * liHeight);
        pOHitPoint = lOHitWorld;

        return true;
    }

    private void fCreateOffscreenUiCamera()
    {
        GameObject lORoot = new GameObject("UW VR UI Root");
        mOCanvasRoot = lORoot.transform;
        mOCanvasRoot.position = Vector3.zero;
        mOCanvasRoot.rotation = Quaternion.identity;
        mOCanvasRoot.localScale = Vector3.one;

        GameObject lOCamGo = new GameObject("UW VR UI Camera");
        lOCamGo.transform.SetParent(mOCanvasRoot, false);
        lOCamGo.layer = UiLayer;

        mOUiCamera = lOCamGo.AddComponent<Camera>();
        mOUiCamera.orthographic = true;
        mOUiCamera.clearFlags = CameraClearFlags.SolidColor;
        mOUiCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
        mOUiCamera.cullingMask = 1 << UiLayer;
        mOUiCamera.nearClipPlane = 0.1f;
        mOUiCamera.farClipPlane = 100f;
        mOUiCamera.depth = -10f;
        mOUiCamera.allowHDR = false;
        mOUiCamera.allowMSAA = false;
        mOUiCamera.stereoTargetEye = StereoTargetEyeMask.None;

        UniversalAdditionalCameraData lOUrp = lOCamGo.AddComponent<UniversalAdditionalCameraData>();
        lOUrp.allowXRRendering = false;
        lOUrp.renderPostProcessing = false;
        lOUrp.renderShadows = false;
        lOUrp.requiresDepthOption = CameraOverrideOption.Off;
        lOUrp.requiresColorOption = CameraOverrideOption.Off;

        fEnsureRenderTextureMatchesScreen();
    }

    private void fEnsureRenderTextureMatchesScreen()
    {
        int liWidth = Mathf.Max(320, Screen.width);
        int liHeight = Mathf.Max(200, Screen.height);

        if (mOUiTexture != null && miLastWidth == liWidth && miLastHeight == liHeight)
            return;

        miLastWidth = liWidth;
        miLastHeight = liHeight;

        if (mOUiTexture != null)
        {
            if (mOUiCamera != null)
                mOUiCamera.targetTexture = null;

            mOUiTexture.Release();
            Destroy(mOUiTexture);
        }

        mOUiTexture = new RenderTexture(liWidth, liHeight, 24, RenderTextureFormat.ARGB32);
        mOUiTexture.name = "UW_VR_UI_RT";
        mOUiTexture.filterMode = FilterMode.Bilinear;
        mOUiTexture.wrapMode = TextureWrapMode.Clamp;
        mOUiTexture.Create();

        if (mOUiCamera != null)
        {
            mOUiCamera.targetTexture = mOUiTexture;
            mOUiCamera.orthographicSize = liHeight * 0.5f;
            mOUiCamera.aspect = (float)liWidth / liHeight;
            // Place camera so canvas world rect spans (0..liWidth, 0..liHeight) at z = -49990.
            mOUiCamera.transform.position = new Vector3(liWidth * 0.5f, liHeight * 0.5f, -50000f);
            mOUiCamera.transform.rotation = Quaternion.identity;
        }

        if (mOPanelMaterial != null)
            mOPanelMaterial.mainTexture = mOUiTexture;
    }

    private void fCreateWorldSpacePanel()
    {
        mOPanelQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        mOPanelQuad.name = "UW VR UI Panel";
        mOPanelQuad.layer = 0; // Rendered by VR Main Camera, not the offscreen UI camera.

        Collider lOCol = mOPanelQuad.GetComponent<Collider>();

        if (lOCol != null)
            Destroy(lOCol);

        MeshRenderer lORenderer = mOPanelQuad.GetComponent<MeshRenderer>();
        lORenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lORenderer.receiveShadows = false;

        Shader lOShader = (mORig != null && mORig.VrUiQuadShader != null)
            ? mORig.VrUiQuadShader
            : Shader.Find("UW/VrUiQuad");

        if (lOShader == null)
            lOShader = Shader.Find("Unlit/Transparent");

        mOPanelMaterial = new Material(lOShader);
        mOPanelMaterial.mainTexture = mOUiTexture;
        // Standard LEqual depth test + Transparent queue (3030) + dynamic wall clearance so controller hands
        // and held weapons always render cleanly in front of menus/legacy UI, while the VR laser pointer
        // (queue 4010, sortingOrder 100) always renders cleanly on top of the panel.
        mOPanelMaterial.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
        mOPanelMaterial.renderQueue = 3030;
        lORenderer.sortingOrder = 5;
        lORenderer.rendererPriority = -10;
        lORenderer.sharedMaterial = mOPanelMaterial;
    }

    private void fAttachExistingCanvases()
    {
        Canvas[] lOAll = FindObjectsByType<Canvas>(FindObjectsInactive.Include);

        for (int i = 0; i < lOAll.Length; i++)
        {
            if (lOAll[i] != null && lOAll[i].renderMode == RenderMode.ScreenSpaceOverlay)
                AttachCanvas(lOAll[i]);
        }
    }

    private void fSweepCanvasLayers()
    {
        for (int i = mOAttachedCanvases.Count - 1; i >= 0; i--)
        {
            Canvas lOCanvas = mOAttachedCanvases[i];

            if (lOCanvas == null)
            {
                mOAttachedCanvases.RemoveAt(i);
                continue;
            }

            if (lOCanvas.isRootCanvas && lOCanvas.renderMode != RenderMode.ScreenSpaceCamera)
            {
                lOCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                lOCanvas.worldCamera = mOUiCamera;
                lOCanvas.planeDistance = 10f;
            }

            fSetLayerRecursively(lOCanvas.gameObject, UiLayer);
        }
    }

    private bool fMustShowPanel()
    {
        if (!UWGameRun.IsWorldRunning)
            return true;

        if (UWScene.IntroPlayer != null && UWScene.IntroPlayer.IsPlaying)
            return true;

        if (UWScreenUi.IsScreenMenuOpen || UWModernUi.IsMenuOpen || UWModernUi.IsMapOpen
            || UWModernQuestion.IsBlocking || UWSetupMenu.HasOpenPanel)
            return true;

        if (UWControlScheme.Shared != null && UWControlScheme.Shared.IsWorldInputBlocked)
            return true;

        if (UWScene.GameUi != null && UWScene.GameUi.Classic.IsOptionsOpen)
            return true;

        return false;
    }

    private void fUpdatePanelVisibility()
    {
        if (mOPanelQuad == null)
            return;

        if (mbTempOverlayForBags && (UWModernBags.Instance == null || !UWModernBags.Instance.IsOpen))
            mbTempOverlayForBags = false;

        bool lbMustShow = fMustShowPanel();

        // When entering a menu/conversation/cutscene, bring the panel smoothly in front of the player
        // without overwriting the player's preferred gameplay UI mode.
        if (lbMustShow && !mbWasModal)
        {
            if (Camera.main != null)
            {
                mfTargetYaw = Camera.main.transform.eulerAngles.y;
                mbYawInitialized = true;
            }
        }

        mbWasModal = lbMustShow;

        bool lbQuestSetupOpen = UWVrMode.QuestSetupScreen != null && UWVrMode.QuestSetupScreen.IsOpen;
        bool lbVisible = !lbQuestSetupOpen && (lbMustShow || mbTempOverlayForBags || meUiMode == UiModeEnum.OriginalOverlay);

        if (mOPanelQuad.activeSelf != lbVisible)
            mOPanelQuad.SetActive(lbVisible);
    }

    private void fUpdatePanelTransform(bool pbImmediate = false)
    {
        Camera lOCam = (mORig != null && mORig.XrCamera != null) ? mORig.XrCamera : Camera.main;

        if (mOPanelQuad == null || !mOPanelQuad.activeSelf || lOCam == null)
            return;

        Transform lOEye = lOCam.transform;
        float lfScale = mORig != null ? mORig.UnitsPerMeter : 25f;
        float lfEyeYaw = lOEye.eulerAngles.y;

        if (!mbYawInitialized)
        {
            mfTargetYaw = lfEyeYaw;
            mbYawInitialized = true;
            pbImmediate = true;
        }
        else if (Mathf.Abs(Mathf.DeltaAngle(mfTargetYaw, lfEyeYaw)) > mfLazyFollowAngleDegrees)
        {
            mfTargetYaw = lfEyeYaw;
        }

        float lfCurrentYaw = pbImmediate
            ? mfTargetYaw
            : Mathf.LerpAngle(mOPanelQuad.transform.eulerAngles.y, mfTargetYaw, 1f - Mathf.Exp(-mfFollowSmoothSpeed * Time.unscaledDeltaTime));

        Quaternion lOYawRot = Quaternion.Euler(0f, lfCurrentYaw, 0f);
        Vector3 lOForward = lOYawRot * Vector3.forward;

        // Pull the panel smoothly in front of close dungeon walls during gameplay so ZTest LEqual keeps
        // hands in front of the panel without letting dungeon walls clip menus or the legacy HUD.
        float lfTargetDistMeters = mfPanelDistanceMeters;

        if (UWGameRun.IsWorldRunning)
        {
            float lfProbeDist = (mfPanelDistanceMeters + 0.10f) * lfScale;
            float lfClosestUnits = lfProbeDist;

            fProbeWallClearance(lOEye.position, lOForward, lfProbeDist, ref lfClosestUnits);
            fProbeWallClearance(lOEye.position, Quaternion.Euler(0f, -18f, 0f) * lOForward, lfProbeDist, ref lfClosestUnits);
            fProbeWallClearance(lOEye.position, Quaternion.Euler(0f, 18f, 0f) * lOForward, lfProbeDist, ref lfClosestUnits);

            if (lfClosestUnits < lfProbeDist)
                lfTargetDistMeters = Mathf.Clamp((lfClosestUnits / lfScale) - 0.08f, 0.48f, mfPanelDistanceMeters);
        }

        if (!mbDistInitialized || pbImmediate)
        {
            mfCurrentDistMeters = lfTargetDistMeters;
            mbDistInitialized = true;
        }
        else
        {
            float lfDt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            float lfRate = lfTargetDistMeters < mfCurrentDistMeters ? 16f : 8f;
            mfCurrentDistMeters = Mathf.Lerp(mfCurrentDistMeters, lfTargetDistMeters, 1f - Mathf.Exp(-lfRate * lfDt));
        }

        float lfDistRatio = mfPanelDistanceMeters > 0.001f ? (mfCurrentDistMeters / mfPanelDistanceMeters) : 1f;

        Vector3 lOAnchorPos = lOEye.position
            + (lOForward * (mfCurrentDistMeters * lfScale))
            + (Vector3.up * (mfPanelVerticalOffsetMeters * lfScale * lfDistRatio));

        mOPanelQuad.transform.position = lOAnchorPos;
        mOPanelQuad.transform.rotation = lOYawRot;

        float lfAspect = (float)Mathf.Max(320, Screen.width) / Mathf.Max(200, Screen.height);
        float lfHeight = mfPanelHeightMeters * lfScale * lfDistRatio;
        float lfWidth = lfHeight * lfAspect;
        mOPanelQuad.transform.localScale = new Vector3(lfWidth, lfHeight, 1f);
    }

    private static void fProbeWallClearance(Vector3 pOOrigin, Vector3 pODir, float pfMaxDist, ref float pfClosestUnits)
    {
        UWWorldPicker.Measurement lOHit = UWWorldPicker.Measure(new Ray(pOOrigin, pODir), pfMaxDist);

        if (lOHit.HasFrontmost && lOHit.FrontmostHit.Distance < pfClosestUnits)
            pfClosestUnits = lOHit.FrontmostHit.Distance;
    }

    internal static void fSetLayerRecursively(GameObject pOGo, int piLayer)
    {
        if (pOGo == null)
            return;

        if (pOGo.layer != piLayer)
            pOGo.layer = piLayer;

        Transform lOTransform = pOGo.transform;
        int liCount = lOTransform.childCount;

        for (int i = 0; i < liCount; i++)
            fSetLayerRecursively(lOTransform.GetChild(i).gameObject, piLayer);
    }
}

/// <summary>
/// Keeps dynamically instantiated UI children on the offscreen VR UI layer (Layer 5).
/// </summary>
public sealed class UWVrCanvasLayerSync : MonoBehaviour
{
    private void OnTransformChildrenChanged()
    {
        UWVrUiRig.fSetLayerRecursively(gameObject, UWVrUiRig.UiLayer);
    }
}
