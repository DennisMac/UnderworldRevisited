using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Procedural stylized, pixelated 3D bare hand and forearm visual for VR controllers in Underworld Revisited.
///
/// Builds a rounded octagonal low-poly hand and tapered forearm (smoothly lofted forearm,
/// rounded wrist, chamfered palm with thumb pad, opposable 2-segment thumb, and 4 three-segment
/// articulated fingers with domed fingertips and pixel fingernails), textured with a crisp
/// nearest-neighbor 64x64 pixel-art skin atlas and lit via the stereo-safe UW/VrHand URP shader.
///
/// Automatically samples the player character's in-game bare paperdoll skin ramp when a character
/// is loaded (falling back to a warm rosy-peach retro flesh palette on menus / Editor preview).
///
/// Authored in real-world meters (parented under VR Camera Offset which is scaled by
/// UWVrRig.UnitsPerMeter). Mirrors left/right geometry cleanly via mirrored X coordinates
/// (positive scale everywhere, no inverted backface winding).
/// </summary>
[ExecuteAlways]
public sealed class UWVrHandVisual : MonoBehaviour
{
    [Header("Hand Configuration")]
    [SerializeField]
    private bool mbIsLeftHand;

    [Tooltip("Uniform scale multiplier in real-world meters (1.0 = sturdy adult hand ~9.6cm palm width).")]
    [SerializeField]
    private float mfHandScale = 1.0f;

    [Tooltip("Cross-sectional fullness/girth multiplier for fingers, palm, and forearm (1.0 = heroic sturdy build).")]
    [SerializeField]
    private float mfHandThickness = 1.0f;

    [Tooltip("Length of the bare pixelated forearm extending back from the wrist (meters).")]
    [SerializeField]
    private float mfForearmLength = 0.24f;

    [Tooltip("Automatically sample the player's in-game bare paperdoll body texture so VR hands match your character's flesh tone.")]
    [SerializeField]
    private bool mbMatchGameSkinTone = true;

    [Tooltip("Optional tint multiplier for adjusting bare skin tone (leave white for default/in-game flesh).")]
    [SerializeField]
    private Color mOSkinTint = Color.white;

    [Header("Grip Alignment (controller-local meters / degrees)")]
    [Tooltip("Local offset from the controller pointer pose to the wrist/palm anchor.")]
    [SerializeField]
    private Vector3 mOLocalPositionOffset = new Vector3(0.008f, -0.022f, -0.072f);

    [Tooltip("Forward pitch adjustment in degrees so the extended index finger tracks the pointer ray.")]
    [SerializeField]
    private float mfPitchOffsetDegrees = 6f;

    [Tooltip("Natural inward forearm roll in degrees (Quest/OpenXR pointer grip feel).")]
    [SerializeField]
    private float mfGripRollDegrees = 58f;

    [Header("Pose Animation")]
    [Tooltip("Exponential damping speed for smooth finger curl (uses unscaledDeltaTime so menus stay responsive).")]
    [SerializeField]
    private float mfPoseSmoothSpeed = 20f;

    [SerializeField]
    private Shader mOHandShaderOverride;

    private const string RootObjectName = "PixelHandVisual";
    private const int AtlasSize = 64;
    private const int TileSize = 16;
    private const int TilesPerRow = AtlasSize / TileSize;

    // Tile indices (col, row) inside the 64x64 pixel-art skin atlas (row 0 = bottom).
    private const int TileHandBack = 0;       // (0, 0) Back of hand with subtle rosy knuckles
    private const int TileHandPalm = 1;       // (1, 0) Soft rosy palm with delicate crease lines
    private const int TileHandSide = 2;       // (2, 0) Smooth side edge of hand / wrist
    private const int TileForearmTop = 3;     // (3, 0) Outer/top bare forearm skin
    private const int TileForearmUnder = 4;   // (0, 1) Inner/underside bare forearm skin
    private const int TileFingerProximal = 5; // (1, 1) Proximal/mid bare finger with subtle knuckle crease
    private const int TileFingerNail = 6;     // (2, 1) Fingertip dorsal face with pixel fingernail
    private const int TileFingerPad = 7;      // (3, 1) Soft rosy fingertip pad & sides
    private const int TileArmEndCap = 8;      // (0, 2) Rounded elbow end cap

    private struct SkinPalette
    {
        public Color32 Bright;
        public Color32 Hi;
        public Color32 Mid;
        public Color32 Lo;
        public Color32 Shadow;
        public Color32 Crease;
        public Color32 NailHi;
        public Color32 NailLo;
        public Color32 Blush;
    }

    private struct FingerRig
    {
        public Transform Base;
        public Transform Mid;
        public Transform Tip;
        public float BaseSplayY;
        public float BaseTiltZ;
        public float IdleCurl;
    }

    private struct LimbRing
    {
        public float Z;
        public float CenterX;
        public float CenterY;
        public float RadiusX;
        public float RadiusY;
        public float V;

        public LimbRing(float pfZ, float pfCx, float pfCy, float pfRx, float pfRy, float pfV)
        {
            Z = pfZ;
            CenterX = pfCx;
            CenterY = pfCy;
            RadiusX = pfRx;
            RadiusY = pfRy;
            V = pfV;
        }
    }

    public enum HandPoseOverride
    {
        None,
        WeaponGrip,
        UnarmedFist,
        ShieldHold
    }

    private Transform mOHandRoot;
    private Transform mOAimAnchor;
    private Transform mOWeaponGripAnchor;
    private Transform mOShieldMountAnchor;
    private Transform mOThumbBase;
    private Transform mOThumbTip;
    private FingerRig mOIndex;
    private FingerRig mOMiddle;
    private FingerRig mORing;
    private FingerRig mOPinky;

    private HandPoseOverride mePoseOverride = HandPoseOverride.None;
    private Vector3 mOCombatPosOffset = Vector3.zero;
    private Quaternion mOCombatRotOffset = Quaternion.identity;

    private Material mOHandMaterial;
    private Texture2D mOAtlasTexture;
    private readonly List<Mesh> mOOwnedMeshes = new List<Mesh>();

    private bool mbBuiltLeft;
    private float mfBuiltForearmLength;
    private float mfBuiltHandThickness;
    private bool mbBuilt;
    private bool mbRebuildPending;
    private int miBuildRevision;
    private int miSyncedPaperdollVersion = -1;
    private bool mbSyncedGameSkin;
    private LimbRing[] mOForearmRings;

    private float mfCurIndexCurl;
    private float mfCurGripCurl;
    private float mfCurThumbCurl;
    private float mfCurPointBlend;

    public bool IsLeftHand => mbIsLeftHand;
    public Transform HandRoot => mOHandRoot;
    public int BuildRevision => miBuildRevision;
    public Transform AimAnchor => mOAimAnchor;
    public Transform WeaponGripAnchor => mOWeaponGripAnchor;
    public Transform ShieldMountAnchor => mOShieldMountAnchor;

    /// <summary>Overrides finger curl pose while gripping a VR weapon, shield, or punching unarmed.</summary>
    public void SetPoseOverride(HandPoseOverride peOverride)
    {
        mePoseOverride = peOverride;
    }

    /// <summary>Applies a smooth controller-local combat animation offset (wind-up, swing arc, recoil) to the hand root.</summary>
    public void SetCombatAnimationOffset(Vector3 pOLocalPosMeters, Quaternion pOLocalRot)
    {
        mOCombatPosOffset = pOLocalPosMeters;
        mOCombatRotOffset = pOLocalRot;
    }

    /// <summary>Configures handedness and shader, building or rebuilding the procedural pixel hand if needed.</summary>
    public void Configure(bool pbLeft, Shader pOHandShader = null)
    {
        bool lbChanged = !mbBuilt
            || mbIsLeftHand != pbLeft
            || !Mathf.Approximately(mfBuiltForearmLength, mfForearmLength)
            || !Mathf.Approximately(mfBuiltHandThickness, mfHandThickness);
        mbIsLeftHand = pbLeft;

        if (pOHandShader != null)
            mOHandShaderOverride = pOHandShader;

        if (lbChanged || mOHandRoot == null)
        {
            fRebuildVisual();
        }
        else if (mOHandMaterial != null)
        {
            if (pOHandShader != null && mOHandMaterial.shader != pOHandShader)
                mOHandMaterial.shader = pOHandShader;

            fApplyMaterialTint();
        }
    }

    private void OnEnable()
    {
        fRebuildVisual();
    }

    private void OnDisable()
    {
        fCleanupVisual();
    }

    private void OnDestroy()
    {
        fCleanupVisual();
    }

    private void OnValidate()
    {
        mfHandScale = Mathf.Clamp(mfHandScale, 0.5f, 2f);
        mfHandThickness = Mathf.Clamp(mfHandThickness, 0.7f, 1.5f);
        mfForearmLength = Mathf.Clamp(mfForearmLength, 0.08f, 0.45f);
        mfPoseSmoothSpeed = Mathf.Clamp(mfPoseSmoothSpeed, 2f, 60f);

        if (mbBuilt && (mbBuiltLeft != mbIsLeftHand
            || !Mathf.Approximately(mfBuiltForearmLength, mfForearmLength)
            || !Mathf.Approximately(mfBuiltHandThickness, mfHandThickness)))
        {
            mbRebuildPending = true;
        }

        fApplyMaterialTint();
    }

