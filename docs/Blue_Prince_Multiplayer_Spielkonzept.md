# Blue Prince Multiplayer – Spielkonzept

**Stand:** 29. Dezember 2026  
**Status:** Konzept und Anforderungen, noch keine Implementierung  
**Projektname:** Blue Prince Multiplayer (Arbeitstitel)

## 1. Vision

Blue Prince soll durch einen inoffiziellen Multiplayer-Mod um ein echtes gemeinsames Spielerlebnis erweitert werden. Statt nebeneinander im Singleplayer zu spielen, erkunden mehrere Spieler gleichzeitig dasselbe Anwesen, treffen eigene Entscheidungen, bewegen sich unabhängig voneinander und beeinflussen eine gemeinsame Spielwelt.

Das Grundspiel, seine Räume, Rätsel, Entdeckungen, Fortschrittsmechaniken und Atmosphäre sollen erhalten bleiben. Multiplayer ist eine Erweiterung des vorhandenen Spiels, kein eigenständiger Nachbau. Alle Teilnehmer benötigen eine eigene kompatible Spielinstallation und den Mod. Der Mod soll keine Original-Spielinhalte mitliefern.

Das erste Ziel ist Shared Mansion im Koop. Ein langfristiges Ziel ist eine erweiterbare Multiplayer-Grundlage, auf der weitere kooperative und kompetitive Regeln aufgebaut werden können.

### Verbindliche Designprinzipien

- Ein gemeinsames Anwesen pro Shared-Mansion-Sitzung, nicht eine Kopie pro Teilnehmer.
- Jeder aktive Spieler handelt selbstständig.
- Gleichzeitige Raumauswahl ist ein Kernfeature, kein abwechselndes Ziehen von Räumen.
- Die Ressourcen und Aktionen mehrerer Spieler dürfen das Spiel nicht durch Duplikationen oder widersprüchliche Zustände beschädigen.
- Konfigurierbare Regeln, wo unterschiedliche Gruppen unterschiedliche Vorlieben haben.
- Keine feste Anzahl an Spielern in der Spiellogik. Entwicklung und Balance konzentrieren sich auf 2–4, mit Unterstützung bis 8.
- Keine obligatorische Portweiterleitung für den vorgesehenen Steam-Standardbetrieb, sofern die technische Machbarkeit bestätigt wird.
- Der normale Singleplayer und die Spielprofile bleiben nutzbar.

Die Anforderungen in den Abschnitten 2–12 bilden das besprochene Zielbild. Details, die noch nicht entschieden wurden, sind als **Vorschlag** oder **offen** gekennzeichnet.

## 2. Spielmodi

| Modus (Arbeitstitel) | Beschreibung | Ziel |
|---|---|---|
| Shared Mansion – Coop | Alle Spieler erkunden dasselbe Anwesen und arbeiten zusammen. | Erste vollständige Version |
| Shared Mansion – Competitive | Mehrere Spieler teilen sich das Anwesen, verfolgen aber konkurrierende Ziele. | Nach stabilem Koop |
| Parallel Mansion | Spieler haben getrennte Anwesen, können aber ausgewählte Entdeckungen oder Fortschritte teilen. | Später |
| Seed Race | Spieler starten mit vergleichbaren Zufallsbedingungen und treten gegeneinander an. | Später |
| Asymmetric Coop | Spieler übernehmen unterschiedliche Aufgaben, z. B. Erkundung und Planung. | Später |

Die genauen kompetitiven Siegbedingungen, Sabotageregeln und Rollen werden bewusst erst später entworfen. Ein gemeinsames Regel- und Sitzungssystem soll ihre spätere Implementierung ermöglichen, ohne dafür schon jetzt die gesamte Logik zu schreiben.

## 3. Spielerzahl

- **2–4 Spieler:** Hauptziel für Entwicklung, Stabilität, UI und Balance.
- **5–8 Spieler:** Unterstützte größere Gruppen, etwa für Creator- oder Community-Projekte.
- **9 und mehr:** Experimentell, sofern Plattform und Leistung es erlauben. Keine absichtlich auf acht Spieler fest verdrahtete Core-Logik, aber keine Stabilitäts- oder Balancegarantie.
- **1 Spieler:** Host kann allein in seiner Lobby sein und später weitere Spieler aufnehmen. Der reguläre Singleplayer bleibt davon getrennt.

