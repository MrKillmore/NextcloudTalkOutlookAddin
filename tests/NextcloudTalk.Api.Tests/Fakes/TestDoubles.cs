using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace NextcloudTalk.Api.Tests.Fakes;

/// <summary>Hands out one <see cref="HttpClient"/> built on a stub handler.</summary>
internal sealed class StubHttpClientFactory : IHttpClientFactory
{
    private readonly HttpMessageHandler _handler;
    private readonly Uri _baseAddress;

    public StubHttpClientFactory(HttpMessageHandler handler, string baseAddress = "https://cloud.example.test/")
    {
        _handler = handler;
        _baseAddress = new Uri(baseAddress);
    }

    public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false)
    {
        BaseAddress = _baseAddress,
    };
}

/// <summary>
/// Reversible, non-secret "protection". Keeps the credential-store tests free of key
/// management while still proving the store round-trips through a protector.
/// </summary>
internal sealed class ReversibleDataProtectionProvider : IDataProtectionProvider
{
    public IDataProtector CreateProtector(string purpose) => new ReversibleProtector(purpose);

    private sealed class ReversibleProtector : IDataProtector
    {
        private readonly byte[] _key;

        public ReversibleProtector(string purpose) => _key = Encoding.UTF8.GetBytes(purpose);

        public IDataProtector CreateProtector(string purpose) => new ReversibleProtector(purpose);

        public byte[] Protect(byte[] plaintext) => Transform(plaintext);

        public byte[] Unprotect(byte[] protectedData) => Transform(protectedData);

        private byte[] Transform(byte[] input)
        {
            var output = new byte[input.Length];
            for (var i = 0; i < input.Length; i++)
            {
                output[i] = (byte)(input[i] ^ _key[i % _key.Length]);
            }

            return output;
        }
    }
}

internal sealed class TestHostEnvironment : IHostEnvironment
{
    public TestHostEnvironment(string contentRootPath) => ContentRootPath = contentRootPath;

    public string EnvironmentName { get; set; } = "Test";

    public string ApplicationName { get; set; } = "NextcloudTalk.Api.Tests";

    public string ContentRootPath { get; set; }

    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}

/// <summary>A scratch directory that cleans up after itself.</summary>
internal sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "nctalk-tests-" + Guid.NewGuid().ToString("n"));

        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }
}

/// <summary>Fails every request, to exercise transport error handling.</summary>
internal sealed class ThrowingHttpMessageHandler : HttpMessageHandler
{
    private readonly Exception _exception;

    public ThrowingHttpMessageHandler(Exception exception) => _exception = exception;

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken) => Task.FromException<HttpResponseMessage>(_exception);
}

/// <summary>A clock the tests move by hand.</summary>
internal sealed class TestTimeProvider : TimeProvider
{
    private DateTimeOffset _now;

    public TestTimeProvider(DateTimeOffset start) => _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan amount) => _now = _now.Add(amount);
}

/// <summary>
/// Scheitert beim Verschlüsseln - bildet nach, was DPAPI ohne Benutzerprofil tut.
/// </summary>
internal sealed class FailingDataProtectionProvider : IDataProtectionProvider
{
    public IDataProtector CreateProtector(string purpose) => new FailingProtector();

    private sealed class FailingProtector : IDataProtector
    {
        public IDataProtector CreateProtector(string purpose) => this;

        public byte[] Protect(byte[] plaintext) =>
            throw new System.Security.Cryptography.CryptographicException(
                "Error occurred during a cryptographic operation.");

        public byte[] Unprotect(byte[] protectedData) => Protect(protectedData);
    }
}
