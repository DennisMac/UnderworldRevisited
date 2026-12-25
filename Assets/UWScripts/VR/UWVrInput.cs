using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

/// <summary>
/// Handles OpenXR controller input (PCVR + Meta Quest), comfort turning, head-oriented locomotion,
/// laser pointer raycasting against both the floating VR UI panel and the 3D dungeon world,
/// and convenient VR button bindings for combat, interact, jump, inventory, and pause menu.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 5)]
public sealed class UWVrInput : MonoBehaviour
{
    [Header("Comfort Turning")]
    [Tooltip("Use snap turning (recommended for VR comfort) instead of smooth turning.")]
    [SerializeField]
    private bool mbSnapTurn = true;

    [Tooltip("Degrees rotated per snap turn step.")]
    [SerializeField]
    private float mfSnapTurnDegrees = 45f;

    [Tooltip("Degrees per second when smooth turning is enabled.")]
    [SerializeField]
    private float mfSmoothTurnSpeed = 120f;

    [Tooltip("Thumbstick deadzone for movement and turning.")]
    [SerializeField]
    private float mfStickDeadzone = 0.2f;

    [Header("Locomotion")]
    [Tooltip("Walk relative to HMD look direction instead of body forward.")]
    [SerializeField]
    private bool mbHeadOrientedMovement = true;

    [Header("Laser Pointer")]
    [Tooltip("Maximum laser reach in real-world meters.")]
    [SerializeField]
    private float mfLaserLengthMeters = 10f;

    [Tooltip("Laser width in real-world meters.")]
    [SerializeField]
    private float mfLaserWidthMeters = 0.005f;

    [Tooltip("Opacity of the laser beam while freely exploring (not aiming at UI or an interactable object). Set to 0 for completely invisible.")]
    [Range(0f, 0.5f)]
    [SerializeField]
    private float mfExploreLaserAlpha = 0.06f;

    [Tooltip("Width multiplier for the laser beam while freely exploring (thin & subtle until hovering an interactable).")]
    [Range(0.2f, 1f)]
    [SerializeField]
    private float mfExploreLaserWidthScale = 0.45f;

    private UWVrRig mORig;

    // OpenXR standard Input System actions (work across PCVR OpenXR & Meta Quest OpenXR)
    private InputAction mOLeftStick;
    private InputAction mORightStick;
    private InputAction mORightTrigger;
    private InputAction mOLeftTrigger;
    private InputAction mORightGrip;
    private InputAction mOLeftGrip;
    private InputAction mORightPrimary;   // A: Jump
    private InputAction mORightSecondary; // B: Interact / Use / Talk
    private InputAction mOLeftPrimary;    // X: Cycle VR UI Mode (Original Overlay / In Progress / Blank)
    private InputAction mOLeftSecondary;  // Y: Toggle Inventory / Bags
    private InputAction mOLeftMenu;       // Menu: Toggle Pause / Escape
    private InputAction mOLeftStickClick; // L3: Recenter VR height & UI
    private InputAction mORightStickClick;
    private InputAction mORightTriggerValue;
    private InputAction mOLeftTriggerValue;
    private InputAction mORightGripValue;
    private InputAction mOLeftGripValue;
    private InputAction mORightThumbTouch;
    private InputAction mOLeftThumbTouch;

    private bool mbSnapLatched;
    private float mfSnapDirection;
    private float mfSnapRepeatAt;
    private bool mbRightHandActive = true;
    private bool mbPrevPrimaryClick;
    private bool mbPrevSecondaryClick;
    private bool mbPrevActiveTrigger;
    private bool mbPrevRightPrimary;
    private bool mbPrevRightSecondary;
    private bool mbPrevLeftTrigger;
    private bool mbPrevRightTrigger;
    private bool mbPrevLeftMenu;
    private bool mbInputEdgesPrimed;
    private bool mbMenuStickHeld;
    private float mfMenuRepeatAt;
    private float mfScrollAccum;

    private LineRenderer mOLaserLine;
    private Transform mOLaserDot;
    private Material mOLaserMaterial;
    private float mfSmoothedLaserEmphasis;

    private bool mbHasAimRay;
    private Ray mOAimRay;
    private bool mbHasUiPointerPos;
    private Vector2 mOUiPointerPos;
    private bool mbStepperOwnsPointer;
    private Vector2 mOLastLaserScreenPos;
    private bool mbHasLastLaserPos;
    private bool mbLaserOverUi;
    private bool mbLaserOverRuneTablet;
    private Vector2 mORuneTabletHitPos;
    private bool mbLaserOverInventoryBoard;
    private Vector2 mOInventoryBoardHitPos;
    private bool mbLaserOverQuickWheel;
    private Vector2 mOQuickWheelHitPos;
    private bool mbLaserOverQuestSetup;
    private Vector2 mOQuestSetupHitPos;
    private bool mbPrevQuestSetupConfirm;
    private bool mbPrevQuestSetupBack;
    private bool mbPrevOffBoardDropTrigger;
    private bool mbPrevOffBoardCloseB;
    private bool mbPrevWheelTrigger;
    private bool mbPrevWheelConfirmA;
    private bool mbPrevWheelCancelB;
    private bool mbPrevWheelR3;
    private bool mbWheelOpenedByR3;
    private bool mbWheelStickTiltedDuringR3;
    private float mfWheelR3PressedAt;
    private int miWheelClosedFrame = -10;
    private bool mbCombatAttackDown;
    private bool mbPrevWeaponTrigger;
    private bool mbPrevRightStickClick;
    private bool mbPrevWorldInteractTrigger;
    private bool mbPrevWorldLookB;
    private bool mbPrevRuneTabletTrigger;
    private bool mbPrevRuneTabletB;
    private bool mbPrevRightGripMagic;
    private bool mbIgnoreRightGripUntilUp;

    private bool mbHasWorldLaserHit;
    private UWEntityInfo mOWorldLaserFrontmost;
    private UWEntityInfo mOWorldLaserPickable;
    private Vector3 mOWorldLaserHitPoint;
    private Vector3 mOWorldLaserHitNormal;
    private float mfWorldLaserHitDistance;

    private const float WorldInteractHoldSeconds = 0.38f;
    private readonly UWDataImport.UWData.UWHoldTap mOWorldInteract = new UWDataImport.UWData.UWHoldTap(
        WorldInteractHoldSeconds, UWDataImport.UWData.UWHoldTap.UseKey);

    private const float MagicGripHoldSeconds = 0.28f;
    private readonly UWDataImport.UWData.UWHoldTap mORightGripMagic = new UWDataImport.UWData.UWHoldTap(
        MagicGripHoldSeconds, UWDataImport.UWData.UWHoldTap.UseKey);

    private const float LaserOverridePixels = 8f;
    private const float MenuInitialRepeatSeconds = 0.4f;
    private const float MenuRepeatSeconds = 0.16f;
    private const float SnapTurnEngageThreshold = 0.55f;
    private const float SnapTurnReleaseThreshold = 0.28f;
    private const float SnapTurnInitialRepeatSeconds = 0.34f;
    private const float SnapTurnRepeatSeconds = 0.26f;

    private float mfSmoothTurnIntensity;

    public Vector2 BodyLocalMove { get; private set; }
    public float ComfortMotionIntensity => fIsMenuOrModalOpen() ? 0f : Mathf.Clamp01(Mathf.Max(BodyLocalMove.magnitude, mfSmoothTurnIntensity));
    public bool JumpPressedThisFrame { get; private set; }
    public float HoverInput { get; private set; }
    public bool HasUiPointerPosition => mbHasUiPointerPos;
    public Vector2 UiPointerPosition => mOUiPointerPos;
    public bool IsLaserOverUi => mbLaserOverUi;
    public bool IsCombatModeActive { get; private set; }
    public bool IsWeaponHandLeft { get; private set; }
    public bool IsCombatAttackHeld => mbCombatAttackDown;
    public bool WasCombatAttackPressedThisFrame { get; private set; }
    public bool WasCombatAttackReleasedThisFrame { get; private set; }
    public bool IsActiveLaserHand(bool pbLeft) => pbLeft ? !mbRightHandActive : mbRightHandActive;
    public bool HasWorldLaserHit => mbHasWorldLaserHit;
    public UWEntityInfo WorldLaserFrontmost => mOWorldLaserFrontmost;
    public UWEntityInfo WorldLaserPickable => mOWorldLaserPickable;
    public Vector3 WorldLaserHitPoint => mOWorldLaserHitPoint;
    public Vector3 WorldLaserHitNormal => mOWorldLaserHitNormal;
    public float WorldLaserHitDistance => mfWorldLaserHitDistance;
    public bool IsLaserVisibleInWorld => mbHasAimRay && XRSettings.isDeviceActive && !mbLaserOverUi
        && !fIsMenuOrModalOpen() && !IsCombatModeActive;
    public float WorldInteractHoldProgress => mOWorldInteract.HeldSeconds >= 0.08f && !mOWorldInteract.HoldDone
        ? Mathf.Clamp01(mOWorldInteract.HeldSeconds / WorldInteractHoldSeconds) : -1f;
    public int MenuStepThisFrame { get; private set; }
    public bool UiConfirmPressedThisFrame { get; private set; }
    public bool UiBackPressedThisFrame { get; private set; }
    public Vector2 LetterGridStick { get; private set; }

    public bool ConsumeUiConfirm()
    {
        if (!UiConfirmPressedThisFrame)
            return false;

        UiConfirmPressedThisFrame = false;
        return true;
    }

    public bool ConsumeUiBack()
    {
        if (!UiBackPressedThisFrame)
            return false;

        UiBackPressedThisFrame = false;
        return true;
    }

