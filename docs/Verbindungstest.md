# Verbindungstest

Zu zweit, zu dritt oder zu viert. Die Anleitung spricht meist von „dem anderen“; mit mehr Spielern gilt dasselbe für alle. Wir testen, ob ihr gemeinsam im Haus des Hosts spielen könnt: dieselben Räume, Gegenstände und Schlösser und ein gemeinsames Tagesende.

## Einmal einrichten (Mitspieler)

1. Blue Prince über Steam installieren und einmal normal starten.
2. `BluePrinceMultiplayer.zip` vom Host entpacken (Rechtsklick → Alle extrahieren).
3. `Installieren.bat` doppelklicken. Sie findet das Spiel, lädt MelonLoader 0.7.3 von der offiziellen Seite und installiert den Mod.
4. Das Spiel starten. Der erste Start dauert einige Minuten.

Der Host baut die ZIP-Datei mit `paket-bauen.bat`, sie liegt danach in `dist`.

Alle brauchen dieselbe Mod-Version. Andere Mods bitte vorübergehend entfernen.

## Einstellungen

- **SETTINGS** (alle): **NAME** legt den Namen fest, den andere sehen; leer gilt der Steam-Name. **STREAMER MODE** ersetzt den eigenen Steam-Namen und das eigene Bild bei allen. Name und Bild des Mitspielers bleiben sichtbar, er muss den Modus also selbst einschalten. **FLOATING NAMES** zeigt Namen über den Figuren immer, nur bei freier Sicht oder gar nicht. **ROOM ACOUSTICS** lässt Töne des anderen durch Türen und Wände und mit dem Hall des Raums klingen.
- **LOBBY SETTINGS** (nur Host): Schritte voll für jeden oder geteilt, Figuren stoßen aneinander oder nicht, Schlüssel, Edelsteine und Gold getrennt oder gemeinsam, Inventar getrennt oder gemeinsam, Gegenstände tauschen (aus, überall, nur im Coat Check, nur im Workshop oder in beiden Räumen), Beitritt nur mit Einladung oder für Freunde, Mitspieler entfernen.
- Zeigt die Maus auf einen Punkt, steht unter dem Menü, was er bewirkt.

## Test

Beide starten das Spiel über Steam und wählen im Hauptmenü **MULTIPLAYER** (unter PROFILES).

**Host**

1. **HOST** wählen. Die Lobby wird erstellt.
2. **INVITE FRIEND** wählen und den Mitspieler in Steam auswählen. Bis zu drei haben Platz, auch einzeln nacheinander.

**Mitspieler**

1. Das Spiel muss schon laufen. Dann **MULTIPLAYER**, **JOIN**, **INVITES** wählen und den Namen des Hosts anklicken. Die Einladung direkt in Steam anzunehmen geht weiterhin.
2. Nach wenigen Sekunden steht unter dem Menü „Connected to …“ oder was nicht geklappt hat.
3. Hat es nicht geklappt: Dem Host sagen, was unter dem Menü steht, und die Datei `UserData\BluePrinceMultiplayer.log` aus dem Spielordner schicken.

**Gemeinsam spielen**

