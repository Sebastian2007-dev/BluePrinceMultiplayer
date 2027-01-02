# Animationen der Spielfigur

**Stand:** 02.01.2027, Version 0.22.0. Auf einem Rechner mit nachgestelltem Mitspieler geprüft. Im Test zu zweit mit 0.21.0 passten einige Bewegungen nicht zum Gegenstand; die Zuordnung ist seitdem überarbeitet.

Der andere soll auf den ersten Blick sehen: **Was macht er gerade, und kann ich mit ihm reden oder ihm helfen?**

## Was die Figur kann

| Bereich | Bewegungen |
|---|---|
| Gehen und Stehen | Stehen, Gehen, Rückwärts, seitlich, Rennen, auf der Stelle drehen |
| Werkzeuge (bis 0.17) | Draften, Greifen, Karte lesen, Hammer, Power Hammer, Presslufthammer, Werkbank, Graben, Computer, Teleskop, Streicheln |
| **Neu: Anfassen** | Tür öffnen, aufschließen (mit Schlüssel), Karte durchziehen, Knopf drücken, Hebel ziehen, Ventil drehen, Deckel heben, Kerze anzünden, etwas hinreichen |
| **Neu in 0.22.0** | Ziehen (Schubladen, Bücher im Regal), Drehen mit den Fingern (Wasserhahn, Gasknopf, Aufziehschlüssel), Anstoßen (Globus). Beim Aufheben greift die Hand dorthin, wo der Gegenstand lag |
| **Neu: länger dauernd** | Zettel lesen (mit Blatt), essen, an Tresor und Rätseln tüfteln, im Boot sitzen, Lore schieben, gießen (mit Kanne) |
| **Neu: Gesten** | Winken (6), Zeigen (7), Daumen hoch (8), Herwinken (9) |
| **Neu: von selbst** | Auf die Uhr sehen, Schultern lockern, nach 22 bis 55 s Stillstand |

Dazu kommt, was für alle gilt:

- **Der Kopf folgt dem Blick.** Im Stehen dreht sich erst der Kopf, ab 50° der ganze Körper.
- **Die Hand trifft das Ziel.** Die angeklickte Stelle wird mitgeschickt, der Arm richtet sich danach. Gemessen: Der Finger liegt auf 1 bis 7 cm genau. Für Tiefes beugt sich die Figur und geht in die Knie.
- **Jeder Fuß steht auf seiner Höhe**, auf Treppen und Schrägen.
- **Gehen löst jede Handlung ab:** Die Beine laufen los, der Arm beendet die Bewegung.

## Wie die Handlung erkannt wird

Jeder eigene Klick in Reichweite läuft durch `ActionSync.Touch`. Der Name des Objekts entscheidet (`Touches`), alles Unbekannte ist ein Knopfdruck. Die Tabelle wurde gegen alle anklickbaren Objekte aus den Spieldaten geprüft. Was lange dauert, steht in `Ongoing`.

## Abweichungen von der Planung

- **Mora-Jai-Kasten:** Der Kasten bleibt im Haus des anderen auf dem Tisch stehen, damit beide daran drücken können. Die Figur beugt sich deshalb darüber, statt ihn in die Hand zu nehmen.
- **Statue tragen:** Das Spiel kennt kein Tragen, nur Nehmen und Abstellen. Beides ist ein Hinreichen.
- **Gelesen wird ein neutrales Blatt**, nicht der echte Zettel. So verrät die Figur nichts, was der andere noch nicht gefunden hat.

## Noch offen

- [x] Schublade, Globus, Kerzenhalter und Wasserhahn am echten Gegenstand angesehen (0.22.0, auf einem Rechner).
- [ ] Zu zweit ansehen: Boot, Lore, Ventile, Hebel und Gießen wurden nur mit nachgestellten Nachrichten gezeigt, nicht am echten Objekt.
- [ ] Sprechen mit kleinen Kopf- und Handbewegungen, zusammen mit Phase V4 des [Voice-Chats](Voice_Chat_Planung.md).
- [ ] Erschöpft stehen, wenn kaum noch Schritte da sind.
- [ ] Im Boot rudern oder steuern statt nur sitzen.

## Neue Bewegung hinzufügen

1. In `tools/animation/act.py` eine Funktion schreiben und **am Ende** von `ACTS` eintragen.
2. Mit `actshot.py` einen Bilderbogen rechnen, danach `final.py`, und `motions.bin` nach `src/BluePrinceMultiplayer/Motions.bin` kopieren.
3. Den Namen an derselben Stelle in `Motions.Act` eintragen. Kommt sie übers Netz, die Obergrenze in `ActionSync.OnMessage` anpassen.
