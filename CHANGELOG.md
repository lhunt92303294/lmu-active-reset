# Changelog – LMU Active Reset

Newest first.

## v0.24.2

- **No more stuck reset after a failed connection.** When LMU was not running its physics yet while the app connected, the
  app asked you to restart LMU and nothing worked until then. It now checks that LMU is as it was and connects again by
  itself, a few times at most.
- **No long wait** when the connection has failed: Restore says at once what is wrong instead of after 15 seconds.
- **The checkpoint survives Restart Session**, and garage visits in Qualifying, Warm-up and Race. Same car, track and
  session, with LMU still open. After a restart, and outside Practice, only the exact restore runs. When it can't, the app
  refuses and keeps the checkpoint. The lap count of before the restart is not put back.
- Before the race is green the app says "Wait for the green flag".
- **Formation lap (test)**: a switch under Active Reset → Setup → Sessions & window to save and restore during the
  formation lap too. Off by default. LMU's starting order and race rules are not put back, so LMU may give a penalty.
- What a restore writes to the car, the order and the checks of the values are unchanged.

## v0.24.1

- **The pause after a restore works together with the exact restore.** In v0.24.0 it said "Not available right now", and the
  car drove on at once. The app looked for more places in LMU than the pause needs, and one of them can't be recognised
  while the exact restore is active. It now looks only for LMU's own pause switch, and still refuses when that is not
  exactly as expected. What a restore writes, the order and the checks are unchanged.
- The Copy log says how many exact restores the pause has seen and what the last pause did.

## v0.24.0

- **Pause after a restore.** The car goes back to the checkpoint first, then LMU waits up to 10 seconds, without its pause
  menu, so you can see what is ahead. Set it with the slider on the Restore page or the Overlay page (it is the same
  setting). It starts at **Instant**: no pause, as before. Press Restore again to drive on at once.
- **Countdown on the overlay** during the pause (when the status overlay is on).
- **Countdown sounds**: choose from ten, with a switch and a volume, on the Overlay page. Off until you switch them on.
- An attempt is timed from the end of the pause.
- What a restore writes, the order and the checks are unchanged. If the app closes or hangs during the pause, LMU goes on
  by itself. Your wheel has no force during the pause.

## v0.23.1

- **No more false pit speeding penalty after a restore from the pits.** After an exact restore from the garage LMU still
  had the car marked as in the pits, and gave "Speeding In Pitlane" on track a moment later. The exact restore now
  clears that mark together with the car, as the position restore already did. Everything else it writes is unchanged.
  If the mark is not exactly where and what the app expects, it is left alone. For a checkpoint you load from your list
  this works when it was saved at 120 km/h or more: otherwise the app can't tell that it was not saved in the pit lane.
- The Copy log says what was done with the pit mark.

## v0.23.0

- **Car setup from an LMU recording.** LMU stores the setup you drove with in its own recordings (.duckdb). After a
  conversion the Telemetry page shows it, and **Save setup (.svm)** writes it as a setup file. The tyre compound is not
  in it: LMU numbers it differently there.
- **All channels.** A new switch in the LMU-recording-to-MoTeC converter adds everything else LMU recorded, such as
  virtual energy, battery, regen, force feedback and tyre rim temperature (96 more channels). Without it the file is
  the same as before.
- **The position restore starts sooner**: it waits until LMU's clock moves instead of a fixed 0.05 s, and prepares with
  fewer reads. What it writes, the order and the checks before each value are unchanged.
- **The position restore tries again when a value doesn't match.** LMU's telemetry can be a step behind at the moment of
  the restore, and a value such as fuel was then left out. As long as nothing has been written, it now takes a fresh
  moment and tries again, up to two times.
- The Copy log shows how long LMU's physics stood still in a position restore.

## v0.22.11

- **Updating the app no longer needs a restart of LMU.** After an update with LMU still running, Active Reset refused to
  connect ("Unrecognized resident location ... Restart LMU"). It now recognises the part an earlier version left in LMU,
  checks that it has stopped and that LMU's own code is back in place, and connects. The checkpoint you had is gone after
  an update: save a new one.

## v0.22.10

- **Fixed: virtual energy and battery were not restored after the virtual energy had run out.** LMU keeps counting below
  zero when a car runs out of virtual energy, and the restore left out the energy values from then on: the car came back
  with its fuel but with 0 % energy, on every restore after it. They now go back to the checkpoint's values, also with
  the position restore.

## v0.22.9

- **Fixed: every save was refused after the car had run out of fuel.** LMU marks a car that runs dry as failed and keeps
  that mark after you refuel it in the garage, so each save was refused with "the car has damage or a mechanical
  failure" (Code 93008, check 931) until the session was restarted. With fuel in the car that mark no longer blocks a
  save. Real failures are still refused.
- **A refused save now names the failure** LMU has marked on the car (engine, gearbox, clutch, suspension, brakes,
  accident, electronics or no fuel).

## v0.22.8

- **New: Fast restore (test), off by default.** Restore → Options. The exact restore stops LMU's physics for about half
  a second, mostly for checks that are repeated for every single value. With Fast restore on, the same values are
  compared, written and read back, but with far fewer repeated checks, so the stop should be much shorter; the app also
  reacts to the save and restore keys sooner. Off, the restore works exactly as before. Switching it reconnects the
  reset and drops the current checkpoint.
- **Copy log: how long each restore took,** with Fast restore on or off.
- **Clicks no longer get lost while you drive,** and the Activity list and the car and livery lists on the Launch page
  no longer jump back to the top.
- **Launch: your last change can't be undone by a late answer from LMU.** Loading a preset now also shows its track and
  class in the lists.
- **Launch: says right away why LMU didn't start** (for example Steam not logged in), and stops when LMU runs with Easy
  Anti-Cheat.
- **Launch: no more Sticky Keys question from Windows** while the app gets past LMU's intro.
- **Saved checkpoints: a refused one no longer replaces your current checkpoint** (in the garage, or with a damaged car).
- **Restore after the pits: no more extra wait** after one slow answer from LMU.
- **Telemetry logger: closing the app right after leaving the car no longer loses the log.**
- **Less load on LMU while driving:** the attempt timer reads the car's position from LMU's shared memory instead of
  asking for the standings of all cars about 30 times a second.
- **Cleans up after itself:** old copies of the reset files (about 25 MB for most updates), old reset logs and the data of
  two finished tests are removed; the error log no longer grows without end.
- Fixed: a possible crash when the reset disconnects, remembered liveries that could get lost, and the update button after
  installing another version failed. Without a connection at the start, the app looks for updates again after half an hour.

## v0.22.7

- **Launch: team liveries no longer distorted.** The app now sends a team livery's own id as its paint, as LMU's own
  Start button does. Before, it could send the paint of another team livery (for example the Cadillac one on the
  Alpine).
- **Launch: all your team liveries.** Every team livery you click in LMU's car picker while the app runs is added to
  that car's list and stays selectable, also with LMU closed. Each shows its team name and number; the team name is
  only taken from LMU for that exact livery, so with several teams no name lands on the wrong livery.
- **Launch: faster start with LMU closed.** The app sees when LMU's menu screen starts, presses Shift when "Press any
  button" comes up (LMU's intro always takes about 23 seconds) and loads the session right after - about 26 seconds
  after LMU's menu screen starts, on any PC, instead of a fixed 45-second wait.

## v0.22.6

- **Launch: the session loaded behind LMU's main menu.** LMU's screens only follow a session started while they show
  the main menu. When Start has just opened LMU, the app now gets past LMU's intro first (pressing Shift during its
  intro, 45 seconds) and loads the session after that. Should LMU's screens still show the main menu, the app asks LMU
  to show the session's monitor once it has loaded.

## v0.22.5

- **Launch: starts the session in LMU's own order (team livery test).** Start now does what LMU's own Start button does:
  refresh the car setups, send the car with its team livery paint, apply the session settings (with your track state,
  weather and race length) to LMU's menu, then make and load the session. Before, the app sent the car last and didn't
  apply the settings to LMU's menu as part of the start.

## v0.22.4

- **Launch: LMU stayed on its start screen ("Press any button to start").** When Start has just opened LMU, the app now
  presses Shift in LMU's window once the session loads (a key without a function in LMU's menus), so the start
  screen gives way to the session. The 25-second wait is down to 10 seconds.
- **Launch: LMU sometimes started the session with its own track state and weather.** The track state, RealRoad time
  scale, race length and weather are now also put into LMU's menu before the start (and read back; differences are in
  the Copy log), so the session LMU makes has them.

## v0.22.3

- **Launch: the session loaded behind LMU's intro screens.** When Start has just opened LMU, LMU's menu answers while
  its intro still plays; a session loaded then stays hidden behind the intro. Start now waits 25 seconds after LMU's
  main menu answers (shown in the bar) before loading.
