using UnityEngine;
using UWDataImport.UWData;

/// <summary>
/// Diegetic HMD-centered VR combat reticle and charge indicator (acts as a spatial Power Gem +
/// ranged aim sight when Combat Mode is active in VR, even while the floating HUD quad is hidden).
///
/// Automatically adjusts its stereo depth to sit slightly in front of whatever enemy or surface lies
/// along the HMD gaze ray (preserving constant angular size) to eliminate stereo double-vision.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 15)]
public sealed class UWVrCombatReticle : MonoBehaviour
{
    [Tooltip("Default stereo depth in meters when looking down an open corridor.")]
    [SerializeField]
    private float mfDefaultDistanceMeters = 2.0f;

    [Tooltip("Minimum stereo depth in meters so close enemies never push the reticle into the near clip plane.")]
    [SerializeField]
    private float mfMinDistanceMeters = 0.65f;

    [Tooltip("Angular size of the reticle (diameter / distance).")]
    [SerializeField]
    private float mfAngularSize = 0.032f;

    private UWVrRig mORig;
    private GameObject mOReticleQuad;
    private Material mOReticleMaterial;
    private Texture2D mODotTexture;
    private Texture2D mOCrossTexture;

    private float mfSmoothedDistMeters = 2.0f;

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        fBuildReticle();
    }

    private void OnDisable()
    {
        if (mOReticleQuad != null)
            mOReticleQuad.SetActive(false);
    }

    private void OnDestroy()
    {
        if (mOReticleQuad != null)
            Destroy(mOReticleQuad);

        if (mOReticleMaterial != null)
            Destroy(mOReticleMaterial);

        if (mODotTexture != null)
            Destroy(mODotTexture);

        if (mOCrossTexture != null)
            Destroy(mOCrossTexture);
    }

    private void LateUpdate()
    {
        if (mOReticleQuad == null)
            return;

        bool lbShow = UWVrMode.IsCombatModeActive && !UWVrMode.IsLaserOverUi;

        if (!lbShow || !UWVrMode.TryGetHmdAimRay(out Ray lOHmdRay))
        {
            if (mOReticleQuad.activeSelf)
                mOReticleQuad.SetActive(false);

            return;
        }

        if (!mOReticleQuad.activeSelf)
            mOReticleQuad.SetActive(true);

        float lfScale = mORig != null ? mORig.UnitsPerMeter : 25f;
        float lfTargetMeters = mfDefaultDistanceMeters;

        // Place reticle cleanly in front of the aimed creature/wall to prevent stereo convergence conflict.
        UWWorldPicker.Measurement lOPick = UWWorldPicker.Measure(lOHmdRay, mfDefaultDistanceMeters * lfScale);

        if (lOPick.HasFrontmost)
        {
            float lfHitMeters = lOPick.FrontmostHit.Distance / lfScale;
            lfTargetMeters = Mathf.Clamp(lfHitMeters - 0.12f, mfMinDistanceMeters, mfDefaultDistanceMeters);
        }

        float lfDt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        mfSmoothedDistMeters = Mathf.Lerp(mfSmoothedDistMeters, lfTargetMeters, 1f - Mathf.Exp(-18f * lfDt));

        float lfDistUnits = mfSmoothedDistMeters * lfScale;
        mOReticleQuad.transform.position = lOHmdRay.origin + (lOHmdRay.direction * lfDistUnits);

        Camera lOCam = mORig != null && mORig.XrCamera != null ? mORig.XrCamera : Camera.main;
        mOReticleQuad.transform.rotation = lOCam != null
            ? lOCam.transform.rotation
            : Quaternion.LookRotation(lOHmdRay.direction, Vector3.up);

        fReadCombatFeedback(out bool lbAttacking, out bool lbWindupDone, out float lfCharge, out bool lbRanged, out bool lbRangedReady);

        // Choose crosshair texture for ranged aiming vs crisp dot+ring for melee.
        Texture2D lOTex = lbRanged ? mOCrossTexture : mODotTexture;

        if (mOReticleMaterial != null)
        {
            if (mOReticleMaterial.mainTexture != lOTex)
                mOReticleMaterial.mainTexture = lOTex;

            mOReticleMaterial.color = fComputeReticleColor(lbAttacking, lbWindupDone, lfCharge, lbRanged, lbRangedReady);
        }

        // Subtle pulse scale as charge builds or ranged lock engages.
        float lfSizeScale = 1f;

        if (lbRangedReady)
            lfSizeScale = 1.18f;
        else if (lbAttacking && lbWindupDone)
            lfSizeScale = Mathf.Lerp(0.95f, 1.25f, lfCharge);
        else if (lbAttacking)
            lfSizeScale = 0.85f;

        float lfSizeUnits = lfDistUnits * mfAngularSize * lfSizeScale;
        mOReticleQuad.transform.localScale = new Vector3(lfSizeUnits, lfSizeUnits, 1f);
    }

    private static Color fComputeReticleColor(bool pbAttacking, bool pbWindupDone, float pfCharge, bool pbRanged, bool pbRangedReady)
    {
        if (pbRanged)
        {
            if (pbRangedReady)
                return new Color(0.30f, 1.0f, 0.42f, 0.95f);

            if (pbAttacking)
                return new Color(1.0f, 0.72f, 0.25f, 0.80f);

            return new Color(0.92f, 0.90f, 0.82f, 0.62f);
        }

        if (!pbAttacking)
            return new Color(0.92f, 0.88f, 0.78f, 0.52f);

        if (!pbWindupDone)
            return new Color(0.82f, 0.22f, 0.18f, 0.75f);

        // Mirror Underworld's Power Gem ramp: crimson -> amber/orange -> bright green at max charge.
        if (pfCharge < 0.5f)
            return Color.Lerp(new Color(0.95f, 0.24f, 0.16f, 0.88f), new Color(1.0f, 0.66f, 0.14f, 0.92f), pfCharge * 2f);

        return Color.Lerp(new Color(1.0f, 0.66f, 0.14f, 0.92f), new Color(0.24f, 1.0f, 0.36f, 0.98f), (pfCharge - 0.5f) * 2f);
    }

    private static void fReadCombatFeedback(
        out bool pbAttacking,
        out bool pbWindupDone,
        out float pfCharge,
        out bool pbRanged,
        out bool pbRangedReady)
    {
        pbAttacking = false;
        pbWindupDone = false;
        pfCharge = 0f;
        pbRanged = false;
        pbRangedReady = false;

        if (UWGameRun.IsSecondGame)
        {
            UWAttackUw2 lOAttack = UWAttackUw2.Current;
            UWGameScreenUw2 lOScreen = UWGameScreenUw2.Current;

            if (lOScreen != null && lOScreen.Inventory != null)
            {
                UWObject lOWeapon = lOScreen.Inventory.GetEquipped(lOScreen.Inventory.MainHandSlot);
                int liId = lOWeapon != null ? lOWeapon.ID : -1;
                pbRanged = liId == 0x18 || liId == 0x19 || liId == 0x1A || liId == 0x1F;
            }

            if (lOAttack != null)
            {
                pbAttacking = lOAttack.IsAttacking;
                pbWindupDone = lOAttack.IsChargingHold || lOAttack.IsAiming;
                pfCharge = lOAttack.AttackCharge;
                pbRangedReady = lOAttack.IsAiming;
            }

            return;
        }

        Interaction lOInteraction = UWScene.Interaction;
        UWCharacter lOCharacter = UWScene.Character;

        if (lOInteraction == null)
            return;

        pbAttacking = lOInteraction.IsAttacking;
        pfCharge = lOInteraction.AttackCharge;
        pbRangedReady = lOInteraction.IsRangedTargeting;

        if (lOCharacter != null && lOCharacter.Weapon != null)
        {
            pbRanged = lOCharacter.Weapon.HasRangedWeapon;
            pbWindupDone = lOCharacter.Weapon.IsWindupComplete;
        }
    }

    private void fBuildReticle()
    {
        mODotTexture = fCreateReticleTexture(false);
        mOCrossTexture = fCreateReticleTexture(true);

        mOReticleQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        mOReticleQuad.name = "UW VR Combat Reticle";
        mOReticleQuad.layer = 0;

        Collider lOCol = mOReticleQuad.GetComponent<Collider>();

        if (lOCol != null)
            Destroy(lOCol);

        MeshRenderer lORenderer = mOReticleQuad.GetComponent<MeshRenderer>();
        lORenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lORenderer.receiveShadows = false;

        Shader lOShader = (mORig != null && mORig.VrUiQuadShader != null)
            ? mORig.VrUiQuadShader
            : Shader.Find("UW/VrUiQuad");

        if (lOShader == null)
            lOShader = Shader.Find("Sprites/Default");

        mOReticleMaterial = new Material(lOShader);
        mOReticleMaterial.mainTexture = mODotTexture;
        mOReticleMaterial.color = new Color(0.92f, 0.88f, 0.78f, 0.55f);
        mOReticleMaterial.renderQueue = 4005;
        lORenderer.sharedMaterial = mOReticleMaterial;

        mOReticleQuad.SetActive(false);
    }

    /// <summary>Builds crisp 32x32 pixel-art reticle textures (melee dot+ring and ranged crosshair).</summary>
    private static Texture2D fCreateReticleTexture(bool pbCrosshair)
    {
        const int liSize = 32;
        Texture2D lOTex = new Texture2D(liSize, liSize, TextureFormat.RGBA32, false);
        lOTex.name = pbCrosshair ? "UWVrReticleCross" : "UWVrReticleDot";
        lOTex.filterMode = FilterMode.Point;
        lOTex.wrapMode = TextureWrapMode.Clamp;

        Color32[] lOPixels = new Color32[liSize * liSize];
        float lfMid = (liSize - 1) * 0.5f;

        for (int y = 0; y < liSize; y++)
        {
            for (int x = 0; x < liSize; x++)
            {
                float lfDx = x - lfMid;
                float lfDy = y - lfMid;
                float lfDist = Mathf.Sqrt((lfDx * lfDx) + (lfDy * lfDy));

                bool lbCore = lfDist <= 2.1f;
                bool lbRing = !pbCrosshair && lfDist >= 9.2f && lfDist <= 11.4f;
                bool lbCross = pbCrosshair
                    && ((Mathf.Abs(lfDx) <= 1.2f && Mathf.Abs(lfDy) >= 4.5f && Mathf.Abs(lfDy) <= 12.5f)
                        || (Mathf.Abs(lfDy) <= 1.2f && Mathf.Abs(lfDx) >= 4.5f && Mathf.Abs(lfDx) <= 12.5f));

                if (lbCore)
                    lOPixels[(y * liSize) + x] = new Color32(255, 255, 255, 255);
                else if (lbRing || lbCross)
                    lOPixels[(y * liSize) + x] = new Color32(255, 255, 255, 220);
                else
                    lOPixels[(y * liSize) + x] = new Color32(0, 0, 0, 0);
            }
        }

        lOTex.SetPixels32(lOPixels);
        lOTex.Apply(false, false);
        return lOTex;
    }
}
