using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UWDataImport.UWData;

/// <summary>
/// Lightweight, zero-dependency local Wi-Fi HTTP uploader for standalone Meta Quest 3 setup.
///
/// Uses System.Net.Sockets.TcpListener (reliable on Android ARM64 IL2CPP without HttpListener quirks).
/// Only runs while the VR Quest Setup Screen is open:
///   - Displays http://<quest-lan-ip>:8080 inside the headset.
///   - Any PC, Mac, or phone on the same Wi-Fi opens that URL in a browser and uploads either:
///       * a whole UW1 / UW2 folder (or individual files like game.gog / game.bin), OR
///       * a .zip archive of their UW1 / UW2 installation.
///   - Streams uploads straight to disk inside Application.persistentDataPath/GameFiles/UW1 (or UW2)
///     so large disc images never spike headset RAM and require zero Android storage permissions.
/// </summary>
public sealed class UWVrWifiUploader : IDisposable
{
    private const int DefaultPort = 8080;
    private const int MaxPortAttempts = 10;
    private const int IoBufferBytes = 64 * 1024;
    private const long MaxSingleUploadBytes = 512L * 1024L * 1024L; // 512 MB safety cap

    private readonly object mOLock = new object();
    private TcpListener mOListener;
    private Thread mOAcceptThread;
    private volatile bool mbRunning;

    private string msUrl = string.Empty;
    private string msStatus = "Wi-Fi uploader idle";
    private int miFilesReceived;
    private long mlBytesReceived;
    private int miUploadRevision;

    public bool IsRunning => mbRunning;
    public int Port { get; private set; }

    public string Url
    {
        get { lock (mOLock) { return msUrl; } }
    }

    public string StatusMessage
    {
        get { lock (mOLock) { return msStatus; } }
    }

    public int FilesReceived
    {
        get { lock (mOLock) { return miFilesReceived; } }
    }

    public long BytesReceived
    {
        get { lock (mOLock) { return mlBytesReceived; } }
    }

    /// <summary>Incremented every time a file or zip finishes writing to disk.</summary>
    public int UploadRevision
    {
        get { lock (mOLock) { return miUploadRevision; } }
    }

    public bool Start()
    {
        if (mbRunning)
            return true;

        UWQuestDataManager.EnsureFoldersCreated();

        for (int liOffset = 0; liOffset < MaxPortAttempts; liOffset++)
        {
            int liPort = DefaultPort + liOffset;

            try
            {
                TcpListener lOListener = new TcpListener(IPAddress.Any, liPort);
                lOListener.Start();

                mOListener = lOListener;
                Port = liPort;
                mbRunning = true;

                string lsIp = fGetLocalIpv4Address();

                lock (mOLock)
                {
                    msUrl = string.IsNullOrEmpty(lsIp)
                        ? ("Connect Quest to Wi-Fi (port " + liPort + ")")
                        : ("http://" + lsIp + ":" + liPort);
                    msStatus = string.IsNullOrEmpty(lsIp)
                        ? "No Wi-Fi network detected — connect Quest to Wi-Fi or use USB"
                        : "Ready — open URL on your PC or phone browser";
                }

                mOAcceptThread = new Thread(fAcceptLoop)
                {
                    Name = "UWVrWifiUploader",
                    IsBackground = true
                };
                mOAcceptThread.Start();

                Debug.Log("[UWVrWifiUploader] Listening on " + Url);
                return true;
            }
            catch (SocketException)
            {
                // Port in use; try next port.
            }
            catch (Exception lOError)
            {
                lock (mOLock)
                {
                    msStatus = "Wi-Fi uploader unavailable: " + lOError.Message;
                }

                return false;
            }
        }

        lock (mOLock)
        {
            msStatus = "Could not bind local Wi-Fi port (8080-8089 busy)";
        }

        return false;
    }

    public void Stop()
    {
        mbRunning = false;

        try
        {
            mOListener?.Stop();
        }
        catch (Exception)
        {
        }

        mOListener = null;

        lock (mOLock)
        {
            msStatus = "Wi-Fi uploader stopped";
        }
    }

    public void Dispose()
    {
        Stop();
    }

    // ------------------------------------------------- Accept & HTTP/1.1 Handling

