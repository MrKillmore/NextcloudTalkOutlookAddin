# Nextcloud Talk für Outlook

Nextcloud-Talk-Add-in für Outlook zum Buchen von Besprechungsterminen und Besprechungsräumen:
Es legt zu einer Besprechung per Klick einen Talk-Raum an, lädt die Teilnehmer — auch externe
ohne Nextcloud-Konto — ein und schreibt den Einwahl-Link in die Einladung. Das ist die Rolle,
die sonst der Teams-Button übernimmt.

Die Termine selbst bleiben unangetastet: Outlook/Exchange bleibt führend, die
Synchronisation nach Nextcloud läuft unverändert weiter. Das Add-in ergänzt nur
den Besprechungsraum.

## Installation im Überblick

Die Reihenfolge für eine Erstinstallation; die Einzelheiten stehen in den verlinkten Abschnitten.

1. **Voraussetzungen:** Windows-Server mit IIS, ASP.NET Core Hosting Bundle (.NET 10), HTTPS-Zertifikat für den Add-in-Host, Exchange on-premises und eine Nextcloud mit Talk.
2. **Backend lokal prüfen:** `dotnet test` — siehe [Backend einrichten](#backend-einrichten).
3. **Adresse festlegen:** `AddIn:PublicBaseUrl` setzen und `tools/apply-addin-url.ps1` ausführen; es trägt sie in Manifest und `AddIn/config.js` ein.
4. **Veröffentlichen und auf den Server kopieren:** [docs/bereitstellung.md](docs/bereitstellung.md), Schritte 1–5 (Hosting Bundle, Publish, Dateien, `appsettings.Production.json`, `App_Data`, IIS).
5. **Rauchtest:** `/health`, `/settings.html` und die Icons müssen mit HTTP 200 antworten (Schritt 6 der Bereitstellung).
6. **Manifest verteilen:** per `New-App` in der Exchange-Verwaltungsshell (Schritt 7 der Bereitstellung); zum Ausprobieren siehe [In Outlook testen](#in-outlook-testen).
7. **Benutzer:** Einmalig mit Nextcloud verbinden und Räume anlegen — [docs/benutzerhandbuch.md](docs/benutzerhandbuch.md).

## Architektur

```
Outlook (Besprechungsfenster, Ribbon-Button)
   → commands.js  (Office.js, ohne sichtbare Oberfläche)
      → HTTPS POST /api/meetings
         → .NET 10 Web-API
            → OCS REST-API von Nextcloud Talk
               POST /ocs/v2.php/apps/spreed/api/v4/room
               POST /ocs/v2.php/apps/spreed/api/v4/room/{token}/participants
```

Talk wird ausschließlich über seine **REST-API** angesprochen. CalDAV kommt nicht
vor — die Terminsynchronisation ist nicht Aufgabe dieses Projekts.

### Warum überhaupt ein Backend?

Das Taskpane könnte Nextcloud nicht direkt aufrufen: die OCS-Endpunkte von Talk
senden keine CORS-Header, und das Polling des Login-Flows ist aus dem Browser heraus
ebenfalls nicht möglich. Das Backend übernimmt außerdem die Aufbewahrung der
App-Passwörter, die im Browser nichts zu suchen haben.

## Anmeldung: Login Flow v2

Niemand tippt ein Nextcloud-Passwort in das Add-in.

```
POST /index.php/login/v2      → { login: <Browser-URL>, poll: { token, endpoint } }
   → Benutzer meldet sich im Browserfenster an (inkl. 2FA/SSO)
POST /login/v2/poll (token)   → { server, loginName, appPassword }
```

Das Backend verschlüsselt das App-Passwort mit ASP.NET Data Protection und legt es
unter einem zufälligen Handle ab. Das Add-in speichert **nur dieses Handle** in den
RoamingSettings des Postfachs und schickt es als `X-Nextcloud-Talk-Handle` mit.
Beim Trennen der Verbindung wird das App-Passwort in Nextcloud widerrufen
(`DELETE /ocs/v2.php/core/apppassword`).

## Zielumgebung: Exchange on-premises

Diese Festlegung bestimmt mehrere Entwurfsentscheidungen:

| Punkt | Folge |
| --- | --- |
| Requirement-Set | `Mailbox 1.3` im Manifest. Exchange on-prem unterstützt höchstens 1.5; ab 1.6 würde das Add-in dort nicht mehr geladen. |
| Teams-Schalter | Wird **nicht** ersetzt. Das Online-Meeting-Provider-Feature von Microsoft setzt ein M365-Abo voraus. Stattdessen ein normaler Ribbon-Button. |
| Verteilung | Über die **Exchange-Systemsteuerung** bzw. `New-App`. Das M365 Admin Center unterstützt keine on-prem-Postfächer. |
| Mobil | Entfällt. Add-ins funktionieren mit on-prem-Konten nicht unter Outlook für Android/iOS. |

Voraussetzungen auf dem Exchange: EWS aktiviert, gültiges Authentifizierungszertifikat.

## Projektstruktur

```
NextcloudTalkOutlookAddin.slnx
├── AddIn/                       Office Web Add-in
│   ├── manifest.xml             drei Ribbon-Schaltflächen, Mailbox 1.3
│   ├── config.js                erzeugt aus AddIn:PublicBaseUrl, nicht von Hand ändern
│   ├── commands.html/.js        Function Command "Talk-Raum hinzufügen"
│   ├── settings.html/.js        Taskpane "Nextcloud-Konto" (Login Flow v2)
│   ├── shared.js                Office.js-Promises, Backend-Aufrufe
│   ├── taskpane.css
│   └── assets/                  Icons, erzeugt von tools/generate-icons.ps1
├── src/NextcloudTalk.Api/       .NET 10 Minimal API
│   ├── Ocs/                     OCS-Transport (Umschlag, Fehlerabbildung)
│   ├── Auth/                    Login Flow v2, verschlüsselter Credential-Store
│   ├── Talk/                    Talk-Client (spreed API v4), Kontensuche
│   ├── Meetings/                Orchestrierung Besprechung → Raum
│   └── Endpoints/
└── tests/NextcloudTalk.Api.Tests/
```

## Backend einrichten

Voraussetzung: .NET 10 SDK.

```bash
dotnet test
dotnet run --project src/NextcloudTalk.Api
```

Werkzeuge unter `tools/`: `validate-manifest.ps1` prüft das Manifest gegen die
Office-Schemas, `generate-icons.ps1` erzeugt die Ribbon-Icons neu.

### Konfiguration (`appsettings.json`)

```json
{
  "Nextcloud": {
    "BaseUrl": "https://nextcloud.example.com",
    "ResolveAttendeesToAccounts": true,
    "InviteExternalsAsEmailGuests": true,
    "EnableLobbyUntilStart": true
  },
  "AddIn": {
    "PublicBaseUrl": "https://addin.intern.example.com"
  }
}
```

| Einstellung | Bedeutung |
| --- | --- |
| `BaseUrl` | Basis-URL der Nextcloud-Instanz, ohne Pfad-Suffix. |
| `ResolveAttendeesToAccounts` | Ordnet Outlook-Teilnehmer per E-Mail-Adresse echten Nextcloud-Konten zu. Nur **exakte** Treffer zählen — eine Teilzeichenkette im Anzeigenamen lädt sonst die falsche Person ein. |
| `InviteExternalsAsEmailGuests` | Lädt Teilnehmer ohne Konto als E-Mail-Gäste ein; Talk mailt ihnen dann einen individuellen Gastzugang. Abgeschaltet erscheinen sie in der Rückmeldung als `externalsViaLink` (kein Fehler) und nutzen den öffentlichen Link. |
| `EnableLobbyUntilStart` | Hält Nicht-Moderatoren bis zum Besprechungsbeginn im Warteraum. |
| `MarkRoomsAsEventRooms` | Legt Räume als Termin-Unterhaltungen an (`objectType=event`), damit Talk sie nach Ablauf selbst entfernt — auf eurer Instanz nach 28 Tagen. Nötig, weil Outlook kein Ereignis für abgesagte Besprechungen kennt. Nimmt die Instanz den Wert nicht an, wird der Raum gewöhnlich angelegt und eine Warnung protokolliert. |
| `MeetingCreationTimeoutSeconds` | Zeitbudget für Raum plus alle Einladungen. Wird es überschritten, bleibt der Raum nutzbar und die fehlenden Teilnehmer werden gemeldet. |
| `PublicBaseUrl` | Adresse des Add-ins — die maßgebliche Stelle. `tools/apply-addin-url.ps1` trägt sie in Manifest und `config.js` nach. |
| `AllowedOrigins` | Nur nötig, wenn die Add-in-Dateien unter einer anderen Adresse liegen als die API. Leer = `PublicBaseUrl` wird verwendet. |

Für den Produktivbetrieb hinter IIS oder nginx mit gültigem TLS-Zertifikat betreiben.
`X-Forwarded-For`/`X-Forwarded-Proto` werden ausgewertet.

> **Sicherung nicht vergessen:** `App_Data/keys` enthält die Data-Protection-Schlüssel.
> Gehen sie verloren, sind alle gespeicherten App-Passwörter unlesbar und jeder
> Benutzer muss sich neu verbinden.

> **Achtung beim Ausrollen:** Die Schlüssel werden unter Windows per DPAPI
> verschlüsselt — aber nur die, die *nach* Aktivierung erzeugt wurden. Ein bereits
> vorhandener Schlüssel bleibt im Klartext liegen (erkennbar an
> `<masterKey requiresEncryption="true">` mit lesbarem `<value>`). Produktiv daher mit
> **leerem** `App_Data/keys` starten. Genau dieser Fall trat in der Entwicklung auf.

## In Outlook testen

> **localhost funktioniert dafür nicht.** Outlook rendert Add-ins über WebView2, das
> im AppContainer läuft und ohne ausdrückliche Ausnahme keine Loopback-Verbindungen
> aufbauen darf. Aus einer Shell heraus ist `https://localhost:7180` erreichbar, aus
> Outlooks Sandbox heraus nicht — die Menüband-Schaltflächen bleiben dann weg, ohne
> dass irgendwo ein Fehler erscheint. Zum Testen gehören die Dateien auf den
> Webserver aus `AddIn:PublicBaseUrl`.
>
> Für reine Backend-Arbeit ohne Outlook bleibt `dotnet run` unter localhost
> natürlich nutzbar; `appsettings.Development.json` liefert die Dateien dann mit aus.

1. **Dateien auf den Webserver kopieren.** Der gesamte Inhalt von `AddIn/` muss unter
   `AddIn:PublicBaseUrl` erreichbar sein — `settings.html`, `commands.html`,
   `config.js`, `shared.js`, `taskpane.css`, `support.html` und `assets/`.

2. **Backend starten** und laufen lassen:

   ```powershell
   dotnet run --project src/NextcloudTalk.Api
   ```

3. **Im Browser prüfen**, dass `<PublicBaseUrl>/settings.html` ohne
   Zertifikatswarnung erscheint. Kommt hier eine Warnung, scheitert auch Outlook.

4. **Manifest prüfen**, bevor Outlook es ablehnt:

   ```powershell
   pwsh -File tools/validate-manifest.ps1
   ```

   Prüft gegen die offiziellen Office-Schemas, die Visual Studio mitliefert. Outlook
   meldet beim Hochladen immer nur den *ersten* Schemafehler — das Skript zeigt alle.

5. **Manifest in Outlook laden.** In klassischem Outlook: *Datei → Add-Ins verwalten*
   — das öffnet Outlook im Browser. Dort *Meine Add-Ins → Benutzerdefinierte Add-Ins →
   Benutzerdefiniertes Add-In hinzufügen → Aus Datei* und `AddIn/manifest.xml`
   auswählen. Die Warnung zu Add-Ins aus nicht überprüften Quellen bestätigen.

6. **Outlook neu starten.**

7. **Neue Besprechung anlegen.** Im Menüband erscheint die Gruppe *Nextcloud Talk* mit
   drei Schaltflächen.

8. Einmalig **Nextcloud-Konto → Mit Nextcloud verbinden**, im Browserfenster anmelden
   und Zugriff gewähren.

9. Teilnehmer eintragen, **Talk-Raum hinzufügen** klicken. Der Link erscheint im Text
   der Einladung, eine Meldung in der Infoleiste nennt die Zahl der Eingeladenen.

### Wenn etwas nicht klappt

| Symptom | Ursache |
| --- | --- |
| **Gruppe fehlt im Menüband** | **Häufigste Ursache: Zwischenspeicherung.** Klassisches Outlook übernimmt ein manuell geladenes Add-in laut Microsoft erst nach **bis zu 24 Stunden**; ein Neustart genügt nicht. Abhilfe: `Wef` und `WebServiceCache` unter `%LOCALAPPDATA%\Microsoft\Office\16.0\` löschen, oder gleich per `New-App -OrganizationApp` verteilen. Erst danach andere Ursachen prüfen: Manifest-Version nicht hochgezählt, oder eine URL im Manifest liefert nicht aus. |
| Schaltfläche lädt endlos | Backend läuft nicht, oder das Zertifikat ist nicht vertrauenswürdig |
| „Backend ist nicht erreichbar" | `AddIn:PublicBaseUrl` passt nicht zum laufenden Dienst, oder `apply-addin-url.ps1` wurde nach einer Änderung nicht ausgeführt |
| „Anmeldung erforderlich" trotz Verbindung | App-Passwort in Nextcloud widerrufen — neu verbinden |
| Geänderte Dateien wirken nicht | Outlook hält das Manifest im Cache. Add-in entfernen, Version hochzählen, neu laden, Outlook neu starten. |
| Nur zwei statt drei Schaltflächen | Outlook akzeptiert im Termin-Fenster möglicherweise nur einen Function Command; dann muss *Talk-Raum entfernen* ins Taskpane |

Das Backend protokolliert jeden Schritt. Bei unklarem Verhalten dort zuerst schauen —
die Kontensuche schreibt auf Debug-Ebene mit, welche Kandidaten Nextcloud geliefert hat.

## Bereitstellung auf einem internen Server

> Für die konkrete Erstinstallation auf `addin.example.com` gibt es eine
> Schritt-für-Schritt-Anweisung mit den bereits ermittelten Server-Gegebenheiten:
> **[docs/bereitstellung.md](docs/bereitstellung.md)**. Der folgende
> Abschnitt beschreibt das Vorgehen allgemein.

`localhost` funktioniert für den Sideload nur eingeschränkt: Outlook rendert Add-ins
über WebView2, das in einem AppContainer läuft und **standardmäßig keine
Loopback-Verbindungen** aufbauen darf. Eine Ausnahme lässt sich zwar setzen
(`CheckNetIsolation LoopbackExempt -a -n="microsoft.win32webviewhost_cw5n1h2txyewy"`),
aber sie weicht die Sandbox-Isolation auf und muss auf jedem Testrechner gesetzt
werden. Der tragfähige Weg ist ein echter Host.

### 1. Host und Zertifikat

Ein interner Windows-Server mit einem Zertifikat der Firmen-CA, das den Hostnamen im
SAN führt. Entscheidend ist, dass die ausstellende CA auf den Arbeitsplätzen im
Vertrauensspeicher liegt — sonst lehnt Outlook die Ressourcen ohne sichtbare Meldung ab.

Der Host muss **nicht** der Exchange-Server sein, und sollte es auch nicht:
Kumulative Updates setzen dort virtuelle Verzeichnisse zurück, und Fremdinhalte im
Exchange-IIS sind ein Support-Risiko.

### 2. Veröffentlichen

```powershell
dotnet publish src/NextcloudTalk.Api -c Release -o C:\Apps\NextcloudTalkApi
```

Den Ordner `AddIn/` daneben legen und in `appsettings.json` verweisen lassen
(`AddIn:ServeAddInFilesFrom`), oder die Dateien in ein eigenes IIS-Verzeichnis stellen.

### 3. Zertifikat für Kestrel

```json
{
  "Kestrel": {
    "Endpoints": {
      "Https": {
        "Url": "https://0.0.0.0:443",
        "Certificate": { "Subject": "addin.example.com", "Store": "My", "Location": "LocalMachine" }
      }
    }
  }
}
```

Das Dienstkonto braucht Leserecht auf den **privaten Schlüssel** des Zertifikats
(Zertifikat-Snap-In → Rechtsklick → Alle Aufgaben → Private Schlüssel verwalten).
Fehlt es, startet der Dienst mit „Der Schlüsselsatz ist nicht vorhanden".

### 4. Adresse eintragen

Die Adresse des Add-ins steht an genau **einer** Stelle — `AddIn:PublicBaseUrl` in
`appsettings.json`:

```json
"AddIn": {
  "PublicBaseUrl": "https://addin.example.com"
}
```

Daraus leitet das Backend auch die erlaubten CORS-Ursprünge ab; `AllowedOrigins`
braucht nur, wer die Dateien unter einer anderen Adresse ablegt als die API.

Manifest und `config.js` können selbst keine Konfiguration lesen — Office-Manifeste
erlauben keine Variablen. Dieses Skript trägt den Wert dort nach:

```powershell
pwsh -File tools/apply-addin-url.ps1
```

Es zählt dabei die Manifest-Version hoch, weil Outlook ein geändertes Manifest sonst
nicht erkennt und die zwischengespeicherte Fassung weiterverwendet. Mit
`-BaseUrl <url>` lässt sich die Adresse direkt setzen, ohne vorher die Datei zu
bearbeiten.

### 5. Verteilen

Organisationsweit über die Exchange-Verwaltungsshell, nicht als benutzerinstalliertes
Add-in:

```powershell
New-App -FileData ([System.IO.File]::ReadAllBytes("manifest.xml")) `
        -OrganizationApp -DefaultStateForUser Enabled
```

Microsoft dokumentiert für den Besprechungs-Bildschirm, dass dort nur administrativ
verteilte Add-ins aktiviert werden — benutzerinstallierte nicht.

### 6. Firewall

Den gewählten Port eingehend freigeben. Wird ein anderer Port als 443 verwendet, muss
er in allen URLs stehen; `apply-addin-url.ps1` übernimmt ihn aus der Basis-URL.

## Add-in einrichten

1. Icons in `AddIn/assets/` ablegen (siehe `assets/README.md`).
2. `AddIn/config.js`: `backendUrl` auf die interne Backend-URL setzen.
3. In `AddIn/manifest.xml` alle `https://localhost:3000`-URLs auf den internen
   Hosting-Origin ändern.
4. Die Dateien aus `AddIn/` auf einen internen Webserver mit gültigem
   HTTPS-Zertifikat legen.
5. Diesen Origin in `AddIn:AllowedOrigins` des Backends eintragen.
6. Manifest verteilen — Exchange-Systemsteuerung → Organisation → Apps, oder:

   ```powershell
   New-App -FileData ([System.IO.File]::ReadAllBytes("manifest.xml")) `
           -OrganizationApp -DefaultStateForUser Enabled
   ```

## Ablauf für den Benutzer

> Eine Anleitung für Anwender — ohne Technik, zum Weitergeben — steht in
> **[docs/benutzerhandbuch.md](docs/benutzerhandbuch.md)**.

1. Einmalig: **Nextcloud-Konto** im Menüband → *Mit Nextcloud verbinden* → Anmeldung
   im Browserfenster.
2. Besprechung anlegen, Teilnehmer eintragen.
3. **Talk-Raum hinzufügen** klicken. Der Link landet im Text der Einladung; ist das
   Feld *Ort* leer, wird er auch dort eingetragen.

Teilnehmer mit Nextcloud-Konto werden direkt eingeladen, alle anderen treten über
den Link als Gast bei. Ein zweiter Klick legt keinen zweiten Raum an — der bereits
angelegte Raum ist als Custom Property am Termin vermerkt.

Wird die Besprechung abgesagt oder der Raum versehentlich angelegt: **Talk-Raum
entfernen** löscht ihn in Nextcloud und nimmt den Link wieder aus der Einladung.

## API

| Methode | Pfad | Zweck |
| --- | --- | --- |
| `POST` | `/api/login/start` | Anmeldevorgang beginnen, liefert Browser-URL |
| `GET` | `/api/login/{id}` | Abfragen, ob die Anmeldung abgeschlossen ist |
| `GET` | `/api/session` | Prüfen, wer verbunden ist |
| `DELETE` | `/api/session` | App-Passwort in Nextcloud widerrufen |
| `POST` | `/api/meetings` | Raum anlegen und Teilnehmer einladen |
| `DELETE` | `/api/meetings/{token}` | Raum löschen |
| `GET` | `/health` | Betriebsprüfung |

Alle Aufrufe außer `/api/login/start` und `/health` erwarten den Header
`X-Nextcloud-Talk-Handle`. Ein `401` bedeutet immer: neu anmelden.

## Zielinstanz

`https://cloud.example.com` — **Nextcloud 34.0.4, Talk 24.0.5**, geprüft am
2026-09-27 über `GET /ocs/v2.php/cloud/capabilities`.

Relevante Capabilities dieser Instanz:

| Capability / Einstellung | Wert | Bedeutung für uns |
| --- | --- | --- |
| `conversation-v4` | ✓ | API v4 nutzbar |
| `conversation-creation-password` | ✓ | Passwort geht direkt beim Anlegen mit |
| `invite-groups-and-mails` | ✓ | E-Mail-Gäste werden unterstützt |
| `webinary-lobby`, `room-description` | ✓ | Warteraum und Beschreibung nutzbar |
| `conversations.description-length` | 2000 | Limit entsprechend konfiguriert |
| `conversations.retention-event` | 28 Tage | Event-Räume existieren serverseitig |
| `call.sip-enabled`, `sip-dialout-enabled` | ✓, Region DE | SIP vorbereitet, Rufnummer fehlt noch |
| `signaling.mode` | external | High-Performance-Backend im Einsatz |

### Gegen die Instanz verifiziert (2026-09-27)

Der komplette Pfad läuft: Login Flow v2 mit Host-Pinning, verschlüsselter
Credential-Store (überlebt Serverneustart), Raum anlegen, Beschreibung, Warteraum,
Kontensuche mit Einladung als Konto, Gasteinladung per E-Mail, Link-Bildung.

Drei Dinge, die erst der Durchstich gezeigt hat:

- **Talk verschickt eigene Einladungsmails an E-Mail-Gäste.** Externe bekommen damit
  zwei Mails: die Outlook-Einladung und die Talk-Einladung. **Entschieden: so
  gewollt** — die Talk-Mail enthält einen individuellen Gastzugang statt nur des
  öffentlichen Links, Externe treten damit unter ihrem Namen bei und der Organisator
  sieht in Talk, wer eingeladen ist. Die zweite Mail ist der Preis dafür.
  `InviteExternalsAsEmailGuests` bleibt eingeschaltet.
- **Nextclouds Kontensuche liefert den suchenden Benutzer nie zurück.** Die eigene
  Adresse ergibt null Treffer. Ohne den Organisator-Filter landet der Organisator
  deshalb als E-Mail-Gast in seinem eigenen Raum und bekommt eine Talk-Einladung
  dazu. Deswegen sendet das Add-in `organizerEmail` mit.
- **Die Suche matcht Teilzeichenketten.** `mustermann@example.com` fand
  `max.mustermann@example.com` — eine fremde Person. Der strenge Exakt-Vergleich in
  `NextcloudUserDirectory` hat das abgelehnt; ohne ihn wäre sie eingeladen worden.
  Die Benutzer-IDs dieser Instanz sind GUIDs (AD-Anbindung), nicht Anmeldenamen.

`itemType=call` ohne `itemId` lässt die Kontensuche mit OCS 996 scheitern; beide
Parameter werden deshalb weggelassen.

## Offene Punkte

Was das Add-in noch könnte — Telefoneinwahl, Raumpasswort in der Oberfläche,
Serientermine und anderes — steht mit Aufwandseinschätzung in
**[docs/erweiterungen.md](docs/erweiterungen.md)**. Dort ist auch festgehalten, was
geprüft und bewusst verworfen wurde, damit niemand dieselben Wege noch einmal geht.

Eines wartet noch auf Bestätigung aus dem Betrieb:

- **Termin-Unterhaltungen noch nicht gegen die Instanz erprobt.** Räume werden mit
  `objectType=event` und `objectId=<start>#<ende>` angelegt, damit Talks
  Aufräumlauf sie nach Ablauf selbst entfernt. Die Talk-API-Dokumentation führt
  diesen Wert nicht; nimmt eine Instanz ihn nicht an, wird der Raum gewöhnlich
  angelegt und eine Warnung protokolliert. Ob der Weg trägt, zeigt der erste
  Praxislauf — nachzulesen im Protokoll.

## Vorgeschichte

Der erste Entwurf dieses Repositories legte Termine per CalDAV in Nextcloud an. Das
entfiel, weil die Terminsynchronisation bereits von Nextcloud aus läuft und ein
zweiter Schreibweg nur Duplikate erzeugt hätte.

## Lizenz

MIT-Lizenz, siehe [LICENSE](LICENSE).