Die Lobby kann eine maximale Teilnehmerzahl festlegen. Diese Arbeitsgrenze schließt aktive Teilnehmer, verbundene Zuschauer und für Reconnects reservierte Plätze ein. Die tatsächlich erreichbare Maximalgröße hängt unter anderem von Steam, Leistung, Netzlast und Spielmechaniken ab. „Dynamisch skalierbar“ bedeutet daher nicht buchstäblich unendlich viele gleichzeitige Verbindungen.

**Vorschlag:** Die stabile Standardoberfläche bietet maximal acht Plätze an; höhere Werte können zu Testzwecken gesondert zugelassen werden.

## 4. Lobby und Verbindung

### 4.1 Ablauf

1. Der Host startet das Spiel und wählt Multiplayer.
2. Er wählt ein normales eigenes Profil und erstellt eine Lobby.
3. Er legt Spielmodus, Teilnehmerzahl und Spielregeln fest.
4. Andere Spieler treten über Einladung, Freundesliste, Lobby-ID oder einen optionalen Lobby-Browser bei.
5. Die Teilnehmer werden über ihre eindeutige Plattformidentität erkannt. Anzeigenamen sind nicht die technische Identität.
6. Der Host startet den gemeinsamen Tag.
7. Spieler können während des Tages beitreten oder nach einer Unterbrechung zurückkommen; dabei gelten die Regeln aus Abschnitt 10.
8. Am Ende eines Tages beginnt die Gruppe den nächsten gemeinsamen Tag oder beendet das Spiel.

### 4.2 Verbindung

Steam soll die Standardlösung für die Verbindung sein. Ziel sind Steam-Lobbys, Steam-Freundeseinladungen und Steam-P2P-Verbindungen mit Steam Datagram Relay, ohne dass Spieler eine öffentliche IP-Adresse oder Router-Portweiterleitung benötigen.

Der Host ist weiterhin ein gewöhnlicher Spieler, dessen Spielinstanz die gemeinsame Sitzung verwaltet. Steam hostet nicht die Spielwelt. Die Nutzung der vorhandenen Steam-App-ID von Blue Prince ist technisch noch zu prüfen.

Die Multiplayer-Architektur soll weitere Verbindungen grundsätzlich zulassen: LAN, Direct IP und eventuell einen eigenen Relay-Dienst. Diese sind Alternativen, keine Verpflichtung für die erste Veröffentlichung.

### 4.3 Lobbyverwaltung

Der Host darf:

- Teilnehmer einladen und die Lobby verwalten.
- Einstellungen innerhalb zulässiger Zeitpunkte verändern.
- Spieler kicken.
- Die Sitzung schließen.

**Vorschlag:** Private/Freunde-Lobbys zuerst, öffentliche Lobbys später. Regeländerungen, die bereits verteilte Ressourcen oder Schrittzahlen beeinflussen, werden erst am nächsten Tagesstart wirksam.

Wenn der Host die Lobby verlässt oder die Host-Verbindung dauerhaft ausfällt, wird die Spielsitzung geschlossen. Es findet keine automatische Host-Migration statt. Ein anderer Spieler kann den Host-Spielstand nicht übernehmen. Mitspieler erhalten eine verständliche Meldung und kehren zum Hauptmenü zurück.

## 5. Spieler im Anwesen

Jeder aktive Spieler besitzt:

- Eine eigene Position, Blickrichtung und Kamera.
- Einen eigenen steuerbaren Charakter mit eigener Bewegung.
- Einen sichtbaren Charakter für andere Spieler und einen Namen darüber.
- Eigenen Tagesstatus, verbleibende Schritte, Inventar und individuelle Effekte, soweit die jeweilige Spielregel nichts anderes vorsieht.

Spieler dürfen sich frei aufteilen, verschiedene Räume gleichzeitig besuchen und unabhängig Türen öffnen, interagieren und Entscheidungen treffen. Das Anwesen wird dabei für alle konsistent erweitert.

### Spielermodelle

Für die erste Version sehen alle Charaktere gleich aus. Ein einheitliches, eigenes bzw. zulässig verwendbares Modell genügt. Die Namen über den Figuren sorgen für Unterscheidbarkeit. Individuelle Modelle, Skins, Farben und weitere Kosmetik können später ergänzt werden.

