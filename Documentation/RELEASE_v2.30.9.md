# Hazz Karaoke Hoster v2.30.9

## DJ console and faster stem response

This build includes the DJ-only skin and independent DJ audience slideshow introduced in v2.30.8. Select DISPLAY > Console skin / layout > DJ only — stems / FX console. Choose DJ MEDIA FOLDER in the centre to set its independent audience images/GIFs/muted-video slideshow. The regular karaoke layout and its own visuals remain available by choosing another skin.

## Stem engine changes

One resident HDemucs CPU model is shared by both decks and background preparation. Opening the DJ console or Live Stems panel warms the model in the background. The model no longer starts independently for each deck or restarts when an individual deck's stems job stops. Two CPU threads and below-normal process priority are retained. The model remains in memory until the application exits.

Separated sections are saved as lossless float blocks in LocalAppData/Hazz Karaoke Hoster/StemCache-v1. The cache is bounded to approximately 2 GB, with older blocks removed as new sections are saved. Changed source paths, sizes or modification times generate a new identity. Incomplete or invalid cache blocks are rejected. Cache reads and inference stay off the audio callback; original audio continues wherever a separated block is not ready.

In DJ mode, PRELOAD QUEUED START SECTIONS is enabled by default. It prepares three four-second blocks covering each next audio track's cue position. Moving or replacing the next track, or choosing a different cue block, cancels its superseded preparation. Turning the option off cancels this background preparation; the setting is saved. Leaving DJ mode also cancels queued-start preparation. This is bounded start-section preparation, not an entire-playlist analysis.

PREPARE NEXT TRACK STEMS prepares the remaining audio of both decks' next queued tracks from their cue points. Progress appears in the centre; press the same button again to cancel. Completed sections remain available while retained in the cache. Preparation and live deck inference share one model; live requests can take turns between preparation blocks. Video stems remain unsupported.

## Measured checks

On this development machine using the existing twelve-second reference mixture:

| Case | Time to first usable block |
| --- | --- |
| Cold model / uncached source | 10.54 seconds |
| Warm model / new uncached source | 0.64 seconds |
| Cached replay | 18 milliseconds |
| Cached replay with model stopped | 20 milliseconds |

These timings describe this test fixture and machine, not a latency guarantee for other computers or tracks. First cold startup still requires model loading, and unprepared audio still needs inference. This build uses the bundled CPU engine; no GPU runtime is included.

Checks passed for vocal/drum/bass/multiple-stem masks, restoring original audio, rolling coverage at playback speed, forward/backward seeks, cache replay, one shared model, simultaneous prepared decks, cancelling one deck while the other continues, bounded cue preparation, source invalidation and truncated-cache rejection. All 70 existing preview/stem-binding/queue-cue/local-file checks, DJ layouts at five sizes, regular layouts/manual crossfader, Skip Silence/Fade Now handoff checks, production builds and packaged runtime checks passed. Test players and caches are isolated from the user's live database. Hardware listening on the user's laptop has not been performed.

The complete Windows download includes LiveStems, the DJ skin and earlier playback fixes. Extract into a new folder before launching.
