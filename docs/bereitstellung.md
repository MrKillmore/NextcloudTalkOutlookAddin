# Bereitstellung auf addin.example.com

Arbeitsanweisung für die Erstinstallation. Geschrieben am 2026-09-28, damit sie auch
aus einer Sitzung ohne Vorgeschichte abgearbeitet werden kann.

## Warum das nötig ist

Das Add-in lief bisher unter `https://localhost:7180`. Dort erscheinen die
Menüband-Schaltflächen in Outlook **nie**: Outlook rendert Add-ins über WebView2, das
im AppContainer läuft und ohne ausdrückliche Ausnahme keine Loopback-Verbindungen
aufbauen darf. Aus einer Shell heraus ist localhost erreichbar, aus Outlooks Sandbox
nicht — und es erscheint dabei nirgends ein Fehler.

Geprüft und ausgeschlossen wurden: Manifest (schemakonform, vollständig im
Wef-Cache, aktiviert und bestätigt), Exchange SE 15.2.2562, Outlook 2024 LTSC,
Zertifikatsvertrauen, Erreichbarkeit aller URLs, vereinfachtes Menüband,
Überlaufmenü. Der Umzug auf einen echten Host ist der verbleibende Schritt — und
zugleich der Produktivaufbau.

## Ausgangslage auf dem Server

Ermittelt am 2026-09-28 ohne Administratorrechte:

| | |
| --- | --- |
| Name / Adresse | `addin.example.com` → `192.0.2.10` |
| Webserver | IIS 10.0, nur die Standardseite, **keine weiteren Websites** |
| Zertifikat | vorhanden und vertrauenswürdig (HTTPS antwortet ohne Beanstandung) |
| Erreichbar | 445 (SMB), 5985 (WinRM http), 3389 (RDP), 80, 443 |
| Add-in-Dateien | noch nicht vorhanden — alle Pfade liefern 404 |

## Empfohlener Aufbau

**Eine IIS-Anwendung für alles.** Das ASP.NET Core Hosting Bundle betreibt das Backend
in-process im IIS-Arbeitsprozess; dieselbe Anwendung liefert über
`AddIn:ServeAddInFilesFrom` auch die statischen Add-in-Dateien aus. Damit gibt es eine
Adresse, einen Port, kein Reverse-Proxy-Gebastel und keine CORS-Fragen.

Ein eigener Windows-Dienst wäre die Alternative, bringt hier aber nur Nachteile: Das
Zertifikat ist bereits im IIS gebunden, und Port 443 ist belegt.

## Schritte

### 1. ASP.NET Core Hosting Bundle installieren

Auf einem frisch aufgesetzten IIS ist es **nicht** vorhanden — es gehört zum
Standardablauf, nicht zu den Dingen, die man nur prüft. Ohne das Bundle startet die
Anwendung nicht und der IIS meldet einen generischen 500.31.

```powershell
Invoke-Command -ComputerName addin.example.com {
  Get-ChildItem "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Updates\.NET Core" -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match "Hosting Bundle" } | Select-Object -Expand Name
}
```

Liefert das nichts, von `https://dotnet.microsoft.com/download/dotnet/10.0` das
**ASP.NET Core Hosting Bundle** (nicht das SDK, nicht die Runtime allein) laden,
installieren und anschließend `iisreset` ausführen.

### 2. Veröffentlichen

Auf dem Entwicklungsrechner:

```powershell
dotnet publish src/NextcloudTalk.Api -c Release -o publish
```

### 3. Dateien kopieren

Zielstruktur auf dem Server:

```
C:\inetpub\nextcloudtalk\
├── <Inhalt von publish\>        das Backend
├── AddIn\                       manifest.xml, *.html, *.js, taskpane.css, assets\
└── App_Data\                    muss angelegt werden, siehe Schritt 4
```

> **Wie die Pfade nach außen aussehen:** `ServeAddInFilesFrom` macht den Ordner
> `AddIn` zur *Wurzel* für statische Dateien. Was darin liegt, erscheint direkt
> unter `/` — also `https://addin.example.com/assets/icon-32.png`, **nicht**
> `/AddIn/assets/...`. Der Ordnername taucht in keiner URL auf.

```powershell
$ziel = "\\addin.example.com\c$\inetpub\nextcloudtalk"
New-Item -ItemType Directory -Force $ziel, "$ziel\AddIn" | Out-Null

# appsettings.Production.json bleibt unangetastet - sie liegt nur auf dem Server.
Copy-Item publish\* $ziel -Recurse -Force
Copy-Item AddIn\* "$ziel\AddIn" -Recurse -Force
```

