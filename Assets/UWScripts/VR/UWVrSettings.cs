using System;
using UnityEngine;

/// <summary>
/// Persisted VR comfort and interface preferences stored in PlayerPrefs (separate from upstream
/// UWUserSettings so flat-screen settings and future upstream merges stay completely untouched).
///
/// Read live by UWVrInput, UWVrRig, UWVrUiRig, and UWVrComfortVignette, and edited from both the
/// Setup Menu bar ("VR" dialog) and the in-dungeon VR Satchel Board ("VR" tab).
/// </summary>
public static class UWVrSettings
{
    public enum MoveDirectionEnum
    {
        /// <summary>Forward on the left stick walks where your head (HMD) is looking.</summary>
        Head = 0,

        /// <summary>Forward on the left stick walks where your left controller is pointing.</summary>
        LeftHand = 1
    }

    public enum VignetteStrengthEnum
    {
        Off = 0,
        Light = 1,
        Medium = 2,
        Strong = 3
    }

    public static readonly float[] SnapAngleChoices = { 30f, 45f, 60f };

    public const float MinSmoothTurnSpeed = 60f;
    public const float MaxSmoothTurnSpeed = 180f;
    public const float SmoothTurnStep = 15f;

    public const float MinHeightOffsetMeters = -0.40f;
    public const float MaxHeightOffsetMeters = 0.40f;
    public const float HeightOffsetStepMeters = 0.05f;

    private const string KeySnapTurn = "UWVr_SnapTurn";
    private const string KeySnapTurnDegrees = "UWVr_SnapTurnDeg";
    private const string KeySmoothTurnSpeed = "UWVr_SmoothTurnSpeed";
    private const string KeyMoveDirection = "UWVr_MoveDir";
    private const string KeyHeightOffset = "UWVr_HeightOffsetM";
    private const string KeyVignette = "UWVr_Vignette";
    private const string KeyUiMode = "UWVr_UiMode";

    private static bool msLoaded;
    private static bool msSnapTurn = true;
    private static float msSnapTurnDegrees = 45f;
    private static float msSmoothTurnSpeed = 120f;
    private static MoveDirectionEnum meMoveDirection = MoveDirectionEnum.Head;
    private static float msHeightOffsetMeters;
    private static VignetteStrengthEnum meVignette = VignetteStrengthEnum.Off;
    private static UWVrUiRig.UiModeEnum meUiMode = UWVrUiRig.UiModeEnum.InProgress;

    /// <summary>Raised whenever any VR comfort setting changes.</summary>
    public static event Action OnChanged;

    public static bool SnapTurn
    {
        get { fEnsureLoaded(); return msSnapTurn; }
        set
        {
            fEnsureLoaded();

            if (msSnapTurn == value)
                return;

            msSnapTurn = value;
            PlayerPrefs.SetInt(KeySnapTurn, value ? 1 : 0);
            PlayerPrefs.Save();
            OnChanged?.Invoke();
        }
    }

    public static float SnapTurnDegrees
    {
        get { fEnsureLoaded(); return msSnapTurnDegrees; }
        set
        {
            fEnsureLoaded();
            float lfClamped = fNearestSnapAngle(value);

            if (Mathf.Approximately(msSnapTurnDegrees, lfClamped))
                return;

            msSnapTurnDegrees = lfClamped;
            PlayerPrefs.SetFloat(KeySnapTurnDegrees, lfClamped);
            PlayerPrefs.Save();
            OnChanged?.Invoke();
        }
    }

    public static float SmoothTurnSpeed
    {
        get { fEnsureLoaded(); return msSmoothTurnSpeed; }
        set
        {
            fEnsureLoaded();
            float lfClamped = Mathf.Clamp(Mathf.Round(value / 5f) * 5f, MinSmoothTurnSpeed, MaxSmoothTurnSpeed);

            if (Mathf.Approximately(msSmoothTurnSpeed, lfClamped))
                return;

            msSmoothTurnSpeed = lfClamped;
            PlayerPrefs.SetFloat(KeySmoothTurnSpeed, lfClamped);
            PlayerPrefs.Save();
            OnChanged?.Invoke();
        }
    }

