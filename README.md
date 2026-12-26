# Startwerk

## Version 1.0.0

- Unter USB-Werkzeuge öffnet Express die Auswahl von Datei und Ziel. Die Boot-Ampel beurteilt den aktuellen Rechner. Gelb bedeutet, dass mindestens eine Voraussetzung offen ist. Ein Start auf einem anderen PC ist damit nicht garantiert.
- Klonen und Wiederherstellen setzen identische Byte- und logische Sektorgrößen voraus. Das Systemlaufwerk benötigt Platz für die gesamte Zwischenkopie. Für ein Backup reserviere die doppelte Stickgröße plus 512 MiB. SWB1 enthält auch freie Bereiche und ist unverschlüsselt. SHA-256 erkennt Datenfehler, bestätigt aber nicht die Herkunft. Nur eigene vertrauenswürdige Sicherungen verwenden.
- Rescue nutzt eigene bootfähige ISO-Dateien. Mehrere ISOs werden mit Ventoy kombiniert. Die Aufgabenauswahl installiert keine zusätzlichen Werkzeuge. Vor dem Einsatz das Startmenü und die einzelnen ISOs testen.
- Beim ersten Öffnen oder unter Einstellungen lässt sich der Wächter einschalten. Eine Windows-Aufgabe prüft unter dem angemeldeten Benutzer alle sechs Stunden die Anbieter, Versionsangaben für Windows 11, Debian, Ubuntu und Mint, die letzte Startwerk-Veröffentlichung und den jüngsten öffentlichen GitHub-Sicherheitshinweis. Sie zählt ältere Teildateien in Downloads und dem Update-Ordner. Der Bericht ist unter Einstellungen verfügbar. Ausschalten entfernt die Aufgabe und das lokale Prüfskript. Nach einem Versionswechsel bei Bedarf die Einstellungen erneut speichern, um das Prüfskript zu aktualisieren.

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
- Ein nach dem Löschen weiterhin als MBR gemeldeter, partitionsloser USB-Stick wird ab Version 0.7.1 als leer erkannt. Das Windows-Schreiben verwendet dieselbe abgesicherte Layout-Vorbereitung wie die Wiederherstellung; vorhandene Datenpartitionen werden nicht als leer akzeptiert.
- Webseitenprüfung alle sechs Stunden, solange Startwerk geöffnet ist. Problemseiten und ihre Alternativen werden alle fünf Minuten erneut geprüft. Für hinterlegte Alternativquellen wird beim Öffnen einer ausgefallenen Hauptseite ein frisch geprüfter Zugang verwendet. Überfällige Prüfungen werden beim nächsten Start nachgeholt.
- Eigener signierter GitHub-Updatekanal und eigene Einstellungen unter `%LOCALAPPDATA%\Startwerk`.
- Ab 0.7.2 teilen Hintergrundsuche, Updatefenster und gleichzeitig gestartete Startwerk-Prozesse denselben Update-Download. Bereits vollständig geladene Dateien werden vor der Wiederverwendung erneut anhand der signierten Größe und SHA-256 geprüft.
- Der Updatecache wird beim Start und anschließend alle sechs Stunden sicher aufgeräumt. Laufende und noch verwendete Dateien sind gesperrt; bei belegten Dateien wird nach fünf Minuten erneut geprüft. Abgebrochene neue Downloads werden sofort beziehungsweise nach einem Programmabbruch beim nächsten Start entfernt. Unmarkierte Downloadreste älterer Versionen werden frühestens nach einem Tag und ohne weiteres laufendes Startwerk aufgeräumt. Unbenutzte fertige Downloads bleiben sieben Tage verfügbar. Nach erfolgreicher Installation werden überflüssige Installationsdateien entfernt; die alte EXE bleibt 30 Tage als Sicherung erhalten. Bei fehlgeschlagener Installation werden vorhandene Sicherungen bewahrt. Unbekannte Dateien und umgeleitete Ordner werden nicht gelöscht.

