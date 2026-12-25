MINIBAR 3.1.0
Home for your drink apps: Blend (beta), Echoa, Fizz, Juice, Pour, Pulp and Refill
in one window.

NEW IN 3.1.0: Keep my apps updated
- A new switch in Settings, off by default. Minibar checks every 6 hours and
  installs updates for your apps and itself.
- A closed app is updated right away and stays closed. A running one waits until
  you close it, or until you've been away for 10 minutes with nothing fullscreen
  and no sound playing. It comes back the way it was running.
- One tray note after a round. Click it to see what's new or go back.
- Downloads are checked against what GitHub published. A new version that closes
  right after starting is swapped back for the old one.
- Each app's Auto switch now leaves that app out when you turn it off.
- Start Minibar with Windows now works without the brightness slider.

ALSO IN 3.1.0: Dark mode and night light on a timer
- Two new switches on the Displays page, both off by default, each working on
  its own, on the night schedule's times or their own.
- Dark mode turns Windows and your apps dark at night and light in the morning.
- Night light warms the colours: Custom night light (Minibar's own, with a
  warmth slider) or Windows Night light.

NEW IN 3.0.4: App logos always show
- Logos on the Updates page no longer go missing depending on which tab you opened first.

NEW IN 3.0.3: Updates no longer show for apps that already updated themselves
- Minibar now reads each app's version from its exe on every check, so an app that updated itself (like Blend) no longer shows an old Update button.
- The version refreshes when an app exits or its exe changes, so the badge clears without restarting Minibar.
- Version names like v1.10.0, 1.10 and 1.10.0 BETA now count as the same number.

NEW IN 3.0.2: Apply theme to all apps reaches every app
- Apply theme to all apps now writes the settings file Pulp really reads, Juice's own Theme and Accent, and Fizz's own theme names.
- After writing, Minibar tells apps that are already open, so they change theme right away.

NEW IN 3.0.1: Smoother UI, collapsible sidebar and warm stone Light theme
- Smoother animations across the window, cards and tray brightness popup, with
  a Smooth UI switch in Settings if you prefer instant transitions.
- Click the Minibar logo at the top-left to collapse or expand the sidebar.
- Warm stone Light theme with sharper contrast across all accent colours, and
  Ctrl+Backspace / Ctrl+Delete word editing in text boxes.

NEW IN 3.0.0: Blend joins, as a beta
- Blend, the video player with a built-in editor, has its own card on the Apps
  and Updates pages, marked BETA. Install, Start, Stop, updates with Restore,
  the settings backup, the Start menu shortcut and the theme work as for the
  other apps.
- Blend is still a beta, so things may still break. Its first run downloads the
  player engine and the upscaling shaders.
- There is no Start with Windows switch for Blend: nothing of it runs in the
  background.
- If Blend is exporting a video, its update waits until the export finishes.
- Only your Blend counts. Visual Studio has a Blend.exe too, which Minibar
  leaves alone.

NEW IN 2.5.3: Open works after closing a minimized window
- If you closed Minibar from the taskbar while it was minimized, or used
  Minimize to tray, Open could do nothing, and the window could end up off
  every screen with just a quick flash each time you tried. One click on Open
  now brings it back where it was, maximized if it was maximized.
- Minibar no longer saves an off-screen window position.

NEW IN 2.5.2: Tell identical screens apart in the tray
- The tray brightness popup now shows how each external screen is connected
  (HDMI, DisplayPort and so on), so two monitors of the same model no longer
  look alike. A USB-C cable usually shows as DisplayPort, as on the Displays page.
