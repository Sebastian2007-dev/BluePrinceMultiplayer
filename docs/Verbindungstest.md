# Verbindungstest zu zweit

Wir testen, ob ihr zu zweit gemeinsam im Haus des Hosts spielen könnt: dieselben Räume, Gegenstände und Schlösser und ein gemeinsames Tagesende.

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

**Gemeinsam spielen**

1. Beide sichern bei beendetem Spiel den Ordner `%USERPROFILE%\AppData\LocalLow\Dogubomb\BLUE PRINCE\storage`. Beim Host ist das wichtig, denn er spielt in seinem echten Spielstand.
2. Der Host klickt im Hauptmenü auf „Continue“. Der Mitspieler bleibt im Hauptmenü und klickt nichts an: Er bekommt eine Kopie des Spielstands, sein Spiel startet von selbst.
3. Trefft euch in der Eingangshalle. Unten links steht, ob die Verbindung noch besteht.

**Darauf achten**

| Was | So soll es sein |
|---|---|
| Figur | steht an der richtigen Stelle, richtiger Name, kein starkes Ruckeln |
| Räume | der Raum des anderen steht nach ein bis zwei Sekunden an derselben Stelle, mit offener Tür. Wer selbst gerade auswählt, bekommt ihn danach |
| Gleiche Tür | während einer auswählt, reagiert die Tür zu diesem Feld beim anderen nicht |
| Gegenstände | gleiche Gegenstände an gleicher Stelle; was einer aufhebt, verschwindet beim anderen |
| Truhen | öffnet einer eine Truhe, ist sie bei beiden offen, mit demselben Inhalt |
| Schlösser | dieselben Türen sind verschlossen; was einer aufschließt, ist für beide offen |
| Tagesende | wer zuerst fertig ist und „Save & Continue“ wählt, wartet mit einem Hinweis. Sind beide fertig, lädt zuerst der Host den neuen Tag, dann der Mitspieler |
| Danach | der Mitspieler beendet die Verbindung und lädt seinen eigenen Spielstand: Er muss unverändert sein |

Meldungen unten links bitte abschreiben oder ein Bild machen. Bei Fehlern hilft von beiden die Datei `MelonLoader\Latest.log` aus dem Spielordner, bevor das Spiel neu gestartet wird.

**Bekannte Grenzen**

- Schritte, Schlüssel, Edelsteine, Münzen und Inventar hat jeder für sich.
- Klicken beide fast gleichzeitig auf dieselbe Tür oder denselben Gegenstand, können sich die Häuser unterscheiden oder beide bekommen ihn.
- Beide ziehen aus ihrem eigenen Vorrat, ein Raum kann also doppelt vorkommen.
- Nicht abgeglichen werden: Sicherheitstüren, Tresore, Schränke, Erdhaufen beim Graben, Hebel und Rätsel, Außenräume.
- In den Spielstand kommt nur, was beim Host passiert. Was der Mitspieler allein löst oder findet, zählt am nächsten Tag nicht.
- Trennt sich die Verbindung, kann der Mitspieler sich noch umsehen. Nach dem Tagesende landet er im Hauptmenü.

**Wenn die Einladung nicht funktioniert:** Der Host klickt „Lobby-ID kopieren“ und schickt die Zahl. Der Mitspieler kopiert sie und klickt im Spiel „Beitreten“.
