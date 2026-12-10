<p align="center"><img src="docs/logo.png" width="96" alt="Pulp logo"></p>
<h1 align="center">Pulp</h1>
<p align="center">Clipboard history and link cleaner for Windows.</p>
<p align="center"><a href="../../releases/latest"><b>Download the latest release</b></a></p>

## New in 1.7.1
- Change folder now loads an existing history by itself when yours is empty. It only asks when both have one.
- New Restore backup button in Settings > History.
- Fixed: recent copies could be left behind in a side file when Pulp closed.
- Fixed: menu text sat too high in its row.
- The taskbar and Alt+Tab icon follow the accent colour right away.

## New in 1.7.0
- Fixed: changing the data folder could replace an older history with an empty one. Pulp now asks first.
- Fixed: restoring settings could make Pulp forget your data folder.
- Everything is in one `Pulp Data` folder with `History`, `Clipboard Images` and `Config` inside. Your old history is moved there automatically.
- New Open folder button in Settings > History.
- Fixed text that was cut off or overlapping in Settings.
- The accent colour now changes everything right away, including the logo and the window icon.
- The search box, footer and tooltips use the same font as the rest of the app.

## New in 1.6.0
- Floating image preview: hover over any image row to see a sharp preview beside Pulp.
- Accent colour picker: choose a preset accent or any custom colour in Settings > General (updates live).
- Change directory: move your Pulp history and images to any folder from the `...` menu or Settings > History.
- Smoother UI and refreshed look: 120fps spring scrolling, gliding filter and menu pills, auto-fading scrollbar, grouped Settings cards, collapsible sidebar, Lexend UI font, and a Smooth UI toggle.
- Better typing: Ctrl+Backspace, Ctrl+Delete, and Ctrl+A work cleanly in every text box.

## Features
- Searchable history of text, links, files and images.
- **Ctrl+Alt+V** opens it, Enter pastes, Shift+Enter pastes as plain text.
- Filters and pins. Drag images out as `.png` files.
- Link cleaner strips tracking parameters and unwraps redirect links, with undo.
- Skips anything password managers mark as private.
- Dark, OLED and Light themes, zoom and keep on top.

## Install
Get it from [Minibar](https://github.com/iiiPingo/minibar), or download the zip from [Releases](../../releases/latest), unzip it into its own folder and run `Pulp.exe`. If SmartScreen warns, click **More info > Run anyway** (the exe is unsigned).

Windows 10/11, nothing else to install. Release notes are on the [Releases](../../releases) page.

## Build
C# WinForms, .NET Framework 4.8. SQLite through Windows' built-in `winsqlite3.dll`, no packages.
```
cd src
dotnet build -c Release
```

## License
PolyForm Noncommercial 1.0.0: free for non-commercial use. See `LICENSE`. Inter, Noto Sans Arabic, and Lexend are under the SIL Open Font License (`src/fonts/OFL.txt`).
