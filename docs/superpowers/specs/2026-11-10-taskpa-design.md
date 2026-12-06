# Taskpa: Smart Dock & Dynamic Island for Windows

**Goal:** Build a high-performance, ultra-low-RAM Windows 11 smart dock and dynamic island application that replicates and exceeds Lumabar and Dynamic Edge with all pro features unlocked.

## Architecture & Technology
- **Platform:** Windows 10 & 11 (x64)
- **Tech Stack:** C# .NET 9 WPF, Direct3D hardware-accelerated rendering, Win32 P/Invoke.
- **Memory Footprint Goal:** Idle Working Set < 25MB (via `SetProcessWorkingSetSize`, low-allocation structs, and lightweight Win32 APIs).
- **CPU Footprint Goal:** Idle CPU < 0.2% (timer-based throttling, zero busy loops).

## Feature Matrix (Free & Pro/Paid Equivalents)
1. **Dynamic Island**:
   - Dynamic capsule notch with fluid vector morphing (Mini, Media, Hardware, Expanded Hub).
   - Windows Media Transport Controls (SMTC) integration with animated audio waveforms.
   - Real-time Hardware Telemetry (CPU via `GetSystemTimes`, RAM via `GlobalMemoryStatusEx`, Battery).
   - Productivity Hub: Pomodoro timer, stopwatch, and quick scratchpad.
2. **Smart Dock**:
   - Liquid Glass / Acrylic translucent blur backdrop (`DwmSetWindowAttribute`).
   - App Launcher with quick-access icons and running task switcher.
   - Non-destructive Windows Taskbar auto-hide/restore.
   - Fullscreen & Gaming detection (dock steps aside when fullscreen apps run).
3. **Clipboard Shelf**:
   - Clipboard history with search, instant copy/paste, and pin feature.
4. **System Tray & Hotkeys**:
   - Global Hotkeys (`Win+Alt+T`, `Win+Alt+I`, `Win+Alt+V`).
   - System tray menu with auto-start, toggle dock, toggle island, memory trim, and exit.