Die Bewegung und wichtige Animationen werden für andere Spieler dargestellt. Die exakte Darstellung von gehaltenen Gegenständen und komplexen Interaktionsanimationen ist nicht Teil des ersten Netzwerkprototyps.

### Kollisionen

Spieler besitzen grundsätzlich physische Kollisionen und können sich dadurch gegenseitig behindern. Der Host kann diese Funktion ein- und ausschalten.

Wenn Spielerkollision deaktiviert ist, sollen nur Kollisionen zwischen Spielern entfallen; normale Kollisionen mit der Spielwelt bleiben erhalten. Zuschauer und nicht verbundene Charaktere blockieren keine Wege. Die genaue Physiklösung und Behandlung von Engstellen werden getestet.

## 6. Schritte und Zuschauermodus

### 6.1 Verteilung der Schritte

Die verwendete Basisschrittzahl soll aus dem normalen Fortschritt des Host-Profils bzw. der regulären Tagesberechnung stammen. Die im Gespräch genannten Werte (50 Schritte bzw. 70 mit Orchard) sind Beispiele und werden anhand der tatsächlichen Spielmechanik verifiziert.

| Einstellung | Verhalten |
|---|---|
| Full Steps | Jeder aktive Teilnehmer erhält seine vollständige reguläre Schrittzahl. |
| Distributed Steps | Das gemeinsame reguläre Startbudget wird auf die zum Tagesbeginn aktiven Spieler verteilt. Bei zwei Spielern entspricht das einer Halbierung. |
| Custom Steps | Optionale spätere Einstellung: Host gibt eine eigene Schrittzahl vor. |

**Vorschlag zur Verallgemeinerung:** Bei mehr als zwei Spielern wird das Budget durch die Anzahl der aktiven Teilnehmer geteilt. Nicht ganzzahlige Beträge werden so aufgeteilt, dass die Summe erhalten bleibt. Die Vergabe von Restschritten soll fair und reproduzierbar sein, etwa rotierend über mehrere Tage.

Beispiel für 50 reguläre Startschritte:

| Spieler | Full Steps je Spieler | Distributed Steps |
|---:|---:|---|
| 2 | 50 | 25 + 25 |
| 3 | 50 | 17 + 17 + 16 |
| 4 | 50 | 13 + 13 + 12 + 12 |
| 8 | 50 | 7 + 7 + 6 + 6 + 6 + 6 + 6 + 6 |

Die verteilten Schritte werden nach Tagesbeginn nicht aufgrund eines Disconnects oder eines neuen Zuschauerbeitritts neu berechnet. Ein Reconnect gibt keine frischen Schritte. Boni, Strafen und besondere Änderungen während des Tages müssen passend zur Vanilla-Mechanik auf den betroffenen Spieler oder die Gruppe angewendet werden; das konkrete Verhalten wird pro Mechanik untersucht.

### 6.2 Keine Schritte mehr

Wenn die normalen Bedingungen für das Ausscheiden eines Spielers erreicht sind, erhält er eine zum Spiel passende, neu formulierte Meldung und wechselt für den Rest dieses Tages in den Zuschauermodus.

Beispieltext (noch nicht final): „Your journey ends here, but the mansion still holds its secrets.“

- Der Spieler darf weiterhin im Multiplayer bleiben.
- Er kann zwischen den Perspektiven der übrigen aktiven Spieler wechseln, ähnlich dem Beobachten von Teammitgliedern in einem FPS.
- Er führt keine Weltinteraktionen aus und erhält keine neuen Gegenstände oder Schritte.
- Seine Figur blockiert keine aktiven Spieler.
- Sein Ausscheiden beendet den Tag für die anderen nicht.
- Ein Host, der ausgeschieden ist, bleibt technisch Host und hält die Sitzung am Laufen.

Am nächsten Tag wird der Spieler wieder normal aktiv, sofern er weiterhin Teilnehmer der Sitzung ist. Die Zuschauerregeln für kompetitive Modi können später abweichen; insbesondere darf Zuschauern nicht automatisch ein unfairer Informationsvorteil eingeräumt werden.

## 7. Raumgenerierung und gemeinsam genutzter Raumpool

