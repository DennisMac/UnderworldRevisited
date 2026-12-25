using UnityEngine;

/// <summary>
/// Lightweight, stereo-safe VR comfort vignette (tunnel vision) that gently darkens the outer
/// periphery during artificial locomotion and smooth turning to reduce motion sickness.
///
/// Renders via the already-serialized stereo-compatible UW/VrUiQuad shader on a single quad
/// parented to the XR camera at a far local distance (10 m) with ZTest Always so stereo parallax
/// is negligible (&lt;0.2 deg), URP post-processing is untouched (safe for Quest 3 72/90 Hz), and
/// rendering is disabled completely when standing still or turned Off.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 40)]
public sealed class UWVrComfortVignette : MonoBehaviour
{
    private const float QuadDistanceMeters = 10f;
    private const float QuadExtentMeters = 64f;
    private const float FadeInSpeed = 10f;
    private const float FadeOutSpeed = 5.5f;
    private const float PreviewDurationSeconds = 1.25f;
    private const int TextureSize = 128;

    private UWVrRig mORig;
    private GameObject mOQuadGo;
    private MeshRenderer mORenderer;
    private Material mOMaterial;
    private Texture2D mOTexture;
    private float mfCurrentIntensity;
    private UWVrSettings.VignetteStrengthEnum meLastStrength;
    private float mfPreviewUntil;

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        meLastStrength = UWVrSettings.VignetteStrength;
        fCreateQuad();
    }

    private void OnDestroy()
    {
        if (mOQuadGo != null)
            Destroy(mOQuadGo);

        if (mOMaterial != null)
            Destroy(mOMaterial);

        if (mOTexture != null)
            Destroy(mOTexture);
    }

    private void LateUpdate()
    {
        if (mOQuadGo == null || mORenderer == null || mOMaterial == null)
            return;

        fEnsureParentedToCamera();

        UWVrSettings.VignetteStrengthEnum leStrength = UWVrSettings.VignetteStrength;

        // Briefly preview the chosen tunnel strength when the player changes the setting.
        if (leStrength != meLastStrength)
        {
            meLastStrength = leStrength;
            mfPreviewUntil = leStrength != UWVrSettings.VignetteStrengthEnum.Off
                ? (Time.unscaledTime + PreviewDurationSeconds)
                : 0f;
        }

        if (leStrength == UWVrSettings.VignetteStrengthEnum.Off)
        {
            mfCurrentIntensity = 0f;

            if (mORenderer.enabled)
                mORenderer.enabled = false;

            return;
        }

        bool lbPreviewing = Time.unscaledTime < mfPreviewUntil;
        float lfMotion = (UWGameRun.IsWorldRunning && UWVrMode.Input != null)
            ? UWVrMode.Input.ComfortMotionIntensity
            : 0f;
        float lfTarget = lbPreviewing ? Mathf.Max(lfMotion, 1f) : lfMotion;
        float lfRate = lfTarget > mfCurrentIntensity ? FadeInSpeed : FadeOutSpeed;
        mfCurrentIntensity = Mathf.MoveTowards(mfCurrentIntensity, lfTarget, lfRate * Time.unscaledDeltaTime);

        if (mfCurrentIntensity < 0.004f)
        {
            if (mORenderer.enabled)
                mORenderer.enabled = false;

            return;
        }

        fGetStrengthParams(leStrength, out float lfMaxAlpha, out float lfUvTile);

        // Smoothly close the iris from wide (1.4x) to target aperture as motion ramps up.
        float lfTile = Mathf.Lerp(1.4f, lfUvTile, mfCurrentIntensity);
        float lfOffset = 0.5f - (0.5f * lfTile);
        mOMaterial.SetTextureScale("_MainTex", new Vector2(lfTile, lfTile));
        mOMaterial.SetTextureOffset("_MainTex", new Vector2(lfOffset, lfOffset));
        mOMaterial.SetColor("_Color", new Color(0f, 0f, 0f, lfMaxAlpha * mfCurrentIntensity));

        if (!mORenderer.enabled)
            mORenderer.enabled = true;
    }

    private static void fGetStrengthParams(UWVrSettings.VignetteStrengthEnum peStrength, out float pfMaxAlpha, out float pfUvTile)
    {
        // With QuadDistanceMeters=10, QuadExtentMeters=64, and texture inner/outer=0.20/0.48:
        //   inner half-angle = atan(1.28 / tile), outer half-angle = atan(3.072 / tile).
        //   Light  (2.4): clear 28 deg (56 deg dia), dark by 52 deg, 72% opacity.
        //   Medium (3.4): clear 21 deg (41 deg dia), dark by 42 deg, 90% opacity.
        //   Strong (4.8): clear 15 deg (30 deg dia), dark by 33 deg, 97% opacity.
        switch (peStrength)
        {
            case UWVrSettings.VignetteStrengthEnum.Light:
                pfMaxAlpha = 0.72f;
                pfUvTile = 2.4f;
                return;
            case UWVrSettings.VignetteStrengthEnum.Medium:
                pfMaxAlpha = 0.90f;
                pfUvTile = 3.4f;
                return;
            case UWVrSettings.VignetteStrengthEnum.Strong:
                pfMaxAlpha = 0.97f;
                pfUvTile = 4.8f;
                return;
            default:
                pfMaxAlpha = 0f;
                pfUvTile = 1f;
                return;
        }
    }

    private void fCreateQuad()
    {
        Shader lOShader = (mORig != null && mORig.VrUiQuadShader != null)
            ? mORig.VrUiQuadShader
            : Shader.Find("UW/VrUiQuad");

        if (lOShader == null)
            lOShader = Shader.Find("Universal Render Pipeline/Unlit");

        if (lOShader == null)
            return;

        mOTexture = fBuildVignetteTexture();

        mOMaterial = new Material(lOShader);
        mOMaterial.name = "UWVrComfortVignetteMat";
        mOMaterial.SetTexture("_MainTex", mOTexture);
        mOMaterial.SetColor("_Color", new Color(0f, 0f, 0f, 0f));

        if (mOMaterial.HasProperty("_ZTest"))
            mOMaterial.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);

        // Render above dungeon world geometry but below VR overlay HUD (4000) and laser (4010).
        mOMaterial.renderQueue = 3985;

        mOQuadGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
        mOQuadGo.name = "UW VR Comfort Vignette";
        mOQuadGo.layer = 0;

        Collider lOCol = mOQuadGo.GetComponent<Collider>();

        if (lOCol != null)
            Destroy(lOCol);

        mORenderer = mOQuadGo.GetComponent<MeshRenderer>();
        mORenderer.sharedMaterial = mOMaterial;
        mORenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mORenderer.receiveShadows = false;
        mORenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        mORenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        mORenderer.enabled = false;

        fEnsureParentedToCamera();
    }

    private void fEnsureParentedToCamera()
    {
        if (mOQuadGo == null)
            return;

        Camera lOCam = (mORig != null && mORig.XrCamera != null) ? mORig.XrCamera : Camera.main;

        if (lOCam == null)
            return;

        if (mOQuadGo.transform.parent != lOCam.transform)
        {
            mOQuadGo.transform.SetParent(lOCam.transform, false);
            mOQuadGo.transform.localPosition = new Vector3(0f, 0f, QuadDistanceMeters);
            mOQuadGo.transform.localRotation = Quaternion.identity;
            mOQuadGo.transform.localScale = new Vector3(QuadExtentMeters, QuadExtentMeters, 1f);
        }
    }

    /// <summary>
    /// Procedural radial alpha mask (transparent center smoothly feathering to opaque edge).
    /// Clamped wrap mode ensures the outer border remains smoothly darkened at any UV tiling scale.
    /// </summary>
    private static Texture2D fBuildVignetteTexture()
    {
        Texture2D lOTex = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false);
        lOTex.name = "UWVrVignetteMask";
        lOTex.wrapMode = TextureWrapMode.Clamp;
        lOTex.filterMode = FilterMode.Bilinear;

        Color32[] lOPixels = new Color32[TextureSize * TextureSize];
        const float lfInner = 0.20f;
        const float lfOuter = 0.48f;

        for (int liY = 0; liY < TextureSize; liY++)
        {
            float lfV = ((liY + 0.5f) / TextureSize) - 0.5f;

            for (int liX = 0; liX < TextureSize; liX++)
            {
                float lfU = ((liX + 0.5f) / TextureSize) - 0.5f;
                float lfDist = Mathf.Sqrt((lfU * lfU) + (lfV * lfV));
                float lfT = Mathf.Clamp01((lfDist - lfInner) / (lfOuter - lfInner));
                // Smoothstep curve for soft, comfortable feathering.
                float lfAlpha = lfT * lfT * (3f - (2f * lfT));
                byte lbA = (byte)Mathf.RoundToInt(lfAlpha * 255f);
                lOPixels[(liY * TextureSize) + liX] = new Color32(255, 255, 255, lbA);
            }
        }

        lOTex.SetPixels32(lOPixels);
        lOTex.Apply(false, true);
        return lOTex;
    }
}
