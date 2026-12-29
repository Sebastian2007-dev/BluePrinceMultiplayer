# Verbindungstest zu zweit

Wir testen, ob zwei Spiele über Steam direkt Daten austauschen können. Gemeinsam spielen geht damit noch nicht. Der Test läuft komplett im Hauptmenü, es wird kein Spielstand geladen.

## Einmal einrichten (Mitspieler)

1. Blue Prince über Steam installieren und einmal normal starten.
2. [MelonLoader](https://github.com/LavaGang/MelonLoader) 0.7.3 für Blue Prince installieren.
3. Das Spiel starten und warten. Der erste Start mit MelonLoader dauert deutlich länger, danach wieder beenden.
4. Die `BluePrinceMultiplayer.dll` vom Host in den Ordner `Mods` im Spielverzeichnis legen. Zum Spielverzeichnis: in Steam Rechtsklick auf Blue Prince → Verwalten → Lokale Dateien durchsuchen.

Beide brauchen dieselbe Mod-Version. Andere Mods bitte vorübergehend entfernen.

## Test

1. Beide starten das Spiel über Steam und bleiben im Hauptmenü.
2. **Host:** F10 drücken. Die Lobby-ID liegt danach in der Zwischenablage. An den Mitspieler schicken.
3. **Mitspieler:** die ID kopieren (nur die Zahl), ins Spiel wechseln und F11 drücken.
4. Etwa 20 Sekunden warten. In der MelonLoader-Konsole des Mitspielers steht am Ende `Verbindungstest beendet: ERFOLGREICH` oder der Grund für einen Fehler.
5. Der Host beendet mit F10.

Danach bitte beide die Datei `MelonLoader/Latest.log` aus dem Spielverzeichnis aufheben.

## Tasten

| Taste | Funktion |
|---|---|
| F8 | Verbindungstest allein, das Spiel verbindet sich mit sich selbst |
| F9 | Lobby-Test allein |
| F10 | Host starten; bei laufendem Test: beenden |
| F11 | Als Gast beitreten; bei laufendem Test: beenden |
