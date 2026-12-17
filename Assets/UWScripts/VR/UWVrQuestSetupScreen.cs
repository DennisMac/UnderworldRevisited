using UnderworldRevisited;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UWDataImport.UWData;

/// <summary>
/// World-space VR First-Run & Game-Data Setup Screen for standalone Meta Quest 3 (and PCVR preview via F10).
///
/// Shown automatically on Quest 3 / Android when no Ultima Underworld 1 or 2 game files are found.
/// Guides the player through BOTH user-owned file transfer methods:
///   1. Local Wi-Fi Browser Upload (UWVrWifiUploader at http://<quest-ip>:8080) — drag-and-drop zip/folder/files.
///   2. USB / SideQuest / Meta Quest Developer Hub / ADB into Android/data/<pkg>/files/GameFiles/UW1 & UW2.
///
/// Uses standard depth testing (ZTest LEqual, sortingOrder 25) so controller hands stay in front
/// and the VR laser pointer (sortingOrder 100) renders cleanly on top.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer + 20)]
public sealed class UWVrQuestSetupScreen : MonoBehaviour
{
    [Header("Layout (real-world meters)")]
    [SerializeField]
    private float mfDistanceMeters = 1.45f;

    [SerializeField]
    private float mfVerticalOffsetMeters = -0.04f;

    [SerializeField]
    private float mfPanelHeightMeters = 0.88f;

    private const float CanvasW = 960f;
    private const float CanvasH = 640f;

    private static readonly Color ColBorder = new Color(0.74f, 0.59f, 0.32f, 0.96f);
    private static readonly Color ColBg = new Color(0.07f, 0.06f, 0.05f, 0.96f);
    private static readonly Color ColCardBg = new Color(0.11f, 0.09f, 0.07f, 0.95f);
    private static readonly Color ColHeaderBg = new Color(0.14f, 0.11f, 0.08f, 0.98f);
    private static readonly Color ColBtnIdle = new Color(0.18f, 0.15f, 0.11f, 0.96f);
    private static readonly Color ColBtnHover = new Color(0.38f, 0.30f, 0.16f, 0.98f);
    private static readonly Color ColBtnReady = new Color(0.18f, 0.44f, 0.24f, 0.98f);
    private static readonly Color ColBtnReadyHover = new Color(0.24f, 0.58f, 0.32f, 1.0f);
    private static readonly Color ColBtnDisabled = new Color(0.14f, 0.13f, 0.12f, 0.78f);
    private static readonly Color ColTextBright = new Color(0.98f, 0.94f, 0.84f, 1f);
    private static readonly Color ColTextGold = new Color(0.98f, 0.84f, 0.44f, 1f);
    private static readonly Color ColTextCyan = new Color(0.56f, 0.92f, 1.00f, 1f);
    private static readonly Color ColTextGreen = new Color(0.55f, 0.96f, 0.62f, 1f);
    private static readonly Color ColTextAmber = new Color(0.96f, 0.68f, 0.34f, 1f);
    private static readonly Color ColTextDim = new Color(0.64f, 0.60f, 0.54f, 1f);

    private UWVrRig mORig;
    private GameObject mOCanvasGo;
    private RectTransform mOCanvasRect;
    private Material mOOverlayMaterial;
    private Font mOFont;
    private bool mbHasGameFont;

    private readonly UWVrWifiUploader mOUploader = new UWVrWifiUploader();
    private bool mbOpen;
    private bool mbFirstRunBlocking;
    private bool mbUw1Ready;
    private bool mbUw2Ready;
    private string msUw1Source;
    private string msUw2Source;
    private int miLastUploadRev = -1;

    private bool mbAnchorValid;
    private Vector3 mOAnchorForward;
    private Vector3 mOAnchorUp;

    private bool mbHasHover;
    private Vector2 mOHoverLocalPos;
    private int miLastHoverFrame = -10;

