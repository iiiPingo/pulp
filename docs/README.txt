Pulp 1.9.0
Clipboard history and link cleaner for Windows.

Run Pulp.exe. Ctrl+Alt+V opens it.

New in 1.9.0:
- Hide text: click the Eye icon on any text or link clip (or right-click it) to mask it with dots until you click Unhide. Temporarily revealed clips re-mask automatically when Pulp hides, minimizes or closes, and search never leaks hidden text.
- Larger, clearer row icons with wider spacing and red delete hover highlight.
- Hex colour clips (#RGB or #RRGGBB) now show a small colour swatch beside the text.
- Right-click any image row for Save image as..., and right-click video links for Send to Pour (shown only when Pour is installed).
- Fixed and hardened startup, tray icon restore (no more off-screen or minimized taskbar-only state after monitor or DPI changes), and floating hover image previews above Keep on top.

New in 1.8.0:
- New premium look: a dark gradient background, glass cards, a soft accent glow and sharp drawn icons.
- Theme preview cards and an accent colour row in Settings, plus a colour window.
- Zoom from 80 to 150 percent with buttons or Ctrl and the mouse wheel.
- Focus outlines show only when you use the keyboard.
- Pulp follows Minibar's Apply theme to all apps.

New in 1.7.2:
- Fixed: a filter could leave the old list on screen under the new filter (for example text under Images). The list now always matches the filter, and a failed load says so
- Pulp checks its history file when it opens after a crash, a move, a restore or an update, rebuilds anything out of step, and keeps every clip it can still read if the file is damaged
- Moving the folder or restoring a backup now checks that every clip arrived before anything is removed, and undoes the move if not
- If a copied image can't be saved, Pulp now tells you instead of silently skipping it

New in 1.7.1:
- Change folder now loads an existing history by itself when yours is empty. It only asks when both have one
- New Restore backup button in Settings > History
- Fixed: recent copies could be left behind in a side file when Pulp closed
- Fixed: menu text sat too high in its row
- The taskbar and Alt+Tab icon follow the accent colour right away

New in 1.7.0:
- Fixed: changing the data folder could replace an older history with an empty one. Pulp now asks first: use the history that is there, replace it (the old one is kept as a .bak file), or cancel
- Fixed: restoring settings could make Pulp forget your data folder and open an empty history
- If your folder is missing (for example an unplugged drive), Pulp says so instead of starting over
- Everything is now in one Pulp Data folder, with History, Clipboard Images and Config inside. Your old history is moved there automatically
- New Open folder button in Settings > History
- Fixed text that was cut off or overlapping in Settings
- The accent colour now changes everything right away: selected rows, hover highlights, menus, the scroll bar, the logo and the window icon
- The search box, footer and tooltips use the same font as the rest of the app. What you copied is still shown in Inter and Noto Sans Arabic

New in 1.6.0:
- Floating image preview: hover over any image row to see a sharp preview beside Pulp
- Accent colour picker: choose a preset accent or any custom colour in Settings > General (updates live)
- Change directory: move your Pulp clipboard history and images to any folder from the ... menu or Settings > History
- Smoother UI and refreshed look: 120fps spring scrolling, gliding filter and menu pills, auto-fading scrollbar, grouped Settings cards, collapsible sidebar, Lexend UI font, and a Smooth UI toggle
- Better typing: Ctrl+Backspace, Ctrl+Delete, and Ctrl+A now work cleanly across every text box with no box characters or beeps

New in 1.5.1:
- Typing Arabic in the search bar now uses Noto Sans Arabic to match the rest of the app

New in 1.5.0:
- New look: deeper Dark theme, more space, cleaner filters and icons (OLED and Light too)
- New font: Inter for English, Noto Sans Arabic for Arabic (mixed clips show both properly)
- Sharper text: no coloured edges, and sharp on every monitor
- Keep on top: the button at the right end of the filters keeps Pulp above other windows
- All six filters always show, even in a narrow window or when zoomed in

New in 1.4.0:
- Themes: Dark (as before), OLED (pure black) and Light. Pick one in Settings > General > Theme. It changes right away.

New in 1.3.4:
- New font (IBM Plex Sans + IBM Plex Sans Arabic) and bigger text
- Zoom: Ctrl + mouse wheel, Ctrl + = / Ctrl + -, Ctrl + 0 to reset
- Windows 11 style menus

Settings and history are in %APPDATA%\Pulp\Pulp Data (or the folder you picked) and are kept when you update.
FONT-LICENSE.txt is the license for the bundled fonts.
