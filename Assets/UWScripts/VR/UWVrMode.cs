using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Central runtime facade for VR mode (used by UW_VR.unity).
/// When no UWVrRig is active in the scene (such as in the classic UW.unity scene),
/// IsActive is false and every hook in the rest of the codebase becomes a no-op.
/// </summary>
public static class UWVrMode
{
    public static UWVrRig CurrentRig { get; internal set; }

    public static UWVrUiRig UiRig { get; internal set; }

    public static UWVrInput Input { get; internal set; }

    public static UWVrMessageScroll MessageScroll { get; internal set; }

    public static UWVrRuneTablet RuneTablet { get; internal set; }

    public static UWVrInventoryBoard InventoryBoard { get; internal set; }

    public static UWVrQuickWheel QuickWheel { get; internal set; }

    public static UWVrQuestSetupScreen QuestSetupScreen { get; internal set; }

    /// <summary>True only while a UWVrRig is active in the current scene.</summary>
    public static bool IsActive => CurrentRig != null && CurrentRig.isActiveAndEnabled;

    /// <summary>True when the VR laser pointer currently supplies a virtual screen position on the VR UI quad.</summary>
    public static bool HasPointerPosition => IsActive && Input != null && Input.HasUiPointerPosition;

    /// <summary>Current virtual screen position (in Screen.width x Screen.height pixel space, y up) driven by the VR laser.</summary>
    public static Vector2 PointerPosition => Input != null ? Input.UiPointerPosition : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

    /// <summary>True when the VR laser is currently hovering an interactive UI panel or a fullscreen menu.</summary>
    public static bool IsLaserOverUi => IsActive && Input != null && Input.IsLaserOverUi;

    /// <summary>True when combat mode is active in the current game (UW1 or UW2).</summary>
    public static bool IsCombatModeActive => IsActive && Input != null && Input.IsCombatModeActive;

    /// <summary>True when the player character's dominant weapon hand is the left hand.</summary>
    public static bool IsWeaponHandLeft => IsActive && Input != null && Input.IsWeaponHandLeft;

    /// <summary>True while the VR combat attack trigger is held down (not over UI).</summary>
    public static bool IsCombatAttackHeld => IsActive && Input != null && Input.IsCombatAttackHeld;

    /// <summary>True on the frame the VR combat attack trigger was pressed (not over UI).</summary>
    public static bool WasCombatAttackPressedThisFrame => IsActive && Input != null && Input.WasCombatAttackPressedThisFrame;

    /// <summary>True on the frame the VR combat attack trigger was released.</summary>
    public static bool WasCombatAttackReleasedThisFrame => IsActive && Input != null && Input.WasCombatAttackReleasedThisFrame;

    /// <summary>Offscreen orthographic UI camera rendering all VR canvases, or null when VR is inactive.</summary>
    public static Camera UiCamera => IsActive && UiRig != null ? UiRig.UiCamera : null;

    /// <summary>Currently selected gameplay VR UI mode (OriginalOverlay, InProgress, or Blank).</summary>
    public static UWVrUiRig.UiModeEnum UiMode => IsActive && UiRig != null ? UiRig.UiMode : UWVrUiRig.UiModeEnum.OriginalOverlay;

    /// <summary>True when VR is in the InProgress gameplay UI state and no modal/bags overlay is covering it.</summary>
    public static bool IsInProgressUiActive => IsActive && UiRig != null && UiRig.IsInProgressUiActive;

    /// <summary>
    /// Discrete menu navigation step this frame from VR thumbsticks (-1 = up/previous, +1 = down/next, 0 = none).
    /// Works independently of OS desktop window focus.
    /// </summary>
    public static int MenuStepThisFrame => IsActive && Input != null ? Input.MenuStepThisFrame : 0;

    /// <summary>
    /// Returns true once on the frame the user pressed VR UI Confirm (Active Hand Trigger or Right A),
    /// consuming the edge so a click that opens a new screen cannot also trigger the next screen.
    /// </summary>
    public static bool WasUiConfirmPressedThisFrame()
    {
        return IsActive && Input != null && Input.ConsumeUiConfirm();
    }

    /// <summary>Returns true once on the frame the user pressed VR UI Back (Right B), consuming the edge.</summary>
    public static bool WasUiBackPressedThisFrame()
    {
        return IsActive && Input != null && Input.ConsumeUiBack();
    }

    /// <summary>Moves the VR virtual pointer onto a specific menu entry (called by UWPadEntryStepper).</summary>
    public static void SetMenuPointerPosition(Vector2 pOScreenPos)
    {
        if (IsActive && Input != null)
            Input.SetMenuPointerPosition(pOScreenPos);
    }

