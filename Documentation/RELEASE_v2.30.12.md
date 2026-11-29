# Hazz Karaoke Hoster v2.30.12

Fixes Loop Out / LoopChop static and broken backspin audio on both music decks.

The Windows audio route supplies a byte-backed float buffer. The previous idle-history copy used Array.Copy, which converted the underlying bytes to numeric float values rather than preserving PCM samples. Captures could contain values up to 255, leading to clipping/static and invalid reverse playback. The history and last-frame copies now use typed spans to preserve the original samples without callback allocations.

Validated with the reported MP3 around two minutes: the live routed captures changed from invalid byte values (peak 255) to bounded music samples below 1. Offline renders cover all four captured-audio effects. Four regression checks exercise the actual NAudio WaveBuffer alias with nonzero offsets after two minutes and repeated history wraps, alongside the existing 69 FX Fade checks, including Deck 2 and deck swaps.

Includes the LiveStems engine folder in the Windows package. Extract the complete package into a new folder and run Hazz Karaoke Hoster.exe. Existing library/settings are retained in the usual application-data location. No database migration is required.
