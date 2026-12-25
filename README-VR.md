# Underworld Revisited VR

An unofficial **PCVR & standalone Meta Quest 3** VR port of [**Underworld Revisited**](README.md) — an open-source Unity reimplementation of **Ultima Underworld: The Stygian Abyss** (1992) and **Ultima Underworld II: Labyrinth of Worlds** (1993).

- **Downloads:** [itch.io](https://dennismac.itch.io/underworld-vr) · [SideQuest](https://sidequestvr.com/app/65697/underworld-revisited-vr-unofficial-port)
- **Meta Quest 3 Setup Guide:** [Docs/QUEST3-SETUP.md](Docs/QUEST3-SETUP.md)
- **VR Release Notes:** [VR-CHANGELOG.md](VR-CHANGELOG.md)
- **Upstream Project (Flat-Screen):** [PQMarine/UnderworldRevisited](https://github.com/PQMarine/UnderworldRevisited) ([README.md](README.md))

> **Game Data Required:** This repository and its releases contain **no copyrighted Ultima Underworld assets**. You must supply your own legally owned copy of Ultima Underworld I and/or II from **GOG.com**, **Steam**, or the **EA App**.

---

## VR Features

Built on top of Underworld Revisited's faithful rules, saves, and Remastered URP renderer (all VR hooks are isolated behind `UWVrMode` so upstream's core rules and flat-screen scene stay intact):

- **PCVR & Standalone Meta Quest 3** via Unity OpenXR & Meta OpenXR (`Multi-view` stereo rendering)
- **VR Locomotion & Comfort:** Head-oriented thumbstick movement, snap/smooth turning pivoted around the HMD, wall-deflection view rotation disabled for comfort, and one-click height/pose recentering
- **3D Hands, Weapons & Haptics:** Procedural pixelated 3D hands matched to character skin tone, runtime 3D voxelized held weapons and shields generated from `OBJECTS.GR`, HMD-steered melee & ranged aiming, and weapon/UI haptic feedback
- **Native World-Space VR UI** *(default; cycle with Left **X** / **F8** between `VR UI`, `Original Overlay`, and `Blank`)*:
  - **Satchel Board** (`Left Y`) — world-space inventory, paperdoll gear, nested containers, and character stats
  - **Rune Tablet** (`Right Grip` hold) — world-space rune grimoire & quick-cast (`Right Grip` tap)
  - **8-Wedge Quick-Cast Wheel** (`Right Stick Click`) — radial favorites mapped to the action bar
  - **Diegetic HUD** — floating parchment Message Scroll, Overhead Compass, Inner-Wrist Health/Mana flasks, World-Space Hover Tooltips, and Combat Reticle
  - **Original 2D Overlay** — offscreen-to-quad bridge for menus, character creation, automap, conversations, and classic fallback
- **Zero-Cable Meta Quest 3 Setup:** Built-in first-run VR setup screen with a local LAN Wi-Fi browser uploader (drop your single `game.gog` or `game.bin` right from a PC/phone browser) plus USB / SideQuest / ADB folder support

---

## VR Controls

| Input | Action |
|---|---|
| **Left Thumbstick** | Move (head-oriented) |
| **Right Thumbstick Left / Right** | Snap Turn (or Smooth Turn) |
| **Right Thumbstick Up / Down** | Hover / Fly, or scroll lists in VR panels |
| **Right Trigger** | Interact (Tap = pick up / open / use / talk, Hold = direct use), Attack in Combat, Click VR UI |
| **Left Grip** | Draw / Sheathe Weapon (Combat Mode) |
| **Right Grip** | Tap = Quick-Cast prepared rune spell · Hold = Toggle Rune Tablet |
| **Right Stick Click (R3)** | Quick-Cast Wheel (Hold + Tilt + Release, or Tap to toggle) |
| **Left X** *(or `F8`)* | Cycle VR UI Mode (`VR UI` → `Blank` → `Original Overlay`) |
| **Left Y** | Toggle World-Space Satchel Board (Inventory, Gear, Containers, Stats) |
| **Right A** | Jump / Confirm |
| **Right B** | Look / Inspect / Cancel spell / Close VR panels |
| **Left Stick Click (L3)** *(or `F9`)* | Recenter VR height & UI |
| **Left Menu** | Pause Menu (or Setup Menu on Main Menu) |

---

## Building From Source

1. Install **Unity 6000.6.8f1** (with Android Build Support + IL2CPP if building for Quest 3).
2. Clone the `VR` branch:
   ```bash
   git clone -b VR https://github.com/DennisMac/UnderworldRevisited.git
   ```
3. Open the project in Unity and make sure **`Assets/UW_VR.unity`** is scene `0` in **File → Build Profiles**.
4. **PCVR:** Build for Windows x86_64 with an active OpenXR runtime (Quest Link, Virtual Desktop, or SteamVR).
5. **Meta Quest 3:** Follow the Android / OpenXR checklist in [Docs/QUEST3-SETUP.md](Docs/QUEST3-SETUP.md#building-the-quest-3-apk-in-unity-developer-notes) (Android IL2CPP, ARM64, Vulkan, API 32, package ID `com.DennisMac.UnderworldRevisitedVR`).
6. *(Optional)* Verify the engine-free core builds outside Unity:
   ```bash
   dotnet build Core/UWDataImport.csproj
   ```

---

## Credits & License

- Built on [**Underworld Revisited**](https://github.com/PQMarine/UnderworldRevisited) by **PQMarine** (see [README.md](README.md) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)).
- Released under the **MIT License** — see [LICENSE](LICENSE).
- Underworld Revisited VR is a free, non-commercial fan project and is not affiliated with or endorsed by the owners of the Ultima Underworld rights.
