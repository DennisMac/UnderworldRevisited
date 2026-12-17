using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UWDataImport;
using UWDataImport.Presentation;
using UWDataImport.UWData;

/// <summary>
/// In-progress VR UI Rune Grimoire & Prepared Rune Sigils:
/// - Floating world-space stone/parchment tablet toggled via Right Grip hold (or tap when shelf is empty, or F7)
///   with a Runes tab (authentic PANELS.GR 1 24-rune stone grid + clear strip), a scrollable Spells tab
///   (circle-by-circle spellbook with icons & castability indicators), and a persistent 3-rune hollow + Cast bar.
/// - Compact 3-rune prepared sigils floating gently above the off-hand's dorsal wrist while the tablet is closed
///   so you always know which spell is chambered for a quick Right Grip tap.
///
/// Works for both UW1 and UW2 via UWModernUi.Session.Magic (100% synced with classic/modern HUD & saves).
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 29)]
public sealed class UWVrRuneTablet : MonoBehaviour
{
    public enum TabEnum
    {
        Runes = 0,
        Spells = 1
    }

    [Header("Floating Rune Tablet (real-world meters)")]
    [Tooltip("Distance of the floating rune tablet in front of the player's eyes (meters).")]
    [SerializeField]
    private float mfDistanceMeters = 1.08f;

    [Tooltip("Vertical offset relative to eye level (meters).")]
    [SerializeField]
    private float mfVerticalOffsetMeters = -0.05f;

    [Tooltip("Physical height of the floating rune tablet (meters).")]
    [SerializeField]
    private float mfTabletHeightMeters = 0.56f;

    [Header("Prepared Off-Hand Rune Sigils (hand-local meters)")]
    [Tooltip("Show the 1-3 currently loaded runes as tiny floating glyphs above your off-hand dorsal wrist.")]
    [SerializeField]
    private bool mbShowOffHandSigils = true;

    [Tooltip("Offset of the 3-rune sigil row on the off-hand dorsal wrist (hand-local meters).")]
    [SerializeField]
    private Vector3 mOSigilLocalOffset = new Vector3(0f, 0.046f, -0.054f);

    [Tooltip("Size of each prepared rune sigil quad on the off-hand (meters).")]
    [SerializeField]
    private float mfSigilSizeMeters = 0.022f;

    private const float CanvasW = 520f;
    private const float CanvasH = 680f;
    private const int VisibleSpellRows = 7;

    private static readonly Color ColBorder = new Color(0.68f, 0.54f, 0.30f, 0.90f);
    private static readonly Color ColBg = new Color(0.08f, 0.07f, 0.06f, 0.94f);
    private static readonly Color ColHeaderBg = new Color(0.14f, 0.11f, 0.08f, 0.96f);
    private static readonly Color ColTabActive = new Color(0.32f, 0.24f, 0.13f, 0.98f);
    private static readonly Color ColTabIdle = new Color(0.15f, 0.12f, 0.09f, 0.92f);
    private static readonly Color ColTabHover = new Color(0.42f, 0.32f, 0.18f, 0.98f);
    private static readonly Color ColBtnCastReady = new Color(0.24f, 0.36f, 0.56f, 0.98f);
    private static readonly Color ColBtnCastHover = new Color(0.34f, 0.52f, 0.78f, 1.0f);
    private static readonly Color ColBtnDisabled = new Color(0.16f, 0.15f, 0.14f, 0.85f);
    private static readonly Color ColTextBright = new Color(0.97f, 0.93f, 0.82f, 1f);
    private static readonly Color ColTextGold = new Color(0.98f, 0.84f, 0.44f, 1f);
    private static readonly Color ColTextAmber = new Color(0.96f, 0.68f, 0.34f, 1f);
    private static readonly Color ColTextDim = new Color(0.54f, 0.52f, 0.48f, 1f);
    private static readonly Color ColHoverGlow = new Color(1f, 0.86f, 0.36f, 0.36f);
    private static readonly Color ColRowHover = new Color(0.38f, 0.30f, 0.16f, 0.78f);
    private static readonly Color ColRowIdle = new Color(0.12f, 0.10f, 0.08f, 0.70f);
    private static readonly Color ColRowSelected = new Color(0.22f, 0.30f, 0.44f, 0.85f);

    private sealed class SpellListEntry
    {
        public bool IsHeader;
        public int Circle;
        public int ManaCost;
        public int Sequence;
        public UWRunicMagic.Spell Spell;
    }

    private sealed class SpellRowUi
    {
        public GameObject Root;
        public Rect Bounds;
        public Image Background;
        public RawImage Icon;
        public Text NameText;
        public Text RuneText;
        public Text MetaText;
    }

    private UWVrRig mORig;
    private GameObject mOCanvasGo;
    private RectTransform mOCanvasRect;
    private Material mOOverlayMaterial;
    private Font mOFont;

    private bool mbOpen;
    private TabEnum meTab = TabEnum.Runes;
    private float mfAnchorYaw;
    private bool mbAnchorValid;

    // Header UI
    private Rect mORunesTabRect;
    private Rect mOSpellsTabRect;
    private Rect mOCloseBtnRect;
    private Image mORunesTabImg;
    private Image mOSpellsTabImg;
    private Image mOCloseBtnImg;
    private Text mOStatusText;

    // Runes Tab UI
    private GameObject mORunesTabRoot;
    private RawImage mOTabletImage;
    private Rect mOTabletRect;
    private RawImage[] mORuneImages;
    private Image mORuneHoverBox;
    private Text mORuneHoverLabel;

    // Spells Tab UI
    private GameObject mOSpellsTabRoot;
    private readonly List<SpellListEntry> mOSpellEntries = new List<SpellListEntry>();
    private readonly SpellRowUi[] mOSpellRows = new SpellRowUi[VisibleSpellRows];
    private Rect mOScrollUpRect;
    private Rect mOScrollDownRect;
    private Image mOScrollUpImg;
    private Image mOScrollDownImg;
    private Text mOScrollIndicator;
    private float mfScrollIndex;
    private int miEntriesHiddenMask = -1;
    private bool mbEntriesUw2;

    // Bottom Cast Bar UI
    private Rect mOHollowRect;
    private Rect mOCastBtnRect;
    private Rect mOPinBtnRect;
    private Rect mOClearBtnRect;
    private Image mOHollowBg;
    private RawImage[] mOHollowRuneImages;
    private Text mOSpellNameText;
    private Text mOSpellMetaText;
    private Image mOCastBtnImg;
    private Text mOCastBtnText;
    private Image mOPinBtnImg;
    private Text mOPinBtnText;
    private Image mOClearBtnImg;

    // Art caches (true RGBA32 textures, destroyed on release/color change)
    private readonly UWArtCache<int> mORuneTexCache = new UWArtCache<int>();
    private readonly UWArtCache<int> mOSpellIconCache = new UWArtCache<int>();
    private Texture2D mOTabletTexture;
    private UWArtStamp mOTabletStamp;
    private bool mbHasTabletStamp;

