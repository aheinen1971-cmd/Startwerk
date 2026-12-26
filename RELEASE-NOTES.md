Startwerk 0.9.1

- ISO-Bibliothek · Analysiere lokale ISO-Dateien, finde identische Kopien über SHA-256 und prüfe unterstützte Linux-Ausgaben auf neuere Versionen. Die Analyse löscht keine Dateien.
- USB-Benchmark · Vergleiche Schreib- und Lesegeschwindigkeit im Diagramm. Startwerk legt eine temporäre 64-MiB-Datei an, prüft die Daten und entfernt die Datei beim Schließen.
- USB-Gesundheitscheck · Prüfe den Windows-Gerätestatus und 16 Lesestichproben. Diese Prüfung schreibt keine Daten. Der separate vollständige Kapazitätstest löscht weiterhin den Stick.
- Serverauswahl · Für Debian und Linux Mint vergleicht Startwerk kurze Datenproben zugelassener Server. Die vollständige ISO wird weiterhin anhand der Anbieterprüfsumme geprüft. Auch Mint-Versionen ohne Nachkommastelle werden erkannt.
- Meldungen · Die letzten 100 Benachrichtigungen bleiben lokal gespeichert. Du kannst sie als gelesen markieren oder die Liste leeren.

Benchmark und Gesundheitscheck wurden mit lokalen Testdateien geprüft. Ein Test auf einem physischen USB-Stick steht noch aus.
