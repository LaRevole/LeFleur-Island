# Third-Party Notices

LeFleur Island is distributed as a combined work under the **GNU General Public License v3.0 or later (`GPL-3.0-or-later`)** — see [LICENSE](LICENSE).

## Upstream Project

- **Atoll / Dynamic Island for Windows** (`https://github.com/Fuwni/dynamic-island-windows`)
  - Copyright (c) 2026 `mykolaichechelnytskyi`
  - Original upstream code remains licensed under the **MIT License** — full verbatim notice preserved in [LICENSE-UPSTREAM-MIT](LICENSE-UPSTREAM-MIT).

## NuGet Dependencies

| Package | Version | License |
| --- | --- | --- |
| `Microsoft.Data.Sqlite` | `11.0.1` | MIT |
| `Microsoft.Diagnostics.Tracing.TraceEvent` | `4.0.0` | MIT |
| `Microsoft.ML.OnnxRuntime` | `1.32.0` | MIT |
| `NAudio.Wasapi` | `3.3.0` | MIT |
| `NAudio.WinMM` | `3.3.0` | MIT |
| `ScreenRecorderLib` | `7.0.1` | MIT |
| `ZXing.Net` | `0.16.11` | Apache-2.0 *(compatible with GPL-3.0)* |
| `Microsoft.Web.WebView2` | `1.0.4314.35` | Microsoft WebView2 SDK License (`LICENSE.txt` distributed with the package) |

> **System library / runtime note:** LeFleur Island invokes the **Microsoft Edge WebView2 Runtime** (a separate system component distributed by Microsoft). Under Section 1 of GPL-3.0, the WebView2 Runtime is treated as a System Library / separately distributed runtime rather than part of the GPL-licensed source code.

## Optional On-Demand Ambient Audio

When the user explicitly clicks **Download sounds** inside the Ambient Mixer, audio loops are downloaded directly into `%APPDATA%\DynamicIsland\ambient\` (not bundled inside the installer):

- **Moodist** (`https://github.com/remvze/moodist`) — Copyright (c) 2023 MAZE, **MIT License**.

## Optional Offline Voice Control & Denoiser Assets

These files are **not bundled** in the installer; users can open their official pages via the download buttons in **Settings → AI Agents**:

- **TinyASR model (`en-ru-uk.tzf`)** — `https://huggingface.co/TelegramMessenger/TinyASR/tree/main/models`
- **TinyASR runtime (`tinyasr.dll`)** — `https://github.com/dkaraush/tinyasr`
- **Silero VAD (`silero_vad.onnx`)** — `https://github.com/snakers4/silero-vad/tree/master/src/silero_vad/data` (**MIT License**)
- **DPDFNet speech enhancer (`baseline.onnx` / `dpdfnet2.onnx`)** — `https://huggingface.co/Ceva-IP/DPDFNet/tree/main/onnx`

## Optional Online Services (IP & Flag Images)

Only used when the **Country flag (IP / VPN)** indicator is enabled in Settings (zero network requests when disabled):

- **IP geolocation:** `https://ipwho.is/` (primary) and `https://ipapi.co/json/` (fallback), cached for 5 minutes and refreshed on click or VPN toggle.
- **Flag PNG images:** `https://flagcdn.com/w40/{code}.png` (public-domain country flag assets served by Flagpedia/FlagCDN), cached locally in `%APPDATA%\DynamicIsland\flags\`.
