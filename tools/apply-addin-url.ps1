<#
    Überträgt die Adresse des Add-ins aus der Konfiguration in Manifest und config.js.

    Maßgeblich ist AddIn:PublicBaseUrl in src/NextcloudTalk.Api/appsettings.json.
    Manifest und config.js können selbst keine Konfiguration lesen - Office-Manifeste
    erlauben keine Variablen -, deshalb dieses Skript.

    Aufruf:
        pwsh -File tools/apply-addin-url.ps1
            überträgt den Wert aus appsettings.json

        pwsh -File tools/apply-addin-url.ps1 -BaseUrl https://addin.example.de
            setzt den Wert zuerst in appsettings.json und überträgt ihn dann

    Die Manifest-Version wird hochgezählt, weil Outlook ein geändertes Manifest
    sonst nicht erkennt und die zwischengespeicherte Fassung weiterverwendet.
    Mit -NoVersionBump lässt sich das unterdrücken.
#>

[CmdletBinding()]
param(
    [string] $BaseUrl,
    [switch] $NoVersionBump
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..")

$manifestPath = Join-Path $root "AddIn\manifest.xml"
$configPath   = Join-Path $root "AddIn\config.js"
$settingsPath = Join-Path $root "src\NextcloudTalk.Api\appsettings.json"

foreach ($p in @($manifestPath, $configPath, $settingsPath)) {
    if (-not (Test-Path $p)) { throw "Datei nicht gefunden: $p" }
}

<#
    Lesen und Schreiben ausdrücklich als UTF-8 ohne BOM.

    Get-Content/Set-Content sind hier nicht brauchbar: Windows PowerShell 5.1 liest
    Dateien ohne BOM als ANSI und schreibt mit -Encoding UTF8 ein BOM. Beides
    zusammen kodiert jeden Umlaut ein zweites Mal - aus "für" wird "fÃ¼r", und das
    Manifest bleibt dabei wohlgeformt, sodass die Schemaprüfung es nicht bemerkt.
#>
$utf8NoBom = New-Object System.Text.UTF8Encoding $false
function Read-Utf8([string] $Path)  { [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8) }
function Write-Utf8([string] $Path, [string] $Text) { [System.IO.File]::WriteAllText($Path, $Text, $utf8NoBom) }

# --- Zieladresse bestimmen ---------------------------------------------------
$settings = Read-Utf8 $settingsPath
$settingsJson = $settings | ConvertFrom-Json
$configured = $settingsJson.AddIn.PublicBaseUrl
$nextcloudUrl = ([string] $settingsJson.Nextcloud.BaseUrl).TrimEnd('/')

if ($BaseUrl) {
    $target = $BaseUrl.TrimEnd('/')
} elseif ($configured) {
    $target = ([string] $configured).TrimEnd('/')
} else {
    throw "Weder -BaseUrl angegeben noch AddIn:PublicBaseUrl in appsettings.json gesetzt."
}

$uri = $null
if (-not [Uri]::TryCreate($target, [UriKind]::Absolute, [ref] $uri)) {
    throw "'$target' ist keine gültige absolute URL."
}
if ($uri.Scheme -ne "https") {
    # Outlook lädt Add-in-Ressourcen ausschließlich über HTTPS.
    throw "Die Basis-URL muss mit https:// beginnen, nicht mit '$($uri.Scheme)'."
}

Write-Output "Zieladresse: $target"
Write-Output ""

# --- appsettings.json --------------------------------------------------------
# Als Text und nicht über ConvertTo-Json: Letzteres formatiert die ganze Datei um,
# wirft die erklärenden //-Schlüssel durcheinander und macht den Diff unlesbar.
if ($configured -ne $target) {
    $pattern = '("PublicBaseUrl"\s*:\s*")[^"]*(")'
    if ($settings -notmatch $pattern) { throw "PublicBaseUrl in appsettings.json nicht gefunden." }
    $settings = [regex]::Replace($settings, $pattern, "`${1}$target`${2}")
    Write-Utf8 $settingsPath $settings
    Write-Output "  appsettings.json: PublicBaseUrl = $target"
}

# --- Manifest ----------------------------------------------------------------
$manifest = Read-Utf8 $manifestPath

<#
    Den bisherigen Host aus IconUrl lesen, nicht aus irgendeiner URL im Manifest.

    Seit die Nextcloud-Adresse in AppDomains steht, enthält das Manifest zwei
    verschiedene Hosts. Eine Suche über alle URLs fände beide und könnte nicht
    entscheiden, welcher der Add-in-Host ist - sie brach deshalb ab. IconUrl zeigt
    dagegen immer und ausschließlich dorthin.
#>
$treffer = [regex]::Match($manifest, '<IconUrl\s+DefaultValue="(https://[^/"]+)')
if (-not $treffer.Success) {
    throw "Im Manifest wurde keine IconUrl gefunden, aus der sich der bisherige Host ableiten ließe."
}

$old = $treffer.Groups[1].Value

# Kein vorzeitiger Ausstieg bei gleicher URL: Die AppDomains können trotzdem
# veraltet sein, etwa wenn sich die Nextcloud-Adresse geändert hat.
$manifestVorher = $manifest
$manifest = $manifest.Replace($old, $target)

if ($old -ne $target) {
    Write-Output "  manifest.xml: $old -> $target"
}

<#
    AppDomains neu aufbauen.

    Office öffnet mit displayDialogAsync nur Domains, die hier stehen. Die Anmeldung
    läuft über Nextcloud Login Flow v2, also gegen eine ganz andere Domain als das
    Add-in selbst - fehlt sie, bricht die Kontoverbindung mit "Die Domäne der URL ist
    nicht im AppDomains-Element im Manifest enthalten" ab. Das ist eine reine
    Manifest-Prüfung im Client, kein Netzwerkproblem.
#>
$domains = @($target)
if ($nextcloudUrl -and $nextcloudUrl -ne $target) { $domains += $nextcloudUrl }

$eintraege = ($domains | ForEach-Object { "    <AppDomain>$_</AppDomain>" }) -join "`r`n"
$neuerBlock = "<AppDomains>`r`n$eintraege`r`n  </AppDomains>"
$manifest = [regex]::Replace($manifest, '(?s)<AppDomains>.*?</AppDomains>', $neuerBlock)
Write-Output "  manifest.xml: AppDomains = $($domains -join ', ')"

# Version nur hochzählen, wenn sich inhaltlich etwas geändert hat - sonst wächst sie
# bei jedem Probelauf, und Outlook sieht ein "neues" Manifest ohne Anlass.
if ($manifest -ne $manifestVorher) {
    if (-not $NoVersionBump) {
        $m = [regex]::Match($manifest, '<Version>(\d+)\.(\d+)\.(\d+)\.(\d+)</Version>')
        if ($m.Success) {
            $bumped = "{0}.{1}.{2}.{3}" -f $m.Groups[1].Value, $m.Groups[2].Value,
                                           ([int] $m.Groups[3].Value + 1), $m.Groups[4].Value
            $manifest = $manifest.Replace($m.Value, "<Version>$bumped</Version>")
            Write-Output "  manifest.xml: Version -> $bumped"
        } else {
            Write-Warning "Version im Manifest nicht gefunden - bitte von Hand hochzählen."
        }
    }

    Write-Utf8 $manifestPath $manifest
} else {
    Write-Output "  manifest.xml: unverändert"
}

# --- config.js ---------------------------------------------------------------
$config = Read-Utf8 $configPath
$config = [regex]::Replace($config, '(backendUrl:\s*")[^"]*(")', "`${1}$target`${2}")
Write-Utf8 $configPath $config
Write-Output "  config.js: backendUrl = $target"

Write-Output ""
Write-Output "Nächste Schritte:"
Write-Output "  1. pwsh -File tools/validate-manifest.ps1"
Write-Output "  2. AddIn-Dateien auf den Webserver kopieren"
Write-Output "  3. Add-in in Outlook entfernen und das neue Manifest laden"
