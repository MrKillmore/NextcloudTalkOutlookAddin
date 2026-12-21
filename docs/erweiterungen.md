# Mögliche Erweiterungen

Sammlung dessen, was das Add-in noch könnte — mit ehrlicher Einschätzung von Nutzen
und Aufwand. Nichts davon ist beschlossen; die Liste dient der Entscheidung, was sich
lohnt.

Stand: 2026-09-28, nach der ersten produktiven Nutzung.

---

## Naheliegend

Kleiner Aufwand, klarer Nutzen, keine Vorbedingungen.

### Raumpasswort im Add-in anbieten

Das Backend nimmt ein Passwort bereits entgegen und setzt es beim Anlegen — es fehlt
nur die Bedienung. Ein Eingabefeld im Taskpane oder eine zweite Schaltfläche
*Talk-Raum mit Passwort* würde genügen.

Sinnvoll für Besprechungen mit Externen, bei denen der Link weitergereicht werden
könnte. **Aufwand: gering.**

### Warteraum bei Verschiebung nachziehen

Wird ein Termin verschoben, bleibt der Warteraum auf der ursprünglichen Zeit stehen —
er öffnet also zu früh. Das Benutzerhandbuch rät deshalb, den Raum bei größeren
Verschiebungen neu anzulegen. Unschön.

Outlook kennt dafür ein Ereignis: `OnAppointmentTimeChanged` (Requirement Set 1.11).
Das Add-in könnte darauf reagieren und die Warteraumzeit in Talk anpassen.

**Zwei Vorbehalte:** Ereignisbasierte Add-ins funktionieren nur bei administrativer
Verteilung — das ist bei uns erfüllt. Ob sie mit Exchange on-premises überhaupt
anlaufen, ist dagegen offen; die Requirement-Set-Tabelle führt für on-premises
höchstens 1.5, und ob der Client das überstimmt, müsste ein Versuch zeigen.
**Aufwand: mittel, mit Erprobungsrisiko.**

### Gesundheitsprüfung erweitern

`/health` sagt derzeit nur, dass der Dienst läuft. Ob Nextcloud erreichbar ist und die
Talk-API antwortet, verrät es nicht — das merkt man erst, wenn ein Benutzer einen Raum
anlegen will.

Ein zweiter Endpunkt, der die Capabilities abruft und Nextcloud-Version samt
Erreichbarkeit meldet, wäre für die Überwachung wertvoll. **Aufwand: gering.**

### Englische Oberflächentexte

Manifest und Taskpane sind durchgehend deutsch (`DefaultLocale` de-DE). Für
englischsprachige Kolleginnen und Kollegen ließen sich über `<Override Locale="en-US">`
im Manifest und eine zweite Textdatei im Taskpane englische Fassungen ergänzen.

Lohnt sich, sobald jemand mit englischem Outlook arbeitet. **Aufwand: gering bis
mittel.**

---

## Größere Vorhaben

### Teilnehmer nachträglich abgleichen

Das Add-in liest die Teilnehmerliste genau einmal — beim Klick auf *Talk-Raum
hinzufügen*. Wer später dazukommt, steht in Outlook, aber nicht in Talk.

`OnAppointmentAttendeesChanged` (1.11) könnte das auffangen. Es gelten dieselben
Vorbehalte wie beim Warteraum, und es kommt eine Entwurfsfrage dazu: Sollen entfernte
Teilnehmer auch aus dem Talk-Raum fliegen? Das kann unerwünscht sein, wenn jemand
bewusst im Raum bleiben soll. **Aufwand: mittel, mit Klärungsbedarf.**

### Serientermine

Derzeit entsteht pro Klick ein Raum — bei einer Serie also einer für alle Termine,
solange man nur einmal klickt. Das kann gewollt sein (ein fester Raum fürs
Wochenmeeting) oder störend (jede Sitzung ein eigener Chatverlauf).

Zu klären wäre, welches Verhalten ihr wollt, und ob die Unterscheidung überhaupt
sichtbar gemacht werden soll. Für den festen Raum spricht, dass der Chatverlauf
erhalten bleibt. **Aufwand: mittel, vor allem Entwurfsarbeit.**

### Aufzeichnung vorbereiten

Die Instanz hat `call.recording = true` und `recording-consent = 2`. Das Add-in
könnte beim Anlegen vermerken, dass aufgezeichnet werden soll, oder einen Hinweis in
die Einladung schreiben.