Dieselben beiden Zeilen gelten für jede spätere Aktualisierung. Die servereigene
Konfiguration und `App_Data` werden dabei nicht berührt.

### 4. Konfiguration auf dem Server

> **Nicht in `appsettings.json` schreiben.** Jedes `dotnet publish` bringt diese Datei
> aus dem Repository mit und überschreibt die servereigene Fassung. Die Anwendung
> läuft danach scheinbar weiter — `/health` antwortet — aber `ServeAddInFilesFrom` ist
> wieder leer und sämtliche Add-in-Dateien liefern 404.

Stattdessen daneben eine **`appsettings.Production.json`** anlegen. Sie liegt nicht im
Repository, wird also von keinem Rollout angefasst, und ihre Werte haben Vorrang.
Vorlage: [`appsettings.Production.beispiel.json`](appsettings.Production.beispiel.json)

```json
{
  "AddIn": {
    "ServeAddInFilesFrom": "AddIn",
    "CredentialStorePath": "C:\\inetpub\\nextcloudtalk\\App_Data\\credentials",
    "DataProtectionKeyPath": "C:\\inetpub\\nextcloudtalk\\App_Data\\keys"
  }
}
```

Im IIS ist `Production` die Standardumgebung, die Datei greift also ohne weiteres
Zutun. Nach dem Anlegen den App-Pool neu starten.

### 4a. App_Data anlegen und Schreibrecht vergeben

**Das ist der Schritt, an dem es erfahrungsgemäß hängt.** Der App-Pool läuft unter
einer virtuellen Anwendungsidentität, die standardmäßig nur *lesen* darf. Die Rechte
der Default Web Site zu übernehmen genügt nicht — die braucht nirgends Schreibrecht.

```powershell
Invoke-Command -ComputerName addin.example.com {
  $pfad = "C:\inetpub\nextcloudtalk\App_Data"
  New-Item -ItemType Directory -Force "$pfad\credentials", "$pfad\keys" | Out-Null
  icacls $pfad /grant "IIS AppPool\NextcloudTalk:(OI)(CI)M" /T
}
```

`NextcloudTalk` ist der App-Pool-Name aus Schritt 5 — weicht er ab, hier anpassen.
`(OI)(CI)M` bedeutet: Ändern-Recht, vererbt auf Dateien und Unterordner.

Ab dieser Fassung prüft der Dienst das beim Start und bricht mit einer Meldung ab,
die Pfad, Dienstkonto und den nötigen `icacls`-Befehl nennt. Ältere Stände liefen
scheinbar normal an, und jeder Aufruf, der Zugangsdaten berührte, endete in einem
nackten HTTP 500 — sichtbar nur im Ereignisprotokoll.

`App_Data` sollte **außerhalb** des Veröffentlichungsordners liegen oder von
Bereitstellungen ausgenommen werden, sonst löscht der nächste Rollout die
gespeicherten Zugangsdaten.

> **Wichtig:** `App_Data\keys` beim ersten Start **leer** lassen. Data Protection
> verschlüsselt unter Windows nur Schlüssel, die nach Aktivierung von DPAPI erzeugt
> wurden; ein mitkopierter Schlüssel bliebe im Klartext liegen.
>
> Dasselbe gilt nach einer Änderung an der Schlüsselverschlüsselung: Bestehende
> Schlüssel tragen den alten Schutz und lassen sich nicht mehr lesen. Dann
> `App_Data\keys` leeren — gespeicherte Anmeldungen gehen dabei verloren und müssen
> einmalig erneuert werden.

### Wenn die Anmeldung mit `CryptographicException` scheitert

`CryptographicException: Error occurred during a cryptographic operation` beim
Verbinden mit Nextcloud bedeutet, dass Data Protection nicht verschlüsseln kann. Im
IIS gibt es dafür genau eine übliche Ursache: Die Schlüssel sollen gegen ein
**Benutzerprofil** geschützt werden, und die virtuelle Identität eines App-Pools hat
keines.

Der Dienst setzt deshalb `ProtectKeysWithDpapi(protectToLocalMachine: true)` und
prüft die Verschlüsselung beim Start — ab dieser Fassung fällt ein solcher Fehler
also beim Hochfahren auf und nicht erst beim ersten Benutzer.

Nach dem Einspielen dieser Fassung `App_Data\keys` einmalig leeren, damit die
Schlüssel mit dem neuen Schutz neu entstehen:

```powershell
Remove-Item "C:\inetpub\nextcloudtalk\App_Data\keys\*" -Force
Restart-WebAppPool NextcloudTalk
```

### 5. IIS einrichten

