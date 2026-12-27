# Installation, Autostart und Deinstallation

## Setup.exe

`LuefterPilot-<Version>-Setup.exe` aus dem
[neuesten Release](https://github.com/robertbackhaus-a11y/Fan-Pilot/releases/latest) starten.
Sie ist nicht signiert, Windows SmartScreen kann deshalb warnen. Das Setup erledigt dieselben
Schritte wie `install.cmd` (siehe unten):

- Ein laufendes LüfterPilot wird sauber beendet. Klappt das nicht, bricht das Setup ab, statt
  den Prozess hart zu beenden.
- Ein Update bleibt im Ordner der bestehenden Autostart-Aufgabe. Bei einer Neuinstallation ist
  der Ordner wählbar, Vorgabe ist `%ProgramFiles%\LuefterPilot`. Ein vorhandener Ordner
  außerhalb von Program Files muss leer sein oder schon LüfterPilot enthalten, weil das Setup
  dessen Rechte einschränkt.
- „Mit Windows starten“ ist abwählbar.

- Fehlt der PawnIO-Treiber oder ist er älter als Version 2.0, installiert das Setup die
  mitgelieferte offizielle Version 2.2.0. Eine vorhandene Version bleibt unberührt.

Die Konfiguration bleibt unberührt. Bei der Deinstallation von LüfterPilot bleibt PawnIO
installiert, weil auch andere Programme den Treiber nutzen. `install.cmd` installiert PawnIO
nicht mit, dafür gibt es <https://pawnio.eu>.

## Installieren und aktualisieren mit install.cmd

```
build.cmd
install.cmd
```

`build.cmd` baut `publish\LuefterPilot.exe`, `install.cmd` installiert sie. Das
Skript fragt einmal nach Administratorrechten und

1. beendet ein laufendes LüfterPilot sauber (die Lüfter gehen kurz an das BIOS zurück),
2. kopiert EXE und DLLs in den Installationsordner (außerhalb von Program Files werden
   vorher die Ordnerrechte eingeschränkt, siehe unten),
3. legt im Startmenü den Eintrag **LüfterPilot** an,
4. richtet den Autostart ein und entfernt alte Autostart-Einträge,
5. startet LüfterPilot im Infobereich.

**Installationsordner:** Ist schon ein Autostart eingerichtet, wird an derselben Stelle
aktualisiert. Sonst `%ProgramFiles%\LuefterPilot`. Ein anderer Ordner:

```
install.cmd -Ziel C:\tools\LuefterPilot
```

Weitere Schalter: `-OhneAutostart`, `-NichtStarten`.

**Ordnerrechte:** Die Autostart-Aufgabe startet LüfterPilot mit Administratorrechten,
ohne nachzufragen. Könnte ein normales Programm die EXE oder eine DLL im
Installationsordner austauschen, bekäme es so Administratorrechte. Ordner direkt unter
`C:\` (z. B. `C:\tools`) sind standardmäßig für alle angemeldeten Benutzer beschreibbar.
Liegt der Installationsordner nicht unter Program Files, setzt `install.cmd` deshalb
dessen Rechte: Besitzer und Vollzugriff Administratoren und SYSTEM, Benutzer nur Lesen
und Ausführen. Prüfen mit `icacls C:\tools\LuefterPilot`.

Die nativen WPF-DLLs liegen neben der EXE und nicht in ihr. Eingebettet würden sie bei
jedem Start nach `%TEMP%\.net` entpackt und von dort geladen, also aus einem Ordner,
den jedes Programm des Benutzers beschreiben kann. Ältere Versionen haben dort einen
Ordner `LuefterPilot` hinterlassen, der gelöscht werden kann.

Die Konfiguration liegt unabhängig davon in `%AppData%\LuefterPilot\config.json` und
wird weder beim Installieren noch beim Aktualisieren angefasst.

Ab Version 0.6 beendet `install.cmd` eine laufende Instanz selbst. Läuft noch eine
ältere Version, bittet das Skript darum, sie über das Tray-Menü mit **Beenden** zu
schließen.

## Autostart

Es gibt genau einen Autostart-Weg: die Aufgabe **LuefterPilot** in der
Aufgabenplanung (`taskschd.msc`, oberste Ebene). Sie

- startet beim Anmelden des eigenen Benutzers, 10 Sekunden verzögert, mit `--minimized`,
- läuft mit höchsten Rechten, deshalb gibt es keine UAC-Abfrage,
- hat kein Zeitlimit, startet auch im Akkubetrieb und läuft mit normaler Priorität.

Ein- und ausschalten geht im Reiter **Einstellungen** („Mit Windows starten“). Darunter
steht, welche EXE der Autostart startet. Zeigt er auf eine andere EXE als die gerade
laufende, steht das dort als Hinweis. Haken aus- und wieder einschalten stellt auf die
laufende EXE um.

Beim Einschalten werden doppelte Autostart-Wege entfernt: Run-Einträge in der
Registry (`HKCU`/`HKLM ...\CurrentVersion\Run`), die `LuefterPilot.exe` starten, und
LüfterPilot-Verknüpfungen im Autostart-Ordner.

Beim Programmstart bringt LüfterPilot eine Aufgabe aus Version 0.5 oder älter selbst auf
den neuen Stand. Diese war mit `schtasks /SC ONLOGON` angelegt und hatte die
Windows-Vorgaben: Abbruch nach 72 Stunden, kein Start im Akkubetrieb, niedrige
Priorität. Zeigt die Aufgabe auf eine EXE, die es nicht mehr gibt, wird sie auf die
laufende EXE umgestellt. Eine funktionierende Installation wird dabei nie auf eine
andere EXE umgebogen.

## Befehlszeile

Für Skripte, ohne Fenster und ohne Hardwarezugriff (Exitcode 0 = erledigt):

| Befehl | Wirkung |
| --- | --- |
| `LuefterPilot.exe --autostart-ein` | Autostart-Aufgabe für diese EXE anlegen bzw. ersetzen |
| `LuefterPilot.exe --autostart-aus` | Autostart-Aufgabe und alte Autostart-Einträge entfernen |
| `LuefterPilot.exe --beenden` | laufende Instanz sauber beenden (Exitcode 2, wenn sie nach 15 s noch läuft) |
| `LuefterPilot.exe --minimized` | normal starten, aber nur im Infobereich |

## Deinstallieren

Mit der Setup.exe installiert: Windows-Einstellungen → Apps → **LüfterPilot** →
Deinstallieren. Das beendet LüfterPilot, entfernt Autostart, Startmenü-Eintrag und die
installierten Dateien. Die Konfiguration bleibt erhalten.

Mit `install.cmd` installiert:

```
uninstall.cmd
```

beendet LüfterPilot, entfernt Autostart und Startmenü-Eintrag und löscht die
installierte EXE. Den Ordner löscht es nur, wenn er danach leer ist. Die
Konfiguration bleibt erhalten, außer mit `uninstall.cmd -MitKonfiguration`. Liegt die
Installation woanders und ist kein Autostart eingerichtet: `uninstall.cmd -Ziel <Ordner>`.

Danach steuert wieder das BIOS alle Lüfter.