- **Launch: team livery (test).** The team livery in the session is now always the one the app sends with the car; a
  Custom Team car chosen plain no longer gets LMU's last team livery in the session. When the app learns a team
  livery's paint and the launch setup has that car plain, the setup switches to the team livery.

## v0.22.2

- **Launch: Start stopped with "LMU API discovery: the main menu bundle is missing…".** The Launch page now uses LMU's
  standard local routes when LMU's menu files can't be read for them, like the reset already does. This also made LMU
  start and then do nothing.
- **Launch: weather that changes during the session.** Switch on *Changes during the session* to set the start, 25%,
  50%, 75% and finish apart. *Copy from LMU* takes over changing weather too.
- **Launch: values copied from LMU could be lost** when the launch setup was first made from LMU's menu (sessions,
  settings, race length). Fixed.

## v0.22.1

- **Launch: "LMU is in a session" while in LMU's main menu.** After you leave a session to LMU's main menu, LMU keeps
  that session loaded there; the page now counts that as the main menu, and Start works from it. If LMU keeps the old
  session's track or car anyway, Start stops and says so. The Copy log records LMU's menu state.

## v0.22.0

- **Launch: set up with LMU closed.** The page now edits the app's own launch setup, saved right away: track, car and
  livery, sessions, track state, weather, opponents and rules. Nothing changes in LMU until *Start session*, which
  opens LMU if needed, puts the setup into LMU's main menu, writes the track state, RealRoad time scale, race length and
  weather into LMU's session and loads it.
- **Launch: team liveries selectable from the app.** After you pick a team livery once in LMU's own car picker, the app
  knows its paint and selects it itself, sending the paint with the car like LMU's car picker does (test for the
  distorted livery). The Copy log records the livery, track state and weather LMU put in the session.
- **Launch: Copy from LMU** takes over everything LMU's menu has set; presets now load into the launch setup (*Load*).
- **Launch: race length** in minutes; one weather per session (sky, rain chance, temperature).
- **Launch: default track state** is saturated and static in a new launch setup.
- **Overview: Open LMU without EAC** is always at the top of the page.

## v0.21.4

- **Launch: team livery distorted after starting from the app (test).** When LMU's car has a team livery, Start now
  uses LMU's setup as it is instead of applying LMU's session preset again first, which names the car without its
  paint. The Copy log records what LMU put in the session for the car.
- **Launch: Advanced tab instead of Assists.** It has LMU's Advanced options: time scale, flag rules, track limits
  rules, mechanical failures, AI aggression and track limits points allowed. Assists are left to LMU and are no longer
  part of presets.
- **Launch: named team liveries stayed in the list only while picked.** The app now remembers every team livery you
  pick in LMU, with its name; the one on LMU's car is marked. × removes one from the list.
- **Launch: default track state.** Once per LMU start, every session gets a saturated track (Starting grip
  "Preset: Saturated") that stays as it is (RealRoad time scale "Static"), instead of LMU's 15x.
- **Launch: temperatures can be typed.**

## v0.21.3

- **Launch: your team livery still didn't show, so it couldn't be named.** LMU's menu storage keeps its entries in a
  group under the menu's address; the app now reads them there.
- **Launch: "Custom" filter.** Next to All and the series chips, "Custom" shows your team liveries and the Custom
  Team #397 cars.

## v0.21.2

- **Launch: picking a Custom Team car gave "LMU API discovery: unknown client operation".** Fixed.
- **Launch: the team livery tile didn't show for the car you picked it on.** LMU keeps one choice from its race
  weekend car picker and one from its online screens; the app now shows both, each under its own car, and both can be
  named. The Copy log lists which cars LMU has a stored choice for.
- **Launch: track names.** Layouts that LMU names after an event ("24 Heures du Mans", "6 Hours of Portimao") are now
  shown as the circuit with LMU's series ("Circuit de la Sarthe · WEC", "Algarve International Circuit · ELMS").
  Hovering one shows the event name.
- **Launch: livery names were cut off.** The series now goes on the second line of each livery.

## v0.21.1

- **Launch: the track list was empty.** It now uses LMU's own track and layout names, grouped by venue, with the
  length in km. LMU's livery showroom is no longer listed.
- **Launch: Custom Team cars were labelled as your custom livery.** They're now "Custom Team #397 · plain" (the car
  team liveries go on, listed last).
- **Launch: the team livery you picked in LMU wasn't shown.** LMU keeps the file with that choice open while it runs;
  the app now reads it anyway. After picking a car in the app, the tile says to pick the team livery again in LMU.
- **Launch: series filter.** Chips above the liveries filter them by LMU's series (for example "WEC 2025"), and each
  livery shows its series.

## v0.21.0

- **New Launch page (test):** set up an offline session in LMU from the app and start it; LMU loads straight into the
  session. If LMU isn't running, Start opens it first (without Easy Anti-Cheat).
  - Tabs for Track & car, Sessions, Weather, Opponents & rules and Assists, with a summary on each tab.
  - Car → livery picking, with the year as a tag. Custom livery cars ("Custom Team #397") can be picked.
  - Team liveries chosen in LMU's own car picker are recognised and can be given a name.
  - Every change is made through LMU's menu on this PC and read back. Nothing is sent online.
  - Presets: save LMU's setup as a file, start a preset in one click, share preset files with the team.
  - Not yet: the race length (set it in LMU).

## v0.20.6

- **Launcher check:** it gave up when LMU was still starting. It now tries again every 30 seconds until LMU's main
  menu answers.

## v0.20.5

- **Launcher check (test, read-only):** once per LMU run, while LMU is in its main menu, the app reads what LMU's menu
  offers (cars and liveries, tracks, session, difficulty, advanced and assist settings, weather) and adds a summary to
  the Copy log. Nothing in LMU is changed. This prepares the upcoming Launch page.

## v0.20.4

- **Setup check (test):** after an exact restore after the pits, the Copy log lists which setup values kept your new
  setup and which went back to the checkpoint's. To test, change one setting per pit stop (for example diff preload,
  then coast, then brake bias, then tyre pressures), restore, and send the Copy log. Drive at least 10 seconds at speed
  before each save so the check can tell setup values from car state.
