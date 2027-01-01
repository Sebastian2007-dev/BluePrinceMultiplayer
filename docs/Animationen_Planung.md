# Animationen der Spielfigur: Was noch fehlt

**Stand:** 01.01.2027, nur Planung. Grundlage sind die anklickbaren Objekte und Zustände aus den Spieldaten (Version 1.1.10.29).

Der andere soll auf den ersten Blick sehen: **Was macht er gerade, und kann ich mit ihm reden oder ihm helfen?** Daran richtet sich die Reihenfolge aus, nicht an der Zahl der Animationen.

## Schon vorhanden

- **Bewegung:** Stehen, Gehen, Rückwärts, seitlich links und rechts, Rennen
- **Handlungen:** Draften, Greifen, Karte lesen, Hammer, Power Hammer, Presslufthammer, Werkbank, Graben, Computer, Teleskop, Streicheln (hoch und tief)
- **Ohne eigene Bewegung:** Schweben in der Freecam

## Stufe 1: Häufig und heute sichtbar falsch

Hier steht die Figur bisher still, während etwas passiert.

| Animation | Wann | Auslöser im Spiel |
|---|---|---|
| **Tür öffnen** | vor fast jedem neuen Raum | `Door Code` nach „Open Sesame“ |
| **Tür aufschließen**, Schlüssel in der Hand | verschlossene Türen, Vault, Schließfächer | `Lock Check`, `Vault Key`, `Locker Trigger` |
| **Karte durchziehen** | Sicherheitstüren | `Key Reader`, `Keycard Switch` |
| **Lesen**, Zettel oder Buch in der Hand | Briefe, Notizen, Bücher. Dauert lange und kommt ständig vor | Objekte mit „- doc“, `Book - Gameplay`, geöffnete Ansicht |
| **Hebel ziehen** | Wandhebel, Great Hall, Pump Room, Greenhouse | `Wall Lever`, `PUMP - lever`, `Giant Switch Lever` |
| **Knopf drücken** | Aufzüge, Pumpen, Schalter | `Button`, `Pump Button`, `Key Button` |
| **Truhe öffnen** ohne Hammer | Truhen mit Schlüssel, Deckel | `Trunk Code`, `Lid` |
| **Essen** | Obst, Cupcake, Mahlzeit im Dining Room | `APPLE`, `BANANA`, `CUPCAKE` |

## Stufe 2: Rätsel und besondere Orte

| Animation | Wann | Auslöser im Spiel |
|---|---|---|
| **Kasten in beiden Händen drehen und drücken** | Mora-Jai-Kasten | Aufheben und Tasten sind schon abgeglichen |
| **Am Zahlenschloss drehen** | Tresore, Zeitschloss | Tresor-Ansicht, `Clock Hands` |
| **Rad oder Ventil drehen**, beidhändig | Ventile, Gashähne, Kurbeln | `VALVE`, `Gas KNOB`, `crankLEVER` |
| **Im Boot sitzen**, einer rudert oder steuert | Reservoir | Bootsfahrt, Sitzplätze sind schon abgeglichen |
| **Lore schieben** | Tunnel | die Lore ist schon abgeglichen |
| **Kerze oder Fackel anzünden** | Chapel, Tomb, Burning Glass | `Candle Trigger`, `Torch` |
| **Statue tragen und abstellen** | Room 8 | `roomstatue-…` |
| **Auf die Dartscheibe tippen** | Rätsel im Billiard Room | `Darts - First Collider` |
| **Automat ziehen, am Tisch spielen** | Casino | `Slot Machine`, `Roulette` |
| **Mikrochip einsetzen, Sicherung umlegen** | Säulen, Sicherungskasten | `Microchip`, `Breaker` |
| **Gießen** | Gießkanne | Gegenstand `WATERING CAN` |
| **Bezahlen und entgegennehmen** | Läden, Trading Post | `Checkout Card` |
| **Gegenstand überreichen** | Tausch zwischen den Spielern | Tausch im Mod |

