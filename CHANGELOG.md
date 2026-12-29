# Changelog

All notable changes to LeFleur Island (formerly "Dynamic Island for Windows"). Русская версия каждого пункта — ниже английской.

## 2.5.5 — 2026-12-29

### New Features & Fixes
- **Promoted `v2.5.4-XQ` into `main`:** all game integrations, universal device battery monitoring, desktop icon layout save/restore, offline TinyASR voice control + wake word + DPDFNet denoiser, unified Auto Game Mode, pinned window recovery, and App Pulse upgrades are now part of `main` under `v2.5.5`.
- **Voice dictation auto-paste (`MainWindow.TinyAsr.cs`, `Services/Native.cs`):** recognized dictation is automatically typed into the active input field (`TinyAsrAutoPaste`, enabled by default) via bounded UI Automation + Win32 caret detection and `SendInput` Unicode (skips password/read-only/UIPI-blocked fields, waits for PTT modifier release, preserves the clipboard, and falls back to `TinyAsrCopyFallback`).
- **Schedule Sets (`ScheduleService`, `MainWindow.Schedule.cs`):** create, rename, duplicate, delete, and switch between multiple named schedule sets (e.g. Study, Work) in 1–2 clicks from the Calendar tab, the folded `SchedulePill` menu, or the system tray submenu. Legacy `ScheduleItems` automatically migrate into the first set.
- **Music Pill Data Without Karaoke (`MainWindow.Customize.cs`):** with `ShowDataWithKaraoke` enabled, weather and battery stay visible during music playback even when a track has no lyrics or is in an instrumental break (`♪`), while `KaraokeTime` only appears when karaoke replaces the center clock.
- **Invulnerability Mode Freezes Animations (`MainWindow.Liquid.cs`, `MainWindow.Moments.cs`, `MainWindow.xaml.cs`):** moving the cursor near or over the island while invulnerable no longer triggers liquid edge pull, magnet lean, hover state, music wave bulge, or character eye tracking; all motion springs snap to rest on activation.
- **Native Plugins System (`PluginManager`, `PluginApiService`, `MainWindow.Plugins.cs`):** manifest-driven out-of-process plugins in any language with one-click ON/OFF toggles, dynamic settings UI, `.zip` installer, automatic local bridge lifecycle (0% idle overhead), and two bundled plugins: safe read-only **Disk Health** (`disk_health.py`) and PC-wide **Traffic Counter** (`traffic_counter.py`).
- **LFI Drop & LFI Connect Tab (`LfiDropService`, `LanDiscoveryService`, `LanShareService`, `ConnectStore`, `MainWindow.Connect.cs`):** multi-interface LAN + **VLAN** discovery, direct **Add-by-IP**, self-signed TLS 1.2/1.3 with pinned fingerprints and 6-digit pairing PIN, SHA-256 file integrity, phone QR share with reverse upload, **«Поделиться в сети»** drop action, dedicated **Connect** tab (separately disableable in Settings while keeping Drop active) with contacts, rich presence (game/track/invisible), P2P chat, «Послушай это», «Позвать играть», «Постучаться», shared 25-min timer, and unread pill badge.
- **External Monitor Brightness (DDC/CI) & Thermal/RAM Key-Pill Alerts (`MonitorBrightnessService`, `ResourceAlertService`, `MainWindow.MonitorBrightness.cs`):** compact horizontal brightness sliders for DDC/CI monitors in the **System** tab, and outside-the-island `KeyPill` alerts (same style as Caps Lock / Volume) for CPU/GPU temperature (`>= 85°C` warn, `>= 95°C` crit) and critical RAM (`>= 99%`), strictly gated under the `HardwareMonitor` (PDH) toggle.
- **Lightweight Native Yandex Music Client (`YandexMusicClient`, `MainWindow.YandexMusic.cs`, `Services/MusicPlayers.cs`):** direct HTTP streaming via Windows `MediaPlayer` (~5 MB RAM vs 300+ MB WebView2), `ya.ru/device` OAuth (DPAPI-encrypted token, no password entered or stored), **My Wave** with Rotor feedback (`radioStarted` / `trackStarted` / `trackFinished` / `skip`) and duplicate filtering, full chunked **Liked tracks** loading (up to 2,000 tracks in batches of 150) with paged UI (`80` rows per page) and native **Shuffle / Repeat**, hidden until explicitly opened, and a 1-click WebView2 fallback.
- **Built-in RAM Cleanup (`MemoryCleanerService`, `MainWindow.MemoryCleaner.cs`):** compact **System** tab tile supporting 6 areas (*Working set*, *System file cache*, *Standby list (without priority)*, *Modified file cache*, *Registry cache (Win8.1+)*, *Combine memory lists (Win10+)*; regular priority standby purge is intentionally excluded), soft user-level fallback without admin rights, optional threshold auto-clean (`85% / 90% / 95%`, 5 min cooldown), and `KeyPill` result feedback.
- **System Tab & Tray Customization (`MainWindow.SystemCustomize.cs`, `RamTrayIconService`):** moved **Caffeine** (right-click duration menu) and **Keyboard Lock** into **Control Center** (`Columns="9"`); replaced the top bar with a header wrench button beside Settings (visible only on **System**) toggling hide/show chips for all 9 blocks, reset-order, and drag hint; fixed uneven vertical gaps with `EvenSystemVerticalGaps()` (`10 px` everywhere); hides `SystemLoads` when `HardwareMonitor` is off; added `ShowTrayIcon` and live color-coded `ShowRamTrayIcon` (left-click cleans RAM, zero PDH/WMI).
- **CPU & RAM Optimizations (`MainWindow.TinyAsr.cs`, `Services/TinyAsrService.cs`, `MainWindow.Live.cs`, `MainWindow.Weather.cs`):** removed `DPDFNet` from background wake-word detection, lowered `TinyASR` threads to `1–2`, added automatic idle unloading of voice models, exponential weather retry backoff (`30s..300s`), and relaxed alert polling.

### По-русски
- **Слияние `v2.5.4-XQ` в `main`:** игровые интеграции, мониторинг заряда устройств, сохранение/восстановление значков рабочего стола, оффлайн-голос TinyASR + wake-word + шумодав DPDFNet, единый игровой режим, восстановление закреплённых окон и улучшения App Pulse теперь входят в основную ветку `main` под версией `v2.5.5`.
- **Автовставка текста после диктовки (`MainWindow.TinyAsr.cs`, `Services/Native.cs`):** распознанный текст автоматически вписывается в активное поле ввода (`TinyAsrAutoPaste`, включена по умолчанию) с проверкой редактируемого фокуса через UI Automation / Win32 (без вставки в пароли, read-only и UIPI-окна), ожиданием отпускания клавиш PTT и фоллбэком на копирование в буфер.
- **Сеты расписаний (`ScheduleService`, `MainWindow.Schedule.cs`):** несколько настраиваемых наборов расписаний (например, «Учёба», «Работа») с переключением в 1–2 клика во вкладке «Календарь», по клику/ПКМ на `SchedulePill` и из подменю в трее; старый список `ScheduleItems` автоматически мигрирует в первый сет.
- **Погода и батарея во время музыки без караоке (`MainWindow.Customize.cs`):** при включённом `ShowDataWithKaraoke` погода и заряд больше не скрываются в треках без текста и на проигрышах (`♪`), а `KaraokeTime` показывается только когда караоке заменяет центральные часы.
- **Полное игнорирование курсора и анимаций в режиме неуязвимости (`MainWindow.Liquid.cs`, `MainWindow.Moments.cs`, `MainWindow.xaml.cs`):** при включённой неуязвимости остров не искажается в сторону курсора, не реагирует на наведение, сбрасывает все пружины/волны и взгляд персонажа в покой.
- **Встроенная система плагинов (`PluginManager`, `PluginApiService`, `MainWindow.Plugins.cs`):** плагины на любом языке с `manifest.json`, управлением тумблерами и настройками прямо внутри LFI, установкой `.zip`, автозапуском/остановкой внутреннего моста (0% нагрузки в простое) и двумя готовыми плагинами: осторожный **«Здоровье дисков»** и **«Счётчик трафика»** (весь ПК за день/месяц).
- **LFI Drop и вкладка LFI Connect (`LfiDropService`, `LanDiscoveryService`, `LanShareService`, `ConnectStore`, `MainWindow.Connect.cs`):** мультиинтерфейсный поиск для LAN и **VLAN**, прямое добавление ПК по IP, TLS 1.2/1.3 с проверкой отпечатка и 6-значным PIN, проверка SHA-256, QR для телефона с обратной загрузкой на ПК, кнопка **«Поделиться в сети»**, отдельная вкладка **Connect** (отключается в Настройках отдельно от Drop) с контактами, приватным статусом (игра/трек/невидимка), P2P-чатом, «Трек», «В игру», «Постучаться», общим таймером 25 мин и индикатором непрочитанных в пилюле.
- **Яркость внешних мониторов (DDC/CI) и алерты ЦП/ГПУ/ОЗУ (`MonitorBrightnessService`, `ResourceAlertService`, `MainWindow.MonitorBrightness.cs`):** компактные горизонтальные ползунки яркости DDC/CI-мониторов во вкладке **«Система»** и уведомления вне острова (`KeyPill`, в стиле Caps Lock / громкости) при температуре ЦП/ГПУ `>= 85°C` (`>= 95°C` крит.) и ОЗУ `>= 99%` (строго под тумблером `HardwareMonitor`).
- **Лёгкий нативный клиент Яндекс Музыки (`YandexMusicClient`, `MainWindow.YandexMusic.cs`, `Services/MusicPlayers.cs`):** прямое потоковое воспроизведение через Windows `MediaPlayer` (~5 МБ ОЗУ вместо 300+ МБ WebView2), вход по коду `ya.ru/device` (токен шифруется DPAPI, пароль не вводится и не хранится), **«Моя волна»** с обратной связью Rotor и защитой от повторов, полная чанкованная загрузка **«Мне нравится»** (до 2 000 треков батчами по 150) с постраничным UI по 80 строк и полноценным **Shuffle / Repeat**, скрыт до открытия и с резервной кнопкой **«Веб-версия (WebView2)»**.
- **Встроенная очистка ОЗУ (`MemoryCleanerService`, `MainWindow.MemoryCleaner.cs`):** компактная плитка во вкладке **«Система»** для 6 областей (*Working set*, *System file cache*, *Standby list (without priority)*, *Modified file cache*, *Registry cache (Win8.1+)*, *Combine memory lists (Win10+)*; обычный `Standby list` с приоритетом намеренно не очищается), мягкий режим без прав администратора, опциональная автоочистка (`85% / 90% / 95%`, кулдаун 5 мин) и уведомление `KeyPill` с результатом.
- **Кастомизация вкладки «Система» и трея (`MainWindow.SystemCustomize.cs`, `RamTrayIconService`):** **Caffeine** (ПКМ — выбор времени) и **Замок клавиатуры** перенесены в **Пункт управления** (`Columns="9"`); вместо верхней строки добавлена иконка ключа рядом с настройками (только во вкладке «Система»), раскрывающая скрытие/показ 9 блоков, сброс порядка и подсказку про `Ctrl + перетаскивание`; исправлены отступы между блоками (`EvenSystemVerticalGaps()`, ровно `10 px`); скрытие `SystemLoads` при выключенном `HardwareMonitor`; переключатели `ShowTrayIcon` и живой значок загрузки ОЗУ `ShowRamTrayIcon` (ЛКМ — очистить, 0% нагрузки PDH/WMI).
- **Оптимизации ЦП и ОЗУ (`MainWindow.TinyAsr.cs`, `Services/TinyAsrService.cs`, `MainWindow.Live.cs`, `MainWindow.Weather.cs`):** убран `DPDFNet` из фонового wake-word, потоки `TinyASR` снижены до `1–2`, добавлена выгрузка неактивных голосовых моделей, экспоненциальный backoff запросов погоды (`30s..300s`) и более редкий опрос алертов.

## 2.5.4-XQ — 2026-12-28

### New Features & Improvements
- **Game Integrations (`SteamDownloadService`, `MatchFoundService`, `GameStateService`):** local Steam download tracker with hybrid NIC + `content_log.txt` speed estimation (1 s live polling while active, ignores `228980` and paused jobs); `HSHELL_FLASH` match-found alerts with foreground/age/cooldown guards; opt-in local CS2/Dota 2 Valve GSI stats on `127.0.0.1:29341` (constant-time token check, UTF-8 without BOM, hides pill outside `CT`/`T` or on game exit). All toggles live in Settings.
- **Universal Device Battery Monitor & Side Badge (`DeviceBatteryService`, `Views/SideToast.cs`):** merged into the single original `battery` tile in **System** — supports Bluetooth Classic/BLE PnP, Logitech G HUB & HID++ 2.0, Sony DualSense/DS4 read-only HID, WinRT wireless gamepads, and AJAZZ AJ139 V2 (`VID_A8A5/A8A4&PID_2255`), with strict frame validation, jump filtering, instant hotplug (`DeviceWatcher` + `WM_DEVICECHANGE`), 36×36 LFI-style connect/disconnect badge, and collapsing-island toast anchoring.
- **Desktop Icon Layout Save/Restore (`CleanDesktop`):** saves and restores Explorer `SysListView32` icon positions (`desktop-icons.json`, UTF-8 no BOM) automatically with Clean Desktop and via manual buttons in Settings.
- **Offline Voice Control, Wake Word & DPDFNet Denoiser (`TinyAsrService`, `VoiceWakeService`, `VoiceCommandParser`, `DpdfNetDenoiserService`):** optional local Push-to-Talk & hands-free wake word (`остров` default) with adaptive noise floor, fast `AudioService.Master` audio ducking, `Microsoft.ML.OnnxRuntime 1.32.0` CPU denoiser with fast mixed-radix 320-pt FFT (`5 × 64`) and **Plain / Clean voice (DPDFNet)** mode in the Voice Recorder, broad RU/EN/UK commands (Windows apps, user folders, Lock PC, Show Desktop, `AppIndex`, short user app aliases like AyuGram/Steam/AIMP/Sublime Text, embedded Yandex Music, explicit browser search, fixed bogus bare-word URL bug), editable LFI-styled custom voice commands with `steam://rungameid/<id>` picker, and browser download buttons right in Settings.
- **Unified Auto Game Mode & Pinned Window Recovery (`MainWindow.Games.cs`, `PinWindowService`):** optional `AutoGameMode` pauses wake-word, mutes typing sounds, and trims idle WebView2 memory during games; pinned windows persist `{Hwnd, Pid}` in `pinned-windows.json` so killed/restarted sessions recover the pin indicator safely.
- **App Pulse Upgrades (`ActivityDb`, `ActivityCategories`, `MainWindow.ActivityPulse.cs`):** async non-blocking tab opening via cached snapshots and `GetSnapshot`, always-visible clickable **Daily bars** chart with productive overlay, incremental `O(batch)` rollup upserts + cached categories/compiled regexes + coalesced timeline segments, Unicode case-insensitive categories with legacy deduplication, regex validation warnings in the editor, and fixed `GetTopApps` category selection.
- **Localization & Tests:** synced all 6 language files (`en`, `uk`, `de`, `es`, `pt`, `zh` — 1,910 keys each) and expanded the unit test suite (`GameIntegrationsTests`, `DeviceAndDesktopTests`, `TinyAsrTests`, `ActivityPulseTests`).

### По-русски
- **Игровые интеграции (`SteamDownloadService`, `MatchFoundService`, `GameStateService`):** локальное отслеживание загрузок Steam с гибридной скоростью (`content_log.txt` + физический адаптер, опрос 1 с при активности, фильтр `228980` и пауз); уведомления «Матч найден» через `HSHELL_FLASH`; опциональная живая статистика CS2/Dota 2 по Valve GSI на `127.0.0.1:29341` (токен с `FixedTimeEquals`, конфиг без BOM, очистка при выходе из игры). Все функции отключаются в настройках.
- **Универсальный заряд устройств и боковой индикатор (`DeviceBatteryService`, `Views/SideToast.cs`):** единая оригинальная плитка батареи во вкладке **«Система»** — Bluetooth Classic/BLE PnP, Logitech G HUB и HID++ 2.0, Sony DualSense/DS4 (read-only HID), беспроводные геймпады WinRT и AJAZZ AJ139 V2 (`VID_A8A5/A8A4&PID_2255`), строгая проверка пакетов, фильтр скачков, мгновенный hotplug (`DeviceWatcher` + `WM_DEVICECHANGE`), круглый бейдж 36×36 в стиле LFI и привязка боковых уведомлений к сворачивающемуся острову.
- **Сохранение и восстановление значков рабочего стола (`CleanDesktop`):** позиции иконок `SysListView32` (`desktop-icons.json`, без BOM) автоматически сохраняются/восстанавливаются при переключении чистого стола и вручную кнопками в настройках.
- **Оффлайн-голос, активация по голосу и шумодав DPDFNet (`TinyAsrService`, `VoiceWakeService`, `VoiceCommandParser`, `DpdfNetDenoiserService`):** локальный Push-to-Talk и hands-free wake-word (`остров` по умолчанию) с адаптивным порогом шума, мгновенным приглушением звука через `_audio.Master`, CPU-шумодавом `Microsoft.ML.OnnxRuntime 1.32.0` на быстром смешанно-радиксном FFT `320 = 5 × 64` и выбором режима **«Простая запись» / «Чистый голос (DPDFNet)»** в диктофоне; расширенные команды RU/EN/UK (приложения Windows, папки, блокировка ПК, рабочий стол, `AppIndex`, короткие команды для AyuGram/Steam/AIMP/Sublime Text, Яндекс Музыка внутри острова, явный поиск в браузере, исправлена подстановка случайных слов в URL), редактируемые кастомные команды в стиле `SoftBox` с выбором Steam-игр (`steam://rungameid/<id>`) и кнопки перехода к загрузке нужных файлов прямо в настройках.
- **Единый игровой режим и восстановление закреплённых окон (`MainWindow.Games.cs`, `PinWindowService`):** опция `AutoGameMode` ставит на паузу wake-word, глушит звуки клавиш и сбрасывает память неактивных WebView2 во время игр; закреплённые окна сохраняют `{Hwnd, Pid}` в `pinned-windows.json`, чтобы после аварийного закрытия/перезапуска возвращать индикатор.
- **Улучшения App Pulse (`ActivityDb`, `ActivityCategories`, `MainWindow.ActivityPulse.cs`):** асинхронное открытие вкладки без задержек через кэш и `GetSnapshot`, всегда видимые кликабельные **«Столбики по дням»** с продуктивной частью, инкрементальные `UPSERT`-роллапы, кэш категорий и скомпилированных regex, склейка сегментов ленты, регистронезависимые категории (с автодедупликацией кириллицы и латиницы), валидация regex с подсветкой ошибок и исправленный выбор категории в топе приложений.
- **Локализация и тесты:** обновлены все 6 файлов `Assets/lang/*.json` (по 1 910 ключей), расширены юнит-тесты (`GameIntegrationsTests`, `DeviceAndDesktopTests`, `TinyAsrTests`, `ActivityPulseTests`).

## 2.5.3.1 — 2026-12-26

### Fixes (Possible Memory Leak)
- **Stop visual & rendering work while hidden or fullscreen (`MainWindow.xaml.cs`, `MainWindow.Seasons.cs`, `MainWindow.Media.cs`, `MainWindow.Games.cs`, `MainWindow.Details.cs`, `MainWindow.Glass.cs`):** pause `_seasonTimer` (checking visibility before `Morphing`), stop `CompositionTarget.Rendering`, `EqBars` animations, `VizControl()`, `CaptureFrost()`, `UpdateMiniArtRing()`, `UpdateLyricLine()`, `UpdateCoverAccent()`, and `TintShadow()`, release `ShadowHost.CacheMode` and compact frost buffers when hidden or fullscreen-hidden, and gate `StartRendering()` in `UpdateMediaUi()` / `SetGameFront()` behind active liquid/reactive effects. Skip `ShadowHost.Clip` rebuilds while hidden or when shadow is disabled, and dispose `_audioProbe` in `Shutdown()`.
- **Reduced hot-path allocations & safer native lifecycle (`Views/SeasonView.cs`, `MainWindow.Window.cs`, `Services/LayoutFixer.cs`, `Services/AimpRemote.cs`, `Services/MediaService.cs`, `Services/NotificationMirror.cs`, `MainWindow.TabBackgrounds.cs`, `MainWindow.Themes.cs`):** cache `StarPetal` geometries and static brushes/pens in `SeasonView`; cache frozen `Pen` objects in `OnOutline()`; safely join hook/worker threads on `LayoutFixer.Stop()` so rapid fullscreen flicker cannot stack hooks or COM spellcheckers; cap `WM_COPYDATA` album art payload to 16 MB; wrap `MemoryStream` instances in `using`.
- **Expanded memory diagnostics (`MainWindow.Perf.cs`):** on `>= +150 MB` jumps, `WatchMemory()` now logs `ws`, `handles`, `GDI`, `USER`, `threads`, `hidden`, `fsHidden`, `gameFront`, `gameMode`, `render`, `season`, `eq`, `viz`, `frost`, `playing`, and `AppId` (zero overhead at rest).

### По-русски
- **Остановка визуальной работы при скрытом острове и в полноэкранном режиме (`MainWindow.xaml.cs`, `MainWindow.Seasons.cs`, `MainWindow.Media.cs`, `MainWindow.Games.cs`, `MainWindow.Details.cs`, `MainWindow.Glass.cs`):** остановка `_seasonTimer` (проверка видимости вынесена до `Morphing`), `CompositionTarget.Rendering`, анимаций `EqBars`, `VizControl()`, `CaptureFrost()`, `UpdateMiniArtRing()`, `UpdateLyricLine()`, `UpdateCoverAccent()` и `TintShadow()`; сброс `ShadowHost.CacheMode` и очистка frost-буферов при скрытии; запуск `StartRendering()` только при реально активных эффектах; пропуск пересборки `ShadowHost.Clip` при скрытом острове или отключённой тени; `Dispose()` для `_audioProbe` при завершении.
- **Снижение аллокаций и безопасный жизненный цикл нативных ресурсов (`Views/SeasonView.cs`, `MainWindow.Window.cs`, `Services/LayoutFixer.cs`, `Services/AimpRemote.cs`, `Services/MediaService.cs`, `Services/NotificationMirror.cs`, `MainWindow.TabBackgrounds.cs`, `MainWindow.Themes.cs`):** кэширование геометрии `StarPetal` и статических кистей/перьев в `SeasonView`, замороженные `Pen` в `OnOutline()`, ожидание потоков (`Join`) в `LayoutFixer.Stop()`, лимит 16 МБ на обложки `WM_COPYDATA`, `using` для `MemoryStream`.
- **Расширенная диагностика памяти (`MainWindow.Perf.cs`):** при скачке `>= +150 МБ` `WatchMemory()` теперь пишет `ws`, `handles`, `GDI`, `USER`, `threads`, `hidden`, `fsHidden`, `gameFront`, `gameMode`, `render`, `season`, `eq`, `viz`, `frost`, `playing` и `AppId`.

## 2.5.3 — 2026-12-24

