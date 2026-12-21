using System.Collections.Concurrent;
using NextcloudTalk.Api.Auth;
using NextcloudTalk.Api.Ocs;

namespace NextcloudTalk.Api.Tests.Fakes;

internal sealed class InMemoryCredentialStore : ICredentialStore
{
    private readonly ConcurrentDictionary<string, NextcloudCredentials> _entries = new();
    private int _counter;

    public IReadOnlyDictionary<string, NextcloudCredentials> Entries => _entries;

    public Task<string> SaveAsync(NextcloudCredentials credentials, CancellationToken cancellationToken)
    {
        var handle = $"handle-{Interlocked.Increment(ref _counter)}";
        _entries[handle] = credentials;
        return Task.FromResult(handle);
    }

    public Task<NextcloudCredentials?> GetAsync(string handle, CancellationToken cancellationToken) =>
        Task.FromResult(_entries.GetValueOrDefault(handle));

    public Task DeleteAsync(string handle, CancellationToken cancellationToken)
    {
        _entries.TryRemove(handle, out _);
        return Task.CompletedTask;
    }
}
