# Third-Party Notices

LeFleur Island is distributed as a combined work under the **GNU General Public License v3.0 or later (`GPL-3.0-or-later`)** — see [LICENSE](LICENSE).

## Upstream Project

- **Atoll / Dynamic Island for Windows** (`https://github.com/Fuwni/dynamic-island-windows`)
  - Copyright (c) 2026 `mykolaichechelnytskyi`
  - Original upstream code remains licensed under the **MIT License** — full verbatim notice preserved in [LICENSE-UPSTREAM-MIT](LICENSE-UPSTREAM-MIT).

## NuGet Dependencies

| Package | Version | License |
| --- | --- | --- |
| `Microsoft.Diagnostics.Tracing.TraceEvent` | `4.0.0` | MIT |
| `NAudio.Wasapi` | `3.3.0` | MIT |
| `NAudio.WinMM` | `3.3.0` | MIT |
| `ScreenRecorderLib` | `7.0.1` | MIT |
| `ZXing.Net` | `0.16.11` | Apache-2.0 *(compatible with GPL-3.0)* |
| `Microsoft.Web.WebView2` | `1.0.4314.35` | Microsoft WebView2 SDK License (`LICENSE.txt` distributed with the package) |

> **System library / runtime note:** LeFleur Island invokes the **Microsoft Edge WebView2 Runtime** (a separate system component distributed by Microsoft). Under Section 1 of GPL-3.0, the WebView2 Runtime is treated as a System Library / separately distributed runtime rather than part of the GPL-licensed source code.

## Optional On-Demand Ambient Audio

When the user explicitly clicks **Download sounds** inside the Ambient Mixer, audio loops are downloaded directly into `%APPDATA%\DynamicIsland\ambient\` (not bundled inside the installer):

- **Moodist** (`https://github.com/remvze/moodist`) — Copyright (c) 2023 MAZE, **MIT License**.
