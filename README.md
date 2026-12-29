<div align="center">

<img src="docs/icon.png" width="96" alt="LeFleur Island icon">

<img src="docs/screenshots/en/compact-music.png" width="420" alt="LeFleur Island in its compact state">

# LeFleur Island

### Minimalist, practical Dynamic Island–style island for Windows

**The iPhone "island", reimagined for your PC.**
Music with live lyrics, weather, timers, screenshots with OCR and translation, an AI chat, clipboard history,
notes, a calendar, notifications and a little character that lives in the pill — all in one soft, springy island at the top of the screen.

**English** · [Русский](README.ru.md)

[![Download](https://img.shields.io/github/v/release/LaRevole/LeFleur-Island?label=Download&style=for-the-badge&color=30D158)](https://github.com/LaRevole/LeFleur-Island/releases/latest)
![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0A84FF?style=for-the-badge&logo=windows)
![.NET 10](https://img.shields.io/badge/.NET-10-5E5CE6?style=for-the-badge&logo=dotnet)
[![GPL-3.0 License](https://img.shields.io/badge/license-GPL--3.0-blue?style=for-the-badge)](LICENSE)

</div>

> 🌍 **7 languages:** English, Русский, Українська, Español, Deutsch, Português, 中文 — picked automatically from Windows,
> or in Settings → General → Language.
>
> 🎬 **[Watch the 1.5-minute video tour](https://github.com/Fuwni/dynamic-island-windows/releases/download/v1.2.0/dynamic-island-review-ru.mp4)** (Russian voice-over).

---

## Contents

- [Fork additions & v2.5.5 update](#fork-additions-255)
- [How updates work](#updates)
- [What's new in 1.8](#whats-new-in-18)
- [Features](#features)
- [Install (2 minutes, no admin rights)](#install)
- [How to use it](#how-to-use-it)
- [Keyboard shortcuts](#keyboard-shortcuts)
- [Characters](#characters)
- [Claude Code on the island](#claude-code-on-the-island)
- [Privacy and security](#privacy-and-security)
- [FAQ](#faq)
- [Build from source](#build-from-source)

---

<a id="fork-additions-255"></a>
## Fork additions & v2.5.5 update

Forked from [Fuwni/dynamic-island-windows](https://github.com/Fuwni/dynamic-island-windows) (synced with upstream `v2.5.0` — exact springs, idle zero-redraw loop, Snell's-law `LiquidLensEffect`, tear-off activity bubbles, player chooser menu, outline click-through, Direct3D 11 snowfall, Windows animation/transparency/battery awareness, and `Ctrl+Alt+Shift+D` debug panel) and maintained at [LaRevole/LeFleur-Island](https://github.com/LaRevole/LeFleur-Island) under **`GPL-3.0-or-later`** (upstream MIT notice preserved in [LICENSE-UPSTREAM-MIT](LICENSE-UPSTREAM-MIT)) with a focus on practical daily use, native players, privacy/productivity helpers and lower memory footprint:

- 🏝️ **LeFleur Island v2.5.5, v2.5.4-XQ, v2.5.3, v2.5.2, v2.5.1, v2.5.0, v2.4.1, v2.4.0 & v2.3.x highlights:**
  - **What's New in `v2.5.5`:**
    - Merged `v2.5.4-XQ` into `main` as the stable `v2.5.5` release.
    - **Lightweight Native Yandex Music Client (`YandexMusicClient`):** plays Yandex Music directly through Windows `MediaPlayer` (~5 MB RAM instead of 300+ MB WebView2) with `ya.ru/device` OAuth (no password entered or stored, DPAPI-encrypted token), **My Wave** with Rotor feedback and deduplication, full chunked **Liked tracks** loading (up to 2,000 tracks) with paged UI (`80` rows per page) and true **Shuffle / Repeat**, hidden until opened, and a 1-click WebView2 fallback.
    - **Built-in RAM Cleanup (`MemoryCleanerService`):** compact **System** tab tile supporting 6 areas — *Working set*, *System file cache*, *Standby list (without priority)*, *Modified file cache*, *Registry cache (Win8.1+)*, and *Combine memory lists (Win10+)* (regular priority standby list purge is intentionally excluded), with soft user-mode fallback when not elevated, optional threshold auto-clean (`85% / 90% / 95%`, 5 min cooldown), and `KeyPill` result feedback.
    - **System Tab & Tray Customization (`MainWindow.SystemCustomize.cs`, `RamTrayIconService`):** **Caffeine** and **Keyboard Lock** moved into the **Control Center** (`Columns="9"`); a compact wrench button beside Settings (visible only on **System**) toggles show/hide chips for all 9 blocks with automatic single-tile stretching, uniform `10 px` reorder spacing, and reset-order; CPU/GPU/RAM tiles hide when `HardwareMonitor` is off; plus **Settings → Island** toggles for the main tray icon (`ShowTrayIcon`) and a live color-coded **RAM usage tray icon** (`ShowRamTrayIcon`, left-click cleans RAM).
    - **Native Plugins System (`PluginManager`, `PluginApiService`):** manifest-driven out-of-process plugins in any language with ON/OFF toggles, dynamic settings UI, `.zip` installer, automatic loopback bridge (0% idle overhead), and two bundled plugins: read-only **Disk Health** and PC-wide **Traffic Counter**.
    - **LFI Drop & LFI Connect Tab (`LfiDropService`, `LanDiscoveryService`, `LanShareService`, `ConnectStore`):** multi-interface LAN + **VLAN** discovery, Add-by-IP over TLS 1.2/1.3 with pinned fingerprints and 6-digit pairing PIN, SHA-256 verification, phone QR share with reverse upload, **«Share on network»** drop action, dedicated **Connect** tab (disableable separately from Drop) with P2P chat, LAN-only shared clipboard, presence toggles, and optional E2EE AES-256-GCM relay (`relay-server/`).
    - **External Monitor Brightness (DDC/CI) & Thermal/RAM Alerts (`MonitorBrightnessService`, `ResourceAlertService`):** compact horizontal brightness sliders for external DDC/CI monitors in **System**, and outside-the-island `KeyPill` alerts for CPU/GPU temperature (`>= 85°C` warn / `>= 95°C` crit) and critical RAM (`>= 99%`), strictly gated by the `HardwareMonitor` (PDH) toggle.
    - **CPU/RAM Optimizations:** removed `DPDFNet` from background wake-word detection, lowered `TinyASR` threads to `1–2`, added automatic idle unloading for voice models, exponential weather retry backoff, and optional `Cap60Fps` / `AggressiveMemoryTrim`.
    - **Voice dictation auto-paste (`TinyAsrAutoPaste`):** automatically types recognized dictation into the active input field (with UI Automation + Win32 caret check, password/UIPI guards, and clipboard fallback).
    - **Schedule Sets:** create, rename, duplicate, delete, and switch between multiple schedule presets (Study, Work, etc.) from the Calendar tab, `SchedulePill`, or the tray menu.
    - **Music pill data without karaoke & invulnerability freeze:** weather and battery stay visible during tracks without lyrics / instrumental breaks when `ShowDataWithKaraoke` is enabled; invulnerability mode disables liquid pull, magnet lean, hover state, music wave bulge, and character eye tracking.
  - **What's New in `v2.5.4-XQ`:**
    - **Game Integrations (`SteamDownloadService`, `MatchFoundService`, `GameStateService`):** local Steam download tracker with hybrid NIC + `content_log.txt` speed (1 s polling while active), `HSHELL_FLASH` match-found alerts, and opt-in CS2/Dota 2 live stats via local Valve GSI (`127.0.0.1:29341`, constant-time token check, UTF-8 no BOM). Each integration is independently toggleable in Settings.
    - **Universal Device Battery Monitor & Side Badge (`DeviceBatteryService`, `Views/SideToast.cs`):** unified original **System** battery tile for Bluetooth Classic/BLE PnP, Logitech G HUB & HID++ 2.0, Sony DualSense/DS4, WinRT wireless gamepads, and AJAZZ AJ139 V2 (2.4G/USB), with jump filtering, instant hotplug (`DeviceWatcher` + `WM_DEVICECHANGE`), 36×36 connect/disconnect side badge, and smooth toast anchoring when collapsing.
    - **Desktop Icon Save/Restore (`CleanDesktop`):** auto-saves and restores `SysListView32` icon positions (`desktop-icons.json`) with Clean Desktop, plus manual Save/Restore buttons.
    - **Offline Voice Control, Wake Word & DPDFNet Denoiser (`TinyAsrService`, `VoiceWakeService`, `VoiceCommandParser`, `DpdfNetDenoiserService`):** optional local Push-to-Talk and hands-free wake word (`остров`) with adaptive noise floor, fast `_audio.Master` audio ducking, `Microsoft.ML.OnnxRuntime 1.32.0` CPU speech enhancer (mixed-radix 320-pt FFT), **Plain / Clean voice (DPDFNet)** recorder mode, broad RU/EN/UK commands (Windows apps, folders, `AppIndex`, AyuGram/Steam/AIMP/Sublime Text aliases, embedded Yandex Music, browser search), editable LFI-styled custom voice commands with installed Steam game picker (`steam://rungameid/<id>`), and download page buttons in **Settings → AI Agents**.
    - **Unified Auto Game Mode & Pinned Window Recovery (`MainWindow.Games.cs`, `PinWindowService`):** optional `AutoGameMode` pauses wake-word, mutes typing sounds, and trims idle WebView2 memory while playing; pinned windows persist `{Hwnd, Pid}` across unclean exits/restarts so the pin indicator restores automatically.
    - **App Pulse Upgrades (`ActivityDb`, `ActivityCategories`, `MainWindow.ActivityPulse.cs`):** instant async tab loading, always-visible clickable **Daily bars** chart with productive overlay, incremental rollup upserts + cached categories/compiled regexes, Unicode case-insensitive categories with deduplication, regex validation warnings, and fixed `GetTopApps` category selection.
    - **Optional Voice Dependencies & Download Links:** not bundled in the installer to keep downloads small — open the links directly via the download buttons in **Settings → AI Agents**:
      - `en-ru-uk.tzf` (unpack `.gz` after downloading): [TelegramMessenger/TinyASR models](https://huggingface.co/TelegramMessenger/TinyASR/tree/main/models)
      - `silero_vad.onnx`: [snakers4/silero-vad](https://github.com/snakers4/silero-vad/tree/master/src/silero_vad/data)
      - `tinyasr.dll` (source/build, `cargo build --release --features c-api`): [dkaraush/tinyasr](https://github.com/dkaraush/tinyasr)
      - `baseline.onnx` / `dpdfnet2.onnx` (optional speech denoiser): [Ceva-IP/DPDFNet ONNX](https://huggingface.co/Ceva-IP/DPDFNet/tree/main/onnx)
    - **New NuGet Dependency:** `Microsoft.ML.OnnxRuntime` `1.32.0` (MIT) — see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
    - **Full Localization:** updated all 6 language files (`en`, `uk`, `de`, `es`, `pt`, `zh` — 1,910 keys each).
  - **What's New in `v2.5.3`:**
    - **App Pulse — Lightweight Activity Tracker (`ActivityDb`, `ActivityTrackerService`):** dedicated **Activity** tab powered by local SQLite (`WAL`, in-memory interval merging, 60 s batched flushes, `daily_rollups`), day timeline (`00:00–24:00`), daily trend chart, browser title/domain parsing, Incognito scrubbing, excluded apps, AFK detection with fullscreen-media override, break reminders, full editor for built-in and custom categories (regex, colors, 3-state productivity; teal `#2DD4BF` for System, gray `#8E8E93` strictly for uncategorized), JSON/CSV import & export, and a master disable toggle in **Settings → General**.
    - **Track Recognition via API (`TrackRecognizerService`):** 6-second on-demand audio capture from **system audio** or **external microphone** (quick toggle right beside **Identify** in the **Music** tab and in Settings), processed entirely in memory as mono `16 kHz` PCM WAV with zero idle overhead; supports **AudD** and **ACRCloud** with locally DPAPI-encrypted keys, auto-copy to clipboard, auto-hide status/results, and 1-click **Add to LFI Favorites**.
    - **Atelier Sync & Lightweight Tab/Tile Backgrounds (`MainWindow.TabBackgrounds.cs`):** synced Atelier & Outfits with LFI options (`IdleOpacity`, `InvulnerableOpacity`, `GlassTint`, `ShowShadow`, `MenuButton`, schedule/country/mute/camera indicators, music waves, karaoke priority, `WheelSwitchesTabs`, `MergeTimerCalendar`), fixed `MiniArtTrack` corner-radius updates, and added per-tab & shared tile background images (one-time downscaled JPEG cache, frozen GPU textures, opacity sliders, excluded from config export).
    - **Floating Overlay Dropdowns, Config List & Clipboard Pinning:** converted `SoftCombo` (Language, VPN, hotkeys, Configurations) into a topmost-managed floating `Popup` with LFI's slim `ThinScrollViewer`; styled the **App Volume** mixer scrollbar; added persistent **PinnedClips** (survives clears, 30-item cap, and restarts) and **Send to shelf** for file clips.
    - **Fixes & Safety:** fixed typing sound volume resetting to `5%` on restart, fixed rapid wheel tab-switching leaving pages unclickable, fixed replacing island/tab/tile photos without WPF URI cache locks, added automatic pre-update `settings.json.bak` backups, and isolated tests via `TestSettingsGuard`.
    - **Full Localization:** updated all 6 language files (`en`, `uk`, `de`, `es`, `pt`, `zh` — 1,794 keys each).
  - **What's New in `v2.5.2`:**
    - **Desktop Widgets System Rewrite (fixes upstream [#36](https://github.com/Fuwni/dynamic-island-windows/issues/36)):** true Z-order & Win10/11-safe occlusion detection (`WidgetPause.CoveredAbove`, per-monitor fullscreen checks), unified event-driven push updates & per-widget scheduler (`WidgetSchedule`), consistent pause contract across animations (`MusicRecordView`, `MusicBarsView`, `WaterWidget`, `BreatheWidget`), leak-free `WidgetCleanup` lifecycle, shared `_playerMedia` across music widgets, cached frozen brushes/pens, widget stats in the debug panel (`Ctrl+Alt+Shift+D`), and new `WidgetSystemTests`.
    - **Shareable Config Export/Import (`Settings.ShareableConfigKeys`):** strict allowlist ensures exported configs and saved profiles contain only LeFleur Island settings — never favorites, local paths, schedules, notes, todos, reminders, alarms, API keys, habits, or monitor coordinates.
    - **CPU Performance Boost Control (`CpuBoostService`):** compact **System** tab tile to switch Windows `PERFBOOSTMODE` (`Off` / `Efficient` / `Enabled` / `Aggressive`) separately for AC and DC via `powrprof.dll`, with optional auto-reset to **Enabled** after reboot (`CpuBoostResetOnBoot`, on by default).
    - **Pin Window on Top (`PinWindowService`):** global hotkey (**`Ctrl+Alt+F`**, backup **`Ctrl+Shift+F`**) and context-menu action to toggle `HWND_TOPMOST` on any regular window with a pill badge (tooltip lists pinned windows; click unpins all). Respects Z-order priority so pinned windows never cover the island or compact topmost overlays/flags (e.g., Punto Switcher), and automatically unpins all windows on LFI exit or PC shutdown.
    - **Keyboard Lock / Cleaning Mode (`KeyboardLockService`):** one-click switch in **System** blocks physical keystrokes via `WH_KEYBOARD_LL` while keeping the mouse free to click the floating unlock banner (also unlocks via **`Esc ×5`** or app exit).
    - **Compact System Tab & Full Localization:** scrollable, collapsible app volume mixer list with count badge; **Caffeine** and **Keyboard Lock** side-by-side in one row; full translations across all 6 language files (`en`, `uk`, `de`, `es`, `pt`, `zh` — 1684 keys each).
  - **What's New in `v2.5.1`:**
    - **Keyboard Typing Sounds (`TypingSoundService`):** low-latency non-blocking `WH_KEYBOARD_LL` hook with 4 synthesized packs (**Mechanical**, **Typewriter** with `Enter` bell, **LeFleur**, **LaRCorp**) + **Custom** WAV folder support (`%APPDATA%\DynamicIsland\key-sounds\`), pitch/volume jitter, preview button, `5–100%` volume, and smart auto-pause in fullscreen games, calls/mic usage, and password fields.
    - **Caffeine / Keep Awake (`CaffeineService`):** dedicated tile in **System** (`30m`, `1h`, `3h`, `∞`) with a pill cup indicator and countdown; guarantees normal Windows sleep state on exit.
    - **Hybrid Ambient Sound Mixer (`AmbientMixerService`):** inside the **Music** tab (**Ambient** button) — calm procedural layers (**Warm Pad**, **Chimes**) + soft nature fallbacks, on-demand download of MIT `remvze/moodist` real audio loops (~9 MB, zero installer bloat), and custom user `.mp3`/`.wav` loops with 3 presets and saved mixes.
    - **Camera Indicator Dot inside the Island (`CameraActivityMonitor`):** glowing green dot inside the folded pill powered by real-time `MFCreateSensorActivityMonitor` (Windows 11 24H2–26H2 + `ConsentStore` fallback) showing the app name(s) on hover.
    - **Flexible Class / Lesson Schedule (`ScheduleService`):** scrollable feed in **Calendar** with clickable multi-day pills (`All`, `Mon–Sun`), automatic day-specific overrides for matching titles, inline edit, separate `SchedulePill` chip that keeps clock & weather visible, optional compact countdown chip during karaoke/music (`ShowScheduleWithKaraoke`), global pause-for-today hotkey (**`Ctrl+Alt+L`**, backup **`Ctrl+Shift+L`**, auto-resumes next day, plus **Pause** button in the tile), and an explicit **Settings** on/off switch.
    - **Country Flag Indicator (`IpInfoService`):** clickable rounded PNG flag image (no text code; cached in `%APPDATA%\DynamicIsland\flags\`) beside the clock in the **expanded island header** only, showing country/city/IP on hover, 5-min cached polling, click-to-refresh, automatic refresh after VPN toggle, and a **Settings** toggle.
    - **License switched to `GPL-3.0-or-later`:** full GPLv3 text in [LICENSE](LICENSE), verbatim upstream MIT notice preserved in [LICENSE-UPSTREAM-MIT](LICENSE-UPSTREAM-MIT), and all NuGet / optional-asset / online-service notices listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
  - **What's New in `v2.5.0`:**
    - **Smart Favorites for AIMP & Yandex Music "My Wave":** AIMP favorites preserve `{GUID}` playlist IDs and verify track switches via `AimpRemote` to play existing `.aimppl4` playlist entries without duplicating tracks (falling back cleanly to launching the file if needed); Yandex Music tracks (including "My Wave") resolve direct track URLs via API/DOM and auto-play inside LFI's built-in player instead of stopping on a search page.
    - **Data & Clock Display During Karaoke (`ShowDataWithKaraoke`):** keep the clock alongside weather or battery and the equalizer while karaoke lyrics are active without overlapping elements.
    - **Elevated Window Click-Outside Closing:** closes the expanded island even when clicking an Administrator window (handling UIPI `GetAsyncKeyState` isolation and `Deactivated` in click-outside mode).
    - **5-Second Smart Previous Track & History Fallback:** pressing Previous at `>= 5 s` rewinds to `0:00`, while `< 5 s` skips to the previous track — using `AimpRemote` track history and verified `.aimppl4` playlist indexing so `ShuffleMode` and `StarShuffle` plugins also step back reliably.
    - **Instant Audio Focus Switching (`AIMP ⇄ Yandex Music`):** watches all Windows SMTC sessions in real time and immediately transfers audio focus from a silent/paused player to the newly playing player (even with `KaraokePriority` enabled).
    - **Bespoke `LeFleur` & `LaRCorp` Animated Themes & Player Wave Toggle:** continuous illustrations across open/close morphing for **LeFleur · Светлая** (camellia & 4-petal blossoms, pearl-filigree arch, twin butterflies, drifting petals) and **LeFleur · LaRCorp** (crimson-turquoise HUD brackets, rotating prism reactor, rising embers) plus matching `WidgetThemes`, and a dedicated **Sound wave in player** (`MusicPlayerWave`) switch in *Settings → Appearance*.
    - **30 FPS Hover Reliability, Less Disk I/O & Balanced Optimizations:** resilient hover enter/leave on 30 Hz/30 FPS displays, buffered `Log.Write` batching, deduplicated `Settings.Save()`, smaller WebView2 disk cache, and relaxed `GC.ConserveMemory` / WebView2 trimming for smooth daily responsiveness.
    - **Upstream `v2.5.0` Sync:** exact spring physics, `LiquidLensEffect` sliders, split-bubble & drop-in moments, `TrackSource` player-choice menu (with AIMP support), outline click-through (preserving invulnerability), Direct3D 11 snowfall, `Ctrl+Alt+Shift+D` debug panel, and `Settings` / `SleepTimer` / `MediaService` / RFC 5545 calendar reliability fixes.
  - **What's New in `v2.4.1`:**
    - **Yandex Music "My Wave" Seek & Track Progress Ring:** DOM/media seek slider directly inside the Music mini-bar above the embedded website, plus a matching duration outline around the compact mini-cover (with a note fallback when a track has no cover art).
    - **Karaoke Priority & Sticky Audio Focus:** locks media focus onto the active playing player/site so transient sounds never steal lyrics/karaoke, plus clickable player switching in the Music tab (`TrackSource`) and reliable background `AimpRemote` track updates.
    - **1-Click Configuration Profiles & Explorer Dialog Safety:** save/load/export/import complete `.json` configurations in one click; the expanded island temporarily collapses and yields `Topmost` while Windows Explorer open/save dialogs are active.
    - **Daily Controls & Ergonomics:** optional **Timer + Calendar → Time** tab merge, **Close on click outside** mode toggle, **VPN app selector** (Settings & VPN tile context menu), `Fn+F5` external mute notifications, invulnerability exemption for large modal cards (keeping mini Discord pill & side toasts click-through), **System T9 typo autocorrect**, and **long-Backspace undo** (restoring words like `Pause`).
    - **RAM & CPU Optimization Suite:** throttled karaoke frame rate, optional `60 FPS` animation cap, `EvenOdd` shadow clipping (no per-frame CSG tessellation), suspended `BitmapCache` while morphing, tab-switch debounce, `AudioService` COM leak fixes, live RAM readout with a **Clear RAM cache** button, and configurable toggles for clipboard history/images, Downloads watcher, PDH hardware monitor, and collapse memory trimming.
  - **Atoll v2.4.0 Upstream Sync (`v2.4.0`):**
    - **The Atelier & Outfits (`Alt+click`):** live customization of clock (any installed font, size, weight, colour, custom pattern, blinking colon, rolling digits), cover (square, rounded, circle, spinning vinyl record, cover-colored accent), pill, character, right side, tabs, and tiles with `Ctrl+Z` undo / Reset; save full looks as **Outfits** with export/import and automatic app/hour rules.
    - **Live Pill Tokens & Quieter Nights:** custom clock line with `{weather}`, `{cpu}`, `{gpu}`, `{ram}`, `{cputemp}`, `{gputemp}`, `{meeting}`, `{net}`, `{song}`, `{unread}` (auto-collapsing empty separators), plus dimmed/quieter folded island between `23:00–07:00`.
    - **Keyboard Layout Fixer (`LayoutFixer`):** automatically retypes words typed in the wrong layout (`"ghbdtn"` → `"привет"`, `"руддщ"` → `"hello"`) after Space using Windows' local dictionaries, with 1-click or `Pause` undo + per-app/word exclusions (skips terminals, password fields, elevated windows, and fullscreen games).
    - **Everyday Helpers:** **Morning & Evening cards**, 1-click **Sound output switcher** (Control Center, island menu, or gesture), **Sleep timer** (15–90 min or till end of track → pause/sleep/shutdown), **Notification rules & app-colour edge flash**, **Settings search**, **Gestures** (wheel, double click, middle click), **Pin open** button, **Marquee** scrolling for long track names, `Ctrl+drag` tile reordering, short GPU name + CPU/GPU temperatures & fan speeds, beat-synced visualizer bars (`BeatBars`), direct track links, **Antigravity** hooks, and **Windows Composition** snowfall & garland glows.
  - **Fork Priority & v2.4.0 Memory Optimizations (`v2.4.0`):**
    - Preserved all **LeFleur Island** systems (`WebViewHelper`, `LocalLikeButton`, `LikedPaths` + internal WebView2/AIMP track launch, `VolumeSliderMode`, `InvulnerableOpacity`, `ExpandOnHover`, `WheelSwitchesTabs`, `WidgetsEnabled`, global sound/mic mute controls, `TabVoice`, `MainWindow.Translate`, `TrackLyrics`).
    - Added `IDisposable` COM cleanup and lazy dictionary loading to `Spelling`/`LayoutFixer` (avoiding ~15–40 MB per-language pre-loads at startup), explicit COM RCW release in `HardwareSensors`, `_hidden`/`_gameFront`/`Lite` guards on 30 fps WASAPI `VizControl`, zero-churn `PaintClock` & `SetPillClock`, frozen card/rule brushes, and full Windows Composition disposal in `ComposedSnowfall` / `Garland`.
  - **LFI Favorites, AIMP Launch & Internal Browser Routing (`v2.3.4`):** added a second turquoise LFI favorites heart (`LocalLikeButton`) alongside the site's own red like button (`LikeButton`); clicking a saved track opens web-service tracks inside LFI's built-in WebView2 player, launches AIMP/local favorites directly in AIMP (or built-in `AtollPlayer`, including lookup via AIMP playlists & music folders), and adds a slim custom vertical scrollbar (`ThinScrollViewer`) to the Favorites list.
  - **Volume Slider Role Mode (`v2.3.4`):** switchable **Player / site**, **App mixer**, and **PC volume** mode in *Settings → Behavior* and by clicking the Music tab's volume label, controlling internal volume across all 8 web players (`controls.js` / `vk.js`), AIMP (`0x50`), and `AtollPlayer`.
  - **Invulnerability Opacity Slider & Translation Card Lifecycle (`v2.3.4`):** customizable `20–100%` opacity slider for invulnerability mode; excluded the selected-text translation card from invulnerability so it stays interactive and closeable, with 10-second pointer-away auto-close and double-click anywhere outside to dismiss.
  - **Track-Change Stall Fix & Native Absolute Player Paths (`v2.3.4`):** fixed SMTC track-change stalls from recreated sessions and async thumbnail-decode races (`MediaService`), added native absolute `.exe` path matching across `PrettyAppName`, `AudioMatch`, `AudioService`, `PlaybackClock`, and `MusicSources`, and eliminated per-frame karaoke allocations + compact-morph memory trimming stalls under heavy fullscreen games (CS2).
  - **Upstream v2.3.0 Sync & Local Synced Lyrics (`v2.3.3`):** integrated Atoll `v2.3.0` features while preserving all **LeFleur Island** themes, hotkeys, and UI priority, added local `.lrc` and embedded tag lyrics (`Services/TrackLyrics.cs`), and added a **Switch tabs with mouse wheel** toggle.
  - **Event-driven mute & full player controls (`v2.3.2`):** replaced 250 ms COM polling with WASAPI event notifications (`AudioService`), added `ShuffleButton` + 2-way **Favorite / Repeat / Shuffle** sync across AIMP, local playlists, SMTC, Yandex Browser, and all 8 built-in web players (`Assets/music-extras/controls.js`), plus UIPI administrator-window detection for selected-text translation and hotkey/WebView2 diagnostics in *Settings → Check*.
  - **VK Music built-in source (PR #22):** `https://vk.com/audio` in the Music tab with a MediaSession shim (`Assets/music-extras/vk.js`), ad blocking, NetEase synced lyrics fallback and plain-text karaoke pacing.
  - **Click-only opening mode:** explicit **On hover / Click only** selector in *Settings → Behavior*.
  - **Tile click → full player:** clicking the Home Music tile or mini-bar above a site hides the embedded website and opens the full player with cover art and lyrics while playback continues.
  - **Invulnerability mode (`Ctrl+Alt+G`, configurable):** drops opacity to 80% and makes the island and all floating popups click-through (`WS_EX_TRANSPARENT`) while remaining visible.
  - **Performance & stability optimizations:** frozen brush caching, reused/cached live activity dots, ring progress geometry & unread badge updates in 250 ms loops, skipped cover brush/progress updates when the Music player is not visible, skipped audio peak polling when idle, background `PrivacyMonitor` polling, no Lite-mode blur reveal animations, per-WebView script tracking (`MusicWebExtras`), `ProcessFailed` WebView2 auto-recovery, and `WebView2CompositionControl` page-swap handling.
  - **Desktop widgets toggle & Music sources order:** enable/disable desktop widgets in *Settings → General*, reorder or hide/restore music sources in *Settings → Island*, configure mic-mute (`Ctrl+Alt+M` / `Ctrl+Shift+M` backup) and global all-output sound mute (`Ctrl+Alt+U` / `Ctrl+Shift+U` backup) shortcuts, and use `Ctrl+Shift+T` / `Ctrl+Alt+Y` translation capture.
- 🎧 **Native AIMP Remote API (`AIMP2_RemoteInfo`) support** ([Services/AimpRemote.cs](Services/AimpRemote.cs)): real-time track metadata (title, artist, album, cover art, duration, file path), playback state, seek, repeat, shuffle and controls without external AIMP plugins.
- 🎵 **Built-in Yandex Music web player** (`https://music.yandex.ru/`): added to the Music tab with search, Collection (`/collection`), in-island Yandex ID sign-in pop-ups (`yandex.ru`, `yandex.com`, `ya.ru`), localized source attribution and stale SMTC session recovery.
- 🌸 **Bespoke LeFleur & LaRCorp animated themes** ([MainWindow.Themes.cs](MainWindow.Themes.cs), [SeasonView.cs](Views/SeasonView.cs), [WidgetThemes.cs](Views/WidgetThemes.cs)): two custom themes in *Settings → Appearance* with dedicated widget themes and continuous vector scenes (present in both folded pill and expanded island, toggled via `Ctrl+Alt+T`): **LeFleur · Светлая** (pearlescent rose-lavender bloom with camellia & 4-petal LeFleur blossoms, filigree pearl arch, butterflies, and drifting petals) and **LeFleur · LaRCorp** (crimson-obsidian & turquoise HUD circuit traces, rotating prism reactor, and rising embers).
- 🎙️ **Global mic & sound mute (`Ctrl+Alt+M` / `Ctrl+Alt+U`) & permanent muted badges**: mutes all active Windows capture/output devices (so both `Default Multimedia` and `Default Communications`, e.g. Discord, mute together) and keeps clickable circular muted badges inside the pill.
- 🌐 **Selected-text translation (`Ctrl+Shift+T` / `Ctrl+Alt+Y`)** ([MainWindow.Translate.cs](MainWindow.Translate.cs)): reads selected text via UI Automation or scan-code `Ctrl+C` without polluting clipboard history, restores previous clipboard text, auto-translates and opens a compact card with **Copy** and **Save to Notes**.
- 🗣️ **Voice Recorder tab (`TabVoice`, `Ctrl+Shift+R`)** ([Services/VoiceRecorder.cs](Services/VoiceRecorder.cs), [MainWindow.VoiceRecorder.cs](MainWindow.VoiceRecorder.cs)): 48 kHz WAV recording to `Documents\LeFleur Island\Voice` with live timer, mic level meter, muted-mic warning and saved-clips playback inside the island.
- 🎨 **Custom LeFleur Island icon** ([Views/BrandArt.cs](Views/BrandArt.cs)): regenerated `Assets/icon.ico` and `docs/icon.png` in the obsidian-crimson, floral-rose & turquoise palette.
- 🔄 **Independent fork self-updates** ([Services/Updater.cs](Services/Updater.cs)): built-in update checks and 1-click installer updates track `LaRevole/LeFleur-Island` releases instead of upstream.
- 🖱️ **Fixed WebView2 scrolling & visible vertical scrollbar** ([Services/WebViewHelper.cs](Services/WebViewHelper.cs)): mouse wheel scrolls inside embedded websites (Music and Chat) instead of switching island tabs, plus a visible vertical scrollbar for sites that hide it.
- ⚡ **Memory & resource optimizations:**
  - **Shared WebView2 environment** (`WebView2`) for Music and Chat (one Chromium process tree instead of two), bounded caches (`32 MB` disk / `16 MB` media), `--process-per-site`, `--renderer-process-limit=2`, `Low` memory target + paused decorative CSS animations while folded, comfortable pause cooldowns (`5 min` suspend / `15 min` unload for Music; `90 s` / `5 min` for Chat) and background working-set trimming.
  - **Lean host footprint:** compacting expanded glass buffers on fold (`CompactFrostBuffers`), `1/5` wallpaper downscale with lazy `WallpaperService` startup, lazy Microsoft Store scan in `AppIndex` with a 40-icon cap, Workstation GC memory conservation (`runtimeconfig.template.json`) and working-set trimming.
  - Measured (`--run musicplayer yandex kino`): `DynamicIsland.exe` drops from `457 MB` (open WebView2) to `68 MB` on fold and `61 MB` after idle WebView2 release.

---

## What's new in 1.8

- ↔️ **Resize the island by pulling its edge**, and **arrange it your way**: drag tabs and Home buttons into your order, hide what you don't use, choose what the idle pill shows.
- 🎚️ **App volume**: a slider for every program that makes sound.
- 👋 **Welcome steps** on the first start, and a **Check** page in settings that says what works, what doesn't and why — with a fix button.
- 🔊 **Volume and brightness** beside the island while they change.
- 📦 **Long jobs** (copying, unpacking, encoding) show in the pill with a ring.
- 💬 **Messages even without the Windows notification center** ("new message", from the messenger's unread counter).
- 📅 **Join a call** from a calendar notice in one click.
- 🫧 **Glass keeps working** while the island is visible to screenshots and screen recording.
- 🎨 **Your own theme**, shared as one line of text.
- 🖥️ **Follows the mouse to another monitor** (optional).

### Earlier, in 1.7

- 🫧 **1.7.1 — Liquid glass**: clear frosted glass that bends what's behind it at the edges, with a thin colour fringe; no grey flash when the island opens.
- 🌸☀️🍂❄️ **Season themes**: animated spring, summer, autumn and winter scenes inside the island.
- 🧠 **Smart island**: opens on what matters now or on your usual tab, stays quiet while you type, saves battery.
- 🎧 **Discord call** as its own little island beside the main one.
- 🖐️ **Dragging** follows the cursor without lag.

### Earlier, in 1.6

- 🛠️ **1.6.1**: FPS in games without signing out, weather without a VPN, Caps Lock / layout no longer fold the island, NVIDIA recording works, a smoothness report.
- 📏 **Island size** from 80 to 130 %, and **lock in place** so it can't be dragged.
- 🙈 **Hide over chosen apps** (a windowed game, a call app) and a switch to **show or hide the island in screenshots** and screen sharing.
- ⌨️ **Caps Lock and keyboard layout** notices on the island.
- 📝 **Notes** keep long pasted texts in full; Shift+Enter for a new line.
- 💬 **Larger chat** so sign-in captchas fit. 🛡️ The **VPN tile** opens your VPN app (Happ, Hiddify, v2rayN, Amnezia…).

### Earlier, in 1.5

- 🪶 **Smoother**: steady 60 fps animations, a drag that follows the mouse, light graphics for weak PCs.
- 🎵 **Music**: a wave that moves with the sound, repeat for any player, ♥ favourites, Yandex Music.
- 🔀 **Several activities at once**: the mouse wheel over the pill switches between a call, the music, a timer…
- ⌨️ **Ctrl+Alt+O** opens the island. 🎨 **Themes**, an online theme gallery and your own photo.
- 🤖 **Codex** on the island and **9 AI assistants** in the chat.
- 🔒 Passwords from password managers stay out of the clipboard history.

### Earlier, in 1.4

- 🚀 **Apps on Home**: your favourite programs in one row at the bottom of the island. Press **+**, type a name, done (Microsoft Store apps too).
- 🎛️ **Control center**: Wi‑Fi, Bluetooth, airplane mode, VPN, battery, lock / sleep / restart / shut down.
- 🧹 **Clean desktop**: hide the desktop icons with one toggle; the taskbar stays.
- 🎮 **FPS in games**: the pill shows the game's frame rate with CPU / GPU load.
- 👆 **Click outside to close** the open island.

### Earlier, in 1.3

- ✨ **New name and logo — Atoll.** An atoll is a ring-shaped island: the mark is that ring, with one warm "live" dot in its lagoon. Minimal, and sharp even at 16 px in the tray.
- 🔄 **Automatic updates**: a notice on the island when a new version is out, one click to update (Settings → General → Updates).
- 📦 **Installer and quick uninstall** (from 1.2.1): per-user setup with Start-menu entry and autostart, and *Settings → General → Uninstall LeFleur Island*.

### Earlier, in 1.2

- 🌍 **The interface speaks 7 languages**: English, Russian, Ukrainian, Spanish, German, Portuguese and Chinese. It follows your Windows language, and you can switch it in Settings → General. Dates, units and quick reminders ("tomorrow 9:00", "in 20 min", "mañana 9:00", "明天 9:00") work in every language.
- 🎨 **New icon**: a violet squircle with the island, its little eyes and a warm glow.
- 🧰 Tools for making promo videos and screenshots straight from the app (`--snapshot`, `--brand`, `--promo`, `--review`, `--live-demo`).

### Earlier, in 1.1

The full list is in **[CHANGELOG.md](CHANGELOG.md)**. Highlights:

- 🧸 **37 characters** live in the pill *and* in the open menu, and react to what you do. **Click one** and it shows one of **7 emotions**.
- ✏️ **Hand-drawn mode**: characters animate frame by frame (12 fps) with a trembling ink outline.
- 🟠 **Claude** and **Claude Code** characters. Claude Code turns sideways, opens a laptop and types along when you write to the AI.
- 💧 **The island reaches for the cursor** with its whole body, opens with a soft blur and a tiny colour split, and lands with a little spring.
- 🧊 **Frosted glass** with adjustable tint, a see-through lower half and an idle **shimmering glow** (5 palettes).
- 📌 **Docked mode**: the island grows out of the top edge of the screen instead of floating.
- ⌨️ **Command bar** (`Alt+Space` / `Ctrl+Alt+Space`): launch apps, open sites, search, run actions.
- 🗂 **Shelf** for dropped files and **text tools** (fix wrong keyboard layout, change case, transliterate, clean up).
- 🔒 **Security hardening** and fixes: the city and AI chat logins survive a reboot, no more fake "in a Discord call".

---

## Features

<p align="center">
  <img src="docs/screenshots/en/home.png" width="49%" alt="Home">
  <img src="docs/screenshots/en/music.png" width="49%" alt="Music">
</p>
<p align="center">
  <img src="docs/screenshots/en/weather.png" width="49%" alt="Weather">
  <img src="docs/screenshots/en/timer.png" width="49%" alt="Timer">
</p>

**Collapsed**, the island shows the time and weather, and switches to a "live activity" when something happens:

| | |
|---|---|
| 🎵 **Music** | cover art and an equaliser; optionally the current lyric line right in the pill (karaoke) |
| ⏱ **Timer / Pomodoro / stopwatch** | progress ring and countdown |
| ⬇️ **Downloads** | file name and speed, a notice when it's done |
| 📅 **Calendar** | "Call · in 12 min" and a reminder 10 minutes before |
| 🎧 **Discord** | "in a channel" / "speaking" during a call |
| 🌙 **Do not disturb** | how much quiet time is left |
| 🎮 **Game mode** | CPU / GPU / RAM instead of hiding completely in games |
| 🟠🟢 **Mic and camera** | dots like on iPhone while something uses them |
| 💬 **Messages** | Telegram, Discord, Viber… pop up on the island with an unread counter |
| 🤖 **Claude Code** | permission requests with Allow / Deny buttons, "Claude finished" |

**Expanded**, there are 11 pages:

| Page | What it does |
|---|---|
| 🏠 Home | quick actions: region / full screenshot, text from screen (OCR), QR code, colour picker, clean text, screen recording, voice recorder, your own command; mini player & weather (`Ctrl+drag` to reorder tiles) |
| 🎵 Music | built-in web players (Yandex Music, VK Music, YouTube Music, Spotify, SoundCloud, Deezer, Apple Music, YouTube) + native AIMP (`AIMP2_RemoteInfo`), SMTC players & local files; seek, volume slider modes, repeat/shuffle, LFI & site likes, synced lyrics ([LRCLIB](https://lrclib.net) + local `.lrc`/tags) |
| ☀️ Weather | type your city and press Enter: wind compass, humidity, pressure, sun arc, UV, rain, hourly forecast ([Open-Meteo](https://open-meteo.com), no key needed) |
| 💬 Chat | Claude, Gemini or DeepSeek inside the island; sign in once, no API keys |
| ⏱ Timer | timer, Pomodoro (can turn on Do Not Disturb), stopwatch, sleep timer (pause / sleep / shutdown) |
| 📋 Clipboard | last 30 copied items (text, images, files), the file shelf and text tools; kept in memory only |
| 📝 Notes | quick notes; Enter saves, Shift+Enter is a new line |
| 📅 Calendar | reminders in plain words (`18:30`, `tomorrow 9:00`, `in 20 min` and the same in every language) and your Google / Outlook calendar via a private ICS link |
| 🎙 Voice | 48 kHz WAV voice recorder (`Ctrl+Shift+R`) with live mic meter and instant playback inside the island |
| 🖥 System | Control center (Wi‑Fi, Bluetooth, airplane, VPN, sound mute, 1-click sound output switcher, clean desktop, power), CPU / GPU / RAM + temps & fans, Discord mic & deafen, Do Not Disturb, privacy monitor, device batteries |
| ⚙️ Settings | 9 groups with instant search across all tabs: Appearance (themes, New Year, Atelier), Character, Island, Behavior (gestures, click-only, widgets), Notifications (rules, morning/evening cards), Actions (hotkeys, layout fix), AI Agents (Claude Code, Codex, Antigravity), General, Check |

**Also:** a screenshot editor with pen, marker, eraser, OCR, translation and QR; drag a file onto the island to share, zip or convert it;
drag the island anywhere or **flick it up** to hide it; it hides itself in games and fullscreen video; dark and light themes, 10 colours or your own.

<p align="center">
  <img src="docs/screenshots/en/clipboard.png" width="49%" alt="Clipboard">
  <img src="docs/screenshots/en/system.png" width="49%" alt="System">
</p>

---

<a id="install"></a>
## Install (2 minutes, no admin rights)

**Installer (recommended)**

1. Open **[Releases](https://github.com/LaRevole/LeFleur-Island/releases/latest)** and download **`LeFleur-Island-…-setup.exe`**.
2. Run it. It installs just for you (no admin rights), adds LeFleur Island to the Start menu and can start it with Windows.
3. Windows may show a blue **"Windows protected your PC"** window because the app isn't signed with a paid certificate.
   Click **More info → Run anyway**. You only need to do this once.

**Portable (no installation)**: download `DynamicIsland-…-win-x64.zip`, unzip it anywhere and run `DynamicIsland.exe`.

> You don't need to install .NET: everything is included.

**Requirements**

| What | Why | Where |
|---|---|---|
| Windows 10 (2004+) or 11, 64-bit | — | — |
| Microsoft Edge WebView2 Runtime | the Chat page | already in Windows 11; otherwise [download](https://developer.microsoft.com/microsoft-edge/webview2/) |
| Visual C++ Redistributable 2015–2022 (x64) | screen recording | usually installed; otherwise [download](https://aka.ms/vs/17/release/vc_redist.x64.exe) |

<a id="updates"></a>
**Updates (automatic & manual):**
- **Automatic check:** LeFleur Island checks **[LaRevole/LeFleur-Island](https://github.com/LaRevole/LeFleur-Island/releases)** once after startup and every 6 hours (can be toggled in **Settings → General → Updates**).
- **Installer copies:** clicking the update notification or **Update** downloads `LeFleur-Island-…-setup.exe` over HTTPS, verifies GitHub's SHA-256 digest and updates silently in place while keeping your settings and notes.
- **Portable copies (`DynamicIsland-win-x64.zip`):** open the release page to download the new archive and extract it over your existing folder.
- **Manual installer upgrade:** run the new setup over the old one — your settings are kept.

**Uninstall (10 seconds):** **Settings → General → Uninstall LeFleur Island**, or Windows **Settings → Apps → Installed apps → LeFleur Island → Uninstall**.
It removes the app, its Start-menu entry, autostart and Claude Code hooks, and asks whether to delete your settings, notes and chat logins too.
The same button works for the portable version: it cleans up and deletes its own folder.

---

## How to use it

| Do this | What happens |
|---|---|
| Hover the island | it opens (or on click — see Settings) |
| Move the mouse away | it folds back |
| **Drag** it | it moves anywhere and remembers the spot |
| **Flick up** | it hides; a thin strip stays at the top |
| Click / pull the strip | it comes back |
| **Click the character** | it shows a random emotion 🙂 |
| `Alt` + click on a part | open the **Atelier** on that part (hold `Alt` to preview parts) |
| `Ctrl` + drag a tile | reorder tiles on Home or System |
| Right-click | menu: Atelier, Outfits, Sound output, Sleep timer, Pin open, theme, settings, exit |
| Drop a file on it | file actions |

## Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl` + `Alt` + `I` | show / hide the island |
| `Ctrl` + `Alt` + `S` | screenshot of a region |
| `Ctrl` + `Alt` + `R` | start / stop screen recording |
| `Ctrl` + `Alt` + `T` | dark ↔ light / LeFleur theme |
| `Ctrl` + `Alt` + `M` | mute / unmute all microphones |
| `Ctrl` + `Alt` + `U` | mute / unmute all output audio |
| `Ctrl` + `Shift` + `T` / `Ctrl` + `Alt` + `Y` | translate selected text |
| `Ctrl` + `Shift` + `R` | toggle Voice Recorder |
| `Ctrl` + `Alt` + `G` | toggle invulnerability mode (configurable opacity + mouse pass-through) |
| `Ctrl` + `Alt` + `F` | pin / unpin active window on top (backup `Ctrl+Shift+F`) |
| `Ctrl` + `Alt` + `L` | pause / resume class schedule for today (backup `Ctrl+Shift+L`) |
| `Pause` | undo last automatic keyboard layout fix (or convert the word just typed) |
| `Alt` + `Space` or `Ctrl` + `Alt` + `Space` | command bar (another shortcut or none: Settings → Actions → Shortcuts) |

In the screenshot editor: `Ctrl+Z` undo, `Ctrl+C` copy, `Ctrl+S` save, `Esc` close.

---

## Characters

<p align="center"><img src="docs/screenshots/characters.png" width="80%" alt="The first 15 characters"></p>

Pick one in **Settings → Character**. It lives in the collapsed pill and in the header of the open menu, and it:

- follows the cursor with its eyes and blinks;
- dances to music, thinks while Claude Code works and falls asleep when you're away;
- hops when you press buttons or switch pages, cheers when you switch something on, types along when you type;
- greets you when the menu opens.

**Click it** for one of seven emotions: love, anger, surprise, sadness, dizziness, laughter or cool sunglasses.

<p align="center"><img src="docs/screenshots/emotions.png" width="95%" alt="Seven emotions"></p>

**Claude** is the orange starburst: its rays stretch and pull back in a wave and it never spins.
**Claude Code** is the pixel mascot: when you write in the Chat page it hops onto the chat window, turns sideways, opens a laptop and types; when you stop it closes the lid and turns back.
Their orange under-glow can be turned off in the same settings section.

**Hand-drawn mode**: every character animates on twos with an ink outline that "boils" from frame to frame.

<p align="center"><img src="docs/screenshots/chat-buddy-sketch.png" width="90%" alt="Claude Code typing on a laptop, hand-drawn"></p>

---

## Claude Code on the island

If you use [Claude Code](https://claude.com/claude-code), the island can show its permission requests
("wants to run `dotnet build`") with **Allow / Deny / In terminal** buttons and tell you when Claude has finished.

Turn it on: **Settings → Claude Code → Connect**. The island adds its hooks to `~/.claude/settings.json`
(a backup is kept next to it); **Disconnect** removes only its own entries.
If the island isn't running, Claude Code simply asks in the terminal as usual.

---

## Privacy and security

The island collects nothing and has no telemetry. Network requests happen only for features you can see:

| Feature | Where | What is sent |
|---|---|---|
| Weather | open-meteo.com | your city name / coordinates |
| Lyrics | lrclib.net | track title and artist |
| "Translate" in the screenshot editor | translate.googleapis.com | the recognised text, **only when you click** |
| Chat | the chat site you picked | what you type into the chat |
| Calendar | your ICS link | — |

OCR, QR codes, screen recording and the clipboard work **locally**. Settings and notes are in `%APPDATA%\DynamicIsland`,
chat logins in `%LOCALAPPDATA%\DynamicIsland\WebView2`, the error log in `%LOCALAPPDATA%\DynamicIsland\log.txt`.
Nothing personal is shipped in the release: a fresh install starts with no city, no accounts and default settings.

Security measures are described in **[SECURITY.md](SECURITY.md)**: a secret-protected local bridge for Claude Code, links limited to http/https,
and a chat that can't launch programs. Found a problem? Please report it as described there.

---

## FAQ

**Is it free?** Yes, completely: no subscription, no ads, GPL-3.0 license (original upstream Atoll notice preserved in [LICENSE-UPSTREAM-MIT](LICENSE-UPSTREAM-MIT)).

**Is it safe / virus-free?** Yes. All the code is open in this repository, so you can read it or build it yourself. LeFleur Island installs without admin rights.

**Is there a Linux or macOS version?** No, Windows 10 and 11 only: the app is built with WPF, a Windows technology.

**How much memory does it use?** Usually 250–400 MB, about a couple of browser tabs. On a weak PC turn on *Settings → Appearance → Light graphics* (no glass or glow; it turns on by itself on weak PCs).

**Does it need the internet?** Only for the weather, song lyrics and their translation, AI chats, updates and the theme gallery. Everything else works offline.

**How do I uninstall it?** *Settings → General → Uninstall LeFleur Island*, or *Windows Settings → Apps*.

**The blue "Windows protected your PC" window.** The app isn't signed with a paid certificate. Click *More info → Run anyway*.

**The island disappears in games.** That's on purpose ("Hide in games and full screen"). Turn on "In games, show FPS and load instead of hiding", and use "Hide the island over these apps" for windowed games.
Nothing can be drawn over *exclusive* fullscreen games; switch the game to borderless windowed.

**The island is missing from my screenshots.** By default it stays out of screenshots, recordings and screen sharing. Turn off *Settings → Actions → Hide the island in screenshots and screen sharing*; the glass then turns solid, otherwise the island would photograph itself.

**My headset battery isn't shown.** Some headsets (for example Logitech G435) don't report battery to the PC at all — not even to the vendor's own app.

**I can't sign in to Gemini / Claude with Google.** Google sometimes blocks sign-in inside embedded windows. Sign in with email, or press ↗ to open the chat in your normal browser.

**Messenger notifications don't appear.** The messenger must show Windows notifications, and Windows must allow notification access.

**A shortcut doesn't work.** Another program already uses it; the reason is written to `%LOCALAPPDATA%\DynamicIsland\log.txt`.

---

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/LaRevole/LeFleur-Island.git
cd LeFleur-Island
dotnet run -c Release
```

A self-contained build to share (users don't need .NET):

```bash
dotnet publish -c Release -r win-x64 --self-contained true -o publish/DynamicIsland
```

The screenshots in this README are made by the app itself from demo data (no real accounts or locations):

```bash
DynamicIsland.exe --snapshot docs/screenshots
```

### Code signing

The GitHub Actions build signs `DynamicIsland.exe`, `DynamicIsland.dll` and the installer with Authenticode when the
repository has a code-signing certificate in its secrets; without them it builds unsigned, as before. To turn it on,
in **Settings → Secrets and variables → Actions** add:

| Secret | What it is |
|---|---|
| `SIGN_CERT_PFX` | the certificate with its private key, a `.pfx` file as base64: `[Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx"))` in PowerShell |
| `SIGN_CERT_PASSWORD` | the `.pfx` file's password |
| `SIGN_TIMESTAMP_URL` | optional: your certificate authority's RFC 3161 timestamp server (default `http://timestamp.digicert.com`) |

The certificate is written to the runner's temp folder only for the signing steps and deleted afterwards; it is never
uploaded with the artifacts. Check a build with `signtool verify /pa /v DynamicIsland.exe` or in the file's
Properties → Digital Signatures. A certificate kept in a cloud HSM (Azure Trusted Signing and the like) needs that
service's own signing step instead of `signtool /f`.

### Project layout

```
App.xaml               styles and shared resources (dark / light theme)
MainWindow.xaml        the island: compact view, notifications, all pages
MainWindow.*.cs        logic in parts: Atelier, Outfits, Gestures, LayoutFix, SleepTimer,
                       PillText, Rules, SettingsSearch, Media, MusicPlayer, MusicExtras,
                       Translate, VoiceRecorder, Weather, Actions, Chat, Live, Glass, etc.
Views/                 characters, Atelier panel, screenshot editor, ComposedSnowfall, Marquee,
                       TileReorder, KaraokeView, BrandArt, SeasonView, SnowView, etc.
Services/              music (AimpRemote, MusicPlayers, MusicWebExtras, TrackLyrics, TrackLinks),
                       WebViewHelper, AudioService, AudioOutputs, LayoutFix/LayoutFixer/Spelling,
                       HardwareSensors, Composition, SleepTimer, DayPlan, AntigravityHooks, etc.
Assets/                icon, site shims (music-extras/), lang/*.json and agent hook scripts
```

Every push is built by GitHub Actions; the ready zip is under **Actions → artifacts**.

---

<div align="center">

Made with love for the little things · [GPL-3.0 License](LICENSE) · [Upstream MIT](LICENSE-UPSTREAM-MIT) · [Third-Party Notices](THIRD_PARTY_NOTICES.md)

</div>