### 7.1 Gemeinsames Anwesen

Jeder neu gewählte Raum wird zu einem Bestandteil derselben Spielwelt. Alle Spieler erhalten dieselbe Raumposition, Orientierung, Verbindungen und spielrelevanten Zustände. Ein Spieler, der später eine bereits generierte Verbindung öffnet, findet denselben Raum vor und zieht nicht erneut für diese Position.

Die Mechanismen des Grundspiels zur Raumauswahl, zu Bedingungen und Gewichtungen sollen so weit wie möglich bestehen bleiben. Multiplayer-spezifische Regeln ergänzen diese, statt sie pauschal durch eine neue Raumgenerierung zu ersetzen.

### 7.2 Unabhängige und parallele Raumauswahl

Spieler A und Spieler B können gleichzeitig an unterschiedlichen Türen stehen und Raumoptionen erhalten. Beide treffen ihre Auswahl wie im Singleplayer für sich. Sie müssen nicht darauf warten, dass der andere seine Auswahl abschließt.

Ein angebotener Raum belegt während der offenen Auswahl ein Vorkommen im gemeinsamen Raumpool:

- Hat der Pool nur ein Vorkommen eines Raums, kann er nicht gleichzeitig in einer zweiten aktiven Auswahl erscheinen.
- Sind mehrere Vorkommen verfügbar, darf er entsprechend oft angeboten werden.
- Ein gewähltes Vorkommen geht in den Zustand über, den die normalen Spielregeln nach Auswahl vorsehen.
- Nicht gewählte Optionen werden wieder verfügbar, soweit die Vanilla-Regeln dies zulassen.
- Bei einem Reroll werden die bisherigen Reservierungen freigegeben und die neue Auswahl regelkonform reserviert.
- Ein Abbruch der Auswahl, Disconnect oder Kick muss verwaiste Reservierungen auflösen.

Beispiel: Spieler A erhält die Optionen X, Y, Z. Spieler B kann X, Y und Z nicht bekommen, wenn von ihnen jeweils nur ein Vorkommen vorhanden ist. Gibt es Z zweimal, kann das zweite Vorkommen bei B angeboten werden. Wählt A X, stehen die übrigen zulässigen Optionen wieder zur Verfügung.

Die Freigabe und erneute Vergabe bei einem Reroll bilden einen zusammengehörigen Vorgang. Niemand soll eine bereits bestätigte Auswahl allein wegen Netzwerkverzögerungen nachträglich verlieren.

### 7.3 Zwei Spieler wählen für dieselbe Zielposition

Das ist ein anderer Konflikt als die Reservierung des Raumpools: Auch wenn beide gültige Angebote erhalten, kann eine Position am Ende nur mit einem Raum belegt werden.

**Vorschlag:** Die erste vom Host gültig bestätigte Platzierung gewinnt. Die zweite Auswahl wird sauber beendet oder auf den nun bestehenden Raum umgeleitet; ihre Reservierungen werden freigegeben. Nicht ausgeführte Aktionen dürfen keine unbeabsichtigten Kosten oder den Verlust von Gegenständen verursachen. Die genaue Kostenerstattung hängt von den tatsächlich verwendeten Vanilla-Aktionsgrenzen ab.

### 7.4 Weitere Sonderfälle

Bei unzureichenden verfügbaren Raumoptionen, Sonderräumen, veränderten Raumgewichten, gesperrten Türen, Räumen außerhalb des regulären Rasters oder skriptgesteuerten Raumänderungen wird die jeweilige Vanilla-Regel untersucht. Kein künstliches Duplizieren von Räumen, kein automatisches Umgehen von Voraussetzungen. Bei einer Situation, die nur durch andere aktive Reservierungen entsteht, soll das Spiel verständlich warten oder eine regelkonforme Auswahl anbieten.

## 8. Inventar, Ressourcen und Interaktionen

Für die erste Umsetzung ist ein individuelles Inventar pro Spieler das Arbeitsmodell.

Gegenstände können zwischen Spielern getauscht werden. Der Host kann Gegenstandstausch deaktivieren. Es muss dabei ausgeschlossen sein, dass ein Item gleichzeitig in zwei Inventaren vorhanden ist oder verloren geht, nur weil beide Spieler eine Aktion gleichzeitig bestätigen.