- Two of the same model on the same kind of connection are also numbered
  (#1, #2) from left to right. The built-in screen has no tag.

NEW IN 2.5.1: Tray brightness fixes & draggable popup
- Opening the tray brightness popup the first time now switches straight from
  "Reading brightness..." to your sliders as soon as each screen responds, and
  Minibar warms up brightness levels quietly after starting in the tray.
- The tray brightness popup now sits cleanly above the Windows 11 taskbar
  (including when auto-hide taskbar is on) and expands upward as screens load.
- You can drag the tray brightness popup by its Brightness header or empty
  background space and Minibar remembers where you put it. Double-click the
  Brightness header to snap it back above the taskbar.

NEW IN 2.5.0: More display controls
- Monitors that support it get a small arrow button next to their input pill on
  the Displays page. Click it to open Contrast, Sharpness and Color preset
  (sRGB, 6500K, User 1 and so on) for that screen. Click it again to close it.
- Minibar only reads these when you open the drawer, so the Displays page and
  the tray slider open just as fast as before. Built-in laptop screens and
  monitors without these settings don't show the button.
- Changing the color preset also refreshes Contrast and Sharpness, since many
  monitors change them with the preset.

NEW IN 2.4.0: Scheduled dimming, quick display controls & hub shortcuts
- Night schedule (Displays page, off by default): slowly dims your screens between
  a start and end time (overnight schedules like 22:00 to 07:00 work automatically).
  Pick Instant, 15 min, or 30 min fade, set one night brightness or a different
  level per screen, and optionally pause while gaming or watching fullscreen videos.
  Moving any brightness slider manually pauses the schedule until the next cycle.
  Inside the night window, turning it on, picking Instant, changing the times or
  dragging Night brightness applies right away, and every screen goes to exactly
  the night level, even if that's brighter than it was.
- Dim now (side menu and Displays page): one click drops your screens to your
  night level; click again to restore the exact brightness each display had before.
- Sync brightness (Displays page, when 2 or more screens are connected): one master
  slider to adjust all displays together. The laptop's brightness keys and Windows
  Quick Settings now move your other screens too, and the Displays page and tray
  slider follow them right away.
- Refresh rate switcher: monitors with multiple refresh rates show a clickable Hz
  pill on their card (tested safely before applying).
- External input switcher: monitors that support DDC/CI input switching show an
  input dropdown on their card (e.g. HDMI 1, DisplayPort 1, USB-C).
- Update all on the Apps page: when 2 or more updates are ready, update all apps
  one by one from the top of the Apps page (Pour is deferred if busy, Minibar
  updates itself last).
- What's new preview: release summaries appear right on update cards with a Read
  more toggle. What's new opens as a card inside the Minibar window.
- Apply theme & colour to all apps (Settings): copy your current theme and accent
  colour to your installed drink apps in one click, or turn on Auto-sync.
- Fixes: restoring Minibar from the tray no longer flashes white or black, and
  clicking an open dropdown closes it instead of reopening it.
- Copy debug info (Settings): copy Minibar, Windows, app versions, display summary
  and recent errors (with your Windows username hidden) to paste in Discord.

NEW IN 2.3.1: Warm Light theme
- Light mode now uses a subtle warm rose-clay palette instead of plain grey and white,
  including the window title bar, cards, buttons and borders.

NEW IN 2.3.0: Brightness slider in the tray
- Settings has a new switch, "Brightness slider in tray" (off by default). Turn it
  on and Minibar gets one tray icon (the same one "Minimize to tray" uses).
- Click the icon: a small window opens above the tray with a slider for every
  screen, with its name and percentage. Drag, use the mouse wheel or the arrow keys.
  Esc, clicking somewhere else or clicking the icon again closes it.
- Screens that don't allow it say "Brightness unavailable" and why (for most
  monitors: turn on DDC/CI in the monitor's own menu).
- Right-click the icon: Open Minibar or Exit.
- While it's on, closing the window keeps Minibar in the tray. Exit really quits.
  Opening Minibar again brings the window back.
- "Start Minibar with Windows (hidden in tray)" goes on with it, so the slider is
  there after every restart. You can turn that off on its own. Turning the slider
  off removes the start-with-Windows entry too.
- Nothing runs while the slider window is closed. Screens are only read when you
  open it.
- Minibar.exe --exit closes a running Minibar, also while it's hidden in the tray.

NEW IN 2.2.0: Memory
- A new Memory page (left menu, or Ctrl+4), between Displays and Settings.
- On top: how much RAM is in use out of the total, as a percentage and a bar.
- Below: the 10 apps using the most memory. All the windows and helpers of one app
  count as one row (all of Brave is one Brave row). The numbers are close to the
  Memory column in Task Manager.
- Close asks the app to close the normal way (drink apps close themselves cleanly).
  If it's still open after a few seconds (it may be asking you to save, or it only
  hid in the tray), the button turns into Force close. Force close always asks first,
  because anything not saved in that app is lost.
