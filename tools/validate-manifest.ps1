<#
    Prüft AddIn/manifest.xml gegen die offiziellen Office-Schemas.

    Ohne diese Prüfung fällt ein Schemafehler erst beim Hochladen in Outlook auf,
    und die Meldung dort nennt meist nur das erste betroffene Element.

    Aufruf:  pwsh -File tools/validate-manifest.ps1

    Die Schemas liefert Visual Studio mit. Fehlen sie, wird die Prüfung
    übersprungen statt fälschlich Erfolg zu melden.
#>

[CmdletBinding()]
param(
    [string] $ManifestPath
)

# Nicht als Parameter-Vorgabe: In Windows PowerShell 5.1 ist $PSScriptRoot beim
# Auswerten des param-Blocks noch leer.
if (-not $ManifestPath) {
    $ManifestPath = Join-Path $PSScriptRoot "..\AddIn\manifest.xml"
}

$schemaDirs = @(
    "C:\Program Files\Microsoft Visual Studio\18\Community\Xml\Schemas\1033"
    "C:\Program Files\Microsoft Visual Studio\2022\Community\Xml\Schemas\1033"
    "C:\Program Files\Microsoft Visual Studio\2022\Professional\Xml\Schemas\1033"
    "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\Xml\Schemas\1033"
)

$schemaDir = $schemaDirs | Where-Object { Test-Path (Join-Path $_ "OfficeAppManifestV1_1.xsd") } | Select-Object -First 1

if (-not $schemaDir) {
    Write-Warning "Office-Schemas nicht gefunden - Prüfung übersprungen."
    Write-Warning "Gesucht in:`n  $($schemaDirs -join "`n  ")"
    exit 2
}

# Namespace-URI -> Schemadatei. Die VersionOverrides liegen in einem eigenen
# Namespace und brauchen deshalb ihr eigenes Schema.
$schemas = @{
    "http://schemas.microsoft.com/office/appforoffice/1.1"           = "OfficeAppManifestV1_1.xsd"
    "http://schemas.microsoft.com/office/officeappbasictypes/1.0"    = "OfficeAppBasicTypesV1_0.xsd"
    "http://schemas.microsoft.com/office/mailappversionoverrides"    = "MailAppVersionOverridesV1_0.xsd"
    "http://schemas.microsoft.com/office/mailappversionoverrides/1.1" = "MailAppVersionOverridesV1_1.xsd"
}

$set = New-Object System.Xml.Schema.XmlSchemaSet
foreach ($ns in $schemas.Keys) {
    $file = Join-Path $schemaDir $schemas[$ns]
    if (Test-Path $file) { [void] $set.Add($ns, $file) }
}

$settings = New-Object System.Xml.XmlReaderSettings
$settings.ValidationType = [System.Xml.ValidationType]::Schema
$settings.Schemas = $set
$settings.ValidationFlags = [System.Xml.Schema.XmlSchemaValidationFlags]::ReportValidationWarnings

$problems = New-Object System.Collections.Generic.List[string]
$handler = [System.Xml.Schema.ValidationEventHandler] {
    param($sender, $e)
    $problems.Add(("[{0}] Zeile {1}: {2}" -f $e.Severity, $e.Exception.LineNumber, $e.Message))
}
$settings.add_ValidationEventHandler($handler)

$resolved = (Resolve-Path $ManifestPath).Path
Write-Output "Prüfe $resolved"
Write-Output "Schemas aus $schemaDir"
Write-Output ""

$reader = [System.Xml.XmlReader]::Create($resolved, $settings)
try   { while ($reader.Read()) { } }
catch { $problems.Add("[Fatal] " + $_.Exception.Message) }
finally { $reader.Dispose() }

# Warnungen bedeuten hier meist nur "für diesen Namespace liegt kein Schema vor"
# und sind kein Grund, das Manifest abzulehnen.
$errors = $problems | Where-Object { $_ -notlike "[Warning]*" }

if ($errors.Count -eq 0) {
    Write-Output "Manifest ist schemakonform."
    if ($problems.Count -gt 0) {
        Write-Output ""
        Write-Output "Hinweise (unkritisch):"
        $problems | ForEach-Object { Write-Output "  $_" }
    }
    exit 0
}

Write-Output "FEHLER:"
$errors | ForEach-Object { Write-Output "  $_" }
exit 1
