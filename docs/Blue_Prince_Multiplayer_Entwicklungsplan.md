# Blue Prince Multiplayer – Entwicklungsplan

**Stand:** 29. Dezember 2026  
**Status:** Testversion 0.1.0: gemeinsames Haus auf Grundlage des Host-Spielstands, auf einem Rechner geprüft, Test zu zweit steht aus  
**Bezugsdokument:** Blue_Prince_Multiplayer_Spielkonzept.md

## 1. Ziel und Vorgehen

Ein in das bestehende Blue Prince integrierter Multiplayer-Mod soll mehrere unabhängige Spieler im selben dynamischen Anwesen ermöglichen. Zunächst wird ein stabiler Shared-Mansion-Koop für 2–4 Spieler entwickelt, anschließend bis 8 Spieler getestet. Weitere Spielmodi sollen auf derselben Grundlage entstehen.

Dieser Plan beschreibt Verantwortlichkeiten, Schnittstellen auf konzeptioneller Ebene, Reihenfolge, Risiken und überprüfbare Ergebnisse. Er schreibt absichtlich keine endgültigen Klassen, Ordner, Dateipfade, Bibliotheksversionen, Datenformate oder Methodennamen des Spiels vor. Konkrete Entscheidungen werden auf Grundlage der Analyse und kleiner Prototypen getroffen.

Die grundlegende Reihenfolge lautet: technische Machbarkeit → Netzwerk → zwei sichtbare Spieler → gemeinsame Räume → Interaktionen → vollständiger Tagesablauf → sichere Spielstände → robuste Sitzungsverwaltung → UI und Veröffentlichung → weitere Modi.

Ein Phasenabschluss ist ein überprüfbares Ergebnis, nicht nur vorhandener Code. Erkenntnisse aus frühen Tests können die Reihenfolge oder Aufteilung einzelner Aufgaben verändern.

## 2. Bekannte technische Ausgangslage

### Öffentlich belegte Hinweise

- Blue Prince verwendet Unity; die Steam-App-ID ist **1569580**. [1]
- In der bestehenden Blue-Prince-Modding-Community werden BepInEx IL2CPP und MelonLoader angeboten; es gibt bereits weitere in das Spiel integrierte Mods. [2][3]
- **Entscheidung (29.12.2026): Wir verwenden MelonLoader.** BepInEx wird nicht weiter verfolgt. [8]
- Steam unterstützt Matchmaking-Lobbys, Freundeseinladungen, P2P-Sockets und Relay-Verbindungen. Die Steam-Lobby-API unterstützt bis zu 250 Benutzer. [4][5][6]
- Steamworks.NET stellt einen C#-Wrapper für die native Steamworks-API bereit. [7]

### Lokale Befunde (29.12.2026)

Ermittelt durch Lesen der Installation, der von MelonLoader erzeugten Interop-Assemblies und eines älteren Dumps der PlayMaker-Variablen.

| Thema | Befund |
|---|---|
| Spielversion | 1.1.10.29, Steam-Build 25386781, Windows x64 |
| Engine | Unity 6000.0.58f2, IL2CPP |
| Loader | MelonLoader 0.7.3 Open-Beta, Laufzeit net6; lädt mit dieser Spielversion bereits andere Mods |
| Steam | Steamworks.NET mit Il2Cpp-Wrapper im Namensraum `Il2CppSteamworks`; das Spiel bindet Steam zusätzlich über das FurySDK (`SteamPlatformSDK`) ein |
| Lobby und P2P | `CreateLobby`, `JoinLobby`, `CreateListenSocketP2P` und `ConnectP2P` sind im Wrapper und in `steam_api64.dll` vorhanden |
| Raumauswahl | C#-Klassen `RoomDraftHelper`, `RoomDraftContext`, `RoomDeck`, `RoomCard`, `RoomDatabase`; `RoomDraftHelper` verweist auf eine PlayMaker-FSM (`MasterPicker`) |
| Spielzustand | Zu großen Teilen PlayMaker-FSMs, u. a. `Global Manager`, `Global Persitent Manager` (Schreibweise des Spiels) und `DAY`; Variablen für Schritte liegen in `Global Manager` und `DAY` |
| Spielerfigur | Mehrere Objekte je Bereich, z. B. `FPS Home/FPSController - Prince`, `FPSController - Underground` |
| Speichern | Easy Save 3 (`ES3`), Spielstand `MtHollyBlueprint.es3` mit Backup, im selben Ordner liegt eine Steam-Auto-Cloud-Datei; FSM `DAY/SAVE SYSTEM` |

Laufzeittest mit Testmod 0.0.1 (29.12.2026, keine weiteren Mods, keine Fehler im Log):

| Prüfung | Ergebnis |
|---|---|
| Steam | vom Spiel initialisiert, angemeldet, App-ID 1569580; der Mod kann den vorhandenen Kontext mitnutzen |
| Szenen | `Initialize` → `Main Menu` → `Mount Holly Estate` |
| Hauptmenü | `Global Manager`, `Global Persitent Manager`, `DAY`, Spielerfigur und `RoomDraftHelper` nicht aktiv |
| Anwesen | alle genannten Objekte sowie `DAY/SAVE SYSTEM` gefunden, FSM-Zustände und Spielerposition lesbar |

Steam-Antworten: Das Spiel nutzt Steamworks.NET mit manuellem Dispatch und ruft alle Callbacks und Call-Results selbst ab. Der Mod ruft deshalb weder `Init`, `Shutdown` noch `RunCallbacks` auf und fragt Ergebnisse nicht selbst ab, sondern meldet sich beim `CallbackDispatcher` des Spiels an.

Lobby-Test mit Testmod 0.0.2 (29.12.2026, ein Steam-Konto, im Hauptmenü):

| Prüfung | Ergebnis |
|---|---|
| Private Lobby erstellen | erfolgreich unter App-ID 1569580, Antwort nach rund 0,3 s über den `CallbackDispatcher` des Spiels |
| Lobby lesen | 1 von 4 Mitgliedern, eigener Account ist Besitzer, gesetzte Mod-Version korrekt zurückgelesen |
| Lobby verlassen | ausgeführt, kein Fehler |
| Relay-Netzwerk | verfügbar (`Current`) |

Damit ist noch nicht belegt, dass ein zweites Konto beitreten kann und Daten per P2P bzw. über das Relay fließen.

Verbindungstest mit Testmod 0.0.3 (29.12.2026, ein Rechner, im Hauptmenü):

| Prüfung | Ergebnis |
|---|---|
| Solo: Listen-Socket, Verbindung, Annahme | erfolgreich, Statusereignisse kommen über den `CallbackDispatcher` an |
| Solo: Nachrichten hin und zurück | 50/50 zuverlässig, 50/50 unzuverlässig |
| Host: Lobby und Listen-Socket öffnen und schließen | erfolgreich |
| Gast mit ungültiger Lobby-ID | wird sauber abgewiesen |

Der Solo-Modus läuft lokal im selben Prozess. Er sagt nichts über Relay, NAT, Latenz oder den Beitritt eines zweiten Kontos aus. Ablauf für den Test zu zweit: [Verbindungstest](Verbindungstest.md).

Spielerfigur (29.12.2026, Spieldateien gelesen, Vorschau im Anwesen geprüft):

| Thema | Befund |
|---|---|
| Modell | Simon liegt als 3D-Modell mit Skelett in der Szene `Mount Holly Estate` unter `DAY/Cam Intro 1` |
| Variante 1 | `Simon from Beyond-Unityblend`: 40.044 Punkte (dazu ein gleich großes Umriss-Mesh), 65 Knochen; blieb in der Vorschau in T-Pose |
| Variante 2 | `Simon Carrying luggage_Shot_01_Simon_v02`, aufgeteilt in Körper, Kopf, Haare, Augen und Rucksack; rund 128.600 Punkte, 509 Knochen; sieht rundum gut aus und bewegt sich |
| Animationen | Variante 2: je ein Clip von 10 s für Shot 1 und Shot 2; Variante 1: ein Clip von 24 s; alle ohne Schleife; kein Animationssatz mit Stehen, Gehen und Laufen gefunden |

Die Figur wird zur Laufzeit aus der Installation des Spielers kopiert, der Mod liefert sie nicht mit. **Wahl für den Prototyp: Variante 2.** Stand der Figur:

- **Seit 0.1.1 eigene Bewegungen statt des Intro-Clips** (Stehen, Gehen, Rückwärts, seitlich links und rechts, Rennen), erzeugt mit `tools/animation`, ausgelegt auf 2,3 und 3,5 m/s aus den Spieldaten. In Blender geprüft: Die aufgesetzten Füße rutschen höchstens 0,03 m/s. Im Spiel geprüft (30.12.2026): Größe, Bodenkontakt, Richtung und Tempo stimmen (2,29 und 3,48 m/s).
- Das Modell hat ein Rigify-Skelett mit sauberen Gewichten. Einziger Mangel: Rucksack und Hut hängen an der Wurzel; der Mod hängt sie an den Rücken. Bewegt werden 52 der 509 Knochen.
- Variante 1 hat ein Mixamo-Skelett, der Koffer ist dort aber Teil des Körpers.
- Bis 0.1.0: Der Clip enthält nur etwa 3 s Gehen (zwei langsame Schritte, dabei wird Simon langsamer). Danach bleibt er stehen und stellt den Koffer ab. Die daraus berechnete Geh-Schleife wirkt deshalb kraftlos. Bessere Animationen kommen später.
- Bis 0.1.0: Die Steh-Pose stammt aus dem Teil des Clips, in dem Simon steht und geradeaus schaut.
- Bodenkontakt und Größe ergeben sich aus Sohle und Augenknochen in der Ruhelage. Die Grenzen der Meshes reichen unter die Sohlen, damit schwebte die Figur. Die Augen liegen auf Höhe der Spielkamera (1,68 m), damit alle Spieler gleich groß sind.
- Der Shader hat keine Einstellung für Culling. Damit man die Innenseiten nicht sieht, wird die Figur ausgeblendet, sobald die Kamera in ihr steckt.
- Eine Figur kostete im Freien etwa 2 bis 3 von 43 Bildern/s. Offen ist die Leistung mit bis zu sieben Figuren.

Positionsübertragung mit Testmod 0.0.9 (29.12.2026, ein Rechner, Solo-Modus):

| Thema | Befund |
|---|---|
| Verbindung | wird im Hauptmenü geprüft und bleibt beim Laden des Anwesens bestehen |
| Übertragung | Boden-Position, Blickrichtung und Zeitstempel, 21 Bytes, unzuverlässig, höchstens 20-mal pro Sekunde; bei 30 Bildern/s waren es etwa 15 |
| Anzeige | 0,15 s verzögert und dazwischen interpoliert; ohne Daten verschwindet die Figur nach 3 s |
| Solo-Echo | Figur wiederholt die eigenen Bewegungen 4 s später; 735 von 736 Positionen waren beim letzten Zählen angekommen |
| Spielstand | nach dem Test unverändert |

Test zu zweit mit 0.0.9 (29.12.2026, zwei Steam-Konten): Verbindung direkt statt über das Relay, 100/100 Pings, Antwortzeit im Mittel 17 ms, Steam-Ping 0 ms. Der Host sah den Gast gut zwei Minuten lang im Anwesen, ohne Fehler im Log, etwa 17 Positionen pro Sekunde. Der Ping spricht für dasselbe Heimnetz; Relay, größere Laufzeiten und Paketverluste sind weiter ungeprüft. Solange die Räume nicht synchronisiert sind, passt die Umgebung nur in gemeinsamen Bereichen wie der Eingangshalle.