- Windows itself, Explorer, services, security software, other users' apps and
  Minibar are never listed, so they can't be closed from here.
- Clean RAM frees memory Windows is holding on to, like common RAM cleaners. Windows
  asks for admin once each time; say No and nothing changes. Afterwards it shows the
  real result: memory in use before and after, and how much was freed. If little or
  nothing was freed, it says so. It only runs when you press it, never by itself.
- The page only reads memory while it's open. On other pages it does nothing.
NEW IN 2.1.1: Theme
- Settings has a new Theme picker: Dark, OLED or Light. It changes the whole window
  right away (Apps, Updates, Displays, Settings and the title bar).
- Dark is the look Minibar always had, and stays the default.
- OLED is pure black, with near-black cards and thin borders. Nice on OLED screens.
- Light is the Windows 11 light look: light grey window, white cards, dark text.
- Your accent colour works with all three. The choice is saved as theme= in
  settings.ini (dark, oled or light).
NEW IN 2.1.0: Displays
- A new Displays page (left menu, or Ctrl+3) with one card per screen, the main
  screen first: its real name (like "Odyssey G50SF", not "Generic PnP Monitor"),
  resolution, Windows scale (100%, 150%...) and refresh rate.
- A brightness slider on every card. A laptop screen uses Windows' own brightness;
  an external monitor is set over its cable (DDC/CI). Drag it, use the mouse wheel
  over it, or click the card and use the arrow keys.
- No slider on a monitor? It says "Brightness unavailable (DDC/CI)": turn on DDC/CI
  in that monitor's own on-screen menu, then press Refresh. Some TVs, docks and HDR
  modes don't allow it at all. Its other details still show.
- Plugging a screen in or out, or changing its resolution, refresh rate or scale,
  updates the cards by themselves. Refresh (or F5) reads everything again, including
  brightness you changed with the monitor's buttons. Display settings opens Windows'
  own display page (to change resolution, scale or layout).
- Nothing about screens is read until you open the page, and Minibar never changes
  brightness on its own.
- Keys: Ctrl+1 Apps, Ctrl+2 Updates, Ctrl+3 Displays, Ctrl+4 Settings.
NEW IN 2.0.0: Refill joins
- Refill (download sorter) is the 6th app, right below Pour. Install, Start, Stop,
  Open, Start with Windows, updates, backups and the Start menu shortcut all work for
  it like for the others. Start opens Refill's window; in the background only its
  small hidden watcher runs.
- A fresh Refill (1.1.0 and newer) makes its own folder, C:\Users\<you>\Refill, and
  sorts into it. Nothing to pick on first start.
- Fixed: an app could show "Not running" while it was running, when it ran from a
  leftover copy like Juice.old.exe. Minibar now sees it, and never picks or starts
  an .old copy again.

NEW IN 1.9.0: the side menu shows more
- Devices: battery levels from Juice (up to 4), red at 20% or lower, a bolt while
  charging. Needs Juice 1.4.0 or newer, running. Hidden when Juice is closed or sees
  no devices. In a small window it keeps the lowest batteries.
- Refill: if Refill is running, what it sorted today and the last file it moved,
  with Undo (puts that file back) and Pause (1 hour) / Resume.
- Update card at the bottom: "2 updates ready" with an Update all button, or
  "All up to date", and when Minibar last checked. Update all updates every app the
  usual way (Pour still waits for its downloads) and Minibar itself last.
