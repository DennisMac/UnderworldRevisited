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
        Stats = 1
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
    private Rect mOCloseBtnRect;
    private Image mOGearTabImg;
    private Image mOStatsTabImg;
    private Image mOCloseBtnImg;
    private Text mOWeightText;
    private Image mOWeightBarFill;

    // Left Wing: Gear & Stats
    private GameObject mOGearRoot;
    private GameObject mOStatsRoot;
    private readonly List<SlotUi> mOEquipSlots = new List<SlotUi>(11);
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
        else if (mOEatBtnRect.Contains(pOCanvasPos) && lOModel != null && lOModel.CursorItem != null && lOInv != null)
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
        if (UWModernBags.Instance != null && UWModernBags.Instance.IsUsing)
        {
            if (lOTargetItem != null && lOInv != null)
            {
                UWObject lOUsing = UWModernBags.Instance.UsingItem;

                if (!lOInv.UseOn(lOUsing, lOTargetItem))
                    UWModernBags.Instance.CancelUse();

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

        if (meLeftTab == LeftTabEnum.Gear)
            fUpdateGearWing();
        else
            fUpdateStatsWing();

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
        bool lbCloseHover = mbHasHover && mOCloseBtnRect.Contains(mOHoverLocalPos);

        mOGearTabImg.color = meLeftTab == LeftTabEnum.Gear ? ColTabActive : (lbGearHover ? ColTabHover : ColTabIdle);
        mOStatsTabImg.color = meLeftTab == LeftTabEnum.Stats ? ColTabActive : (lbStatsHover ? ColTabHover : ColTabIdle);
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

        for (int i = 0; i < mOEquipSlots.Count; i++)
            fRefreshSlotVisual(mOEquipSlots[i], lOModel);

        bool lbHolding = lOModel != null && lOModel.CursorItem != null;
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
        if (meLeftTab == LeftTabEnum.Gear)
        {
            for (int i = 0; i < mOEquipSlots.Count; i++)
            {
                if (mOEquipSlots[i].Bounds.Contains(pOCanvasPos))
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

        mOGearTabRect = new Rect(14f, CanvasH - 52f, 110f, 40f);
        mOStatsTabRect = new Rect(130f, CanvasH - 52f, 110f, 40f);
        mOCloseBtnRect = new Rect(CanvasW - 54f, CanvasH - 52f, 40f, 40f);

        mOGearTabImg = fCreateButton(mOCanvasGo.transform, "GearTab", mOGearTabRect, ColTabActive, "GEAR", 19, ColTextGold);
        mOStatsTabImg = fCreateButton(mOCanvasGo.transform, "StatsTab", mOStatsTabRect, ColTabIdle, "STATS", 19, ColTextBright);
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

        // 11 Equipment slots arranged like an adventurer paperdoll silhouette:
        // Row 1 (top):    L-SHLDR    HEAD     R-SHLDR
        // Row 2 (mid):    L-HAND     CHEST    R-HAND
        // Row 3 (lower):  L-RING     LEGS     R-RING
        // Row 4 (bottom): GLOVES     BOOTS    [EAT/DRINK]
        const float lfCol0 = 26f;
        const float lfCol1 = 126f;
        const float lfCol2 = 226f;
        const float lfSlotW = 86f;
        const float lfSlotH = 84f;

        fAddEquipSlot(UWArmorItemMap.BodySlot.LeftOffHandSlot,  "L-SHLDR", new Rect(lfCol0, 428f, lfSlotW, lfSlotH));
        fAddEquipSlot(UWArmorItemMap.BodySlot.Helmet,           "HEAD",    new Rect(lfCol1, 428f, lfSlotW, lfSlotH));
        fAddEquipSlot(UWArmorItemMap.BodySlot.RightOffHandSlot, "R-SHLDR", new Rect(lfCol2, 428f, lfSlotW, lfSlotH));

        fAddEquipSlot(UWArmorItemMap.BodySlot.LeftHandSlot,     "L-HAND",  new Rect(lfCol0, 334f, lfSlotW, lfSlotH));
        fAddEquipSlot(UWArmorItemMap.BodySlot.Chest,            "CHEST",   new Rect(lfCol1, 334f, lfSlotW, lfSlotH));
        fAddEquipSlot(UWArmorItemMap.BodySlot.RightHandSlot,    "R-HAND",  new Rect(lfCol2, 334f, lfSlotW, lfSlotH));

        fAddEquipSlot(UWArmorItemMap.BodySlot.LeftRing,         "L-RING",  new Rect(lfCol0, 240f, lfSlotW, lfSlotH));
        fAddEquipSlot(UWArmorItemMap.BodySlot.Legs,             "LEGS",    new Rect(lfCol1, 240f, lfSlotW, lfSlotH));
        fAddEquipSlot(UWArmorItemMap.BodySlot.RightRing,        "R-RING",  new Rect(lfCol2, 240f, lfSlotW, lfSlotH));

        fAddEquipSlot(UWArmorItemMap.BodySlot.Gloves,           "GLOVES",  new Rect(lfCol0, 146f, lfSlotW, lfSlotH));
        fAddEquipSlot(UWArmorItemMap.BodySlot.Boots,            "BOOTS",   new Rect(lfCol1, 146f, lfSlotW, lfSlotH));

        mOEatBtnRect = new Rect(lfCol2, 146f, lfSlotW, lfSlotH);
        mOEatBtnImg = fCreateButton(mOGearRoot.transform, "EatBtn", mOEatBtnRect, ColBtnDisabled, "EAT /\nDRINK", 16, ColTextDim);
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

    private void fAddEquipSlot(UWArmorItemMap.BodySlot peSlot, string psLabel, Rect pOBounds)
    {
        SlotUi lOSlot = fCreateSlot(mOGearRoot.transform, "Equip_" + peSlot, SlotKindEnum.Equip, peSlot, 0, psLabel, pOBounds);
        mOEquipSlots.Add(lOSlot);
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