    private void fAcceptLoop()
    {
        while (mbRunning)
        {
            TcpClient lOClient = null;

            try
            {
                TcpListener lOListener = mOListener;

                if (lOListener == null)
                    break;

                lOClient = lOListener.AcceptTcpClient();
            }
            catch (SocketException)
            {
                if (!mbRunning)
                    break;

                continue;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception)
            {
                if (!mbRunning)
                    break;

                continue;
            }

            if (lOClient != null)
            {
                ThreadPool.QueueUserWorkItem(fHandleClient, lOClient);
            }
        }
    }

    private void fHandleClient(object pOState)
    {
        TcpClient lOClient = (TcpClient)pOState;

        try
        {
            lOClient.ReceiveTimeout = 30000;
            lOClient.SendTimeout = 30000;

            using (lOClient)
            using (NetworkStream lOStream = lOClient.GetStream())
            {
                if (!fReadRequestHeaders(lOStream, out string lsMethod, out string lsRawTarget, out Dictionary<string, string> lOHeaders, out byte[] lyInitialBody, out int liInitialLen))
                    return;

                string lsPath = lsRawTarget;
                string lsQuery = string.Empty;
                int liQ = lsRawTarget.IndexOf('?');

                if (liQ >= 0)
                {
                    lsPath = lsRawTarget.Substring(0, liQ);
                    lsQuery = lsRawTarget.Substring(liQ + 1);
                }

                if (string.Equals(lsMethod, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    if (lsPath == "/" || lsPath == "/index.html")
                    {
                        fSendResponse(lOStream, 200, "OK", "text/html; charset=utf-8", fBuildHtmlPage());
                        return;
                    }

                    if (lsPath == "/status")
                    {
                        fSendResponse(lOStream, 200, "OK", "application/json; charset=utf-8", fBuildStatusJson());
                        return;
                    }

                    fSendResponse(lOStream, 404, "Not Found", "text/plain; charset=utf-8", "Not found");
                    return;
                }

                if (string.Equals(lsMethod, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    long llContentLength = 0;

                    if (lOHeaders.TryGetValue("content-length", out string lsLen) && long.TryParse(lsLen, out long llParsed))
                        llContentLength = llParsed;

                    if (llContentLength <= 0 || llContentLength > MaxSingleUploadBytes)
                    {
                        fSendResponse(lOStream, 400, "Bad Request", "application/json; charset=utf-8", "{\"ok\":false,\"error\":\"Invalid or oversized upload\"}");
                        return;
                    }

                    // Honor HTTP/1.1 100-continue if the client sent Expect: 100-continue.
                    if (lOHeaders.TryGetValue("expect", out string lsExpect)
                        && lsExpect.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        byte[] lyCont = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                        lOStream.Write(lyCont, 0, lyCont.Length);
                    }

                    Dictionary<string, string> lOParams = fParseQuery(lsQuery);
                    string lsGame = lOParams.TryGetValue("game", out string lsG) ? lsG : "uw1";
                    bool lbUw2 = string.Equals(lsGame, "uw2", StringComparison.OrdinalIgnoreCase);

                    if (lsPath == "/upload")
                    {
                        string lsRelPath = lOParams.TryGetValue("path", out string lsP) ? lsP : string.Empty;
                        string lsResultJson = fHandleSingleFileUpload(lOStream, lyInitialBody, liInitialLen, llContentLength, lbUw2, lsRelPath);
                        fSendResponse(lOStream, 200, "OK", "application/json; charset=utf-8", lsResultJson);
                        return;
                    }

                    if (lsPath == "/upload-zip")
                    {
                        string lsResultJson = fHandleZipUpload(lOStream, lyInitialBody, liInitialLen, llContentLength, lbUw2);
                        fSendResponse(lOStream, 200, "OK", "application/json; charset=utf-8", lsResultJson);
                        return;
                    }
                }

                fSendResponse(lOStream, 405, "Method Not Allowed", "text/plain; charset=utf-8", "Method not allowed");
            }
        }
        catch (Exception lOError)
        {
            if (mbRunning)
                Debug.LogWarning("[UWVrWifiUploader] Client error: " + lOError.Message);
        }
    }

    private string fHandleSingleFileUpload(NetworkStream pOStream, byte[] pyInitial, int piInitialLen, long plContentLength, bool pbUw2, string psRelativePath)
    {
        string lsTargetRoot = pbUw2 ? UWQuestDataManager.Uw2Folder : UWQuestDataManager.Uw1Folder;
        string lsSafeTarget = fResolveSafeTargetPath(lsTargetRoot, psRelativePath);

        if (lsSafeTarget == null)
            return "{\"ok\":false,\"error\":\"Invalid file path\"}";

        string lsDisplayName = Path.GetFileName(lsSafeTarget);
        fSetStatus("Receiving " + (pbUw2 ? "UW2" : "UW1") + ": " + lsDisplayName + "...");

        try
        {
            string lsDir = Path.GetDirectoryName(lsSafeTarget);

            if (!string.IsNullOrEmpty(lsDir))
                Directory.CreateDirectory(lsDir);

            string lsTemp = lsSafeTarget + ".part";
            long llWritten = fStreamBodyToFile(pOStream, pyInitial, piInitialLen, plContentLength, lsTemp);

            if (File.Exists(lsSafeTarget))
                File.Delete(lsSafeTarget);

            File.Move(lsTemp, lsSafeTarget);

            lock (mOLock)
            {
                miFilesReceived++;
                mlBytesReceived += llWritten;
                miUploadRevision++;
                msStatus = "Received " + (pbUw2 ? "UW2" : "UW1") + ": " + lsDisplayName + " (" + fFormatSize(llWritten) + ")";
            }

            return "{\"ok\":true,\"file\":\"" + fEscapeJson(lsDisplayName) + "\",\"bytes\":" + llWritten + "}";
        }
        catch (Exception lOError)
        {
            fSetStatus("Upload failed: " + lOError.Message);
            return "{\"ok\":false,\"error\":\"" + fEscapeJson(lOError.Message) + "\"}";
        }
    }

    private string fHandleZipUpload(NetworkStream pOStream, byte[] pyInitial, int piInitialLen, long plContentLength, bool pbUw2)
    {
        string lsTargetRoot = pbUw2 ? UWQuestDataManager.Uw2Folder : UWQuestDataManager.Uw1Folder;
        string lsGameLabel = pbUw2 ? "UW2" : "UW1";
        string lsTempZip = Path.Combine(UWQuestDataManager.GameFilesRoot, ".upload_" + lsGameLabel + "_" + Guid.NewGuid().ToString("N") + ".zip");

        fSetStatus("Receiving " + lsGameLabel + " ZIP (" + fFormatSize(plContentLength) + ")...");

        try
        {
            Directory.CreateDirectory(lsTargetRoot);
            long llZipBytes = fStreamBodyToFile(pOStream, pyInitial, piInitialLen, plContentLength, lsTempZip);

            fSetStatus("Extracting " + lsGameLabel + " ZIP...");
            int liExtracted = 0;

            using (ZipArchive lOZip = ZipFile.OpenRead(lsTempZip))
            {
                for (int i = 0; i < lOZip.Entries.Count; i++)
                {
                    ZipArchiveEntry lOEntry = lOZip.Entries[i];

                    if (string.IsNullOrEmpty(lOEntry.Name))
                        continue;

                    string lsDest = fResolveSafeTargetPath(lsTargetRoot, lOEntry.FullName);

                    if (lsDest == null)
                        continue;

                    string lsDir = Path.GetDirectoryName(lsDest);

                    if (!string.IsNullOrEmpty(lsDir))
                        Directory.CreateDirectory(lsDir);

                    using (Stream lOSrc = lOEntry.Open())
                    using (FileStream lODst = new FileStream(lsDest, FileMode.Create, FileAccess.Write, FileShare.None, IoBufferBytes))
                    {
                        lOSrc.CopyTo(lODst, IoBufferBytes);
                    }

                    liExtracted++;
                }
            }

            lock (mOLock)
            {
                miFilesReceived += liExtracted;
                mlBytesReceived += llZipBytes;
                miUploadRevision++;
                msStatus = "Extracted " + liExtracted + " files into " + lsGameLabel + "!";
            }

            return "{\"ok\":true,\"extracted\":" + liExtracted + ",\"bytes\":" + llZipBytes + "}";
        }
        catch (Exception lOError)
        {
            fSetStatus("ZIP upload failed: " + lOError.Message);
            return "{\"ok\":false,\"error\":\"" + fEscapeJson(lOError.Message) + "\"}";
        }
        finally
        {
            try
            {
                if (File.Exists(lsTempZip))
                    File.Delete(lsTempZip);
            }
            catch (Exception)
            {
            }
        }
    }

    private static long fStreamBodyToFile(NetworkStream pOStream, byte[] pyInitial, int piInitialLen, long plContentLength, string psFilePath)
    {
        long llRemaining = plContentLength;
        long llTotal = 0;

        using (FileStream lOFile = new FileStream(psFilePath, FileMode.Create, FileAccess.Write, FileShare.None, IoBufferBytes))
        {
            if (piInitialLen > 0)
            {
                int liTake = (int)Math.Min(piInitialLen, llRemaining);
                lOFile.Write(pyInitial, 0, liTake);
                llRemaining -= liTake;
                llTotal += liTake;
            }

            byte[] lyBuf = new byte[IoBufferBytes];

            while (llRemaining > 0)
            {
                int liToRead = (int)Math.Min(lyBuf.Length, llRemaining);
                int liRead = pOStream.Read(lyBuf, 0, liToRead);

                if (liRead <= 0)
                    throw new EndOfStreamException("Connection closed before upload completed.");

                lOFile.Write(lyBuf, 0, liRead);
                llRemaining -= liRead;
                llTotal += liRead;
            }
        }

        return llTotal;
    }

    private static string fResolveSafeTargetPath(string psRootDir, string psRelativePath)
    {
        if (string.IsNullOrWhiteSpace(psRelativePath))
            return null;

        string lsClean = psRelativePath.Replace('\\', '/').TrimStart('/');

        if (string.IsNullOrWhiteSpace(lsClean) || lsClean.Contains(".."))
            return null;

        string[] lsParts = lsClean.Split('/');
        List<string> lOSafeParts = new List<string>(lsParts.Length);

        for (int i = 0; i < lsParts.Length; i++)
        {
            string lsPart = lsParts[i].Trim();

            if (string.IsNullOrEmpty(lsPart) || lsPart == "." || lsPart == "..")
                continue;

            // Reject drive prefixes or illegal control characters.
            if (lsPart.IndexOf(':') >= 0)
                return null;

            lOSafeParts.Add(lsPart);
        }

        if (lOSafeParts.Count == 0)
            return null;

        string lsFullRoot = Path.GetFullPath(psRootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string lsCombined = Path.GetFullPath(Path.Combine(lsFullRoot, Path.Combine(lOSafeParts.ToArray())));

        if (!lsCombined.StartsWith(lsFullRoot, StringComparison.OrdinalIgnoreCase))
            return null;

        return lsCombined;
    }

    // ------------------------------------------------- HTTP Parsing & Responses

    private static bool fReadRequestHeaders(
        NetworkStream pOStream,
        out string psMethod,
        out string psTarget,
        out Dictionary<string, string> pOHeaders,
        out byte[] pyInitialBody,
        out int piInitialLen)
    {
        psMethod = null;
        psTarget = null;
        pOHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        pyInitialBody = null;
        piInitialLen = 0;

        byte[] lyBuf = new byte[16384];
        int liTotal = 0;
        int liHeaderEnd = -1;

        while (liTotal < lyBuf.Length)
        {
            int liRead = pOStream.Read(lyBuf, liTotal, lyBuf.Length - liTotal);

            if (liRead <= 0)
                return false;

            liTotal += liRead;
            liHeaderEnd = fFindHeaderTerminator(lyBuf, liTotal);

            if (liHeaderEnd >= 0)
                break;
        }

        if (liHeaderEnd < 0)
            return false;

        string lsHeaderText = Encoding.ASCII.GetString(lyBuf, 0, liHeaderEnd);
        string[] lsLines = lsHeaderText.Split(new[] { "\r\n" }, StringSplitOptions.None);

        if (lsLines.Length == 0)
            return false;

        string[] lsReqLine = lsLines[0].Split(' ');

        if (lsReqLine.Length < 2)
            return false;

        psMethod = lsReqLine[0];
        psTarget = lsReqLine[1];

        for (int i = 1; i < lsLines.Length; i++)
        {
            int liColon = lsLines[i].IndexOf(':');

            if (liColon <= 0)
                continue;

            string lsKey = lsLines[i].Substring(0, liColon).Trim().ToLowerInvariant();
            string lsVal = lsLines[i].Substring(liColon + 1).Trim();
            pOHeaders[lsKey] = lsVal;
        }

        int liBodyStart = liHeaderEnd + 4;
        piInitialLen = Math.Max(0, liTotal - liBodyStart);

        if (piInitialLen > 0)
        {
            pyInitialBody = new byte[piInitialLen];
            Buffer.BlockCopy(lyBuf, liBodyStart, pyInitialBody, 0, piInitialLen);
        }

        return true;
    }

    private static int fFindHeaderTerminator(byte[] pyBuf, int piLen)
    {
        for (int i = 0; i <= piLen - 4; i++)
        {
            if (pyBuf[i] == '\r' && pyBuf[i + 1] == '\n' && pyBuf[i + 2] == '\r' && pyBuf[i + 3] == '\n')
                return i;
        }

        return -1;
    }

    private static void fSendResponse(NetworkStream pOStream, int piCode, string psReason, string psContentType, string psBody)
    {
        byte[] lyBody = Encoding.UTF8.GetBytes(psBody ?? string.Empty);
        string lsHeaders = "HTTP/1.1 " + piCode + " " + psReason + "\r\n"
            + "Content-Type: " + psContentType + "\r\n"
            + "Content-Length: " + lyBody.Length + "\r\n"
            + "Cache-Control: no-store\r\n"
            + "Connection: close\r\n\r\n";
        byte[] lyHead = Encoding.ASCII.GetBytes(lsHeaders);

        pOStream.Write(lyHead, 0, lyHead.Length);

        if (lyBody.Length > 0)
            pOStream.Write(lyBody, 0, lyBody.Length);

        pOStream.Flush();
    }

    private static Dictionary<string, string> fParseQuery(string psQuery)
    {
        Dictionary<string, string> lOResult = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrEmpty(psQuery))
            return lOResult;

        string[] lsPairs = psQuery.Split('&');

        for (int i = 0; i < lsPairs.Length; i++)
        {
            int liEq = lsPairs[i].IndexOf('=');

            if (liEq <= 0)
                continue;

            string lsK = Uri.UnescapeDataString(lsPairs[i].Substring(0, liEq).Replace('+', ' '));
            string lsV = Uri.UnescapeDataString(lsPairs[i].Substring(liEq + 1).Replace('+', ' '));
            lOResult[lsK] = lsV;
        }

        return lOResult;
    }

    private string fBuildStatusJson()
    {
        bool lbUw1 = UWQuestDataManager.TryDetectGame(UWGameProfiles.Uw1, out _, out _);
        bool lbUw2 = UWQuestDataManager.TryDetectGame(UWGameProfiles.Uw2, out _, out _);

        return "{\"uw1\":" + (lbUw1 ? "true" : "false")
            + ",\"uw2\":" + (lbUw2 ? "true" : "false")
            + ",\"files\":" + FilesReceived
            + ",\"status\":\"" + fEscapeJson(StatusMessage) + "\"}";
    }

    private void fSetStatus(string psMessage)
    {
        lock (mOLock)
        {
            msStatus = psMessage;
        }
    }

    private static string fGetLocalIpv4Address()
    {
        try
        {
            foreach (NetworkInterface lONic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (lONic.OperationalStatus != OperationalStatus.Up)
                    continue;

                if (lONic.NetworkInterfaceType == NetworkInterfaceType.Loopback
                    || lONic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    continue;

                IPInterfaceProperties lOProps = lONic.GetIPProperties();

                foreach (UnicastIPAddressInformation lOAddr in lOProps.UnicastAddresses)
                {
                    if (lOAddr.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;

                    string lsIp = lOAddr.Address.ToString();

                    if (lsIp.StartsWith("127.") || lsIp.StartsWith("169.254."))
                        continue;

                    return lsIp;
                }
            }
        }
        catch (Exception)
        {
        }

        try
        {
            using (Socket lOSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
            {
                lOSocket.Connect("8.8.8.8", 65530);

                if (lOSocket.LocalEndPoint is IPEndPoint lOEnd)
                    return lOEnd.Address.ToString();
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    private static string fFormatSize(long plBytes)
    {
        if (plBytes >= 1024 * 1024)
            return (plBytes / (1024f * 1024f)).ToString("F1") + " MB";

        if (plBytes >= 1024)
            return (plBytes / 1024f).ToString("F0") + " KB";

        return plBytes + " B";
    }

    private static string fEscapeJson(string psText)
    {
        if (string.IsNullOrEmpty(psText))
            return string.Empty;

        return psText.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
    }

    // ------------------------------------------------- Browser Upload Page HTML

    private static string fBuildHtmlPage()
    {
        return @"<!DOCTYPE html>
<html lang=""en"">
<head>
<meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<title>Underworld Revisited VR — Quest 3 Game Data Uploader</title>
<style>
  body { font-family: system-ui, -apple-system, Segoe UI, sans-serif; background:#14110e; color:#f4ead2; margin:0; padding:24px; }
  .wrap { max-width:740px; margin:0 auto; }
  h1 { color:#f5ce6b; margin:0 0 8px; font-size:26px; }
  p.sub { color:#b8ae99; margin:0 0 20px; line-height:1.5; }
  .grid { display:grid; grid-template-columns:1fr 1fr; gap:14px; margin-bottom:20px; }
  .card { background:#1e1914; border:1px solid #59462a; border-radius:10px; padding:16px; }
  .badge { display:inline-block; padding:3px 10px; border-radius:999px; font-size:12px; font-weight:700; margin-top:6px; }
  .ok { background:#1d4a2a; color:#8ef0a4; }
  .miss { background:#45241c; color:#f5a08c; }
  .panel { background:#1b1713; border:1px solid #6b532f; border-radius:10px; padding:18px; margin-bottom:16px; }
  label { display:block; font-weight:600; margin-bottom:8px; color:#f5ce6b; }
  select, input[type=file] { width:100%; box-sizing:border-box; padding:10px; border-radius:8px; background:#110e0b; color:#f4ead2; border:1px solid #59462a; margin-bottom:12px; }
  button { background:#c28d38; color:#14110e; border:none; border-radius:8px; padding:11px 18px; font-weight:700; font-size:15px; cursor:pointer; }
  button:disabled { opacity:0.45; cursor:default; }
  .bar { height:12px; background:#0d0b09; border-radius:999px; overflow:hidden; margin-top:12px; border:1px solid #4a3a22; }
  .fill { height:100%; width:0%; background:linear-gradient(90deg,#c28d38,#f5ce6b); transition:width 0.15s; }
  #log { margin-top:12px; font-family:ui-monospace,Consolas,monospace; font-size:13px; color:#d8cfb9; white-space:pre-wrap; }
  @media (max-width:600px) { .grid { grid-template-columns:1fr; } }
</style>
</head>
<body>
<div class=""wrap"">
  <h1>Underworld Revisited VR — Game Data Upload</h1>
  <p class=""sub"">Upload your legally owned <b>Ultima Underworld 1</b> or <b>2</b> files directly to your Meta Quest 3 over local Wi-Fi.<br>
  <b>GOG / Steam / EA App users:</b> You do <b>not</b> need the whole folder (skip DOSBox/extras) — just upload the single <code>game.gog</code> or <code>game.bin</code> file! (One image contains both UW1 &amp; UW2.)</p>

  <div class=""grid"">
    <div class=""card"">
      <div><b>Ultima Underworld I</b></div>
      <div id=""uw1Badge"" class=""badge miss"">Checking...</div>
    </div>
    <div class=""card"">
      <div><b>Ultima Underworld II</b></div>
      <div id=""uw2Badge"" class=""badge miss"">Checking...</div>
    </div>
  </div>

  <div class=""panel"">
    <label for=""gameSel"">1. Choose Target Game</label>
    <select id=""gameSel"">
      <option value=""uw1"">Ultima Underworld I (The Stygian Abyss)</option>
      <option value=""uw2"">Ultima Underworld II (Labyrinth of Worlds)</option>
    </select>

    <label for=""filesInput"">2A. Recommended (GOG / Steam / EA): Upload ONLY <code>game.gog</code> or <code>game.bin</code></label>
    <input id=""filesInput"" type=""file"" multiple>
    <button id=""btnFiles"" onclick=""uploadFiles('filesInput')"">Upload Selected File(s)</button>
  </div>

  <div class=""panel"">
    <label for=""zipFile"">2B. Extracted DOS Copy / Save Games: Upload a .ZIP Archive</label>
    <input id=""zipFile"" type=""file"" accept="".zip"">
    <button id=""btnZip"" onclick=""uploadZip()"">Upload &amp; Extract ZIP</button>

    <label for=""folderInput"" style=""margin-top:16px;"">2C. Or Select an Extracted DOS Folder (DATA, CRIT, CUTS, SOUND, UW.EXE)</label>
    <input id=""folderInput"" type=""file"" webkitdirectory directory multiple>
    <button id=""btnFolder"" onclick=""uploadFiles('folderInput')"">Upload Folder</button>

    <div class=""bar""><div id=""prog"" class=""fill""></div></div>
    <div id=""log"">Ready.</div>
  </div>
</div>
<script>
async function refreshStatus() {
  try {
    const r = await fetch('/status');
    const s = await r.json();
    const b1 = document.getElementById('uw1Badge');
    const b2 = document.getElementById('uw2Badge');
    b1.textContent = s.uw1 ? 'Ready on Quest!' : 'Not installed yet';
    b1.className = 'badge ' + (s.uw1 ? 'ok' : 'miss');
    b2.textContent = s.uw2 ? 'Ready on Quest!' : 'Not installed yet';
    b2.className = 'badge ' + (s.uw2 ? 'ok' : 'miss');
  } catch (e) {}
}
function setBusy(b) {
  document.getElementById('btnZip').disabled = b;
  document.getElementById('btnFolder').disabled = b;
  document.getElementById('btnFiles').disabled = b;
}
function setProgress(pct, msg) {
  document.getElementById('prog').style.width = Math.max(0, Math.min(100, pct)) + '%';
  document.getElementById('log').textContent = msg;
}
async function uploadZip() {
  const inp = document.getElementById('zipFile');
  if (!inp.files || !inp.files.length) { setProgress(0, 'Pick a .zip file first.'); return; }
  const game = document.getElementById('gameSel').value;
  const file = inp.files[0];
  setBusy(true);
  setProgress(15, 'Uploading ' + file.name + ' (' + (file.size / 1048576).toFixed(1) + ' MB)...');
  try {
    const res = await fetch('/upload-zip?game=' + encodeURIComponent(game), { method: 'POST', body: file });
    const data = await res.json();
    if (data.ok) setProgress(100, 'Done! Extracted ' + data.extracted + ' files. Click LAUNCH GAME in VR.');
    else setProgress(0, 'Error: ' + (data.error || 'Upload failed'));
  } catch (e) { setProgress(0, 'Upload failed: ' + e); }
  setBusy(false);
  refreshStatus();
}
async function uploadFiles(inputId) {
  const inp = document.getElementById(inputId);
  if (!inp.files || !inp.files.length) { setProgress(0, 'Pick a folder or file(s) first.'); return; }
  const game = document.getElementById('gameSel').value;
  const list = Array.from(inp.files);
  setBusy(true);
  let done = 0;
  for (const f of list) {
    const rel = f.webkitRelativePath && f.webkitRelativePath.length ? f.webkitRelativePath : f.name;
    setProgress((done / list.length) * 100, 'Uploading (' + (done + 1) + '/' + list.length + '): ' + rel);
    try {
      const res = await fetch('/upload?game=' + encodeURIComponent(game) + '&path=' + encodeURIComponent(rel), { method: 'POST', body: f });
      const data = await res.json();
      if (!data.ok) { setProgress(0, 'Failed on ' + rel + ': ' + (data.error || 'error')); setBusy(false); return; }
    } catch (e) { setProgress(0, 'Failed on ' + rel + ': ' + e); setBusy(false); return; }
    done++;
  }
  setProgress(100, 'All ' + done + ' file(s) uploaded! Click LAUNCH GAME in VR.');
  setBusy(false);
  refreshStatus();
}
refreshStatus();
setInterval(refreshStatus, 4000);
</script>
</body>
</html>";
    }
}
