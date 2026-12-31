# LMU Active Reset v0.24.2 – Tutorial

LMU Active Reset saves the state of your car in an offline Le Mans Ultimate session and puts you back there with
one key or wheel button, so you can practise the same corner or sector again and again.

1. [Installing and starting the app](#1-installing-and-starting-the-app)
2. [Active Reset](#active-reset)
3. [If something goes wrong](#if-something-goes-wrong)

---

## 1. Installing and starting the app

Download **`LMU Active Reset Setup <version>.exe`** from the newest release on the repository's **Releases** page
(under *Assets*), double-click it and press **Install**. Nothing
has to be unpacked and no administrator rights are needed. The app appears in the Start menu (and on the desktop if you
keep that option). Windows may say "Windows protected your PC" because the setup is not code-signed:
**More info → Run anyway**.

- **Updating:** run the setup of the new version - it updates the installed app in place and keeps all your settings.
  Close the app first (also from the system tray).
- **Removing:** *Windows Settings → Apps → Installed apps → LMU Active Reset → Uninstall*. Your settings are kept
  unless you tick the option to delete them; practice logs in Documents are never removed.

You never have to build the app yourself - the setup on the Releases page is all you need. (Building from the source
code is only for changing the app; see `README.md`.)

The window has a menu on the left with the Active Reset pages. At its bottom, under **Copy log for help**, are
**Updates** and **Settings** (theme, Le Mans Ultimate folder, help & support, About). The **sun / moon** button at the
bottom switches between the dark and the light theme. Under **Settings → Appearance** you can also pick the accent
colour: Cyan, Red, Orange, Green or Pink.

The app looks for a new version by itself (when it starts and every 6 hours; full releases only). When there is one,
a card bottom right offers **Install update**, and the **Updates** page shows a *New* badge: the app closes, the new
version is installed and starts again with your settings. The **Updates** page also has:

- **Check for updates** - checks right away; and the switch for the automatic check.
- **Version history** - every version, pre-releases (test versions) included, with what changed in each
  (**What's new**). **Update to this version** installs a newer one, **Go back to this version** an older one. Your
  settings, sounds and saved checkpoints are kept either way.

Your settings are kept in `%APPDATA%\LMU Active Reset\` (`reset.json` for Active Reset, `config.json` for the
theme and accent colour).

---

## Active Reset

Active Reset saves the exact state of your car (a *checkpoint*) and puts the car back there with one button, so you can
practise the same corner or sector again and again. It only works **offline**: in an offline Practice session, with LMU
started **without Easy Anti-Cheat**.

The part that runs inside the game is the reset module of **Sector** by illandiii (MIT licence), in the build that also
restores Virtual Energy and the hybrid battery. The app starts it, talks to it and shows what it does.

### First time

1. Open the app; it starts on the Active Reset **Overview**.
2. **Setup**: check that your Le Mans Ultimate folder was found (**Find automatically** or **Choose folder…**).
3. **Controls**: pick your keys (default F6 save, F7 restore). Optionally press **Set button** and then the button on your
   wheel or button box you want to use. Turn the sounds on or off, and pick your own sounds if you like (see below).

There is no on/off switch: Active Reset is always on while the app is open and simply waits for LMU.

### Every session

1. Close LMU if it is running with Easy Anti-Cheat, then press **Open LMU without EAC** at the top of the Overview page.
   The folder it starts LMU from is shown next to the button; **Change** picks another one.
   The button first waits until Steam is logged in (it starts Steam if needed) and until Easy Anti-Cheat of an earlier
   LMU session has closed - otherwise Steam would restart LMU the normal way, with Easy Anti-Cheat. If that still
   happens, the Overview says so: close LMU, wait until it has closed completely and press the button again.
2. In LMU choose **Offline**, start a **Practice** session and drive out of the garage.
3. The status turns green (**Ready**) when the app is connected to the car. The checklist shows what is still missing.
4. Drive to where you want to start and press **F6** (or your wheel button, or **Save checkpoint**). Wait for
   *Checkpoint saved* and the sound.
5. Drive the corner. Press **F7** to go back and try again.

### Race sessions and the system tray

**Sessions:** by default Active Reset works in every **offline** session of a race weekend – Practice, Qualifying, Warm-up
and Race. Only **your own car** is saved and restored: AI cars keep driving and the timing keeps running, so a restore in a
race changes your gaps and can make lap or sector times look odd. Saving and restoring pause during a formation lap, a
full-course yellow and after the finish; moving on to the next session clears the checkpoint. After **Restart Session** you
can still go back to your checkpoint, once the race is green (exact restore only). **Formation lap (test)**, off by
default, also allows saving and restoring during the formation lap; LMU may give a penalty for it. Switch it back to Practice
only under *Active Reset → Setup → Sessions & window*.

**System tray:** minimizing the window hides it to the notification area (next to the
clock). Active Reset keeps running, including keys and wheel buttons. Double-click the Active Reset icon to open the window
again; right-click it and choose **Exit** to close the app. Switch this off on the same Setup card.

### Overlay

*Active Reset → Overlay* can show a small status window on top of LMU. It is **off** until you switch on
**Show the status overlay** at the top of that page (the same switch turns it off again). It shows: **Ready**, **Checkpoint ready** (with the number of
restores), **Paused**, **Connecting…**, **Waiting**, or a warning. After a save, restore or rejected press it lights up
briefly (cyan, violet, red).

- **Move it:** press **Move overlay** - the overlay appears (also without LMU) and can be dragged with the mouse, even
  when it is locked. Press **Done moving** when it's in place (or right-click it → *Done moving*). The place is
  remembered; **Reset position** puts it back at the top centre of the screen.
- **Size** and **Background** (how see-through it is) are sliders. **Only while LMU is running** hides it otherwise.
- **Hide in the menus** (on by default): the overlay disappears in LMU's menus, the garage screen, monitor and pause
  screen, and comes back half a second after you drive again. In the pit lane it stays visible. If LMU gives no data (for example
  right after an LMU update) the overlay simply stays visible.
- **Lock position** makes it click-through, so a stray click lands in the game. **Move overlay** unlocks it until you
  press **Done moving**.
  Right-click the (unlocked) overlay to lock or hide it, or to open the app.
- It never takes the focus away from LMU, so keys and wheel buttons keep working, and it stays when the app is in the tray.
- Set LMU's display mode to **Borderless** or **Windowed**: Windows can't draw anything over a game in exclusive
  fullscreen.

### Pause after a restore

Want a moment to get ready? Set **Pause** on the **Restore** page or the **Overlay** page (it is one setting, shown twice),
up to 10 seconds. **Instant**, the lowest position, means no pause.

- The car goes back to the checkpoint first. Then LMU waits, without its pause menu, and goes on at the saved speed.
- **Press Restore again** during the countdown to drive on at once. You can't save a checkpoint during it.
- The **countdown** shows on the status overlay, so switch that on to see it. The **Countdown sounds** switch,
  the **Sound** (ten to choose from, **Play** lets you hear it) and the **Volume** are on the Overlay page. The sounds are
  off until you switch them on.
- Your **wheel has no force** during the pause. Hold it the way you need it when the driving goes on.
- Everything in the session waits, also other cars and the clock. The attempt timer starts after the pause.
- With *Exact restore after the pits* switched off, only the position restore pauses.
- If the app closes or stops answering during the pause, LMU goes on by itself.

### Attempt timer and practice log

Every save and every restore starts an **attempt**. The attempt is timed until the car has driven the **finish distance**
past the checkpoint (400 m by default). The last card on the Overview page shows the running attempt, a progress bar, the
best time and how many attempts finished; restoring before the finish counts as an attempt that did not finish.

**Practice log** (at the bottom of the Active Reset menu) lists every checkpoint of the session with all its attempts, the best one
highlighted, the difference to the best and the average.

- **Finish of an attempt**: type the distance in metres, or drive to the point where an attempt should end (for example the
  exit of the corner) and press **Set at the car's position**.
- **Export as CSV** saves the log in `Documents\LMU Active Reset\Practice logs` (opens in Excel) and shows the file.
- **Clear log** starts again.

The times come from the car's position on the lap, which LMU reports through its local web interface (the same one Active
Reset already uses). They are accurate to a few hundredths of a second – good for comparing your own attempts. The log is
kept while the app is open; export it to keep it.

### Custom sounds

Under **Controls → Sounds** every sound (*Checkpoint saved*, *Checkpoint restored*, *Rejected*) can be replaced:
press **Choose file…** and pick a WAV, MP3, M4A, AAC, WMA or FLAC file (the file browser starts in your Music folder).
The app converts it to a WAV file and keeps that copy in `%APPDATA%\LMU Active Reset\sounds`, so you can move or
delete the original. Only the first 5 seconds are kept - short sounds work best. **Play** plays the sound you will hear
in the game, **✕** goes back to the default tone. A new sound is used straight away, also while you are driving.

Every sound also has its own **Volume** slider (0–150 %, 100 % = as recorded). It works for the default tones and for
your own files; when you let go of the slider you hear the sound at the new volume, and the game uses it straight away.
Above 100 % very loud sounds can distort - lower the volume of the file instead if that happens.

### Exact restore and position restore

You use Active Reset the same way everywhere: save, drive, restore. Behind it there are two kinds of restore, and the
app picks the right one by itself. The **Checkpoint** card shows which one your checkpoint gets (*Type*).

- **Exact restore** - the car comes back exactly as it was: every moving part, the suspension, the tyres, the engine
  and gearbox, and damage. This is what you get on the LMU versions Active Reset fully supports.
- **Position restore** - the car is put back at the checkpoint with its **direction, speed and gear**, and the car
  values the app has learned: **fuel, virtual energy, battery, temperatures, tyre temperatures, tyre wear and the pit
  limiter**. Not restored: damage, and the car's movement in a corner (it is placed moving straight ahead and settles
  within a moment). Used after the pits (see below) and on LMU versions the exact restore doesn't support yet - for
  example a new LMU update before the app has caught up (blue banner on the Overview,
  "ACTIVE RESET · POSITION" on the overlay).

About the position restore:

- **Offline Practice only**, and only **on track** (drive out of the garage first).
- The car values are learned while you drive (the **Restore** page shows how far it is). On LMU versions with an
  exact restore the app already knows where to look, so even the first car is usually ready after a short drive.
  Otherwise the first car takes a few laps; every next car (and every livery or team) starts from what the earlier cars taught the app and is usually
  ready after a short drive. After an LMU update they are learned again. For the pit limiter on the first car: switch
  it on and off a few times while driving.
- You can restore while steering, braking or on the throttle: the inputs act on the car as soon as it is back. (Under
  **Restore** you can make it wait for released pedals and a centred wheel instead.) A restore takes about two seconds,
  while the app checks that the car landed where it should.
- The lap you were on is discarded; your next timed lap starts when you cross the line.
- After a restore the app watches the restored values for a few seconds. If LMU sets one again right away (it does this
  with the battery just after leaving the garage), the app puts it back once and says so in the Activity list. A value
  that does not stay at all was learned at a copy LMU only shows; the app then looks for the real place again (the
  Restore page says "learning again").
- If neither restore recognises your LMU version, the Overview says so: switch LMU back to the normal build in Steam
  (*Properties → Betas → None*), or wait for an app update.

### The lap count after a restore

Restoring to a checkpoint before the start/finish line and crossing it again would make LMU count that lap again. The
app puts LMU's lap counter back to the lap of the checkpoint after every restore, and keeps the time into the lap as it
was at the save - so the standings show the laps you really drove. The lap after a restore is not timed (LMU shows no
lap time for it); the next full lap is. To turn this off: **Restore → Restore the lap counter**.
LMU's fuel and virtual-energy laps-left estimate is put back with every restore too (on or off): LMU averages what the
last laps used, and every crossing of the line after a restore used to count as a lap that used almost nothing. Now the
estimate is what it was at the save, and the next crossing counts the lap from the checkpoint's lap. (LMU V1.5 hotfix 2;
the Copy log's lap-count.log says what was done.)

### Through the pits (setup changes)

You can save a checkpoint, drive into the garage, change the setup and go back out to that same checkpoint:

1. Save the checkpoint on track as usual.
2. Drive to the pits / garage, change the setup (or fuel, tyres) and drive out again.
3. Press **Restore** once you are driving. The Checkpoint card shows *From before the pits*. If you press it during
   LMU's countdown after leaving the garage (when LMU still holds the brakes), the restore waits until the countdown is over.

When you leave the garage, LMU rebuilds the car with the new setup, and an exact checkpoint can't move to a rebuilt
car. So with every save the app also keeps a position-restore copy of the checkpoint, taken at the same moment; after
the pits Restore uses that copy. The car values come back as they were when you saved, not what you changed in the
pits. Save again on track to get the exact restore from then on.

An exact restore from the pits also ends LMU's "in the pits" state, so LMU does not give a pit speeding penalty on track.
A checkpoint you saved in the pit lane keeps that state.

Offline Practice only. The copy belongs to the session, track and car it was saved in. You can switch it off under
**Restore → Keep the checkpoint through the garage**.

(Technical: the exact restore is the reset module of Sector by illandiii, the position restore the reset engine of
Inactive Reset by Kyraws - both MIT licence. Copy log uses these names.)

### Saved checkpoints (come back another day)

A checkpoint normally belongs to the session you saved it in. On the **Saved** page you can keep it on disk:

1. Save a checkpoint on track as usual.
2. Open **Saved**, type a name (for example *Turn 1 braking*) and press **Keep**. Without a name it gets the track
   and the time.
3. In a later session, drive on the same track with the same car and press **Drive here** next to it. You are put
   there at once, and **Restore** (key, wheel button) takes you back to it from then on. Saving a new checkpoint
   replaces it as usual.

**Fast restore (test):** Restore → Options, off by default. The same exact restore with a much shorter freeze. Switch it on
to try it; if anything looks wrong, switch it off and send the Copy log (it lists how long every restore took).

**Exact saved checkpoints:** with **Exact restore after the pits** switched on (Restore → Options, on by default) when you save and
keep a checkpoint, Sector's exact copy is kept too (the list shows "exact (Sector)"). **Drive here** then restores it
exactly - tyres, brakes, fuel, energy, engine - like a restore after the pits: the suspension follows the setup you
drive now. It needs the same car and track; when Sector refuses it (another tyre
compound or engine configuration, for example), the checkpoint is restored as a position restore, with the speed,
gear and car values it was kept with.

The **Track** list at the top of the saved checkpoints shows each track with how many checkpoints it has; it starts on
the track you are on. Checkpoints made with another car, or on another track, can't be used there (the pose and the speed belong to that car). **After an LMU update the saved checkpoints are
deleted:** their tyre pressures, rims, fuel and other car values can't come back on another LMU version, so the app
removes every saved checkpoint that wasn't kept on the LMU version you start (the activity list says how many). Keep
new ones after each update. **Open folder** shows the files: one
`.json` per checkpoint (and a `.carstate` with its car values) - copy them to a teammate's folder to share them.

### “Save rejected … Code 9300x”

Active Reset checks the whole car before it saves a checkpoint, and refuses when something does not add up. That is a
safety check, not a crash - Active Reset keeps running. The most
common one is **Code 93008**; its check number says why:

- **check 9319** - the car is out of fuel. Refuel it (or restore an earlier checkpoint), then save again.
- **check 9311-9325, 931 or 933** - LMU has marked damage or a mechanical failure on the car (the message names it);
  **check 932** - the suspension geometry is out. Repair the car in the pits, then save again. LMU can keep the mark on a
  repaired car - restarting the session clears it.
- **check 934-936**, or no check number - the car's state could not be read consistently at that moment (for example
  just after leaving the garage or the pits). Drive on for a moment and press save again.

Other codes say what to fix (for example: repair the car first). If a save keeps being rejected, press **Copy log** and
share it.

### “Restart LMU – an old reset connection is still open”

LMU still holds a reset connection that was never closed properly. Typical causes: the **Sector** app was connected at the
same time, two apps with Active Reset were open, or a connection was cut off (app force-closed in Task Manager, a crash, the PC went
to sleep). Only restarting LMU clears it:

1. Close the Sector app completely (also from the system tray) and any other copy of Active Reset.
2. Quit Le Mans Ultimate.
3. Start it again with **Open LMU without EAC** – Active Reset connects by itself when you drive.

LMU Active Reset does not connect while Sector or another reset listener is running (it tells you so), and it can only be opened
once, so this should not happen again. Use one reset tool at a time.

### Good to know

- The **keys** only work while LMU is the active window. **Wheel buttons** work while connected, whatever window is active.
  Every button of a wheel or button box can be used. The app only reads the buttons; LMU uses the wheel as normal.
- Save with a healthy car, and wait until a crash is over before you restore. Damage repair is experimental.
- **A car that lost a wheel or a part can't be restored** - the restore is rejected (restoring it could crash LMU).
  Damage the restore can't undo is rejected too: bodywork damage since the save on LMU versions without the bodywork
  restore, and a flat tyre with the position restore. Repair the car in the pits (or restart the session) and save again.
- A checkpoint is lost when the session changes or the game rebuilds your car (for example after going to the garage).
  Save a new one.
- Don't run Sector and LMU Active Reset at the same time. If LMU already has Sector's module loaded, restart LMU.
- After an LMU update the module may not support the new game version. Active Reset then refuses to connect (it never
  writes into an unknown game version). A new module version is needed.
- If something goes wrong, **Copy log for help** (sidebar) or **Copy log** (Setup) puts everything needed for help on the clipboard;
  **Setup → Open reset logs** opens the logs folder and the **Activity** list on the Overview page shows the latest
  messages. **Reconnect** starts the connection again.
- Closing the app first disconnects Active Reset from LMU (this can take a few seconds); it never stops in the
  middle of a restore.

### Telemetry: MoTeC laps

The **Telemetry** page (left side) has two tabs: **Logger** (below) and **MoTeC tools**. The MoTeC tools are two tools. Both write a new file and never change the original. Pick a file with
the buttons, or drag MoTeC logs (`.ld`) and LMU recordings (`.duckdb`) onto the app window - several at once is fine.
The results (laps with LMU's lap number, where they start in the log, and their times) stay on the page, with
**Show in folder**.

The file chooser opens in the folder of your newest log (or recording), so the one to fix is usually at the top. Its
shortcuts on the left go straight to **Last used** (the folder you fixed or converted from last), **DAMPlugin logs**
(the folder in DAMPlugin.ini, inside the LMU folder), **App logger** (the logger's folder), **LMU recordings** and
the **LMU folder**.

- **Fix a MoTeC log…** - a MoTeC logger marks the laps late or not at all after a restore, so full laps show cut in MoTeC.
  The fix writes "… (laps fixed).ld" next to the log, with every lap starting where LMU timed it and every restore as
  the end of a lap.
- **Convert an LMU recording…** - LMU can record telemetry itself (a `.duckdb` file in LMU's `UserData\Telemetry`
  folder). The converter turns a recording into a MoTeC log (`.ld` with its `.ldx`) with the channels and names MoTeC
  workbooks for LMU recordings use (Engine RPM, Throttle Pos, Tyre Temp Inner FL, Susp Pos FL, ...) and a lap at every
  line crossing. The file is saved in `Documents\MoTeC` (or next to the recording) with the recording's name. Convert
  after the session: LMU keeps the file open while it records.
  - **All channels** adds everything else LMU recorded (virtual energy, battery, regen, force feedback, tyre rim
    temperature, ...) under LMU's own names. The usual channels stay the same; the file gets bigger.
  - **Car setup** - LMU stores the setup you drove with in the recording. The result shows it, and **Save setup (.svm)**
    writes it as a setup file next to the converted log. To load it in LMU, copy it into the track's folder in
    `UserData\player\Settings`. The tyre compound is not in it. If no setup of that car is on the PC, LMU may not accept
    the file for the car (the app says so).
- The lap fix uses LMU's lap start times: from the log itself when the logger records Lap Start Elapsed Time to the
  millisecond, else the ones the app keeps while it runs. Either way every lap start is exact; with neither, laps LMU
  did not time (invalid laps) are within 0.02 s.

### Telemetry logger

The **Logger** tab of the **Telemetry** page logs every run in LMU as a MoTeC log (`.ld` with its `.ldx`), with the same channel
names, short names and units as the team's previous logger, so MoTeC workbooks keep working. Switch **Log telemetry**
on, or press **Ctrl+M** while LMU is running (the key can be changed). A run starts when you get in the car and is
written when you leave it (back to the monitor or the garage), in `Documents\MoTeC\Logs` by default.

- It reads LMU's official shared memory (nothing inside the game): every telemetry frame of your car, 100 a second.
  LMU updates the force feedback there with each frame, so it changes 100 times a second in the 400 Hz channel.
- Laps start exactly at LMU's lap start time and split beacons sit at LMU's sector times, so the laps in MoTeC are
  LMU's own, as in the team's previous logger (and its splits, which came a second late, are on time). A restore that
  puts the car back before the line gives a new lap when the car crosses it again, as in LMU. The half second LMU
  leaves out of its shared memory during a restore is filled with the values before it, so the log keeps LMU's clock.
- **Data rate** Full logs every channel at its full rate; Normal, Low and Minimum log less often to keep files small.
- **Channels:** the base groups are always logged, the extra groups can be switched off. *Normal* stores 16-bit values
  (small files), *Precise* 32-bit floating point, *High range* 32-bit values scaled to each channel's range. The
  session clock channels always keep their milliseconds.
- **Advanced…** (in Channels) sets the rate of each channel: *Data rate* (it follows the Data rate setting), *Off* for
  extra channels, or 1 to 100 Hz (force feedback up to 400 Hz). The page shows about how many MB an hour of driving
  takes; a change is used from the next run on. **Reset all to data rate** undoes them.
- **Keep a log when:** every time you get in the car, or only when the car moved, left the pits, started or completed a
  timed lap.
- Files: a subfolder per car class and per track, and a file name made of `<date> <time> <track> <session>
  <vehicle> <driver>`. The page lists the logs written since the app started, with **Show in folder**.
- The hybrid channels (battery, motor) are left out for cars without a hybrid motor.
- Size: at Full with every group on, about 50 MB per 10 minutes of driving. The run is kept in a temp file while you
  drive and written when it ends.

### Balance of Performance (BoP)

The **BoP** page shows LMU's Balance of Performance for every track, for Hypercar and LMGT3: minimum weight, power at
both power stages and where they change, deploy speed, stint energy and docking time (Hypercar), and the rear wing and
ride height limits (LMGT3). Changes from the previous BoP are marked in red (slower) and green (faster), as in LMU's own
document. Click a column to sort by it.

While you drive, the page follows LMU: it opens on your track and class and marks your car (with a summary of its
numbers at the top). Pick any other track or class to look around; **Back to my track** follows the game again.

The numbers come from LMU's official BoP document. They come with the app and are kept up to date from the app's GitHub
page (checked when you open the page, at most every 6 hours, or with **Check for a newer BoP**), so a new BoP doesn't
need an app update. Without internet the page shows the newest BoP it has.

### Backgrounds

**Settings → Background** puts a background behind the pages and, blurred, behind the menu: carbon fibre, brushed
aluminium, asphalt, dark wood or space, or one that moves - RGB wave (rainbow or a colour of your choice, like a gaming
keyboard), drifting stars, aurora, racing line or rain on glass. **Dim the background** keeps text easy to read.

**Accent colour:** pick one of the colours, or the last swatch for any colour you like. With a background chosen,
**Match the background** offers a colour that goes with it.

Moving backgrounds stand still while LMU is running, so they take nothing from the game (switch on **Keep it moving
while LMU is running** to change that). They also stand still while the window is hidden and when Windows is set to
show fewer animations.

---

## Launch

The **Launch** page sets up an offline session and starts it, so LMU loads straight into the session. You can set
everything up with LMU closed: the page edits the app's own launch setup, and nothing changes in LMU until you press
*Start session*.

- **Tabs:** Track & car, Sessions, Weather, Opponents & rules, Advanced. Each tab shows a short summary of what's set.
  Assists aren't on the page: set them in LMU.
- **First time:** open LMU once with the app running (its main menu), so the app can read your cars and tracks. The
  launch setup then starts from what LMU has set, with a saturated track (Starting grip *Saturated*) that stays as it is
  (RealRoad time scale *Static*). *Copy from LMU* takes over everything LMU's menu has set at any time later.
- **"As in LMU":** a value you haven't set is left as LMU has it. The ‹ › arrows set it.
- **Option names:** the page has its own list of LMU's options. LMU only tells the name of the value that's set, so the
  page shows LMU's own words for every value it has seen in LMU's menu.
- **Weather:** per session: sky, rain chance and temperature, the same all through the session, or switch on *Changes
  during the session* to set the start, 25%, 50%, 75% and finish apart (LMU's weather slots). *Sunny*, *Cloudy* and
  *Rain* set the whole session at once; *As in LMU* leaves the session's weather to LMU. Temperatures can be typed.
- **Race length:** set in minutes on the Sessions tab.
- **Track names:** where LMU names a layout after its event ("6 Hours of Portimao"), the app shows the circuit with
  LMU's series instead ("Algarve International Circuit · WEC"); hover it to see the event name.
- **Car and livery:** pick the class, then the car, then the livery. LMU's series (with the year) is shown under each livery.
  - Chips above the liveries filter them: *Custom* (your team liveries and the Custom Team cars) or LMU's series (for
    example "WEC 2025" or "ELMS 2026").
  - *Team liveries* come from your teams in LMU's online service, which the app doesn't use. With the app running,
    click through your team liveries in LMU's own car picker: each one you click is added to that car's list, with its
    number and team name, and stays selectable on the page, also with LMU closed. *Name it* gives it a name; × removes
    one from the list.
  - *Custom Team #397 · plain* is the car team liveries go on, without a team livery. It's listed last.
- **Start session:** if LMU isn't running, the app opens it (without Easy Anti-Cheat). LMU's intro (logos, video,
  "Press any button") always takes about 23 seconds; the app sees the moment LMU's menu screen starts, presses Shift
  when "Press any button" comes up and loads the session right after, on any PC. Otherwise it waits for LMU's main
  menu. Then it puts your setup into LMU the way LMU's own Start button does and loads the session. If LMU is in a
  session, Start waits until you're back in LMU's main menu. Progress is shown in the bar at the bottom.
- **Presets:** *Save as preset* stores the launch setup as a file in `Documents\LMU Active Reset\Launch presets`.
  Choose a preset and press *Load* to put it into the launch setup. To share one, send the file; to use a teammate's,
  put the file in that folder (*Preset folder*). Presets saved by v0.21 still load (without their weather).
- **Open LMU without EAC** is also at the top of the Overview, always.

## If something goes wrong

| Problem | What to do |
|---|---|
| The window stays empty or says WebView2 is missing | Install the Microsoft Edge WebView2 Runtime (the app offers the download page) |
| Windows says “Windows protected your PC” | The program is not code-signed. Click **More info → Run anyway** |
| Anything else | Look at `error.log` in `%APPDATA%\LMU Active Reset` – it contains the technical details. **About → Open error log folder** opens it |

**Reporting a problem:** press **Copy log for help** (in the sidebar on every page, or *Settings → Help & support*)
and send it, together with what you did, to whoever helps you. The log contains the app and Windows version, the
Active Reset status and the latest lines of the error and reset logs; your Windows user name is left out. It is also
saved as `support-log.txt` (**Show log file**).

**Is my data sent anywhere?** No. The window and the app talk to each other inside the program; nothing goes over the
network.

## Credits

Active Reset uses the reset module of **Sector** by illandiii and, on other LMU builds, the
reset engine of **Inactive Reset** by Kyraws (both MIT licence); Sector's module uses **MinHook** (BSD licence).

## Licence and disclaimer

© 2026 anonymous developer - all rights reserved. LMU Active Reset is freeware (`LICENSE` has the exact terms). The
third-party software inside keeps its own licence: `THIRD_PARTY_LICENSES.txt`.

LMU Active Reset is a fan-made tool. It is not affiliated with, endorsed by or sponsored by Motorsport Games,
Studio 397, Le Mans Ultimate, the ACO or the FIA World Endurance Championship. All trademarks belong to their owners.
