using System.Collections.Generic;
using UnityEngine;
using UWDataImport.Presentation;
using UWDataImport.UWData;

/// <summary>
/// In-progress VR UI overhead compass: hangs in space in front of the player and slightly above eye level
/// so the forward dungeon view stays unobstructed and a slight upward glance reveals your heading.
///
/// Uses the game's freed pixel-art compass sprites (UW1 and UW2 via UWModernUi.Session) and only tracks
/// horizontal yaw (never head pitch), so looking up brings the compass cleanly into view.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 26)]
public sealed class UWVrOverheadCompass : MonoBehaviour
{
    [Header("Overhead Placement (real-world meters)")]
    [Tooltip("Horizontal distance in front of the player's eyes (meters).")]
    [SerializeField]
    private float mfDistanceMeters = 1.20f;

    [Tooltip("Height above eye level (meters). ~0.72m at 1.20m sits ~31 deg above horizon so you glance up slightly to read it.")]
    [SerializeField]
    private float mfHeightAboveEyesMeters = 0.72f;

    [Tooltip("Vertical size of the compass pedestal sprite in real-world meters (width preserves authentic DOS pixel aspect).")]
    [SerializeField]
    private float mfCompassHeightMeters = 0.25f;

    [Header("Lazy Horizontal Follow")]
    [Tooltip("Horizontal yaw deadzone (degrees) before the compass gently drifts in front of your new heading.")]
    [SerializeField]
    private float mfYawDeadzoneDegrees = 14f;

    [Tooltip("How smoothly the compass catches up horizontally when turning.")]
    [SerializeField]
    private float mfYawFollowSpeed = 5.5f;

    [Tooltip("Tint / opacity of the floating compass.")]
    [SerializeField]
    private Color mOTint = new Color(1f, 1f, 1f, 0.96f);

    private UWVrRig mORig;
    private GameObject mOCompassQuad;
    private Material mOCompassMaterial;
    private readonly UWArtCache<int> mOSteps = new UWArtCache<int>();
    private readonly UWVersionedTexture mOPedestal = new UWVersionedTexture();