    /// <summary>2D thumbstick vector (left or right stick) for navigating UWLetterGrid in VR.</summary>
    public static Vector2 GetLetterGridStick()
    {
        return IsActive && Input != null ? Input.LetterGridStick : Vector2.zero;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void fReset()
    {
        CurrentRig = null;
        UiRig = null;
        Input = null;
        MessageScroll = null;
        RuneTablet = null;
        InventoryBoard = null;
        QuickWheel = null;
        QuestSetupScreen = null;
    }

    /// <summary>
    /// Returns the world-space aiming ray from the active VR controller laser (or HMD center fallback).
    /// Returns false when VR mode is not active.
    /// </summary>
    public static bool TryGetWorldAimRay(out Ray pORay)
    {
        if (!IsActive)
        {
            pORay = default;
            return false;
        }

        if (Input != null && Input.TryGetAimRay(out pORay))
            return true;

        Camera lOCam = Camera.main;

        if (lOCam != null)
        {
            pORay = new Ray(lOCam.transform.position, lOCam.transform.forward);
            return true;
        }

        pORay = default;
        return false;
    }

    /// <summary>
    /// Returns the world-space forward ray from the VR HMD camera (for flat-screen-style HMD-aimed combat).
    /// Returns false when VR mode is not active.
    /// </summary>
    public static bool TryGetHmdAimRay(out Ray pORay)
    {
        if (!IsActive)
        {
            pORay = default;
            return false;
        }

        Camera lOCam = CurrentRig != null && CurrentRig.XrCamera != null ? CurrentRig.XrCamera : Camera.main;

        if (lOCam != null)
        {
            pORay = new Ray(lOCam.transform.position, lOCam.transform.forward);
            return true;
        }

        pORay = default;
        return false;
    }

    /// <summary>Sends a short haptic pulse to the specified VR controller (safe no-op outside VR).</summary>
    public static void SendHaptic(bool pbLeft, float pfAmplitude, float pfDuration)
    {
        if (!IsActive)
            return;

        InputDevice lODevice = InputDevices.GetDeviceAtXRNode(pbLeft ? XRNode.LeftHand : XRNode.RightHand);

        if (!lODevice.isValid)
            return;

        if (lODevice.TryGetHapticCapabilities(out HapticCapabilities lOCaps) && lOCaps.supportsImpulse)
            lODevice.SendHapticImpulse(0u, Mathf.Clamp01(pfAmplitude), Mathf.Max(0.01f, pfDuration));
    }

    /// <summary>Sends a short haptic pulse to the player's dominant weapon hand.</summary>
    public static void SendWeaponHaptic(float pfAmplitude, float pfDuration)
    {
        if (!IsActive)
            return;

        SendHaptic(IsWeaponHandLeft, pfAmplitude, pfDuration);
    }

    /// <summary>
    /// Routes a newly created uGUI Canvas into the VR offscreen UI camera when VR mode is active.
    /// Safe to call from UWUiKit / UWScreenUi / UWSleepUw2 even in flat-screen mode (no-op when inactive).
    /// </summary>
    public static void RegisterCanvas(Canvas pOCanvas)
    {
        if (!IsActive || pOCanvas == null)
            return;

        if (UiRig != null)
            UiRig.AttachCanvas(pOCanvas);
    }

    /// <summary>
    /// Returns head-relative VR locomotion input (x = strafe, y = forward) in body-local space
    /// so UWPlayerInput feeds it directly into the engine-free motion core.
    /// </summary>
    public static Vector2 GetMoveInput()
    {
        return IsActive && Input != null ? Input.BodyLocalMove : Vector2.zero;
    }

    /// <summary>True on the frame the VR jump button was pressed.</summary>
    public static bool WasJumpPressedThisFrame()
    {
        return IsActive && Input != null && Input.JumpPressedThisFrame;
    }

    /// <summary>Vertical hover/fly input (-1 to 1) from VR right stick while levitating/flying.</summary>
    public static float GetHoverInput()
    {
        return IsActive && Input != null ? Input.HoverInput : 0f;
    }

    /// <summary>Passes gentle vertical swim sink offset (in world units) to the VR rig without touching HMD rotation.</summary>
    public static void SetSwimOffset(float pfWorldUnits)
    {
        if (IsActive && CurrentRig != null)
            CurrentRig.SetSwimOffset(pfWorldUnits);
    }
}
