using System.Text;
using System.Text.Json;

namespace CustomTrigger.Infrastructure;

public sealed record LoadNotice(string FileName, string BackupPath, bool UsedLastGoodBackup);

public sealed class AtomicJsonStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public required string BackupsDirectory { get; init; }

    public T LoadOrCreate<T>(string path, Func<T> createDefault, out LoadNotice? notice)
        where T : class
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(BackupsDirectory);

        if (!File.Exists(path))
        {
            notice = null;
            T created = createDefault();
            Save(path, created);
            return created;
        }

        try
        {
            T loaded = DeserializeFile<T>(path);
            notice = null;
            return loaded;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            string backupName = $"{Path.GetFileName(path)}.bak-{DateTime.Now:yyyyMMdd-HHmmssfff}";
            string backupPath = UniquePath(Path.Combine(Path.GetDirectoryName(path)!, backupName));
            File.Move(path, backupPath);

            string lastGoodPath = GetLastGoodPath(path);
            if (File.Exists(lastGoodPath))
            {
                try
                {
                    T restored = DeserializeFile<T>(lastGoodPath);
                    Save(path, restored, createBackup: false);
                    notice = new LoadNotice(Path.GetFileName(path), Path.GetFileName(backupPath), true);
                    return restored;
                }
                catch (Exception backupException) when (backupException is JsonException or IOException)
                {
                    // Continue to the explicit empty/default state.
                }
            }

            T fallback = createDefault();
            Save(path, fallback, createBackup: false);
            notice = new LoadNotice(Path.GetFileName(path), Path.GetFileName(backupPath), false);
            return fallback;
        }
    }

    public void Save<T>(string path, T value, bool createBackup = true)
        where T : class
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(BackupsDirectory);

        if (createBackup && File.Exists(path))
        {
            try
            {
                T existing = DeserializeFile<T>(path);
                SaveCore(GetLastGoodPath(path), existing);
            }
            catch (Exception exception) when (exception is JsonException or IOException)
            {
                // Malformed files are handled by LoadOrCreate and are not promoted as last-good.
            }
        }

        SaveCore(path, value);
    }

    public void BackupOriginal(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        Directory.CreateDirectory(BackupsDirectory);
        string timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmssfff");
        string destination = UniquePath(Path.Combine(BackupsDirectory, $"{Path.GetFileName(path)}.v1-{timestamp}"));
        File.Copy(path, destination, false);
    }

    public static string ReadUtf8(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        return Utf8NoBom.GetString(bytes);
    }

    public static void WriteUtf8NoBom(string path, string content)
    {
        using FileStream stream = new(path, FileMode.Create, FileAccess.Write, FileShare.None, 16 * 1024,
            FileOptions.WriteThrough);
        using StreamWriter writer = new(stream, Utf8NoBom, 16 * 1024, leaveOpen: true);
        writer.Write(content);
        writer.Flush();
        stream.Flush(flushToDisk: true);
    }

    private void SaveCore<T>(string path, T value)
        where T : class
    {
        string temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        string json = JsonSerializer.Serialize(value, JsonDefaults.Options);
        try
        {
            WriteUtf8NoBom(temporaryPath, json + Environment.NewLine);
            MoveWithRetry(temporaryPath, path);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static void MoveWithRetry(string source, string destination)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(source, destination, overwrite: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 19)
                {
                    throw;
                }
                Thread.Sleep(25);
            }
        }
    }

    private static T DeserializeFile<T>(string path)
    {
        string json = ReadUtf8(path);
        T? result = JsonSerializer.Deserialize<T>(json, JsonDefaults.Options);
        return result ?? throw new JsonException("JSON root was null.");
    }

    private string GetLastGoodPath(string path)
    {
        return Path.Combine(BackupsDirectory, $"{Path.GetFileName(path)}.last-good.json");
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path))
        {
            return path;
        }

        string directory = Path.GetDirectoryName(path)!;
        string name = Path.GetFileNameWithoutExtension(path);
        string extension = Path.GetExtension(path);
        for (int i = 1; ; i++)
        {
            string candidate = Path.Combine(directory, $"{name}-{i}{extension}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }
    }
}