- **Track layouts (test, round 1):** the Copy log now shows LMU's track layouts, which layouts share the same path
  (for example Paul Ricard's), and the car's position at each save. Nothing about the restores changes yet.

## v0.20.3

- **Restore after the pits could go back to an older checkpoint:** if the app missed pairing a save with its copy for
  after the pits, Restore after a pit visit took you back to the save before it. Now:
  - The app pairs each save with the exact copy that save wrote (it waits briefly for it).
  - If it still missed a save, the restore after the pits uses the exact copy of your last save, the same checkpoint
    an on-track restore goes to.
  - If that can't be restored exactly, Restore is refused with a message instead of going to an older checkpoint.
  - Every pairing step is written to the Copy log.

## v0.20.2

- **Fuel / VE laps-left estimate after a restore:** when the car crossed the line right after a restore, LMU could count
  a "lap" that used almost no fuel and show far too many laps (38 laps on the Alpine). After every restore the app now
  watches the next two line crossings and takes such a lap out of LMU's history again. This also works for checkpoints
  saved before LMU's first line crossing, whose history can't be kept with them.

## v0.20.1

- **The window's title bar** follows the app's theme (dark or light) instead of Windows' white bar.
- **Backgrounds show through the menu more** (blurred), also the still ones like wood and carbon.
- **Your own accent colour:** the last swatch in Settings → Appearance opens a colour picker. With a background,
  **Match the background** offers a colour that goes with it (with the RGB wave: the wave's colour). The overlay and the
  logo follow it (the logo takes the nearest of its colours).

## v0.20.0

- **New look.** Every page is reworked: a short title, the most important card at the top, and settings as rows with
  a switch on the right and a short explanation (with an **i** button for the details on the Restore page).
  - **Overview:** the five setup steps are a bar at the top, with the next step (or the status) and its button below
    it, then Save and Restore. Checkpoint, attempt timer and activity sit side by side.
  - **Saved:** a **Track** list (with the number of checkpoints of each track) replaces the list of other tracks.
  - **Setup:** shows the reset module version, the LMU version and Steam's build number.
  - **Updates:** one line per version (click it for the changes), so many more fit on the page.
  - **Settings:** the start animation switch is back next to the theme and accent colour.
- **Telemetry and Logger are one page**, with a **Logger** and a **MoTeC tools** tab. The logger's state is shown next
  to Telemetry in the menu.
- **Channel rates (Logger → Channels → Advanced…):** set the rate of each channel yourself (or switch extra channels
  off), with an estimate of the file size per hour.
- **New BoP page:** LMU's Balance of Performance for every track - Hypercar and LMGT3 - with the changes from the
  previous BoP marked. It follows the track and car you drive in LMU. The numbers are updated from GitHub when a new BoP
  comes out, without an app update, and also work offline.
- **Backgrounds (Settings → Background):** carbon fibre, brushed aluminium, asphalt, dark wood, space, and moving ones -
  RGB wave (rainbow or your colour), drifting stars, aurora, racing line and rain on glass - also behind the menu,
  blurred. Moving backgrounds stand still while LMU is running unless you allow it.

## v0.19.15

- **Lighter on LMU and the PC.** No change to how resets, restores or logs work.
  - The car-state reads the app takes ten times a second (damage check, lap record, lap count, fuel / VE) now copy only
    the player's part of LMU's shared memory - about a fifth of what they copied before - so LMU's shared-memory lock is
    held for much less time. Where the fields are in that memory is looked up once, not on every read.
  - Looking for a running LMU (every 1.5 s) lists the Windows processes once instead of twice.
  - The app window (refreshed twice a second) no longer reads the sound settings and the tyre layout file from disk each
    time; they are read again only when they change.
  - Small savings in the key watch and the telemetry logger.

## v0.19.14

- **A checkpoint kept after a refused save now has its own lap.** When the exact restore refused a save (for example
  93008) and the press was kept for the position restore, that checkpoint used the lap count and the fuel / VE lap history
  of the checkpoint before it - so a restore could put LMU's lap counter back to that older lap and bring back an older
  laps-left estimate. The copy now keeps the lap and the lap history of its own press (also used for normal saves, read
  at the moment of the press instead of a moment later).
- **93008 messages:** the new damage messages no longer promise that the position restore still works (that depends on
  whether an earlier checkpoint exists). The tutorial's section on save codes explains the check numbers.

## v0.19.13

- **Code 93008 now says why.** When the exact restore refused a save with 93008 and no check number, the message said
  the car "could not be checked yet", which was wrong most of the time. The module now names what it refused, and the
  message says it plainly: damage or a mechanical failure LMU has marked on the car (check 931/933 - repair it in the
  pits), the suspension geometry being out (932), or LMU's car data not read consistently that moment (934-936 - save
  again). The position restore keeps working in all these cases.

## v0.19.12

- **Fuel / VE laps-left estimate: near-zero laps are left out when the history is put back.** A checkpoint saved while
  LMU's lap history already held a "lap" that used next to nothing (from restores before 0.19.11, or after the pits) put
  that lap back on every restore - VE then kept showing about twice the laps of fuel. When the app puts the history back
  it now leaves out laps that used under 0.2 % of the tank or VE, or under a quarter of the biggest lap in the history,
  and works out LMU's average again from the laps that are left. The Copy log says how many it left out.

## v0.19.11

- **Fuel / VE laps-left estimate also after a restore from before the pits.** When LMU rebuilds the car (a garage
  visit, or a pit stop that resets the car), it starts a new fuel and VE lap history. The app took that for another
  session and left it alone, so after restoring a checkpoint from before the pits every crossing of the line counted as
  a lap again - VE more than fuel, which is why VE could show about twice the laps of fuel. The history is now put back
  into LMU's new one too; only a checkpoint from another session (or another car) is left alone.

## v0.19.10

- **Switching "Restore the lap counter" on keeps your lap count.** With it off, LMU counts every crossing of the line
  after a restore as a lap. Switching it on later and restoring took the lap counter back to the lap the checkpoint was
  saved on (lap 50 back to lap 2). Now, when you switch it on, the checkpoint's lap follows LMU's count at that moment, so
  the counter stays where it is and only stops counting extra laps from then on.

## v0.19.9

- **Fuel / VE laps-left estimate fixed after restores.** LMU averages the fuel and virtual energy of the last three
  laps, and it counts every crossing of the start/finish line as a lap - so after a restore to before the line, each
  crossing added a "lap" that used almost nothing, and the estimate showed far too many laps until three full laps had
  pushed them out. The app now keeps LMU's fuel and VE lap history with each checkpoint and puts it back after every
  restore (exact and position restore), whether "Restore the lap counter" is on or off. The next crossing then counts the
  lap from the checkpoint's lap. LMU V1.5 hotfix 2; each restore notes it in the Copy log.

## v0.19.8

- **Fuel / VE laps-left estimate after restores (diagnostics).** The Copy log now also records the values behind LMU's
  fuel and virtual-energy laps-left estimate - LMU's per-lap fuel and VE history and the fuel it noted at the last line
  crossing - at every save and restore, at every line crossing and whenever LMU updates them. It only reads, nothing in
  the game changes. With it, the next version can put these values back on a restore. LMU V1.5 hotfix 2 only.

## v0.19.7

- **Telemetry: no more clicking through from C:.** The file chooser for "Fix a MoTeC log…" and "Convert an LMU
  recording…" now opens in the folder of the newest log or recording, and has shortcuts to the folder used last,
  DAMPlugin's log folder (read from DAMPlugin.ini, inside the LMU folder), the app logger's folder, LMU's recordings and
  the LMU folder.

## v0.19.6

- **Saved checkpoints are deleted after an LMU update.** A checkpoint kept on another LMU version could only bring back
  the position, speed and gear - not its tyre pressures, rims or fuel - and that was easy to miss. When the app sees an
  LMU version a saved checkpoint wasn't kept on, it now deletes it (with its car values and exact copy) and says so in
  the activity list. Saved checkpoints now record the LMU version they were kept on; ones kept by older app versions
  without car values don't say, and are deleted too. A checkpoint from another LMU version can no longer be loaded.

## v0.19.5

- **LMU V1.5 hotfix 2 support** (15 December 2026, exe 1cfbeb12): the exact restore, the exact restore after the pits,
  tyre pressures and rims, and the pit limiter work on the new hotfix. Without it this hotfix fell back to the position
  restore, which then couldn't restore the tyre air and rim temperatures ("not known for this LMU build yet").
  Save a new checkpoint after updating: checkpoints saved before it don't have the rim temperatures.

## v0.19.4

- 0.19.3 was released without this change by mistake; use 0.19.4.
- **Logger: logs open in MoTeC again.** 0.19.2 put the team's logger fields into the converter's header layout, and i2
  opened those logs with nothing in them. The header is now laid out exactly as in the team's logs (the same blocks at
  the same places with the same fixed values, checked byte for byte against them), with the lap beacon's id so split
  beacons stay splits. The data itself was already right: the 21:11 run's laps read 1:32.321, 0:07.192, 0:15.687 and
  1:32.140, as in the team's log.

## v0.19.2

- **Logger: split beacons no longer show as laps in MoTeC.** The log's header now carries the logger fields of the
  team's logs, including the lap beacon's id (100). Without it i2 takes every beacon as a lap beacon, so each sector
  showed as a lap (the beacon channel change in 0.19.1 was not the cause).
- **Logger: lap times as LMU's, to the millisecond.** Checked on i2's lap lists of both loggers: i2 reads a beacon as
  the latest moment with its milliseconds at or before the beacon's last sample. Beacons now sit right after their
  moment, as the team's logger writes them, and all beacons of a log are moved by the same fraction of a millisecond
  that gives LMU's lap times rounded to the millisecond (before, a lap could be 1 ms off).
- **Logger: GPS track map without steps.** GPS Longitude (around -135) lost everything below 1.7 m in the logger's
  temp storage, which drew the track as a staircase. Values are now kept at full precision, and a channel far from 0
  with little variation is stored scaled instead of as a 32-bit float at Precise.
- Logger: Lap Number is stored like the team's logs (16-bit, shift 32760), and the venue in the header carries LMU's
  lap length.
- MoTeC lap fix: beacons placed the same way (right after their moment).

## v0.19.1

- **Logger: laps as in the team's previous logger.** Checked against a DAMPlugin log of the same run (Daytona, two
  restores): every lap now has LMU's time (1:35.136, 1:33.054, 0:16.178, 0:28.955, 1:33.134, 1:32.806).
  - MoTeC no longer shows a lap at every sector: between beacons the beacon channel now holds the last beacon's id, as
    MoTeC loggers write it. Before, i2 took every split as a lap.
  - The log keeps LMU's clock across restores: the half second LMU leaves out of its shared memory during a restore is
    filled with the values before it, instead of being left out of the log.
  - No extra lap at a restore (LMU starts a new lap when the car crosses the line again), and none when the car goes
    back to the garage at the end of a run.
