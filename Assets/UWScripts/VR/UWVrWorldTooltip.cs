using UnityEngine;
using UnityEngine.UI;
using UWDataImport;
using UWDataImport.UWData;

/// <summary>
/// Compact diegetic world-space hover tooltip anchored near the VR laser hit point when aiming at
/// interactive dungeon objects, doors, switches, containers, or creatures (UW1 and UW2).
///
/// Displays the target name (respecting hidden secret doors and disguised bridges), the primary
/// Right B action verb (Pick up / Open / Close / Unlock / Talk / Use / Use-on-target), authentic
/// reach status from UWReachMeasure, and a thin hold-progress bar while holding B for Direct Use.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 20)]
public sealed class UWVrWorldTooltip : MonoBehaviour
{
    [Tooltip("Minimum stereo distance from the HMD in meters.")]
    [SerializeField]
    private float mfMinDistanceMeters = 0.35f;

    [Tooltip("Maximum stereo distance from the HMD in meters (caps size/depth on distant targets).")]
    [SerializeField]
    private float mfMaxDistanceMeters = 3.2f;

    [Tooltip("Angular scale of the tooltip (world meters per canvas pixel per meter of distance).")]
    [SerializeField]
    private float mfScalePerMeter = 0.00072f;

    private UWVrRig mORig;
    private GameObject mOCanvasGo;
    private RectTransform mOPanelRect;
    private Image mOBackground;
    private Image mOBorder;
    private Image mOHoldBarFill;
    private Text mONameText;
    private Text mOActionText;
    private Font mOFont;
    private Material mOOverlayMaterial;

    private UWEntityInfo mOLastHovered;
    private bool mbLastInReach;
    private float mfLastHapticTime;

