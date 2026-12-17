using System.Collections.Generic;
using UnityEngine;
using UWDataImport.Presentation;
using UWDataImport.UWData;

/// <summary>
/// In-progress VR UI inner-wrist vitals tattoos: renders Underworld's live bubbling Health flask
/// on the left inner wrist and Mana flask on the right inner wrist, conforming directly to the
/// procedural VR forearm geometry like skin tattoos.
///
/// Uses transparent-keyed flask sprites (UW1 and UW2 via UWModernUi.Session, including the green
/// poisoned flask and colorblind hatching) and standard depth testing (ZTest LEqual) so the back
/// of the hand naturally occludes the tattoo until you turn your inner wrist toward your eyes.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 27)]
public sealed class UWVrWristVitals : MonoBehaviour
{
    [Header("Wrist Tattoo Layout (hand-local meters)")]
    [Tooltip("Position along the forearm from the wrist crease toward the elbow (negative Z = toward elbow).")]
    [SerializeField]
    private float mfWristCenterZMeters = -0.052f;

    [Tooltip("Visual height of each flask tattoo across the inner wrist (meters). Width along the forearm preserves authentic DOS pixel aspect.")]
    [SerializeField]
    private float mfTattooHeightMeters = 0.044f;

    [Tooltip("Angle (degrees) rotating each tattoo around the forearm axis from the pure underside (0) up toward the thumb edge (90) for clear visibility in thumbs-up grip.")]
    [SerializeField]
    private float mfThumbAngleOffsetDegrees = 52f;

    [Tooltip("Tiny outward lift off the wrist skin surface (meters) to prevent z-fighting.")]
    [SerializeField]
    private float mfSurfaceOffsetMeters = 0.0014f;

    [Tooltip("Tint / opacity applied to the wrist flask tattoos.")]
    [SerializeField]
    private Color mOTattooTint = new Color(1f, 1f, 1f, 0.94f);

    private sealed class WristSlot
    {
        public GameObject Object;
        public MeshFilter Filter;
        public MeshRenderer Renderer;
        public Material Material;
        public Mesh Mesh;
        public int HandRevision = -1;
        public float BuiltCenterZ;
        public float BuiltLengthZ;
        public float BuiltArcWidth;
        public float BuiltOffset;
        public float BuiltThumbAngle;
        public int BuiltQuarterTurns;
    }

    private UWVrRig mORig;
    private readonly WristSlot mOLeftHealth = new WristSlot();
    private readonly WristSlot mORightMana = new WristSlot();

