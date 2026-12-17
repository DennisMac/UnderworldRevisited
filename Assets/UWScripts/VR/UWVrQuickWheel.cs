using UnityEngine;
using UnityEngine.UI;
using UWDataImport;
using UWDataImport.Presentation;
using UWDataImport.UWData;

/// <summary>
/// In-progress VR UI World-Space Quick-Cast Wheel (Step 3):
/// - 8-wedge radial favorites wheel mapped directly to UWModernActionBar slots 0..7 so favorites persist
///   in UWR.json across saves/loads and stay in sync with the fallback 2D Action Bar (UW1 & UW2).
/// - Summoned via Right Stick Click (R3) or keyboard F5 in the InProgress VR UI state:
///     * Hold R3 + tilt Right Stick (or aim VR laser) + release R3 -> instant quick-cast / use!
///     * Tap R3 cleanly -> toggles the wheel open so you can aim with Right Stick or laser and press Trigger / A / R3.
///     * Press Right B -> cancels/closes the wheel.
/// - Items & spells can be pinned straight from the Satchel Board (PIN button) or Rune Tablet (PIN button),
///   which opens the wheel in Assign Mode so you pick the exact wedge (1..8).
/// - Uses standard depth testing (ZTest LEqual, sortingOrder 18) + dynamic wall clearance so controller hands stay
///   naturally in front of the wheel and the VR laser pointer (sortingOrder 100) always renders cleanly on top.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 35)]
public sealed class UWVrQuickWheel : MonoBehaviour
{
    public const int WheelSlotCount = 8;

    public enum ModeEnum
    {
        Use = 0,
        AssignItem = 1,
        AssignSpell = 2
    }

    [Header("Floating Wheel Layout (real-world meters)")]
    [Tooltip("Distance of the Quick-Cast Wheel in front of the player's eyes (meters).")]
    [SerializeField]
    private float mfDistanceMeters = 0.96f;

    [Tooltip("Vertical offset relative to eye level (meters).")]
    [SerializeField]
    private float mfVerticalOffsetMeters = -0.04f;

    [Tooltip("Physical height of the floating Quick-Cast Wheel canvas (meters).")]
    [SerializeField]
    private float mfWheelHeightMeters = 0.56f;

    private const float CanvasW = 680f;
    private const float CanvasH = 720f;
    private const float WheelCenterX = 340f;
    private const float WheelCenterY = 384f;
    private const float WheelVisualDiameter = 590f;
    private const float WheelInnerRadius = 104f;
    private const float WheelOuterRadius = 295f;
    private const float SlotOrbitRadius = 200f;
    private const float StickSelectThreshold = 0.40f;

    private static readonly Color ColWedgeUse = new Color(0.82f, 0.66f, 0.28f, 0.42f);
    private static readonly Color ColWedgeSpell = new Color(0.45f, 0.55f, 1.00f, 0.45f);
    private static readonly Color ColWedgeAssign = new Color(0.32f, 0.82f, 0.95f, 0.48f);
    private static readonly Color ColWedgeClear = new Color(0.88f, 0.28f, 0.24f, 0.48f);
    private static readonly Color ColWedgeEmpty = new Color(0.55f, 0.52f, 0.46f, 0.22f);

    private static readonly Color ColBannerUse = new Color(0.12f, 0.10f, 0.08f, 0.92f);
    private static readonly Color ColBannerAssign = new Color(0.14f, 0.30f, 0.42f, 0.96f);
    private static readonly Color ColBannerClear = new Color(0.44f, 0.16f, 0.14f, 0.96f);

    private static readonly Color ColBtnIdle = new Color(0.15f, 0.12f, 0.09f, 0.94f);
    private static readonly Color ColBtnHover = new Color(0.38f, 0.30f, 0.16f, 0.98f);
    private static readonly Color ColBtnActiveClear = new Color(0.56f, 0.20f, 0.18f, 0.98f);
    private static readonly Color ColBorder = new Color(0.72f, 0.58f, 0.32f, 0.94f);
    private static readonly Color ColTextBright = new Color(0.98f, 0.94f, 0.84f, 1f);
    private static readonly Color ColTextGold = new Color(0.98f, 0.84f, 0.44f, 1f);
    private static readonly Color ColTextAmber = new Color(0.96f, 0.68f, 0.34f, 1f);
    private static readonly Color ColTextCyan = new Color(0.62f, 0.94f, 1.00f, 1f);
    private static readonly Color ColTextDim = new Color(0.60f, 0.57f, 0.52f, 1f);

    private sealed class WedgeSlotUi
    {
        public RawImage Icon;
        public RawImage DrawnRing;
        public Text SpellRuneText;
        public Text SlotNumText;
        public Text CountText;
        public Text ShortLabelText;
        public Rect IconHomeRect;
    }

    private UWVrRig mORig;
    private GameObject mOCanvasGo;
    private RectTransform mOCanvasRect;
    private Material mOOverlayMaterial;
    private Font mOFont;
    private bool mbHasGameFont;

    private bool mbOpen;
    private ModeEnum meMode = ModeEnum.Use;
    private bool mbClearMode;
    private UWObject mOPendingPinItem;
    private int miPendingPinSpell = -1;
    private string msStatusFlash;
    private float mfStatusFlashUntil;

    // World anchor snapshot when opened
    private Vector3 mOAnchorEyePos;
    private Vector3 mOAnchorForward;
    private Vector3 mOAnchorRight;
    private Vector3 mOAnchorUp;
    private bool mbAnchorValid;

    // Procedural radial textures
    private Texture2D mORingTex;
    private Texture2D mOWedgeTex;
    private Texture2D mOCenterDiscTex;
    private Texture2D mODrawnRingTex;

    // UI elements
    private Image mOBannerBg;
    private Text mOBannerText;
    private RawImage mOWedgeHighlight;
    private RawImage mOCenterIcon;
    private Text mOCenterRuneText;
    private Text mOCenterTitleText;
    private Text mOCenterSubtitleText;
    private Text mOCenterHintText;
    private readonly WedgeSlotUi[] mOSlots = new WedgeSlotUi[WheelSlotCount];

    private Rect mOBagBtnRect;
    private Rect mOClearBtnRect;
    private Rect mORunesBtnRect;
    private Image mOBagBtnImg;
    private Image mOClearBtnImg;
    private Text mOClearBtnText;
    private Image mORunesBtnImg;

    // Selection & hover state
    private int miSelectedSlot = -1;
    private int miPrevHapticSlot = -1;
    private bool mbHasLaserHover;
    private Vector2 mOLaserLocalPos;
    private int miLastLaserFrame = -10;

    // True RGBA32 icon caches (released in OnDestroy / colour change)
    private readonly UWArtCache<int> mOItemTexCache = new UWArtCache<int>();
    private readonly UWArtCache<int> mOSpellTexCache = new UWArtCache<int>();

