# Raumklang und Voice-Chat: Planung

**Stand:** 02.01.2027. Seit 0.22.0 lassen sich alle Stimmen, jeder Mitspieler einzeln (0 bis 400 %) und das eigene Mikrofon (50 bis 400 %) im laufenden Spiel verstärken; laute Stellen werden weich begrenzt, und die Spracherkennung bleibt davon unberührt. Die Klang-Engine (V1) ist seit Version 0.19.0 im Mod, der Voice-Chat (V2 bis V4) seit 0.20.0, seit 0.21.0 für bis zu vier Spieler und mit eigenem Netz-Thread. Beides ist auf einem Rechner geprüft, aber noch nicht zu zweit und nicht nach Gehör. Was anders gebaut wurde als geplant, steht in Abschnitt 8.

**Ziel:** Zuerst eine Klang-Engine, die weiß, wo Wände, Türen und Räume sind. Darauf ein Voice-Chat, bei dem man den anderen so hört, als stünde er wirklich im Haus.

## 1. Kurzfassung

1. **Die Klang-Engine kommt zuerst.** Sie lässt sich ohne Mikrofon bauen und prüfen, nämlich an den Tönen, die der Mitspieler schon heute auslöst.
2. **Der Schall geht durch Türen, nicht nur durch Wände.** Das Haus ist ein Raster, und der Mod kennt jeden Raum und jede Tür. Die Engine sucht den Weg durch offene Türen und lässt die Stimme aus der letzten Tür kommen. Eine Sichtprüfung allein kann das nicht.
3. **Echo, Rauschen und Lautstärke übernimmt WebRTC**, das auch Browser für Anrufe benutzen. Selbst schreiben wäre viel Arbeit mit schlechterem Ergebnis.
4. **Voreingestellt ist die Sprechtaste.** Freies Sprechen gibt es als Einstellung.
5. **Ganz am Anfang stehen vier Versuche** (Abschnitt 9, Phase V0). Sie sind erledigt, zwei davon durch einen anderen Weg (WASAPI).

## 2. Was schon da ist

| Vorhanden | Nutzen |
|---|---|
| Unity-Tonmodul mit Mikrofon, Hall und eigenen Lautstärkekurven. **Tiefpass und Hochpass fehlen im fertigen Spiel**, die dumpfe Fassung rechnet der Mod selbst | reicht für Dämpfung und Hall ohne fremde Klang-Engine. Ob jede Funktion im fertigen Spiel auch läuft, zeigt V0 |
| Raster aus Räumen und Türen (`RoomSync`, `Doors`) | Grundlage für den Weg des Schalls |
| Position des Mitspielers, 20-mal je Sekunde | Ort der Stimme |
| Schneller Steam-Kanal ohne Wiederholung verlorener Pakete | genau richtig für Sprache: Ein verspätetes Paket nützt nichts mehr |
| Töne des Mitspielers bekommen schon einen Ort (`WorldSync`) | erste Nutzer der Engine |

Das Spiel bringt selbst kein Steam Audio und keinen Sprach-Codec mit.

## 3. Die Klang-Engine

### 3.1 Weg des Schalls

Für jede Quelle berechnet die Engine zwei Wege und mischt sie:

- **Durch die Wand:** gerade Linie vom Ohr zur Quelle. Jede Wand, Decke und geschlossene Tür dazwischen macht leiser und dumpfer.
- **Durch die Türen:** kürzester Weg über offene Türen. Der Klang kommt aus der Richtung der letzten offenen Tür, die Entfernung ist die Länge des Wegs. Jede Ecke macht etwas dumpfer.

Im selben Raum gilt nur die gerade Linie. Ein Möbelstück dazwischen soll kaum dämpfen, deshalb zählen mehrere Strahlen (Kopf, Schultern) statt eines einzigen. Sonst springt der Klang, sobald jemand hinter einer Säule vorbeigeht.

Die Karte der Wege ändert sich nur, wenn ein Raum gebaut wird oder eine Tür auf- oder zugeht. Sie wird dann neu berechnet, nicht in jedem Bild. Die Strahlen reichen 5- bis 10-mal je Sekunde, dazwischen gleiten alle Werte über etwa 0,1 bis 0,2 s, damit nichts knackt.

### 3.2 Dämpfung nach Material

