using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UWDataImport;
using UWDataImport.Presentation;
using UWDataImport.UWData;

/// <summary>
/// In-progress VR UI World-Space Satchel Board (Inventory, Equipment Paperdoll, Nested Containers, & Character Stats):
/// - Summoned via Left Y (or F6) in the InProgress VR UI state.
/// - Three-wing layout:
///     Left wing   = Equipment (all 11 Underworld BodySlots) or Character Stats/Skills toggle
///     Center wing = Main 8-slot Backpack
///     Right wing  = Currently opened nested container (sack, pouch, box, chest) with Up/Scroll/Close
/// - Bottom inspector strip shows hovered/held item details (name, enchantment, charges, weight) and quick actions
///   (Use/Open, Equip, Eat, Drop, Put Back).
/// - Tap Trigger on a slot to pick up / place / stack / swap / equip; Hold Trigger (0.34s) to direct-use or open a bag;
///   Right B to inspect/read onto the floating VR message scroll.
/// - Uses standard depth testing (ZTest LEqual, sortingOrder 15) + dynamic wall clearance so controller hands stay
///   naturally in front of the board and the laser pointer (sortingOrder 100) always renders cleanly on top.
///
/// Works for both UW1 and UW2 via UWModernUi.Session.Inventory & UWInventoryModel.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 30)]
public sealed class UWVrInventoryBoard : MonoBehaviour
{
    public enum LeftTabEnum
    {
        Gear = 0,
        Stats = 1,
        Vr = 2
    }

    [Header("Floating Satchel Layout (real-world meters)")]
    [Tooltip("Distance of the floating Satchel Board in front of the player's eyes (meters).")]
    [SerializeField]
    private float mfDistanceMeters = 1.08f;

    [Tooltip("Vertical offset relative to eye level (meters).")]
    [SerializeField]
    private float mfVerticalOffsetMeters = -0.05f;

    [Tooltip("Physical height of the floating Satchel Board (meters).")]
    [SerializeField]
    private float mfBoardHeightMeters = 0.56f;

    private const float CanvasW = 920f;
    private const float CanvasH = 620f;
    private const float HoldUseSeconds = 0.34f;
    private const int VisibleSkillRows = 8;

    private static readonly Color ColBorder = new Color(0.68f, 0.54f, 0.30f, 0.92f);
    private static readonly Color ColBg = new Color(0.08f, 0.07f, 0.06f, 0.94f);
    private static readonly Color ColHeaderBg = new Color(0.14f, 0.11f, 0.08f, 0.96f);
    private static readonly Color ColWingBg = new Color(0.11f, 0.09f, 0.07f, 0.88f);
    private static readonly Color ColSlotIdle = new Color(0.16f, 0.13f, 0.10f, 0.92f);
    private static readonly Color ColSlotHover = new Color(0.38f, 0.30f, 0.16f, 0.96f);
    private static readonly Color ColSlotActiveBag = new Color(0.24f, 0.34f, 0.48f, 0.96f);
    private static readonly Color ColSlotMainHand = new Color(0.22f, 0.17f, 0.11f, 0.96f);
    private static readonly Color ColTabActive = new Color(0.32f, 0.24f, 0.13f, 0.98f);
    private static readonly Color ColTabIdle = new Color(0.15f, 0.12f, 0.09f, 0.92f);
    private static readonly Color ColTabHover = new Color(0.42f, 0.32f, 0.18f, 0.98f);
    private static readonly Color ColBtnAction = new Color(0.24f, 0.34f, 0.48f, 0.96f);
    private static readonly Color ColBtnActionHover = new Color(0.34f, 0.48f, 0.68f, 1.0f);
    private static readonly Color ColBtnDrop = new Color(0.42f, 0.20f, 0.16f, 0.96f);
    private static readonly Color ColBtnDropHover = new Color(0.58f, 0.26f, 0.20f, 1.0f);
    private static readonly Color ColBtnDisabled = new Color(0.15f, 0.14f, 0.13f, 0.78f);
    private static readonly Color ColTextBright = new Color(0.97f, 0.93f, 0.82f, 1f);
    private static readonly Color ColTextGold = new Color(0.98f, 0.84f, 0.44f, 1f);
    private static readonly Color ColTextAmber = new Color(0.96f, 0.68f, 0.34f, 1f);
    private static readonly Color ColTextGreen = new Color(0.55f, 0.95f, 0.62f, 1f);
    private static readonly Color ColTextDim = new Color(0.56f, 0.54f, 0.50f, 1f);

    private enum SlotKindEnum
    {
        None,
        Equip,
        Backpack,
        Container
    }

    private sealed class SlotUi
    {
        public SlotKindEnum Kind;
        public UWArmorItemMap.BodySlot EquipSlot;
        public int Index;
        public Rect Bounds;
        public Image Background;
        public Image Border;
        public RawImage Icon;
        public Text LabelText;
        public Text CountText;
        public Text BagBadge;
    }

    private UWVrRig mORig;
    private GameObject mOCanvasGo;
    private RectTransform mOCanvasRect;
    private Material mOOverlayMaterial;
    private Font mOFont;

    private bool mbOpen;
    private LeftTabEnum meLeftTab = LeftTabEnum.Gear;
    private float mfAnchorYaw;
    private bool mbAnchorValid;

    // Header UI
    private Rect mOGearTabRect;
    private Rect mOStatsTabRect;
    private Rect mOVrTabRect;
    private Rect mOCloseBtnRect;
    private Image mOGearTabImg;
    private Image mOStatsTabImg;
    private Image mOVrTabImg;
    private Image mOCloseBtnImg;
    private Text mOWeightText;
    private Image mOWeightBarFill;

    // Left Wing: Gear (authentic original paperdoll), Stats, & VR Comfort Settings
    private GameObject mOGearRoot;
    private GameObject mOStatsRoot;
    private GameObject mOVrRoot;
    private readonly List<SlotUi> mOEquipSlots = new List<SlotUi>(11);
    private Image mOPaperdollBorder;
    private RawImage mOPaperdollPage;
    private RawImage mOPaperdollFigure;
    private Rect mOPageRect;
    private float mfPageScale = 1f;
    private readonly UWVersionedTexture mOPageArt = new UWVersionedTexture();
    private readonly UWVersionedTexture mOFreeBody = new UWVersionedTexture();
    private Vector2Int mOFreeBodyAt;
    private readonly SlotUi[] mOPaperdollIconSlots = new SlotUi[6];
    private readonly Image[,] mOPaperdollOutlines = new Image[6, 4];
    private Image mOBodyHoverFill;
    private readonly Image[] mOBodyHoverEdges = new Image[4];
    private readonly Rect[] mOFootRects = new Rect[2];
    private readonly Image[] mOFootTints = new Image[2];
    private readonly Image[,] mOFootOutlines = new Image[2, 4];
    private readonly RawImage[] mOFootIcons = new RawImage[2];
    private static readonly int[] msFootObjectIds = { 289, 41 };
    private const int FootButtonInset = 3;
    private const int SleepExtraInset = 2;
    private Text mOSlotHintText;
    private Rect mOEatBtnRect;
    private Image mOEatBtnImg;
    private Text mOEatBtnText;

    private Text mOCharHeaderText;
    private readonly Text[] mOStatTexts = new Text[UWCharacterSheet.ValueCount];
    private Text mOSkillPointsText;
    private readonly Text[] mOSkillNameTexts = new Text[VisibleSkillRows];
    private readonly Text[] mOSkillValTexts = new Text[VisibleSkillRows];
    private Rect mOSkillUpRect;
    private Rect mOSkillDownRect;
    private Image mOSkillUpImg;
    private Image mOSkillDownImg;
    private float mfSkillScroll;
    private readonly UWCharacterSheet mOSheet = new UWCharacterSheet(UWCharacterSheet.SpellingEnum.Readable, 0);

    // Left Wing: VR Comfort Settings controls
    private Rect mOVrTurnModeRect;
    private Image mOVrTurnModeImg;
    private Text mOVrTurnModeText;
    private Text mOVrTurnRateLabel;
    private Rect mOVrTurnRateDownRect;
    private Rect mOVrTurnRateUpRect;
    private Image mOVrTurnRateDownImg;
    private Image mOVrTurnRateUpImg;
    private Text mOVrTurnRateValText;
    private Rect mOVrMoveDirRect;
    private Image mOVrMoveDirImg;
    private Text mOVrMoveDirText;
    private Rect mOVrHeightDownRect;
    private Rect mOVrHeightUpRect;
    private Image mOVrHeightDownImg;
    private Image mOVrHeightUpImg;
    private Text mOVrHeightValText;
    private Rect mOVrVignetteRect;
    private Image mOVrVignetteImg;
    private Text mOVrVignetteText;
    private Rect mOVrHudModeRect;
    private Image mOVrHudModeImg;
    private Text mOVrHudModeText;
    private Rect mOVrRecenterRect;
    private Image mOVrRecenterImg;
    private Rect mOVrResetRect;
    private Image mOVrResetImg;

    // Center Wing: Backpack (8 slots)
    private readonly List<SlotUi> mOBackpackSlots = new List<SlotUi>(UWInventoryModel.BackpackSize);

    // Right Wing: Open Container (8 visible slots)
    private Text mOBagTitleText;
    private Rect mOBagUpRect;
    private Rect mOBagCloseRect;
    private Image mOBagUpImg;
    private Image mOBagCloseImg;
    private Rect mOBagScrollUpRect;
    private Rect mOBagScrollDownRect;
    private Image mOBagScrollUpImg;
    private Image mOBagScrollDownImg;
    private GameObject mOBagSlotsRoot;
    private Text mOBagEmptyHint;
    private Rect mOBagDropZone;
    private readonly List<SlotUi> mOContainerSlots = new List<SlotUi>(UWInventoryModel.ContainerSlotCount);

    // Bottom Inspector & Action Strip
    private Text mOInspectNameText;
    private Text mOInspectDetailText;
    private Rect mOUseBtnRect;
    private Rect mOEquipBtnRect;
    private Rect mOPinBtnRect;
    private Rect mODropBtnRect;
    private Rect mOReturnBtnRect;
    private Image mOUseBtnImg;
    private Text mOUseBtnText;
    private Image mOEquipBtnImg;
    private Image mOPinBtnImg;
    private Text mOPinBtnText;
    private Image mODropBtnImg;
    private Image mOReturnBtnImg;

    // Floating cursor ghost (follows VR laser on the board when holding an item)
    private RawImage mOCursorGhost;
    private Text mOCursorGhostCount;

    // Hold-to-use / open tracking on slots
    private readonly UWHoldTap mOSlotTrigger = new UWHoldTap(HoldUseSeconds, UWHoldTap.UseKey);
    private SlotUi mOPressedSlot;
    private bool mbPrevTriggerDown;
    private bool mbPrevInspectDown;
    private float mfBagScrollAccum;

    // Hover state
    private bool mbHasHover;
    private Vector2 mOHoverLocalPos;
    private int miLastHoverFrame = -10;

    // True RGBA32 object icon cache (cleaned on destroy / colour change)
    private readonly UWArtCache<int> mOItemTexCache = new UWArtCache<int>();

