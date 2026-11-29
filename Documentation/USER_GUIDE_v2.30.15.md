# Hazz Karaoke Hoster v2.30.15 user guide

Updated 29 November 2026. This guide covers the current Windows portable build and the changes since v2.30. Earlier singer, library and audience features remain available.

## 1. Install or upgrade

1. Close every running copy of Hazz. Use LIBRARY > Backup Database before an upgrade if you already have a library.
2. Download Hazz_Karaoke_Hoster_v2.30.15_Windows_x64.zip and extract the complete ZIP into a new folder. Do not run the program inside the ZIP or copy just the executable over an older installation.
3. Keep LiveStems, Templates, libvlc and all runtime files beside Hazz Karaoke Hoster.exe. The Windows ZIP includes the stem engine; no separate engine download is needed.
4. Run Hazz Karaoke Hoster.exe and check that the header says v2.30.15. Windows x64 users do not need Visual Studio or the .NET SDK for this self-contained download.
5. Existing libraries and preferences use the normal Windows user-data location, not the extracted program folder. An upgrade therefore normally retains them. Keep the old program folder until you have checked your setup.

The Windows folder ZIP is the supported download for this release. Older single-EXE downloads belong to their labelled historical versions. No separate VLC installation is required.

## 2. First-show setup and sound outputs

1. Connect your audience display and audio interface before starting the show. Set Windows to extend displays when using a second screen.
2. Open SOUND DEVICES and choose the intended outputs for Deck 1, Deck 2, quick play, karaoke and sound effects as applicable. Check the device names rather than assuming the current Windows default is correct.
3. Play a known music file at a modest volume. Check each deck and the karaoke output independently, then check a fade. Recheck devices after reconnecting a USB interface or HDMI display.
4. Use TV or the DISPLAY menu to choose the audience display. The host console stays on your laptop; the audience window contains the presentation.
5. Import music and karaoke folders through IMPORT if you want searchable library entries. Browsing a local folder by itself does not import it.

## 3. Browse local drives and load tracks

Open FOLDERS, or LIBRARY > Browse Local Drives / Folders. Expand the drive/folder tree, select a folder, and filter its file list. Drag compatible files onto the appropriate deck. Music decks accept a selection of tracks; the karaoke deck loads the first compatible karaoke file. Audio-only tracks, music videos and karaoke files have different roles, so use the intended search/import mode.

The browser reads your folders without changing the original media. A disconnected or sleeping drive can still take time to answer a filesystem request. Confirm that your show files are accessible before performing.

## 4. Run the karaoke rotation

1. Add or select a singer and search in KARAOKE mode. Add a request to that singer, or drag a search result onto the singer row.
2. Use the visible rotation order, hold, skip-once and next-singer controls to manage the show. A singer's history retains their song preferences.
3. Load the next request, check its title/key/sync settings, then press PLAY when the singer is ready. Loading and announcing a singer are separate from starting the performance.
4. Use the existing karaoke fade-stop and next-song controls for handovers. Music automation yields while karaoke owns the audience output.

For detailed singer editing, fair rotation, imports and history workflows, use the retained full reference linked at the end of this guide.

## 5. Preview karaoke silently on the audience screen

1. Load a karaoke file while your music deck is playing.
2. Press PREVIEW on the karaoke deck. The loaded karaoke is presented on the audience screen with its karaoke audio muted; music continues.
3. Use the preview controls/status to pause, resume, restart or end the preview. PREVIEW is not a headphone cue output.
4. Press PLAY to begin the actual performance from the beginning. Check the status before starting the singer.

This feature is different from SHOW PREVIEW / HIDE PREVIEW, which shows or hides the laptop's monitoring panel. The monitoring panel mirrors the audience scene and may use an additional muted video decoder.

## 6. Skip Silence, seeking and video sync

Skip Silence scans for the start of audible material. Karaoke audio and audience video are given the same explicit start target; a cancelled or replaced load cannot apply an old scan result to a new song. Video may retain an intentional visual lead-in, so disable Skip Silence for recordings where that introduction matters.