    // Off-hand prepared rune sigils
    private GameObject mOSigilRoot;
    private Transform mOSigilParent;
    private readonly MeshRenderer[] mOSigilRenderers = new MeshRenderer[UWRuneShelfModel.Capacity];
    private readonly Material[] mOSigilMaterials = new Material[UWRuneShelfModel.Capacity];

    // Per-frame hover state from VR laser
    private bool mbHasHover;
    private Vector2 mOHoverLocalPos; // in (0..CanvasW, 0..CanvasH) bottom-left origin
    private int miLastHoverFrame = -10;

    public bool IsOpen => mbOpen && mOCanvasGo != null && mOCanvasGo.activeSelf;

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        UWVrMode.RuneTablet = this;
        fBuildCanvas();
    }

    private void OnEnable()
    {
        UWVrMode.RuneTablet = this;
    }

    private void OnDisable()
    {
        if (UWVrMode.RuneTablet == this)
            UWVrMode.RuneTablet = null;

        Close();
        fSetSigilsActive(false);
    }

    private void OnDestroy()
    {
        if (UWVrMode.RuneTablet == this)
            UWVrMode.RuneTablet = null;

        mORuneTexCache.ReleaseAll();
        mOSpellIconCache.ReleaseAll();
        fDestroySigils();

        if (mOCanvasGo != null)
            Destroy(mOCanvasGo);

        if (mOOverlayMaterial != null)
            Destroy(mOOverlayMaterial);
    }

    public void Open()
    {
        if (!UWVrMode.IsInProgressUiActive || !UWGameRun.IsWorldRunning)
            return;

        if (UWVrMode.InventoryBoard != null && UWVrMode.InventoryBoard.IsOpen)
            UWVrMode.InventoryBoard.Close();

        if (UWVrMode.QuickWheel != null && UWVrMode.QuickWheel.IsOpen)
            UWVrMode.QuickWheel.Close();

        UWModernUi.Inventory?.AbsorbTrappedRunesInRuneBags();

        mbOpen = true;
        mbAnchorValid = false;
        fSnapInFrontOfPlayer();

        if (mOCanvasGo != null && !mOCanvasGo.activeSelf)
            mOCanvasGo.SetActive(true);

        UWVrMode.SendHaptic(false, 0.14f, 0.035f);
    }

    public void Close()
    {
        mbOpen = false;
        mbHasHover = false;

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

    /// <summary>
    /// Casts the currently loaded 3-rune shelf immediately (used by Right Grip tap).
    /// Returns true if a cast was attempted; returns false if the shelf was empty (caller may open the tablet instead).
    /// </summary>
    public bool TryQuickCastPreparedSpell()
    {
        IUWModernMagic lOMagic = fMagic();

        if (lOMagic == null || !lOMagic.IsReady || lOMagic.IsHeldByAnotherInput)
            return false;

        IReadOnlyList<int> lOShelf = lOMagic.Shelf;

        if (lOShelf == null || lOShelf.Count == 0)
            return false;

        lOMagic.CastShelf();
        UWVrMode.SendHaptic(false, 0.24f, 0.055f);

        if (UWModernUi.IsSpellWaiting)
            Close();

        return true;
    }

    /// <summary>Analytically intersects a world-space VR laser ray against the open floating Rune Tablet.</summary>
    public bool TryRaycastTablet(Ray pOWorldRay, float pfMaxDistance, out Vector2 pOCanvasPos, out Vector3 pOHitPoint)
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

    /// <summary>Processes VR laser hover, trigger click, Right B inspect/close, and thumbstick scroll on the Rune Tablet.</summary>
    public void HandleLaserInput(
        Vector2 pOCanvasPos,
        bool pbClickPressed,
        bool pbInspectPressed,
        float pfScrollAxis,
        bool pbActiveHandLeft)
    {
        mbHasHover = true;
        mOHoverLocalPos = pOCanvasPos;
        miLastHoverFrame = Time.frameCount;

        if (meTab == TabEnum.Spells && Mathf.Abs(pfScrollAxis) > 0.2f)
        {
            float lfMaxScroll = Mathf.Max(0f, mOSpellEntries.Count - VisibleSpellRows);
            mfScrollIndex = Mathf.Clamp(mfScrollIndex - (pfScrollAxis * 6.5f * Time.unscaledDeltaTime), 0f, lfMaxScroll);
        }

        if (pbInspectPressed)
        {
            if (meTab == TabEnum.Runes && fTryGetRuneAt(pOCanvasPos, out int liRune))
            {
                IUWModernMagic lOMagic = fMagic();

                if (lOMagic != null && lOMagic.IsReady)
                {
                    lOMagic.LookAtRune(liRune);
                    UWVrMode.SendHaptic(pbActiveHandLeft, 0.12f, 0.03f);
                }

                return;
            }

            Close();
            return;
        }

        if (!pbClickPressed)
            return;

        // 1. Header buttons
        if (mORunesTabRect.Contains(pOCanvasPos))
        {
            meTab = TabEnum.Runes;
            UWVrMode.SendHaptic(pbActiveHandLeft, 0.10f, 0.025f);
            return;
        }

        if (mOSpellsTabRect.Contains(pOCanvasPos))
        {
            meTab = TabEnum.Spells;
            UWVrMode.SendHaptic(pbActiveHandLeft, 0.10f, 0.025f);
            return;
        }

        if (mOCloseBtnRect.Contains(pOCanvasPos))
        {
            UWVrMode.SendHaptic(pbActiveHandLeft, 0.10f, 0.025f);
            Close();
            return;
        }

        IUWModernMagic lOMagicClick = fMagic();

        if (lOMagicClick == null || !lOMagicClick.IsReady)
            return;

        // 2. Bottom cast bar
        if (mOClearBtnRect.Contains(pOCanvasPos))
        {
            lOMagicClick.ClearShelf();
            UWVrMode.SendHaptic(pbActiveHandLeft, 0.12f, 0.03f);
            return;
        }

        if (mOPinBtnRect.Contains(pOCanvasPos))
        {
            int liSeq = UWRuneShelfModel.SequenceOf(lOMagicClick.Shelf);

            if (UWRunicMagic.TryGetSpell(liSeq, out UWRunicMagic.Spell lOPinSpell)
                && fKnowsSpell(lOMagicClick, lOPinSpell)
                && UWVrMode.QuickWheel != null)
            {
                UWVrMode.SendHaptic(pbActiveHandLeft, 0.16f, 0.035f);
                UWVrMode.QuickWheel.OpenForPinSpell(liSeq);
            }
            else
            {
                UWVrMode.SendHaptic(pbActiveHandLeft, 0.06f, 0.02f);
            }

            return;
        }

        if (mOCastBtnRect.Contains(pOCanvasPos) || mOHollowRect.Contains(pOCanvasPos))
        {
            fCastFromTablet(lOMagicClick, pbActiveHandLeft);
            return;
        }

        // 3. Active tab content
        if (meTab == TabEnum.Runes)
        {
            if (fIsOverClearStrip(pOCanvasPos))
            {
                lOMagicClick.ClearShelf();
                UWVrMode.SendHaptic(pbActiveHandLeft, 0.12f, 0.03f);
                return;
            }

            if (fTryGetRuneAt(pOCanvasPos, out int liRune))
            {
                if (!lOMagicClick.IsHeldByAnotherInput)
                {
                    lOMagicClick.AddToShelf(liRune);
                    UWVrMode.SendHaptic(pbActiveHandLeft, 0.16f, 0.035f);
                }
            }
        }
        else
        {
            float lfMaxScroll = Mathf.Max(0f, mOSpellEntries.Count - VisibleSpellRows);

            if (mOScrollUpRect.Contains(pOCanvasPos))
            {
                mfScrollIndex = Mathf.Clamp(mfScrollIndex - 3f, 0f, lfMaxScroll);
                UWVrMode.SendHaptic(pbActiveHandLeft, 0.08f, 0.02f);
                return;
            }

            if (mOScrollDownRect.Contains(pOCanvasPos))
            {
                mfScrollIndex = Mathf.Clamp(mfScrollIndex + 3f, 0f, lfMaxScroll);
                UWVrMode.SendHaptic(pbActiveHandLeft, 0.08f, 0.02f);
                return;
            }

            int liFirst = Mathf.Clamp(Mathf.RoundToInt(mfScrollIndex), 0, Mathf.Max(0, mOSpellEntries.Count - VisibleSpellRows));

            for (int i = 0; i < VisibleSpellRows; i++)
            {
                int liIdx = liFirst + i;

                if (liIdx >= mOSpellEntries.Count)
                    break;

                SpellListEntry lOEntry = mOSpellEntries[liIdx];

                if (lOEntry.IsHeader || !mOSpellRows[i].Bounds.Contains(pOCanvasPos))
                    continue;

                if (!lOMagicClick.HasRunes(lOEntry.Sequence))
                {
                    UWVrMode.SendHaptic(pbActiveHandLeft, 0.06f, 0.02f);
                    return;
                }

                int liCurrentSeq = UWRuneShelfModel.SequenceOf(lOMagicClick.Shelf);

                if (liCurrentSeq == lOEntry.Sequence)
                {
                    // Already loaded on the shelf: second click casts immediately!
                    fCastFromTablet(lOMagicClick, pbActiveHandLeft);
                }
                else
                {
                    lOMagicClick.PutOnShelf(UWRuneShelfModel.RunesOf(lOEntry.Sequence));
                    UWVrMode.SendHaptic(pbActiveHandLeft, 0.15f, 0.035f);
                }

                return;
            }
        }
    }

    private void fCastFromTablet(IUWModernMagic pOMagic, bool pbHandLeft)
    {
        if (pOMagic.IsHeldByAnotherInput)
            return;

        IReadOnlyList<int> lOShelf = pOMagic.Shelf;

        if (lOShelf == null || lOShelf.Count == 0)
            return;

        pOMagic.CastShelf();
        UWVrMode.SendHaptic(pbHandLeft, 0.25f, 0.06f);

        // If casting entered projectile/target aim mode, close the tablet immediately so the player can aim cleanly.
        if (UWModernUi.IsSpellWaiting)
            Close();
    }

    private void LateUpdate()
    {
        if (!UWVrMode.IsInProgressUiActive || !UWGameRun.IsWorldRunning || UWModernUi.Session == null || UWModernUi.Data == null)
        {
            if (mbOpen)
                Close();

            fSetSigilsActive(false);
            return;
        }

        if ((Time.frameCount - miLastHoverFrame) > 1)
            mbHasHover = false;

        fUpdateOffHandSigils();

        if (!mbOpen || mOCanvasGo == null)
            return;

        fEnsureGameFont();
        fEnsureArt();
        fUpdateHeader();

        if (mORunesTabRoot != null)
            mORunesTabRoot.SetActive(meTab == TabEnum.Runes);

        if (mOSpellsTabRoot != null)
            mOSpellsTabRoot.SetActive(meTab == TabEnum.Spells);

        if (meTab == TabEnum.Runes)
            fUpdateRunesTab();
        else
            fUpdateSpellsTab();

        fUpdateBottomCastBar();
        fUpdateTabletTransform();
    }

    // ------------------------------------------------- Off-Hand Prepared Rune Sigils

    private void fUpdateOffHandSigils()
    {
        IUWModernMagic lOMagic = fMagic();
        IReadOnlyList<int> lOShelf = (lOMagic != null && lOMagic.IsReady) ? lOMagic.Shelf : null;

        bool lbShow = mbShowOffHandSigils
            && !mbOpen
            && lOShelf != null
            && lOShelf.Count > 0;

        if (!lbShow)
        {
            fSetSigilsActive(false);
            return;
        }

        if (mORig == null)
            mORig = GetComponent<UWVrRig>();

        // Mount on off-hand (left hand for right-handed characters, right hand for left-handed characters).
        UWVrHandVisual lOOffHand = UWVrMode.IsWeaponHandLeft
            ? (mORig != null ? mORig.RightHandVisual : null)
            : (mORig != null ? mORig.LeftHandVisual : null);

        if (lOOffHand == null || lOOffHand.HandRoot == null)
        {
            fSetSigilsActive(false);
            return;
        }

        if (mOSigilRoot == null || mOSigilParent != lOOffHand.HandRoot)
            fCreateSigilsOn(lOOffHand.HandRoot);

        if (!mOSigilRoot.activeSelf)
            mOSigilRoot.SetActive(true);

        mOSigilRoot.transform.localPosition = mOSigilLocalOffset;
        // Face upward (+Y dorsal face of wrist) with rune tops pointing toward fingers (+Z).
        mOSigilRoot.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        int liCount = Mathf.Min(lOShelf.Count, UWRuneShelfModel.Capacity);
        float lfPitch = mfSigilSizeMeters * 1.12f;
        float lfStartX = -((liCount - 1) * lfPitch * 0.5f);

        for (int i = 0; i < UWRuneShelfModel.Capacity; i++)
        {
            MeshRenderer lORend = mOSigilRenderers[i];

            if (lORend == null)
                continue;

            if (i >= liCount)
            {
                if (lORend.gameObject.activeSelf)
                    lORend.gameObject.SetActive(false);

                continue;
            }

            Texture2D lOTex = fGetRuneTexture(lOShelf[i]);

            if (lOTex == null)
            {
                if (lORend.gameObject.activeSelf)
                    lORend.gameObject.SetActive(false);

                continue;
            }

            if (!lORend.gameObject.activeSelf)
                lORend.gameObject.SetActive(true);

            float lfAspect = (lOTex.width * UWModernHudArt.PixelAspectX) / Mathf.Max(1f, lOTex.height);
            lORend.transform.localPosition = new Vector3(lfStartX + (i * lfPitch), 0f, 0f);
            lORend.transform.localScale = new Vector3(mfSigilSizeMeters * lfAspect, mfSigilSizeMeters, 1f);

            if (mOSigilMaterials[i] != null && mOSigilMaterials[i].mainTexture != lOTex)
                mOSigilMaterials[i].mainTexture = lOTex;
        }
    }

    private void fCreateSigilsOn(Transform pOHandRoot)
    {
        fDestroySigils();

        mOSigilRoot = new GameObject("UW VR Prepared Rune Sigils");
        mOSigilRoot.layer = 0;
        mOSigilRoot.transform.SetParent(pOHandRoot, false);
        mOSigilParent = pOHandRoot;

        Shader lOShader = (mORig != null && mORig.VrUiQuadShader != null)
            ? mORig.VrUiQuadShader
            : Shader.Find("UW/VrUiQuad");

        if (lOShader == null)
            lOShader = Shader.Find("Unlit/Transparent");

        for (int i = 0; i < UWRuneShelfModel.Capacity; i++)
        {
            GameObject lOQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            lOQuad.name = "Sigil_" + i;
            lOQuad.layer = 0;
            lOQuad.transform.SetParent(mOSigilRoot.transform, false);

            Collider lOCol = lOQuad.GetComponent<Collider>();

            if (lOCol != null)
                Destroy(lOCol);

            MeshRenderer lORend = lOQuad.GetComponent<MeshRenderer>();
            lORend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lORend.receiveShadows = false;

            Material lOMat = new Material(lOShader);
            lOMat.name = "UWVrPreparedSigilMat_" + i;
            lOMat.color = new Color(1f, 0.96f, 0.88f, 0.95f);
            lOMat.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
            lOMat.renderQueue = 3001;
            lORend.sharedMaterial = lOMat;

            lOQuad.SetActive(false);
            mOSigilRenderers[i] = lORend;
            mOSigilMaterials[i] = lOMat;
        }

        mOSigilRoot.SetActive(false);
    }

    private void fSetSigilsActive(bool pbActive)
    {
        if (mOSigilRoot != null && mOSigilRoot.activeSelf != pbActive)
            mOSigilRoot.SetActive(pbActive);
    }

    private void fDestroySigils()
    {
        for (int i = 0; i < mOSigilMaterials.Length; i++)
        {
            if (mOSigilMaterials[i] != null)
            {
                Destroy(mOSigilMaterials[i]);
                mOSigilMaterials[i] = null;
            }

            mOSigilRenderers[i] = null;
        }

        if (mOSigilRoot != null)
        {
            Destroy(mOSigilRoot);
            mOSigilRoot = null;
        }

        mOSigilParent = null;
    }

    // ------------------------------------------------- Tablet Layout & Updates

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
        fUpdateTabletTransform();
    }

    private void fUpdateTabletTransform()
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

        // Pull the tablet cleanly in front of close dungeon walls while staying behind the player's hands
        // so standard depth testing (ZTest LEqual) keeps hands naturally in front of the UI without wall clipping.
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

        // Preserve consistent angular size when pulled closer in front of a nearby wall.
        float lfSizeScale = lfDistMeters / Mathf.Max(0.2f, lfNominalDistMeters);
        float lfWorldScale = (mfTabletHeightMeters * lfSizeScale * lfScale) / CanvasH;
        mOCanvasGo.transform.localScale = Vector3.one * lfWorldScale;
    }

    private void fUpdateHeader()
    {
        bool lbRunesHover = mbHasHover && mORunesTabRect.Contains(mOHoverLocalPos);
        bool lbSpellsHover = mbHasHover && mOSpellsTabRect.Contains(mOHoverLocalPos);
        bool lbCloseHover = mbHasHover && mOCloseBtnRect.Contains(mOHoverLocalPos);

        mORunesTabImg.color = meTab == TabEnum.Runes ? ColTabActive : (lbRunesHover ? ColTabHover : ColTabIdle);
        mOSpellsTabImg.color = meTab == TabEnum.Spells ? ColTabActive : (lbSpellsHover ? ColTabHover : ColTabIdle);
        mOCloseBtnImg.color = lbCloseHover ? new Color(0.55f, 0.22f, 0.20f, 0.98f) : ColTabIdle;

        IUWModernMagic lOMagic = fMagic();
        IUWModernCharacter lOChar = UWModernUi.Session != null ? UWModernUi.Session.Character : null;

        int liCircle = lOMagic != null ? lOMagic.Circle : 0;
        int liMana = lOChar != null ? lOChar.Mana : 0;
        int liMaxMana = lOChar != null ? lOChar.MaxMana : 0;
        mOStatusText.text = "Circle " + liCircle + "  ·  MP " + liMana + "/" + liMaxMana;
    }

    private void fUpdateRunesTab()
    {
        IUWModernMagic lOMagic = fMagic();
        UWRuneTabletGeometry lOGeom = UWRuneTabletGeometry.Of(UWModernUi.Data.Textures);

        if (mOTabletImage != null)
        {
            mOTabletImage.texture = mOTabletTexture;
            mOTabletImage.enabled = mOTabletTexture != null;
        }

        // Fit authentic PANELS.GR 1 tablet inside the runes tab region while preserving DOS pixel aspect.
        const float lfRegionTop = CanvasH - 76f;
        const float lfRegionBottom = 178f;
        float lfAvailH = lfRegionTop - lfRegionBottom;
        float lfAvailW = CanvasW - 44f;

        float lfScaleH = lfAvailH / Mathf.Max(1f, lOGeom.PageHeight);
        float lfScaleW = lfAvailW / Mathf.Max(1f, lOGeom.PageWidth * UWModernHudArt.PixelAspectX);
        float lfPixScale = Mathf.Min(lfScaleH, lfScaleW);

        float lfW = lOGeom.PageWidth * lfPixScale * UWModernHudArt.PixelAspectX;
        float lfH = lOGeom.PageHeight * lfPixScale;
        float lfX = (CanvasW - lfW) * 0.5f;
        float lfY = lfRegionBottom + ((lfAvailH - lfH) * 0.5f);

        mOTabletRect = new Rect(lfX, lfY, lfW, lfH);
        fSetRect(mOTabletImage.rectTransform, mOTabletRect);

        int liRuneCount = lOMagic != null ? Mathf.Min(lOMagic.RuneCount, mORuneImages.Length) : 0;

        for (int i = 0; i < mORuneImages.Length; i++)
        {
            bool lbOwned = i < liRuneCount && lOMagic.HasRune(i);
            Texture2D lOTex = lbOwned ? fGetRuneTexture(i) : null;
            mORuneImages[i].enabled = lbOwned && lOTex != null;

            if (!mORuneImages[i].enabled)
                continue;

            mORuneImages[i].texture = lOTex;
            float lfRx = mOTabletRect.xMin + (lOGeom.SlotLeft(i) * lfPixScale * UWModernHudArt.PixelAspectX);
            float lfRTop = mOTabletRect.yMax - (lOGeom.SlotTop(i) * lfPixScale);
            float lfRw = lOTex.width * lfPixScale * UWModernHudArt.PixelAspectX;
            float lfRh = lOTex.height * lfPixScale;

            fSetRect(mORuneImages[i].rectTransform, new Rect(lfRx, lfRTop - lfRh, lfRw, lfRh));
        }

        // Hover highlight & hovered rune name
        if (mbHasHover && fTryGetRuneAt(mOHoverLocalPos, out int liHoverRune))
        {
            Texture2D lOTex = fGetRuneTexture(liHoverRune);
            float lfRx = mOTabletRect.xMin + (lOGeom.SlotLeft(liHoverRune) * lfPixScale * UWModernHudArt.PixelAspectX);
            float lfRTop = mOTabletRect.yMax - (lOGeom.SlotTop(liHoverRune) * lfPixScale);
            float lfRw = (lOTex != null ? lOTex.width : 16f) * lfPixScale * UWModernHudArt.PixelAspectX;
            float lfRh = (lOTex != null ? lOTex.height : 14f) * lfPixScale;

            mORuneHoverBox.enabled = true;
            fSetRect(mORuneHoverBox.rectTransform, new Rect(lfRx - 3f, lfRTop - lfRh - 3f, lfRw + 6f, lfRh + 6f));

            string lsRuneName = liHoverRune >= 0 && liHoverRune < UWRunicMagic.RuneNames.Length
                ? UWRunicMagic.RuneNames[liHoverRune]
                : ("Rune " + liHoverRune);
            mORuneHoverLabel.text = lsRuneName + "   ·   [Trigger] Add   ·   [B] Inspect";
            mORuneHoverLabel.color = ColTextGold;
        }
        else if (mbHasHover && fIsOverClearStrip(mOHoverLocalPos))
        {
            float lfStripTop = mOTabletRect.yMax - (lOGeom.ClearTop * lfPixScale);
            float lfStripBot = mOTabletRect.yMax - ((lOGeom.ClearBottom + 1) * lfPixScale);
            mORuneHoverBox.enabled = true;
            fSetRect(mORuneHoverBox.rectTransform, new Rect(mOTabletRect.xMin + 8f, lfStripBot, mOTabletRect.width - 16f, Mathf.Max(12f, lfStripTop - lfStripBot)));
            mORuneHoverLabel.text = "[Trigger] Clear Rune Shelf";
            mORuneHoverLabel.color = ColTextAmber;
        }
        else
        {
            mORuneHoverBox.enabled = false;
            mORuneHoverLabel.text = "Aim at rune stones  ·  [Trigger] Add  ·  [Right Grip] Close";
            mORuneHoverLabel.color = ColTextDim;
        }
    }

    private void fUpdateSpellsTab()
    {
        IUWModernMagic lOMagic = fMagic();
        fEnsureSpellEntries(lOMagic);

        int liMaxFirst = Mathf.Max(0, mOSpellEntries.Count - VisibleSpellRows);
        int liFirst = Mathf.Clamp(Mathf.RoundToInt(mfScrollIndex), 0, liMaxFirst);
        int liLoadedSeq = lOMagic != null && lOMagic.IsReady ? UWRuneShelfModel.SequenceOf(lOMagic.Shelf) : UWRunicMagic.EmptySequence;
        int liCircle = lOMagic != null ? lOMagic.Circle : 0;

        for (int i = 0; i < VisibleSpellRows; i++)
        {
            SpellRowUi lORow = mOSpellRows[i];
            int liIdx = liFirst + i;

            if (liIdx >= mOSpellEntries.Count)
            {
                lORow.Root.SetActive(false);
                continue;
            }

            lORow.Root.SetActive(true);
            SpellListEntry lOEntry = mOSpellEntries[liIdx];
            bool lbHover = mbHasHover && lORow.Bounds.Contains(mOHoverLocalPos);

            if (lOEntry.IsHeader)
            {
                lORow.Background.color = new Color(0.18f, 0.14f, 0.09f, 0.90f);
                lORow.Icon.enabled = false;
                lORow.NameText.text = "CIRCLE " + lOEntry.Circle + "   (" + lOEntry.ManaCost + " MP)";
                lORow.NameText.color = lOEntry.Circle <= liCircle ? ColTextGold : ColTextDim;
                lORow.NameText.fontStyle = FontStyle.Bold;
                lORow.RuneText.text = string.Empty;
                lORow.MetaText.text = lOEntry.Circle > liCircle ? "Locked" : string.Empty;
                lORow.MetaText.color = ColTextDim;
                continue;
            }

            UWSpellCasting.CastCheckEnum leCheck = lOMagic != null ? lOMagic.CastCheck(lOEntry.Sequence) : UWSpellCasting.CastCheckEnum.RuneMissing;
            bool lbHasRunes = lOMagic != null && lOMagic.HasRunes(lOEntry.Sequence);
            bool lbSelected = lOEntry.Sequence == liLoadedSeq;

            if (lbHover)
                lORow.Background.color = ColRowHover;
            else if (lbSelected)
                lORow.Background.color = ColRowSelected;
            else
                lORow.Background.color = ColRowIdle;

            Texture2D lOIcon = fGetSpellIconTexture(lOEntry.Sequence);
            lORow.Icon.enabled = lOIcon != null;

            if (lOIcon != null)
            {
                lORow.Icon.texture = lOIcon;
                lORow.Icon.color = lbHasRunes ? Color.white : new Color(0.45f, 0.45f, 0.45f, 0.85f);
            }

            lORow.NameText.text = UWRunicMagic.GetName(lOEntry.Spell, UWModernUi.Data.Strings);
            lORow.NameText.fontStyle = lbSelected ? FontStyle.Bold : FontStyle.Normal;
            lORow.RuneText.text = UWRunicMagic.DescribeRunes(lOEntry.Sequence);

            if (leCheck == UWSpellCasting.CastCheckEnum.Ok)
            {
                lORow.NameText.color = ColTextBright;
                lORow.RuneText.color = ColTextGold;
                lORow.MetaText.text = lbSelected ? "[Cast]" : "Ready";
                lORow.MetaText.color = lbSelected ? new Color(0.55f, 0.86f, 1f, 1f) : new Color(0.55f, 0.94f, 0.62f, 1f);
            }
            else if (leCheck == UWSpellCasting.CastCheckEnum.NotEnoughMana)
            {
                lORow.NameText.color = ColTextAmber;
                lORow.RuneText.color = ColTextAmber;
                lORow.MetaText.text = "Low MP";
                lORow.MetaText.color = ColTextAmber;
            }
            else
            {
                lORow.NameText.color = ColTextDim;
                lORow.RuneText.color = ColTextDim;
                lORow.MetaText.text = lbHasRunes ? "Circle " + lOEntry.Circle : "Missing";
                lORow.MetaText.color = ColTextDim;
            }
        }

        bool lbUpHover = mbHasHover && mOScrollUpRect.Contains(mOHoverLocalPos);
        bool lbDownHover = mbHasHover && mOScrollDownRect.Contains(mOHoverLocalPos);
        mOScrollUpImg.color = liFirst > 0 ? (lbUpHover ? ColTabHover : ColTabActive) : ColBtnDisabled;
        mOScrollDownImg.color = liFirst < liMaxFirst ? (lbDownHover ? ColTabHover : ColTabActive) : ColBtnDisabled;
        mOScrollIndicator.text = "Right Stick Y to scroll  ·  Click once to load, twice to cast";
    }

    private void fUpdateBottomCastBar()
    {
        IUWModernMagic lOMagic = fMagic();
        IReadOnlyList<int> lOShelf = (lOMagic != null && lOMagic.IsReady) ? lOMagic.Shelf : null;
        int liCount = lOShelf != null ? lOShelf.Count : 0;

        for (int i = 0; i < mOHollowRuneImages.Length; i++)
        {
            int liRune = i < liCount ? lOShelf[i] : -1;
            Texture2D lOTex = liRune >= 0 ? fGetRuneTexture(liRune) : null;
            mOHollowRuneImages[i].enabled = lOTex != null;

            if (lOTex != null)
                mOHollowRuneImages[i].texture = lOTex;
        }

        int liSeq = UWRuneShelfModel.SequenceOf(lOShelf);
        bool lbIsSpell = UWRunicMagic.TryGetSpell(liSeq, out UWRunicMagic.Spell lOSpell);
        bool lbKnown = !lbIsSpell || fKnowsSpell(lOMagic, lOSpell);
        bool lbHasAny = liCount > 0;
        UWSpellCasting.CastCheckEnum leCheck = (lbIsSpell && lOMagic != null)
            ? lOMagic.CastCheck(liSeq)
            : UWSpellCasting.CastCheckEnum.RuneMissing;

        if (lbIsSpell && !lbKnown)
        {
            mOSpellNameText.text = "Unknown Formula";
            mOSpellNameText.color = ColTextGold;
            mOSpellMetaText.text = "Try casting to discover";
            mOSpellMetaText.color = ColTextDim;
        }
        else if (lbIsSpell)
        {
            mOSpellNameText.text = UWRunicMagic.GetName(lOSpell, UWModernUi.Data.Strings);
            mOSpellNameText.color = leCheck == UWSpellCasting.CastCheckEnum.Ok ? ColTextBright : ColTextAmber;
            string lsExtra = leCheck == UWSpellCasting.CastCheckEnum.NotEnoughMana ? "  (Low MP)"
                : leCheck == UWSpellCasting.CastCheckEnum.NotExperienced ? "  (Above Circle)"
                : string.Empty;
            mOSpellMetaText.text = "Circle " + lOSpell.Level + "  ·  " + lOSpell.ManaCost + " MP" + lsExtra;
            mOSpellMetaText.color = leCheck == UWSpellCasting.CastCheckEnum.Ok ? ColTextGold : ColTextAmber;
        }
        else if (lbHasAny)
        {
            mOSpellNameText.text = UWRunicMagic.DescribeRunes(liSeq);
            mOSpellNameText.color = ColTextDim;
            mOSpellMetaText.text = "Not a known spell";
            mOSpellMetaText.color = ColTextDim;
        }
        else
        {
            mOSpellNameText.text = "No Runes Loaded";
            mOSpellNameText.color = ColTextDim;
            mOSpellMetaText.text = "Select runes or pick a spell";
            mOSpellMetaText.color = ColTextDim;
        }

        bool lbCanPin = lbIsSpell && lbKnown;
        int liPinnedSlot = (lbCanPin && UWModernActionBar.Instance != null)
            ? UWModernActionBar.Instance.FindSlotForSpell(liSeq, UWVrQuickWheel.WheelSlotCount)
            : -1;
        bool lbCastHover = mbHasHover && (mOCastBtnRect.Contains(mOHoverLocalPos) || mOHollowRect.Contains(mOHoverLocalPos));
        bool lbPinHover = mbHasHover && mOPinBtnRect.Contains(mOHoverLocalPos);
        bool lbClearHover = mbHasHover && mOClearBtnRect.Contains(mOHoverLocalPos);

        mOHollowBg.color = lbHasAny && lbCastHover ? new Color(0.28f, 0.22f, 0.12f, 0.96f) : new Color(0.14f, 0.09f, 0.05f, 0.92f);
        mOCastBtnImg.color = lbHasAny ? (lbCastHover ? ColBtnCastHover : ColBtnCastReady) : ColBtnDisabled;
        mOCastBtnText.color = lbHasAny ? Color.white : ColTextDim;
        mOPinBtnImg.color = lbCanPin ? (lbPinHover ? ColTabHover : ColTabActive) : ColBtnDisabled;
        mOPinBtnText.text = liPinnedSlot >= 0 ? ("PIN #" + (liPinnedSlot + 1)) : "PIN";
        mOPinBtnText.color = lbCanPin ? ColTextGold : ColTextDim;
        mOClearBtnImg.color = lbHasAny ? (lbClearHover ? ColTabHover : ColTabIdle) : ColBtnDisabled;
    }

    // ------------------------------------------------- Hit-Testing Helpers

    private bool fTryGetRuneAt(Vector2 pOCanvasPos, out int piRune)
    {
        piRune = -1;
        IUWModernMagic lOMagic = fMagic();

        if (lOMagic == null || !lOMagic.IsReady || UWModernUi.Data == null || !mOTabletRect.Contains(pOCanvasPos))
            return false;

        UWRuneTabletGeometry lOGeom = UWRuneTabletGeometry.Of(UWModernUi.Data.Textures);
        float lfPageX = ((pOCanvasPos.x - mOTabletRect.xMin) / Mathf.Max(1f, mOTabletRect.width)) * lOGeom.PageWidth;
        float lfPageRow = ((mOTabletRect.yMax - pOCanvasPos.y) / Mathf.Max(1f, mOTabletRect.height)) * lOGeom.PageHeight;

        if (lOGeom.IsClearStrip(lfPageRow))
            return false;

        piRune = lOGeom.RuneCellAt(lfPageX, lfPageRow, lOMagic.HasRune);
        return piRune >= 0;
    }

    private bool fIsOverClearStrip(Vector2 pOCanvasPos)
    {
        if (UWModernUi.Data == null || !mOTabletRect.Contains(pOCanvasPos))
            return false;

        UWRuneTabletGeometry lOGeom = UWRuneTabletGeometry.Of(UWModernUi.Data.Textures);
        float lfPageRow = ((mOTabletRect.yMax - pOCanvasPos.y) / Mathf.Max(1f, mOTabletRect.height)) * lOGeom.PageHeight;
        return lOGeom.IsClearStrip(lfPageRow);
    }

    // ------------------------------------------------- Art & Spell Data Helpers

    private static IUWModernMagic fMagic()
    {
        return UWModernUi.Session != null ? UWModernUi.Session.Magic : null;
    }

    private static bool fKnowsSpell(IUWModernMagic pOMagic, UWRunicMagic.Spell pOSpell)
    {
        int liAt = System.Array.IndexOf(UWKnowledgeSources.HiddenSpells, pOSpell.Index);

        if (liAt < 0)
            return true;

        int liMask = pOMagic != null ? pOMagic.ShownHiddenSpells : 0;
        return (liMask & (1 << liAt)) != 0;
    }

    private void fEnsureSpellEntries(IUWModernMagic pOMagic)
    {
        int liMask = pOMagic != null ? pOMagic.ShownHiddenSpells : 0;
        bool lbUw2 = UWGameRun.IsSecondGame;

        if (mOSpellEntries.Count > 0 && miEntriesHiddenMask == liMask && mbEntriesUw2 == lbUw2)
            return;

        mOSpellEntries.Clear();
        miEntriesHiddenMask = liMask;
        mbEntriesUw2 = lbUw2;

        int liCircle = 0;

        foreach (UWRunicMagic.Spell lOSpell in UWRunicMagic.AllSpells)
        {
            if (lOSpell.RuneSequence == UWRunicMagic.EmptySequence || !fKnowsSpell(pOMagic, lOSpell))
                continue;

            if (lOSpell.Level != liCircle)
            {
                liCircle = lOSpell.Level;
                mOSpellEntries.Add(new SpellListEntry
                {
                    IsHeader = true,
                    Circle = liCircle,
                    ManaCost = lOSpell.ManaCost,
                    Sequence = -1
                });
            }

            mOSpellEntries.Add(new SpellListEntry
            {
                IsHeader = false,
                Circle = liCircle,
                ManaCost = lOSpell.ManaCost,
                Sequence = lOSpell.RuneSequence,
                Spell = lOSpell
            });
        }

        mfScrollIndex = Mathf.Clamp(mfScrollIndex, 0f, Mathf.Max(0f, mOSpellEntries.Count - VisibleSpellRows));
    }

    private void fEnsureArt()
    {
        if (UWModernUi.Data == null || UWModernUi.Data.Textures == null)
            return;

        UWArtStamp lOStamp = UWVersionedTexture.Colours(UWGameRun.IsSecondGame ? 1 : 0);

        if (mbHasTabletStamp && mOTabletStamp.Equals(lOStamp) && mOTabletTexture != null)
            return;

        UWTextures lOTextures = UWModernUi.Data.Textures;
        UWRuneTabletGeometry lOGeom = UWRuneTabletGeometry.Of(lOTextures);

        mOTabletTexture = UWGrTextures.Get(lOTextures, UWTexture.TextureTypes.PANELS, 1, FilterMode.Point,
            lOGeom.TabletOpaque ? UWGrTextures.ModeEnum.Opaque : UWGrTextures.ModeEnum.Colours);
        mOTabletStamp = lOStamp;
        mbHasTabletStamp = true;
    }

    private Texture2D fGetRuneTexture(int piRune)
    {
        IUWModernMagic lOMagic = fMagic();

        if (lOMagic == null || UWModernUi.Data == null || UWModernUi.Data.Textures == null || piRune < 0 || piRune >= lOMagic.RuneCount)
            return null;

        UWArtStamp lOStamp = UWVersionedTexture.Colours(UWGameRun.IsSecondGame ? 1 : 0);

        if (mORuneTexCache.TryGet(piRune, lOStamp, out Texture2D lOTex))
            return lOTex;

        UWTexture lOSource = UWModernUi.Data.Textures.GetTextureByType(UWTexture.TextureTypes.OBJECTS, lOMagic.RuneObject(piRune));

        if (lOSource == null)
            return null;

        lOTex = UWTextureFactory.FromTexture(lOSource, FilterMode.Point, "UWVrRune_" + piRune, TextureWrapMode.Clamp);
        return mORuneTexCache.Set(piRune, lOStamp, lOTex);
    }

    private Texture2D fGetSpellIconTexture(int piSequence)
    {
        IUWModernMagic lOMagic = fMagic();

        if (lOMagic == null || UWModernUi.Data == null || piSequence < 0)
            return null;

        UWArtStamp lOStamp = UWVersionedTexture.Colours(UWGameRun.IsSecondGame ? 1 : 0);

        if (mOSpellIconCache.TryGet(piSequence, lOStamp, out Texture2D lOTex))
            return lOTex;

        UWTexture lOSource = lOMagic.SpellPicture(piSequence);

        if (lOSource == null)
            return null;

        lOTex = UWTextureFactory.FromTexture(lOSource, FilterMode.Point, "UWVrSpellIcon_" + piSequence, TextureWrapMode.Clamp);
        return mOSpellIconCache.Set(piSequence, lOStamp, lOTex);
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

    // ------------------------------------------------- UI Construction

    private void fBuildCanvas()
    {
        mOFont = UWInterfaceFont.ModernOrInterface;

        if (mOFont == null)
            mOFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        mOCanvasGo = new GameObject("UW VR Rune Tablet");
        mOCanvasGo.layer = 0;

        mOOverlayMaterial = new Material(Graphic.defaultGraphicMaterial);
        mOOverlayMaterial.name = "UWVrRuneTabletMat";
        // Standard LEqual depth test + Transparent queue so controller hands stay naturally in front of the
        // tablet and the VR laser pointer (sortingOrder 100, Overlay queue 4010) always draws cleanly on top.
        mOOverlayMaterial.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
        mOOverlayMaterial.renderQueue = 3050;

        Canvas lOCanvas = mOCanvasGo.AddComponent<Canvas>();
        lOCanvas.renderMode = RenderMode.WorldSpace;
        lOCanvas.sortingOrder = 10;

        mOCanvasRect = (RectTransform)mOCanvasGo.transform;
        mOCanvasRect.sizeDelta = new Vector2(CanvasW, CanvasH);

        // Outer border & background
        Image lOBorder = fCreateImage(mOCanvasGo.transform, "Border", new Rect(0f, 0f, CanvasW, CanvasH), ColBorder);
        fCreateImage(lOBorder.transform, "Background", new Rect(4f, 4f, CanvasW - 8f, CanvasH - 8f), ColBg);

        // Header bar
        fCreateImage(mOCanvasGo.transform, "HeaderBg", new Rect(4f, CanvasH - 64f, CanvasW - 8f, 60f), ColHeaderBg);

        mORunesTabRect = new Rect(12f, CanvasH - 56f, 118f, 44f);
        mOSpellsTabRect = new Rect(136f, CanvasH - 56f, 118f, 44f);
        mOCloseBtnRect = new Rect(CanvasW - 56f, CanvasH - 56f, 44f, 44f);

        mORunesTabImg = fCreateButton(mOCanvasGo.transform, "RunesTab", mORunesTabRect, ColTabActive, "RUNES", 20, ColTextGold);
        mOSpellsTabImg = fCreateButton(mOCanvasGo.transform, "SpellsTab", mOSpellsTabRect, ColTabIdle, "SPELLS", 20, ColTextBright);
        mOCloseBtnImg = fCreateButton(mOCanvasGo.transform, "CloseBtn", mOCloseBtnRect, ColTabIdle, "X", 22, ColTextBright);

        mOStatusText = fCreateText(mOCanvasGo.transform, "StatusText", new Rect(260f, CanvasH - 56f, CanvasW - 322f, 44f),
            18, TextAnchor.MiddleRight, ColTextGold, FontStyle.Normal);

        // --- Runes Tab ---
        mORunesTabRoot = new GameObject("RunesTabRoot");
        mORunesTabRoot.layer = 0;
        mORunesTabRoot.transform.SetParent(mOCanvasGo.transform, false);
        RectTransform lORunesRootRect = mORunesTabRoot.AddComponent<RectTransform>();
        fSetRect(lORunesRootRect, new Rect(0f, 0f, CanvasW, CanvasH));

        mOTabletImage = fCreateRawImage(mORunesTabRoot.transform, "StoneTablet", new Rect(90f, 180f, 340f, 420f));

        mORuneImages = new RawImage[UWPlayerData.RuneCount];

        for (int i = 0; i < mORuneImages.Length; i++)
        {
            mORuneImages[i] = fCreateRawImage(mORunesTabRoot.transform, "Rune_" + i, Rect.zero);
            mORuneImages[i].enabled = false;
        }

        mORuneHoverBox = fCreateImage(mORunesTabRoot.transform, "HoverBox", Rect.zero, ColHoverGlow);
        mORuneHoverBox.enabled = false;

        mORuneHoverLabel = fCreateText(mORunesTabRoot.transform, "HoverLabel", new Rect(16f, 146f, CanvasW - 32f, 28f),
            17, TextAnchor.MiddleCenter, ColTextDim, FontStyle.Normal);

        // --- Spells Tab ---
        mOSpellsTabRoot = new GameObject("SpellsTabRoot");
        mOSpellsTabRoot.layer = 0;
        mOSpellsTabRoot.transform.SetParent(mOCanvasGo.transform, false);
        RectTransform lOSpellsRootRect = mOSpellsTabRoot.AddComponent<RectTransform>();
        fSetRect(lOSpellsRootRect, new Rect(0f, 0f, CanvasW, CanvasH));

        float lfListTop = CanvasH - 76f;
        float lfRowH = 54f;
        float lfRowGap = 5f;
        float lfRowW = CanvasW - 76f;

        for (int i = 0; i < VisibleSpellRows; i++)
        {
            float lfY = lfListTop - ((i + 1) * lfRowH) - (i * lfRowGap);
            Rect lORect = new Rect(14f, lfY, lfRowW, lfRowH);

            GameObject lORowGo = new GameObject("SpellRow_" + i);
            lORowGo.layer = 0;
            lORowGo.transform.SetParent(mOSpellsTabRoot.transform, false);
            RectTransform lORowRt = lORowGo.AddComponent<RectTransform>();
            fSetRect(lORowRt, lORect);

            Image lOBg = fCreateImage(lORowGo.transform, "Bg", new Rect(0f, 0f, lfRowW, lfRowH), ColRowIdle);
            RawImage lOIcon = fCreateRawImage(lORowGo.transform, "Icon", new Rect(8f, 9f, 32f, 36f));
            Text lOName = fCreateText(lORowGo.transform, "Name", new Rect(48f, 22f, lfRowW - 146f, 28f), 20, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Normal);
            Text lORunes = fCreateText(lORowGo.transform, "Runes", new Rect(48f, 3f, lfRowW - 146f, 22f), 15, TextAnchor.MiddleLeft, ColTextGold, FontStyle.Normal);
            Text lOMeta = fCreateText(lORowGo.transform, "Meta", new Rect(lfRowW - 96f, 6f, 88f, lfRowH - 12f), 16, TextAnchor.MiddleRight, ColTextDim, FontStyle.Bold);

            mOSpellRows[i] = new SpellRowUi
            {
                Root = lORowGo,
                Bounds = lORect,
                Background = lOBg,
                Icon = lOIcon,
                NameText = lOName,
                RuneText = lORunes,
                MetaText = lOMeta
            };
        }

        mOScrollUpRect = new Rect(CanvasW - 56f, lfListTop - 96f, 44f, 96f);
        mOScrollDownRect = new Rect(CanvasW - 56f, lfListTop - (VisibleSpellRows * (lfRowH + lfRowGap)) + lfRowGap, 44f, 96f);
        mOScrollUpImg = fCreateButton(mOSpellsTabRoot.transform, "ScrollUp", mOScrollUpRect, ColTabActive, "▲", 22, ColTextBright);
        mOScrollDownImg = fCreateButton(mOSpellsTabRoot.transform, "ScrollDown", mOScrollDownRect, ColTabActive, "▼", 22, ColTextBright);

        mOScrollIndicator = fCreateText(mOSpellsTabRoot.transform, "ScrollHint", new Rect(14f, 146f, CanvasW - 28f, 26f),
            15, TextAnchor.MiddleCenter, ColTextDim, FontStyle.Normal);

        mOSpellsTabRoot.SetActive(false);

        // --- Persistent Bottom Casting Bar ---
        fCreateImage(mOCanvasGo.transform, "CastBarSep", new Rect(10f, 138f, CanvasW - 20f, 2f), ColBorder);
        fCreateImage(mOCanvasGo.transform, "CastBarBg", new Rect(4f, 4f, CanvasW - 8f, 134f), ColHeaderBg);

        mOHollowRect = new Rect(16f, 20f, 162f, 98f);
        fCreateImage(mOCanvasGo.transform, "HollowBorder", new Rect(mOHollowRect.x - 2f, mOHollowRect.y - 2f, mOHollowRect.width + 4f, mOHollowRect.height + 4f), ColBorder);
        mOHollowBg = fCreateImage(mOCanvasGo.transform, "HollowBg", mOHollowRect, new Color(0.14f, 0.09f, 0.05f, 0.92f));

        mOHollowRuneImages = new RawImage[UWRuneShelfModel.Capacity];

        for (int i = 0; i < UWRuneShelfModel.Capacity; i++)
        {
            float lfRx = mOHollowRect.x + 12f + (i * 48f);
            float lfRy = mOHollowRect.y + 24f;
            mOHollowRuneImages[i] = fCreateRawImage(mOCanvasGo.transform, "HollowRune_" + i, new Rect(lfRx, lfRy, 42f, 50f));
            mOHollowRuneImages[i].enabled = false;
        }

        mOSpellNameText = fCreateText(mOCanvasGo.transform, "SpellName", new Rect(190f, 84f, CanvasW - 204f, 36f),
            22, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Bold);
        mOSpellMetaText = fCreateText(mOCanvasGo.transform, "SpellMeta", new Rect(190f, 58f, CanvasW - 204f, 26f),
            16, TextAnchor.MiddleLeft, ColTextGold, FontStyle.Normal);

        mOCastBtnRect = new Rect(190f, 14f, 134f, 40f);
        mOPinBtnRect = new Rect(330f, 14f, 92f, 40f);
        mOClearBtnRect = new Rect(428f, 14f, 78f, 40f);

        mOCastBtnImg = fCreateButton(mOCanvasGo.transform, "CastBtn", mOCastBtnRect, ColBtnCastReady, "CAST", 19, Color.white);
        mOCastBtnText = mOCastBtnImg.GetComponentInChildren<Text>();
        mOPinBtnImg = fCreateButton(mOCanvasGo.transform, "PinBtn", mOPinBtnRect, ColBtnDisabled, "PIN", 16, ColTextGold);
        mOPinBtnText = mOPinBtnImg.GetComponentInChildren<Text>();
        mOClearBtnImg = fCreateButton(mOCanvasGo.transform, "ClearBtn", mOClearBtnRect, ColTabIdle, "CLR", 17, ColTextBright);

        mOCanvasGo.SetActive(false);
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
