# Changelog

## 1.11.5
- **Fixed:** the panel appeared in the middle of the right side for a moment, then jumped to the bottom-right corner. It now waits out of view until it's been placed in the corner.

## 1.11.4
- **Fixed:** the resolution under **Best quality** was only half drawn when the panel opened (you had to toggle the switch to see it). It's now filled in before the panel appears, the panel simply fades in (no slide), and it's fully redrawn once settled.

## 1.11.3
- The resolution under **Best quality** now shows whenever the switch is on (in any mode), as soon as the panel opens, and updates by itself when the screens change.
- Removed the "Mirroring at …" and "Best quality on/off" messages at the bottom of the panel. Only the warning when a screen can't be mirrored remains there.

## 1.11.2
- While mirroring with **Best quality** on, the current resolution (e.g. `1920 × 1080`) is shown under the switch.
- The panel no longer jumps around while Windows briefly reports a tiny window size during a display switch.

## 1.11.1
- **Faster mirroring with Best quality.** The app now works out the best resolution before switching, so the screens switch once instead of twice (one round of black screens instead of two).
- Choosing the mode the screens are already in no longer makes them switch.

## 1.11.0
- **Mirroring now includes every screen.** Windows' own Duplicate (and Win + P) only mirrors two screens; with three or more, the rest were left extended. Display Prompt now connects every connected screen to the main screen's picture.
  - If a screen genuinely can't be mirrored by the graphics hardware (for example, one on a USB display adapter), the panel says so instead of leaving it out silently.
  - "Mirroring" is only highlighted when all screens are mirrored.
- **Display Prompt is in the Start menu.** The installer adds it for all users, and the app adds it for the current user if it's missing (for PCs that got this version through auto-update).
- **Opening it again shows the panel.** Launching Display Prompt from Start while it's already running opens the panel instead of doing nothing.

## 1.10.0
- **Automatic updates from GitHub.** Every time the app starts, it asks the updater to check for a newer release. The updater also checks 3 minutes after boot and once a day.
  - Updates are installed by a scheduled task running as SYSTEM, so users don't need admin rights and see no prompts.
  - Downloads are verified against the release's SHA-256 checksum before being installed.
  - Running copies restart into the new version within a minute (or as soon as the panel is closed).
  - New **Check for updates** item in the tray menu. The tray tooltip shows the installed version.
  - IT can turn updates off per PC with `HKLM\Software\Ctrl+Alt+Elite\DisplayPrompt` → `AutoUpdate = 0`.
- The installer now starts the app as the signed-in user instead of as administrator.

## 1.9.0
- **Fixed:** after unplugging and reconnecting a laptop to a multi-monitor setup, the panel often failed to appear (or opened off screen) until the app was restarted by hand.
  - After any display change the app now waits for the screens to settle, then quietly restarts itself, so it is always fresh.
  - When a new display is connected, the mode is switched first, and the panel is then shown by the fresh copy.
  - Every time the panel opens, the app checks it is fully on screen; if not, it restarts and shows it again automatically.
- The log records why each automatic restart happened.

## 1.8.0
- The panel is always kept fully on screen: its position is re-checked after it opens and after every display change.
- The panel can be dragged by its header.
- The log records more detail about where the panel is placed.

## 1.7.0
- **Fixed:** the panel could be invisible or stuck off screen in mirror mode. The panel and screen numbers are now normal windows, with Windows 11 rounded corners.

## 1.6.0
- The panel is drawn with the CPU (software rendering) for reliability across graphics drivers.
- The screen size is read directly from Windows.

## 1.5.0
- The app restarts itself automatically if it stops responding.
- New **Restart Display Prompt** item in the tray menu.
- Every tray click opens a fresh panel.

## 1.4.0
- **Fixed:** the tray icon sometimes stopped opening the panel after switching modes.
- Errors are logged to `%LocalAppData%\DisplayPrompt\log.txt` instead of crashing the app.
- `DisplaySwitch.exe` is launched by its full path.

## 1.3.0
- New **Best quality** switch: mirror at the highest resolution both screens support.

## 1.2.0
- One-step `build.ps1`.
- New app icon (two stacked screens), used for the exe, the tray and the panel header.
- More reliable installer: waits for the running copy to close before replacing it.

## 1.1.0
- New screens default to **Mirroring**.
- **Extended** opens an arrange view: drag screens around the main screen, with snapping.
- A large screen number is shown in the bottom-left of each display while arranging.

## 1.0.0
- First release: pop-up with This PC only, Mirroring, Extended and Second screen only.
- 10-second auto-hide countdown and a Hide button.
- Tray icon, and installs for all users.