- A number on the Updates tab when updates are ready.
- Everything updates by itself while Minibar is open. A missing or broken status
  file just hides its block.

INSTALL (two ways, both update themselves the same way)
- Setup: run Minibar-Setup-x.y.z.exe and click Install. It installs just for you (no
  admin) into %LOCALAPPDATA%\Programs\Minibar, adds Minibar to Start (and the desktop
  if you want), and lists it in Settings > Apps > Installed apps so it uninstalls
  cleanly. Running a newer setup later updates it in place.
- Portable: put Minibar.exe anywhere and run it. Nothing gets installed.
- Already using the portable Minibar? Run the setup: it closes Minibar, installs it and
  opens it again. Your settings carry over. The old Minibar.exe can be deleted afterwards.
- Uninstall (setup copy only): Settings > Apps > Installed apps > Minibar > Uninstall.
  Your drink apps stay installed. Minibar's settings stay too unless you tick "Also delete".

OPEN IT
- Double-click Minibar.exe (or Start > Minibar). It's a normal window: open it, use it, close it.
  No tray icon, nothing running in the background once it's closed.
- First run only: if Windows SmartScreen shows up, click "More info" then "Run anyway".
- Opening Minibar again while it's open just brings the window back.
- Optional: Settings > "Minimize to tray". Then minimizing hides Minibar to a tray
  icon (left-click it to bring Minibar back; right-click for Check for updates / Exit).
  The icon only exists while Minibar is hidden. Off by default.

