# Hazz Karaoke Hoster v2.30.11

## FX Fade pads for both music decks

Open FX FADE from either music deck or the shared mixing controls. Both decks have an independent bank of eight pads. The same pads appear inline below each deck's existing effects in the DJ-only skin.

| Pad | Hazz behaviour |
| --- | --- |
| HP 8 / HP 16 | High-pass sweep with an eight/sixteen-beat fade to silence. |
| LP 8 / LP 16 | Low-pass sweep with an eight/sixteen-beat fade to silence. |
| Loop Out | Capture the last beat of audio, repeat it, and fade over eight beats. |
| LoopChop | Capture up to four beats, progressively shorten and gate the loop, and fade over sixteen beats. |
| BSpin | Reverse buffered audio with a slowing two-beat backspin, then return to the continuing track. |
| BSpin + | Longer, stronger four-beat backspin, then return to the continuing track. |

Press an active pad again, or CANCEL FX FADE / RESTORE, to cancel smoothly. Filter and loop pads remain faded to silence until cancelled or until the track ends/stops/is replaced. Backspins return automatically. The main buttons display FX FADE ON or FX MUTED while a pad remains applied, including when its editor is closed. Existing per-deck and both-deck FX bypass commands also clear FX Fade.

Timing uses the detected BPM multiplied by the current playback tempo when analysis is reliable. Otherwise the display identifies a 120 BPM fallback. A running effect keeps the tempo captured at its trigger. Loop and spin pads enable once enough audio history has played; their disabled tooltips explain this. Filters are available immediately after playback starts.

The effects operate on captured audio without seeking the recording. The track continues underneath in slip style; cancelling returns to its current position. Music-video pictures continue normally rather than looping or reversing with these audio effects. Pads affect their own deck. Use Play, Fade Now, Smart DJ Mix or the crossfader as usual to mix between decks. Pad triggering itself does not start the other deck.

Deck volume, device mute, routing and crossfade gains remain separate from the effect. Existing echo/reverb/flanger and stem controls can be used alongside it. The effect sits after those processors and before the deck gain, so a reset cannot overwrite the user's fader or volume choices. Karaoke, search preview and soundbite pads do not expose FX Fade.

Pause freezes the effect envelope; resume continues the existing audio pipeline. Stop, an explicit seek and loading another recording clear the effect and captured audio. Cue-player promotion resolves controls against the current deck and keeps FX state on its logical deck. Captured loop effects can finish their bounded fade after source EOF, then allow normal track completion.

## Processing and validation

Eight seconds of rolling audio per player plus a bounded capture buffer support the pads without loading the entire recording. DSP and capture processing stay in the audio pipeline, with no file access or stem-model requirement. Reverse captures are filtered before faster playback to reduce high-frequency aliasing. Bypass is sample-exact once the brief cancellation ramp completes.

69 new FX Fade checks passed: all eight presets, beat-duration progress, silence hold/reset, real loop repetition across a ring-buffer wrap, rhythmic chopping, reverse/deceleration, high/low frequency selectivity, finite bounded samples, exact bypass, transport reset, bounded EOF behaviour, pause/resume, Deck 2 isolation, player swaps, mute/volume preservation and idle-player rejection. The measured HP, chop and backspin audio callback runs allocated zero bytes, including backspin completion.

The existing 70 preview/stem/cue/browser checks, 51 Smart DJ beat checks, Skip Silence/Fade Now handoff checks, DJ layout checks and five regular display sizes passed. Enlarged-text layout checks include active/muted FX labels. Production build/publish and packaged-runtime checks passed. Tests use generated samples and muted routed players; live listening on the user's laptop has not been performed.

The complete Windows package includes LiveStems, the DJ skin, Smart DJ Mix and preceding fixes. Extract into a new folder before launching.
