<p align="center">
  <img src="docs/logo.png" width="108" height="108" alt="FrostBar Logo" />
</p>

<h1 align="center">❄️ FrostBar</h1>

<p align="center">
  Ultra-lightweight, zero-dependency frosted-glass floating taskbar, resizable multi-shape orb & Ctrl radial wheel for Windows 10.<br/>
  <b>~400 KB Single Native Binary · ~8–18 MB RAM · Pure C# / WPF · Zero Electron Bloat</b>
</p>

<p align="center">
  <a href="README.md">简体中文</a> · <b>English</b>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20(x64)-0078D6?style=flat-square" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET%20Framework-4.0%20%2F%204.8%20(Built--in)-512BD4?style=flat-square" alt="Runtime" />
  <img src="https://img.shields.io/badge/Idle%20RAM-~8--18%20MB-2EA043?style=flat-square" alt="RAM" />
  <img src="https://img.shields.io/badge/License-MIT-blue?style=flat-square" alt="License" />
</p>

<p align="center">
  <img src="docs/screenshots/demo.gif" alt="FrostBar demo" width="920" />
</p>

| Frosted Start menu | Desktop drawer |
| :---: | :---: |
| ![Frosted Start menu](docs/screenshots/start-menu.jpg) | ![Desktop drawer](docs/screenshots/desktop-drawer.jpg) |
| **Ctrl radial wheel** | **Floating orb** |
| ![Ctrl radial wheel](docs/screenshots/radial-wheel.jpg) | ![Floating orb](docs/screenshots/floating-orb.jpg) |

---

## 💡 Why FrostBar? (Core Advantages)

Most modern Windows dock/beautification apps run on Electron or WebView2, consuming **250–600+ MB of RAM** just to sit idle and often suffering from Win10 DWM Acrylic square-corner artifacts. **FrostBar is written 100% natively in pure C# / WPF + Win32 APIs:**

| Comparison | ❄️ FrostBar | Typical Electron / WebView Docks |
| :--- | :--- | :--- |
| **Idle Memory Usage** | **~8–18 MB** (lazy-loaded popups + automatic working-set trim) | 250–600+ MB |
| **Executable Size** | **~400 KB** (single native binary with embedded 7-size HD icon) | 100–350 MB |
| **Dependencies** | **Zero external dependencies · Portable** (uses built-in Win10 .NET 4.x) | Heavy installers & bundled runtimes |
| **Frame Rate & GPU** | **Zero live blur shader cost** (pre-blurred optical backdrop, 144Hz smooth) | High GPU/CPU overhead during gaming |
| **Win10 Rounded Corners** | **True per-pixel anti-aliased rounding** (`0–28px`, zero outer box) | Frequent DWM square-corner bleed |
| **Safety & Transparency** | Restores the native taskbar on normal exit, includes an emergency restore script, and can be built from source with `build.bat` | Closed binaries or invasive hooks |

---

## 🚀 Key Features

### 1. True Rounded Optical Frosted Glass
- Crisp per-pixel rounded transparency (`0–28px` radius) with **zero outer square artifact** on Windows 10.
- Pre-computed 4-pass Gaussian blurred wallpaper refraction (0 real-time blur shader cost), cursor-following specular spotlight, and honest `0%–95%` opacity control.
- 5 built-in optical presets: **Obsidian / Ice Crystal / Porcelain Light / Aurora Midnight / Smoked**.

### 2. Auto Horizontal / Vertical Edge Snap & 144fps Scroll
- **Magnetic Orientation Switch**: Drag the left `⋮` grip near the Left/Right screen edge to snap seamlessly into a sleek **Vertical Dock**, or back to Top/Bottom for **Horizontal Mode** (with live edge-snap preview hints).
- **Direct Edge Drag-Resize**: Hover any edge of the bar to resize length or thickness directly — all icons (apps, IME, Wi-Fi, volume, clock) scale harmoniously inside the glass pill.
- **Overflow Wheel Scrolling**: When 10+ apps are open, smoothly scroll through all icons via mouse wheel (with clean `▲`/`▼` cues), and active windows auto-scroll into view on focus switch.
- **4-Way Smart Popups**: Desktop Drawer, System Tray, Control Center, Window Previews, and Settings automatically anchor inward from Top, Bottom, Left, or Right.
- **Fullscreen/Game Auto-Hide**: When a game or video goes fullscreen, the bar, orb, and cat hide automatically and the Ctrl wheel pauses; everything returns when you exit fullscreen.
- **Frosted Start Menu**: Press the **Windows key** or click Start to open a frosted Start menu in the native Win10 layout (left icon rail, all apps grouped by letter, recently added, tiles, search); Win+E/D/L combos still work, and you can switch back in Settings. Hiding the native taskbar and the frosted Start menu are on by default. **Ctrl+wheel** resizes icons in the desktop drawer, and over the bar it resizes the bar itself.

