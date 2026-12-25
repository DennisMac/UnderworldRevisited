using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UWDataImport.Install;
using UWDataImport.UWData;

/// <summary>
/// Manages standalone Meta Quest 3 / Android game-data folders without bundling any copyrighted
/// Ultima Underworld 1 or 2 assets in the APK.
///
/// Users can copy their own legally owned GOG, Steam, EA App, or DOS game files either:
///   1. Via USB / SideQuest / ADB into:
///        /Android/data/<package>/files/GameFiles/UW1
///        /Android/data/<package>/files/GameFiles/UW2
///   2. Via the built-in local Wi-Fi browser uploader (UWVrWifiUploader), which writes directly
///      into those exact same folders with zero OS storage permissions required.
///
/// Supports both disc-image installs (game.gog / game.bin / DATA/game.bin) and already-extracted
/// DOS folders (DATA/LEV.ARK + CRIT/ + CUTS/ + SOUND/ + UW.EXE / UW2.EXE), with case-insensitive
/// lookups for Android's case-sensitive filesystem.
/// </summary>
public static class UWQuestDataManager
{
    public const string GameFilesFolderName = "GameFiles";
    public const string Uw1SubfolderName = "UW1";
    public const string Uw2SubfolderName = "UW2";

    public static string GameFilesRoot => UWUserFolder.Combine(GameFilesFolderName);

    public static string Uw1Folder => Path.Combine(GameFilesRoot, Uw1SubfolderName);

    public static string Uw2Folder => Path.Combine(GameFilesRoot, Uw2SubfolderName);

    /// <summary>Human-readable path shown on the Quest 3 setup screen for USB / SideQuest users.</summary>
    public static string DisplayUsbRootPath
    {
        get
        {
            string lsPackage = Application.identifier;

            if (string.IsNullOrEmpty(lsPackage) || lsPackage == "com.Company.ProductName")
                lsPackage = "com.DennisMac.UnderworldRevisitedVR";

            return "Android/data/" + lsPackage + "/files/" + GameFilesFolderName;
        }
    }

    public static bool IsQuestOrAndroid => Application.platform == RuntimePlatform.Android;

    /// <summary>
    /// Creates GameFiles/UW1 and GameFiles/UW2 on startup so they are immediately visible when the
    /// user connects the Quest 3 via USB, SideQuest, or Meta Quest Developer Hub.
    /// </summary>
    public static void EnsureFoldersCreated()
    {
        try
        {
            Directory.CreateDirectory(Uw1Folder);
            Directory.CreateDirectory(Uw2Folder);

            string lsReadme = Path.Combine(GameFilesRoot, "README.txt");

            if (!File.Exists(lsReadme))
            {
                File.WriteAllText(lsReadme,
                    "Underworld Revisited VR - Game Data Folders\n" +
                    "===========================================\n\n" +
                    "Copy your legally owned Ultima Underworld files into:\n" +
                    "  UW1\\  - Ultima Underworld: The Stygian Abyss\n" +
                    "  UW2\\  - Ultima Underworld II: Labyrinth of Worlds\n\n" +
                    "Copy ONLY what you need from your legally owned copy into UW1\\ or UW2\\:\n" +
                    "  * GOG.com: ONLY the single game.gog file (~33 MB — skip DOSBox & extras!)\n" +
                    "  * Steam / EA App: ONLY the single game.bin file (in EA App, inside DATA\\game.bin)\n" +
                    "  * Loose extracted DOS copy: DATA\\, CRIT\\, CUTS\\, SOUND\\, and UW.EXE (or UW2.EXE)\n\n" +
                    "Note: One GOG game.gog or Steam game.bin image contains both UW1 and UW2!\n" +
                    "Tip: You can also upload game.gog wirelessly using the Local Wi-Fi URL shown in VR.\n");
            }
        }
        catch (Exception lOError)
        {
            Debug.LogWarning("[UWQuestData] Could not create GameFiles folders: " + lOError.Message);
        }
    }

