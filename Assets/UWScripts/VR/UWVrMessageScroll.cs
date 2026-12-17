using UnityEngine;
using UnityEngine.UI;
using UWDataImport.Presentation;
using UWDataImport.UWData;

/// <summary>
/// In-progress VR UI floating message scroll: displays Underworld's authentic parchment scroll
/// (with wooden rollers, animated rolling edges, game colour codes, and [MORE] pagination)
/// whenever an interaction or event adds text to the message log.
///
/// Fades out smoothly over 4 seconds, or snaps back to full opacity and remains visible for as
/// long as the player points their VR laser at it (or while waiting on a [MORE] page / prompt).
/// Works for both UW1 and UW2 via UWModernUi.Session.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 28)]
public sealed class UWVrMessageScroll : MonoBehaviour
{
    [Header("Display & Fade")]
    [Tooltip("Seconds for the scroll to fade out after new text appears (paused and reset to full opacity while the laser points at it).")]
    [SerializeField]
    private float mfFadeDurationSeconds = 2.0f;

    [Tooltip("Number of text lines shown on the scroll (4 matches the original Underworld scroll).")]
    [Range(UWModernScroll.MinLines, UWModernScroll.MaxLines)]
    [SerializeField]
    private int miScrollLines = 4;

    [Header("Floating Placement (real-world meters)")]
    [Tooltip("Distance of the floating scroll in front of the player's eyes (meters).")]
    [SerializeField]
    private float mfDistanceMeters = 1.25f;

    [Tooltip("Vertical offset relative to eye level (meters). Positioned below the floating Rune Tablet so it never overlaps.")]
    [SerializeField]
    private float mfVerticalOffsetMeters = -0.48f;

    [Tooltip("Physical height of a standard 4-line scroll in real-world meters (width follows authentic DOS pixel aspect).")]
    [SerializeField]
    private float mfBaseScrollHeightMeters = 0.145f;

    [Tooltip("Horizontal yaw angle (degrees) before the scroll gently drifts to follow the player's gaze (paused while laser hovers it).")]
    [SerializeField]
    private float mfLazyFollowAngleDegrees = 40f;

    [Tooltip("How smoothly the scroll catches up horizontally when lazy-following.")]
    [SerializeField]
    private float mfFollowSmoothSpeed = 6f;

    private const float CanvasUnitScale = 4f;
    private const float HoverPaddingFraction = 0.06f;

    private UWVrRig mORig;
    private GameObject mOCanvasGo;
    private RectTransform mOCanvasRect;
    private CanvasGroup mOCanvasGroup;
    private Material mOOverlayMaterial;

    private RawImage mOPaper;
    private RawImage mOText;
    private RawImage mOMore;
    private UWTextLabel mOTextLabel;
    private UWTextLabel mOMoreLabel;

    private readonly UWArtCache<int> mOPapers = new UWArtCache<int>();
    private readonly UWMessageLogModel mOModel = new UWMessageLogModel();
    private Color32[] myColourTable;
    private UWGame meColourGame;

    private bool mbTrackingMessages;
    private long mlLastLinesSaid;
    private long mlLastLinesCleared;

    private bool mbVisible;
    private float mfFadeElapsed;
    private float mfCurrentAlpha;
    private int miLastHoverFrame = -10;

    private float mfTargetYaw;
    private float mfCurrentYaw;
    private bool mbYawInitialized;
    private Vector2 mOCurrentCanvasSize;

