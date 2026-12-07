# SnipForge 2.3.1 candidate test results

Built the x64 app and unsigned setup with the existing .NET Framework compiler. Both report file version `2.3.1.0`. The app embedded in setup matches the standalone EXE by SHA-256.

| Check | Result |
| --- | --- |
| Built app `--self-test` and `--studio-test` | Both returned 0. Covered preferences, encoders, annotation rendering, opaque redaction, crop and scrolling alignment. |
| `InterfaceSmoke.exe` | Passed with real WinForms controls. Checked the shipped logo, exact single-line text bounds for all nine sidebar labels, compact and comfortable layouts, Forest and Charcoal canvas shades, focus order, scrolling down to Appearance and back to Region, Space selecting Crop, canvas and history layout, and synthetic capture history saving and selection. |
| `EditorSmoke.exe` | Passed layout, tool selection, numbered annotations, crop handles, proportional resize, undo, rotations and flips. |
| `CandidateSmoke.exe` | Passed annotation movement, sampling, overlap and bounds, crop after movement, undo and redo, PNG export, injected clipboard payload, and history deletion including confirmation and restart. |
| `RecordingBarSmoke.exe` | Passed in a separate run with the existing Windows FFmpeg and synthetic input. Verified the recording indicator, timer, Stop button, hotkey stop, cleanup, and FFprobe validation of MP4 and GIF. No real desktop was recorded. |

The fixture rendered the actual WinForms controls at **96 DPI (100%)**, using **1230 × 800** and **900 × 660** client areas. The **125%** and **150%** checks used WinForms control scaling and enlarged sidebar fonts at both sizes. They did not exercise Windows DPI changes or per-monitor transitions. Custom paint uses Windows system colors in high contrast. System high contrast and assistive technology were not exercised live. The native Save image dialog, live capture and installer execution were outside this run.

## Visual proof

- Normal window with Scrolling capture focused. [Before](proof/before-normal.png) · [After](proof/after-normal.png)
- Minimum window with Delayed capture focused and Crop selected in the updated editor. [Before](proof/before-minimum.png) · [After](proof/after-minimum.png)
- Empty canvas with synthetic history entries. [After](proof/after-empty.png)

All images came from `DrawToBitmap` on isolated fixture windows. The sample graphics and history were synthetic. The runs used checkout-local disposable data. The installed 2.3.0 app, shortcut, preferences and history were left alone.
