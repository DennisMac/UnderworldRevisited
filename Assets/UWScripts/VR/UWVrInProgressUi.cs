using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Hosts the new in-progress VR UI state (toggled via Left X / F8 alongside Original Overlay and Blank)
/// and displays a brief diegetic mode-switch toast so the player always knows which UI state is active.
///
/// New VR-native UI widgets can parent under <see cref="InProgressRoot"/> or gate on
/// <see cref="UWVrMode.IsInProgressUiActive"/> while keeping the original 2D overlay intact as a fallback.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 25)]
public sealed class UWVrInProgressUi : MonoBehaviour
{
    [Header("Mode Switch Toast")]
    [Tooltip("How long the mode-switch toast stays fully visible (seconds).")]
    [SerializeField]
    private float mfToastHoldSeconds = 1.35f;

    [Tooltip("Fade-out duration after the hold period (seconds).")]
    [SerializeField]
    private float mfToastFadeSeconds = 0.35f;

    [Tooltip("Distance of the mode-switch toast from the HMD (meters).")]
    [SerializeField]
    private float mfToastDistanceMeters = 1.45f;

    [Tooltip("Vertical offset of the mode-switch toast relative to gaze center (meters).")]
    [SerializeField]
    private float mfToastVerticalOffsetMeters = -0.22f;

    private UWVrRig mORig;
    private UWVrUiRig mOUiRig;
    private GameObject mOInProgressRoot;

    private GameObject mOToastCanvasGo;
    private CanvasGroup mOToastGroup;
    private Image mOToastBorder;
    private Text mOToastLabel;
    private Text mOToastHint;
    private Font mOFont;
    private Material mOOverlayMaterial;

    private float mfToastShownAt = -100f;
    private bool mbToastVisible;

    private const float ToastWidth = 360f;
    private const float ToastHeight = 82f;
    private const float ToastScalePerMeter = 0.00072f;

    /// <summary>Root GameObject activated only while the InProgress VR UI state is active during gameplay.</summary>
    public Transform InProgressRoot => mOInProgressRoot != null ? mOInProgressRoot.transform : null;

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        mOUiRig = GetComponent<UWVrUiRig>();

        mOInProgressRoot = new GameObject("UW VR In-Progress UI Root");
        mOInProgressRoot.layer = 0;
        mOInProgressRoot.SetActive(false);

