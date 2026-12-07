# SnipForge 2.3.0 candidate test results

Built the x64 app and unsigned setup EXE with `Build.ps1` and the existing Windows .NET Framework compiler. Both report file version `2.3.0.0`. The app embedded in setup matches the standalone EXE by SHA-256.

| Check | Result |
| --- | --- |
| Built app `--self-test` and `--studio-test` | Passed. Preferences, basic image encoders, annotation rendering, opaque redaction, crop, and scroll alignment. |
| `EditorSmoke.exe` | Passed. Editor layout at two window sizes, drawing, crop and resize handles, undo, rotation and flips. |
| `CandidateSmoke.exe` | Passed. Real WinForms buttons, mouse messages on the canvas, and confirmation dialogs in a temporary fixture with synthetic images. Covered movement for every annotation tool, outline versus interior hit testing, old pixel restoration, new blur and pixelation samples, opaque moved redaction, one-step undo and redo, scaled and rotated movement, crop, and bounds. |
| Export and copy | The PNG export encoder and the Copy image button's PNG payload matched the committed image pixel for pixel with an annotation selected. The clipboard publisher was injected to avoid replacing the Windows clipboard. The Save image dialog and moved JPEG output were not exercised separately. |
| Capture history | Passed. Single-entry Delete removed its PNG and OCR/favorite sidecars and cleared the selection. Clear history respected No, removed a search-hidden entry on Yes, preserved files outside the history folder, and stayed empty after restart in a fresh process. |
| `RecordingBarSmoke.exe` | Passed on a second Windows run using the already installed FFmpeg and a synthetic input. Verified recording indicator, elapsed timer, Stop button, hotkey stop, cleanup, and FFprobe validation of MP4 and GIF. No live desktop content was recorded. |
| Setup and desktop capture | Setup was built but not run. No test captured the real desktop or used real capture history. |

Compile each smoke test from PowerShell after running the build:

```powershell
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$source = 'SnipForge.cs','Studio.cs','Media.cs','Design.cs','Editor.cs','Annotations.cs','RecordingBar.cs'
foreach ($test in 'EditorSmoke','CandidateSmoke','RecordingBarSmoke') {
    & $csc /nologo "/main:$test" "/out:$test.exe" @source "$test.cs"
    if ($LASTEXITCODE) { throw "$test failed to compile" }
    & ".\$test.exe"
    if ($LASTEXITCODE) { throw "$test failed" }
}
```

The built executable independently returned exit code 0 for both --self-test and --studio-test.
