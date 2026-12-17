namespace Dropkeeper.Core.Storage;

public sealed record StoredLogin(string AccountName, ulong SteamId, string RefreshToken);

public interface ITokenStore
{
    bool IsPersistent { get; }
    Task<StoredLogin?> LoadAsync();
    Task SaveAsync(StoredLogin login);
    Task DeleteAsync();
}
