# SnipForge

**A free, open-source Snagit replacement for everyday screen capture on Windows.**

SnipForge was built to replace Snagit in the daily workflow: grab a screenshot, mark what matters, hide sensitive details, and paste or save the result. It brings screenshots, annotations, text extraction, and short recordings together in one desktop app. There’s no SnipForge account or subscription.

[Download the Windows installer](https://github.com/johnathanwbranson-commits/SnipForge/releases/latest) · [Visit the project site](https://johnathanwbranson-commits.github.io/SnipForge/)

![SnipForge 2.3.1 editor with the labeled sidebar, scissors logo, and a synthetic line-art sample](docs/images/editor.png)

## New in 2.4.0

Open **Guide** beside capture history. Select still PNG snips with Ctrl or Shift, then choose **Add selected**. Use **Move up** and **Move down** to set the page order. Enter a guide title and a multiline caption for each step. Select a step to preview its page, then choose **Export PDF** to save locally.

A guide can contain up to 30 steps. The PDF uses one US Letter page per step and fits each image without cropping. Title and caption text are rendered into the page image. The guide stays open for edits until you close it, and its source snips stay in history.

![Guide maker with two synthetic steps and a preview of page one](docs/images/guide-dialog.png)

## New in 2.3.1

- The grouped sidebar keeps every label readable even in a compact window.
- A branded header, custom controls, and a cleaner editor and history strip bring the redesigned interface together.

## Added in 2.3.0

- Move placed annotations with **Select/Move**. Undo reverts the entire move.
- Use **Delete** or **Clear history** to remove saved history copies without deleting separate exports.

## What you can do

| Task | SnipForge tools |
| --- | --- |
| Capture a screen | Region, window, full desktop, delayed capture, and vertical scrolling capture |
| Explain a step | Arrows, callouts, numbered markers, text, shapes, highlights, and freehand drawing |
| Hide sensitive details | Manually cover areas with solid redaction, blur, or pixelation |
| Edit and export | Select/Move annotations, on-canvas crop and resize handles, rotate and flip, undo and redo, PNG/JPEG, and clipboard |
| Make a guide | Select and reorder history snips, add captions, and export a local PDF |
| Reuse a capture | Search or star captures, delete one entry or clear local history, and extract text with Windows OCR |
| Record a demo | MP4 or GIF with a floating timer and Stop button. Requires FFmpeg. |

![SnipForge 2.3.1 compact editor with Crop selected](docs/images/crop.png)

## Getting started

1. Download `SnipForge-Setup.exe` from the [latest release](https://github.com/johnathanwbranson-commits/SnipForge/releases/latest) and run it on 64-bit Windows. This build is unsigned.
2. Open SnipForge from Start or the desktop. Press **Ctrl+Shift+F9** and drag to capture a region.
3. Choose an editor tool. To reposition an annotation in the open editor, choose **Select/Move** and drag it. Then select **Copy image** to paste the result or **Save image** to export it.
4. Use **Ctrl+Shift+F8** to start a recording. Choose a destination and use **Stop** on the floating bar when finished. Both shortcuts can be changed in **Settings**.

SnipForge uses .NET Framework 4.8. Recording requires FFmpeg on your Windows PATH or in the installed app directory. The installer does not include FFmpeg. Text extraction uses Windows OCR with an installed OCR language. Captures are stored locally. Manually redacting an edited export does not change the original in capture history.

## Build from source

On 64-bit Windows, run the following from the repository in PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
```

The build uses the Windows .NET Framework compiler and creates `SnipForge.exe` and `SnipForge-Setup.exe`. The build does not download dependencies.

```powershell
Start-Process .\SnipForge.exe -ArgumentList '--self-test' -Wait
Start-Process .\SnipForge.exe -ArgumentList '--studio-test' -Wait
```

Report bugs or suggest improvements through [GitHub Issues](https://github.com/johnathanwbranson-commits/SnipForge/issues). To uninstall, use **Settings → Apps → Installed apps**. The uninstaller keeps your capture history and preferences.

## License

SnipForge is released under the [MIT License](LICENSE). Snagit is a TechSmith product. SnipForge is an independent project and is unaffiliated with TechSmith.