    // Dynamic UI references
    private Text mOUw1StatusText;
    private Text mOUw2StatusText;
    private Text mOWifiUrlText;
    private Text mOWifiStatusText;
    private Text mOUsbPathText;
    private Image mOWifiToggleBtnImg;
    private Text mOWifiToggleBtnText;
    private Image mORescanBtnImg;
    private Image mOLaunchBtnImg;
    private Text mOLaunchBtnText;
    private Image mOCloseBtnImg;
    private Text mOCloseBtnText;

    private Rect mOWifiToggleBtnRect;
    private Rect mORescanBtnRect;
    private Rect mOLaunchBtnRect;
    private Rect mOCloseBtnRect;

    public bool IsOpen => mbOpen && mOCanvasGo != null && mOCanvasGo.activeSelf;

    private void Awake()
    {
        mORig = GetComponent<UWVrRig>();
        UWVrMode.QuestSetupScreen = this;
        fBuildCanvas();
    }

    private void OnEnable()
    {
        UWVrMode.QuestSetupScreen = this;
    }

    private void OnDisable()
    {
        if (UWVrMode.QuestSetupScreen == this)
            UWVrMode.QuestSetupScreen = null;

        Close();
    }

    private void OnDestroy()
    {
        if (UWVrMode.QuestSetupScreen == this)
            UWVrMode.QuestSetupScreen = null;

        mOUploader.Dispose();

        if (mOCanvasGo != null)
            Destroy(mOCanvasGo);

        if (mOOverlayMaterial != null)
            Destroy(mOOverlayMaterial);
    }

    public void Open(bool pbFirstRunBlocking)
    {
        UWQuestDataManager.EnsureFoldersCreated();

        if (UWVrMode.InventoryBoard != null && UWVrMode.InventoryBoard.IsOpen)
            UWVrMode.InventoryBoard.Close();

        if (UWVrMode.RuneTablet != null && UWVrMode.RuneTablet.IsOpen)
            UWVrMode.RuneTablet.Close();

        if (UWVrMode.QuickWheel != null && UWVrMode.QuickWheel.IsOpen)
            UWVrMode.QuickWheel.Close();

        mbOpen = true;
        mbFirstRunBlocking = pbFirstRunBlocking;
        mbAnchorValid = false;
        miLastUploadRev = mOUploader.UploadRevision;

        mOUploader.Start();
        fRescanGames();
        fSnapInFrontOfPlayer();

        if (mOCanvasGo != null && !mOCanvasGo.activeSelf)
            mOCanvasGo.SetActive(true);
    }

    public void Close()
    {
        mbOpen = false;
        mbFirstRunBlocking = false;
        mbHasHover = false;
        mbAnchorValid = false;
        mOUploader.Stop();

        if (mOCanvasGo != null && mOCanvasGo.activeSelf)
            mOCanvasGo.SetActive(false);
    }

    public void TogglePreview()
    {
        if (IsOpen)
            Close();
        else
            Open(pbFirstRunBlocking: false);
    }

    public bool TryRaycastScreen(Ray pOWorldRay, float pfMaxDistance, out Vector2 pOCanvasPos, out Vector3 pOWorldHitPoint)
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