Rechtlich heikel — Einwilligung der Teilnehmer, Betriebsrat, Aufbewahrung. Technisch
machbar, aber das ist hier nicht die Hürde. **Aufwand: technisch mittel, organisatorisch
hoch.**

---

## Braucht zuerst Infrastruktur

### Telefoneinwahl

Talk kann Einwahl per Telefon, und die Instanz meldet die passenden Fähigkeiten:
`sip-support`, `sip-direct-dialin`, `sip-support-dialout`, Telefonregion DE.

**SIP ist vorbereitet, aber noch nicht aktiviert.** In den Capabilities steht keine
Einwahlnummer, und `can-enable-sip` liefert `False`. Es fehlen also noch das
SIP-Gateway, eine Rufnummer und die Berechtigung, SIP je Raum einzuschalten — alles
drei auf der Talk-Seite, nicht im Add-in.

Sobald das steht, ist der Add-in-Teil überschaubar: SIP für den Raum einschalten
(`PUT /room/{token}/webinar/sip`) und Nummer samt PIN in die Einladung schreiben.
Zu klären wäre dann noch, ob die PIN in der Outlook-Einladung stehen soll — sie
öffnet den Raum für jeden, der die Einladung weiterleitet.

**Aufwand: im Add-in gering, sobald die Telefonie steht.**

### Anmeldung ohne Zutun (SSO)

Jeder Benutzer muss sich einmalig mit Nextcloud verbinden. Das lässt sich nicht
abschaffen — die Talk-API arbeitet ausschließlich mit Benutzeranmeldung, und ein
Dienstkonto wäre der falsche Weg: Dann gehörten alle Räume diesem Konto, niemand wäre
Moderator seiner eigenen Besprechung.

Es lässt sich aber fast unsichtbar machen. Kann Nextcloud SSO gegen das Active
Directory (Kerberos oder SAML über `user_saml`), läuft das Anmeldefenster ohne Eingabe
durch — der Benutzer klickt nur noch *Zugriff gewähren*.

Das ist reine Nextcloud-Konfiguration, am Add-in ändert sich nichts. Lohnt sich
ohnehin, wenn ihr SSO für die Weboberfläche haben wollt. **Aufwand: keiner im
Add-in.**

---

## Geprüft und verworfen

Damit niemand dieselben Wege noch einmal geht.

| Idee | Warum nicht |
| --- | --- |
| **Raum bei Terminabsage automatisch löschen** | Outlook kennt kein Ereignis für Absagen oder Löschungen — die Ereignisliste führt nur neue Termine, Zeiten, Teilnehmer, Serien und das Senden. Gelöst über Talks eigene Aufbewahrungsfrist: Räume werden als Termin-Unterhaltungen angelegt und nach 28 Tagen entfernt. |
| **Den Teams-Schalter ersetzen** | Das Online-Meeting-Provider-Feature setzt ein Microsoft-365-Abo voraus. Mit Exchange on-premises nicht verfügbar. |
| **Outlook auf Android und iOS** | Add-ins funktionieren mit on-premises-Postfächern auf Mobilgeräten grundsätzlich nicht. |
| **Über die Sideload-Oberfläche verteilen** | Benutzerinstallierte Add-ins erscheinen in dieser Umgebung nicht im Menüband. Nur die Installation über Exchange funktioniert. |
| **Verwaiste Räume selbst aufräumen** | Wäre ein Hintergrunddienst mit eigener Datenhaltung gewesen. Talks Aufbewahrungsfrist erledigt dasselbe ohne eine Zeile Code. |

---

## Offene Beobachtung

**Termin-Unterhaltungen sind noch nicht bestätigt.** Räume werden mit
`objectType=event` angelegt, damit Talk sie selbst abräumt. Dieser Wert steht nicht in
der Talk-API-Dokumentation; nimmt die Instanz ihn nicht an, wird der Raum gewöhnlich
angelegt und im Protokoll gewarnt.

Nach dem nächsten Einspielen sollte in
`App_Data\logs\nextcloudtalk-JJJJ-MM-TT.log` stehen:

```
Unterhaltung als Termin-Unterhaltung angelegt - Talk räumt sie nach Ablauf selbst ab.
```

Steht dort stattdessen eine Warnung, greift die automatische Bereinigung nicht, und
die Frage aus der Tabelle oben wäre neu zu stellen.
