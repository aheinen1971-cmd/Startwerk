Startwerk 0.7.2

Hintergrundsuche und Updatefenster verwenden jetzt einen gemeinsamen Download. Das gilt auch bei mehreren gleichzeitig gestarteten Startwerk-Prozessen. Eine bereits geladene EXE wird vor der Wiederverwendung erneut mit den signierten Updateangaben verglichen. Jede Installation erhält weiterhin einen eigenen Arbeitsordner.

Unvollständige Update-Dateien werden nach Fehlern oder Abbruch aufgeräumt. Nach einem Programmabbruch werden zurückgebliebene neue Teil-Dateien beim nächsten Start entfernt. Eine regelmäßige Bereinigung läuft alle sechs Stunden und versucht belegte Dateien nach fünf Minuten erneut. Alte unmarkierte Downloadreste werden frühestens nach einem Tag entfernt; fertige unbenutzte Downloads nach sieben Tagen.

Nach erfolgreicher Installation werden überflüssige Update-Dateien entfernt. Die vorherige EXE bleibt 30 Tage als Sicherung erhalten. Sicherungen nach fehlgeschlagenen Installationen, aktive Downloads, noch verwendete Dateien, unbekannte Inhalte und umgeleitete Ordner sind geschützt.

Zusätzlich wurden die enthaltene .NET-Laufzeit und die Kryptografie-Hilfsbibliothek auf den korrigierten Stand 10.0.16 gesetzt.

Geprüft: gleichzeitige Aufrufe innerhalb eines Prozesses und zwischen getrennten Prozessen, Wiederverwendung und Manipulationserkennung, Abbruch, Übertragungsfehler, sichere Bereinigung, Sicherungsfristen und drei echte Dateiaustausch-/Neustart-Durchläufe mit isolierten Testprogrammen. Die Prüfungen sind auch im GitHub-Veröffentlichungsablauf hinterlegt.