EACH APP CARD
- Status: Running (and for how long), Not running, or Not installed (with an Install button).
- Version of the exe Minibar found, and a line on what the app is best at.
- Start / Stop. Stop closes the app and anything it started (Pour's downloads,
  Fizz's PresentMon) and clears its tray icon. Fizz runs as admin, so stopping it
  shows one admin prompt.
- Start with Windows: the same switch the app has in its own settings, so the two
  always agree. Minibar remembers the app's own startup command while it's off and
  puts it back exactly when you turn it on again (Juice keeps its --autostart).
  Fizz starts through its "Fizz" logon task; switching that needs one admin prompt,
  and the task has to be set up in Fizz itself the first time. Blend has no switch:
  it's a video player with nothing to start in the background.
- Folder: shows the exe in File Explorer.  Data: the app's settings folder.
  Log: opens crash.log (Juice: juice.log). A red dot on Log means the app logged a
  crash in the last 7 days.
- Locate: point Minibar at the exe yourself if it picked the wrong copy or can't find it.

FIZZ
Before you start Fizz the card shows what it needs: the PawnIO driver (with an
"Install PawnIO" button when it's missing and the installer is in Fizz's tools
folder) and the anti-cheat note: the overlay doesn't touch games, but FACEIT's
anti-cheat may block the PawnIO driver, so close Fizz before FACEIT matches.

UPDATES (new in 1.1)
- When Minibar opens it asks GitHub (github.com/iiiPingo/<app>) what the newest
  release is, at most once an hour. "Check now" on the Updates page asks right away.
- A newer version shows as an "Update to vX" button on the app's card and on the
  Updates page. One click: Minibar downloads it, checks it really contains the app,
  keeps a copy of the old files and puts the new ones in place of the old exe.
- If the app is open, Minibar closes it (asking it to close cleanly first), updates it
  and opens it again the way it was running (Pour and Pulp in the tray, and so on).
- Pour in the middle of a download is the exception: the button turns into "Updates
  after downloads finish", and the update goes in by itself once the download is done.
  Click it again to cancel. Blend waits the same way while it exports a video.
- Leftover <App>.old-*.exe files in an app's folder are deleted once the app is closed.
- If anything goes wrong halfway, every file is put back and the app is started
  again as it was. Your settings live in %APPDATA% and are never touched; .ini, .log
  and database files in the app's folder are skipped too.
- "Restore vX" goes back to the version you had before (the last 3 are kept in
  %LOCALAPPDATA%\Minibar\backup, "Old versions" opens that folder).
- "Auto" per app (off by default): install that app's updates by itself whenever
  Minibar finds one.
- "What's new" opens the release page.
- Minibar can update itself the same way once it's on GitHub.
- Juice's releases are on GitHub too; Echoa's live in the old "sip" repo.

HOW MINIBAR FINDS THE APPS
In this order: a file you picked with Locate, the running app, its
start-with-Windows entry, then the newest copy in C:\Claude Projects or
Downloads\<App> (or loose in Downloads, like "Pulp (2).exe"). Backups folders and
*.old.exe files are skipped. A renamed exe counts when its version info says it's the app.
Refresh (or F5) looks again.

KEYBOARD
F5 refresh  ·  Ctrl+1 Apps  ·  Ctrl+2 Updates  ·  Ctrl+3 Displays  ·  Ctrl+4 Settings  ·  Esc close

SETTINGS
Accent colour (the family swatches, or your own), Minimize to tray, Check for
updates when Minibar opens, Look again, Forget picked locations, Open data folder.

FILES
%APPDATA%\Minibar\settings.ini   accent, window position, tray, checkupdates,
                                 path.<App>= (Locate), run.<App>= (startup command
                                 kept while it's off), auto.<App>=, rel.<App>= (last
                                 release seen on GitHub), skip.<App>= (a release you went
                                 back from: Auto skips it)
%APPDATA%\Minibar\crash.log      if something goes wrong, look here
%LOCALAPPDATA%\Minibar\backup   old versions kept by updates (3 per app)
%LOCALAPPDATA%\Programs\Minibar Minibar itself, when installed with the setup

NEW IN 1.8.0
- New font: Lexend, a bit bolder and easier to read. It's built into Minibar, nothing gets
  installed on your PC.
- Fizz and Pulp: Start now also opens them (Pulp's panel, Fizz's settings), so you can see
  they started. While they're running, an Open button brings their window back.
- Shorter Fizz note: one line about PawnIO and FACEIT.

NEW IN 1.7.2
- Renamed downloads work: "Pulp (2).exe" or "Minibar (1).exe" (what Discord and browsers
  save) is found, shown as running, stopped and updated like the normal name. Minibar checks
  what the exe really is, not what it's called. Locate accepts them too.
- Updating a renamed Minibar no longer fails with "The system cannot find the file
  specified". It keeps its name, and if the new version can't start, the old one is put back.
- A loose Minibar.exe (in Downloads or on the Desktop) only replaces itself when it updates.
  Your other files there, like a README.txt, are never touched.
- Opened Minibar straight from the zip? It says so, installs apps into
  %LOCALAPPDATA%\Programs instead of a temporary folder, and asks you to extract it before it
  updates itself.
- Restore + Auto: after "Restore vX", Auto no longer puts the version you left straight back.
  It waits for the next release (Update still works if you click it).
- Pour's "updates after downloads finish" now also goes in while Minibar is minimized.
- Fizz closes cleanly when you press Stop or update it, with no admin prompt. The admin
  prompt only shows if Fizz is still open 4 seconds later and has to be force-closed.
- Stopping an app no longer shows a surprise admin prompt.
- Closing Minibar while an update is running: it finishes the update first (hidden), then
  closes. The setup waits for it too, instead of closing Minibar halfway.
- Smaller fixes: leftover tray icons after a force-close, a settings restore that could
  delete saved old versions, settings that could be lost when switching Start with Windows,
  less work while the window is open.

NEW IN 1.7.1
- Settings shows the plain version number (no build code after it).

NEW IN 1.7.0
- Update closes the app for you: one click closes it, updates it and opens it again.
  No more "Updates when you close it". Auto updates work the same way. Pour waits
  until its downloads are done, so nothing gets cut off.
- Minibar-Setup: an installer for anyone who'd rather have Minibar in Start and in
  Installed apps (with a proper uninstall). The plain Minibar.exe still works exactly
  as before, and both kinds keep updating themselves from GitHub.
- Minibar remembers where it last found each app (seen.<App>= in settings.ini), so moving
  Minibar to a new folder, or installing it with the setup, doesn't lose your apps.
- When installed with the setup, the version in Installed apps follows Minibar's updates.

NEW IN 1.6.3
- The line under the title on Apps and Updates is no longer cut off at the bottom.
- The accent colours in Settings stay visible when you make the window wider.
- Simpler highlights on the cards: Fizz "easy to customize", Echoa "quick mic mute",
  Pour without the yt-dlp line.

NEW IN 1.6.2
- Apps that aren't installed show their real logo (a little faded) instead of a letter,
  and say "Not installed" instead of "Not found".

NEW IN 1.6.1
- Minibar.exe works on its own (no zip needed, e.g. sent over Discord). If it sits
  loose in a folder like Downloads, installed apps go right beside it (Downloads\Pulp).

NEW IN 1.6
- Install: an app that isn't on this PC gets an Install button on its card. Minibar
  downloads it from GitHub, puts it in a folder next to Minibar's own (e.g.
  Downloads\Minibar -> Downloads\Pulp) and starts it. Fizz is installed but waits for
  you to read its notice and press Start. So a new user only needs Minibar.

