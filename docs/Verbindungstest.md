# Verbindungstest zu zweit

Wir testen, ob ihr zu zweit gemeinsam im Haus des Hosts spielen könnt: dieselben Räume, Gegenstände und Schlösser und ein gemeinsames Tagesende.

## Einmal einrichten (Mitspieler)

1. Blue Prince über Steam installieren und einmal normal starten.
2. `BluePrinceMultiplayer.zip` vom Host entpacken (Rechtsklick → Alle extrahieren).
3. `Installieren.bat` doppelklicken. Sie findet das Spiel, lädt MelonLoader 0.7.3 von der offiziellen Seite und installiert den Mod.
4. Das Spiel starten. Der erste Start dauert einige Minuten.

Der Host baut die ZIP-Datei mit `paket-bauen.bat`, sie liegt danach in `dist`.

Beide brauchen dieselbe Mod-Version. Andere Mods bitte vorübergehend entfernen.

## Einstellungen

- **SETTINGS** (alle): **NAME** legt den Namen fest, den andere sehen; leer gilt der Steam-Name. **STREAMER MODE** ersetzt den eigenen Steam-Namen und das eigene Bild bei allen. Name und Bild des Mitspielers bleiben sichtbar, er muss den Modus also selbst einschalten.
- **LOBBY SETTINGS** (nur Host): Schritte voll für jeden oder geteilt, Figuren stoßen aneinander oder nicht, Beitritt nur mit Einladung oder für Freunde, Mitspieler entfernen.

## Test

Beide starten das Spiel über Steam und wählen im Hauptmenü **MULTIPLAYER** (unter PROFILES).

**Host**

1. **HOST** wählen. Die Lobby wird erstellt.
2. **INVITE FRIEND** wählen und den Mitspieler in Steam auswählen.

**Mitspieler**

1. Das Spiel muss schon laufen. Dann die Einladung in Steam annehmen. Der Rest passiert von selbst.
2. Nach etwa 15 Sekunden steht unter dem Menü „Connected to …“ oder was nicht geklappt hat.
3. Hat es nicht geklappt: **COPY REPORT** wählen und das Ergebnis dem Host schicken.

**Gemeinsam spielen**

1. Beide sichern bei beendetem Spiel den Ordner `%USERPROFILE%\AppData\LocalLow\Dogubomb\BLUE PRINCE\storage`. Der Mod soll ihn nicht verändern, es ist aber eine Testversion.
2. Der Host wählt unter **PROFILES** eines der drei Multiplayer-Profile und dann **CONTINUE** oder, bei einem leeren Profil, **NEW GAME**.
3. Der Mitspieler bleibt im Menü und klickt nichts an: Er bekommt eine Kopie des Profils, sein Spiel startet von selbst.
4. Trefft euch in der Eingangshalle. Unten links steht, ob die Verbindung noch besteht (F8 blendet das aus und ein). Mit F9 kann der Host auch im Haus noch einladen.
5. Geht bei jemandem nichts mehr außer dem Mauszeiger, drückt diese Person **F4**. Das schließt eine offene Raumauswahl und gibt die Figur wieder frei. Danach die Tür einfach noch einmal anklicken.

**Profile**

- Die drei Multiplayer-Profile sind von den normalen Profilen getrennt. Sie liegen im Spielordner unter `UserData\BluePrinceMultiplayer-Profile`.
- Wer beitritt, bekommt kein eigenes Profil. Der Fortschritt bleibt beim Host.
- **RETURN** führt zurück zum normalen Hauptmenü mit den normalen Profilen.

**Darauf achten**