    private void LateUpdate()
    {
        if (!mbBuilt || mbRebuildPending || mOHandRoot == null)
        {
            mbRebuildPending = false;
            fRebuildVisual();
        }

        fApplyRootTransform();

        if (!Application.isPlaying)
        {
            // Clean relaxed preview pose in the Unity Editor Scene view.
            fApplyFingerPose(0.14f, 0.22f, 0.12f, 0f);
            return;
        }

        fSyncInGameSkinToneIfNeeded();

        float lfTargetIndex = 0.14f;
        float lfTargetGrip = 0.20f;
        float lfTargetThumb = 0.10f;
        float lfTargetPoint = 0f;

        UWVrInput lOInput = UWVrMode.Input;

        if (mePoseOverride != HandPoseOverride.None)
        {
            lfTargetPoint = 0f;

            switch (mePoseOverride)
            {
                case HandPoseOverride.UnarmedFist:
                    lfTargetIndex = 1.0f;
                    lfTargetGrip = 1.0f;
                    lfTargetThumb = 0.95f;
                    break;
                case HandPoseOverride.ShieldHold:
                    lfTargetIndex = 0.72f;
                    lfTargetGrip = 0.85f;
                    lfTargetThumb = 0.65f;
                    break;
                default: // WeaponGrip
                    lfTargetIndex = 0.82f;
                    lfTargetGrip = 0.94f;
                    lfTargetThumb = 0.78f;
                    break;
            }
        }
        else if (lOInput != null)
        {
            float lfTrigger = lOInput.GetTriggerCurl(mbIsLeftHand);
            float lfGrip = lOInput.GetGripCurl(mbIsLeftHand);
            float lfThumb = lOInput.GetThumbCurl(mbIsLeftHand);
            bool lbActivePointer = lOInput.IsActiveLaserHand(mbIsLeftHand);
            bool lbPointingUi = lbActivePointer && lOInput.IsLaserOverUi;

            // Pointing at UI or gripping without pulling trigger extends the index finger cleanly.
            bool lbShouldPoint = (lbPointingUi && lfTrigger < 0.2f) || (lfGrip > 0.35f && lfTrigger < 0.15f);
            lfTargetPoint = lbShouldPoint ? 1f : 0f;

            lfTargetIndex = lbShouldPoint
                ? Mathf.Lerp(0.02f, 0.85f, lfTrigger)
                : Mathf.Lerp(0.14f, 1.0f, lfTrigger);

            // When pointing at UI, gently tuck the non-pointing fingers so the index gesture reads clearly.
            float lfUiGripFloor = lbPointingUi ? 0.55f : 0.20f;
            lfTargetGrip = Mathf.Lerp(lfUiGripFloor, 1.0f, lfGrip);
            lfTargetThumb = Mathf.Lerp(0.10f, 0.95f, lfThumb);
        }

        float lfDt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        float lfAlpha = 1f - Mathf.Exp(-mfPoseSmoothSpeed * lfDt);

        mfCurIndexCurl = Mathf.Lerp(mfCurIndexCurl, lfTargetIndex, lfAlpha);
        mfCurGripCurl = Mathf.Lerp(mfCurGripCurl, lfTargetGrip, lfAlpha);
        mfCurThumbCurl = Mathf.Lerp(mfCurThumbCurl, lfTargetThumb, lfAlpha);
        mfCurPointBlend = Mathf.Lerp(mfCurPointBlend, lfTargetPoint, lfAlpha);

        fApplyFingerPose(mfCurIndexCurl, mfCurGripCurl, mfCurThumbCurl, mfCurPointBlend);
    }

    private void fSyncInGameSkinToneIfNeeded()
    {
        if (mOAtlasTexture == null)
            return;

        if (!mbMatchGameSkinTone)
        {
            if (mbSyncedGameSkin)
            {
                fPopulateSkinAtlas(mOAtlasTexture, fGetDefaultRosyPalette());
                mbSyncedGameSkin = false;
                miSyncedPaperdollVersion = -1;
            }

            return;
        }

        UWCharacter lOChar = UWScene.Character;
        UWPaperdollView lODoll = lOChar != null ? lOChar.Paperdoll : null;

        if (lODoll == null)
            return;

        int liVer = lODoll.LookVersion;

        if (mbSyncedGameSkin && liVer == miSyncedPaperdollVersion)
            return;

        Texture2D lOBodyTex = lODoll.CharTexture;

        if (lOBodyTex == null)
            return;

        if (fTryExtractSkinPaletteFromPaperdoll(lOBodyTex, out SkinPalette lOGamePalette))
        {
            fPopulateSkinAtlas(mOAtlasTexture, lOGamePalette);
            miSyncedPaperdollVersion = liVer;
            mbSyncedGameSkin = true;
        }
    }

    private void fApplyRootTransform()
    {
        if (mOHandRoot == null)
            return;

        float lfSide = mbIsLeftHand ? -1f : 1f;
        Vector3 lOBasePos = new Vector3(
            mOLocalPositionOffset.x * lfSide,
            mOLocalPositionOffset.y,
            mOLocalPositionOffset.z);
        Quaternion lOBaseRot = Quaternion.Euler(mfPitchOffsetDegrees, 0f, -lfSide * mfGripRollDegrees);

        mOHandRoot.localPosition = lOBasePos + mOCombatPosOffset;
        mOHandRoot.localRotation = mOCombatRotOffset * lOBaseRot;
        mOHandRoot.localScale = Vector3.one * mfHandScale;
    }

    private void fApplyMaterialTint()
    {
        if (mOHandMaterial == null)
            return;

        if (mOHandMaterial.HasProperty("_BaseColor"))
            mOHandMaterial.SetColor("_BaseColor", mOSkinTint);

        if (mOHandMaterial.HasProperty("_Color"))
            mOHandMaterial.SetColor("_Color", mOSkinTint);
    }

    private void fApplyFingerPose(float pfIndexCurl, float pfGripCurl, float pfThumbCurl, float pfPointBlend)
    {
        float lfSide = mbIsLeftHand ? -1f : 1f;

        // Index finger: straightens when pointing, curls smoothly on trigger pull.
        fPoseFinger(mOIndex, pfIndexCurl, pfPointBlend, 72f, 82f, 52f);

        // Middle, ring, pinky cascade slightly so fists feel organic rather than mechanical.
        fPoseFinger(mOMiddle, Mathf.Clamp01(pfGripCurl * 1.00f), 0f, 78f, 88f, 58f);
        fPoseFinger(mORing, Mathf.Clamp01(pfGripCurl * 1.05f + 0.04f), 0f, 82f, 90f, 60f);
        fPoseFinger(mOPinky, Mathf.Clamp01(pfGripCurl * 1.10f + 0.08f), 0f, 85f, 90f, 62f);

        // Thumb: anatomical opposition across the palm.
        if (mOThumbBase != null)
        {
            float lfBasePitch = Mathf.Lerp(8f, 44f, pfThumbCurl);
            float lfBaseYaw = -lfSide * Mathf.Lerp(38f, 18f, pfThumbCurl);
            float lfBaseRoll = lfSide * Mathf.Lerp(52f, 72f, pfThumbCurl);
            mOThumbBase.localRotation = Quaternion.Euler(lfBasePitch, lfBaseYaw, lfBaseRoll);
        }

        if (mOThumbTip != null)
        {
            float lfTipPitch = Mathf.Lerp(10f, 62f, pfThumbCurl);
            mOThumbTip.localRotation = Quaternion.Euler(lfTipPitch, 0f, 0f);
        }
    }

    private static void fPoseFinger(FingerRig pORig, float pfCurl, float pfStraighten, float pfMaxBase, float pfMaxMid, float pfMaxTip)
    {
        float lfCurl = Mathf.Clamp01(pfCurl);
        float lfSplay = pORig.BaseSplayY * (1f - (lfCurl * 0.7f)) * (1f - (pfStraighten * 0.85f));
        float lfBaseAngle = Mathf.Lerp(0f, pfMaxBase, lfCurl);
        float lfMidAngle = Mathf.Lerp(0f, pfMaxMid, lfCurl);
        float lfTipAngle = Mathf.Lerp(0f, pfMaxTip, lfCurl);

        if (pORig.Base != null)
            pORig.Base.localRotation = Quaternion.Euler(lfBaseAngle, lfSplay, pORig.BaseTiltZ);

        if (pORig.Mid != null)
            pORig.Mid.localRotation = Quaternion.Euler(lfMidAngle, 0f, 0f);

        if (pORig.Tip != null)
            pORig.Tip.localRotation = Quaternion.Euler(lfTipAngle, 0f, 0f);
    }