### Fixes & Improvements
- **Styled mixer scrollbar (`MainWindow.xaml`, `MainWindow.Mixer.cs`):** the **App Volume** list in the **System** tab now uses LFI's slim custom `ThinScrollViewer` scrollbar instead of the default Windows scrollbar, with breathing room beside volume percentages.
- **Overlay language dropdown (`App.xaml`, `Views/PopupTopmost.cs`, `MainWindow.xaml.cs`):** `SoftCombo` (used by **Interface Language**, **VPN app**, hotkeys, and **Configurations**) now opens as a floating topmost-managed `Popup` overlay instead of expanding its parent block inline, styled with `ComboBg` (dark/light aware), a soft drop shadow, and the slim `ThinScrollViewer` scrollbar. Auto-collapse and periodic Z-order reassertion pause while a dropdown is open.
- **Configurations as a dropdown list (`MainWindow.Settings.cs`):** saved configuration profiles now live inside a compact `SoftCombo` selector with **Apply** and **Delete** buttons beside it (auto-selecting newly saved profiles and showing a disabled empty state when none exist).
- **Clipboard pin & send to shelf (`Services/Settings.cs`, `MainWindow.Tools.cs`):** clipboard history items (text, images, and files) can now be pinned (`PinnedClips`, image PNGs stored under `%APPDATA%\DynamicIsland\pinned-clips\`, never exported in configs) so they stay at the top across restarts, the 30-item cap, toggling history/images, and **Clear** (which now clears only unpinned items). File clips also get a **Send to shelf** button.
- **Typing sound volume reset fix (`MainWindow.TypingSounds.cs`):** added `!IsLoaded` and no-op equality guards to `TypingSoundVolume_ValueChanged` so `InitializeComponent()` coercing `Minimum="5"` no longer overwrites the saved volume with `5%` on every restart.
- **Atelier synced with LFI (`MainWindow.Atelier.cs`, `MainWindow.Outfits.cs`, `MainWindow.Media.cs`):** added LFI-specific settings across Atelier tabs (`IdleOpacity`, `InvulnerableOpacity`, `GlassTint`, `ShowShadow`, `MenuButton`, `ShowScheduleInPill`, `ShowScheduleWithKaraoke`, `ShowCountryIndicator`, `MusicPlayerWave`, `MusicWaves`, `KaraokePriority`, `ShowDataWithKaraoke`, `ShowCameraSideDot`, `ShowMicMuteDot`, `ShowSoundMuteDot`, `WheelSwitchesTabs`, `MergeTimerCalendar`), wired hit-testing for `SchedulePill`, `CountryBadge`, `MiniArtRing`/`Track`, and mute/camera dots, fixed `MiniArtTrack` corner radius updates when changing cover shape in Atelier, and persisted new options in undo history and `IslandOutfit`.
- **Lightweight tab & tile background images (`MainWindow.TabBackgrounds.cs`, `MainWindow.xaml`):** added per-tab background images (shown only when expanded on that tab, clipped to the island outline) and a shared tile/block background `ImageBrush` under Atelier → **Tabs** / **Tiles**, with opacity sliders (`5–85%`). Images are downscaled once on import (`800px` tabs / `640px` tiles, JPEG q85) into `%APPDATA%\DynamicIsland\tab-bgs\`, cached as frozen bitmaps, trimmed on memory compact, and excluded from config export.
- **Safety & backup improvements (`Services/Settings.cs`, `tests/DynamicIsland.Tests/TestSettingsGuard.cs`):** automatic one-time `settings.json.bak` snapshot whenever the app version changes, plus a global test `[ModuleInitializer]` guard so tests can never touch the user's real `settings.json` or `log.txt`.
- **App Pulse — lightweight built-in activity tracker (`Services/ActivityDb.cs`, `Services/ActivityTrackerService.cs`, `MainWindow.ActivityPulse.cs`):** dedicated **Activity** tab backed by local SQLite (`WAL`, `synchronous = NORMAL`, in-memory heartbeat merging, batched 60 s transactional flushes, pre-aggregated `daily_rollups`), browser title/domain parsing, Incognito scrubbing, app exclusions, AFK detection with fullscreen-media override, break reminders, full category editor (built-in & custom regex rules, colors, 3-state productivity; teal `#2DD4BF` for System, gray `#8E8E93` strictly for uncategorized), day timeline (`00:00–24:00`), daily trend chart, JSON/CSV import & export, and a master on/off switch in **Settings → General**.
- **Track Recognition via API (`Services/TrackRecognizerService.cs`, `MainWindow.TrackRecognizer.cs`):** on-demand 6-second audio capture from **system audio** or **external microphone** (quick toggle right beside **Identify** in the **Music** tab and in Settings), converted in memory to mono `16 kHz` PCM WAV with zero idle overhead; supports **AudD** and **ACRCloud** with locally DPAPI-encrypted API keys (never exported), auto-copies recognized track titles to clipboard, auto-hides status/results cleanly, and adds tracks straight to LFI favorites.
- **UI & stability fixes (`MainWindow.Polish.cs`, `MainWindow.Themes.cs`, `MainWindow.TabBackgrounds.cs`):** fixed rapid wheel tab-switching leaving pages unclickable/invisible, prevented `WheelTabs` from hijacking active `ScrollViewer` lists, and fixed replacing island/tab/tile photos by loading via `MemoryStream` without WPF URI cache conflicts.

### По-русски

- **Слайдер прокрутки микшера в стиле LFI (`MainWindow.xaml`, `MainWindow.Mixer.cs`):** список **«ГРОМКОСТЬ ПРОГРАММ»** во вкладке **«Система»** переведён на тонкий фирменный `ThinScrollViewer` вместо стандартной полосы прокрутки Windows, добавлен отступ справа от процентов громкости.
- **Поверхностный выпадающий список языков (`App.xaml`, `Views/PopupTopmost.cs`, `MainWindow.xaml.cs`):** `SoftCombo` (язык интерфейса, VPN-приложение, хоткеи, конфигурации) теперь открывается поверхностным `Popup` с управлением topmost и мягкой тенью вместо расширения блока, использует адаптивный фон `ComboBg` (тёмная/светлая тема) и тонкий ползунок `ThinScrollViewer`. Автосворачивание острова и принудительный `KeepTopmost` ставится на паузу на время открытого списка.
- **Конфигурации списком (`MainWindow.Settings.cs`):** сохранённые профили конфигураций вынесены в компактный выпадающий список `SoftCombo` с кнопками **«Применить»** и **«Удалить»** рядом (новый профиль выбирается автоматически, при пустом списке отображается аккуратная заглушка).
- **Закрепление в буфере обмена и отправка на полку (`Services/Settings.cs`, `MainWindow.Tools.cs`):** элементы истории буфера (текст, картинки, файлы) можно закреплять — они сохраняются в `PinnedClips` (PNG-картинки в `%APPDATA%\DynamicIsland\pinned-clips\`, не попадают в экспорт конфигов), держатся вверху списка и переживают перезапуск, лимит 30 записей, отключение истории/картинок и кнопку **«Очистить»** (очищаются только незакреплённые). Для файлов добавлена кнопка **«Отправить на полку»**.
- **Исправлен сброс громкости клавиш при перезапуске (`MainWindow.TypingSounds.cs`):** добавлены проверки `!IsLoaded` и равенства значения в `TypingSoundVolume_ValueChanged`, чтобы коэрсия `Minimum="5"` во время `InitializeComponent()` больше не перезаписывала сохранённую громкость значением `5%`.
- **Синхронизация Ателье с LFI (`MainWindow.Atelier.cs`, `MainWindow.Outfits.cs`, `MainWindow.Media.cs`):** в Ателье добавлены параметры форка (`IdleOpacity`, `InvulnerableOpacity`, `GlassTint`, `ShowShadow`, `MenuButton`, `ShowScheduleInPill`, `ShowScheduleWithKaraoke`, `ShowCountryIndicator`, `MusicPlayerWave`, `MusicWaves`, `KaraokePriority`, `ShowDataWithKaraoke`, `ShowCameraSideDot`, `ShowMicMuteDot`, `ShowSoundMuteDot`, `WheelSwitchesTabs`, `MergeTimerCalendar`), выбор элементов `SchedulePill`, `CountryBadge`, `MiniArtRing`/`Track` и индикаторов по Alt+клику, исправлено обновление скругления рамки прогресса `MiniArtTrack` при смене формы обложки, а новые параметры сохраняются в отмене (Ctrl+Z) и образах (`IslandOutfit`).
- **Лёгкие фоновые изображения для вкладок и блоков (`MainWindow.TabBackgrounds.cs`, `MainWindow.xaml`):** в Ателье → **«Вкладки»** и **«Плитки»** можно поставить своё изображение на фон конкретной вкладки (рисуется только в развёрнутом состоянии и обрезается по контуру острова) и на фон всех блоков/плиток (одна общая замороженная `ImageBrush`) с настройкой яркости (`5–85%`). Картинки сжимаются один раз при выборе (`800px` / `640px`, JPEG q85) в `%APPDATA%\DynamicIsland\tab-bgs\`, кэшируются с `Freeze()`, очищаются при сжатии памяти и не попадают в экспорт конфигов.
- **Защита настроек и тестов (`Services/Settings.cs`, `tests/DynamicIsland.Tests/TestSettingsGuard.cs`):** автоматический бэкап `settings.json.bak` при смене версии приложения и глобальный `[ModuleInitializer]`-барьер, не позволяющий тестам касаться реальных файлов пользователя.
- **App Pulse — лёгкий встроенный трекер активности (`Services/ActivityDb.cs`, `Services/ActivityTrackerService.cs`, `MainWindow.ActivityPulse.cs`):** отдельная вкладка **«Активность»** на локальном SQLite (`WAL`, `synchronous = NORMAL`, склейка интервалов в памяти, пакетный сброс раз в 60 с, предсчитанные `daily_rollups`), парсинг заголовков и доменов браузеров, скрытие заголовков Инкогнито, исключения приложений, AFK-детектор, напоминания о перерывах, полноценный редактор встроенных и своих категорий (regex, палитра цветов, 3 состояния продуктивности; бирюзовый `#2DD4BF` для «Системы», серый `#8E8E93` только для «без категории»), лента дня `00:00–24:00`, тренд по дням, импорт/экспорт JSON/CSV и полное отключение в **Настройки → Основные**.
- **Распознавание треков по аудио через API (`Services/TrackRecognizerService.cs`, `MainWindow.TrackRecognizer.cs`):** запись 6 секунд **системного звука** или **внешнего микрофона** строго по нажатию (переключатель источника прямо рядом с кнопкой **«Узнать»** во вкладке «Музыка» и в Настройках), конвертация в памяти в mono `16 kHz` PCM WAV без нагрузки в простое; поддержка **AudD** и **ACRCloud** с локальным шифрованием ключей (DPAPI, вне экспорта конфигов), автокопирование найденного трека в буфер обмена, автоскрытие статусов/результатов и добавление в избранное LFI.
- **Исправления UI и стабильности (`MainWindow.Polish.cs`, `MainWindow.Themes.cs`, `MainWindow.TabBackgrounds.cs`):** исправлено зависание кликов/скролла при быстром перелистывании вкладок колесом, перехват колеса над прокручиваемыми списками и повторная замена фото острова/вкладок/блоков без конфликтов кэша WPF URI.

## 2.5.2 — 2026-12-24

### Desktop Widgets System Rewrite (Fixes upstream #36)
- **True Z-order & Win10/11-safe occlusion detection (`WidgetPause.CoveredAbove`):** walks only windows strictly above each widget (`GW_HWNDPREV`), ignores shell/UWP host chrome (`CoreWindow`, `XamlExplorerHostIslandWindow`, `InputSite`, `IME`, etc.) and click-through / near-invisible layered windows (`WS_EX_LAYERED` alpha `< 20`), preventing false-positive freezes on the desktop. Fullscreen detection (`Native.IsFullscreenAppActiveOnMonitor`) is now checked per widget monitor instead of only the island's monitor.
- **Unified event-driven push & per-widget scheduler (`WidgetSchedule`):** widgets no longer rely solely on a 1 Hz global timer blocked by island `Morphing`. Data changes (`media`, `weather`, `focus`, `stats`, etc.) push immediately via `InvalidateWidgets`/`InvalidateWidget` (even while paused so content is never stale), while periodic polling uses per-widget intervals (`1 s` active music/clock/timer, `2 s` CPU/GPU/RAM/net, `5 s` top/photos, `15 s` disk/battery, `30 s` calendar/sun/moon/tree, event-only for static/interactive widgets).
- **Consistent pause contract across animations:** `MusicRecordView`, `MusicBarsView`, `WaterWidget`, and `BreatheWidget` now honor `Paused`, eliminating runaway 24–30 fps animations when a widget is covered/paused and lowering idle CPU/GPU load.
- **Disposable widget lifecycle & leak fixes (`WidgetCleanup`):** replacing, resizing (`SwapContent`), collapsing, disabling, or closing gallery previews cleanly unsubscribes `PausedChanged`/`Deactivated`/`PreviewKeyDown`, stops internal timers (`Stopwatch`, `Notes`, `Music` volume fade, `WeatherAtmosphere`), and disposes animations. Explicit build context fixes `Window.GetWindow == null` during `SwapContent` (restoring `NoTextShadow` on `MusicWidget` and corner radius on `PhotosWidget`).
- **Music widget consistency & thread-safety:** `MusicBig`, `TickMusicLyrics`, and `PlayerVolume`/`SetPlayerVolume` now share `_playerMedia` with `MusicWidget` (keeping tracks paused longer than 2 min intact), timeline/level bars subscribe to `SizeChanged` on first layout, `_cpuTopNow` updates on the UI thread, `_widgetsAllPaused`/`_pauseReason` reset cleanly when widgets are hidden/disabled, and `GalleryCell` previews no longer poll all 34 widgets at 1 Hz.
- **Lower allocations & better diagnostics:** frozen cached brushes/pens in `WeatherAtmosphere`, `Sparkline`, `WeatherChart`, and `SunArc`; diff-checked animations in `TopWidget`, `VolumeWidget`, `LevelWidget`, `FocusWidget`, `SunWidget`, and `MoonWidget`; in-place process rows in `SystemWidget`; reduced `SetFontDeep` tree walks; live widget count/pause/tick timing in the debug panel (`Ctrl+Alt+Shift+D`); new unit and STA tests (`WidgetSystemTests`).
- **Shareable config export/import (`Settings.ShareableConfigKeys`):** saved profiles and exported JSON files now use a strict allowlist containing only LeFleur Island settings (themes, tabs, gestures, hotkeys, animations, widget styles) and never include favorites, local app/file/photo paths, schedules, notes, todos, reminders, alarms, API keys, habits, or monitor coordinates. Importing a legacy/partial config ignores personal keys and preserves existing local data and omitted settings.
- **CPU Performance Boost control (`CpuBoostService`, `MainWindow.CpuBoost.cs`):** dedicated **System** tab tile to switch Windows `PERFBOOSTMODE` (`Выкл` / `Эффект.` / `Вкл` / `Агресс.`) separately for AC and DC via `powrprof.dll` with an optional auto-reset to **Enabled** after a PC reboot (`CpuBoostResetOnBoot`, on by default).
- **Pin Window on top (`PinWindowService`, `MainWindow.PinWindow.cs`):** global hotkey (`Ctrl+Alt+F` / `Ctrl+Shift+F` backup) and island context-menu action to toggle `HWND_TOPMOST` on any regular window, with a compact pin badge in the folded pill (tooltip lists pinned windows; click unpins all). Respects Z-order priority so pinned windows stay below the island and compact topmost overlays/flags (such as Punto Switcher), and automatically unpins all windows on LFI exit or PC shutdown.
- **Keyboard Lock / Cleaning Mode (`KeyboardLockService`, `MainWindow.KeyboardLock.cs`):** one-click switch in the **System** tab blocks all physical keystrokes via `WH_KEYBOARD_LL` while keeping the mouse free to click the floating unlock banner (also unlocks on `Esc ×5` or app exit; removed the unreliable `Ctrl+Alt+Shift+L` shortcut).
- **Compact System tab & scrollable app volume list (`MainWindow.Mixer.cs`):** `MixerTile` now renders as a compact scrollable list with an item count and collapse/expand toggle; **Caffeine** and **Keyboard Lock** sit side-by-side in one row.
- **Complete localization across all 6 languages (`en`, `uk`, `de`, `es`, `pt`, `zh`):** translated all new v2.5.2 strings and previously missed UI keys (exact key parity: 1684 keys in each language file).

### По-русски

- **Честное определение перекрытия по Z-order (`WidgetPause.CoveredAbove`):** исправлена первопричина upstream issue #36. Проверка обходит только окна строго выше виджета (`GW_HWNDPREV`), игнорирует системные окна Win10/11 (`CoreWindow`, `XamlExplorerHostIslandWindow`, `InputSite`, `IME` и др.) и прозрачные слои (`WS_EX_LAYERED` с альфой `< 20`). Полноэкранный режим (`Native.IsFullscreenAppActiveOnMonitor`) теперь определяется отдельно для монитора каждого виджета.
- **Единый планировщик и push-обновления (`WidgetSchedule`):** убрана блокировка тика виджетов по `Morphing` островка. Изменения данных (`media`, `weather`, `focus`, `stats` и др.) проталкиваются сразу через `InvalidateWidgets`/`InvalidateWidget` (даже в паузе, чтобы данные никогда не устаревали), а фоновый опрос разделён по интервалам (`1 с` активная музыка/часы/таймер, `2 с` CPU/GPU/RAM/сеть, `5 с` процессы/фото, `15 с` диск/батарея, `30 с` календарь/солнце/луна/ёлка, без опроса для событийных виджетов).
- **Единый контракт паузы для всех анимаций:** `MusicRecordView`, `MusicBarsView`, волна в `WaterWidget` и `BreatheWidget` теперь останавливаются при `Paused`, устраняя вращение/волны поверх «замершего» текста и лишнюю нагрузку CPU/GPU.
- **Жизненный цикл `WidgetCleanup` и устранение утечек:** при замене, смене размера (`SwapContent`), сворачивании, выключении и закрытии галереи гарантированно отписываются `PausedChanged`/`Deactivated`/`PreviewKeyDown`, останавливаются внутренние таймеры (`Stopwatch`, `Notes`, `Music`, `WeatherAtmosphere`) и анимации. Явная передача хоста чинит `NoTextShadow` у `MusicWidget` и радиус рамки у `PhotosWidget` при `SwapContent`.
- **Согласованность музыкального виджета и надёжность:** `MusicBig`, `TickMusicLyrics` и `PlayerVolume`/`SetPlayerVolume` переведены на единый `_playerMedia` (трек на паузе дольше 2 мин больше не пропадает), прогресс-бары и заливки подписаны на `SizeChanged`, исправлена гонка `_cpuTopNow`, сброс `_widgetsAllPaused`/`_pauseReason` при скрытии/выключении виджетов, а галерея больше не опрашивает все 34 превью каждую секунду.
- **Оптимизации и диагностика:** кэшированные `Freeze()`-кисти и перья в `WeatherAtmosphere`, `Sparkline`, `WeatherChart` и `SunArc`; diff-проверка анимаций в `TopWidget`, `VolumeWidget`, `LevelWidget`, `FocusWidget`, `SunWidget` и `MoonWidget`; переиспользование строк процессов в `SystemWidget`; отказ от обхода `SetFontDeep` каждую секунду; строка статистики виджетов в панели отладки (`Ctrl+Alt+Shift+D`); добавлены модульные и STA-тесты (`WidgetSystemTests`).
- **Безопасный экспорт/импорт конфигураций (`Settings.ShareableConfigKeys`):** сохранённые профили и экспортируемые JSON-файлы теперь формируются по строгому allowlist только из настроек LeFleur Island (темы, вкладки, жесты, хоткеи, анимации, оформление виджетов) — без избранных треков, путей к приложениям/файлам/фото, расписания, заметок, дел, напоминаний, будильников, API-ключей, привычек и координат мониторов. При импорте старого или неполного конфига личные данные и отсутствующие в файле настройки сохраняются нетронутыми.
- **Управление турбобустом процессора (`CpuBoostService`, `MainWindow.CpuBoost.cs`):** отдельная плитка во вкладке **«Система»** для переключения `PERFBOOSTMODE` (`Выкл` / `Эффект.` / `Вкл` / `Агресс.`) раздельно для сети и батареи напрямую через `powrprof.dll`, с опцией автоматического включения (`Вкл`) после перезагрузки ПК (`CpuBoostResetOnBoot`, включена по умолчанию).
- **Закрепление любого окна поверх всех (`PinWindowService`, `MainWindow.PinWindow.cs`):** глобальный хоткей (`Ctrl+Alt+F`, резерв `Ctrl+Shift+F`) и пункт в меню островка для переключения `HWND_TOPMOST` на любом обычном окне, с иконкой булавки в пилюле (подсказка показывает список закреплённых окон, клик открепляет все). Соблюдается приоритет Z-order — закреплённые окна не перекрывают островок и компактные системные флажки/оверлеи (например, Punto Switcher), а при выходе из LFI или завершении работы ПК все закреплённые окна автоматически открепляются.
- **Замок клавиатуры «Для кота / чистки» (`KeyboardLockService`, `MainWindow.KeyboardLock.cs`):** переключатель во вкладке **«Система»** блокирует все нажатия клавиш через `WH_KEYBOARD_LL`, оставляя мышь свободной для клика по плавающему баннеру разблокировки (также снимается по `Esc ×5` или при выходе; ненадёжная комбинация `Ctrl+Alt+Shift+L` убрана).
- **Компактная вкладка «Система» и список громкости (`MainWindow.Mixer.cs`):** микшер программ оформлен как компактный прокручиваемый список со счётчиком и кнопкой сворачивания; плитки **Caffeine** и **Замок клавиатуры** объединены в один ряд.
- **Полный перевод на все 6 языков (`en`, `uk`, `de`, `es`, `pt`, `zh`):** переведены все новые строки v2.5.2 и ранее пропущенные ключи интерфейса (равное число ключей — 1684 в каждом файле).

## 2.5.1 — 2026-12-24

### LeFleur Island Additions & Fixes
- **Keyboard Typing Sounds (`TypingSoundService`):** optional low-latency sound feedback on every keypress driven by a lightweight non-blocking `WH_KEYBOARD_LL` hook and a single persistent polyphonic `WaveOut` voice mixer (`NAudio.WinMM`). Includes 4 synthesized built-in sound packs (**Mechanical**, **Typewriter** with carriage bell on `Enter`, **LeFleur** soft droplet tap, **LaRCorp** tactical micro-impulse) plus **Custom** WAV folder support (`%APPDATA%\DynamicIsland\key-sounds\`), distinct `Key` / `Space` / `Enter` / `Backspace` sounds, optional pitch/volume jitter, preview button, and independent `5–100%` volume control.
- **Smart auto-pause:** automatically mutes typing sounds during fullscreen games, active Discord calls / microphone capture, and password input fields, and uses zero hooks or audio devices while disabled.
- **Caffeine / Keep Awake (`CaffeineService`):** dedicated tile in the **System** tab to prevent display/PC sleep (`30m`, `1h`, `3h`, `∞`) with a compact cup indicator and countdown in the pill; always restores normal Windows sleep state on exit.
- **Hybrid Ambient Sound Mixer (`AmbientMixerService`):** calm musical procedural layers (**Warm Pad**, **Singing Bowls / Chimes**) + soft nature fallbacks inside the **Music** tab (**Ambient** button), seamlessly paired with on-demand downloaded real MIT recordings (`remvze/moodist`, ~9 MB, zero installer bloat) and custom user `.mp3`/`.wav` loops stored in `%APPDATA%\DynamicIsland\ambient\`, with 3 presets, master volume, saved mix, and zero CPU/audio usage when paused.
- **Camera Indicator Dot inside the Island (`MainWindow.CameraDot.cs`, `CameraActivityMonitor`):** glowing green dot inside the folded pill whenever any app accesses the webcam (powered by `MFCreateSensorActivityMonitor` for Windows 11 24H2–26H2 plus `ConsentStore` fallback), showing the app name(s) on hover.
- **Class / Lesson Schedule (`ScheduleService`, `MainWindow.Schedule.cs`):** compact **Schedule** tile in the **Calendar** tab with a scrollable feed to add/edit/remove entries (`Title`, `HH:mm` start/end, optional room) with clickable multi-day pills (`All`, `Mon–Sun`), automatic day-specific overrides for matching titles, active highlight, progress bar, remaining time, next-class countdown, pill display that keeps clock & weather visible, an optional compact countdown chip during karaoke/music (`ShowScheduleWithKaraoke`), a global pause-for-today hotkey (`Ctrl+Alt+L` / `Ctrl+Shift+L` backup, auto-resumes next day, plus a **Pause** button in the tile), and an explicit on/off switch in **Settings**.
- **Country Flag Indicator (`IpInfoService`):** clickable rounded PNG flag image (no text code; cached in `%APPDATA%\DynamicIsland\flags\`) beside the clock in the **expanded island header** only (tooltip with country, city, IP), cached IP polling every 5 minutes, click-to-refresh, automatic refresh ~2.5 s after VPN toggle, and a **Settings** toggle.
- **License switched to GPL-3.0 (`GPL-3.0-or-later`):** upstream MIT license preserved in `LICENSE-UPSTREAM-MIT` and dependency notices documented in `THIRD_PARTY_NOTICES.md`.

### По-русски

- **Звук при вводе текста с клавиатуры (`TypingSoundService`):** опциональный отклик на нажатие клавиш через лёгкий неблокирующий `WH_KEYBOARD_LL`-хук и единый полифонический микшер `WaveOut` (без новых зависимостей). Доступны 4 встроенных синтезированных набора (**Механика**, **Печатная машинка** с «дзынь» на `Enter`, **LeFleur** — мягкая стеклянно-деревянная капля, **LaRCorp** — тактический микро-импульс) и **Свои звуки** из `%APPDATA%\DynamicIsland\key-sounds\` (`key.wav`, `space.wav`, `enter.wav`, `backspace.wav`), отдельные звуки спецклавиш, лёгкая вариация тона/громкости, кнопка **«Прослушать»** и независимая громкость `5–100%`.
- **Умная автопауза:** автоматическое отключение в полноэкранных играх, во время звонков / работы микрофона и в полях ввода паролей; при выключенном тумблере хук и аудиоустройство не задействуются.
- **Caffeine / Не спать (`CaffeineService`):** плитка во вкладке **«Система»** (`30 мин`, `1 ч`, `3 ч`, `∞`), предотвращающая выключение экрана и сон ПК, с иконкой чашки и обратным отсчётом в пилюле и гарантированным сбросом при выходе.
- **Гибридный эмбиент-микшер (`AmbientMixerService`):** спокойные музыкальные слои (**Тёплый пэд**, **Чаши / перезвон**) + мягкий синтез природы во вкладке **«Музыка»** (кнопка **«Эмбиент»**), загрузка живых аудиолупов по кнопке **«Скачать звуки»** (MIT `remvze/moodist`, ~9 МБ — без утяжеления установщика) и поддержка **своих `.mp3`/`.wav`** из `%APPDATA%\DynamicIsland\ambient\`, с 3 пресетами, общей громкостью, сохранением микса и нулевой нагрузкой на паузе.
- **Индикатор камеры внутри острова (`MainWindow.CameraDot.cs`, `CameraActivityMonitor`):** зелёный кружок внутри пилюли при использовании камеры любым приложением (`MFCreateSensorActivityMonitor` для Windows 11 24H2–26H2 + резерв через `ConsentStore`), с показом названия приложения при наведении.
- **Расписание пар / лент / уроков (`ScheduleService`, `MainWindow.Schedule.cs`):** компактная плитка **«РАСПИСАНИЕ»** во вкладке **«Календарь»** с прокручиваемой лентой, добавлением, редактированием и удалением записей (название/номер ленты, начало/конец `ЧЧ:ММ`, кабинет), кнопками-чипами выбора дней недели (**«Все»**, `Пн–Вс`), автоматическим приоритетом дня над «Каждый день» при совпадающем названии, подсветкой текущей записи, прогресс-полосой, остатком времени, обратным отсчётом в пилюле без скрытия часов/погоды, опциональным кратким отсчётом при караоке/музыке (`ShowScheduleWithKaraoke`), глобальной комбинацией клавиш для остановки отсчёта на сегодня (`Ctrl+Alt+L`, резерв `Ctrl+Shift+L`, завтра продолжится автоматически; плюс кнопка **«Пауза»** в плитке) и отдельным тумблером **включения/выключения функции в Настройках**.
- **Флаг страны (IP / VPN) рядом с часами (`IpInfoService`):** кликабельная картинка флага (PNG без текстового кода, с локальным кэшем в `%APPDATA%\DynamicIsland\flags\`) в верхней строке **только открытого острова** рядом с часами (подсказка со страной, городом и IP), кэш IP на 5 минут, обновление по клику и через ~2.5 с после переключения VPN, плюс тумблер в **Настройках**.
- **Смена лицензии на GPLv3** (`GPL-3.0-or-later`; уведомление MIT оригинального Atoll сохранено в `LICENSE-UPSTREAM-MIT`, список сторонних лицензий — в `THIRD_PARTY_NOTICES.md`).

## 2.5.0 — 2026-12-17

### LeFleur Island Additions & Fixes
- **Smart AIMP & Yandex Music "My Wave" Favorites:** clicking a favorite AIMP track preserves `{GUID}` playlist IDs, matches AIMP's active track and `.aimppl4` playlists (prioritizing `PlayingStorage`/`ActiveStorage` from `AIMP.ini`), verifies the switch via `AimpRemote` without adding duplicates, and cleanly falls back to launching the file if needed; liking tracks on Yandex Music (including "My Wave") resolves the direct track URL via API/DOM and auto-plays it inside LFI's built-in player instead of leaving you on a search page.
- **Data & Clock Display Alongside Karaoke (`ShowDataWithKaraoke`):** optional switch in *Settings → Behavior* to keep the clock and right-side pill data (weather, battery) visible next to the equalizer and live karaoke lyrics without overlapping.
- **Close on Click on Administrator (elevated) Windows:** detects focus switches to external/elevated windows (where UIPI masks `GetAsyncKeyState`) and handles `Deactivated` even in click-outside close mode (`CollapseOnMouseLeave = false`).
- **5-Second Smart Previous Track & AIMP History Fallback:** `MediaService.Previous()` rewinds to `0:00` when position `>= 5 s` and switches back to the previous track when `< 5 s`, backed by `AimpRemote` in-memory track history and verified `.aimppl4` playlist indexing so `ShuffleMode` and `StarShuffle` plugins step back reliably.
- **Instant Audio Focus Switching & Player Sound-Wave Toggle:** `MediaService` monitors all Windows SMTC sessions in real time and immediately transfers focus from a silent/paused player to the active playing player (e.g., `AIMP ⇄ Yandex Music`, even under `KaraokePriority`); added **Sound wave in player** (`MusicPlayerWave`) switch in *Settings → Appearance → Animation* to hide `MusicWave`.
- **Bespoke `LeFleur · Светлая` & `LeFleur · LaRCorp` Theme Artwork:** added continuous animated scenes in `SeasonView` (visible across folded pill, open/close morphing, expanded island, and theme gallery previews) plus matching `WidgetThemes` (`lefleur` blossoms/butterflies/pearl filigree & `larcorp` crimson-turquoise HUD circuits/reactor/embers).
- **Reliable 30 FPS Hover Open/Close:** prevents transient `MouseLeave` events during `GrowWindow` / morphing / `WS_EX_TRANSPARENT` transitions from cancelling `_expandDelay`, adds edge tolerance in `OnOutline`, and polls hover transitions reliably at 30 Hz.
- **Reduced Disk Writes & Relaxed Aggressive Optimizations:** buffered async `Log.Write` batching (`Log.Buffered`), no-op `Settings.Save()` deduplication (`_lastWrittenJson`), reduced WebView2 disk/media cache, relaxed `GC.ConserveMemory` (`3`), and disabled forced CSS animation freezing (`atoll-bg`) and 15 s WebView2 working-set trimming by default for smoother responsiveness.

### Synced from Upstream 2.5.0
- **Motion on real springs.** The island opens, folds and changes size along the same path at 60 or 144 Hz; its corners never overshoot; the content waits for the outline and comes into focus. While nothing moves, nothing is drawn at all.
- **Liquid glass that bends light.** The island's edge refracts the desktop like a slab of glass, colours split a little when it moves fast, and the edge facing the cursor catches its light. Sliders in *Settings → Appearance*: edge depth, lens strength, rainbow edge, frost.
- **Moments.** At start the island comes out of a point; a second live activity is pulled out as a bubble that tears off (click it to swap the two); a notification falls on the island as a drop; countdown digits turn over like a drum.
- **Choose the player.** On the Music tab, click the player's name under the song: every player that reports to Windows is listed, the playing ones marked (plus AIMP support in `PlayerProcessNames`); "Open the player" brings its window up.
- **Motion setting & Windows system switches:** Off, Subtle or Expressive (`MotionLevel`); adapts to Windows' animation/transparency settings, battery and energy saver.
- **Clicks only on the island (`MainWindow.Window.cs`):** around its outline clicks pass through to whatever is under it (preserving LeFleur Island's invulnerability mode).
- **Direct3D 11 snowfall (`Direct3DSnowfall`):** GPU-rendered snowfall on a dedicated thread and snow that bends with the island's outline.
- **Hidden debug panel (`Ctrl+Alt+Shift+D`):** live FPS, frame time, CPU/GPU/memory load and spring/glass sliders.
- **Upstream reliability fixes:** settings `ReadPatiently` / `Untouchable` / retry-on-lock, `SleepTimer` end-of-track & sleep skip, `MediaService.IgnoreEmptyTimeline` & seek lock, RFC 5545 calendar recurrence fixes, ZIP drop-zone fixes, download/weather/VPN/notification fixes.

### По-русски

**Нововведения и исправления LeFleur Island**
- **Умное избранное для AIMP и «Моей волны» Яндекс Музыки:** сопоставление треков AIMP с сохранением `{GUID}` в `.aimppl4` (с приоритетом активного плейлиста из `AIMP.ini`), проверкой реального переключения через `AimpRemote` без создания дубликатов и безопасным откатом к открытию файла; для Яндекс Музыки («Моя волна») трек находится через API/DOM и автоматически запускается во встроенном плеере вместо остановки на поиске.
- **Режим показа данных и времени при караоке (`ShowDataWithKaraoke`):** тумблер в *Настройки → Поведение* позволяет отображать часы вместе с погодой / зарядом батареи и эквалайзером во время активного караоке без наложения элементов.
- **Закрытие при клике по окну с правами администратора:** отслеживание переключения фокуса на внешние/elevated окна (в обход UIPI-ограничений `GetAsyncKeyState`) и корректная обработка `Deactivated` в режиме закрытия по клику вне острова.
- **Умная кнопка «Предыдущий трек» (порог 5 секунд):** при позиции `≥ 5 с` перематывает на `0:00`, при `< 5 с` переключает на предыдущий трек — с историей переключений `AimpRemote` и индексацией `.aimppl4` для корректной работы при `ShuffleMode` / `StarShuffle`.
- **Мгновенный авто-аудиофокус и скрытие волны в плеере:** `MediaService` отслеживает все SMTC-сессии и сразу переводит фокус с замолчавшего плеера на воспроизводящий (`AIMP ⇄ Яндекс Музыка`, даже при включённом приоритете караоке); добавлен тумблер **`Волна от звука в проигрывателе`** (`MusicPlayerWave`) в *Настройки → Внешний вид → Анимация*.
- **Фирменные анимированные сцены `LeFleur · Светлая` и `LeFleur · LaRCorp`:** непрерывные сцены в `SeasonView` для свёрнутой пилюли, морфинга, раскрытого острова и карточек галереи (**LeFleur** — цветы, бабочки, жемчужное кружево и лепестки; **LaRCorp** — бордово-бирюзовые HUD-трассы, вращающаяся призма и искры) плюс одноимённые темы виджетов (`WidgetThemes`).
- **Стабильное открытие/закрытие по наведению при 30 FPS:** защита `_expandDelay` от ложных `MouseLeave` при `GrowWindow` / смене `WS_EX_TRANSPARENT`, допуск по контуру `OnOutline` и страховочная 30 Гц проверка курсора.
- **Снижение записи на диск и смягчение агрессивной оптимизации:** буферизованная пакетная запись логов (`Log.Buffered`), пропуск повторной записи неизменившихся настроек (`Settings`), уменьшенный кэш диска WebView2, смягчение `GC.ConserveMemory` (`3`) и отключение принудительной заморозки CSS-анимаций (`atoll-bg`) и частого `TrimProcesses` по умолчанию ради стабильности.

**Синхронизировано с Upstream 2.5.0**
- **Движение на настоящих пружинах и остановка отрисовки в покое:** единая траектория на 60–144 Гц без перелёта углов и лишних перерисовок в покое.
- **Жидкое стекло с преломлением (`LiquidLensEffect`):** преломление края, дисперсия на скорости, блик от курсора и 4 слайдера в *Настройки → Внешний вид*.
- **Моменты:** появление из точки, отрывающийся пузырь второй активности, падение уведомления каплей, барабан цифр отсчёта.
- **Меню выбора плеера и «Открыть плеер»:** выбор отслеживаемого источника по клику на название плеера во вкладке «Музыка» (включая AIMP).
- **Настройка «Движение» и системные переключатели Windows:** Выкл / Сдержанно / Выразительно, учёт эффектов анимации/прозрачности Windows, батареи и экономии энергии.
- **Клики только по контуру острова и снегопад на D3D11**, скрытая отладочная панель (`Ctrl+Alt+Shift+D`), а также защита настроек от блокировки антивирусом/бэкапом, фиксы таймера сна, календаря RFC 5545, ZIP-зоны, загрузок и погоды.

## 2.4.1 — 2026-12-10

- **Big dialog cards outside invulnerability (mini-pills stay click-through):** large dialog windows ("What's New", Welcome, Translate) remain opaque and clickable during invulnerability mode, while compact Discord mini-pill, side toasts, and key pills follow invulnerability seamlessly.
- **Native AIMP track-change fix:** `AimpRemote` offloads `WM_AIMP_NOTIFY` / `WM_COPYDATA` art decoding to a serialized background worker, verifies the active track key in shared memory on every poll/drift, and prevents track-change stalls.
- **Yandex Music "My Wave" seek slider:** added DOM & `<audio>` timeline/seek bridge in `controls.js` plus a live seek bar directly inside the mini player bar above the embedded site.
- **Mini-cover track progress outline (including coverless tracks):** compact island mini-cover now renders a matching rounded-perimeter/circular duration progress ring colored by the album cover, with a music-note fallback icon when a track has no cover art.
- **Karaoke priority & sticky audio focus:** `KaraokePriority` keeps karaoke lines above other compact live activities and locks `MediaService` audio focus onto the active playing music/karaoke player across transient sounds; clicking the source label in the Music tab cycles players cleanly.
- **Fn+F5 / external mute notifications:** changing microphone or output mute externally (e.g., via laptop `Fn+F5` hardware key) pops up the island's status pill.
- **1-click Configuration profiles & Explorer dialog handling:** save, apply, and delete named configuration presets or export/import full portable `.json` setups (including widgets, themes, glass, outfits, hotkeys, and toggles), temporarily collapsing and un-topmosting the island during Windows Explorer save/open dialogs.
- **Optional "Time" tab merge & Close mode choice:** merge **Timer** and **Calendar** into a single **Time** tab, and choose in Settings → Behavior whether the expanded island closes on mouse leave or only on a click outside.
- **VPN app picker:** choose an installed VPN client or custom `.exe`/shortcut in Settings → General or by right-clicking the VPN tile in Control Centre.
- **T9 autocorrect & long-Backspace undo:** optional system-wide typo correction powered by Windows' spellchecker dictionaries alongside `LayoutFixer`, plus an option to hold `Backspace` to restore the original word like `Pause`.
- **WPF CPU & RAM optimizations + configurable toggles:** throttled `KaraokeView` redraw cadence (30/60 fps), optional `60 FPS` morph cap (`Cap60Fps`), `EvenOdd` shadow clip geometry, suspended `ShadowHost` `BitmapCache` while morphing, freed expanded `FrostHost` buffers, `AudioService` COM cleanup, `LyricsService` cache cap, tab-switch debounce, live RAM readout + 1-click memory trim button, and dedicated optimization toggles (clipboard history/images, Downloads watcher, PDH hardware monitor, aggressive collapse trim).

### По-русски

- **Крупные диалоги вне неуязвимости:** окна «Что нового», приветствие и переводчик остаются кликабельными в режиме неуязвимости, а мини-остров Discord, боковые уведомления и подсказки клавиш снова уходят под неуязвимость.
- **Исправлена нативная поддержка AIMP:** `AimpRemote` переносит обработку `WM_AIMP_NOTIFY` и декодирование обложек `WM_COPYDATA` в фоновую очередь и сверяет ключ трека в общей памяти без зависаний на смене треков.
- **Слайдер трека под «Мою волну» Яндекс Музыки:** чтение длительности и перемотка через DOM/медиа-элемент в `controls.js` плюс живой слайдер в мини-баре над встроенным сайтом.
- **Обводка длительности трека (включая треки без обложки):** вокруг мини-обложки (или иконки-ноты, если обложки нет) рисуется кольцо/контур прогресса воспроизведения в цвет обложки.
- **Приоритет караоке и удержание аудио-фокуса:** удерживает активное караоке поверх других активностей и фиксирует аудио-фокус `MediaService` на играющем плеере/сайте даже при появлении других звуков; клик по названию плеера во вкладке «Музыка» переключает источник.
- **Уведомление отключения от `Fn+F5`:** внешнее переключение микрофона или звука (включая аппаратную клавишу `Fn+F5`) показывает статус-пилюлю у острова.
- **Конфигурации в 1 клик и удобные окна Проводника:** сохранение/применение профилей и экспорт/импорт `.json` со всеми настройками, причём при открытии Проводника остров временно сворачивается и снимает `Topmost`, чтобы не перекрывать окно выбора файла.
- **Объединение «Таймер + Календарь» в «Время» и закрытие кликом:** выбор режима закрытия острова (при отведении мыши или только по клику вне острова) и опциональное объединение вкладок в «Время».
- **Выбор VPN-приложения:** выбор среди установленных VPN или свой `.exe`/ярлык в настройках и по ПКМ на плитке VPN.
- **Т9 и откат слова долгим `Backspace`:** системное автоисправление опечаток по словарям Windows рядом с исправлением раскладки и опция возврата исходного слова при удержании `Backspace` (как `Pause`).
- **Оптимизация ОЗУ и ЦП + тумблеры настроек:** ограничение перерисовки караоке (`30/60 fps`) и опция `60 FPS` для морфинга (`Cap60Fps`), отказ от CSG `CombinedGeometry` в пользу `EvenOdd`, отключение `BitmapCache` тени на время анимации, очистка буферов `FrostHost`, фикс COM-утечек `AudioService`, лимит кэша текстов, debounce вкладок, кнопка «Очистить кэш ОЗУ», живой индикатор памяти и тумблеры (история/картинки буфера, загрузки, PDH-датчики, агрессивная очистка при сворачивании).

## 2.4.0 — 2026-12-08

- **Sync Fork with Atoll v2.4.0 (fork-priority merge):** integrated upstream v2.4.0 features — **Atelier** (Alt+click live customization of clock, cover, pill, character, right side, tabs, and tiles with Undo/Reset), **Outfits** (named island presets with export/import & automatic app/schedule rules), custom pill live tokens (`{weather}`, `{cpu}`, `{gpu}`, `{ram}`, `{cputemp}`, `{gputemp}`, `{meeting}`, `{net}`, `{song}`, `{unread}`), automatic **Keyboard layout fixer** (`LayoutFixer` + `Spelling`), **Morning & evening cards**, 1-click **Sound output switcher**, **Sleep timer**, **Notification rules & edge flash**, **Settings search**, **Gestures**, **Pin open**, **Quieter nights**, **Track title marquee**, **Ctrl+drag tile reordering**, short GPU name + CPU/GPU temperatures/fan speeds, beat-synced visualizer bars, direct track links, **Antigravity hooks**, and Windows Composition snowfall/garland glows — while keeping all **LeFleur Island** features and UI priority intact (`WebViewHelper`, `LocalLikeButton`, `LikedPaths` + internal browser/AIMP playback, `VolumeSliderMode`, `InvulnerableOpacity`, `ExpandOnHover`, `WheelSwitchesTabs`, `WidgetsEnabled`, global sound/mic mute controls, `TabVoice`, `MainWindow.Translate`, `TrackLyrics`).
- **RAM & CPU optimizations for v2.4.0 modules:**
  - `Spelling` (`ISpellCheckerFactory` / `ISpellChecker` / `IEnumString`) now implements `IDisposable` and deterministically releases COM servers on `Stop()` / `Exit` / `Languages()`; `LayoutFixer` skips dictionary instantiation when fewer than 2 keyboard scripts exist and loads dictionaries lazily on first cross-layout check instead of pre-loading ~15–40 MB per language at startup.
  - `HardwareSensors.Query` caches `SWbemLocator` type lookup and explicitly releases all `SWbemObject` / `SWbemServices` / `SWbemLocator` COM RCWs in `finally` blocks on every poll.
  - `MainWindow.WidgetViz.VizControl` disables 30 fps WASAPI loopback capture and `BeatBars` FFT when `_hidden`, `_gameFront`, `Lite` graphics, or `Motion.Reduced` is active.
  - `MainWindow.Atelier.PaintClock` caches clock color state to eliminate 4–8 Hz dynamic resource re-bindings; `SetPillClock` skips `List<TextEffect>` / `TextEffectCollection` allocations when rolling/blinking effects are inactive; `AtelierPanel.ReleaseContent()` + `TrimWorkingSet(collectGc: true)` releases font-picker visual trees on Atelier close.
  - `ComposedSnowfall.Close()` and `ShutdownGarlandComposition()` explicitly dispose all Composition brushes, line geometries, crystal container shapes, and `DesktopWindowTarget` objects; `Day` and `Rules` brushes are frozen.
- **UI & Control Center polish:** `ControlTiles` expanded to `Columns="7"` so LeFleur Island's global sound mute toggle (`sound`) and v2.4.0's sound output switcher (`out`) sit cleanly on a single row; `UpdateIdleDim` combines `QuietNight` dimming with `_voiceRec.IsRecording` and `_invulnerable` opacity rules; `OpenFavoriteInInternalPlayer` routes saved `LikedLinks` directly inside the built-in WebView2 player.

- **Синхронизация форка с Atoll v2.4.0 (с приоритетом кода LeFleur Island):** перенесены все нововведения оригинала v2.4.0 — **Ателье** (Alt+клик с живой настройкой часов, обложки, пилюли, персонажа, правой стороны, вкладок и плиток с отменой и сбросом), **Образы** (сохранение, экспорт/импорт и автопереключение по программе или времени), живые значения в пилюле (`{weather}`, `{cpu}`, `{meeting}`, `{song}` и др.), автоисправление раскладки на лету (`LayoutFixer`), **Утренняя и вечерняя карточки**, переключение вывода звука в 1 клик, **Таймер сна**, **Правила уведомлений и вспышка края**, **Поиск по настройкам**, **Жесты**, **Закрепление острова открытым**, **Ночной тихий режим**, бегущая строка длинных треков, перестановка плиток через Ctrl+перетаскивание, короткое имя GPU и температуры/вентиляторы, полоски визуализатора в такт басу, прямые ссылки на треки, **хуки Antigravity** и Windows Composition для снега и гирлянды — при полном сохранении приоритета кода и всех функций **LeFleur Island** (`WebViewHelper`, бирюзовое избранное `LocalLikeButton`, локальный запуск AIMP/`AtollPlayer`, `VolumeSliderMode`, `InvulnerableOpacity`, режим открытия по клику, `WheelSwitchesTabs`, `WidgetsEnabled`, глобальный мут звука и микрофона, Диктофон, Перевод выделенного текста, `TrackLyrics`).
- **Оптимизация ОЗУ и CPU в новых модулях v2.4.0:**
  - `Spelling` (`ISpellCheckerFactory` / `ISpellChecker` / `IEnumString`) теперь реализует `IDisposable` и освобождает COM-объекты при остановке и выходе; `LayoutFixer` не создаёт словари при одной раскладке/скрипте и загружает их лениво только при первой проверке слова вместо предзагрузки десятков мегабайт при старте.
  - `HardwareSensors.Query` кэширует тип `SWbemLocator` и гарантированно освобождает все COM-объекты WMI через `Marshal.FinalReleaseComObject` после каждого опроса.
  - `MainWindow.WidgetViz.VizControl` отключает 30-fps WASAPI loopback-захват и расчёт `BeatBars` при скрытом острове, активной игре (`_gameFront`), в облегчённой графике (`Lite`) и при уменьшении движения.
  - `PaintClock` кэширует состояние кисти часов, устраняя повторные привязки ресурсов каждые 250 мс; `SetPillClock` не создаёт `List<TextEffect>` / `TextEffectCollection` при выключенном мигании и перелистывании; при закрытии Ателье очищается визуальное дерево панели (`ReleaseContent`) и при использовании списка шрифтов вызывается `TrimWorkingSet(collectGc: true)`.
  - `ComposedSnowfall.Close()` и `ShutdownGarlandComposition()` освобождают все Composition-кисти, геометрии и `DesktopWindowTarget`, а кисти карточек дня и правил уведомлений замораживаются (`Freeze`).
- **Доработка интерфейса и избранного:** сетка `ControlTiles` расширена до 7 колонок, чтобы переключатели глобального мута звука и выбора вывода звука размещались ровно в один ряд; `UpdateIdleDim` объединяет `QuietNight` с записью диктофона и непрозрачностью неуязвимости; встроенное избранное LFI использует прямую ссылку на трек (`LikedLinks`), открывая её прямо во внутреннем плеере WebView2.

## 2.3.4 — 2026-12-05

- **LFI favorites, AIMP playback & internal browser routing:** added a second turquoise favorites heart (`LocalLikeButton`) for embedded music websites alongside the site's own red like button (`LikeButton`); clicking a saved favorite opens web-service tracks (Yandex Music, VK Music, YouTube Music, Spotify, etc.) directly inside LeFleur Island's built-in WebView2 player, launches AIMP/local audio favorites directly in AIMP (or built-in `AtollPlayer`, resolving even previously saved AIMP favorites via playlists & music folders), and adds a sleek custom vertical scrollbar (`ThinScrollViewer`) to the Favorites list.
- **Volume slider role mode (`VolumeSliderMode`):** added a selector in Settings → Behavior and a clickable mode toggle on the Music tab's volume label (`Player / site`, `App mixer`, `PC volume`), with native internal volume control for all 8 embedded web players (`controls.js` / `vk.js`), AIMP (`AIMP_RA_PROPERTY_VOLUME = 0x50`), and the built-in `AtollPlayer`.
- **Configurable invulnerability opacity & translation card lifecycle:** added an **Invulnerability opacity** slider (`InvulnerableOpacity`, 20–100%) in Settings → Behavior applied consistently across the island, key pills, side toasts, Discord call pills, and cards; excluded the selected-text translation card from invulnerability so it remains interactive and closeable, and added 10-second pointer-away auto-close plus double-click anywhere outside to dismiss.
- **Track-change stall fix & native absolute player paths:** fixed SMTC track-change stalls caused by recreated same-app sessions, missing timeline refreshes, and async thumbnail-decode races in `MediaService`, and added native absolute `.exe` path resolution across `MediaService.PrettyAppName`, `AudioMatch`, `AudioService`, `PlaybackClock.SourceLeadMs`, and `MusicSources`.
- **Stable karaoke under heavy game load (CS2):** eliminated per-frame brush/gradient/transform allocations in `KaraokeView`, stopped `TrimWorkingSet` memory evictions on compact lyric-width morphs, skipped liquid-wave kicks and aura/reach redraws in `_gameFront`, cached `IsAbove` z-order checks, and auto-paused desktop widgets when a fullscreen game is active.

- **Избранное во встроенном браузере LFI, запуск треков AIMP и свой скроллбар:** для встроенных сайтов добавлено второе бирюзовое сердечко («Избранное LFI») рядом с красным лайком самого сайта; клик по сохранённому треку открывает веб-треки (Яндекс Музыка, VK Музыка, YouTube Music, Spotify и др.) прямо во внутреннем браузере LeFleur Island, запускает сохранённые треки AIMP/локальных файлов прямо в AIMP (или во встроенном плеере, включая поиск уже сохранённых ранее треков по плейлистам AIMP и музыкальным папкам), а в списке избранного появился тонкий кастомный вертикальный скроллбар.
- **Режим роли слайдера громкости (`VolumeSliderMode`):** в *Настройки → Поведение* и по клику на подпись громкости в проигрывателе добавлено переключение режима слайдера (**Плеер / сайт**, **Микшер**, **Громкость ПК**) с управлением внутренним слайдером сайтов (`controls.js` / `vk.js`), нативной громкостью AIMP (`0x50`) и встроенного `AtollPlayer`.
- **Настраиваемая прозрачность неуязвимости и окно перевода:** добавлен слайдер непрозрачности режима неуязвимости (`20–100%`) для острова и всплывающих окон; неуязвимость больше не распространяется на окно перевода (оно остаётся кликабельным), а также добавлены автозакрытие через 10 секунд простоя без курсора на окне и закрытие по двойному клику в любом месте экрана вне окна перевода.
- **Исправление смены трека и поддержка абсолютных путей плееров:** устранено застревание названия трека при пересоздании SMTC-сессии, пропущенном таймлайне или гонке декодирования обложки в `MediaService`, а также добавлена автоматическая поддержка абсолютных путей к `.exe` в `PrettyAppName`, `AudioMatch`, `AudioService`, `PlaybackClock` и `MusicSources`.
- **Стабильное караоке под высокой нагрузкой (CS2):** в `KaraokeView` убраны ежекадровые аллокации кистей/градиента/трансформаций, отключён сброс рабочей памяти `TrimWorkingSet` при изменении ширины компактной пилюли, убраны лишние всплески волны и перерисовки ауры/подсветок в `_gameFront`, кэширована проверка Z-order `IsAbove`, а виджеты автоматически ставятся на паузу при полноэкранной игре.

## 2.3.3 — 2026-12-02

- **Sync Fork with Atoll v2.3.0:** integrated upstream Atoll 2.3.0 features (New Year mood, garland, desktop snowfall & island drift, Santa hats & 3 new pets, seasonal scenes, 6 widget sizes, Folder widget, per-widget appearance, live wallpaper frame glass, smoother tab transitions & cover-colored island shadow, reliable alarms & missed reminders, PNG clipboard compression, prerelease updater, 9-tab Settings layout) while keeping all **LeFleur Island** features, themes, hotkeys, and UI priority intact.
- **Mouse wheel tab switching toggle (`WheelSwitchesTabs`):** added an explicit **Switch tabs with mouse wheel** switch in Settings → Behavior (respecting scrollable lists, sliders, WebView2, and equaliser controls).
- **Local track lyrics (`TrackLyrics`):** reads time-synced lyrics from sidecar `.lrc` files and embedded MP3/ID3v2 (`USLT`, `TXXX`, `SYLT`), FLAC, OGG/Opus, and M4A/MP4 tags for AIMP and built-in local playback before falling back to online search.
- **Tick & rendering optimizations:** cached live activity dots, ring progress geometry, and unread counter updates in `UpdateLive()`; skipped redundant cover brush reallocations and off-screen progress bar formatting when Music tab is folded or a website is shown; skipped idle audio peak polling when character & reactive mode are off; extended `HasNativeWindow` to `WebView2CompositionControl` and fixed `WallpaperService.Clear()` live-frame timer cleanup.
- **WebView2, VK Music & repo slug:** per-WebView script/ad-block attachment tracking (`MusicWebExtras`), enhanced diagnostics for embedded web music actions, updated updater/installer/user-agent slug to `LaRevole/LeFleur-Island`, and comprehensive `V233SyncTests` + `TrackLyricsTests` coverage.

- **Синхронизация форка с Atoll v2.3.0:** перенесены нововведения оригинала Atoll 2.3.0 (новогоднее настроение, гирлянда, снегопад на рабочем столе и сугроб на острове, шапочки и 3 новых питомца, сезонные сцены, 6 размеров виджетов, виджет «Папка», настройка внешнего вида каждого виджета, стекло на живых обоях, плавная смена вкладок и тень в цвет обложки, надёжные будильники и пропущенные напоминания, сжатие картинок в буфере, поддержка beta-версий в обновлениях, 9 вкладок настроек) с сохранением приоритета кода, тем, горячих клавиш и всех функций **LeFleur Island**.
- **Переключатель скролла вкладок колесом мыши (`WheelSwitchesTabs`):** в *Настройки → Поведение → Раскрытие* добавлена опция **«Переключать вкладки колесом мыши»** (с сохранением приоритета прокрутки списков, слайдеров, WebView2 и эквалайзера).
- **Локальные тексты песен (`TrackLyrics`):** чтение синхронизированных слов из `.lrc` рядом с треком и встроенных тегов MP3/ID3v2 (`USLT`, `TXXX`, `SYLT`), FLAC, OGG/Opus и M4A/MP4 для AIMP и локального проигрывателя до обращения к онлайн-поиску.
- **Оптимизации плавности и памяти:** кэширование точек активностей, геометрии кольца прогресса и счётчика непрочитанного в 250-мс тике `UpdateLive()`; пропуск повторных пересозданий кисти обложки и расчёта прогресса трека вне открытого проигрывателя; отключение лишнего опроса пика звука при выключенном персонаже и отклике; поддержка `WebView2CompositionControl` при плавной смене вкладок и остановка таймера живых обоев в `WallpaperService.Clear()`.
- **WebView2, VK Музыка, новый репозиторий и тесты:** учёт уже прикреплённых скриптов на экземпляр `CoreWebView2` (`MusicWebExtras`), расширенная диагностика веб-действий плеера, перевод автообновлений и установщика на `LaRevole/LeFleur-Island`, а также покрытие интеграционными тестами `V233SyncTests` и `TrackLyricsTests`.

## 2.3.2 — 2026-11-30

- **Event-driven mic & sound mute monitoring:** replaced 250 ms COM polling in `AudioService` with Windows WASAPI `OnVolumeNotification` + `IMMNotificationClient` device notifications, and updated pill mute badge tooltips dynamically with the active shortcut.
- **WebView2 crash recovery & background playback stability:** added rate-limited `ProcessFailed` auto-recovery for embedded Music and Chat tabs preserving the last URL; added background working-set trimming (`TrimProcesses`) when idle/silent, disabled Chromium `BackForwardCache` / `Prerender2` / `IntensiveWakeUpThrottling` / `CalculateNativeWinOcclusion` with `--autoplay-policy=no-user-gesture-required` and `--disable-backgrounding-occluded-windows` so playlists never pause or unload mid-track, extended ad/telemetry filtering to Yandex Music, and set comfortable pause cooldowns (`5 min` suspend / `15 min` unload for Music; `90 s` / `5 min` for Chat).
- **Hotkey diagnostics & WebView2 status in Self-Check:** added full shortcut registration tracking (`Ok` / `Backup` / `Conflict` / `Off`) and WebView2 Runtime version + live memory usage to Settings → Check.
- **UIPI protection for selected-text translation:** detects elevated/administrator foreground windows via `OpenProcessToken` / `TokenElevation` and warns cleanly instead of failing silently when Windows blocks UIA/`SendInput`.
- **Full player controls compatibility (Favorite, Repeat, Shuffle):** added Shuffle toggle (`ShuffleButton`) and 2-way **Favorite / Repeat / Shuffle** sync across AIMP (`AIMP_RA_PROPERTY_TRACK_SHUFFLE = 0x80`), local file playlists (`AtollPlayer`), SMTC players, Yandex Browser identification (`PrettyAppName` + `MusicSources`), and all 8 built-in web players via `Assets/music-extras/controls.js` (keeping built-in website likes independent from local favorites).

- **Событийный мониторинг мута микрофона и звука:** опрос COM каждые 250 мс в `AudioService` заменён на подписки WASAPI (`OnVolumeNotification` и `IMMNotificationClient`), а подсказки значков в острове динамически показывают реально активную клавишу.
- **Автовосстановление, стабильное фоновое воспроизведение и cooldown WebView2:** добавлено мягкое автовосстановление вкладок Музыки и Чата после сбоя процессов `msedgewebview2.exe` с сохранением последнего URL и защитой от цикла перезапусков; отключены `BackForwardCache`/`Prerender2`/`IntensiveWakeUpThrottling`/`CalculateNativeWinOcclusion` и включён `--autoplay-policy=no-user-gesture-required`, чтобы треки не ставились на паузу и не выгружались во время воспроизведения; добавлена фильтрация рекламы/трекеров в Яндекс Музыке и комфортный cooldown выгрузки на паузе (`5 мин` усыпление / `15 мин` выгрузка для Музыки, `90 с` / `5 мин` для Чата) с триммингом ОЗУ в простое.
- **Диагностика горячих клавиш и WebView2 в самопроверке:** страница *Настройки → Проверка* теперь показывает статус всех горячих клавиш (свободные, резервные и занятые) и текущее потребление ОЗУ WebView2.
- **Защита перевода от UIPI (окон администратора):** если активное окно запущено от администратора и Windows блокирует UIA/`Ctrl+C`, остров показывает понятную подсказку вместо ложного сообщения об отсутствии выделения.
- **Совместимость кнопок «Избранное», «Повтор» и «Случайный порядок»:** добавлена кнопка случайного порядка (`ShuffleButton`) и двусторонняя синхронизация для AIMP (`0x80`), локальных файлов (`AtollPlayer`), SMTC-плееров, Яндекс Браузера (`PrettyAppName` + `MusicSources`) и всех 8 встроенных веб-сервисов через `Assets/music-extras/controls.js` (при этом «Избранное» проигрывателя остаётся только для локальных/внешних треков, а встроенные сайты управляют своими лайками напрямую).

## 2.3.1 — 2026-11-29

- **LeFleur Island branding:** renamed product display, installer (`LeFleur-Island-2.3.1-setup.exe`), updater user-agent, voice recordings folder (`Documents\LeFleur Island\Voice`, while continuing to list clips from `Documents\LeFleur Atoll\Voice`), and documentation to **LeFleur Island**.
- **VK Music built-in source (from PR #22):** added `VK Музыка` (`https://vk.com/audio`) to the Music tab with a MediaSession shim (`Assets/music-extras/vk.js`), ad blocking (`WebResourceRequested` -> 403 + `vk.css`), NetEase synced lyrics fallback for Russian tracks, and plain-text karaoke pacing in the folded pill.
- **Click-only island opening mode:** added an explicit **Open island: On hover / Click only** selector in Settings → Behavior and skipped unnecessary hover glass pre-captures when click-only mode is active.
- **Open full player from music tiles:** clicking the Music tile on Home (`HomeMusic`) or the mini-player bar above an open site (`MusicBar`) hides the embedded site and opens the full player view (`MusicFull`) while keeping playback active.
- **Invulnerability mode hotkey (default `Ctrl+Alt+G`):** configurable shortcut in Settings → Behavior (and tray menu toggle) that folds the island, lowers opacity to 80%, and makes it pass mouse hovers and clicks through (`WS_EX_TRANSPARENT`) so it stays visible without interfering.
- **Performance & allocation optimizations:** cached frozen brushes in 250 ms/media loops, reused live-activity collections, moved `PrivacyMonitor.Read()` off the UI thread, and reduced idle 30 Hz gaze work in minimalist modes.
- **Desktop widgets master toggle:** added **Desktop widgets system** in Settings → Behavior to enable or completely disable the widgets UI and runtime without losing saved layouts or breaking upstream sync.
- **Music sources customization:** added drag-to-reorder and click-to-hide/restore support for Music tab sources in Settings → Interface (`MusicOrder`, `HiddenMusicSources`).
- **Reliable mic & global sound mute hotkeys:** made the mic-mute shortcut configurable with automatic `Ctrl+Shift+M` fallback when `Ctrl+Alt+M` is taken; added global output audio mute across all speakers/headphones (`SoundMuteHotkey`, default `Ctrl+Alt+U` with `Ctrl+Shift+U` fallback, Control Center tile, clickable pill badge, tray & command bar); fixed Win32 `INPUT` union size (`40` bytes on x64) and held-modifier detection (`Ctrl+Alt+Y` / `VK_CONTROL` / `VK_MENU` extended flags) for selected-text translation.
- **Popups invulnerability, swipe reliability & WebView2 safety:** extended 80% opacity and click-through to floating cards, key pills, side toasts, and Discord call pills; prevented stuck mouse capture and skipped `BlurEffect` reveal animations in Lite mode so buttons stay responsive after tab swipes; guarded WebView2 lifecycle calls against crashed browser processes; removed the Telegram button from the release notification card.

- **Брендинг LeFleur Island:** название продукта, установщик (`LeFleur-Island-2.3.1-setup.exe`), папка диктофона (`Documents\LeFleur Island\Voice` с поддержкой старых записей из `Documents\LeFleur Atoll\Voice`) и документация обновлены на **LeFleur Island**.
- **Встроенный источник VK Музыка (PR #22):** добавлена `VK Музыка` (`https://vk.com/audio`) во вкладку «Музыка» с шимом `navigator.mediaSession` (`Assets/music-extras/vk.js`), блокировкой рекламы (`WebResourceRequested` -> 403 и `vk.css`), поиском синхронных текстов в NetEase и построчным показом несинхронных текстов в свёрнутом острове.
- **Режим открытия только по клику:** в Настройки → Поведение добавлен явный переключатель **«Открытие острова: При наведении / Только по клику»**, а в режиме клика отключён лишний прекапчур стекла при случайном наведении.
- **Открытие проигрывателя с тайла музыки:** нажатие на музыкальный тайл на Главной (`HomeMusic`) или на мини-панель над сайтом (`MusicBar`) скрывает встроенный сайт и открывает полный проигрыватель с обложкой и словами (`MusicFull`), не прерывая воспроизведение.
- **Режим «неуязвимости» по клавишам (`Ctrl+Alt+G` по умолчанию):** настраивается в Настройки → Поведение (и доступен из трея) — снижает непрозрачность острова и всех всплывающих окон до 80% и пропускает наведение и клики мыши сквозь них (`WS_EX_TRANSPARENT`).
- **Оптимизация производительности:** убраны повторяющиеся аллокации кистей и списков в тиках `OnTick`/`UpdateLive`/`UpdateMediaUi`, чтение `PrivacyMonitor` перенесено в фоновый поток, отключён лишний `BlurEffect` в облегчённой графике, а 30 Гц-цикл `UpdateGaze` снижен в минималистичном покое и режиме неуязвимости.
- **Переключатель системы виджетов и настройка источников музыки:** в Настройки → Поведение добавлена опция полного включения/выключения системы виджетов, а в Настройки → Интерфейс — перестановка порядка и скрытие/возврат источников музыки.
- **Исправления горячих клавиш, свайпов и глобальный мут звука:** добавлены выбор и резервная клавиша `Ctrl+Shift+M` для микрофона, а также глобальное выключение/включение звука по всем динамикам и наушникам (`Ctrl+Alt+U` с резервным `Ctrl+Shift+U`, плитка в Пункте управления, значок в острове, трей и панель команд); исправлен размер структуры `INPUT` (40 байт на x64) и ожидание клавиш для `Ctrl+Alt+Y`, устранено залипание захвата мыши при переключении/свайпе вкладок (при сохранении клика по мини-бару `MusicBar`), защищён доступ к упавшему процессу WebView2 и убрана кнопка Telegram из уведомления о новой версии.

## 2.3.0 — 2026-11-27

- **Permanent mic-muted badge inside the pill:** when the system microphone is muted (`Ctrl+Alt+M` or via Windows/Discord), a compact circular badge stays visible inside `CompactView` so it moves seamlessly with karaoke and animations; clicking it unmutes immediately.
- **Selected-text translation hotkey (`Ctrl+Shift+T` / `Ctrl+Alt+Y`):** reads the focused UI Automation selection directly where supported, falls back to waiting for held modifiers and sending `Ctrl+C` with scan codes (without polluting Clipboard History, restoring the previous text clipboard), translates via `CaptureService.TranslateDetailedAsync`, and shows a scrollable card with **Save to Notes** and **Copy**.
- **Built-in Voice Recorder tab (`TabVoice`, `Ctrl+Shift+R` & Home):** dedicated tab with Start/Pause/Stop controls, live timer and mic level meter, muted-mic warning, and a list of saved 48 kHz WAV recordings in `Documents\LeFleur Atoll\Voice` with instant playback inside Atoll, reveal, and delete.
- **Custom LeFleur Atoll icon:** updated vector `BrandArt` in obsidian-crimson LaRCorp palette with pearl ring, subtle floral star, and turquoise live dot (`Assets/icon.ico`, `docs/icon.png`).
- **Reliable all-mic mute & fork self-updates:** `AudioService` now mutes and tracks all active Windows capture endpoints (fixing cases where `Default Multimedia` and `Default Communications` point to different devices such as Discord), and `Updater` checks releases from `LaRevole/dynamic-island-windows`.

- **Постоянный значок выключенного микрофона внутри пилюли:** пока системный микрофон выключен, внутри острова отображается компактный круглый красный значок (плавно двигается вместе с караоке и шириной острова); нажатие сразу включает микрофон обратно.
- **Перевод выделенного текста по хоткею (`Ctrl+Shift+T` / `Ctrl+Alt+Y`):** читает выделение через UI Automation или через `Ctrl+C` со скан-кодами и ожиданием отпускания клавиш (без засорения истории буфера, с восстановлением прежнего текста), переводит и открывает карточку с кнопками «В заметку» и «Скопировать».
- **Вкладка «Диктофон» (`TabVoice`, `Ctrl+Shift+R`, Главная):** полноценная вкладка со стартом/паузой/стопом, таймером, живым уровнем микрофона, предупреждением о выключенном микрофоне и списком записей (`Documents\LeFleur Atoll\Voice`) с прослушиванием прямо в острове.
- **Своя иконка LeFleur Atoll:** обновлён векторный знак `BrandArt` в палитре LaRCorp/LeFleur (`Assets/icon.ico`, `docs/icon.png`).
- **Надёжный mute всех микрофонов и автообновления из форка:** `AudioService` теперь отключает все активные устройства захвата Windows (исправлен случай, когда `Default Multimedia` и `Default Communications` разные и Discord продолжал слышать микрофон), а встроенное обновление (`Updater`) теперь проверяет релизы в `LaRevole/dynamic-island-windows`.

## 2.2.1 — 2026-11-27

- **LeFleur Atoll branding, presets & global mic mute:** renamed product display to **LeFleur Atoll**, added two minimalist presets (`LeFleur · Светлая` floral pink with iridescent shimmer and `LeFleur · LaRCorp` dark crimson + turquoise, `Ctrl+Alt+T` switches between them), and added global microphone mute toggle on `Ctrl+Alt+M`.
- **Fork sync & native AIMP support:** synced with upstream Atoll 2.2.0 and merged native AIMP Remote API (`AIMP2_RemoteInfo`) integration (`feat/aimp-remote-support`) for real-time track metadata, playback state, and controls without external AIMP plugins.
- **Yandex Music, WebView2 & memory optimization:** added `Яндекс Музыка` (`https://music.yandex.ru/`) as a Music tab source with Yandex ID sign-in pop-up allowlist (`yandex.ru`, `yandex.com`, `ya.ru`), localized source attribution, stale SMTC session recovery, mouse-wheel scrolling + visible vertical scrollbars inside embedded websites, shared/low-memory/auto-suspend WebView2 lifecycle (with paused CSS animations while folded), lazy `AppIndex`/`WallpaperService` loading, compact frost glass buffers, and Workstation GC memory conservation.

- **Брендинг LeFleur Atoll, пресеты и глобальный mute микрофона:** продукт переименован в **LeFleur Atoll**, добавлены два минималистичных пресета (`LeFleur · Светлая` — цветочная розовая гамма с переливом, и `LeFleur · LaRCorp` — тёмно-красный + бирюзовый, переключаются по `Ctrl+Alt+T`), а также глобальное выключение/включение микрофона по `Ctrl+Alt+M`.
- **Синхронизация форка и нативная поддержка AIMP:** база обновлена до Atoll 2.2.0, вмержена нативная интеграция с AIMP Remote API (`AIMP2_RemoteInfo`) из ветки `feat/aimp-remote-support` — отображение трека, состояния воспроизведения и управление без сторонних плагинов AIMP.
- **Яндекс Музыка, WebView2 и оптимизация памяти:** добавлен источник `Яндекс Музыка` (`https://music.yandex.ru/`) во вкладку «Музыка» с поиском и разделом «Коллекция», поддержкой окон входа Яндекс ID (`yandex.ru`, `yandex.com`, `ya.ru`), локализованным именем плеера, восстановлением зависших WebView2-сессий, прокруткой колёсиком мыши и боковым вертикальным скроллбаром на сайтах, а также комплексной оптимизацией ОЗУ (единый профиль WebView2, `Low` memory target, пауза CSS-анимаций в свёрнутом состоянии, авто-приостановка/выгрузка при простое, ленивый `AppIndex` и `WallpaperService`, очистка крупных буферов стекла и консервативный режим GC).

### Upstream base: Atoll 2.4.0 — 2026-12-08

The Atelier — change any part of the island right on it — and everyday helpers: the layout fixed as you type, morning and evening cards, speakers or headphones in one click, a sleep timer.

### New
- **The Atelier**: Alt+click any part of the island (or the island's menu → Atelier…, or Settings → Appearance), and a panel beside it changes that part as you watch:
  - **clock**: any installed font (with search), size, weight, colour, what it shows, 12-hour, seconds, a pattern of your own, a blinking colon, digits that roll in;
  - **cover**: square, rounded, circle or a record that spins while music plays; its size; the accent can take the cover's colour;
  - **pill**: roundness, size, width, outline thickness and colour;
  - **character** (its size and which one) and **the right side** (weather, battery or nothing);
  - **tabs**: each tab's icon, colour and name; icons always or on hover;
  - **tiles**: corner radius and border.

  Ctrl+Z undoes, Reset restores the chosen part, Esc or Done closes. Hold Alt over the island and the part under the cursor is outlined.
- **Outfits**: the island's whole look saved under a name in the Atelier, put on from the island's menu → Outfit, or by itself while a chosen program is in front or at chosen hours.
- **Live values in the pill**: a line of your own with {weather}, {cpu}, {meeting}, {song} and more; an empty value takes its separator with it.
- **The layout fixed as you type**: a word typed in the wrong layout ("ghbdtn", "руддщ") is retyped after the space and the layout switches, by Windows' own dictionaries. A click on the note or Pause puts it back, and that word is never fixed again. Programs and words to leave alone: Settings → Actions → Keyboard layout.
- **Morning and evening cards** (Settings → Notifications): when you first sit down in the morning, the weather, what to take along and the day's first meeting; the evening before an early meeting with no alarm, an offer to set one an hour before it.
- **Speakers or headphones in one click**: the Sound output button in the Control center (or a gesture) switches to the next output; the island's menu lists them all.
- **Sleep timer** (the island's menu → Sleep timer): 15–90 minutes or till the end of the track, then pause, sleep or shut down. It counts down in the pill and a minute before asks whether to give ten more; if the PC slept past it, nothing is done on waking.
- **Notice rules** (Settings → Notifications): for a program or a sender — its own flash colour, no text, longer on the screen, or not shown at all. Important words keep a notice longer, with a sound, even in Do Not Disturb.
- **A message lights the island's edge** in its app's colour: Telegram blue, Discord purple.
- **Settings search** across every tab; the tile found lights up at the top.
- **Gestures** (Settings → Behavior → Gestures): what the wheel, a double click and the middle button do on the island.
- **Pin open**: a pin in the open island's header and menu keeps it open.
- **Quieter nights** (Settings → Appearance): from 23:00 to 7:00 the folded island dims and its chimes are softer.
- **Long song names drift** instead of ending in "…".
- **Tiles reorder** by Ctrl+drag right on the island.
- **System**: a short GPU name, CPU and GPU temperatures and fan speeds.
- **Music**: the visualiser bars follow the beat, the lyrics line keeps up with the singing, a liked track keeps its link and plays on a click.
- **Antigravity**: its hooks reach the island like Claude's and Codex's.

### Fixed
- On narrow pages the tab icons in the open island's header ran under the character and the menu button, and the last tab could not be reached.
- Snowfall, the garland's glow and the flakes on the island are drawn by Windows Composition and load the PC less.

### Good to know
- The layout fix is on from the start. It needs two layouts with different letters and their dictionaries (Windows Settings → Time & language → add the language), and doesn't work in terminals, remote desktops, password fields or windows run as administrator; while a game or another full-screen program is in front it rests.
- The programs are not signed yet, so Windows may ask before the first start.

### По-русски

**Новое**
- **Ателье**: Alt+клик по любой части острова (или меню острова → «Ателье…», или Настройки → Внешний вид) — рядом открывается панель, и часть меняется прямо на глазах:
  - **часы**: любой установленный шрифт (с поиском), размер, насыщенность, цвет, что показывать, 12-часовой формат, секунды, свой шаблон, мигающее двоеточие, цифры, которые прокручиваются при смене;
  - **обложка**: квадрат, скруглённая, круг или пластинка, которая крутится под музыку; размер; акцент может брать цвет обложки;
  - **пилюля**: скругление, размер, ширина, толщина и цвет обводки;
  - **персонаж** (размер и какой именно) и **правая сторона** (погода, батарея или ничего);
  - **вкладки**: иконка, цвет и название каждой; иконки всегда или при наведении;
  - **плитки**: скругление и рамка.

  Ctrl+Z отменяет, «Сбросить» возвращает выбранную часть, Esc или «Готово» закрывают. Держите Alt над островом — обведётся часть под курсором.
- **Образы**: весь вид острова под своим именем (сохраняется в Ателье); надевается из меню острова → «Образ» или сам — пока впереди выбранная программа или в выбранные часы.
- **Живые значения в пилюле**: своя строка с {weather}, {cpu}, {meeting}, {song} и другими; пустое значение убирает и свой разделитель.
- **Раскладка исправляется на ходу**: слово, набранное не в той раскладке («ghbdtn», «руддщ»), после пробела перепечатывается, и раскладка переключается — по словарям самой Windows. Клик по подсказке или Pause возвращает как было, и это слово больше не исправляется. Программы и слова-исключения — Настройки → Действия → Раскладка.
- **Утренняя и вечерняя карточки** (Настройки → Уведомления): утром, когда впервые садитесь за ПК, — погода, что взять с собой и первая встреча дня; вечером перед ранней встречей без будильника — предложение поставить его за час до неё.
- **Колонки или наушники в один клик**: кнопка «Вывод звука» в пункте управления (или жест) переключает на следующее устройство; в меню острова — все устройства списком.
- **Таймер сна** (меню острова → «Таймер сна»): 15–90 минут или до конца трека, потом пауза, сон или выключение. Отсчёт идёт в пилюле, за минуту остров спросит, не добавить ли десять минут; если ПК проспал этот момент, после пробуждения ничего не произойдёт.
- **Правила уведомлений** (Настройки → Уведомления): для программы или отправителя — свой цвет вспышки, без текста, дольше на экране или не показывать вовсе. Сообщение с важными словами видно дольше, звучит и приходит даже в режиме «Не беспокоить».
- **Сообщение подсвечивает край острова** цветом приложения: Telegram — голубым, Discord — фиолетовым.
- **Поиск по настройкам** на всех вкладках; найденная плитка подсвечивается наверху.
- **Жесты** (Настройки → Поведение → Жесты): что делают колёсико, двойной клик и средняя кнопка мыши.
- **Закрепить открытым**: булавка в заголовке и меню открытого острова не даёт ему свернуться.
- **Ночью тише** (Настройки → Внешний вид): с 23:00 до 7:00 свёрнутый остров приглушён, звуки негромкие.
- **Длинные названия песен** плывут бегущей строкой, а не обрываются на «…».
- **Плитки** переставляются Ctrl+перетаскиванием прямо на острове.
- **Система**: короткое название видеокарты, температуры и вентиляторы процессора и видеокарты.
- **Музыка**: полоски визуализатора идут в такт, строка текста успевает за пением, понравившийся трек хранит ссылку и включается по клику.
- **Antigravity**: его хуки приходят в остров, как у Claude и Codex.

**Исправлено**
- На узких страницах иконки вкладок в заголовке открытого острова уезжали под персонажа и кнопку меню, и до последней вкладки было не дотянуться.
- Снегопад, свечение гирлянды и снежинки на острове рисует Windows Composition — компьютер нагружается меньше.

**Полезно знать**
- Исправление раскладки включено сразу. Нужны две раскладки с разными буквами и словари к ним (Параметры Windows → Время и язык → добавить язык); не работает в терминалах, удалённом рабочем столе, полях пароля и окнах администратора, а пока впереди игра или другая полноэкранная программа — отдыхает.
- Программа пока без цифровой подписи, поэтому Windows может спросить при первом запуске.

### Upstream base: Atoll 2.3.0 — 2026-12-01

The New Year update and widgets of every size, with everything the beta testers found in three betas.

### New
- **The New Year mood**, by itself from 1 December to 14 January (or always, or never — Settings → Appearance → New Year):
  - **a garland** around the folded island: fairy lights, tinsel, coloured bulbs or stars, in the taskbar too;
  - **snow falling on the desktop** (behind your windows, clicks go through it), usual or light, and **snow settling on the island**: it spreads out as the island grows, falls off its edges as it shrinks, and slides off when you shake it;
  - **frost** on the folded island's ends while it is freezing outside (or always);
  - **Santa hats** on every pet, and three new pets: Ded Moroz, his reindeer and an elf;
  - fireworks at midnight on 1 January, sleigh bells when the island opens in December, a New Year theme and a Tree widget.
- **New season scenes**: sakura in spring, a sunset over the sea in summer, maple leaves in autumn, the northern lights in winter.
- **Every widget in six sizes**: 1×1, 2×1, 1×2, 2×2, 3×2 and 2×3. The card springs to its new size; dragged by its corner, it takes each size as you reach it.
- **Folder widget**: drop apps, shortcuts, files or folders on it.
- **Each widget's own look**: a picture behind it, corner roundness, text size and font, a glowing edge.
- **Widget glass over a live wallpaper** (Wallpaper Engine) shows the real wallpaper behind it.
- **A smoother island**: the old page slips away as the new one comes in, the shadow glows in the cover's colour while music plays, a press gives way right under the cursor.
- **Alarms you won't miss**: a ringing that repeats for a minute (even with the island's sounds off), on a card with "Snooze" and "Stop" — also when the island is hidden.
- **The calendar gets repeats right**: the 31st of each month, "the first Monday", 29 February, weekdays only, series begun years ago, meetings moved or cancelled on their own, time zones across a change of the clocks. A call keeps its "join" until it ends; 40 days ahead are read.
- **Reminders understand more**: "in 2 months", "in 3 days", "tomorrow 9.05", "14.30", "3pm". A time already past is said, and a reminder missed while the PC slept comes later as "Missed reminder".
- **Settings regrouped**: nine tabs with named groups — new General (language, updates, start with Windows, uninstall) and Notifications; Home and Layout became Island; everything New Year under Appearance.

### Fixed
- Widgets that stopped changing (and lag until light graphics were switched), the music widget keeping an old song or the previous track's cover, a widget vanishing after a move over a live wallpaper, a widget pushing its neighbour aside.
- Snow freezing in the air, the snowfall loading the PC, the garland stretching over the opening island, switches that only worked together.
- Text from a screenshot losing a line at the edge or with a long link.
- The timer's pause, the stopwatch past 24 hours, "0 min passed" for short timers, the clock widget ending a running pomodoro.
- An alarm just before midnight not ringing after the PC woke, an alarm set for a time already past ringing at once.
- Unreadable settings or notes are kept as a copy; ZIP keeps empty folders, two files of one name, old dates, and leaves nothing broken behind.
- Copied pictures take far less memory.

### Good to know
- The mouse wheel no longer switches the open island's tabs (it did in 2.2): lists and pages scroll.
- On a slower PC choose the "Light" snowfall; with light graphics there is no snowfall at all.
- The programs are not signed yet, so Windows may ask before the first start.

### По-русски

**Новое**
- **Новогоднее настроение** — само с 1 декабря по 14 января (или всегда, или никогда: Настройки → Внешний вид → Новый год):
  - **гирлянда** вокруг свёрнутого острова: огоньки, мишура, цветные лампы или звёзды, и на панели задач тоже;
  - **снег на рабочем столе** (за окнами, клики проходят сквозь него), обычный или лёгкий, и **снег, оседающий на острове**: остров стал шире — снег рассыпается, уже — падает с краёв, встряхните — всё осыплется;
  - **иней** на краях свёрнутого острова в мороз (или всегда);
  - **шапки Деда Мороза** у всех питомцев и три новых питомца: Дед Мороз, его олень и эльф;
  - салют в полночь 1 января, бубенцы при открытии острова в декабре, новогодняя тема и виджет «Ёлка».
- **Новые сцены времён года**: сакура весной, закат над морем летом, кленовые листья осенью, северное сияние зимой.
- **Любой виджет в шести размерах**: 1×1, 2×1, 1×2, 2×2, 3×2 и 2×3. Карточка на пружине перетекает в новый размер; если тянуть за уголок, принимает каждый размер, как только до него дотянулись.
- **Виджет «Папка»**: перетащите на него приложения, ярлыки, файлы или папки.
- **Свой вид у каждого виджета**: картинка фоном, скругление углов, размер и шрифт текста, светящийся край.
- **Стекло виджетов на живых обоях** (Wallpaper Engine) показывает настоящие обои за ними.
- **Остров плавнее**: старая страница уплывает, пока появляется новая; пока играет музыка, тень светится цветом обложки; нажатие проминает остров прямо под курсором.
- **Будильник не пропустишь**: звонок повторяется минуту (даже при выключенных звуках острова), на карточке «Отложить» и «Выключить» — и когда остров скрыт.
- **Календарь правильно считает повторы**: 31-е число, «первый понедельник», 29 февраля, «по будням», серии, начатые годы назад, отдельно перенесённые и отменённые встречи, часовые пояса после перевода часов. Кнопка «войти» держится до конца созвона; загружается 40 дней вперёд.
- **Напоминания понимают больше**: «через 2 месяца», «через 3 дня», «завтра 9.05», «14.30», «3pm». О прошедшем времени предупреждает, а пропущенное, пока ПК спал, приходит позже как «Пропущено напоминание».
- **Настройки разложены заново**: девять вкладок с подписанными группами — новые «Основные» (язык, обновления, автозапуск, удаление) и «Уведомления»; «Главная» и «Раскладка» стали вкладкой «Остров»; всё новогоднее — во «Внешнем виде».

**Исправлено**
- Виджеты переставали обновляться (и лаги до переключения облегчённой графики), виджет музыки держал старую песню или обложку прошлого трека, виджет пропадал после перемещения на живых обоях, виджет выталкивал соседа.
- Снег застывал в воздухе, снегопад нагружал компьютер, гирлянда растягивалась на раскрывающийся остров, переключатели снега работали только вместе.
- Текст со скриншота терял строку у края или с длинной ссылкой.
- Пауза таймера, секундомер после суток, «0 мин прошло» у коротких таймеров, виджет «Часы» сбрасывал идущий Помодоро.
- Будильник перед полуночью не звонил после пробуждения ПК, будильник на уже прошедшее время звонил сразу.
- Нечитаемые настройки и заметки сохраняются копией; ZIP сохраняет пустые папки, два одноимённых файла, старые даты и не оставляет недописанный архив.
- Скопированные картинки занимают гораздо меньше памяти.

**Полезно знать**
- Колесо мыши больше не переключает вкладки открытого острова (так было в 2.2): списки и страницы прокручиваются.
- На слабом ПК выберите «Лёгкий» снегопад; в облегчённой графике снегопада нет совсем.
- Программа пока без цифровой подписи, поэтому Windows может спросить при первом запуске.

### Upstream base: Atoll 2.3.0 beta 3 — 2026-12-01

The calendar, reminders, alarms and timers, from the beta testers' reports. Thank you!

- **Calendar repeats**: a monthly meeting on the 31st skips the short months (it moved to the 28th), "the first Monday" stays a Monday, the 29th of February comes back in leap years, a daily series begun years ago is still shown, "every weekday" skips the weekend. A meeting moved or cancelled on its own shows only where it is now. A repeat keeps its own time zone's time across a change of the clocks (09:00 in Berlin stays 09:00 in Berlin).
- **Calendar**: an e-mail reminder inside an event no longer becomes its title and loses its call link; a call keeps its "join" until it ends, not 5 minutes after it begins; 40 days ahead are read (14 before), so the month card shows them all; another calendar address drops the old events at once; an unknown time zone is said in the log.
- **Reminders** understand "in 2 months" (it was 2 minutes), "in 3 days", "in 2 weeks", "tomorrow 9.05", "14.30", "3pm". A time already past ("today 14:00" at 15:00) is said, not moved to tomorrow. The time written in the title's box is found. A reminder missed while the PC slept or Atoll was closed comes later as "Missed reminder".
- **Alarms**: an alarm for 23:59 rings when the PC wakes at 00:01; one set for a time already past waits for tomorrow instead of ringing at once; the ring is louder and repeats for a minute, even with the island's sounds off; its own card with "Snooze" (5 min) and "Stop", at the top of the screen when the island is hidden; a time the clocks skip rings at the first minute that exists.
- **Timers**: the stopwatch shows 25:01:01 after a day, not 1:01:01; a short timer says "30 s passed", not "0 min passed"; timers don't move when the clocks change; the clock widget's timer tab doesn't end a running pomodoro without a second press; the ring fills the same way everywhere.
- **Widgets**: the calendar card shows the next meeting, not a whole-day event; the month card moves a dot when an event moves, and names the days with two letters (Mo, Tu…); the reminders card counts all that are coming and changes "Thu 10:00" to "10:00" when Thursday comes.

### По-русски

- **Повторы в календаре**: ежемесячная встреча на 31-е пропускает короткие месяцы (раньше съезжала на 28-е), «первый понедельник» остаётся понедельником, 29 февраля возвращается в високосные годы, ежедневная серия, начатая годы назад, видна, «по будням» не попадает на выходные. Перенесённая или отменённая встреча из серии показывается только там, где она сейчас. Повтор держит время своего часового пояса после перевода часов (09:00 по Берлину остаётся 09:00 по Берлину).
- **Календарь**: напоминание на почту внутри события больше не становится его названием и не съедает ссылку на звонок; у созвона кнопка «войти» держится до его конца, а не 5 минут после начала; загружается 40 дней вперёд (было 14), поэтому карточка «Месяц» показывает всё; при смене адреса календаря старые события исчезают сразу; неизвестный часовой пояс записывается в лог.
- **Напоминания** понимают «через 2 месяца» (было 2 минуты), «через 3 дня», «через 2 недели», «завтра 9.05», «14.30», «3pm». Прошедшее время («сегодня 14:00» в 15:00) — предупреждение, а не перенос на завтра. Время, написанное в поле названия, находится. Напоминание, пропущенное, пока ПК спал или Atoll был закрыт, приходит позже как «Пропущено напоминание».
- **Будильник**: на 23:59 звонит, когда ПК проснулся в 00:01; поставленный на уже прошедшее время ждёт завтра, а не звонит сразу; звонок громче и повторяется минуту, даже при выключенных звуках островка; своя карточка с «Отложить» (5 мин) и «Выключить», вверху экрана, если островок скрыт; время, пропадающее при переводе часов, звонит в первую существующую минуту.
- **Таймеры**: секундомер после суток показывает 25:01:01, а не 1:01:01; короткий таймер пишет «30 с прошло», а не «0 мин прошло»; таймеры не сдвигаются при переводе часов; вкладка таймера в виджете «Часы» не сбрасывает идущий Помодоро без второго нажатия; кольцо заполняется одинаково везде.
- **Виджеты**: «Календарь» показывает ближайшую встречу, а не событие на весь день; «Месяц» переставляет точку при переносе события и подписывает дни двумя буквами (Пн, Вт…); «Напоминания» считают все предстоящие и меняют «чт 10:00» на «10:00», когда наступает четверг.

### Upstream base: Atoll 2.3.0 beta 2 — 2026-12-01

Fixes for what beta testers found in beta 1. Thank you!

- **Widgets stopped changing**: the music widget kept the song it was added with, taking a shortcut out of the folder did nothing, the garland came and went. Widgets, the garland and the periodic checks waited for the island to stop moving, and a drag of the island that lost its mouse-up kept it "moving" (and redrawing) for ever — the lag that went away after switching light graphics. Such a drag now ends by itself, and nothing waits longer than 1.5 s.
- **Music**: the song is read again every 2 seconds (Yandex Music never says it changed); a cover sent after the title is taken, not the previous song's; Telegram's position no longer runs on from the year 1601; switching players no longer flashes "Nothing is playing".
- **Widgets**: the stopwatch shows its last lap on a small card; a widget no longer vanishes after it is moved (it could go under the desktop with a live wallpaper); opening and closing a widget no longer pushes its neighbour aside (the clock "turned into" another widget); a widget that stopped opening repairs itself.
- **Snow**: flakes no longer freeze in the air beside the island (after a change of character); the snowfall on the desktop no longer freezes when the island's snow and frost are off.
- **Text from a screenshot**: a line touching the edge of the selection, or with a very long word (a link), is no longer lost.
- **The timer** keeps the time left when paused (it went back to the start).
- **Your data**: an unreadable settings.json or notes.json is kept as a copy instead of being written over; notes are saved safely; ZIP leaves no broken archive behind, keeps empty folders, gives two files of one name two names, takes files dated before 1980, folders with a dot in the name and whole drives.
- **Light graphics** no longer switch on for good when Atoll was closed in its first seconds (by the setup, a shutdown).
- Smaller fixes: the Claude Code bridge keeps listening after an error, the hook log is trimmed properly, the screenshot editor says when it can't save, selecting a region at the screen's edge, CPU and GPU readings come back after a failed start, and more.

### По-русски

- **Виджеты переставали обновляться**: виджет музыки держал песню, с которой его добавили, «Убрать из папки» не срабатывало, гирлянда появлялась и пропадала. Виджеты, гирлянда и периодические проверки ждали, пока островок перестанет двигаться, а перетаскивание, потерявшее отпускание мыши, оставляло его «в движении» (и в постоянной перерисовке) навсегда — это и были лаги, которые проходили после переключения облегчённой графики. Теперь такое перетаскивание завершается само, и ничего не ждёт дольше 1,5 с.
- **Музыка**: песня перечитывается каждые 2 секунды (Яндекс Музыка сама не сообщает о смене трека); обложка, пришедшая позже названия, подхватывается, а не остаётся от прошлого трека; позиция в Telegram больше не считается от 1601 года; при смене плеера не мелькает «Ничего не играет».
- **Виджеты**: секундомер показывает последний круг на маленькой карточке; виджет больше не пропадает после перемещения (при живых обоях он мог уйти под рабочий стол); открытие и закрытие виджета больше не выталкивает соседа (часы «превращались» в другой виджет); виджет, переставший раскрываться, сам приходит в себя.
- **Снег**: снежинки больше не застывают в воздухе рядом с островком (после смены персонажа); снегопад на рабочем столе больше не замирает при выключенных снеге на острове и инее.
- **Текст со скриншота**: строка у края выделения или с очень длинным словом (ссылкой) больше не теряется.
- **Таймер** на паузе сохраняет оставшееся время (раньше сбрасывался на начало).
- **Ваши данные**: нечитаемые settings.json или notes.json сохраняются копией, а не затираются; заметки записываются безопасно; ZIP не оставляет недописанный архив, сохраняет пустые папки, даёт двум одноимённым файлам разные имена, принимает файлы с датой до 1980 года, папки с точкой в имени и целые диски.
- **Облегчённая графика** больше не включается навсегда, если Atoll закрыли в первые секунды после запуска (установщиком, выключением ПК).
- Мелкие исправления: мост Claude Code продолжает слушать после ошибки, лог хуков обрезается правильно, редактор скриншотов сообщает, если не смог сохранить, выделение области у края экрана, показатели процессора и видеокарты возвращаются после неудачного старта и другое.

### Upstream base: Atoll 2.3.0 beta 1 — 2026-11-30

A test version for beta testers: the New Year update and widgets of every size. Something may still be rough — please say what you notice.

- **Snow.** It falls on the desktop (under your windows, only where the desktop shows) and settles on the island: when the island grows wider the snow spreads out, when it gets narrower the snow falls off its edges, shake the island and it all slides off. Two switches: snowfall on the desktop, snow on the island. Frost grows into the folded pill's ends in the cold.
- **A garland** around the folded island (lights, tinsel, bulbs or stars), in the taskbar too.
- **Santa hats** on every pet, right on its head, and three new pets: Ded Moroz, his reindeer and an elf.
- **New season scenes**: sakura in spring, a sunset over the sea in summer, maple leaves in autumn, the northern lights in winter.
- **Every widget in six sizes**: 1×1, 2×1, 1×2, 2×2, 3×2 and 2×3. Lists show more in a bigger card, simple widgets are drawn larger; month and world clock have their own small layouts.
- **Resizing is animated**: the card springs to its new size while the content changes over; dragged by its corner, the widget takes each size as you reach it and stretches a little after your hand.
- **Folder widget**: drop your apps, shortcuts, files or folders on it; a click opens them, right click takes one out. Small, it is a 2×2 of icons like a folder on a phone.
- **Your own look for each widget**: a picture behind it, how round its corners are, the size and the font of its text, and a glowing edge in a colour.
- **Widget glass over a live wallpaper** (Wallpaper Engine) shows the real wallpaper behind it, refreshed every few seconds, tinted like the island.
- **The island moves more smoothly**: snow and garland are drawn much lighter, decorations and widgets wait while the island opens or folds, and checking the music no longer holds the island.
- **Touches**: switching tabs, the old page slips away as the new one comes in; while music plays the island's shadow glows in the cover's colour; a press gives way right under the cursor; the content moves on the island's own spring.
- **Fixes**: the music widget keeps a paused song and follows the player that plays; the Widgets tab fits on the screen and scrolls; sliders in Settings no longer drag the whole island; the mouse wheel no longer switches the island's tabs.

### По-русски

- **Снег.** Падает на рабочий стол (под окнами, только там, где виден стол) и оседает на острове: остров стал шире — снег рассыпается по новому месту, уже — падает с краёв, встряхните остров — всё осыплется. Два переключателя: снегопад на рабочем столе и снег на острове. В мороз края свёрнутого острова покрываются инеем.
- **Гирлянда** вокруг свёрнутого острова (огоньки, мишура, лампочки или звёзды), и на панели задач тоже.
- **Новогодние шапочки** у всех питомцев, прямо на голове, и три новых питомца: Дед Мороз, его олень и эльф.
- **Новые сцены времён года**: сакура весной, закат над морем летом, кленовые листья осенью, северное сияние зимой.
- **Любой виджет в шести размерах**: 1×1, 2×1, 1×2, 2×2, 3×2 и 2×3. Списки в большой карточке показывают больше, простые виджеты рисуются крупнее; у месяца и мирового времени свои маленькие варианты.
- **Смена размера с анимацией**: карточка на пружине перетекает в новый размер, а содержимое плавно сменяется; если тянуть за уголок, виджет принимает каждый размер, как только до него дотянулись, и чуть тянется за рукой.
- **Виджет «Папка»**: перетащите на него свои приложения, ярлыки, файлы или папки; клик открывает, правый клик убирает. Маленький — сетка 2×2 значков, как папка на телефоне.
- **Свой вид у каждого виджета**: картинка фоном, скругление углов, размер и шрифт текста, свечение края любого цвета.
- **Стекло виджетов на живых обоях** (Wallpaper Engine) показывает настоящие обои за ними, обновляясь раз в несколько секунд, с оттенком как у острова.
- **Остров движется плавнее**: снег и гирлянда рисуются намного легче, украшения и виджеты ждут, пока остров раскрывается или сворачивается, а проверка музыки больше не задерживает остров.
- **Мелочи**: при переключении вкладок старая страница уплывает, пока появляется новая; пока играет музыка, тень острова светится цветом обложки; нажатие проминает остров прямо под курсором; содержимое движется на той же пружине, что и сам остров.
- **Исправления**: виджет музыки не теряет песню на паузе и следует за плеером, который играет; вкладка «Виджеты» помещается на экран и листается; ползунки в настройках больше не тянут весь остров; колесо мыши больше не листает вкладки острова.

## 2.2.0 — 2026-11-26

- **The island never goes past the screen's edge.** Pushed against a side (or low on the screen), it used to open partly off the screen. Now it opens inward and goes back to its place when it folds; the place you chose never moves. Dragged, it gives way softly at the edge instead of sliding off.
- **On a side.** Settings → Appearance → "On a side", or the island's menu → Position → Left / Right: a narrow column along the edge, its content the right way up (the character, the cover, the time). It opens outward from the edge and stays on the screen; let go on the other half of the screen, it moves to that side.
- **In the taskbar.** "On the taskbar" puts the pill right in the taskbar, at the height of its buttons, first in its free part (left of centred buttons). Opening, it rises above the bar so Start and the buttons stay free. It follows a taskbar that hides itself, works with a taskbar on top or on a side, stays above the bar after you click it, and fades away while Start, search or the notification centre is open over it.
- **The wheel goes through the tabs** of the open island, one per notch; lists, sliders and text boxes keep their own scrolling.
- **The island comes out of its own edge** when it shows, hides or moves to another screen: up out of the taskbar, right from the left side, left from the right one.
- The island's menu: "Position" opens its choices (the menu could not show a submenu before).

- **Островок больше не уходит за край экрана.** Прижатый к краю (или стоящий низко), он раскрывался наполовину за экраном. Теперь он раскрывается внутрь и, свернувшись, возвращается на своё место, а выбранное вами место не сдвигается. При перетаскивании он мягко упирается в край, а не уезжает за него.
- **Сбоку.** Настройки → Внешний вид → «Сбоку» или меню островка → Положение → Слева / Справа: узкий столбик вдоль края, всё внутри стоит ровно (персонаж, обложка, время). Раскрывается наружу от края и не выходит за экран. Если отпустить его на другой половине экрана, он переходит на ту сторону.
- **В панели задач.** «У панели задач» ставит пилюлю прямо в панель, на высоте её значков, сначала в свободную часть (слева от значков по центру). Раскрываясь, островок поднимается над панелью, «Пуск» и значки остаются свободными. Понимает панель, которая сама скрывается, и панель сверху или сбоку, не прячется за панель после клика по ней и исчезает, пока поверх открыты «Пуск», поиск или центр уведомлений.
- **Колесо мыши листает вкладки** открытого островка, по одной за щелчок; списки, ползунки и поля ввода прокручиваются как раньше.
- **Островок выезжает из своего края**, когда появляется, прячется или переходит на другой экран: вверх из панели задач, вправо с левого края, влево с правого.
- Меню островка: «Положение» открывает свои варианты (раньше меню не умело показывать подменю).

## 2.1.1 — 2026-11-24

- **Less load in full-screen games.** In 2.1.0 the glass kept taking pictures of the screen 4–5 times a second over a game, and the island kept redrawing with the music and re-raising itself; this could show up as small freezes. With a full-screen game in front the island now takes no pictures (it turns solid), stops its waves, equaliser and pull to the cursor, re-raises itself only when the game has really covered it, and the FPS pill changes once a second and doesn't resize for every digit. Measured on a test window: pictures 4.6 → 0 a second, island redraws 84 → 0 a second, music playing. Everything comes back when you leave the game. Games in an ordinary window are not recognised.

- **Меньше нагрузки в полноэкранных играх.** В 2.1.0 стекло и поверх игры снимало экран 4–5 раз в секунду, а остров перерисовывался под музыку и постоянно поднимал себя наверх; это могло давать микрофризы. Теперь, когда впереди полноэкранная игра, остров не делает снимков (становится сплошным), не рисует волны, эквалайзер и притяжение к курсору, поднимает себя, только если игра его действительно закрыла, а пилюля с FPS меняется раз в секунду и не меняет ширину из-за каждой цифры. Замер на тестовом окне с музыкой: снимки 4,6 → 0 в секунду, перерисовки 84 → 0 в секунду. После выхода из игры всё возвращается. Игры в обычном окне не распознаются.

## 2.1.0 — 2026-11-24

- **Smooth glass.** The glass's picture of what's behind the island used to change about once a second (and every six seconds folded), and dropped out while you dragged the island. Now it is taken on a thread of its own up to 20 times a second while the island is open, 4–5 times folded, and under twice a second when nothing behind moves; a new picture fades in over the old one instead of jumping. Measured (liquid glass, Ryzen 7 2700): open over a moving picture 2–3 % CPU, folded about 1 %, the UI thread spends 0.2 ms per picture instead of 1.7 ms.
- **Liquid glass bends on the graphics card**: the lens at the rim was worked out pixel by pixel on the processor for every picture; now a shader does it, with the same look.
- **The glass stays on while you drag the island**: the picture stays where it was taken and slides back as the island moves, so what's behind stands still. Measured while dragging: glass on in 98 % of frames at a normal pace (it was off), at a very fast flick the glass fades to the solid colour for a moment.
- **Two new glass themes** in Settings → Appearance: "See-through" — what is behind the island shows as it is under a tint, with no pictures taken at all — and "Matte" — strongly frosted glass, the tint thick enough for the text over this backdrop. Each has its own "Glass density".
- **Music right in the island**: the Music tab has a row of sources — YouTube Music, YouTube, Spotify, SoundCloud, Deezer, Apple Music, internet radio and your own files — with one search and a Playlists button. A service opens as its own site inside the island, with your own sign-in, under a one-line player; folded, it plays on. Radio stations can be kept with ♥, folders of your files are playlists. Nothing is loaded until you open it; after five minutes without music the player closes and frees its memory.
- **Liquid glass is glass now, not a dark panel**: a clear tint (near-black 0.32 in the dark theme, white 0.14 in the light one), a soft blur, richer colours, a 1 px ring with a brighter line along the top, and a clear band at the rim that bends what is behind. Tiles, chips, buttons and notification cards are panes of the same glass over one picture. The tint follows the backdrop: over a bright page the dark glass gets only as dense as the text needs. "Glass density" in Settings → Appearance goes from clear to nearly opaque; other themes keep their own tint.
- **Yandex Music**: the app has its own name on the island and its own volume; lyrics of an artist written in Cyrillic are found under the Latin spelling too.

### По-русски
- Плавное стекло. Картинка того, что за островом, раньше обновлялась примерно раз в секунду (а в свёрнутом — раз в шесть секунд) и пропадала, пока остров перетаскивают. Теперь она снимается в отдельном потоке до 20 раз в секунду у раскрытого острова, 4–5 раз у свёрнутого и реже двух раз, когда за островом ничего не движется; новая картинка плавно проступает поверх старой, а не меняется скачком. Замер (жидкое стекло, Ryzen 7 2700): раскрытый остров над движущейся картинкой — 2–3 % процессора, свёрнутый — около 1 %, поток интерфейса тратит на картинку 0,2 мс вместо 1,7 мс.
- Жидкое стекло преломляет на видеокарте: линза по краю считалась на процессоре по пикселю для каждой картинки, теперь это делает шейдер, вид тот же.
- Стекло не пропадает, пока остров перетаскивают: картинка остаётся там, где её сняли, и сдвигается обратно вслед за островом, так что фон стоит на месте. Замер при перетаскивании: стекло видно в 98 % кадров при обычной скорости (раньше выключалось); при очень резком броске стекло на мгновение плавно переходит в сплошной цвет.
- Две новые стеклянные темы в Настройки → Внешний вид: «Полупрозрачная» — то, что за островом, видно как есть под тоном, без единого снимка экрана, — и «Матовая» — сильно размытое стекло, тон ровно такой плотный, чтобы читался текст. У каждой своя «Плотность стекла».
- Музыка прямо в островке: во вкладке «Музыка» — ряд источников (YouTube Music, YouTube, Spotify, SoundCloud, Deezer, Apple Music, интернет-радио и свои файлы), общий поиск и кнопка «Плейлисты». Сервис открывается своим сайтом внутри островка, с вашим собственным входом, под плеером в одну строку; свёрнутый остров продолжает играть. Станции сохраняются сердечком, папки ваших файлов — плейлисты. Пока вы ничего не открыли, ничего не загружается; через пять минут без музыки плеер закрывается и освобождает память.
- Жидкое стекло теперь стекло, а не тёмная панель: прозрачный тон (почти чёрный 0,32 в тёмной теме, белый 0,14 в светлой), мягкое размытие, цвета насыщеннее, кольцо в 1 px с более яркой линией сверху и прозрачная полоса у края, которая преломляет фон. Плитки, чипы, кнопки и карточки уведомлений — такое же стекло поверх одной картинки. Тон следит за фоном: над светлой страницей тёмное стекло становится плотнее ровно настолько, чтобы текст читался. «Плотность стекла» в Настройках → Внешний вид — от прозрачного до почти сплошного; у других тем тон свой, прежний.
- Яндекс Музыка: у приложения своё название на острове и своя громкость; слова исполнителя, записанного кириллицей, находятся и под латинским написанием.

## 2.0.1 — 2026-11-23

- **Fixed: memory kept growing past 1 GB.** Every second the island asked Windows for the sound devices anew (for the wave and for "is Discord in a call") and never let them go; each one kept a piece of memory Windows couldn't take back. Measured: in one minute 2.0.0 left 302 of them behind, 2.0.1 keeps one.
- **Fixed: karaoke in Chinese, Japanese and Korean lit up in random places**, and in any language the part before a dash lit up on its own. Now one edge of light runs across the whole line in every script, Chinese and Japanese commas and full stops are pauses, and a line sung twice in a row starts its light over instead of standing lit.
- **Fixed: closing notifications shook and folded the island.** Close cards one after another with × or a swipe: the island keeps its size while the pointer is on the cards and shrinks once when it leaves. New: "Clear all" next to "Show all".
- **Notices no longer fold the open island**: a message, Claude Code, "widget removed — undo", a liked track, repeat — while the island is open they come as a little island of their own beside it; a click does what the notice does.
- **Fixed: page dots drawn over the tab icons** after changing the tabs in Settings → Layout, and the highlight under the tabs sliding a quarter of a tab off the chosen one.
- **Fixed: the glass thinned at the tip of a drip** when the edge waves with the music. New: "Waves from the music" (Settings → Layout) turns the music's waves off and keeps the ones from touches.
- **Claude Code: "Connected" now means events arrive.** The status says whether the hooks are waiting for their first event (restart open sessions), working (with the time of the last event) or the port is busy; "Check" runs the installed hook the way Claude Code does and says what happened. The same for Codex. Problems go to `%USERPROFILE%\.atoll\hook.log`.
- **No more hidden PowerShell** — antivirus programs complained about it: Claude Code's and Codex's hooks now run Atoll itself (about 0.3 s per event instead of 1.6 s), and the two steps that need administrator rights (FPS access, the equaliser) start Atoll through the usual Windows prompt.
- **The command bar's shortcut can be changed or turned off**: Settings → Behavior — Alt+Space (as before), Ctrl+Alt+Space, Ctrl+Shift+Space or off.
- **Screenshots**: File Explorer no longer opens after saving unless you turn it on; "After a screenshot" can save and copy it without any window, only a short notice. In a full-screen game a screenshot never opens a window, so the game keeps its focus.
- **Liked tracks open where they were playing**: a click in the liked list opens the track in Spotify, YouTube Music, Yandex Music, Apple Music, SoundCloud, VK or Deezer — wherever it was playing (as a search: Windows doesn't tell which track page it was).
- **Fixed: the island got in the way of games.** Throwing the mouse to the top of the screen in a game landed on the island: it swelled, opened, and a click took the game's focus away. Now the island makes way for the cursor (Settings → Behavior → "Make way for the cursor", on by default): a cursor flying across it over another window finds it see-through, and clicks go to the window under it; rest the cursor on it or push it to the top edge and it comes back. In full-screen games it stays out of the way the whole time the cursor is over it.
- **Its own place for each program** (Settings → Behavior, off by default): move the island while a program is in front, and it remembers that place — whenever that program is in front again, the island floats there, and back to its usual place for the others. "Align to center" in the island's menu gives that program back the usual place.
- **Smaller things**: sliders save their value once you let go instead of on every step; the Gemini key is stored encrypted for your Windows user and never written to the log; a start menu folder Windows doesn't let anyone read no longer stopped the search for programs; the privacy policy lists every service, in Russian too.

### По-русски
- Исправлено: память со временем вырастала больше 1 ГБ. Каждую секунду остров заново спрашивал у Windows звуковые устройства (для волны и для «идёт ли звонок в Discord») и не отпускал их; каждое держало кусочек памяти, который Windows не могла забрать. Замер: за минуту 2.0.0 оставлял 302 таких объекта, 2.0.1 держит один.
- Исправлено: караоке на китайском, японском и корейском заполнялось с произвольных мест, а на любом языке часть перед тире загоралась отдельно. Теперь один край света бежит по всей строке на любой письменности, китайские и японские запятые и точки — паузы, а строка, спетая два раза подряд, начинает свет заново, а не стоит залитой.
- Исправлено: при закрытии уведомлений остров дёргался и сворачивался. Закрывайте карточки подряд крестиком или свайпом — пока курсор на карточках, остров не меняет размер и уменьшается один раз, когда курсор ушёл. Новое: «Очистить все» рядом с «Показать все».
- Уведомления больше не сворачивают раскрытый остров: сообщение, Claude Code, «виджет убран — вернуть», избранное, повтор — пока остров раскрыт, они появляются отдельным маленьким островком сбоку; нажатие делает то же, что уведомление.
- Исправлено: точки страниц рисовались поверх иконок вкладок после изменения вкладок в Настройки → Раскладка, а подсветка под вкладками съезжала с выбранной на четверть вкладки.
- Исправлено: стекло становилось тоньше на кончике «капли», когда край качается в такт музыке. Новое: «Волны от музыки» (Настройки → Раскладка) — можно выключить волны от музыки и оставить волны от касаний.
- Claude Code: «Подключено» теперь значит, что события приходят. Статус говорит, ждут ли хуки первого события (перезапустите открытые сессии), работают ли (со временем последнего события) или занят порт; «Проверить» запускает установленный хук так же, как Claude Code, и сообщает, что получилось. То же для Codex. Ошибки пишутся в `%USERPROFILE%\.atoll\hook.log`.
- Больше никакого скрытого PowerShell, на который жаловались антивирусы: хуки Claude Code и Codex теперь запускают сам Atoll (около 0,3 с на событие вместо 1,6 с), а два шага с правами администратора (доступ к FPS и эквалайзер) запускают Atoll через обычный запрос Windows.
- Сочетание командной строки можно сменить или выключить: Настройки → Поведение — Alt+Space (как было), Ctrl+Alt+Space, Ctrl+Shift+Space или «Выкл».
- Скриншоты: Проводник после сохранения больше не открывается, если его не включить; «После снимка» можно сохранять и копировать без окна, только с коротким уведомлением. В полноэкранной игре снимок никогда не открывает окно — игра не теряет фокус.
- Избранное открывается там, где играло: нажатие на песню в списке открывает её в Spotify, YouTube Music, Яндекс Музыке, Apple Music, SoundCloud, VK или Deezer — там, где она звучала (как поиск: Windows не сообщает, какая это была страница трека).
- Исправлено: остров мешал играм. Мышь, брошенная в игре к верху экрана, попадала на остров: он раздувался, раскрывался, а щелчок забирал у игры фокус. Теперь остров уступает курсору (Настройки → Поведение → «Уступать курсору», включено): курсор, пролетающий по нему над другим окном, находит его прозрачным, и щелчки уходят окну под ним; задержите курсор или упритесь в верхний край — и остров вернётся. В играх на весь экран он не мешает всё время, пока курсор над ним.
- Своё место для каждой программы (Настройки → Поведение, по умолчанию выключено): передвиньте остров, пока программа впереди, — он запомнит это место и, когда она снова впереди, сам уедет туда, а для остальных вернётся на обычное место. «Выровнять по центру» в меню острова возвращает этой программе обычное место.
- Мелочи: ползунки сохраняют значение, когда их отпустили, а не на каждом шаге; ключ Gemini хранится зашифрованным для вашего пользователя Windows и никогда не попадает в журнал; папка меню «Пуск», которую Windows никому не даёт читать, больше не обрывает поиск программ; политика конфиденциальности перечисляет все сервисы, теперь и по-русски.

## 2.0.0 — 2026-11-20

- **Desktop widgets — more than 30 of them**: music (with a live visualizer, synced lyrics and an equalizer through Equalizer APO), weather, clocks, world time, calendar and month, photos, notes you type right on the glass, to-do, reminders, countdown, timer, stopwatch, Do not disturb, calculator, volume, apps, clipboard, quick actions, system (2-minute graphs, the graphics card's temperature, a warning only on real overheating), processes, CPU, GPU, memory, disk, network, battery, water, breathing and the moon. Each comes in S, M or L, snaps to a grid and opens up when clicked; recolour it, pick its accent and how much glass it has — the glass blurs the wallpaper under it and bends it a little at the rim, live wallpapers included. Save a set and bring it back in one click. The "Widgets" tab of the island lists them all. Full-screen games and videos pause them, and a widget under windows does no work.
- **Settings numbers are scrubbers**: island size, corner roundness, idle transparency, wave strength, the AI assistant's volume, and the widgets' glass (refraction, blur, a widget's glass) are now one bar each with the name on the left and the value on the right — grab it anywhere and drag, or use the arrow keys; a thin capsule at the fill's edge wakes up while you hover or drag. Music and volume keep the jelly sliders. After SmoothUI's Scrubber, same timings.
- **Claude Code's plan on the Home page**: when Claude Code keeps a task list, the open island shows it live — a light streak runs under the step it is on, a finished step's box turns green and draws its check, the row dims, and "3/5" counts what is done. A finished plan goes away after 10 minutes. Atoll adds one more Claude Code hook for this (PostToolUse, only for the task list tools, run in the background so Claude never waits). After SmoothUI's AI task list, same timings.
- **Notifications stay on the Home page**: messages, Claude Code, timers, alarms, downloads, calendar and updates the island has shown (or could not show while it was hidden) gather in a stack of cards on the open island's Home page. Folded, two more cards peek out under the newest; hover or "Show all" fans them out. Swipe a card sideways to dismiss it, or click it to open what the notification opened. Kept in memory only, up to 12. After Kokonut UI's Notification stack (MIT), same timing and springs.
- **Menus grow out of a pill**: every right-click menu (the island, the tray, widgets) springs open from a small pill at the pointer — width first, then height — and its items rise in one after another. New in Settings > Layout > "Shape and look": "Menu button ☰ in the island header" — the same island menu from a button whose lines turn into a cross while it is open. After designbookmark's Dynamic menu, same springs.
- **Copy buttons say it worked**: Copy in the Claude window and the text tools, the reports on the Check page and in Settings, and the notes' copy icon — the icon turns into a check, the word rolls up to "Copied" and the button springs to fit, then rolls back; no separate notice any more. After designbookmark's Copy button, same springs.
- **Dropping a file on the island comes alive**: the circle wakes up when a file comes near, gulps it on the drop, and making a ZIP or converting pictures now shows real progress on a ring around a percentage ("12 MB of 40 MB"), ending green with a check while the two lines roll over to the result. The work runs in the background (before, the island froze while it zipped) and the island stays open until it is done. After designbookmark's File drop, same springs.
- **A liquid "+" for apps**: the "+" in Home → Apps pours out bubbles — Find, File, Folder, Downloads — fused to it like liquid while close; a bubble can be pulled out on a rubber band; picking one pulls them back in and the "+" turns into a pill saying what was added. After designbookmark's Goo menu, same springs.
- **The song's name has weight**: in the Music tab the letters near the mouse grow bold, and while the music plays a swell of bold rolls through the name by itself; on pause it rests. After designbookmark's Weight wave, same springs.
- **A rubber pill under the tabs**: the island's tabs and the Settings menu have one highlight that travels to the chosen tab and stretches like rubber on the way (its leading edge is quick, the trailing one lazy), the chosen icon pops, and the pill can be dragged along the tabs. After designbookmark's Rubber dock, same springs.
- **Jelly sliders**: every slider (the song's seek bar in the Music tab, music and app volume, the music widget, the settings) now has a jelly thumb: it follows the mouse on a spring and stretches with its speed, a drop with the value rises out of it while you drag, leaning the way you pull, and past either end it meets rubber and springs back. On the seek bar the drop shows the time, and the song jumps when you let go. The music volume has a scale under it, the marks you passed light up. After designbookmark's Jelly slider, same springs.
- **The island morphs like Morph island**: width and height are separate springs (380/24 and 300/22, after designbookmark's Morph island), so every change lands sideways first and then drops into place; the width gives a little while the height moves fast, the folded pill dips to 0.96 when pressed and gets a small push on every change, and the content swaps with a soft blur. "Fast" keeps the feel, only quicker; with "springy" off or Windows' reduced animations it glides without overshoot.
- **The cover is a record**: in the Music tab and on the music widget (M and L) the cover turns like a vinyl record while the music plays and stops where it is on pause; the ring around it is how far the song is, the middle of the record plays and pauses, and thin bars beside the title pulse with the music. After SmoothUI's "Music toggle" (MIT); with Windows' "Animation effects" off it stays still.
- **FPS only in the games you choose**: Settings → Behavior, under "FPS and load in games" — turn on "Only in the programs I choose" and add your games: from the list of running programs, or any .exe or a whole folder on disk with "Program…" / "Folder…" (any game, even one without a shortcut; a folder covers everything started from inside it). The same buttons are under "Hide the island in front of programs". Other full-screen programs then hide the island instead of showing the FPS pill.
- **No FPS pill over browsers and File Explorer**: Chrome, Edge, Firefox, Opera, Brave, Vivaldi, Yandex Browser and Explorer in full screen never count as games; with "FPS and load in games" on, the island simply hides over them.

### По-русски
- Виджеты на рабочем столе — больше 30: музыка (с живой визуализацией, синхронным текстом и эквалайзером через Equalizer APO), погода, часы, мировое время, календарь и месяц, фото, заметка, которую пишешь прямо на стекле, список дел, напоминания, обратный отсчёт, таймер, секундомер, «Не беспокоить», калькулятор, громкость, приложения, буфер обмена, быстрые действия, система (графики за 2 минуты, температура видеокарты, предупреждение только при настоящем перегреве), процессы, процессор, видеокарта, память, диск, сеть, батарея, вода, дыхание и луна. У каждого размер S, M или L, он встаёт по сетке и раскрывается по нажатию; можно перекрасить, выбрать акцент и насыщенность стекла — стекло размывает обои под собой и чуть преломляет их по краю, живые обои тоже. Удачный набор сохраняется и возвращается одним нажатием. Все виджеты — во вкладке острова «Виджеты». В играх и видео на весь экран они на паузе, а виджет под окнами ничего не считает.
- Числа в настройках — скрабберы: размер острова, скругление, прозрачность в покое, сила волн, громкость ИИ-ассистента и стекло виджетов (преломление, размытие, насыщенность у виджета) стали полосой с названием слева и значением справа — тяните за любое место или жмите стрелки; тонкая палочка у края заливки оживает при наведении и перетаскивании. Музыка и громкость остаются «желейными». По мотивам Scrubber от SmoothUI, те же тайминги.
- План Claude Code на «Главной»: когда Claude Code ведёт список задач, раскрытый остров показывает его вживую — под текущим шагом бежит светлая полоска, у готового шага рамка зеленеет и рисуется галочка, строка бледнеет, а «3/5» считает сделанное. Законченный план уходит через 10 минут. Для этого Atoll добавляет Claude Code ещё один хук (PostToolUse, только для инструментов списка задач, в фоне — Claude его не ждёт). По мотивам AI task list от SmoothUI, те же тайминги.
- Уведомления остаются на «Главной»: сообщения, Claude Code, таймеры, будильники, загрузки, календарь и обновления, которые показал остров (или не смог показать, пока был спрятан), складываются стопкой карточек на «Главной» раскрытого острова. Сложенная стопка показывает края ещё двух карточек под последней; наведите мышь или нажмите «Показать все» — раскроется. Карточку можно смахнуть в сторону или нажать — откроется то же, что открывало уведомление. Хранятся только в памяти, до 12 штук. По мотивам Notification stack от Kokonut UI (MIT), те же тайминги и пружины.
- Меню вырастают из «таблетки»: любое меню правой кнопки (остров, трей, виджеты) пружиной раскрывается из маленькой таблетки у курсора — сначала в ширину, потом в высоту, — а пункты появляются один за другим. Новое в Настройках > Раскладка > «Форма и вид»: «Кнопка меню ☰ в заголовке острова» — то же меню острова по кнопке, её полоски превращаются в крестик, пока меню открыто. По мотивам Dynamic menu от designbookmark, те же пружины.
- Кнопки копирования сами говорят, что сработало: «Копировать» в окне Claude и в инструментах текста, отчёты на странице «Проверка» и в Настройках, значок копирования у заметок — значок становится галочкой, слово перекатывается в «Скопировано», кнопка пружиной подстраивает ширину и потом возвращается; отдельное уведомление больше не всплывает. По мотивам Copy button от designbookmark, те же пружины.
- Бросок файла на остров ожил: кружок «просыпается», когда файл рядом, «глотает» его при броске, а сжатие в ZIP и конвертация картинок показывают настоящий прогресс кольцом с процентами («12 МБ из 40 МБ») и заканчиваются зелёной галочкой, пока строки перекатываются на результат. Работа идёт в фоне (раньше остров замирал на время сжатия), остров не сворачивается, пока она не закончится. По мотивам File drop от designbookmark, те же пружины.
- Жидкий «+» для приложений: «+» в «Приложениях» на Главной выпускает капли — «Найти», «Файл», «Папка», «Загрузки», — слитые с ним, как жидкость, пока рядом; каплю можно оттянуть на резинке; выбранная втягивает остальные обратно, а «+» перетекает в плашку с тем, что добавлено. По мотивам Goo menu от designbookmark, те же пружины.
- У названия песни есть «вес»: во вкладке «Музыка» буквы рядом с мышью становятся жирными, а пока играет музыка, по названию сама катится волна жирности; на паузе — затихает. По мотивам Weight wave от designbookmark, те же пружины.
- Резиновая подсветка вкладок: у вкладок острова и меню Настроек одна подсветка, которая переезжает к выбранной вкладке и по пути тянется как резина (передний край быстрый, задний ленивый), значок выбранной подпрыгивает, а саму подсветку можно протащить по вкладкам. По мотивам Rubber dock от designbookmark, те же пружины.
- Желейные ползунки: у всех ползунков (перемотка песни во вкладке «Музыка», громкость музыки и программ, виджет музыки, настройки) бегунок теперь как желе — тянется за мышью на пружине и вытягивается от скорости, при перетаскивании из него «выдувается» капля со значением и наклоняется туда, откуда тянут, а за краями встречает резину и отскакивает. На перемотке в капле — время, а песня перескакивает, когда отпускаете. Под громкостью музыки — шкала, пройденные риски подсвечиваются. По мотивам Jelly slider от designbookmark, те же пружины.
- Остров двигается как Morph island: ширина и высота — отдельные пружины (380/24 и 300/22), поэтому любое изменение сначала доезжает вбок, а потом опускается на место; пока высота быстро меняется, ширина чуть отдаёт, свёрнутая пилюля при нажатии сжимается до 0,96 и слегка вздрагивает при смене состояния, а содержимое сменяется с мягким размытием. «Быстрая» сохраняет характер, только быстрее; без «пружинистости» или с уменьшенной анимацией Windows — без перелёта.
- Обложка — пластинка: во вкладке «Музыка» и на виджете музыки (M и L) обложка крутится как винил, пока играет музыка, и замирает на паузе; кольцо вокруг — сколько песни прошло, середина пластинки — пауза и воспроизведение, а тонкие полоски у названия пульсируют в такт. По мотивам «Music toggle» от SmoothUI (MIT); при выключенных «Эффектах анимации» Windows всё неподвижно.
- FPS только в выбранных играх: Настройки → Поведение, под «FPS и нагрузка в играх» — включите «Только в выбранных программах» и добавьте свои игры: из списка запущенных программ или любой .exe либо целую папку с диска кнопками «Программа…» / «Папка…» (любая игра, даже без ярлыка; папка — всё, что запускается из неё). Те же кнопки есть у «Прятать остров поверх программ». Остальные полноэкранные программы тогда прячут остров, а не показывают пилюлю FPS.
- Нет пилюли FPS поверх браузеров и Проводника: Chrome, Edge, Firefox, Opera, Brave, Vivaldi, Яндекс Браузер и Проводник во весь экран никогда не считаются играми; при включённых «FPS и нагрузка в играх» остров над ними просто прячется.

## 1.8.1 — 2026-11-19

- **Fixed: heavy CPU load with the glass while the island stays visible to screen recording** (it does so on its own whenever NVIDIA's recorder runs). Every refresh of the glass copied the whole desktop — all monitors — on the interface thread; now it takes only the area behind the island, on a thread of its own. On several large monitors the glass also switched itself off quietly; it no longer does.
- **Fixed: on some PCs Atoll did not open unless light graphics were on.** The screen picture for the glass (Windows' Magnification API) can crash inside Windows itself, where no error handler reaches. Atoll now notices when a run died there and stops using it (the glass is solid while the island is visible to recording; Settings → Check → Try again). And if a start does not finish for any reason, the next one turns light graphics on by itself and says so.
- **Fixed: one broken feature closed the whole island.** An error now goes to the log with where it happened, and the island keeps working; if a feature fails to start, the rest still starts.
- **Less work on the interface thread**: screen brightness, the progress of other programs and messenger notifications are read in the background; the karaoke line only redraws while it moves; a sound-device object no longer piles up every few seconds.
- **Safe mode**: start Atoll with `--safe` to switch off what 1.8.0 added (volume and brightness, program progress, karaoke, the voice assistant, glass while visible to recording, your own island look) for that run. Your settings stay as they are.
- **The report says where the time goes**: the reports from Settings (smoothness, and Check → Copy report) now end with the five things the island spent most time on and how much CPU it used.
- **Fixed: the Voice button in the Chat tab was hidden under the Claude Code character.** The voice controls now sit on the left, next to the chat choice.
- **Fixed: the System tab named a graphics card that was no longer in the PC** (after swapping cards it kept showing the old one). The name now comes from the cards Windows sees right now.
- **Any program or folder in the lists**: Home → Apps (+) can now add any file or folder from disk, not only what the Start menu knows; "Hide the island in front of programs" (Settings → Behavior) takes any .exe, even one that is not running, or a whole folder — everything started from it (a game's folder, a portable program).
- **Microsoft Store version**: Claude Code and Codex reach the island again (their hook and its key now live in `%USERPROFILE%\.atoll`, a folder the Store version shares with other programs). Hooks set up earlier are moved there on their own.

### По-русски
- Исправлено: сильная нагрузка на процессор со стеклом, когда остров виден записи экрана (так бывает сам собой при запущенной записи NVIDIA). Каждое обновление стекла копировало весь рабочий стол со всех мониторов в потоке интерфейса; теперь берётся только область за островом, в отдельном потоке. На нескольких больших мониторах стекло больше не выключается само.
- Исправлено: на некоторых ПК Atoll не открывался без облегчённой графики. Снимок экрана для стекла (Magnification API) может падать внутри самой Windows, где ошибку не поймать. Теперь Atoll замечает, что прошлый запуск упал там, и больше его не использует (стекло сплошное, пока остров виден записи; Настройки → Проверка → «Попробовать снова»). А если запуск не дошёл до конца по любой причине, следующий сам включает облегчённую графику и сообщает об этом.
- Исправлено: сбой одной функции закрывал весь остров. Теперь ошибка пишется в журнал, а остров работает дальше; если функция не запустилась, остальные всё равно запускаются.
- Меньше работы в потоке интерфейса: яркость, прогресс программ и уведомления мессенджеров читаются в фоне; строка караоке перерисовывается, только пока движется; аудиоустройство теперь освобождается, а не копится.
- Безопасный режим: запуск с --safe выключает на этот раз новое из 1.8.0 (громкость и яркость, прогресс программ, караоке, голосовой ассистент, стекло при записи экрана, свой вид острова). Настройки не меняются.
- Отчёт показывает, куда уходит время: отчёты из настроек (плавность и «Проверка» → «Скопировать отчёт») теперь заканчиваются пятью самыми затратными делами острова и долей процессора.
- Исправлено: кнопку «Голос» на вкладке «Чат» закрывал персонаж Claude Code. Кнопки голоса теперь слева, рядом с выбором чата.
- Исправлено: вкладка «Система» показывала видеокарту, которой уже нет в ПК (после замены карты оставалось старое название). Теперь название берётся из карт, которые Windows видит сейчас.
- Любая программа или папка в списках: «Приложения» на Главной (+) теперь добавляют любой файл или папку с диска, а не только то, что есть в меню «Пуск»; «Прятать остров поверх программ» (Настройки → Поведение) принимает любой .exe, даже не запущенный, или целую папку — всё, что из неё запускается (папка с игрой, портативная программа).
- Версия из Microsoft Store: Claude Code и Codex снова достучатся до острова (хук и его ключ теперь лежат в %USERPROFILE%\.atoll). Ранее настроенные хуки переносятся туда сами.

## 1.8.0 — 2026-11-16

- **Resize the island by hand**: right-click the island → Resize… (or Settings → Layout). Pull the folded pill's right edge to make it wider, its bottom edge to make it bigger; Reset puts it back.
- **Your layout**: Settings → Layout — drag the tabs and the Home buttons into your own order, click one to hide it or bring it back; choose what the idle pill shows in the middle (time, time and date, date) and on the right (weather, battery, nothing).
- **App volume**: the System tab now has a slider and a mute button for every program that makes sound.
- **Welcome steps**: on the very first start, three short steps — pick a look, choose what the island shows, see how to use it. People who already use Atoll never get them.
- **Check page**: Settings → Check says in plain words what works, what doesn't and why (messages, music, weather, FPS, glass, start with Windows, updates, calendar), with a button that fixes it where a fix exists, and "Copy report" for asking for help.
- **Messages without the notification center**: where Windows keeps no notifications (the center is switched off, or access was refused), the island still says "new message" — from the unread counter in the messenger's window title. Without the text; the text needs the notification center.
- **Volume and brightness**: while either changes, a small level shows beside the island (brightness on laptops). Switch: Settings → Behavior.
- **Long jobs of other programs**: copying in Explorer, unpacking in 7-Zip or WinRAR, encoders and other programs that show a percentage in their window title appear in the pill with a ring, and "Done" when they finish.
- **Join a call from the calendar**: an event with a Zoom, Meet, Teams, Telemost… link shows it 10 minutes before and at the start — one click on the notice opens the call.
- **Glass while visible to recording**: frosted and liquid glass now also work when the island is not hidden from screenshots and screen recording (including while NVIDIA's recorder runs).
- **Your own theme**: Settings → Appearance → Your own theme — island colour, accent, scene; saved next to the built-in ones. A theme travels as one line of text: right-click yours to copy its code, paste a code to add one.
- **Follow the mouse to another monitor** (off by default): Settings → Behavior. Not yet tried on mixed-scaling setups.
- **What's new**: after an update, a notice opens the list of changes of that version, with the Telegram channel one click away. Also a button next to "Updates".
- **Voice assistant (Gemini Live)**: a live voice conversation from the Chat tab ("Voice" button; the voice is picked from the menu beside it). It can open websites, YouTube, Google, Steam, Roblox, Spotify, Telegram and Discord by voice. Needs your own Gemini API key: Settings → AI agents (or the GEMINI_API_KEY variable); its loudness is set there too.
- **Karaoke, redone**: the line being sung is shown whole and the island springs to its width the moment it changes (before, the line was cut to fit the island). Light runs across the words as they are sung, with the album's colour on its leading edge; a new line springs up from below while the old one lifts off.
- **More to make your own** (Settings → Layout): corner rounding from a pill to nearly square, see-through when idle (the folded island fades while the cursor is away and comes back as it comes near), the shadow on or off, a choice of font, a 12-hour clock and seconds, the delay before the island opens on hover, and the timer / reminder sound on or off.
- **22 new characters**: puppy, fox, panda, bear, frog, penguin, chick, piggy, koala, mouse, bee, octopus, mushroom, cactus, alien, bat, moon, sun, flame, droplet, heart and pumpkin — each watches the cursor, dances to the music and falls asleep like the first ones. And **"No character"**: the pill is just the clock.
- **A Discord call can be hidden**: Settings → Behavior → "Show a Discord call on the island". Off: it shows neither beside the island nor inside the pill.
- **A softer pull towards the cursor**: the point of the island nearest to the cursor reaches out first, and the rest of the island follows it a moment later, content and edges included. Before, the top and the far side stayed nailed in place, and with the liquid glass theme the rim stayed a plain pill while the body moved.
- **Fixed: FPS and load in games never appeared.** Since 1.6 the "FPS and load in games" switch turned off "hide in full screen", and the game was then never noticed. Now either switch notices a game.
- **Fixed: the Discord call island blinked** while the main island opened on a wide page (Settings). It now stays, or hides once when there is no room and comes back when the island folds.
- **Fixed: no more "fps: Value does not fall within the expected range" in the log** every time a game lost the front; if the FPS reading really stops, the helper's numbers are used.
- **Less to freeze on**: the Downloads folder and the Discord call check are read in the background, never on the interface thread. If the interface still stops answering for a few seconds, the log now says what it was doing.
- **Safer FPS helper**: the administrator helper refuses to write through a link placed in its folder.
- **Security hardening**: the updater refuses an installer that has no published checksum (before, it skipped the check); steps that run as administrator start Windows' own PowerShell by its full path; uninstalling leaves folders in place if their path could be misread by the command line.

### По-русски
- Голосовой ассистент (Gemini Live): живой голосовой диалог с вкладки «Чат» (кнопка «Голос»; голос выбирается в меню рядом). По голосу открывает сайты, YouTube, Google, Steam, Roblox, Spotify, Telegram и Discord. Нужен свой API-ключ Gemini: Настройки → ИИ-агенты (или переменная GEMINI_API_KEY); там же громкость.
- Караоке заново: строка показывается целиком, а остров пружиной подстраивается под её ширину в момент смены (раньше строка обрезалась под остров). По словам бежит свет в такт пению, с цветом обложки на переднем крае; новая строка выпрыгивает снизу, старая уходит вверх.
- Больше настроек под себя (Настройки → Раскладка): скругление углов от пилюли до почти квадрата, прозрачность в покое (свёрнутый остров бледнеет, пока курсор далеко, и возвращается, когда он рядом), тень вкл/выкл, выбор шрифта, 12-часовой формат и секунды, задержка раскрытия при наведении, звук таймера и напоминаний вкл/выкл.
- 22 новых персонажа: пёсик, лиса, панда, мишка, лягушка, пингвин, цыплёнок, хрюша, коала, мышка, пчёлка, осьминог, грибочек, кактус, пришелец, летучая мышь, луна, солнышко, огонёк, капелька, сердечко и тыква — каждый следит за курсором, танцует под музыку и засыпает, как первые. И «Без персонажа»: в пилюле остаются только часы.
- Звонок Discord можно скрыть: Настройки → Поведение → «Показывать звонок Discord на острове». Если выключить, звонок не показывается ни рядом с островом, ни в пилюле.
- Мягче тянется к курсору: ближайшая к курсору точка острова тянется первой, а остальной остров идёт за ней чуть позже — вместе с содержимым и краями. Раньше верх и дальний бок стояли на месте, а в теме «Жидкое стекло» кромка оставалась ровной пилюлей, пока тело двигалось.
- Исправлено: FPS и нагрузка в играх не показывались. С версии 1.6 переключатель «FPS и нагрузка в играх» выключал «прятать в полноэкранном режиме», и игра после этого не замечалась. Теперь игру замечает любой из двух переключателей.
- Исправлено: островок звонка Discord мигал, пока основной остров раскрывался на широкой странице (Настройки). Теперь он остаётся на месте либо один раз прячется, если места нет, и возвращается, когда остров сворачивается.
- Исправлено: в журнале больше нет «fps: Value does not fall within the expected range» при каждом выходе из игры; если счётчик FPS действительно остановился, берутся числа помощника.
- Меньше поводов зависнуть: папка «Загрузки» и проверка звонка Discord читаются в фоне, а не в потоке интерфейса. Если интерфейс всё же перестанет отвечать на несколько секунд, в журнале будет записано, чем он был занят.
- Безопаснее помощник FPS: помощник с правами администратора отказывается писать через ссылку, подложенную в его папку.
- Безопасность: обновление отказывается запускать установщик без опубликованной контрольной суммы (раньше проверка пропускалась); шаги с правами администратора запускают системный PowerShell по полному пути; удаление не трогает папки, если их путь может быть неверно прочитан командной строкой.
- Размер острова руками: правый клик по острову → «Изменить размер…» (или Настройки → Раскладка). Тяните свёрнутый остров за правый край — шире, за нижний — крупнее; «Сбросить» возвращает как было.
- Своя раскладка: Настройки → Раскладка — перетащите вкладки и кнопки Главной в свой порядок, нажмите, чтобы скрыть или вернуть; выберите, что пилюля показывает в центре (время, время и дата, дата) и справа (погода, батарея, ничего).
- Громкость программ: на вкладке «Система» — ползунок и кнопка «без звука» для каждой программы, которая издаёт звук.
- Первый запуск: три коротких шага — выбрать вид, что показывать на острове, как им пользоваться. Тем, кто уже пользуется Atoll, они не показываются.
- Страница «Проверка»: Настройки → Проверка простыми словами говорит, что работает, что нет и почему (сообщения, музыка, погода, FPS, стекло, автозапуск, обновления, календарь), с кнопкой «исправить» там, где это возможно, и «Скопировать отчёт», если нужна помощь.
- Сообщения без центра уведомлений: если Windows не хранит уведомления (центр отключён или нет доступа), остров всё равно скажет «новое сообщение» — по счётчику непрочитанных в заголовке окна мессенджера. Без текста: для текста нужен центр уведомлений.
- Громкость и яркость: пока они меняются, рядом с островом показывается уровень (яркость — на ноутбуках). Переключатель: Настройки → Поведение.
- Долгие задачи других программ: копирование в Проводнике, распаковка в 7-Zip и WinRAR, кодировщики и другие программы, которые пишут проценты в заголовке окна, видны в пилюле с кольцом, а по завершении — «Готово».
- Звонок из календаря: событие со ссылкой Zoom, Meet, Teams, Телемост… показывает её за 10 минут и в начале — один клик по уведомлению открывает звонок.
- Стекло при записи экрана: матовое и жидкое стекло теперь работают и тогда, когда остров не скрыт от скриншотов и записи (в том числе пока работает запись NVIDIA).
- Своя тема: Настройки → Внешний вид → Своя тема — цвет острова, акцент, сцена; сохраняется рядом со встроенными. Тема передаётся одной строкой текста: правый клик по своей теме — скопировать код, вставьте код — добавится тема.
- Переход на монитор, где курсор (по умолчанию выключено): Настройки → Поведение. На экранах с разным масштабом пока не проверено.
- Что нового: после обновления уведомление открывает список изменений этой версии, рядом кнопка Telegram-канала. Кнопка есть и возле «Обновлений».

## 1.7.1 — 2026-11-15

- **Liquid glass theme** (Settings → Appearance → Themes, first in the list): the island is clear frosted glass over what's really behind it, and near its edge the glass works like a lens — the picture under it curls over the rounded rim, with a thin colour fringe (red bends a little more than blue) and a light rim on top. Glass tiles inside. Choosing the theme turns frosted glass on.
- **No grey flash when the island opens** with frosted glass: the backdrop for the open size is taken before the island moves (when the cursor reaches it), so the glass stays see-through from the first frame instead of turning solid for a moment.

### По-русски
- Тема «Жидкое стекло»: прозрачное матовое стекло над тем, что за островом, у краёв подворачивает картинку как линза, с тонкой радужной каймой.
- При открытии острова со стеклом больше нет серой вспышки.

## 1.7.0 — 2026-11-14

### Seasons
- **Four animated season themes** (Settings → Appearance → Themes): spring flowers along the bottom and drifting petals; a summer beach with waves, a low sun and an umbrella the wind blows away now and then; autumn leaves falling and settling, warm light and a steaming cup; a cosy winter window with snow outside and a flickering candle. Kept to the edges so the text stays readable, quieter in the folded pill, about 0.3 % CPU, a still picture with light graphics.

### Smart island
- **Opens on what matters now**: a running timer, a Discord call, something you just copied, the music — or the tab you usually open at this time of day (it learns this on its own; the counts stay on this PC; *Forget habits* resets them).
- **Keeps out of the way while you type**: it doesn't pop open under a resting cursor, and messenger notices wait for a pause.
- **Low battery** (laptop, 20 % or less, not charging): light graphics turn on by themselves until you plug in.

### Island
- **Discord call as its own little island** to the right of the main one: who's talking, the call's length, a microphone button; a click brings Discord forward. The main island keeps the music or the time. Can be switched back in Settings → Behavior.
- **Dragging follows the cursor directly**: the island sits where the cursor is each frame instead of trailing it on a spring (about 3× less lag; the throw after letting go stays soft).

### По-русски
- Четыре анимированные темы-сезона: весна, лето, осень, зима.
- Умный остров: открывается на важном сейчас или на привычной вкладке, не мешает, пока печатаете, бережёт батарею.
- Звонок Discord — отдельным островком справа.
- Перетаскивание без отставания от курсора.

## 1.6.1 — 2026-11-14

- **FPS in games without signing out**: one "Yes" in the Windows prompt and FPS shows at once. Until the next sign-in a small helper (running as administrator, ending with Atoll) measures it; after that Atoll reads it by itself.
- **Weather without a VPN**: when Open-Meteo can't be reached (some providers in Russia), the weather comes from MET Norway; towns Open-Meteo doesn't know are found in OpenStreetMap.
- **Caps Lock and layout** notices are a small pill next to the island (under it when open) — the open island no longer folds.
- **NVIDIA recording**: while NVIDIA's recorder (ShadowPlay / NVIDIA app overlay) runs, the island stops hiding from screen capture, so it no longer says "Atoll prevents desktop recording". The glass turns solid meanwhile. A choice made in Settings still wins.
- **Messenger notifications**: Settings explain why messages may not appear — most often the Windows notification center is turned off by a "tweak" tool, so Windows keeps no notifications at all; or Telegram uses its own windows instead of system notifications.
- **Smoothness**: Windows 11 no longer runs the island in "efficiency mode" (slower CPU and timers for background apps, mostly on laptops). New *Settings → Behavior → Copy smoothness report* with the real frame times, graphics cards, screens and power, to send if the island stutters.

### По-русски
- FPS в играх без выхода из Windows: одно «Да» — и FPS сразу в пилюле.
- Погода без VPN: запасной сервис MET Norway и поиск городов через OpenStreetMap.
- Caps Lock и раскладка — плашкой рядом с островом, открытый остров не сворачивается.
- Запись NVIDIA больше не пишет «Atoll препятствует записи рабочего стола».
- Настройки подсказывают, почему не приходят уведомления (часто центр уведомлений отключён «твикером»).
- Atoll не попадает под энергосбережение Windows 11; кнопка «Скопировать отчёт о плавности».

## 1.6.0 — 2026-11-14

### Island
- **Island size** (Settings → Appearance): 80–130 %. The whole island, its shadow and window scale together.
- **Lock in place** (Settings → Behavior): the island can't be dragged or swiped away by accident.
- **Hide over chosen apps**: pick programs (a windowed game, a video-call app…) and the island hides while they are in front, like over a full-screen game.
- **Show in screenshots or not**: a switch to keep the island out of screenshots, recordings and screen sharing (on by default, as before) or let it show. With it shown, the frosted glass turns solid, otherwise the island would photograph itself.
- **Caps Lock and keyboard layout**: a short notice on the island when Caps Lock turns on or off and when the input language changes (each can be turned off).
- "Hide in games and fullscreen" and "Show FPS in games" now exclude each other: turning one on turns the other off.

### Tools
- **Notes**: pasting a long, multi-line text keeps all of it (before, only the first line was kept). Enter saves, Shift+Enter starts a new line; a click opens a long note in full; copy and delete buttons on each note.
- **Larger chat**: a button in the chat header gives sign-in pages more room, so captchas (Qwen, Grok…) are no longer cut off by the island's edge.
- **VPN tile**: without a Windows VPN profile it opens your VPN app instead (Happ, Hiddify, v2rayN, AmneziaVPN, Outline, WireGuard, NekoRay and others), found by its Start-menu shortcut.

### По-русски
- Размер острова (80–130 %), «Закрепить на месте», скрытие острова поверх выбранных программ, переключатель «Скрывать на скриншотах и демонстрации экрана».
- Уведомления о Caps Lock и смене раскладки.
- «Прятать в играх» и «FPS в играх» теперь взаимоисключающие.
- Заметки: длинный текст вставляется целиком, Shift+Enter — новая строка, кнопки «Скопировать» и «Удалить».
- Кнопка «Больше места» в чате — капча Qwen и других больше не обрезается.
- Плитка VPN открывает ваше VPN-приложение (Happ, Hiddify, v2rayN, Amnezia…), если VPN-профиля Windows нет.

## 1.5.1 — 2026-11-14

- Opening the island no longer shows the window behind it through the island for half a second. With frosted glass on, the island is see-through over a blurred picture of the screen. That picture was still small while the island opened, so a web page or chat text showed through sharply. Now the island stays solid until a fresh picture covers it; the same applies while dragging.
- "See-through bottom" now only applies over the frosted glass or your photo. Before, with glass off or with light graphics, the bottom of the island showed the windows behind it sharply.

### По-русски
- При открытии острова на полсекунды больше не просвечивает текст окна позади (страница, чат): остров непрозрачный, пока не готов свежий размытый снимок под стеклом. То же при перетаскивании.

## 1.5.0 — 2026-11-14

### Smoother
- Opening and closing run at a steady 60 fps: the window grows before the island moves (when the cursor reaches it) instead of mid-animation, the frosted glass never grabs the screen during an animation, and the sound level is read once per frame instead of many times.
- Dragging the island follows the mouse closely: one window move per frame instead of two, no lag.
- **Light graphics** for weak PCs (Settings → Behavior): no glass, glow or effects. Turns on by itself when the graphics card isn't fully accelerated, there are 4 threads or fewer, or animations keep coming late.

### Music
- A wave under the track that moves with the sound.
- **Repeat** for any player: players that allow it get it directly; for Spotify, Yandex Music and others Atoll repeats the track itself.
- **♥ Favourites**: like a track, see your list next to the lyrics, click to copy its name.
- **Yandex Music** app is recognised even when it doesn't report to Windows.

### Island
- **Several activities at once** (a Discord call, music, a timer, a download…): the mouse wheel over the pill switches between them; dots show how many there are.
- **Shortcut to open the island**: Ctrl+Alt+O by default (or Ctrl+Alt+A, Alt+Q, Ctrl+Shift+Space). Again, Esc or a click elsewhere folds it.
- **Themes**: 12 ready-made looks (colour, accent, glow), an online theme gallery (colours only, kept in this repository: `themes/themes.json`) and **your own photo** as the island's background.

### AI
- **Codex (OpenAI)**: permission requests and "done" from Codex CLI on the island, like Claude Code (Settings → AI agents → Connect; approve once with `/hooks` in Codex).
- The chat has **9 assistants**: ChatGPT, Claude, Gemini, DeepSeek, Grok, Perplexity, Copilot, Le Chat and Qwen.

### Safer
- Passwords copied from password managers (KeePass, Bitwarden, 1Password, Windows) never enter the clipboard history.
- The embedded chat can't download programs or scripts and doesn't offer to save passwords.

### Live waves
- Buttons work again with **Live waves** on: pressing squeezed the island towards its top, so a button low in the open island slid out from under the cursor and the click was lost. Only the folded pill squeezes now, and never under a button.
- A **wave strength** slider (Settings → Appearance).

### Also
- A button to the Atoll channel on Telegram (bottom of Settings).

### По-русски
- **Плавнее**: открытие и закрытие идут ровно в 60 кадров, перетаскивание острова больше не дёргается, для слабых ПК есть облегчённая графика (включается сама, если анимации тормозят).
- **Музыка**: волна под треком, повтор в любом плеере, ♥ избранное, поддержка приложения Яндекс Музыка.
- **Несколько активностей**: звонок в Discord, музыка, таймер — переключайте колесом мыши над пилюлей.
- **Ctrl+Alt+O** открывает остров. **Темы**: 12 готовых, галерея из интернета и своё фото.
- **Codex** на острове, **9 нейросетей** в чате.
- **Безопаснее**: пароли из менеджеров паролей не попадают в историю буфера, чат не скачивает программы.
- **Живые волны**: кнопки снова нажимаются, появился ползунок силы волн.
- Кнопка Telegram-канала в настройках.

## 1.4.1 — 2026-11-13

- **Much lighter**: the idle island now uses about a quarter of the CPU it did (measured: ~28 % of one core → ~7 %).
  - The window is only as tall as the folded pill, so Windows copies far fewer pixels on each frame.
  - The glow animates at 12 frames a second instead of 60, and pauses in games, full-screen apps and when the island is hidden.
  - The frosted glass captures only the area behind the island, at a quarter of the resolution, into one reused image, and only when the background changes.
  - The shadow is a cached layer: the character and the clock no longer force the whole island to be blurred again.
  - In games, GPU load is read with one query a second instead of hundreds.
  - A calm character redraws 15 times a second (8 when asleep) instead of 30.
  - The built-in chat browser closes after 10 minutes unused and frees its memory; your login stays.
- **Microsoft Store version** (coming soon): installs without the blue "Windows protected your PC" warning; it updates through the Store and starts with Windows through the Store's own startup setting.
- Privacy policy: [PRIVACY.md](PRIVACY.md).

### По-русски
- **Заметно легче**: в простое остров нагружает процессор примерно в 4 раза меньше (было ~28 % одного ядра, стало ~7 %). Свечение не работает поверх игр, стекло и тень больше не перерисовываются без нужды, чат освобождает память, если им не пользоваться.
- **Версия для Microsoft Store** (скоро): ставится без синего предупреждения Windows.

## 1.4.0 — 2026-11-13

- **Apps on Home**: a row of your favourite apps at the bottom of the open island. Press **+** and type a name to find any program, including Microsoft Store apps (Calculator, Spotify…). One click opens it; a dot shows what is running; right-click to open its folder or remove it.
- **Control center** (System page): Wi‑Fi, Bluetooth, airplane mode and VPN toggles, battery, and Lock / Sleep / Restart / Shut down (restart and shut down ask first).
- **Clean desktop**: one toggle hides the desktop icons and brings them back. The taskbar stays as it is.
- **FPS in games**: in game mode the pill shows the frame rate of the game in front, plus CPU and GPU load, and it now takes priority over other activities. FPS is measured like PresentMon (DirectX 9–12 and most Vulkan games). If Windows doesn't allow it yet, Settings has an **Allow** button (one confirmation, then sign out and back in). Games in *exclusive* full screen can't show any overlay; use borderless window.
- **Click outside to close**: clicking anywhere outside the open island folds it back.

### По-русски
- **Приложения на главной**: строка любимых программ внизу острова. Кнопка **+** и поиск по названию, включая приложения из Microsoft Store; запуск в один клик, точка у запущенных.
- **Пункт управления** (страница «Система»): Wi‑Fi, Bluetooth, режим «в самолёте», VPN, батарея, блокировка, сон, перезагрузка и выключение.
- **Чистый рабочий стол**: одной кнопкой прячет значки на рабочем столе; панель задач не трогается.
- **FPS в играх**: в игровом режиме пилюля показывает FPS и нагрузку CPU/GPU, и эта строка теперь важнее других событий.
- **Остров закрывается**, если кликнуть в любом месте вне его.

## 1.3.0 — 2026-11-12

- **Automatic updates**: Atoll checks GitHub shortly after start and every 6 hours. When a new version is out, the island tells you; one click downloads the installer (verified against GitHub's SHA-256 digest), updates in place and starts again. Settings → Behavior → Updates has "Check now" and an on/off switch. Portable copies open the release page instead.
- **New name: Atoll** (an atoll is a ring-shaped island). "Dynamic Island" is Apple's name; the app now has its own.
- **New minimal logo**: a white ring-shaped pill with one warm dot on a graphite tile — in the window, taskbar, tray, installer and Start menu.
- The installer is now `Atoll-…-setup.exe`. Installing over 1.2.x keeps all settings and replaces the old "Dynamic Island" shortcuts. Existing screenshot and recording folders keep their names; new users get `Pictures\Atoll` and `Videos\Atoll`.

### По-русски
- **Автообновление**: Atoll сам проверяет новые версии; при выходе обновления остров покажет уведомление, и в один клик скачает проверенный установщик, обновится и перезапустится. «Настройки → Поведение → Обновления».
- **Новое имя — Atoll** (атолл — кольцевой остров) и **новый минималистичный логотип**: белое кольцо-пилюля с тёплой точкой.
- Установщик теперь `Atoll-…-setup.exe`; обновление поверх 1.2.x сохраняет все настройки.

## 1.2.1 — 2026-11-12

- **Installer**: `DynamicIsland-1.2.1-setup.exe` installs per user (no admin rights) with a Start-menu entry, optional desktop icon and autostart, in 6 languages, and shows up in Windows "Installed apps".
- **Quick uninstall**: Settings → Behavior → *Uninstall Dynamic Island* (or Windows Settings → Apps). Removes the app, autostart and Claude Code hooks, and asks about deleting settings, notes and chat logins. Works for the portable zip too.
- **Language list** is a proper drop-down that opens inside the island; switching relaunches reliably.
- **Align to center** button (Settings, right-click menu, tray, command bar).

### По-русски
- **Установщик** без прав администратора: ярлык в «Пуске», автозапуск, запись в «Приложениях» Windows.
- **Быстрое удаление**: «Настройки → Поведение → Удалить Dynamic Island» — убирает программу, автозапуск и хуки, спрашивает про личные данные.
- Новый выпадающий список языков и кнопка «Выровнять по центру».

## 1.2.0 — 2026-11-12

### Languages
- The whole interface is translated into **English, Russian, Ukrainian, Spanish, German, Portuguese (Brazil) and Chinese (Simplified)**: pages, settings, notifications, tray menu, weather, timers, the screenshot editor.
- The language follows Windows by default; change it in **Settings → Behavior → Language** (the app restarts in a second).
- Dates and numbers use the chosen language; weather place names come in it too.
- Quick reminders and the command bar understand "tomorrow / in 20 min" in every language ("завтра", "tomorrow", "mañana", "morgen", "amanhã", "明天"…).
- "Translate" goes to your interface language by default.
- For contributors: strings live in `tools/i18n/strings*.tsv`; `python tools/i18n/extract.py && python tools/i18n/build.py` refreshes `Assets/lang/*.json` and lists anything untranslated. Adding a language = adding a column.

### Look
- **New app icon** (window, taskbar and tray), drawn in code so it is sharp at every size.

### For video makers
- `--brand <folder>` renders the icon at every size and an animated intro / outro.
- `--promo`, `--review` and `--live-demo` film the island on demo data for promo videos (see `tools/`).
- `--lang <code>` previews another language without changing your setting.

### По-русски
- Интерфейс переведён на **английский, русский, украинский, испанский, немецкий, португальский и китайский**. Язык выбирается автоматически по Windows или в «Настройки → Поведение → Язык».
- Даты, числа и быстрые напоминания работают на любом языке.
- Новая иконка приложения.
- Инструменты для съёмки промо-роликов и скриншотов.

## 1.1.0 — 2026-11-12

### Characters
- **15 characters** to choose from: Eyes, Cat, Ghost, Robot, Fish, Planet, Slime, Pulse, Bunny, Owl, Dino, Star, Cloud, **Claude** and **Claude Code**.
- Characters now live **in the open menu too** (in the header) and react to what you do: hop on button presses and page switches, cheer when you switch something on, type along while you type, greet you when the menu opens.
- **Easter egg:** click a character and it shows one of **7 emotions** (love, anger, surprise, sadness, dizziness, laughter, cool), each with its own eyes, motion and effects.
- **Claude** — the orange starburst: no face, never spins; the rounded rays stretch and pull back in a travelling wave and it swells in on mood changes, like the logo animation.
- **Claude Code** — the pixel mascot, drawn after the official sticker (wide body, arms halfway up, two pairs of legs, square eyes). It greets you with a wink and a wave; when you write in the Chat page it hops onto the chat window, turns sideways, sets down a laptop, opens it and types; when you stop, it closes the lid, puts it away and turns back.
- **Hand-drawn mode**: characters animate on twos (12 fps) with a trembling ink outline, like frame-by-frame animation.
- The Claude characters' **orange glow can be switched off**.

### Look and feel
- The island **reaches for the cursor with its whole body** (a smooth field, not a single bump).
- Opening uses a soft **blur reveal**, a split-second **colour separation** and a gentle **spring hop**.
- **Frosted glass** with adjustable tint, a see-through lower half, and an idle **shimmering glow** from the bottom edge (Aurora, Sunset, Ocean, Neon, Frost).
- **Docked mode**: the island grows out of the top edge of the screen.
- **Page dots** in the header with smooth, staggered icons on hover.
- Redesigned buttons (several distinct button kinds instead of one), a simpler settings page with a sidebar.

### New features
- **Command bar** (`Alt+Space`, or `Ctrl+Alt+Space` if another launcher owns it): apps, websites, web search, island actions.
- **Shelf** for files dropped on the island and **text tools**: fix text typed in the wrong keyboard layout, change case, transliterate, clean up.

### Fixes
- The weather city and chat logins (Claude / Gemini / DeepSeek) are **no longer lost after a reboot**: settings are saved atomically and the embedded browser shuts down cleanly so cookies reach the disk.
- Discord no longer shows "in a channel" when you aren't in one.
- Translation picks the direction automatically (Russian ↔ English) instead of translating Russian into Russian.
- The frosted glass no longer turns opaque a second after opening.

### Security
- The local **Claude Code bridge** now requires a per-user **secret token**, rejects requests from web browsers (any `Origin` / `Referer`), accepts only JSON up to 1 MB and limits how many permission questions can wait at once. Before, any web page could post fake notifications or permission prompts to it.
- **Links are opened only if they are http/https.** Text from QR codes, screenshots, the command bar or chat pages can no longer start programs or custom protocol handlers.
- The embedded chat **cannot navigate to non-web schemes**, sign-in pop-ups are matched by exact host (not by a substring of the URL), and only the chat sites can talk to the island.
- See [SECURITY.md](SECURITY.md).

### По-русски
- **15 персонажей**, включая **Claude** и **Claude Code**; они живут и в пилюле, и в шапке открытого меню и реагируют на нажатия, смену страниц, переключатели и набор текста.
- **Пасхалка:** клик по персонажу — одна из **7 эмоций** (влюблённость, злость, удивление, грусть, головокружение, смех, крутые очки).
- **Claude Code** нарисован по официальному стикеру; в чате открывает ноутбук и печатает. **Claude** — «искра» с лучами-волной.
- **Рисованный стиль** (покадрово, 12 кадров/с, дрожащий контур); оранжевую подсветку Claude можно выключить.
- Остров **тянется к курсору всем телом**, открывается с размытием, цветовым расслоением и пружинкой.
- **Матовое стекло** с оттенком, полупрозрачный низ, **переливающаяся подсветка** в покое, режим **«У края»**, точки страниц, новые кнопки, упрощённые настройки.
- **Командная строка**, **полка** файлов и **инструменты текста**.
- Исправлено: сброс города и входа в нейросети после перезагрузки, ложный «в канале» Discord, перевод русского на русский, пропадающее стекло.
- **Безопасность:** мост Claude Code с секретным ключом и защитой от веб-страниц, ссылки только http/https, чат не может запускать программы.

## 1.0.0

First public release: compact and expanded island, music with lyrics, weather, chat, timer, clipboard, notes, calendar, system page, screenshots with OCR / translation / QR, screen recording, file drop actions, Claude Code permission requests.