**Vorschlag:** Sicherer direkter Transfer als erste Umsetzung. Ob auch Ablegen, Aufheben, ein Handelsfenster oder andere Arten der Übergabe möglich sind, wird anhand der Mechanik und des UI-Aufwands entschieden.

### 8.1 Weltzustände

- Ein einmalig vorhandener Weltgegenstand verschwindet nach erfolgreichem Aufheben für alle.
- Türen und gemeinsam wirksame Schalter, Zustände oder Änderungen an Räumen werden synchronisiert.
- Gemeinsame Rätselzustände werden dort synchronisiert, wo es sich um dieselbe physische Einrichtung oder denselben globalen Fortschritt handelt.
- Spielerbezogene Hinweise, UI-Ansichten, Wahrnehmung und lokale Effekte müssen nicht zwangsläufig für alle übertragen werden.
- Gegenstandsvoraussetzungen werden anhand des tatsächlichen Inventars und des Zustands des handelnden Spielers geprüft.
- Permanente Fortschritte gehören weiterhin dem Host-Profil.

### 8.2 Ressourcenregeln (offen)

Für Münzen, Schlüssel und Edelsteine ist noch nicht endgültig entschieden, ob sie individuell, gemeinsam oder konfigurierbar verwaltet werden. Die Architektur soll beides ermöglichen. Als provisorisches Entwicklungsmodell sind individuelle Ressourcen naheliegend; die endgültigen Spielregeln und Balance werden separat festgelegt.

Spezielle Ressourcen, einzelne unverzichtbare Questgegenstände, nicht übertragbare Objekte und der Umgang mit Inventaren gekickter oder dauerhaft ausgeschiedener Spieler werden vor Implementierung der jeweiligen Mechaniken entschieden. Kein automatischer Ressourcentransfer an einen neuen Teilnehmer.

## 9. Tageswechsel

Ein gemeinsamer Tag endet erst, wenn alle relevanten Teilnehmer das Tagesende bestätigt haben.

- Spieler können ihren Tag freiwillig beenden.
- Spieler, die keine Schritte mehr haben, treten in den Zuschauermodus ein.
- Spieler können erkennen, wer weiterhin aktiv ist und wer das Tagesende bestätigt hat.
- Solange ein anderer Spieler noch aktiv erkundet und nicht bestätigt hat, wird die Welt nicht zurückgesetzt.
- Der Host führt den eigentlichen gemeinsamen Tageswechsel durch.
- Der nächste Tag nutzt den aktualisierten Fortschritt des Host-Profils und setzt die tagesbezogenen Spielzustände entsprechend den Regeln des Grundspiels zurück.
- Neue wartende Zuschauer werden beim nächsten Tagesbeginn aktiv.

**Vorschlag zur Ready-Regel:** Verbundene Teilnehmer, die zu Tagesbeginn aktiv waren, bestätigen das Tagesende auch dann, wenn sie bereits Zuschauer sind. Neu beigetretene Zuschauer sind für diesen Tag nicht stimmberechtigt. Getrennte oder gekickte Spieler blockieren den Wechsel nicht. Ob ein ausgeschiedener Spieler automatisch als bereit gilt oder ausdrücklich bestätigen muss, bleibt eine UI-/Designentscheidung; Ziel ist, die vereinbarte gemeinsame Bestätigung nicht zu umgehen.

Ein Tageswechsel ist ein einmaliger gemeinsamer Vorgang. Gleichzeitige Bestätigungen, Reconnects und Beitritte an der Tagesgrenze werden eindeutig dem alten oder neuen Tag zugeordnet.

## 10. Disconnect, Reconnect, Kick und Late Join

| Ereignis | Erwartetes Verhalten |
|---|---|
| Ungeplanter Disconnect eines Teilnehmers | Sein Platz und persönlicher Tageszustand bleiben bis zum Tagesende reserviert. |
| Reconnect innerhalb desselben Tages | Er erhält genau seinen vorherigen Zustand zurück. |
| Tag endet vor Reconnect | Unbeanspruchte Platzreservierung wird freigegeben. |
| Kick durch Host | Platz wird sofort frei; ursprüngliche Reservierung erlischt. |
| Neuer Spieler tritt während des Tages bei | Zuschauer bis zum nächsten Tagesbeginn. |
| Beitritt in die Lobby vor dem Tagesstart | Regulärer aktiver Teilnehmer beim Start. |
| Rückkehr nach Ablauf der Reservierung | Neuer Beitritt nach den normalen Regeln. |
| Host verlässt die Sitzung | Lobby und Spielsitzung werden geschlossen. |