    private void fRebuildVisual()
    {
        fCleanupVisual();

        // Remove any leftover hierarchy from a previous domain reload or scene save.
        Transform lOExisting = transform.Find(RootObjectName);

        if (lOExisting != null)
            fDestroyObject(lOExisting.gameObject);

        GameObject lORootGo = new GameObject(RootObjectName);
        lORootGo.transform.SetParent(transform, false);

        if (!Application.isPlaying)
            lORootGo.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

        mOHandRoot = lORootGo.transform;
        fApplyRootTransform();

        SkinPalette lOPalette = fGetDefaultRosyPalette();
        mOAtlasTexture = fCreateSkinAtlasTexture(lOPalette);
        mOHandMaterial = fCreateHandMaterial(mOAtlasTexture);
        miSyncedPaperdollVersion = -1;
        mbSyncedGameSkin = false;

        float lfSide = mbIsLeftHand ? -1f : 1f;
        float lfGirth = Mathf.Clamp(mfHandThickness, 0.7f, 1.5f);

        // 1. Rounded Palm + Thumb Pad + Smoothly Tapered Octagonal Bare Forearm (single combined mesh).
        Mesh lOPalmArmMesh = fBuildPalmAndForearmMesh(lfSide, mfForearmLength, lfGirth);
        fAttachMeshObject(mOHandRoot, "PalmAndForearm", lOPalmArmMesh, Vector3.zero);

        // 2. Articulated strong rounded bare fingers in canonical palm-down frame (palm = -Y, back = +Y, fingers = +Z).
        mOIndex = fCreateFinger(
            "Index",
            new Vector3(-lfSide * 0.0395f * lfGirth, 0.003f, 0.077f),
            0.0136f * lfGirth, 0.0128f * lfGirth,
            0.034f, 0.026f, 0.022f,
            -lfSide * 4.0f, 0f, 0.14f,
            pbCreateAimAnchor: true);

        mOMiddle = fCreateFinger(
            "Middle",
            new Vector3(-lfSide * 0.0130f * lfGirth, 0.004f, 0.080f),
            0.0142f * lfGirth, 0.0132f * lfGirth,
            0.038f, 0.028f, 0.0235f,
            -lfSide * 1.0f, 0f, 0.18f,
            pbCreateAimAnchor: false);

        mORing = fCreateFinger(
            "Ring",
            new Vector3(lfSide * 0.0138f * lfGirth, 0.003f, 0.077f),
            0.0134f * lfGirth, 0.0126f * lfGirth,
            0.035f, 0.026f, 0.022f,
            lfSide * 2.0f, 0f, 0.22f,
            pbCreateAimAnchor: false);

        mOPinky = fCreateFinger(
            "Pinky",
            new Vector3(lfSide * 0.0385f * lfGirth, 0.000f, 0.071f),
            0.0120f * lfGirth, 0.0112f * lfGirth,
            0.028f, 0.021f, 0.019f,
            lfSide * 5.5f, 0f, 0.26f,
            pbCreateAimAnchor: false);

        // 3. Opposable 2-segment sturdy bare Thumb.
        fCreateThumb(lfSide, lfGirth);

        // 4. Palm weapon-grip and forearm shield-mount anchors for 3D voxel equipment.
        GameObject lOGripGo = new GameObject("WeaponGripAnchor");
        lOGripGo.transform.SetParent(mOHandRoot, false);
        lOGripGo.transform.localPosition = new Vector3(0f, -0.027f * lfGirth, 0.054f);
        // Align weapon +Y toward the thumb/index side (-lfSide * X) and +Z forward with a natural 14-degree lift.
        lOGripGo.transform.localRotation = Quaternion.LookRotation(Vector3.forward, new Vector3(-lfSide, 0f, 0f))
            * Quaternion.Euler(-14f, 0f, 0f);
        mOWeaponGripAnchor = lOGripGo.transform;

        GameObject lOShieldGo = new GameObject("ShieldMountAnchor");
        lOShieldGo.transform.SetParent(mOHandRoot, false);
        lOShieldGo.transform.localPosition = new Vector3(0f, 0.058f * lfGirth, 0.012f);
        // Mount shield on the outer dorsal forearm facing outward along +Y with heraldry upright toward thumb side.
        lOShieldGo.transform.localRotation = Quaternion.LookRotation(Vector3.up, new Vector3(-lfSide, 0f, 0f));
        mOShieldMountAnchor = lOShieldGo.transform;

        mbBuiltLeft = mbIsLeftHand;
        mfBuiltForearmLength = mfForearmLength;
        mfBuiltHandThickness = mfHandThickness;
        mbBuilt = true;
        miBuildRevision++;

        if (Application.isPlaying)
            fSyncInGameSkinToneIfNeeded();

        fApplyFingerPose(0.14f, 0.22f, 0.12f, 0f);
    }

    private FingerRig fCreateFinger(
        string psName,
        Vector3 pOAnchor,
        float pfRadiusX,
        float pfRadiusY,
        float pfLen1,
        float pfLen2,
        float pfLen3,
        float pfSplayY,
        float pfTiltZ,
        float pfIdleCurl,
        bool pbCreateAimAnchor)
    {
        FingerRig lORig = new FingerRig
        {
            BaseSplayY = pfSplayY,
            BaseTiltZ = pfTiltZ,
            IdleCurl = pfIdleCurl
        };

        // Proximal segment: rounded octagonal phalanx with gentle joint overlap at both ends.
        GameObject lOBaseGo = new GameObject(psName + "_Base");
        lOBaseGo.transform.SetParent(mOHandRoot, false);
        lOBaseGo.transform.localPosition = pOAnchor;
        lORig.Base = lOBaseGo.transform;

        Mesh lOBaseMesh = fBuildRoundedPhalanxMesh(
            pfLen1, pfRadiusX, pfRadiusY, pfRadiusX * 0.93f, pfRadiusY * 0.92f,
            TileFingerProximal, TileFingerPad, TileFingerPad, pbDomedTip: false);
        fAttachMeshToExisting(lOBaseGo, lOBaseMesh);

        // Middle segment.
        GameObject lOMidGo = new GameObject(psName + "_Mid");
        lOMidGo.transform.SetParent(lORig.Base, false);
        lOMidGo.transform.localPosition = new Vector3(0f, 0f, pfLen1);
        lORig.Mid = lOMidGo.transform;

        Mesh lOMidMesh = fBuildRoundedPhalanxMesh(
            pfLen2, pfRadiusX * 0.92f, pfRadiusY * 0.90f, pfRadiusX * 0.85f, pfRadiusY * 0.83f,
            TileFingerProximal, TileFingerPad, TileFingerPad, pbDomedTip: false);
        fAttachMeshToExisting(lOMidGo, lOMidMesh);

        // Distal fingertip segment: sturdy rounded dome tip with crisp pixel fingernail on the dorsal face.
        GameObject lOTipGo = new GameObject(psName + "_Tip");
        lOTipGo.transform.SetParent(lORig.Mid, false);
        lOTipGo.transform.localPosition = new Vector3(0f, 0f, pfLen2);
        lORig.Tip = lOTipGo.transform;

        Mesh lOTipMesh = fBuildRoundedPhalanxMesh(
            pfLen3, pfRadiusX * 0.90f, pfRadiusY * 0.88f, pfRadiusX * 0.80f, pfRadiusY * 0.78f,
            TileFingerNail, TileFingerPad, TileFingerPad, pbDomedTip: true);
        fAttachMeshToExisting(lOTipGo, lOTipMesh);

        if (pbCreateAimAnchor)
        {
            GameObject lOAnchorGo = new GameObject("AimAnchor");
            lOAnchorGo.transform.SetParent(lORig.Tip, false);
            lOAnchorGo.transform.localPosition = new Vector3(0f, 0f, pfLen3 + 0.004f);
            lOAnchorGo.transform.localRotation = Quaternion.identity;
            mOAimAnchor = lOAnchorGo.transform;
        }

        return lORig;
    }

    private void fCreateThumb(float pfSide, float pfGirth)
    {
        GameObject lOBaseGo = new GameObject("Thumb_Base");
        lOBaseGo.transform.SetParent(mOHandRoot, false);
        lOBaseGo.transform.localPosition = new Vector3(-pfSide * 0.048f * pfGirth, -0.008f * pfGirth, 0.026f);
        mOThumbBase = lOBaseGo.transform;

        float lfLen1 = 0.033f;
        float lfLen2 = 0.027f;

        Mesh lOBaseMesh = fBuildRoundedPhalanxMesh(
            lfLen1, 0.0162f * pfGirth, 0.0148f * pfGirth, 0.0150f * pfGirth, 0.0138f * pfGirth,
            TileFingerProximal, TileFingerPad, TileFingerPad, pbDomedTip: false);
        fAttachMeshToExisting(lOBaseGo, lOBaseMesh);

        GameObject lOTipGo = new GameObject("Thumb_Tip");
        lOTipGo.transform.SetParent(mOThumbBase, false);
        lOTipGo.transform.localPosition = new Vector3(0f, 0f, lfLen1);
        mOThumbTip = lOTipGo.transform;

        Mesh lOTipMesh = fBuildRoundedPhalanxMesh(
            lfLen2, 0.0148f * pfGirth, 0.0136f * pfGirth, 0.0128f * pfGirth, 0.0116f * pfGirth,
            TileFingerNail, TileFingerPad, TileFingerPad, pbDomedTip: true);
        fAttachMeshToExisting(lOTipGo, lOTipMesh);
    }

