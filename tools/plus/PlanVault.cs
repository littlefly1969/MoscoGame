using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MoscoGame.Plus;

internal sealed record SavedPlan(string Subject,OpenAiPlan.Session Session,string Model,bool NeedsLogin=false);

// Key material and encrypted profiles have separate lifecycles and separate Docker volumes.
// Only the AI service mounts them. No plaintext credential file exists, even during rotation.
internal sealed class PlanVault : IDisposable
{
    private readonly FileStream lease;
    private readonly string file;
    private readonly byte[] key;
    internal string HostId { get; }
    private readonly Lock gate=new();
    private Dictionary<string,SavedPlan> profiles;

    internal PlanVault(string directory,string keyDirectory)
    {
        file=Path.Combine(directory,"accounts.bin");
        lease=new FileStream(Path.Combine(directory,"writer.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        try
        {
            var keyPath=Path.Combine(keyDirectory,"key");
            var hostPath=Path.Combine(directory,"host-id");
            if (!File.Exists(keyPath) && !File.Exists(file))
                ProfileStore.WriteProtected(keyPath,Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            if (!File.Exists(hostPath) && !File.Exists(file))
                ProfileStore.WriteProtected(hostPath,$"urn:uuid:{Guid.NewGuid():D}");
            key=Convert.FromBase64String(File.ReadAllText(keyPath));
            HostId=File.ReadAllText(hostPath);
            if (key.Length!=32 || !HostId.StartsWith("urn:uuid:",StringComparison.Ordinal) ||
                !Guid.TryParseExact(HostId[9..],"D",out _)) throw new InvalidDataException();
            profiles=File.Exists(file) ? Read() : [];
            if (!File.Exists(file)) Save(profiles);
        }
        catch { lease.Dispose(); throw; }
    }

    private Dictionary<string,SavedPlan> Read()
    {
        var encrypted=File.ReadAllBytes(file);
        if (encrypted.Length<29) throw new InvalidDataException();
        var plain=new byte[encrypted.Length-28];
        try
        {
            using var aes=new AesGcm(key,16);
            aes.Decrypt(encrypted.AsSpan(0,12),encrypted.AsSpan(28),encrypted.AsSpan(12,16),plain,Encoding.UTF8.GetBytes(HostId));
            return JsonSerializer.Deserialize<Dictionary<string,SavedPlan>>(plain) ?? throw new InvalidDataException();
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private void Save(Dictionary<string,SavedPlan> next)
    {
        var plain=JsonSerializer.SerializeToUtf8Bytes(next);
        var encrypted=new byte[28+plain.Length];
        try
        {
            RandomNumberGenerator.Fill(encrypted.AsSpan(0,12));
            using var aes=new AesGcm(key,16);
            aes.Encrypt(encrypted.AsSpan(0,12),plain,encrypted.AsSpan(28),encrypted.AsSpan(12,16),Encoding.UTF8.GetBytes(HostId));
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
        var tmp=file+".new";
        var options=new FileStreamOptions { Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
        File.Delete(tmp);
        using (var stream=new FileStream(tmp,options)) { stream.Write(encrypted); stream.Flush(true); }
        File.Move(tmp,file,true);
        profiles=next;
    }

    internal SavedPlan? Find(string binding)
    {
        lock (gate) return profiles.GetValueOrDefault(binding);
    }

    internal void Update(string binding,SavedPlan? value)
    {
        lock (gate)
        {
            var next=new Dictionary<string,SavedPlan>(profiles);
            if (value==null)
            {
                if (!next.Remove(binding)) return;
            }
            else
            {
                if (next.Any(p=>p.Key!=binding && (p.Value.Subject==value.Subject ||
                    p.Value.Session.Client==value.Session.Client)) ||
                    (next.TryGetValue(binding,out var current) && (current.Subject!=value.Subject ||
                     current.Session.Client!=value.Session.Client)))
                    throw new PlanError(409,"Profilo OpenAI non associabile. Verifica l’account o revoca prima il collegamento precedente.");
                next[binding]=value;
            }
            Save(next);
        }
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(key);
        lease.Dispose();
    }
}

internal sealed class PlanError(int status,string detail, MoscoGame.Cards.PlanReport? report=null) : Exception(detail)
{
    internal int Status { get; }=status;
    internal MoscoGame.Cards.PlanReport? Report { get; }=report;
}
