using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using HazzKaraokeHoster.Playback;

namespace HazzKaraokeHoster.App;

internal static class LiveStemCache
{
    // Lossless float blocks. Model/context revisions must change this namespace.
    internal static string Root { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hazz Karaoke Hoster", "StemCache-v1");
    private const long Limit = 2L * 1024 * 1024 * 1024;
    private static int _writes;
    internal static string Identity(string path)
    {
        var file = new FileInfo(path);
        var source = Path.GetFullPath(path).ToUpperInvariant() + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks + "|a004b279-context22050-block176400-v1";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
    }
    private static string FileName(string identity, long start) => Path.Combine(Root, identity, start + ".hsc");
    internal static LiveStemBlock? Read(string identity, long start)
    {
        try
        {
            var path = FileName(identity, start);
            using var stream = File.OpenRead(path); using var reader = new BinaryReader(stream);
            if (reader.ReadInt32() != 0x31435348 || reader.ReadInt64() != start) return null;
            int frames = reader.ReadInt32();
            if (frames < 1 || frames > LiveStemBlock.BlockFrames || stream.Length != 16L + frames * 32L) return null;
            var samples = new float[frames * 8]; stream.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan()));
            if (samples.Any(x => !float.IsFinite(x))) return null;
            return new LiveStemBlock(start, frames, samples);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
    internal static void Write(string identity, LiveStemBlock block)
    {
        string path = FileName(identity, block.Start), temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = File.Create(temp))
            {
                using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
                writer.Write(0x31435348); writer.Write(block.Start); writer.Write(block.Frames);
                stream.Write(MemoryMarshal.AsBytes(block.Samples.AsSpan()));
            }
            File.Move(temp, path, overwrite: true);
            if (Interlocked.Increment(ref _writes) % 16 == 1) Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
    private static void Trim()
    {
        var files = new DirectoryInfo(Root).EnumerateFiles("*.hsc", SearchOption.AllDirectories).OrderBy(f => f.LastWriteTimeUtc).ToArray();
        long total = files.Sum(f => f.Length);
        foreach (var file in files)
        {
            if (total <= Limit) break;
            long length = file.Length; file.Delete(); total -= length;
        }
    }
}
