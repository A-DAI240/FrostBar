<p align="center">
  <img src="docs/logo.png" width="108" height="108" alt="FrostBar Logo" />
</p>

<h1 align="center">❄️ FrostBar</h1>

<p align="center">
  Ultra-lightweight, zero-dependency Liquid-Glass floating taskbar, Desktop Zones, DWM Live Alt+Tab switcher & desktop widgets for Windows 10 / 11.<br/>
  <b>~680 KB Single Native Binary · ~10–20 MB RAM · Pure C# / WPF · Zero Electron Bloat</b>
</p>

<p align="center">
  <a href="README.md">简体中文</a> · <b>English</b>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0078D6?style=flat-square" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET%20Framework-4.0%20%2F%204.8%20(Built--in)-512BD4?style=flat-square" alt="Runtime" />
  <img src="https://img.shields.io/badge/Idle%20RAM-~10--20%20MB-2EA043?style=flat-square" alt="RAM" />
  <img src="https://img.shields.io/badge/License-MIT-blue?style=flat-square" alt="License" />
</p>

<p align="center">
  <img src="docs/screenshots/demo.gif" alt="FrostBar demo" width="920" />
</p>

| Frosted Start menu | Desktop drawer |
| :---: | :---: |
| ![Frosted Start menu](docs/screenshots/start-menu.jpg) | ![Desktop drawer](docs/screenshots/desktop-drawer.jpg) |
| **Liquid-glass desktop zones** | **Liquid-glass window switcher** |
| ![Liquid-glass desktop zones](docs/screenshots/desktop-zones.jpg) | ![Liquid-glass window switcher](docs/screenshots/window-switcher.jpg) |
| **Ctrl radial wheel** | **Floating orb** |
| ![Ctrl radial wheel](docs/screenshots/radial-wheel.jpg) | ![Floating orb](docs/screenshots/floating-orb.jpg) |
| **Settings** |  |
| ![Settings](docs/screenshots/settings.jpg) |  |

---

## 💡 Why FrostBar? (Core Advantages)

Most modern Windows dock/beautification apps run on Electron or WebView2, consuming **250–600+ MB of RAM** just to sit idle. **FrostBar is written 100% natively in pure C# / WPF + Win32 / DWM APIs:**

| Comparison | ❄️ FrostBar | Typical Electron / WebView Docks |
| :--- | :--- | :--- |
| **Idle Memory Usage** | **~10–20 MB** (lazy popups + auto working-set trim + 0 GDI leaks) | 250–600+ MB |
| **Executable Size** | **~680 KB** (single native binary with embedded HD icon & DPI manifest) | 100–350 MB |
| **Dependencies** | **Zero external dependencies · Portable** (built-in .NET Framework 4.x) | Heavy installers & bundled runtimes |
| **Frame Rate & GPU** | **Pure-GPU fast path + pre-blurred optical backdrop**, 144Hz smooth | High GPU/CPU overhead during gaming |
| **Win10 / Win11 Polish** | **True per-pixel rounded glass** + Win11 hardware rounded corners & HiDPI scaling | Frequent DWM artifacts or HiDPI drift |
| **Safety & Transparency** | Restores native taskbar & desktop zone files on exit + emergency restore script | Closed binaries or invasive hooks |

---

## 🚀 Key Features

### 1. Desktop Liquid-Glass Zones (Desktop Organizer Shelves) ✨ NEW
- **Drag-to-Create Anywhere on Desktop**: Hold left-click on empty desktop space to draw a new Liquid-Glass organizer zone with custom naming, collapsing, and resizing.
- **Real File Organization**: Dropping files/shortcuts into a zone moves them cleanly off the desktop (no duplicates), supports cross-zone dragging, drag-back to desktop, and pinning directly to FrostBar.
- **Smart Dashed Alignment Guides + 4px Magnetic Docking + Anti-Overlap**: Dragging or resizing zones displays crisp cyan/white dashed alignment guides, snaps cleanly edge-to-edge with a `4px` magnetic seam, and strictly prevents overlapping.
- **Desktop Shell Layer + One-Click Hide Button**: Lives cleanly on the desktop shell (never covers apps, never vanishes on `Win+D` / Show Desktop). Dedicated **One-Click Hide/Restore Zones** button right next to the Hide Desktop Icons button hides all glass zones visually without moving your organized files.
- **Safe Exit Restore & Startup Auto-Repack**: Exiting FrostBar safely returns all zoned files back to the desktop while preserving layout, and automatically repacks them back on next launch (with emergency fallback in `恢复原生任务栏.bat`).