Raumauswahl und Platzierung, mitgeschrieben mit Testmod 0.0.11 (29.12.2026, eine Tür der Eingangshalle, Den gewählt):

| Schritt | Befund |
|---|---|
| Raster | `GridManager`: 5 × 9 Zellen, Raumgröße 10; Eingangshalle in Zelle 2/0, Vorzimmer (`Antechamber`) in 2/8 |
| Tür anklicken | `RoomDraftHelper.StartRedraft` und `StartDraft`, danach die FSM `MASTER PICKER - OVERRIDE` |
| Drei Räume ziehen | je Platz `RoomDraftContext.PickRoomFromSlot`; ein Aufruf ohne Ergebnis, dann einer mit Raum. Alles im selben Bild |
| Anzeige | dieselben drei Räume, aber in anderer Reihenfolge als gezogen (FSM-Zustand `The Shuffle 2`); vermutlich legt `T Rotator` bzw. `Dead End Rotator` die Drehung fest |
| Platzieren | Raum kommt aus einem Objekt-Pool (`Room Spawn Pools`), nicht über `BP_LoadRoom`; `GridManager.AutoRegisterRoom` meldet zuletzt Raum, Zelle und endgültige Drehung (Den: Zelle 3/0, 180 Grad) |
| Folgen | FSM `PLAN MANAGEMENT` öffnet die Tür, zählt Räume und Kategorien und nimmt den Raum aus dem Vorrat |
| Gegenstände | werden erst danach vom Raum selbst zufällig erzeugt (`_Pickup Items`), müssen also getrennt vom Raum abgeglichen werden |

Der Beobachter (F10 im Anwesen) schreibt nach `UserData\BluePrinceMultiplayer-raeume.log` und greift nicht ein. Nicht beobachtet sind bisher neu gezogene Pläne, Räume mit Edelsteinkosten, verschlossene Türen und Außenräume.

Räume selbst bauen und abgleichen, geprüft mit 0.0.12 im Solo-Modus (29.12.2026, ein Spiel, das über Steam mit sich selbst verbunden ist):

| Thema | Befund |
|---|---|
| Bauen ohne Auswahl | Zielfeld in `GRID DATA` und Plan 1 in `PLAN MANAGEMENT` setzen, dann in den Zustand `Floor Plan 1 ` springen. Das Spiel baut, zählt und öffnet die angrenzende Tür selbst. Lage und Drehung des Den wie bei der normalen Auswahl |
| Zeitpunkt | erst möglich, wenn die FSM `DAY` in `Wait for Reset` steht; vorher geht der Raum verloren |
| Eigene Räume erkennen | über neue Einträge in `GridManager.InstantiatedRoomList`. Der Statistik-Aufruf `RoomStats.RoomDrafted` kam nicht in jedem Lauf |
| Übertragung | zuverlässig: Tagesnummer, Feld, Drehung, Raumname, Kartenbild. Der Host vergibt die Tagesnummer; beim Betreten des Anwesens werden alle Räume des Tages geschickt |
| Eigene Auswahl offen | Räume des Mitspielers warten und entstehen danach, das Auswahlmenü schließt normal |
| Reservierung | Türen zum Feld, für das der andere gerade auswählt, reagieren nicht |
| Konflikt | bereits belegtes Feld bleibt, wie es ist; Meldung unten links |
| Spielstand | nach den Tests unverändert, allerdings wurde kein Tag beendet |

Ungeprüft: der Abgleich zwischen zwei echten Spielen samt Tagesnummer, Tagesende, Kartenanzeige, Außenräume. Gemeinsamer Raumvorrat und Zusage durch den Host folgten mit 0.4.0, siehe unten.

Gemeinsamer Tag, geprüft mit 0.1.0 (29.12.2026). Host und Gast liefen nacheinander auf einem Rechner; die Nachrichten des Hosts wurden aufgezeichnet und dem Gast vorgespielt. Es war also kein Test mit zwei gleichzeitig laufenden Spielen.

| Thema | Befund |
|---|---|
| Spielstand laden | Das Spiel lädt jeden Tag aus dem Zwischenspeicher `ES3File.cachedFiles["MtHollyBlueprint.es3"]`. Wird er ausgetauscht, spielt man im fremden Stand |
| Übertragung | nur der geladene Platz: rund 550 KB, gepackt 47 KB, in Stücken zu 30 KB |
| Schreibschutz für Gäste | Das Ereignis `SAVE` der Speicher-FSM führt direkt zu „gespeichert“. Dateipfade werden zusätzlich umgeleitet, Erfolge übersprungen. Nach zwei Tagen als Gast waren die Speicherdateien bytegleich |
| Rückkehr | Nach dem Trennen ist im Hauptmenü der eigene Stand wieder aktiv, und das Spiel speichert ihn wieder normal |
| Tagesende | Der Zustand `State 3` von `SAVE & CONTINUE` löst das Speichern aus. Der Mod hält ihn an, bis beide fertig sind. Der Gast wartet zusätzlich auf den neuen Stand des Hosts |
| Gegenstände | entstehen über die Aktion `PmtSpawn` im Vorrat `Pickup`. Wer den Raum zieht, würfelt; beim anderen wird das unterdrückt. Für Räume vom Morgen würfelt der Host |
| Truhen | vier Öffnungszustände: aufgeschlossen oder aufgebrochen, am Boden oder erhöht. Den Inhalt würfelt, wer öffnet |
| Schlösser | Variable `LOCKED` der FSM `Door Code`; alle neun Türen des Starttags stimmten überein |

Ungeprüft mit zwei echten Spielern: alles in dieser Tabelle, dazu gleichzeitige Aktionen, Verbindungsabbrüche mitten in der Übertragung und mehrere Tage am Stück.

Raumvorrat, Fortschritt und Interaktionen, geprüft mit 0.4.0 (30.12.2026) auf einem Rechner mit nachgestelltem Mitspieler, als Host und als Gast:

| Thema | Befund |
|---|---|
| Raumvorrat | `RoomDraftHelper.IgnoreRoomFor` hält die Karten des anderen zurück. Das Spiel zählt die Sperre mit jeder Ziehung herunter (`StepIgnoreCount`), deshalb wird sie laufend erneuert. Mit 160 gesperrten Räumen kamen nur die übrigen. Die erste Auswahl an Tag 1 ist fest vorgegeben und ignoriert das. Gebaute Räume nimmt das Spiel in beiden Häusern selbst heraus |
| Zusage | Der Gast fragt beim Host für jedes Feld an und kann währenddessen schon wählen. Bei einer Absage schließt die Auswahl, ebenso wenn eine einmalige Karte inzwischen verbaut ist |
| Außenraum | Zustand `State 10` der FSM `Standalone Door Code` stellt ihn auf. Der Raumname muss genau stimmen, auch in der Schreibweise |
| Fortschritt | 543 Variablen von `Global Persitent Manager`, alle 0,5 s verglichen. Ein Fund des Gasts war nach Speichern und Tageswechsel beim Host noch da. Bei gleichzeitigen Änderungen zählt der Host Zahlen zusammen |
| Interaktionen | Zustände nach einem Ereignis `click` werden aufgezeichnet und beim anderen abgespielt, ohne Kamera, Einfrieren, Fenster und Inventar. Geprüft: Ventil, Tresor, Schließfach, Bankfach, Grabstelle, Mora-Jai-Kasten |
| Inhalt | Wer öffnet, würfelt. Beim anderen wird das Hinlegen unterdrückt |
| Abbruch | Trennt sich die Verbindung mitten in einer Aktion, wird das Objekt wieder frei |

Hänger bei der Raumauswahl und Handlungen der Figur, geprüft mit 0.5.0 (30.12.2026) auf einem Rechner:

| Thema | Befund |
|---|---|
| Hänger | Im Test mit 0.4.0 blieb der Gast rund sechs Minuten in einer Raumauswahl stecken. Nachgestellt ließ es sich einmal: Das Sperren der Karten bis zur Zusage des Hosts griff in die laufende Auswahl ein, danach wartete die Tür (`State Hooper`) auf eine Wahl, die das Spiel schon verworfen hatte. Seit das Sperren weg ist, liefen sieben Auswahlen mit schnellem Klicken ohne Hänger. Ob es derselbe Fehler wie im Test war, ist nicht belegt |
| Absicherung | Wartet eine Tür 3 s ohne offene Auswahl, gibt der Mod sie und den Spieler frei. F4 macht das von Hand in jedem Zustand. Beides schreibt den Zustand in die Protokolle beider Spieler, ebenso eine Auswahl, die länger als 25 s dauert |
| Handlungen | `ActionSync` erkennt sie an offenen Fenstern (Draften, Karte, Werkbank), an Zuständen nach einem eigenen Klick (`DIRT PILE`, `Dig Trigger`, `Trunk Code`, Wände) und am Aufheben. Übertragen wird nur die Nummer der Handlung |
| Werkzeuge | `Prop` übernimmt Mesh und Material der Vorlagen aus dem laufenden Spiel, ohne Spiellogik. Im Repository liegt davon nichts |

Einstellungen, Karte und Start, geprüft mit 0.6.0 (30.12.2026) auf einem Rechner mit nachgestelltem Mitspieler:

| Thema | Befund |
|---|---|
| Name und Streamer-Modus | `LobbySync` überträgt Namen und Streamer-Modus, dazu die Regeln des Hosts. Gilt nur für die eigene Person. Mit echter Steam-Lobby geprüft, der zweite Spieler war nachgestellt |
| Karte | Kopien der Zeichen des Spiels: `Player Icon` (umgefärbt) und `Map Tile N`, das leere gestrichelte Feld. Im Menü ist es abgedunkelt, weil es dort kaum auffiel |
| Kollision | Kapsel auf Ebene 0; Ebene 2 stößt nicht mit dem Spieler zusammen. Beim Vorwärtsschieben um 3 m: 2,93 m ohne Figur, 0,97 m mit Figur in 1,5 m Abstand |
| Start | Neue Phase `Starting`, sobald der Host wirklich lädt; die Moduswahl zählt noch nicht. Der Vorspann bleibt bei 0 s stehen, bis der andere da ist (Host höchstens 60 s, Gast 20 s) |

Gegenstände weitergeben, geprüft mit 0.7.0 (30.12.2026) auf einem Rechner mit nachgestelltem Mitspieler:

| Thema | Befund |
|---|---|
| Inventar | Gegenstand und Symbol stehen in getrennten Listen (`PickedUp`, `Inventory Icons`), zugeordnet über `InventoryGameobjects` und `InventoryIcons`. `Inventory` ändert sie wie die Garderobe des Spiels |
| Tauschen | `TradeSync`: Angebot, Antwort, Übergabe. Der Gegenstand verlässt das eine Inventar, bevor er ins andere kommt |
| Gemeinsames Inventar | `InventoryShare` vergleicht die Liste mit dem letzten Stand und schickt, was dazukam oder fehlt. Verbrauchtes wird gemerkt und kommt nach einer Unterbrechung nicht zurück |
| Durchsichtige Figur | Shader `Bequest Standard (Detail) Transparent (Dusty)` aus dem Spiel (seit 0.8.0 über `_Opacity`, siehe unten). Eine Kopie jedes Teils zeichnet vorher nur die Tiefe, sonst scheinen Zähne und Augen durch |
| Gemeinsame Vorräte | `ResourceShare`: Der Host führt den Bestand. Der Gast meldet die Summe seiner Änderungen und bekommt Bestand und bereits eingerechnete Summe zurück, so zählt nichts doppelt. Der Wert wird direkt gesetzt, eine Änderung um null zeigt ihn nur an und löst keine Geldbeutel oder Zähler aus |
| Angebot der Läden | Wird beim Bauen des Raums gewürfelt: Commissary im Zustand von `ITEMS FOR SALE`, Kitchen in `item 3`, Showroom in `showroom_items_int_A` und `_B`, Armory über die aktiven Gegenstände. `ShopSync` übernimmt das Ergebnis dessen, dem der Raum gehört |
| Verkauftes | Zähler im Kaufmenü (Edelsteine, Schlüssel, Bananen) und Plätze, die beim Öffnen des Menüs mit `disable` gesperrt werden; geschlossene Menüs nehmen keine Ereignisse an. Einmalige Gegenstände laufen über die Liste `PreSpawn`, die beide gleich halten |
| Gift Shop, Bookshop | Hängen am dauerhaften Fortschritt und sind damit schon gleich. Im Spiel nicht einzeln geprüft |

