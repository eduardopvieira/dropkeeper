namespace Dropkeeper.Core.Storage;

public sealed class NullTokenStore : ITokenStore
{
    public bool IsPersistent => false;
    public Task<StoredLogin?> LoadAsync() => Task.FromResult<StoredLogin?>(null);
    public Task SaveAsync(StoredLogin login) => Task.CompletedTask;
    public Task DeleteAsync() => Task.CompletedTask;
}