Die Wiederherstellung umfasst Position, Orientierung, verbleibende Schritte, Inventar, Ressourcen, Effekte, Zuschauer-/Ready-Status und sonstige relevante individuelle Tagesdaten. Der Host bleibt für diese Daten verantwortlich. Ein Reconnect ist keine Möglichkeit, Tagesressourcen zurückzusetzen, Gegenstände zu duplizieren oder weitere Raumoptionen zu erhalten.

Offene Raumangebote dürfen nicht durch einen getrennten Spieler blockiert bleiben. Ihre Behandlung beim Reconnect muss fair sein: gespeicherte Angebote dürfen nur erneut angezeigt werden, wenn sie noch gültig reserviert werden können. Ansonsten wird die Auswahl nach normaler Regel neu aufgebaut, ohne kostenlose Rerolls zu ermöglichen.

Ein neu beigetretener Spieler sieht das bereits generierte Anwesen im Zuschauermodus, kann aber keine spielrelevanten Aktionen ausführen. Beim nächsten Tag erhält er sein reguläres Startinventar und seine Schrittzahl nach den dann geltenden Regeln.

**Offen:** Ob ein freiwilliges Verlassen wie ein Disconnect behandelt wird, wie lange ein kurzer Wiederverbindungsversuch der Host-Verbindung toleriert wird und wie individuelle Ressourcen nach Kick oder endgültigem Abgang behandelt werden. Ein Kick ist nicht automatisch ein dauerhafter Bann; die Host-Lobbyregeln können einen erneuten Beitritt verhindern oder erlauben.

## 11. Spielstände, Fortschritt und Vanilla-Kompatibilität

Der Host nutzt ein normales Blue-Prince-Profil. Der dauerhafte Fortschritt der Multiplayer-Sitzung wird ausschließlich diesem Profil zugeordnet.

- Mitglieder übernehmen beim Beitritt den relevanten Welt- und Fortschrittszustand des Hosts.
- Sie verwenden nicht ihren eigenen lokalen Spielstand als Basis für die Sitzung.
- Ihre lokalen Singleplayer-Profile werden durch die Multiplayer-Sitzung nicht verändert.
- Räume, freigeschaltete Möglichkeiten, Fortschritte und andere dauerhafte Spielmechaniken werden nach den Vanilla-Regeln beim Host gespeichert.
- Nur der Host kann das Profil nach dem Multiplayer im Singleplayer fortsetzen.
- Der Host kann aus demselben Profil später wieder eine Lobby erstellen.

Multiplayer-spezifische Einstellungen und gegebenenfalls benötigte Sitzungsmetadaten können separat gespeichert werden. Das reguläre Speicherformat des Grundspiels soll nicht unnötig verändert werden.

Bei einem regulären Sitzungsende wird der Fortschritt entsprechend den sicheren Vanilla-Speicherpunkten abgeschlossen. Ein Wiederaufnehmen eines unterbrochenen Tages nach komplettem Host-Absturz ist nicht zugesichert. Ob das Grundspiel einen solchen Speicherpunkt überhaupt unterstützt, wird untersucht. Im Zweifel wird der letzte konsistente Speicherstand wiederhergestellt.

Besonders wichtig ist, dass Gastaktionen nicht versehentlich lokale Freischaltungen, Dateispeicherungen, Cloud-Saves oder Achievements auslösen. Host-Achievements und reguläre Singleplayer-Funktionen sollen möglichst unbeeinträchtigt bleiben; die genaue Behandlung von Gast-Achievements wird nach Untersuchung der Spielintegration festgelegt.

## 12. Benutzeroberfläche

Die Multiplayer-Oberfläche soll funktional, übersichtlich und atmosphärisch passend sein, ohne unnötige Elemente einzublenden. Ein eigener UI-Entwurf wird erstellt.

### Geplante Bereiche

