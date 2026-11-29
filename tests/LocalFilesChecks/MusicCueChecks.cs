using HazzKaraokeHoster.App;
internal static class MusicCueChecks
{
    internal static void Run(Action<bool,string> check)
    {
        foreach (int deck in new[] {1, 2})
        {
            var a = new MusicQueueItem { FilePath = "same.mp3", Duration = TimeSpan.FromSeconds(180) };
            var b = new MusicQueueItem { FilePath = "same.mp3", Duration = TimeSpan.FromSeconds(180) };
            var c = new MusicQueueItem { FilePath = "third.mp3", Duration = TimeSpan.FromSeconds(120) };
            var queue = new List<MusicQueueItem> { a, b, c };
            var cue = new MusicDeckCue();
            cue.Select(queue[MusicDeckCue.NextIndex(queue, null)]); cue.Seek(42);
            check(cue.StartFor(a).TotalSeconds == 42 && cue.StartFor(b) == TimeSpan.Zero, $"deck {deck} cue belongs to the row, including duplicate paths");
            cue.Select(a);
            check(cue.Position.TotalSeconds == 42, $"deck {deck} display refresh preserves the selected cue");
            queue.Remove(c); queue.Insert(0, c);
            int index = MusicDeckCue.NextIndex(queue, a);
            check(index == 0 && ReferenceEquals(queue[index], c), $"deck {deck} moving a song to top schedules that song instead of old second row");
            cue.Select(queue[index]);
            check(cue.Position == TimeSpan.Zero && cue.StartFor(a) == TimeSpan.Zero, $"deck {deck} replacing the next song clears the previous start point");
            cue.Seek(25);
            check(cue.StartFor(c).TotalSeconds == 25 && queue.SequenceEqual(new[] { c, a, b }), $"deck {deck} choosing a start point leaves playlist order unchanged");
            cue.Seek(double.NaN);
            check(cue.Position.TotalSeconds == 25, $"deck {deck} invalid seek cannot corrupt the cue");
            cue.Seek(999);
            check(cue.Position.TotalSeconds < 120 && cue.Position.TotalSeconds > 119, $"deck {deck} cue cannot start beyond EOF");
            check(MusicDeckCue.NextIndex(new[] {a}, a) == -1 && MusicDeckCue.NextIndex(Array.Empty<MusicQueueItem>(), null) == -1, $"deck {deck} no next track when only the current song remains");
        }
    }
}
