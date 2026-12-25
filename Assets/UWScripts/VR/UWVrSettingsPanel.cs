using System;
using UnityEngine;
using UWDataImport.UWData;

/// <summary>
/// Renders the VR Comfort & Settings button and dialog inside UWSetupMenu using IUWRows,
/// keeping upstream UWSetupMenu.cs edits minimal while exposing all persisted UWVrSettings
/// options from the top setup bar (Left Menu) on both the main menu and pause menu.
/// </summary>
public static class UWVrSettingsPanel
{
    private static readonly string[] TurnModeChoices = { "Snap Turn", "Smooth Turn" };
    private static readonly string[] SnapAngleLabels = { "30°", "45°", "60°" };
    private static readonly string[] MoveDirChoices = { "Head", "Left Hand" };
    private static readonly string[] VignetteChoices = { "Off", "Light", "Medium", "Strong" };
    private static readonly string[] UiModeChoices = { "VR UI", "Original Overlay", "Blank" };

    private static readonly UWChoiceColumns ChoiceColumns = new UWChoiceColumns(0f, 175f, 185f, 185f);
    private static readonly UWSliderColumns SliderColumns = new UWSliderColumns(0f, 175f, 185f, 345f, 155f, 88f, 88f);

    private static readonly Func<float, string> FormatTurnSpeed = pfValue => Mathf.RoundToInt(pfValue) + "°/s";
    private static readonly Func<float, string> FormatHeight = pfValue => UWVrSettings.FormatHeightOffset(pfValue);

    /// <summary>Draws the "VR" item on the top setup bar when VR mode is active.</summary>
    public static bool DrawBarButton(IUWRows pORows, float pfWidth, ref float pfLeft, ref float pfBarRowTop, float pfBarHeight, bool pbOpen)
    {
        const string lsText = "VR";
        float lfWidth = pORows.FitWidth(lsText, 64f);

        if (pfLeft + lfWidth > pfWidth && pfLeft > 8f)
        {
            pfLeft = 8f;
            pfBarRowTop += pfBarHeight;
        }

        Rect lORect = new Rect(pfLeft, pfBarRowTop, lfWidth, pfBarHeight);
        pfLeft = lORect.xMax;
        return pORows.BarItem(lORect, lsText, pbOpen);
    }

