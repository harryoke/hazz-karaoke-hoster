# Hazz Karaoke Hoster v2.30.3

- Minimizing the host suspends the audience preview and releases its decoder while the audience output keeps playing. Restoring the host reconnects the preview.
- The preview avoids repeated hidden layout passes and unnecessary seeks and aspect-ratio updates.
- Karaoke visual polling stops during pause and idle. Video and audio-only tracks update less often than CD+G graphics. Queue-time estimates refresh less often during playback and still update on queue changes.
- Disabled audio normalization bypasses the RMS and limiter loop at unity gain. Enabled normalization and its fade back to unity remain available.
- Live Stems runs one inference block at a time across the two decks to limit CPU contention. Simultaneous stem requests can take longer; the original mix remains the fallback.
- Retains all v2.30.2 MPEG changes and the bundled Live Stems engine.

The tests verify playback, preview minimize and restore, cache reuse with the reported MPEG, and Live Stems. Overall CPU savings and stutter on the affected laptop have not been measured.