In 0.19.0 gibt es davon erst zwei Stufen: Innenwand (15 dB, jede weitere 11 dB, Höhen ab 900 Hz) und Ecke (3 dB). Eine geschlossene Tür zählt wie die Wand, in der sie sitzt. Glas, Vault und Türarten fehlen noch.

Startwerte zum Ausprobieren, nach Gehör einzustellen und nicht gemessen:

| Hindernis | Leiser um | Höhen ab |
|---|---:|---:|
| Offene Tür, direkt dahinter | 0 dB | keine Grenze |
| Ecke auf dem Weg durch Türen | 3 dB | 6000 Hz |
| Geschlossene Holztür | 12 dB | 1800 Hz |
| Glas (Greenhouse, Conservatory) | 10 dB | 2500 Hz |
| Innenwand | 20 dB | 900 Hz |
| Sicherheitstür, Vault | 30 dB | 500 Hz |
| Stein und Fels unter der Erde | 35 dB | 400 Hz |

Mehrere Hindernisse addieren sich, ab etwa 45 dB gilt die Stimme als unhörbar. Das Material kommt zuerst aus einer **Tabelle je Raum und Türart**. Das Material jeder einzelnen Fläche auszulesen ist unzuverlässig, weil die Texturen dafür keine Angaben enthalten.

### 3.3 Hall je Raum

Jeder Raum bekommt eine von wenigen Klangarten, abgeleitet aus Größe und Ausstattung:

| Klangart | Beispiele | Nachhall etwa |
|---|---|---:|
| Gedämpft | Bedroom, Library, Closet, Den | 0,3 s |
| Normal | Hallway, Parlor, Office | 0,5 s |
| Hart | Kitchen, Lavatory, Laboratory, Garage | 0,9 s |
| Groß | Great Hall, Ballroom, Chapel, Foyer | 1,8 s |
| Unter der Erde | Tunnel, Reservoir, Inner Sanctum | 3 s |
| Draußen | Gelände, Terrace, Courtyard | fast keiner |

- Maßgeblich ist vor allem **der Raum des Sprechers**, dazu ein kleiner Anteil aus dem Raum des Hörers. Wer aus der Chapel ruft, klingt auch im Flur nach Chapel.
- Je weiter weg, desto mehr Hall im Verhältnis zur Stimme. Daran hört man Entfernung besser als an der Lautstärke.
- Beim Gehen durch eine Tür wird über etwa 0,5 s überblendet.
- Hall bekommt eine Obergrenze und einen Regler. Sprache muss verständlich bleiben.

### 3.4 Entfernung

Vorschlag: volle Lautstärke bis 2 m, danach natürlicher Abfall, ab etwa 25 m Weg still. Ein Raum ist rund 10 m breit, man hört also zwei bis drei Räume weit durch offene Türen. Die genaue Raumbreite wird in V1 aus dem Spiel gelesen.

### 3.5 Womit bauen?

| Weg | Dafür | Dagegen |
|---|---|---|
| **Unity je Quelle, Tiefpass selbst gerechnet (eingebaut)** | im Spiel vorhanden, nichts zusätzlich auszuliefern, passt zum Raster | Hall ist einfach, oben und unten hört man kaum heraus |
| Steam Audio | physikalisch genauer, mit Kopfhörer-Raumklang, Apache-2.0-Lizenz | große zusätzliche Bibliothek, braucht das Haus als Geometrie und müsste sie nach jedem Draft erneuern |

Steam Audio bleibt eine spätere Ausbaustufe. Die Engine bekommt deshalb eine schmale Schnittstelle: hinein gehen Ort und Raum, heraus kommen Lautstärke, Grenzfrequenz, Richtung und Hall.

Zuerst laufen nur die Töne und Schritte des **Mitspielers** über die Engine. Alle Töne des Spiels umzubauen wäre ein eigener Schritt. Viele davon hat das Spiel bewusst ohne Ort gemischt, und der Eingriff könnte mehr verschlechtern als verbessern.

## 4. Der Weg der Stimme

```text
Mikrofon → Echo weg → Rauschen weg → Lautstärke angleichen → Spricht jemand? → Opus → Steam
Steam → Puffer → Lücken füllen → Opus auspacken → Klang-Engine (Wände, Hall, Ort) → Kopfhörer
                                                                                        │
             Tonausgabe geht als Vergleich zurück in „Echo weg“ ◄───────────────────────┘
```

