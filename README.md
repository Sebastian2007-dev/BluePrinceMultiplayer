# Blue Prince Multiplayer

Inoffizieller Koop-Mod für Blue Prince auf Basis von [MelonLoader](https://melonwiki.xyz/). Mehrere Spieler sollen gleichzeitig dasselbe Anwesen erkunden.

**Status:** Testversion 0.21.0 für zwei bis vier Spieler ([Anleitung](docs/Verbindungstest.md)). Alle spielen im Haus des Hosts: Im Hauptmenü gibt es dafür den Punkt MULTIPLAYER mit HOST, JOIN und drei eigenen Profilen, getrennt von den normalen. Der Gast braucht kein Profil, er bekommt zu Tagesbeginn eine Kopie von dem des Hosts. Räume samt Vorrat, Gegenstände, Truhen, Türschlösser, Sicherheitstüren, Stromkreise, Tresore, Hebel, Läden, Labor-Experimente und der dauerhafte Fortschritt sind gemeinsam, und der Tag endet erst, wenn alle fertig sind: Wer vorher „Call it a Day“ wählt oder keine Schritte mehr hat, schaut den anderen über die Schulter. Zu Raum 46 geht es beim ersten Mal nur zusammen, und den Schluss sehen beide. Unter der Erde bewegen sich Lore, Schiebeblöcke, Zahnradbrücke und Aufzüge bei beiden gleich, und im Boot ist Platz für zwei. Auch was man mit einem Gegenstand oder Schlüssel auslöst, gilt für beide: Schließfächer, Mikrochips, Sanctum-Türen, reparierte Hebel und die Statuen in Room 8. Der Vorspann läuft bei beiden gleich, und beim Draften des anderen kann man zuschauen. Man hört auch, wo er ist: Seine Schritte klingen nach dem Boden und kommen durch offene Türen oder dumpf durch die Wand. Auf Wunsch redet man miteinander: Auch die Stimme kommt von dort, wo der andere steht. Die Figur des anderen zeigt, was er tut: Plan lesen, über Räumen grübeln, aufheben, hämmern, graben, werken, am Computer tippen, durchs Teleskop schauen und Hunde streicheln, dazu Türen öffnen, aufschließen, Hebel und Ventile bedienen, Knöpfe drücken, lesen, essen und am Rätsel tüfteln, mit den echten Gegenständen aus dem Spiel in der Hand. Sie schaut dorthin, wohin er schaut, und mit 6 bis 9 winkt, zeigt, lobt oder ruft man. In der Lobby stehen alle mit Bild und Namen; der Name ist frei wählbar, und ein Streamer-Modus verbirgt Steam-Namen und -Bild. Der Host legt fest, ob die Schritte geteilt werden, ob die Figuren aneinander stoßen, ob sie Schlüssel, Edelsteine und Gold teilen, ob beide ein gemeinsames Inventar haben oder wo sie Gegenstände tauschen können, und wer beitreten darf. Getauscht wird wie im Spiel üblich: den anderen ansehen und anklicken. Mit T (änderbar) öffnet sich ein Chat, in dem auch die Meldungen des Mods stehen. Zum Testen nimmt er Befehle wie `/freecam`, `/tp`, `/give` und `/room` an, auch allein im normalen Spiel ([Liste](docs/Verbindungstest.md#befehle-zum-testen)). Die Karte zeigt, wo der andere ist, wohin er draftet und auf welchen Raum er dabei zeigt. Was der andere am Computer tut, sieht man auf dessen Bildschirm. Zu zweit gespielt wurde zuletzt 0.17.2, zwei Tage lang. Nicht alles aus 0.15.0 bis 0.17.1 kam dabei vor, und die Korrekturen aus 0.17.3 und alles ab 0.18.0 (Bewegungen, Raumklang, Voice-Chat, drei und vier Spieler) sind nur auf einem Rechner geprüft ([Einzelheiten](docs/Verbindungstest.md)). **Vorher trotzdem den Spielstand sichern!**

- [Spielkonzept](docs/Blue_Prince_Multiplayer_Spielkonzept.md)
- [Entwicklungsplan](docs/Blue_Prince_Multiplayer_Entwicklungsplan.md)

## Voraussetzungen

- Eigene Steam-Installation von Blue Prince (untersucht: Version 1.1.10.29)
- MelonLoader 0.7.3, das Spiel damit mindestens einmal gestartet
- .NET SDK 6 oder neuer

## Bauen

Am einfachsten per Doppelklick auf `build-install.bat`: baut den Mod und kopiert ihn in den `Mods`-Ordner. Ein anderer Spielpfad lässt sich als Argument übergeben: `build-install.bat "D:\Pfad\zu\Blue Prince"`.

`paket-bauen.bat` baut die ZIP-Datei für Mitspieler nach `dist`, samt Installer für MelonLoader und Mod.

Nur bauen, ohne zu installieren:

```powershell
dotnet build src/BluePrinceMultiplayer -c Release
```

Liegt das Spiel nicht im Standardpfad, `-p:GameDir="D:\Pfad\zu\Blue Prince"` anhängen. Mit `-p:Deploy=true` wird die DLL zusätzlich in den `Mods`-Ordner kopiert, der Filter für den Voice-Chat nach `UserLibs`.

Die Ausgabe des Mods steht ausführlich in `UserData/BluePrinceMultiplayer.log` im Spielordner, in der MelonLoader-Konsole nur das Wichtigste.

Vor Tests bitte den Spielstand sichern und andere Mods entfernen, die Raumauswahl oder Spieltempo ändern.

## Hinweis

Dieses Repository enthält keine Spieldateien. Der Mod steht in keiner Verbindung zu Dogubomb oder dem Publisher.