    private Mesh fBuildPalmAndForearmMesh(float pfSide, float pfArmLength, float pfGirth)
    {
        MeshBuilder lOBuilder = new MeshBuilder();
        float lfArmLen = Mathf.Clamp(pfArmLength, 0.08f, 0.45f);

        // Heroic muscular 8-sided bare forearm (thick brachioradialis/flexor muscle belly tapering into a sturdy wrist,
        // matching the powerful warrior arm silhouette of Underworld's first-person WEAPONS.GR sprites).
        float lfZElbow = -0.024f - lfArmLen;
        LimbRing[] lOForearmRings =
        {
            new LimbRing(lfZElbow - 0.006f, 0f, -0.0030f, 0.049f * pfGirth, 0.042f * pfGirth, 0.00f),
            new LimbRing(lfZElbow + (lfArmLen * 0.14f), -pfSide * 0.0020f * pfGirth, 0.0010f, 0.063f * pfGirth, 0.053f * pfGirth, 0.18f),
            new LimbRing(lfZElbow + (lfArmLen * 0.42f), -pfSide * 0.0025f * pfGirth, 0.0015f, 0.059f * pfGirth, 0.048f * pfGirth, 0.48f),
            new LimbRing(lfZElbow + (lfArmLen * 0.74f), -pfSide * 0.0010f * pfGirth, -0.0005f, 0.049f * pfGirth, 0.038f * pfGirth, 0.78f),
            new LimbRing(-0.016f, 0f, -0.0010f, 0.043f * pfGirth, 0.031f * pfGirth, 0.94f),
            new LimbRing(0.004f,  0f, -0.0005f, 0.048f * pfGirth, 0.027f * pfGirth, 1.00f)
        };

        mOForearmRings = lOForearmRings;

        lOBuilder.AddLoftedTube(
            lOForearmRings,
            TileForearmTop, TileForearmUnder, TileHandSide,
            TileHandSide, TileArmEndCap,
            pbCapFront: false, pbCapBack: true, pbNailTopOnly: false);

        // Broad, meaty, heroic warrior palm (sturdy wrist heel -> thick strong palm -> solid knuckle arch).
        LimbRing[] lOPalmRings =
        {
            new LimbRing(-0.002f, 0f, -0.0005f, 0.047f * pfGirth, 0.0265f * pfGirth, 0.00f),
            new LimbRing(0.017f,  -pfSide * 0.003f * pfGirth, -0.0010f, 0.054f * pfGirth, 0.0280f * pfGirth, 0.25f),
            new LimbRing(0.046f,  -pfSide * 0.001f * pfGirth, -0.0005f, 0.057f * pfGirth, 0.0275f * pfGirth, 0.60f),
            new LimbRing(0.070f,  0f,  0.0015f, 0.055f * pfGirth, 0.0250f * pfGirth, 0.88f),
            new LimbRing(0.083f,  0f,  0.0020f, 0.050f * pfGirth, 0.0190f * pfGirth, 1.00f)
        };

        lOBuilder.AddLoftedTube(
            lOPalmRings,
            TileHandBack, TileHandPalm, TileHandSide,
            TileHandSide, TileHandSide,
            pbCapFront: true, pbCapBack: false, pbNailTopOnly: false);

        // Full muscular thumb-pad (thenar) cushion blending the sturdy thumb base into the palm.
        LimbRing[] lOThumbPadRings =
        {
            new LimbRing(0.003f, -pfSide * 0.030f * pfGirth, -0.0090f * pfGirth, 0.019f * pfGirth, 0.0165f * pfGirth, 0.00f),
            new LimbRing(0.021f, -pfSide * 0.042f * pfGirth, -0.0095f * pfGirth, 0.024f * pfGirth, 0.0210f * pfGirth, 0.50f),
            new LimbRing(0.040f, -pfSide * 0.043f * pfGirth, -0.0070f * pfGirth, 0.019f * pfGirth, 0.0170f * pfGirth, 0.85f),
            new LimbRing(0.050f, -pfSide * 0.038f * pfGirth, -0.0045f * pfGirth, 0.013f * pfGirth, 0.0120f * pfGirth, 1.00f)
        };

        lOBuilder.AddLoftedTube(
            lOThumbPadRings,
            TileHandSide, TileHandPalm, TileHandSide,
            TileHandSide, TileHandSide,
            pbCapFront: true, pbCapBack: true, pbNailTopOnly: false);

        // Muscular outer palm heel (hypothenar) cushion on the pinky edge for a stronger, meatier grip silhouette.
        LimbRing[] lOHeelPadRings =
        {
            new LimbRing(0.004f, pfSide * 0.026f * pfGirth, -0.0085f * pfGirth, 0.016f * pfGirth, 0.0145f * pfGirth, 0.00f),
            new LimbRing(0.026f, pfSide * 0.036f * pfGirth, -0.0090f * pfGirth, 0.020f * pfGirth, 0.0175f * pfGirth, 0.50f),
            new LimbRing(0.050f, pfSide * 0.036f * pfGirth, -0.0065f * pfGirth, 0.016f * pfGirth, 0.0145f * pfGirth, 0.88f),
            new LimbRing(0.064f, pfSide * 0.032f * pfGirth, -0.0035f * pfGirth, 0.011f * pfGirth, 0.0105f * pfGirth, 1.00f)
        };

        lOBuilder.AddLoftedTube(
            lOHeelPadRings,
            TileHandSide, TileHandPalm, TileHandSide,
            TileHandSide, TileHandSide,
            pbCapFront: true, pbCapBack: true, pbNailTopOnly: false);

        Mesh lOMesh = lOBuilder.ToMesh(mbIsLeftHand ? "UWVrPalmArmMesh_L" : "UWVrPalmArmMesh_R");
        mOOwnedMeshes.Add(lOMesh);
        return lOMesh;
    }

    private Mesh fBuildRoundedPhalanxMesh(
        float pfLength,
        float pfStartRx,
        float pfStartRy,
        float pfEndRx,
        float pfEndRy,
        int piTopTile,
        int piBottomTile,
        int piSideTile,
        bool pbDomedTip)
    {
        MeshBuilder lOBuilder = new MeshBuilder();
        float lfOverlapBack = 0.0045f;

        if (pbDomedTip)
        {
            // Rounded domed fingertip so ends look fleshy rather than flat-cut wood.
            LimbRing[] lORings =
            {
                new LimbRing(-lfOverlapBack, 0f, 0f, pfStartRx * 0.78f, pfStartRy * 0.78f, 0.00f),
                new LimbRing(0.001f, 0f, 0f, pfStartRx, pfStartRy, 0.12f),
                new LimbRing(pfLength * 0.58f, 0f, -0.0004f, Mathf.Lerp(pfStartRx, pfEndRx, 0.65f), Mathf.Lerp(pfStartRy, pfEndRy, 0.65f), 0.62f),
                new LimbRing(pfLength * 0.88f, 0f, -0.0007f, pfEndRx * 0.84f, pfEndRy * 0.80f, 0.88f),
                new LimbRing(pfLength + 0.0015f, 0f, -0.0009f, pfEndRx * 0.42f, pfEndRy * 0.40f, 1.00f)
            };

            lOBuilder.AddLoftedTube(
                lORings,
                piTopTile, piBottomTile, piSideTile,
                piBottomTile, piSideTile,
                pbCapFront: true, pbCapBack: true, pbNailTopOnly: true);
        }
        else
        {
            // Rounded knuckle caps at both ends keep finger joints smooth and gap-free while curling.
            LimbRing[] lORings =
            {
                new LimbRing(-lfOverlapBack, 0f, 0f, pfStartRx * 0.78f, pfStartRy * 0.78f, 0.00f),
                new LimbRing(0.001f, 0f, 0f, pfStartRx, pfStartRy, 0.15f),
                new LimbRing(pfLength * 0.50f, 0f, -0.0002f, (pfStartRx + pfEndRx) * 0.49f, (pfStartRy + pfEndRy) * 0.49f, 0.52f),
                new LimbRing(pfLength - 0.001f, 0f, -0.0003f, pfEndRx, pfEndRy, 0.88f),
                new LimbRing(pfLength + 0.0035f, 0f, -0.0004f, pfEndRx * 0.74f, pfEndRy * 0.74f, 1.00f)
            };

            lOBuilder.AddLoftedTube(
                lORings,
                piTopTile, piBottomTile, piSideTile,
                piSideTile, piSideTile,
                pbCapFront: true, pbCapBack: true, pbNailTopOnly: false);
        }

        Mesh lOMesh = lOBuilder.ToMesh("UWVrFingerSeg");
        mOOwnedMeshes.Add(lOMesh);
        return lOMesh;
    }

    private void fAttachMeshObject(Transform pOParent, string psName, Mesh pOMesh, Vector3 pOLocalPos)
    {
        GameObject lOGo = new GameObject(psName);
        lOGo.transform.SetParent(pOParent, false);
        lOGo.transform.localPosition = pOLocalPos;
        fAttachMeshToExisting(lOGo, pOMesh);
    }

    private void fAttachMeshToExisting(GameObject pOGo, Mesh pOMesh)
    {
        MeshFilter lOFilter = pOGo.AddComponent<MeshFilter>();
        lOFilter.sharedMesh = pOMesh;

        MeshRenderer lORenderer = pOGo.AddComponent<MeshRenderer>();
        lORenderer.sharedMaterial = mOHandMaterial;
        lORenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lORenderer.receiveShadows = false;
    }

    private Material fCreateHandMaterial(Texture2D pOAtlas)
    {
        Shader lOShader = mOHandShaderOverride;

        if (lOShader == null && UWVrMode.CurrentRig != null)
            lOShader = UWVrMode.CurrentRig.VrHandShader;

        if (lOShader == null)
            lOShader = Shader.Find("UW/VrHand");

        if (lOShader == null)
            lOShader = Shader.Find("Universal Render Pipeline/Simple Lit");

        if (lOShader == null)
            lOShader = Shader.Find("Universal Render Pipeline/Unlit");

        Material lOMat = new Material(lOShader);
        lOMat.name = mbIsLeftHand ? "UWVrHandMat_L" : "UWVrHandMat_R";
        lOMat.mainTexture = pOAtlas;

        if (lOMat.HasProperty("_BaseMap"))
            lOMat.SetTexture("_BaseMap", pOAtlas);

        if (lOMat.HasProperty("_BaseColor"))
            lOMat.SetColor("_BaseColor", mOSkinTint);

        if (lOMat.HasProperty("_Color"))
            lOMat.SetColor("_Color", mOSkinTint);

        // Keep bare flesh rosy-pink under warm orange dungeon torchlight (matches UW1/UW2 WEAPONS.GR sprites).
        if (lOMat.HasProperty("_LightChroma"))
            lOMat.SetFloat("_LightChroma", 0.22f);

        if (lOMat.HasProperty("_SkinRoseLift"))
            lOMat.SetFloat("_SkinRoseLift", 0.20f);

        if (lOMat.HasProperty("_AmbientFloor"))
            lOMat.SetFloat("_AmbientFloor", 0.46f);

        if (!Application.isPlaying)
            lOMat.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

        return lOMat;
    }

