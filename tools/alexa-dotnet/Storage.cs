using System.Security.Cryptography;
using System.Text.Json;
namespace MoscoGame.Alexa;

internal sealed record Profile(string Origin, string Token, string DeviceSerial, Credentials Registration, bool Group=false);
internal sealed class Storage(string folder, string keys)
{
    private string PathName => Path.Combine(folder,"native-profile.bin");
    private string KeyName => Path.Combine(keys,"native-key");
    internal bool Exists => File.Exists(PathName);
    private static void PrivateWrite(string file, byte[] bytes)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var stream = new FileStream(file,new FileStreamOptions {
            Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None,
            UnixCreateMode=UnixFileMode.UserRead | UnixFileMode.UserWrite });
        stream.Write(bytes); stream.Flush(true);
    }
    internal void Save(Profile profile)
    {
        Directory.CreateDirectory(folder); Directory.CreateDirectory(keys);
        if (!File.Exists(KeyName))
        {
            if (Exists) throw new AlexaFailure("chiave profilo mancante");
            PrivateWrite(KeyName, RandomNumberGenerator.GetBytes(32));
        }
        var key=File.ReadAllBytes(KeyName);
        var plain=JsonSerializer.SerializeToUtf8Bytes(profile);
        try
        {
            var nonce=RandomNumberGenerator.GetBytes(12);
            var tag=new byte[16]; var ciphertext=new byte[plain.Length];
            using var cipher=new AesGcm(key,16);
            cipher.Encrypt(nonce,plain,ciphertext,tag);
            var tmp=PathName+"."+Guid.NewGuid().ToString("N");
            try { PrivateWrite(tmp,[..nonce,..tag,..ciphertext]); File.Move(tmp,PathName,true); }
            finally { File.Delete(tmp); }
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
    }
    internal Profile Read()
    {
        var bytes=File.ReadAllBytes(PathName);
        if (bytes.Length<29 || bytes.Length>65536) throw new AlexaFailure("profilo non valido");
        var key=File.ReadAllBytes(KeyName); var plain=new byte[bytes.Length-28];
        try
        {
            using var cipher=new AesGcm(key,16);
            cipher.Decrypt(bytes.AsSpan(0,12),bytes.AsSpan(28),bytes.AsSpan(12,16),plain);
            return JsonSerializer.Deserialize<Profile>(plain) ?? throw new AlexaFailure("profilo non valido");
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
    }
    internal void Erase() { File.Delete(PathName); File.Delete(KeyName); }
}