    private UWArtStamp mOMaskStamp;
    private bool mbHasMaskStamp;
    private bool[] mbFlaskMask;
    private readonly Dictionary<Texture2D, Texture2D> mOKeyedCache = new Dictionary<Texture2D, Texture2D>();

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
    }

    private void OnDisable()
    {
        fSetSlotActive(mOLeftHealth, false);
        fSetSlotActive(mORightMana, false);
    }

    private void OnDestroy()
    {
        fReleaseSlot(mOLeftHealth);
        fReleaseSlot(mORightMana);
        fClearKeyedCache();
    }

    private void LateUpdate()
    {
        if (mORig == null)
            mORig = GetComponent<UWVrRig>();

        bool lbActive = UWVrMode.IsInProgressUiActive
            && UWGameRun.IsWorldRunning
            && UWModernUi.Session != null
            && UWModernUi.Session.Art != null;

        if (!lbActive)
        {
            fSetSlotActive(mOLeftHealth, false);
            fSetSlotActive(mORightMana, false);
            return;
        }

        fEnsureFlaskMask();

        IUWModernArt lOArt = UWModernUi.Session.Art;
        Texture2D lOHealthTex = fKeyed(lOArt.HealthFlask);
        Texture2D lOManaTex = fKeyed(lOArt.ManaFlask);

        // Left wrist: 90 deg counter-clockwise (-1) so flask stands upright toward left thumb.
        // Right wrist: 90 deg clockwise (+1) so flask stands upright toward right thumb.
        fUpdateSlot(mOLeftHealth, mORig != null ? mORig.LeftHandVisual : null, lOHealthTex, "UW VR Wrist Health Flask", -1);
        fUpdateSlot(mORightMana, mORig != null ? mORig.RightHandVisual : null, lOManaTex, "UW VR Wrist Mana Flask", 1);
    }

    private void fUpdateSlot(WristSlot pOSlot, UWVrHandVisual pOHand, Texture2D pOTexture, string psObjectName, int piQuarterTurnsClockwise)
    {
        if (pOHand == null || pOHand.HandRoot == null || pOTexture == null)
        {
            fSetSlotActive(pOSlot, false);
            return;
        }

        // Rotated 90 deg: sprite height spans across the wrist (arc width), sprite width spans along the forearm (Z length).
        float lfAspect = (pOTexture.width * UWModernHudArt.PixelAspectX) / Mathf.Max(1f, pOTexture.height);
        float lfArcWidthMeters = Mathf.Clamp(mfTattooHeightMeters, 0.020f, 0.075f);
        float lfLengthZMeters = Mathf.Clamp(lfArcWidthMeters * lfAspect, 0.015f, 0.065f);

        bool lbNeedsObject = pOSlot.Object == null || pOSlot.Object.transform.parent != pOHand.HandRoot;
        bool lbNeedsMesh = lbNeedsObject
            || pOSlot.Mesh == null
            || pOSlot.HandRevision != pOHand.BuildRevision
            || pOSlot.BuiltQuarterTurns != piQuarterTurnsClockwise
            || !Mathf.Approximately(pOSlot.BuiltCenterZ, mfWristCenterZMeters)
            || !Mathf.Approximately(pOSlot.BuiltLengthZ, lfLengthZMeters)
            || !Mathf.Approximately(pOSlot.BuiltArcWidth, lfArcWidthMeters)
            || !Mathf.Approximately(pOSlot.BuiltOffset, mfSurfaceOffsetMeters)
            || !Mathf.Approximately(pOSlot.BuiltThumbAngle, mfThumbAngleOffsetDegrees);

        if (lbNeedsObject)
            fCreateSlotObject(pOSlot, pOHand.HandRoot, psObjectName);

        if (lbNeedsMesh)
            fRebuildSlotMesh(pOSlot, pOHand, lfLengthZMeters, lfArcWidthMeters, piQuarterTurnsClockwise);

        if (pOSlot.Mesh == null)
        {
            fSetSlotActive(pOSlot, false);
            return;
        }

        if (pOSlot.Material != null)
        {
            if (pOSlot.Material.mainTexture != pOTexture)
                pOSlot.Material.mainTexture = pOTexture;

            pOSlot.Material.color = mOTattooTint;
        }

        fSetSlotActive(pOSlot, true);
    }

    private void fCreateSlotObject(WristSlot pOSlot, Transform pOHandRoot, string psName)
    {
        if (pOSlot.Object != null)
            Destroy(pOSlot.Object);

        GameObject lOGo = new GameObject(psName);
        lOGo.layer = 0;
        lOGo.transform.SetParent(pOHandRoot, false);
        lOGo.transform.localPosition = Vector3.zero;
        lOGo.transform.localRotation = Quaternion.identity;
        lOGo.transform.localScale = Vector3.one;

        pOSlot.Object = lOGo;
        pOSlot.Filter = lOGo.AddComponent<MeshFilter>();
        pOSlot.Renderer = lOGo.AddComponent<MeshRenderer>();
        pOSlot.Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        pOSlot.Renderer.receiveShadows = false;

        if (pOSlot.Material == null)
        {
            Shader lOShader = (mORig != null && mORig.VrUiQuadShader != null)
                ? mORig.VrUiQuadShader
                : Shader.Find("UW/VrUiQuad");

            if (lOShader == null)
                lOShader = Shader.Find("Unlit/Transparent");

            pOSlot.Material = new Material(lOShader);
            pOSlot.Material.name = psName + " Mat";
            pOSlot.Material.color = mOTattooTint;
            // Standard LEqual depth test so the back of the hand/arm naturally occludes the inner-wrist tattoo.
            pOSlot.Material.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
            pOSlot.Material.renderQueue = 3000;
        }

        pOSlot.Renderer.sharedMaterial = pOSlot.Material;
    }

    private void fRebuildSlotMesh(WristSlot pOSlot, UWVrHandVisual pOHand, float pfLengthZMeters, float pfArcWidthMeters, int piQuarterTurnsClockwise)
    {
        if (pOSlot.Mesh != null)
        {
            Destroy(pOSlot.Mesh);
            pOSlot.Mesh = null;
        }

        pOSlot.Mesh = pOHand.BuildInnerWristTattooMesh(
            mfWristCenterZMeters,
            pfLengthZMeters,
            pfArcWidthMeters,
            mfSurfaceOffsetMeters,
            piQuarterTurnsClockwise,
            mfThumbAngleOffsetDegrees);

        if (pOSlot.Filter != null)
            pOSlot.Filter.sharedMesh = pOSlot.Mesh;

        pOSlot.HandRevision = pOHand.BuildRevision;
        pOSlot.BuiltCenterZ = mfWristCenterZMeters;
        pOSlot.BuiltLengthZ = pfLengthZMeters;
        pOSlot.BuiltArcWidth = pfArcWidthMeters;
        pOSlot.BuiltOffset = mfSurfaceOffsetMeters;
        pOSlot.BuiltThumbAngle = mfThumbAngleOffsetDegrees;
        pOSlot.BuiltQuarterTurns = piQuarterTurnsClockwise;
    }

    private void fEnsureFlaskMask()
    {
        UWArtStamp lOStamp = UWVersionedTexture.Colours(UWGameRun.IsSecondGame ? 1 : 0);

        if (mbHasMaskStamp && mOMaskStamp.Equals(lOStamp))
            return;

        fClearKeyedCache();

        UWModernVitalsArt lOArt = UWModernUi.Session.Art.BuildVitalsArt(true);

        if (lOArt.Shelf != null)
            Destroy(lOArt.Shelf);

        if (lOArt.GemStand != null)
            Destroy(lOArt.GemStand);

        mbFlaskMask = lOArt.FreeFlaskMask ?? lOArt.FlaskMask;
        mOMaskStamp = lOStamp;
        mbHasMaskStamp = true;
    }

    private Texture2D fKeyed(Texture2D pOSource)
    {
        if (pOSource == null)
            return null;

        if (mbFlaskMask == null)
            return pOSource;

        if (mOKeyedCache.TryGetValue(pOSource, out Texture2D lOKeyed) && lOKeyed != null)
            return lOKeyed;

        if (mOKeyedCache.Count > 128)
            fClearKeyedCache();

        lOKeyed = UWTextureFactory.ApplyMask(pOSource, mbFlaskMask);

        if (lOKeyed != null)
        {
            lOKeyed.filterMode = FilterMode.Point;
            lOKeyed.wrapMode = TextureWrapMode.Clamp;
            mOKeyedCache[pOSource] = lOKeyed;
        }

        return lOKeyed;
    }

    private void fClearKeyedCache()
    {
        foreach (Texture2D lOTex in mOKeyedCache.Values)
        {
            if (lOTex != null)
                Destroy(lOTex);
        }

        mOKeyedCache.Clear();
    }

    private static void fSetSlotActive(WristSlot pOSlot, bool pbActive)
    {
        if (pOSlot.Object != null && pOSlot.Object.activeSelf != pbActive)
            pOSlot.Object.SetActive(pbActive);
    }

    private static void fReleaseSlot(WristSlot pOSlot)
    {
        if (pOSlot.Mesh != null)
        {
            Destroy(pOSlot.Mesh);
            pOSlot.Mesh = null;
        }

        if (pOSlot.Material != null)
        {
            Destroy(pOSlot.Material);
            pOSlot.Material = null;
        }

        if (pOSlot.Object != null)
        {
            Destroy(pOSlot.Object);
            pOSlot.Object = null;
        }

        pOSlot.Filter = null;
        pOSlot.Renderer = null;
        pOSlot.HandRevision = -1;
    }
}
