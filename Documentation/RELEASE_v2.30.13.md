# Hazz Karaoke Hoster v2.30.13

Right-click responsiveness maintenance build.

- Opening the search menu no longer calls File.Exists on the selected song or every visible result. This could block the UI for large result sets and unavailable drives.
- Check / remove missing results now scans a snapshot in the background when explicitly requested. Duplicate scans are prevented. Confirmation is still required before deleting database records; media files are never deleted.
- Deck and search right-click handlers retain selection without forcing row.Focus during preview mouse input. WPF manages focus when opening the menu.

Validation: isolated tests exercise the production deck menu setup, production row-selection handlers, production search-menu handler and menu styles without opening the live host, database or players. Includes 20,000 search results with unavailable paths and a dispatcher heartbeat while each menu is open. The previously reported deck-specific freeze was not reproduced in this harness, so this build requires user confirmation of that symptom. The search-menu blocking filesystem work was confirmed by source inspection and removed. The prior v2.30.12 audio-buffer fix is retained.

Extract the complete Windows package into a new folder. LiveStems is included. Existing application data is retained.
