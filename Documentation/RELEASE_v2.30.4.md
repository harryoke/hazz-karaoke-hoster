# Hazz Karaoke Hoster v2.30.4

Fixes Stems controls staying attached to an old player after the ready-cue player is promoted into a music deck. The open Stems panel now resolves the current player on every refresh and button press, for both decks. This includes mute, multi-stem solo, Restore original and model warm-up.

Regression validation: the old panel code fails the replacement-player test; the fixed production panel passes repeated Deck 2 / Deck 1 / Deck 2 player replacements. The isolated WPF harness uses in-memory players and does not open user databases, audio devices or separator processes. All 39 binding and folder checks pass. Production publish and bundled-runtime checks pass. End-to-end audible laptop playback has not been verified.

Extract this complete Windows ZIP into a new folder. The Live Stems engine is included, along with the MPEG and CPU changes from v2.30.3.