    public bool IsScrollVisible => mbVisible && mOCanvasGo != null && mOCanvasGo.activeSelf;

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        UWVrMode.MessageScroll = this;
        fBuildCanvas();
    }

    private void OnEnable()
    {
        UWVrMode.MessageScroll = this;
    }

    private void OnDisable()
    {
        if (UWVrMode.MessageScroll == this)
            UWVrMode.MessageScroll = null;

        fHideImmediate();
        mbTrackingMessages = false;
    }

    private void OnDestroy()
    {
        if (UWVrMode.MessageScroll == this)
            UWVrMode.MessageScroll = null;

        mOPapers.ReleaseAll();

        if (mOCanvasGo != null)
            Destroy(mOCanvasGo);

        if (mOOverlayMaterial != null)
            Destroy(mOOverlayMaterial);
    }

    /// <summary>
    /// Analytically intersects a world-space VR laser ray against the floating message scroll.
    /// When hit, marks the scroll as hovered this frame so it stays at full opacity until the laser leaves.
    /// </summary>
    public bool TryRaycastScroll(Ray pOWorldRay, float pfMaxDistance, out Vector3 pOHitPoint)
    {
        pOHitPoint = default;

        if (!mbVisible || mOCanvasGo == null || !mOCanvasGo.activeInHierarchy || mOCanvasRect == null)
            return false;

        Transform lOT = mOCanvasGo.transform;
        Vector3 lONormal = lOT.forward;

        if (Vector3.Dot(lONormal, pOWorldRay.direction) > 0f)
            lONormal = -lONormal;

        Plane lOPlane = new Plane(lONormal, lOT.position);

        if (!lOPlane.Raycast(pOWorldRay, out float lfEnter) || lfEnter < 0f || lfEnter > pfMaxDistance)
            return false;

        Vector3 lOHitWorld = pOWorldRay.GetPoint(lfEnter);
        Vector3 lOLocal = lOT.InverseTransformPoint(lOHitWorld);

        float lfHalfW = mOCurrentCanvasSize.x * (0.5f + HoverPaddingFraction);
        float lfHalfH = mOCurrentCanvasSize.y * (0.5f + HoverPaddingFraction);

        if (lfHalfW <= 0.1f || lfHalfH <= 0.1f)
            return false;

        if (Mathf.Abs(lOLocal.x) > lfHalfW || Mathf.Abs(lOLocal.y) > lfHalfH)
            return false;

        miLastHoverFrame = Time.frameCount;
        pOHitPoint = lOHitWorld;
        return true;
    }

    private void LateUpdate()
    {
        if (mOCanvasGo == null)
            return;

        IUWModernSession lOSession = UWModernUi.Session;
        IUWModernMessages lOMessages = lOSession != null ? lOSession.Messages : null;

        if (!UWVrMode.IsInProgressUiActive || !UWGameRun.IsWorldRunning || lOMessages == null || UWModernUi.Data == null)
        {
            if (lOMessages != null)
            {
                mlLastLinesSaid = lOMessages.LinesSaid;
                mlLastLinesCleared = lOMessages.LinesCleared;
                mbTrackingMessages = true;
            }
            else
            {
                mbTrackingMessages = false;
            }

            fHideImmediate();
            return;
        }

        if (!mbTrackingMessages)
        {
            mlLastLinesSaid = lOMessages.LinesSaid;
            mlLastLinesCleared = lOMessages.LinesCleared;
            mbTrackingMessages = true;
        }

        bool lbNewMessage = lOMessages.LinesSaid != mlLastLinesSaid;
        bool lbMustStayOpen = lOMessages.IsWaitingForPage || lOMessages.IsPromptActive;

        if (lbNewMessage)
        {
            mlLastLinesSaid = lOMessages.LinesSaid;
            mlLastLinesCleared = lOMessages.LinesCleared;
        }

        if (lbNewMessage || lbMustStayOpen)
        {
            bool lbWasHidden = !mbVisible;
            mbVisible = true;
            mfFadeElapsed = 0f;
            mfCurrentAlpha = 1f;

            if (lbWasHidden)
                mbYawInitialized = false;
        }

        if (!mbVisible)
        {
            if (mOCanvasGo.activeSelf)
                mOCanvasGo.SetActive(false);

            return;
        }

        bool lbLaserHovering = (Time.frameCount - miLastHoverFrame) <= 1;
        float lfDt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);

        if (lbLaserHovering || lbMustStayOpen)
        {
            mfFadeElapsed = 0f;
            mfCurrentAlpha = Mathf.Lerp(mfCurrentAlpha, 1f, 1f - Mathf.Exp(-18f * lfDt));
        }
        else
        {
            mfFadeElapsed += lfDt;
            float lfDuration = Mathf.Max(0.25f, mfFadeDurationSeconds);

            if (mfFadeElapsed >= lfDuration)
            {
                fHideImmediate();
                return;
            }

            // Gentle ease-in fade over the full 4 seconds so text remains readable before dissolving smoothly.
            float lfNorm = Mathf.Clamp01(mfFadeElapsed / lfDuration);
            mfCurrentAlpha = 1f - Mathf.Pow(lfNorm, 1.6f);
        }

        if (!fRenderScroll(lOMessages))
        {
            fHideImmediate();
            return;
        }

        if (!mOCanvasGo.activeSelf)
            mOCanvasGo.SetActive(true);

        if (mOCanvasGroup != null)
            mOCanvasGroup.alpha = mfCurrentAlpha;

        fUpdateTransform(lbLaserHovering);
    }

    private bool fRenderScroll(IUWModernMessages pOMessages)
    {
        UWFont lOFont = UWModernUi.Data.Fonts.Get(UWFonts.FontType.Normal);

        if (lOFont == null)
            return false;

        bool lbIsUw2 = UWModernUi.Data.Textures != null && UWModernUi.Data.Textures.Game == UWGame.Uw2;
        int liLines = Mathf.Clamp(miScrollLines, UWModernScroll.MinLines, UWModernScroll.MaxLines);
        int liRows = liLines + 1;
        int liLineHeight = lOFont.Height + UWFontRenderer.LineSpacing;
        int liExtra = (liLines - 4) * liLineHeight;
        int liTextWidth = lbIsUw2 ? UWClassicLayoutUw2.MessageLog.Width : UWScrollPaperBuilder.PaperWidth;
        int liPaperLeft = lbIsUw2 ? UWScrollPaperBuilder.Uw2PaperLeft : UWScrollPaperBuilder.PaperLeft;

        bool lbCursor = pOMessages.ShowsPromptCursor && UWMessageLogModel.IsCursorOn(Time.unscaledTime);

        mOModel.Update(lOFont, pOMessages.Lines, liTextWidth, liRows, pOMessages.IsWaitingForPage, lbCursor,
            pOMessages.LinesSaid, pOMessages.LinesCleared);

        if (mOModel.ShownLines.Count == 0 && !mOModel.MoreShown && !lbCursor)
            return false;

        int liEdgeFrame = mOModel.EdgeFrame;
        int liKey = ((liExtra * 100) + liEdgeFrame) * 2 + (lbIsUw2 ? 1 : 0);
        UWArtStamp lOStamp = UWVersionedTexture.Colours();

        if (!mOPapers.TryGet(liKey, lOStamp, out Texture2D lOPaper))
        {
            UWPicture lOPic = UWScrollPaperBuilder.Build(UWModernUi.Data.Textures, null, liExtra, liEdgeFrame, 0);

            if (lOPic != null)
            {
                lOPaper = UWTextureFactory.FromPicture(lOPic, FilterMode.Point, "UWVrMessageScroll " + liExtra);
                lOPaper.wrapMode = TextureWrapMode.Clamp;
                lOPaper = mOPapers.Set(liKey, lOStamp, lOPaper);
            }
        }

        if (lOPaper == null)
            return false;

        float lfScaleX = CanvasUnitScale * UWModernHudArt.PixelAspectX;
        float lfCanvasW = lOPaper.width * lfScaleX;
        float lfCanvasH = lOPaper.height * CanvasUnitScale;
        mOCurrentCanvasSize = new Vector2(lfCanvasW, lfCanvasH);

        mOCanvasRect.sizeDelta = mOCurrentCanvasSize;

        mOPaper.texture = lOPaper;
        mOPaper.enabled = true;
        RectTransform lOPaperRect = (RectTransform)mOPaper.transform;
        lOPaperRect.anchoredPosition = Vector2.zero;
        lOPaperRect.sizeDelta = mOCurrentCanvasSize;

        // Render text lines onto the scroll paper (honoring player's F-key modern/original font choice).
        fConfigureLabel(mOTextLabel);
        mOTextLabel.SetText(lOFont, mOModel.ShownLines, mOModel.Width, fColourTable(lbIsUw2),
            UWTextRaster.ColoursEnum.Codes, false, FilterMode.Point, mOModel.CursorOn);

        float lfPaperLeftX = liPaperLeft * lfScaleX;
        float lfPaperTopY = lfCanvasH - ((UWScrollPaperBuilder.PaperTop - UWScrollPaperBuilder.SourceTop) * CanvasUnitScale);

        Texture2D lOTextTex = mOTextLabel.IsShown ? mOTextLabel.Picture : null;

        if (lOTextTex != null)
        {
            RectTransform lOTextRect = (RectTransform)mOText.transform;
            lOTextRect.anchoredPosition = new Vector2(lfPaperLeftX, lfPaperTopY - (lOTextTex.height * CanvasUnitScale));
        }

        if (mOModel.MoreShown)
        {
            string lsMore = UWMessageLogModel.MoreMarkerText;
            fConfigureLabel(mOMoreLabel);
            mOMoreLabel.SetLine(lOFont, lsMore, UWTextRaster.TightWidth(lOFont, lsMore), Color.white, false,
                FilterMode.Point, FontStyle.Normal, UWTextLabel.MoreMarkerRaise);

            Texture2D lOMoreTex = mOMoreLabel.IsShown ? mOMoreLabel.Picture : null;

            if (lOMoreTex != null)
            {
                RectTransform lOMoreRect = (RectTransform)mOMore.transform;
                lOMoreRect.anchoredPosition = new Vector2(lfPaperLeftX,
                    lfPaperTopY - (((mOModel.MoreRowShown + 1) * liLineHeight) * CanvasUnitScale));
            }
        }
        else
        {
            mOMoreLabel.Hide();
        }

        fApplyOverlayMaterialToChildren();
        return true;
    }

    private void fUpdateTransform(bool pbLaserHovering)
    {
        Camera lOCam = mORig != null && mORig.XrCamera != null ? mORig.XrCamera : Camera.main;

        if (lOCam == null || mOCurrentCanvasSize.y <= 0.1f)
            return;

        Transform lOEye = lOCam.transform;
        float lfScale = mORig != null ? mORig.UnitsPerMeter : 25f;

        Vector3 lOFlatFwd = new Vector3(lOEye.forward.x, 0f, lOEye.forward.z);
        bool lbHasHoriz = lOFlatFwd.sqrMagnitude > 0.08f;

        if (lbHasHoriz)
        {
            float lfEyeYaw = Mathf.Atan2(lOFlatFwd.x, lOFlatFwd.z) * Mathf.Rad2Deg;

            if (!mbYawInitialized)
            {
                mfTargetYaw = lfEyeYaw;
                mfCurrentYaw = lfEyeYaw;
                mbYawInitialized = true;
            }
            else if (!pbLaserHovering && Mathf.Abs(Mathf.DeltaAngle(mfTargetYaw, lfEyeYaw)) > mfLazyFollowAngleDegrees)
            {
                mfTargetYaw = lfEyeYaw;
            }
        }
        else if (!mbYawInitialized)
        {
            mfTargetYaw = lOEye.eulerAngles.y;
            mfCurrentYaw = mfTargetYaw;
            mbYawInitialized = true;
        }

        float lfDt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        mfCurrentYaw = Mathf.LerpAngle(mfCurrentYaw, mfTargetYaw, 1f - Mathf.Exp(-mfFollowSmoothSpeed * lfDt));

        Quaternion lOYawRot = Quaternion.Euler(0f, mfCurrentYaw, 0f);
        Vector3 lOForward = lOYawRot * Vector3.forward;

        // Pull the scroll cleanly in front of close walls so standard depth testing keeps hands in front of it
        // without dungeon geometry clipping the text.
        Vector3 lOTargetDir = ((lOForward * mfDistanceMeters) + (Vector3.up * mfVerticalOffsetMeters)).normalized;
        float lfNominalDistMeters = Mathf.Sqrt((mfDistanceMeters * mfDistanceMeters) + (mfVerticalOffsetMeters * mfVerticalOffsetMeters));
        float lfDistMeters = lfNominalDistMeters;

        UWWorldPicker.Measurement lOWallCheck = UWWorldPicker.Measure(new Ray(lOEye.position, lOTargetDir), lfNominalDistMeters * lfScale);

        if (lOWallCheck.HasFrontmost)
        {
            float lfWallMeters = lOWallCheck.FrontmostHit.Distance / lfScale;
            lfDistMeters = Mathf.Clamp(lfWallMeters - 0.14f, 0.56f, lfNominalDistMeters);
        }

        Vector3 lOAnchorPos = lOEye.position + (lOTargetDir * (lfDistMeters * lfScale));

        mOCanvasGo.transform.position = lOAnchorPos;

        // Tilt gently upward toward the player's eyes so the lower-positioned scroll reads comfortably.
        Vector3 lOFromEye = lOAnchorPos - lOEye.position;
        mOCanvasGo.transform.rotation = lOFromEye.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(lOFromEye, Vector3.up)
            : lOYawRot;

        // Keep consistent angular font size across UW1/UW2 and when pulled closer to clear a wall.
        float lfBaseCanvasHeight = 33f * CanvasUnitScale;
        float lfSizeScale = lfDistMeters / Mathf.Max(0.2f, lfNominalDistMeters);
        float lfWorldScale = (mfBaseScrollHeightMeters * lfSizeScale * lfScale) / lfBaseCanvasHeight;
        mOCanvasGo.transform.localScale = Vector3.one * lfWorldScale;
    }

    private void fHideImmediate()
    {
        mbVisible = false;
        mfFadeElapsed = 0f;
        mfCurrentAlpha = 0f;
        mbYawInitialized = false;

        if (mOCanvasGo != null && mOCanvasGo.activeSelf)
            mOCanvasGo.SetActive(false);
    }

    private static void fConfigureLabel(UWTextLabel pOLabel)
    {
        pOLabel.UnitScale = CanvasUnitScale;
        pOLabel.UnitAspect = UWModernHudArt.PixelAspectX;
        pOLabel.OriginalOnly = false;
    }

    private Color32[] fColourTable(bool pbIsUw2)
    {
        UWGame leGame = pbIsUw2 ? UWGame.Uw2 : UWGame.Uw1;

        if (myColourTable != null && meColourGame == leGame)
            return myColourTable;

        UWColor32[] lyTable = UWMessageLogModel.ColourTable(UWModernUi.Data != null ? UWModernUi.Data.Palettes : null, leGame, out bool lbFromPalette);
        Color32[] lyColours = new Color32[lyTable.Length];

        for (int i = 0; i < lyColours.Length; i++)
            lyColours[i] = new Color32(lyTable[i].R, lyTable[i].G, lyTable[i].B, lyTable[i].A);

        if (lbFromPalette)
        {
            myColourTable = lyColours;
            meColourGame = leGame;
        }

        return lyColours;
    }

    private void fBuildCanvas()
    {
        mOCanvasGo = new GameObject("UW VR Message Scroll");
        mOCanvasGo.layer = 0;

        mOOverlayMaterial = new Material(Graphic.defaultGraphicMaterial);
        mOOverlayMaterial.name = "UWVrMessageScrollMat";
        // Standard LEqual depth test + Transparent queue so controller hands stay naturally in front of the
        // scroll and the VR laser pointer (sortingOrder 100, Overlay queue 4010) always draws cleanly on top.
        mOOverlayMaterial.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
        mOOverlayMaterial.renderQueue = 3060;

        Canvas lOCanvas = mOCanvasGo.AddComponent<Canvas>();
        lOCanvas.renderMode = RenderMode.WorldSpace;
        lOCanvas.sortingOrder = 20;

        mOCanvasGroup = mOCanvasGo.AddComponent<CanvasGroup>();
        mOCanvasGroup.interactable = false;
        mOCanvasGroup.blocksRaycasts = false;

        mOCanvasRect = (RectTransform)mOCanvasGo.transform;
        mOCanvasRect.sizeDelta = new Vector2(320f * CanvasUnitScale * UWModernHudArt.PixelAspectX, 33f * CanvasUnitScale);

        mOPaper = fCreateRawImage("Paper");
        mOText = fCreateRawImage("Text");
        mOMore = fCreateRawImage("More");

        mOTextLabel = UWTextLabel.Get(mOText);
        mOMoreLabel = UWTextLabel.Get(mOMore);

        mOCanvasGo.SetActive(false);
    }

    private RawImage fCreateRawImage(string psName)
    {
        GameObject lOGo = new GameObject(psName);
        lOGo.layer = 0;
        lOGo.transform.SetParent(mOCanvasGo.transform, false);

        RawImage lOImg = lOGo.AddComponent<RawImage>();
        lOImg.material = mOOverlayMaterial;
        lOImg.raycastTarget = false;

        RectTransform lORect = lOImg.rectTransform;
        lORect.anchorMin = Vector2.zero;
        lORect.anchorMax = Vector2.zero;
        lORect.pivot = Vector2.zero;
        lORect.anchoredPosition = Vector2.zero;
        return lOImg;
    }

    private void fApplyOverlayMaterialToChildren()
    {
        if (mOOverlayMaterial == null || mOCanvasGo == null)
            return;

        // Ensure dynamically created UWTextLabel modern-font Text children also stay on layer 0 with ZTest Always.
        Graphic[] lOGraphics = mOCanvasGo.GetComponentsInChildren<Graphic>(true);

        for (int i = 0; i < lOGraphics.Length; i++)
        {
            Graphic lOG = lOGraphics[i];

            if (lOG == null)
                continue;

            if (lOG.gameObject.layer != 0)
                lOG.gameObject.layer = 0;

            if (lOG.material != mOOverlayMaterial)
                lOG.material = mOOverlayMaterial;

            if (lOG.raycastTarget)
                lOG.raycastTarget = false;
        }
    }
}