        pOCanvasPos = new Vector2(lOLocal.x + lfHalfW, lOLocal.y + lfHalfH);
        pOWorldHitPoint = lOHitWorld;
        mbHasHover = true;
        mOHoverLocalPos = pOCanvasPos;
        miLastHoverFrame = Time.frameCount;
        return true;
    }

    public void HandleLaserInput(Vector2 pOCanvasPos, bool pbConfirmEdge, bool pbBackEdge, bool pbHandLeft)
    {
        if (!IsOpen)
            return;

        mbHasHover = true;
        mOHoverLocalPos = pOCanvasPos;
        miLastHoverFrame = Time.frameCount;

        if (pbBackEdge && !mbFirstRunBlocking)
        {
            Close();
            UWVrMode.SendHaptic(pbHandLeft, 0.10f, 0.025f);
            return;
        }

        if (!pbConfirmEdge)
            return;

        if (mOWifiToggleBtnRect.Contains(pOCanvasPos))
        {
            if (mOUploader.IsRunning)
                mOUploader.Stop();
            else
                mOUploader.Start();

            UWVrMode.SendHaptic(pbHandLeft, 0.14f, 0.035f);
            return;
        }

        if (mORescanBtnRect.Contains(pOCanvasPos))
        {
            fRescanGames();
            UWVrMode.SendHaptic(pbHandLeft, 0.16f, 0.04f);
            return;
        }

        if (mOLaunchBtnRect.Contains(pOCanvasPos))
        {
            if (mbUw1Ready || mbUw2Ready)
            {
                UWVrMode.SendHaptic(pbHandLeft, 0.24f, 0.06f);
                fApplyDetectedAndReload();
            }
            else
            {
                UWVrMode.SendHaptic(pbHandLeft, 0.06f, 0.02f);
            }

            return;
        }

        if (mOCloseBtnRect.Contains(pOCanvasPos))
        {
            UWVrMode.SendHaptic(pbHandLeft, 0.12f, 0.03f);

            if (mbFirstRunBlocking)
            {
                mOUploader.Stop();
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }
            else
            {
                Close();
            }
        }
    }

    private void LateUpdate()
    {
        if (!mbOpen || mOCanvasGo == null)
            return;

        if ((Time.frameCount - miLastHoverFrame) > 1)
            mbHasHover = false;

        int liRev = mOUploader.UploadRevision;

        if (liRev != miLastUploadRev)
        {
            miLastUploadRev = liRev;
            fRescanGames();
        }

        fEnsureGameFont();
        fRefreshUiTextAndButtons();
        fUpdateTransform();
    }

    private void fRescanGames()
    {
        UWSettings.ResetDiscoveryCache();

        mbUw1Ready = UWQuestDataManager.TryDetectGame(UWGameProfiles.Uw1, out msUw1Source, out _);
        mbUw2Ready = UWQuestDataManager.TryDetectGame(UWGameProfiles.Uw2, out msUw2Source, out _);

        // Also check already-configured user settings (useful when testing on PCVR).
        if (!mbUw1Ready && UWSettings.Instance != null && !string.IsNullOrEmpty(UWSettings.Instance.FindGogImage(UWGameProfiles.Uw1)))
        {
            mbUw1Ready = true;
            msUw1Source = "Existing PC Installation";
        }

        if (!mbUw2Ready && UWSettings.Instance != null && !string.IsNullOrEmpty(UWSettings.Instance.FindGogImage(UWGameProfiles.Uw2)))
        {
            mbUw2Ready = true;
            msUw2Source = "Existing PC Installation";
        }
    }

    private void fApplyDetectedAndReload()
    {
        if (mbUw1Ready && !string.IsNullOrEmpty(msUw1Source) && msUw1Source != "Existing PC Installation")
            UWUserSettings.GogInstallPath = msUw1Source;

        if (mbUw2Ready && !string.IsNullOrEmpty(msUw2Source) && msUw2Source != "Existing PC Installation")
            UWUserSettings.GogInstallPathUw2 = msUw2Source;

        UWSettings.ResetDiscoveryCache();
        Close();

        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    private void fRefreshUiTextAndButtons()
    {
        mOUw1StatusText.text = mbUw1Ready ? "READY TO PLAY!" : "Not installed yet";
        mOUw1StatusText.color = mbUw1Ready ? ColTextGreen : ColTextAmber;

        mOUw2StatusText.text = mbUw2Ready ? "READY TO PLAY!" : "Not installed yet";
        mOUw2StatusText.color = mbUw2Ready ? ColTextGreen : ColTextAmber;

        mOWifiUrlText.text = mOUploader.IsRunning ? mOUploader.Url : "Wi-Fi uploader paused";
        mOWifiUrlText.color = mOUploader.IsRunning ? ColTextCyan : ColTextDim;

        string lsStatus = mOUploader.StatusMessage;

        if (mOUploader.FilesReceived > 0)
            lsStatus += "\nTransferred: " + mOUploader.FilesReceived + " file(s)";

        mOWifiStatusText.text = lsStatus;
        mOUsbPathText.text = UWQuestDataManager.DisplayUsbRootPath + "/UW1\n" + UWQuestDataManager.DisplayUsbRootPath + "/UW2";

        bool lbWifiHover = mbHasHover && mOWifiToggleBtnRect.Contains(mOHoverLocalPos);
        bool lbRescanHover = mbHasHover && mORescanBtnRect.Contains(mOHoverLocalPos);
        bool lbLaunchHover = mbHasHover && mOLaunchBtnRect.Contains(mOHoverLocalPos);
        bool lbCloseHover = mbHasHover && mOCloseBtnRect.Contains(mOHoverLocalPos);

        mOWifiToggleBtnImg.color = lbWifiHover ? ColBtnHover : ColBtnIdle;
        mOWifiToggleBtnText.text = mOUploader.IsRunning ? "STOP WI-FI" : "START WI-FI";

        mORescanBtnImg.color = lbRescanHover ? ColBtnHover : ColBtnIdle;

        bool lbAnyReady = mbUw1Ready || mbUw2Ready;
        mOLaunchBtnImg.color = lbAnyReady ? (lbLaunchHover ? ColBtnReadyHover : ColBtnReady) : ColBtnDisabled;
        mOLaunchBtnText.color = lbAnyReady ? Color.white : ColTextDim;

        mOCloseBtnImg.color = lbCloseHover ? ColBtnHover : ColBtnIdle;
        mOCloseBtnText.text = mbFirstRunBlocking ? "QUIT" : "CLOSE";
    }

    private void fSnapInFrontOfPlayer()
    {
        Camera lOCam = (mORig != null && mORig.XrCamera != null) ? mORig.XrCamera : Camera.main;

        if (lOCam == null)
            return;

        Vector3 lOFwd = lOCam.transform.forward;
        lOFwd.y = 0f;

        if (lOFwd.sqrMagnitude < 0.0001f)
            lOFwd = mORig != null ? mORig.transform.forward : Vector3.forward;

        mOAnchorForward = lOFwd.normalized;
        mOAnchorUp = Vector3.up;
        mbAnchorValid = true;
        fUpdateTransform();
    }

    private void fUpdateTransform()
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

        if (lOCam == null)
            return;

        float lfScale = mORig != null ? mORig.UnitsPerMeter : 25f;
        Vector3 lOPos = lOCam.transform.position
            + (mOAnchorForward * (mfDistanceMeters * lfScale))
            + (mOAnchorUp * (mfVerticalOffsetMeters * lfScale));

        mOCanvasGo.transform.position = lOPos;
        mOCanvasGo.transform.rotation = Quaternion.LookRotation(mOAnchorForward, mOAnchorUp);

        float lfWorldHeight = mfPanelHeightMeters * lfScale;
        mOCanvasGo.transform.localScale = Vector3.one * (lfWorldHeight / CanvasH);
    }

    private void fEnsureGameFont()
    {
        if (mbHasGameFont)
            return;

        Font lOFont = UWInterfaceFont.ModernOrInterface;

        if (lOFont == null)
            return;

        mOFont = lOFont;
        mbHasGameFont = true;

        Text[] lOAll = mOCanvasGo.GetComponentsInChildren<Text>(true);

        for (int i = 0; i < lOAll.Length; i++)
            lOAll[i].font = mOFont;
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

        mOCanvasGo = new GameObject("VR Quest Game Data Setup");
        mOCanvasGo.layer = 0;
        mOCanvasGo.transform.SetParent(transform, false);

        mOOverlayMaterial = new Material(Graphic.defaultGraphicMaterial);
        mOOverlayMaterial.name = "UWVrQuestSetupMat";
        mOOverlayMaterial.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
        mOOverlayMaterial.renderQueue = 3065;

        Canvas lOCanvas = mOCanvasGo.AddComponent<Canvas>();
        lOCanvas.renderMode = RenderMode.WorldSpace;
        lOCanvas.sortingOrder = 25;

        mOCanvasRect = (RectTransform)mOCanvasGo.transform;
        mOCanvasRect.sizeDelta = new Vector2(CanvasW, CanvasH);

        // Outer frame & backdrop
        Image lOBorder = fCreateImage(mOCanvasGo.transform, "Border", new Rect(0f, 0f, CanvasW, CanvasH), ColBorder);
        fCreateImage(lOBorder.transform, "Background", new Rect(4f, 4f, CanvasW - 8f, CanvasH - 8f), ColBg);

        // Header
        fCreateImage(mOCanvasGo.transform, "HeaderBg", new Rect(4f, CanvasH - 96f, CanvasW - 8f, 92f), ColHeaderBg);
        fCreateText(mOCanvasGo.transform, "Title", new Rect(24f, CanvasH - 52f, CanvasW - 48f, 38f),
            24, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold).text = "UNDERWORLD REVISITED VR — QUEST 3 GAME DATA SETUP";

        Text lOSub = fCreateText(mOCanvasGo.transform, "Subtitle", new Rect(32f, CanvasH - 92f, CanvasW - 64f, 40f),
            15, TextAnchor.MiddleCenter, ColTextDim, FontStyle.Normal);
        lOSub.horizontalOverflow = HorizontalWrapMode.Wrap;
        lOSub.text = "Original Ultima Underworld assets are not bundled. Copy your legally owned GOG, Steam, EA App, or DOS game files using either method below.";

        // Game Status Row (y = 456..532)
        fCreateImage(mOCanvasGo.transform, "Uw1Card", new Rect(20f, 456f, 452f, 76f), ColCardBg);
        fCreateText(mOCanvasGo.transform, "Uw1Label", new Rect(34f, 496f, 424f, 28f),
            18, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Bold).text = "Ultima Underworld I: The Stygian Abyss";
        mOUw1StatusText = fCreateText(mOCanvasGo.transform, "Uw1Status", new Rect(34f, 464f, 424f, 28f),
            16, TextAnchor.MiddleLeft, ColTextAmber, FontStyle.Bold);

        fCreateImage(mOCanvasGo.transform, "Uw2Card", new Rect(488f, 456f, 452f, 76f), ColCardBg);
        fCreateText(mOCanvasGo.transform, "Uw2Label", new Rect(502f, 496f, 424f, 28f),
            18, TextAnchor.MiddleLeft, ColTextBright, FontStyle.Bold).text = "Ultima Underworld II: Labyrinth of Worlds";
        mOUw2StatusText = fCreateText(mOCanvasGo.transform, "Uw2Status", new Rect(502f, 464f, 424f, 28f),
            16, TextAnchor.MiddleLeft, ColTextAmber, FontStyle.Bold);

        // Method 1: Local Wi-Fi Browser Upload (Left Card, y = 104..440)
        fCreateImage(mOCanvasGo.transform, "WifiCard", new Rect(20f, 104f, 452f, 336f), ColCardBg);
        fCreateText(mOCanvasGo.transform, "WifiTitle", new Rect(34f, 400f, 424f, 30f),
            19, TextAnchor.MiddleLeft, ColTextCyan, FontStyle.Bold).text = "METHOD 1: WI-FI BROWSER UPLOAD (NO CABLE)";

        Text lOWifiHelp = fCreateText(mOCanvasGo.transform, "WifiHelp", new Rect(34f, 316f, 424f, 80f),
            15, TextAnchor.UpperLeft, ColTextBright, FontStyle.Normal);
        lOWifiHelp.horizontalOverflow = HorizontalWrapMode.Wrap;
        lOWifiHelp.text = "1. Open this address in any PC, Mac, or phone browser on the same Wi-Fi:\n2. For GOG / Steam / EA, upload ONLY the single game.gog or game.bin file (skip DOSBox/extras)!";

        Image lOUrlBox = fCreateImage(mOCanvasGo.transform, "UrlBox", new Rect(34f, 250f, 424f, 52f), new Color(0.05f, 0.08f, 0.11f, 0.96f));
        mOWifiUrlText = fCreateText(lOUrlBox.transform, "UrlText", new Rect(8f, 0f, 408f, 52f),
            21, TextAnchor.MiddleCenter, ColTextCyan, FontStyle.Bold);

        mOWifiStatusText = fCreateText(mOCanvasGo.transform, "WifiStatus", new Rect(34f, 174f, 424f, 68f),
            14, TextAnchor.UpperLeft, ColTextGold, FontStyle.Normal);
        mOWifiStatusText.horizontalOverflow = HorizontalWrapMode.Wrap;

        mOWifiToggleBtnRect = new Rect(34f, 118f, 180f, 44f);
        mOWifiToggleBtnImg = fCreateBorderedButton(mOCanvasGo.transform, "WifiToggleBtn", mOWifiToggleBtnRect, ColBtnIdle, "STOP WI-FI", 16, ColTextBright);
        mOWifiToggleBtnText = mOWifiToggleBtnImg.GetComponentInChildren<Text>();

        // Method 2: USB / SideQuest / ADB (Right Card, y = 104..440)
        fCreateImage(mOCanvasGo.transform, "UsbCard", new Rect(488f, 104f, 452f, 336f), ColCardBg);
        fCreateText(mOCanvasGo.transform, "UsbTitle", new Rect(502f, 400f, 424f, 30f),
            19, TextAnchor.MiddleLeft, ColTextGold, FontStyle.Bold).text = "METHOD 2: USB / SIDEQUEST / ADB";

        Text lOUsbHelp = fCreateText(mOCanvasGo.transform, "UsbHelp", new Rect(502f, 326f, 424f, 70f),
            15, TextAnchor.UpperLeft, ColTextBright, FontStyle.Normal);
        lOUsbHelp.horizontalOverflow = HorizontalWrapMode.Wrap;
        lOUsbHelp.text = "Connect Quest 3 via USB and copy your UW1 / UW2 folder (via SideQuest, MQDH, or adb push) into:";

        Image lOUsbBox = fCreateImage(mOCanvasGo.transform, "UsbBox", new Rect(502f, 240f, 424f, 74f), new Color(0.06f, 0.05f, 0.04f, 0.96f));
        mOUsbPathText = fCreateText(lOUsbBox.transform, "UsbPath", new Rect(10f, 4f, 404f, 66f),
            14, TextAnchor.MiddleLeft, ColTextGold, FontStyle.Bold);
        mOUsbPathText.horizontalOverflow = HorizontalWrapMode.Wrap;

        Text lOUsbFormats = fCreateText(mOCanvasGo.transform, "UsbFormats", new Rect(502f, 118f, 424f, 112f),
            14, TextAnchor.UpperLeft, ColTextDim, FontStyle.Normal);
        lOUsbFormats.horizontalOverflow = HorizontalWrapMode.Wrap;
        lOUsbFormats.text = "Only copy ONE of these (skip DOSBox/extras):\n• GOG: ONLY the single game.gog file (~33 MB)\n• Steam / EA App: ONLY the single game.bin file\n• Loose DOS copy: DATA, CRIT, CUTS, SOUND, UW.EXE\n\nThen press RESCAN FOLDERS below.";

        // Bottom Action Bar (y = 18..86)
        fCreateImage(mOCanvasGo.transform, "FooterSep", new Rect(20f, 92f, CanvasW - 40f, 2f), ColBorder);

        mORescanBtnRect = new Rect(20f, 22f, 240f, 54f);
        mOLaunchBtnRect = new Rect(280f, 22f, 440f, 54f);
        mOCloseBtnRect = new Rect(740f, 22f, 200f, 54f);

        mORescanBtnImg = fCreateBorderedButton(mOCanvasGo.transform, "RescanBtn", mORescanBtnRect, ColBtnIdle, "RESCAN FOLDERS", 18, ColTextBright);
        mOLaunchBtnImg = fCreateBorderedButton(mOCanvasGo.transform, "LaunchBtn", mOLaunchBtnRect, ColBtnDisabled, "LAUNCH GAME", 20, ColTextDim);
        mOLaunchBtnText = mOLaunchBtnImg.GetComponentInChildren<Text>();
        mOCloseBtnImg = fCreateBorderedButton(mOCanvasGo.transform, "CloseBtn", mOCloseBtnRect, ColBtnIdle, "QUIT", 18, ColTextBright);
        mOCloseBtnText = mOCloseBtnImg.GetComponentInChildren<Text>();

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
