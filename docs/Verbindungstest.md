# Verbindungstest zu zweit

Wir testen, ob sich zwei Spiele über Steam verbinden und ob ihr euch im Anwesen als Figur seht. Räume, Gegenstände und Fortschritt sind noch nicht gemeinsam: Jeder spielt seinen eigenen Spielstand, und der andere kann durch Wände laufen, wenn seine Räume anders liegen.

## Einmal einrichten (Mitspieler)

1. Blue Prince über Steam installieren und einmal normal starten.
2. `BluePrinceMultiplayer.zip` vom Host entpacken (Rechtsklick → Alle extrahieren).
3. `Installieren.bat` doppelklicken. Sie findet das Spiel, lädt MelonLoader 0.7.3 von der offiziellen Seite und installiert den Mod.
4. Das Spiel starten. Der erste Start dauert einige Minuten.

Der Host baut die ZIP-Datei mit `paket-bauen.bat`, sie liegt danach in `dist`.

Beide brauchen dieselbe Mod-Version. Andere Mods bitte vorübergehend entfernen.

## Test

Beide starten das Spiel über Steam und warten auf das Hauptmenü. Rechts oben erscheint das Fenster „Blue Prince Multiplayer“. F8 blendet es ein und aus.

**Host**

1. „Lobby erstellen“ anklicken.
2. „Freund über Steam einladen“ anklicken und den Mitspieler auswählen.

**Mitspieler**

1. Das Spiel muss schon laufen. Dann die Einladung in Steam annehmen. Der Rest passiert von selbst.
2. Nach etwa 15 Sekunden steht im Fenster „Verbunden mit …“ oder was nicht geklappt hat.
3. „Ergebnis kopieren“ anklicken und dem Host schicken.

**Danach beide**

1. Vorher den Spielstand sichern, dann im Hauptmenü auf „Continue“ klicken.
2. In der Eingangshalle aufeinander warten. Unten links steht, ob die Verbindung noch besteht.
3. Herumlaufen und darauf achten: Steht die Figur an der richtigen Stelle? Ruckelt sie? Stimmt der Name?

**Wenn die Einladung nicht funktioniert:** Der Host klickt „Lobby-ID kopieren“ und schickt die Zahl. Der Mitspieler kopiert sie und klickt im Spiel „Beitreten“.
