# Hazz Karaoke Hoster v2.30.14

Laptop performance mode is enabled by default. Toggle DISPLAY > Laptop performance mode to restore the original refresh budgets and automatic stem preparation. The choice is saved separately in performance.json in the normal application-data folder.

Designed to reduce speculative CPU/RAM work on laptops, including the reported ASUS Vivobook 16 M1605Y family. Exact CPU/RAM and on-device performance have not been measured. This is not a promise of a particular CPU percentage or of real-time stem separation on every configuration.

- Host audience-preview snapshots: up to 480 x 270 every 350 ms instead of 960 x 540 every 150 ms. The audience screen itself keeps its original quality and animation timing; video decoding is retained for the host preview.
- Host player displays and button illumination: up to five updates per second instead of twenty. Deck scrolling LEDs: about fifteen instead of thirty updates per second. Cosmetic updates are skipped while minimized.
- Waveform generation still uses one shared decode gate and a bounded cache, but yields every four decode blocks for four milliseconds in laptop mode, instead of every sixteen blocks for two milliseconds. An uncached waveform can take longer to finish.
- Entering DJ mode does not automatically warm the stem model or prepare queued starts. Live stem controls and PREPARE NEXT TRACK STEMS still load/process on demand. The automatic-preparation preference is retained for full mode; its checkbox is disabled while laptop mode is on. An already-running shared model is not killed when toggling modes, so active stems are preserved. Returning to full mode can warm the model normally.

The audio sample format, output buffer, 50 ms automation/fade timer, beatmatching, cue points, karaoke/video timing and audience display resolution are unchanged. Prior FX audio-buffer and right-click maintenance changes are retained.

Validation: nine isolated profile tests cover defaults, saved choices, corrupt settings, restored full-mode budgets, skipped automatic stem preparation and zero stem-process launches on the laptop warmup path. Menu tests exercise both decks and 20,000 search results. Playback FX and beat/fade regressions are run separately. No full live host is launched during these tests, and live databases/settings are not modified.

Extract the complete Windows package into a new folder. The LiveStems engine folder is included.
