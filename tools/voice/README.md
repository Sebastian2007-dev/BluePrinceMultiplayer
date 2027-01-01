# Prüfstand für den Voice-Chat

Prüft den Code aus `src/BluePrinceMultiplayer/Voice` ohne Spiel und ohne zweiten Spieler. Es kommt kein Ton aus den Lautsprechern.

```powershell
powershell -File sprache.ps1 <Ordner>   # einmal: zwei Sprachproben mit der Windows-Stimme erzeugen
dotnet build -c Release
dotnet bin/Release/net6.0/VoiceTest.dll <Ordner> <Gruppe>
```

| Gruppe | Prüft |
|---|---|
| `kette` | Mikrofon bis Ohr mit verlorenen, vertauschten und verspäteten Paketen, ungleichen Uhren und Datenmüll: Verzögerung und Ähnlichkeit mit dem Original |
| `echo` | künstliches Echo, Rauschen und gleichzeitiges Reden |
| `raum` | Dämpfung, Richtung und Hall, dazu die Rechenzeit |
| `geraete` | öffnet kurz das echte Mikrofon und die Ausgabe. Gespeichert wird nichts |
| `alles` | alle Gruppen nacheinander |

Jede Zeile beginnt mit `ok` oder `FEHLER`. Die Gruppen sind unabhängig und können gleichzeitig laufen, nur die Rechenzeit in `raum` stimmt dann nicht mehr.
