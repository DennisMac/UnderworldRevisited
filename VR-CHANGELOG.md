# VR Port Changelog

Changes specific to **Underworld Revisited VR** (`VR` branch). For upstream flat-screen changes, see [CHANGELOG.md](CHANGELOG.md).

## [Unreleased]

### Added
- **In-Headset VR Comfort & Settings (`UWVrSettings`, `UWVrSettingsPanel`, `UWVrComfortVignette`):**
  - Accessible from both the top Setup Bar (**Left Menu → VR**, main menu & pause menu) and the in-dungeon Satchel Board (**Left Y → VR** tab), persisted in `PlayerPrefs` without modifying upstream `UWUserSettings`.
  - Live-tunable **Snap Turn vs Smooth Turn**, **Snap Angle** (`30° / 45° / 60°`), **Smooth Turn Speed** (`60–180°/s`), **Move Direction** (`Head` vs `Left Hand`), **Seated/Standing Height Offset** (`-40 cm` to `+40 cm`) + **Recenter Pose**, **Stereo Comfort Vignette** (`Off / Light / Medium / Strong`), **VR HUD Mode** (`VR UI / Original Overlay / Blank`), and **Reset Defaults**.
- **Authentic original Underworld Paperdoll on VR Satchel Board (`UWVrInventoryBoard`):**
  - Replaced the flat equipment grid with the original game's paperdoll artwork (UW1 leather / UW2 marble), composited character figure + worn armor layers, outward-facing character Left/Right hand/shoulder/ring slots, drop-food-on-head eating, and lower-corner **Bedroll (Sleep/Camp)** and **Boots (Track)** buttons matching the flat-screen modern panel.
- **Synced with upstream `PQMarine/UnderworldRevisited` through `v0.32.0` + headless core refactor (`09a4b55`):**
  - Quick save and quick load, combat log, original frame ordering, unified save path and player host, and engine-free attack/strike/ranged/character-creation core updates.
- Added [README-VR.md](README-VR.md) and [VR-CHANGELOG.md](VR-CHANGELOG.md) to document the VR port without conflicting with upstream docs.

### Changed
- **Native VR UI is now the default HUD mode on startup** (`UWVrUiRig` defaults to `VR UI`; Left **X** / **F8** still cycles `VR UI` → `Blank` → `Original Overlay`).
- Renamed the VR mode-switch toast label from `"In Progress"` to `"VR UI"`.
- Ported VR hooks into upstream's unified classes (`UWAttackScene`, `UWAttackSeatUw1`, `UWSessionAttack`, `UWPlayerStrikeRules`, `UWCharacterCreationScreenBase`, `UWMainMenuUw2`, `UWSpellSeatUw1`, `UWUseSeatUw2`, `UWUiFit`, `UWSessionControllerUw2`).
- Updated VR scripts (`UWVrInput`, `UWVrInventoryBoard`, `UWVrCombatReticle`, `UWVrWeaponVisual`, `UWVrWorldTooltip`, `UWModernBagDrag`) for `v0.32.0`+ session APIs.

### Fixed
- **VR right-stick turning** routed through `UWPlayerMovement.TurnBy(...)` after upstream's `v0.32.0` motion-yaw refactor (`UWVrRig.RotateAroundHead` and `UWVrInput.fApplyYawTurn`).
- **VR HMD-steered melee aiming** preserved across upstream's move of strike probing into `UWPlayerStrikeRules` via an optional `HeadingOverride` on `UWSessionAttack` and HMD pitch sync in `UWAttackScene.WriteInput`.
- **Android package ID alignment:** updated [Docs/QUEST3-SETUP.md](Docs/QUEST3-SETUP.md), [Meta Quest.asset](Assets/Settings/Build%20Profiles/Meta%20Quest.asset), and [UWQuestDataManager.cs](Assets/UWScripts/VR/UWQuestDataManager.cs) fallback to match the shipped Quest APK identifier (`com.DennisMac.UnderworldRevisitedVR`).
- **Thread-safe Android platform check** in `UWSettings` (`fIsAndroid()` warmed up in `WarmUpForBackground()`).

## [0.01.3] - 2026-12-17

### Added
- Initial **Underworld Revisited VR** port (based on upstream `v0.31.1`) for PCVR and standalone Meta Quest 3:
  - OpenXR rig (`UWVrRig`, `UWVrInput`, `UWVrMode`, `UW_VR.unity`), head-oriented locomotion, snap/smooth turning around the HMD, and comfort toggles (wall-deflection rotation disabled in VR).
  - Native world-space VR UI suite: Satchel Board (`UWVrInventoryBoard`), Rune Tablet (`UWVrRuneTablet`), 8-wedge Quick-Cast Wheel (`UWVrQuickWheel`), floating Message Scroll (`UWVrMessageScroll`), Overhead Compass (`UWVrOverheadCompass`), Inner-Wrist Vitals (`UWVrWristVitals`), World Tooltip (`UWVrWorldTooltip`), and Combat Reticle (`UWVrCombatReticle`).
  - Offscreen-to-quad 2D overlay bridge (`UWVrUiRig`) for menus, conversations, automap, and classic HUD fallback.
  - Procedural pixelated 3D hands (`UWVrHandVisual`, `UWVrHand.shader`), runtime 3D voxelized weapons & shields (`UWVrVoxelSpriteMesh`, `UWVrWeaponVisual`), stereo shader support (`UWStereoCompat.hlsl`), and weapon/UI haptics.
  - Standalone Meta Quest 3 onboarding: zero-copyright game-data manager (`UWQuestDataManager`), first-run VR setup screen (`UWVrQuestSetupScreen`), built-in LAN Wi-Fi browser uploader (`UWVrWifiUploader`), Android soundfont extraction, and [Docs/QUEST3-SETUP.md](Docs/QUEST3-SETUP.md).