1. Beide sichern bei beendetem Spiel den Ordner `%USERPROFILE%\AppData\LocalLow\Dogubomb\BLUE PRINCE\storage`. Der Mod soll ihn nicht verändern, es ist aber eine Testversion.
2. Der Host wählt unter **PROFILES** eines der drei Multiplayer-Profile und dann **CONTINUE** oder, bei einem leeren Profil, **NEW GAME**.
3. Der Mitspieler bleibt im Menü und klickt nichts an: Er bekommt eine Kopie des Profils, sein Spiel startet von selbst.
4. Trefft euch in der Eingangshalle. Unten links erscheinen die Meldungen des Mods, zum Beispiel wenn die Verbindung abbricht. Mit **T** öffnet ihr dort den Chat, Enter schickt ab, Escape schließt. Die Taste lässt sich unter **MULTIPLAYER**, **SETTINGS**, **CHAT KEY** ändern; F8 blendet den Chat aus und ein. Mit F9 kann der Host auch im Haus noch einladen.
5. Mit **6** winkst du dem anderen zu, mit **7** zeigst du auf das, was du ansiehst, **8** ist Daumen hoch und **9** heißt „komm her“. Im Chat gehen auch `/wave`, `/point`, `/yes` und `/come`. Der andere sieht es an deiner Figur.
6. Geht bei jemandem nichts mehr außer dem Mauszeiger, drückt diese Person **F4**. Das schließt eine offene Raumauswahl und gibt die Figur wieder frei. Danach die Tür einfach noch einmal anklicken.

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
| Karte | im Menü und beim Draften: ein Pfeil mit Namen je Mitspieler in dessen Farbe, gestricheltes Feld dort, wo er gerade draftet, darin der Raum, auf den er zeigt. Baut er ihn, während man die Karte offen hat, bleibt sie offen und schließt ganz normal |
| Geteilte Schritte | nur wenn eingestellt: Beide beginnen den Tag mit der Hälfte |
| Kollision | nur wenn eingestellt: Man läuft nicht durch den anderen hindurch, bleibt aber auch nicht an ihm hängen |
| Zu dritt oder viert | jeder hat eine eigene Farbe, auch im Chat. Alle dürfen gleichzeitig an verschiedenen Türen draften, oben in der Mitte steht je eine Zeile. Mit Stimmen und Figuren aller darf es nicht spürbar langsamer werden |
| Jemand geht oder kommt dazu | die anderen spielen ohne Pause weiter, seine Figur und seine gesperrte Tür verschwinden. Kommt er wieder, steigt er in den laufenden Tag ein |
| Figur aus der Nähe | verschwindet nie. Ohne Kollision wird sie ab knapp einem Meter immer durchsichtiger, bis mitten in ihr nur ein Hauch bleibt; mit Kollision nur, wenn man in ihr steckt |
| Sequenzen | im Vorspann und bei der Fahrt zum Anwesen sind keine Mitspieler zu sehen |
| Tauschen | nur wenn eingestellt: Beide stehen höchstens 4 m auseinander, gegebenenfalls im richtigen Raum. Den anderen ansehen, bis der Zeiger zur Hand wird und „Trade“ unter dem Namen steht, dann anklicken: Es öffnet sich ein Zettel wie an der Garderobe. Dort wählt man den Gegenstand; der andere klickt seinerseits auf die Figur und nimmt an oder lehnt ab. Escape oder das Exit-Schild schließt den Zettel. Ein Angebot gilt eine Minute. Der Gegenstand ist danach nur beim anderen |
| Gemeinsames Inventar | nur wenn eingestellt: Was einer aufhebt, haben beide; was einer verbraucht, ist bei beiden weg. Getrennt bleiben Sanctum Keys, Key 46, Upgrade Disks, Microchips, Stoppuhr und Cursed Effigy |
| Gemeinsame Schlüssel, Edelsteine und Gold | nur wenn eingestellt: Oben rechts stehen bei beiden dieselben Zahlen. Findet, kauft oder verbraucht einer etwas, ändert sich die Zahl gleich darauf auch beim anderen, genau einmal |
| Läden | Commissary, Kitchen, Showroom, Armory und Locksmith bieten beiden dasselbe an. In der Kitchen kauft jeder für sich, in den anderen Läden gilt: Was einer kauft, ist auch beim anderen ausverkauft, sogar wenn er gerade im selben Laden steht. Dort steht dann teils „Owned“, obwohl es der andere hat |
| Chat | Host und Mitspieler haben verschiedene Farben, auch über den Figuren. Nachrichten kommen beim anderen an, auch bei offener Karte und beim Draften. Beim Tippen bewegen sich weder die eigene Figur noch der Blick |
| Handlungen | die Figur überlegt beim Draften mit der Hand am Kinn, hält beim Öffnen der Karte einen Bauplan, läuft an Computer und Teleskop heran, tippt dort oder schaut hindurch, streichelt Tiere, greift beim Aufheben nach dem Gegenstand, schwingt an Truhen den Hammer, gräbt mit Schaufel oder Presslufthammer genau an der Grabstelle, bricht Wände mit dem Power Hammer auf und arbeitet an der Werkbank |
| Räume | der Raum des anderen steht nach ein bis zwei Sekunden an derselben Stelle, mit offener Tür. Wer selbst gerade auswählt, sieht ihn schon auf der Karte und bekommt ihn danach |
| Zuschauen | während einer auswählt, steht beim anderen oben in der Mitte, wer draftet und auf welchen Raum er zeigt. Der Raum liegt auch auf der Karte |
| Gleiche Tür | während einer auswählt, reagiert die Tür zu diesem Feld beim anderen nicht. Klicken beide gleichzeitig, entscheidet der Host, wer sie behält; beim anderen schließt sie sich, und er kann weiterlaufen |
| Raumvorrat | was der andere gerade zur Auswahl hat, bekommt man nicht angeboten; kein Raum kommt öfter vor als im Spiel allein. Ausnahme: Die allererste Auswahl an Tag 1 ist fest vorgegeben |
| Außenraum | zieht einer den Raum draußen, steht er bei beiden und auf beiden Karten |
| Gegenstände | gleiche Gegenstände an gleicher Stelle; was einer aufhebt, verschwindet beim anderen |
| Truhen | öffnet einer eine Truhe, ist sie bei beiden offen, mit demselben Inhalt |
| Tresore, Schränke, Schließfächer, Ventile, Hebel, Rätselkästen, Graben | bedient einer etwas, bewegt es sich auch beim anderen. Der darf dabei nicht einfrieren und kein Fenster aufgehen sehen. Der Inhalt liegt nur einmal da |
| Gegenstände und Schlüssel benutzen | setzt einer einen Mikrochip oder Hebel ein, gießt er, nutzt er die Schatzkarte oder öffnet er mit einem Schlüssel ein Schließfach, eine Truhe oder eine Sanctum-Tür, geschieht es bei beiden. Verbraucht wird nur sein eigener Gegenstand |
| Room 8 | jeder trägt seine eigene Statue. Nimmt einer eine weg, fehlt sie beim anderen, stellt er sie auf einen Sockel, steht sie dort bei beiden. Gelöst wird es zusammen |
| Great Hall | Zwischenwände und Seite des Hebels sind bei beiden gleich |
| Gift Shop | was einer kauft, steht danach bei beiden im passenden Raum |
| Dartscheibe und Parlor | beide haben dasselbe Rätsel. Löst es einer, ist es bei beiden gelöst, die Belohnung liegt nur einmal da |
| Computer | auf dem Bildschirm im Raum sieht man, was der andere dort gerade liest und tippt |
| Teleskop | solange einer hindurchschaut, kann der andere es nicht verstellen |
| Experimente | startet einer im Labor ein Experiment, läuft es für beide, und keiner kann ein zweites beginnen. Im Chat steht, welches es ist. Erfolge, Pause und Wirkungen auf das Haus gelten für beide; Schritte, Schlüssel und Ähnliches bekommt, wer die Bedingung erfüllt |
| Geräusche | was der andere bedient, hört man nur in seiner Nähe |
| Rätsel aus der Nähe | die Figur des anderen verschwindet, solange sie einem dabei die Sicht versperrt |
| Fortschritt | was der Mitspieler dauerhaft freischaltet, gilt auch am nächsten Tag |
| Schlösser | dieselben Türen sind verschlossen oder Sicherheitstüren; was einer aufschließt, ist für beide offen. Ob eine Tür verschlossen ist, entscheidet sich wie im Spiel beim ersten Anklicken, dann für beide |
| Sicherheitszentrale | Schlüsselkartensystem, Sicherheitsstufe und Offline-Modus sind bei beiden gleich, die „Estate Inventory“ zeigt dieselben Zahlen |
| Strom | fällt im Darkroom das Licht aus oder legt einer einen Schalter um, gilt das für beide |
| Pump Room | verändert einer einen Wasserstand, sinkt oder steigt das Wasser bei beiden: im Brunnen vor dem Haus samt Treppe, im Pool, im Aquarium und an den Anzeigen |
| Alzara | die Vorhersage gibt es einmal am Tag für beide. Wer beim Bezahlen des anderen mit im Raum steht, sieht den Film mit, ohne selbst zu bezahlen |
| Katze | sitzt eine im Haus, dann bei beiden im selben Raum |
| Seltenheiten | im Conservatory oder mit dem Schraubenschlüssel verschobene Seltenheiten gelten für beide |
| Observatory | jedes Sternbild wirkt nur einmal am Tag, gleich wer es anklickt |
| Drafting Studio | hat einer einen Raum gewählt, kann der andere nicht mehr wählen; der Raum kommt bei beiden in den Vorrat |
| Dining Room | erreicht einer Reihe 8, steht das Essen für beide bereit, und jeder kann es essen |
| Foundation | lässt einer den Aufzug herunter, steht er bei beiden unten. Stehen beide darin, fahren beide mit. Sonst folgt der Aufzug beim anderen, sobald der weit genug weg ist |
| Boiler Room | der Aufzug fährt bei beiden, und wer darin steht, fährt mit |
| Lore und Schiebeblöcke | schiebt einer die Lore oder einen Block im Basement, bewegt er sich beim anderen mit. Solange er schiebt, kann der andere ihn nicht greifen |
| Gear Room | die Brücke steht bei beiden gleich. Steht jemand darauf, lässt sie sich nicht drehen („… is standing on the bridge“) |
| Boot | steigt einer ein, während der andere in der Nähe ist, wartet das Boot bis zu 20 Sekunden auf ihn. Danach fahren beide zusammen. Fährt einer allein, sieht der andere das Boot fahren. Wer am leeren Steg etwa 6 Sekunden wartet, bekommt es zurück |
| Casino | an jedem Automaten und am Roulette spielt immer nur einer, der andere sieht Hebel, Walzen und Rad. Die Drehungen am Roulette zählen zusammen, gewonnen wird nur beim Spielenden |
| Closed Exhibit | löst einer den Alarm aus, fällt das Gitter bei beiden |
| Einmalige Räume | hat der andere die Karte vor sich, wird sie einem nicht angeboten. Baut er einen Raum, der gerade auch vor einem liegt, lässt sich diese Karte nicht mehr wählen („… just built the …“) |
| Experiment | der grüne Zettel hängt bei beiden am Hausplan, gleich wer es startet |
| Außenraum | zieht einer den Raum draußen, liegt die Karte, auf die er zeigt, beim anderen im gestrichelten Feld auf dem Hausplan |
| Beide draften | wird einer fertig, bleibt die Raumauswahl des anderen offen, auch wenn beide denselben Raum vor sich haben. Der Raum des Schnelleren erscheint, sobald der andere gewählt hat |
| Raumklang | am besten mit Kopfhörern: Die Schritte des anderen klingen nach seinem Boden. Durch eine offene Tür kommen sie aus der Tür, hinter einer Wand sind sie leise und dumpf. Türen, die er öffnet, und kurze Töne dessen, was er bedient, ebenso. Zu laut, zu leise oder falsche Richtung bitte merken. Abschalten: SETTINGS, ROOM ACOUSTICS |
| Voice-Chat einschalten | beide unter MULTIPLAYER, SETTINGS, VOICE CHAT, zum Beispiel PUSH TO TALK, oder im Chat `/voice push`. Solange der andere ihn nicht eingeschaltet hat, bleibt das eigene Mikrofon zu, und im Chat steht ein Hinweis. Discord dabei auflegen |
| Einstellungen im Spiel | **F10** im Haus oder der Knopf oben rechts im Pausenmenü öffnet „Multiplayer settings“: Lautstärke aller Stimmen und jedes Mitspielers bis 400 %, Verstärkung des eigenen Mikrofons von 50 bis 400 %, Mikrofontest mit Pegel, Tasten, Filter, Name, Streamer-Modus, schwebende Namen, Raumklang. Alles wirkt sofort. Die Regeln der Lobby ändert der Host weiter im Hauptmenü |
| Sprechen | **V** halten. Unten links leuchtet das Mikrofon, beim anderen erscheint der Name. Bitte merken: fehlende erste Silben, Aussetzer, Verzögerung |
| Stimme im Haus | sie kommt von dort, wo der andere steht, aus der offenen Tür oder dumpf durch die Wand, und hallt wie sein Raum. In der Lobby und am Tagesende klingt sie direkt. Stellt der Host VOICE CHAT auf EVERYWHERE, ist sie überall gut zu hören |
| Echo | einer spielt über Lautsprecher mit lauter Musik: Der andere darf sich selbst nicht hören. Reden beide gleichzeitig, bleiben beide verständlich |
| Headset | während des Sprechens abziehen und wieder anstecken: kein Absturz, danach geht es weiter |
| Lange Sitzung | nach einer Stunde darf die Stimme nicht später ankommen als am Anfang |
| Vestibule | solange jemand darin steht, schließen die Türen nicht neu |
| Antechamber | jeder Hebel öffnet oder schließt seine Seite für beide, im Chat steht, welche. Öffnet sich eine Seite, sehen beide die Kamerafahrt; wer gerade einen Raum auswählt oder an einem Rätsel sitzt, sieht sie danach |
| Raum 46, erstes Mal | der Hebel (Throne Room oder Inner Sanctum) schaltet die Tür nur frei. Sie öffnet sich erst, wenn beide in der Antechamber stehen. Dabei schließen sich die anderen Türen, und wer doch hinausgerät, steht gleich wieder im Raum. Dass sie freigeschaltet ist, steht im Chat. Wartet einer schon dort, steht das bei beiden oben in der Mitte |
| Raum 46 und Zuschauen | wer für heute fertig ist und zuschaut, muss nicht in der Antechamber sein: Dann genügt es, wenn der andere dort steht |
| Schluss | öffnet einer die Tür mit der 46, sehen beide den Schlussfilm, auch wer nur zuschaut. Jeder kann ihn für sich überspringen. Danach endet der Tag bei beiden wie gewohnt |
| Raum 46 danach | der Hebel öffnet die Wand sofort, und wer die Tür öffnet, öffnet sie für beide |
| Call it a Day | wer es wählt oder keine Schritte mehr hat, während der andere noch spielt, schaut ihm von hinten zu („Watching …“) und kann sich mit der Maus umsehen. Spielen noch mehrere, wechselt ein Klick zum nächsten. Oben links stehen dabei die Schritte des anderen, die Karte lässt sich öffnen (am Ende des Tages schließt sie sich von selbst), ein Mauszeiger ist nicht zu sehen. Beim anderen verschwindet die Figur, im Chat steht eine Meldung. Der Tag endet, sobald alle fertig sind |
| Verbindung weg beim Zuschauen | mit übrigen Schritten geht der eigene Tag weiter, ohne endet er |
| Tagesende | der Mitspieler sieht „Continue“ und „Quit“ statt „Save & Continue“. Mit „Quit“ kommt er ins Hauptmenü und verlässt die Lobby. Beendet der Host, während der Mitspieler nach „Continue“ wartet, kommt auch dieser ins Hauptmenü und bleibt in der Lobby. Wer zuerst weitermacht, wartet mit einem Hinweis. Sind beide fertig, lädt zuerst der Host den neuen Tag, dann der Mitspieler |
| Danach | beide wählen im Hauptmenü die normalen Profile: Sie müssen unverändert sein |