Use CDG / VIDEO AV SYNC for a consistent picture/lyric offset. Positive values move the picture ahead of audio; negative values hold it back. Use small steps and SAVE when you want a track default. This adjusts presentation timing, not a recording whose internal timing varies. Check both the audience screen and sound after changing devices.

## 7. Legacy MPG / MPEG karaoke

Load .mpg and .mpeg karaoke as usual. On the first load Hazz prepares a Windows-compatible MP4 in the background, leaving the original unchanged. Later loads reuse the compatibility copy unless the source changes. The original path remains the library identity. Preparation time depends on the recording and computer.

Converted MPEG karaoke uses the Windows playback route even if VLC is the preferred audience engine. Cached copies are stored under %LOCALAPPDATA%\Hazz Karaoke Hoster\MpegCompatibility. Close Hazz before manually clearing that cache. Other video formats continue to use their normal playback route. Conversion support does not guarantee repair of every damaged recording.

## 8. Music queues, waveforms and start cues

Each idle music deck automatically cues its next unplayed track and shows its waveform when decoding finishes. Click the waveform to choose a start point for PLAY or FADE NOW. The waveform is an overview and can take longer to build for uncached files in laptop mode. Use the position slider if the overview is unavailable.

Reorder queued rows by dragging them. Playback scheduling follows the visible unplayed order; NOW PLAYING remains protected at the top. A cue belongs to its track; check it after replacing the queued song. Seeking a playing deck clears captured FX history, so loop/spin pads need a little audio to refill their buffers.

## 9. Manual mixing and ordinary automatic fades

1. Load music onto both decks. Start one deck, then the other in two-deck mode; the second starts muted for the manual blend.
2. Drag the crossfader left for Deck 1, right for Deck 2, or between them to blend. Both source timelines keep running.
3. Moving the slider takes manual control. Tick AUTO CROSSFADE to return to automatic operation when wanted.
4. Set the fade time and curve. FADE NOW starts a transition to a ready queued track; if both decks are already running, use the crossfader.

A transition checks that incoming audio has started. Stale visual-clock end events cannot finish the routed audio fade. A delayed UI tick is prevented from jumping straight to the fade endpoint. Single-deck/side-list mode does not offer a two-deck Fade Now.

## 10. Smart DJ Mix: beatmatching

1. Queue reasonably similar, steady-tempo audio tracks on both decks. Smart DJ analysis supports audio tracks; it is not a karaoke/video beatmatching feature.
2. Enable SMART DJ MIX. Enabling it also enables Auto Crossfade and releases manual crossfader control. Choose 4, 8, 16 or 32 transition beats in the Smart DJ options.
3. Wait until each relevant deck shows a BPM rather than analysing or a fallback message. The current and next tracks are analysed in the background and cached locally. The first transition can use an ordinary fade if analysis is not ready.
4. Start the outgoing track, then press FADE NOW or let automatic mixing approach its detected outro. The outgoing deck is the tempo master in either direction.
5. Hazz temporarily changes the incoming tempo without intentionally shifting its pitch, aligns the start at or after your waveform cue, and uses a beat-length overlap. After handover it gradually returns the incoming track to its saved tempo. A manual tempo adjustment takes precedence.

The existing matching limit is +/-8% relative to the incoming saved tempo, with half/double-time comparisons. Incompatible tempos, uncertain grids and cues too close to the end use a standard fade. This is deliberate; Smart DJ does not force every pair to match. It does not reorder your playlists, separate stems to choose transitions, or use an online generative AI account.

v2.30.15 analyses the full mix and a kick/bass band, refines BPM over a long span and checks beat support throughout the recording. It uses a new cache, so old rejected results are not reused. Noise, silence, substantial tempo changes and short isolated rhythmic sections remain unsuitable for a fixed grid. Read the specific status: analysing, failed, cancelled, low confidence or incompatible tempos require different remedies. A failed analysis is recorded in the diagnostic logs.

## 11. FX Fade pads on both music decks

