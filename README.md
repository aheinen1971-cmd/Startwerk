# Startwerk

Startwerk ist die eigenständige USB-Version von Brennwerk. Der bisherige Brennwerk-Stand bleibt separat als Sicherung erhalten.

- Windows-Installations-USB: UEFI, BIOS oder BIOS + UEFI, soweit das gewählte Windows-Abbild dies unterstützt.
- Große `install.esd`-Dateien werden mit allen Editionen vor dem Löschen des Sticks exportiert und als FAT32-kompatible `install.swm`-Teile geschrieben. Dafür braucht Startwerk vorübergehend zusätzlichen freien Speicher auf dem Windows-PC.
- Linux-Hybrid-ISO und bootfähige IMG-Dateien unverändert auf USB schreiben. `IMG.XZ` kann direkt gewählt werden. Startwerk entpackt und prüft das Abbild auf dem PC, bevor ein Stick beschrieben wird.
- Windows-Downloadassistent mit offizieller Microsoft-Seite als Alternative.
- Linux-Katalog einschließlich Linux Mint und geprüfter alternativer Downloadseiten.
- Anbieter-Prüfsummen bei unterstützten direkten ISO-Downloads; Datenprüfung nach dem USB-Schreiben standardmäßig eingeschaltet.
- Datei-Prüfsumme berechnet SHA-256 für vorhandene Dateien und vergleicht auf Wunsch mit dem Wert des Anbieters.
- Stick prüfen beschreibt die gesamte gemeldete Kapazität mit Testdaten und vergleicht sie beim Zurücklesen. Die Restzeit wird je Phase geschätzt. Beim Abbruch wartet Startwerk auf den laufenden Zugriff und gibt den Stick frei. Stick wiederherstellen richtet ihn anschließend auf Wunsch als exFAT-Datenspeicher ein. Beide Vorgänge löschen Daten auf dem gewählten Stick.
- Sicherheitsprüfung des USB-Ziels und Eingabe der genauen Datenträgernummer vor dem Löschen.
- Webseitenprüfung alle sechs Stunden, solange Startwerk geöffnet ist. Problemseiten und ihre Alternativen werden alle fünf Minuten erneut geprüft. Für hinterlegte Alternativquellen wird beim Öffnen einer ausgefallenen Hauptseite ein frisch geprüfter Zugang verwendet. Überfällige Prüfungen werden beim nächsten Start nachgeholt.
- Eigener signierter GitHub-Updatekanal und eigene Einstellungen unter `%LOCALAPPDATA%\Startwerk`.

Die einzelne `Startwerk.exe` enthält das USB-Modul. Eine zusätzliche `usb.ps1` ist nicht nötig. Der Windows-Downloadassistent benötigt die Microsoft Edge WebView2 Runtime.

Startwerk enthält keine Disc-Brenn-, Disc-Lese-, Medienexport- oder Daten-ISO-Erstellungsfunktionen. Raspberry-Pi-Abbilder sind für Raspberry Pi bestimmt. Für `IMG.XZ` braucht Startwerk freien Platz für das vollständige entpackte Abbild (bis 64 GiB) und unterstützt einen XZ-Datenstrom mit CRC32, CRC64 oder SHA-256.

Die Alternativquellen für MX, Lubuntu und Raspberry Pi öffnen Downloadseiten im Browser. Die automatische aktuelle ISO-Auswahl samt Prüfsumme unterstützt Ubuntu, Debian, Fedora sowie Linux Mint Cinnamon, MATE und Xfce.

Die automatischen Tests schreiben keine echten USB-Sticks. Mit Version 0.3.0 wurde ein Windows-USB-Abbild in einer UEFI-VM mit aktivem Secure Boot bis zum Windows-Setup gestartet. Ob es auf einem bestimmten Rechner startet, hängt auch von den Schlüsseln und Sperrlisten seiner Firmware und den Startdateien des Abbilds ab.

## Stickpass und optionale UEFI-Bootprobe

Der Stickpass hält Abbild, SHA-256, Anbieterprüfung und Rückleseprüfung fest. Neue Berichte werden unter `%LOCALAPPDATA%\Startwerk\Stickpaesse` automatisch gespeichert und sind in der Seitenleiste als Historie verfügbar. Sie lassen sich zusätzlich als Textdatei exportieren. Beobachtungen von virtuellen und echten Starts werden separat ausgewiesen.

Mit „Mit Stick vergleichen“ prüft Startwerk die gespeicherten Prüfsummen erneut. Bei Windows werden die ursprünglich geschriebenen Dateien verglichen. Bei rohen Abbildern wird die ursprünglich beschriebene Datenmenge geprüft. Alte Berichte aus Version 0.4.0 besitzen diese Vergleichsdaten noch nicht. Nach einem Neustart muss ein gespeicherter Stick zunächst verglichen werden, bevor eine weitere Bootprobe möglich ist. Änderungen außerhalb der erfassten Dateien oder Abbilddaten sind kein Teil dieses Vergleichs.

