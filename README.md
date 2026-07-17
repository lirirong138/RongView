# 荣学长看图 / RongView

A lightweight Windows image viewer inspired by ImageGlass.

## Features

- Open a single image or scan an entire folder
- Previous/next navigation with keyboard shortcuts
- Zoom in/out, actual size, fit to window, and mouse wheel zoom
- Click-drag panning
- Right-click menu in image-only mode for close, save, save as, copy path, fit, rotate, and always-on-top actions
- Language switching between Simplified Chinese, English, and Traditional Chinese
- Settings window for language, default zoom mode, background, slideshow interval, startup list, startup always-on-top, and image-only opening behavior
- Background options include dark, black, gray, light, transparent, and checker grid
- Rotate left/right
- Save and save as PNG, JPEG, BMP, GIF, TIFF, or WDP
- Slideshow mode
- Side file list with current image metadata
- Copy the current image path
- Move the current image to the Recycle Bin after confirmation

## Run

### EXE version -v

Build the executable:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Run:

```powershell
.\dist\RongView.exe
```

Open a file or folder directly:

```powershell
.\dist\RongView.exe "D:\Pictures"
```

Register RongView for local image files:

```powershell
powershell -ExecutionPolicy Bypass -File .\Register-RongView.ps1
```

The registration script adds 荣学长看图 (RongView) to "Open with", adds a right-click command, and sets the default only for extensions that do not already have a Windows `UserChoice` lock. On Windows 10/11, changing an existing default app usually requires one manual confirmation in Settings > Apps > Default apps > 荣学长看图 (RongView).

### Legacy Windows PowerShell prototype

This older prototype uses Windows built-in WPF APIs and does not require compilation. The maintained app is `RongView.exe`.

Double-click `ImageViwer.bat`, or run:

```powershell
powershell -ExecutionPolicy Bypass -File .\ImageViwer.ps1
```

Open a file or folder directly:

```powershell
powershell -ExecutionPolicy Bypass -File .\ImageViwer.ps1 "D:\Pictures"
```

### Python version

```powershell
python -m venv .venv
.\.venv\Scripts\Activate.ps1
pip install -r requirements.txt
python imageviwer.py
```

## Shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+O` | Open image |
| `Ctrl+Shift+O` | Open folder |
| `Left` / `Right` | Previous / next image |
| `Up` / `Down` | Previous / next image |
| `PageUp` / `PageDown` | Previous / next image |
| `P` / `N` | Previous / next image |
| `Home` / `End` | First / last image |
| `+` / `-` | Zoom in / out |
| `Ctrl+0` | Fit to window |
| `Ctrl+1` | Actual size |
| `[` / `]` | Rotate left / right |
| `R` / `Shift+R` | Rotate right / left |
| `Ctrl+S` | Save current image |
| `Ctrl+Shift+S` | Save as |
| `F` | Fit to window |
| `L` | Show / hide image list |
| `B` | Toggle image-only mode |
| `T` | Toggle always on top |
| `Ctrl+C` | Copy current image path |
| `F11` / `Enter` | Toggle fullscreen |
| `Space` | Start / stop slideshow |
| `Delete` | Delete current image |
| `Esc` | Exit fullscreen or close |
