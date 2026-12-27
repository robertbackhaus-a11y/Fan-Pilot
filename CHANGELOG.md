# Änderungen

## 1.1.0

- **PawnIO in der Setup.exe**: Fehlt der Treiber oder ist er älter als 2.0, installiert das
  Setup die mitgelieferte offizielle Version 2.2.0. Eine vorhandene Version bleibt unberührt.
  Bei der Deinstallation bleibt PawnIO installiert, weil auch andere Programme es nutzen.
- **Neues Symbol** für EXE, Fenster, Taskleiste, Infobereich, Startmenü und Setup.

## 1.0.0

- **Setup.exe**: `LuefterPilot-<Version>-Setup.exe` installiert und aktualisiert LüfterPilot
  ohne Entpacken und ohne Skripte. Sie beendet eine laufende Instanz sauber, bleibt bei einem
  Update am bisherigen Ort, setzt die Ordnerrechte wie `install.cmd` und startet LüfterPilot.
  Deinstallieren geht über die Windows-Einstellungen, die Konfiguration bleibt erhalten.
- `release.cmd` baut zusätzlich zum ZIP die Setup.exe (braucht Inno Setup 6).
- Regelung und Oberfläche entsprechen 0.8.1.

## 0.8.1

Regelung und Hardwarezugriff:

- **Lüfterwerte werden alle 5 s neu geschrieben.** LibreHardwareMonitor schreibt nur bei
  Änderungen und verwirft einen Schreibzugriff stillschweigend, wenn ein anderes Programm
  den ISA-Bus belegt. Ein so verlorener Wert (auch 100 % beim Not-Aus) blieb bisher dauerhaft
  verloren, ebenso ein fester Wert, den das BIOS nach dem Standby zurücksetzt.
- **Ein ausgefallenes Gerät stoppt nicht mehr die ganze Regelung.** Bisher pausierten drei
  fehlgeschlagene Leseversuche eines USB-Sensors alle Lüfter. Jetzt gelten nur dessen
  Sensoren als fehlend (Failsafe 100 % bzw. Not-Aus), alte Werte werden nicht weiterverwendet.
- Lässt sich ein Ausgang nicht setzen, werden die übrigen trotzdem geregelt.
- Notbremse: Ein kurzer Aussetzer des heißen Sensors hebt sie nicht mehr auf.
- Nach dem Beenden kann ein verspäteter Durchlauf keine Lüfter mehr setzen.
- Doppelte Einträge für denselben Ausgang in der Konfiguration regeln nicht mehr gegeneinander.

Oberfläche:

- Schließen mit abgeschaltetem „Schließen-Knopf minimiert in den Infobereich“ beendet
  sauber, ohne Fehlermeldung.
- Notbremse und Not-Aus werden nicht mehr von einer älteren Fehlermeldung verdeckt.
- „Pause“ und „Test“ warten nicht mehr auf einen laufenden Hardwarezugriff.
- Eine beschädigte `config.json` wird beim Start gemeldet.
- Die Zeitumstellung löscht den Verlauf nicht mehr.
- Sehr große Achsenbereiche im Kurveneditor frieren das Fenster nicht mehr ein, ungültige
  Zahlen werden abgewiesen.

Leistung:

- Im Infobereich wird nur aufgezeichnet, bei offenem Fenster nur der sichtbare Tab aktualisiert.
- Jede Kurve wird pro Durchlauf einmal statt mehrfach ausgewertet, ohne Zwischenlisten.

## 0.8.0

- **Feste Notbremse**, nicht abschaltbar: CPU ≥ 98 °C, GPU-Kern ≥ 90 °C oder Wasser
  ≥ 50 °C für 5 s → alle gesteuerten Lüfter auf 100 %, auch im manuellen Modus und bei
  erlaubtem Lüfterstopp. Aufheben erst 5 °C unter der Grenze. Die Grenzen stehen im Code,
  nicht in der Konfiguration. Siehe [Konfiguration](docs/KONFIGURATION.md#notbremse-fest-eingebaut).

## 0.7.0

- **Regelschleife auf eigenem Thread**: Sensoren lesen und Lüfter setzen laufen
  unabhängig von der Oberfläche. Ein beschäftigtes oder hängendes Fenster hält die
  Regelung nicht mehr an, die Oberfläche ruckelt beim Lesen der Sensoren nicht mehr.
- Wächter: Kommt länger als 10 s kein Durchlauf, meldet das die Statuszeile und der
  Infobereich.
- Beim Beenden werden die Lüfter auch dann an das BIOS zurückgegeben, wenn die
  Regelschleife in einem Hardwarezugriff hängt.
- Not-Aus: Die Verzögerung beginnt bei Änderungen an der Konfiguration nicht mehr neu.

## 0.6.1 (Sicherheit)

- Autostart-Aufgabe wird direkt über die Aufgabenplanung angelegt, nicht mehr über eine
  XML-Datei in `%TEMP%`.
- Native WPF-DLLs liegen neben der EXE und werden nicht mehr nach `%TEMP%\.net`
  entpackt. `install.cmd` kopiert sie mit, `uninstall.cmd` entfernt sie.
- `install.cmd` schränkt die Rechte eines Installationsordners außerhalb von Program
  Files ein (nur Administratoren dürfen schreiben).
- Die Konfiguration wird beim Laden geprüft und begrenzt (u. a. `SensorHoldSeconds`
  höchstens 60 s, `DelaySeconds` höchstens 300 s, fehlende Listen werden ergänzt).
- Mutex und Beenden-Signal im globalen Namensraum, das Signal wird nur genutzt, wenn
  LüfterPilot es selbst angelegt hat.

Details: [Sicherheit](docs/SICHERHEIT.md).

## 0.6.0

- Installation und Autostart bereinigt: `install.cmd`/`uninstall.cmd`, genau eine
  Autostart-Aufgabe, `--beenden` für ein sauberes Update.

## 0.5.0

- Erste veröffentlichte Version.
