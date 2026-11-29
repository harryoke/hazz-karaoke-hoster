# Hazz Karaoke Hoster v2.30.5

## Skip Silence

The scanned start position is now passed explicitly to karaoke audio and audience video. Hazz opens the Windows host decoder silently before applying a nonzero skip, instead of reading its old clock immediately after setting Position. The audience video starts alongside the audio before asynchronous history saving. Stop cancels pending scan/seek startup, and a stale scan cannot seek a newly loaded song.

## Fade Now

Routed music completion is driven by actual audio EOF rather than the muted WPF media clock. Stale WPF end events no longer finish an in-progress fade. A new fade requires the incoming audio output to be playing; if it stops, the fade is cancelled and outgoing gain is restored. Fade progress uses a monotonic clock with bounded steps so a stalled UI tick cannot immediately jump from start to finish. The duration and outgoing level are captured when the fade starts.

## Validation

- Controlled four-second silent-intro audio scan followed by a shared seek of host, routed karaoke audio and audience video. Windows and VLC audience engines both stayed aligned for the observation period without returning to the intro.
- Cancellation of pending startup, stale music-ended event rejection, actual routed audio EOF delivered once, and failed incoming output detection.
- Fade progress remains monotonic, tolerates a long dispatcher stall without completing immediately, and reaches its endpoint after delivered steps.
- All 39 stem-panel binding and local-file checks passed; host layout and manual-crossfader checks passed at five display sizes.
- Production build and packaged-runtime checks passed. The complete Windows package retains the Live Stems engine and preceding MPG and CPU improvements.

Tests use generated audio/video fixtures and isolated players. They do not establish that every live-show timing case or the affected laptop has been reproduced. Source users can run the regression suite with the VideoResponsivenessChecks DLL and --handoff-checks, followed by the bundled video fixture and a scratch-folder path.