Die einzelne `Startwerk.exe` enthält das USB-Modul. Eine zusätzliche `usb.ps1` ist nicht nötig. Der Windows-Downloadassistent benötigt die Microsoft Edge WebView2 Runtime.

Startwerk enthält keine Disc-Brenn-, Disc-Lese-, Medienexport- oder Daten-ISO-Erstellungsfunktionen. Raspberry-Pi-Abbilder sind für Raspberry Pi bestimmt. Für `IMG.XZ` braucht Startwerk freien Platz für das vollständige entpackte Abbild (bis 64 GiB) und unterstützt einen XZ-Datenstrom mit CRC32, CRC64 oder SHA-256.

Die Alternativquellen für MX, Lubuntu und Raspberry Pi öffnen Downloadseiten im Browser. Die automatische aktuelle ISO-Auswahl samt Prüfsumme unterstützt Ubuntu, Debian, Fedora sowie Linux Mint Cinnamon, MATE und Xfce.

Die automatischen Tests schreiben keine echten USB-Sticks. Mit Version 0.3.0 wurde ein Windows-USB-Abbild in einer UEFI-VM mit aktivem Secure Boot bis zum Windows-Setup gestartet. Ob es auf einem bestimmten Rechner startet, hängt auch von den Schlüsseln und Sperrlisten seiner Firmware und den Startdateien des Abbilds ab.

Für Version 0.7.1 wurde zusätzlich ein ausdrücklich freigegebener echter USB-Stick zuerst mit Debian und anschließend mit Windows beschrieben und zurückgelesen. Direkte schreibgeschützte Starts dieses Sticks erreichten den Debian-Installer unter UEFI sowie das Windows-Setup unter UEFI und BIOS. Der Windows-Start am eigenen PC wurde vom Nutzer bestätigt. Eine vollständige Windows-Installation war nicht Teil dieses Tests.

## Neue Werkzeuge in 0.8.0

**Multi-Boot erstellen** bietet für Windows x64 und Linux Mint x64 ein eigenes UEFI-Profil. Beide ISOs werden nur zum Lesen eingebunden. Startwerk übernimmt die EFI-Dateien aus den ISOs, teilt große Windows-Installationsdateien auf und prüft die kopierten Dateien im FAT32-Abbild per SHA-256. Im Startmenü ist Mint im Kompatibilitätsmodus (`noapic nomodeset`) vorausgewählt. Mit Eingabe bestätigen. Für die normale Grafik auf echter Hardware steht „Linux Mint - Live“ zur Wahl. Secure Boot prüft die Startdateien anhand der Schlüssel und Sperrlisten des Zielrechners. Nur vertrauenswürdige Original-ISOs verwenden. Bestehende Ventoy-Abbilder müssen für dieses Profil neu erstellt werden.

