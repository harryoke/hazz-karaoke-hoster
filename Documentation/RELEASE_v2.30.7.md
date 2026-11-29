# Hazz Karaoke Hoster v2.30.7

## Next-track waveform cueing

Each idle music deck displays its next queued track, labelled CUED, without starting audio. Click its waveform or position slider to select a start point. The deck Play button, Fade Now and automatic transitions start that track at the chosen position. Click the left edge to cue from the beginning. Duration discovery and waveform generation run in the background; wait for the track duration before setting a cue. Clicking a playing or paused track's waveform retains the existing seek behaviour.

Cue points belong to the individual queue row in the current session, including duplicate copies of a file. Changing the next queued song resets the cue to zero. Cueing neither marks the song played nor writes a play-history entry. Play starts the next queued row rather than a merely highlighted row; move a song to the top to make it next.

## Queue-order correction

Transitions resolve the first unplayed row from the actual queue order at the time of starting, skipping the current track. They no longer use a saved next-track index that could become stale after dragging songs. Moving a song to the top therefore makes it next without rotating it to the bottom and starting the old second song. Both decks use the same rule.

The routed audio engine receives an explicit start position before beginning output, including when promoting a preloaded player. A new source cannot accidentally reuse the old visual clock's position.

## Validation

- All 70 local browser, stem binding, silent karaoke preview and music cue checks passed. Cue checks cover both decks, reordered queues, duplicate file paths, cue replacement, refresh retention and end-of-track bounds.
- Muted real decoder checks verified a new music source starts at the explicit cue position. Playback handoff regression checks, including Skip Silence synchronisation, real audio EOF and failed output detection, passed.
- Production build/publish, five layout sizes, manual crossfader and packaged runtime checks passed.

Tests use generated media and isolated players/adapters. Live listening on the user's laptop has not been performed. Cue points are session-only. The complete Windows package includes LiveStems, silent audience preview and earlier playback fixes. Extract into a new folder before launching.