- **Logger: channels checked one by one against the team's logs** (all 245 match in name, short name, unit, id and rate;
  the values match within the rounding of the team's logs except these, now fixed or kept on purpose):
  - Brake Temp FL/FR/RL/RR were 273.15 too high (LMU gives Kelvin there).
  - GPS Latitude / Longitude use the same projection as the team's logs.
  - Realtime Loss is the session time LMU left out of the shared memory in that second; Max Straight Speed and Min
    Corner Speed work like the team's logs (3 km/h steps, value at the end of each second).
  - Terrain Idx is 0, as in the team's logs.
  - Kept on purpose: Steering Wheel Position has the real angle (the team's logs have 0), split beacons are on time
    (the team's logs have them a second late), and scoring channels (Lap Distance and the like) change one frame
    earlier (when LMU updates them).
  - Force feedback: LMU updates it in the shared memory with each frame, so it changes 100 times a second in the 400 Hz
    channel; it lines up with the steering torque about 15 ms closer than in the team's logs.
- **MoTeC lap fix:** the rebuilt beacon channel holds the last beacon's id between beacons too, so the logger's split
  beacons it keeps don't show as laps in i2.

## v0.19.0

- **Telemetry logger** (new **Logger** page in the left menu): logs every run in LMU as a MoTeC log (.ld + .ldx) with
  the channel names, short names and units of the team's logs (245 channels). It reads LMU's official shared memory:
  every telemetry frame (100 a second) and the force feedback in between (400 a second).
  - Laps start exactly at LMU's lap start time, split beacons at LMU's sector times, a lap ends at every restore, and
    pauses and restores leave no gaps, so MoTeC shows LMU's own lap times without a lap fix.
  - The options of the team's previous logger: on / off key (Ctrl+M), data rate (Minimum to Full), base and extra
    channel groups with Normal, Precise or High range, keep a log when the car moved / left the pits / started or
    completed a timed lap, log folder with class and track subfolders, file name format, local time or UTC, sounds.
  - Off until it is switched on.

## v0.18.1

- **MoTeC lap fix:** works on logs whose channels are recorded at different rates (for example Lap Distance at 5 Hz
  and the lap channels at 50 Hz). Before, such a log was refused and its laps stayed as the logger marked them, which
  after restores can be ten seconds or more off.
- **MoTeC lap fix:** line crossings are placed at LMU's own lap start time from the log's Lap Start Elapsed Time
  channel when the logger writes it to the millisecond, so the laps in i2 match LMU's lap times. The logger's own
  beacons, the app's lap record and the estimate are used where it doesn't.

## v0.18.0

- **Updates page** (left menu, under Copy log for help): check for updates, the switch for the automatic check, and
  the **version history** - every version with its release notes, pre-releases included. Any version can be installed
  from there: **Update to this version** or **Go back to this version** (settings, sounds and saved checkpoints are
  kept). The automatic check still offers full releases only; a *New* badge on Updates shows when one is ready.
- **Settings** moved to the bottom of the left menu, under Updates. It is one page now, with the About card at the end.
- Small dialogs no longer have an empty area under their text.

## v0.17.6

- **LMU recording converter:** converts the way the converter the team's MoTeC workbooks were made with does - the
  same 57 channels with the same names, units and rates, the same lap channels (a lap at every line crossing, no
  separate laps for sectors or restores) and the .ldx next to the .ld. The converted file of a recording now has the
  same layout as that converter's.

## v0.17.5

- **Converted recordings: the tyre temperature channels are back.** DAMPlugin's "Tyre Temp FL Inner/Centre/Outer" are
  the tyre surface temperatures, which LMU doesn't record, so converted files had none. They now carry LMU's tyre
  temperatures (like the converter workbooks were made with), on the right side of each tyre (outer and inner are no
  longer swapped on the left wheels).
- The names that converter used are written too where DAMPlugin's differ (Water Temp, Oil Temp, GPS Lat, GPS Lon,
  Steering Pos, Speed Limiter, Tyre Temp FL Mid ...), so workbooks made for either kind of file find their channels.

## v0.17.4

- **Converted LMU recordings use DAMPlugin's channel names:** every channel DAMPlugin also logs gets its name, short
  name and unit, and the same values - checked against a DAMPlugin log of the same session. For example LMU's tyre
  temperatures are "Tyre Rubber Temp FL O/C/I", brake force is "Brake Pressure FL" in %, ride heights and suspension
  are in mm, G Force Long is positive under braking, tyre wear is the wear, a missing lap or sector time is -1, and
  Current Sector, Cur Sector 1/2, Best Sector 1/2 and Lap Start Elapsed Time work like DAMPlugin's. Channels DAMPlugin
  doesn't log (wheel speed, rim and brake air temperatures, TC and ABS levels, virtual energy and more) keep LMU's names.

## v0.17.3

- **Telemetry page** (left side): the MoTeC lap fix and the LMU recording converter moved here from the Restore page.
  Drag MoTeC logs (.ld) and LMU recordings (.duckdb) onto the window, several at once. The results stay on the page:
  every full lap with LMU's lap number, where it starts in the log and its time, and Show in folder.
- Dialogs: a single button sits on the right like everywhere else.
- Narrow window: the icon-only sidebar shows the logo alone, the reset status as a dot and Copy log as an icon (they
  were cut off or wrapped).
- The lap fix no longer reports 1 Hz channels as ended early (their last part-second only).

## v0.17.2

- **MoTeC lap fix - last laps cut short:** MoTeC ends a log where its fastest channel ends. The logger can drop
  samples of FFB Output (400 Hz), which then ends seconds before the rest of the log, so MoTeC cut the laps after it
  (a 3:30.181 lap showed as a 3:29.475 "In Lap"). The fix now extends such channels to the end of the log and says so.
- Fixing a file that was already fixed gives the same laps again.

## v0.17.1

- **MoTeC lap times a second off:** MoTeC reads a lap beacon's time as the second it sits in plus its milliseconds.
  A line crossing in the last 0.2 s of a second got its beacon in the next second, so that lap showed a second short
  (3:29.181 for a 3:30.181) - in the logger's own file, and still after the lap fix. The lap fix and the converter now
  put every beacon in the second of its moment, so the lap shows LMU's time. Line crossings get room first.

## v0.17.0

- **Convert an LMU recording** (Restore → MoTeC laps → Convert an LMU recording…): turns LMU's own telemetry
  recording (.duckdb, UserData\Telemetry) into a MoTeC log with every channel LMU recorded, at each channel's own
  rate and on LMU's session clock. A lap starts at every line crossing and at every restore, with the sector splits.
  Valid laps show LMU's lap time to the thousandth; with the app running during the session every lap start is exact.
  Known channels have the usual LMU MoTeC names; "G Force Lat" is the lateral one.
- **MoTeC lap fix:** logs whose Lap Distance or Session Elapsed Time are stored as scaled 32-bit values (newer logger
  versions) were read wrongly, so no line crossing was found. They are read correctly now, and LMU's lap start times
  from the app are used for them too.

## v0.16.5

- **LMU V1.5 hotfix support** (9 December 2026, exe 24cb5ac9): the exact restore, the exact restore after the pits,
  tyre pressures and rims, and the pit limiter work on the hotfixed game. Without it the hotfix fell back to the
  position restore.

## v0.16.4

- **MoTeC laps** (Restore → MoTeC laps → Fix a MoTeC log…): MoTeC loggers mark the laps late or not at all after a
  restore, so full laps showed cut in MoTeC. The fix writes a copy of a log (".. (laps fixed).ld", the original stays)
  with every lap starting where LMU timed it - exact to the thousandth, from the logger's own lap beacons (also the late
  ones) or from LMU's lap start times, which the app now keeps while it runs - and every restore as the end of a lap.
- The damage check keeps watching LMU's telemetry while the app runs (also with the position restore), for the lap
  start times.

## v0.16.3

- When the exact restore refuses a save with code 93008, the message and the Copy log now name the check that refused
  it ("Code 93008, check N"), so saves that keep failing for one car can be fixed.

## v0.16.2

- **LMU V1.5 support** (released 8 December 2026, exe e3550310): the exact restore, the exact restore after the pits,
  tyre pressures and rims, and the pit limiter work on the new LMU version. Without it V1.5 fell back to the position
  restore.

## v0.16.0

- **No restore of a car that lost a wheel or a part.** Restoring a car with a wheel off could make the force feedback
  go wild and crash LMU. The app now watches LMU's own telemetry and rejects the restore (with the rejected sound) while
  a wheel or a part of the car is off - for every kind of restore, also when the damage happens while the restore is
  being prepared. Damage the restore can't undo is rejected too: bodywork damage since the save where the exact restore
  has no bodywork restore, and a flat tyre with the position restore. Repair the car in the pits, then save again.
- **Exact restore after the pits is on by default** (also for settings saved with an earlier version, once). It is no
  longer marked as a test.
- Build packs record whether their module restores bodywork damage.

## v0.15.9

- Lap probe (fuel "laps left" after restores): the place 0.15.8 logged turned out to be a table of constants. The
  probe now logs the car's physics next to the fuel and the energy store at the line and around saves and restores,
  and names the possible places of the lap's starting fuel while it is still looking.

## v0.15.8