## Befehle zum Testen

Im Chat, mit **T** oder gleich mit **/**. Das geht auch allein, ohne MULTIPLAYER. **Tab** ergänzt Namen, noch einmal Tab nimmt den nächsten Vorschlag, Pfeil hoch holt frühere Befehle zurück. Groß- und Kleinschreibung und Zeichen sind egal, der Anfang eines Namens genügt, `me` ist man selbst.

| Befehl | Wirkung |
|---|---|
| `/help` | zeigt alle Befehle |
| `/freecam [Spieler]` | durch Wände fliegen, an und aus: Leertaste hoch, Strg runter, Umschalt schneller. Kostet keine Schritte. Außerhalb der Räume sieht man das ganze Haus und das Gelände. Der andere sieht die Figur schweben |
| `/tp <Spieler> <Spieler>` | bringt den ersten zum zweiten. `/tp <Spieler>` bringt einen selbst hin; statt eines Ziels geht auch ein Raum im Haus oder `x y z` |
| `/give <Spieler> <Gegenstand> [Anzahl]` | gibt einen Gegenstand oder `keys`, `gems`, `gold`, `steps`, `dice` |
| `/take <Spieler> <Gegenstand> [Anzahl]` | nimmt ihn wieder weg |
| `/room <Raum> [0, 90, 180, 270]` | baut den Raum in Blickrichtung neben den, in dem man steht, passend gedreht. Tomb, Shrine und die anderen Außenräume kommen nach draußen |
| `/items [Text]`, `/rooms [Text]` | suchen die Namen |
| `/pos` | eigene Position |
| `/unstuck [Spieler]` | wie F4 |
| `/voice push`, `open`, `listen`, `off` | Voice-Chat mit Sprechtaste, mit offenem Mikrofon, nur zuhören oder aus. `/voice 120` stellt die Lautstärke der anderen auf 120 % (bis 400), `/voice mic 200` verstärkt das eigene Mikrofon |
| `/op <Spieler>`, `/deop <Spieler>` | erlaubt dem anderen für diese Sitzung Befehle oder nimmt es zurück. Sonst darf nur der Host |

Was ein Befehl ändert, gehört zum laufenden Spiel und wird am Ende des Tages mitgespeichert. Zum Ausprobieren also ein eigenes Profil nehmen.

Meldungen unten links bitte abschreiben oder ein Bild machen. Bei Fehlern hilft von beiden die Datei `UserData\BluePrinceMultiplayer.log` aus dem Spielordner, bevor das Spiel neu gestartet wird.

**Bekannte Grenzen**

- Drei und vier Spieler sind nur auf einem Rechner mit nachgestellten Mitspielern geprüft. Geht der Host, ist das Spiel für alle zu Ende.
- Die Befehle sind nur auf einem Rechner geprüft, die Seite des anderen mit nachgestellten Nachrichten.
- Nur auf einem Rechner ausgelöst und mit nachgestelltem Mitspieler abgespielt, noch nicht zu zweit gesehen: Truhen in Reservoir und Treasure Trove, Tresor im Bomb Shelter, Diaprojektor im Classroom, Schachrätsel, Pakete im Mail Room, Chapel, Fluch im Schrein, Gießen, Katzennapf, Keller- und Tunneltüren.
- Nehmen beide in Room 8 fast gleichzeitig dieselbe Statue, haben sie beide.
- Schritte (auch geteilte, nach dem Aufteilen) hat jeder für sich, Schlüssel, Edelsteine, Gold und Inventar nur, wenn sie nicht geteilt werden.
- Kaufen beide fast gleichzeitig dieselbe Ware, können sie beide bekommen.
- Klicken beide fast gleichzeitig auf denselben Gegenstand, können ihn beide bekommen.
- Was der andere weit weg bedient, holt das eigene Spiel erst nach, wenn man in die Nähe kommt.
- Steht einer in der Foundation, aber nicht im Aufzug, folgt der Aufzug bei ihm erst, wenn er sich entfernt.
- Ziehen beide im selben Augenblick denselben einmaligen Raum und wählen ihn auch gleichzeitig, kann er doppelt gebaut werden.
- Tauschangebote im Trading Post und die Werkbank richten sich nach dem eigenen Inventar, jeder nutzt sie für sich.
- Bricht die Verbindung ab, nachdem der Hebel zu Raum 46 gezogen wurde, öffnet sich die Tür nach 10 Sekunden für jeden allein.
- Im Dare Mode schließen sich die anderen Türen der Antechamber nicht, weil die Tür zu Raum 46 dort verschlossen bleiben kann.
- Ein neues Profil beginnt beim Mitspieler immer im normalen Modus, auch wenn der Host einen anderen wählt.
- Einige Listen im Spielstand (Raumstatistik, Seltenheiten, Tagebuch) führt nur der Host.
- Trennt sich die Verbindung, kann der Mitspieler sich noch umsehen. Nach dem Tagesende landet er im Hauptmenü.

**Wenn die Einladung nicht funktioniert:** Der Host wählt **COPY LOBBY ID** und schickt die Zahl. Der Mitspieler wählt im Spiel **JOIN**, **LOBBY ID**, tippt sie ein oder fügt sie mit Strg+V ein und drückt die Eingabetaste.