    /// <summary>Moves the VR virtual pointer onto a specific menu button/entry (used by UWPadEntryStepper).</summary>
    public void SetMenuPointerPosition(Vector2 pOScreenPos)
    {
        mOUiPointerPos = pOScreenPos;
        mbHasUiPointerPos = true;
        mbStepperOwnsPointer = true;
        mbHasLastLaserPos = false;
    }

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        UWVrMode.Input = this;
        fCreateActions();
        fCreateLaserVisuals();
    }

    private void OnEnable()
    {
        UWVrMode.Input = this;
        mbInputEdgesPrimed = false;
        fSetActionsEnabled(true);
    }

    private void OnDisable()
    {
        fSetActionsEnabled(false);

        if (mbPrevPrimaryClick)
        {
            UWPointer.PadButton(false, false);
            mbPrevPrimaryClick = false;
        }

        if (mbPrevSecondaryClick)
        {
            UWPointer.PadButton(true, false);
            mbPrevSecondaryClick = false;
        }

        mbCombatAttackDown = false;
        WasCombatAttackPressedThisFrame = false;
        WasCombatAttackReleasedThisFrame = false;
        mbPrevWorldInteractTrigger = false;
        mbPrevWorldLookB = false;
        mbPrevRuneTabletTrigger = false;
        mbPrevRuneTabletB = false;
        mbPrevRightGripMagic = false;
        mbIgnoreRightGripUntilUp = false;
        mbLaserOverRuneTablet = false;
        mbLaserOverInventoryBoard = false;
        mbLaserOverQuickWheel = false;
        mbLaserOverQuestSetup = false;
        mbPrevQuestSetupConfirm = false;
        mbPrevQuestSetupBack = false;
        mbInputEdgesPrimed = false;
        mbPrevOffBoardDropTrigger = false;
        mbPrevOffBoardCloseB = false;
        mbPrevWheelTrigger = false;
        mbPrevWheelConfirmA = false;
        mbPrevWheelCancelB = false;
        mbPrevWheelR3 = false;
        mbWheelOpenedByR3 = false;
        mbWheelStickTiltedDuringR3 = false;
        mOWorldInteract.Cancel();
        mORightGripMagic.Cancel();
        mbHasWorldLaserHit = false;
        mOWorldLaserFrontmost = null;
        mOWorldLaserPickable = null;
        mbSnapLatched = false;
        mfSnapDirection = 0f;

        if (UWVrMode.Input == this)
            UWVrMode.Input = null;
    }

    private void OnDestroy()
    {
        fDisposeActions();

        if (mOLaserMaterial != null)
            Destroy(mOLaserMaterial);

        mbCombatAttackDown = false;
        WasCombatAttackPressedThisFrame = false;
        WasCombatAttackReleasedThisFrame = false;
        mbPrevWorldInteractTrigger = false;
        mbPrevWorldLookB = false;
        mbPrevRuneTabletTrigger = false;
        mbPrevRuneTabletB = false;
        mbPrevRightGripMagic = false;
        mbIgnoreRightGripUntilUp = false;
        mbLaserOverRuneTablet = false;
        mbLaserOverInventoryBoard = false;
        mbLaserOverQuickWheel = false;
        mbLaserOverQuestSetup = false;
        mbPrevQuestSetupConfirm = false;
        mbPrevQuestSetupBack = false;
        mbInputEdgesPrimed = false;
        mbPrevOffBoardDropTrigger = false;
        mbPrevOffBoardCloseB = false;
        mbPrevWheelTrigger = false;
        mbPrevWheelConfirmA = false;
        mbPrevWheelCancelB = false;
        mbPrevWheelR3 = false;
        mbWheelOpenedByR3 = false;
        mbWheelStickTiltedDuringR3 = false;
        mOWorldInteract.Cancel();
        mORightGripMagic.Cancel();
        mbHasWorldLaserHit = false;
        mOWorldLaserFrontmost = null;
        mOWorldLaserPickable = null;
        mbSnapLatched = false;
        mfSnapDirection = 0f;

        if (UWVrMode.Input == this)
            UWVrMode.Input = null;
    }

    public bool TryGetAimRay(out Ray pORay)
    {
        pORay = mOAimRay;
        return mbHasAimRay;
    }

    private void Update()
    {
        fUpdateCombatFlags();
        fUpdateActiveHand();
        fUpdateTurning();
        fUpdateAimAndLaser();
        fUpdateCombatInput();
        fUpdateMenuNavigation();
        fUpdatePointerButtonsAndScroll();
        fUpdateLocomotion();
        fUpdateShortcuts();
    }

    private void fCreateActions()
    {
        mOLeftStick = new InputAction("VR Move", InputActionType.Value, expectedControlType: "Vector2");
        mOLeftStick.AddBinding("<XRController>{LeftHand}/primary2DAxis");
        mOLeftStick.AddBinding("<XRController>{LeftHand}/thumbstick");

        mORightStick = new InputAction("VR Turn", InputActionType.Value, expectedControlType: "Vector2");
        mORightStick.AddBinding("<XRController>{RightHand}/primary2DAxis");
        mORightStick.AddBinding("<XRController>{RightHand}/thumbstick");

        mORightTrigger = new InputAction("VR Right Trigger", InputActionType.Button);
        mORightTrigger.AddBinding("<XRController>{RightHand}/triggerPressed");
        mORightTrigger.AddBinding("<XRController>{RightHand}/trigger");

        mOLeftTrigger = new InputAction("VR Left Trigger", InputActionType.Button);
        mOLeftTrigger.AddBinding("<XRController>{LeftHand}/triggerPressed");
        mOLeftTrigger.AddBinding("<XRController>{LeftHand}/trigger");

        mORightGrip = new InputAction("VR Right Grip", InputActionType.Button);
        mORightGrip.AddBinding("<XRController>{RightHand}/gripPressed");
        mORightGrip.AddBinding("<XRController>{RightHand}/grip");

        mOLeftGrip = new InputAction("VR Left Grip", InputActionType.Button);
        mOLeftGrip.AddBinding("<XRController>{LeftHand}/gripPressed");
        mOLeftGrip.AddBinding("<XRController>{LeftHand}/grip");

        mORightPrimary = new InputAction("VR Jump", InputActionType.Button);
        mORightPrimary.AddBinding("<XRController>{RightHand}/primaryButton");

        mORightSecondary = new InputAction("VR Interact", InputActionType.Button);
        mORightSecondary.AddBinding("<XRController>{RightHand}/secondaryButton");

        mOLeftPrimary = new InputAction("VR Toggle UI", InputActionType.Button);
        mOLeftPrimary.AddBinding("<XRController>{LeftHand}/primaryButton");

        mOLeftSecondary = new InputAction("VR Toggle Inventory", InputActionType.Button);
        mOLeftSecondary.AddBinding("<XRController>{LeftHand}/secondaryButton");

        mOLeftMenu = new InputAction("VR Menu", InputActionType.Button);
        mOLeftMenu.AddBinding("<XRController>{LeftHand}/menu");

        mOLeftStickClick = new InputAction("VR Recenter", InputActionType.Button);
        mOLeftStickClick.AddBinding("<XRController>{LeftHand}/primary2DAxisClick");
        mOLeftStickClick.AddBinding("<XRController>{LeftHand}/thumbstickClicked");

        mORightStickClick = new InputAction("VR Right Stick Click", InputActionType.Button);
        mORightStickClick.AddBinding("<XRController>{RightHand}/primary2DAxisClick");
        mORightStickClick.AddBinding("<XRController>{RightHand}/thumbstickClicked");

        // Analog axes & capacitive touch for smooth pixelated hand finger curl animation.
        mORightTriggerValue = new InputAction("VR Right Trigger Axis", InputActionType.Value, expectedControlType: "Axis");
        mORightTriggerValue.AddBinding("<XRController>{RightHand}/trigger");

        mOLeftTriggerValue = new InputAction("VR Left Trigger Axis", InputActionType.Value, expectedControlType: "Axis");
        mOLeftTriggerValue.AddBinding("<XRController>{LeftHand}/trigger");

        mORightGripValue = new InputAction("VR Right Grip Axis", InputActionType.Value, expectedControlType: "Axis");
        mORightGripValue.AddBinding("<XRController>{RightHand}/grip");

        mOLeftGripValue = new InputAction("VR Left Grip Axis", InputActionType.Value, expectedControlType: "Axis");
        mOLeftGripValue.AddBinding("<XRController>{LeftHand}/grip");

        mORightThumbTouch = new InputAction("VR Right Thumb Touch", InputActionType.Button);
        mORightThumbTouch.AddBinding("<XRController>{RightHand}/primaryTouched");
        mORightThumbTouch.AddBinding("<XRController>{RightHand}/secondaryTouched");
        mORightThumbTouch.AddBinding("<XRController>{RightHand}/thumbstickTouched");
        mORightThumbTouch.AddBinding("<XRController>{RightHand}/primary2DAxisTouch");

        mOLeftThumbTouch = new InputAction("VR Left Thumb Touch", InputActionType.Button);
        mOLeftThumbTouch.AddBinding("<XRController>{LeftHand}/primaryTouched");
        mOLeftThumbTouch.AddBinding("<XRController>{LeftHand}/secondaryTouched");
        mOLeftThumbTouch.AddBinding("<XRController>{LeftHand}/thumbstickTouched");
        mOLeftThumbTouch.AddBinding("<XRController>{LeftHand}/primary2DAxisTouch");
    }

    private void fSetActionsEnabled(bool pbEnabled)
    {
        InputAction[] lOAll =
        {
            mOLeftStick, mORightStick, mORightTrigger, mOLeftTrigger,
            mORightGrip, mOLeftGrip, mORightPrimary, mORightSecondary,
            mOLeftPrimary, mOLeftSecondary, mOLeftMenu, mOLeftStickClick,
            mORightStickClick, mORightTriggerValue, mOLeftTriggerValue,
            mORightGripValue, mOLeftGripValue, mORightThumbTouch, mOLeftThumbTouch
        };

        for (int i = 0; i < lOAll.Length; i++)
        {
            if (lOAll[i] == null)
                continue;

            if (pbEnabled)
                lOAll[i].Enable();
            else
                lOAll[i].Disable();
        }
    }

    private void fDisposeActions()
    {
        InputAction[] lOAll =
        {
            mOLeftStick, mORightStick, mORightTrigger, mOLeftTrigger,
            mORightGrip, mOLeftGrip, mORightPrimary, mORightSecondary,
            mOLeftPrimary, mOLeftSecondary, mOLeftMenu, mOLeftStickClick,
            mORightStickClick, mORightTriggerValue, mOLeftTriggerValue,
            mORightGripValue, mOLeftGripValue, mORightThumbTouch, mOLeftThumbTouch
        };

        for (int i = 0; i < lOAll.Length; i++)
            lOAll[i]?.Dispose();
    }

    private void fCreateLaserVisuals()
    {
        GameObject lOLaserGo = new GameObject("VR Laser Pointer");
        lOLaserGo.transform.SetParent(transform, false);

        mOLaserLine = lOLaserGo.AddComponent<LineRenderer>();
        mOLaserLine.useWorldSpace = true;
        mOLaserLine.positionCount = 2;
        mOLaserLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mOLaserLine.receiveShadows = false;
        mOLaserLine.sortingOrder = 100;
        mOLaserLine.rendererPriority = 100;

        Shader lOShader = (mORig != null && mORig.VrUiQuadShader != null)
            ? mORig.VrUiQuadShader
            : Shader.Find("UW/VrUiQuad");

        if (lOShader == null)
            lOShader = Shader.Find("Sprites/Default");

        if (lOShader != null)
        {
            mOLaserMaterial = new Material(lOShader);
            mOLaserMaterial.color = new Color(0.55f, 0.85f, 1f, 0.85f);
            // Render after the floating VR UI panel (3990) so the laser beam & hit dot are always drawn in front of menus.
            mOLaserMaterial.renderQueue = 4010;
            mOLaserLine.sharedMaterial = mOLaserMaterial;
        }

        GameObject lODotGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        lODotGo.name = "VR Laser Dot";
        lODotGo.transform.SetParent(lOLaserGo.transform, false);

        Collider lOCol = lODotGo.GetComponent<Collider>();

        if (lOCol != null)
            Destroy(lOCol);

        Renderer lODotRenderer = lODotGo.GetComponent<Renderer>();

        if (lODotRenderer != null && mOLaserMaterial != null)
        {
            lODotRenderer.sharedMaterial = mOLaserMaterial;
            lODotRenderer.sortingOrder = 100;
            lODotRenderer.rendererPriority = 100;
        }

        mOLaserDot = lODotGo.transform;
    }

    private void fUpdateCombatFlags()
    {
        bool lbRunning = UWGameRun.IsWorldRunning && !fIsMenuOrModalOpen();

        if (!lbRunning)
        {
            IsCombatModeActive = false;
        }
        else if (UWGameRun.IsSecondGame)
        {
            IsCombatModeActive = UWDataImport.UWData.UWSessionPlayer.Current != null
                && UWDataImport.UWData.UWSessionPlayer.Current.IsWeaponDrawn;
        }
        else
        {
            IsCombatModeActive = UWScene.Interaction != null && UWScene.Interaction.IsCombatModeActive;
        }

        if (UWGameRun.IsSecondGame)
        {
            IsWeaponHandLeft = UWSessionControllerUw2.Current.Inventory != null
                && UWSessionControllerUw2.Current.Inventory.IsLeftHanded;
        }
        else
        {
            IsWeaponHandLeft = UWScene.Interaction != null
                && UWScene.Interaction.Inventory != null
                && UWScene.Interaction.Inventory.IsLeftHanded;
        }
    }

    private void fUpdateCombatInput()
    {
        WasCombatAttackPressedThisFrame = false;
        WasCombatAttackReleasedThisFrame = false;

        bool lbTriggerNow = fReadTrigger(IsWeaponHandLeft);
        bool lbTriggerEdge = lbTriggerNow && !mbPrevWeaponTrigger;
        mbPrevWeaponTrigger = lbTriggerNow;

        if (!IsCombatModeActive)
        {
            if (mbCombatAttackDown)
            {
                mbCombatAttackDown = false;
                WasCombatAttackReleasedThisFrame = true;
            }

            return;
        }

        if (!mbCombatAttackDown)
        {
            if (lbTriggerEdge && !mbLaserOverUi && !fIsQuickWheelOpen() && !UWModernUi.IsSpellWaiting)
            {
                mbCombatAttackDown = true;
                WasCombatAttackPressedThisFrame = true;
            }
        }
        else if (!lbTriggerNow)
        {
            mbCombatAttackDown = false;
            WasCombatAttackReleasedThisFrame = true;
        }
    }

    private void fUpdateActiveHand()
    {
        bool lbRightNow = fReadTrigger(false);
        bool lbLeftNow = fReadTrigger(true);

        // In combat mode while not pointing at UI, don't let weapon-hand attacks steal the UI laser hand.
        bool lbBlockWeaponSwitch = IsCombatModeActive && !mbLaserOverUi;

        if (lbRightNow && !mbPrevRightTrigger && !(lbBlockWeaponSwitch && !IsWeaponHandLeft))
            mbRightHandActive = true;
        else if (lbLeftNow && !mbPrevLeftTrigger && !(lbBlockWeaponSwitch && IsWeaponHandLeft))
            mbRightHandActive = false;

        mbPrevRightTrigger = lbRightNow;
        mbPrevLeftTrigger = lbLeftNow;
    }

    private Transform fActiveHandTransform()
    {
        if (mORig == null)
            return null;

        return mbRightHandActive ? mORig.RightHand : mORig.LeftHand;
    }

    private void fUpdateAimAndLaser()
    {
        float lfScale = mORig != null ? mORig.UnitsPerMeter : 25f;
        float lfMaxDist = mfLaserLengthMeters * lfScale;
        float lfWidth = mfLaserWidthMeters * lfScale;

        Transform lOHand = fActiveHandTransform();
        bool lbXrActive = XRSettings.isDeviceActive;

        if (lOHand != null && lbXrActive)
        {
            mOAimRay = new Ray(lOHand.position, lOHand.forward);
            mbHasAimRay = true;
        }
        else if (Camera.main != null)
        {
            mOAimRay = new Ray(Camera.main.transform.position, Camera.main.transform.forward);
            mbHasAimRay = true;
        }
        else
        {
            mbHasAimRay = false;
        }

        mbLaserOverUi = false;
        mbLaserOverRuneTablet = false;
        mbLaserOverInventoryBoard = false;
        mbLaserOverQuickWheel = false;
        mbLaserOverQuestSetup = false;

        if (!mbStepperOwnsPointer)
            mbHasUiPointerPos = false;

        Vector3 lOEndPoint = mOAimRay.origin + (mOAimRay.direction * lfMaxDist);
        bool lbShowDot = false;
        bool lbLaserEmphasized = false;
        Color lOLaserColor = new Color(0.85f, 0.85f, 0.90f, mfExploreLaserAlpha);

        if (mbHasAimRay)
        {
            // Standalone Quest 3 Game-Data Setup Screen takes top laser priority when open.
            if (UWVrMode.QuestSetupScreen != null
                && UWVrMode.QuestSetupScreen.TryRaycastScreen(mOAimRay, lfMaxDist, out Vector2 lOQuestPos, out Vector3 lOQuestHitPoint))
            {
                mbLaserOverUi = true;
                mbLaserOverQuestSetup = true;
                mOQuestSetupHitPos = lOQuestPos;
                lbLaserEmphasized = true;
                lOEndPoint = lOQuestHitPoint;
                lbShowDot = true;
                lOLaserColor = new Color(0.45f, 0.90f, 1f, 0.94f);
            }

            UWVrUiRig lOUiRig = UWVrMode.UiRig;

            if (!mbLaserOverUi && lOUiRig != null && lOUiRig.TryRaycastPanel(mOAimRay, lfMaxDist, out Vector2 lOScreenPos, out Vector3 lOUiHitPoint))
            {
                if (UWLetterGrid.IsShown)
                    mbStepperOwnsPointer = false;

                // If thumbstick stepping placed the pointer on a menu button, keep it there until the
                // player deliberately moves their laser across the panel (prevents hand tremor jitter).
                if (mbStepperOwnsPointer)
                {
                    if (!mbHasLastLaserPos)
                    {
                        mOLastLaserScreenPos = lOScreenPos;
                        mbHasLastLaserPos = true;
                    }
                    else if (Vector2.Distance(lOScreenPos, mOLastLaserScreenPos) >= LaserOverridePixels)
                    {
                        mbStepperOwnsPointer = false;
                        mOUiPointerPos = lOScreenPos;
                        mOLastLaserScreenPos = lOScreenPos;
                    }
                }
                else
                {
                    mOUiPointerPos = lOScreenPos;
                    mOLastLaserScreenPos = lOScreenPos;
                    mbHasLastLaserPos = true;
                }

                mbHasUiPointerPos = true;

                // Treat the hit as over UI if a fullscreen menu/conversation/creation screen is open,
                // or if the pixel actually lands on a visible Modern/Classic UI panel.
                bool lbModalOrMenu = fIsMenuOrModalOpen();
                bool lbOverHudWidget = UWModernUi.IsActive && UWModernUi.IsOverUi(mOUiPointerPos);

                if (lbModalOrMenu || lbOverHudWidget)
                {
                    mbLaserOverUi = true;
                    lbLaserEmphasized = true;
                    lOEndPoint = lOUiHitPoint;
                    lbShowDot = true;
                    lOLaserColor = new Color(0.35f, 0.85f, 1f, 0.9f);
                }
            }
            else if (!fIsMenuOrModalOpen())
            {
                mbStepperOwnsPointer = false;
                mbHasUiPointerPos = false;
            }

            // In the InProgress VR UI state, hovering the floating Quick-Cast Wheel takes top laser priority.
            if (!mbLaserOverUi && UWVrMode.QuickWheel != null
                && UWVrMode.QuickWheel.TryRaycastWheel(mOAimRay, lfMaxDist, out Vector2 lOWheelPos, out Vector3 lOWheelHitPoint))
            {
                mbLaserOverUi = true;
                mbLaserOverQuickWheel = true;
                mOQuickWheelHitPos = lOWheelPos;
                lbLaserEmphasized = true;
                lOEndPoint = lOWheelHitPoint;
                lbShowDot = true;
                lOLaserColor = new Color(0.55f, 0.88f, 1f, 0.94f);
            }

            // In the InProgress VR UI state, hovering the floating Satchel Board takes laser priority.
            if (!mbLaserOverUi && UWVrMode.InventoryBoard != null
                && UWVrMode.InventoryBoard.TryRaycastBoard(mOAimRay, lfMaxDist, out Vector2 lOBoardPos, out Vector3 lOBoardHitPoint))
            {
                mbLaserOverUi = true;
                mbLaserOverInventoryBoard = true;
                mOInventoryBoardHitPos = lOBoardPos;
                lbLaserEmphasized = true;
                lOEndPoint = lOBoardHitPoint;
                lbShowDot = true;
                lOLaserColor = new Color(0.45f, 0.88f, 1f, 0.92f);
            }

            // In the InProgress VR UI state, hovering the floating Rune Tablet takes laser priority.
            if (!mbLaserOverUi && UWVrMode.RuneTablet != null
                && UWVrMode.RuneTablet.TryRaycastTablet(mOAimRay, lfMaxDist, out Vector2 lOTabletPos, out Vector3 lOTabletHitPoint))
            {
                mbLaserOverUi = true;
                mbLaserOverRuneTablet = true;
                mORuneTabletHitPos = lOTabletPos;
                lbLaserEmphasized = true;
                lOEndPoint = lOTabletHitPoint;
                lbShowDot = true;
                lOLaserColor = new Color(0.45f, 0.88f, 1f, 0.92f);
            }

            // In the InProgress VR UI state, hovering the floating message scroll holds it open,
            // emphasizes the laser cleanly on the scroll, and allows trigger clicks to advance [MORE].
            if (!mbLaserOverUi && UWVrMode.MessageScroll != null
                && UWVrMode.MessageScroll.TryRaycastScroll(mOAimRay, lfMaxDist, out Vector3 lOScrollHitPoint))
            {
                mbLaserOverUi = true;
                lbLaserEmphasized = true;
                lOEndPoint = lOScrollHitPoint;
                lbShowDot = true;
                lOLaserColor = new Color(0.45f, 0.88f, 1f, 0.88f);
            }

            mbHasWorldLaserHit = false;
            mOWorldLaserFrontmost = null;
            mOWorldLaserPickable = null;

            bool lbSpellWaiting = UWModernUi.IsSpellWaiting;

            if (!mbLaserOverUi && UWGameRun.IsWorldRunning)
            {
                UWWorldPicker.Measurement lOPick = UWWorldPicker.Measure(mOAimRay, lfMaxDist);

                if (lOPick.HasFrontmost)
                {
                    mbHasWorldLaserHit = true;
                    mOWorldLaserFrontmost = lOPick.Frontmost;
                    mOWorldLaserPickable = lOPick.Pickable;
                    mOWorldLaserHitPoint = lOPick.FrontmostHit.Point;
                    mOWorldLaserHitNormal = lOPick.FrontmostHit.Normal;
                    mfWorldLaserHitDistance = lOPick.FrontmostHit.Distance;

                    lOEndPoint = lOPick.FrontmostHit.Point;

                    UWEntityInfo lOTarget = fResolveWorldTarget(lOPick.Frontmost, lOPick.Pickable);
                    bool lbWaitingUseOn = fIsWaitingUseOn();

                    if (lbSpellWaiting)
                    {
                        lbLaserEmphasized = true;
                        lbShowDot = true;
                        lOLaserColor = new Color(0.56f, 0.56f, 1.0f, 0.94f);
                    }
                    else if (UWVrMode.InventoryBoard != null && UWVrMode.InventoryBoard.IsOpen && fHasCursorItem())
                    {
                        lbLaserEmphasized = true;
                        lbShowDot = true;
                        lOLaserColor = new Color(1f, 0.78f, 0.30f, 0.88f);
                    }
                    else if (lbWaitingUseOn)
                    {
                        lbLaserEmphasized = true;
                        lbShowDot = true;
                        lOLaserColor = new Color(1f, 0.82f, 0.25f, 0.92f);
                    }
                    else if (lOTarget != null)
                    {
                        lbLaserEmphasized = true;
                        lbShowDot = true;
                        lOLaserColor = new Color(0.45f, 1f, 0.55f, 0.90f);
                    }
                    else
                    {
                        // Exploring bare dungeon geometry: keep laser whisper-dim (or invisible if alpha == 0) and hide wall dot.
                        lOLaserColor = new Color(0.95f, 0.85f, 0.65f, mfExploreLaserAlpha);
                    }
                }
                else if (lbSpellWaiting)
                {
                    lbLaserEmphasized = true;
                    lOLaserColor = new Color(0.56f, 0.56f, 1.0f, 0.90f);
                }
            }
        }

        // Smoothly transition beam width & opacity between subtle exploration mode and pronounced interaction/UI mode.
        bool lbMenuOpen = fIsMenuOrModalOpen();
        float lfTargetEmphasis = (lbLaserEmphasized || lbMenuOpen) ? 1f : 0f;
        float lfDt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        mfSmoothedLaserEmphasis = Mathf.Lerp(mfSmoothedLaserEmphasis, lfTargetEmphasis, 1f - Mathf.Exp(-18f * lfDt));

        float lfHighAlpha = lbLaserEmphasized ? lOLaserColor.a : (lbMenuOpen ? 0.65f : 0.85f);
        float lfFinalAlpha = Mathf.Lerp(mfExploreLaserAlpha, lfHighAlpha, mfSmoothedLaserEmphasis);
        lOLaserColor.a = lfFinalAlpha;
        float lfEffectiveWidth = lfWidth * Mathf.Lerp(mfExploreLaserWidthScale, 1f, mfSmoothedLaserEmphasis);

        bool lbHideCombatLaser = IsCombatModeActive && !mbLaserOverUi && !fIsQuickWheelOpen() && !lbMenuOpen && !UWModernUi.IsSpellWaiting;
        bool lbShowLaser = mbHasAimRay && lbXrActive && !lbHideCombatLaser && lfFinalAlpha > 0.004f;

        if (mOLaserLine != null)
        {
            mOLaserLine.enabled = lbShowLaser;

            if (lbShowLaser)
            {
                Vector3 lOLaserStart = mOAimRay.origin;
                UWVrHandVisual lOHandVisual = mORig != null
                    ? (mbRightHandActive ? mORig.RightHandVisual : mORig.LeftHandVisual)
                    : null;

                if (lOHandVisual != null && lOHandVisual.AimAnchor != null)
                    lOLaserStart = lOHandVisual.AimAnchor.position;

                mOLaserLine.startWidth = lfEffectiveWidth;
                mOLaserLine.endWidth = lfEffectiveWidth * 0.5f;
                mOLaserLine.SetPosition(0, lOLaserStart);
                mOLaserLine.SetPosition(1, lOEndPoint);
            }
        }

        if (mOLaserMaterial != null)
            mOLaserMaterial.color = lOLaserColor;

        if (mOLaserDot != null)
        {
            mOLaserDot.gameObject.SetActive(lbShowLaser && lbShowDot);

            if (lbShowLaser && lbShowDot)
            {
                mOLaserDot.position = lOEndPoint - (mOAimRay.direction * (0.004f * lfScale));
                mOLaserDot.localScale = Vector3.one * (lfEffectiveWidth * 3.2f);
            }
        }
    }

    private bool fIsMenuOrModalOpen()
    {
        return UWLetterGrid.IsShown
            || (UWScene.IntroPlayer != null && UWScene.IntroPlayer.IsPlaying)
            || UWScreenUi.IsScreenMenuOpen
            || UWModernUi.IsMenuOpen
            || UWModernUi.IsMapOpen
            || (UWControlScheme.Shared != null && UWControlScheme.Shared.IsWorldInputBlocked)
            || (UWScene.GameUi != null && UWScene.GameUi.Classic.IsOptionsOpen)
            || UWSetupMenu.HasOpenPanel
            || UWSetupMenu.IsCapturingInput
            || !UWGameRun.IsWorldRunning;
    }

    private void fUpdateMenuNavigation()
    {
        bool lbMenu = fIsMenuOrModalOpen();

        // Thumbstick up/down (either stick) steps through menu items with repeat.
        Vector2 lOLeft = fReadStick(true);
        Vector2 lORight = fReadStick(false);
        LetterGridStick = lOLeft.sqrMagnitude >= lORight.sqrMagnitude ? lOLeft : lORight;
        float lfVertical = Mathf.Abs(lOLeft.y) >= Mathf.Abs(lORight.y) ? lOLeft.y : lORight.y;

        MenuStepThisFrame = 0;

        if (!lbMenu || UWLetterGrid.IsShown)
        {
            mbMenuStickHeld = false;
        }
        else if (Mathf.Abs(lfVertical) < 0.35f)
        {
            mbMenuStickHeld = false;
        }
        else if (!mbMenuStickHeld && Mathf.Abs(lfVertical) >= 0.6f)
        {
            mbMenuStickHeld = true;
            MenuStepThisFrame = lfVertical < 0f ? 1 : -1;
            mfMenuRepeatAt = Time.unscaledTime + MenuInitialRepeatSeconds;
        }
        else if (mbMenuStickHeld && Mathf.Abs(lfVertical) >= 0.6f && Time.unscaledTime >= mfMenuRepeatAt)
        {
            MenuStepThisFrame = lfVertical < 0f ? 1 : -1;
            mfMenuRepeatAt = Time.unscaledTime + MenuRepeatSeconds;
        }

        // Edge-detect Right A (Confirm in menus / Jump in world) and Right B (Back in menus / Interact in world).
        bool lbPrimaryNow = fReadPrimary(false);
        bool lbSecondaryNow = fReadSecondary(false);
        bool lbTriggerNow = fReadTrigger(!mbRightHandActive);

        // Prime button state on the first frame after enable / scene load so a trigger or button still held
        // across a scene reload (e.g. clicking Underworld 2 on the UW1 menu) cannot fire a phantom click.
        if (!mbInputEdgesPrimed)
        {
            mbPrevRightPrimary = lbPrimaryNow;
            mbPrevRightSecondary = lbSecondaryNow;
            mbPrevActiveTrigger = lbTriggerNow;
            mbPrevLeftTrigger = fReadTrigger(true);
            mbPrevRightTrigger = fReadTrigger(false);
            mbPrevLeftMenu = fReadMenu(true);
            mbInputEdgesPrimed = true;
            UiConfirmPressedThisFrame = false;
            UiBackPressedThisFrame = false;
            return;
        }

        bool lbPrimaryEdge = lbPrimaryNow && !mbPrevRightPrimary;
        bool lbSecondaryEdge = lbSecondaryNow && !mbPrevRightSecondary;
        mbPrevRightPrimary = lbPrimaryNow;
        mbPrevRightSecondary = lbSecondaryNow;

        bool lbTriggerEdge = lbTriggerNow && !mbPrevActiveTrigger;
        mbPrevActiveTrigger = lbTriggerNow;

        bool lbAllowMenuClickAroundGrid = fAllowMenuClickAroundLetterGrid();
        UiConfirmPressedThisFrame = (lbMenu || mbLaserOverUi) && (lbPrimaryEdge || (!lbAllowMenuClickAroundGrid && lbTriggerEdge));
        UiBackPressedThisFrame = lbMenu && lbSecondaryEdge;
    }

    /// <summary>
    /// While the on-screen VR letter grid is open over a modern dialog that has its own Save/OK/Cancel buttons
    /// outside the grid panel, allow trigger clicks outside the grid to click those dialog buttons while keeping
    /// laser hits on the grid (and Right A comfort typing) routed to UWLetterGrid.
    /// </summary>
    private bool fAllowMenuClickAroundLetterGrid()
    {
        return UWLetterGrid.IsShown
            && (UWModernGameMenu.IsTypingName || UWModernQuestion.IsBlocking)
            && mbHasUiPointerPos
            && !UWLetterGrid.IsScreenPointOverGrid(mOUiPointerPos);
    }

    private void fUpdatePointerButtonsAndScroll()
    {
        // On full-screen menus (Main Menu, Save List, Character Creation) and the on-screen Letter Grid,
        // VR presses are handled directly via ConsumeUiConfirm() on the rising edge - suppress the
        // 1-frame-delayed virtual mouse click (UWPointer.PadButton) so a trigger pull on one screen
        // cannot bleed onto the next screen's focused button (e.g. Create Character -> Male).
        bool lbSpellWaiting = UWModernUi.IsSpellWaiting;
        bool lbQuickWheelOpen = fIsQuickWheelOpen();
        bool lbInventoryOwnsWorldDrop = UWVrMode.InventoryBoard != null && UWVrMode.InventoryBoard.IsOpen && fHasCursorItem();
        bool lbAllowMenuClickAroundGrid = fAllowMenuClickAroundLetterGrid();
        bool lbDirectVrScreen = (UWLetterGrid.IsShown && !lbAllowMenuClickAroundGrid)
            || mbLaserOverRuneTablet
            || mbLaserOverInventoryBoard
            || mbLaserOverQuickWheel
            || mbLaserOverQuestSetup
            || lbQuickWheelOpen
            || (UWVrMode.QuestSetupScreen != null && UWVrMode.QuestSetupScreen.IsOpen)
            || lbInventoryOwnsWorldDrop
            || UWModernUi.IsMapOpen
            || (UWScreenUi.IsScreenMenuOpen && !UWSetupMenu.IsCapturingInput);
        bool lbCombatOwnsTrigger = mbCombatAttackDown
            || (IsCombatModeActive && !mbLaserOverUi && !lbQuickWheelOpen && !lbSpellWaiting && !fIsMenuOrModalOpen() && (mbRightHandActive != IsWeaponHandLeft));
        bool lbWorldInteractOwnsTrigger = mOWorldInteract.IsPressed
            || (!IsCombatModeActive && !mbLaserOverUi && !lbQuickWheelOpen && !lbSpellWaiting && !fIsMenuOrModalOpen() && UWGameRun.IsWorldRunning && !fHasCursorItem());
        bool lbPrimaryDown = !lbDirectVrScreen && !lbCombatOwnsTrigger && !lbWorldInteractOwnsTrigger && fReadTrigger(!mbRightHandActive);
        bool lbSecondaryDown = !lbDirectVrScreen && !UWVrMode.IsInProgressUiActive && fReadGrip(false);

        if (lbPrimaryDown != mbPrevPrimaryClick)
        {
            UWPointer.PadButton(false, lbPrimaryDown);
            mbPrevPrimaryClick = lbPrimaryDown;
        }

        if (lbSecondaryDown != mbPrevSecondaryClick)
        {
            UWPointer.PadButton(true, lbSecondaryDown);
            mbPrevSecondaryClick = lbSecondaryDown;
        }

        // Right stick Y scrolls UI lists when pointing at UI (outside stepped screen menus), otherwise drives hover/fly height.
        Vector2 lORightStick = fReadStick(false);

        if (mbLaserOverUi && !mbLaserOverRuneTablet && !mbLaserOverInventoryBoard && !mbLaserOverQuickWheel && !lbQuickWheelOpen && !UWScreenUi.IsScreenMenuOpen && Mathf.Abs(lORightStick.y) > mfStickDeadzone)
        {
            HoverInput = 0f;
            mfScrollAccum += lORightStick.y * 8f * Time.unscaledDeltaTime;
            int liNotches = (int)mfScrollAccum;

            if (liNotches != 0)
            {
                mfScrollAccum -= liNotches;
                UWPointer.PadWheel(liNotches);
            }
        }
        else if (mbLaserOverRuneTablet || mbLaserOverInventoryBoard || mbLaserOverQuickWheel || lbQuickWheelOpen)
        {
            mfScrollAccum = 0f;
            HoverInput = 0f;
        }
        else
        {
            mfScrollAccum = 0f;
            bool lbVerticalHover = !fIsMenuOrModalOpen()
                && Mathf.Abs(lORightStick.y) > Mathf.Max(mfStickDeadzone, 0.35f)
                && Mathf.Abs(lORightStick.y) > Mathf.Abs(lORightStick.x);
            HoverInput = lbVerticalHover ? lORightStick.y : 0f;
        }
    }

    private void fUpdateLocomotion()
    {
        JumpPressedThisFrame = !fIsMenuOrModalOpen() && !fIsQuickWheelOpen() && (mORightPrimary != null && mORightPrimary.WasPressedThisFrame());

        Vector2 lOStick = fReadStick(true);

        if (lOStick.magnitude < mfStickDeadzone)
        {
            BodyLocalMove = Vector2.zero;
            return;
        }

        Camera lOCam = (mORig != null && mORig.XrCamera != null) ? mORig.XrCamera : Camera.main;
        UWVrSettings.MoveDirectionEnum leMoveDir = UWVrSettings.MoveDirection;
        bool lbHasRefYaw = false;
        float lfRefYaw = 0f;

        if (leMoveDir == UWVrSettings.MoveDirectionEnum.LeftHand && mORig != null && mORig.LeftHand != null)
        {
            Vector3 lOHandFwd = mORig.LeftHand.forward;
            lOHandFwd.y = 0f;

            if (lOHandFwd.sqrMagnitude > 0.04f)
            {
                lfRefYaw = Mathf.Atan2(lOHandFwd.x, lOHandFwd.z) * Mathf.Rad2Deg;
                lbHasRefYaw = true;
            }
        }

        if (!lbHasRefYaw && lOCam != null)
        {
            lfRefYaw = lOCam.transform.eulerAngles.y;
            lbHasRefYaw = true;
        }

        if (lbHasRefYaw)
        {
            // Rotate the stick vector by the chosen reference yaw (HMD or Left Hand) relative to
            // First Person Controller, so pushing forward walks in the expected VR direction.
            float lfBodyYaw = transform.eulerAngles.y;
            float lfDeltaRad = Mathf.DeltaAngle(lfBodyYaw, lfRefYaw) * Mathf.Deg2Rad;
            float lfCos = Mathf.Cos(lfDeltaRad);
            float lfSin = Mathf.Sin(lfDeltaRad);

            // Unity yaw is clockwise from +Z toward +X: forward = (sin, cos), right = (cos, -sin).
            float lfLocalX = (lOStick.x * lfCos) + (lOStick.y * lfSin);
            float lfLocalY = (-lOStick.x * lfSin) + (lOStick.y * lfCos);

            BodyLocalMove = Vector2.ClampMagnitude(new Vector2(lfLocalX, lfLocalY), 1f);
        }
        else
        {
            BodyLocalMove = Vector2.ClampMagnitude(lOStick, 1f);
        }
    }

    private void fUpdateTurning()
    {
        mfSmoothTurnIntensity = 0f;

        bool lbBlocked = fIsMenuOrModalOpen()
            || fIsQuickWheelOpen()
            || (UWVrMode.QuestSetupScreen != null && UWVrMode.QuestSetupScreen.IsOpen);

        if (lbBlocked)
        {
            mbSnapLatched = false;
            mfSnapDirection = 0f;
            return;
        }

        Vector2 lOStick = fReadStick(false);
        float lfAbsX = Mathf.Abs(lOStick.x);
        float lfAbsY = Mathf.Abs(lOStick.y);
        bool lbHorizontalDominant = lfAbsX >= lfAbsY * 0.75f;
        bool lbSnapTurn = UWVrSettings.SnapTurn;
        float lfSnapDegrees = UWVrSettings.SnapTurnDegrees;
        float lfSmoothSpeed = UWVrSettings.SmoothTurnSpeed;

        if (lbSnapTurn)
        {
            if (lfAbsX >= SnapTurnEngageThreshold && lbHorizontalDominant)
            {
                float lfSign = Mathf.Sign(lOStick.x);

                if (!mbSnapLatched || lfSign != mfSnapDirection)
                {
                    fApplyYawTurn(lfSign * lfSnapDegrees, pbSnap: true);
                    mbSnapLatched = true;
                    mfSnapDirection = lfSign;
                    mfSnapRepeatAt = Time.unscaledTime + SnapTurnInitialRepeatSeconds;
                }
                else if (Time.unscaledTime >= mfSnapRepeatAt)
                {
                    fApplyYawTurn(lfSign * lfSnapDegrees, pbSnap: true);
                    mfSnapRepeatAt = Time.unscaledTime + SnapTurnRepeatSeconds;
                }
            }
            else if (lfAbsX < SnapTurnReleaseThreshold)
            {
                mbSnapLatched = false;
                mfSnapDirection = 0f;
            }
        }
        else if (lfAbsX > mfStickDeadzone && lbHorizontalDominant)
        {
            float lfNorm = Mathf.Clamp01((lfAbsX - mfStickDeadzone) / Mathf.Max(0.01f, 1f - mfStickDeadzone));
            mfSmoothTurnIntensity = lfNorm;
            float lfDelta = Mathf.Sign(lOStick.x) * lfNorm * lfSmoothSpeed * Time.deltaTime;
            fApplyYawTurn(lfDelta, pbSnap: false);
        }
    }

    private void fApplyYawTurn(float pfDeltaDegrees, bool pbSnap)
    {
        if (mORig != null)
        {
            mORig.RotateAroundHead(pfDeltaDegrees, pbSnap);
        }
        else
        {
            UWPlayerMovement lOMovement = GetComponent<UWPlayerMovement>();

            if (lOMovement != null)
                lOMovement.TurnBy(pfDeltaDegrees);
            else
                transform.Rotate(0f, pfDeltaDegrees, 0f, Space.World);
        }
    }

    private void fUpdateShortcuts()
    {
        Keyboard lOKeyboard = UWInput.Keyboard;

        // Left X (or F8): Cycle VR UI mode (Original Overlay -> In Progress -> Blank), or recenter modal panel.
        if ((mOLeftPrimary != null && mOLeftPrimary.WasPressedThisFrame())
            || (lOKeyboard != null && lOKeyboard.f8Key.wasPressedThisFrame))
        {
            if (UWVrMode.UiRig != null)
                UWVrMode.UiRig.ToggleOrSummonPanel();
        }

        // Left Stick Click (or F9): Recenter VR height and UI panel.
        if ((mOLeftStickClick != null && mOLeftStickClick.WasPressedThisFrame())
            || (lOKeyboard != null && lOKeyboard.f9Key.wasPressedThisFrame))
        {
            if (mORig != null)
                mORig.Recenter();
        }

        // F10 (desktop/Editor preview): Toggle the standalone Quest 3 Game-Data Setup Screen & Wi-Fi Uploader.
        if (lOKeyboard != null && lOKeyboard.f10Key.wasPressedThisFrame && UWVrMode.QuestSetupScreen != null)
            UWVrMode.QuestSetupScreen.TogglePreview();

        if (fUpdateQuestSetupInput())
            return;

        // Left Menu: On Main Menu, toggle the Setup Menu bar; in-game, toggle Pause Menu.
        bool lbLeftMenuNow = fReadMenu(true);
        bool lbLeftMenuEdge = lbLeftMenuNow && !mbPrevLeftMenu;
        mbPrevLeftMenu = lbLeftMenuNow;

        if (UWLetterGrid.IsShown)
            return;

        if (lbLeftMenuEdge)
        {
            if (UWScene.IntroPlayer != null && UWScene.IntroPlayer.IsPlaying)
            {
                UWScene.IntroPlayer.CancelFromVr();
            }
            else if (UWModernUi.IsMapOpen)
            {
                if (!UWGameRun.IsSecondGame && UWScene.GameUi != null && UWScene.GameUi.Map.IsMapVisible)
                    UWScene.GameUi.Map.HideMap();
                else
                    UWBack.InjectEscape();

                UWVrMode.SendHaptic(true, 0.12f, 0.03f);
            }
            else if (UWMainMenu.IsOpen && UWMainMenu.AcceptsMenuBar)
            {
                UWSetupMenu.ToggleVrMenuBar();

                if (UWVrMode.UiRig != null)
                    UWVrMode.UiRig.SnapInFrontOfPlayer();
            }
            else if (UWModernHud.Instance != null && UWModernHud.Instance.Menu != null)
            {
                UWModernHud.Instance.Menu.ToggleMenu();

                if (UWVrMode.UiRig != null)
                    UWVrMode.UiRig.SnapInFrontOfPlayer();
            }
        }

        // Left Y (or F6): In InProgress VR UI mode, toggle the World-Space Satchel Board;
        // otherwise toggle the classic/modern fallback bags overlay.
        bool lbInventoryPressed = (mOLeftSecondary != null && mOLeftSecondary.WasPressedThisFrame())
            || (lOKeyboard != null && lOKeyboard.f6Key.wasPressedThisFrame);

        if (lbInventoryPressed)
        {
            if (UWVrMode.IsInProgressUiActive && UWVrMode.InventoryBoard != null && !fIsMenuOrModalOpen())
            {
                UWVrMode.InventoryBoard.Toggle();
            }
            else if (UWModernBags.Instance != null)
            {
                if (!UWModernBags.Instance.Close())
                {
                    UWModernBags.Instance.Open();

                    if (UWVrMode.UiRig != null)
                        UWVrMode.UiRig.SummonTemporaryOverlayForBags();
                }
            }
        }

        // Left Grip: Toggle combat mode (draw/sheathe weapon).
        if (mOLeftGrip != null && mOLeftGrip.WasPressedThisFrame())
        {
            if (UWControlScheme.Shared == null || !UWControlScheme.Shared.IsWorldInputBlocked)
            {
                if (UWModernUi.Session != null && UWModernUi.Session.World != null)
                    UWModernUi.Session.World.ToggleFightMode();
                else if (UWScene.Interaction != null)
                    UWScene.Interaction.ToggleCombatMode();
            }
        }

        // Right Grip (InProgress VR UI): Tap casts prepared rune spell (or opens tablet if empty); Hold toggles Rune Tablet.
        // Keyboard F7 also toggles the Rune Tablet for quick desktop/Editor testing.
        fUpdateMagicGripAndRuneTablet(lOKeyboard);

        // World-Space Satchel Board (InProgress VR UI): laser hover, tap/hold slots, inspect, & off-board drop.
        fUpdateInventoryBoardInput();

        // World-Space Quick-Cast Wheel (InProgress VR UI): Right Stick Click (R3) or F5, hold-and-flick or tap-to-toggle.
        fUpdateQuickWheelInput(lOKeyboard);

        // Active-Hand Trigger (when weapon is sheathed and pointing at the 3D world):
        //   Tap  = Pick up / Open / Unlock / Use / Talk (or apply waiting Use-on-target tool)
        //   Hold = Direct Use on pickable world items (eat/drink/read/spill on floor)
        fUpdateWorldInteractTrigger();

        // Right B (or Right Stick Click outside InProgress UI): Cancel waiting spell, or Look / Search along VR laser ray.
        bool lbRightBNow = fReadSecondary(false);
        bool lbRightBEdge = lbRightBNow && !mbPrevWorldLookB;
        mbPrevWorldLookB = lbRightBNow;

        bool lbRightStickClickNow = fReadStickClick(false);
        bool lbRightStickClickEdge = lbRightStickClickNow && !mbPrevRightStickClick;
        mbPrevRightStickClick = lbRightStickClickNow;

        bool lbVrPanelOpen = (UWVrMode.RuneTablet != null && UWVrMode.RuneTablet.IsOpen)
            || (UWVrMode.InventoryBoard != null && UWVrMode.InventoryBoard.IsOpen)
            || fIsQuickWheelOpen()
            || (miWheelClosedFrame == Time.frameCount);

        bool lbR3Look = lbRightStickClickEdge && !UWVrMode.IsInProgressUiActive;

        if (lbRightBEdge && UWModernUi.IsSpellWaiting && !fIsMenuOrModalOpen())
        {
            fCancelWaitingSpell();
        }
        else if ((lbRightBEdge || lbR3Look) && !fIsMenuOrModalOpen() && !mbLaserOverUi && !lbVrPanelOpen)
        {
            fTriggerWorldLook();
        }
    }

    private static bool fIsQuickWheelOpen()
    {
        return UWVrMode.QuickWheel != null && UWVrMode.QuickWheel.IsOpen;
    }

    private bool fUpdateQuestSetupInput()
    {
        UWVrQuestSetupScreen lOSetup = UWVrMode.QuestSetupScreen;
        bool lbConfirmNow = fReadTrigger(!mbRightHandActive) || fReadPrimary(false);
        bool lbConfirmEdge = lbConfirmNow && !mbPrevQuestSetupConfirm;
        mbPrevQuestSetupConfirm = lbConfirmNow;

        bool lbBackNow = fReadSecondary(false);
        bool lbBackEdge = lbBackNow && !mbPrevQuestSetupBack;
        mbPrevQuestSetupBack = lbBackNow;

        if (lOSetup == null || !lOSetup.IsOpen)
            return false;

        if (mbLaserOverQuestSetup)
            lOSetup.HandleLaserInput(mOQuestSetupHitPos, lbConfirmEdge, lbBackEdge, !mbRightHandActive);
        else if (lbBackEdge)
            lOSetup.HandleLaserInput(new Vector2(-1f, -1f), false, true, !mbRightHandActive);

        return true;
    }

    private void fUpdateQuickWheelInput(Keyboard pOKeyboard)
    {
        UWVrQuickWheel lOWheel = UWVrMode.QuickWheel;
        bool lbCanUseWheel = lOWheel != null && UWVrMode.IsInProgressUiActive && UWGameRun.IsWorldRunning && !fIsMenuOrModalOpen();

        bool lbR3Now = fReadStickClick(false);
        bool lbR3WentDown = lbR3Now && !mbPrevWheelR3;
        bool lbR3WentUp = !lbR3Now && mbPrevWheelR3;
        mbPrevWheelR3 = lbR3Now;

        bool lbTriggerNow = fReadTrigger(!mbRightHandActive);
        bool lbTriggerEdge = lbTriggerNow && !mbPrevWheelTrigger;
        mbPrevWheelTrigger = lbTriggerNow;

        bool lbANow = fReadPrimary(false);
        bool lbAEdge = lbANow && !mbPrevWheelConfirmA;
        mbPrevWheelConfirmA = lbANow;

        bool lbBNow = fReadSecondary(false);
        bool lbBEdge = lbBNow && !mbPrevWheelCancelB;
        mbPrevWheelCancelB = lbBNow;

        if (!lbCanUseWheel)
        {
            mbWheelOpenedByR3 = false;
            mbWheelStickTiltedDuringR3 = false;
            return;
        }

        if (pOKeyboard != null && pOKeyboard.f5Key.wasPressedThisFrame)
        {
            bool lbWasOpen = lOWheel.IsOpen;
            lOWheel.Toggle();

            if (lbWasOpen && !lOWheel.IsOpen)
                miWheelClosedFrame = Time.frameCount;

            mbWheelOpenedByR3 = false;
            return;
        }

        if (!lOWheel.IsOpen)
        {
            mbWheelOpenedByR3 = false;
            mbWheelStickTiltedDuringR3 = false;

            if (lbR3WentDown)
            {
                lOWheel.Open();
                mbWheelOpenedByR3 = true;
                mbWheelStickTiltedDuringR3 = false;
                mfWheelR3PressedAt = Time.unscaledTime;
            }

            return;
        }

        Vector2 lORightStick = fReadStick(false);
        lOWheel.UpdateSelection(lORightStick, mbLaserOverQuickWheel, mOQuickWheelHitPos, !mbRightHandActive);

        if (mbWheelOpenedByR3)
        {
            if (lORightStick.magnitude >= 0.40f)
                mbWheelStickTiltedDuringR3 = true;

            if (lbR3WentUp)
            {
                mbWheelOpenedByR3 = false;
                float lfHeld = Time.unscaledTime - mfWheelR3PressedAt;

                // Hold-and-flick (or hold-and-laser-aim > 0.28s): release immediately activates the selected wedge.
                // Clean quick tap without tilting keeps the wheel open in toggle mode.
                if (mbWheelStickTiltedDuringR3 || (lfHeld >= 0.28f && lOWheel.SelectedSlot >= 0))
                {
                    lOWheel.ConfirmSelection(!mbRightHandActive, true);

                    if (!lOWheel.IsOpen)
                        miWheelClosedFrame = Time.frameCount;
                }

                return;
            }
        }
        else if (lbR3WentDown)
        {
            if (lOWheel.SelectedSlot >= 0)
                lOWheel.ConfirmSelection(!mbRightHandActive, true);
            else
                lOWheel.Close();

            if (!lOWheel.IsOpen)
                miWheelClosedFrame = Time.frameCount;

            return;
        }

        if (lbBEdge)
        {
            lOWheel.Close();
            miWheelClosedFrame = Time.frameCount;
            mbWheelOpenedByR3 = false;
            return;
        }

        if (lbTriggerEdge || lbAEdge)
        {
            lOWheel.ConfirmSelection(!mbRightHandActive, mbLaserOverQuickWheel);

            if (!lOWheel.IsOpen)
                miWheelClosedFrame = Time.frameCount;

            mbWheelOpenedByR3 = false;
        }
    }

    private void fUpdateInventoryBoardInput()
    {
        UWVrInventoryBoard lOBoard = UWVrMode.InventoryBoard;
        bool lbTriggerNow = fReadTrigger(!mbRightHandActive);
        bool lbRightBNow = fReadSecondary(false);

        bool lbTriggerEdge = lbTriggerNow && !mbPrevOffBoardDropTrigger;
        mbPrevOffBoardDropTrigger = lbTriggerNow;

        bool lbRightBEdge = lbRightBNow && !mbPrevOffBoardCloseB;
        mbPrevOffBoardCloseB = lbRightBNow;

        if (lOBoard == null || !lOBoard.IsOpen || !UWVrMode.IsInProgressUiActive || !UWGameRun.IsWorldRunning || fIsMenuOrModalOpen())
            return;

        if (mbLaserOverInventoryBoard)
        {
            Vector2 lOStick = fReadStick(false);
            lOBoard.HandleLaserInput(mOInventoryBoardHitPos, lbTriggerNow, lbRightBNow, lOStick.y, !mbRightHandActive);
            return;
        }

        lOBoard.ClearLaserHover(lbTriggerNow, lbRightBNow);

        if (lbRightBEdge)
        {
            lOBoard.Close();
            return;
        }

        // Pointing off the Satchel Board into the 3D world while holding an item and tapping Trigger drops it into the dungeon.
        if (lbTriggerEdge && fHasCursorItem() && !mbLaserOverUi
            && UWModernUi.Session != null && UWModernUi.Session.Inventory != null)
        {
            Vector2 lODropPt = new Vector2(Screen.width * 0.5f, Screen.height * 0.28f);

            if (UWModernUi.Session.Inventory.DropOrThrowPointerItem(lODropPt))
                UWVrMode.SendHaptic(!mbRightHandActive, 0.18f, 0.045f);
        }
    }

    private void fUpdateMagicGripAndRuneTablet(Keyboard pOKeyboard)
    {
        UWVrRuneTablet lOTablet = UWVrMode.RuneTablet;
        bool lbCanUseMagic = lOTablet != null && UWVrMode.IsInProgressUiActive && UWGameRun.IsWorldRunning && !fIsMenuOrModalOpen();

        bool lbTriggerNow = fReadTrigger(!mbRightHandActive);
        bool lbTriggerEdge = lbTriggerNow && !mbPrevRuneTabletTrigger;
        mbPrevRuneTabletTrigger = lbTriggerNow;

        bool lbRightBNow = fReadSecondary(false);
        bool lbRightBEdge = lbRightBNow && !mbPrevRuneTabletB;
        mbPrevRuneTabletB = lbRightBNow;

        bool lbGripNow = fReadGrip(false);
        bool lbGripWentDown = lbGripNow && !mbPrevRightGripMagic;
        bool lbGripWentUp = !lbGripNow && mbPrevRightGripMagic;
        mbPrevRightGripMagic = lbGripNow;

        if (!lbCanUseMagic)
        {
            mORightGripMagic.Cancel();
            mbIgnoreRightGripUntilUp = false;
            return;
        }

        if (pOKeyboard != null && pOKeyboard.f7Key.wasPressedThisFrame)
            lOTablet.Toggle();

        if (lOTablet.IsOpen)
        {
            if (mbLaserOverRuneTablet)
            {
                Vector2 lOStick = fReadStick(false);
                lOTablet.HandleLaserInput(mORuneTabletHitPos, lbTriggerEdge, lbRightBEdge, lOStick.y, !mbRightHandActive);
            }
            else if (lbRightBEdge)
            {
                lOTablet.Close();
            }

            if (lbGripWentDown && !mbIgnoreRightGripUntilUp)
            {
                lOTablet.Close();
                mbIgnoreRightGripUntilUp = true;
            }

            if (lbGripWentUp)
                mbIgnoreRightGripUntilUp = false;

            mORightGripMagic.Cancel();
            return;
        }

        if (mbIgnoreRightGripUntilUp)
        {
            if (lbGripWentUp)
                mbIgnoreRightGripUntilUp = false;

            mORightGripMagic.Cancel();
            return;
        }

        if (!mORightGripMagic.IsPressed)
        {
            if (lbGripWentDown)
                mORightGripMagic.Press(Time.unscaledTime);

            return;
        }

        switch (mORightGripMagic.Update(lbGripNow, lbGripWentUp, Time.unscaledTime))
        {
            case UWDataImport.UWData.UWHoldTap.ResultEnum.Hold:
                lOTablet.Open();
                mbIgnoreRightGripUntilUp = true;
                break;

            case UWDataImport.UWData.UWHoldTap.ResultEnum.Tap:
                if (!lOTablet.TryQuickCastPreparedSpell())
                    lOTablet.Open();
                break;
        }
    }

    private static void fCancelWaitingSpell()
    {
        UWPendingSpell.Current?.Cancel();
        UWVrMode.SendHaptic(false, 0.10f, 0.03f);
    }

    private void fUpdateWorldInteractTrigger()
    {
        bool lbBlocked = fIsMenuOrModalOpen() || mbLaserOverUi || fIsQuickWheelOpen()
            || (miWheelClosedFrame == Time.frameCount)
            || !UWGameRun.IsWorldRunning
            || IsCombatModeActive || fHasCursorItem() || UWModernUi.IsSpellWaiting
            || (UWControlScheme.Shared != null && UWControlScheme.Shared.IsWorldInputBlocked);

        bool lbActiveHandLeft = !mbRightHandActive;
        bool lbPressedNow = fReadTrigger(lbActiveHandLeft);

        if (lbBlocked)
        {
            mbPrevWorldInteractTrigger = lbPressedNow;
            mOWorldInteract.Cancel();
            return;
        }

        bool lbWentDown = lbPressedNow && !mbPrevWorldInteractTrigger;
        bool lbWentUp = !lbPressedNow && mbPrevWorldInteractTrigger;
        mbPrevWorldInteractTrigger = lbPressedNow;

        if (!mOWorldInteract.IsPressed)
        {
            if (lbWentDown)
            {
                // If a tool/key/lockpick/pole is waiting for its world target, apply it immediately on press.
                if (fTryApplyWaitingUseOn())
                {
                    UWVrMode.SendHaptic(lbActiveHandLeft, 0.30f, 0.06f);
                    return;
                }

                mOWorldInteract.Press(Time.unscaledTime);
            }

            return;
        }

        switch (mOWorldInteract.Update(lbPressedNow, lbWentUp, Time.unscaledTime))
        {
            case UWDataImport.UWData.UWHoldTap.ResultEnum.Hold:
                fTriggerWorldInteract(true);
                UWVrMode.SendHaptic(lbActiveHandLeft, 0.38f, 0.08f);
                break;

            case UWDataImport.UWData.UWHoldTap.ResultEnum.Tap:
                fTriggerWorldInteract(false);
                UWVrMode.SendHaptic(lbActiveHandLeft, 0.24f, 0.05f);
                break;
        }
    }

    private static bool fHasCursorItem()
    {
        if (UWGameRun.IsSecondGame)
            return UWSessionControllerUw2.Current.Inventory != null
                && UWSessionControllerUw2.Current.Inventory.CursorItem != null;

        return UWScene.Interaction != null && UWScene.Interaction.Inventory != null
            && UWScene.Interaction.Inventory.CursorItem != null;
    }

    private static UWEntityInfo fResolveWorldTarget(UWEntityInfo pOFrontmost, UWEntityInfo pOPickable)
    {
        UWEntityInfo lOTarget = pOFrontmost != null && !Interaction.IsGeometryEntity(pOFrontmost)
            ? pOFrontmost
            : pOPickable;

        if (lOTarget == null || Interaction.IsGeometryEntity(lOTarget) || lOTarget.ObjectData == null)
            return null;

        int liId = lOTarget.ObjectData.ID;

        if (UWModernWorldInput.HidesFromCrosshair(liId) || UWModernWorldInput.IsWallPanel(liId))
            return null;

        return lOTarget;
    }

    private static bool fIsWaitingUseOn()
    {
        if (UWModernBags.Instance != null && UWModernBags.Instance.IsUsing)
            return true;

        return UWPlayerUseOn.Current.IsWaiting;
    }

    private static bool fTryApplyWaitingUseOn()
    {
        if (UWModernBags.Instance != null && UWModernBags.Instance.IsUsing)
            return UWModernBags.Instance.TryApplyUseOnWorld();

        if (UWGameRun.IsSecondGame && UWAttackUw2.Current != null && UWAttackUw2.Current.ApplyWaitingUseOn())
            return true;

        return false;
    }

    // ------------------------------------------------- Analog Hand Pose Readers

    /// <summary>Analog index trigger curl (0..1) for smooth finger animation on the pixelated VR hand.</summary>
    public float GetTriggerCurl(bool pbLeft)
    {
        float lfVal = 0f;
        InputAction lOAxis = pbLeft ? mOLeftTriggerValue : mORightTriggerValue;

        if (lOAxis != null)
            lfVal = Mathf.Clamp01(lOAxis.ReadValue<float>());

        if (lfVal <= 0.001f)
        {
            UnityEngine.XR.InputDevice lODevice = InputDevices.GetDeviceAtXRNode(pbLeft ? XRNode.LeftHand : XRNode.RightHand);

            if (lODevice.isValid && lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out float lfXrVal))
                lfVal = Mathf.Clamp01(lfXrVal);
        }

        if (lfVal <= 0.001f && fReadTrigger(pbLeft))
            lfVal = 1f;

        return lfVal;
    }

    /// <summary>Analog grip curl (0..1) for smooth middle/ring/pinky animation on the pixelated VR hand.</summary>
    public float GetGripCurl(bool pbLeft)
    {
        float lfVal = 0f;
        InputAction lOAxis = pbLeft ? mOLeftGripValue : mORightGripValue;

        if (lOAxis != null)
            lfVal = Mathf.Clamp01(lOAxis.ReadValue<float>());

        if (lfVal <= 0.001f)
        {
            UnityEngine.XR.InputDevice lODevice = InputDevices.GetDeviceAtXRNode(pbLeft ? XRNode.LeftHand : XRNode.RightHand);

            if (lODevice.isValid && lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.grip, out float lfXrVal))
                lfVal = Mathf.Clamp01(lfXrVal);
        }

        if (lfVal <= 0.001f && fReadGrip(pbLeft))
            lfVal = 1f;

        return lfVal;
    }

    /// <summary>Thumb curl (0..1): 1 on face/stick press, 0.55 on capacitive touch or stick tilt, 0 relaxed.</summary>
    public float GetThumbCurl(bool pbLeft)
    {
        InputAction lOStickClick = pbLeft ? mOLeftStickClick : mORightStickClick;

        if (fReadPrimary(pbLeft) || fReadSecondary(pbLeft) || (lOStickClick != null && lOStickClick.IsPressed()))
            return 1f;

        InputAction lOTouch = pbLeft ? mOLeftThumbTouch : mORightThumbTouch;

        if (lOTouch != null && lOTouch.IsPressed())
            return 0.55f;

        UnityEngine.XR.InputDevice lODevice = InputDevices.GetDeviceAtXRNode(pbLeft ? XRNode.LeftHand : XRNode.RightHand);

        if (lODevice.isValid)
        {
            if (lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryTouch, out bool lbP) && lbP)
                return 0.55f;

            if (lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryTouch, out bool lbS) && lbS)
                return 0.55f;

            if (lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxisTouch, out bool lbA) && lbA)
                return 0.55f;
        }

        Vector2 lOStick = fReadStick(pbLeft);

        if (lOStick.sqrMagnitude > 0.04f)
            return 0.45f;

        return 0f;
    }

    // ------------------------------------------------- OpenXR + XRNode input readers

    private Vector2 fReadStick(bool pbLeft)
    {
        InputAction lOAction = pbLeft ? mOLeftStick : mORightStick;
        Vector2 lOVal = lOAction != null ? lOAction.ReadValue<Vector2>() : Vector2.zero;

        if (lOVal.sqrMagnitude > 0.0001f)
            return lOVal;

        UnityEngine.XR.InputDevice lODevice = InputDevices.GetDeviceAtXRNode(pbLeft ? XRNode.LeftHand : XRNode.RightHand);

        if (lODevice.isValid && lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxis, out Vector2 lOXrVal))
            return lOXrVal;

        return Vector2.zero;
    }

    private bool fReadTrigger(bool pbLeft)
    {
        InputAction lOAction = pbLeft ? mOLeftTrigger : mORightTrigger;

        if (lOAction != null && lOAction.IsPressed())
            return true;

        UnityEngine.XR.InputDevice lODevice = InputDevices.GetDeviceAtXRNode(pbLeft ? XRNode.LeftHand : XRNode.RightHand);

        if (!lODevice.isValid)
            return false;

        if (lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bool lbBtn) && lbBtn)
            return true;

        if (lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out float lfVal) && lfVal >= 0.55f)
            return true;

        return false;
    }

    private bool fReadGrip(bool pbLeft)
    {
        InputAction lOAction = pbLeft ? mOLeftGrip : mORightGrip;

        if (lOAction != null && lOAction.IsPressed())
            return true;

        UnityEngine.XR.InputDevice lODevice = InputDevices.GetDeviceAtXRNode(pbLeft ? XRNode.LeftHand : XRNode.RightHand);

        if (!lODevice.isValid)
            return false;

        if (lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.gripButton, out bool lbBtn) && lbBtn)
            return true;

        if (lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.grip, out float lfVal) && lfVal >= 0.55f)
            return true;

        return false;
    }

    private bool fReadPrimary(bool pbLeft)
    {
        InputAction lOAction = pbLeft ? mOLeftPrimary : mORightPrimary;

        if (lOAction != null && lOAction.IsPressed())
            return true;

        UnityEngine.XR.InputDevice lODevice = InputDevices.GetDeviceAtXRNode(pbLeft ? XRNode.LeftHand : XRNode.RightHand);

        return lODevice.isValid && lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool lbBtn) && lbBtn;
    }

    private bool fReadSecondary(bool pbLeft)
    {
        InputAction lOAction = pbLeft ? mOLeftSecondary : mORightSecondary;

        if (lOAction != null && lOAction.IsPressed())
            return true;

        UnityEngine.XR.InputDevice lODevice = InputDevices.GetDeviceAtXRNode(pbLeft ? XRNode.LeftHand : XRNode.RightHand);

        return lODevice.isValid && lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool lbBtn) && lbBtn;
    }

    private bool fReadMenu(bool pbLeft)
    {
        InputAction lOAction = pbLeft ? mOLeftMenu : null;

        if (lOAction != null && lOAction.IsPressed())
            return true;

        UnityEngine.XR.InputDevice lODevice = InputDevices.GetDeviceAtXRNode(pbLeft ? XRNode.LeftHand : XRNode.RightHand);

        return lODevice.isValid && lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.menuButton, out bool lbBtn) && lbBtn;
    }

    private bool fReadStickClick(bool pbLeft)
    {
        InputAction lOAction = pbLeft ? mOLeftStickClick : mORightStickClick;

        if (lOAction != null && lOAction.IsPressed())
            return true;

        UnityEngine.XR.InputDevice lODevice = InputDevices.GetDeviceAtXRNode(pbLeft ? XRNode.LeftHand : XRNode.RightHand);

        return lODevice.isValid && lODevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxisClick, out bool lbBtn) && lbBtn;
    }

    private void fTriggerWorldInteract(bool pbDirectUse)
    {
        if (!mbHasAimRay || !UWGameRun.IsWorldRunning)
            return;

        if (UWControlScheme.Shared != null && UWControlScheme.Shared.IsWorldInputBlocked)
            return;

        if (UWGameRun.IsSecondGame)
        {
            if (UWWorldViewUw2.Current != null)
                UWWorldViewUw2.Current.ModernInteract(pbDirectUse);

            return;
        }

        Interaction lOInteraction = UWScene.Interaction;

        if (lOInteraction == null)
            return;

        lOInteraction.ModernInteract(pbDirectUse);
    }

    private void fTriggerWorldLook()
    {
        if (!mbHasAimRay || !UWGameRun.IsWorldRunning)
            return;

        if (UWControlScheme.Shared != null && UWControlScheme.Shared.IsWorldInputBlocked)
            return;

        if (UWGameRun.IsSecondGame)
        {
            if (UWWorldViewUw2.Current != null)
                UWWorldViewUw2.Current.ModernLook();
        }
        else if (UWScene.Interaction != null)
        {
            UWScene.Interaction.ModernLook();
        }

        UWVrMode.SendHaptic(false, 0.15f, 0.04f);
    }
}
