using System.Text;
using System.Text.Json;

namespace MoscoGame.Plus;

internal sealed class ProfileStore(string path, string hostId, JsonSerializerOptions json)
{
    internal string HostId { get; } = hostId;

    internal static ProfileStore Open(string label, JsonSerializerOptions json)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrWhiteSpace(local))
            throw new InvalidOperationException("Sul dispositivo non è disponibile una cartella dati personale.");
        var directory = Path.Combine(local, "MoscoGame", "plus");
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(directory);
        else
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var hostPath = Path.Combine(directory, "host-id");
        if (!File.Exists(hostPath))
        {
            try
            {
                WriteProtected(hostPath, $"urn:uuid:{Guid.NewGuid():D}");
            }
            catch (IOException) when (File.Exists(hostPath))
            {
                // A concurrent first invocation has already created this device identifier.
            }
        }
        var host = File.ReadAllText(hostPath).Trim();
        if (!host.StartsWith("urn:uuid:", StringComparison.Ordinal) || !Guid.TryParse(host[9..], out _))
            throw new InvalidOperationException("L'identificativo locale di MoscoGame è danneggiato.");

        return new ProfileStore(Path.Combine(directory, $"{label}.json"), host, json);
    }

    internal Registration? Read()
    {
        if (!File.Exists(path))
            return null;
        return JsonSerializer.Deserialize<Registration>(File.ReadAllText(path), json) ??
            throw new InvalidOperationException("Il profilo locale è danneggiato.");
    }

    internal void SaveNew(Registration registration)
    {
        try
        {
            WriteProtected(path, JsonSerializer.Serialize(registration, json));
        }
        catch (IOException) when (File.Exists(path))
        {
            if (Read() != registration)
                throw new InvalidOperationException("Il profilo è stato associato da un altro processo. Usa un altro nome o riprova.");
        }
    }

    internal static void WriteProtected(string path, string content)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions { Access = FileAccess.Write, Mode = FileMode.CreateNew, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            using (var stream = new FileStream(temporary, options))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(content);
            File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    internal sealed record Registration(string ClientId, string Subject);
}