```powershell
Invoke-Command -ComputerName addin.example.com {
  Import-Module WebAdministration
  New-WebAppPool -Name "NextcloudTalk"
  Set-ItemProperty IIS:\AppPools\NextcloudTalk -Name managedRuntimeVersion -Value ""
  New-Website -Name "NextcloudTalk" -PhysicalPath "C:\inetpub\nextcloudtalk" `
              -ApplicationPool "NextcloudTalk" -Port 443 -Ssl -HostHeader "addin.example.com"
}
```

`managedRuntimeVersion = ""` bedeutet „kein verwalteter Code" und ist für ASP.NET
Core richtig — die Anwendung bringt ihre eigene Laufzeit mit.

Die bestehende Default Web Site belegt Port 443 möglicherweise bereits. Da keine
anderen Websites vorhanden sind, kann sie gestoppt werden; das ist aber ein
Eingriff, der vorher abzustimmen ist.

Anschließend das vorhandene Zertifikat an die Bindung binden.

### 6. Rauchtest

```powershell
Invoke-WebRequest https://addin.example.com/health             # {"status":"ok"}
Invoke-WebRequest https://addin.example.com/settings.html      # HTTP 200
Invoke-WebRequest https://addin.example.com/assets/icon-32.png # HTTP 200
```

Diese drei zeigen nur, dass Dateien ausgeliefert werden. **Entscheidend ist der
vierte Aufruf**, denn er berührt als einziger den Credential-Store:

```powershell
Invoke-WebRequest https://addin.example.com/api/session `
  -Headers @{"X-Nextcloud-Talk-Handle" = ("A" * 43)}
```

Erwartet wird **HTTP 401** („Die Nextcloud-Anmeldung ist nicht mehr gültig") — das
Handle ist erfunden, aber der Store wurde erreicht. Kommt stattdessen **HTTP 500**,
fehlt das Schreibrecht auf `App_Data`; siehe Schritt 4a. Die Ursache steht dann im
Ereignisprotokoll unter *Anwendung*, Quelle `IIS AspNetCore Module V2`.

Erst wenn dieser Aufruf 401 liefert, lohnt der Versuch in Outlook.

### 7. In Outlook laden

Das Manifest zeigt bereits auf `https://addin.example.com` (Version 1.0.4.0).
Ändert sich die Adresse, in `appsettings.json` anpassen und
`pwsh -File tools/apply-addin-url.ps1` ausführen — nie von Hand im Manifest.

> **Der entscheidende Punkt, praktisch bestätigt:** Das Add-in **muss über Exchange
> installiert werden**, nicht über die Sideload-Oberfläche.
>
> In dieser Umgebung erscheint ein benutzerinstalliertes Add-in (*Datei → Add-Ins
> verwalten → Aus Datei*) **nie** im Menüband — auch nicht nach Neustart, nicht nach
> Leeren von `Wef` und `WebServiceCache`, und nicht nach Stunden. Das Manifest liegt
> dabei korrekt im Cache und ist als aktiviert vermerkt; jede Prüfung sieht sauber
> aus. Über die Exchange-Systemsteuerung beziehungsweise `New-App` installiert,
> erscheint es sofort.
>
> Das kostete einen kompletten Tag Fehlersuche an Backend, Zertifikat, Schema,
> Loopback-Isolation und Zwischenspeicherung. Nichts davon war die Ursache.

Über die **Exchange-Verwaltungsshell**, nicht über die Sideload-Oberfläche — und
das gilt **auch für jedes Update**. Wird ein geändertes Manifest über *Datei →
Add-Ins verwalten → Aus Datei* nachgeladen, wechselt die Installation zurück auf
`InstalledBy: User`, und die Menüband-Gruppe verschwindet wieder.

Woran sich der Installationsweg ablesen lässt:

```powershell
$wef = "$env:LOCALAPPDATA\Microsoft\Office\16.0\Wef"
Get-ChildItem $wef -Recurse -Filter "d1591162*.metadata" |
  ForEach-Object { Select-String $_.FullName -Pattern "InstalledBy" }
```

Steht dort `User`, ist es der falsche Weg.

```powershell
# Manifest an einen Ort legen, den die Exchange-PowerShell erreicht.
$manifest = "C:\Temp\manifest.xml"
$bytes = [System.IO.File]::ReadAllBytes($manifest)

# Vorhandene Fassung entfernen - ein Update über New-App allein greift nicht.
Remove-App -Identity d1591162-80e1-488c-b09f-1dd044a6681d -Confirm:$false -ErrorAction SilentlyContinue

# Nur für einzelne Personen, aber trotzdem administrativ installiert:
New-App -FileData $bytes -OrganizationApp `
        -ProvidedTo SpecificUsers -UserList "hw.schmidt@example.com" `
        -DefaultStateForUser Enabled

# Später für alle:
New-App -FileData $bytes -OrganizationApp -DefaultStateForUser Enabled
```