    /// <summary>
    /// Returns ordered candidate folders to scan for UW1 or UW2 on Quest 3 / Android
    /// (and also checks GameFiles/UW1 & UW2 on desktop for portable/testing parity).
    /// </summary>
    public static List<string> GetCandidateFolders(IUWGameProfile pOGame)
    {
        List<string> lOList = new List<string>(6);
        bool lbUw2 = pOGame != null && pOGame.Game == UWGame.Uw2;
        string lsSub = lbUw2 ? Uw2SubfolderName : Uw1SubfolderName;
        string lsOtherSub = lbUw2 ? Uw1SubfolderName : Uw2SubfolderName;

        // Primary app-owned folders (zero OS permissions required on Android 12+/14+).
        fAddUnique(lOList, Path.Combine(GameFilesRoot, lsSub));
        fAddUnique(lOList, GameFilesRoot);
        fAddUnique(lOList, UWUserFolder.Combine(lsSub));

        // Remember: GOG/Steam game.gog & game.bin contain BOTH UW1 and UW2 in one image!
        fAddUnique(lOList, Path.Combine(GameFilesRoot, lsOtherSub));

#if UNITY_ANDROID
        // Optional public folder fallback for sideloaded users who copied into /sdcard/UnderworldVR/.
        fAddUnique(lOList, "/sdcard/UnderworldVR/" + lsSub);
        fAddUnique(lOList, "/sdcard/UnderworldVR");
        fAddUnique(lOList, "/storage/emulated/0/UnderworldVR/" + lsSub);
#endif

        return lOList;
    }

