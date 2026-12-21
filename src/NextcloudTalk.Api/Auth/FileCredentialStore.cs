using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using NextcloudTalk.Api.Configuration;
using NextcloudTalk.Api.Ocs;

namespace NextcloudTalk.Api.Auth;

/// <summary>
/// Stores each credential as one Data-Protection-encrypted file named after its
/// handle. Deliberately boring: no database to operate, and the blast radius of a
/// leaked file is a single user whose app password can be revoked in Nextcloud.
/// </summary>
internal sealed class FileCredentialStore : ICredentialStore
{
    private const string ProtectorPurpose = "NextcloudTalk.Api.AppPassword.v1";

    private readonly IDataProtector _protector;
    private readonly AddInOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<FileCredentialStore> _logger;
    private readonly string _directory;

    public FileCredentialStore(
        IDataProtectionProvider dataProtectionProvider,
        IOptions<AddInOptions> options,
        IHostEnvironment environment,
        TimeProvider timeProvider,
        ILogger<FileCredentialStore> logger)
    {
        _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;

        _directory = Path.IsPathRooted(_options.CredentialStorePath)
            ? _options.CredentialStorePath
            : Path.Combine(environment.ContentRootPath, _options.CredentialStorePath);

        Directory.CreateDirectory(_directory);
    }

    public async Task<string> SaveAsync(NextcloudCredentials credentials, CancellationToken cancellationToken)
    {
        var handle = GenerateHandle();
        var now = _timeProvider.GetUtcNow();
        var record = new CredentialRecord(
            credentials.LoginName,
            credentials.AppPassword,
            now,
            now);

        await WriteAsync(handle, record, cancellationToken);

        _logger.LogInformation("Zugangsdaten für {LoginName} gespeichert.", credentials.LoginName);
        return handle;
    }

    public async Task<NextcloudCredentials?> GetAsync(string handle, CancellationToken cancellationToken)
    {
        if (!TryResolvePath(handle, out var path) || !File.Exists(path))
        {
            return null;
        }

        CredentialRecord? record;
        try
        {
            var protectedBytes = await File.ReadAllBytesAsync(path, cancellationToken);
            var plaintext = _protector.Unprotect(protectedBytes);
            record = JsonSerializer.Deserialize<CredentialRecord>(plaintext);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            // Unreadable means the Data Protection keys changed or the file was
            // tampered with. Either way the credential is gone - drop it so the user
            // is sent through the login flow instead of hitting this every time.
            _logger.LogWarning(ex, "Gespeicherte Zugangsdaten sind unlesbar und werden verworfen.");
            TryDelete(path);
            return null;
        }

        if (record is null)
        {
            TryDelete(path);
            return null;
        }

        var now = _timeProvider.GetUtcNow();
        var idleFor = now - record.LastUsedUtc;

        if (idleFor > TimeSpan.FromDays(_options.CredentialIdleDays))
        {
            _logger.LogInformation(
                "Zugangsdaten für {LoginName} sind abgelaufen (seit {Days} Tagen unbenutzt).",
                record.LoginName, _options.CredentialIdleDays);
            TryDelete(path);
            return null;
        }

        // Touch the record so active users are not logged out by the idle expiry.
        // A day's granularity is plenty and keeps writes off the hot path.
        if (idleFor > TimeSpan.FromDays(1))
        {
            await WriteAsync(handle, record with { LastUsedUtc = now }, cancellationToken);
        }

        return new NextcloudCredentials(record.LoginName, record.AppPassword);
    }

    public Task DeleteAsync(string handle, CancellationToken cancellationToken)
    {
        if (TryResolvePath(handle, out var path))
        {
            TryDelete(path);
        }

        return Task.CompletedTask;
    }

    private async Task WriteAsync(string handle, CredentialRecord record, CancellationToken cancellationToken)
    {
        if (!TryResolvePath(handle, out var path))
        {
            throw new InvalidOperationException("Ungültiges Handle beim Speichern der Zugangsdaten.");
        }

        var plaintext = JsonSerializer.SerializeToUtf8Bytes(record);
        var protectedBytes = _protector.Protect(plaintext);

        // Write-then-move so a crash mid-write cannot leave a truncated file behind.
        var temporaryPath = path + ".tmp";
        await File.WriteAllBytesAsync(temporaryPath, protectedBytes, cancellationToken);
        File.Move(temporaryPath, path, overwrite: true);
    }

    /// <summary>
    /// 256 bits of entropy, URL-safe. Handles are bearer credentials, so they must be
    /// unguessable.
    /// </summary>
    private static string GenerateHandle() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

    /// <summary>
    /// Maps a handle to a file path, rejecting anything that is not a handle we could
    /// have issued. This is what keeps a caller from walking out of the directory.
    /// </summary>
    private bool TryResolvePath(string handle, out string path)
    {
        path = string.Empty;

        if (string.IsNullOrEmpty(handle) || handle.Length is < 16 or > 128)
        {
            return false;
        }

        foreach (var character in handle)
        {
            var allowed = char.IsAsciiLetterOrDigit(character) || character is '-' or '_';
            if (!allowed)
            {
                return false;
            }
        }

        path = Path.Combine(_directory, handle + ".bin");
        return true;
    }

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Zugangsdaten-Datei konnte nicht gelöscht werden.");
        }
    }

    private sealed record CredentialRecord(
        string LoginName,
        string AppPassword,
        DateTimeOffset CreatedUtc,
        DateTimeOffset LastUsedUtc);
}