Test zu zweit mit 0.7.0 (30.12.2026, rund neun Minuten): Verbindung, Vorspann, Räume, gemeinsame Edelsteine, Schlüssel und Gold und das gemeinsame Inventar liefen, keine Fehler im Protokoll. Gefunden wurde ein Hänger mit offener Karte.

Folgen daraus, geprüft mit 0.8.0 (30.12.2026) auf einem Rechner mit nachgestelltem Mitspieler:

| Thema | Befund |
|---|---|
| Hänger mit offener Karte | Nach jeder Platzierung schickt `PLAN MANAGEMENT` (Zustand `Map Update Code`) `enable` an `UI OVERLAY CAM/MENU`. Ist die Karte offen, klappt sie zu, ohne den Spieler freizugeben. Nachgestellt; F4 befreit daraus. Beim Raum des Mitspielers bleibt das Signal jetzt aus, beim eigenen Draften kommt es wie bisher |
| Raum unter dem Zeiger | `DraftView` überträgt zusätzlich das Kartenbild (`PLAN1 - MAP`, schon gedreht). `MapMarkers` legt es etwas kleiner in das gestrichelte Feld, `Prop` legt das Bild der Karte auf den Plan in der Hand |
| Durchsichtige Figur | Gleichmäßige Deckkraft über `_Opacity`, von 0,9 m bis 0,4 m Abstand. Jenseits von `_GlassFadeDist2` macht der Shader alles deckend, die Werte stehen deshalb sehr weit weg. Die Tiefenkopie ist nur bis zu 60 % an, sonst stünde die Figur als Umriss in den Spiegelungen auf dem Boden |
| Sequenzen | Figur, Name und Kollision sind aus, solange der Tag nicht läuft oder die Kamera des Spielers aus ist |
| Einladungen | `SteamInvites` merkt sich `LobbyInvite_t` und fragt Steam alle fünf Sekunden, ob es die Lobby noch gibt. Eine tote Lobby verschwand aus der Liste. Eine echte Einladung braucht ein zweites Konto und ist ungeprüft |

Anzeigen für den Endnutzer, geprüft mit 0.9.0 (30.12.2026) auf einem Rechner mit nachgestelltem Mitspieler:

| Thema | Befund |
|---|---|
| Anzeigen | `Hud` zeichnet mit den Schriften des Spiels auf eine eigene Leinwand statt mit OnGUI. Meldungen stehen im Chat, Protokolle ausführlich in `UserData\BluePrinceMultiplayer.log` |
| Ladebildschirm | `Cover` kopiert `LOADING` weit abseits vor eine eigene Kamera. An Ort und Stelle schien beim Gast die Moduswahl durch, und fremde Lampen färbten das Zeichen um |
| Chat | Nachricht 100. Während des Tippens ist die Tastatur in Rewired abgeschaltet, sonst liefe die Figur mit |
| Tauschen | Die Figur ist anklickbar wie ein Gegenstand (`NewCursor` 5). `TradeTicket` ist eine Kopie des Zettels der Garderobe ohne deren FSMs |

Test zu zweit mit 0.9.0 (30.12.2026, drei Tage). Die Funde daraus, behoben und geprüft mit 0.10.0 auf einem Rechner mit nachgestelltem Mitspieler:

| Thema | Befund |
|---|---|
| Leere Closets | `IsPeersContent` suchte über den eigenen Raum hinaus. Da alle Räume an `Room Spawn Pools` hängen, galt jeder neue Raum als Inhalt des Mitspielers, wenn dieser in den Sekunden davor irgendetwas bedient hatte. Die Suche endet jetzt am Raum. Gegenstände, deren Vorlage dem eigenen Spiel noch fehlt, findet `ItemSync` nun ebenfalls |
| Fliegende Figur | Am Tagesende fährt das Spiel Kamera und Spieler nach oben. Übertragen wird jetzt die letzte Stelle im laufenden Tag |
| Call it a Day | `DayEnd` hält `CALL IT A DAY TEXT` in `Slept in Bedroom` und `ZERO STEP ENDING` in `Shelter Check` an, solange der andere spielt, und zeigt ihn über die eigene Kamera von hinten. Sind beide fertig, läuft `ZERO STEP ENDING` mit `Go` weiter |
| Dartscheibe, Parlor | Jedes Spiel würfelt sein eigenes Rätsel. `RoomPuzzles` überträgt das des Ziehenden und jeden gelösten Schritt. Nur der Lösende zählt das Ergebnis |
| Raum beim eigenen Draften | wartet weiter, bis die Auswahl vorbei ist, liegt aber schon auf der Karte |
| Töne | Viele Quellen des Spiels haben keinen Ort. `WorldSync` gibt ihnen für zehn Sekunden einen (bis 14 m) und spielt weiter Entferntes gar nicht ab |
| Computer | Alles mit der Variable `ComputerSystem` betrifft nur den, der davorsitzt |
| `GetSubstring` in der Konsole | Fehler des Spiels: `DartPuzzles` liest nach der letzten Scheibe aus einer leeren Liste. Harmlos; der Ablauf enthält nichts vom Mod, ohne ihn nachgestellt wurde es nicht |

Nachtrag 0.10.1: Beim Fortsetzen eines Profils blieb der Gast im Menü. Nach dem Auslösen von `Continue Click` öffnete sich die eigene Menüseite wieder und schaltete `MAINMENU LAYOUT` samt Continue ab. Nachgestellt und behoben (`DaySync.IsStarting` gilt jetzt, bis das Anwesen lädt). Continue zeigt außerdem den Tag des Multiplayer-Profils.

Test zu zweit mit 0.10.1 (30.12.2026). Die Funde daraus, behoben mit 0.11.0 und geprüft auf einem Rechner mit nachgestelltem Mitspieler:

| Thema | Befund |
|---|---|
| Türschlösser | Türen in Räumen des Mitspielers würfelten beim ersten Anfassen selbst. `LockSync` überspringt das und überträgt zusätzlich, ob eine Tür eine Sicherheitstür ist |
| Strom, Schlüsselkarten, Reihe 8 | `ProgressSync` gleicht jetzt auch `__SYSTEM/Utility`, die Schalter der Sicherheitszentrale am `Global Manager` und `rank8reached` ab. Das Essen steht für beide bereit, gegessen wird einzeln |
| Fremde Bildschirme | Coat Check, Dartscheibe und Kartenleser wurden beim anderen nachgespielt. `WorldSync` lässt diese Teile aus |
| Estate Inventory | Die Seite liest fünf Zähler und die Liste `EstateItems`. `HouseState` setzt die Zähler vor dem Anzeigen auf das, was in beiden Häusern liegt, und streicht, was der andere bei sich trägt |
| Sternbilder, Drafting Studio, Vestibule | `HouseState`: Sternbilder und die Wahl im Studio gelten einmal für beide; das Vestibule verschließt nichts, solange jemand darin steht |
| `GetSubstring` in der Konsole | `GameFixes` kürzt den Ausschnitt auf den vorhandenen Text |
| Zuschauen | Schritte des anderen, Karte, kein Mauszeiger |

`Physics.SphereCastAll` gibt es im Spiel nicht mehr (beim Bauen entfernt), `RaycastAll` schon.

Ungeprüft: Coat Check und Workshop als Tauschort (nur das Verbot außerhalb wurde geprüft), Sicherheitstür mit Karte, Hebel im Keller, Dampfrätsel im Zusammenspiel, Rechenaufwand auf schwachen Rechnern. Nicht abgeglichen werden Tauschangebote im Trading Post, Werkbank, Spielautomaten, Boot sowie Listen im Spielstand (etwa `RoomRecords`, `Rarity Shifts`).

Test zu zweit mit 0.12.0 (31.12.2026). Die Funde daraus, behoben mit 0.13.0 und geprüft auf einem Rechner mit nachgestelltem Mitspieler:

| Fund | Ursache und Lösung |
|---|---|
| Figur startet am Tagesbeginn in der Luft hinter dem Brunnen | gesendet wurde die Kamerafahrt; die Figur erscheint jetzt erst kurz vor der Treppe |
| Hände am Teleskop greifen daneben | Richtung des Rohrs war nach unten gespiegelt; sie kommt jetzt aus Okular und Rohrmitte |
| Chat beim Draften | lässt sich öffnen, Enter wählt dabei keine Karte |
| Wasserstände | `WaterSync`: neun Stände über den Verteiler „The Pump“; nur wer pumpt, rechnet |
| Alzara | `FortuneSync`: eine Vorhersage am Tag, wer dabei steht, sieht sie mit |
| Tresor holt den anderen heran | nachgespielte Objekte dürfen fremde Zustandsautomaten nicht mehr dazu bringen, Kamera und Spieler zu bewegen |
| Figur im Pool | am Beckenrand zählt die Sohle des Spielers statt des Bodens darunter |
| Streicheln durch das Gatter | die Figur bleibt vor Zaun und Wand stehen und beugt sich darüber |
| Roter Fehler `ArrayListIntersect` | wird abgefangen und einmal wiederholt (nicht nachgestellt) |
| Katze | `CatSync`: eine am Tag, bei beiden am selben Ort |
| Verschobene Seltenheiten | `RaritySync`: gemeinsame Tabelle „Rarity Shifts“, danach ordnet das Spiel die Stapel neu |

Test zu zweit mit 0.11.0 (30.12.2026). Die Funde daraus, behoben mit 0.12.0 und geprüft auf einem Rechner mit nachgestelltem Mitspieler:

| Thema | Befund |
|---|---|
| Türschlösser | Es gibt zwei Würfe: einen beim Aufstellen (`The Lock Check`) und ab Reihe 4 einen zweiten beim ersten Anklicken (`Lock Check 2`, `IsDoorLockedAction`). Den zweiten kannte `LockSync` nicht; das Ergebnis geht jetzt an den anderen (Nachricht 31). Flure, Great Hall und Closed Exhibit erkennt das Spiel am zuletzt gezogenen Plan, der beim Mitspieler ein anderer ist; dort entscheidet jetzt der Raum selbst |
| Sicherheitstüren | Sie werden erst getauscht, wenn der Raum sichtbar ist und seine Tür wartet. Räume ohne Sicherheitstür im Modell (etwa Bedroom) haben nie eine |
| Experimente | `ExperimentSync` (Nachricht 65) überträgt Start, Zähler, Pause und die Wirkungen auf das Haus |
| Bildschirme | `ScreenShare` (Nachricht 66) schickt das Bild der Computeranzeige verkleinert und gepackt (unter 2 KB) und legt es beim anderen vor das Glas |
| Computer, Teleskop, Graben | Die Handlung überträgt jetzt ihren Ort. Die Figur läuft hin und greift mit den Händen nach Tastatur oder Boden |
| „Quit“ des Gasts | Die Klickfläche gehörte zum längeren „SAVE & QUIT“, nur die linke Hälfte des kurzen Worts reagierte |
| Host beendet nach „Continue“ | Der wartende Gast kommt ins Hauptmenü |
| Rote Meldungen | `RoomDraftHelper.IsSlotABDeadEnd` stolpert über leere Plätze. `GameFixes` fängt das ab; ausgelöst wurde es im Test nicht |