Open FX FADE for the deck or the two-deck pad window; DJ-only mode also provides inline pads. Start the deck first. Filter pads are available immediately; loop/spin pads enable after enough real audio history has played.

- HP 8 / HP 16: high-pass sweep and fade over 8 or 16 beats.
- LP 8 / LP 16: low-pass sweep and fade over 8 or 16 beats.
- Loop Out: capture a one-beat loop and fade it over 8 beats.
- LoopChop: shorten and rhythmically chop captured audio while fading over 16 beats.
- BSpin / BSpin+: play buffered audio backwards with a slowing spin, then return to the continuing track; durations are 2 or 4 beats.

Press an active pad again, or CANCEL FX FADE / RESTORE, to cancel smoothly. Filter and loop pads remain faded to silence until cancelled, stopped, replaced or ended. Backspins return automatically. FX FADE ON and FX MUTED indicators remain visible after closing the editor.

Pads use detected BPM when available and otherwise display a 120 BPM fallback. Timing is captured when triggered. The underlying track continues in slip style; these audio effects do not reverse or loop a music video's picture. A pad does not start the other deck. User volume, output mute and crossfader gain remain separate. Pause/resume preserves the running envelope; Stop, a seek or another file clears it. Echo/reverb/flanger bypass commands also clear FX Fade. v2.30.12 fixed the captured-audio byte-copy problem behind loop static and broken backspins.

## 12. Live stems and preparation

Play a mono/stereo audio track and open STEMS, or use the DJ-only stem controls. Mute or solo Vocals, Drums, Bass and Other. Several solo buttons can be active together; clearing the last solo returns to the mute selection. RESTORE ORIGINAL clears the stem selection. Controls follow the current player on either deck, including after queued-player promotion.

Separation runs locally on the CPU. It is an estimate and may produce artefacts. The first request can take seconds, and both decks share the engine. If the required block is not ready, Hazz keeps the original mix until it catches up. This is not guaranteed instant separation or guaranteed vocal removal. Video stems are not supported.

In DJ mode, PREPARE NEXT TRACK STEMS prepares the upcoming audio tracks from their cue points; press the same button to cancel. Finished sections remain cached. Full performance mode can preload queued starts automatically and keep a shared model warm. A bounded disk cache reuses separated blocks. Moving or changing a file can require new analysis/preparation.

## 13. Laptop performance mode

DISPLAY > Laptop performance mode is enabled by default and saved separately. It reduces speculative work without changing the audio format, output buffer, 50 ms fade/automation timer, cue timing or audience-screen resolution.

- Laptop monitoring snapshots are capped at 480 x 270 every 350 ms instead of 960 x 540 every 150 ms. Video decoding is retained for that preview.
- Host timelines/button illumination refresh up to five times per second; deck scrolling LEDs refresh about fifteen times per second. Cosmetic refreshes are skipped while minimized.
- Waveform decoding yields more frequently, so an uncached overview can finish later.
- Entering DJ mode does not automatically load the stem model or prepare queued starts. Use live stems or PREPARE NEXT TRACK STEMS on demand. The automatic-preparation preference is retained for full mode.

Switch laptop mode off for the original refresh budgets and automatic stem preparation. An already-running shared model is not killed when changing modes, so active stems are preserved. Hiding the laptop audience preview can release its extra decoder; minimizing the host suspends that preview while the audience output continues. Exact CPU savings depend on hardware and media and have not been measured on every laptop configuration.

## 14. DJ-only skin and audience visuals

Choose DISPLAY > Console skin / layout > DJ only — stems / FX console. Stop an active karaoke performance before switching. The centre becomes a DJ control area rather than the karaoke deck; two music decks remain available.

Choose the DJ audience images/videos folder and enable its slideshow using the DJ controls. This path is independent of the karaoke audience folder. Choose another console skin to return to karaoke hosting. The normal audience settings still control applicable logos, scrollers and other presentation options.

## 15. Search menus, favourites and file maintenance

Right-click a deck row or search result for the actions available in that view. Selection is retained without forcing row focus during preview mouse input. The search menu no longer scans every result's file path just to open.

