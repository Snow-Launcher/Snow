# Venice Unleashed is installed from its portable zip and run with Wine-specific fixes

Status: Accepted

## Context
Venice Unleashed (VU) is a BF3 client mod. It checks BF3 ownership over LSX, which Snow hosts, so it runs without the
EA app. VU's own installer puts it in `%LocalAppData%\VeniceUnleashed\client`, where its updater looks; VU keeps itself
up to date afterwards and may rewrite that folder. Facts found under Wine:
- Wine's built-in `d3dcompiler_47` fails on VU's UI shaders (E5022, black screen). VU ships Microsoft's, but loads it
  before `vubin` is on the search path.
- VU's code needs the C++ runtime `msvcp140.dll` 14.40 or newer and crashes on startup (null read in `msvcp140`)
  with an older one. VU ships 14.40 in `vubin`, but loads the prefix's system copy, and the Proton prefix's is 14.23.
- Proton's `waitforexitandrun` waits until every Wine process in the prefix has exited, so a Snow helper already
  running there (the Discord bridge) keeps VU from starting.
- At startup VU opens and closes the audio devices dozens of times; with Wine's PulseAudio driver's default latency
  each open waits about 1 s on PipeWire (about a minute in all); at 60 ms it starts in about 10 s.
- VU appends `bf3.exe` straight to `-gamepath`, so the path needs a trailing backslash, doubled so it does not escape
  the closing quote.
- A second `vu.exe` started with only a `vu://` link hands it to the running instance and exits.
- VU's crash handler is a second `vu.exe` with `-crashserver`, which can outlive a killed or crashed VU.

## Decision
- Download `https://veniceunleashed.net/files/vu.zip` into the client folder (inside the prefix's user, steamuser
  under Proton/umu).
- Before each launch under Wine, copy `vubin/d3dcompiler_47.dll` and `vubin/msvcp140.dll` next to `vu.exe` and set
  `WINEDLLOVERRIDES=d3dcompiler_47=n,b` and `PULSE_LATENCY_MSEC=60` (unless the user set them).
- Pass `-gamepath "<BF3 dir>\\"` as a path so VU finds BF3 in any prefix, not only where BF3's registry key exists.
- Before the start Snow makes sure BF3's license fits the prefix, as for BF3 itself. Without it, BF3 shows its "Activate
  Your Game" sign-in, for example in a new prefix.
- A `-crashserver` process does not count as VU running.
- The Discord bridge starts only once VU is running, and under umu with `PROTON_VERB=runinprefix`.

## Where
- `src/Snow.Core/Game/VeniceUnleashed.cs` (`VeniceUnleashed`), `src/Snow.App/Launch/VuLauncher.cs`, `src/Snow.App/DiscordBridge.cs`
