# SnipForge 2.3.0 candidate

- Select a capture and click **Delete** to remove it from capture history. **Clear history** asks for confirmation and removes all captures, including entries hidden by a search or Favorites filter. Deletion applies to history copies and their favorite and OCR records. Files outside the history folder stay in place.
- Choose **Select/Move** and drag an annotation to reposition it. Move blur, pixelation, redaction, text, arrows, shapes, freehand strokes, highlights, callouts, and numbered steps. The dashed outline shows the selected annotation and follows the drag.
- Blur and pixelation sample the image at the new location. A move is one Undo or Redo action. PNG, JPEG, and clipboard output use the committed annotation positions.
- Annotations remain editable within the open editor session, including after crop, resize, rotate, and flip. Saved images and captures opened from history are flattened.

The unsigned Windows x64 candidate is built with the existing .NET Framework build script. The installer is `SnipForge-Setup.exe`. Screen recording still requires FFmpeg.
