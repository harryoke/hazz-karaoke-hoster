# Hazz Karaoke Hoster v2.30.2 MPEG playback

Hazz rebuilds the compatibility copy automatically with frame cadence taken from the MPEG sequence header when available and more frequent seek points. Audience video corrects only sustained drift on these converted tracks; manual seeks and saved A/V offsets still work. Old conversion copies are not reused.

Tested with the reported laserdisc MPG: fresh conversion took 6.7 seconds, the Windows player opened both streams and advanced playback, and a second load used the cache. Most video frames now have exactly uniform duration. Some timing gaps remain in this source and playback smoothness on the affected setup has not been verified.
