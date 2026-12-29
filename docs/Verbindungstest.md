# Verbindungstest zu zweit

Wir testen, ob zwei Spiele über Steam Daten austauschen können. Zusammen spielen geht damit noch nicht. Der Test läuft im Hauptmenü, es wird kein Spielstand geladen.

## Einmal einrichten (Mitspieler)

1. Blue Prince über Steam installieren und einmal normal starten.
2. [MelonLoader](https://github.com/LavaGang/MelonLoader) 0.7.3 für Blue Prince installieren.
3. Das Spiel starten und warten. Der erste Start mit MelonLoader dauert deutlich länger. Danach wieder beenden.
4. Die Datei `BluePrinceMultiplayer.dll`, die du vom Host bekommst, in den Ordner `Mods` im Spielverzeichnis legen. Zum Spielverzeichnis: in Steam Rechtsklick auf Blue Prince → Verwalten → Lokale Dateien durchsuchen.

Beide brauchen dieselbe Mod-Version. Andere Mods bitte vorübergehend entfernen.

## Test

Beide starten das Spiel über Steam und warten auf das Hauptmenü. Rechts oben erscheint das Fenster „Blue Prince Multiplayer“. F8 blendet es ein und aus.

**Host**

1. „Lobby erstellen“ anklicken.
2. „Freund über Steam einladen“ anklicken und den Mitspieler auswählen.

**Mitspieler**

1. Das Spiel muss schon laufen. Dann die Einladung in Steam annehmen. Der Rest passiert von selbst.
2. Nach etwa 15 Sekunden steht im Fenster „Geschafft!“ oder was nicht geklappt hat.
3. „Ergebnis kopieren“ anklicken und dem Host schicken.

**Wenn die Einladung nicht funktioniert:** Der Host klickt „Lobby-ID kopieren“ und schickt die Zahl. Der Mitspieler kopiert sie und klickt im Spiel „Beitreten“.
