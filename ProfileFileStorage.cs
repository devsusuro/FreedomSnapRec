using System.Security.Cryptography;
using System.Text;

namespace FreedomSnapRec;

internal sealed class PresetFileChangedException() : IOException(L.T("presets.fileChanged"));

internal static class ProfileFileStorage
{
    internal static string? ReadText(string path, int? maximumBytes = null)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (maximumBytes.HasValue && file.Length > maximumBytes.Value)
                throw new InvalidDataException(L.T("recPresets.invalid"));
            using var reader = new StreamReader(file, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal static void WriteShared(string path, string text, string? original, int? maximumBytes = null)
    {
        if (maximumBytes.HasValue && Encoding.UTF8.GetByteCount(text) > maximumBytes.Value)
            throw new InvalidDataException(L.T("recPresets.invalid"));
        // Independent profiles in the same directory share both preset files.
        using var gate = new Mutex(false, @"Local\FreedomSnapRec_Presets_" + ProfileFileIdentity.LockKey(path));
        try { gate.WaitOne(); } catch (AbandonedMutexException) { }
        try
        {
            string? current = ReadText(path, maximumBytes);
            if (current == text) return;
            if (current != original) throw new PresetFileChangedException();
            WriteText(path, text);
        }
        finally { gate.ReleaseMutex(); }
    }

    internal static void WriteText(string path, string text)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, ".snaprec-" + Guid.NewGuid().ToString("N") + ".tmp");
        var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (file)
            using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
                writer.Write(text);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
