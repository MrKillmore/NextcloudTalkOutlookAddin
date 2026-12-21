# Icons

Die Icons sind vorhanden und werden von `tools/generate-icons.ps1` erzeugt. Nach einer
Änderung an Farben oder Formen das Skript neu laufen lassen, nicht die PNGs von Hand
bearbeiten:

```powershell
pwsh -File tools/generate-icons.ps1
```

## Dateien

| Datei | Größen | Verwendung |
| --- | --- | --- |
| `icon-*.png` | 16, 32, 64, 80, 128 | Gruppe und Schaltfläche **Talk-Raum hinzufügen**, dazu `IconUrl` und `HighResIconUrl` im Manifest |
| `remove-*.png` | 16, 32, 80 | Schaltfläche **Talk-Raum entfernen** |
| `settings-*.png` | 16, 32, 80 | Schaltfläche **Nextcloud-Konto** |

## Gestaltung

- **Sprechblase** in Nextcloud-Blau `#0082C9`, ab 32 px mit drei weißen Punkten. Bei
  16 px entfallen die Punkte — sie verschmieren dort zu einem Balken.
- **Entfernen** ist dieselbe Blase mit rotem Minus-Badge (`#A4262C`) unten rechts. Ein
  durchgestrichenes Symbol war die erste Idee, verdeckte aber den Blasenschwanz und las
  sich als graues Rechteck.
- **Zahnrad** in Office-Grau `#605E5C`, sechs Zähne. Mehr Zähne werden bei 16 px matschig.

Jede Größe wird einzeln gezeichnet statt aus einer großen Vorlage herunterskaliert —
bei 16 px überlebt sonst kein Detail.

## Warum nicht das Talk-Logo der Instanz?

`https://<instanz>/index.php/apps/theming/favicon/spreed` liefert durch das Theming das
**Firmenlogo**, nicht das Talk-Symbol. Als Ribbon-Icon sagt ein Firmenlogo nichts über
die Funktion der Schaltfläche, deshalb die eigene Sprechblase.

Die Graustufen-Vorgabe `#919191` aus der Microsoft-Dokumentation gilt nur für Add-ins,
die den Teams-Schalter ersetzen. Dieses Add-in nutzt normale Ribbon-Schaltflächen und
darf farbige Icons verwenden.
