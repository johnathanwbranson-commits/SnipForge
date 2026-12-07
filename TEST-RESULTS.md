# SnipForge 2.4.0 candidate verification

Both x64 executables built using the existing Windows .NET Framework compiler. File version is `2.4.0.0` for both. The candidate installer is unsigned.

| Artifact | SHA-256 |
| --- | --- |
| `SnipForge.exe` and the same app embedded in setup | `FC9AF27826DE6FC4FE654BB84F724F5DCFFF23C63521A25853338D4C57FE10A6` |
| `SnipForge-Setup.exe` | `A48E6E43113ACEB5CFC26A8D55C9729C08B53BF5CA6FBB454A79F49FE0C041F4` |

| Check | Result |
| --- | --- |
| `GuideSmoke.exe` | Exit 0. Focused the real history Guide button and opened its modal dialog with Space. Verified multi-selection, unfiltered history, snip and page previews, both reorder actions, removal, multiline caption focus and Tab, and an empty history. The test submitted a checkout-local path through the native Save dialog. It compared fixture history files, sidecars, and settings byte for byte. |
| PDF verification | Verified two US Letter pages, page-tree order, cross-reference offsets, title and caption placement, 144 DPI page images, and landscape and portrait aspect ratios. Windows' PDF renderer independently opened both pages at 816 ? 1056 device-independent pixels. Visual inspection confirmed the step order, both captions, and the Japanese and accented Latin glyphs. |
| Failure cases | Skipped a corrupt file, a GIF named `.png`, and an animated PNG marker in a PNG fixture. Export rejected a missing file, an oversized guide and caption overflow. A failed later page preserved an existing PDF and removed the partial file. Tested successful replacement and rejection of a destination inside capture history. |
| Built app `--self-test` and `--studio-test` | Both exited 0. Desktop capture mode was excluded. |
| `InterfaceSmoke.exe after` | Exit 0 at normal and minimum sizes at 96 DPI. The separate 125% and 150% layout checks used simulated scaling. |
| `EditorSmoke.exe` and `CandidateSmoke.exe` | Both exited 0 using disposable fixtures. Covered editing, image export, injected clipboard and history deletion. |

[View the synthetic Guide dialog](docs/images/guide-dialog.png). The image came from `DrawToBitmap` on the dialog itself.

The first cut uses raster PDF pages, so title and caption text cannot be selected or read by a PDF screen reader. Guide drafts and clickable image callouts are outside this cut. This run did not cover installer execution, recording, assistive technology, live high contrast, or actual per-monitor DPI transitions.

### Reproduce the guide smoke test

Run from this checkout on an interactive Windows session after building the candidate.

```powershell
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /platform:x64 /win32manifest:app.manifest /win32icon:SnipForge.ico /main:GuideSmoke /out:GuideSmoke.exe SnipForge.cs Studio.cs Media.cs Design.cs Editor.cs Annotations.cs RecordingBar.cs GuideDialog.cs GuidePdf.cs GuideSmoke.cs
.\GuideSmoke.exe
```

The optional first and second arguments save a dialog PNG and synthetic PDF, respectively.

## Previous release (2.3.1)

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

- [Normal window](docs/images/editor.png) with Scrolling capture focused.
- [Compact window](docs/images/crop.png) with Crop selected.

All images came from `DrawToBitmap` on isolated fixture windows. The sample graphics and history were synthetic. The runs used checkout-local disposable data. The installed 2.3.0 app, shortcut, preferences and history were left alone.