    private void fCleanupVisual()
    {
        mbBuilt = false;
        mOAimAnchor = null;
        mOWeaponGripAnchor = null;
        mOShieldMountAnchor = null;
        mOThumbBase = null;
        mOThumbTip = null;
        mOIndex = default;
        mOMiddle = default;
        mORing = default;
        mOPinky = default;

        if (mOHandRoot != null)
        {
            fDestroyObject(mOHandRoot.gameObject);
            mOHandRoot = null;
        mOForearmRings = null;
        }

        for (int i = 0; i < mOOwnedMeshes.Count; i++)
        {
            if (mOOwnedMeshes[i] != null)
                fDestroyObject(mOOwnedMeshes[i]);
        }

        mOOwnedMeshes.Clear();

        if (mOHandMaterial != null)
        {
            fDestroyObject(mOHandMaterial);
            mOHandMaterial = null;
        }

        if (mOAtlasTexture != null)
        {
            fDestroyObject(mOAtlasTexture);
            mOAtlasTexture = null;
        }
    }

    /// <summary>
    /// Builds a skin-hugging curved patch mesh conforming to the inner wrist / thumb-side forearm
    /// in HandRoot local space (meters), ready to display a pixel-art tattoo sprite facing outward.
    /// pfThumbAngleOffsetDegrees shifts the patch around the forearm axis from the pure underside (-Y = 0 deg)
    /// toward the thumb edge (+X on left hand, -X on right hand; 90 deg = pure thumb ridge).
    /// piQuarterTurnsClockwise rotates the sprite in 90-degree increments when viewing the inner wrist:
    ///   0  = upright toward fingers (+Z)
    ///  +1  = 90 deg clockwise (top toward -X, right-hand thumb side)
    ///  -1  = 90 deg counter-clockwise (top toward +X, left-hand thumb side)
    /// Caller owns the returned Mesh and should destroy it when done.
    /// </summary>
    public Mesh BuildInnerWristTattooMesh(
        float pfCenterZ = -0.052f,
        float pfLengthZ = 0.030f,
        float pfArcWidthMeters = 0.044f,
        float pfSurfaceOffsetMeters = 0.0014f,
        int piQuarterTurnsClockwise = 0,
        float pfThumbAngleOffsetDegrees = 52f)
    {
        if (mOForearmRings == null || mOForearmRings.Length < 2)
            return null;

        const int liCols = 14;
        const int liRows = 6;
        const int liSides = 8;
        float lfStepRad = (Mathf.PI * 2f) / liSides;
        float lfStartRad = lfStepRad * 0.5f;

        float lfMinZ = mOForearmRings[0].Z + 0.004f;
        float lfMaxZ = mOForearmRings[mOForearmRings.Length - 1].Z - 0.002f;
        float lfZ0 = Mathf.Clamp(pfCenterZ - (pfLengthZ * 0.5f), lfMinZ, lfMaxZ);
        float lfZ1 = Mathf.Clamp(pfCenterZ + (pfLengthZ * 0.5f), lfMinZ, lfMaxZ);

        if (lfZ1 - lfZ0 < 0.004f)
            return null;

        // Shift around the forearm axis from underside (270 deg) toward the thumb:
        // Left hand thumb is at +X (360 deg -> +offset); Right hand thumb is at -X (180 deg -> -offset).
        float lfThumbDir = mbIsLeftHand ? 1f : -1f;
        float lfCenterRad = (Mathf.PI * 1.5f) + (lfThumbDir * Mathf.Clamp(pfThumbAngleOffsetDegrees, -90f, 120f) * Mathf.Deg2Rad);

        LimbRing lOMidRing = fSampleForearmRing((lfZ0 + lfZ1) * 0.5f);
        // Exact local ellipse arc-length derivative |dp/dtheta| at lfCenterRad preserves sprite aspect at any angle.
        float lfSinC = Mathf.Sin(lfCenterRad);
        float lfCosC = Mathf.Cos(lfCenterRad);
        float lfLocalArcRadius = Mathf.Max(0.008f, Mathf.Sqrt(
            (lOMidRing.RadiusX * lOMidRing.RadiusX * lfSinC * lfSinC)
            + (lOMidRing.RadiusY * lOMidRing.RadiusY * lfCosC * lfCosC)));
        float lfHalfArcRad = Mathf.Clamp((pfArcWidthMeters * 0.5f) / lfLocalArcRadius, 0.08f, 1.05f);
        int liRot = ((piQuarterTurnsClockwise % 4) + 4) % 4;

        int liVertCount = (liCols + 1) * (liRows + 1);
        Vector3[] lOVerts = new Vector3[liVertCount];
        Vector3[] lONorms = new Vector3[liVertCount];
        Vector2[] lOUvs = new Vector2[liVertCount];

        for (int r = 0; r <= liRows; r++)
        {
            float lfV = (float)r / liRows;
            float lfZ = Mathf.Lerp(lfZ0, lfZ1, lfV);
            LimbRing lORing = fSampleForearmRing(lfZ);

            for (int c = 0; c <= liCols; c++)
            {
                float lfU = (float)c / liCols;
                // Looking at the inner wrist from -Y with +Z (fingers) up, +X is left (u=0) and -X is right (u=1).
                float lfAngle = Mathf.Lerp(lfCenterRad + lfHalfArcRad, lfCenterRad - lfHalfArcRad, lfU);

                // Sample the exact piecewise-linear 8-sided forearm surface so the tattoo hugs the skin uniformly.
                float lfShifted = Mathf.Repeat(lfAngle - lfStartRad, Mathf.PI * 2f);
                float lfFacetPos = lfShifted / lfStepRad;
                int liFacet = Mathf.FloorToInt(lfFacetPos) % liSides;
                float lfT = lfFacetPos - Mathf.Floor(lfFacetPos);

                float lfAng0 = lfStartRad + (liFacet * lfStepRad);
                float lfAng1 = lfStartRad + ((liFacet + 1) * lfStepRad);

                float lfX0 = lORing.CenterX + (lORing.RadiusX * Mathf.Cos(lfAng0));
                float lfY0 = lORing.CenterY + (lORing.RadiusY * Mathf.Sin(lfAng0));
                float lfX1 = lORing.CenterX + (lORing.RadiusX * Mathf.Cos(lfAng1));
                float lfY1 = lORing.CenterY + (lORing.RadiusY * Mathf.Sin(lfAng1));

                float lfSurfX = Mathf.Lerp(lfX0, lfX1, lfT);
                float lfSurfY = Mathf.Lerp(lfY0, lfY1, lfT);

                Vector3 lOOutNormal = new Vector3(
                    Mathf.Cos(lfAngle) / Mathf.Max(0.001f, lORing.RadiusX),
                    Mathf.Sin(lfAngle) / Mathf.Max(0.001f, lORing.RadiusY),
                    0f).normalized;

                Vector2 lOTexUv;
                switch (liRot)
                {
                    case 1: // 90 deg clockwise: sprite top moves right (-X)
                        lOTexUv = new Vector2(1f - lfV, lfU);
                        break;
                    case 2: // 180 deg
                        lOTexUv = new Vector2(1f - lfU, 1f - lfV);
                        break;
                    case 3: // 90 deg counter-clockwise: sprite top moves left (+X)
                        lOTexUv = new Vector2(lfV, 1f - lfU);
                        break;
                    default:
                        lOTexUv = new Vector2(lfU, lfV);
                        break;
                }

                int liIdx = (r * (liCols + 1)) + c;
                lOVerts[liIdx] = new Vector3(
                    lfSurfX + (lOOutNormal.x * pfSurfaceOffsetMeters),
                    lfSurfY + (lOOutNormal.y * pfSurfaceOffsetMeters),
                    lfZ);
                lONorms[liIdx] = lOOutNormal;
                lOUvs[liIdx] = lOTexUv;
            }
        }

        int[] lOTris = new int[liCols * liRows * 6];
        int liTri = 0;

        for (int r = 0; r < liRows; r++)
        {
            for (int c = 0; c < liCols; c++)
            {
                int liBL = (r * (liCols + 1)) + c;
                int liBR = liBL + 1;
                int liTL = ((r + 1) * (liCols + 1)) + c;
                int liTR = liTL + 1;

                lOTris[liTri++] = liBL;
                lOTris[liTri++] = liTL;
                lOTris[liTri++] = liTR;

                lOTris[liTri++] = liBL;
                lOTris[liTri++] = liTR;
                lOTris[liTri++] = liBR;
            }
        }

        Mesh lOMesh = new Mesh();
        lOMesh.name = mbIsLeftHand ? "UWVrWristTattoo_L" : "UWVrWristTattoo_R";
        lOMesh.vertices = lOVerts;
        lOMesh.normals = lONorms;
        lOMesh.uv = lOUvs;
        lOMesh.triangles = lOTris;
        lOMesh.RecalculateBounds();
        return lOMesh;
    }