> **`-FileData` statt `-Url`.** Bei `-Url` lädt der *Exchange-Server* das Manifest
> selbst herunter — er muss den Webserver also erreichen und dessen Zertifikat
> akzeptieren. Ist das Netz segmentiert, scheitert es mit „Die App kann nicht geladen
> werden", ohne dass am Manifest etwas falsch wäre. `-FileData` überträgt die Bytes
> direkt und stellt keine solche Anforderung.
>
> Bei einer Remote-Sitzung (`Enter-PSSession`) wird `ReadAllBytes` lokal ausgeführt
> und die Bytes wandern mit — die Datei muss dann *nicht* auf dem Server liegen.

Alternativ über die **Exchange-Systemsteuerung**: *Organisation → Apps → Hinzufügen
→ Aus Datei*. Der Weg lädt die Datei über den Browser hoch, stellt also ebenfalls
keine Netzanforderung an den Server, und installiert organisationsweit.

> **`-OrganizationApp` ist zwingend — auch für einen Test mit einer Person.** Der
> Schalter bestimmt, dass die Installation *nicht an ein Postfach gebunden* ist, und
> nur so erscheint die Menüband-Gruppe. `New-App -Mailbox <postfach>` ohne diesen
> Schalter erzeugt eine benutzergebundene Installation (`InstalledBy: User`) — genau
> den Zustand, in dem das Add-in unsichtbar bleibt.
>
> Auf wie viele Personen es ausgerollt wird, steuert `-ProvidedTo SpecificUsers`
> zusammen mit `-UserList`. Ein Test mit einer Person erfordert also keinen
> firmenweiten Ausroll.

`-Url` statt `-FileData` erspart es, das Manifest auf den Exchange zu kopieren — es
liegt ohnehin unter `https://addin.example.com/manifest.xml`. Weiterleitungen
unterstützt Exchange dabei nicht, die URL muss direkt auf die Datei zeigen.

Danach Outlook neu starten und eine neue Besprechung öffnen — die Gruppe
*Nextcloud Talk* erscheint auf dem Reiter *Besprechung*, im vereinfachten wie im
klassischen Menüband. Sie kann erst einige Minuten nach dem Start auftauchen; bis
dahin nicht voreilig an der Installation zweifeln.

Zeigt sich eine Änderung nicht, helfen die Caches:

```powershell
Remove-Item "$env:LOCALAPPDATA\Microsoft\Office\16.0\WebServiceCache" -Recurse -Force
Remove-Item "$env:LOCALAPPDATA\Microsoft\Office\16.0\Wef" -Recurse -Force
```

Outlook baut beide selbst neu auf. `Wef` enthält die Manifeste, `WebServiceCache` die
daraus erzeugten Menüband-Definitionen — nur das zweite zu löschen genügt oft nicht.

### Zustand der Caches prüfen

Wenn die Gruppe fehlt, zeigt das, woran es liegt:

```powershell
$wef = "$env:LOCALAPPDATA\Microsoft\Office\16.0\Wef"
Get-ChildItem $wef -Recurse -Filter "d1591162*" | Select-Object Name, LastWriteTime
Get-ChildItem "$env:LOCALAPPDATA\Microsoft\Office\16.0\WebServiceCache" -Recurse -File |
  Sort-Object LastWriteTime | Select-Object -Last 1 LastWriteTime
```

Ist das Manifest aktuell, der `WebServiceCache` aber älter, ist es die
Zwischenspeicherung und nichts anderes.

**Erscheint sie jetzt, war localhost die Ursache.** Erscheint sie weiterhin nicht,
ist der nächste Verdacht die Benutzerinstallation: Microsoft dokumentiert für den
Besprechungs-Bildschirm, dass dort nur administrativ verteilte Add-ins aktiviert
werden. Dann über die Exchange-Verwaltungsshell verteilen:

```powershell
New-App -FileData ([System.IO.File]::ReadAllBytes("manifest.xml")) `
        -OrganizationApp -DefaultStateForUser Enabled
```

## Nach erfolgreichem Test

Erst dann sind die verbliebenen offenen Punkte aus dem README dran — insbesondere,
dass das Add-in selbst noch nie in Outlook gelaufen ist. Der gesamte Ablauf
Anmeldung → Raum anlegen → Link in der Einladung ist bisher nur über die API
geprüft, nicht aus Outlook heraus.