CHECK / REMOVE MISSING RESULTS starts a background scan only when requested and asks for confirmation before removing database entries. Removing an index entry does not delete the media file. Slow/disconnected drives can take time to respond; check availability before confirming that results are genuinely missing. Tag editing writes MP3 tags only after explicit Save and is refused while the file is loaded in a player.

The deck-specific right-click freeze reported during development was not reproduced in the isolated harness; the focus change is included, but resolution on every affected setup is not established. If it persists, report version, skin, whether audio continues, and whether the menu appears.

## 16. Audience presentation and retained tools

DISPLAY > Audience Settings controls images/GIFs/muted video backgrounds, slideshow, permanent logo, singer lists, scrollers, text styles, CD+G transparency and presentation fit. The two scrollers have independent settings and stay on opposite edges. CD+G colour removal can also remove lyric pixels using the same colour; preview each recording before saving a song override. Ordinary video backgrounds cannot be made transparent this way.

Library imports, Library Health Centre, relinking missing files, virtual folders, singer database editing, fair rotation, venue profiles, music history/playlists, soundbite pads and show recovery remain available. Source data imports are read-only; confirm proposed mappings and repairs before applying them. Use the retained reference for the detailed older workflows and each tool's prompts.

## 17. Troubleshooting and verification

- No sound or repeating/jumpy playback: check SOUND DEVICES first, including after HDMI/USB changes. Test a known-good local file and the affected file with each intended output.
- Choppy audio: keep laptop mode on, hide an unneeded monitoring preview, and compare ordinary playback with stems/preparation disabled. If only stems cause overload, prepare tracks beforehand or use the original mix. This does not change Windows power settings automatically.
- Smart DJ fallback: wait for analysis, check both BPM/status messages, choose a closer-tempo pair, and check the incoming cue. A safe standard fade is expected for unsuitable material.
- Static or silence after FX: confirm v2.30.15, cancel FX Fade/restore original, and check the FX MUTED indicator and crossfader position. Let loop/spin history refill after a seek.
- MPG black screen: allow first-load preparation to finish and check the reported load error. The original remains untouched. Test the cache copy only after preparation succeeds.
- Persistent problems: diagnostic logs are in %LOCALAPPDATA%\Hazz Karaoke Hoster\Logs. Include version, file type, output device, skin and the steps that trigger the issue.

Automated validation includes 55 beatmix checks, 73 FX checks, nine performance-profile checks, menu checks with 20,000 results, eight real MP3 grids and fourteen adjacent-pair beatmatched plans. Planner checks are not a claim that every audible transition has been listened to. Physical multi-device and multi-hour show testing remains dependent on the user's setup.

## 18. Source build and further reference

Install Visual Studio 2026 with .NET desktop development, or the .NET 10 SDK. Open HazzKaraokeHoster.sln and build Release/x64, or run dotnet restore followed by dotnet publish src/HazzKaraokeHoster.App/HazzKaraokeHoster.App.csproj -c Release -r win-x64 --self-contained true -o RELEASE/HazzKaraokeHoster_v2.30.15.

The source archive is not a ready-to-run Windows installation. For stems, point HAZZ_LIVE_STEMS_ENGINE at the LiveStems directory from the complete Windows package when using BUILD-FOLDERS.cmd, or copy that directory beside your published executable. Retain its Python runtime, model, notices and licenses. BUILD-FOLDERS.cmd also runs the project checks; its fixture/engine prerequisites are described in the test documentation.

[Current release and downloads](https://github.com/harryoke/hazz-karaoke-hoster/releases/tag/v2.30.15) · [Online manual](https://harryoke.github.io/hazz-karaoke-hoster/manual.html) · [Retained detailed reference](https://harryoke.github.io/hazz-karaoke-hoster/manual-v2.30.html) · [Source repository](https://github.com/harryoke/hazz-karaoke-hoster)

Copyright © 2026 Hazz Karaoke. Original code, documentation, branding and artwork retain their stated licence. Bundled third-party components retain their respective licences and notices.
