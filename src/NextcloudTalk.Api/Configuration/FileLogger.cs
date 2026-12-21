using System.Collections.Concurrent;
using System.Text;

namespace NextcloudTalk.Api.Configuration;

/// <summary>
/// Schreibt das Protokoll in eine Datei je Tag.
/// </summary>
/// <remarks>
/// Bewusst selbst gebaut statt einer Protokollbibliothek: Der Dienst braucht genau
/// eine Sache - im IIS nachvollziehen zu können, was schiefging. Hinter dem IIS gibt
/// es keine Konsole, und ohne Datei landet alles im Nichts.
/// </remarks>
internal sealed class FileLoggerProvider : ILoggerProvider
{
    private const string DateiMuster = "nextcloudtalk-*.log";

    // Ohne BOM: Die Datei wird zeilenweise angehängt, und ein BOM mitten im
    // Anhängen wäre falsch - am Anfang stört es beim Lesen mit einfachen Werkzeugen.
    private static readonly Encoding Utf8OhneBom = new UTF8Encoding(false);

    private readonly string _directory;
    private readonly LogLevel _minimum;
    private readonly ConcurrentDictionary<string, FileLogger> _logger = new();
    private readonly object _schreibsperre = new();

    public FileLoggerProvider(string directory, LogLevel minimum, int aufbewahrungstage)
    {
        _directory = directory;
        _minimum = minimum;
        Directory.CreateDirectory(directory);
        AelteresAufraeumen(aufbewahrungstage);
    }

    /// <summary>
    /// Entfernt Protokolldateien, die älter sind als die Aufbewahrungsfrist.
    /// </summary>
    /// <remarks>
    /// Beim Start statt fortlaufend: Der Dienst läuft im IIS und wird ohnehin
    /// regelmäßig recycelt, und ein Aufräumlauf je Protokollzeile wäre Verschwendung.
    /// </remarks>
    private void AelteresAufraeumen(int aufbewahrungstage)
    {
        if (aufbewahrungstage <= 0)
        {
            return;
        }

        try
        {
            var grenze = DateTime.Now.Date.AddDays(-aufbewahrungstage);

            foreach (var datei in Directory.EnumerateFiles(_directory, DateiMuster))
            {
                // Nach dem Datum im Namen gehen, nicht nach dem Zeitstempel der Datei:
                // Ein Sicherungslauf oder ein Kopiervorgang verstellt den Zeitstempel.
                var name = Path.GetFileNameWithoutExtension(datei);
                var teil = name[(name.LastIndexOf('-') - 7)..];

                if (DateTime.TryParse(teil, out var tag) && tag < grenze)
                {
                    File.Delete(datei);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            // Aufräumen ist Nebensache - der Dienst startet auch ohne.
        }
    }

    public ILogger CreateLogger(string categoryName) =>
        _logger.GetOrAdd(categoryName, name => new FileLogger(this, name));

    public void Dispose() => _logger.Clear();

    internal bool IsEnabled(LogLevel level) => level >= _minimum && level != LogLevel.None;

    internal void Write(string zeile)
    {
        // Ein Sperrobjekt für alle Kategorien: Der Durchsatz ist hier nebensächlich,
        // ineinandergeschobene Zeilen wären dagegen wertlos.
        lock (_schreibsperre)
        {
            try
            {
                var datei = Path.Combine(_directory, $"nextcloudtalk-{DateTime.Now:yyyy-MM-dd}.log");
                File.AppendAllText(datei, zeile + Environment.NewLine, Utf8OhneBom);
            }
            catch (IOException)
            {
                // Ein fehlgeschlagener Protokolleintrag darf die Anfrage nicht
                // scheitern lassen. Die Startprüfung hat die Schreibbarkeit bereits
                // festgestellt; bleibt nur der seltene Fall einer Sperre.
            }
        }
    }

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider _provider;
        private readonly string _kategorie;

        public FileLogger(FileLoggerProvider provider, string kategorie)
        {
            _provider = provider;
            _kategorie = kategorie;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => _provider.IsEnabled(logLevel);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var text = new StringBuilder()
                .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
                .Append("  ")
                .Append(logLevel.ToString().PadRight(12))
                .Append(_kategorie)
                .Append(": ")
                .Append(formatter(state, exception));

            // Der Stapelüberwachungsbericht gehört in die Datei, auch wenn er nicht
            // an den Aufrufer geht - dort steht, welche Zeile tatsächlich brach.
            if (exception is not null)
            {
                text.AppendLine().Append(exception);
            }

            _provider.Write(text.ToString());
        }
    }
}
