# Changes since the published v2.30 release

Current build: v2.30.15, 29 November 2026. Previous public release: v2.30, 10 November 2026.

- MPG/MPEG karaoke compatibility: background conversion/cache, source-preserving preparation, cadence and seek-point improvements.
- Stability/CPU: less redundant cue work, lower polling for video/audio-only karaoke, preview suspension on minimize, disabled-normalization fast bypass.
- Stem controls follow the current player on both decks after cue promotion.
- Skip Silence explicitly synchronizes karaoke audio/video starts and rejects stale operations.
- Fade Now checks incoming output, rejects stale visual end events and bounds fade progress after UI stalls.
- Silent karaoke preview on the audience screen while music continues.
- Idle decks auto-cue the next track; waveform clicks choose a start cue. Scheduling follows visible unplayed queue order.
- DJ-only console with inline stems/FX and independent DJ slideshow folder.
- Shared warm stem model, persistent block cache, automatic queued-start preload in full mode and cancellable manual preparation.
- Smart DJ Mix: local beat analysis, pitch-preserving tempo matching, cue-aware phase alignment, 4/8/16/32-beat transitions, early outro mixing and gradual tempo return.
- FX Fade: HP 8/16, LP 8/16, Loop Out, LoopChop, BSpin and BSpin+ on both music decks, smooth cancellation and active/muted indicators.
- Captured-audio copy fix for loop static and broken backspins.
- Search-menu opening no longer scans file paths; missing-result checks run in the background on request. Removed forced row focus. The deck-specific reported freeze still requires affected-setup confirmation.
- Saved Laptop performance mode, enabled by default: lighter host previews/displays, more cooperative waveform decoding and on-demand stem warmup/preparation.
- Smart DJ analysis repair: kick/bass band, long-span tempo refinement, beat-coverage confidence, new cache and specific fallback reasons.

[Comprehensive user guide](USER_GUIDE_v2.30.15.md). LiveStems remains included in the complete Windows ZIP. Smart DJ uses local signal analysis, not a generative AI service. Tests do not establish performance on every laptop or every recording.