        fBuildToastCanvas();
    }

    private void OnEnable()
    {
        if (mOUiRig == null)
            mOUiRig = GetComponent<UWVrUiRig>() ?? UWVrMode.UiRig;

        if (mOUiRig != null)
            mOUiRig.OnUiModeChanged += fOnUiModeChanged;
    }

    private void OnDisable()
    {
        if (mOUiRig != null)
            mOUiRig.OnUiModeChanged -= fOnUiModeChanged;

        if (mOInProgressRoot != null)
            mOInProgressRoot.SetActive(false);

        fHideToast();
    }

    private void OnDestroy()
    {
        if (mOUiRig != null)
            mOUiRig.OnUiModeChanged -= fOnUiModeChanged;

        if (mOInProgressRoot != null)
            Destroy(mOInProgressRoot);

        if (mOToastCanvasGo != null)
            Destroy(mOToastCanvasGo);

        if (mOOverlayMaterial != null)
            Destroy(mOOverlayMaterial);
    }

    private void LateUpdate()
    {
        if (mOUiRig == null && UWVrMode.UiRig != null)
        {
            mOUiRig = UWVrMode.UiRig;
            mOUiRig.OnUiModeChanged += fOnUiModeChanged;
        }

        if (mOInProgressRoot != null)
        {
            bool lbActive = UWVrMode.IsInProgressUiActive;

            if (mOInProgressRoot.activeSelf != lbActive)
                mOInProgressRoot.SetActive(lbActive);
        }

        fUpdateToast();
    }

    private void fOnUiModeChanged(UWVrUiRig.UiModeEnum peMode)
    {
        fEnsureGameFont();

        Color lOAccent = fAccentColor(peMode);

        if (mOToastLabel != null)
        {
            mOToastLabel.text = "UI: " + UWVrUiRig.GetUiModeLabel(peMode);
            mOToastLabel.color = lOAccent;
        }

        if (mOToastHint != null)
            mOToastHint.text = fHintText(peMode);

        if (mOToastBorder != null)
            mOToastBorder.color = new Color(lOAccent.r, lOAccent.g, lOAccent.b, 0.65f);

        mfToastShownAt = Time.unscaledTime;
        mbToastVisible = true;

        if (mOToastGroup != null)
            mOToastGroup.alpha = 1f;

        if (mOToastCanvasGo != null && !mOToastCanvasGo.activeSelf)
            mOToastCanvasGo.SetActive(true);

        fPositionToast();
    }

    private void fUpdateToast()
    {
        if (!mbToastVisible || mOToastCanvasGo == null)
            return;

        float lfElapsed = Time.unscaledTime - mfToastShownAt;
        float lfTotal = mfToastHoldSeconds + mfToastFadeSeconds;

        if (lfElapsed >= lfTotal)
        {
            fHideToast();
            return;
        }

        if (mOToastGroup != null)
        {
            float lfAlpha = lfElapsed <= mfToastHoldSeconds
                ? 1f
                : 1f - Mathf.Clamp01((lfElapsed - mfToastHoldSeconds) / Mathf.Max(0.01f, mfToastFadeSeconds));
            mOToastGroup.alpha = lfAlpha;
        }

        fPositionToast();
    }

    private void fHideToast()
    {
        mbToastVisible = false;

        if (mOToastCanvasGo != null && mOToastCanvasGo.activeSelf)
            mOToastCanvasGo.SetActive(false);
    }

    private void fPositionToast()
    {
        Camera lOCam = mORig != null && mORig.XrCamera != null ? mORig.XrCamera : Camera.main;

        if (lOCam == null || mOToastCanvasGo == null)
            return;

        float lfScale = mORig != null ? mORig.UnitsPerMeter : 25f;
        float lfDistUnits = mfToastDistanceMeters * lfScale;

        Vector3 lOForward = lOCam.transform.forward;
        Vector3 lOUp = lOCam.transform.up;

        mOToastCanvasGo.transform.position = lOCam.transform.position
            + (lOForward * lfDistUnits)
            + (lOUp * (mfToastVerticalOffsetMeters * lfScale));
        mOToastCanvasGo.transform.rotation = lOCam.transform.rotation;
        mOToastCanvasGo.transform.localScale = Vector3.one * (lfDistUnits * ToastScalePerMeter);
    }

    private static Color fAccentColor(UWVrUiRig.UiModeEnum peMode)
    {
        switch (peMode)
        {
            case UWVrUiRig.UiModeEnum.OriginalOverlay:
                return new Color(0.96f, 0.86f, 0.56f, 1f);
            case UWVrUiRig.UiModeEnum.InProgress:
                return new Color(0.45f, 0.90f, 1f, 1f);
            default:
                return new Color(0.82f, 0.82f, 0.84f, 1f);
        }
    }

    private static string fHintText(UWVrUiRig.UiModeEnum peMode)
    {
        switch (peMode)
        {
            case UWVrUiRig.UiModeEnum.OriginalOverlay:
                return "Classic floating HUD  ·  [X / F8] Next";
            case UWVrUiRig.UiModeEnum.InProgress:
                return "New VR UI workspace  ·  [X / F8] Next";
            default:
                return "HUD hidden  ·  [X / F8] Next";
        }
    }

    private void fEnsureGameFont()
    {
        Font lOGameFont = UWInterfaceFont.ModernOrInterface;

        if (lOGameFont == null || lOGameFont == mOFont)
            return;

        mOFont = lOGameFont;

        if (mOToastLabel != null)
            mOToastLabel.font = mOFont;

        if (mOToastHint != null)
            mOToastHint.font = mOFont;
    }

    private void fBuildToastCanvas()
    {
        mOFont = UWInterfaceFont.ModernOrInterface;

        if (mOFont == null)
            mOFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        mOToastCanvasGo = new GameObject("UW VR UI Mode Toast");
        mOToastCanvasGo.layer = 0;

        mOOverlayMaterial = new Material(Graphic.defaultGraphicMaterial);
        mOOverlayMaterial.name = "UWVrUiModeToastOverlayMat";
        mOOverlayMaterial.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        mOOverlayMaterial.renderQueue = 4012;

        Canvas lOCanvas = mOToastCanvasGo.AddComponent<Canvas>();
        lOCanvas.renderMode = RenderMode.WorldSpace;
        lOCanvas.sortingOrder = 60;

        mOToastGroup = mOToastCanvasGo.AddComponent<CanvasGroup>();
        mOToastGroup.interactable = false;
        mOToastGroup.blocksRaycasts = false;

        RectTransform lOCanvasRect = (RectTransform)mOToastCanvasGo.transform;
        lOCanvasRect.sizeDelta = new Vector2(ToastWidth, ToastHeight);

        GameObject lOBorderGo = new GameObject("Border");
        lOBorderGo.layer = 0;
        lOBorderGo.transform.SetParent(mOToastCanvasGo.transform, false);
        mOToastBorder = lOBorderGo.AddComponent<Image>();
        mOToastBorder.material = mOOverlayMaterial;
        mOToastBorder.color = new Color(0.96f, 0.86f, 0.56f, 0.65f);
        mOToastBorder.raycastTarget = false;
        fStretchFull(mOToastBorder.rectTransform);

        GameObject lOBgGo = new GameObject("Background");
        lOBgGo.layer = 0;
        lOBgGo.transform.SetParent(lOBorderGo.transform, false);
        Image lOBg = lOBgGo.AddComponent<Image>();
        lOBg.material = mOOverlayMaterial;
        lOBg.color = new Color(0.06f, 0.05f, 0.05f, 0.88f);
        lOBg.raycastTarget = false;
        lOBg.rectTransform.anchorMin = Vector2.zero;
        lOBg.rectTransform.anchorMax = Vector2.one;
        lOBg.rectTransform.offsetMin = new Vector2(3f, 3f);
        lOBg.rectTransform.offsetMax = new Vector2(-3f, -3f);

        GameObject lOLabelGo = new GameObject("ModeLabel");
        lOLabelGo.layer = 0;
        lOLabelGo.transform.SetParent(lOBgGo.transform, false);
        mOToastLabel = lOLabelGo.AddComponent<Text>();
        mOToastLabel.material = mOOverlayMaterial;
        mOToastLabel.font = mOFont;
        mOToastLabel.fontSize = 28;
        mOToastLabel.fontStyle = FontStyle.Bold;
        mOToastLabel.alignment = TextAnchor.MiddleCenter;
        mOToastLabel.color = new Color(0.96f, 0.86f, 0.56f, 1f);
        mOToastLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
        mOToastLabel.verticalOverflow = VerticalWrapMode.Overflow;
        mOToastLabel.raycastTarget = false;
        RectTransform lOLabelRect = mOToastLabel.rectTransform;
        lOLabelRect.anchorMin = new Vector2(0.04f, 0.44f);
        lOLabelRect.anchorMax = new Vector2(0.96f, 0.94f);
        lOLabelRect.offsetMin = Vector2.zero;
        lOLabelRect.offsetMax = Vector2.zero;

        GameObject lOHintGo = new GameObject("ModeHint");
        lOHintGo.layer = 0;
        lOHintGo.transform.SetParent(lOBgGo.transform, false);
        mOToastHint = lOHintGo.AddComponent<Text>();
        mOToastHint.material = mOOverlayMaterial;
        mOToastHint.font = mOFont;
        mOToastHint.fontSize = 18;
        mOToastHint.alignment = TextAnchor.MiddleCenter;
        mOToastHint.color = new Color(0.84f, 0.82f, 0.76f, 0.92f);
        mOToastHint.horizontalOverflow = HorizontalWrapMode.Overflow;
        mOToastHint.verticalOverflow = VerticalWrapMode.Overflow;
        mOToastHint.raycastTarget = false;
        RectTransform lOHintRect = mOToastHint.rectTransform;
        lOHintRect.anchorMin = new Vector2(0.04f, 0.08f);
        lOHintRect.anchorMax = new Vector2(0.96f, 0.46f);
        lOHintRect.offsetMin = Vector2.zero;
        lOHintRect.offsetMax = Vector2.zero;

        mOToastCanvasGo.SetActive(false);
    }

    private static void fStretchFull(RectTransform pORect)
    {
        pORect.anchorMin = Vector2.zero;
        pORect.anchorMax = Vector2.one;
        pORect.offsetMin = Vector2.zero;
        pORect.offsetMax = Vector2.zero;
    }
}