Ungeprüft: ein vollständig am Computer gestartetes Experiment, Bildschirm im Office, Öffnen der Sicherheitstür mit Karte.

Folgerungen:

- Viele Abläufe lassen sich nicht über einzelne C#-Methoden patchen. Wir brauchen einen Weg, FSM-Zustände und -Variablen zu beobachten und gezielt zu steuern.
- Für die Raumauswahl sind `RoomDraftHelper.StartDraft`, `RedraftSlot` und `RoomDraftContext.PickRoomFromSlot` die ersten Kandidaten zum Beobachten.
- Der Schreibschutz für Gäste deckt `ES3` und die Speicher-FSM ab. Da die Datei nie geändert wird, hat auch der Cloud-Sync nichts zu übertragen.

### Noch nicht bewiesen

Vorhandene Funktionen belegen noch nicht, dass sie im laufenden Spiel für unseren Zweck funktionieren. Insbesondere sind folgende Punkte unbekannt:

- Ob unter der bestehenden App-ID aus einem inoffiziellen Mod die gewünschten Lobby- und Networking-Funktionen inklusive Relay zuverlässig genutzt werden können.
- Welche Spielmethoden und Datenstrukturen sich für Patches eignen.
- Ob die Welt vollständig instanziiert wird oder lokale Sichtbarkeit, Raumstreaming oder Szenenwechsel besondere Anpassungen benötigen.
- Wie stark Spielerposition, Schrittzahl, Inventar, Kamera, Randomness und Interaktionen an eine einzige globale Spielerinstanz gebunden sind.
- Welche sicheren Speichergrenzen das Grundspiel unterstützt.

Diese Fragen werden nicht durch Annahmen beantwortet, sondern bilden die Abnahmekriterien der ersten Phase.

## 3. Architekturprinzipien

### 3.1 Host-autoritatives Sitzungssystem

Der Host spielt selbst mit und verwaltet den gültigen gemeinsamen Spielzustand. Seine Rolle bleibt auch bestehen, wenn er nur noch Zuschauer ist. Mitspieler schicken Aktionen oder Änderungen an den Host und erhalten bestätigte Ergebnisse.

Die Verbindung ist logisch sternförmig: Jeder Teilnehmer kommuniziert mit dem Host. Steam kann den Transport direkt oder über Relay abwickeln. Ein Relay ist dabei kein dedizierter Spielserver, der die Spielregeln ausführt.

Die Clients simulieren und rendern ihre eigene lokale Spielersteuerung und die gemeinsame Welt. Der Host entscheidet über Raumreservierungen, verbindliche Platzierungen, Inventaränderungen, permanente Fortschritte und Tageswechsel.

Der Host ist die Vertrauensinstanz. Diese Architektur schützt gegen viele versehentliche oder absichtlich ungültige Client-Aktionen, liefert aber keinen vollständigen Schutz vor einem manipulierten Host.

### 3.2 Verantwortlichkeiten

| Bereich | Verantwortung |
|---|---|
| Spielintegration | Zugriff auf Spielmechaniken, kontrollierte Hooks, Umleitung von Singleplayer-Annahmen, saubere Deaktivierung im Singleplayer. |
| Sitzung und Lobby | Host und Mitglieder, Lobbyeinstellungen, Rollen, Zulassung, Reconnects, Tagesgrenzen. |
| Transport | Verbindung, Nachrichtenaustausch, Zustandsmeldungen, optionale alternative Netzwerkwege. |
| Protokoll | Versionierung, Nachrichtenarten, Grenzen, Bestätigungen, Fehlerfälle, Serialisierung. |
| Gemeinsamer Zustand | Anwesen, Räume, Türen, Objekte, globale Regeln und relevante Rätselzustände. |
| Spielerzustand | Identität, Position, Blickrichtung, Schritte, Inventar, Effekte, Ready und Zuschauerstatus. |
| Regelsystem | Unterscheidung zwischen gemeinsamen und individuellen Werten, Modusparameter und spätere Siegbedingungen. |
| Persistenz | Host-Profil, sichere Speicherpunkte, optionale Multiplayer-Metadaten, Schutz lokaler Gastprofile. |
| Darstellung und UI | Spielerfiguren, Namensschilder, Lobby, Zuschaueransicht, Status und Fehlermeldungen. |
| Diagnostik und Tests | Logs, Zustandsvergleich, Simulation und reproduzierbare Regressionstests. |

Diese Bereiche sind logische Verantwortlichkeiten; sie müssen nicht jeweils einem Projekt, Ordner oder einer Klasse entsprechen.

### 3.3 Synchronisierung

Nicht jedes Unity-Objekt soll über das Netzwerk repliziert werden. Synchronisiert werden fachliche Zustände und Ereignisse mit stabilen Identitäten.

- Räumen, Türen und relevanten Objektinstanzen wird eine über Rechner hinweg eindeutige Identität zugeordnet. Reine Unity Instance IDs und Speicheradressen sind dafür nicht geeignet.
- Positions- und Blickupdates werden regelmäßig, begrenzt und mit Interpolation übertragen. Veraltete Updates sind entbehrlich.
- Inventaränderungen, Raumauswahl, dauerhafte Weltänderungen, Rollenwechsel und Tageswechsel benötigen zuverlässige, nachvollziehbare Übertragung.
- Anfragen erhalten eindeutige Aktionskennungen, damit wiederholte Übermittlung keine doppelte Ausführung verursacht.
- Bestätigte Zustandsänderungen werden in einer eindeutig nachvollziehbaren Reihenfolge angewendet. Zwischen unabhängigen Übertragungskanälen wird keine automatische globale Reihenfolge vorausgesetzt.
- Ein alter Tageszustand darf nicht auf den neuen Tag angewendet werden. Nachrichten enthalten den nötigen Sitzungs- und Tagesbezug.
- Snapshot und anschließende Änderungen müssen für Beitritt, Reconnect und einen diagnostizierten Desync zusammenpassen. Während der Übertragung eintreffende Änderungen dürfen nicht verloren gehen.
- Ein reproduzierbarer Vergleich der relevanten Zustände hilft beim Auffinden von Abweichungen. Lokale Kamera, Rendering, Animationen und andere nicht autoritative Details werden nicht fälschlich als Desync gewertet.
- Randomness wird dort hostseitig entschieden, wo Ergebnisse mehrere Spieler betreffen. Allein ein gemeinsamer Seed reicht nicht aus, wenn verschiedene Aktionen unterschiedliche Zufallsaufrufe auslösen.

### 3.4 Verbindung und Abstraktion

Steam P2P ist der bevorzugte Weg. Steam-Lobbydaten dienen etwa zum Auffinden der Sitzung, nicht als Ersatz für den eigentlichen Gameplay-Datentransport.

Als Kandidaten dienen Steam Networking Sockets und die Methoden CreateListenSocketP2P / ConnectP2P. Die Verbindung erfolgt über eine Plattformidentität und einen virtuellen Port; dies ist keine vom Benutzer einzurichtende Router-Portweiterleitung. Steam Datagram Relay kann den Verkehr über Valve-Infrastruktur vermitteln. [5][6]

Die Multiplayer-Logik kennt keine zwingend Steam-spezifischen Objekte. Ein schlanker Transportvertrag kapselt Verbindung, Senden, Empfangen, Verbindungszustände und Identitätszuordnung. So können LAN, Direct IP oder ein eigener Relay-Dienst später ergänzt werden.

SteamID64 ist für Steam-Teilnehmer ein geeigneter Identitätsbezug. Die vom Transport bestätigte Identität muss mit der zugelassenen Lobby-Mitgliedschaft abgeglichen werden; eine im Paket behauptete Spieler-ID oder ein Anzeigename genügt nicht.

Die Logik setzt keine feste Zahl an Teilnehmern voraus. Praktische Plattformlimits, Kapazitätsgrenzen, Bandbreite, Speicher und Spielbalance bleiben trotzdem verbindlich.

## 4. Phase 0 – Machbarkeitsanalyse und Prototypen

**Ziel:** Die entscheidenden Unsicherheiten vor großem Implementierungsaufwand klären.

### 4.1 Spielinstallation und Modding

- Unterstützte Spielversion, Engine, Architektur und Abhängigkeiten dokumentieren (erledigt, siehe Abschnitt 2; bei Spielupdates wiederholen).
- MelonLoader ohne andere Mods testen, die Raumauswahl, Glück oder Spieltempo verändern.
- Minimalen Test-Mod erstellen: Laden, Start/Stop, Logging, Zugriff auf nicht kritische Spielobjekte.
- Testprofil und Sicherungen anlegen, Cloud-Sync bei Save-Experimenten bewusst berücksichtigen.
- Methoden-/Ereignislandkarte erstellen: Spielersteuerung, Raumauswahl, Zufallsquellen, Raumaufbau, Türen, Interaktionen, Schritte, Inventar, Tagesbeginn, Tagesende, Save/Load, UI und Plattformintegration.
- Feststellen, welche Hooks lesend beobachten und welche tatsächlich steuernd eingreifen müssen.
- Eigene Original-Spielerfigur oder rechtmäßig nutzbares Modell als Platzhalter einsetzen; keine Originaldateien als Modpaket verteilen.

### 4.2 Steam-Machbarkeitstest (frühester Netzwerkmeilenstein)

Zwei eigene kompatible Spielinstallationen mit unterschiedlichen Steam-Konten und später zwei getrennten Internetanschlüssen dienen als Testumgebung.

- Vorhandenen Steamworks-Kontext, native Bibliothek, App-ID, API-Verfügbarkeit und Callback-Verarbeitung feststellen.
- Eigene SteamID und Verbindungsstatus auslesen.
- Test-Lobby erstellen, beitreten und verlassen.
- Freundeseinladung aus laufendem Spiel prüfen; optional anschließend den Start über eine Einladung aus geschlossenem Spiel testen.
- P2P-Listener öffnen, Verbindung herstellen, Nachrichten in beide Richtungen senden.
- Zuverlässige und unzuverlässige Nachrichten sowie Verbindungszustandsänderungen testen.
- Netzwerkstatus prüfen und Verbindung ohne manuelle Portfreigabe über getrennte Netze nachweisen, möglichst auch hinter strengem NAT/CGNAT. Einen verwendeten Relay-Pfad nach Möglichkeit diagnostisch feststellen.
- Gezielten Disconnect, Reconnect und Host-Abgang testen.
- Sicherstellen, dass vorhandene Steam-Funktionen, Original-Steam-Initialisierung, Achievements und Cloud-Save nicht durch doppelte Initialisierung oder Beenden der Steam-API beschädigt werden.
- Technische Eignung, Verfügbarkeit und Verwendungsbedingungen vor Veröffentlichung klären. Keine fremden App-IDs, Test-App-IDs als Produktionslösung oder unautorisierten Umgehungen verwenden.

**Go/No-Go:** Wenn Steam-Lobbys und P2P im realen Spielkontext funktionieren, wird Steam erster Standardtransport. Wenn nur Teile funktionieren, werden diese einzeln bewertet. Falls Steam-Relay nicht verlässlich verfügbar ist, wird der Netzwerkprototyp mit LAN/Direct IP fortgesetzt und eine eigene oder anderweitig autorisierte NAT-/Relay-Lösung als gesonderte Entscheidung bewertet. Der Anspruch an komfortable Internetverbindungen bleibt bestehen; er darf aber erst nach einem erfolgreichen Nachweis als erfüllt bezeichnet werden.