    private float mfTargetYaw;
    private float mfCurrentYaw;
    private bool mbYawInitialized;

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        fCreateQuad();
    }

    private void OnDisable()
    {
        mbYawInitialized = false;

        if (mOCompassQuad != null)
            mOCompassQuad.SetActive(false);
    }

    private void OnDestroy()
    {
        mOSteps.ReleaseAll();
        mOPedestal.Release();

        if (mOCompassMaterial != null)
            Destroy(mOCompassMaterial);

        if (mOCompassQuad != null)
            Destroy(mOCompassQuad);
    }

    private void LateUpdate()
    {
        if (mOCompassQuad == null)
            return;

        if (!UWVrMode.IsInProgressUiActive || !UWGameRun.IsWorldRunning || UWModernUi.Session == null || UWModernUi.Data == null)
        {
            mbYawInitialized = false;

            if (mOCompassQuad.activeSelf)
                mOCompassQuad.SetActive(false);

            return;
        }

        Texture2D lOTex = fGetCurrentCompassTexture();

        if (lOTex == null)
        {
            if (mOCompassQuad.activeSelf)
                mOCompassQuad.SetActive(false);

            return;
        }

        if (!mOCompassQuad.activeSelf)
        {
            mOCompassQuad.SetActive(true);
            mbYawInitialized = false;
        }

        if (mOCompassMaterial != null)
        {
            if (mOCompassMaterial.mainTexture != lOTex)
                mOCompassMaterial.mainTexture = lOTex;

            mOCompassMaterial.color = mOTint;
        }

        fUpdateTransform(lOTex);
    }

    private Texture2D fGetCurrentCompassTexture()
    {
        IUWModernSession lOSession = UWModernUi.Session;

        if (lOSession == null || lOSession.World == null || lOSession.Art == null)
            return null;

        int liStep = ((lOSession.World.CompassStep % 16) + 16) % 16;
        UWArtStamp lOStamp = UWVersionedTexture.Colours(UWGameRun.IsSecondGame ? 1 : 0);

        if (!mOSteps.TryGet(liStep, lOStamp, out Texture2D lOTex))
        {
            lOTex = fBuildCompassOnPedestal(lOSession, liStep, lOStamp);

            if (lOTex != null)
                lOTex = mOSteps.Set(liStep, lOStamp, lOTex);
        }

        return lOTex;
    }

    private Texture2D fBuildCompassOnPedestal(IUWModernSession pOSession, int piStep, UWArtStamp pOStamp)
    {
        UWTextures lOTextures = UWModernUi.Data != null ? UWModernUi.Data.Textures : null;

        if (lOTextures == null)
            return null;

        UWCompassGeometry lOGeom = UWCompassGeometry.Of(lOTextures);
        Texture2D lOCross = pOSession.Art.Compass(piStep, lOGeom.IsFreedOnDisc);

        if (lOCross == null)
            return null;

        Texture2D lOPedestal = fEnsurePedestalTexture(lOTextures, lOGeom, pOStamp);

        if (lOPedestal == null)
        {
            lOCross.filterMode = FilterMode.Point;
            lOCross.wrapMode = TextureWrapMode.Clamp;
            return lOCross;
        }

        int liWidth = lOPedestal.width;
        int liHeight = lOPedestal.height;
        lOGeom.CrossOnDisc(lOTextures, out int liLeft, out int liTop);

        Color32[] lOPixels = lOPedestal.GetPixels32();
        Color32[] lOCrossPixels = lOCross.GetPixels32();

        // Rows are bottom-up in Texture2D: the cross's top row lies liTop rows below the pedestal's top.
        for (int liY = 0; liY < lOCross.height; liY++)
        {
            int liRow = liHeight - liTop - lOCross.height + liY;

            if (liRow < 0 || liRow >= liHeight)
                continue;

            for (int liX = 0; liX < lOCross.width; liX++)
            {
                Color32 lOPixel = lOCrossPixels[(liY * lOCross.width) + liX];
                int liCol = liLeft + liX;

                if (lOPixel.a > 0 && liCol >= 0 && liCol < liWidth)
                    lOPixels[(liRow * liWidth) + liCol] = lOPixel;
            }
        }

        Texture2D lOComposite = new Texture2D(liWidth, liHeight, TextureFormat.RGBA32, false);
        lOComposite.name = "UWVrOverheadCompass step " + piStep;
        lOComposite.filterMode = FilterMode.Point;
        lOComposite.wrapMode = TextureWrapMode.Clamp;
        lOComposite.SetPixels32(lOPixels);
        lOComposite.Apply(false, false);

        Destroy(lOCross);
        return lOComposite;
    }

    private Texture2D fEnsurePedestalTexture(UWTextures pOTextures, UWCompassGeometry pOGeom, UWArtStamp pOStamp)
    {
        if (mOPedestal.IsCurrent(pOStamp))
            return mOPedestal.Texture;

        // UW2's marble compass recess has no movement arrows; keep its outlined disc directly.
        if (!pOGeom.HasArrows)
        {
            Texture2D lOUw2Disc = UWModernHudArt.BuildCompassDisc(pOTextures, true, FilterMode.Point);

            if (lOUw2Disc != null)
            {
                lOUw2Disc.filterMode = FilterMode.Point;
                lOUw2Disc.wrapMode = TextureWrapMode.Clamp;
            }

            mOPedestal.Set(pOStamp, lOUw2Disc);
            return mOPedestal.Texture;
        }

        // UW1: start from the authentic MAIN.BYT stone pedestal without outline, strip the three
        // easy-movement arrows (left / forward / right) and their bottom protrusions, fill the
        // carved arrow areas with matching uncarved pedestal stone, then add a crisp 1px outline.
        Texture2D lORawDisc = UWModernHudArt.BuildCompassDisc(pOTextures, false, FilterMode.Point);

        if (lORawDisc == null)
            return null;

        Texture2D lOCleanPedestal = fStripArrowsFromPedestal(lORawDisc);
        Destroy(lORawDisc);

        mOPedestal.Set(pOStamp, lOCleanPedestal);
        return mOPedestal.Texture;
    }

    private static Texture2D fStripArrowsFromPedestal(Texture2D pORawDisc)
    {
        int liW = pORawDisc.width;
        int liH = pORawDisc.height;
        Color32[] lOPixels = pORawDisc.GetPixels32();

        const int liMaxDepth = 10;
        List<Color32>[] lODepthSamples = new List<Color32>[liMaxDepth];

        for (int d = 0; d < liMaxDepth; d++)
            lODepthSamples[d] = new List<Color32>(32);

        // Pass 1: Harvest genuine uncarved front-wall stone pixels from the clean bands between the arrows.
        for (int liTopY = 0; liTopY < liH; liTopY++)
        {
            int liTexY = liH - 1 - liTopY;

            for (int liX = 1; liX < liW - 1; liX++)
            {
                int liMx = liX - 1;

                if (!((liMx >= 18 && liMx <= 22) || (liMx >= 40 && liMx <= 46)))
                    continue;

                Color32 lOC = lOPixels[(liTexY * liW) + liX];

                if (lOC.a == 0 || fIsNearEasyArrow(liX, liTopY, 1))
                    continue;

                float lfRimY = fPedestalRimY(liMx);
                int liDepth = liTopY - Mathf.RoundToInt(lfRimY);

                if (liDepth >= 0 && liDepth < liMaxDepth)
                    lODepthSamples[liDepth].Add(lOC);
            }
        }

        // Ensure every depth row has stone samples (falling back to slightly darkened shallower rows).
        for (int d = 1; d < liMaxDepth; d++)
        {
            if (lODepthSamples[d].Count == 0 && lODepthSamples[d - 1].Count > 0)
            {
                foreach (Color32 lOPrev in lODepthSamples[d - 1])
                {
                    lODepthSamples[d].Add(new Color32(
                        (byte)Mathf.RoundToInt(lOPrev.r * 0.90f),
                        (byte)Mathf.RoundToInt(lOPrev.g * 0.90f),
                        (byte)Mathf.RoundToInt(lOPrev.b * 0.90f),
                        255));
                }
            }
        }

        if (lODepthSamples[0].Count == 0)
        {
            for (int d = 1; d < liMaxDepth; d++)
            {
                if (lODepthSamples[d].Count > 0)
                {
                    lODepthSamples[0].AddRange(lODepthSamples[d]);
                    break;
                }
            }
        }

        // Pass 2: Trim hanging arrow protrusions below the smooth drum base and replace carved arrow reliefs
        // with clean cylindrical front-wall granite sampled from Pass 1.
        for (int liX = 0; liX < liW; liX++)
        {
            int liMx = liX - 1;
            float lfDx = (liMx - 31f) / 31.5f;
            float lfEll = Mathf.Sqrt(Mathf.Max(0f, 1f - (lfDx * lfDx)));
            float lfRimY = fPedestalRimY(liMx);
            int liBottomY = Mathf.RoundToInt(lfRimY + 7.2f);
            float lfRimStart = Mathf.FloorToInt(lfRimY) - 2;

            // Gentle cylindrical side falloff relative to the clean gap columns (ell ~ 0.93).
            float lfShade = Mathf.Clamp(Mathf.Lerp(0.74f, 1.02f, Mathf.Pow(lfEll, 0.55f)), 0.72f, 1.04f);

            for (int liTopY = 0; liTopY < liH; liTopY++)
            {
                int liTexY = liH - 1 - liTopY;
                int liIdx = (liTexY * liW) + liX;

                if (lOPixels[liIdx].a == 0)
                    continue;

                if (liMx < 0 || liMx > 62 || liTopY > liBottomY)
                {
                    lOPixels[liIdx] = new Color32(0, 0, 0, 0);
                    continue;
                }

                if (liTopY >= lfRimStart && fIsNearEasyArrow(liX, liTopY, 1))
                {
                    int liDepth = Mathf.Clamp(liTopY - Mathf.RoundToInt(lfRimY), 0, liMaxDepth - 1);
                    List<Color32> lOSamples = lODepthSamples[liDepth];

                    if (lOSamples.Count > 0)
                    {
                        int liHash = Mathf.Abs((liMx * 73) ^ (liTopY * 151) ^ (liMx * liTopY * 17)) % lOSamples.Count;
                        Color32 lOSrc = lOSamples[liHash];

                        // Subtle dark lip on the bottom-most row of the stone drum.
                        float lfRowShade = liTopY == liBottomY ? lfShade * 0.78f : lfShade;

                        lOPixels[liIdx] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(lOSrc.r * lfRowShade), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(lOSrc.g * lfRowShade), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(lOSrc.b * lfRowShade), 0, 255),
                            255);
                    }
                }
            }
        }

        // Pass 3: Crisp 1-pixel black outline around the cleaned stone pedestal (matching UWCompassDiscBuilder).
        Color32[] lOShape = (Color32[])lOPixels.Clone();

        for (int liY = 0; liY < liH; liY++)
        {
            for (int liX = 0; liX < liW; liX++)
            {
                int liIdx = (liY * liW) + liX;

                if (lOShape[liIdx].a != 0)
                    continue;

                bool lbTouches = false;

                for (int dy = -1; dy <= 1 && !lbTouches; dy++)
                {
                    int liNy = liY + dy;

                    if (liNy < 0 || liNy >= liH)
                        continue;

                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int liNx = liX + dx;

                        if (liNx >= 0 && liNx < liW && lOShape[(liNy * liW) + liNx].a != 0)
                        {
                            lbTouches = true;
                            break;
                        }
                    }
                }

                if (lbTouches)
                    lOPixels[liIdx] = new Color32(0, 0, 0, 255);
            }
        }

        Texture2D lOOut = new Texture2D(liW, liH, TextureFormat.RGBA32, false);
        lOOut.name = "UWVrCompassPedestalNoArrows";
        lOOut.filterMode = FilterMode.Point;
        lOOut.wrapMode = TextureWrapMode.Clamp;
        lOOut.SetPixels32(lOPixels);
        lOOut.Apply(false, false);
        return lOOut;
    }

    private static float fPedestalRimY(int piMaskX)
    {
        float lfDx = (piMaskX - 31f) / 31.5f;
        float lfEll = Mathf.Sqrt(Mathf.Max(0f, 1f - (lfDx * lfDx)));
        return 16.5f + (9.0f * lfEll);
    }

    private static bool fIsNearEasyArrow(int piPaddedX, int piTopY, int piMargin)
    {
        int liBaseX = UWCompassDiscBuilder.CompassDiscX + piPaddedX;
        int liBaseY = UWClassicLayout.Screen.Height - 1 - (UWCompassDiscBuilder.CompassDiscY + piTopY);

        for (int i = 0; i < UWClickRules.EasyArrows.Length; i++)
        {
            UWClickRules.Area lOArea = UWClickRules.EasyArrows[i];

            for (int dy = -piMargin; dy <= piMargin; dy++)
            {
                for (int dx = -piMargin; dx <= piMargin; dx++)
                {
                    if (lOArea.Contains(liBaseX + dx, liBaseY + dy))
                        return true;
                }
            }
        }

        return false;
    }

    private void fUpdateTransform(Texture2D pOTexture)
    {
        Camera lOCam = mORig != null && mORig.XrCamera != null ? mORig.XrCamera : Camera.main;

        if (lOCam == null)
            return;

        Transform lOEye = lOCam.transform;
        float lfScale = mORig != null ? mORig.UnitsPerMeter : 25f;

        // Project gaze onto XZ so looking straight up at the compass never wobbles horizontal yaw.
        Vector3 lOFlatForward = new Vector3(lOEye.forward.x, 0f, lOEye.forward.z);
        bool lbHasHorizontalGaze = lOFlatForward.sqrMagnitude > 0.08f;

        if (lbHasHorizontalGaze)
        {
            float lfEyeYaw = Mathf.Atan2(lOFlatForward.x, lOFlatForward.z) * Mathf.Rad2Deg;

            if (!mbYawInitialized)
            {
                mfTargetYaw = lfEyeYaw;
                mfCurrentYaw = lfEyeYaw;
                mbYawInitialized = true;
            }
            else if (Mathf.Abs(Mathf.DeltaAngle(mfTargetYaw, lfEyeYaw)) > mfYawDeadzoneDegrees)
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
        mfCurrentYaw = Mathf.LerpAngle(mfCurrentYaw, mfTargetYaw, 1f - Mathf.Exp(-mfYawFollowSpeed * lfDt));

        Quaternion lOYawRot = Quaternion.Euler(0f, mfCurrentYaw, 0f);
        Vector3 lOForward = lOYawRot * Vector3.forward;

        Vector3 lOAnchorPos = lOEye.position
            + (lOForward * (mfDistanceMeters * lfScale))
            + (Vector3.up * (mfHeightAboveEyesMeters * lfScale));

        mOCompassQuad.transform.position = lOAnchorPos;

        // Tilt gently downward toward the player's eyes so the quad sits perpendicular to upward sightlines.
        Vector3 lOFromEye = lOAnchorPos - lOEye.position;
        mOCompassQuad.transform.rotation = lOFromEye.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(lOFromEye, Vector3.up)
            : lOYawRot;

        float lfAspect = (pOTexture.width * UWModernHudArt.PixelAspectX) / Mathf.Max(1f, pOTexture.height);
        float lfHeight = mfCompassHeightMeters * lfScale;
        float lfWidth = lfHeight * lfAspect;
        mOCompassQuad.transform.localScale = new Vector3(lfWidth, lfHeight, 1f);
    }

    private void fCreateQuad()
    {
        mOCompassQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        mOCompassQuad.name = "UW VR Overhead Compass";
        mOCompassQuad.layer = 0;

        Collider lOCol = mOCompassQuad.GetComponent<Collider>();

        if (lOCol != null)
            Destroy(lOCol);

        MeshRenderer lORenderer = mOCompassQuad.GetComponent<MeshRenderer>();
        lORenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lORenderer.receiveShadows = false;

        Shader lOShader = (mORig != null && mORig.VrUiQuadShader != null)
            ? mORig.VrUiQuadShader
            : Shader.Find("UW/VrUiQuad");

        if (lOShader == null)
            lOShader = Shader.Find("Unlit/Transparent");

        mOCompassMaterial = new Material(lOShader);
        mOCompassMaterial.name = "UWVrOverheadCompassMat";
        mOCompassMaterial.color = mOTint;
        mOCompassMaterial.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
        mOCompassMaterial.renderQueue = 3995;
        lORenderer.sharedMaterial = mOCompassMaterial;

        mOCompassQuad.SetActive(false);
    }
}