### 3. 4-Shape Resizable Floating Orb & Ctrl Radial Wheel
- **One-Click Floating Orb (`◎`)**: Collapse the entire bar into a tiny translucent status pill showing Time, IME, Wi-Fi, Volume (wheel-scrollable), **1-Click Show Desktop**, and a live **`⊞ N` All-Apps Switcher** button. Double-click anytime to restore the full bar.
- **4 Selectable Shapes & Free Drag-Resize**: Switch between **Circle Orb**, **Rounded Square Card**, **Horizontal Pill**, and **Vertical Pill**; drag any edge/corner to scale smoothly between **70%–165%** with magnetic edge snapping.
- **Zero-Conflict Ctrl Radial Wheel**:
  - Hold bare `Ctrl` for `380ms` (or switch to **Double-Tap & Hold `Ctrl`** in Settings) to bloom a frosted radial wheel right around your cursor. Flick toward any slot and release `Ctrl` to switch instantly.
  - Pressing `Ctrl+C / V / S / Z` or `Ctrl+Click` silently cancels — **zero interference** with normal shortcuts.
  - **Scroll Wheel Pagination**: When you have more than 5 open apps, scroll the mouse wheel (or press `Tab`/`Space`) while holding `Ctrl` to flip pages smoothly without zooming the window underneath.

### 4. Complete Windows 10 Taskbar Replacement
- **Background System Tray (`⌃`)**: Reads live Win10 notification & overflow tray apps (WeChat, QQ, VPN/proxy clients, Steam, etc.) — left-click restores the window, right-click opens the app's native tray menu.
- **Live Multi-Window Hover Preview**: Hover or click multi-window apps for real-time thumbnail cards with per-window close buttons.
- **Desktop Folder Drawer + Safe One-Click Auto-Organize**: Browse `Desktop / Downloads / Documents` including subfolders directly inside the frosted drawer, or categorize loose files into folders with 1-click **`↩ Undo`** safety.
- **Quick Control Center & Native Taskbar Guard**: Built-in nearby Wi-Fi switcher, Core Audio master volume with feedback chime, live IME toggle, and persistent native Win10 taskbar hiding (auto-restores cleanly on exit, plus emergency `恢复原生任务栏.bat`).

### 5. Studio-Lit 3D Blind-Box Chibi Cat Pet 🐱
- Perched right on top of the frosted glass rim with 100% click-through empty sky space, grounded dynamic contact shadow, and bouncy squash-and-stretch physics.
- **3 Selectable 3D Figurine Breeds**: **Cream-Orange Tabby (16 expressive poses)**, **Sapphire-Eye Ragdoll**, and **Golden-Eye Black Kitty** — plus 2D hand-drawn & custom GIF support (`Pets\Custom\`).
- **16 Cute Forms**: Walking, sitting, napping, yarn-ball pouncing, big stretch, face-grooming, belly-up toe-beans roll, friendly wave, cat loaf, hugging a plush fish, surprised O-mouth, and peeking out of a cardboard box!

---

## 📦 Quick Start

1. Download the latest portable ZIP from **[Releases](../../releases)**.
2. Extract anywhere (e.g., `D:\FrostBar`) and double-click `FrostBar.exe` — completely portable, zero installation required.
3. Optional: Enable **Auto-Start** and **Hide Native Win10 Taskbar** in `Settings → Interaction`.

> **SmartScreen Note**: FrostBar is an unsigned open-source hobby project. If Windows SmartScreen warns on first run, click **More info → Run anyway**, or compile it yourself from source using `build.bat`.

---

## 🛠️ Build from Source (Zero External Dependencies)

No Visual Studio or .NET SDK needed — compiles natively with Windows 10's built-in `.NET Framework 4.x` `csc.exe`:

```bat
git clone https://github.com/A-DAI240/FrostBar.git
cd FrostBar
build.bat
```

The build produces `FrostBar.exe` in the repository root. Pet artwork lives in `Pets/` and must be included alongside the executable in portable packages.

---

## 🗺️ Roadmap

- [ ] Multi-monitor per-screen dock selection
- [ ] English / Chinese UI language toggle inside Settings
- [ ] Windows 11 native tray bridge support
- [ ] Custom keyboard shortcut binding for Radial Wheel

---

## 📄 License

Released under the [MIT License](LICENSE). Contributions, Issues, and Stars are warmly welcome!