### 2. Liquid-Glass Alt+Tab Switcher (Native DWM GPU Live Stage) ✨ NEW
- **Left Slanted ClearType List + Right Native-DPI Live Stage**: Compact unified floating Liquid-Glass hub with `-8.5°` left-slanted HiDPI cards on the left (1 column for 1–9 windows, 2 columns for 10–18) and a **1:1 native-DPI 60/144Hz live GPU stream** (`DwmRegisterThumbnail`) on the right.
- **Live Previews Even After Show Desktop / Minimize**: Continues displaying crisp preserved DWM GPU surfaces for minimized and Show-Desktop windows, restoring on click or `Alt` release.
- **Resolution-Adaptive & Ultra-Fluid (`< 0.6ms/switch`)**: Automatically scales across 720p / 1080p / 2K / 4K and 125%–200% DPI; uses cached static shadows, diff-only frozen animations, and 20ms coalesced DWM switching.
- **Power Shortcuts**: `1–9` instant jump, hover-to-preview, **Middle-Click / `Delete` / `W` to close windows**, minimize/close header controls, and **`Ctrl + Alt + Tab` sticky browse mode**.

### 3. Weather & Pomodoro Desktop Widgets + Audio Visualizer ✨ NEW
- **Docked by Default, Drag Out to Desktop, Magnetically Dock Back**: Built into the Dock's right utility bar; drag onto the desktop for floating Liquid-Glass cards (multi-city live Open-Meteo weather + vector art, Pomodoro Focus/Short/Long break ring), or drag back onto the Dock to snap right back in.
- **Resizable & Unified Snap Alignment**: Both desktop cards feature a bottom-right resize handle with crisp vector `Viewbox` scaling and share the same dashed alignment guides, `4px` magnetic seam docking, and anti-overlap engine with Desktop Zones.

### 4. True Rounded Optical Glass Taskbar, Frosted Start Menu & 4-Shape Orb
- **True Per-Pixel Rounded Glass**: `0–28px` radius with zero square artifacts, 5 optical themes (**Obsidian / Ice Crystal / Porcelain Light / Aurora Midnight / Smoked**), cursor-following specular spotlight, and `<1ms` live color/opacity sliders.
- **Two-Section Dock & Quick Tools**: Clean divider between Pinned and Running apps, broken-pin one-click cleanup, right-click **Task Manager**, magnetic Horizontal/Vertical edge snap, 144fps overflow wheel scroll, and **Frosted Start Menu**.
- **4-Shape Resizable Orb & Ctrl Radial Wheel**: Circle / Square / Horizontal / Vertical pill orb (`70%–165%`), zero-conflict Hold or Double-Tap `Ctrl` radial wheel (compatible with ToDesk/remote desktop injected keys) with scroll pagination, Desktop Drawer with 1-click Auto-Organize + Undo, System Tray, Control Center, and Fullscreen Game Auto-Hide.

### 5. Studio-Lit 3D Blind-Box Chibi Cat Pet 🐱
- **3 Built-in 3D Breeds** (**Cream-Orange Tabby with 16 poses**, **Sapphire-Eye Ragdoll**, **Golden-Eye Black Kitty**) + 2D hand-drawn & custom GIFs (`Pets\Custom\`), 100% click-through empty sky space.

---

## 📦 Quick Start & Build from Source

1. Download the latest portable ZIP from **[Releases](../../releases)**, extract (keeping the `Pets` folder), and run `FrostBar.exe`.
2. Or build natively on any Windows 10 / 11 PC with zero external dependencies or Visual Studio:

```bat
git clone https://github.com/A-DAI240/FrostBar.git
cd FrostBar
build.bat
```

## ⚠️ Compatibility & Safety
- **Supported OS**: Windows 10 (64-bit, 1903+) & **Windows 11 (22H2 / 23H2 / 24H2)** with embedded `FrostBar.manifest` (`asInvoker` + `dpiAware`), dual-path Win11/Admin file drag-drop, native Win11 rounded corners on live previews, and Win11 system ghost-window filtering.
- **Emergency Restore**: Double-click `恢复原生任务栏.bat` anytime to restore both the native Windows taskbar and any Desktop Zone files.

## 📄 License
Released under the [MIT License](LICENSE). Contributions, Issues, and Stars are warmly welcome!