    /// <summary>Draws the VR Comfort & Settings dialog. Returns true when Done is clicked.</summary>
    public static bool Draw(IUWRows pORows, float pfScreenWidth, float pfBarBottom)
    {
        const float lfDialogW = 660f;
        const float lfDialogH = 472f;
        float lfTop = Mathf.Max(pfBarBottom + 18f, 64f);
        Rect lODialog = pORows.Dialog(pfScreenWidth, lfDialogW, lfTop, lfDialogH);

        float lfLeft = lODialog.x + 20f;
        float lfInner = lODialog.width - 40f;
        float lfY = lODialog.y + 16f;

        pORows.Title(new Rect(lfLeft, lfY, lfInner, 28f), "VR Comfort & Settings");
        lfY += 30f;

        lfY += pORows.Hint(lfLeft, lfY, lfInner,
            "All changes take effect immediately and are saved for future VR sessions. Also available in the Satchel Board (VR tab).") + 10f;

        // 1. Turn Mode (Snap vs Smooth)
        int liTurnMode = UWVrSettings.SnapTurn ? 0 : 1;
        int liNewTurnMode = pORows.ChoiceRow(new Rect(lfLeft, lfY, lfInner, 28f), ChoiceColumns, "Turn Mode", TurnModeChoices, liTurnMode);

        if (liNewTurnMode >= 0 && liNewTurnMode != liTurnMode)
            UWVrSettings.SnapTurn = (liNewTurnMode == 0);

        lfY += 36f;

        // 2. Snap Angle (enabled in Snap mode)
        pORows.Enabled = UWVrSettings.SnapTurn;
        int liSnapIdx = UWVrSettings.SnapAngleIndex();
        int liNewSnapIdx = pORows.ChoiceRow(new Rect(lfLeft, lfY, lfInner, 28f), ChoiceColumns, "Snap Angle", SnapAngleLabels, liSnapIdx);

        if (liNewSnapIdx >= 0 && liNewSnapIdx != liSnapIdx && liNewSnapIdx < UWVrSettings.SnapAngleChoices.Length)
            UWVrSettings.SnapTurnDegrees = UWVrSettings.SnapAngleChoices[liNewSnapIdx];

        lfY += 36f;

        // 3. Smooth Turn Speed (enabled in Smooth mode)
        pORows.Enabled = !UWVrSettings.SnapTurn;
        float lfSpeed = UWVrSettings.SmoothTurnSpeed;
        float lfNewSpeed = pORows.Slider(new Rect(lfLeft, lfY, lfInner, 26f), SliderColumns, "Smooth Speed",
            lfSpeed, UWVrSettings.MinSmoothTurnSpeed, UWVrSettings.MaxSmoothTurnSpeed, UWVrSettings.SmoothTurnStep, true, FormatTurnSpeed);

        if (!Mathf.Approximately(lfNewSpeed, lfSpeed))
            UWVrSettings.SmoothTurnSpeed = lfNewSpeed;

        pORows.Enabled = true;
        lfY += 38f;

        // 4. Move Direction (Head vs Left Hand)
        int liMoveDir = (int)UWVrSettings.MoveDirection;
        int liNewMoveDir = pORows.ChoiceRow(new Rect(lfLeft, lfY, lfInner, 28f), ChoiceColumns, "Move Direction", MoveDirChoices, liMoveDir);

        if (liNewMoveDir >= 0 && liNewMoveDir != liMoveDir)
            UWVrSettings.MoveDirection = (UWVrSettings.MoveDirectionEnum)liNewMoveDir;

        lfY += 38f;

        // 5. Seated / Standing Height Offset
        float lfHeight = UWVrSettings.HeightOffsetMeters;
        float lfNewHeight = pORows.Slider(new Rect(lfLeft, lfY, lfInner, 26f), SliderColumns, "Height Offset",
            lfHeight, UWVrSettings.MinHeightOffsetMeters, UWVrSettings.MaxHeightOffsetMeters, UWVrSettings.HeightOffsetStepMeters, true, FormatHeight);

        if (!Mathf.Approximately(lfNewHeight, lfHeight))
            UWVrSettings.HeightOffsetMeters = lfNewHeight;

        lfY += 34f;

        // Recenter & Zero Height quick buttons
        float lfRecenterW = pORows.FitWidth("Recenter Pose", 145f);

        if (pORows.Action(new Rect(lfLeft + 185f, lfY, lfRecenterW, 28f), "Recenter Pose"))
        {
            if (UWVrMode.CurrentRig != null)
                UWVrMode.CurrentRig.Recenter();
        }

        pORows.Enabled = !Mathf.Approximately(UWVrSettings.HeightOffsetMeters, 0f);
        float lfZeroW = pORows.FitWidth("Zero Height", 115f);

        if (pORows.Action(new Rect(lfLeft + 195f + lfRecenterW, lfY, lfZeroW, 28f), "Zero Height"))
            UWVrSettings.HeightOffsetMeters = 0f;

        pORows.Enabled = true;
        lfY += 40f;

        // 6. Comfort Vignette
        int liVignette = (int)UWVrSettings.VignetteStrength;
        int liNewVignette = pORows.ChoiceRow(new Rect(lfLeft, lfY, lfInner, 28f), ChoiceColumns, "Comfort Vignette", VignetteChoices, liVignette);

        if (liNewVignette >= 0 && liNewVignette != liVignette)
            UWVrSettings.VignetteStrength = (UWVrSettings.VignetteStrengthEnum)liNewVignette;

        lfY += 38f;

        // 7. VR HUD Mode
        int liUiIdx = fUiModeToChoiceIndex(UWVrSettings.UiMode);
        int liNewUiIdx = pORows.ChoiceRow(new Rect(lfLeft, lfY, lfInner, 28f), ChoiceColumns, "VR HUD Mode", UiModeChoices, liUiIdx);

        if (liNewUiIdx >= 0 && liNewUiIdx != liUiIdx)
            UWVrSettings.ApplyUiMode(fChoiceIndexToUiMode(liNewUiIdx));

        // Bottom strip: Reset Defaults (left) & Done (right)
        float lfResetW = pORows.FitWidth("Reset Defaults", 150f);

        if (pORows.Action(new Rect(lfLeft, lODialog.yMax - 46f, lfResetW, 30f), "Reset Defaults"))
            UWVrSettings.ResetDefaults();

        return pORows.Done(lODialog);
    }

    private static int fUiModeToChoiceIndex(UWVrUiRig.UiModeEnum peMode)
    {
        switch (peMode)
        {
            case UWVrUiRig.UiModeEnum.InProgress: return 0;
            case UWVrUiRig.UiModeEnum.OriginalOverlay: return 1;
            case UWVrUiRig.UiModeEnum.Blank: return 2;
            default: return 0;
        }
    }

    private static UWVrUiRig.UiModeEnum fChoiceIndexToUiMode(int piIndex)
    {
        switch (piIndex)
        {
            case 0: return UWVrUiRig.UiModeEnum.InProgress;
            case 1: return UWVrUiRig.UiModeEnum.OriginalOverlay;
            case 2: return UWVrUiRig.UiModeEnum.Blank;
            default: return UWVrUiRig.UiModeEnum.InProgress;
        }
    }
}
