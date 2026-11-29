# Hazz Karaoke Hoster v2.30.10

## Optional Smart DJ Mix

Enable SMART DJ MIX beside the music crossfade controls in the DJ console or regular karaoke/music console. The option is off by default. Enabling it also enables Auto Crossfade. SMART OPTIONS selects a 4, 8, 16 or 32-beat transition; the default is 16. Settings are saved with the interface layout.

Smart mode applies to new music-deck starts and transitions in either direction. The outgoing deck is the tempo master. Compatible incoming tracks are pitch-preservingly stretched within 8% of their saved tempo, with half/double-time grid interpretations considered. The incoming start is aligned at or after the waveform cue; a zero cue can advance past a silent intro. Cue points, queue order and source files are preserved. Incoming phase receives at most one correction while its gain is still zero. No corrective seeks occur during the audible fade.

Beatmatched transitions use a continuous equal-power blend and the selected beat count. Automatic transitions begin ahead of the detected quiet outro rather than waiting for the final seconds. After the handover, the new deck gradually returns to its saved tempo over approximately twelve seconds of active playback. A manual tempo change takes precedence. Temporary matching does not save or overwrite tempo preferences.

Fade Now uses the same matching and transition plan. Dragging the crossfader retains manual control and switches Auto Crossfade off as before. Smart matching remains armed for subsequent deck starts; enable Auto Crossfade again for automatic transitions.

## Local analysis and fallbacks

The feature uses local onset-energy, tempo and beat-phase analysis; it is signal-based automation, not a neural or generative AI DJ. Analysis runs one track at a time in the background, with periodic yields, and small results are cached under LocalAppData/Hazz Karaoke Hoster/BeatAnalysis-v1. Decoding uses Media Foundation, matching the routed music audio engine. Stereo channel energy is combined without phase cancellation. The analysis limit is thirty minutes per track.

BPM and readiness appear below the crossfader. While analysis is pending, or when rhythm confidence is low, tempi differ too much, a cue is too near the ending, or the source is a video, the feature uses the normal crossfade settings and original saved tempo. Variable-tempo/live material can therefore use the fallback. Analysis availability and beat-grid quality determine how much matching is possible; this is not a guaranteed seamless remix of every genre or recording. Karaoke playback is excluded.

## Validation

51 new beat-mix checks passed, covering pulse trains from 60 to 174 BPM, beat offsets, silence, irregular and drifting rhythms, quiet outro detection, both deck directions, cue bounds, half/double-time matching, tempo limits, short-tail fallback, fade continuity, bounded gradual tempo return, real WAV decoding, phase-inverted stereo, cache/source preservation and cancellation. Pitch-preserving stretch was checked using generated 440 Hz audio. Two actual muted routed players passed rendered-clock progression, close beat-phase alignment at matched tempo and pause-clock checks.

The 70 existing cue/queue, preview, stems-binding and local-file checks passed, along with Skip Silence/Fade Now playback handoff checks. DJ layouts and Smart mode in the regular console passed at five display sizes, including 150% text scaling in the regular console. Settings tests verified opt-in defaults and persistence across skin changes. Production build/publish and packaged runtime checks passed.

Tests use generated audio, isolated players, template windows and scratch caches. They do not constitute acoustic measurements of the audience output or listening tests on the user's laptop.

The complete Windows download retains the DJ skin, independent DJ slideshow, warm/cached LiveStems engine, and earlier fixes. Extract into a new folder before launching.
