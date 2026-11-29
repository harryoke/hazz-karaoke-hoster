# Hazz Karaoke Hoster v2.30.1

Load .mpg or .mpeg karaoke as usual from the library, FOLDERS, or the karaoke file picker. Hazz prepares a Windows-compatible MP4 in the background on the first load. The original stays untouched, and the original path still identifies the track in the library. First load takes longer; subsequent loads reuse the cached copy unless the source changes. Hazz uses Windows playback for the prepared karaoke picture and audio, even when VLC is the preferred audience video engine.

The cache lives in %LOCALAPPDATA%\Hazz Karaoke Hoster\MpegCompatibility. Close Hazz before clearing it. This change applies to the karaoke deck.

The supplied laserdisc MPG was tested with the bundled converter: the converted file opened with both video and audio in the Windows player, the playback clock advanced, and a second load reused the cached copy. Other laserdisc encodings may behave differently.