- **Saved checkpoints restore exactly in a later session.** After rejoining a session, the exact restore of a saved
  checkpoint was refused (a rejected sound, then a position restore about 3 seconds later): LMU's physics clock starts
  again with every session, and Sector's preparation took the earlier session's clock for a checkpoint from the
  future. The checkpoint's clocks now follow the new session's (the time since the last gear shift is kept).
- A checkpoint you **Keep** with Sector's exact copy is restored exactly after a rejoin too, without loading it from
  the list first.
- When the exact restore is refused and the app goes on with the position restore, there is no rejected sound any
  more. The Copy log names the stage of Sector's preparation that refused it.
- **Virtual energy and the position restore.** The places the position restore knew for the virtual energy were LMU's
  display copies, so the restored value did not hold (after a rejoin it showed the pit menu's value). The position
  restore now restores the virtual energy only from the real place in the physics, and keeps looking for it; until
  it is found the car state says the virtual energy was not restored. The exact restore restores it as before.
- Lap probe: LMU's lap record (where it keeps the fuel used in the last lap) is logged at the line and around saves
  and restores, to find why the fuel "laps left" estimate comes out too long after restores.

## v0.15.7

- **Lap timer after a position restore just before the start/finish line.** The restore takes about 2 seconds, so the
  car was often already across the line when the app put LMU's lap count back. LMU then took the start of that lap
  from its own record of an earlier lap, and its lap timer jumped to many minutes a second after the new lap began.
  The lap count now goes back before the restore, so LMU starts the new lap itself when the car crosses the line (and
  it is put back as it was if the restore does not happen).

## v0.15.6

- **Saved checkpoints can be restored exactly.** With "Exact restore after the pits" on, **Keep** also stores Sector's
  exact copy of the checkpoint (the Saved list shows "exact (Sector)"). **Drive here** in a later session restores
  it exactly, like a restore after the pits (the suspension follows your current setup), on the same LMU version,
  track and car. When that is not possible the app says why and uses the position restore, as before.
- The Build packs list is gone from Restore -> Options (the packs that come with the app install themselves).

## v0.15.5

- **Pit test: setup check.** With the pit test on (LMU's version that Sector was made for), every pit visit compares
  the new car with the car of the previous pit visit, for every value the exact restore writes. Change one setup
  item per pit visit to see which values follow the setup; the result is in the Copy log (pit test section).

## v0.15.4

- Restore -> Options -> Build packs lists the packs that come with the app only while LMU uses one of them.

## v0.15.3

- Full release of 0.15.2 (no other changes).

## v0.15.2

- **The pit test no longer turns the full reset off on other LMU versions.** Its observer exists only for the LMU
  version Sector was made for. With the switch on, an LMU version that has a build pack fell back to the position
  restore (no exact brake, tyre and fuel restore), and the app tried to start the observer every 30 seconds. The
  switch is now ignored there.
- **Position restore: brake temperatures.** On some LMU versions the app had only found LMU's display copies of the
  brake temperatures. LMU rewrites those from the car's own value at once, so the brakes kept their live temperature
  after a restore. The app now only restores brake temperatures where it found the car's own value; display-only
  places are learned again.

## v0.15.1

- **Build packs that come with the app are installed by the app itself** - nothing to import. Importing a file by
  hand (Restore -> Options -> Build packs) still works for packs you are given separately.
- **Position restore: fuel learned from the wrong place.** On an LMU version without a build pack, the app could take
  over a place from another car that held the fuel set for the start (it matched while the car stood in the garage).
  Such a value never restored (it no longer matched LMU's fuel at the save, so nothing wrong was written), but the fuel
  stayed unrestored. Places taken over from another car must now follow the value while you drive, and a learned
  place that is far off LMU's value at a save is learned again at once.

## v0.15.0

- **Build packs can be imported** (Restore -> Options -> Build packs): a build pack gives the full reset (Sector) to
  another LMU version. Import the file you were given together with its key. An imported pack is made for one app
  version: after an app update, import the file made for the new version (packs of an older version are removed when
  you import). The list shows which packs the app has and which one is in use.
- The installer's build copy on GitHub is now kept for one day only.

## v0.14.10

- **No more red "Reset canceled" after a restore with a wheel button or the app's button.** The restore pauses LMU's
  data for a moment and the listener closed the button's request during that pause, so a restore that worked was shown
  as rejected (red flash on the overlay). The app now checks whether the car was restored before it reports anything.
- **Ready for LMU updates:** "Exact restore after the pits (test)" also works with the reset made for other LMU builds
  (until now only on the current public build), and a build's pit limiter place can be added to its layout once it is
  proven there.
- The hint under "Exact restore after the pits" says what carries over (suspension and aero setup) and when it falls
  back to the position restore.

## v0.14.9

- **The exact restore brings back the pit limiter** (on or off, as it was at the checkpoint) - on track and after the
  pits. The position restore already did. Only on LMU's public build for now (the byte is proven there on the Alpine,
  Ferrari and BMW Hypercars); other LMU versions keep the pit limiter as it is until it is proven there.

## v0.14.8

- **Restoring again after an exact restore after the pits works.** The first restore after the pits worked, but the
  next one answered "Save a checkpoint before restoring", so you had to go back to the pits for every restore. The
  restore pauses LMU's data for a moment, and the listener missed that its restore had succeeded; it now counts every
  successful restore, so the checkpoint stays restorable as often as you like.
- The Copy log no longer reports "configuration differs: fuel type" for every restore after the pits (it compared the
  fuel amount instead of the fuel type).

## v0.14.7

- **Aero setup changes in the pits carry over, and the restore stays exact.** Until now another wing (or other aero)
  setting after the pits made the exact restore refuse and fall back to the position restore. The checkpoint is always
  saved from an undamaged car, and the rebuilt car is undamaged too, so its aero values are exactly the ones for its new
  setup: the restore after the pits now keeps them and restores everything else.
- **A clear reason when the car's configuration changed.** Sector refuses the exact restore when the engine, fuel type,
  gear count, shift timing, engine channels, wheel inertia or the powertrain control tables differ from the checkpoint -
  the app then uses the position restore, which keeps the new setup. The Copy log now names what differed.
- The Copy log also shows, for the last restore after the pits, the brake disc values, rims and the wheels' pressure
  value of the checkpoint next to the rebuilt car's (to check how brake and pressure setup changes carry over).

## v0.14.6

- **Fix: the restore after the pits happened twice.** The exact restore worked, but while it ran the reset reported the
  request as "canceled because the session is not ready" (the restore itself pauses the game data for a moment). The
  app took that as a refusal and did the position restore on top - the second teleport half a second later. The reset
  now waits for the restore's own result, and the app double-checks that no restore went through before it falls back.
- The same message no longer shows after restores from the wheel button or the app.

## v0.14.5

Code review of the exact restore after the pits:
- **Never on another track, car or session.** The carried checkpoint has no track or session of its own, and the app
  tried it before the checks the position restore makes. A checkpoint from an earlier session on another track (same
  car) could have been restored at the old coordinates. The app now checks track, car and session first.
- **No race between the app and the module.** The restore is prepared and then executed in two steps; the module now
  also accepts the second step when it already took the carried checkpoint over in the first, even if the app's
  15-second permission ran out in between.

## v0.14.4

- **Fix: the exact restore after the pits froze LMU.** The restore was planned correctly (15 782 values) but stopped
  before writing anything: Sector's safety check that the car is still "held" also required the bodywork's graphics to
  be locked, and a restore after the pits deliberately leaves the bodywork alone and doesn't lock it. The check took
  that as the car being lost, and Sector's emergency stop left LMU frozen. The check now knows about restores after the
  pits. Restart LMU after updating.
- The app waits up to 15 s (was 8) for the reset to reconnect after the garage before falling back to the position
  restore.

## v0.14.3

- **Fix: the Active Reset module didn't restore virtual energy or the battery.** Sector's released module has an
  energy restore (battery charge, virtual energy and their rates) that is not in Sector's published source, so our
  build of the module didn't have it. It is now rebuilt from the released module (same checks and limits) and part of
  every exact restore - on track and after the pits. Only with "Exact restore after the pits (test)" on; Sector's
  original module is unchanged.

## v0.14.2

- **Fix: the Active Reset module refused every restore** ("Restore preparation rejected: result 3"). 0.14.1 added the
  rim temperature to the restore, but not to the module's list of places it is allowed to write, so its safety check
  refused the whole restore before writing anything. The rim is now on that list.

## v0.14.1

- **Exact restore after the pits (test): the rims too.** Sector's own restore doesn't include the rim temperature (on
  track the rims barely change between a save and a restore). After the pits they have cooled, and that is what made
  the tyre pressures drop after the position restore (fixed there in 0.12.11). The Active Reset module now restores
  the rims with the tyres - after the pits and on every exact restore. Only with the switch on; Sector's original
  module is unchanged.

## v0.14.0

- **Exact restore after the pits (test).** New switch under Restore → Options. After a garage or pit visit, Restore now
  uses Sector's exact restore for everything except the suspension (bodies and speed, tyres incl. temperatures,
  pressures and wear, engine, gearbox, brakes, fuel and energy), instead of the position restore. LMU rebuilds the car
  when it leaves the garage; the checkpoint is now carried across that rebuild and Sector plans it against the rebuilt
  car. If the car changed too much (another tyre compound, wing or radiator setting, a damaged wheel) the app falls
  back to the position restore, as before.
- The switch uses the Active Reset build of Sector's module (compiled from Sector's MIT source for Sector's own LMU
  build) instead of Sector's original file. Switching reconnects the reset and drops the current checkpoint.