Das alternative Ventoy-Profil kombiniert 2 bis 64 unterschiedlich benannte ISO-Dateien. Die Dateien können aus mehreren Ordnern stammen. Wähle einen neuen IMG-Dateinamen auf einem internen Laufwerk. Startwerk lädt die Startdateien aus dem [Ventoy-Paket 1.1.19](https://github.com/ventoy/Ventoy/releases/tag/v1.1.19), vergleicht den hinterlegten SHA-256-Wert und liest nur die benötigten Bestandteile aus. Es führt keinen Ventoy-Installer aus. Die Datenpartition verwendet exFAT, sodass auch Dateien über 4 GiB hineinpassen. Für jede ISO vergleicht Startwerk die kopierten Daten per SHA-256 mit der Quelldatei. Das bestätigt die Kopie, nicht die Herkunft oder Bootfähigkeit der ISO.

Nach der Erstellung ist das Abbild ausgewählt. Teste es direkt oder wähle einen Stick mit ausreichender Kapazität und logischen 512-Byte-Sektoren. Erst der getrennte Schreibvorgang mit Bestätigung löscht das USB-Ziel. Der Platz hinter dem Abbild bleibt unpartitioniert. UEFI verwendet ein Textmenü, BIOS ein grafisches Menü. Die Windows-Kompatibilitätsoption des Einzelstick-Modus wird im Multi-Boot-Modus nicht angewendet. Secure Boot kann den Ventoy-Start verhindern. Für Windows mit Secure Boot ist der normale Windows-USB-Modus vorzuziehen.

**Virtueller Starttest** öffnet ein partitioniertes Abbild direkt oder erstellt eine temporäre Kopie des gewählten Sticks. QEMU emuliert einen x64-PC mit 4 GiB RAM ohne Netzwerk und ohne interne Festplatte. Das Medium ist schreibgeschützt. Wähle je nach Ziel BIOS, UEFI oder UEFI mit Secure Boot. Bei IO-APIC-Fehlern gibt es für Linux ein weiteres BIOS-Profil mit alternativer Zeitsteuerung. Die Emulation kann mehrere Minuten dauern. Nach dem Schließen des Testfensters kannst du die Beobachtung im Protokoll festhalten. Die Startprobe ersetzt weder den Start am Zielgerät noch eine vollständige Installation.

**Diesen PC prüfen** zeigt den Startmodus des laufenden Windows, TPM-Version, Secure-Boot-Status, Prozessor, Architektur und RAM an. Im Windows-Modus lässt sich die passende Startvoreinstellung nach Rückfrage übernehmen. Das Werkzeug verändert weder die Firmware noch die Windows-Sicherheitseinstellungen. Die Empfehlung betrifft nur den aktuellen PC.

## Stickpass und optionale UEFI-Bootprobe

Der Stickpass hält Abbild, SHA-256, Anbieterprüfung und Rückleseprüfung fest. Neue Berichte werden unter `%LOCALAPPDATA%\Startwerk\Stickpaesse` automatisch gespeichert und sind in der Seitenleiste als Historie verfügbar. Sie lassen sich zusätzlich als Textdatei exportieren. Beobachtungen von virtuellen und echten Starts werden separat ausgewiesen.

Mit „Mit Stick vergleichen“ prüft Startwerk die gespeicherten Prüfsummen erneut. Bei Windows werden die ursprünglich geschriebenen Dateien verglichen. Bei rohen Abbildern wird die ursprünglich beschriebene Datenmenge geprüft. Alte Berichte aus Version 0.4.0 besitzen diese Vergleichsdaten noch nicht. Nach einem Neustart muss ein gespeicherter Stick zunächst verglichen werden, bevor eine weitere Bootprobe möglich ist. Änderungen außerhalb der erfassten Dateien oder Abbilddaten sind kein Teil dieses Vergleichs.

Für Windows-x64-Medien mit UEFI-Startdatei kann Startwerk eine lokale, schreibgeschützte Kopie in QEMU als USB-Gerät starten. Die VM erhält keine Hostlaufwerke und kein Netzwerk. Nach dem Schließen des Fensters kannst du eintragen, ob das Windows-Setup sichtbar war. Die Bootprobe benötigt 512-Byte-Sektoren und freien Platz für die volle Stickkapazität plus 512 MiB auf dem temporären PC-Laufwerk.

„Bootprobe einrichten“ lädt den geprüften [QEMU-Installer vom 11. August 2026](https://qemu.weilnetz.de/w64/2026/) und die Firmware aus dem [Ubuntu-OVMF-Paket 2024.02-2ubuntu0.10](https://archive.ubuntu.com/ubuntu/pool/main/e/edk2/ovmf_2024.02-2ubuntu0.10_all.deb). Beide Downloads werden gegen fest hinterlegte SHA-256-Werte geprüft. Die QEMU-Installation wird im normalen Installationsfenster bestätigt. Alternativ lässt sich eine vorhandene QEMU-Anwendung auswählen. Startwerk merkt sich ihren Pfad und ihre Prüfsumme. Die Firmware wird automatisch entpackt und vor jeder Bootprobe geprüft.

Im Windows-Bereich schlagen „Moderner PC“, „Älterer PC“ und „Beide PC-Typen“ ein Startverfahren vor. Die ausgewählte ISO muss es unterstützen. Beim Schreiben und Rücklesen werden Geschwindigkeit und Restzeit für die jeweilige Phase angezeigt.

## ChatGPT-Assistent

Der Assistent verwendet die offizielle Anmeldung mit ChatGPT für lokal betriebene Programme. „Mit ChatGPT anmelden“ öffnet die Anmeldung und Abo-Freigabe im normalen Browser. Ein eigener API-Schlüssel ist nicht nötig. Die verfügbaren Modelle werden für das ausgewählte Konto geladen. Die Verfügbarkeit hängt vom Konto und der Freigabe dieser OpenAI-Vorschaufunktion ab.

Anfragen verwenden das freigegebene ChatGPT-Kontingent und gegebenenfalls vom Nutzer freigegebenes Guthaben. „Nutzung verwalten“ öffnet die ChatGPT-Nutzungseinstellungen. Startwerk aktiviert keinen gesonderten API-Bezahlzugang.

Der Bericht kann vor dem Senden angesehen werden. Erst „Bericht mit ChatGPT auswerten“ sendet ihn online an OpenAI. Er enthält den Webseitenbericht, den letzten Stickpass dieser Sitzung und die letzten Programmhinweise. Die Webseitenprüfung sendet keine automatischen KI-Anfragen. Die KI zeigt Einschätzungen als Text und führt keine Reparaturen oder USB-Aktionen aus.

Anmeldedaten werden mit dem Windows-Benutzerkonto verschlüsselt gespeichert. Mehrere Kontoregistrierungen bleiben getrennt. Abmelden versucht die erneuerbare Sitzung bei OpenAI zu beenden und entfernt die lokalen Tokens. Die Kontozuordnung bleibt für eine spätere Anmeldung erhalten. Ollama und lokale Sprachmodelle werden nicht mehr verwendet.

Grundlage: [OpenAI-Anmeldung für lokal betriebene Programme](https://developers.openai.com/siwc/token-sharing-open-source), [aktuelle Vorschaugrenzen](https://developers.openai.com/siwc/token-sharing-open-source/preview-limitations).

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

## Verbesserungen in 0.7.3

Nach einem Update zeigt Startwerk beim ersten Start innerhalb von 24 Stunden die installierte Version an. Die Meldung setzt voraus, dass die laufende EXE zum signierten Update und zum Installationspfad passt.

Unter **Updates → Verlauf** erscheinen die Installationen der letzten 30 Tage für diese EXE und das konfigurierte GitHub-Projekt. Die Rückkehr zur direkten Vorgängerversion benötigt eine intakte Sicherung und eine Internetverbindung für den Abgleich mit der signierten Beschreibung des früheren GitHub-Releases. Lokal erstellte EXE-Dateien können von der veröffentlichten Datei abweichen. In diesem Fall wird die Rückkehr gesperrt. Nach der Prüfung schließt Startwerk und fragt vor dem Ersetzen nochmals nach. Bei Zustimmung wird die automatische Installation ausgeschaltet, damit die alte Version erhalten bleibt. Sie lässt sich unter Updates wieder einschalten.

Nach einer Verbindungsunterbrechung dieselbe ISO mit demselben Zielpfad wählen. Startwerk verwendet vorhandene Daten nur bei passender Anbieter-Prüfsumme. Unterstützt der Server keine Teilanfragen, beginnt der Download von vorn. Für die Arbeitskopie muss zusätzlich Platz für die vollständige ISO und 256 MiB Reserve vorhanden sein. Erst nach SHA-256- und Formatprüfung wird die fertige Datei übernommen. Ein bewusster Abbruch entfernt die Teildatei. Beim nächsten Download an denselben Zielpfad entfernt Startwerk gespeicherte Teile, die älter als sieben Tage sind.

Bei typischen USB- und Downloadfehlern ergänzt Startwerk die ursprüngliche Meldung um passende Schritte, etwa Explorer-Fenster schließen, Speicherplatz freigeben oder einen anderen USB-Anschluss verwenden.
