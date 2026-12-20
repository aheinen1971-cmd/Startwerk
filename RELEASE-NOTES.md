Startwerk 0.8.0

- Unter „Multi-Boot erstellen“ kannst du Windows und Linux Mint für UEFI x64 auf einem Stick kombinieren. Startwerk übernimmt die EFI-Dateien aus den Original-ISOs und teilt große Windows-Installationsdateien für FAT32 auf.
- Im Startmenü ist der Mint-Kompatibilitätsmodus vorausgewählt. Bestätige mit Eingabe. In virtuellen Tests erreichte Mint 22 damit den Desktop mit und ohne Secure Boot. Windows 11 erreichte mit Secure Boot die Sprachauswahl. Der normale Mint-Eintrag blieb in der Testumgebung hängen. Auf echter Hardware hängt der Start unter anderem von den hinterlegten Schlüsseln ab.
- Für BIOS und weitere ISO-Kombinationen steht das Ventoy-Profil zur Verfügung. Secure Boot kann Ventoy blockieren. Bestehende Sticks bleiben beim Programmupdate unverändert. Um das neue UEFI-Profil zu verwenden, erstelle das Abbild neu und sichere deine Daten vor dem Schreiben auf USB.
- Mit dem virtuellen Starttest kannst du Abbilder und USB-Kopien in QEMU prüfen. Die PC-Prüfung schlägt passende Windows-Starteinstellungen vor.