    public static MoveDirectionEnum MoveDirection
    {
        get { fEnsureLoaded(); return meMoveDirection; }
        set
        {
            fEnsureLoaded();
            MoveDirectionEnum leValid = value == MoveDirectionEnum.LeftHand ? MoveDirectionEnum.LeftHand : MoveDirectionEnum.Head;

            if (meMoveDirection == leValid)
                return;

            meMoveDirection = leValid;
            PlayerPrefs.SetInt(KeyMoveDirection, (int)leValid);
            PlayerPrefs.Save();
            OnChanged?.Invoke();
        }
    }

    public static float HeightOffsetMeters
    {
        get { fEnsureLoaded(); return msHeightOffsetMeters; }
        set
        {
            fEnsureLoaded();
            float lfRounded = Mathf.Round(value / HeightOffsetStepMeters) * HeightOffsetStepMeters;
            float lfClamped = Mathf.Clamp(lfRounded, MinHeightOffsetMeters, MaxHeightOffsetMeters);

            if (Mathf.Abs(lfClamped) < 0.001f)
                lfClamped = 0f;

            if (Mathf.Approximately(msHeightOffsetMeters, lfClamped))
                return;

            msHeightOffsetMeters = lfClamped;
            PlayerPrefs.SetFloat(KeyHeightOffset, lfClamped);
            PlayerPrefs.Save();
            OnChanged?.Invoke();
        }
    }

    public static VignetteStrengthEnum VignetteStrength
    {
        get { fEnsureLoaded(); return meVignette; }
        set
        {
            fEnsureLoaded();
            VignetteStrengthEnum leValid = (VignetteStrengthEnum)Mathf.Clamp((int)value, 0, 3);

            if (meVignette == leValid)
                return;

            meVignette = leValid;
            PlayerPrefs.SetInt(KeyVignette, (int)leValid);
            PlayerPrefs.Save();
            OnChanged?.Invoke();
        }
    }

    public static UWVrUiRig.UiModeEnum UiMode
    {
        get { fEnsureLoaded(); return meUiMode; }
        set
        {
            fEnsureLoaded();
            int liRaw = (int)value;
            UWVrUiRig.UiModeEnum leValid = (liRaw >= 0 && liRaw <= 2) ? value : UWVrUiRig.UiModeEnum.InProgress;

            if (meUiMode == leValid)
                return;

            meUiMode = leValid;
            PlayerPrefs.SetInt(KeyUiMode, (int)leValid);
            PlayerPrefs.Save();
            OnChanged?.Invoke();
        }
    }

    public static void ResetDefaults()
    {
        msLoaded = true;
        msSnapTurn = true;
        msSnapTurnDegrees = 45f;
        msSmoothTurnSpeed = 120f;
        meMoveDirection = MoveDirectionEnum.Head;
        msHeightOffsetMeters = 0f;
        meVignette = VignetteStrengthEnum.Off;
        meUiMode = UWVrUiRig.UiModeEnum.InProgress;

        PlayerPrefs.SetInt(KeySnapTurn, 1);
        PlayerPrefs.SetFloat(KeySnapTurnDegrees, msSnapTurnDegrees);
        PlayerPrefs.SetFloat(KeySmoothTurnSpeed, msSmoothTurnSpeed);
        PlayerPrefs.SetInt(KeyMoveDirection, (int)meMoveDirection);
        PlayerPrefs.SetFloat(KeyHeightOffset, msHeightOffsetMeters);
        PlayerPrefs.SetInt(KeyVignette, (int)meVignette);
        PlayerPrefs.SetInt(KeyUiMode, (int)meUiMode);
        PlayerPrefs.Save();

        if (UWVrMode.UiRig != null && UWVrMode.UiRig.UiMode != meUiMode)
            UWVrMode.UiRig.SetUiMode(meUiMode, pbNotify: true);

        OnChanged?.Invoke();
    }

    public static int SnapAngleIndex()
    {
        float lfCur = SnapTurnDegrees;

        for (int i = 0; i < SnapAngleChoices.Length; i++)
        {
            if (Mathf.Abs(SnapAngleChoices[i] - lfCur) < 1f)
                return i;
        }

        return 1;
    }