NEW IN 1.5
- Updates wait until you close the app: Minibar never closes an app to update it.
  Close it and the new version goes in by itself (old exe out, new exe in).
- Leftover .old exe files are cleaned up once an app is closed.
- Your apps show up in Windows search. Minibar adds a Start menu shortcut for each app it
  finds (and for itself), with the app's icon, and keeps it pointing at the right exe.
  Settings > "Show the apps in Windows search" turns it off and removes them. Shortcuts
  you made yourself are never touched.

NEW IN 1.4.5
- The scroll bar works on the Apps and Updates pages: drag it, or click along the right
  edge to jump there. It widens a little under the mouse.
- Touchpad scrolling follows your fingers directly (the glide stays for mouse wheels).

NEW IN 1.4.4
- The memory number is gone from the cards and the header. It never matched Task
  Manager closely enough to be useful; the uptime stays.

NEW IN 1.4.3
- Every app icon is the same size with the same soft shadow. Juice and Pour have a
  small transparent border in their icon files, which made them look smaller with a
  dark ring around them; Minibar now trims that border.

NEW IN 1.4.2
- Fizz is the last card (its notice sits at the end). The notice explains FACEIT in a line and has
  buttons for the official PawnIO and PresentMon downloads.
- The (i) on Juice's card is drawn centred.
- Smoother scrolling: each wheel notch glides for 220 ms, based on time, so a slow frame never jumps.

NEW IN 1.4.1
- Under each app's name: what it's best at, instead of the exe's path (Folder still opens it).
- The Running pill also shows how long the app has been running.

NEW IN 1.4
- Juice's card has an (i) next to its name: click it for the list of devices Juice can read.

NEW IN 1.3
- Settings > Back up settings: "Back up..." saves one zip with the settings of every
  app and Minibar (Pulp's link rules, Echoa's device names and volumes, Fizz's layout,
  Juice's devices...). Pulp's clipboard history, logs and downloaded tools aren't in it.
  "Restore..." shows what's in a backup, then puts it back: open apps close for a
  moment and start again. The settings it replaces are kept in
  %LOCALAPPDATA%\Minibar\settings-before-restore.

NEW IN 1.2
- Smooth scrolling (touchpads scroll by the pixel).
- Stop and updates ask an app to close cleanly ("<App>.exe --exit") when the app is new
  enough to understand it (Pulp 1.3, Echoa 1.6, Pour 1.2, Fizz 1.1, Juice 1.1), and only
  force-close it if that doesn't work.

THIRD-PARTY
Lexend font (Medium and Bold), Copyright 2018 The Lexend Project Authors, SIL Open Font
License 1.1 (Lexend-OFL.txt next to Minibar.exe).

BUILD
source\ is C# for .NET Framework 4.8. On Windows: dotnet build -c Release
