# Blue Prince Multiplayer

Inoffizieller Koop-Mod für Blue Prince auf Basis von [MelonLoader](https://melonwiki.xyz/). Mehrere Spieler sollen gleichzeitig dasselbe Anwesen erkunden.

**Status:** Phase 0 (Machbarkeit). Der Testmod verbindet zwei Spiele über eine Steam-Lobby und zeigt den Mitspieler als Figur im Anwesen ([Anleitung](docs/Verbindungstest.md)). Gezogene Räume entstehen auch beim Mitspieler; das ist bisher nur auf einem Rechner geprüft. Gegenstände und Fortschritt sind noch getrennt, jeder spielt seinen eigenen Spielstand. **Räume des Mitspielers zählen im eigenen Tag mit und können so in den Spielstand gelangen, wenn der Tag endet. Vorher sichern!**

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

Liegt das Spiel nicht im Standardpfad, `-p:GameDir="D:\Pfad\zu\Blue Prince"` anhängen. Mit `-p:Deploy=true` wird die DLL zusätzlich in den `Mods`-Ordner kopiert.

Die Ausgabe des Mods steht in der MelonLoader-Konsole und in `MelonLoader/Latest.log`.

Vor Tests bitte den Spielstand sichern und andere Mods entfernen, die Raumauswahl oder Spieltempo ändern.

## Hinweis

Dieses Repository enthält keine Spieldateien. Der Mod steht in keiner Verbindung zu Dogubomb oder dem Publisher.