### 4.3 Drei Spielmechanik-Prototypen

1. **Remote-Avatar:** Einen zweiten sichtbaren Charakter unabhängig von der lokalen Kamera erzeugen, ohne eine zweite komplette Singleplayer-Logik zu starten.
2. **Raum:** Eine konkrete vom Host bestätigte Rauminstanz in einer zweiten laufenden Spielinstanz an derselben Stelle und mit gleichen Verbindungen aufbauen. Zufalls- und Initialisierungsnebenwirkungen dokumentieren.
3. **Spieler/Profil:** Ein Beispiel für individuelle Schritte oder Inventarzustände vom globalen Singleplayer-Zustand trennen und Schreibzugriffe eines Testgasts zuverlässig verhindern.

**Abnahme:** Minimalmod lädt, technische Befunde sind dokumentiert, Steam-Ergebnis ist reproduzierbar bewertet, jeder der drei Prototypen belegt einen realistischen Integrationsweg oder benennt einen Blocker und die nächste Untersuchung. Erst dann endgültige technische Bibliotheken und Integrationsgrenzen wählen.

## 5. Phase 1 – Core, Transport und Protokoll

**Ziel:** Ein verlässlicher Kommunikationskern, zunächst ohne komplexe Spielinteraktionen.

- Transportverträge und Steam-Implementierung bzw. bestätigte Alternative aufbauen.
- Nachrichtenserialisierung mit begrenzten Größen, Typen, Versionsnummern und robustem Fehlerverhalten auswählen.
- Verbindungsschritte definieren: Transportverbindung, verifizierte Identität, Protokoll-/Versionsprüfung, Zulassung, Synchronisierung, spielbereit.
- Sitzungskennung, Tageskennung, eindeutige Aktionskennungen und Verbindungszustände etablieren.
- Reliable-Übertragung für kritische Ereignisse und Unreliable-Übertragung für häufige ersetzbare Bewegungsupdates trennen.
- Snapshot- und Delta-Mechanismus an synthetischen Testdaten entwickeln; fragmentierte/größere Zustandsübertragungen berücksichtigen.
- Nachrichtenverarbeitung sicher mit dem Unity-Hauptthread koordinieren; Empfangsthread darf nicht unkontrolliert Unity-Objekte ändern.
- Testtransport sowie kleine automatisierbare Core-Simulation ermöglichen, ohne das Spiel für jeden Unit-Test starten zu müssen.
- Grenzen gegen fehlerhafte Nachrichten, ungültige Werte, Spam, zu große Pakete, unerlaubte Absender und veraltete Sitzungen einbauen.

**Abnahme:** Zwei Instanzen können sich verbinden, Versionen verhandeln, Testzustände austauschen und sauber trennen. Wiederholte, verspätete oder ungültige Aktionsnachrichten führen weder zu Mehrfachausführung noch Absturz. Synthetische Teilnehmerverwaltung funktioniert auch oberhalb von acht Einträgen.

## 6. Phase 2 – Lobbys, Identitäten und Sitzungsverwaltung

**Ziel:** Ein Host kann eine Multiplayer-Sitzung erstellen, Freunde aufnehmen und verwalten.

- Steam-Lobby mit Mod-Kennung und kompatibilitätsrelevanten Metadaten.
- Private/Freunde-Lobbys und Einladungen; minimaler Join-Weg per Lobby-ID für Tests.
- Konfigurierbare maximale Teilnehmerzahl, dynamische Teilnehmerliste und Behandlung reservierter Teilnehmerplätze.
- Verbindungsidentität als stabilen Schlüssel verwenden. Doppelverbindungen derselben Identität verhindern bzw. bewusst ersetzen.
- Lobby-Mitgliedschaft und echte Spielverbindung getrennt behandeln und beim Handshake abgleichen.
- Rollen und Sitzungszustände vorsehen: Host, aktiver Spieler, ausgeschieden/zugesehen, wartender Zuschauer, getrennt/reserviert, gekickt.
- Host-Kick und Sitzungsende implementieren, zunächst ohne Wiederherstellung komplexer Weltzustände.
- Steam-Lobby-Eigentümerschaft von der eigentlichen Spielautorität trennen: Auch falls die Plattform einen Lobby-Eigentümer wechselt, wird kein neuer Spielhost gewählt.
- Bei Host-Abgang alle Clients verständlich beenden lassen, Lobby und Netzwerkressourcen freigeben.
- Temporäre Debug-Oberfläche zur Nutzung und Analyse entwickeln. Endgültiges UI folgt nach den Hauptmechaniken.

**Abnahme:** Host + mindestens ein Client können eine Lobby erstellen, per Einladung bzw. ID beitreten, Status erkennen und die Lobby fehlerfrei schließen. Doppelte Identitäten, volle Lobbys und inkompatible Versionen werden korrekt behandelt. Host-Abgang startet keine ungewollte Host-Migration.

## 7. Phase 3 – Mehrere unabhängige Spieler

**Ziel:** Zwei Spieler können sich unabhängig in derselben vorhandenen Spielumgebung sehen und bewegen.

- Lokale Spielerinstanz von Remote-Avataren trennen.
- Einheitliche Figuren, sichtbare Namen, Position, Blickrichtung und notwendige Bewegungsanimationen.
- Lokale Kamera und Eingaben bleiben beim jeweiligen Spieler. Kein Remote-Avatar übernimmt die lokale Kamera oder Eingabesysteme.
- Hostseitige Plausibilitätskontrolle für Bewegung, ggf. Korrektur bei Abweichung. Lokale Bewegung soll trotz Verzögerung responsiv bleiben.
- Interpolation, adaptive Update-Frequenz und Umgang mit Teleport/Respawn/Szenenwechsel.
- Optionale Spielerkollision ohne doppelte Physikreaktionen; Engstellen, Überschneidungen und Abschalten der Kollision prüfen.
- Lokale Raumaktivierung und Streaming analysieren: Ein Host muss relevante entfernte Bereiche weiter verwalten können, auch wenn seine Kamera anderswo ist.
- Remote-Objekte bei Disconnect und Rückkehr korrekt entfernen oder wieder erzeugen.

**Abnahme:** Zwei Spieler bewegen sich mehrere Minuten frei und sehen sich konsistent; vier Testteilnehmer können ebenfalls erscheinen. Kameras und Eingaben bleiben unabhängig, Kollisionseinstellung wirkt für alle korrekt, erneutes Betreten oder Verlassen erzeugt keine doppelten Figuren. Bewegung bleibt bei moderater künstlicher Latenz spielbar.

**Meilenstein A:** Technischer Mehrspieler-Prototyp – noch kein vollständig spielbares Multiplayer-Blue-Prince.

## 8. Phase 4 – Gemeinsame Raumgenerierung und Reservierungen

**Ziel:** Kernmechanik des gemeinsamen Anwesens spielbar machen.

### 8.1 Autoritativer Anwesen-Zustand

- Gemeinsame Raumidentitäten, Platzierung, Orientierung, Verbindungen und relevante Zustände aus den Originalmechaniken erfassen.
- Raumgenerierung in bestätigte Entscheidungen und rein lokale Darstellung aufteilen.
- Host bestätigt Raumoptionen und Platzierungen; Clients erzeugen die entsprechende Darstellung ohne erneute unabhängige Ziehung.
- Bereits vorhandene Räume und Verbindungen auf allen Instanzen erkennen.
- Sonderräume, Außenbereiche, vertikale/alternative Übergänge und skriptgesteuerte Änderungen inventarisieren, ohne ungetestete Unterstützung zu behaupten.

### 8.2 Gemeinsamer Pool

- Verfügbare Vorkommen pro Raumtyp und aktuelle Reservierungen nachvollziehbar repräsentieren; dabei native Gewichtungen, Voraussetzungen und Mehrfachvorkommen berücksichtigen.
- Reservieren mehrerer Kandidaten als atomaren Host-Vorgang behandeln.
- Jeder Auswahl eine eindeutige Identität, den handelnden Spieler, die Zielposition und den aktuellen Tagesbezug geben.
- Während einer aktiven Auswahl werden reservierte Vorkommen von anderen Angeboten ausgeschlossen.
- Auswahl bestätigt nur einen weiterhin gültigen Kandidaten, verbraucht diesen gemäß Spielmechanik und gibt ungewählte zulässige Vorkommen frei.
- Reroll, Abbruch, Kick, Disconnect und Zeit-/Sitzungsende lösen Reservierungen sauber auf. Reroll-Kosten und Vanilla-Sonderregeln berücksichtigen.
- Einen Mangel an verfügbaren Kandidaten kontrolliert behandeln (warten bzw. regelkonforme Auswahl), ohne durch Multiplayer künstlich neue Raumvorkommen zu erzeugen.
- Gleichzeitige Wahl für dasselbe Ziel atomar koordinieren. Ein Raum pro gültiger Zielposition; unterlegene Auswahl ohne unbeabsichtigte Kosten beenden.

### 8.3 Invarianten und Testfälle

Für jeden Raumtyp dürfen die gleichzeitig reservierten Vorkommen dessen tatsächlich verfügbaren Bestand nicht überschreiten. Kein reservierbares Vorkommen darf gleichzeitig mehreren offenen Angeboten gehören, außer es handelt sich um unterschiedliche reale Vorkommen. Ein bereits bestätigtes Angebot kann nicht ein zweites Mal angewendet werden. Jeder Platzierungszustand und jede reservierte Option gehören genau zum gültigen Tag.

| Fall | Erwartung |
|---|---|
| Zwei verschiedene Türziele | Beide Spieler wählen unabhängig, keine globale Warteschlange während des UI-Dialogs. |
| Zwei Bewerber für ein Raumvorkommen | Nur ein Angebot darf es reservieren. |
| Mehrfach vorhandener Raumtyp | Entsprechend viele getrennte Vorkommen sind gleichzeitig nutzbar. |
| Gleiches Zielfeld | Nur eine Platzierung wird bestätigt; keine Doppelbelegung. |
| Reroll zur selben Zeit | Alte Reservierungen werden regelkonform freigegeben, neue atomar vergeben. |
| Disconnect bei offenem Angebot | Keine dauerhaft blockierten Pool-Einträge. |
| Paketduplikat | Kein doppeltes Platzieren oder Verbrauchen. |
| Kein verfügbarer Kandidat | Kontrollierter Zustand, kein Deadlock oder Crash. |
| Acht gleichzeitige Anfragen | Konsistente Gesamtbilanz und korrekte Konfliktauflösung. |

**Abnahme:** Zwei bis vier Spieler können parallel Räume wählen und unabhängig durch ein einheitliches Anwesen laufen. Automatisierte Pool- und Konflikttests sind grün. Zustandsvergleich bestätigt gleiches Raumlayout und identische verbindliche Raumzustände.

**Meilenstein B:** Gemeinsames dynamisches Anwesen – größter spielmechanischer Machbarkeitsnachweis.

## 9. Phase 5 – Interaktionen, Rätsel und individuelle Ressourcen

**Ziel:** Spieler können gemeinsam sinnvoll erkunden, sammeln und Rätsel bearbeiten.

Vor Implementierung eine Mechanik-Matrix aufbauen. Pro Mechanik: Auslöser, Nativeffekt, Zuständigkeit (global / individueller Spieler / lokal-visuell), Voraussetzungen, Zufallsanteil, Persistenz, mögliche Konflikte, erforderliche Hooks und Abnahmetest.

### Arbeitspakete (grob nach Häufigkeit)

