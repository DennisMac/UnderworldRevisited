using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// THE POINTER'S FRAME (cleanup step 7.7B, 2026-10-25): runs UWPointer once a frame before every other
/// script (UWUpdateOrder.Pointer) - the capture, the move by the mouse's counts, the classic walk's
/// clamp - and in LateUpdate, after every script has moved or hidden the pointer and chosen its
/// picture, draws our pointer while captured: UWPointerCursor's picture at the frame's scale (the
/// pictures come scaled), its hotspot on the position, on a canvas of its own over everything
/// (UWUiSorting.Pointer, where the system pointer was drawn). Free, Unity draws the system pointer
/// and this picture stays hidden. Created once and kept across scene loads.
/// </summary>
[DefaultExecutionOrder(UWUpdateOrder.Pointer)]
public class UWPointerDriver : MonoBehaviour
{
    private static UWPointerDriver msInstance;

    private Canvas mOCanvas;
    private RawImage mOImage;
    private Texture2D mOVrFallbackCursor;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void fCreate()
    {
        if (msInstance != null)
            return;

        GameObject lOObject = new GameObject("UWPointer");
        DontDestroyOnLoad(lOObject);
        msInstance = lOObject.AddComponent<UWPointerDriver>();
    }

    private void Awake()
    {
        UWPointer.Start();
    }

    private void OnDestroy()
    {
        UWPointer.Stop();

        if (mOVrFallbackCursor != null)
        {
            Destroy(mOVrFallbackCursor);
            mOVrFallbackCursor = null;
        }

        if (msInstance == this)
            msInstance = null;
    }

    private void Update()
    {
        UWPointer.Tick();

        // The pad's pointer, decided once a frame before anyone asks: whether it drives and has its
        // buttons, the PadPointer context; and the places that wait for a pad press as the frame
        // begins, before any of them acts on it (UWPadOwners) - cleanup step 7.8.
        UWGamepadPointer.DecideFrame();
        UWPadOwners.Tick();
    }

    private void LateUpdate()
    {
        if (!UWPointer.IsDrawn)
        {
            if (mOImage != null && mOImage.enabled)
                mOImage.enabled = false;

            return;
        }

        if (mOImage == null)
        {
            // One canvas unit per screen pixel (UWUiKit.CreateOverlayCanvas): the pictures come at the
            // size they are to be drawn.
            mOCanvas = UWUiKit.CreateOverlayCanvas(transform, "Pointer Canvas", UWUiSorting.Pointer);

            mOImage = UWUiKit.CreateRawImage(mOCanvas.transform, "Pointer", UWUiKit.BottomLeft, UWUiKit.BottomLeft);
        }
        else if (UWVrMode.IsActive && mOCanvas != null && mOCanvas.worldCamera != UWVrMode.UiCamera)
        {
            // UWPointerDriver persists across scene loads (DontDestroyOnLoad), so re-attach its
            // canvas whenever a new VR UI rig is created.
            UWVrMode.RegisterCanvas(mOCanvas);
        }
        else if (!UWVrMode.IsActive && mOCanvas != null && mOCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            mOCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            mOCanvas.worldCamera = null;
        }

        Texture2D lOPicture = UWPointer.Picture;
        Vector2 lOHotspot = UWPointer.Hotspot;

        if (lOPicture == null && UWVrMode.IsActive)
        {
            lOPicture = fGetVrFallbackCursor();
            lOHotspot = new Vector2(1f, 1f);
        }

        if (lOPicture == null)
        {
            if (mOImage.enabled)
                mOImage.enabled = false;

            return;
        }

        RectTransform lORect = mOImage.rectTransform;

        if (mOImage.texture != lOPicture)
            mOImage.texture = lOPicture;

        // The hotspot counts from the top-left corner (as Cursor.SetCursor takes it), the canvas from the
        // bottom-left: the picture hangs from the position as the system pointer did, on whole pixels
        // (the speed moves the position by fractions).
        Vector2 lOAt = UWPointer.Position;

        lORect.sizeDelta = new Vector2(lOPicture.width, lOPicture.height);
        lORect.anchoredPosition = new Vector2(Mathf.Round(lOAt.x - lOHotspot.x), Mathf.Round(lOAt.y - (lOPicture.height - lOHotspot.y)));

        if (!mOImage.enabled)
            mOImage.enabled = true;
    }

    /// <summary>Crisp white-with-black-outline pixel arrow for VR screens before a game cursor texture is set.</summary>
    private Texture2D fGetVrFallbackCursor()
    {
        if (mOVrFallbackCursor != null)
            return mOVrFallbackCursor;

        string[] lyPattern =
        {
            "B.............",
            "BB............",
            "BWB...........",
            "BWWB..........",
            "BWWWB.........",
            "BWWWWB........",
            "BWWWWWB.......",
            "BWWWWWWB......",
            "BWWWWWWWB.....",
            "BWWWWWWWWB....",
            "BWWWWWWBBBB...",
            "BWWWBWWB......",
            "BWWB.BWWB.....",
            "BWB..BWWB.....",
            "BB....BWWB....",
            "B.....BWWB....",
            ".......BB....."
        };

        int liScale = Mathf.Max(2, Mathf.RoundToInt(Screen.height / 360f));
        int liSrcW = lyPattern[0].Length;
        int liSrcH = lyPattern.Length;
        int liW = liSrcW * liScale;
        int liH = liSrcH * liScale;

        Texture2D lOTex = new Texture2D(liW, liH, TextureFormat.RGBA32, false);
        lOTex.name = "UW VR Fallback Cursor";
        lOTex.filterMode = FilterMode.Point;
        lOTex.wrapMode = TextureWrapMode.Clamp;

        Color32[] lyPixels = new Color32[liW * liH];
        Color32 lOClear = new Color32(0, 0, 0, 0);
        Color32 lOBlack = new Color32(0, 0, 0, 255);
        Color32 lOWhite = new Color32(255, 255, 255, 255);

        for (int liY = 0; liY < liSrcH; liY++)
        {
            string lsRow = lyPattern[liY];

            for (int liX = 0; liX < liSrcW; liX++)
            {
                char lc = lsRow[liX];
                Color32 lOCol = lc == 'W' ? lOWhite : (lc == 'B' ? lOBlack : lOClear);

                for (int liSy = 0; liSy < liScale; liSy++)
                {
                    int liDstY = (liSrcH - 1 - liY) * liScale + (liScale - 1 - liSy);

                    for (int liSx = 0; liSx < liScale; liSx++)
                        lyPixels[(liDstY * liW) + (liX * liScale) + liSx] = lOCol;
                }
            }
        }

        lOTex.SetPixels32(lyPixels);
        lOTex.Apply();
        mOVrFallbackCursor = lOTex;

        return mOVrFallbackCursor;
    }
}