| Was | So soll es sein |
|---|---|
| Lobby | beide stehen links mit Bild und Namen; mit Streamer-Modus erscheint nirgends der Steam-Name dieser Person |
| Start | sobald der Host lädt, sieht der Mitspieler einen Ladebildschirm („… is starting the game“, dann „Joining …“), keine Moduswahl |
| Vorspann | der Host wartet mit „Waiting for …“, bis der Mitspieler da ist, höchstens eine Minute. Dann beginnt der Film bei beiden zugleich und springt nicht zurück; überspringt ihn der Host, endet er für beide. Der Mitspieler kann ihn nicht selbst überspringen |
| Figur | steht an der richtigen Stelle, richtiger Name, kein starkes Ruckeln |
| Karte | im Menü und beim Draften: orangefarbener Pfeil mit Namen für den anderen, gestricheltes Feld dort, wo er gerade draftet |
| Geteilte Schritte | nur wenn eingestellt: Beide beginnen den Tag mit der Hälfte |
| Kollision | nur wenn eingestellt: Man läuft nicht durch den anderen hindurch, bleibt aber auch nicht an ihm hängen |
| Handlungen | die Figur hält beim Draften und beim Öffnen der Karte einen Bauplan, greift beim Aufheben nach dem Gegenstand, schwingt an Truhen den Hammer, gräbt mit Schaufel oder Presslufthammer, bricht Wände mit dem Power Hammer auf und arbeitet an der Werkbank |
| Räume | der Raum des anderen steht nach ein bis zwei Sekunden an derselben Stelle, mit offener Tür. Wer selbst gerade auswählt, bekommt ihn danach |
| Zuschauen | während einer auswählt, sieht der andere oben rechts die drei Karten; die Karte unter dem Zeiger ist umrandet |
| Gleiche Tür | während einer auswählt, reagiert die Tür zu diesem Feld beim anderen nicht. Klicken beide gleichzeitig, entscheidet der Host, wer sie behält; beim anderen schließt sie sich, und er kann weiterlaufen |
| Raumvorrat | was der andere gerade zur Auswahl hat, bekommt man nicht angeboten; kein Raum kommt öfter vor als im Spiel allein. Ausnahme: Die allererste Auswahl an Tag 1 ist fest vorgegeben |
| Außenraum | zieht einer den Raum draußen, steht er bei beiden |
| Gegenstände | gleiche Gegenstände an gleicher Stelle; was einer aufhebt, verschwindet beim anderen |
| Truhen | öffnet einer eine Truhe, ist sie bei beiden offen, mit demselben Inhalt |
| Tresore, Schränke, Schließfächer, Ventile, Hebel, Rätselkästen, Graben | bedient einer etwas, bewegt es sich auch beim anderen. Der darf dabei nicht einfrieren und kein Fenster aufgehen sehen. Der Inhalt liegt nur einmal da |
| Fortschritt | was der Mitspieler dauerhaft freischaltet, gilt auch am nächsten Tag |
| Schlösser | dieselben Türen sind verschlossen; was einer aufschließt, ist für beide offen |
| Tagesende | wer zuerst fertig ist und „Save & Continue“ wählt, wartet mit einem Hinweis. Sind beide fertig, lädt zuerst der Host den neuen Tag, dann der Mitspieler |
| Danach | beide wählen im Hauptmenü die normalen Profile: Sie müssen unverändert sein |

Meldungen unten links bitte abschreiben oder ein Bild machen. Bei Fehlern hilft von beiden die Datei `MelonLoader\Latest.log` aus dem Spielordner, bevor das Spiel neu gestartet wird.

**Bekannte Grenzen**

- Schritte (auch geteilte, nach dem Aufteilen), Schlüssel, Edelsteine, Münzen und Inventar hat jeder für sich.
- Klicken beide fast gleichzeitig auf denselben Gegenstand, können ihn beide bekommen.
- Was der andere weit weg bedient, holt das eigene Spiel erst nach, wenn man in die Nähe kommt.
- Nicht abgeglichen werden: Läden, Werkbank, Labor-Experimente, Spielautomaten, Boot und der Raum hinter der Antechamber.
- Ein neues Profil beginnt beim Mitspieler immer im normalen Modus, auch wenn der Host einen anderen wählt.
- Einige Listen im Spielstand (Raumstatistik, Seltenheiten, Tagebuch) führt nur der Host.
- Trennt sich die Verbindung, kann der Mitspieler sich noch umsehen. Nach dem Tagesende landet er im Hauptmenü.

**Wenn die Einladung nicht funktioniert:** Der Host wählt **COPY LOBBY ID** und schickt die Zahl. Der Mitspieler kopiert sie und wählt im Spiel **JOIN** und dann **JOIN LOBBY**.
