# Hazz Karaoke Hoster v2.30.15

Fixes excessive Smart DJ fade fallback on steady dance tracks.

The previous confidence metric measured what proportion of all detected notes landed near the grid. Vocals, offbeats and syncopated instruments lowered that score even when a regular pulse was present. Most inspected saved grids were below the 0.65 reliability threshold, so a pair of tracks rarely qualified for matching.

The revised analyzer refines BPM using long-span onset phase coherence, then checks beat coverage across the recording and in each quarter of the track. A second analysis emphasizes the 30–180 Hz kick/bass band to reduce interference from other instruments. Full-band audio still supplies first-audible and mix-out detection. The reliability threshold remains 0.65, and silence, irregular material, substantial tempo drift, mid-track tempo changes and short isolated rhythmic fragments continue to fall back.

BeatAnalysis-v2 and a new algorithm key prevent reuse of rejected v1 results. Old cache files are left untouched. After starting this build, enable SMART DJ MIX and allow both decks to finish analysing before testing a transition. The outgoing deck remains the tempo master; the existing +/-8% matching limit, user cue points and safe fallback are retained. Analysis failures, cancellation and low confidence now have distinct status messages. Analysis is signal based and local; no online AI account is required.

Validation: eight real MP3s from the user's queued dance playlist produced reliable production-service grids and fourteen adjacent-pair transition plans matched in both directions. These are automated analysis/planner checks, not a claim that every audible transition has been listened to. The generated-signal and routed playback checks cover stable/fractional tempos, syncopated subdivisions, silence, noise, tempo drift/change, short rhythmic fragments, cue safety, excessive tempo differences, phase alignment, pitch preservation and tempo return. FX Fade regression checks are retained. Laptop performance mode from v2.30.14 remains enabled by default.

No full live host or live database/settings are opened during tests. Real-file tests use a separate temporary cache and do not modify the MP3s. Extract the complete Windows package into a new folder; LiveStems is included.