Für Windows-x64-Medien mit UEFI-Startdatei kann Startwerk eine lokale, schreibgeschützte Kopie in QEMU als USB-Gerät starten. Die VM erhält keine Hostlaufwerke und kein Netzwerk. Nach dem Schließen des Fensters kannst du eintragen, ob das Windows-Setup sichtbar war. Die Bootprobe benötigt 512-Byte-Sektoren und freien Platz für die volle Stickkapazität plus 512 MiB auf dem temporären PC-Laufwerk.

„Bootprobe einrichten“ lädt den geprüften [QEMU-Installer vom 11. August 2026](https://qemu.weilnetz.de/w64/2026/) und die Firmware aus dem [Ubuntu-OVMF-Paket 2024.02-2ubuntu0.10](https://archive.ubuntu.com/ubuntu/pool/main/e/edk2/ovmf_2024.02-2ubuntu0.10_all.deb). Beide Downloads werden gegen fest hinterlegte SHA-256-Werte geprüft. Die QEMU-Installation wird im normalen Installationsfenster bestätigt. Alternativ lässt sich eine vorhandene QEMU-Anwendung auswählen. Startwerk merkt sich ihren Pfad und ihre Prüfsumme. Die Firmware wird automatisch entpackt und vor jeder Bootprobe geprüft.

Im Windows-Bereich schlagen „Moderner PC“, „Älterer PC“ und „Beide PC-Typen“ ein Startverfahren vor. Die ausgewählte ISO muss es unterstützen. Beim Schreiben und Rücklesen werden Geschwindigkeit und Restzeit für die jeweilige Phase angezeigt.

## Lokaler KI-Assistent

Der Assistent verwendet Ollama mit dem lokalen Modell `qwen3:4b`. Die Verbindung ist auf `127.0.0.1:11434` festgelegt. Diagnosedaten werden dem lokalen Modell übergeben. Erklärungen erscheinen im Assistentenfenster als Text.

Über „Lokaler KI-Assistent“ lassen sich Ollama einrichten, der lokale Dienst starten und das Modell einmalig laden. Das Modell benötigt ungefähr 2,5 GB Download. Die Laufzeit benötigt zusätzlichen Platz. Für die lokale Diagnose fallen keine API-Gebühren an.

Neue Webseitenprobleme werden bei bereitem Modell automatisch erklärt. Ein unveränderter Fehlerzustand löst keine weitere Diagnose aus. Die Option kann im Assistenten deaktiviert werden. Auf Knopfdruck kann die KI auch den letzten Stickpass und die letzten Programmhinweise zur Diagnose verwenden. Die Webseiten- und USB-Prüfungen laufen weiterhin über die geprüften Programmfunktionen.

## Bauen

```powershell
dotnet publish Startwerk.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o package
```

## Windows 11 auf nicht unterstützter Hardware (ab 0.2.0)

Im Windows-USB-Bereich eine Windows-11-Client-ISO für x64 oder ARM64 auswählen. Nur bei lesbaren Installations-WIM-/ESD-Metadaten wird „Windows 11 für nicht unterstützte Hardware vorbereiten“ freigeschaltet. Die Option ist standardmäßig aus.

Beim USB-Start verwendet Windows Setup eine erzeugte autounattend.xml im Stammverzeichnis. Sie setzt ausschließlich BypassTPMCheck, BypassSecureBootCheck und BypassRAMCheck im LabConfig-Schlüssel des WindowsPE-Setups. Startwerk führt diese Registrierungsbefehle nicht auf dem Erstellungs-PC aus. Produktkey, Edition, Partitionierung der Windows-Zielplatte, Benutzerkonto und Aktivierung werden durch diese Antwortdatei nicht vorgegeben. Bestehende Antwortdateien werden nicht vermischt oder überschrieben; Startwerk stoppt in diesem Fall vor dem Löschen des USB-Ziels.

Keine Garantie für beliebige alte PCs: fehlende CPU-Befehle wie SSE4.2/POPCNT, 32-Bit-Prozessoren, fehlende Treiber und fehlende Ressourcen werden nicht ersetzt. Kein Umgehungsmodus für setup.exe innerhalb eines laufenden Windows. Nicht unterstützte Installationen erhalten keine Support-/Update-Garantie von Microsoft.

Quellen und Grenzen:
- https://learn.microsoft.com/windows-hardware/manufacture/desktop/windows-setup-automation-overview?view=windows-11
- https://learn.microsoft.com/en-us/windows-hardware/customize/desktop/unattend/microsoft-windows-setup-runsynchronous-runsynchronouscommand
- https://github.com/pbatard/rufus/wiki/FAQ
- https://support.microsoft.com/en-gb/windows/experience/compatibility/windows-11-on-devices-that-don-t-meet-minimum-system-requirements

Tests prüfen die erzeugte Datei und Schutzfälle; kein vollständiger Installationsversuch mit echter Windows-11-ISO auf alter Hardware durchgeführt.