    public bool IsOpen => mbOpen && mOCanvasGo != null && mOCanvasGo.activeSelf;
    public int SelectedSlot => miSelectedSlot;
    public ModeEnum Mode => meMode;

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        UWVrMode.QuickWheel = this;
        fBuildCanvas();
    }

    private void OnEnable()
    {
        UWVrMode.QuickWheel = this;
    }

    private void OnDisable()
    {
        if (UWVrMode.QuickWheel == this)
            UWVrMode.QuickWheel = null;

        Close();
    }

    private void OnDestroy()
    {
        if (UWVrMode.QuickWheel == this)
            UWVrMode.QuickWheel = null;

        mOItemTexCache.ReleaseAll();
        mOSpellTexCache.ReleaseAll();

        foreach (Texture2D lOTex in new[] { mORingTex, mOWedgeTex, mOCenterDiscTex, mODrawnRingTex })
        {
            if (lOTex != null)
                Destroy(lOTex);
        }

        if (mOCanvasGo != null)
            Destroy(mOCanvasGo);

        if (mOOverlayMaterial != null)
            Destroy(mOOverlayMaterial);
    }

    // ------------------------------------------------- Public Open / Close / Pin Entrypoints

    public void Open()
    {
        fOpenInternal(ModeEnum.Use, null, -1);
    }

    public void OpenForPinItem(UWObject pOItem)
    {
        if (pOItem == null || !UWModernActionBar.CanBind(pOItem))
            return;

        fOpenInternal(ModeEnum.AssignItem, pOItem, -1);
    }

    public void OpenForPinSpell(int piSequence)
    {
        if (!UWRunicMagic.TryGetSpell(piSequence, out UWRunicMagic.Spell _))
            return;

        fOpenInternal(ModeEnum.AssignSpell, null, piSequence);
    }

    private void fOpenInternal(ModeEnum peMode, UWObject pOItem, int piSpell)
    {
        if (!UWVrMode.IsInProgressUiActive || !UWGameRun.IsWorldRunning)
            return;

        if (UWVrMode.InventoryBoard != null && UWVrMode.InventoryBoard.IsOpen)
            UWVrMode.InventoryBoard.Close();

        if (UWVrMode.RuneTablet != null && UWVrMode.RuneTablet.IsOpen)
            UWVrMode.RuneTablet.Close();

        if (UWModernActionBar.Instance != null)
            UWModernActionBar.Instance.EnsureResolved();

        mbOpen = true;
        meMode = peMode;
        mbClearMode = false;
        mOPendingPinItem = pOItem;
        miPendingPinSpell = piSpell;
        miSelectedSlot = -1;
        miPrevHapticSlot = -1;
        mbHasLaserHover = false;
        msStatusFlash = null;
        mfStatusFlashUntil = 0f;
        mbAnchorValid = false;

        fSnapInFrontOfPlayer();

        if (mOCanvasGo != null && !mOCanvasGo.activeSelf)
            mOCanvasGo.SetActive(true);

        UWVrMode.SendHaptic(false, 0.12f, 0.03f);
    }

    public void Close()
    {
        mbOpen = false;
        meMode = ModeEnum.Use;
        mbClearMode = false;
        mOPendingPinItem = null;
        miPendingPinSpell = -1;
        miSelectedSlot = -1;
        miPrevHapticSlot = -1;
        mbHasLaserHover = false;
        mbAnchorValid = false;

        if (mOCanvasGo != null && mOCanvasGo.activeSelf)
            mOCanvasGo.SetActive(false);
    }

    public void Toggle()
    {
        if (IsOpen)
            Close();
        else
            Open();
    }

    // ------------------------------------------------- Raycast & Input Handling

    /// <summary>Raytests the floating Quick-Cast Wheel in world space and returns canvas-local coordinates (0..CanvasW, 0..CanvasH).</summary>
    public bool TryRaycastWheel(Ray pOWorldRay, float pfMaxDistance, out Vector2 pOCanvasPos, out Vector3 pOWorldHitPoint)
    {
        pOCanvasPos = Vector2.zero;
        pOWorldHitPoint = Vector3.zero;

        if (!IsOpen || mOCanvasRect == null)
            return false;

        Transform lOT = mOCanvasRect;
        Plane lOPlane = new Plane(-lOT.forward, lOT.position);

        if (!lOPlane.Raycast(pOWorldRay, out float lfEnter) || lfEnter <= 0f || lfEnter > pfMaxDistance)
            return false;

        Vector3 lOHitWorld = pOWorldRay.GetPoint(lfEnter);
        Vector3 lOLocal = lOT.InverseTransformPoint(lOHitWorld);

        float lfHalfW = CanvasW * 0.5f;
        float lfHalfH = CanvasH * 0.5f;

        if (lOLocal.x < -lfHalfW || lOLocal.x > lfHalfW || lOLocal.y < -lfHalfH || lOLocal.y > lfHalfH)
            return false;

        Vector2 lOCanvasPt = new Vector2(lOLocal.x + lfHalfW, lOLocal.y + lfHalfH);

        // Only claim raycast hit if pointing on the circular wheel ring/hub or the bottom utility buttons.
        float lfDistFromCenter = Vector2.Distance(lOCanvasPt, new Vector2(WheelCenterX, WheelCenterY));
        bool lbOverDisc = lfDistFromCenter <= (WheelOuterRadius + 14f);
        bool lbOverBottomBar = mOBagBtnRect.Contains(lOCanvasPt) || mOClearBtnRect.Contains(lOCanvasPt) || mORunesBtnRect.Contains(lOCanvasPt);

        if (!lbOverDisc && !lbOverBottomBar)
            return false;

        pOCanvasPos = lOCanvasPt;
        pOWorldHitPoint = lOHitWorld;
        mbHasLaserHover = true;
        mOLaserLocalPos = pOCanvasPos;
        miLastLaserFrame = Time.frameCount;
        return true;
    }

    /// <summary>Updates wedge selection from Right Stick (priority when tilted) and/or VR laser hover.</summary>
    public void UpdateSelection(Vector2 pORightStick, bool pbHasLaserHit, Vector2 pOLaserPos, bool pbHandLeft)
    {
        if (!IsOpen)
            return;

        if (pbHasLaserHit)
        {
            mbHasLaserHover = true;
            mOLaserLocalPos = pOLaserPos;
            miLastLaserFrame = Time.frameCount;
        }
        else if ((Time.frameCount - miLastLaserFrame) > 1)
        {
            mbHasLaserHover = false;
        }

        if (pORightStick.magnitude >= StickSelectThreshold)
        {
            miSelectedSlot = fDirectionToWedge(pORightStick.x, pORightStick.y);
        }
        else if (mbHasLaserHover)
        {
            Vector2 lOFromCenter = mOLaserLocalPos - new Vector2(WheelCenterX, WheelCenterY);
            float lfDist = lOFromCenter.magnitude;

            if (lfDist >= WheelInnerRadius && lfDist <= (WheelOuterRadius + 14f))
                miSelectedSlot = fDirectionToWedge(lOFromCenter.x, lOFromCenter.y);
            else if (lfDist < WheelInnerRadius || fIsOverAnyBottomButton(mOLaserLocalPos))
                miSelectedSlot = -1;
        }

        if (miSelectedSlot != miPrevHapticSlot)
        {
            miPrevHapticSlot = miSelectedSlot;

            if (miSelectedSlot >= 0)
                UWVrMode.SendHaptic(pbHandLeft, 0.08f, 0.016f);
        }
    }

    /// <summary>Handles a confirm press (Trigger, Right A, or R3 release/tap) while the wheel is open.</summary>
    public bool ConfirmSelection(bool pbHandLeft, bool pbAllowBottomButtons)
    {
        if (!IsOpen)
            return false;

        // 1. Bottom utility buttons when laser is hovering them.
        if (pbAllowBottomButtons && mbHasLaserHover)
        {
            if (mOBagBtnRect.Contains(mOLaserLocalPos))
            {
                UWVrMode.SendHaptic(pbHandLeft, 0.12f, 0.03f);
                Close();

                if (UWVrMode.InventoryBoard != null)
                    UWVrMode.InventoryBoard.Open();

                return true;
            }

            if (mORunesBtnRect.Contains(mOLaserLocalPos))
            {
                UWVrMode.SendHaptic(pbHandLeft, 0.12f, 0.03f);
                Close();

                if (UWVrMode.RuneTablet != null)
                    UWVrMode.RuneTablet.Open();

                return true;
            }

            if (mOClearBtnRect.Contains(mOLaserLocalPos))
            {
                UWVrMode.SendHaptic(pbHandLeft, 0.12f, 0.03f);

                if (meMode != ModeEnum.Use)
                {
                    Close();
                }
                else
                {
                    mbClearMode = !mbClearMode;
                    msStatusFlash = mbClearMode ? "Select a slot to unpin" : null;
                    mfStatusFlashUntil = mbClearMode ? Time.unscaledTime + 1.4f : 0f;
                }

                return true;
            }
        }

        // 2. Active wedge action
        if (miSelectedSlot < 0 || miSelectedSlot >= WheelSlotCount)
        {
            Close();
            return false;
        }

        UWModernActionBar lOBar = UWModernActionBar.Instance;

        if (lOBar == null)
        {
            Close();
            return false;
        }

        lOBar.EnsureResolved();

        if (meMode == ModeEnum.AssignItem)
        {
            if (mOPendingPinItem != null && lOBar.TryBind(miSelectedSlot, mOPendingPinItem))
            {
                UWVrMode.SendHaptic(pbHandLeft, 0.22f, 0.05f);
                msStatusFlash = "Pinned to Slot " + (miSelectedSlot + 1) + "!";
                mfStatusFlashUntil = Time.unscaledTime + 1.5f;
                meMode = ModeEnum.Use;
                mOPendingPinItem = null;
                return true;
            }

            UWVrMode.SendHaptic(pbHandLeft, 0.06f, 0.02f);
            return false;
        }

        if (meMode == ModeEnum.AssignSpell)
        {
            if (miPendingPinSpell >= 0 && lOBar.TryBindSpell(miSelectedSlot, miPendingPinSpell))
            {
                UWVrMode.SendHaptic(pbHandLeft, 0.22f, 0.05f);
                msStatusFlash = "Pinned to Slot " + (miSelectedSlot + 1) + "!";
                mfStatusFlashUntil = Time.unscaledTime + 1.5f;
                meMode = ModeEnum.Use;
                miPendingPinSpell = -1;
                return true;
            }

            UWVrMode.SendHaptic(pbHandLeft, 0.06f, 0.02f);
            return false;
        }

        if (mbClearMode)
        {
            if (lOBar.ClearSlot(miSelectedSlot))
            {
                UWVrMode.SendHaptic(pbHandLeft, 0.16f, 0.035f);
                msStatusFlash = "Cleared Slot " + (miSelectedSlot + 1);
                mfStatusFlashUntil = Time.unscaledTime + 1.2f;
            }
            else
            {
                UWVrMode.SendHaptic(pbHandLeft, 0.06f, 0.02f);
            }

            return true;
        }

        // Normal Use / Cast mode
        int liSlotToUse = miSelectedSlot;
        bool lbHasEntry = lOBar.GetSlotSpell(liSlotToUse) >= 0 || lOBar.GetSlotItem(liSlotToUse) != null;

        Close();

        if (!lbHasEntry)
            return false;

        if (lOBar.UseSlot(liSlotToUse))
        {
            UWVrMode.SendHaptic(pbHandLeft, 0.24f, 0.055f);
            return true;
        }

        return false;
    }

    // ------------------------------------------------- Per-Frame Visual Refresh

    private void LateUpdate()
    {
        if (!UWVrMode.IsInProgressUiActive || !UWGameRun.IsWorldRunning || UWModernUi.Session == null || UWModernUi.Data == null)
        {
            if (mbOpen)
                Close();

            return;
        }

        if (!mbOpen || mOCanvasGo == null)
            return;

        if (UWModernActionBar.Instance != null)
            UWModernActionBar.Instance.EnsureResolved();

        fEnsureGameFont();
        fUpdateBanner();
        fUpdateWedges();
        fUpdateCenterHub();
        fUpdateBottomButtons();
        fUpdateWheelTransform();
    }

    private void fUpdateBanner()
    {
        if (meMode == ModeEnum.AssignItem)
        {
            string lsName = fFormatItemName(mOPendingPinItem);
            mOBannerBg.color = ColBannerAssign;
            mOBannerText.text = "PICK A WEDGE TO PIN: " + lsName.ToUpperInvariant();
            mOBannerText.color = ColTextCyan;
        }
        else if (meMode == ModeEnum.AssignSpell)
        {
            string lsSpell = UWModernRunePanel.SpellName(miPendingPinSpell);
            mOBannerBg.color = ColBannerAssign;
            mOBannerText.text = "PICK A WEDGE TO PIN: " + lsSpell.ToUpperInvariant();
            mOBannerText.color = ColTextCyan;
        }
        else if (mbClearMode)
        {
            mOBannerBg.color = ColBannerClear;
            mOBannerText.text = "UNPIN MODE  ·  CLICK ANY SLOT TO CLEAR";
            mOBannerText.color = ColTextBright;
        }
        else
        {
            mOBannerBg.color = ColBannerUse;
            mOBannerText.text = "QUICK-CAST WHEEL  ·  FAVORITES (1–8)";
            mOBannerText.color = ColTextGold;
        }
    }

    private void fUpdateWedges()
    {
        UWModernActionBar lOBar = UWModernActionBar.Instance;
        UWInventoryModel lOInv = UWModernUi.Inventory;
        UWObject lODrawn = (UWModernUi.Session != null && UWModernUi.Session.World.IsFightMode && lOInv != null)
            ? lOInv.GetEquipped(lOInv.MainHandSlot)
            : null;

        // Rotate and tint the single radial highlight slice.
        if (miSelectedSlot >= 0 && miSelectedSlot < WheelSlotCount)
        {
            mOWedgeHighlight.enabled = true;
            mOWedgeHighlight.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -miSelectedSlot * 45f);

            if (meMode != ModeEnum.Use)
            {
                mOWedgeHighlight.color = ColWedgeAssign;
            }
            else if (mbClearMode)
            {
                mOWedgeHighlight.color = ColWedgeClear;
            }
            else if (lOBar != null && lOBar.GetSlotSpell(miSelectedSlot) >= 0)
            {
                mOWedgeHighlight.color = ColWedgeSpell;
            }
            else if (lOBar != null && lOBar.GetSlotItem(miSelectedSlot) != null)
            {
                mOWedgeHighlight.color = ColWedgeUse;
            }
            else
            {
                mOWedgeHighlight.color = ColWedgeEmpty;
            }
        }
        else
        {
            mOWedgeHighlight.enabled = false;
        }

        for (int i = 0; i < WheelSlotCount; i++)
        {
            WedgeSlotUi lOSlot = mOSlots[i];
            int liSpell = lOBar != null ? lOBar.GetSlotSpell(i) : -1;
            UWObject lOItem = (lOBar != null && liSpell < 0) ? lOBar.GetSlotItem(i) : null;
            bool lbSelected = i == miSelectedSlot;

            lOSlot.SlotNumText.color = lbSelected ? ColTextGold : ColTextDim;

            if (liSpell >= 0)
            {
                lOSlot.DrawnRing.enabled = false;
                lOSlot.CountText.enabled = false;

                bool lbCastable = UWModernRunePanel.CastCheck(liSpell) == UWSpellCasting.CastCheckEnum.Ok;
                Texture2D lOSpellTex = fGetSpellTexture(liSpell);

                if (lOSpellTex != null)
                {
                    lOSlot.SpellRuneText.enabled = false;
                    fApplyIcon(lOSlot.Icon, lOSpellTex, lOSlot.IconHomeRect, lbCastable ? Color.white : new Color(0.45f, 0.45f, 0.48f, 0.85f));
                }
                else
                {
                    lOSlot.Icon.enabled = false;
                    lOSlot.SpellRuneText.enabled = true;
                    lOSlot.SpellRuneText.text = UWModernRunePanel.RuneLabel(liSpell);
                    lOSlot.SpellRuneText.color = lbCastable ? ColTextCyan : ColTextDim;
                }

                lOSlot.ShortLabelText.text = fShorten(UWModernRunePanel.SpellName(liSpell), 13);
                lOSlot.ShortLabelText.color = lbSelected ? ColTextBright : (lbCastable ? ColTextGold : ColTextDim);
            }
            else if (lOItem != null)
            {
                lOSlot.SpellRuneText.enabled = false;

                bool lbOnCursor = lOInv != null && lOItem == lOInv.CursorItem;
                Texture2D lOItemTex = fGetItemTexture(lOItem.ID);

                if (lOItemTex != null)
                    fApplyIcon(lOSlot.Icon, lOItemTex, lOSlot.IconHomeRect, lbOnCursor ? new Color(1f, 1f, 1f, 0.4f) : Color.white);
                else
                    lOSlot.Icon.enabled = false;

                int liCount = UWStackRules.CountAtLeastOne(lOItem);
                lOSlot.CountText.enabled = liCount > 1;
                lOSlot.CountText.text = liCount > 1 ? ("x" + liCount) : string.Empty;
                lOSlot.DrawnRing.enabled = lOItem == lODrawn;

                lOSlot.ShortLabelText.text = fShorten(fFormatItemName(lOItem), 13);
                lOSlot.ShortLabelText.color = lbSelected ? ColTextBright : ColTextGold;
            }
            else
            {
                lOSlot.Icon.enabled = false;
                lOSlot.DrawnRing.enabled = false;
                lOSlot.SpellRuneText.enabled = false;
                lOSlot.CountText.enabled = false;
                lOSlot.ShortLabelText.text = meMode != ModeEnum.Use ? "PIN HERE" : "—";
                lOSlot.ShortLabelText.color = lbSelected && meMode != ModeEnum.Use ? ColTextCyan : ColTextDim;
            }
        }
    }

    private void fUpdateCenterHub()
    {
        UWModernActionBar lOBar = UWModernActionBar.Instance;
        bool lbFlash = !string.IsNullOrEmpty(msStatusFlash) && Time.unscaledTime < mfStatusFlashUntil;

        if (miSelectedSlot >= 0 && miSelectedSlot < WheelSlotCount && lOBar != null)
        {
            int liSpell = lOBar.GetSlotSpell(miSelectedSlot);
            UWObject lOItem = liSpell < 0 ? lOBar.GetSlotItem(miSelectedSlot) : null;

            if (liSpell >= 0)
            {
                Texture2D lOSpellTex = fGetSpellTexture(liSpell);

                if (lOSpellTex != null)
                {
                    mOCenterRuneText.enabled = false;
                    fApplyIcon(mOCenterIcon, lOSpellTex, new Rect(WheelCenterX - 28f, WheelCenterY + 14f, 56f, 56f), Color.white);
                }
                else
                {
                    mOCenterIcon.enabled = false;
                    mOCenterRuneText.enabled = true;
                    mOCenterRuneText.text = UWModernRunePanel.RuneLabel(liSpell).Replace('\n', ' ');
                }

                string lsName = UWModernRunePanel.SpellName(liSpell);
                mOCenterTitleText.text = fShorten(lsName, 18);
                mOCenterTitleText.color = ColTextBright;

                if (UWRunicMagic.TryGetSpell(liSpell, out UWRunicMagic.Spell lOSpell))
                {
                    UWSpellCasting.CastCheckEnum leCheck = UWModernRunePanel.CastCheck(liSpell);
                    string lsStatus = leCheck == UWSpellCasting.CastCheckEnum.NotEnoughMana ? "Low MP"
                        : leCheck == UWSpellCasting.CastCheckEnum.RuneMissing ? "Missing Rune"
                        : leCheck == UWSpellCasting.CastCheckEnum.NotExperienced ? "Above Circle"
                        : ("C" + lOSpell.Level + " · " + lOSpell.ManaCost + " MP");
                    mOCenterSubtitleText.text = lsStatus;
                    mOCenterSubtitleText.color = leCheck == UWSpellCasting.CastCheckEnum.Ok ? ColTextCyan : ColTextAmber;
                }
                else
                {
                    mOCenterSubtitleText.text = "Slot " + (miSelectedSlot + 1);
                    mOCenterSubtitleText.color = ColTextGold;
                }

                mOCenterHintText.text = meMode != ModeEnum.Use ? "Replace Slot " + (miSelectedSlot + 1)
                    : mbClearMode ? "Trigger: Unpin"
                    : "Trigger / Release: Cast";
                return;
            }

            if (lOItem != null)
            {
                mOCenterRuneText.enabled = false;
                Texture2D lOItemTex = fGetItemTexture(lOItem.ID);

                if (lOItemTex != null)
                    fApplyIcon(mOCenterIcon, lOItemTex, new Rect(WheelCenterX - 28f, WheelCenterY + 14f, 56f, 56f), Color.white);
                else
                    mOCenterIcon.enabled = false;

                mOCenterTitleText.text = fShorten(fFormatItemName(lOItem), 18);
                mOCenterTitleText.color = ColTextBright;

                int liCount = UWStackRules.CountAtLeastOne(lOItem);
                bool lbWeapon = UWObjectIds.IsHandWeapon(lOItem.ID);
                mOCenterSubtitleText.text = lbWeapon ? "Weapon · Equip/Draw"
                    : liCount > 1 ? ("Qty " + liCount + " · Slot " + (miSelectedSlot + 1))
                    : ("Slot " + (miSelectedSlot + 1));
                mOCenterSubtitleText.color = ColTextGold;

                mOCenterHintText.text = meMode != ModeEnum.Use ? "Replace Slot " + (miSelectedSlot + 1)
                    : mbClearMode ? "Trigger: Unpin"
                    : (lbWeapon ? "Trigger / Release: Equip" : "Trigger / Release: Use");
                return;
            }

            // Empty slot highlighted
            mOCenterIcon.enabled = false;
            mOCenterRuneText.enabled = false;
            mOCenterTitleText.text = "Slot " + (miSelectedSlot + 1) + " (Empty)";
            mOCenterTitleText.color = meMode != ModeEnum.Use ? ColTextCyan : ColTextDim;
            mOCenterSubtitleText.text = meMode != ModeEnum.Use ? "Trigger to pin here" : "Pin from Bag or Runes";
            mOCenterSubtitleText.color = meMode != ModeEnum.Use ? ColTextBright : ColTextDim;
            mOCenterHintText.text = "B: Close";
            return;
        }

        // Center hub idle / neutral stick
        mOCenterIcon.enabled = false;
        mOCenterRuneText.enabled = false;

        if (lbFlash)
        {
            mOCenterTitleText.text = msStatusFlash;
            mOCenterTitleText.color = ColTextCyan;
            mOCenterSubtitleText.text = "Saved with game";
            mOCenterSubtitleText.color = ColTextGold;
            mOCenterHintText.text = "Tilt Stick or Aim · B: Close";
            return;
        }

        bool lbAnyBound = false;

        if (lOBar != null)
        {
            for (int i = 0; i < WheelSlotCount; i++)
            {
                if (lOBar.GetSlotSpell(i) >= 0 || lOBar.GetSlotItem(i) != null)
                {
                    lbAnyBound = true;
                    break;
                }
            }
        }

        if (meMode != ModeEnum.Use)
        {
            mOCenterTitleText.text = "PIN FAVORITE";
            mOCenterTitleText.color = ColTextCyan;
            mOCenterSubtitleText.text = "Choose any wedge 1–8";
            mOCenterSubtitleText.color = ColTextBright;
            mOCenterHintText.text = "B: Cancel";
        }
        else if (!lbAnyBound)
        {
            mOCenterTitleText.text = "NO FAVORITES YET";
            mOCenterTitleText.color = ColTextGold;
            mOCenterSubtitleText.text = "Pin items or spells";
            mOCenterSubtitleText.color = ColTextBright;
            mOCenterHintText.text = "Open Bag or Runes below";
        }
        else
        {
            mOCenterTitleText.text = mbClearMode ? "UNPIN MODE" : "QUICK WHEEL";
            mOCenterTitleText.color = mbClearMode ? ColTextAmber : ColTextGold;
            mOCenterSubtitleText.text = "Tilt R-Stick or Aim";
            mOCenterSubtitleText.color = ColTextBright;
            mOCenterHintText.text = "Trigger/A: Use · B: Close";
        }
    }

    private void fUpdateBottomButtons()
    {
        bool lbBagHover = mbHasLaserHover && mOBagBtnRect.Contains(mOLaserLocalPos);
        bool lbClearHover = mbHasLaserHover && mOClearBtnRect.Contains(mOLaserLocalPos);
        bool lbRunesHover = mbHasLaserHover && mORunesBtnRect.Contains(mOLaserLocalPos);

        mOBagBtnImg.color = lbBagHover ? ColBtnHover : ColBtnIdle;
        mORunesBtnImg.color = lbRunesHover ? ColBtnHover : ColBtnIdle;

        if (meMode != ModeEnum.Use)
        {
            mOClearBtnText.text = "CANCEL PIN";
            mOClearBtnImg.color = lbClearHover ? ColBtnHover : ColBtnActiveClear;
        }
        else
        {
            mOClearBtnText.text = mbClearMode ? "DONE UNPIN" : "UNPIN SLOT";
            mOClearBtnImg.color = mbClearMode
                ? (lbClearHover ? ColBtnHover : ColBtnActiveClear)
                : (lbClearHover ? ColBtnHover : ColBtnIdle);
        }
    }

    // ------------------------------------------------- World Placement (with dynamic wall clearance)

    private void fSnapInFrontOfPlayer()
    {
        Camera lOCam = (mORig != null && mORig.XrCamera != null) ? mORig.XrCamera : Camera.main;

        if (lOCam == null)
            return;

        mOAnchorEyePos = lOCam.transform.position;
        Vector3 lOFwd = lOCam.transform.forward;
        lOFwd.y = 0f;

        if (lOFwd.sqrMagnitude < 0.0001f)
            lOFwd = mORig != null ? mORig.transform.forward : Vector3.forward;

        mOAnchorForward = lOFwd.normalized;
        mOAnchorRight = Vector3.Cross(Vector3.up, mOAnchorForward).normalized;
        mOAnchorUp = Vector3.up;
        mbAnchorValid = true;
        fUpdateWheelTransform();
    }

    private void fUpdateWheelTransform()
    {
        if (mOCanvasGo == null)
            return;

        if (!mbAnchorValid)
        {
            fSnapInFrontOfPlayer();

            if (!mbAnchorValid)
                return;
        }

        Camera lOCam = (mORig != null && mORig.XrCamera != null) ? mORig.XrCamera : Camera.main;
        Vector3 lOEyePos = lOCam != null ? lOCam.transform.position : mOAnchorEyePos;

        float lfScale = mORig != null ? mORig.UnitsPerMeter : 25f;
        float lfDesiredDist = mfDistanceMeters * lfScale;
        float lfEffectiveDist = lfDesiredDist;

        // Pull closer to the player if standing near a dungeon wall so the wheel never clips behind walls.
        UWWorldPicker.Measurement lOWallCheck = UWWorldPicker.Measure(new Ray(lOEyePos, mOAnchorForward), lfDesiredDist + (0.08f * lfScale));

        if (lOWallCheck.HasFrontmost)
        {
            float lfMinDist = 0.42f * lfScale;
            lfEffectiveDist = Mathf.Clamp(lOWallCheck.FrontmostHit.Distance - (0.08f * lfScale), lfMinDist, lfDesiredDist);
        }

        float lfDistRatio = lfDesiredDist > 0.001f ? (lfEffectiveDist / lfDesiredDist) : 1f;
        Vector3 lOPos = lOEyePos
            + (mOAnchorForward * lfEffectiveDist)
            + (mOAnchorUp * (mfVerticalOffsetMeters * lfScale * lfDistRatio));

        mOCanvasGo.transform.position = lOPos;
        mOCanvasGo.transform.rotation = Quaternion.LookRotation(mOAnchorForward, mOAnchorUp);

        float lfWorldHeight = mfWheelHeightMeters * lfScale * lfDistRatio;
        float lfUnitScale = lfWorldHeight / CanvasH;
        mOCanvasGo.transform.localScale = Vector3.one * lfUnitScale;
    }

    // ------------------------------------------------- Helpers

    private static int fDirectionToWedge(float pfX, float pfY)
    {
        // Clockwise from 12 o'clock (+Y = 0°, +X = 90°, -Y = 180°, -X = 270°)
        float lfAngle = Mathf.Atan2(pfX, pfY) * Mathf.Rad2Deg;

        if (lfAngle < 0f)
            lfAngle += 360f;

        return Mathf.FloorToInt(((lfAngle + 22.5f) % 360f) / 45f) % WheelSlotCount;
    }

    private bool fIsOverAnyBottomButton(Vector2 pOPos)
    {
        return mOBagBtnRect.Contains(pOPos) || mOClearBtnRect.Contains(pOPos) || mORunesBtnRect.Contains(pOPos);
    }

    private static string fFormatItemName(UWObject pOItem)
    {
        if (pOItem == null)
            return string.Empty;

        if (UWModernUi.Data != null)
        {
            string lsName = UWText.ObjectLabel(UWModernUi.Data, pOItem.ID, 1, false);

            if (!string.IsNullOrEmpty(lsName))
                return char.IsUpper(lsName[0]) ? lsName : (char.ToUpperInvariant(lsName[0]) + lsName.Substring(1));
        }

        return "Item #" + pOItem.ID;
    }

    private static string fShorten(string psText, int piMax)
    {
        if (string.IsNullOrEmpty(psText) || psText.Length <= piMax)
            return psText ?? string.Empty;

        return psText.Substring(0, Mathf.Max(1, piMax - 1)).TrimEnd() + "…";
    }

    private Texture2D fGetItemTexture(int piObjectId)
    {
        if (UWModernUi.Data == null || UWModernUi.Data.Textures == null || piObjectId < 0)
            return null;

        UWArtStamp lOStamp = UWVersionedTexture.Colours(UWGameRun.IsSecondGame ? 1 : 0);

        if (mOItemTexCache.TryGet(piObjectId, lOStamp, out Texture2D lOTex))
            return lOTex;

        UWTexture lOSource = UWModernUi.Data.Textures.GetTextureByType(UWTexture.TextureTypes.OBJECTS, piObjectId);

        if (lOSource == null)
            return null;

        lOTex = UWTextureFactory.FromTexture(lOSource, FilterMode.Point, "UWVrQuickWheel item " + piObjectId, TextureWrapMode.Clamp);
        return mOItemTexCache.Set(piObjectId, lOStamp, lOTex);
    }

    private Texture2D fGetSpellTexture(int piSequence)
    {
        UWTexture lOSource = UWModernRunePanel.SpellIcon(piSequence);

        if (lOSource == null)
            return null;

        UWArtStamp lOStamp = UWVersionedTexture.Colours(UWGameRun.IsSecondGame ? 1 : 0);

        if (mOSpellTexCache.TryGet(piSequence, lOStamp, out Texture2D lOTex))
            return lOTex;

        lOTex = UWTextureFactory.FromTexture(lOSource, FilterMode.Point, "UWVrQuickWheel spell " + piSequence, TextureWrapMode.Clamp);
        return mOSpellTexCache.Set(piSequence, lOStamp, lOTex);
    }

    private static void fApplyIcon(RawImage pOImg, Texture2D pOTex, Rect pOBox, Color pOTint)
    {
        if (pOImg == null || pOTex == null)
            return;

        float lfAspect = (pOTex.width * UWModernHudArt.PixelAspectX) / Mathf.Max(1f, pOTex.height);
        float lfH = pOBox.height;
        float lfW = lfH * lfAspect;

        if (lfW > pOBox.width)
        {
            lfW = pOBox.width;
            lfH = lfW / Mathf.Max(0.01f, lfAspect);
        }

        pOImg.enabled = true;
        pOImg.texture = pOTex;
        pOImg.color = pOTint;

        RectTransform lORt = pOImg.rectTransform;
        lORt.anchoredPosition = new Vector2(pOBox.x + ((pOBox.width - lfW) * 0.5f), pOBox.y + ((pOBox.height - lfH) * 0.5f));
        lORt.sizeDelta = new Vector2(lfW, lfH);
    }

    private void fEnsureGameFont()
    {
        Font lOGameFont = UWInterfaceFont.ModernOrInterface;

        if (lOGameFont == null || lOGameFont == mOFont)
            return;

        mOFont = lOGameFont;
        mbHasGameFont = true;

        if (mOCanvasGo == null)
            return;

        Text[] lOAll = mOCanvasGo.GetComponentsInChildren<Text>(true);

        for (int i = 0; i < lOAll.Length; i++)
            lOAll[i].font = mOFont;
    }

    // ------------------------------------------------- Procedural Radial Art

    private static Texture2D fBuildWheelRingTexture(int piSize)
    {
        Color32[] lyPx = new Color32[piSize * piSize];
        float lfCenter = (piSize - 1) * 0.5f;
        float lfOuterR = piSize * 0.495f;
        float lfInnerR = piSize * (WheelInnerRadius / WheelVisualDiameter);
        float lfRimWidth = 3.2f;
        float lfSpokeHalfDeg = 0.85f;

        Color lOBg = new Color(0.08f, 0.07f, 0.06f, 0.90f);
        Color lOBgOuter = new Color(0.12f, 0.10f, 0.08f, 0.94f);
        Color lORim = new Color(0.74f, 0.59f, 0.32f, 0.96f);
        Color lOSpoke = new Color(0.55f, 0.44f, 0.24f, 0.72f);

        for (int y = 0; y < piSize; y++)
        {
            float lfDy = y - lfCenter;

            for (int x = 0; x < piSize; x++)
            {
                float lfDx = x - lfCenter;
                float lfDist = Mathf.Sqrt((lfDx * lfDx) + (lfDy * lfDy));

                if (lfDist < (lfInnerR - 1.5f) || lfDist > (lfOuterR + 1.5f))
                {
                    lyPx[(y * piSize) + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                float lfOuterCov = Mathf.Clamp01(lfOuterR - lfDist + 1f);
                float lfInnerCov = Mathf.Clamp01(lfDist - lfInnerR + 1f);
                float lfRingAlpha = lfOuterCov * lfInnerCov;

                float lfT = Mathf.Clamp01((lfDist - lfInnerR) / Mathf.Max(1f, lfOuterR - lfInnerR));
                Color lOCol = Color.Lerp(lOBg, lOBgOuter, lfT);

                // Radial spoke dividers at 22.5° + k*45°
                float lfAng = Mathf.Atan2(lfDx, lfDy) * Mathf.Rad2Deg;
                if (lfAng < 0f) lfAng += 360f;
                float lfMod = (lfAng + 22.5f) % 45f;
                float lfSpokeDistDeg = Mathf.Min(lfMod, 45f - lfMod);
                float lfSpokeFactor = 1f - Mathf.Clamp01((lfSpokeDistDeg - (lfSpokeHalfDeg * 0.4f)) / (lfSpokeHalfDeg * 0.6f));

                if (lfSpokeFactor > 0f)
                    lOCol = Color.Lerp(lOCol, lOSpoke, lfSpokeFactor * 0.85f);

                // Inner & outer gold rims
                if (lfDist >= (lfOuterR - lfRimWidth) || lfDist <= (lfInnerR + lfRimWidth))
                    lOCol = lORim;

                lOCol.a *= lfRingAlpha;
                lyPx[(y * piSize) + x] = lOCol;
            }
        }

        return UWTextureFactory.FromColours(lyPx, piSize, piSize, FilterMode.Bilinear, TextureWrapMode.Clamp, "UWVrQuickWheel ring");
    }

    private static Texture2D fBuildWedgeHighlightTexture(int piSize)
    {
        Color32[] lyPx = new Color32[piSize * piSize];
        float lfCenter = (piSize - 1) * 0.5f;
        float lfOuterR = (piSize * 0.495f) - 2.5f;
        float lfInnerR = (piSize * (WheelInnerRadius / WheelVisualDiameter)) + 2.5f;

        for (int y = 0; y < piSize; y++)
        {
            float lfDy = y - lfCenter;

            for (int x = 0; x < piSize; x++)
            {
                float lfDx = x - lfCenter;
                float lfDist = Mathf.Sqrt((lfDx * lfDx) + (lfDy * lfDy));

                if (lfDist < (lfInnerR - 1f) || lfDist > (lfOuterR + 1f))
                {
                    lyPx[(y * piSize) + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                // Centered around North (+Y, angle 0): -22.5°..+22.5°
                float lfAng = Mathf.Abs(Mathf.Atan2(lfDx, lfDy) * Mathf.Rad2Deg);

                if (lfAng > 23.0f)
                {
                    lyPx[(y * piSize) + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                float lfAngCov = 1f - Mathf.Clamp01((lfAng - 21.8f) / 1.0f);
                float lfOuterCov = Mathf.Clamp01(lfOuterR - lfDist + 1f);
                float lfInnerCov = Mathf.Clamp01(lfDist - lfInnerR + 1f);
                float lfAlpha = lfAngCov * lfOuterCov * lfInnerCov;

                // Brighten outer edge slightly for a crisp radial glow.
                float lfRimBoost = (lfDist > (lfOuterR - 6f)) ? 1f : 0.72f;
                lyPx[(y * piSize) + x] = new Color(1f, 1f, 1f, lfAlpha * lfRimBoost);
            }
        }

        return UWTextureFactory.FromColours(lyPx, piSize, piSize, FilterMode.Bilinear, TextureWrapMode.Clamp, "UWVrQuickWheel wedge");
    }

    private static Texture2D fBuildCenterDiscTexture(int piSize)
    {
        Color32[] lyPx = new Color32[piSize * piSize];
        float lfCenter = (piSize - 1) * 0.5f;
        float lfOuterR = piSize * 0.49f;
        float lfRimWidth = 3.5f;

        Color lOFill = new Color(0.09f, 0.08f, 0.06f, 0.96f);
        Color lORim = new Color(0.76f, 0.61f, 0.34f, 0.98f);

        for (int y = 0; y < piSize; y++)
        {
            float lfDy = y - lfCenter;

            for (int x = 0; x < piSize; x++)
            {
                float lfDx = x - lfCenter;
                float lfDist = Mathf.Sqrt((lfDx * lfDx) + (lfDy * lfDy));

                if (lfDist > (lfOuterR + 1.5f))
                {
                    lyPx[(y * piSize) + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                float lfCov = Mathf.Clamp01(lfOuterR - lfDist + 1f);
                Color lOCol = lfDist >= (lfOuterR - lfRimWidth) ? lORim : lOFill;
                lOCol.a *= lfCov;
                lyPx[(y * piSize) + x] = lOCol;
            }
        }

        return UWTextureFactory.FromColours(lyPx, piSize, piSize, FilterMode.Bilinear, TextureWrapMode.Clamp, "UWVrQuickWheel center");
    }

    // ------------------------------------------------- Canvas Construction

    private void fBuildCanvas()
    {
        mOFont = UWInterfaceFont.ModernOrInterface;
        mbHasGameFont = mOFont != null;

        if (mOFont == null)
            mOFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        if (mOFont == null)
            mOFont = Resources.GetBuiltinResource<Font>("Arial.ttf");

        mORingTex = fBuildWheelRingTexture(512);
        mOWedgeTex = fBuildWedgeHighlightTexture(512);
        mOCenterDiscTex = fBuildCenterDiscTexture(256);
        mODrawnRingTex = UWModernActionBar.BuildRing(128, 59f, 6f);

        mOCanvasGo = new GameObject("VR Quick-Cast Wheel");
        mOCanvasGo.layer = 0;
        mOCanvasGo.transform.SetParent(transform, false);

        mOOverlayMaterial = new Material(Graphic.defaultGraphicMaterial);
        mOOverlayMaterial.name = "UWVrQuickWheelMat";
        // Standard LEqual depth test + Transparent queue so controller hands stay naturally in front of the
        // wheel and the VR laser pointer (sortingOrder 100, Overlay queue 4010) always draws cleanly on top.
        mOOverlayMaterial.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
        mOOverlayMaterial.renderQueue = 3055;

        Canvas lOCanvas = mOCanvasGo.AddComponent<Canvas>();
        lOCanvas.renderMode = RenderMode.WorldSpace;
        lOCanvas.sortingOrder = 18;

        mOCanvasRect = (RectTransform)mOCanvasGo.transform;
        mOCanvasRect.sizeDelta = new Vector2(CanvasW, CanvasH);

        // Top mode banner
        Image lOBannerBorder = fCreateImage(mOCanvasGo.transform, "BannerBorder", new Rect(78f, CanvasH - 42f, CanvasW - 156f, 38f), ColBorder);
        mOBannerBg = fCreateImage(lOBannerBorder.transform, "BannerBg", new Rect(2f, 2f, CanvasW - 160f, 34f), ColBannerUse);
        mOBannerText = fCreateText(mOBannerBg.transform, "BannerText", new Rect(6f, 0f, CanvasW - 172f, 34f),
            16, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold);

        // Radial wheel backdrop ring (centered at WheelCenterX, WheelCenterY)
        RawImage lORing = fCreateRawImageCentered(mOCanvasGo.transform, "WheelRing", WheelCenterX, WheelCenterY, WheelVisualDiameter, WheelVisualDiameter);
        lORing.texture = mORingTex;

        // Rotating 45° wedge highlight slice
        mOWedgeHighlight = fCreateRawImageCentered(mOCanvasGo.transform, "WedgeHighlight", WheelCenterX, WheelCenterY, WheelVisualDiameter, WheelVisualDiameter);
        mOWedgeHighlight.texture = mOWedgeTex;
        mOWedgeHighlight.enabled = false;

        // 8 radial slot nodes (clockwise from 12 o'clock)
        for (int i = 0; i < WheelSlotCount; i++)
        {
            float lfAngleRad = i * 45f * Mathf.Deg2Rad;
            float lfCx = WheelCenterX + (Mathf.Sin(lfAngleRad) * SlotOrbitRadius);
            float lfCy = WheelCenterY + (Mathf.Cos(lfAngleRad) * SlotOrbitRadius);

            const float lfNodeW = 104f;
            const float lfNodeH = 92f;
            float lfLeft = lfCx - (lfNodeW * 0.5f);
            float lfBottom = lfCy - (lfNodeH * 0.5f);

            Rect lOIconBox = new Rect(lfLeft + 22f, lfBottom + 24f, 60f, 54f);

            RawImage lODrawnRing = fCreateRawImage(mOCanvasGo.transform, "DrawnRing_" + i,
                new Rect(lfLeft + 18f, lfBottom + 20f, 68f, 62f));
            lODrawnRing.texture = mODrawnRingTex;
            lODrawnRing.enabled = false;

            RawImage lOIcon = fCreateRawImage(mOCanvasGo.transform, "Icon_" + i, lOIconBox);
            lOIcon.enabled = false;

            Text lORunes = fCreateText(mOCanvasGo.transform, "Runes_" + i,
                new Rect(lfLeft + 8f, lfBottom + 24f, lfNodeW - 16f, 54f),
                17, TextAnchor.MiddleCenter, ColTextCyan, FontStyle.Bold);
            lORunes.lineSpacing = 0.85f;
            lORunes.enabled = false;

            Text lONum = fCreateText(mOCanvasGo.transform, "Num_" + i,
                new Rect(lfLeft + 6f, lfBottom + 66f, 24f, 22f),
                14, TextAnchor.UpperLeft, ColTextDim, FontStyle.Bold);
            lONum.text = (i + 1).ToString();

            Text lOCount = fCreateText(mOCanvasGo.transform, "Count_" + i,
                new Rect(lfLeft + 46f, lfBottom + 24f, 52f, 22f),
                15, TextAnchor.LowerRight, ColTextGold, FontStyle.Bold);
            lOCount.enabled = false;

            Text lOLabel = fCreateText(mOCanvasGo.transform, "Label_" + i,
                new Rect(lfLeft - 6f, lfBottom + 2f, lfNodeW + 12f, 22f),
                13, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold);

            mOSlots[i] = new WedgeSlotUi
            {
                Icon = lOIcon,
                DrawnRing = lODrawnRing,
                SpellRuneText = lORunes,
                SlotNumText = lONum,
                CountText = lOCount,
                ShortLabelText = lOLabel,
                IconHomeRect = lOIconBox
            };
        }

        // Center hub medallion
        float lfHubDiam = WheelInnerRadius * 2.02f;
        RawImage lOCenterDisc = fCreateRawImageCentered(mOCanvasGo.transform, "CenterDisc", WheelCenterX, WheelCenterY, lfHubDiam, lfHubDiam);
        lOCenterDisc.texture = mOCenterDiscTex;

        mOCenterIcon = fCreateRawImage(mOCanvasGo.transform, "CenterIcon", new Rect(WheelCenterX - 28f, WheelCenterY + 14f, 56f, 56f));
        mOCenterIcon.enabled = false;

        mOCenterRuneText = fCreateText(mOCanvasGo.transform, "CenterRunes", new Rect(WheelCenterX - 82f, WheelCenterY + 24f, 164f, 36f),
            18, TextAnchor.MiddleCenter, ColTextCyan, FontStyle.Bold);
        mOCenterRuneText.enabled = false;

        mOCenterTitleText = fCreateText(mOCanvasGo.transform, "CenterTitle", new Rect(WheelCenterX - 92f, WheelCenterY - 22f, 184f, 30f),
            17, TextAnchor.MiddleCenter, ColTextBright, FontStyle.Bold);

        mOCenterSubtitleText = fCreateText(mOCanvasGo.transform, "CenterSub", new Rect(WheelCenterX - 92f, WheelCenterY - 48f, 184f, 24f),
            14, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Normal);

        mOCenterHintText = fCreateText(mOCanvasGo.transform, "CenterHint", new Rect(WheelCenterX - 92f, WheelCenterY - 76f, 184f, 24f),
            12, TextAnchor.MiddleCenter, ColTextDim, FontStyle.Normal);

        // Bottom utility pills: BAG | UNPIN SLOT | RUNES
        mOBagBtnRect = new Rect(118f, 16f, 134f, 44f);
        mOClearBtnRect = new Rect(266f, 16f, 148f, 44f);
        mORunesBtnRect = new Rect(428f, 16f, 134f, 44f);

        mOBagBtnImg = fCreateBorderedButton(mOCanvasGo.transform, "BagBtn", mOBagBtnRect, ColBtnIdle, "SATCHEL", 16, ColTextBright);
        mOClearBtnImg = fCreateBorderedButton(mOCanvasGo.transform, "ClearBtn", mOClearBtnRect, ColBtnIdle, "UNPIN SLOT", 15, ColTextBright);
        mOClearBtnText = mOClearBtnImg.GetComponentInChildren<Text>();
        mORunesBtnImg = fCreateBorderedButton(mOCanvasGo.transform, "RunesBtn", mORunesBtnRect, ColBtnIdle, "RUNES", 16, ColTextBright);

        mOCanvasGo.SetActive(false);
    }

    private Image fCreateBorderedButton(Transform pOParent, string psName, Rect pORect, Color pOBg, string psLabel, int piFontSize, Color pOTextColor)
    {
        Image lOBorder = fCreateImage(pOParent, psName + "_Border", pORect, ColBorder);
        Image lOBg = fCreateImage(lOBorder.transform, psName, new Rect(2f, 2f, pORect.width - 4f, pORect.height - 4f), pOBg);
        Text lOText = fCreateText(lOBg.transform, "Label", new Rect(0f, 0f, pORect.width - 4f, pORect.height - 4f), piFontSize, TextAnchor.MiddleCenter, pOTextColor, FontStyle.Bold);
        lOText.text = psLabel;
        return lOBg;
    }

    private Image fCreateImage(Transform pOParent, string psName, Rect pORect, Color pOColor)
    {
        GameObject lOGo = new GameObject(psName);
        lOGo.layer = 0;
        lOGo.transform.SetParent(pOParent, false);
        Image lOImg = lOGo.AddComponent<Image>();
        lOImg.material = mOOverlayMaterial;
        lOImg.color = pOColor;
        lOImg.raycastTarget = false;
        fSetRect(lOImg.rectTransform, pORect);
        return lOImg;
    }

    private RawImage fCreateRawImage(Transform pOParent, string psName, Rect pORect)
    {
        GameObject lOGo = new GameObject(psName);
        lOGo.layer = 0;
        lOGo.transform.SetParent(pOParent, false);
        RawImage lOImg = lOGo.AddComponent<RawImage>();
        lOImg.material = mOOverlayMaterial;
        lOImg.raycastTarget = false;
        fSetRect(lOImg.rectTransform, pORect);
        return lOImg;
    }

    private RawImage fCreateRawImageCentered(Transform pOParent, string psName, float pfCenterX, float pfCenterY, float pfW, float pfH)
    {
        GameObject lOGo = new GameObject(psName);
        lOGo.layer = 0;
        lOGo.transform.SetParent(pOParent, false);
        RawImage lOImg = lOGo.AddComponent<RawImage>();
        lOImg.material = mOOverlayMaterial;
        lOImg.raycastTarget = false;

        RectTransform lORt = lOImg.rectTransform;
        lORt.anchorMin = Vector2.zero;
        lORt.anchorMax = Vector2.zero;
        lORt.pivot = new Vector2(0.5f, 0.5f);
        lORt.anchoredPosition = new Vector2(pfCenterX, pfCenterY);
        lORt.sizeDelta = new Vector2(pfW, pfH);
        return lOImg;
    }

    private Text fCreateText(Transform pOParent, string psName, Rect pORect, int piFontSize, TextAnchor peAlign, Color pOColor, FontStyle peStyle)
    {
        GameObject lOGo = new GameObject(psName);
        lOGo.layer = 0;
        lOGo.transform.SetParent(pOParent, false);
        Text lOText = lOGo.AddComponent<Text>();
        lOText.material = mOOverlayMaterial;
        lOText.font = mOFont;
        lOText.fontSize = piFontSize;
        lOText.fontStyle = peStyle;
        lOText.alignment = peAlign;
        lOText.color = pOColor;
        lOText.horizontalOverflow = HorizontalWrapMode.Overflow;
        lOText.verticalOverflow = VerticalWrapMode.Overflow;
        lOText.raycastTarget = false;
        fSetRect(lOText.rectTransform, pORect);
        return lOText;
    }

    private static void fSetRect(RectTransform pORect, Rect pOBounds)
    {
        pORect.anchorMin = Vector2.zero;
        pORect.anchorMax = Vector2.zero;
        pORect.pivot = Vector2.zero;
        pORect.anchoredPosition = pOBounds.position;
        pORect.sizeDelta = pOBounds.size;
    }
}