    private LimbRing fSampleForearmRing(float pfZ)
    {
        if (pfZ <= mOForearmRings[0].Z)
            return mOForearmRings[0];

        int liLast = mOForearmRings.Length - 1;

        if (pfZ >= mOForearmRings[liLast].Z)
            return mOForearmRings[liLast];

        for (int i = 0; i < liLast; i++)
        {
            LimbRing lOA = mOForearmRings[i];
            LimbRing lOB = mOForearmRings[i + 1];

            if (pfZ >= lOA.Z && pfZ <= lOB.Z)
            {
                float lfT = Mathf.InverseLerp(lOA.Z, lOB.Z, pfZ);
                return new LimbRing(
                    pfZ,
                    Mathf.Lerp(lOA.CenterX, lOB.CenterX, lfT),
                    Mathf.Lerp(lOA.CenterY, lOB.CenterY, lfT),
                    Mathf.Lerp(lOA.RadiusX, lOB.RadiusX, lfT),
                    Mathf.Lerp(lOA.RadiusY, lOB.RadiusY, lfT),
                    Mathf.Lerp(lOA.V, lOB.V, lfT));
            }
        }

        return mOForearmRings[liLast];
    }

    private static void fDestroyObject(UnityEngine.Object pOObj)
    {
        if (pOObj == null)
            return;

        if (Application.isPlaying)
            Destroy(pOObj);
        else
            DestroyImmediate(pOObj);
    }

    // ------------------------------------------------- Skin Palette Extraction & 64x64 Pixel Atlas

    private static SkinPalette fGetDefaultRosyPalette()
    {
        // Classic Ultima Underworld WEAPONS.GR rosy-pink heroic flesh ramp (pink-rose undertone, zero tan/wood cast).
        return new SkinPalette
        {
            Bright = fHex(0xFFE6DF),
            Hi = fHex(0xFCCBC2),
            Mid = fHex(0xF0A39C),
            Lo = fHex(0xD6817E),
            Shadow = fHex(0xB66264),
            Crease = fHex(0x984B4F),
            NailHi = fHex(0xFFF2EE),
            NailLo = fHex(0xE8B8B4),
            Blush = fHex(0xF49694)
        };
    }

    /// <summary>
    /// Samples the bare skin pixels from the player character's in-game paperdoll body texture (BODIES.GR)
    /// and builds a matched 9-color pixel-art flesh ramp sorted by luminance, calibrated to stay rosy like
    /// the original first-person WEAPONS.GR arm sprites under dungeon lighting.
    /// </summary>
    private static bool fTryExtractSkinPaletteFromPaperdoll(Texture2D pOBodyTexture, out SkinPalette pOPalette)
    {
        pOPalette = default;

        if (pOBodyTexture == null || !pOBodyTexture.isReadable)
            return false;

        Color32[] lOPixels = pOBodyTexture.GetPixels32();

        if (lOPixels == null || lOPixels.Length == 0)
            return false;

        List<Color32> lOSkinSamples = new List<Color32>(256);

        for (int i = 0; i < lOPixels.Length; i++)
        {
            Color32 lOC = lOPixels[i];

            if (lOC.a < 200)
                continue;

            // Exclude dark leather/boots/hair/outlines that drag the skin ramp toward brown wood.
            int liLum = (lOC.r * 30 + lOC.g * 59 + lOC.b * 11) / 100;

            if (liLum < 72 || liLum > 246)
                continue;

            if (lOC.r <= lOC.g + 6 || lOC.r <= lOC.b + 12)
                continue;

            if (lOC.b > lOC.g + 16)
                continue;

            // Exclude pure saturated cloth/belt reds and yellowish-brown wood/leather tones.
            if (lOC.g < (int)(lOC.r * 0.45f))
                continue;

            lOSkinSamples.Add(lOC);
        }

        if (lOSkinSamples.Count < 16)
            return false;

        lOSkinSamples.Sort((a, b) =>
        {
            int la = a.r * 30 + a.g * 59 + a.b * 11;
            int lb = b.r * 30 + b.g * 59 + b.b * 11;
            return la.CompareTo(lb);
        });

        Color lOLo = fApplyRosyFleshBalance(fSampleQuantile(lOSkinSamples, 0.34f));
        Color lOMid = fApplyRosyFleshBalance(fSampleQuantile(lOSkinSamples, 0.62f));
        Color lOHi = fApplyRosyFleshBalance(fSampleQuantile(lOSkinSamples, 0.84f));
        Color lOBright = fApplyRosyFleshBalance(fSampleQuantile(lOSkinSamples, 0.95f));

        // Keep shadows rosy-warm instead of muddy brown.
        Color lOShadow = Color.Lerp(lOLo, new Color(lOLo.r * 0.86f, lOLo.g * 0.72f, lOLo.b * 0.76f, 1f), 0.72f);
        Color lOCrease = Color.Lerp(lOShadow, new Color(lOShadow.r * 0.84f, lOShadow.g * 0.72f, lOShadow.b * 0.76f, 1f), 0.60f);
        Color lOBlush = Color.Lerp(lOMid, new Color(Mathf.Min(1f, lOMid.r * 1.07f), lOMid.g * 0.87f, lOMid.b * 0.93f, 1f), 0.65f);
        Color lONailHi = Color.Lerp(lOBright, new Color(1f, 0.94f, 0.92f, 1f), 0.55f);
        Color lONailLo = Color.Lerp(lOMid, new Color(0.92f, 0.74f, 0.74f, 1f), 0.45f);

        pOPalette = new SkinPalette
        {
            Bright = (Color32)lOBright,
            Hi = (Color32)lOHi,
            Mid = (Color32)lOMid,
            Lo = (Color32)lOLo,
            Shadow = (Color32)lOShadow,
            Crease = (Color32)lOCrease,
            NailHi = (Color32)lONailHi,
            NailLo = (Color32)lONailLo,
            Blush = (Color32)lOBlush
        };

        return true;
    }

    private static Color fApplyRosyFleshBalance(Color pOC)
    {
        // Reduce yellow-tan bias (excess G over B) proportionally on light/medium skin tones so paperdoll
        // flesh matches the noticeably pinker WEAPONS.GR first-person arm sprites while respecting darker skin tones.
        float lfLum = (pOC.r * 0.30f) + (pOC.g * 0.59f) + (pOC.b * 0.11f);
        float lfPinkBlend = Mathf.InverseLerp(0.32f, 0.72f, lfLum) * 0.55f;

        float lfTargetR = Mathf.Min(1f, pOC.r * 1.04f);
        float lfTargetG = Mathf.Lerp(pOC.g, pOC.b + ((pOC.g - pOC.b) * 0.35f), 0.55f);
        float lfTargetB = Mathf.Min(lfTargetG + 0.01f, Mathf.Lerp(pOC.b, pOC.g * 0.97f, 0.70f));

        return new Color(
            Mathf.Lerp(pOC.r, lfTargetR, lfPinkBlend),
            Mathf.Lerp(pOC.g, lfTargetG, lfPinkBlend),
            Mathf.Lerp(pOC.b, lfTargetB, lfPinkBlend),
            1f);
    }

    private static Color fSampleQuantile(List<Color32> pOSorted, float pfQuantile)
    {
        int liCenter = Mathf.Clamp(Mathf.RoundToInt((pOSorted.Count - 1) * pfQuantile), 0, pOSorted.Count - 1);
        int liStart = Mathf.Max(0, liCenter - 2);
        int liEnd = Mathf.Min(pOSorted.Count - 1, liCenter + 2);

        float lfR = 0f;
        float lfG = 0f;
        float lfB = 0f;
        int liCount = 0;

        for (int i = liStart; i <= liEnd; i++)
        {
            lfR += pOSorted[i].r;
            lfG += pOSorted[i].g;
            lfB += pOSorted[i].b;
            liCount++;
        }

        float lfInv = 1f / (255f * Mathf.Max(1, liCount));
        return new Color(lfR * lfInv, lfG * lfInv, lfB * lfInv, 1f);
    }

    private static Texture2D fCreateSkinAtlasTexture(SkinPalette pOPalette)
    {
        Texture2D lOTex = new Texture2D(AtlasSize, AtlasSize, TextureFormat.RGBA32, mipChain: false, linear: false);
        lOTex.name = "UWVrBareHandPixelAtlas";
        lOTex.filterMode = FilterMode.Point;
        lOTex.wrapMode = TextureWrapMode.Clamp;
        lOTex.anisoLevel = 0;

        if (!Application.isPlaying)
            lOTex.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

        fPopulateSkinAtlas(lOTex, pOPalette);
        return lOTex;
    }

