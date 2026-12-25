# Underworld Revisited VR — Meta Quest 3 Setup Guide

**Underworld Revisited VR** does **not** include any copyrighted Ultima Underworld game files.  
To play on Meta Quest 3, you must copy your own legally owned **Ultima Underworld I** and/or **Ultima Underworld II** files (from **GOG.com**, **Steam**, **EA App**, or an extracted DOS installation) onto your headset using **either** of the two methods below.

---

## What to Copy (Skip DOSBox & Extras!)

You do **not** need to copy the entire GOG/Steam installation folder (no DOSBox, uninstallers, icons, or extra files). Only copy **one** of the following:

| Store / Source | Minimum Required Files |
|---|---|
| **GOG.com** *(Easiest)* | **ONLY the single `game.gog` file** (~33 MB — contains all of UW1 & UW2!). *(Do not copy `UNDEROM1` alone — in the GOG install, `UNDEROM1/DATA` only holds `UW.CFG`, while all game data lives inside `game.gog`.)* |
| **Steam** | **ONLY the single `game.bin` file** (from `steamapps/common/Ultima Underworld I` or `II`) |
| **EA App** | **ONLY the single `DATA/game.bin` file** |
| **Loose DOS / Extracted Copy** | `DATA/` (with `LEV.ARK`), `CRIT/`, `CUTS/`, `SOUND/`, and `UW.EXE` (or `UW2.EXE`) |

> **Optional:** If you want to bring over existing PC save games from GOG/Steam, you can also copy your `UNDEROM1/SAVE1–SAVE4` (or `UNDEROM2/SAVE1–SAVE4`) folders alongside `game.gog` / `game.bin`.

---

## Method 1: Local Wi-Fi Browser Upload (Easiest — No USB Cable)

1. Install and launch **Underworld Revisited VR** on your Quest 3 (make sure the Quest 3 and your PC, Mac, or phone are on the **same Wi-Fi network**).
2. On first launch (when no game data is found), the **Quest 3 Game Data Setup** screen opens automatically and displays a local address such as:
   ```
   http://192.168.1.42:8080
   ```
3. Open that URL in any browser on your PC, Mac, or phone.
4. Pick **Ultima Underworld I** or **II**, then:
   - **Recommended (GOG / Steam / EA):** Use **2A** and select **ONLY the single `game.gog` (or `game.bin`) file** — uploads in a few seconds with no extra files!
   - **Loose DOS copy / Save games:** Use **2B** (`.zip` archive) or **2C** (folder upload).
5. Once the upload completes, the status card inside your Quest 3 turns green (**`READY TO PLAY!`**). Point your laser at **`LAUNCH GAME`** and pull the trigger!

---

## Method 2: USB Copy (SideQuest / Meta Quest Developer Hub / ADB)

1. Launch **Underworld Revisited VR** once on your Quest 3 so it automatically creates the empty folders for you.
2. Connect your Quest 3 to your PC via USB and open **SideQuest**, **Meta Quest Developer Hub**, or **ADB**:
   - **UW1 folder:**
     ```
     Android/data/com.DennisMac.UnderworldRevisitedVR/files/GameFiles/UW1
     ```
   - **UW2 folder:**
     ```
     Android/data/com.DennisMac.UnderworldRevisitedVR/files/GameFiles/UW2
     ```
   - Example with ADB:
     ```bash
     adb push "C:\GOG Games\Ultima Underworld\game.gog" /sdcard/Android/data/com.DennisMac.UnderworldRevisitedVR/files/GameFiles/UW1/
     ```
   *(Note: On newer Quest Horizon OS versions, Windows File Explorer over MTP may restrict writing into `Android/data/`. Use SideQuest, Meta Quest Developer Hub, ADB, or Method 1 over Wi-Fi instead.)*
3. Put the headset back on, press **`RESCAN FOLDERS`**, and then **`LAUNCH GAME`**.

---

## Quest 3 VR Controls (In-Progress VR UI)

- **Left Thumbstick:** Move (head-oriented)
- **Right Thumbstick Left/Right:** Snap Turn
- **Right Thumbstick Up/Down:** Hover / Fly, or scroll lists in VR panels
- **Left X:** Cycle VR UI Mode (`Original Overlay` → `In Progress` → `Blank`)
- **Left Y:** Toggle World-Space Satchel Board (Inventory, Gear, Containers, Stats)
- **Left Grip:** Draw / Sheathe Weapon (Combat Mode)
- **Right Trigger:** Interact (Tap = pick up/open/use/talk, Hold = direct use), Attack in Combat, Click VR UI
- **Right Grip:** Tap = Quick-Cast prepared rune spell; Hold = Toggle Rune Tablet
- **Right Stick Click (R3):** Quick-Cast Wheel (Hold + Tilt + Release for instant cast/use, or Tap to toggle)
- **Right A:** Jump / Confirm
- **Right B:** Look / Inspect / Cancel spell / Close VR panels
- **Left Stick Click (L3):** Recenter VR height & UI
- **Left Menu:** Pause Menu

---

## Building the Quest 3 APK in Unity (Developer Notes)

The project is pre-configured for **Android IL2CPP + ARM64 + Vulkan + API 32** with `com.unity.xr.openxr` and `com.unity.xr.meta-openxr`. Before clicking **Build And Run** for the first time:

1. Open **File → Build Profiles** → switch platform to **Android** and ensure `Assets/UW_VR.unity` is enabled as scene `0`.
2. Open **Edit → Project Settings → XR Plug-in Management** (Android tab):
   - Check **OpenXR**.
   - Under **OpenXR → Android tab**:
     - Enable **Meta Quest Support** (and check **Quest 3 / Quest 3S** in its gear icon).
     - Add **Meta Quest Touch Plus Controller Profile** and **Oculus Touch Controller Profile**.
     - Set Render Mode to **Multi-view**.
   - Open **Project Validation** (Android tab) and click **Fix All** if any warnings remain.
3. *(Performance tip)* In `Assets/Settings/UWUniversalRenderer.asset`, disable **Screen Space Ambient Occlusion** for Quest 3 builds to keep stereo rendering locked at 72–90 Hz.
4. *(PCVR Editor Testing)* Press **`F10`** in Play Mode to preview the Quest 3 Game Data Setup Screen and test the local Wi-Fi browser uploader right from your PC!
