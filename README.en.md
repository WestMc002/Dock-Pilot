# Dock Pilot

[Deutsche Fassung](README.md) · **English**

<table>
  <tr>
    <td><img src="Screenshots/hell.png" alt="Dock, light mode"></td>
    <td><img src="Screenshots/dunkel.png" alt="Dock, dark mode"></td>
  </tr>
  <tr>
    <td align="center">Light</td>
    <td align="center">Dark</td>
  </tr>
</table>

Author: Günther Schoder · [www.westmc002.de](https://www.westmc002.de)

A program launcher bar at the edge of the screen – a modern successor to the classic RocketDock for Windows 10 and 11. Programs, files, folders, websites and folder menus are one click away; the icons grow smoothly under the mouse.

The program interface is available in German and English (automatically from the Windows display language, or set under Settings › General › Language).

## Features

- **Dock at any screen edge** (top, bottom, left, right) on any monitor, sharp at every display scaling
- **Zoom effects:** bubble (optionally without widening the bar), soft bubble, magnifier, lift, pulse or none – freely combined with a highlight (glow, plate, underline, tint, tilt, wobble, bounce, focus, desaturate) of adjustable strength, with a live preview in the settings; if the dock doesn't fit on the screen, icons shrink automatically
- **Running programs** are marked; a click brings the window to the front like the taskbar (Shift+click or middle-click starts a new instance), the mouse wheel cycles through their windows, a window asking for attention makes its icon bounce and glow; optionally shows running programs that have no dock entry
- **Up to three docks** – e.g. one per monitor – each with its own entries, position and icon size; **profiles** switch the entries of all docks at once (like virtual desktops)
- **Keyboard control:** after the hotkey, arrow keys select an icon, Enter starts it, the menu key opens its context menu; every entry can also have its own global hotkey
- **Window previews** like the taskbar: hover over a running program to see live thumbnails of its windows, click to switch, × to close
- **Customizable look:** icons at a uniform size if desired (transparent margins do not count, fine adjustment per icon), labels (font, size, bold, color, shadow), reflection, bar opacity and corner radius or icons only; your own icons, assigned by program name
- **Folder menus:** a folder opens as a menu with submenus – ideal for collections of shortcuts (replaces the KkMenu docklet); sort as you like, type to jump to an entry, drop files onto it to create shortcuts; adjustable font and icon size, row spacing, maximum width and height, file extensions, hidden files, exclusion patterns, open on hover
- **Recent files:** right-click a program to reopen the files last used with it (read from the Windows jump list where available); **recycle bin** icon shows empty/full and can be emptied from the menu
- **Drag & drop:** drag programs, shortcuts, files and folders from Explorer into the dock; drop files onto a program to open them with it; rearrange icons by dragging, drag an icon out of the dock or an entry out of a folder menu to remove it (with undo); icons glide smoothly into place
- **Auto-hide** with adjustable delays, **hidden while a full-screen program runs** (games, videos), **hotkey** to show and hide
- **Windows 11 look:** background like an active window (Mica), light/dark mode, Windows accent color, menus in Windows 11 style
- **Import from RocketDock:** entries, separators, folder menus, custom icons, sizes, position, auto-hide and hotkey from RocketDock's `Settings.ini`; folders of folder menus under “Program Files” can be copied to Dock Pilot's own data folder
- **Backup:** save entries, settings and icons to one file and restore them, e.g. on a second PC
- **Updates:** checks GitHub for a new version shortly after every start (and every 6 hours while running) and updates itself with one click – or automatically without asking, if you switch on "Update automatically" (off by default); settings are kept. Updates are signed by the publisher; Dock Pilot only installs packages with a valid signature; files are replaced in one step, and an interrupted update can be rolled back to the previous version
- **German and English:** language automatically from Windows or chosen in the settings; manual in both languages (`Anleitung.txt`, `Manual.txt`). More interface languages are welcome as a contribution (issue)
- **No installation:** extract and start – settings are stored in `%LOCALAPPDATA%\Dock Pilot`
The full manual is in [Manual.txt](Manual.txt) (German: [Anleitung.txt](Anleitung.txt)).

## Installation

1. Download the ZIP `Dock-Pilot-<version>.zip` from the [Releases](https://github.com/WestMc002/Dock-Pilot/releases).
2. Extract it into a folder of its own with write access (e.g. `C:\Tools\Dock Pilot`) and start `Dock Pilot.exe` – no installation required.
3. If RocketDock is installed, Dock Pilot offers to import its entries on the first start. Afterwards close RocketDock and remove it from autostart.
4. Optional: enable “Start with Windows” in the settings.

Requirements: Windows 10 or 11 with .NET Framework 4.x (included in Windows).

## Building from source

Run `Erstellen.bat` in the project folder. It

- compiles with the C# compiler of .NET Framework 4 (no other software needed),
- assigns the version number automatically (Major.Minor.Year.MonthDay),
- keeps the previous EXE and backs up the project to `Backup`,
- finally asks for “1 Nur Testbau” (test build only) or “2 Release” (no answer within 10 seconds = 1). “2 Release” also creates the signed package and starts a test VM; this only works with the publisher's signing key, for your own build “1 Nur Testbau” is enough.

The screenshots for this page are created with `"Dock Pilot.exe" --screenshots` (sample data only).

## Screenshots

The screenshots show the German interface.

<table>
  <tr>
    <td><img src="Screenshots/vorschau-hell.png" alt="Window preview, light mode"></td>
    <td><img src="Screenshots/vorschau-dunkel.png" alt="Window preview, dark mode"></td>
  </tr>
  <tr><td colspan="2" align="center">Window preview</td></tr>
  <tr>
    <td><img src="Screenshots/ordnermenue-hell.png" alt="Folder menu, light mode"></td>
    <td><img src="Screenshots/ordnermenue-dunkel.png" alt="Folder menu, dark mode"></td>
  </tr>
  <tr><td colspan="2" align="center">Folder menu</td></tr>
  <tr>
    <td><img src="Screenshots/menue-hell.png" alt="Context menu, light mode"></td>
    <td><img src="Screenshots/menue-dunkel.png" alt="Context menu, dark mode"></td>
  </tr>
  <tr><td colspan="2" align="center">Right-click on an entry</td></tr>
  <tr>
    <td><img src="Screenshots/einstellungen-hell.png" alt="Settings, light mode"></td>
    <td><img src="Screenshots/einstellungen-dunkel.png" alt="Settings, dark mode"></td>
  </tr>
  <tr><td colspan="2" align="center">Settings</td></tr>
  <tr>
    <td><img src="Screenshots/eigenschaften-hell.png" alt="Properties, light mode"></td>
    <td><img src="Screenshots/eigenschaften-dunkel.png" alt="Properties, dark mode"></td>
  </tr>
  <tr><td colspan="2" align="center">Properties of an entry</td></tr>
  <tr>
    <td><img src="Screenshots/info-hell.png" alt="About, light mode"></td>
    <td><img src="Screenshots/info-dunkel.png" alt="About, dark mode"></td>
  </tr>
  <tr><td colspan="2" align="center">About Dock Pilot</td></tr>
</table>

## Project structure

| Folder / file | Content |
|---|---|
| `Quellcode` | C# source code and manifest |
| `Resources` | embedded resources (icon, logo) |
| `Screenshots` | images for this page |
| `Release` | signed release package (ZIP and manifest) |
| `Erstellen.bat` | build script |
| `Anleitung.txt` | manual (German) |
| `Manual.txt` | manual (English) |

## License

GNU General Public License v3.0 or later – [LICENSE](LICENSE).

© 2026 Günther Schoder

**Exception:** The GS logo (`Resources/GS-Logo.png`) is excluded from the GPL. All rights reserved; it may only be redistributed unchanged together with this program.

This project is an independent successor inspired by RocketDock (Punk Software). It contains no code from it and is not affiliated with Punk Software; RocketDock is a name of Punk Software. Dock Pilot can import RocketDock's settings file.

This project is not affiliated with or endorsed by Microsoft; Windows is a trademark of Microsoft Corporation.