    private static void fPopulateSkinAtlas(Texture2D pOTex, SkinPalette pOPal)
    {
        Color32[] lOPixels = new Color32[AtlasSize * AtlasSize];

        // Tile 0: Back of Hand (soft smooth pixel gradient + subtle rosy knuckles, zero plank borders).
        fPaintTile(lOPixels, TileHandBack, (x, y) =>
        {
            if (y == 13 && (x == 2 || x == 3 || x == 6 || x == 7 || x == 10 || x == 11 || x == 13))
                return pOPal.Bright;

            if (y == 12 && (x == 2 || x == 6 || x == 10 || x == 13))
                return pOPal.Blush;

            float lfCenter = 1f - Mathf.Abs((x - 7.5f) / 8.5f);
            float lfBias = 0.44f + (lfCenter * 0.20f) + (y > 10 ? 0.06f : 0f);
            return fBayerDither(x, y, pOPal.Hi, pOPal.Mid, pOPal.Lo, lfBias);
        });

        // Tile 1: Palm (soft rosy center with delicate retro palm creases).
        fPaintTile(lOPixels, TileHandPalm, (x, y) =>
        {
            if ((y == 10 && x >= 3 && x <= 12) || (y == 7 && x >= 4 && x <= 11))
                return ((x + y) % 2 == 0) ? pOPal.Lo : pOPal.Blush;

            float lfDist = Vector2.Distance(new Vector2(x, y), new Vector2(7.5f, 7.5f)) / 9f;

            if (lfDist < 0.45f)
                return fBayerDither(x, y, pOPal.Hi, pOPal.Blush, pOPal.Mid, 0.52f);

            return fBayerDither(x, y, pOPal.Hi, pOPal.Mid, pOPal.Lo, 0.56f - (lfDist * 0.14f));
        });

        // Tile 2: Hand / Wrist Side Edge (seamless soft flesh tone).
        fPaintTile(lOPixels, TileHandSide, (x, y) =>
        {
            return fBayerDither(x, y, pOPal.Hi, pOPal.Mid, pOPal.Lo, 0.50f);
        });

        // Tile 3: Outer / Top Bare Forearm (sculpted brachioradialis muscle-belly sheen, zero longitudinal wood-grain stripes).
        fPaintTile(lOPixels, TileForearmTop, (x, y) =>
        {
            float lfMuscleX = (x - 7.5f) / 7.5f;
            float lfMuscleY = (y - 6.0f) / 7.0f;
            float lfBelly = Mathf.Clamp01(1f - Mathf.Sqrt((lfMuscleX * lfMuscleX * 0.85f) + (lfMuscleY * lfMuscleY * 0.65f)));
            float lfBias = 0.42f + (lfBelly * 0.28f);

            if (lfBelly > 0.78f && ((x + y) & 1) == 0)
                return pOPal.Bright;

            return fBayerDither(x, y, pOPal.Hi, pOPal.Mid, pOPal.Lo, lfBias);
        });

        // Tile 4: Inner / Underside Bare Forearm (smooth rosy flexor contour with zero vertical striping).
        fPaintTile(lOPixels, TileForearmUnder, (x, y) =>
        {
            float lfMuscleX = (x - 7.5f) / 8.0f;
            float lfMuscleY = (y - 6.5f) / 8.0f;
            float lfBelly = Mathf.Clamp01(1f - Mathf.Sqrt((lfMuscleX * lfMuscleX * 0.80f) + (lfMuscleY * lfMuscleY * 0.55f)));
            float lfBias = 0.40f + (lfBelly * 0.22f);
            return fBayerDither(x, y, pOPal.Hi, pOPal.Blush, pOPal.Mid, lfBias);
        });

        // Tile 5: Proximal & Mid Bare Finger (smooth rounded highlight + delicate rosy knuckle line).
        fPaintTile(lOPixels, TileFingerProximal, (x, y) =>
        {
            if (y == 8 && x >= 4 && x <= 11)
                return ((x & 1) == 0) ? pOPal.Lo : pOPal.Blush;

            float lfCenter = 1f - Mathf.Abs((x - 7.5f) / 8.5f);
            return fBayerDither(x, y, pOPal.Hi, pOPal.Mid, pOPal.Lo, 0.48f + (lfCenter * 0.20f));
        });

        // Tile 6: Fingertip Dorsal Face (rosy fingertip + crisp pixelated fingernail).
        fPaintTile(lOPixels, TileFingerNail, (x, y) =>
        {
            if (y >= 8 && y <= 14 && x >= 4 && x <= 11)
            {
                if (y == 8 || x == 4 || x == 11)
                    return pOPal.NailLo;
                if (y >= 13)
                    return pOPal.NailHi;
                return ((x + y) % 3 == 0) ? pOPal.NailHi : pOPal.NailLo;
            }

            if (y == 7 && x >= 4 && x <= 11)
                return pOPal.Blush;

            float lfCenter = 1f - Mathf.Abs((x - 7.5f) / 8.5f);
            return fBayerDither(x, y, pOPal.Hi, pOPal.Mid, pOPal.Lo, 0.50f + (lfCenter * 0.18f));
        });

        // Tile 7: Fingertip Pad & Sides (soft rosy fingertip pad).
        fPaintTile(lOPixels, TileFingerPad, (x, y) =>
        {
            if (y >= 11)
                return fBayerDither(x, y, pOPal.Hi, pOPal.Blush, pOPal.Mid, 0.54f);

            float lfCenter = 1f - Mathf.Abs((x - 7.5f) / 8.5f);
            return fBayerDither(x, y, pOPal.Hi, pOPal.Mid, pOPal.Lo, 0.46f + (lfCenter * 0.18f));
        });

        // Tile 8: Elbow End Cap (clean shadowed flesh cap).
        fPaintTile(lOPixels, TileArmEndCap, (x, y) =>
        {
            float lfDist = Vector2.Distance(new Vector2(x, y), new Vector2(7.5f, 7.5f)) / 9f;
            return fBayerDither(x, y, pOPal.Mid, pOPal.Lo, pOPal.Shadow, 0.45f - (lfDist * 0.18f));
        });

        pOTex.SetPixels32(lOPixels);
        pOTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
    }

    private static void fPaintTile(Color32[] pOPixels, int piTileIndex, System.Func<int, int, Color32> pOGenerator)
    {
        int liCol = piTileIndex % TilesPerRow;
        int liRow = piTileIndex / TilesPerRow;
        int liBaseX = liCol * TileSize;
        int liBaseY = liRow * TileSize;

        for (int y = 0; y < TileSize; y++)
        {
            int liRowOffset = (liBaseY + y) * AtlasSize + liBaseX;

            for (int x = 0; x < TileSize; x++)
                pOPixels[liRowOffset + x] = pOGenerator(x, y);
        }
    }

    private static Color32 fBayerDither(int x, int y, Color32 pOHi, Color32 pOMid, Color32 pOLo, float pfBias)
    {
        // Clean 2x2 Bayer ordered pixel dither (no noisy hash streaks that look like wood grain).
        int liBayer = ((x & 1) << 1) | ((x ^ y) & 1); // 0..3
        float lfVal = pfBias + ((liBayer - 1.5f) * 0.06f);

        if (lfVal >= 0.64f)
            return pOHi;

        if (lfVal <= 0.34f)
            return pOLo;

        return pOMid;
    }

    private static Color32 fHex(uint piRgb)
    {
        return new Color32(
            (byte)((piRgb >> 16) & 0xFF),
            (byte)((piRgb >> 8) & 0xFF),
            (byte)(piRgb & 0xFF),
            255);
    }

    // ------------------------------------------------- Rounded Octagonal Pixel-Mapped Mesh Builder

    private sealed class MeshBuilder
    {
        private const int Sides = 8;

        private readonly List<Vector3> mOVerts = new List<Vector3>(256);
        private readonly List<Vector3> mONorms = new List<Vector3>(256);
        private readonly List<Vector2> mOUvs = new List<Vector2>(256);
        private readonly List<Color32> mOColors = new List<Color32>(256);
        private readonly List<int> mOTris = new List<int>(512);