    private const float CanvasWidth = 380f;
    private const float CanvasHeight = 94f;

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        fBuildCanvas();
    }

    private void OnDisable()
    {
        mOLastHovered = null;
        mbLastInReach = false;

        if (mOCanvasGo != null)
            mOCanvasGo.SetActive(false);
    }

    private void OnDestroy()
    {
        if (mOCanvasGo != null)
            Destroy(mOCanvasGo);

        if (mOOverlayMaterial != null)
            Destroy(mOOverlayMaterial);
    }

    private void LateUpdate()
    {
        if (mOCanvasGo == null)
            return;

        UWVrInput lOInput = UWVrMode.Input;

        if (!UWVrMode.IsActive || lOInput == null || !lOInput.IsLaserVisibleInWorld || !lOInput.HasWorldLaserHit)
        {
            fHide();
            return;
        }

        UWEntityInfo lOTarget = fResolveHoverTarget(lOInput.WorldLaserFrontmost, lOInput.WorldLaserPickable);

        if (lOTarget == null || lOTarget.ObjectData == null)
        {
            fHide();
            return;
        }

        DataImport lOData = UWScene.LevelLoader != null ? UWScene.LevelLoader.UWDataImporter : null;

        if (lOData == null)
        {
            fHide();
            return;
        }

        string lsName = UWModernWorldInput.CrosshairName(lOData, lOTarget);

        if (string.IsNullOrEmpty(lsName))
        {
            fHide();
            return;
        }

        fEnsureGameFont();

        fEvaluateActionAndReach(lOData, lOTarget, out string lsAction, out Color lOActionColor, out bool lbInReach);

        // Micro-haptic tick when sweeping onto a new in-reach interactive target.
        if ((lOTarget != mOLastHovered || (lbInReach && !mbLastInReach)) && lbInReach && Time.unscaledTime - mfLastHapticTime >= 0.08f)
        {
            bool lbLaserLeft = lOInput.IsActiveLaserHand(true);
            UWVrMode.SendHaptic(lbLaserLeft, 0.08f, 0.025f);
            mfLastHapticTime = Time.unscaledTime;
        }

        mOLastHovered = lOTarget;
        mbLastInReach = lbInReach;

        if (!mOCanvasGo.activeSelf)
            mOCanvasGo.SetActive(true);

        if (mONameText != null)
            mONameText.text = fCapitalize(lsName);

        if (mOActionText != null)
        {
            mOActionText.text = lsAction;
            mOActionText.color = lOActionColor;
        }

        if (mOBorder != null)
            mOBorder.color = new Color(lOActionColor.r, lOActionColor.g, lOActionColor.b, 0.55f);

        // Update Direct-Use hold progress bar when holding Right B.
        if (mOHoldBarFill != null)
        {
            float lfHold = lOInput.WorldInteractHoldProgress;
            bool lbShowHold = lfHold > 0f;
            mOHoldBarFill.enabled = lbShowHold;

            if (lbShowHold)
                mOHoldBarFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(lfHold), 1f);
        }

        fPositionTooltip(lOInput.WorldLaserHitPoint);
    }

    private void fHide()
    {
        mOLastHovered = null;
        mbLastInReach = false;

        if (mOCanvasGo != null && mOCanvasGo.activeSelf)
            mOCanvasGo.SetActive(false);
    }

    private void fPositionTooltip(Vector3 pOHitPoint)
    {
        Camera lOCam = mORig != null && mORig.XrCamera != null ? mORig.XrCamera : Camera.main;

        if (lOCam == null)
            return;

        float lfScale = mORig != null ? mORig.UnitsPerMeter : 25f;
        Vector3 lOEye = lOCam.transform.position;
        Vector3 lOToHit = pOHitPoint - lOEye;
        float lfRawMeters = lOToHit.magnitude / lfScale;
        Vector3 lODir = lOToHit.sqrMagnitude > 0.0001f ? lOToHit.normalized : lOCam.transform.forward;

        // Place slightly in front of the hit point toward the HMD so it never clips into walls/doors.
        float lfDistMeters = Mathf.Clamp(lfRawMeters - 0.14f, mfMinDistanceMeters, mfMaxDistanceMeters);
        float lfDistUnits = lfDistMeters * lfScale;

        Vector3 lOUpOffset = Vector3.up * (lfDistMeters * 0.055f * lfScale);
        mOCanvasGo.transform.position = lOEye + (lODir * lfDistUnits) + lOUpOffset;
        mOCanvasGo.transform.rotation = Quaternion.LookRotation(lODir, Vector3.up);

        float lfWorldScale = lfDistUnits * mfScalePerMeter;
        mOCanvasGo.transform.localScale = Vector3.one * lfWorldScale;
    }

    private static UWEntityInfo fResolveHoverTarget(UWEntityInfo pOFrontmost, UWEntityInfo pOPickable)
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

    private static void fEvaluateActionAndReach(
        DataImport pOData,
        UWEntityInfo pOTarget,
        out string psAction,
        out Color pOColor,
        out bool pbInReach)
    {
        Color lOColReady = new Color(0.55f, 0.96f, 0.62f, 1f);
        Color lOColTalk = new Color(0.52f, 0.88f, 1f, 1f);
        Color lOColGold = new Color(1f, 0.84f, 0.34f, 1f);
        Color lOColLocked = new Color(1f, 0.56f, 0.38f, 1f);
        Color lOColFar = new Color(0.88f, 0.72f, 0.44f, 0.92f);

        // 1. Check if a carried tool/key/lockpick/pole is waiting for its world target.
        UWObject lOUsingItem = null;

        if (UWModernBags.Instance != null && UWModernBags.Instance.IsUsing)
            lOUsingItem = UWModernBags.Instance.UsingItem;
        else if (UWGameRun.IsSecondGame && UWAttackUw2.Current != null)
            lOUsingItem = UWAttackUw2.Current.UseOnItem;

        bool lbUsingPole = lOUsingItem != null && (UWGameRun.IsSecondGame
            ? lOUsingItem.ID == UWToolRulesUw2.Pole
            : lOUsingItem.ID == UWObjectMechanics.PoleObjectId);

        UWReachMeasure.Result leReach = fMeasureReach(pOTarget, lbUsingPole);

        if (lOUsingItem != null)
        {
            pbInReach = leReach == UWReachMeasure.Result.Reached;
            string lsTool = UWText.ObjectName(pOData, lOUsingItem.ID, false, false, null);

            if (pbInReach)
            {
                psAction = string.IsNullOrEmpty(lsTool) ? "[Trigger] Use item here" : "[Trigger] Use " + lsTool;
                pOColor = lOColGold;
            }
            else
            {
                psAction = leReach == UWReachMeasure.Result.Blocked ? "Blocked  ·  [B] Look" : "Too far  ·  [B] Look";
                pOColor = lOColFar;
            }

            return;
        }

        // 2. Creatures and talking shrines/wisps can be talked to at sight distance.
        bool lbCreature = Interaction.IsCreatureEntity(pOTarget);
        int liId = pOTarget.ObjectData.ID;
        bool lbTalks = lbCreature
            || (!UWGameRun.IsSecondGame && UWClickRules.ThingAnswers(UWClickRules.TalkToThing(liId, pOTarget.IsChainedPrincess)))
            || (UWGameRun.IsSecondGame && UWTalkRulesUw2.IsWisp(pOTarget.ObjectData));

        if (lbTalks)
        {
            pbInReach = true;
            psAction = "[Trigger] Talk  ·  [B] Look";
            pOColor = lOColTalk;
            return;
        }

        // 3. Arm's-length reach check for items, doors, switches, and containers.
        pbInReach = leReach == UWReachMeasure.Result.Reached;

        if (!pbInReach)
        {
            psAction = leReach == UWReachMeasure.Result.Blocked ? "Blocked  ·  [B] Look" : "Too far  ·  [B] Look";
            pOColor = lOColFar;
            return;
        }

        // 4. Pickable items: Trigger tap picks up into pack, Trigger hold uses directly.
        if (pOTarget.CanBePickedUp)
        {
            psAction = "[Trigger] Pick up  ·  Hold: Use";
            pOColor = lOColReady;
            return;
        }

        // 5. Doors: show Open / Close / Unlock / Locked status.
        UWDoor lODoor = pOTarget.IsDoor ? pOTarget.GetComponentInParent<UWDoor>() : null;

        if (lODoor != null)
        {
            if (lODoor.IsClosed && lODoor.IsLocked)
            {
                bool lbHasKey = fHasKeyForDoor(lODoor);

                if (lbHasKey)
                {
                    psAction = "[Trigger] Unlock  ·  [B] Look";
                    pOColor = lOColGold;
                }
                else
                {
                    psAction = "[Trigger] Locked  ·  [B] Look";
                    pOColor = lOColLocked;
                }

                return;
            }

            psAction = lODoor.IsClosed ? "[Trigger] Open  ·  [B] Look" : "[Trigger] Close  ·  [B] Look";
            pOColor = lOColReady;
            return;
        }

        // 6. Everything else (levers, buttons, shrines, fountains, containers).
        psAction = "[Trigger] Use  ·  [B] Look";
        pOColor = lOColReady;
    }

    private static bool fHasKeyForDoor(UWDoor pODoor)
    {
        if (pODoor == null || !UWWorldUse.KeyUsedAutomatically)
            return false;

        if (UWGameRun.IsSecondGame)
        {
            return UWWorldViewUw2.Current != null && UWWorldViewUw2.Current.CrosshairLock(out int liKey) && liKey >= 0;
        }

        Interaction lOInteraction = UWScene.Interaction;

        if (lOInteraction == null || lOInteraction.Inventory == null)
            return false;

        return UWWorldUse.KeyAtHand(pODoor, lOInteraction.Inventory, UWScene.LevelLoader) != null;
    }

    private static UWReachMeasure.Result fMeasureReach(UWEntityInfo pOTarget, bool pbUsingPole)
    {
        UWLevelLoader lOLoader = UWScene.LevelLoader;
        Camera lOCam = Camera.main;

        if (lOLoader == null || lOCam == null || pOTarget == null)
            return UWReachMeasure.Result.Reached;

        Vector3 lOFeet = UWPlayerThrow.GetFeet(lOCam.transform);
        UWReachMeasure.TargetGrid(pOTarget, out int liTargetX, out int liTargetY, out int liTargetZ);

        bool lbTelekinesis = false;
        int liSwimLowering = 0;

        if (UWGameRun.IsSecondGame)
        {
            if (UWVitalsUw2.Current != null && UWVitalsUw2.Current.Vitals != null)
                lbTelekinesis = UWVitalsUw2.Current.Vitals.HasTelekinesis;

            liSwimLowering = UWReachMeasure.SwimLoweringUw2();
        }
        else if (UWScene.Character != null && UWScene.Character.Vitals != null)
        {
            lbTelekinesis = UWScene.Character.Vitals.HasTelekinesis;
        }

        int liDistSq = UWReachRules.GetDistanceSquared(pbUsingPole, lbTelekinesis);
        return UWReachMeasure.Measure(lOLoader, lOFeet, liTargetX, liTargetY, liTargetZ, liDistSq, pbUsingPole, liSwimLowering);
    }

    private void fEnsureGameFont()
    {
        Font lOGameFont = UWInterfaceFont.ModernOrInterface;

        if (lOGameFont == null || lOGameFont == mOFont)
            return;

        mOFont = lOGameFont;

        if (mONameText != null)
            mONameText.font = mOFont;

        if (mOActionText != null)
            mOActionText.font = mOFont;
    }

    private void fBuildCanvas()
    {
        mOFont = UWInterfaceFont.ModernOrInterface;

        if (mOFont == null)
            mOFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        mOCanvasGo = new GameObject("UW VR World Tooltip");
        mOCanvasGo.layer = 0; // Rendered directly in 3D stereo by XR Camera (not UWVrUiRig offscreen layer).

        // Overlay UI material (ZTest Always, Overlay queue) so the tooltip never clips behind doors,
        // walls, tables, or close objects in VR stereo.
        mOOverlayMaterial = new Material(Graphic.defaultGraphicMaterial);
        mOOverlayMaterial.name = "UWVrWorldTooltipOverlayMat";
        mOOverlayMaterial.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        mOOverlayMaterial.renderQueue = 4008;

        Canvas lOCanvas = mOCanvasGo.AddComponent<Canvas>();
        lOCanvas.renderMode = RenderMode.WorldSpace;
        lOCanvas.sortingOrder = 50;

        RectTransform lOCanvasRect = (RectTransform)mOCanvasGo.transform;
        lOCanvasRect.sizeDelta = new Vector2(CanvasWidth, CanvasHeight);

        // Outer border panel.
        GameObject lOBorderGo = new GameObject("Border");
        lOBorderGo.layer = 0;
        lOBorderGo.transform.SetParent(mOCanvasGo.transform, false);
        mOBorder = lOBorderGo.AddComponent<Image>();
        mOBorder.material = mOOverlayMaterial;
        mOBorder.color = new Color(0.55f, 0.96f, 0.62f, 0.55f);
        mOBorder.raycastTarget = false;
        fStretchFull(mOBorder.rectTransform);

        // Inner dark parchment-slate backdrop.
        GameObject lOBgGo = new GameObject("Background");
        lOBgGo.layer = 0;
        lOBgGo.transform.SetParent(lOBorderGo.transform, false);
        mOBackground = lOBgGo.AddComponent<Image>();
        mOBackground.material = mOOverlayMaterial;
        mOBackground.color = new Color(0.07f, 0.06f, 0.05f, 0.88f);
        mOBackground.raycastTarget = false;
        mOPanelRect = mOBackground.rectTransform;
        mOPanelRect.anchorMin = Vector2.zero;
        mOPanelRect.anchorMax = Vector2.one;
        mOPanelRect.offsetMin = new Vector2(3f, 3f);
        mOPanelRect.offsetMax = new Vector2(-3f, -3f);

        // Target name line.
        GameObject lONameGo = new GameObject("Name");
        lONameGo.layer = 0;
        lONameGo.transform.SetParent(lOBgGo.transform, false);
        mONameText = lONameGo.AddComponent<Text>();
        mONameText.material = mOOverlayMaterial;
        mONameText.font = mOFont;
        mONameText.fontSize = 30;
        mONameText.fontStyle = FontStyle.Bold;
        mONameText.alignment = TextAnchor.MiddleCenter;
        mONameText.color = new Color(0.96f, 0.92f, 0.82f, 1f);
        mONameText.horizontalOverflow = HorizontalWrapMode.Overflow;
        mONameText.verticalOverflow = VerticalWrapMode.Overflow;
        mONameText.raycastTarget = false;
        RectTransform lONameRect = mONameText.rectTransform;
        lONameRect.anchorMin = new Vector2(0.04f, 0.48f);
        lONameRect.anchorMax = new Vector2(0.96f, 0.94f);
        lONameRect.offsetMin = Vector2.zero;
        lONameRect.offsetMax = Vector2.zero;

        // Action + reach line.
        GameObject lOActionGo = new GameObject("Action");
        lOActionGo.layer = 0;
        lOActionGo.transform.SetParent(lOBgGo.transform, false);
        mOActionText = lOActionGo.AddComponent<Text>();
        mOActionText.material = mOOverlayMaterial;
        mOActionText.font = mOFont;
        mOActionText.fontSize = 22;
        mOActionText.alignment = TextAnchor.MiddleCenter;
        mOActionText.color = new Color(0.55f, 0.96f, 0.62f, 1f);
        mOActionText.horizontalOverflow = HorizontalWrapMode.Overflow;
        mOActionText.verticalOverflow = VerticalWrapMode.Overflow;
        mOActionText.raycastTarget = false;
        RectTransform lOActionRect = mOActionText.rectTransform;
        lOActionRect.anchorMin = new Vector2(0.04f, 0.10f);
        lOActionRect.anchorMax = new Vector2(0.96f, 0.50f);
        lOActionRect.offsetMin = Vector2.zero;
        lOActionRect.offsetMax = Vector2.zero;

        // Thin hold-progress bar along bottom edge (visible while holding Trigger for Direct Use).
        GameObject lOBarBgGo = new GameObject("HoldBar");
        lOBarBgGo.layer = 0;
        lOBarBgGo.transform.SetParent(lOBgGo.transform, false);
        RectTransform lOBarBgRect = lOBarBgGo.AddComponent<RectTransform>();
        lOBarBgRect.anchorMin = new Vector2(0.03f, 0.02f);
        lOBarBgRect.anchorMax = new Vector2(0.97f, 0.09f);
        lOBarBgRect.offsetMin = Vector2.zero;
        lOBarBgRect.offsetMax = Vector2.zero;

        GameObject lOBarFillGo = new GameObject("Fill");
        lOBarFillGo.layer = 0;
        lOBarFillGo.transform.SetParent(lOBarBgGo.transform, false);
        mOHoldBarFill = lOBarFillGo.AddComponent<Image>();
        mOHoldBarFill.material = mOOverlayMaterial;
        mOHoldBarFill.color = new Color(1f, 0.82f, 0.28f, 0.95f);
        mOHoldBarFill.raycastTarget = false;
        mOHoldBarFill.enabled = false;
        mOHoldBarFill.rectTransform.anchorMin = Vector2.zero;
        mOHoldBarFill.rectTransform.anchorMax = new Vector2(0f, 1f);
        mOHoldBarFill.rectTransform.offsetMin = Vector2.zero;
        mOHoldBarFill.rectTransform.offsetMax = Vector2.zero;

        mOCanvasGo.SetActive(false);
    }

    private static void fStretchFull(RectTransform pORect)
    {
        pORect.anchorMin = Vector2.zero;
        pORect.anchorMax = Vector2.one;
        pORect.offsetMin = Vector2.zero;
        pORect.offsetMax = Vector2.zero;
    }

    private static string fCapitalize(string psText)
    {
        if (string.IsNullOrEmpty(psText))
            return psText;

        if (char.IsUpper(psText[0]))
            return psText;

        return char.ToUpperInvariant(psText[0]) + psText.Substring(1);
    }
}
