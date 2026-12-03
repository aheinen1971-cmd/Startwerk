Startwerk 0.7.1 behebt einen Abbruch beim Erstellen eines Windows-USB-Sticks, wenn Windows den geleerten Wechselstick weiterhin als MBR statt als RAW meldet. Das betrifft insbesondere den Wechsel von einem Linux-Abbild zurück zu Windows.

- Ein bestätigter MBR-Datenträger ohne Partitionen wird korrekt als leer erkannt.
- Windows-Schreiben und Wiederherstellung verwenden dieselbe abgesicherte Layout-Vorbereitung. Gerätekennung und Größe werden weiterhin geprüft; vorhandene Datenpartitionen werden nicht als leer akzeptiert.
- Die einzelne Startwerk.exe enthält die Korrektur. Das automatische Update ist mit dem bisherigen Startwerk-Prüfschlüssel signiert.

Geprüft: Selbsttests und gezielte Regressionstests; Debian und Windows auf einem echten USB-Stick geschrieben und zurückgelesen; Debian-Installer über UEFI und Windows-Setup über UEFI sowie BIOS direkt vom schreibgeschützt durchgereichten Stick gestartet. Der Windows-Start am eigenen PC wurde zusätzlich vom Nutzer bestätigt. Eine vollständige Windows-Installation wurde dabei nicht durchgeführt.