Die Reihenfolge ist wichtig. Das Echo muss vor dem Rauschfilter weg: Ein lernender Filter verändert den Ton ständig, und dann passt der Vergleich nicht mehr.

| Baustein | Vorschlag | Warum |
|---|---|---|
| Aufnahme | 48 kHz, mono, Blöcke von 10 ms | Blockgröße, die WebRTC erwartet |
| Echo, Rauschen, Lautstärke | WebRTC Audio Processing | alle drei aus einer Hand, aufeinander abgestimmt |
| Codec | Opus mit 20 ms je Paket, 24 bis 32 kbit/s | mit Auffüllen von Lücken und eingebauter Fehlerkorrektur |
| Übertragung | vorhandener schneller Steam-Kanal, eigene Nachrichtenart mit laufender Nummer | rund 50 kleine Pakete je Sekunde, nur solange jemand spricht |
| Wiedergabe | Ringpuffer in einem fortlaufenden AudioClip | kommt ohne eigenen Code im Ton-Thread aus. Der ist unter IL2CPP heikel |

**Warum nicht einfach Steam Voice?** Steam kann aufnehmen und packen, und die Aufrufe liegen im Spiel schon bereit. Die Dokumentation nennt aber weder Echounterdrückung noch eine Möglichkeit, den Spielton als Vergleich mitzugeben. Als schneller Versuch in V0 und als Notlösung ist es trotzdem nützlich.

### Geprüfte Bibliotheken