1. Türen öffnen/schließen, Schlösser, Zugänge und gewöhnliche Interaktionen.
2. Gegenstände finden, aufnehmen, verbrauchen und Inventare verwalten.
3. Münzen, Schlüssel, Edelsteine und schrittbezogene Ressourceneffekte. Endgültige Shared/Individual-Regeln vor Produktfreigabe klären.
4. Konfigurierbaren Gegenstandstausch als atomaren Transfer mit Berechtigungs- und Zustandsprüfung implementieren.
5. Schalter, Behälter, Maschinen, einmalig verfügbare und wiederholbare Weltinteraktionen.
6. Komplexe Rätsel, Terminals, globale Zustände, besondere Räume, mehrstufige Aktionen und besondere Auswirkungen.
7. Permanente Freischaltungen vorbereiten, ohne aus einer Clientaktion unkontrollierte Save-Zugriffe zu erlauben.

Nicht alle Interaktionen sind gleich: Manche brauchen einen kurzen exklusiven Zugriff auf dasselbe Objekt, andere können gleichzeitig stattfinden. Eine globale Sperre für das ganze Anwesen wird vermieden. Ein Spieler in einem Menü soll die Aktionen anderer nicht pauschal blockieren.

**Abnahme:** Zwei Spieler können typische Weltinteraktionen in unterschiedlichen Räumen ausführen, sehen dieselben globalen Resultate und behalten ihre individuellen Werte. Gleichzeitiges Aufheben und Tauschen kann kein Item duplizieren. Alle für eine unterstützte Vollversion relevanten Sondermechaniken werden in der Matrix entweder als getestet oder als bewusst bekannte Einschränkung ausgewiesen.

## 10. Phase 6 – Schritte, Zuschauer und gemeinsamer Tageswechsel

**Ziel:** Vollständiger Mehrspieler-Tagesablauf.

### Schritte und Spielerstatus

- Native Schrittberechnung, Basiswerte, Freischaltungen, Boni, Strafen und Endbedingungen erfassen.
- Aktionen dem handelnden Spieler zuordnen; Schritte nicht mehr aus einem einzigen globalen Spielerwert ableiten.
- Full Steps und Distributed Steps implementieren. Restschrittverteilung ausdrücklich festlegen; fortlaufende Aktionen und Reconnect ändern das Startbudget nicht rückwirkend.
- Hostseitig den korrekten Übergang bei Schrittende oder freiwilligem Tagesabschluss auslösen. Native Sonderfälle bei niedriger oder wiederherstellbarer Schrittzahl erhalten.
- FPS-artige Beobachterkamera mit Wechsel zwischen aktiven Spielern, ohne Interaktion mit Welt oder Inventar.
- Host kann Zuschauer sein, ohne Autorität, Weltupdates oder Speicherfähigkeit zu verlieren.
- Zuschauer-Kollision und aktive Eingaben abschalten.

### Tageswechsel

- Ready-Bestätigung und Teilnehmerstatus veröffentlichen.
- Die konkrete Ready-Regel für ausgeschiedene Spieler festlegen; getrennte/kicked Spieler sowie wartende Late-Join-Zuschauer blockieren den aktuellen Tag nicht.
- Übergang als hostseitig einmalig ausgelösten Vorgang gestalten: weitere alte Aktionen stoppen, gültige Änderungen abschließen, optional speichern, Tageszustand zurücksetzen, neue Teilnehmerliste und Startwerte berechnen.
- Alte Nachrichten, offene Reservierungen und alte Szenenobjekte dürfen nicht in den nächsten Tag gelangen.
- Synchronen Start sowie UI-Bereitschaft für den neuen Tag prüfen.

**Abnahme:** Zwei bis vier Spieler spielen einen kompletten Tag, scheiden zu verschiedenen Zeitpunkten aus, beobachten sich, bestätigen das Ende und starten gemeinsam den Folgetag. Der ausgeschiedene Host hält die Sitzung am Leben. Schrittbudgets und Tageszustände bleiben konsistent, auch bei mehrfachen oder nahezu gleichzeitigen Ready-Aktionen.

**Meilenstein C:** Erste durchgehende Coop-Alpha für kontrollierte Inhalte.

## 11. Phase 7 – Spielstände und permanente Freischaltungen

**Ziel:** Spielfortschritt sicher erhalten, ohne das Vanilla-Profilformat unnötig zu ändern.

- Originale Save/Load- und Cloud-Save-Vorgänge sowie sichere Speicherpunkte dokumentieren.
- Host startet mit einem normalen eigenen Profil; die Host-Spielinstanz ist allein für dauerhafte Änderungen verantwortlich.
- Gast erhält eine isolierte Sitzungskopie der relevanten Daten, nicht das vollständige private Host-Dateisystem oder alle Save-Dateien.
- Gast darf keine Vanilla-Schreibpfade für eigene Profile auslösen. Auch automatische Speicherungen, Menüwechsel, Freischaltungen, Plattform-Callbacks und Beenden der Sitzung untersuchen.
- Permanent wirkende Aktionen auf dem Host einmalig anwenden und korrekt speichern.
- Multiplayer-Einstellungen und erforderliche Sitzungsergänzungen getrennt halten, sofern nötig; Vanilla-Profil nicht durch zusätzliche inkompatible Pflichtdaten abhängig machen.
- Sicherungs- und Wiederherstellungskonzept für Entwicklung und Fehlerfälle. Bei fehlgeschlagenem Save keine Erfolgsmeldung.
- Host-Absturz und Prozessbeenden an verschiedenen Speichergrenzen testen. Falls das Grundspiel kein fortsetzbares Mid-Day-Save unterstützt, den letzten bestätigten Vanilla-Speicherpunkt als Grenze verwenden.
- Host-Achievements und Gast-Achievements gesondert untersuchen; keine versehentliche lokale Fortschrittsänderung bei Gästen.

**Abnahme:** Nach mehreren Multiplayer-Tagen speichert der Host auf einem Testprofil. Dieses Profil kann im normalen Singleplayer ohne benötigte Mitspieler und möglichst ohne Mod korrekt geladen und fortgesetzt werden. Lokale Gastprofile sind vor und nach der Sitzung unverändert; inklusive gestarteter/deaktivierter Mod, regulärem Ende und Abbruch. Sicherungen existieren und sind wiederherstellbar. Beschädigtes oder inkompatibles Speichern verhindert die Veröffentlichung.

## 12. Phase 8 – Reconnect, Late Join und Fehlerbehandlung

**Ziel:** Die festgelegten Sitzungsregeln auch unter realen Netzwerkproblemen durchsetzen.

### Disconnect und Reconnect

- Host erkennt Verbindungsabbruch und reserviert dem getrennten Teilnehmer seinen Platz bis zum Ende dieses Tages.
- Persönlichen Zustand erhalten: Position, Orientierung, Schritte, Inventar, Ressourcen, Effekte und Zuschauer-/Ready-Status.
- Remote-Figur deaktivieren oder entfernen; sie darf keine Wege blockieren oder Aktionen ausführen.
- Offene Reservierungen und exklusive Interaktionen kontrolliert beenden. Regeln für Wiedereinstieg in eine Auswahl so festlegen, dass kein kostenloser Reroll entsteht.
- Reconnect nur für die bestätigte ursprüngliche Identität und den passenden aktiven Tag.
- Snapshot an den reconnectenden Client übertragen, nachfolgende Zustandsänderungen geordnet nachziehen, den Client erst danach freigeben.
- An sicherer Position wieder einsetzen; bei einer nicht mehr gültigen Position eine dokumentierte zulässige Ersatzposition verwenden.
- Gleichzeitige oder verspätete Pakete der vorherigen Verbindung ignorieren.

### Late Join und Kick

- Spieler ohne aktive Tageszugehörigkeit treten während des Tages als Zuschauer bei.
- Reservierte Plätze gelten als belegt. Ein neuer Teilnehmer darf sie nicht verdrängen.
- Bei Kick Platz, aktive Interaktionen und Reservierungen sofort freigeben; die Inventar-/Ressourcenbehandlung folgt der noch festzulegenden Regel. Eine Rückkehr zählt als neuer Beitritt.
- Bei Tageswechsel unbeanspruchte Disconnect-Reservierungen freigeben.
- Wartende Zuschauer erhalten erst im nächsten Tag aktive Spielerzustände und Schritte.
- Disconnects und Kicks blockieren die Tagesfreigabe nicht.
- Beitritte genau an der Tagesgrenze deterministisch zuordnen.

### Host-Verlust und Resync

- Bei endgültigem Host-Verlust Sitzung schließen und Clients zu einem sicheren Menü führen, ohne Gastprofile zu beschreiben.
- Bei festgestelltem Desync Zustand prüfen, geeigneten Snapshot übertragen bzw. sicher trennen, falls Wiederherstellung nicht möglich ist.
- Netzwerkfehler als verständliche Zustände anzeigen statt endloser Ladeanzeige.
- Ressourcen, Subscriptions, temporäre Objekte und Steam-Lobby sauber freigeben.

**Abnahme:** Netzwerkkabel-/WLAN-Verlust, Prozessabsturz eines Gastes, Kick, Reconnect, Tageswechsel während Disconnect und neuer Beitritt funktionieren gemäß Spielkonzept. Mehrfaches Reconnecten erzeugt weder neue Schritte noch doppelte Inventare. Host-Ausfall beendet die Spielsitzung ohne Host-Migration.

## 13. Phase 9 – Benutzeroberfläche und Konfiguration

**Ziel:** Benutzbare Integration ohne Debug-Werkzeuge.

- Menüeinbindung und eigene Multiplayer-UI entwerfen.
- Profilwahl beim Host, Lobby erstellen, Einladungen, beitreten und verlassen.
- Spielerstatus und dynamische Teilnehmerlisten (2–8 als reguläre UI-Zielgröße).
- Spielmodus, Teilnehmerlimit, Schritte, Gegenstandstausch und Kollision einstellen.
- Vorschau auf Schrittverteilung und klare Hinweise auf nur ab dem nächsten Tag wirksame Änderungen.
- Anzeige für Raumkonflikte, Verbindungsstatus und laufende Synchronisierung.
- Zuschauerwechsel, Spielername, Gründe fürs Ausscheiden und Tagesbereitschaft.
- Klare Meldungen bei fehlender Mod-Version, inkompatibler Spielversion, nicht erreichbarem Host, vollem/reserviertem Platz und fehlender Steam-Verfügbarkeit.
- Singleplayer-Menüs, Eingaben, Speichern und vorhandene UI nicht unnötig verändern.
- Texte so gestalten, dass spätere Lokalisierung möglich ist; finale Meldung und Gestaltungsstil nicht vorschnell festlegen.

**Abnahme:** Ein neuer Tester kann nach Installation ohne Konsole eine Lobby öffnen, einen Freund einladen, einen Tag spielen, zuschauen, gemeinsam den Folgetag starten und die Sitzung beenden. Optionen wirken für alle gemäß Regeln.

## 14. Phase 10 – Stabilität, Performance und Veröffentlichung

**Ziel:** Nutzbare erste Koop-Version, nicht nur ein funktionierender Prototyp.

### Teststrategie