        /// <summary>
        /// Builds a smoothly shaded 8-sided (octagonal) lofted limb/palm/finger tube along +Z.
        /// Side angles are offset by 22.5 degrees so facets align cleanly to Top (i=1), Left (i=3),
        /// Bottom (i=5), and Right (i=7) with 45-degree rounded bevels between them.
        /// </summary>
        public void AddLoftedTube(
            LimbRing[] pORings,
            int piTopTile,
            int piBottomTile,
            int piSideTile,
            int piFrontCapTile,
            int piBackCapTile,
            bool pbCapFront,
            bool pbCapBack,
            bool pbNailTopOnly)
        {
            if (pORings == null || pORings.Length < 2)
                return;

            float lfStepRad = (Mathf.PI * 2f) / Sides;
            float lfStartRad = lfStepRad * 0.5f; // 22.5 deg so facet 1 is pure +Y top, facet 5 is pure -Y bottom

            // Build each facet strip (i = 0..7) so each facet cleanly maps its own UV tile without seam wrap,
            // while sharing smooth elliptical vertex normals for soft rounded shading.
            for (int i = 0; i < Sides; i++)
            {
                float lfAng0 = lfStartRad + (i * lfStepRad);
                float lfAng1 = lfStartRad + ((i + 1) * lfStepRad);
                float lfCos0 = Mathf.Cos(lfAng0);
                float lfSin0 = Mathf.Sin(lfAng0);
                float lfCos1 = Mathf.Cos(lfAng1);
                float lfSin1 = Mathf.Sin(lfAng1);

                int liTile;

                if (pbNailTopOnly)
                {
                    // Place fingernail cleanly on the single dorsal top facet (i == 1).
                    liTile = (i == 1) ? piTopTile : piBottomTile;
                }
                else
                {
                    // Top 3 facets (0, 1, 2) use dorsal tile; bottom 3 (4, 5, 6) use palm/underside tile; sides (3, 7) use side tile.
                    if (i <= 2)
                        liTile = piTopTile;
                    else if (i >= 4 && i <= 6)
                        liTile = piBottomTile;
                    else
                        liTile = piSideTile;
                }

                fGetTileUvBounds(liTile, out float lfU0, out float lfU1, out float lfV0, out float lfV1);

                // Spread UV horizontally across the 3-facet top/bottom arc so pixel details sit smoothly across the width.
                float lfStripU0 = lfU0;
                float lfStripU1 = lfU1;

                if (!pbNailTopOnly)
                {
                    if (i == 0) { lfStripU0 = Mathf.Lerp(lfU0, lfU1, 0.72f); lfStripU1 = lfU1; }
                    else if (i == 1) { lfStripU0 = Mathf.Lerp(lfU0, lfU1, 0.24f); lfStripU1 = Mathf.Lerp(lfU0, lfU1, 0.76f); }
                    else if (i == 2) { lfStripU0 = lfU0; lfStripU1 = Mathf.Lerp(lfU0, lfU1, 0.28f); }
                    else if (i == 4) { lfStripU0 = lfU0; lfStripU1 = Mathf.Lerp(lfU0, lfU1, 0.28f); }
                    else if (i == 5) { lfStripU0 = Mathf.Lerp(lfU0, lfU1, 0.24f); lfStripU1 = Mathf.Lerp(lfU0, lfU1, 0.76f); }
                    else if (i == 6) { lfStripU0 = Mathf.Lerp(lfU0, lfU1, 0.72f); lfStripU1 = lfU1; }
                }

                for (int r = 0; r < pORings.Length - 1; r++)
                {
                    LimbRing lOR0 = pORings[r];
                    LimbRing lOR1 = pORings[r + 1];

                    Vector3 lOP00 = fRingPoint(lOR0, lfCos0, lfSin0);
                    Vector3 lOP01 = fRingPoint(lOR0, lfCos1, lfSin1);
                    Vector3 lOP10 = fRingPoint(lOR1, lfCos0, lfSin0);
                    Vector3 lOP11 = fRingPoint(lOR1, lfCos1, lfSin1);

                    Vector3 lON00 = fRingNormal(pORings, r, lfCos0, lfSin0);
                    Vector3 lON01 = fRingNormal(pORings, r, lfCos1, lfSin1);
                    Vector3 lON10 = fRingNormal(pORings, r + 1, lfCos0, lfSin0);
                    Vector3 lON11 = fRingNormal(pORings, r + 1, lfCos1, lfSin1);

                    float lfTv0 = Mathf.Lerp(lfV0, lfV1, lOR0.V);
                    float lfTv1 = Mathf.Lerp(lfV0, lfV1, lOR1.V);

                    Color32 lOC00 = fFacetTint(lON00.y);
                    Color32 lOC01 = fFacetTint(lON01.y);
                    Color32 lOC10 = fFacetTint(lON10.y);
                    Color32 lOC11 = fFacetTint(lON11.y);

                    int liStart = mOVerts.Count;
                    mOVerts.Add(lOP00);
                    mOVerts.Add(lOP01);
                    mOVerts.Add(lOP11);
                    mOVerts.Add(lOP10);

                    mONorms.Add(lON00);
                    mONorms.Add(lON01);
                    mONorms.Add(lON11);
                    mONorms.Add(lON10);

                    mOUvs.Add(new Vector2(lfStripU0, lfTv0));
                    mOUvs.Add(new Vector2(lfStripU1, lfTv0));
                    mOUvs.Add(new Vector2(lfStripU1, lfTv1));
                    mOUvs.Add(new Vector2(lfStripU0, lfTv1));

                    mOColors.Add(lOC00);
                    mOColors.Add(lOC01);
                    mOColors.Add(lOC11);
                    mOColors.Add(lOC10);

                    // Outward winding in Unity's left-handed coordinate system: (p00, p01, p11) & (p00, p11, p10).
                    mOTris.Add(liStart);
                    mOTris.Add(liStart + 1);
                    mOTris.Add(liStart + 2);
                    mOTris.Add(liStart);
                    mOTris.Add(liStart + 2);
                    mOTris.Add(liStart + 3);
                }
            }

            if (pbCapFront)
                fAddEndCap(pORings[pORings.Length - 1], piFrontCapTile, pbFront: true);

            if (pbCapBack)
                fAddEndCap(pORings[0], piBackCapTile, pbFront: false);
        }

        private void fAddEndCap(LimbRing pORing, int piTile, bool pbFront)
        {
            fGetTileUvBounds(piTile, out float lfU0, out float lfU1, out float lfV0, out float lfV1);
            float lfUC = (lfU0 + lfU1) * 0.5f;
            float lfVC = (lfV0 + lfV1) * 0.5f;
            float lfUR = (lfU1 - lfU0) * 0.45f;
            float lfVR = (lfV1 - lfV0) * 0.45f;

            Vector3 lONormal = pbFront ? Vector3.forward : Vector3.back;
            Color32 lOCol = pbFront ? new Color32(252, 246, 244, 255) : new Color32(220, 210, 208, 255);

            // Slight rounded bulge at center of cap for softer fingertip/elbow silhouette.
            float lfBulge = pbFront
                ? Mathf.Min(pORing.RadiusX, pORing.RadiusY) * 0.45f
                : -Mathf.Min(pORing.RadiusX, pORing.RadiusY) * 0.28f;

            int liCenterIdx = mOVerts.Count;
            mOVerts.Add(new Vector3(pORing.CenterX, pORing.CenterY, pORing.Z + lfBulge));
            mONorms.Add(lONormal);
            mOUvs.Add(new Vector2(lfUC, lfVC));
            mOColors.Add(lOCol);

            float lfStepRad = (Mathf.PI * 2f) / Sides;
            float lfStartRad = lfStepRad * 0.5f;
            int liRingStart = mOVerts.Count;

            for (int i = 0; i < Sides; i++)
            {
                float lfAng = lfStartRad + (i * lfStepRad);
                float lfCos = Mathf.Cos(lfAng);
                float lfSin = Mathf.Sin(lfAng);

                mOVerts.Add(fRingPoint(pORing, lfCos, lfSin));
                Vector3 lORimNorm = new Vector3(lfCos * 0.4f, lfSin * 0.4f, pbFront ? 0.9f : -0.9f).normalized;
                mONorms.Add(lORimNorm);
                mOUvs.Add(new Vector2(lfUC + (lfCos * lfUR), lfVC + (lfSin * lfVR)));
                mOColors.Add(lOCol);
            }

            for (int i = 0; i < Sides; i++)
            {
                int liNext = (i + 1) % Sides;

                if (pbFront)
                {
                    mOTris.Add(liCenterIdx);
                    mOTris.Add(liRingStart + i);
                    mOTris.Add(liRingStart + liNext);
                }
                else
                {
                    mOTris.Add(liCenterIdx);
                    mOTris.Add(liRingStart + liNext);
                    mOTris.Add(liRingStart + i);
                }
            }
        }

        private static Vector3 fRingPoint(LimbRing pORing, float pfCos, float pfSin)
        {
            return new Vector3(
                pORing.CenterX + (pORing.RadiusX * pfCos),
                pORing.CenterY + (pORing.RadiusY * pfSin),
                pORing.Z);
        }

        private static Vector3 fRingNormal(LimbRing[] pORings, int piRing, float pfCos, float pfSin)
        {
            LimbRing lOCur = pORings[piRing];
            float lfRx = Mathf.Max(0.0001f, lOCur.RadiusX);
            float lfRy = Mathf.Max(0.0001f, lOCur.RadiusY);

            // Estimate longitudinal slope for smooth domed tips and tapered forearms.
            int liPrev = Mathf.Max(0, piRing - 1);
            int liNext = Mathf.Min(pORings.Length - 1, piRing + 1);
            float lfDz = Mathf.Max(0.0005f, pORings[liNext].Z - pORings[liPrev].Z);
            float lfDr = ((pORings[liNext].RadiusX + pORings[liNext].RadiusY) - (pORings[liPrev].RadiusX + pORings[liPrev].RadiusY)) * 0.5f;
            float lfSlopeZ = -lfDr / lfDz;

            Vector3 lORadial = new Vector3(pfCos / lfRx, pfSin / lfRy, 0f).normalized;
            return new Vector3(lORadial.x, lORadial.y, Mathf.Clamp(lfSlopeZ, -0.8f, 0.8f)).normalized;
        }

        private static Color32 fFacetTint(float pfNormalY)
        {
            // Very gentle warm vertical shading (never dark/harsh).
            float lfT = Mathf.Clamp01((pfNormalY * 0.5f) + 0.5f);
            byte lyR = (byte)Mathf.RoundToInt(Mathf.Lerp(238f, 255f, lfT));
            byte lyG = (byte)Mathf.RoundToInt(Mathf.Lerp(230f, 254f, lfT));
            byte lyB = (byte)Mathf.RoundToInt(Mathf.Lerp(228f, 252f, lfT));
            return new Color32(lyR, lyG, lyB, 255);
        }

        private static void fGetTileUvBounds(int piTile, out float pfU0, out float pfU1, out float pfV0, out float pfV1)
        {
            int liCol = piTile % TilesPerRow;
            int liRow = piTile / TilesPerRow;
            float lfStep = 1f / TilesPerRow;
            const float lfPad = 0.002f;

            pfU0 = (liCol * lfStep) + lfPad;
            pfU1 = ((liCol + 1) * lfStep) - lfPad;
            pfV0 = (liRow * lfStep) + lfPad;
            pfV1 = ((liRow + 1) * lfStep) - lfPad;
        }

        public Mesh ToMesh(string psName)
        {
            Mesh lOMesh = new Mesh();
            lOMesh.name = psName;
            lOMesh.SetVertices(mOVerts);
            lOMesh.SetNormals(mONorms);
            lOMesh.SetUVs(0, mOUvs);
            lOMesh.SetColors(mOColors);
            lOMesh.SetTriangles(mOTris, 0);
            lOMesh.RecalculateBounds();

            if (!Application.isPlaying)
                lOMesh.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

            return lOMesh;
        }
    }
}
