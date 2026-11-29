namespace HazzKaraokeHoster.App;

// Cue ownership follows the queue row, including duplicate files.
internal sealed class MusicDeckCue
{
    public MusicQueueItem? Item { get; private set; }
    public TimeSpan Position { get; private set; }
    public static int NextIndex(IEnumerable<MusicQueueItem> queue, MusicQueueItem? current)
    {
        int i = 0;
        foreach (var item in queue)
        {
            if (!ReferenceEquals(item, current)) return i;
            i++;
        }
        return -1;
    }
    public void Select(MusicQueueItem? item)
    {
        if (ReferenceEquals(Item, item)) return;
        Item = item;
        Position = TimeSpan.Zero;
    }
    public void Seek(double seconds)
    {
        if (Item?.Duration is not TimeSpan duration || duration <= TimeSpan.Zero || !double.IsFinite(seconds)) return;
        Position = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Math.Max(0, duration.TotalSeconds - 0.05)));
    }
    public TimeSpan StartFor(MusicQueueItem item) => ReferenceEquals(Item, item) ? Position : TimeSpan.Zero;
}
