# Verbindungstest zu zweit

Wir testen, ob sich zwei Spiele über Steam verbinden und ob ihr euch im Anwesen als Figur seht und ob beide dasselbe Haus bauen. Gegenstände, Schritte und Fortschritt sind noch getrennt, jeder spielt seinen eigenen Spielstand.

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

1. Vorher den Spielstand sichern: den Ordner `%USERPROFILE%\AppData\LocalLow\Dogubomb\BLUE PRINCE\storage` kopieren. Räume des Mitspielers zählen in deinem Spiel mit und können am Tagesende gespeichert werden. Dann im Hauptmenü auf „Continue“ klicken.
2. In der Eingangshalle aufeinander warten. Unten links steht, ob die Verbindung noch besteht.
3. Herumlaufen und darauf achten: Steht die Figur an der richtigen Stelle? Ruckelt sie? Stimmt der Name?
4. Abwechselnd Räume ziehen. Der Raum soll beim anderen nach ein bis zwei Sekunden an derselben Stelle stehen, mit offener Tür. Wer selbst gerade auswählt, bekommt ihn erst danach.
5. Gleichzeitig verschiedene Türen öffnen, danach dieselbe: Während einer auswählt, soll die Tür zu diesem Feld beim anderen nicht reagieren.
6. Unten links erscheint eine Meldung, falls sich die Häuser unterscheiden. Bitte abschreiben oder ein Bild machen.
7. Beendet den Tag gemeinsam. Beginnt nur der Host einen neuen Tag, passen die Häuser nicht mehr zusammen.

**Bekannte Grenzen:** Schlösser und Gegenstände in den Räumen fallen bei jedem anders aus. Beide ziehen aus ihrem eigenen Vorrat, ein Raum kann also doppelt vorkommen. Außenräume und dauerhaft gebaute Räume wie The Foundation werden nicht abgeglichen.

**Wenn die Einladung nicht funktioniert:** Der Host klickt „Lobby-ID kopieren“ und schickt die Zahl. Der Mitspieler kopiert sie und klickt im Spiel „Beitreten“.