    /// <summary>
    /// Checks whether a valid UW1 or UW2 installation (either disc image or extracted DATA folder)
    /// exists in the Quest data folders.
    /// </summary>
    public static bool TryDetectGame(IUWGameProfile pOGame, out string psSourceFolder, out bool pbIsImage)
    {
        psSourceFolder = null;
        pbIsImage = false;

        if (pOGame == null)
            return false;

        List<string> lOCandidates = GetCandidateFolders(pOGame);

        for (int i = 0; i < lOCandidates.Count; i++)
        {
            string lsDir = lOCandidates[i];

            if (string.IsNullOrEmpty(lsDir) || !Directory.Exists(lsDir))
                continue;

            // 1. Disc image (game.gog / game.bin / DATA/game.bin, case-insensitive)
            string lsImg = FindImageCaseInsensitive(lsDir);

            if (lsImg != null)
            {
                psSourceFolder = Path.GetDirectoryName(lsImg) ?? lsDir;
                pbIsImage = true;
                return true;
            }

            // 2. Extracted DOS folder (DATA/LEV.ARK + matching UW.EXE or UW2.EXE)
            string lsData = FindExtractedDataFolder(lsDir, pOGame);

            if (lsData != null)
            {
                psSourceFolder = lsData;
                pbIsImage = false;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Finds a GOG/Steam/EA image (game.gog or game.bin) inside psFolder or its DATA subfolder
    /// using case-insensitive matching so Windows-copied files work on Android's filesystem.
    /// </summary>
    public static string FindImageCaseInsensitive(string psFolder)
    {
        if (string.IsNullOrEmpty(psFolder))
            return null;

        // Fast exact check via UWGogInstall first.
        string lsDirect = UWGogInstall.FindImage(psFolder);

        if (lsDirect != null)
            return lsDirect;

        if (!Directory.Exists(psFolder))
            return null;

        try
        {
            string lsFound = fFindImageInSingleDir(psFolder);

            if (lsFound != null)
                return lsFound;

            // Check one level deep (e.g. DATA/, UW1/, UW2/, or an unzipped subfolder name like "Ultima Underworld").
            string[] lsSubDirs = Directory.GetDirectories(psFolder);

            for (int i = 0; i < lsSubDirs.Length; i++)
            {
                lsFound = fFindImageInSingleDir(lsSubDirs[i]);

                if (lsFound != null)
                    return lsFound;

                // EA App puts game.bin inside <Subfolder>/DATA/game.bin.
                string lsNestedData = fFindSubDirCaseInsensitive(lsSubDirs[i], "DATA");

                if (lsNestedData != null)
                {
                    lsFound = fFindImageInSingleDir(lsNestedData);

                    if (lsFound != null)
                        return lsFound;
                }
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    /// <summary>
    /// Finds an already-extracted DOS DATA folder (holding LEV.ARK and matching UW.EXE / UW2.EXE)
    /// inside psFolder (or one subfolder deep if unzipped into a nested directory).
    /// </summary>
    public static string FindExtractedDataFolder(string psFolder, IUWGameProfile pOGame)
    {
        if (string.IsNullOrEmpty(psFolder) || !Directory.Exists(psFolder) || pOGame == null)
            return null;

        try
        {
            string lsHit = fCheckExtractedRoot(psFolder, pOGame);

            if (lsHit != null)
                return lsHit;

            string[] lsSubDirs = Directory.GetDirectories(psFolder);

            for (int i = 0; i < lsSubDirs.Length; i++)
            {
                lsHit = fCheckExtractedRoot(lsSubDirs[i], pOGame);

                if (lsHit != null)
                    return lsHit;
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    private static string fCheckExtractedRoot(string psRoot, IUWGameProfile pOGame)
    {
        string lsDataDir = fFindSubDirCaseInsensitive(psRoot, "DATA") ?? psRoot;
        string lsLevArk = fFindFileCaseInsensitive(lsDataDir, "LEV.ARK");

        if (lsLevArk == null)
            return null;

        // Distinguish UW1 vs UW2 so an extracted UW1 folder isn't mistaken for UW2.
        string lsExpectedExe = pOGame.Executable; // "UW.EXE" or "UW2.EXE"
        string lsExe = fFindFileCaseInsensitive(psRoot, lsExpectedExe)
            ?? fFindFileCaseInsensitive(lsDataDir, lsExpectedExe);

        if (lsExe == null)
        {
            // Fallback discriminator when EXE is absent: UW2 has SCD.ARK in DATA, UW1 does not.
            bool lbHasScd = fFindFileCaseInsensitive(lsDataDir, "SCD.ARK") != null;
            bool lbWantUw2 = pOGame.Game == UWGame.Uw2;

            if (lbHasScd != lbWantUw2)
                return null;
        }

        return lsDataDir;
    }

    private static string fFindImageInSingleDir(string psDir)
    {
        string[] lsFiles = Directory.GetFiles(psDir);

        for (int i = 0; i < lsFiles.Length; i++)
        {
            string lsName = Path.GetFileName(lsFiles[i]);

            if (string.Equals(lsName, UWGogInstall.ImageFileName, StringComparison.OrdinalIgnoreCase))
                return lsFiles[i];
        }

        for (int i = 0; i < lsFiles.Length; i++)
        {
            string lsName = Path.GetFileName(lsFiles[i]);

            if (string.Equals(lsName, UWGogInstall.SteamImageFileName, StringComparison.OrdinalIgnoreCase))
                return lsFiles[i];
        }

        return null;
    }

    private static string fFindSubDirCaseInsensitive(string psParent, string psName)
    {
        if (string.IsNullOrEmpty(psParent) || !Directory.Exists(psParent))
            return null;

        string lsExact = Path.Combine(psParent, psName);

        if (Directory.Exists(lsExact))
            return lsExact;

        string[] lsDirs = Directory.GetDirectories(psParent);

        for (int i = 0; i < lsDirs.Length; i++)
        {
            if (string.Equals(Path.GetFileName(lsDirs[i]), psName, StringComparison.OrdinalIgnoreCase))
                return lsDirs[i];
        }

        return null;
    }

    private static string fFindFileCaseInsensitive(string psDir, string psName)
    {
        if (string.IsNullOrEmpty(psDir) || !Directory.Exists(psDir))
            return null;

        string lsExact = Path.Combine(psDir, psName);

        if (File.Exists(lsExact))
            return lsExact;

        string[] lsFiles = Directory.GetFiles(psDir);

        for (int i = 0; i < lsFiles.Length; i++)
        {
            if (string.Equals(Path.GetFileName(lsFiles[i]), psName, StringComparison.OrdinalIgnoreCase))
                return lsFiles[i];
        }

        return null;
    }

    private static void fAddUnique(List<string> pOList, string psPath)
    {
        if (string.IsNullOrEmpty(psPath))
            return;

        for (int i = 0; i < pOList.Count; i++)
        {
            if (string.Equals(pOList[i], psPath, StringComparison.OrdinalIgnoreCase))
                return;
        }

        pOList.Add(psPath);
    }
}
