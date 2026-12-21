# Nextcloud Talk in Outlook

Mit diesem Add-in legen Sie zu einer Outlook-Besprechung per Klick einen
Nextcloud-Talk-Raum an. Der Einwahl-Link landet automatisch in der Einladung, und
Ihre Teilnehmer werden gleich mit eingeladen.

Der Termin selbst bleibt eine ganz normale Outlook-Besprechung — das Add-in ergänzt
nur den Besprechungsraum.

---

## Einmalig: Mit Nextcloud verbinden

Bevor Sie den ersten Raum anlegen, verbinden Sie das Add-in mit Ihrem
Nextcloud-Konto. Das ist einmal nötig und gilt danach dauerhaft.

1. Öffnen Sie eine beliebige E-Mail oder eine neue Besprechung.
2. Klicken Sie im Menüband in der Gruppe **Nextcloud Talk** auf **Nextcloud-Konto**.
3. Klicken Sie auf **Mit Nextcloud verbinden**.
4. Es öffnet sich ein Anmeldefenster von Nextcloud. Melden Sie sich dort wie gewohnt
   an und bestätigen Sie **Zugriff gewähren**.
5. Im Add-in erscheint **Verbunden als …** — fertig.

**Ihr Passwort bekommt das Add-in nie zu sehen.** Die Anmeldung läuft direkt bei
Nextcloud; das Add-in erhält davon nur eine Zugangsberechtigung, die Sie jederzeit
widerrufen können.

---

## Eine Besprechung mit Talk-Raum anlegen

1. Legen Sie die Besprechung wie gewohnt an: Betreff, Zeitraum, Teilnehmer.
2. Klicken Sie auf **Talk-Raum hinzufügen**.
3. Nach wenigen Sekunden erscheint oben eine Meldung wie
   *„Talk-Raum angelegt – 4 Teilnehmer eingeladen (davon 1 als Gast)."*
4. Im Text der Einladung steht nun der Einwahl-Link. Ist das Feld **Ort** noch leer,
   wird der Link auch dort eingetragen.
5. Versenden Sie die Einladung wie gewohnt.

Tragen Sie die Teilnehmer **vor** dem Klick ein — das Add-in liest die Liste in dem
Moment aus, in dem Sie die Schaltfläche drücken. Wer später dazukommt, erhält zwar
die Outlook-Einladung mit dem Link, wird in Talk aber nicht als Teilnehmer geführt.

### Wer wird wie eingeladen?

| Teilnehmer | Was passiert |
| --- | --- |
| Kolleginnen und Kollegen mit Nextcloud-Konto | werden direkt in den Raum eingeladen und finden ihn in ihrer Talk-Übersicht |
| Externe ohne Konto | bekommen von Talk eine eigene Einladungsmail mit persönlichem Zugang — zusätzlich zur Outlook-Einladung |

Dass Externe **zwei** Mails erhalten, ist gewollt: Die Talk-Mail enthält einen
persönlichen Zugang, sodass sie mit Namen statt als anonymer Gast teilnehmen.

### Der Warteraum

Bis zum Beginn der Besprechung wartet, wer früher kommt, in einem Warteraum. Pünktlich
zum Start öffnet Talk ihn von selbst. Als Organisator können Sie jederzeit hinein und
den Raum vorbereiten.

---

## Eine Besprechung absagen

Wenn Sie eine Besprechung absagen, bleibt der Talk-Raum zunächst bestehen — Outlook
kann dem Add-in eine Absage technisch nicht mitteilen.

Sie haben zwei Möglichkeiten:

- **Nichts tun.** Der Raum verschwindet von selbst, wenn seit dem Besprechungsende
  genügend Zeit vergangen ist. Sie müssen sich um nichts kümmern.
- **Sofort entfernen.** Öffnen Sie die Besprechung und klicken Sie auf **Talk-Raum
  entfernen**. Der Raum wird in Nextcloud gelöscht und der Link aus der Einladung
  genommen. Sinnvoll, wenn Sie den Raum versehentlich angelegt haben.

---

## Wenn etwas nicht klappt

| Meldung oder Symptom | Was zu tun ist |
| --- | --- |
| **„Bitte zuerst über 'Nextcloud-Konto' im Menüband anmelden."** | Die Verbindung fehlt noch. Einmal einrichten wie oben beschrieben. |
| **„Nextcloud-Verbindung abgelaufen"** | Der Zugang wurde in Nextcloud widerrufen. Unter *Nextcloud-Konto* neu verbinden. |
| **„Das Nextcloud-Add-in-Backend ist nicht erreichbar."** | Ein Dienst im Hintergrund antwortet nicht. Hier hilft nur die IT. |
| **„Diese Besprechung hat bereits einen Talk-Raum."** | Es gibt schon einen. Ein zweiter wird bewusst nicht angelegt. |
| **„… Teilnehmer konnten nicht eingeladen werden"** | Die Besprechung und der Raum sind in Ordnung. Die genannten Personen kommen über den Link im Einladungstext trotzdem hinein, oder Sie fügen sie in Talk von Hand hinzu. |
| **Die Schaltflächen fehlen im Menüband** | Outlook einmal vollständig beenden und neu starten — nach einer Neuinstallation dauert es mitunter einige Minuten, bis die Gruppe erscheint. Bleibt sie weg, hilft die IT weiter. |

Bleibt es dabei, wenden Sie sich an die interne IT — dort lässt sich im Protokoll
nachsehen, woran es lag.

---

## Häufige Fragen

**Muss ich mich jedes Mal neu anmelden?**
Nein. Die Verbindung gilt dauerhaft. Erst wenn Sie den Zugang in Nextcloud widerrufen
oder das Add-in ein halbes Jahr lang nicht nutzen, ist sie erneut nötig.

**Wer ist Besitzer des Talk-Raums?**
Sie. Der Raum wird in Ihrem Namen angelegt, Sie sind Moderator und können ihn in Talk
jederzeit bearbeiten oder löschen.

**Können Externe ohne Nextcloud-Konto teilnehmen?**
Ja. Der Link im Einladungstext funktioniert ohne Konto. Wer die persönliche
Einladungsmail von Talk nutzt, nimmt zusätzlich unter seinem Namen teil.

**Was passiert, wenn ich den Termin verschiebe?**
Der Raum bleibt bestehen und der Link gültig. Der Warteraum öffnet allerdings zur
ursprünglich geplanten Zeit — bei größeren Verschiebungen lohnt es sich, den Raum zu
entfernen und neu anzulegen.

**Kann ich den Link weitergeben?**
Ja, er funktioniert für jeden, der ihn hat. Behandeln Sie ihn deshalb wie eine
Einladung: Wer den Link kennt, kann den Raum betreten.

**Warum kein Teams-Schalter, sondern eigene Schaltflächen?**
Den Platz des Teams-Schalters dürfen nur Add-ins belegen, die an Microsoft 365
angebunden sind. Unsere Besprechungen laufen über den hauseigenen Exchange, deshalb
die eigenen Schaltflächen.

---

## Die drei Schaltflächen auf einen Blick

| Schaltfläche | Wofür |
| --- | --- |
| **Talk-Raum hinzufügen** | Legt den Raum an, lädt die Teilnehmer ein, trägt den Link in die Einladung |
| **Talk-Raum entfernen** | Löscht den Raum in Nextcloud und nimmt den Link wieder heraus |
| **Nextcloud-Konto** | Verbindung zu Nextcloud herstellen oder trennen |