- The Copy log shows the carried checkpoint and why an exact restore after the pits was refused, if it was.

## v0.13.3

- **A refused save still gives you a checkpoint.** When the exact restore refuses a save (for example code 93008 "the
  car's state could not be checked") and there is no exact checkpoint yet, the copy the app takes at every save press is
  now kept as your checkpoint: "Saved for the position restore only". Restore takes you back there as a position restore
  (with the car state, tyre air and rims). Saving again later may give the exact restore.
- **Pit test: why the exact restore refuses a save.** With Pit test (diagnostics) on, every save now logs whether Sector's
  own save check passes on that moment and, if not, which part refused it (engine / solver history chain with the exact
  check, tyre heat history, wheel phase, brakes, driveline, powertrain control or gear shift). Read-only, as before.

## v0.13.2

- **Virtual energy after the pits.** Restoring the same checkpoint from before the pits several times could leave the
  virtual energy out ("location could not be proven again"). Before writing, the app checks that each learned place still
  holds what LMU's telemetry shows - with one telemetry read and a very tight margin. While driving flat out the virtual
  energy falls faster than that margin between two reads, and with an empty battery the telemetry shows 0 while the place
  stays just above it. The check now reads the telemetry before and after the car's memory (as a save does) and gives the
  virtual energy a margin of 0.2 %.
- Includes 0.13.1 (tyre air and rims only on LMU builds the app knows).

## v0.13.1

- **Ready for the next LMU update.** The tyre pressure fix after the pits (tyre air and rims) uses places in LMU's memory
  that can move with a game update. They are now known per LMU build: on Sector's build, or from the build pack made for
  a new build. On an LMU build the app doesn't know yet, the tyre air and rims are simply not restored (instead of being
  written to a place that may have moved), and Restore → Car state shows "Tyre pressures and rims: not known for this
  LMU build yet". Everything else works as before.

## v0.13.0

Full release - everything since 0.11.8:

- **Tyre pressures after the pits, fixed.** After going back to the pits (with new tyres, or with worn tyres that cooled
  down) a restore left the tyre pressures 4-5 kPa low. Two things were missing: the air inside each tyre (its temperature
  and pressure) and the rim temperature. The rims cool while the car stands in the pits, and the restored hot tyre air
  lost its heat into them within a second. Both are now saved with every checkpoint and restored, so the pressures hold
  after the pits with any tyres. Save a new checkpoint after updating - older ones don't have the rim temperatures.
- The test switch "Restore the full tyre temperature model" is gone: the tyre model already comes back, it was never the
  cause.
- The extra tyre diagnostics of the test versions are gone; the Copy log keeps one short line per restore after the pits
  (pressures and rims restored, and the pressures 4 s later).
- **Pit test (diagnostics)** under Restore → Options stays for troubleshooting. Leave it off for normal driving;
  switching it on or off drops the current checkpoint.

## v0.12.11

- **Tyre pressure after the pits: the rims.** The 0.12.10 scan found it: each wheel's rim temperature was ~346-359 K at
  the save but ~315 K after the pits (the rims cooled while the car stood), and it barely moves in four seconds. The
  restored tyre gas lost its heat into the cold rim - the 4-5 kPa drop. The rim temperature is now saved and restored
  (before the tyre gas, and put back with it if LMU sets the tyres again right after the restore). Save a new checkpoint
  on 0.12.11: older checkpoints don't have it.
- The car-state log shows the rim temperatures next to the tyre gas after a restore.

## v0.12.10

- **Tyre pressure after the pits: finding where the heat goes.** The 0.12.9 log showed the full tyre model stays exactly
  as saved after the restore (tread 343.2 K, cells 322.4 K), yet the tyre gas still cools by about 5 K in a second. So the
  heat goes to something outside the tyre model. A save now also keeps the tyre object and the wheel's data block, and after
  a restore through the pits the car-state log lists every temperature there that is more than 3 K away from the save
  (right after the restore, after 1 s and after 4 s). Diagnostics only - nothing new is written.
- The Copy log keeps the last 150 lines of the car-state log (was 60).

## v0.12.9

- **Tyre model after the pits, step 2.** In 0.12.8 the full tyre model was written and read back, yet the pressures fell
  just as with the switch off. Right after the restore LMU sets the tyres again (the gas is put back twice); with the
  switch on, the tyre model now goes back together with the gas each time.
- The car-state log shows the tyre model's mean temperature (tread and inner / outer cells, saved vs now) next to the
  tyre gas for four seconds after a restore through the pits, so the next log shows whether LMU resets the model.

## v0.12.8

- **Tyre model check refined.** The 0.12.7 check showed the tyre contact records the position restore resets are the
  tread nodes themselves, with the two contact flags at +0x60 and +0x67 of each node. The check counted every value inside
  that list; it now counts only values that cover one of those flags (or the contact cache end). The temperature model's
  values sit at +0x00-0x38, +0x40-0x60 and +0x100 of a node, so none should - the restore message and the Copy log show it.
- The Pit test switch now says that switching it drops the current checkpoint (it changes the restore engine).

## v0.12.7

- **Tyre model check (read-only, always on).** At every save and every restore the Copy log's car-state section shows,
  per tyre, whether the full tyre temperature model shares memory with the tyre contact data the position restore
  resets (what broke 0.12.5).
- **Restore → Options → Restore the full tyre temperature model (test), off by default.** Puts back every tyre's whole
  temperature model after the pits (for cooled or new tyres), writing only Sector's exact values and none that touch
  the contact data. Leave it off until a Copy log shows the check is clean.

## v0.12.6

- **0.12.5's tyre thermal model restore is switched off - do not use 0.12.5.** It wrote whole blocks of the tyres'
  memory during the restore and so also undid contact flags the restore had just reset: the restore after the pits
  failed ("contact reset flag changed"), physics stayed paused and the force feedback went wild after unpausing.
  Restart LMU after that error. Everything else is as in 0.12.4 (the tyre gas is restored; the pressures can still drop
  after the pits when the tyres had cooled or were new).

## v0.12.5

- **Tyre pressures after the pits (third try): the whole tyre thermal model.** The pressures still dropped after a
  restore when the tyres had cooled down in the pits or were new: only part of each tyre's temperature model came
  back, and the restored hot tyre gas lost its heat to the parts that stayed cold. The restore now puts back the whole
  model the way Sector's exact restore does - for every tyre all 72 slices with their tread, inner and outer cells -
  before the tyre gas. Works with kept, cooled and new tyres.
- Fitting new tyres no longer discards the checkpoint (0.12.4).

## v0.12.4

- **New tyres in the pits discard the checkpoint.** A restore after a pit stop with new tyres left the tyre pressures
  low: the new tyres are cold inside, and the restored tyre gas lost its heat to them within a second. Kept (worn)
  tyres restore correctly. So when new tyres were fitted since the save (a tyre has more rubber than at the save), the
  checkpoint from before the pits is discarded and the app asks for a new one.

## v0.12.3

- **Tyre pressures after the pits (second try).** The first restore after the pits still left the pressures low.
  The tyre gas is now its own step of the restore (shown as "tyre gas" in the restore message, or why it was left
  out), and for 4.5 s after a restore the app watches it: when LMU sets it again right after the pits, it is put
  back (at most twice). The Copy log's car-state section shows what the tyre gas did after every restore.

## v0.12.2

- **Tyre pressures after the pits, fixed.** The pit test found it: each tyre keeps its gas temperature and pressure
  in its own state, LMU resets them in the pits, and the restore didn't put them back - so the pressure came back
  about 4 kPa low (and kept settling) while every tyre temperature was right. The app now saves and restores the tyre
  gas with the tyre temperatures. The learned tyre pressure values of 0.11.8 are gone (they were display copies).
- The pit test (Restore → Options) is still in this version.

## v0.12.1

