# Hazz Karaoke Hoster v2.30.8

## DJ-only console

Select DISPLAY > Console skin / layout > DJ only — stems / FX console. The middle karaoke workspace is replaced by a DJ performance panel. Both music decks and their existing players, playlists, waveforms and cue points remain in place. The centre includes vocal/drum/bass/other Mute and multi-Solo controls for both decks, restore-original buttons, Echo/Reverb/Flanger controls, FX wet/dry and bypass, tempo, music folders, and the existing crossfader, Auto Crossfade and Fade Now controls. Long panels scroll vertically at smaller window sizes.

Switch back to another skin to restore the karaoke deck and singer queue. Stop an active karaoke performance before entering DJ mode. DJ mode uses two music decks; choosing a karaoke-only, focus or single-deck mode returns to the regular console. Skin switching does not recreate the music players.

## Separate DJ audience visuals

Choose DJ MEDIA FOLDER in the centre and enable the DJ slideshow. This folder is independent of the existing karaoke audience background folder. Images, GIFs and muted background videos use the existing slideshow engine; playing deck music videos take priority. The audience window switches to DJ mode, hiding singer information, karaoke scrollers, call-ups, now-singing information and the Kamikaze banner while retaining configured logo and bezel support. SHOW AUDIENCE SCREEN opens the output.

DJ folder, enable state and console choice are saved. Returning to a karaoke console restores its usual background folder and audience settings. An unset DJ folder does not fall back to karaoke visuals.

## Validation

DJ tests passed for both deck FX routing, player swaps, five display sizes, vertical access to controls, switching among skins, restoration of original playlists/mixing controls, settings persistence and audience overlay/folder changes. Normal console layouts and manual crossfader checks passed at five sizes. Production build/publish and packaged runtime checks passed. Tests use isolated UI templates and audience windows rather than the user's database. Hardware listening has not been performed.

The Windows package includes LiveStems and prior playback fixes. This build changes the interface, not the separation engine speed. Extract into a new folder before launching.
