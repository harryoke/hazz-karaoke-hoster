using System.Text.Json;
namespace HazzKaraokeHoster.App;

// Cosmetic refresh and speculative work only. Audio and fade clocks are unchanged.
internal static class PerformanceProfile
{
    internal static bool Laptop { get; set; } = true;
    internal static int PreviewMilliseconds => Laptop ? 350 : 150;
    internal static int PreviewWidth => Laptop ? 480 : 960;
    internal static int PreviewHeight => Laptop ? 270 : 540;
    internal static int LedMilliseconds => Laptop ? 66 : 33;
    internal static int HostDisplayMilliseconds => Laptop ? 200 : 50;
    internal static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hazz Karaoke Hoster", "performance.json");
    internal static void Load(string path)
    {
        try { Laptop = !File.Exists(path) || JsonSerializer.Deserialize<Options>(File.ReadAllText(path))?.Laptop != false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Laptop = true; }
    }
    internal static void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(new Options(Laptop))); File.Move(temp, path, true); }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
    private sealed record Options(bool Laptop);
}