| Ebene | Schwerpunkt |
|---|---|
| Unit-Tests außerhalb des Spiels | Pool-Reservierungen, Duplikaterkennung, Schrittbudgets, Rollen, Kapazität, Tagesfreigabe, Regelauswertung. |
| Simulierte Integration | Mehrere Teilnehmer, Nachrichtenreihenfolge, Snapshot/Delta, Paketverlust, Latenz, fehlerhafte Nachrichten, Reconnect-Rennen. |
| Spielintegration | Originalmechaniken, Hooks, Remote-Avatare, Räume, Items, Rätsel, Tageswechsel und Save/Load. |
| Reale Mehrspielertests | Unterschiedliche Geräte, Steam-Konten und Internetanschlüsse; 2, 4 und 8 Teilnehmer. |
| Regression | Vanilla-Singleplayer mit deaktiviertem Mod und Host-Profil nach Multiplayer; wiederholte Sitzungen, Spielversionsänderungen. |
| Langzeittest | Mehrere komplette Tage, wiederholte Reconnects, wachsende Raum-/Objektzahl, Speicher- und Ressourcenverbrauch. |

Die folgenden Werte sind vorgeschlagene Testprofile, keine schon gemessene Leistung:

| Netzprofil | Simulationsziel |
|---|---|
| Lokal / ideal | Grundmechaniken und deterministische Vergleichstests |
| Typisch | 30–80 ms RTT |
| Verzögert | 100–200 ms RTT, Jitter |
| Schlecht | 200–300 ms RTT, begrenzter Paketverlust (z. B. 1–3 %) |
| Unterbrochen | Kurzzeitiger Blackout, endgültiger Disconnect, erneuter Beitritt |

Tests mit 5–8 Spielern werden sowohl für gleichzeitige Interaktionen als auch für Langzeitspiel durchgeführt. Oberhalb von 8 zunächst synthetische Belastungs- und Teilnehmerverwaltungstests; erst danach experimentelle Live-Tests.

### Performance

- Host-Framerate, CPU-/Hauptthreadzeit, GC, Speicher, Netzwerkvolumen pro Teilnehmer und insgesamt messen.
- Verkehrsfrequenz für Positionen begrenzen, unveränderte Zustände nicht unnötig senden, Snapshot-Größen erfassen.
- Stau und langsame Clients isolieren, statt die gesamte Gruppe anzuhalten; kritische Zustandsereignisse gegenüber ersetzbaren Updates bevorzugen.
- Objekt-, Asset- und Callback-Lebenszyklen auf Leaks prüfen.
- Konkrete Zielwerte anhand von Vanilla-Baseline und realer Testhardware festlegen; keine pauschalen FPS-/Bandbreitenversprechen ohne Messung.

### Veröffentlichung

- Erste Version für nachweislich unterstützte Spielversionen dokumentieren; bei inkompatiblen Builds kontrolliert deaktivieren, insbesondere Save-Hooks.
- Installations- und Deinstallationsanleitung, Abhängigkeiten, bekannte Einschränkungen, Sicherheitskopie-Hinweise und Fehlerberichtsanleitung.
- Paketierung beispielsweise für einen geeigneten Modmanager plus manuelle Installation prüfen.
- Nur eigener Code bzw. korrekt lizenzierte Abhängigkeiten und eigene/erlaubte Assets ausliefern, keine Original-Spieldateien und keine fremden proprietären Ressourcen.
- Versionsprüfung, Changelog und klarer Supportumfang. Keine Spielstände, Geheimnisse, Tokens oder unnötigen persönlichen Daten in öffentlichen Fehlerlogs.
- Änderungen an der Steam-Nutzung und an der Spielintegration für Updates regelmäßig überprüfen.

**Release-Gate:** Kein bekannter reproduzierbarer Save-Schaden, keine kritische Item-/Ressourcenduplikation, keine blockierende Raumreservierung, kein regelmäßig auftretender Desync bei unterstützten Mechaniken. 2–4 Spieler müssen stabil komplette Tage spielen können. Die Bezeichnung „bis 8 Spieler unterstützt“ wird erst nach realen Tests mit acht vergeben. Keine Zusicherung einer portfreigabefreien Steam-Verbindung ohne erfolgreiches Realnetz-Testprotokoll.

**Meilenstein D:** Öffentliche Shared-Mansion-Coop-Version.

## 15. Phase 11 – Erweiterte Spielmodi

**Ziel:** Weitere Spielvarianten ohne unnötige Änderungen am Netz-, Identitäts- und Zustandskern.

### Ausgestaltung erst nach stabilem Koop

- Shared Mansion Competitive: Siegbedingungen, Fortschrittsbewertung, Ressourcenkonkurrenz, ggf. Teams, Sabotagegrenzen und Zuschauer-Informationsschutz.
- Parallel Mansion: separate Weltzustände, kontrolliert geteilter Fortschritt, klare Zuordnung von Aktionen zu Anwesen.
- Seed Race: vergleichbare Ausgangsbedingungen, Regeln zur Fairness und Auswertung.
- Asymmetric Coop: verschiedene Rollenrechte und gezielte Informationen.
- Zusätzliche Regeloptionen auf Basis realer Spielerfahrungen; Regeln nicht schon für den ersten Prototyp unnötig verallgemeinern.

Bei Wettbewerbsmodi bleibt Host-Autorität eine Einschränkung der Fairness. Falls später ein öffentlicher, vertrauenswürdiger Wettkampf nötig ist, ist dessen Server- und Vertrauensmodell eine eigene Architekturentscheidung.

## 16. Phase 12 – Optionale Weiterentwicklung

- Individuelle Spielermodelle, Skins, Kosmetik und zusätzliche Animationen.
- Weitere Handlungen der Figur: [Animationen, Planung](Animationen_Planung.md).
- Klang-Engine mit Wänden, Türen und Hall, danach Proximity-Voice-Chat: [Voice-Chat, Planung](Voice_Chat_Planung.md).
- Verbesserter Lobby-Browser, Einladungs- und Komfortfunktionen.
- Alternative Transporte (LAN, Direct IP, autorisierter Relay-Dienst) und weitere PC-Store-Versionen, sofern technisch sinnvoll.
- Experimentelle größere Sitzungen auf Basis von Messungen.
- Erweiterte Mod-Kompatibilität und Integrationsmöglichkeiten für andere Mods.

## 17. Schlüsselrisiken und Gegenmaßnahmen

| Risiko | Priorität | Gegenmaßnahme |
|---|---|---|
| Steam P2P/Relay unter Original-App-ID nicht verfügbar | Sehr hoch | Früher Realtest; kein eigenes Relay oder App-ID-Wechsel ohne separate Entscheidung. |
| Globale Singleton-Annahmen im Spiel | Sehr hoch | Getrennte Spielerzustände, kontrollierte Hooks, frühzeitige kleine Prototypen. |
| Raumgenerierung hat versteckte Nebenwirkungen | Sehr hoch | Hostentscheidungen und kontrollierte Client-Anwendung, reproduzierbarer Zustandsvergleich. |
| Speicherbeschädigung / Gast-Save verändert | Sehr hoch | Isolierte Testprofile, Backups, Host-only-Persistenz, eindeutiges Release-Gate. |
| Gleichzeitige Raumwahl / Itemduplikation | Hoch | Atomare Host-Transaktionen, eindeutige Aktionen, Konkurrenztests. |
| Sonderrätsel und seltener Fortschritt | Hoch | Mechanik-Matrix mit Zuständigkeiten und individuellen Abnahmen. |
| Spielupdate bricht Hooks | Hoch | Versionsprüfung, Integrationsschicht, Smoke- und Regressionstests. |
| Disconnect während Tageswechsel | Hoch | Sitzungs-/Tagesgeneration, definierte Zustandsübergänge und Race-Tests. |
| Host kann durch Zuschauerstatus nicht weiter simulieren | Hoch | Host-Autorität von eigenem Spielerstatus entkoppeln. |
| Acht Spieler überlasten Host oder verändern Balance | Mittel–hoch | Lastmessungen, modulare Teilnehmerverwaltung, Spielregeloptionen und gestaffelte Freigabe. |
| Missbrauch öffentlicher Lobbys | Mittel | Autorisierung, Kapazität, Eingabeprüfung, Host-Kick; öffentliche Lobbys erst später. |
| Andere Mods greifen in dieselben Mechaniken ein | Mittel | Kompatibilität dokumentieren, kritische Konflikte erkennen, nicht ungetestet versprechen. |

## 18. Meilensteinübersicht

| Meilenstein | Ergebnis | Phasen |
|---|---|---|
| Machbarkeit | Loader, Steam-Realtest, erste relevante Game-Hooks und Prototypen bewertet | 0 |
| A – Netzwerk und Avatare | Verbindungen und unabhängige sichtbare Spieler im gleichen Kontext | 1–3 |
| B – Anwesen | Parallel reservieren, auswählen und Räume konsistent erzeugen | 4 |
| C – Coop-Alpha | Interaktionen, individuelle Schritte, Zuschauer und kompletter Tagesablauf | 5–6 |
| Geschlossene Beta | Sichere Host-Saves, Reconnect, Late Join, Lobby-UI | 7–9 |
| D – Veröffentlichung | Stabiler Koop, geprüfte Skalierung, Dokumentation und Regressionstests | 10 |
| Erweiterungen | Weitere Modi und optionale Features | 11–12 |

Keine feste Zeitplanung: Aufwand und Reihenfolge werden nach Phase 0 anhand der tatsächlichen Spielinternas neu eingeschätzt. Insbesondere sind Raumgenerierung und Speicherkompatibilität die fachlich entscheidenden Arbeitsbereiche.

## 19. Konkrete erste Arbeitsaufträge