| Bibliothek | Lizenz | Befund |
|---|---|---|
| [Concentus 2.2.3](https://www.nuget.org/packages/Concentus) (Opus in reinem C#) | BSD-artig | rund 0,4 MB, Fassung für .NET Standard 2.0 vorhanden und damit mit dem .NET 6 des Mod-Loaders verträglich. Fehlerkorrektur und Lückenfüllen sind enthalten. Langsamer als das Original, für eine Stimme voraussichtlich egal |
| [WebRTC Audio Processing aus SoundFlow 1.4.2](https://www.nuget.org/packages/SoundFlow.Extensions.WebRtc.Apm) | SoundFlow MIT, WebRTC BSD | Die C#-Hülle verlangt .NET 8 und scheidet aus. Die `webrtc-apm.dll` (4,2 MB) hat eigene C-Funktionen, auch für den Vergleichston, und lässt sich direkt ansprechen |
| [RNNoise](https://github.com/xiph/rnnoise) | BSD | Ersatz, falls der Rauschfilter von WebRTC gegen Tastatur und Lüfter nicht reicht |
| DeepFilterNet | vor Nutzung prüfen | klingt in [Messungen](https://arxiv.org/pdf/2305.08227) besser, braucht aber deutlich mehr Rechenzeit |
| [Steam Audio 4.8.1](https://github.com/ValveSoftware/steam-audio) | Apache 2.0 | siehe 3.5 |

Die Lizenztexte müssen im ZIP und auf der Nexus-Seite mitgeliefert werden. Fremde DLLs werden fest auf eine Version mit Prüfsumme gesetzt.

## 5. Typische Probleme und was dagegen hilft

### 5.1 Echo: Der andere hört sich selbst

**Ursache:** Die Stimme kommt beim Hörer aus den Lautsprechern (oder aus einem offenen Kopfhörer), geht in dessen Mikrofon und kommt verspätet zurück. **Das Problem entsteht also immer auf der Seite, die es nicht hört.**

1. **Echounterdrückung mit Vergleichston.** WebRTC bekommt zusätzlich das, was gerade aus den Lautsprechern kommt, und zieht es aus dem Mikrofon ab.
2. **Der richtige Vergleichston** ist das fertige Gemisch mit Musik, Hall und allem, nicht nur die Stimme. Am sichersten nimmt man die Windows-Ausgabe selbst ab (WASAPI-Loopback). Aus Unity heraus fehlen sonst Teile.
3. **Sprechtaste** als Voreinstellung: Ohne Taste geht nichts hinaus, auch kein Echo.
4. **Kopfhörer empfehlen**, einmalig beim Einschalten.
5. **Notbremse:** Ist das Mikrofonsignal dem eben Gehörten noch sehr ähnlich, wird es abgesenkt, und es erscheint ein Hinweis, dem Spieler mit dem Echo Kopfhörer zu empfehlen.

Der Raumhall der Engine darf nie mitgesendet werden. Er entsteht erst beim Hörer.

### 5.2 Beide reden gleichzeitig

Schlechte Echounterdrückung schneidet dann einen ab. Deshalb wird dieser Fall eigens geprüft, und mit Kopfhörern lässt sich die Echounterdrückung abschalten (**Auto / On / Off**).

### 5.3 Rauschen, Tastatur, andere Leute im Zimmer

„Voice Isolation“ sind eigentlich drei verschiedene Aufgaben:

| Aufgabe | Mittel | Grenze |
|---|---|---|
| Gleichmäßiges Rauschen (Lüfter) | Rauschfilter von WebRTC, Hochpass gegen Brummen | funktioniert gut |
| Klicken und Tippen | lernender Filter wie RNNoise, dazu die Sprecherkennung | leises Tippen beim Sprechen bleibt teils hörbar |
| **Andere Stimmen im Raum** | Sprechtaste, Mikrofon nah am Mund, Schwelle für freies Sprechen | **Ein Rauschfilter hilft nicht, er lässt Sprache absichtlich durch** |

Die Stärke bleibt einstellbar (**Off / Low / High**). Zu viel Filter klingt blechern und verschluckt leise Silben. Wer schon NVIDIA Broadcast, Krisp oder Ähnliches nutzt, sollte hier **Off** wählen, denn zwei Filter hintereinander verschlechtern die Stimme.

### 5.4 Spielton landet im Mikrofon

Dasselbe wie Echo und mit demselben Vergleichston gelöst. Außerdem darf freies Sprechen nicht durch laute Musik ausgelöst werden: Die Sprecherkennung arbeitet erst **nach** der Echounterdrückung.

### 5.5 Abgehackte Anfänge und Enden

- Die letzten rund 200 ms werden ständig gepuffert und beim Sprechbeginn mitgeschickt. Sonst fehlt die erste Silbe.
- Nach dem letzten Wort oder dem Loslassen der Taste bleibt das Mikrofon etwa 300 ms offen.
- Kurzes Ein- und Ausblenden verhindert Knacken.

### 5.6 Zu leise, zu laut, übersteuert

Automatische Pegelanpassung **beim Sprecher**, ein Begrenzer gegen Übersteuern und ein Regler für die Stimme des anderen **beim Hörer**. In Sprechpausen darf die Anpassung nicht weiter hochregeln, sonst wird das Zimmer hörbar. Flüstern und Rufen sollen unterscheidbar bleiben, die Anpassung ist deshalb sanft.

### 5.7 Verzögerung

Ziel: **unter 200 ms vom Mund zum Ohr**. Grobe Schätzung:

| Teil | etwa |
|---|---:|
| Aufnahme | 20 bis 60 ms |
| Bearbeiten und Packen | 25 bis 40 ms |
| Netz | 15 bis 60 ms |
| Puffer beim Empfänger | 40 bis 80 ms |
| Ausgabe | 20 bis 50 ms |

Ist die Unity-Aufnahme zu träge, wird direkt über Windows (WASAPI) aufgenommen. Das entscheidet die Messung in V0.

### 5.8 Ruckelnde Leitung und verlorene Pakete

- Anpassender Puffer: 40 ms bei guter Leitung, bis etwa 120 ms bei schlechter.
- Ein fehlendes Paket rekonstruiert Opus aus dem nächsten, sonst wird die Lücke geglättet und nach etwa 100 ms ausgeblendet.
- Zu alte Pakete werden verworfen. Stimme wird **nie** nachgeholt.
- Nach einem Ladebildschirm wird der Puffer geleert, statt Aufgestautes abzuspielen.
- Sprache darf Spielnachrichten nicht verdrängen. Bei Engpässen sinkt zuerst die Sprachqualität.

### 5.9 Uhren laufen auseinander

Zwei Soundkarten laufen nie exakt gleich schnell. Nach langer Zeit läuft der Puffer deshalb leer oder über. Abhilfe: in Sprechpausen einzelne Blöcke auslassen oder einfügen. **Das fällt erst bei Tests von über einer Stunde auf.**

### 5.10 Geräte

- Mikrofon in den Einstellungen wählbar, sonst das Standardgerät.
- Beim Ziehen des Headsets wird gewechselt und gemeldet, ohne Absturz.
- **Bluetooth:** Beim Öffnen des Mikrofons schalten viele Headsets in den Telefonmodus, dann klingt das ganze Spiel dumpf. Dagegen kann der Mod nichts tun, er kann nur darauf hinweisen und ein anderes Mikrofon vorschlagen.
- Ist der Zugriff in Windows gesperrt, kommt nur Stille. Nach einigen Sekunden völliger Stille erscheint ein Hinweis.
- Ein **Mikrofontest** mit Pegelanzeige und Wiedergabe der eigenen Stimme gehört ins Menü.

### 5.11 Doppelte Stimme mit Discord

Sind beide zusätzlich in Discord, hört man jeden doppelt, und der Raumklang ist wirkungslos. Der Hinweis dazu kommt in die Anleitung. Den Steam-Sprachchat kann der Mod beim Sprechen [über Steam stummschalten](https://partner.steamgames.com/doc/features/voice).

## 6. Regeln im Spiel

| Lage | Vorschlag |
|---|---|
| Draften, Computer, Zettel, Karte | Stimme läuft weiter, der Ort bleibt bei der Figur |
| Call it a Day, man schaut zu | Der Zuschauer hört vom Ort des anderen aus. Seine eigene Stimme klingt direkt und ohne Wände |
| Lobby, Tagesübergang, Schlussfilm | beide direkt, ohne Raumklang. Der Film senkt die Stimme nicht automatisch ab |
| Aufzug, Boot, Lore | wie ein Raum, in dem beide sind |
| Chat offen | Die Sprechtaste wird dort als Buchstabe behandelt und öffnet das Mikrofon nicht |
| Freecam | Gehört wird von der eigenen Figur aus, sonst ließe sich lauschen |
| Spiel im Hintergrund | Mikrofon zu, abschaltbar |
| Verbindung weg | Mikrofon sofort zu |

**Einstellung des Hosts:** **Off**, **Proximity** (mit Wänden und Entfernung) oder **Everywhere** (immer gut hörbar). Blue Prince ist ein Rätselspiel, und wer weit auseinander knobelt, will sich vielleicht trotzdem unterhalten.

**Anzeige:** kleines Mikrofon bei eigener Sprache, Zeichen neben dem Namen des Sprechers. Außer Sichtweite verrät es höchstens die Richtung, aus der man ihn ohnehin hört. Untertitel sind nicht geplant.

## 7. Datenschutz und Sicherheit

- Der Voice-Chat ist **aus**, bis jeder ihn für sich einschaltet. Vorher wird das Mikrofon nicht geöffnet.
- Wird gesprochen, sieht man das immer. Mit der Sprechtaste nimmt das Mikrofon schon vorher auf, damit die erste Silbe nicht fehlt. Diese Zehntelsekunden bleiben im Arbeitsspeicher und gehen erst auf Tastendruck hinaus.
- Nichts wird gespeichert, auch nicht im Protokoll. Dort stehen nur Zahlen wie Pegel, Verluste und Verzögerung.
- Stimme geht ausschließlich über Steam an die verbundenen Mitspieler. Bei mehr als zweien reicht der Host sie weiter.
- Stummschalten des anderen wirkt sofort und örtlich.
- Empfangene Pakete werden auf Größe und Anzahl geprüft, bevor sie an den Codec gehen.
- Streamer-Modus: Stimme des anderen auf Wunsch stumm, weil sie sonst im Stream landet.
- Die Nexus-Seite muss Mikrofon und mitgelieferte Bibliotheken nennen.

## 8. Aufbau im Mod

| Teil | Aufgabe |
|---|---|
| `SoundMap` | Räume, Türen und Wege des Schalls |
| `RoomAcoustics` | Tabelle mit Klangart und Material je Raum |
| `SoundField` | Werte je Quelle berechnen und gleiten lassen |
| `VoiceChat` | wann das Mikrofon offen ist, Regeln, Ort der Stimme, Anzeige, `/voice` |
| `Voice/VoiceEngine` | die beiden Threads für Aufnahme und Wiedergabe, Gerätewechsel |
| `Voice/AudioDevice` | Mikrofon, Ausgabe und Vergleichston über Windows (WASAPI) |
| `Voice/VoiceProcessor`, `SpeechDetector` | WebRTC und Sprecherkennung |
| `Voice/VoiceSender`, `VoiceBuffer` | Opus, Reihenfolge, Lücken, Zeitausgleich |
| `Voice/VoiceSpace` | Dämpfung, Richtung und Hall der Stimme |

Aufnahme und Packen laufen in einem eigenen Thread, Auspacken und Wiedergabe in einem zweiten, das Netz in einem dritten, damit ein Ruckler im Spiel keine Aussetzer erzeugt. Unity-Objekte werden nur im Hauptthread angefasst. Fehlt `webrtc-apm.dll` oder lädt sie nicht, fallen nur Echo- und Rauschfilter weg.

**Anders als geplant:** Aufnahme und Wiedergabe gehen direkt über Windows statt über Unity. Das spart Verzögerung, kommt ohne Ton-Code unter IL2CPP aus, und der Vergleichston gegen Echo musste ohnehin von dort kommen. Dafür rechnet der Mod Dämpfung, Richtung und Hall der Stimme selbst, mit den Werten aus `SoundField`. Alles im Ordner `Voice` kennt Unity nicht und lässt sich deshalb mit [tools/voice](../tools/voice/README.md) ohne Spiel prüfen.

**Bildrate:** Ein offenes Mikrofon kostet auf dem Entwicklungsrechner (Laptop, Spiel verdeckt im Hintergrund) etwa 3 von 25 Bildern je Sekunde. Das liegt nicht am Mod: Öffnet ein fremdes Programm das Mikrofon bei abgeschaltetem Voice-Chat, ist der Verlust gleich groß, auch mit abgeschalteten Klangeffekten von Windows. Reines Zuhören kostet nichts Messbares. Deshalb bleibt das Mikrofon zu, solange der andere nicht mithört. Der Mod selbst braucht beim Sprechen 2 % eines Prozessorkerns, neben dem laufenden Spiel bis zu 7 %.

**Verluste (0.21.0):** Jedes Paket trägt das vorige noch einmal mit. Im Prüfstand fehlen bei 5 % verlorenen Paketen danach 4 von 999, bei 15 % sind es 25 von 999. Auch diese Lücken werden überblendet.

## 9. Phasen

### V0 – Vier Versuche

- [x] Liefert das Mikrofon im fertigen Spiel Ton, und mit welcher Verzögerung? Ja, über WASAPI. Unter Last lässt Windows gelegentlich Stücke aus, der Mod füllt sie auf.
- [x] Spielt ein Ringpuffer im AudioClip eine Minute ohne Aussetzer, auch bei Rucklern? Nicht versucht, die Ausgabe läuft über WASAPI in einem eigenen Thread.
- [x] Lässt sich `webrtc-apm.dll` laden, und verschwindet ein eingespieltes Echo? Ja, auf dem Prüfstand mit künstlichem Echo. Mit echten Lautsprechern ist es noch nicht geprüft.
- [x] Wirken Tiefpass und Hall an einer Quelle, die der Mod selbst anlegt? Hall ja. Die Klasse für den Tiefpass hat das Spiel beim Bauen verloren. Der Mod rechnet deshalb je Ton eine dumpfe Fassung voraus und blendet zwischen beiden. Für Sprache muss derselbe Filter laufend rechnen.

**Entscheidung:** Scheitert einer, wird zuerst dafür ein Ersatz gesucht (WASAPI, RNNoise, Steam Voice).

### V1 – Klang-Engine

- [x] Karte aus Räumen und Türen. Zweimal je Sekunde prüft der Mod, welche Durchgänge offen sind
- [x] Weg durch Türen und Dämpfung durch Wände
- [x] Tabelle der Räume, Hall, Überblendung
- [x] Schritte und Töne des Mitspielers laufen darüber. Die Schritte gab es vorher gar nicht, sie klingen nach dem Boden unter der Figur
- [ ] Material je Wand und Türart
- [ ] Nach Gehör einstellen, zu zweit
- [ ] Testansicht, die Weg und Werte einzeichnet (bisher nur im Protokoll der Testfassung)

Gemessen am Ohr mit weißem Rauschen, Spieler in der Entrance Hall:

| Quelle | Lautere Seite | Höhen im Verhältnis zu Tiefen |
|---|---:|---:|
| selber Raum, 2 m links | 0,19 (rechts 0,03) | 18 |
| nächster Raum, offene Tür, 12 m Weg | 0,030 | 19 |
| zwei Räume weiter um die Ecke, 17,5 m Weg | 0,015 | 14 |
| nächster Raum, geschlossene Wand | 0,0007 | 0,006 |

Grenzen: Gepackte und sehr lange Töne (über 5 s) und Dauertöne lassen sich nicht umrechnen. Sie werden wie bisher nur mit der Entfernung leiser.

**Fertig, wenn** man mit geschlossenen Augen sagen kann, aus welcher Tür der andere kommt und ob er im selben Raum ist.

### V2 – Stimme ohne Raumklang

- [x] Aufnahme, Codec, Puffer, Wiedergabe, Sprechtaste, Gerätewahl, Mikrofontest
- [ ] Eine Stunde zu zweit

Auf dem Prüfstand liegt die Verzögerung samt nachgestelltem Netz von 30 ms bei 80 bis 220 ms, je nach Schwankung und Verlust. Im Spiel kamen mit dem nachgestellten Mitspieler alle 1480 Pakete rechtzeitig an.

**Fertig, wenn** zwei Spieler eine Stunde ohne Aussetzer reden und die Verzögerung unter 200 ms liegt.

### V3 – Saubere Stimme

- [x] Echo, Rauschen, Pegel, freies Sprechen
- [ ] Echo mit echten Lautsprechern, zu zweit
- [ ] Notbremse aus 5.1, falls der Filter nicht reicht

**Fertig, wenn** einer über Lautsprecher spielt und der andere sich nicht hört.

### V4 – Proximity

- [x] Stimme an die Figur und in die Klang-Engine, Anzeige, Einstellungen des Hosts
- [x] Regeln aus Abschnitt 6, aber ohne die Ausnahme für den Zuschauer am Tagesende: Dort klingen beide direkt. Im Hintergrund ist das Mikrofon immer zu
- [ ] Kopf oder Hand der Figur bewegt sich beim Sprechen (siehe [Animationen](Animationen_Planung.md))

### V5 – Feinschliff und Veröffentlichung

- [x] Lizenztexte, Anleitungen und Installer
- [ ] Klang der Räume nach Gehör abstimmen, lange Sitzung, Text der Nexus-Seite

## 10. Prüfplan

**Auf einem Rechner:** Der nachgestellte Gast spielt eine Sprachaufnahme statt eines Mikrofons ab. So lassen sich Wege, Dämpfung, verlorene, doppelte und vertauschte Pakete (0, 5, 15 %), schwankende Laufzeit und Rechenzeit wiederholbar messen. Echo lässt sich künstlich in die Aufnahme mischen.

**Nur mit zwei Spielern:**

| Fall | Erwartung |
|---|---|
| Einer über Lautsprecher, Musik laut | kein Echo beim anderen |
| Beide reden gleichzeitig | beide verständlich |
| Tippen, Lüfter, Fernseher im Zimmer | deutlich leiser, Stimme natürlich |
| Tür zwischen beiden geht auf | Stimme wird klar, ohne Sprung |
| Im Kreis durch vier Räume | Richtung stimmt, nichts springt |
| Headset während des Sprechens ziehen | Hinweis, kein Absturz |
| Tageswechsel beim Sprechen | nichts Aufgestautes danach |
| Zwei Stunden am Stück | Verzögerung wächst nicht |

## 11. Größte Risiken

| Risiko | Gegenmittel |
|---|---|
| Ton unter IL2CPP verhält sich anders als in Unity | V0 vor allem anderen |
| Fremde DLL löst Virenscanner oder Nachfragen bei Nexus aus | bekannte Herkunft, Prüfsumme, auf der Seite nennen, abschaltbar |
| Zu starker Hall macht Sprache unverständlich | Obergrenze und Regler |
| Der Raumklang stört beim gemeinsamen Rätseln | **Everywhere** |
| Türzustand der beiden weicht ab | Jeder berechnet mit seinem eigenen Haus, Fehler bleiben so auf den Klang beschränkt |

## 12. Offene Entscheidungen

Die ersten beiden sind seit 0.20.0 so umgesetzt wie vorgeschlagen und lassen sich nach dem Test noch ändern.

1. **Soll man sich auch quer durchs Haus hören können?** Vorschlag: Der Host wählt, voreingestellt ist **Proximity**.
2. **Sprechtaste oder freies Sprechen?** Vorschlag: Sprechtaste `V`, änderbar. Auch [Valve rät](https://partner.steamgames.com/doc/features/voice), beides anzubieten und dauerndes Senden nicht voreinzustellen.
3. **Walkie-Talkies** als Alternative: nah mit Raumklang, fern mit Funkton auf eigener Taste. Reizvoll, aber erst nach V4.