- Multiplayer-Einstieg im Hauptmenü oder ein sinnvoll integrierter eigener Mod-Einstieg.
- Lobby erstellen und beitreten.
- Spielerliste mit Namen, Verbindungs- und Ready-Status.
- Einstellungen für Spielerzahl, Spielmodus, Schrittverteilung, Spielerkollision und Gegenstandstausch.
- Übersicht des eigenen Inventars und eigener Schritte, ohne andere Spieler zu blockieren.
- Zuschaueransicht mit Namensanzeige und Wechsel zwischen beobachteten Spielern.
- Gemeinsamer Tagesabschluss mit eindeutiger Bereitschaftsanzeige.
- Verständliche Rückmeldungen bei inkompatiblen Versionen, vollen Lobbys, Verbindungsabbruch und Host-Abgang.
- Optionaler späterer Lobby-Browser und weitere Komfortfunktionen.

Die Oberfläche darf nicht voraussetzen, dass genau zwei oder vier Namen angezeigt werden. Größere Listen müssen verständlich bleiben.

## 13. Abgrenzung der ersten Version

### Muss enthalten sein

- Echte gemeinsame Spielwelt, unabhängige Bewegung und parallele Raumauswahl.
- Zwei bis vier zuverlässige Spieler; getestete Unterstützung bis acht vor entsprechender Freigabe.
- Gemeinsamer Raumpool mit Reservierungen und konsistenter Platzierung.
- Synchronisierte wichtige Raumzustände, Interaktionen und Gegenstände.
- Schritte, Zuschauermodus, Tagesbestätigung, einheitliche Spielerfiguren und Namen.
- Spielerkollision und Gegenstandstausch konfigurierbar.
- Steam-basierte Verbindung ohne manuelle Portfreigabe, sofern Phase 0 die Machbarkeit bestätigt.
- Reconnect, reservierte Plätze, Kick, Late Join und Schließen der Sitzung beim Host-Abgang.
- Sichere Speicherung ausschließlich im Host-Profil und Fortsetzung im Singleplayer.

### Später

- Kompetitive Ausgestaltung und weitere Spielmodi.
- Individuelle Spielermodelle und Kosmetik.
- Zusätzliche Transportwege und gegebenenfalls andere PC-Store-Versionen.
- Öffentliche Matchmaking-Funktionen, optionale Komfortfeatures und experimentelle Großgruppen.

## 14. Offene Entscheidungen vor der jeweiligen Implementierung

| Thema | Noch zu klären |
|---|---|
| Ressourcen | Individuell oder geteilt; Regeln für Münzen, Schlüssel und Edelsteine. |
| Schrittaufteilung | Restschritte und Sonderboni; Custom Steps als zusätzliche Option. |
| Ready | Manuelle Bestätigung für ausgeschiedene Spieler oder automatische Bereitschaft. |
| Raumangebot | Vanilla-Sonderregeln, Rerolls, Kosten und zu wenige verfügbare Optionen. |
| Gleichzeitige Platzierung | Exakte Konfliktmeldung, Erstattung und Umgang mit nicht mehr gültigen Angeboten. |
| Inventar | Übergabeverfahren, nicht übertragbare Objekte und dauerhaft verlassene Plätze. |
| Reconnect | Behandlung unterbrochener Raumauswahl und freiwilligem Verlassen. |
| Host-Absturz | Sicherer Wiederanlauf an Vanilla-Speicherpunkten; kein garantiertes Mid-Day-Resume. |
| Achievements | Verhalten für Gäste ohne Eingriff in deren lokalen Fortschritt. |
| Modi | Siegbedingungen, Teams, Zuschauerbeschränkungen, Sabotage, paralleler Fortschritt. |
| Plattform | Tatsächliche Steamworks-Verfügbarkeit, kompatible Spielversionen und alternative Stores. |

Diese offenen Punkte werden nicht stillschweigend als bereits beschlossene Regeln behandelt.

## 15. Weiterführendes Dokument

Der zugehörige technische Entwicklungsplan beschreibt die Machbarkeitsprüfung, Architektur, Implementierungsphasen, Abnahmekriterien, Tests und Veröffentlichungsstrategie. Dieses Spielkonzept definiert, **was** entstehen soll; der Entwicklungsplan beschreibt, **wie** sich das Projekt schrittweise dorthin entwickeln kann.