    public static void CycleSnapAngle()
    {
        int liNext = (SnapAngleIndex() + 1) % SnapAngleChoices.Length;
        SnapTurnDegrees = SnapAngleChoices[liNext];
    }

    public static void CycleVignette()
    {
        int liNext = ((int)VignetteStrength + 1) % 4;
        VignetteStrength = (VignetteStrengthEnum)liNext;
    }

    public static void CycleUiMode()
    {
        UWVrUiRig.UiModeEnum leNext;

        switch (UiMode)
        {
            case UWVrUiRig.UiModeEnum.InProgress:
                leNext = UWVrUiRig.UiModeEnum.OriginalOverlay;
                break;
            case UWVrUiRig.UiModeEnum.OriginalOverlay:
                leNext = UWVrUiRig.UiModeEnum.Blank;
                break;
            default:
                leNext = UWVrUiRig.UiModeEnum.InProgress;
                break;
        }

        ApplyUiMode(leNext);
    }

    public static void ApplyUiMode(UWVrUiRig.UiModeEnum peMode)
    {
        UiMode = peMode;

        if (UWVrMode.UiRig != null && UWVrMode.UiRig.UiMode != peMode)
            UWVrMode.UiRig.SetUiMode(peMode, pbNotify: true);
    }

    public static string GetMoveDirectionLabel(MoveDirectionEnum peDir)
    {
        return peDir == MoveDirectionEnum.LeftHand ? "Left Hand" : "Head";
    }

    public static string GetVignetteLabel(VignetteStrengthEnum peStrength)
    {
        switch (peStrength)
        {
            case VignetteStrengthEnum.Light: return "Light";
            case VignetteStrengthEnum.Medium: return "Medium";
            case VignetteStrengthEnum.Strong: return "Strong";
            default: return "Off";
        }
    }

    public static string FormatHeightOffset(float pfMeters)
    {
        int liCm = Mathf.RoundToInt(pfMeters * 100f);

        if (liCm == 0)
            return "0 cm";

        return (liCm > 0 ? "+" : "") + liCm + " cm";
    }

    private static void fEnsureLoaded()
    {
        if (msLoaded)
            return;

        msLoaded = true;
        msSnapTurn = PlayerPrefs.GetInt(KeySnapTurn, 1) != 0;
        msSnapTurnDegrees = fNearestSnapAngle(PlayerPrefs.GetFloat(KeySnapTurnDegrees, 45f));
        msSmoothTurnSpeed = Mathf.Clamp(PlayerPrefs.GetFloat(KeySmoothTurnSpeed, 120f), MinSmoothTurnSpeed, MaxSmoothTurnSpeed);

        int liMoveDir = PlayerPrefs.GetInt(KeyMoveDirection, (int)MoveDirectionEnum.Head);
        meMoveDirection = liMoveDir == (int)MoveDirectionEnum.LeftHand ? MoveDirectionEnum.LeftHand : MoveDirectionEnum.Head;

        msHeightOffsetMeters = Mathf.Clamp(PlayerPrefs.GetFloat(KeyHeightOffset, 0f), MinHeightOffsetMeters, MaxHeightOffsetMeters);

        int liVignette = Mathf.Clamp(PlayerPrefs.GetInt(KeyVignette, (int)VignetteStrengthEnum.Off), 0, 3);
        meVignette = (VignetteStrengthEnum)liVignette;

        int liUiMode = PlayerPrefs.GetInt(KeyUiMode, (int)UWVrUiRig.UiModeEnum.InProgress);

        if (liUiMode >= 0 && liUiMode <= 2)
            meUiMode = (UWVrUiRig.UiModeEnum)liUiMode;
        else
            meUiMode = UWVrUiRig.UiModeEnum.InProgress;
    }

    private static float fNearestSnapAngle(float pfDegrees)
    {
        float lfBest = SnapAngleChoices[0];
        float lfBestDist = Mathf.Abs(pfDegrees - lfBest);

        for (int i = 1; i < SnapAngleChoices.Length; i++)
        {
            float lfDist = Mathf.Abs(pfDegrees - SnapAngleChoices[i]);

            if (lfDist < lfBestDist)
            {
                lfBestDist = lfDist;
                lfBest = SnapAngleChoices[i];
            }
        }

        return lfBest;
    }
}