- [ ] Eigene Testinstallation und Sicherung eines separaten Spielprofils vorbereiten.
- [x] Spielversion, IL2CPP und vorhandene Steamworks-Anbindung feststellen (Abschnitt 2).
- [x] Minimalen MelonLoader-Testmod anlegen (nur lesend).
- [x] Testmod im Spiel laden und Log prüfen, einschließlich Steam-Status zur Laufzeit.
- [x] Lobby-Test für einen Account einbauen (Taste F9: private Lobby erstellen, lesen, verlassen; Relay-Status).
- [x] Lobby-Test im Spiel ausführen und Ergebnis dokumentieren.
- [x] Verbindungstest (Host, Gast, Solo) einbauen und solo prüfen.
- [x] Lobby-Beitritt und P2P-Verbindung mit zweitem Steam-Konto testen.
- [x] Vorläufige Oberfläche im Hauptmenü: Lobby erstellen, einladen, beitreten, Ergebnis anzeigen (ersetzt die Testtasten).
- [x] Steam-Einladung einbauen: Dialog öffnet sich im Spiel, Annahme bei laufendem Spiel ist vorbereitet.
- [x] Punkt MULTIPLAYER im Hauptmenü im Stil des Spiels: HOST, JOIN und drei eigene Profile (ersetzt die vorläufige Oberfläche, auf einem Rechner geprüft).
- [ ] Annahme einer Steam-Einladung mit zweitem Konto testen; Start aus geschlossenem Spiel später.
- [ ] P2P über zwei unterschiedliche Internetanschlüsse ohne Portweiterleitung überprüfen.
- [x] Vorschau der Simon-Figuren einbauen (F7 im Anwesen).
- [x] Vorschau im Spiel prüfen und Figur auswählen.
- [x] Geh-Schleife und Steh-Pose aus dem Intro-Clip berechnen (außerhalb des Spiels mit künstlichen Daten geprüft).
- [x] Figur mit Namen als feststehende Vorführung einbauen (F7 im Anwesen startet und beendet, F6 nächster Schritt, Bild auf/ab Größe).
- [x] Vorführung im Spiel prüfen: Gehen, Stehen, Drehen, Größe, Leistung einer Figur.
- [x] Bessere Geh- und Steh-Animationen erstellen (in Blender geprüft).
- [x] Neue Animationen im Spiel prüfen (Vorführung auf einem Rechner; Eindruck zu zweit steht aus).
- [x] Remote-Figur über die Steam-Verbindung steuern (solo als verzögertes Echo der eigenen Bewegung geprüft).
- [x] Anzeige des Mitspielers mit zweitem Spieler testen (Host-Seite per Log und Bild, Gast-Seite vom Tester bestätigt).
- [x] Installationspaket für Mitspieler bauen (MelonLoader und Mod).
- [x] Hook für Raumauswahl und nachgelagerte Rauminstanziierung beobachten (ein einfacher Fall, F10 im Anwesen).
- [x] Einen Raum testweise selbst platzieren, ohne Auswahlmenü.
- [x] Gezogene Räume übertragen und nachbauen, Zielfeld während der Auswahl reservieren (solo geprüft).
- [x] Raumabgleich mit zwei Spielern testen (Räume kamen an; dabei blieb eine Tür zu und der Host eingefroren).
- [x] Fehler aus dem Test beheben: verpasste Türöffnung, gleichzeitiger Klick auf dieselbe Tür, Hänger durch Klick ins Konsolenfenster (auf einem Rechner geprüft).
- [x] Gemeinsamer Vorspann, Gast ohne Moduswahl, Zuschauen beim Draften (auf einem Rechner geprüft).
- [x] Reservierungen vom Host bestätigen lassen, gemeinsamer Raumvorrat, Außenraum (auf einem Rechner geprüft).
- [x] Version 0.4.0 mit zwei Spielern testen (Räume und Figur liefen; der Gast hing einmal in der Raumauswahl fest).
- [x] Hänger bei der Raumauswahl beheben und absichern, Taste F4 (auf einem Rechner geprüft).
- [x] Handlungen der Figur mit echten Gegenständen (auf einem Rechner geprüft).
- [x] Einstellungen für Name, Streamer-Modus und Lobby, Spielerliste mit Bildern (auf einem Rechner geprüft).
- [x] Mitspieler und sein Draft-Feld auf der Karte (auf einem Rechner geprüft).
- [x] Ladebildschirm für den Gast und gemeinsamer Beginn des Vorspanns (auf einem Rechner geprüft).
- [x] Gegenstände tauschen, gemeinsames Inventar, Erklärungen im Menü, durchsichtige statt ausgeblendete Figur (auf einem Rechner geprüft).
- [x] Version 0.7.0 mit zwei Spielern testen (lief; Hänger mit offener Karte gefunden).
- [x] Hänger mit offener Karte beheben, Raum unter dem Zeiger auf Karte und Plan, Einladungen im Spiel, Figuren in Sequenzen ausblenden (auf einem Rechner geprüft).
- [x] Texte und Anzeigen für Endnutzer im Stil des Spiels, Chat, Tauschen per Klick auf die Figur (auf einem Rechner geprüft).
- [x] Version 0.9.0 mit zwei Spielern testen (drei Tage; zehn Punkte gefunden).
- [x] Zuschauen nach Call it a Day, gemeinsame Dartscheibe und Parlor, volle Closets, Töne mit Ort (auf einem Rechner geprüft).
- [x] Version 0.10.1 mit zwei Spielern testen.
- [x] Version 0.11.0 mit zwei Spielern testen.
- [x] Version 0.12.0 mit zwei Spielern testen.
- [x] Antechamber und Schluss gemeinsam (0.14.0): alle vier Seiten abgeglichen, Raum 46 beim ersten Mal nur zusammen, Schlussfilm für beide.
- [x] Version 0.14.0 mit zwei Spielern testen.
- [x] Fehler aus dem Test behoben (0.14.1): geschlossene Türen, abgebrochene Raumauswahl, doppeltes Allowance Token, Essen ab Reihe 8, Aufzug der Foundation, Zettel zum Experiment, Vorschau auf den Außenraum, Karte am Tagesende, Streicheln am Gatter.
- [x] Version 0.14.1 mit zwei Spielern testen.
- [x] Boot zu zweit, Lore, Schiebeblöcke, Zahnradbrücke, Aufzüge, Casino und Alarm abgleichen; einmalige Räume nicht mehr doppelt; Kitchen für jeden einzeln; Kamerafahrt zur Antechamber für beide; Füße im Inner Sanctum (0.15.0, auf einem Rechner geprüft).
- [ ] Version 0.15.0 mit zwei Spielern testen.
- [x] Ganzes Spiel nach Lücken durchsucht und geschlossen (0.16.0): Benutzen von Gegenständen und Schlüsseln, Statuen in Room 8, Zwischenwände und Hebelseite der Great Hall, Käufe im Gift Shop, Zeitschloss, doppelt gezählte Räume. Auf einem Rechner geprüft: Room 8, Vault, Locker Room, Sanctum-Türen, Mikrochip-Säule, Automatenhebel, Schatzkarte, Greenhouse-Hebel (nur Senden), Punching Bag (nur Senden), Great Hall, Morning Room.
- [x] Bis dahin nie ausgelöste Stellen im Spiel ausgelöst und als Mitspieler abgespielt (0.22.0, auf einem Rechner): Truhen in Reservoir und Treasure Trove, Tresor im Bomb Shelter, Diaprojektor, Schachrätsel, Pakete im Mail Room, Chapel, Fluch im Schrein, Gießen, Keller- und Tunneltüren, Cloister-Verbesserungen. Dabei behoben: Der Tresor im Bomb Shelter ging beim anderen nie auf. Katzennapf und Pakete blieben beim anderen stehen, wenn sie dort noch ausgeschaltet waren. Wer im verbesserten Cloister stand, bekam dessen Bonus auch für Räume, die ein Mitspieler anderswo zog.
- [ ] Version 0.16.0 mit zwei Spielern testen.
- [x] Befehle im Chat zum Testen, auch im Einzelspieler: freecam, tp, give, take, room, op (0.17.0, auf einem Rechner geprüft).
- [x] Freecam ruhiger, ohne Schritte und mit voller Sicht auf Haus und Gelände; der andere sieht das Schweben (0.17.1, auf einem Rechner geprüft).
- [x] Mora-Jai-Kasten: Aufheben bleibt beim einen, Tastendrücke und Lösung gelten für beide (0.17.2, auf einem Rechner geprüft).
- [x] Version 0.17.2 mit zwei Spielern testen (01.01.2027, zwei Tage im Spiel; die Tasten des Mora-Jai-Kastens kamen an).
- [x] Fehler aus dem Test behoben (0.17.3, auf einem Rechner geprüft): schwarzer Bildschirm, wenn beide gleichzeitig an der Werkbank bauen; verbrauchte Teile an der offenen Werkbank; Musik zum Hebel der Nordwand bei beiden.
- [ ] Tür der Kitchen ließ sich einmal nicht mehr anklicken. Die Ursache ist nicht nachgestellt. Seit 0.17.3 macht der Mod eine Tür wieder anklickbar, die als geöffnet gilt, obwohl kein Raum dahinter steht, meldet, wenn der andere gerade für diese Tür wählt, und schreibt jeden Türklick ins Protokoll.
- [ ] Version 0.17.3 mit zwei Spielern testen.
- [x] 21 neue Handlungen der Figur, Blickrichtung, Hand am Ziel, Füße auf Stufen und Gesten (0.18.0, auf einem Rechner geprüft, siehe [Animationen](Animationen_Planung.md)).
- [x] Raumklang: Schritte und Töne des anderen kommen durch Türen und Wände und hallen wie der Raum (0.19.0, auf einem Rechner gemessen, siehe [Raumklang](Voice_Chat_Planung.md)).
- [x] Voice-Chat mit Sprechtaste oder offenem Mikrofon, Echo- und Rauschfilter, Stimme aus Türen und durch Wände (0.20.0, auf einem Rechner geprüft, siehe [Voice-Chat](Voice_Chat_Planung.md)).
- [x] Netzwerk neu aufgebaut (0.21.0): eigener Netz-Thread, getrennte Spuren für Stimme, Spiel und Spielstand, der Host reicht Nachrichten sofort weiter. Ein Ruckler im Spiel hält die Stimme nicht mehr auf, und der Spielstand bremst nichts.
- [x] Bis zu vier Spieler (0.21.0): jeder mit eigenem Platz, eigener Farbe, Figur, Stimme und eigenem Pfeil auf der Karte. Auf einem Rechner mit drei nachgestellten Mitspielern geprüft, als Host und als Gast.
- [x] Version 0.21.0 mit zwei Spielern testen (enthält auch Animationen, Raumklang und Voice-Chat ab 0.18.0). Wunsch daraus: eigene Einstellungen im laufenden Spiel, vor allem die Verstärkung der Stimmen, und Bewegungen, die besser zu den Gegenständen passen.
- [x] Eigene Einstellungen im Spiel mit F10 oder im Pausenmenü, Verstärkung der Stimmen und des Mikrofons, drei neue Bewegungen und neue Zuordnung zu den Gegenständen (0.22.0, auf einem Rechner geprüft).
- [ ] Version 0.22.0 mit zwei Spielern testen.
- [ ] Version 0.21.0 mit drei oder vier Spielern testen.
- [x] Katze abgleichen (auf einem Rechner geprüft).
- [x] Schlüssel, Edelsteine und Gold teilen, als eigene Einstellung (auf einem Rechner geprüft).
- [x] Läden abgleichen (auf einem Rechner geprüft).
- [ ] Mitspieler auch im Haus entfernen.
- [x] Save-Pfade identifizieren.
- [ ] Schritt- und Inventarzustand identifizieren.
- [x] Gast-Speicherung unterbinden und Rückkehr zum eigenen Spielstand prüfen (auf einem Rechner).
- [x] Gast in einer Kopie des Host-Spielstands spielen lassen, gemeinsames Tagesende (auf einem Rechner geprüft).
- [x] Gegenstände, Truhen und Türschlösser abgleichen (auf einem Rechner geprüft).
- [ ] Gemeinsamen Tag mit zwei Spielern testen (Anleitung: `Verbindungstest.md`).
- [x] Fortschritt des Gasts zum Host übertragen, Rätsel und Interaktionen abgleichen (auf einem Rechner geprüft).
- [ ] Listen im Spielstand abgleichen. Trading Post und Werkbank bleiben persönlich, sie hängen am eigenen Inventar.
- [ ] Erkenntnisse, Blocker und Entscheidungen dokumentieren.
- [ ] Anschließend Protokoll- und State-Modell ausarbeiten, bevor Gameplay-Code großflächig erweitert wird.

## 20. Technische Referenzen

Öffentliche Referenzen zur Planung; sie belegen die verfügbaren Technologien, nicht die erfolgreiche Integration in Blue Prince.

1. [SteamDB – Blue Prince, Konfiguration und App-ID](https://steamdb.info/app/1569580/config/)
2. [Thunderstore – Blue Prince Mods](https://thunderstore.io/c/blue-prince/)
3. [Thunderstore – BepInExPack IL2CPP](https://thunderstore.io/c/blue-prince/p/BepInEx/BepInExPack_IL2CPP)
4. [Valve – Steam Matchmaking & Lobbies](https://partner.steamgames.com/doc/features/multiplayer/matchmaking)
5. [Valve – Steam Datagram Relay](https://partner.steamgames.com/doc/features/multiplayer/steamdatagramrelay)
6. [Valve – ISteamNetworkingSockets](https://partner.steamgames.com/doc/api/ISteamNetworkingSockets)
7. [Steamworks.NET – C#-Anbindung](https://steamworks.github.io/)
8. [MelonLoader – Projektseite](https://github.com/LavaGang/MelonLoader)

Die endgültige Bibliotheks- und Versionsauswahl erfolgt erst nach dem Machbarkeitstest. Keine der Phasen ist in diesem Dokument als bereits implementiert oder erfolgreich getestet markiert.
