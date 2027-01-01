# Bewegungen der Spielerfigur

Diese Skripte berechnen `src/BluePrinceMultiplayer/Motions.bin`. Darin stehen nur unsere eigenen Bewegungen als Drehungen gegenüber der Ruhelage. Modell, Skelett und Texturen kommen aus der eigenen Spielinstallation und bleiben auf dem eigenen Rechner (`modell/` ist von Git ausgenommen).

Benötigt werden Blender 4.3 und [UnityPy](https://github.com/K0lb3/UnityPy), installiert mit dem Python von Blender: `python -m pip install --target ../pylibs UnityPy`. Die Pfade zu Spiel und Blender stehen in `uni.py`. Alles in einem Arbeitsordner außerhalb des Projekts ausführen.

| Schritt | Aufruf | Ergebnis |
|---|---|---|
| 1 | `python export.py`, `python tex.py` | Meshes, Skelett und Texturen aus den Spieldateien |
| 2 | `blender -b -P build.py -- v2` | `v2.blend` in Ruhelage |
| 3 | `blender -b -P check.py` | misst Überstrecken, Bodenkontakt und Rutschen |
| 4 | `blender -b -P final.py -- <Ordner>` | `Simon.blend` mit allen Bewegungen und `motions.bin` |
| 5 | `python props.py`, `blender -b -P vorschau.py -- <Ordner>` | `Vorschau.mp4` mit allen Bewegungen und Handlungen |
| 5b | `blender -b -P vorschau.py -- neu <Ordner>` | `Vorschau neu.mp4` nur mit den 21 Bewegungen seit 0.18.0, statt `neu` gehen auch Namen wie `Winken,Hebel` |

Die Handlungen (Draften, Greifen, Karte, Hammer, Power Hammer, Presslufthammer, Werkbank, Graben, Terminal, Teleskop, Streicheln, seit 0.18.0 auch Türen, Hebel, Lesen, Essen, Gesten und mehr) stehen in `act.py`. Dort ist auch festgelegt, welches Werkzeug aus dem Spiel dazugehört und wie es in der Hand liegt. `python props.py` holt die Formen der Werkzeuge für die Vorschau, `blender -b -P actshot.py -- alle` rechnet Bilderbögen und meldet, wenn eine Hand ihr Werkzeug nicht erreicht. Neue Handlungen brauchen am Ende von `ACTS` und in `Motions.Act` denselben Platz.

Die Bewegungen selbst stehen in `gait.py`, dort lassen sich zum Beispiel Schrittlänge, Armschwung und Neigung ändern. Danach Schritt 3 und 4 wiederholen und `motions.bin` nach `src/BluePrinceMultiplayer/Motions.bin` kopieren.
