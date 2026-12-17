using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Dropkeeper.Core.Storage;

[SupportedOSPlatform("windows")]
public sealed class DpapiTokenStore(string filePath) : ITokenStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Dropkeeper.v1");

    public bool IsPersistent => true;

    public async Task<StoredLogin?> LoadAsync()
    {
        if (!File.Exists(filePath)) return null;
        try
        {
            var protectedBytes = await File.ReadAllBytesAsync(filePath);
            var plain = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<StoredLogin>(plain);
        }
        catch (Exception e) when (e is CryptographicException or JsonException)
        {
            return null;
        }
    }

    public async Task SaveAsync(StoredLogin login)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var plain = JsonSerializer.SerializeToUtf8Bytes(login);
        var protectedBytes = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        var tmp = filePath + ".tmp";
        await File.WriteAllBytesAsync(tmp, protectedBytes);
        File.Move(tmp, filePath, overwrite: true);
    }

    public Task DeleteAsync()
    {
        File.Delete(filePath);
        return Task.CompletedTask;
    }
}