## Stufe 3: Lebendige Figur

| Animation | Nutzen |
|---|---|
| **Kopf folgt dem Blick**, Oberkörper leicht mit | größte Wirkung für wenig Aufwand, man sieht, worüber der andere spricht |
| **Auf der Stelle drehen** mit Schritten | verhindert das Rutschen der Füße |
| **Treppen**: Füße auf die Stufe setzen | dieselbe Technik hilft auf Schrägen und im Inner Sanctum |
| **Zeigen, Winken, Daumen hoch, Herwinken** | Verständigung ohne Chat. Braucht eigene Tasten |
| **Umschauen, Gewicht verlagern, auf die Uhr sehen** | Abwechslung beim Stehen |
| **Sprechen**: kleine Kopf- und Handbewegungen | erst mit dem [Voice-Chat](Voice_Chat_Planung.md), gesteuert von dessen Lautstärke |
| **Erschöpft stehen** | letzte Schritte, Ende des Tages |
| **Sitzen und warten** | nach Call it a Day, falls die Figur sichtbar bleiben soll |
| **Gemeinsam ziehen** | Antechamber und Raum 46 beim ersten Mal |

Ob Ducken und Springen nötig sind, ist offen: In den Spielzuständen kommt beides nicht vor, die Steuerung selbst wurde darauf noch nicht geprüft.

## Mit wenigen Bausteinen viel abdecken

Nicht jede Zeile braucht eine eigene Animation. **Sieben Grundbewegungen** decken den größten Teil von Stufe 1 und 2 ab:

| Baustein | Verwendung |
|---|---|
| Hand ausstrecken, Ziel einstellbar | Türgriff, Knopf, Sicherung, Mikrochip, Kerze |
| Etwas Kleines drehen | Schlüssel, Zahlenschloss, Gashahn |
| Ziehen mit einer Hand, Höhe einstellbar | alle Hebel, Automat, Karte durchziehen |
| Drehen mit beiden Händen | Ventil, Kurbel |
| Etwas vor sich halten und ansehen | Brief, Buch, Mora-Jai-Kasten, Statue |
| Hand zum Mund | Essen |
| Sitzen | Boot, Warten |

Nötig ist dafür, dass die **Hand das echte Ziel erreicht**. Die Stelle des angeklickten Objekts wird mitgeschickt, und der Arm richtet sich danach. Für Computer, Teleskop und Streicheln überträgt der Mod schon eine solche Stelle.

## Reihenfolge der Umsetzung

- [ ] A: Kopf folgt dem Blick, Hand zum Ziel. Grundlage für alles Weitere
- [ ] B: Tür, Schlüssel, Karte, Knopf, Hebel
- [ ] C: Lesen mit Zettel oder Buch, Mora-Jai-Kasten
- [ ] D: Truhe, Essen, Zahlenschloss, Ventil
- [ ] E: Sitzen im Boot, Lore schieben, Statue, Dartscheibe, Casino, Kerzen, Gießen
- [ ] F: Gesten, Treppen, Drehen auf der Stelle, Abwechslung beim Stehen
- [ ] G: Sprechen, zusammen mit Phase V4 des Voice-Chats

## Worauf achten

- Kurze Handlungen dauern so lange wie im Spiel. Die Figur darf nicht noch an der Tür stehen, wenn der Spieler schon weitergeht, deshalb muss Gehen jede Handlung sauber abbrechen.
- Die Nummer der Handlung geht übers Netz. Neue kommen ans Ende, und die Grenze beim Empfang (heute `Pet`) muss mitwachsen.
- Gegenstände in der Hand kommen wie bisher aus der eigenen Spielinstallation und nicht ins Repository.
- Jede Animation vorher in Blender prüfen (`tools/animation`): Hand am Ziel, nichts überstreckt, Füße am Boden.