- **Pit test fixed (test version).** With the pit test on, Active Reset refused to start ("Another Active Reset
  listener is running"): the app mistook its own pit test for a second copy of itself. The pit test also no longer
  gives up when Windows briefly refuses its module list while LMU starts.

## v0.12.0

- **Pit test (test version, diagnostics).** First step towards Sector's exact restore after the pits. Restore →
  Options → *Pit test (diagnostics)* runs Sector's read-only observer in LMU and records the car's full physics state
  (tyre temperature model, tread, brakes, engine, gearbox, drivetrain, suspension joints, the car's structure and setup
  identity) at every save, after LMU rebuilt the car in the pits / garage, and 1 s and 6 s after every restore. The
  Copy log gets a part-by-part comparison: what matches the checkpoint and what changed. It only reads. While it is on,
  saves and restores use the position restore (Sector's exact restore is off); turn it off for normal driving.
- The comparison after a restore also shows which part of the tyre state still differs - for the tyre pressures that
  come back and then drop by about 5 kPa.

## v0.11.8

- **Tyre pressures are part of the car state.** After going into the pits and restoring the checkpoint, the tyre
  pressures stayed at what LMU had set in the garage (about 8 kPa / 1.2 psi low on a GT3) while the tyre temperatures
  came back. The app now learns where each car keeps its tyre pressures (a few minutes of driving, as the tyres warm up)
  and saves and restores them with the other car values.

## v0.11.7

- **Lap probe (diagnostics).** LMU's fuel / virtual-energy laps-left estimate is still off sometimes after restores. The
  app now logs LMU's lap bookkeeping - read-only - to `lap-probe.log` (included in **Copy log for help**): the lap state
  around every save and restore, what each completed lap used, and the values LMU keeps for the laps-left estimate.
  Nothing changes in how restores work.
- The lap counter log now also says when the lap count was not put back after a restore, and why.

## v0.11.6

- **Updates inside the app.** The app checks GitHub for a new version (at the start and every few hours; Settings →
  Appearance can switch that off, About has *Check for updates*). A card shows the new version with *What's new* and
  *Install update*: the setup is downloaded and checked, the app closes and the new version is installed and started
  with your settings and shortcuts as they were.
- The lap counter option is now called *Restore → Restore the lap counter*.
- **Virtual energy kept after a track change.** LMU stores virtual energy in Joules, and how many Joules make 100 %
  differs per track and session. The learned places then stopped matching, so checkpoints left the virtual energy out
  until it was learned again. The app now spots that every place moved by the same factor and adjusts to it straight
  away.
- Copy log: a new car-state section shows car values that did not match at a save, with what LMU held.

## v0.11.5

- **Accent colours.** Settings → Appearance has a colour picker next to Dark / Light: Cyan (default), Red, Orange,
  Green or Pink. The whole app, its logo and the overlay's "Checkpoint saved" colour follow it; restores stay violet.

## v0.11.4

- **Setup window fixed on scaled screens.** Long texts wrap inside the window instead of running off the right edge,
  and nothing overlaps "Install to" or the check boxes any more, at any Windows display scale.

## v0.11.3

- **Lap count and laps-left estimate after a restore, fixed.** Restoring to a checkpoint before the start/finish line and
  crossing it again used to add an extra, untimed lap to the standings for every restore - and that lap "used" almost
  no fuel or virtual energy in LMU's lap history, which spoiled its fuel / VE laps-left estimate. After every restore
  (exact and position restore) LMU's lap counter now goes back to the lap of the checkpoint and the time into the lap is
  what it was at the save, so LMU overwrites the same lap instead of adding a new one. The lap after a restore is still
  not timed. On by default; *Restore → Keep LMU's lap count right* switches it off. Each correction is noted in the
  Copy log.
- The test probe of 0.11.1-0.11.2 is gone (it found the cause).
- Brighter cyan accent in the dark and the light theme.
- Setup: a wider window, and long texts (such as the install folder) no longer run off the right side.

## v0.11.2

- **Lap count after a restore.** Restoring to a checkpoint before the start/finish line and crossing it again made LMU
  count the same lap again - an extra (untimed) lap in the standings for every restore. Both restore types left LMU's lap
  number as it was. Now the lap number goes back to the lap of the checkpoint, and the time into the lap is what it was
  at the save. The lap after a restore is still not timed. Can be switched off on the Restore page
  (*Keep LMU's lap count right*).
- The lap probe now also looks for LMU's fuel and virtual-energy bookkeeping per sector, and logs the part of the car
  data that holds the values of the last laps, for the "laps left" estimate (next step).

## v0.11.1

- **Lap probe (test version).** After a restore LMU counts laps you never completed (the lap counter in the standings)
  and uses them for its fuel / virtual-energy "laps left" estimate. To fix that, the app first has to find LMU's own lap
  bookkeeping. This version only watches - read-only - and writes what it sees to `lap-probe.log` (included in
  **Copy log for help**): the lap state around every save and restore, and at every completed lap where LMU keeps the
  fuel and virtual energy the lap started with and what the last lap used. Nothing changes in how the app behaves.

## v0.11.0

- **New look:** cool slate panels with an electric cyan accent (dark theme) or white with deep teal (light theme), a
  new app icon, and save / restore colours that match the overlay (cyan = saved, violet = restored, red = rejected).
- Uninstalling keeps your saved checkpoints unless you also delete your settings.
- The app opens no web links any more.

## v0.10.2

- **Battery after the garage** (position restore): for about a minute after leaving the garage LMU's battery is not
  where the app learned it, so the first restores from the pits skip it. The app now notices this properly (it also
  checks LMU's second battery value after every restore) and records what it sees in a battery probe that **Copy log**
  includes - the data needed to restore the battery right after the garage too.
- A copy of a car value that lags behind no longer stops the value itself from being saved or restored.

## v0.10.1

- **Fuel weight** (position restore): restoring the fuel now also restores the car's weight in the same instant, the
  way the exact restore does - LMU's fuel body gets the mass of the restored fuel (only the fuel's share changes;
  ballast and everything else stay). Before, the weight could lag behind the fuel until LMU's next fuel update.
- **Saved checkpoints** (new Saved page): keep a checkpoint under a name and come back to it in a later session -
  same track, same car. **Drive here** puts you there at once as a position restore, with the car values it was kept
  with (same LMU version). Each checkpoint is a small file you can copy to a teammate.
- **Virtual energy** (position restore): the app had learned copies of the value that LMU only shows, so the restore
  did not stick. A value that does not stay after a restore is now noticed, and the app looks for the place where LMU
  really keeps it (the Restore page shows "learning again"). Those copies are never used again, for any car.
- **Tyres after the garage** (LMU versions with only the position restore): the checkpoint survived the garage, but the
  rebuilt car's new tyres were left as they were ("the tyres were changed since the save"), so tyre wear and tyre
  temperatures did not come back. The new tyres now get the saved tyre state, like after the pits with the exact restore.
- A car value that does not match LMU at one save (brake pressure moves with the pedal within milliseconds) is no
  longer learned again at once - only after three misses in a row.
- The battery of a car without a hybrid is no longer reported as "still being learned".
- **Battery after the garage**: LMU can set the battery (or another car value) again just after the first restore from
  the pits. The app now watches the restored fuel, energy, battery and engine temperatures for a few seconds and puts a
  value back once if LMU changed it; the Activity list says so.
- **Open LMU without EAC** first waits until Steam is logged in (and starts Steam if needed) and until Easy Anti-Cheat
  of an earlier LMU session has closed. Starting LMU before that made Steam restart it with Easy Anti-Cheat. If it
  still happens, the Overview says so.
- New **Restore** page: which restore is in use, the position-restore options and the learned car values (moved from
  Controls, which now fits on one screen again).
- Shorter messages: a save or restore shows one line, with the car values on a second line (also in the Activity list).
- The attempt timer works after changing track in the same app session (it kept the first track's lap length).
- Copy log also lists the learned car values when LMU is closed.

## v0.10

Everything from the 0.9.x test versions, in one release.

- **Through the pits:** save a checkpoint, drive to the garage, change the setup and drive out again - Restore takes
  you back to the checkpoint with the saved fuel, virtual energy, battery, temperatures, brakes and tyre wear.
  Offline Practice; can be switched off on the Restore page.
- **Two kinds of restore, one Active Reset:** the Checkpoint card shows the type - **Exact restore** (everything
  exactly as it was) or **Position restore** (position, speed, gear and the car values; used after the pits and on
  LMU versions the exact restore doesn't support yet). The app picks one by itself.
- The position restore now also brings back the **pit limiter, battery charge, brake pressure, brake temperatures and
  tyre wear** (front and rear), and no longer asks you to release the pedals and centre the wheel (can be switched
  back on on the Restore page).
- A restore pressed during **LMU's countdown** after leaving the garage waits until the countdown is over, so the
  wheels no longer lock after the restore.
- **Car values are shared between cars:** a new car starts from the places the other cars (and, on supported LMU
  versions, the app's built-in list) already know, checks them against its own telemetry and is ready after a short
  drive instead of a few laps.
- **Hypercars:** the position restore works with cars that have more linked bodies and with front electric motors
  (e.g. Ferrari 499P).
- Fixed: after a position restore the exact restore could refuse to save ("cause 348").
- The overlay stays visible in the pit lane; it only hides in the menus.
- Faster support for new LMU builds: each build is one layout file; `build.bat` builds the build packs itself when
  Zig is found. Fixed saves on build packs ("cause 90205" and "Dynamics instructions not original").

## v0.9.0

- Sector's reset module is now built from its source code, with every LMU-build-specific number in one layout file
  ("build packs"). The app uses a pack automatically when the matching LMU exe is running, and Basic reset on every
  other build.
- The binary-patched module of v0.8.x is gone (it was incomplete and was never enabled).

## v0.8.3

- Copy log: the "LMU build identity" section also lists LMU's menu bundles when a build's UI is laid out differently.

## v0.8.2

- **Copy log** now includes an "LMU build identity" section: the SHA-256 of the LMU executable and the files Sector
  checks, the UI bundle and LMU's appBuild number (press Copy log while LMU runs). From one such log of a new LMU build,
  Sector's full reset can be added for that build.
- Preparation for Sector on other LMU builds ("build packs"): the app picks a pack by the exact exe hash.

## v0.8.1

- After a Basic reset restore, the message names the values the telemetry **confirmed**: values that had clearly changed
  since the save (e.g. fuel after a lap) and came back to the checkpoint value.
- The "Basic reset ready" message no longer says that fuel and tyres aren't restored.

## v0.8.0

- **Basic reset restores the car state**, not only the position: fuel, virtual energy, battery charge, water and oil
  temperature, brake temperatures, tyre temperatures and tyre wear (switch on Controls → Basic reset).
  - Tyre temperatures: the exact thermal state of each tyre model (every thermal node), found with Inactive Reset's tyre
    layout and checked against LMU's telemetry at every save.
  - The other values: while you drive, the app learns - read-only - where this LMU build keeps each one, by following
    LMU's own telemetry (a memory value is only accepted when it moves exactly with the telemetry value over a real
    change, e.g. fuel over a few corners, tyre wear over a few laps). The Controls page shows what has been learned.
  - At every save each learned value is proven again; at the restore it is proven once more and written in the same
    frozen physics frame as the position; after the restore the telemetry is checked. Anything that does not prove is
    left out and named in the message - the position reset still happens.
- Like the full reset, a **damaged car can't be saved** (Basic reset can't undo damage). Damage that happens after the
  save stays after a restore; the message says so.
- Inactive Reset's tyre searches made more robust (logging line numbers, register changes).

## v0.7.6

- **Basic reset is more robust against game changes.** 13 values of Inactive Reset's address finder got extra
  searches for moved car data and rewritten functions. The new searches are extra alternatives: exactly one alternative
  may match, else Basic reset refuses.
- Every new search also proves itself against values the engine already finds elsewhere (e.g. the road lookup must use
  the car position found by other code, the wheel-speed function must step by the wheel record size). Together with the
  engine's own layout checks, everything was verified on two LMU builds.

## v0.7.5

- Build scan for LMU builds Basic reset can't recognise yet: the app reads the running game's code
  (read-only, the same memory the reset engine already searches), looks for short fingerprints of the code the engine
  needs and adds the best matches with a small window of code bytes to **Copy log** (also saved as
  `basic-reset\build-scan-<build>.txt`). That is what's needed to write new searches for that build. Nothing is
  written to the game and Basic reset still refuses such a build until its searches are updated.

## v0.7.4

- Fixes the v0.7.3 package: it was missing Sector's reset runtime (`third_party\sector-runtime\bin`), so the full
  reset and the overlay's pit/menu detection did not work. build.bat now stops with a clear message if that folder is
  incomplete.

## v0.7.3

- Basic reset engine update: Inactive Reset's address finder no longer depends on three struct offsets that LMU builds
  can move (the car's orientation block and the tyre record size). Those values are now read from the game's own code
  at the same instruction that the engine already verifies, and the finder proves that both anchors are that same
  instruction. On the builds we can check, every one of the engine's 102 code anchors gives exactly the same result
  as before.
- When a build still can't be recognised, the support log now lists **every** field the finder couldn't find
  (instead of only the first one), so one Copy log shows how far a new build is from working.

## v0.7.2

- Basic reset says exactly why it can't recognise an LMU build (the engine's own reason, also in Copy log).
- When LMU is still starting (its menu not reachable yet), the Basic reset check tries again by itself instead of
  stopping with an error until Reconnect.

## v0.7.1

- Basic reset: some LMU builds pack their menu files differently, so Inactive Reset's engine could not read LMU's
  local menu routes ("the main menu bundle is missing, ambiguous or too large"). Basic reset now falls back to LMU's
  standard local routes (the same ones Sector uses); a route that does not exist only makes a request fail, so it still
  refuses safely.
- Every Active Reset page fits on one screen at the normal window size: the "current event" bar is gone there, the
  Overview has two columns with the Activity list scrolling inside its card, Setup and Overlay stack their cards.
  On small windows (laptops) the Active Reset pages scale themselves down a little (to at least 78 %).
  The window never opens bigger than the screen.
- **Copy log for help** is now in the sidebar, on every page.

## v0.7

- **Basic reset** - Active Reset now also works on LMU builds that Sector's full reset does not support (for
  example a new update before Sector catches up). The app checks the installed `Le Mans Ultimate.exe`: on the build
  Sector was made for it uses the full reset as before; on any other build it switches to Basic reset by itself.
  Basic reset uses the reset engine of **Inactive Reset** by Kyraws (MIT, `third_party/inactive-reset`), which finds
  its memory addresses in the running game and refuses when it cannot recognise the build.
  - Restores position and direction, and on a fairly level straight also speed and gear (setting under Controls).
    **Not** tyres, fuel or damage.
  - Offline Practice only, on track (not from the garage); restores with any wheel and pedal input (optional: wait for released inputs).
  - Keys, wheel buttons, sounds, the overlay ("ACTIVE RESET · BASIC") and the attempt timer all work as usual.
- Active Reset refuses to start while Inactive Reset itself is running (two reset tools on one LMU break each other).

## v0.6.2

- Active Reset: Clearer message for a rejected save with code 93008: the car's state could not be checked yet (for example just
  after leaving the garage or pits) - drive on for a moment and save again. Rejection messages now point to **Copy log**.
- Active Reset: Messages and logs from the reset listener show "…" and other characters correctly (they were read in the wrong
  encoding).
- Active Reset: When the reset listener stops unexpectedly, the exit code is also written to `error.log`, so **Copy log** always shows it.

## v0.6.1

- The Active Reset status overlay **hides in the pits and in the menus** (pit lane, garage, LMU's menus, monitor and pause
  screen) and comes back when you drive out. On by default; switch it off on the Overlay page. It uses Sector's
  `overlay-reader.exe` (read-only, LMU's official shared memory), which only runs while the overlay is on and LMU runs
  without Easy Anti-Cheat. Without that data (for example after an LMU update) the overlay simply stays visible.

## v0.6

- **Volume slider** for each Active Reset sound (save, restore, rejected), also for custom sound files.
- The status overlay is off by default; switch it on with **Show the status overlay** on the Overlay page.

## v0.5

- **Installer**: `build.bat` now also makes a setup .exe. It installs for the current Windows
  user (no administrator rights), adds Start menu / desktop shortcuts and an entry in *Settings → Apps*, updates an
  existing install in place and comes with an uninstaller.
- **Overlay**: a small, movable, semi-transparent Active Reset status window on top of LMU (Active Reset → Overlay).
- **Copy log**: one button copies everything needed to help (app and Windows version, Active Reset status, latest log
  lines, without your Windows user name).
- The Practice log moved to the bottom of the Active Reset menu; the attempt timer is now the last card on the Overview.
- Active Reset has no on/off switch any more: it is always on and waits for LMU.

## v0.4.2

- Active Reset also works in offline **Qualifying, Warm-up and Race** (setting, on by default). Only your own car is reset.
- **Minimize to the system tray**; Active Reset keeps running in the background.

## v0.4.1

- Active Reset: "Snapshot module not cleanly stopped" is explained (restart LMU, with the steps), and the app no longer
  connects while the Sector app or another reset listener is running.
- The app can only be opened once; starting it again brings the open window to the front.

## v0.4

- **Active Reset**: attempt counter and timer (from the checkpoint to a finish distance) and a practice log with CSV export.

## v0.3.5

- Active Reset: your own sounds for *saved*, *restored* and *rejected* (WAV, MP3, M4A, AAC, WMA, FLAC).

## v0.3.4

- build.bat works from network / OneDrive folders and explains when it was started from inside the zip.

## v0.3.2

- Fixed: the reset runtime was missing from the v0.3.1 package ("reset runtime is incomplete").
- The app icon has a transparent background.

## v0.3.1

- Shorter start animation: the logo simply fades in and out.