    public bool IsOpen => mbOpen && mOCanvasGo != null && mOCanvasGo.activeSelf;

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        UWVrMode.InventoryBoard = this;
        fBuildCanvas();
    }

    private void OnEnable()
    {
        UWVrMode.InventoryBoard = this;
    }

    private void OnDisable()
    {
        if (UWVrMode.InventoryBoard == this)
            UWVrMode.InventoryBoard = null;

        Close();
    }

    private void OnDestroy()
    {
        if (UWVrMode.InventoryBoard == this)
            UWVrMode.InventoryBoard = null;

        mOItemTexCache.ReleaseAll();
        mOPageArt.Release();
        mOFreeBody.Release();

        if (mOCanvasGo != null)
            Destroy(mOCanvasGo);

        if (mOOverlayMaterial != null)
            Destroy(mOOverlayMaterial);
    }

    public void Open()
    {
        if (!UWVrMode.IsInProgressUiActive || !UWGameRun.IsWorldRunning)
            return;

        if (UWVrMode.RuneTablet != null && UWVrMode.RuneTablet.IsOpen)
            UWVrMode.RuneTablet.Close();

        if (UWVrMode.QuickWheel != null && UWVrMode.QuickWheel.IsOpen)
            UWVrMode.QuickWheel.Close();

        mbOpen = true;
        mbAnchorValid = false;
        mOSlotTrigger.Cancel();
        mOPressedSlot = null;
        fSnapInFrontOfPlayer();

        if (mOCanvasGo != null && !mOCanvasGo.activeSelf)
            mOCanvasGo.SetActive(true);

        UWVrMode.SendHaptic(true, 0.14f, 0.035f);
    }

    public void Close()
    {
        if (mbOpen)
        {
            // Return any held item cleanly back into the pack so nothing is stranded on the cursor.
            UWInventoryModel lOModel = fModel();

            if (lOModel != null && lOModel.CursorItem != null)
                lOModel.DropCursorItemAnywhere();
        }

        mbOpen = false;
        mbHasHover = false;
        mOSlotTrigger.Cancel();
        mOPressedSlot = null;

        if (mOCanvasGo != null && mOCanvasGo.activeSelf)
            mOCanvasGo.SetActive(false);
    }

    public void Toggle()
    {
        if (mbOpen)
            Close();
        else
            Open();
    }

    /// <summary>Analytically intersects a world-space VR laser ray against the open Satchel Board.</summary>
    public bool TryRaycastBoard(Ray pOWorldRay, float pfMaxDistance, out Vector2 pOCanvasPos, out Vector3 pOHitPoint)
    {
        pOCanvasPos = default;
        pOHitPoint = default;

        if (!mbOpen || mOCanvasGo == null || !mOCanvasGo.activeInHierarchy)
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

        float lfHalfW = CanvasW * 0.5f;
        float lfHalfH = CanvasH * 0.5f;

        if (Mathf.Abs(lOLocal.x) > lfHalfW || Mathf.Abs(lOLocal.y) > lfHalfH)
            return false;

        pOCanvasPos = new Vector2(lOLocal.x + lfHalfW, lOLocal.y + lfHalfH);
        pOHitPoint = lOHitWorld;
        return true;
    }

    /// <summary>Processes VR laser hover, trigger tap/hold, Right B inspect/close, and thumbstick scrolling.</summary>
    public void HandleLaserInput(
        Vector2 pOCanvasPos,
        bool pbTriggerDown,
        bool pbInspectDown,
        float pfScrollAxis,
        bool pbActiveHandLeft)
    {
        mbHasHover = true;
        mOHoverLocalPos = pOCanvasPos;
        miLastHoverFrame = Time.frameCount;

        bool lbTriggerWentDown = pbTriggerDown && !mbPrevTriggerDown;
        bool lbTriggerWentUp = !pbTriggerDown && mbPrevTriggerDown;
        mbPrevTriggerDown = pbTriggerDown;

        bool lbInspectEdge = pbInspectDown && !mbPrevInspectDown;
        mbPrevInspectDown = pbInspectDown;

        // Thumbstick scroll for skills list or open container
        if (Mathf.Abs(pfScrollAxis) > 0.25f)
        {
            if (meLeftTab == LeftTabEnum.Stats && pOCanvasPos.x < 330f)
            {
                float lfMax = Mathf.Max(0f, UWCharacterSheet.SkillEntries - VisibleSkillRows);
                mfSkillScroll = Mathf.Clamp(mfSkillScroll - (pfScrollAxis * 7f * Time.unscaledDeltaTime), 0f, lfMax);
            }
            else if (pOCanvasPos.x > 620f && fModel() != null && fModel().OpenContainer != null)
            {
                mfBagScrollAccum += pfScrollAxis * 5f * Time.unscaledDeltaTime;
                int liStep = (int)mfBagScrollAccum;

                if (liStep != 0)
                {
                    mfBagScrollAccum -= liStep;
                    fModel().ScrollContainer(-liStep * 2);
                }
            }
        }
        else
        {
            mfBagScrollAccum = 0f;
        }

        // Right B: inspect hovered item onto the VR message scroll, or close if not hovering an item.
        if (lbInspectEdge)
        {
            SlotUi lOInspectSlot = fFindSlotAt(pOCanvasPos);
            UWObject lOItem = fGetSlotItem(lOInspectSlot);

            if (lOItem != null && UWModernUi.Session != null && UWModernUi.Session.Inventory != null)
            {
                UWModernUi.Session.Inventory.SayLook(lOItem);
                UWVrMode.SendHaptic(pbActiveHandLeft, 0.12f, 0.03f);
            }
            else
            {
                Close();
            }

            return;
        }

        // Handle active hold/tap on a hovered inventory slot (empty cursor: tap = pick up, hold = use/open).
        if (mOSlotTrigger.IsPressed)
        {
            switch (mOSlotTrigger.Update(pbTriggerDown, lbTriggerWentUp, Time.unscaledTime))
            {
                case UWHoldTap.ResultEnum.Hold:
                    if (mOPressedSlot != null)
                        fHandleSlotHoldUse(mOPressedSlot, pbActiveHandLeft);

                    mOPressedSlot = null;
                    break;

                case UWHoldTap.ResultEnum.Tap:
                    if (mOPressedSlot != null)
                        fHandleSlotTap(mOPressedSlot, pbActiveHandLeft);

                    mOPressedSlot = null;
                    break;
            }

            return;
        }

        if (!lbTriggerWentDown)
            return;

        // 1. Immediate clicks on header / wing / bottom action buttons
        if (fTryHandleButtonClick(pOCanvasPos, pbActiveHandLeft))
            return;

        // 2. Slot clicks
        SlotUi lOHitSlot = fFindSlotAt(pOCanvasPos);

        if (lOHitSlot != null)
        {
            UWInventoryModel lOModel = fModel();
            IUWModernInventory lOInv = fInv();
            UWObject lOSlotItem = fGetSlotItem(lOHitSlot);

            // If holding an item on cursor, or casting a pending item spell, or applying a Use-On item, act immediately on tap.
            bool lbImmediate = lOModel == null
                || lOModel.CursorItem != null
                || lOSlotItem == null
                || (lOInv != null && lOInv.IsItemSpellPending)
                || (UWModernBags.Instance != null && UWModernBags.Instance.IsUsing);

            if (lbImmediate)
            {
                fHandleSlotTap(lOHitSlot, pbActiveHandLeft);
            }
            else
            {
                // Empty cursor on an occupied slot: wait for tap (pick up) vs hold (use / open bag).
                mOPressedSlot = lOHitSlot;
                mOSlotTrigger.Press(Time.unscaledTime);
            }

            return;
        }

        // 3. Clicking empty area of open container wing while holding an item drops it straight into that container.
        UWInventoryModel lOModelDrop = fModel();

        if (lOModelDrop != null && lOModelDrop.CursorItem != null && lOModelDrop.OpenContainer != null
            && mOBagDropZone.Contains(pOCanvasPos))
        {
            if (lOModelDrop.DropCursorItemIntoContainerItem(lOModelDrop.OpenContainer, true))
                UWVrMode.SendHaptic(pbActiveHandLeft, 0.14f, 0.03f);
            else
                UWVrMode.SendHaptic(pbActiveHandLeft, 0.06f, 0.02f);
        }
    }

    /// <summary>Called when the board is open but the laser is pointing off it (resets trigger/hold tracking).</summary>
    public void ClearLaserHover(bool pbTriggerDown, bool pbInspectDown)
    {
        mbPrevTriggerDown = pbTriggerDown;
        mbPrevInspectDown = pbInspectDown;
        mOSlotTrigger.Cancel();
        mOPressedSlot = null;
        mbHasHover = false;
    }

    // ------------------------------------------------- Slot & Button Actions

    private bool fTryHandleButtonClick(Vector2 pOCanvasPos, bool pbHandLeft)
    {
        if (mOGearTabRect.Contains(pOCanvasPos))
        {
            meLeftTab = LeftTabEnum.Gear;
            UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
            return true;
        }

        if (mOStatsTabRect.Contains(pOCanvasPos))
        {
            meLeftTab = LeftTabEnum.Stats;
            UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
            return true;
        }

        if (mOVrTabRect.Contains(pOCanvasPos))
        {
            meLeftTab = LeftTabEnum.Vr;
            UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
            return true;
        }

        if (mOCloseBtnRect.Contains(pOCanvasPos))
        {
            UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
            Close();
            return true;
        }

        UWInventoryModel lOModel = fModel();
        IUWModernInventory lOInv = fInv();

        // Stats scroll buttons
        if (meLeftTab == LeftTabEnum.Stats)
        {
            float lfMax = Mathf.Max(0f, UWCharacterSheet.SkillEntries - VisibleSkillRows);

            if (mOSkillUpRect.Contains(pOCanvasPos))
            {
                mfSkillScroll = Mathf.Clamp(mfSkillScroll - 3f, 0f, lfMax);
                UWVrMode.SendHaptic(pbHandLeft, 0.08f, 0.02f);
                return true;
            }

            if (mOSkillDownRect.Contains(pOCanvasPos))
            {
                mfSkillScroll = Mathf.Clamp(mfSkillScroll + 3f, 0f, lfMax);
                UWVrMode.SendHaptic(pbHandLeft, 0.08f, 0.02f);
                return true;
            }
        }
        else if (meLeftTab == LeftTabEnum.Vr)
        {
            if (fTryHandleVrSettingsClick(pOCanvasPos, pbHandLeft))
                return true;
        }
        else if (meLeftTab == LeftTabEnum.Gear && (lOModel == null || lOModel.CursorItem == null)
            && UWModernUi.Session != null && UWModernUi.Session.World != null)
        {
            IUWModernWorld lOWorld = UWModernUi.Session.World;

            if (mOFootRects[0].width > 0f && mOFootRects[0].Contains(pOCanvasPos))
            {
                if (lOWorld.CanCamp)
                {
                    UWVrMode.SendHaptic(pbHandLeft, 0.18f, 0.04f);
                    Close();
                    lOWorld.Camp();
                }
                else
                {
                    UWVrMode.SendHaptic(pbHandLeft, 0.06f, 0.02f);
                }

                return true;
            }

            if (mOFootRects[1].width > 0f && mOFootRects[1].Contains(pOCanvasPos))
            {
                if (UWModernUi.Session.Magic != null && UWModernUi.Session.Magic.IsReady)
                {
                    UWVrMode.SendHaptic(pbHandLeft, 0.16f, 0.035f);
                    lOWorld.Track();
                }
                else
                {
                    UWVrMode.SendHaptic(pbHandLeft, 0.06f, 0.02f);
                }

                return true;
            }
        }

        if (meLeftTab == LeftTabEnum.Gear && mOEatBtnRect.Contains(pOCanvasPos) && lOModel != null && lOModel.CursorItem != null && lOInv != null)
        {
            if (lOInv.TryConsumePointerItem())
                UWVrMode.SendHaptic(pbHandLeft, 0.22f, 0.05f);
            else
                UWVrMode.SendHaptic(pbHandLeft, 0.06f, 0.02f);

            return true;
        }

        // Open container controls
        if (lOModel != null && lOModel.OpenContainer != null)
        {
            if (mOBagUpRect.Contains(pOCanvasPos) && lOModel.ParentContainer != null)
            {
                lOModel.CloseContainer();
                UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
                return true;
            }

            if (mOBagCloseRect.Contains(pOCanvasPos))
            {
                lOModel.CloseAllContainers();
                UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
                return true;
            }

            if (mOBagScrollUpRect.Contains(pOCanvasPos))
            {
                lOModel.ScrollContainer(-2);
                UWVrMode.SendHaptic(pbHandLeft, 0.08f, 0.02f);
                return true;
            }

            if (mOBagScrollDownRect.Contains(pOCanvasPos))
            {
                lOModel.ScrollContainer(2);
                UWVrMode.SendHaptic(pbHandLeft, 0.08f, 0.02f);
                return true;
            }
        }

        // Bottom held-item action buttons
        if (lOModel != null && lOModel.CursorItem != null)
        {
            if (mOUseBtnRect.Contains(pOCanvasPos))
            {
                UWObject lOHeld = lOModel.CursorItem;

                if (fIsContainer(lOHeld))
                {
                    lOModel.DropCursorItemAnywhere();
                    fOpenContainer(lOHeld, pbHandLeft);
                }
                else if (lOInv != null && lOInv.CanUse)
                {
                    lOModel.DropCursorItemAnywhere();
                    fUseCarriedItem(lOHeld, pbHandLeft);
                }

                return true;
            }

            if (mOEquipBtnRect.Contains(pOCanvasPos))
            {
                UWObject lOHeld = lOModel.CursorItem;
                lOModel.ReleaseCursorItem();

                if (!lOModel.TryAutoEquip(lOHeld))
                {
                    lOModel.PickUpToCursor(lOHeld);
                    UWVrMode.SendHaptic(pbHandLeft, 0.06f, 0.02f);
                }
                else
                {
                    UWVrMode.SendHaptic(pbHandLeft, 0.18f, 0.04f);
                }

                return true;
            }

            if (mOPinBtnRect.Contains(pOCanvasPos))
            {
                UWObject lOHeld = lOModel.CursorItem;

                if (UWModernActionBar.CanBind(lOHeld) && UWVrMode.QuickWheel != null)
                {
                    lOModel.DropCursorItemAnywhere();
                    UWVrMode.SendHaptic(pbHandLeft, 0.16f, 0.035f);
                    UWVrMode.QuickWheel.OpenForPinItem(lOHeld);
                }
                else
                {
                    UWVrMode.SendHaptic(pbHandLeft, 0.06f, 0.02f);
                }

                return true;
            }

            if (mODropBtnRect.Contains(pOCanvasPos) && lOInv != null)
            {
                Vector2 lODropPt = new Vector2(Screen.width * 0.5f, Screen.height * 0.28f);

                if (lOInv.DropOrThrowPointerItem(lODropPt))
                    UWVrMode.SendHaptic(pbHandLeft, 0.18f, 0.045f);
                else
                    UWVrMode.SendHaptic(pbHandLeft, 0.06f, 0.02f);

                return true;
            }

            if (mOReturnBtnRect.Contains(pOCanvasPos))
            {
                lOModel.DropCursorItemAnywhere();
                UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
                return true;
            }
        }

        return false;
    }

    private void fHandleSlotTap(SlotUi pOSlot, bool pbHandLeft)
    {
        UWInventoryModel lOModel = fModel();
        IUWModernInventory lOInv = fInv();

        if (lOModel == null)
            return;

        UWObject lOTargetItem = fGetSlotItem(pOSlot);

        // 1. Target spell waiting for a carried item (e.g. Name Enchantment).
        if (lOInv != null && lOInv.IsItemSpellPending)
        {
            if (lOTargetItem != null)
            {
                lOInv.CastPendingSpellOn(lOTargetItem);
                UWVrMode.SendHaptic(pbHandLeft, 0.24f, 0.055f);
            }

            return;
        }

        // 2. Carried item waiting in Use-On-Target mode (e.g. oil flask, anvil, key).
        if (UWPlayerUseOn.Current.IsWaiting)
        {
            if (lOTargetItem != null)
            {
                UWPlayerUseOn.Current.ApplyOnCarried(lOTargetItem);
                UWVrMode.SendHaptic(pbHandLeft, 0.20f, 0.045f);
            }

            return;
        }

        // 3. Empty cursor -> pick up item from slot.
        if (lOModel.CursorItem == null)
        {
            if (lOTargetItem == null)
                return;

            switch (pOSlot.Kind)
            {
                case SlotKindEnum.Equip:
                    lOModel.BeginDragFromEquip(pOSlot.EquipSlot);
                    break;
                case SlotKindEnum.Backpack:
                    lOModel.BeginDragFromBackpack(pOSlot.Index);
                    break;
                case SlotKindEnum.Container:
                    lOModel.BeginDragFromContainer(pOSlot.Index);
                    break;
            }

            if (lOModel.CursorItem != null)
                UWVrMode.SendHaptic(pbHandLeft, 0.14f, 0.03f);

            return;
        }

        // 4. Holding item on cursor -> place / equip / swap / stack / combine / insert.
        bool lbPlaced = false;

        switch (pOSlot.Kind)
        {
            case SlotKindEnum.Equip:
                // Authentic original rule: dropping/tapping food or drink onto the character's head consumes it.
                if (pOSlot.EquipSlot == UWArmorItemMap.BodySlot.Helmet && lOInv != null && lOInv.TryConsumePointerItem())
                {
                    UWVrMode.SendHaptic(pbHandLeft, 0.22f, 0.05f);
                    return;
                }

                lbPlaced = lOModel.DropCursorItemInEquip(pOSlot.EquipSlot, true);
                break;
            case SlotKindEnum.Backpack:
                lbPlaced = UWInventoryView.DropOnBackpackSlot(lOModel, pOSlot.Index) == UWInventoryView.PutOutcomeEnum.Placed;
                break;
            case SlotKindEnum.Container:
                lbPlaced = lOModel.DropCursorItemInContainer(pOSlot.Index);

                if (!lbPlaced && lOModel.OpenContainer != null)
                    lbPlaced = lOModel.DropCursorItemIntoContainerItem(lOModel.OpenContainer, true);
                break;
        }

        if (lbPlaced)
        {
            lOModel.ApplyCarriedLight();
        }
        else if (UWModernUi.Session != null && UWModernUi.Data != null)
        {
            string lsRejection = UWItemMessages.ContainerRejection(
                lOModel.LastContainerRejection, lOModel.LastContainerRejectionContainer, UWModernUi.Data);

            if (!string.IsNullOrEmpty(lsRejection))
                UWModernUi.Session.Messages.Say(lsRejection);
        }

        UWVrMode.SendHaptic(pbHandLeft, lbPlaced ? 0.16f : 0.06f, lbPlaced ? 0.035f : 0.02f);
    }

    private void fHandleSlotHoldUse(SlotUi pOSlot, bool pbHandLeft)
    {
        UWObject lOItem = fGetSlotItem(pOSlot);

        if (lOItem == null)
            return;

        if (fIsContainer(lOItem))
        {
            fOpenContainer(lOItem, pbHandLeft);
            return;
        }

        fUseCarriedItem(lOItem, pbHandLeft);
    }

    private void fOpenContainer(UWObject pOContainer, bool pbHandLeft)
    {
        UWInventoryModel lOModel = fModel();

        if (lOModel == null || pOContainer == null)
            return;

        if (pOContainer.ID == UWObjectMechanics.RuneBagId)
        {
            UWVrMode.SendHaptic(pbHandLeft, 0.16f, 0.035f);
            Close();

            if (UWVrMode.RuneTablet != null)
                UWVrMode.RuneTablet.Open();

            return;
        }

        if (lOModel.OpenContainer == pOContainer)
        {
            lOModel.CloseContainer();
            UWVrMode.SendHaptic(pbHandLeft, 0.12f, 0.03f);
            return;
        }

        if (lOModel.TryOpenContainer(pOContainer))
        {
            IUWModernInventory lOInv = fInv();

            if (lOInv != null)
                lOInv.ContainerOpened(pOContainer);

            UWVrMode.SendHaptic(pbHandLeft, 0.18f, 0.04f);
        }
    }

    private void fUseCarriedItem(UWObject pOItem, bool pbHandLeft)
    {
        IUWModernInventory lOInv = fInv();

        if (lOInv == null || !lOInv.CanUse || pOItem == null)
            return;

        bool lbUsed = lOInv.Use(pOItem, UWCarriedItemUse.Context.ModernBags);
        UWVrMode.SendHaptic(pbHandLeft, lbUsed ? 0.22f : 0.08f, lbUsed ? 0.05f : 0.025f);

        // If using entered world use-on-target mode (key/lockpick/pole) or spell aiming (wand/scroll),
        // close the board immediately so the player can aim into the 3D dungeon cleanly.
        if (UWModernUi.IsSpellWaiting || (UWModernBags.Instance != null && UWModernBags.Instance.IsUsing))
            Close();
    }

    // ------------------------------------------------- Per-Frame Render & Layout

    private void LateUpdate()
    {
        if (!UWVrMode.IsInProgressUiActive || !UWGameRun.IsWorldRunning || UWModernUi.Session == null || UWModernUi.Data == null)
        {
            if (mbOpen)
                Close();

            return;
        }

        if ((Time.frameCount - miLastHoverFrame) > 1)
            mbHasHover = false;

        if (!mbOpen || mOCanvasGo == null)
            return;

        fEnsureGameFont();
        fUpdateHeader();

        if (mOGearRoot != null)
            mOGearRoot.SetActive(meLeftTab == LeftTabEnum.Gear);

        if (mOStatsRoot != null)
            mOStatsRoot.SetActive(meLeftTab == LeftTabEnum.Stats);

        if (mOVrRoot != null)
            mOVrRoot.SetActive(meLeftTab == LeftTabEnum.Vr);

        if (meLeftTab == LeftTabEnum.Gear)
            fUpdateGearWing();
        else if (meLeftTab == LeftTabEnum.Stats)
            fUpdateStatsWing();
        else
            fUpdateVrWing();

        fUpdateBackpackWing();
        fUpdateContainerWing();
        fUpdateBottomInspector();
        fUpdateCursorGhost();
        fUpdateBoardTransform();
    }

    private void fSnapInFrontOfPlayer()
    {
        Camera lOCam = mORig != null && mORig.XrCamera != null ? mORig.XrCamera : Camera.main;

        if (lOCam == null)
            return;

        Vector3 lOFlatFwd = new Vector3(lOCam.transform.forward.x, 0f, lOCam.transform.forward.z);
        mfAnchorYaw = lOFlatFwd.sqrMagnitude > 0.04f
            ? Mathf.Atan2(lOFlatFwd.x, lOFlatFwd.z) * Mathf.Rad2Deg
            : lOCam.transform.eulerAngles.y;
        mbAnchorValid = true;
        fUpdateBoardTransform();
    }

    private void fUpdateBoardTransform()
    {
        Camera lOCam = mORig != null && mORig.XrCamera != null ? mORig.XrCamera : Camera.main;

        if (lOCam == null || mOCanvasGo == null)
            return;

        if (!mbAnchorValid)
            fSnapInFrontOfPlayer();

        Transform lOEye = lOCam.transform;
        float lfScale = mORig != null ? mORig.UnitsPerMeter : 25f;

        Quaternion lOYawRot = Quaternion.Euler(0f, mfAnchorYaw, 0f);
        Vector3 lOForward = lOYawRot * Vector3.forward;

        // Pull cleanly in front of close dungeon walls while staying behind the player's hands (ZTest LEqual).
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

        Vector3 lOFromEye = lOAnchorPos - lOEye.position;
        mOCanvasGo.transform.rotation = lOFromEye.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(lOFromEye, Vector3.up)
            : lOYawRot;

        float lfSizeScale = lfDistMeters / Mathf.Max(0.2f, lfNominalDistMeters);
        float lfWorldScale = (mfBoardHeightMeters * lfSizeScale * lfScale) / CanvasH;
        mOCanvasGo.transform.localScale = Vector3.one * lfWorldScale;
    }

    private void fUpdateHeader()
    {
        bool lbGearHover = mbHasHover && mOGearTabRect.Contains(mOHoverLocalPos);
        bool lbStatsHover = mbHasHover && mOStatsTabRect.Contains(mOHoverLocalPos);
        bool lbVrHover = mbHasHover && mOVrTabRect.Contains(mOHoverLocalPos);
        bool lbCloseHover = mbHasHover && mOCloseBtnRect.Contains(mOHoverLocalPos);

        mOGearTabImg.color = meLeftTab == LeftTabEnum.Gear ? ColTabActive : (lbGearHover ? ColTabHover : ColTabIdle);
        mOStatsTabImg.color = meLeftTab == LeftTabEnum.Stats ? ColTabActive : (lbStatsHover ? ColTabHover : ColTabIdle);
        mOVrTabImg.color = meLeftTab == LeftTabEnum.Vr ? ColTabActive : (lbVrHover ? ColTabHover : ColTabIdle);
        mOCloseBtnImg.color = lbCloseHover ? ColBtnDropHover : ColTabIdle;

        UWInventoryModel lOModel = fModel();
        IUWModernCharacter lOChar = UWModernUi.Session != null ? UWModernUi.Session.Character : null;
        int liCarried = lOModel != null && UWModernUi.Data != null
            ? lOModel.GetCarriedTenthStones(UWModernUi.Data.CommonObjectProperties)
            : 0;
        int liMax = lOChar != null ? Mathf.Max(1, lOChar.MaxLoad) : 600;
        float lfRatio = Mathf.Clamp01((float)liCarried / liMax);

        mOWeightText.text = "Load  " + UWInventoryWeight.Format(liCarried) + " / " + UWInventoryWeight.Format(liMax) + " st";
        mOWeightText.color = lfRatio >= 0.95f ? new Color(1f, 0.45f, 0.38f, 1f)
            : lfRatio >= 0.78f ? ColTextAmber
            : ColTextGold;

        if (mOWeightBarFill != null)
        {
            mOWeightBarFill.rectTransform.anchorMax = new Vector2(lfRatio, 1f);
            mOWeightBarFill.color = mOWeightText.color;
        }
    }

    private void fUpdateGearWing()
    {
        UWInventoryModel lOModel = fModel();
        DataImport lOData = UWModernUi.Data;
        IUWModernArt lOArt = UWModernUi.Session != null ? UWModernUi.Session.Art : null;

        if (lOData == null || lOData.Textures == null || lOArt == null)
            return;

        UWTextures lOTextures = lOData.Textures;
        UWPaperdollGeometry lOGeometry = UWPaperdollGeometry.Of(lOTextures);
        UWRectInt lOPage = lOGeometry.Page;
        int liGameId = UWGameRun.IsSecondGame ? 1 : 0;

        // 1. Original paperdoll page background (UW1 leather / UW2 marble) with its drawn slots.
        UWArtStamp lOPageStamp = UWVersionedTexture.Colours(liGameId);

        if (!mOPageArt.IsCurrent(lOPageStamp))
            mOPageArt.Set(lOPageStamp, UWModernHudArt.BuildPaperdollPage(lOTextures, FilterMode.Point));

        const float lfAreaX = 22f;
        const float lfAreaY = 196f;
        const float lfAreaW = 294f;
        const float lfAreaH = 318f;

        mfPageScale = Mathf.Min((lfAreaW - 8f) / Mathf.Max(1, lOGeometry.PageWidth),
            (lfAreaH - 8f) / Mathf.Max(1, lOPage.Height));
        float lfDrawW = lOGeometry.PageWidth * mfPageScale;
        float lfDrawH = lOPage.Height * mfPageScale;
        float lfPageLeft = lfAreaX + ((lfAreaW - lfDrawW) * 0.5f);
        float lfPageBottom = lfAreaY + ((lfAreaH - lfDrawH) * 0.5f);
        mOPageRect = new Rect(lfPageLeft, lfPageBottom, lfDrawW, lfDrawH);

        fSetRect(mOPaperdollBorder.rectTransform, new Rect(mOPageRect.x - 2f, mOPageRect.y - 2f, mOPageRect.width + 4f, mOPageRect.height + 4f));
        mOPaperdollPage.texture = mOPageArt.Texture;
        mOPaperdollPage.enabled = mOPageArt.Texture != null;
        fSetRect(mOPaperdollPage.rectTransform, mOPageRect);

        // 2. Original character body + all 5 worn armor sprites composited & cut free at authentic 4:3 proportions.
        UWArtStamp lOFigureStamp = UWVersionedTexture.Colours(liGameId, lOArt.FigureBody, lOArt.FigureVersion);

        if (!mOFreeBody.IsCurrent(lOFigureStamp))
        {
            UWTexture[] lOPieces =
            {
                lOArt.FigureSource(UWModernFigurePiece.Helmet),
                lOArt.FigureSource(UWModernFigurePiece.Gloves),
                lOArt.FigureSource(UWModernFigurePiece.Legs),
                lOArt.FigureSource(UWModernFigurePiece.Chest),
                lOArt.FigureSource(UWModernFigurePiece.Boots)
            };

            Vector2Int[] lOAt =
            {
                new Vector2Int(lOGeometry.ArmourX[UWPaperdollGeometry.Helmet], lOGeometry.ArmourY[UWPaperdollGeometry.Helmet]),
                new Vector2Int(lOGeometry.ArmourX[UWPaperdollGeometry.Gloves], lOGeometry.ArmourY[UWPaperdollGeometry.Gloves]),
                new Vector2Int(lOGeometry.ArmourX[UWPaperdollGeometry.Legs], lOGeometry.ArmourY[UWPaperdollGeometry.Legs] + lOArt.FigureLegsDrop),
                new Vector2Int(lOGeometry.ArmourX[UWPaperdollGeometry.Chest], lOGeometry.ArmourY[UWPaperdollGeometry.Chest]),
                new Vector2Int(lOGeometry.ArmourX[UWPaperdollGeometry.Boots], lOGeometry.ArmourY[UWPaperdollGeometry.Boots])
            };

            mOFreeBody.Set(lOFigureStamp, UWModernHudArt.BuildFreeFigure(lOTextures, lOArt.FigureBody, lOPieces, lOAt, FilterMode.Point, out mOFreeBodyAt));
        }

        Texture2D lOFigTex = mOFreeBody.Texture;

        if (lOFigTex != null && lOFigTex.width > 1)
        {
            float lfFigLeft = lOGeometry.FigureAxisX + ((mOFreeBodyAt.x - lOGeometry.FigureAxisX) * UWModernHudArt.PixelAspectX);
            float lfFigX = mOPageRect.xMin + ((lfFigLeft - lOPage.X + lOGeometry.Shift) * mfPageScale);
            float lfFigY = mOPageRect.yMax - ((mOFreeBodyAt.y - lOPage.Y + lOFigTex.height) * mfPageScale);
            float lfFigW = lOFigTex.width * mfPageScale * UWModernHudArt.PixelAspectX;
            float lfFigH = lOFigTex.height * mfPageScale;

            mOPaperdollFigure.texture = lOFigTex;
            mOPaperdollFigure.enabled = true;
            fSetRect(mOPaperdollFigure.rectTransform, new Rect(lfFigX, lfFigY, lfFigW, lfFigH));
        }
        else
        {
            mOPaperdollFigure.enabled = false;
        }

        // Determine currently hovered paperdoll slot (if any).
        UWArmorItemMap.BodySlot? leHoveredEquip = null;

        if (mbHasHover && fTryGetPaperdollSlotAt(mOHoverLocalPos, out UWArmorItemMap.BodySlot leHit))
            leHoveredEquip = leHit;

        // 3. Position & refresh the 6 carried/worn icon slots in authentic character-facing-out positions:
        //    Viewer's LEFT  = Character's Right Shoulder, Right Hand, Right Ring
        //    Viewer's RIGHT = Character's Left Shoulder,  Left Hand,  Left Ring
        int liIconCount = Mathf.Min(lOGeometry.IconSlots.Length, mOPaperdollIconSlots.Length);

        for (int i = 0; i < liIconCount; i++)
        {
            (UWArmorItemMap.BodySlot leSlot, float lfSlotX, float lfSlotY, float lfSize) = lOGeometry.IconSlots[i];
            SlotUi lOSlot = mOPaperdollIconSlots[i];
            lOSlot.EquipSlot = leSlot;

            bool lbRing = lfSize < 16f;
            float lfCentreX = lfSlotX + (lfSize * 0.5f) - lOPage.X + lOGeometry.Shift;
            float lfCentreRow = lfSlotY + (lfSize * 0.5f) - lOPage.Y - (lbRing ? lOGeometry.RingIconYOffset : 0f);
            float lfBoxPx = (lbRing ? 12f : Mathf.Max(16f, lfSize)) * mfPageScale;
            float lfCx = mOPageRect.xMin + (lfCentreX * mfPageScale);
            float lfCy = mOPageRect.yMax - (lfCentreRow * mfPageScale);
            Rect lOBox = new Rect(lfCx - (lfBoxPx * 0.5f), lfCy - (lfBoxPx * 0.5f), lfBoxPx, lfBoxPx);

            lOSlot.Bounds = lOBox;
            fSetRect((RectTransform)lOSlot.Background.transform.parent, lOBox);
            fSetRect(lOSlot.Background.rectTransform, new Rect(0f, 0f, lOBox.width, lOBox.height));
            fLayoutOutline(mOPaperdollOutlines, i, lOBox.width, lOBox.height, 2f);

            UWObject lOItem = lOModel != null ? lOModel.GetEquipped(leSlot) : null;
            bool lbHover = leHoveredEquip.HasValue && leHoveredEquip.Value == leSlot;
            bool lbIsOpenBag = lOItem != null && lOModel != null && lOModel.IsContainerOpen(lOItem);
            bool lbIsMainHand = lOModel != null && leSlot == lOModel.MainHandSlot;

            // Keep idle slots transparent so the original leather/marble artwork shows through cleanly.
            if (lbHover)
                lOSlot.Background.color = new Color(0.98f, 0.84f, 0.44f, 0.24f);
            else if (lbIsOpenBag)
                lOSlot.Background.color = new Color(0.24f, 0.44f, 0.72f, 0.30f);
            else
                lOSlot.Background.color = Color.clear;

            Color lOEdgeCol = lbHover
                ? ColTextGold
                : (lbIsOpenBag
                    ? new Color(0.45f, 0.76f, 1f, 0.92f)
                    : (lbIsMainHand ? new Color(0.92f, 0.74f, 0.34f, 0.78f) : Color.clear));
            fColorOutline(mOPaperdollOutlines, i, lOEdgeCol);

            if (lOItem == null)
            {
                lOSlot.Icon.enabled = false;
                lOSlot.CountText.text = string.Empty;
                lOSlot.BagBadge.text = string.Empty;
            }
            else
            {
                Texture2D lOTex = fGetItemTexture(lOItem.ID);
                lOSlot.Icon.enabled = lOTex != null;

                if (lOTex != null)
                {
                    lOSlot.Icon.texture = lOTex;
                    float lfIconW = lOTex.width * UWModernHudArt.PixelAspectX * mfPageScale;
                    float lfIconH = lOTex.height * mfPageScale;
                    fSetRect(lOSlot.Icon.rectTransform, new Rect((lOBox.width - lfIconW) * 0.5f, (lOBox.height - lfIconH) * 0.5f, lfIconW, lfIconH));
                }

                int liCount = UWStackRules.CountAtLeastOne(lOItem);
                lOSlot.CountText.text = liCount > 1 ? ("x" + liCount) : string.Empty;
                fSetRect(lOSlot.CountText.rectTransform, new Rect(0f, 0f, lOBox.width - 2f, 18f));
                lOSlot.BagBadge.text = lOItem.ID == UWObjectMechanics.RuneBagId
                    ? "RUNE"
                    : (fIsContainer(lOItem) ? "BAG" : string.Empty);
                fSetRect(lOSlot.BagBadge.rectTransform, new Rect(2f, lOBox.height - 16f, lOBox.width - 4f, 16f));
            }
        }

        // 4. Lower-corner Sleep (Bedroll) and Track (Boots) action buttons, matching UWModernPanel 1:1.
        IUWModernWorld lOWorld = UWModernUi.Session != null ? UWModernUi.Session.World : null;
        int liHoveredFoot = -1;
        float lfFootSize = UWModernHudArt.SlotSize * mfPageScale;
        float lfFootY = mOPageRect.yMax - ((lOGeometry.FootButtonTop + UWModernHudArt.SlotSize) * mfPageScale);

        for (int liFoot = 0; liFoot < 2; liFoot++)
        {
            bool lbOffered = lOWorld != null && (liFoot == 0 ? lOWorld.OffersCamp : lOWorld.OffersTrack);

            if (!lbOffered)
            {
                mOFootRects[liFoot] = Rect.zero;
                mOFootIcons[liFoot].enabled = false;
                mOFootTints[liFoot].color = Color.clear;
                fColorOutline(mOFootOutlines, liFoot, Color.clear);
                continue;
            }

            float lfFootX = liFoot == 0
                ? mOPageRect.xMin + ((FootButtonInset + SleepExtraInset) * mfPageScale)
                : mOPageRect.xMax - ((FootButtonInset + UWModernHudArt.SlotSize) * mfPageScale);
            Rect lOFootRect = new Rect(lfFootX, lfFootY, lfFootSize, lfFootSize);
            mOFootRects[liFoot] = lOFootRect;

            fSetRect((RectTransform)mOFootTints[liFoot].transform.parent, lOFootRect);
            fSetRect(mOFootTints[liFoot].rectTransform, new Rect(0f, 0f, lOFootRect.width, lOFootRect.height));
            fLayoutOutline(mOFootOutlines, liFoot, lOFootRect.width, lOFootRect.height, 2f);

            bool lbFootHover = mbHasHover && lOFootRect.Contains(mOHoverLocalPos) && (lOModel == null || lOModel.CursorItem == null);

            if (lbFootHover)
                liHoveredFoot = liFoot;

            mOFootTints[liFoot].color = lbFootHover ? new Color(0.98f, 0.84f, 0.44f, 0.24f) : Color.clear;
            fColorOutline(mOFootOutlines, liFoot, lbFootHover ? ColTextGold : Color.clear);

            Texture2D lOFootTex = fGetItemTexture(msFootObjectIds[liFoot]);
            mOFootIcons[liFoot].enabled = lOFootTex != null;

            if (lOFootTex != null)
            {
                mOFootIcons[liFoot].texture = lOFootTex;
                float lfIconW = lOFootTex.width * UWModernHudArt.PixelAspectX * mfPageScale;
                float lfIconH = lOFootTex.height * mfPageScale;
                fSetRect(mOFootIcons[liFoot].rectTransform, new Rect((lOFootRect.width - lfIconW) * 0.5f, (lOFootRect.height - lfIconH) * 0.5f, lfIconW, lfIconH));
            }
        }

        // 5. Subtle highlight box when hovering any of the 5 worn armor zones directly on the character figure.
        if (liHoveredFoot < 0 && leHoveredEquip.HasValue && fTryGetBodyZoneRect(leHoveredEquip.Value, lOGeometry, out Rect lOZoneRect))
        {
            fSetRect(mOBodyHoverFill.rectTransform, lOZoneRect);
            mOBodyHoverFill.enabled = true;
            fLayoutStandaloneOutline(mOBodyHoverEdges, lOZoneRect, 2f, ColTextGold);
        }
        else
        {
            mOBodyHoverFill.enabled = false;
            fHideStandaloneOutline(mOBodyHoverEdges);
        }

        // 6. Slot readout bar & Eat/Drink button beneath the paperdoll.
        bool lbHolding = lOModel != null && lOModel.CursorItem != null;

        if (liHoveredFoot == 0)
        {
            bool lbHasBedroll = lOModel != null && lOModel.FindCarried(pOItem => pOItem.ID == UWSleepRules.BedrollObjectId) != null;
            mOSlotHintText.text = lbHasBedroll ? "Sleep / Camp  (In Bedroll)" : "Sleep / Camp  (On Ground)";
            mOSlotHintText.color = ColTextGold;
        }
        else if (liHoveredFoot == 1)
        {
            mOSlotHintText.text = "Track Nearby Creatures";
            mOSlotHintText.color = ColTextGold;
        }
        else if (leHoveredEquip.HasValue)
        {
            string lsSlotName = fEquipSlotDisplayName(leHoveredEquip.Value, lOModel);
            UWObject lOWorn = lOModel != null ? lOModel.GetEquipped(leHoveredEquip.Value) : null;

            if (leHoveredEquip.Value == UWArmorItemMap.BodySlot.Helmet && lbHolding)
                mOSlotHintText.text = lsSlotName + "  (Drop food here to eat)";
            else if (lOWorn != null)
                mOSlotHintText.text = lsSlotName;
            else
                mOSlotHintText.text = lsSlotName + "  (Empty)";

            mOSlotHintText.color = ColTextGold;
        }
        else
        {
            mOSlotHintText.text = "Left/Right from character's view";
            mOSlotHintText.color = ColTextDim;
        }

        bool lbEatHover = mbHasHover && mOEatBtnRect.Contains(mOHoverLocalPos);
        mOEatBtnImg.color = lbHolding ? (lbEatHover ? ColBtnActionHover : ColBtnAction) : ColBtnDisabled;
        mOEatBtnText.color = lbHolding ? Color.white : ColTextDim;
    }

    private void fUpdateStatsWing()
    {
        IUWModernCharacter lOChar = UWModernUi.Session != null ? UWModernUi.Session.Character : null;

        if (lOChar == null)
            return;

        lOChar.BindSheet(mOSheet);

        mOCharHeaderText.text = mOSheet.Name + "\n" + mOSheet.ClassWithLevel;

        for (int i = 0; i < UWCharacterSheet.ValueCount; i++)
            mOStatTexts[i].text = UWCharacterSheet.ValueLabel(i) + ":  " + mOSheet.Value(i);

        mOSkillPointsText.text = mOSheet.SkillPoints > 0 ? mOSheet.SkillPointsText : "Skills";
        mOSkillPointsText.color = mOSheet.SkillPoints > 0 ? ColTextGreen : ColTextGold;

        int liMaxFirst = Mathf.Max(0, UWCharacterSheet.SkillEntries - VisibleSkillRows);
        int liFirst = Mathf.Clamp(Mathf.RoundToInt(mfSkillScroll), 0, liMaxFirst);

        for (int i = 0; i < VisibleSkillRows; i++)
        {
            if (mOSheet.TryGetSkill(liFirst + i, out string lsName, out string lsVal))
            {
                mOSkillNameTexts[i].text = lsName;
                mOSkillValTexts[i].text = lsVal;
            }
            else
            {
                mOSkillNameTexts[i].text = string.Empty;
                mOSkillValTexts[i].text = string.Empty;
            }
        }

        bool lbUpHover = mbHasHover && mOSkillUpRect.Contains(mOHoverLocalPos);
        bool lbDownHover = mbHasHover && mOSkillDownRect.Contains(mOHoverLocalPos);
        mOSkillUpImg.color = liFirst > 0 ? (lbUpHover ? ColTabHover : ColTabActive) : ColBtnDisabled;
        mOSkillDownImg.color = liFirst < liMaxFirst ? (lbDownHover ? ColTabHover : ColTabActive) : ColBtnDisabled;
    }

    private bool fTryHandleVrSettingsClick(Vector2 pOCanvasPos, bool pbHandLeft)
    {
        if (mOVrTurnModeRect.Contains(pOCanvasPos))
        {
            UWVrSettings.SnapTurn = !UWVrSettings.SnapTurn;
            UWVrMode.SendHaptic(pbHandLeft, 0.12f, 0.03f);
            return true;
        }

        if (mOVrTurnRateDownRect.Contains(pOCanvasPos))
        {
            if (UWVrSettings.SnapTurn)
            {
                int liIdx = Mathf.Max(0, UWVrSettings.SnapAngleIndex() - 1);
                UWVrSettings.SnapTurnDegrees = UWVrSettings.SnapAngleChoices[liIdx];
            }
            else
            {
                UWVrSettings.SmoothTurnSpeed -= UWVrSettings.SmoothTurnStep;
            }

            UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
            return true;
        }

        if (mOVrTurnRateUpRect.Contains(pOCanvasPos))
        {
            if (UWVrSettings.SnapTurn)
            {
                int liIdx = Mathf.Min(UWVrSettings.SnapAngleChoices.Length - 1, UWVrSettings.SnapAngleIndex() + 1);
                UWVrSettings.SnapTurnDegrees = UWVrSettings.SnapAngleChoices[liIdx];
            }
            else
            {
                UWVrSettings.SmoothTurnSpeed += UWVrSettings.SmoothTurnStep;
            }

            UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
            return true;
        }

        if (mOVrMoveDirRect.Contains(pOCanvasPos))
        {
            UWVrSettings.MoveDirection = UWVrSettings.MoveDirection == UWVrSettings.MoveDirectionEnum.Head
                ? UWVrSettings.MoveDirectionEnum.LeftHand
                : UWVrSettings.MoveDirectionEnum.Head;
            UWVrMode.SendHaptic(pbHandLeft, 0.12f, 0.03f);
            return true;
        }

        if (mOVrHeightDownRect.Contains(pOCanvasPos))
        {
            UWVrSettings.HeightOffsetMeters -= UWVrSettings.HeightOffsetStepMeters;
            UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
            return true;
        }

        if (mOVrHeightUpRect.Contains(pOCanvasPos))
        {
            UWVrSettings.HeightOffsetMeters += UWVrSettings.HeightOffsetStepMeters;
            UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
            return true;
        }

        if (mOVrVignetteRect.Contains(pOCanvasPos))
        {
            UWVrSettings.CycleVignette();
            UWVrMode.SendHaptic(pbHandLeft, 0.12f, 0.03f);
            return true;
        }

        if (mOVrHudModeRect.Contains(pOCanvasPos))
        {
            UWVrSettings.CycleUiMode();
            UWVrMode.SendHaptic(pbHandLeft, 0.12f, 0.03f);
            return true;
        }

        if (mOVrRecenterRect.Contains(pOCanvasPos))
        {
            if (UWVrMode.CurrentRig != null)
                UWVrMode.CurrentRig.Recenter();

            mbAnchorValid = false;
            UWVrMode.SendHaptic(pbHandLeft, 0.18f, 0.045f);
            return true;
        }

        if (mOVrResetRect.Contains(pOCanvasPos))
        {
            UWVrSettings.ResetDefaults();
            UWVrMode.SendHaptic(pbHandLeft, 0.16f, 0.04f);
            return true;
        }

        return false;
    }

    private void fUpdateVrWing()
    {
        bool lbSnap = UWVrSettings.SnapTurn;

        mOVrTurnModeText.text = lbSnap ? "Snap Turn" : "Smooth Turn";
        mOVrTurnModeImg.color = (mbHasHover && mOVrTurnModeRect.Contains(mOHoverLocalPos)) ? ColTabHover : ColTabActive;

        if (lbSnap)
        {
            int liSnapIdx = UWVrSettings.SnapAngleIndex();
            mOVrTurnRateLabel.text = "Snap Angle";
            mOVrTurnRateValText.text = Mathf.RoundToInt(UWVrSettings.SnapTurnDegrees) + "°";
            bool lbCanDown = liSnapIdx > 0;
            bool lbCanUp = liSnapIdx < UWVrSettings.SnapAngleChoices.Length - 1;
            mOVrTurnRateDownImg.color = lbCanDown ? ((mbHasHover && mOVrTurnRateDownRect.Contains(mOHoverLocalPos)) ? ColTabHover : ColTabActive) : ColBtnDisabled;
            mOVrTurnRateUpImg.color = lbCanUp ? ((mbHasHover && mOVrTurnRateUpRect.Contains(mOHoverLocalPos)) ? ColTabHover : ColTabActive) : ColBtnDisabled;
        }
        else
        {
            float lfSpeed = UWVrSettings.SmoothTurnSpeed;
            mOVrTurnRateLabel.text = "Turn Speed";
            mOVrTurnRateValText.text = Mathf.RoundToInt(lfSpeed) + "°/s";
            bool lbCanDown = lfSpeed > UWVrSettings.MinSmoothTurnSpeed + 0.5f;
            bool lbCanUp = lfSpeed < UWVrSettings.MaxSmoothTurnSpeed - 0.5f;
            mOVrTurnRateDownImg.color = lbCanDown ? ((mbHasHover && mOVrTurnRateDownRect.Contains(mOHoverLocalPos)) ? ColTabHover : ColTabActive) : ColBtnDisabled;
            mOVrTurnRateUpImg.color = lbCanUp ? ((mbHasHover && mOVrTurnRateUpRect.Contains(mOHoverLocalPos)) ? ColTabHover : ColTabActive) : ColBtnDisabled;
        }

        mOVrMoveDirText.text = UWVrSettings.GetMoveDirectionLabel(UWVrSettings.MoveDirection);
        mOVrMoveDirImg.color = (mbHasHover && mOVrMoveDirRect.Contains(mOHoverLocalPos)) ? ColTabHover : ColTabActive;

        float lfHeight = UWVrSettings.HeightOffsetMeters;
        mOVrHeightValText.text = UWVrSettings.FormatHeightOffset(lfHeight);
        bool lbCanLower = lfHeight > UWVrSettings.MinHeightOffsetMeters + 0.005f;
        bool lbCanRaise = lfHeight < UWVrSettings.MaxHeightOffsetMeters - 0.005f;
        mOVrHeightDownImg.color = lbCanLower ? ((mbHasHover && mOVrHeightDownRect.Contains(mOHoverLocalPos)) ? ColTabHover : ColTabActive) : ColBtnDisabled;
        mOVrHeightUpImg.color = lbCanRaise ? ((mbHasHover && mOVrHeightUpRect.Contains(mOHoverLocalPos)) ? ColTabHover : ColTabActive) : ColBtnDisabled;

        mOVrVignetteText.text = UWVrSettings.GetVignetteLabel(UWVrSettings.VignetteStrength);
        mOVrVignetteImg.color = (mbHasHover && mOVrVignetteRect.Contains(mOHoverLocalPos)) ? ColTabHover : ColTabActive;

        mOVrHudModeText.text = UWVrUiRig.GetUiModeLabel(UWVrSettings.UiMode);
        mOVrHudModeImg.color = (mbHasHover && mOVrHudModeRect.Contains(mOHoverLocalPos)) ? ColTabHover : ColTabActive;

        mOVrRecenterImg.color = (mbHasHover && mOVrRecenterRect.Contains(mOHoverLocalPos)) ? ColBtnActionHover : ColBtnAction;
        mOVrResetImg.color = (mbHasHover && mOVrResetRect.Contains(mOHoverLocalPos)) ? ColBtnDropHover : ColBtnDrop;
    }

    private void fUpdateBackpackWing()
    {
        UWInventoryModel lOModel = fModel();

        for (int i = 0; i < mOBackpackSlots.Count; i++)
            fRefreshSlotVisual(mOBackpackSlots[i], lOModel);
    }

    private void fUpdateContainerWing()
    {
        UWInventoryModel lOModel = fModel();
        UWObject lOBag = lOModel != null ? lOModel.OpenContainer : null;
        bool lbHasBag = lOBag != null;

        mOBagSlotsRoot.SetActive(lbHasBag);
        mOBagEmptyHint.enabled = !lbHasBag;

        if (!lbHasBag)
        {
            mOBagTitleText.text = "OPEN BAG";
            mOBagUpImg.color = ColBtnDisabled;
            mOBagCloseImg.color = ColBtnDisabled;
            return;
        }

        int liTotal = lOBag.Contents != null ? lOBag.Contents.Count : 0;
        string lsBagName = UWModernUi.Data != null
            ? UWText.ObjectName(UWModernUi.Data, lOBag.ID, false, false, null)
            : "Bag";
        mOBagTitleText.text = fCapitalize(lsBagName) + " (" + liTotal + ")";

        bool lbHasParent = lOModel.ParentContainer != null;
        bool lbUpHover = mbHasHover && mOBagUpRect.Contains(mOHoverLocalPos);
        bool lbCloseHover = mbHasHover && mOBagCloseRect.Contains(mOHoverLocalPos);
        mOBagUpImg.color = lbHasParent ? (lbUpHover ? ColTabHover : ColTabActive) : ColBtnDisabled;
        mOBagCloseImg.color = lbCloseHover ? ColBtnDropHover : ColTabIdle;

        for (int i = 0; i < mOContainerSlots.Count; i++)
            fRefreshSlotVisual(mOContainerSlots[i], lOModel);

        bool lbCanUp = lOModel.ContainerScrollOffset > 0;
        bool lbCanDown = lOModel.ContainerScrollOffset + UWInventoryModel.ContainerSlotCount < liTotal;
        bool lbScrollUpHover = mbHasHover && mOBagScrollUpRect.Contains(mOHoverLocalPos);
        bool lbScrollDownHover = mbHasHover && mOBagScrollDownRect.Contains(mOHoverLocalPos);
        mOBagScrollUpImg.color = lbCanUp ? (lbScrollUpHover ? ColTabHover : ColTabActive) : ColBtnDisabled;
        mOBagScrollDownImg.color = lbCanDown ? (lbScrollDownHover ? ColTabHover : ColTabActive) : ColBtnDisabled;
    }

    private void fRefreshSlotVisual(SlotUi pOSlot, UWInventoryModel pOModel)
    {
        UWObject lOItem = fGetSlotItem(pOSlot);
        bool lbHover = mbHasHover && pOSlot.Bounds.Contains(mOHoverLocalPos);
        bool lbIsOpenBag = lOItem != null && pOModel != null && pOModel.IsContainerOpen(lOItem);
        bool lbIsMainHand = pOSlot.Kind == SlotKindEnum.Equip && pOModel != null && pOSlot.EquipSlot == pOModel.MainHandSlot;

        if (lbHover)
            pOSlot.Background.color = ColSlotHover;
        else if (lbIsOpenBag)
            pOSlot.Background.color = ColSlotActiveBag;
        else if (lbIsMainHand)
            pOSlot.Background.color = ColSlotMainHand;
        else
            pOSlot.Background.color = ColSlotIdle;

        pOSlot.Border.color = lbHover ? ColTextGold : (lbIsMainHand ? new Color(0.86f, 0.70f, 0.34f, 0.90f) : new Color(0.42f, 0.34f, 0.22f, 0.72f));

        if (lOItem == null)
        {
            pOSlot.Icon.enabled = false;
            pOSlot.CountText.text = string.Empty;
            pOSlot.BagBadge.text = string.Empty;

            if (pOSlot.LabelText != null)
                pOSlot.LabelText.enabled = true;

            return;
        }

        if (pOSlot.LabelText != null)
            pOSlot.LabelText.enabled = false;

        Texture2D lOTex = fGetItemTexture(lOItem.ID);
        pOSlot.Icon.enabled = lOTex != null;

        if (lOTex != null)
        {
            pOSlot.Icon.texture = lOTex;
            // Fit sprite cleanly inside the slot while preserving authentic DOS pixel aspect.
            float lfMaxW = pOSlot.Bounds.width - 18f;
            float lfMaxH = pOSlot.Bounds.height - 16f;
            float lfAspect = (lOTex.width * UWModernHudArt.PixelAspectX) / Mathf.Max(1f, lOTex.height);
            float lfDrawH = Mathf.Min(lfMaxH, lfMaxW / Mathf.Max(0.2f, lfAspect));
            float lfDrawW = lfDrawH * lfAspect;

            RectTransform lORt = pOSlot.Icon.rectTransform;
            lORt.anchoredPosition = new Vector2((pOSlot.Bounds.width - lfDrawW) * 0.5f, (pOSlot.Bounds.height - lfDrawH) * 0.5f);
            lORt.sizeDelta = new Vector2(lfDrawW, lfDrawH);
        }

        int liCount = UWStackRules.CountAtLeastOne(lOItem);
        pOSlot.CountText.text = liCount > 1 ? ("x" + liCount) : string.Empty;
        pOSlot.BagBadge.text = lOItem.ID == UWObjectMechanics.RuneBagId
            ? "RUNE"
            : (fIsContainer(lOItem) ? "BAG" : string.Empty);
    }

    private void fUpdateBottomInspector()
    {
        UWInventoryModel lOModel = fModel();
        UWObject lOHeld = lOModel != null ? lOModel.CursorItem : null;
        SlotUi lOHoveredSlot = mbHasHover ? fFindSlotAt(mOHoverLocalPos) : null;
        UWObject lOHoveredItem = fGetSlotItem(lOHoveredSlot);

        UWObject lODisplayItem = lOHoveredItem ?? lOHeld;

        if (lODisplayItem != null && UWModernUi.Data != null)
        {
            string lsPrefix = (lOHeld != null && lOHoveredItem == null) ? "Holding: " : string.Empty;
            fFormatItemInfo(lODisplayItem, out string lsName, out string lsDetail);
            mOInspectNameText.text = lsPrefix + lsName;
            mOInspectNameText.color = lOHeld != null && lOHoveredItem == null ? ColTextGold : ColTextBright;

            string lsHint = lOHeld != null
                ? (lOHoveredItem != null && lOHoveredItem.ID == UWObjectMechanics.RuneBagId
                    ? "  ·  [Trigger] Put Rune into Rune Bag  ·  Point off-board to Drop"
                    : (lOHoveredItem != null && fIsContainer(lOHoveredItem)
                        ? "  ·  [Trigger] Put Inside Bag  ·  Point off-board to Drop"
                        : "  ·  [Trigger] Place / Swap / Stack  ·  Point off-board to Drop"))
                : (lODisplayItem.ID == UWObjectMechanics.RuneBagId
                    ? "  ·  [Tap] Pick Up  ·  [Hold] Open Rune Tablet  ·  [B] Inspect"
                    : (fIsContainer(lODisplayItem)
                        ? "  ·  [Tap] Pick Up  ·  [Hold] Open Bag  ·  [B] Inspect"
                        : "  ·  [Tap] Pick Up  ·  [Hold] Use  ·  [B] Inspect"));
            mOInspectDetailText.text = lsDetail + lsHint;
            mOInspectDetailText.color = ColTextGold;
        }
        else
        {
            mOInspectNameText.text = "Satchel & Equipment";
            mOInspectNameText.color = ColTextDim;
            mOInspectDetailText.text = "[Trigger Tap] Pick up / Move  ·  [Trigger Hold] Use / Open Bag  ·  [B] Inspect  ·  [Left Y] Close";
            mOInspectDetailText.color = ColTextDim;
        }

        bool lbHolding = lOHeld != null;
        bool lbCanPin = lbHolding && UWModernActionBar.CanBind(lOHeld);
        int liPinnedSlot = (lbCanPin && UWModernActionBar.Instance != null)
            ? UWModernActionBar.Instance.FindSlotForItem(lOHeld, UWVrQuickWheel.WheelSlotCount)
            : -1;
        bool lbUseHover = mbHasHover && mOUseBtnRect.Contains(mOHoverLocalPos);
        bool lbEquipHover = mbHasHover && mOEquipBtnRect.Contains(mOHoverLocalPos);
        bool lbPinHover = mbHasHover && mOPinBtnRect.Contains(mOHoverLocalPos);
        bool lbDropHover = mbHasHover && mODropBtnRect.Contains(mOHoverLocalPos);
        bool lbRetHover = mbHasHover && mOReturnBtnRect.Contains(mOHoverLocalPos);

        mOUseBtnImg.color = lbHolding ? (lbUseHover ? ColBtnActionHover : ColBtnAction) : ColBtnDisabled;
        mOUseBtnText.text = lbHolding && fIsContainer(lOHeld) ? "OPEN" : "USE";
        mOEquipBtnImg.color = lbHolding ? (lbEquipHover ? ColTabHover : ColTabActive) : ColBtnDisabled;
        mOPinBtnImg.color = lbCanPin ? (lbPinHover ? ColBtnActionHover : ColTabActive) : ColBtnDisabled;
        mOPinBtnText.text = liPinnedSlot >= 0 ? ("PIN #" + (liPinnedSlot + 1)) : "PIN";
        mOPinBtnText.color = lbCanPin ? ColTextGold : ColTextDim;
        mODropBtnImg.color = lbHolding ? (lbDropHover ? ColBtnDropHover : ColBtnDrop) : ColBtnDisabled;
        mOReturnBtnImg.color = lbHolding ? (lbRetHover ? ColTabHover : ColTabIdle) : ColBtnDisabled;
    }

    private void fUpdateCursorGhost()
    {
        UWInventoryModel lOModel = fModel();
        UWObject lOHeld = lOModel != null ? lOModel.CursorItem : null;

        if (lOHeld == null || !mbHasHover)
        {
            mOCursorGhost.enabled = false;
            mOCursorGhostCount.enabled = false;
            return;
        }

        Texture2D lOTex = fGetItemTexture(lOHeld.ID);

        if (lOTex == null)
        {
            mOCursorGhost.enabled = false;
            mOCursorGhostCount.enabled = false;
            return;
        }

        float lfAspect = (lOTex.width * UWModernHudArt.PixelAspectX) / Mathf.Max(1f, lOTex.height);
        float lfH = 56f;
        float lfW = lfH * lfAspect;

        mOCursorGhost.enabled = true;
        mOCursorGhost.texture = lOTex;
        RectTransform lORt = mOCursorGhost.rectTransform;
        lORt.anchoredPosition = new Vector2(mOHoverLocalPos.x + 12f, mOHoverLocalPos.y - (lfH * 0.5f));
        lORt.sizeDelta = new Vector2(lfW, lfH);

        int liCount = UWStackRules.CountAtLeastOne(lOHeld);
        mOCursorGhostCount.enabled = liCount > 1;
        mOCursorGhostCount.text = liCount > 1 ? ("x" + liCount) : string.Empty;
    }

    // ------------------------------------------------- Data Helpers

    private static IUWModernInventory fInv()
    {
        return UWModernUi.Session != null ? UWModernUi.Session.Inventory : null;
    }

    private static UWInventoryModel fModel()
    {
        return UWModernUi.Inventory;
    }

    private static bool fIsContainer(UWObject pOItem)
    {
        return pOItem != null && pOItem.GetCategory() == UWObject.ObjectCategoryEnum.Containers;
    }

    private UWObject fGetSlotItem(SlotUi pOSlot)
    {
        UWInventoryModel lOModel = fModel();

        if (pOSlot == null || lOModel == null)
            return null;

        switch (pOSlot.Kind)
        {
            case SlotKindEnum.Equip:
                return lOModel.GetEquipped(pOSlot.EquipSlot);
            case SlotKindEnum.Backpack:
                return pOSlot.Index >= 0 && pOSlot.Index < lOModel.Backpack.Length ? lOModel.Backpack[pOSlot.Index] : null;
            case SlotKindEnum.Container:
                return lOModel.OpenContainer != null ? lOModel.GetContainerItem(pOSlot.Index) : null;
            default:
                return null;
        }
    }

    private SlotUi fFindSlotAt(Vector2 pOCanvasPos)
    {
        if (meLeftTab == LeftTabEnum.Gear && fTryGetPaperdollSlotAt(pOCanvasPos, out UWArmorItemMap.BodySlot leEquip))
        {
            for (int i = 0; i < mOEquipSlots.Count; i++)
            {
                if (mOEquipSlots[i].EquipSlot == leEquip)
                    return mOEquipSlots[i];
            }
        }

        for (int i = 0; i < mOBackpackSlots.Count; i++)
        {
            if (mOBackpackSlots[i].Bounds.Contains(pOCanvasPos))
                return mOBackpackSlots[i];
        }

        if (fModel() != null && fModel().OpenContainer != null)
        {
            for (int i = 0; i < mOContainerSlots.Count; i++)
            {
                if (mOContainerSlots[i].Bounds.Contains(pOCanvasPos))
                    return mOContainerSlots[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves a canvas point over the authentic paperdoll page to one of the 11 Underworld BodySlots.
    /// Checks the 6 VR-sized carried/ring boxes first (giving rings a comfortable laser target), then falls
    /// back to the game's original paperdoll click map (UWPaperdollGeometry.SlotAt) for body armor zones.
    /// </summary>
    private bool fTryGetPaperdollSlotAt(Vector2 pOCanvasPos, out UWArmorItemMap.BodySlot peSlot)
    {
        peSlot = UWArmorItemMap.BodySlot.Helmet;

        if (mOPageRect.width <= 1f || mfPageScale <= 0.01f || UWModernUi.Data == null || UWModernUi.Data.Textures == null)
            return false;

        // 0. Ignore active lower-corner Sleep / Track buttons when cursor is empty.
        UWInventoryModel lOModelCheck = fModel();

        if (lOModelCheck == null || lOModelCheck.CursorItem == null)
        {
            for (int liFoot = 0; liFoot < mOFootRects.Length; liFoot++)
            {
                if (mOFootRects[liFoot].width > 0f && mOFootRects[liFoot].Contains(pOCanvasPos))
                    return false;
            }
        }

        // 1. Check the 6 carried/ring icon boxes (handles small UW1 4x4 ring circles generously in VR).
        for (int i = 0; i < mOPaperdollIconSlots.Length; i++)
        {
            SlotUi lOSlot = mOPaperdollIconSlots[i];

            if (lOSlot != null && lOSlot.Bounds.Contains(pOCanvasPos))
            {
                peSlot = lOSlot.EquipSlot;
                return true;
            }
        }

        if (!mOPageRect.Contains(pOCanvasPos))
            return false;

        // 2. Original paperdoll click table for Head, Chest, Gloves, Legs, Boots (and any remaining edge of hands).
        UWPaperdollGeometry lOGeometry = UWPaperdollGeometry.Of(UWModernUi.Data.Textures);
        UWRectInt lOPage = lOGeometry.Page;
        int liX = lOGeometry.ColumnToScreen(Mathf.FloorToInt((pOCanvasPos.x - mOPageRect.xMin) / mfPageScale));
        int liRow = lOPage.Y + Mathf.FloorToInt((mOPageRect.yMax - pOCanvasPos.y) / mfPageScale);

        UWArmorItemMap.BodySlot? leFound = lOGeometry.SlotAt(liX, liRow);

        if (!leFound.HasValue)
            return false;

        peSlot = leFound.Value;
        return true;
    }

    private bool fTryGetBodyZoneRect(UWArmorItemMap.BodySlot peSlot, UWPaperdollGeometry pOGeometry, out Rect pORect)
    {
        pORect = Rect.zero;
        int liPiece;
        float lfW;
        float lfH;

        switch (peSlot)
        {
            case UWArmorItemMap.BodySlot.Helmet:
                liPiece = UWPaperdollGeometry.Helmet;
                lfW = 20f;
                lfH = 16f;
                break;
            case UWArmorItemMap.BodySlot.Chest:
                liPiece = UWPaperdollGeometry.Chest;
                lfW = 28f;
                lfH = 22f;
                break;
            case UWArmorItemMap.BodySlot.Gloves:
                liPiece = UWPaperdollGeometry.Gloves;
                lfW = 34f;
                lfH = 14f;
                break;
            case UWArmorItemMap.BodySlot.Legs:
                liPiece = UWPaperdollGeometry.Legs;
                lfW = 22f;
                lfH = 24f;
                break;
            case UWArmorItemMap.BodySlot.Boots:
                liPiece = UWPaperdollGeometry.Boots;
                lfW = 22f;
                lfH = 14f;
                break;
            default:
                return false;
        }

        UWRectInt lOPage = pOGeometry.Page;
        float lfSrcX = pOGeometry.ArmourX[liPiece];
        float lfSrcY = pOGeometry.ArmourY[liPiece];
        float lfLeft = pOGeometry.FigureAxisX + ((lfSrcX - pOGeometry.FigureAxisX) * UWModernHudArt.PixelAspectX);
        float lfX = mOPageRect.xMin + ((lfLeft - lOPage.X + pOGeometry.Shift) * mfPageScale);
        float lfY = mOPageRect.yMax - ((lfSrcY - lOPage.Y + lfH) * mfPageScale);
        pORect = new Rect(lfX, lfY, lfW * UWModernHudArt.PixelAspectX * mfPageScale, lfH * mfPageScale);
        return true;
    }

    private static string fEquipSlotDisplayName(UWArmorItemMap.BodySlot peSlot, UWInventoryModel pOModel)
    {
        bool lbMain = pOModel != null && peSlot == pOModel.MainHandSlot;

        switch (peSlot)
        {
            case UWArmorItemMap.BodySlot.Helmet: return "Head";
            case UWArmorItemMap.BodySlot.Chest: return "Chest";
            case UWArmorItemMap.BodySlot.Legs: return "Legs";
            case UWArmorItemMap.BodySlot.Gloves: return "Gloves";
            case UWArmorItemMap.BodySlot.Boots: return "Boots";
            case UWArmorItemMap.BodySlot.RightHandSlot: return lbMain ? "Right Hand (Main)" : "Right Hand";
            case UWArmorItemMap.BodySlot.LeftHandSlot: return lbMain ? "Left Hand (Main)" : "Left Hand";
            case UWArmorItemMap.BodySlot.RightOffHandSlot: return "Right Shoulder";
            case UWArmorItemMap.BodySlot.LeftOffHandSlot: return "Left Shoulder";
            case UWArmorItemMap.BodySlot.RightRing: return "Right Ring";
            case UWArmorItemMap.BodySlot.LeftRing: return "Left Ring";
            default: return peSlot.ToString();
        }
    }

    private void fFormatItemInfo(UWObject pOItem, out string psName, out string psDetail)
    {
        DataImport lOData = UWModernUi.Data;
        int liCount = UWStackRules.CountAtLeastOne(pOItem);
        bool lbCursed = false;
        string lsTalisman = null;
        string lsEffect = string.Empty;

        if (UWLoreCheck.CanBeIdentified(pOItem, lOData.CommonObjectProperties)
            && (pOItem.Heading & 0x3) == UWLoreCheck.ResultNamed)
        {
            lsTalisman = UWTalismans.GetName(pOItem.ID, lOData.Strings);

            if (string.IsNullOrEmpty(lsTalisman))
            {
                List<UWObject> lOObjects = fInv() != null ? fInv().ItemRecords : null;
                UWEnchantment.Result lOEnch = UWEnchantment.Get(pOItem, lOObjects, lOData.Strings);

                if (lOEnch.IsCursed)
                    lbCursed = true;
                else if (!string.IsNullOrEmpty(lOEnch.Name))
                    lsEffect = "of " + lOEnch.Name;

                if (lOEnch.Charges >= 0)
                {
                    string lsCharges = lOEnch.Charges == 1 ? "1 charge" : (lOEnch.Charges + " charges");
                    lsEffect = string.IsNullOrEmpty(lsEffect) ? lsCharges : (lsEffect + " (" + lsCharges + ")");
                }
            }
        }

        psName = !string.IsNullOrEmpty(lsTalisman)
            ? (liCount > 1 ? (liCount + " " + lsTalisman) : lsTalisman)
            : UWText.ObjectLabel(lOData, pOItem.ID, liCount, lbCursed);
        psName = fCapitalize(psName);

        int liWeight = UWInventoryWeight.GetItemTenthStones(pOItem, lOData.CommonObjectProperties);
        string lsWeight = UWInventoryWeight.Format(liWeight) + " st";
        psDetail = string.IsNullOrEmpty(lsEffect) ? lsWeight : (lsEffect + "  ·  " + lsWeight);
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

        lOTex = UWTextureFactory.FromTexture(lOSource, FilterMode.Point, "UWVrItem_" + piObjectId, TextureWrapMode.Clamp);
        return mOItemTexCache.Set(piObjectId, lOStamp, lOTex);
    }

    private void fEnsureGameFont()
    {
        Font lOGameFont = UWInterfaceFont.ModernOrInterface;

        if (lOGameFont == null || lOGameFont == mOFont)
            return;

        mOFont = lOGameFont;

        if (mOCanvasGo == null)
            return;

        Text[] lOAll = mOCanvasGo.GetComponentsInChildren<Text>(true);

        for (int i = 0; i < lOAll.Length; i++)
            lOAll[i].font = mOFont;
    }

    private static string fCapitalize(string psText)
    {
        if (string.IsNullOrEmpty(psText) || char.IsUpper(psText[0]))
            return psText;

        return char.ToUpperInvariant(psText[0]) + psText.Substring(1);
    }

    // ------------------------------------------------- UI Construction

    private void fBuildCanvas()
    {
        mOFont = UWInterfaceFont.ModernOrInterface;

        if (mOFont == null)
            mOFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        mOCanvasGo = new GameObject("UW VR Satchel Board");
        mOCanvasGo.layer = 0;

        mOOverlayMaterial = new Material(Graphic.defaultGraphicMaterial);
        mOOverlayMaterial.name = "UWVrSatchelBoardMat";
        // Standard LEqual depth test + Transparent queue so controller hands stay naturally in front of the
        // board and the VR laser pointer (sortingOrder 100, Overlay queue 4010) always draws cleanly on top.
        mOOverlayMaterial.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
        mOOverlayMaterial.renderQueue = 3040;

        Canvas lOCanvas = mOCanvasGo.AddComponent<Canvas>();
        lOCanvas.renderMode = RenderMode.WorldSpace;
        lOCanvas.sortingOrder = 15;

        mOCanvasRect = (RectTransform)mOCanvasGo.transform;
        mOCanvasRect.sizeDelta = new Vector2(CanvasW, CanvasH);

        // Outer frame & dark parchment-slate backdrop
        Image lOBorder = fCreateImage(mOCanvasGo.transform, "Border", new Rect(0f, 0f, CanvasW, CanvasH), ColBorder);
        fCreateImage(lOBorder.transform, "Background", new Rect(4f, 4f, CanvasW - 8f, CanvasH - 8f), ColBg);

        // Header bar
        fCreateImage(mOCanvasGo.transform, "HeaderBg", new Rect(4f, CanvasH - 60f, CanvasW - 8f, 56f), ColHeaderBg);

        mOGearTabRect = new Rect(14f, CanvasH - 52f, 82f, 40f);
        mOStatsTabRect = new Rect(102f, CanvasH - 52f, 86f, 40f);
        mOVrTabRect = new Rect(194f, CanvasH - 52f, 56f, 40f);
        mOCloseBtnRect = new Rect(CanvasW - 54f, CanvasH - 52f, 40f, 40f);

        mOGearTabImg = fCreateButton(mOCanvasGo.transform, "GearTab", mOGearTabRect, ColTabActive, "GEAR", 18, ColTextGold);
        mOStatsTabImg = fCreateButton(mOCanvasGo.transform, "StatsTab", mOStatsTabRect, ColTabIdle, "STATS", 18, ColTextBright);
        mOVrTabImg = fCreateButton(mOCanvasGo.transform, "VrTab", mOVrTabRect, ColTabIdle, "VR", 18, ColTextBright);
        mOCloseBtnImg = fCreateButton(mOCanvasGo.transform, "CloseBtn", mOCloseBtnRect, ColTabIdle, "X", 21, ColTextBright);

        fCreateText(mOCanvasGo.transform, "BoardTitle", new Rect(260f, CanvasH - 52f, 260f, 40f),
            21, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Bold).text = "ADVENTURER'S SATCHEL";

        // Weight readout & bar
        mOWeightText = fCreateText(mOCanvasGo.transform, "WeightText", new Rect(540f, CanvasH - 38f, 300f, 26f),
            16, TextAnchor.MiddleRight, ColTextGold, FontStyle.Bold);

        Image lOBarBg = fCreateImage(mOCanvasGo.transform, "WeightBarBg", new Rect(640f, CanvasH - 50f, 200f, 9f), new Color(0.06f, 0.05f, 0.04f, 0.95f));
        GameObject lOFillGo = new GameObject("Fill");
        lOFillGo.layer = 0;
        lOFillGo.transform.SetParent(lOBarBg.transform, false);
        mOWeightBarFill = lOFillGo.AddComponent<Image>();
        mOWeightBarFill.material = mOOverlayMaterial;
        mOWeightBarFill.color = ColTextGold;
        mOWeightBarFill.raycastTarget = false;
        mOWeightBarFill.rectTransform.anchorMin = Vector2.zero;
        mOWeightBarFill.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        mOWeightBarFill.rectTransform.offsetMin = Vector2.zero;
        mOWeightBarFill.rectTransform.offsetMax = Vector2.zero;

        // Three Wing Containers (y = 114..552, height = 438)
        fCreateImage(mOCanvasGo.transform, "LeftWingBg", new Rect(14f, 114f, 310f, 438f), ColWingBg);
        fCreateImage(mOCanvasGo.transform, "CenterWingBg", new Rect(336f, 114f, 280f, 438f), ColWingBg);
        fCreateImage(mOCanvasGo.transform, "RightWingBg", new Rect(628f, 114f, 278f, 438f), ColWingBg);
        mOBagDropZone = new Rect(628f, 114f, 278f, 438f);

        fBuildLeftWing();
        fBuildCenterWing();
        fBuildRightWing();
        fBuildBottomInspector();

        // Cursor ghost on top of everything on the board
        mOCursorGhost = fCreateRawImage(mOCanvasGo.transform, "CursorGhost", new Rect(0f, 0f, 56f, 56f));
        mOCursorGhost.color = new Color(1f, 1f, 1f, 0.92f);
        mOCursorGhost.enabled = false;
        mOCursorGhostCount = fCreateText(mOCursorGhost.transform, "Count", new Rect(0f, 0f, 54f, 22f),
            16, TextAnchor.LowerRight, ColTextGold, FontStyle.Bold);
        mOCursorGhostCount.enabled = false;

        mOCanvasGo.SetActive(false);
    }

    private void fBuildLeftWing()
    {
        // --- GEAR SUB-ROOT ---
        mOGearRoot = new GameObject("GearRoot");
        mOGearRoot.layer = 0;
        mOGearRoot.transform.SetParent(mOCanvasGo.transform, false);
        fSetRect(mOGearRoot.AddComponent<RectTransform>(), new Rect(0f, 0f, CanvasW, CanvasH));

        fCreateText(mOGearRoot.transform, "GearTitle", new Rect(22f, 520f, 294f, 26f),
            17, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold).text = "WORN & CARRIED";

        // Authentic Underworld paperdoll page (UW1 leather / UW2 marble) + character figure + 6 carried/ring slots.
        // Character faces outward: viewer's left = character's RIGHT side; viewer's right = character's LEFT side.
        mOPaperdollBorder = fCreateImage(mOGearRoot.transform, "PaperdollBorder", new Rect(26f, 200f, 286f, 310f), ColBorder);
        mOPaperdollPage = fCreateRawImage(mOGearRoot.transform, "PaperdollPage", new Rect(28f, 202f, 282f, 306f));
        mOPaperdollPage.enabled = false;

        mOPaperdollFigure = fCreateRawImage(mOGearRoot.transform, "PaperdollFigure", new Rect(100f, 220f, 120f, 240f));
        mOPaperdollFigure.enabled = false;

        // Subtle anatomical R / L markers matching the character's outward-facing perspective.
        fCreateText(mOGearRoot.transform, "SideRightLabel", new Rect(26f, 492f, 36f, 20f),
            13, TextAnchor.MiddleLeft, ColTextDim, FontStyle.Bold).text = "R";
        fCreateText(mOGearRoot.transform, "SideLeftLabel", new Rect(276f, 492f, 36f, 20f),
            13, TextAnchor.MiddleRight, ColTextDim, FontStyle.Bold).text = "L";

        // Body armor hover highlight (for Head, Chest, Gloves, Legs, Boots).
        mOBodyHoverFill = fCreateImage(mOGearRoot.transform, "BodyHoverFill", Rect.zero, new Color(0.98f, 0.84f, 0.44f, 0.18f));
        mOBodyHoverFill.enabled = false;
        fBuildStandaloneOutline(mOGearRoot.transform, "BodyHoverEdge", mOBodyHoverEdges);

        // 6 icon slots overlaid on the authentic paperdoll's shoulder, hand, and ring places.
        UWArmorItemMap.BodySlot[] leDefaultIconSlots =
        {
            UWArmorItemMap.BodySlot.LeftRing,
            UWArmorItemMap.BodySlot.RightRing,
            UWArmorItemMap.BodySlot.RightHandSlot,
            UWArmorItemMap.BodySlot.LeftHandSlot,
            UWArmorItemMap.BodySlot.LeftOffHandSlot,
            UWArmorItemMap.BodySlot.RightOffHandSlot
        };

        for (int i = 0; i < mOPaperdollIconSlots.Length; i++)
        {
            SlotUi lOSlot = fCreatePaperdollIconSlot(mOGearRoot.transform, "PaperdollSlot_" + i, leDefaultIconSlots[i], i);
            mOPaperdollIconSlots[i] = lOSlot;
            mOEquipSlots.Add(lOSlot);
        }

        // Logical SlotUi entries for the 5 body armor zones (visuals are composited directly onto mOPaperdollFigure).
        UWArmorItemMap.BodySlot[] leArmourSlots =
        {
            UWArmorItemMap.BodySlot.Helmet,
            UWArmorItemMap.BodySlot.Chest,
            UWArmorItemMap.BodySlot.Legs,
            UWArmorItemMap.BodySlot.Gloves,
            UWArmorItemMap.BodySlot.Boots
        };

        for (int i = 0; i < leArmourSlots.Length; i++)
            mOEquipSlots.Add(new SlotUi { Kind = SlotKindEnum.Equip, EquipSlot = leArmourSlots[i] });

        // Lower-corner Sleep (Bedroll) and Track (Boots) buttons matching the flat-screen modern character panel.
        for (int liFoot = 0; liFoot < 2; liFoot++)
        {
            GameObject lOFootGo = new GameObject(liFoot == 0 ? "FootSleepBtn" : "FootTrackBtn");
            lOFootGo.layer = 0;
            lOFootGo.transform.SetParent(mOGearRoot.transform, false);
            fSetRect(lOFootGo.AddComponent<RectTransform>(), Rect.zero);

            mOFootTints[liFoot] = fCreateImage(lOFootGo.transform, "Tint", Rect.zero, Color.clear);

            for (int liEdge = 0; liEdge < 4; liEdge++)
                mOFootOutlines[liFoot, liEdge] = fCreateImage(lOFootGo.transform, "Edge_" + liEdge, Rect.zero, Color.clear);

            mOFootIcons[liFoot] = fCreateRawImage(lOFootGo.transform, "Icon", Rect.zero);
            mOFootIcons[liFoot].enabled = false;
        }

        mOSlotHintText = fCreateText(mOGearRoot.transform, "PaperdollSlotHint", new Rect(22f, 166f, 294f, 24f),
            15, TextAnchor.MiddleCenter, ColTextDim, FontStyle.Bold);
        mOSlotHintText.text = "Left/Right from character's view";

        mOEatBtnRect = new Rect(24f, 122f, 290f, 40f);
        mOEatBtnImg = fCreateButton(mOGearRoot.transform, "EatBtn", mOEatBtnRect, ColBtnDisabled, "EAT / DRINK HELD ITEM", 16, ColTextDim);
        mOEatBtnText = mOEatBtnImg.GetComponentInChildren<Text>();

        // --- STATS SUB-ROOT ---
        mOStatsRoot = new GameObject("StatsRoot");
        mOStatsRoot.layer = 0;
        mOStatsRoot.transform.SetParent(mOCanvasGo.transform, false);
        fSetRect(mOStatsRoot.AddComponent<RectTransform>(), new Rect(0f, 0f, CanvasW, CanvasH));

        mOCharHeaderText = fCreateText(mOStatsRoot.transform, "CharHeader", new Rect(24f, 492f, 290f, 52f),
            19, TextAnchor.MiddleLeft, ColTextGold, FontStyle.Bold);

        for (int i = 0; i < UWCharacterSheet.ValueCount; i++)
        {
            int liCol = i % 2;
            int liRow = i / 2;
            float lfX = 24f + (liCol * 148f);
            float lfY = 456f - (liRow * 28f);
            mOStatTexts[i] = fCreateText(mOStatsRoot.transform, "Stat_" + i, new Rect(lfX, lfY, 144f, 26f),
                16, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Normal);
        }

        fCreateImage(mOStatsRoot.transform, "StatRule", new Rect(24f, 386f, 290f, 2f), ColBorder);
        mOSkillPointsText = fCreateText(mOStatsRoot.transform, "SkillPoints", new Rect(24f, 356f, 210f, 26f),
            16, TextAnchor.MiddleLeft, ColTextGold, FontStyle.Bold);

        mOSkillUpRect = new Rect(242f, 354f, 32f, 28f);
        mOSkillDownRect = new Rect(280f, 354f, 32f, 28f);
        mOSkillUpImg = fCreateButton(mOStatsRoot.transform, "SkillUp", mOSkillUpRect, ColTabActive, "▲", 15, ColTextBright);
        mOSkillDownImg = fCreateButton(mOStatsRoot.transform, "SkillDown", mOSkillDownRect, ColTabActive, "▼", 15, ColTextBright);

        for (int i = 0; i < VisibleSkillRows; i++)
        {
            float lfY = 322f - (i * 28f);
            mOSkillNameTexts[i] = fCreateText(mOStatsRoot.transform, "SkillName_" + i, new Rect(24f, lfY, 224f, 26f),
                16, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Normal);
            mOSkillValTexts[i] = fCreateText(mOStatsRoot.transform, "SkillVal_" + i, new Rect(250f, lfY, 62f, 26f),
                16, TextAnchor.MiddleRight, ColTextGold, FontStyle.Bold);
        }

        mOStatsRoot.SetActive(false);

        // --- VR COMFORT SETTINGS SUB-ROOT ---
        mOVrRoot = new GameObject("VrSettingsRoot");
        mOVrRoot.layer = 0;
        mOVrRoot.transform.SetParent(mOCanvasGo.transform, false);
        fSetRect(mOVrRoot.AddComponent<RectTransform>(), new Rect(0f, 0f, CanvasW, CanvasH));

        fCreateText(mOVrRoot.transform, "VrTitle", new Rect(22f, 520f, 294f, 26f),
            17, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold).text = "VR COMFORT";

        // Row 1: Turn Mode
        fCreateText(mOVrRoot.transform, "VrTurnLabel", new Rect(24f, 470f, 112f, 40f),
            16, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Bold).text = "Turn Mode";
        mOVrTurnModeRect = new Rect(140f, 470f, 174f, 40f);
        mOVrTurnModeImg = fCreateButton(mOVrRoot.transform, "VrTurnModeBtn", mOVrTurnModeRect, ColTabActive, "Snap Turn", 16, ColTextGold);
        mOVrTurnModeText = mOVrTurnModeImg.GetComponentInChildren<Text>();

        // Row 2: Snap Angle / Smooth Speed stepper
        mOVrTurnRateLabel = fCreateText(mOVrRoot.transform, "VrRateLabel", new Rect(24f, 422f, 112f, 40f),
            16, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Bold);
        mOVrTurnRateLabel.text = "Snap Angle";
        mOVrTurnRateDownRect = new Rect(140f, 422f, 40f, 40f);
        mOVrTurnRateUpRect = new Rect(274f, 422f, 40f, 40f);
        mOVrTurnRateDownImg = fCreateButton(mOVrRoot.transform, "VrRateDown", mOVrTurnRateDownRect, ColTabActive, "−", 20, ColTextBright);
        mOVrTurnRateValText = fCreateText(mOVrRoot.transform, "VrRateVal", new Rect(182f, 422f, 90f, 40f),
            16, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold);
        mOVrTurnRateUpImg = fCreateButton(mOVrRoot.transform, "VrRateUp", mOVrTurnRateUpRect, ColTabActive, "+", 20, ColTextBright);

        // Row 3: Move Direction
        fCreateText(mOVrRoot.transform, "VrMoveLabel", new Rect(24f, 374f, 112f, 40f),
            16, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Bold).text = "Move Dir";
        mOVrMoveDirRect = new Rect(140f, 374f, 174f, 40f);
        mOVrMoveDirImg = fCreateButton(mOVrRoot.transform, "VrMoveDirBtn", mOVrMoveDirRect, ColTabActive, "Head", 16, ColTextGold);
        mOVrMoveDirText = mOVrMoveDirImg.GetComponentInChildren<Text>();

        // Row 4: Height Offset stepper
        fCreateText(mOVrRoot.transform, "VrHeightLabel", new Rect(24f, 326f, 112f, 40f),
            16, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Bold).text = "Height";
        mOVrHeightDownRect = new Rect(140f, 326f, 40f, 40f);
        mOVrHeightUpRect = new Rect(274f, 326f, 40f, 40f);
        mOVrHeightDownImg = fCreateButton(mOVrRoot.transform, "VrHeightDown", mOVrHeightDownRect, ColTabActive, "−", 20, ColTextBright);
        mOVrHeightValText = fCreateText(mOVrRoot.transform, "VrHeightVal", new Rect(182f, 326f, 90f, 40f),
            16, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold);
        mOVrHeightUpImg = fCreateButton(mOVrRoot.transform, "VrHeightUp", mOVrHeightUpRect, ColTabActive, "+", 20, ColTextBright);

        // Row 5: Comfort Vignette
        fCreateText(mOVrRoot.transform, "VrVigLabel", new Rect(24f, 278f, 112f, 40f),
            16, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Bold).text = "Vignette";
        mOVrVignetteRect = new Rect(140f, 278f, 174f, 40f);
        mOVrVignetteImg = fCreateButton(mOVrRoot.transform, "VrVigBtn", mOVrVignetteRect, ColTabActive, "Off", 16, ColTextGold);
        mOVrVignetteText = mOVrVignetteImg.GetComponentInChildren<Text>();

        // Row 6: VR HUD Mode
        fCreateText(mOVrRoot.transform, "VrHudLabel", new Rect(24f, 230f, 112f, 40f),
            16, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Bold).text = "HUD Mode";
        mOVrHudModeRect = new Rect(140f, 230f, 174f, 40f);
        mOVrHudModeImg = fCreateButton(mOVrRoot.transform, "VrHudBtn", mOVrHudModeRect, ColTabActive, "VR UI", 15, ColTextGold);
        mOVrHudModeText = mOVrHudModeImg.GetComponentInChildren<Text>();

        // Bottom actions: Recenter & Reset Defaults
        mOVrRecenterRect = new Rect(24f, 174f, 290f, 42f);
        mOVrRecenterImg = fCreateButton(mOVrRoot.transform, "VrRecenterBtn", mOVrRecenterRect, ColBtnAction, "RECENTER POSE", 16, Color.white);

        mOVrResetRect = new Rect(24f, 124f, 290f, 38f);
        mOVrResetImg = fCreateButton(mOVrRoot.transform, "VrResetBtn", mOVrResetRect, ColBtnDrop, "RESET VR DEFAULTS", 15, ColTextBright);

        mOVrRoot.SetActive(false);
    }

    private void fBuildCenterWing()
    {
        fCreateText(mOCanvasGo.transform, "PackTitle", new Rect(344f, 520f, 264f, 26f),
            17, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold).text = "BACKPACK";

        const float lfStartX = 352f;
        const float lfStartTop = 512f;
        const float lfSlotW = 118f;
        const float lfSlotH = 92f;
        const float lfGapX = 12f;
        const float lfGapY = 10f;

        for (int i = 0; i < UWInventoryModel.BackpackSize; i++)
        {
            int liCol = i % 2;
            int liRow = i / 2;
            float lfX = lfStartX + (liCol * (lfSlotW + lfGapX));
            float lfY = lfStartTop - ((liRow + 1) * lfSlotH) - (liRow * lfGapY);
            SlotUi lOSlot = fCreateSlot(mOCanvasGo.transform, "Pack_" + i, SlotKindEnum.Backpack, default, i, null,
                new Rect(lfX, lfY, lfSlotW, lfSlotH));
            mOBackpackSlots.Add(lOSlot);
        }
    }

    private void fBuildRightWing()
    {
        mOBagTitleText = fCreateText(mOCanvasGo.transform, "BagTitle", new Rect(636f, 520f, 180f, 26f),
            17, TextAnchor.MiddleLeft, ColTextGold, FontStyle.Bold);

        mOBagUpRect = new Rect(818f, 518f, 40f, 28f);
        mOBagCloseRect = new Rect(862f, 518f, 36f, 28f);
        mOBagUpImg = fCreateButton(mOCanvasGo.transform, "BagUp", mOBagUpRect, ColBtnDisabled, "↑", 17, ColTextBright);
        mOBagCloseImg = fCreateButton(mOCanvasGo.transform, "BagClose", mOBagCloseRect, ColBtnDisabled, "X", 16, ColTextBright);

        mOBagSlotsRoot = new GameObject("BagSlotsRoot");
        mOBagSlotsRoot.layer = 0;
        mOBagSlotsRoot.transform.SetParent(mOCanvasGo.transform, false);
        fSetRect(mOBagSlotsRoot.AddComponent<RectTransform>(), new Rect(0f, 0f, CanvasW, CanvasH));

        const float lfStartX = 640f;
        const float lfStartTop = 512f;
        const float lfSlotW = 106f;
        const float lfSlotH = 92f;
        const float lfGapX = 10f;
        const float lfGapY = 10f;

        for (int i = 0; i < UWInventoryModel.ContainerSlotCount; i++)
        {
            int liCol = i % 2;
            int liRow = i / 2;
            float lfX = lfStartX + (liCol * (lfSlotW + lfGapX));
            float lfY = lfStartTop - ((liRow + 1) * lfSlotH) - (liRow * lfGapY);
            SlotUi lOSlot = fCreateSlot(mOBagSlotsRoot.transform, "BagSlot_" + i, SlotKindEnum.Container, default, i, null,
                new Rect(lfX, lfY, lfSlotW, lfSlotH));
            mOContainerSlots.Add(lOSlot);
        }

        mOBagScrollUpRect = new Rect(866f, 412f, 32f, 96f);
        mOBagScrollDownRect = new Rect(866f, 122f, 32f, 96f);
        mOBagScrollUpImg = fCreateButton(mOBagSlotsRoot.transform, "BagScrollUp", mOBagScrollUpRect, ColTabActive, "▲", 16, ColTextBright);
        mOBagScrollDownImg = fCreateButton(mOBagSlotsRoot.transform, "BagScrollDown", mOBagScrollDownRect, ColTabActive, "▼", 16, ColTextBright);

        mOBagEmptyHint = fCreateText(mOCanvasGo.transform, "BagEmptyHint", new Rect(642f, 180f, 250f, 280f),
            16, TextAnchor.MiddleCenter, ColTextDim, FontStyle.Normal);
        mOBagEmptyHint.horizontalOverflow = HorizontalWrapMode.Wrap;
        mOBagEmptyHint.text = "Hold Trigger on any sack, pouch, or box to open it here.\n\nTap Trigger to pick up or place items.\n\nPress B on any item to inspect it.";
    }

    private void fBuildBottomInspector()
    {
        fCreateImage(mOCanvasGo.transform, "InspectorSep", new Rect(14f, 106f, CanvasW - 28f, 2f), ColBorder);
        fCreateImage(mOCanvasGo.transform, "InspectorBg", new Rect(4f, 4f, CanvasW - 8f, 102f), ColHeaderBg);

        mOInspectNameText = fCreateText(mOCanvasGo.transform, "InspectName", new Rect(18f, 58f, 446f, 38f),
            21, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Bold);
        mOInspectDetailText = fCreateText(mOCanvasGo.transform, "InspectDetail", new Rect(18f, 18f, 446f, 38f),
            15, TextAnchor.MiddleLeft, ColTextGold, FontStyle.Normal);
        mOInspectDetailText.horizontalOverflow = HorizontalWrapMode.Wrap;

        mOUseBtnRect = new Rect(474f, 30f, 80f, 46f);
        mOEquipBtnRect = new Rect(560f, 30f, 80f, 46f);
        mOPinBtnRect = new Rect(646f, 30f, 84f, 46f);
        mODropBtnRect = new Rect(736f, 30f, 80f, 46f);
        mOReturnBtnRect = new Rect(822f, 30f, 84f, 46f);

        mOUseBtnImg = fCreateButton(mOCanvasGo.transform, "UseBtn", mOUseBtnRect, ColBtnDisabled, "USE", 16, Color.white);
        mOUseBtnText = mOUseBtnImg.GetComponentInChildren<Text>();
        mOEquipBtnImg = fCreateButton(mOCanvasGo.transform, "EquipBtn", mOEquipBtnRect, ColBtnDisabled, "EQUIP", 15, Color.white);
        mOPinBtnImg = fCreateButton(mOCanvasGo.transform, "PinBtn", mOPinBtnRect, ColBtnDisabled, "PIN", 15, ColTextGold);
        mOPinBtnText = mOPinBtnImg.GetComponentInChildren<Text>();
        mODropBtnImg = fCreateButton(mOCanvasGo.transform, "DropBtn", mODropBtnRect, ColBtnDisabled, "DROP", 15, Color.white);
        mOReturnBtnImg = fCreateButton(mOCanvasGo.transform, "ReturnBtn", mOReturnBtnRect, ColBtnDisabled, "BACK", 15, ColTextBright);
    }

    private SlotUi fCreatePaperdollIconSlot(Transform pOParent, string psName, UWArmorItemMap.BodySlot peSlot, int piSlotIdx)
    {
        GameObject lORootGo = new GameObject(psName);
        lORootGo.layer = 0;
        lORootGo.transform.SetParent(pOParent, false);
        fSetRect(lORootGo.AddComponent<RectTransform>(), Rect.zero);

        Image lOBg = fCreateImage(lORootGo.transform, "Tint", Rect.zero, Color.clear);

        for (int liEdge = 0; liEdge < 4; liEdge++)
            mOPaperdollOutlines[piSlotIdx, liEdge] = fCreateImage(lORootGo.transform, "Edge_" + liEdge, Rect.zero, Color.clear);

        RawImage lOIcon = fCreateRawImage(lORootGo.transform, "Icon", Rect.zero);
        lOIcon.enabled = false;

        Text lOCount = fCreateText(lORootGo.transform, "Count", Rect.zero, 15, TextAnchor.LowerRight, ColTextGold, FontStyle.Bold);
        Text lOBagBadge = fCreateText(lORootGo.transform, "BagBadge", Rect.zero, 11, TextAnchor.UpperLeft, ColTextGreen, FontStyle.Bold);

        return new SlotUi
        {
            Kind = SlotKindEnum.Equip,
            EquipSlot = peSlot,
            Index = piSlotIdx,
            Bounds = Rect.zero,
            Background = lOBg,
            Icon = lOIcon,
            CountText = lOCount,
            BagBadge = lOBagBadge
        };
    }

    private void fBuildStandaloneOutline(Transform pOParent, string psPrefix, Image[] pOEdges)
    {
        for (int i = 0; i < 4; i++)
        {
            pOEdges[i] = fCreateImage(pOParent, psPrefix + "_" + i, Rect.zero, Color.clear);
            pOEdges[i].enabled = false;
        }
    }

    private static void fLayoutOutline(Image[,] pOOutlines, int piIdx, float pfW, float pfH, float pfThick)
    {
        fSetRect(pOOutlines[piIdx, 0].rectTransform, new Rect(0f, pfH - pfThick, pfW, pfThick));
        fSetRect(pOOutlines[piIdx, 1].rectTransform, new Rect(0f, 0f, pfW, pfThick));
        fSetRect(pOOutlines[piIdx, 2].rectTransform, new Rect(0f, 0f, pfThick, pfH));
        fSetRect(pOOutlines[piIdx, 3].rectTransform, new Rect(pfW - pfThick, 0f, pfThick, pfH));
    }

    private static void fColorOutline(Image[,] pOOutlines, int piIdx, Color pOColor)
    {
        bool lbShow = pOColor.a > 0.001f;

        for (int i = 0; i < 4; i++)
        {
            pOOutlines[piIdx, i].enabled = lbShow;

            if (lbShow)
                pOOutlines[piIdx, i].color = pOColor;
        }
    }

    private static void fLayoutStandaloneOutline(Image[] pOEdges, Rect pORect, float pfThick, Color pOColor)
    {
        fSetRect(pOEdges[0].rectTransform, new Rect(pORect.x, pORect.yMax - pfThick, pORect.width, pfThick));
        fSetRect(pOEdges[1].rectTransform, new Rect(pORect.x, pORect.y, pORect.width, pfThick));
        fSetRect(pOEdges[2].rectTransform, new Rect(pORect.x, pORect.y, pfThick, pORect.height));
        fSetRect(pOEdges[3].rectTransform, new Rect(pORect.xMax - pfThick, pORect.y, pfThick, pORect.height));

        for (int i = 0; i < 4; i++)
        {
            pOEdges[i].color = pOColor;
            pOEdges[i].enabled = true;
        }
    }

    private static void fHideStandaloneOutline(Image[] pOEdges)
    {
        for (int i = 0; i < 4; i++)
            pOEdges[i].enabled = false;
    }

    private SlotUi fCreateSlot(
        Transform pOParent,
        string psName,
        SlotKindEnum peKind,
        UWArmorItemMap.BodySlot peEquipSlot,
        int piIndex,
        string psEmptyLabel,
        Rect pOBounds)
    {
        GameObject lORootGo = new GameObject(psName);
        lORootGo.layer = 0;
        lORootGo.transform.SetParent(pOParent, false);
        fSetRect(lORootGo.AddComponent<RectTransform>(), pOBounds);

        Image lOBorder = fCreateImage(lORootGo.transform, "Border", new Rect(0f, 0f, pOBounds.width, pOBounds.height), ColBorder);
        Image lOBg = fCreateImage(lORootGo.transform, "Bg", new Rect(2f, 2f, pOBounds.width - 4f, pOBounds.height - 4f), ColSlotIdle);
        RawImage lOIcon = fCreateRawImage(lORootGo.transform, "Icon", new Rect(8f, 8f, pOBounds.width - 16f, pOBounds.height - 16f));
        lOIcon.enabled = false;

        Text lOLabel = null;

        if (!string.IsNullOrEmpty(psEmptyLabel))
        {
            lOLabel = fCreateText(lORootGo.transform, "EmptyLabel", new Rect(4f, 4f, pOBounds.width - 8f, pOBounds.height - 8f),
                14, TextAnchor.MiddleCenter, ColTextDim, FontStyle.Bold);
            lOLabel.text = psEmptyLabel;
        }

        Text lOCount = fCreateText(lORootGo.transform, "Count", new Rect(4f, 4f, pOBounds.width - 10f, 22f),
            16, TextAnchor.LowerRight, ColTextGold, FontStyle.Bold);
        Text lOBagBadge = fCreateText(lORootGo.transform, "BagBadge", new Rect(6f, pOBounds.height - 22f, pOBounds.width - 12f, 18f),
            12, TextAnchor.UpperLeft, ColTextGreen, FontStyle.Bold);

        return new SlotUi
        {
            Kind = peKind,
            EquipSlot = peEquipSlot,
            Index = piIndex,
            Bounds = pOBounds,
            Border = lOBorder,
            Background = lOBg,
            Icon = lOIcon,
            LabelText = lOLabel,
            CountText = lOCount,
            BagBadge = lOBagBadge
        };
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

    private Image fCreateButton(Transform pOParent, string psName, Rect pORect, Color pOBgColor, string psLabel, int piFontSize, Color pOTextColor)
    {
        Image lOImg = fCreateImage(pOParent, psName, pORect, pOBgColor);
        Text lOText = fCreateText(lOImg.transform, "Label", new Rect(0f, 0f, pORect.width, pORect.height), piFontSize, TextAnchor.MiddleCenter, pOTextColor, FontStyle.Bold);
        lOText.text = psLabel;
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
