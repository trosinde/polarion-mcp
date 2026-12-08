# Polarion MCP Server – Konzept

Stand: 8.12.2026 · Thorsten Rosin · Quelle: Claude-Docs-Dokument «Polarion MCP Server – Konzept» (https://claude.ai/artifact/X66Yfs9H8MByzBU3bKW2sj)

## Ziel und Abgrenzung

Der Server macht Polarion für KI-Agenten nutzbar, mit demselben Unterbau wie AzDO MCP und SonarQube MCP. Neu zu definieren ist nur der Polarion-Teil: welche Daten, welche Tools, welche Phasen.

- **Basis:** Stack, Architektur, Freigaben, Pipelines, Installation, Doku und OpenSpec-Vorgehen werden aus AzDO MCP v2 und SonarQube MCP übernommen.
- **Produktname in Code und Pfaden:** `PolarionMcp`, Manager `PolarionMcp.Manager.exe`, Server `polarion-mcp.exe`.
- **Funktionsumfang:** Phase 1 Requirements lesen, Phase 2 Feldinhalte schreiben, siehe «Polarion-spezifischer Funktionsumfang».

## Architektur und Technologie-Stack

Stack und Prozessaufteilung kommen eins zu eins von AzDO MCP v2 und SonarQube MCP. Jede KI-Sitzung startet ihre eigene Server-Instanz, die direkt mit Polarion spricht; der Manager im Tray verwaltet Verbindungen, Tokens und Rechte, zeigt Freigabe-Fenster und das Protokoll.

| Thema | Wahl |
| --- | --- |
| Laufzeit | .NET 10 LTS, self-contained, win-x64 |
| Plattform | Nur Windows (Linux und Web-UI verworfen wie bei AzDO) |
| Oberfläche | WPF, MVVM mit CommunityToolkit.Mvvm, Tray mit H.NotifyIcon.Wpf |
| MCP | Offizielles C#-SDK `ModelContextProtocol`, Transport stdio |
| Prozesse | `polarion-mcp.exe --stdio` pro KI-Sitzung; `PolarionMcp.Manager.exe` für Tray, Einstellungen, Freigaben, Protokoll. Lesende Tools im Modus Allowed laufen auch ohne Manager |
| Verbindung Server zu Manager | Named Pipe, Zugriff nur für die SID des angemeldeten Benutzers |
| Polarion-Zugriff | Typisierter Client, `HttpClient` pro Verbindung, System.Text.Json mit Source Generator |
| Logging | Microsoft.Extensions.Logging, Datei-Log mit Rotation in `%LOCALAPPDATA%\PolarionMcpData\logs` |
| Sprache | Oberfläche, Meldungen, Handbuch, Specs und Code auf Englisch |
| Tests | xUnit; Core-Tests unter Linux gegen aufgezeichnete Polarion-Antworten; Integrationstest gegen den Polarion-Simulator (siehe «Entwicklung und Test ohne Polarion») |

**Verwaltungs-UI:** Optik und Seitenaufbau des AzDO MCP Managers (Overview, Connections & Tokens, Projects, Tools & Permissions, MCP Clients, Activity Log), Freigabe-Fenster, Tray-Menü, Hell- und Dunkelmodus, Ampelfarben echt Rot, Gelb, Grün. Screenshots im Handbuch kommen aus der echten App. Entwurf: [Polarion MCP Manager – UI Proposal](https://claude.ai/artifact/59BDwALXFur72FJQSSUV4X) (8 Ansichten, auf Basis des SonarQube-Entwurfs); Quelltext der Ansichten in [`ui-proposal/`](ui-proposal/).

## Sicherheit, Freigaben und Token-Handling

Die Guardrails sind die des AzDO MCP (abgeglichen mit dessen Specs im Repo trosinde/AzDO-mcp, Stand 8.12.2026) und des SonarQube MCP (Specs tool-permissions, approval-flow, audit-log, connections) und gelten für jedes Tool, lesend wie schreibend, ab Phase 1. Polarion-Server entspricht der Connection, Polarion-Projekt dem Projekt.

**Modi:** Allowed (läuft sofort), Ask (Freigabe-Fenster im Manager), Blocked (abgelehnt; global gesperrt auch nicht in der Tool-Liste).

**Ebenen:** Group, Tool, Connection, Project; auf Connection und Project jeweils pro Gruppe oder pro Tool. Es gilt die tiefste Ebene mit einem Wert: Project+Tool, Project+Group, Connection+Tool, Connection+Group, Tool, Group, Default.

| Gruppe | Tools | Standard |
| --- | --- | --- |
| System | Verbindungsliste, `polarion_list_projects`, ping | Immer Allowed, nicht einstellbar |
| Read structure | `polarion_list_documents`, `polarion_list_fields` | Allowed |
| Read requirements | `polarion_list_requirement_ids`, `polarion_get_requirements`, `polarion_get_links` | Allowed |
| Read history (zurückgestellt) | `polarion_get_history` | Allowed |
| Write requirements (Phase 2) | schreibende Tools | Ask |

Wie beim AzDO MCP: alle lesenden Gruppen standardmässig Allowed, alle schreibenden Ask; neue Projekte starten mit Schreibschalter aus; eine Gruppe, die in einer gespeicherten Konfiguration noch fehlt, bekommt ihren Standard.

**Effektiver Modus:** der restriktivste Wert aus Hierarchie, Schreibschalter, effektivem Recht und Sichtbarkeit (Blocked > Ask > Allowed). Ein Modus kann Rechte nur einschränken, nie erweitern.

- **Schreibschalter pro Projekt (Phase 2):** neue Projekte starten mit Schreiben aus; dann sind alle schreibenden Tools dort Blocked.
- **Effektive Rechte pro Projekt:** Read und Write des Tokens, beim Verbindungstest ermittelt (yes, no, unbekannt). Read = no blockt alle Tools des Projekts; Write = no blockt die schreibenden.
- **Sichtbarkeit:** ein als nicht sichtbar markiertes Projekt lehnt jeden Aufruf mit «no access» ab und fehlt in den Server-Instructions.
- **Gefilterte Tool-Liste:** Tools, die überall Blocked sind, fehlen in tools/list; teilweise gesperrte Tools nennen in der Beschreibung die Projekte, in denen sie nicht gehen. Jede Änderung löst notifications/tools/list_changed aus.
- **Blockierter Aufruf:** Fehler «Tool blocked», Protokolleintrag, nichts geht an Polarion.

**Tools, die andere Bereiche mitlesen (wie beim AzDO MCP):** `polarion_get_links` kann auf Testfälle, Defects oder andere Work-Item-Typen zeigen. Das Tool folgt dem Modus seiner eigenen Gruppe, lässt aber Daten aus Bereichen weg, für die das Token keine Leserechte hat, und nennt sie im Feld `notes` (z. B. «Test cases: no read access – left out»).

**Freigabe-Ablauf (approval-flow):**

- Server und Manager sprechen über eine Named Pipe mit der SID im Namen, Zugriff nur für den aktuellen Benutzer; kein Netzwerk-Port.
- Bei Ask schickt der Server dem Manager Client, Tool, Projekt und eine kurze Zusammenfassung und wartet, z. B. «Claude Code wants to read 200 requirements in PROJ-X»; bei Änderungen in Phase 2 mit Änderungszusammenfassung wie beim AzDO MCP (z. B. «Status draft → approved»).
- Allow führt aus, Deny liefert «Denied by the user»; ohne Antwort nach 2 Minuten abgelehnt.
- Läuft der Manager nicht, wird Ask sofort abgelehnt; Allowed läuft weiter.
- Jede Server-Instanz meldet sich beim Manager an (Client, PID, Start, letzter Aufruf). Stop, Resume und Restart im Manager wirken auf alle Instanzen.

**Protokoll (audit-log):** jeder Aufruf mit Zeit, Client, Tool, Verbindung, Projekt, Dauer, Anzahl Items und Ergebnis (OK, Fehler, denied, blocked, waiting for approval); eine Datei pro Tag unter `%LOCALAPPDATA%\PolarionMcpData\logs`; keine Tokens, keine Requirement-Texte, Requirement-IDs erlaubt; 30 Tage Aufbewahrung; CSV-Export.

**Token und Übertragung:**

- Polarion Personal Access Token pro Verbindung, mit DPAPI (CurrentUser) verschlüsselt, nicht mehr anzeigbar, nur ersetzbar; Ablaufdatum mit Ampel. Die KI und die Client-Konfiguration sehen nie ein Token.
- Nur HTTPS, Firmen-Zertifikate aus dem Windows-Zertifikatsspeicher.
- Lesende Tools rufen nur lesende Endpunkte auf; schreibende Endpunkte ruft nur der Code der schreibenden Tools auf, ein Test prüft das.
- Keine Abhängigkeit unter GPL oder AGPL.

### Phase 2: Feldinhalte zurückschreiben

Phase 2 ändert Inhalte von Feldern bestehender Requirements; Links setzen ist eventuell dabei (siehe unten). Dafür gibt es ein Tool, `polarion_update_fields`, einzeln oder im Paket.

| Feld | Inhalt |
| --- | --- |
| Auswahl | Eine ID oder eine Liste von IDs, jeweils mit den neuen Feldwerten |
| Felder | Nur Feld-IDs aus `polarion_list_fields`; Werte werden gegen Datentyp und erlaubte Werte geprüft, bevor etwas an Polarion geht |
| Schutz vor Überschreiben | Pro Requirement wird der Stand mitgegeben, den die KI gelesen hat; hat sich das Requirement seither geändert, wird es übersprungen und gemeldet |
| dryRun | Bei mehr als einem Requirement Standard true: zeigt pro Requirement Feld, alter und neuer Wert, ändert nichts, liefert eine Vorschau-ID |
| Ausführen | Mit Vorschau-ID (Paket) oder direkt (einzeln); im Modus Ask erst nach Allow im Freigabe-Fenster |
| Freigabe-Fenster | «Claude Code wants to change 12 requirements in PROJ-X», darunter pro Requirement Feld und alt → neu |
| Antwort | Pro Requirement erfolgreich, übersprungen (mit Grund) oder fehlgeschlagen; Auftrags-ID für das Protokoll |

- Gruppe Write requirements, Standard Ask; Schreibschalter pro Projekt, neue Projekte starten mit Schreiben aus.
- Obergrenze pro Auftrag (Vorschlag 100 Requirements, einstellbar).
- Rechte: Darf das Token schreiben, geht es; darf es nicht, liefert der Aufruf einen klaren Fehler («Token has no write access in PROJ-X»). Kennzeichnung als KI-gestützte Änderung, wo Polarion es anbietet; sonst ohne.
- Undo im Protokoll: setzt die alten Werte eines Auftrags zurück, wieder mit Freigabe.
- Protokoll mit Requirement-IDs und Feld-IDs, ohne Feldinhalte.
- Eigener OpenSpec-Change **add-write-fields** mit Integrationstest gegen den Polarion-Simulator.

**Eventuell: Links setzen.** Ein zweites Tool `polarion_set_links` legt Links zwischen bestehenden Work Items an oder entfernt sie, einzeln oder im Paket. Gleiche Regeln wie beim Feld-Schreiben: nur Linkarten, die das Projekt kennt, dryRun bei mehr als einem Link, Freigabe-Fenster mit «REQ-12 → REQ-40 (depends on), neu», Obergrenze pro Auftrag, Undo im Protokoll. Ob es in Phase 2 kommt, wird vor dem Change entschieden; als eigener Change **add-write-links**, damit das Feld-Schreiben nicht darauf warten muss.

## Build, Release und Installation

Pipelines, Release-Ablauf und Repo-Absicherung entsprechen AzDO MCP v2 und App Launcher. Eingerichtet wird das Repo mit dem Skill «dotnet deployment».

| Workflow | Auslöser | Inhalt |
| --- | --- | --- |
| `ci.yml` | Push und Pull Request | Build, Core-Tests unter Linux, Windows-Tests, `openspec validate --all`, Lizenzprüfung |
| `integration.yml` | Nachts und manuell | Alle Tools gegen den Polarion-Simulator mit allen Varianten und Fehlerfällen, inkl. 10 000 Requirements |
| `release.yml` | Tag `v*` | Self-contained Build win-x64, Signieren, Velopack-Paket, portables ZIP, Handbuch als PDF, GitHub Release |

- **Release-Ausgabe:** Velopack-Setup, Update-Feed, portables ZIP, Handbuch (PDF), Prüfsummen.
- **Signieren:** selbst erstelltes Code-Signing-Zertifikat wie bei AzDO MCP; keine Freigabe-Umgebung und keine README-Versionsprüfung vorerst.
- **Repo-Absicherung:** wie AzDO-mcp, siehe «Übergabe an Claude Code und Repo-Einrichtung».
- **Installation:** pro Benutzer nach `%LOCALAPPDATA%\PolarionMcp`, ohne Admin-Rechte; Updates über Velopack aus GitHub Releases; Autostart über HKCU-Run, im Manager schaltbar.

## Dokumentation und OpenSpec

Drei Dokumente auf Englisch, im Repo gepflegt und mit jedem Release aktualisiert: `README.md` aus Nutzersicht nach dem Muster von Annota, Handbuch in `docs/manual/` als PDF im Release, `docs/developer.md` plus `openspec/` für die Entwicklung.

Umgesetzt wird spec-driven mit OpenSpec und Claude Code, in Changes nach dem Muster von SonarQube MCP:

1. **add-core-and-adapter:** Solution, Core, stdio-Server, Pipe, Verbindungen und Tokens per Konfigurationsdatei.
2. **add-polarion-tools:** lesende Polarion-Tools, Pakete und Seiten, ohne Cache; Manager noch ohne Oberfläche.
3. **add-docs-and-integration-tests:** README, Handbuch-Gerüst, Integrationstest.
4. **add-tray-manager:** Tray und WPF-Fenster nach Design-Proposal.
5. **add-windows-packaging:** Velopack, ZIP, Signieren, Release-Workflow, erster Release.

Changes 1 bis 5 bilden Phase 1 (nur lesend, Freigabemodell schon voll drin). Schreibende Tools folgen als eigener Change in Phase 2.

**Abnahme auf einem Standard-Konto ohne Admin-Rechte:**

- [ ] Installation, Update und Deinstallation ohne UAC-Abfrage
- [ ] Claude Code (Windows) und OpenCode (WSL2) rufen alle Tools erfolgreich auf
- [ ] Kein Token in Log, Antwort oder Konfiguration im Klartext
- [ ] Ein Prozess eines anderen Windows-Benutzers kann die Pipe nicht öffnen
- [ ] `openspec validate --all` ohne Fehler, alle Changes archiviert

## Polarion-spezifischer Funktionsumfang

Phase 1 umfasst nur lesenden Zugriff auf Requirements. Leitlinie: Abruf in Stufen wie bei der Azure-DevOps-API, jede Antwort klein und gezielt.

| Phase | Umfang |
| --- | --- |
| Phase 1 | Requirements lesen, nichts schreiben; Umfang festgelegt (Dezember 2026) |
| Phase 2 | Feldinhalte bestehender Requirements ändern; eventuell Links setzen; keine Kommentare, keine neuen oder gelöschten Requirements. Eigener Change wie beim SonarQube MCP, schreibende Tools standardmässig auf Ask, Schreibschalter pro Projekt |

**Grundsatz Phase 1:** Die Tools folgen dem Prinzip der Azure-DevOps-Web-API: erst nur IDs, dann gezielt Felder und Links pro Item oder als Paket. Die KI analysiert damit Abhängigkeiten und Änderungen der Requirements; sie kann alles finden und alles lesen.

| Tool | Wofür | Eingabe | Rückgabe |
| --- | --- | --- | --- |
| `polarion_list_projects` | Einstieg | – | Projekte, auf die das Token Zugriff hat |
| `polarion_list_documents` | Struktur eines Projekts | project | Dokumente (LiveDocs) mit ID und Name |
| `polarion_list_fields` | Welche Felder es gibt | project, type? (z. B. requirement) | Pro Feld: ID, Name, Datentyp, Standard- oder projekteigenes Feld, erlaubte Werte bei Auswahlfeldern, Pflichtfeld ja/nein |
| `polarion_list_requirement_ids` | Menge bestimmen | project, document?, type?, status?, query? (Polarion-Suche), changedSince?, cursor? | Nur IDs plus Gesamtzahl, seitenweise |
| `polarion_get_requirements` | Inhalte lesen | ids (Paket, Vorschlag bis 200), fields? (Feld-IDs aus `polarion_list_fields`; Standard: Titel, Typ, Status; `all` für alle Felder inkl. Beschreibung) | Pro ID genau die gewählten Felder |
| `polarion_get_links` | Abhängigkeiten | ids (Paket) | Pro ID die verlinkten Work Items mit Linkart und Richtung |
| `polarion_get_history` | Historie | ids (Paket), from?, to?, fields? | Zurückgestellt, bis die REST-API eine Historie bietet; dann pro ID die Änderungen: Zeit, Autor, Feld, alter und neuer Wert |

Die Felder sind pro Projekt und Typ konfigurierbar. Die KI fragt sie deshalb einmal mit `polarion_list_fields` ab und wählt danach beim Abruf genau die Felder, die sie braucht. Unbekannte Feld-IDs liefern einen Fehler mit der Liste der gültigen Felder.

**Regeln:** kompaktes JSON mit einzeiliger Zusammenfassung; nur angeforderte Felder; Beschreibungen von HTML in Text umgewandelt; jede Antwort nennt Gesamtzahl und ob weitere Seiten folgen; jedes Tool einzeln auf Allowed, Ask oder Blocked einstellbar.

**Tools nur, wenn die Instanz sie kann (wie beim SonarQube MCP):** Beim Hinterlegen des Tokens, beim Verbindungstest und bei jedem Start liest der Server die Polarion-Version aus und prüft mit harmlosen lesenden Testaufrufen, was die Instanz und das Token können. Daraus legt er pro Verbindung fest, welche Tools, Parameter und Werte es gibt.

**Ohne Konfigurieren:** Einrichten heisst nur Polarion-URL und Token eingeben. Alles andere erkennt der Server selbst: Version, Schnittstelle, Fähigkeiten, Projekte, Typen und Linkarten. Neue Projekte erscheinen automatisch mit den Standard-Freigaben; Einstellungen im Manager sind nur für Ausnahmen nötig, nie für den Start.

| Fähigkeit | Wie erkannt | Ohne Fähigkeit |
| --- | --- | --- |
| Schnittstelle (REST oder ältere Web-Services) | Version und Testaufruf | Server nutzt die verfügbare Schnittstelle; was dort fehlt, fehlt im Tool-Schema |
| Pakete (mehrere IDs pro Aufruf) | Testaufruf | Server ruft intern einzeln ab, Paketgrösse im Schema kleiner |
| `changedSince` | Testabfrage nach Änderungsdatum | Parameter fehlt im Schema |
| Historie | Testaufruf auf ein Requirement | `polarion_get_history` fehlt in tools/list |
| Linkarten und Requirement-Typen | Projekt-Konfiguration lesen | Erlaubte Werte stehen im Schema und in den Server-Instructions |
| Leserechte des Tokens pro Projekt | Testaufruf pro Projekt | Projekt fehlt in der Liste, Hinweis im Manager |

- Ein Tool, das keine Verbindung unterstützt, fehlt in tools/list; gibt es mehrere Verbindungen, nennt die Tool-Beschreibung, wo es nicht geht.
- Ein Aufruf gegen eine Instanz ohne die Fähigkeit liefert einen klaren Fehler und geht nicht an Polarion.
- Ändert sich Version oder Fähigkeit (Update der Instanz, neues Token), meldet der Server die neue Tool-Liste mit notifications/tools/list_changed.
- Der Manager zeigt pro Verbindung Version, Schnittstelle und die freigeschalteten Funktionen.
- Welche Endpunkte Polarion für Version und Fähigkeiten anbietet, wird in Change 1 gegen die Firmeninstanz geprüft.

**Beispiel-Prompts:**

- «Which requirements in document X have no linked test case?»
- «Show all requirements that depend on REQ-123, two levels deep.»
- «What changed in project Y since 1 October, and which dependent requirements were not updated?»

## Umgang mit grossen Datenmengen

Der Server ist zustandslos: kein Cache, kein lokaler Index, keine eigenen Auswertungen. Er liefert kleine, gezielte Antworten direkt aus Polarion. Lokale Speicherung und Analyse grosser Mengen sind Aufgabe der Analyse-Seite (z. B. Claude Code mit Dateien und Skripten) und werden dort konzipiert.

### Abruf in Stufen

1. **IDs:** `polarion_list_requirement_ids` – nur IDs, seitenweise. Rund 10 Zeichen pro Requirement.
2. **Felder:** `polarion_get_requirements` im Paket, nur die Felder, die die Analyse braucht. Beschreibungen erst, wenn nötig.
3. **Links:** `polarion_get_links` im Paket – daraus baut die Analyse-Seite den Abhängigkeitsgraphen.
4. **Historie:** `polarion_get_history` zurückgestellt; bis dahin «zuletzt geändert» und «geändert seit» über die ID-Liste.

### Was der Server für grosse Mengen tut

| Massnahme | Wirkung |
| --- | --- |
| Nur IDs als erste Stufe | Mengen von zehntausenden Requirements bleiben handhabbar |
| Pakete statt Einzelaufrufe (Vorschlag bis 200 IDs pro Aufruf) | Wenige Aufrufe auch bei grossen Mengen |
| Feldauswahl, leere Felder weg, HTML als Text | Antworten bleiben klein |
| Seiten über Cursor, Gesamtzahl in jeder Antwort | KI weiss immer, wie viel noch kommt |
| Festes Grössenbudget pro Antwort (Vorschlag 60 000 Zeichen, einstellbar) | Kein Überlaufen des KI-Kontexts |
| `changedSince` bei der ID-Liste | Analyse-Seite holt nach dem ersten Lauf nur Geändertes nach |
| Höchstens 4 parallele Polarion-Aufrufe, Timeout 30 s, ein Wiederholversuch bei 429/503 | Schnell, ohne Polarion zu überlasten |

### Abgrenzung zur Analyse-Seite

- Der Server speichert nichts zwischen; jeder Aufruf geht an Polarion und liefert den aktuellen Stand.
- Ob und wie Ergebnisse lokal gespeichert und ausgewertet werden (Dateien, Datenbank, Skripte), entscheidet die Analyse-Seite. Dafür sind eigene Regeln nötig, z. B. wo Kopien von Requirements liegen dürfen und wie lange.
- Grösse: Das grösste Projekt hat heute rund 2000 Requirements, Tendenz steigend; ausgelegt wird auf 10 000 pro Projekt. Abhängigkeitsanalyse bei 2000 Requirements: 1 Aufruf für die IDs, 10 Aufrufe für die Links, danach Felder nur für die auffälligen Requirements.

**Noch zu klären:** nichts mehr; Ergebnis der Prüfung siehe «Abgleich mit der Polarion-Doku».

## Entwicklung und Test ohne Polarion

Entwickelt und getestet wird komplett ohne echtes Polarion, gegen einen eigenen Polarion-Simulator. Grundlage ist die öffentliche OpenAPI-Spezifikation der Polarion-REST-API von Siemens; auch der Python-Client polarion-rest-api-client ist daraus generiert ([PyPI](https://pypi.org/project/polarion-rest-api-client/)). Die echte Instanz kommt erst beim Abnahmetest in der Firma ins Spiel.

**Empfehlung:** nur die REST-API umsetzen, nicht die älteren SOAP-Web-Services. Ohne Testinstanz lässt sich nur die REST-API sauber gegen eine Spezifikation simulieren.

### Vier Teststufen

| Stufe | Wogegen | Läuft wo | Prüft |
| --- | --- | --- | --- |
| 1 Unit | Fake im Speicher hinter der Schnittstelle `IPolarionClient` | `ci.yml`, Linux | Tool-Logik: Pakete, Seiten, Feldauswahl, Grössenbudget, Freigaben, Fähigkeitserkennung |
| 2 Vertrag | Antwortbeispiele (JSON) in `tests/fixtures/` | `ci.yml` | Jedes Beispiel wird gegen das OpenAPI-Schema geprüft; der Client muss sie korrekt lesen |
| 3 Simulator | Eigener Polarion-Simulator als lokaler HTTP-Server | `ci.yml` und `integration.yml` | Alle MCP-Tools Ende zu Ende über stdio, wie Claude Code sie aufruft |
| 4 Echt | Firmen-Polarion | manuell, beim Abnahmetest | Lesender Rauchtest mit Prüfliste; Antworten anonymisiert als neue Beispiele für Stufe 2 |

### Polarion-Simulator

- **Technik:** ASP.NET Minimal API im selben Repo (`tests/PolarionSimulator`), startet in Sekunden, ohne Docker. Die Endpunkte und Datenformate folgen der OpenAPI-Spezifikation; ein Test prüft jede Simulator-Antwort gegen das Schema, damit der Simulator nicht von echtem Polarion abdriftet.
- **Testdaten:** Generator mit festem Startwert, damit jeder Lauf gleich ist: Projekte mit 50, 2000 und 10 000 Requirements, Dokumente, Standard- und projekteigene Felder, Links (auch Kreise und Links auf gelöschte Items), Historie über mehrere Monate.
- **Varianten per Konfiguration:** Version alt/neu, Historie vorhanden/nicht vorhanden, Pakete möglich/nicht möglich, Token nur lesen / lesen und schreiben / kein Zugriff auf ein Projekt, abgelaufener Token. Damit wird die automatische Fähigkeitserkennung getestet.
- **Fehlerfälle auf Abruf:** 401, 403, 404, 429 mit Wartezeit, 503, langsame Antworten, abgebrochene Verbindung.
- **Phase 2:** Der Simulator merkt sich Schreibvorgänge, damit Vorschau, Schutz vor Überschreiben (Requirement inzwischen geändert), Obergrenze und Undo geprüft werden.

### Abgleich mit der Polarion-Doku (Stand 8.12.2026)

Die geplanten Tools sind gegen die REST-API-Doku von Siemens und die OpenAPI-Spezifikation geprüft. Fast alles ist direkt abgedeckt; die Historie nicht.

| Funktion | Ergebnis | Folge für den Server |
| --- | --- | --- |
| IDs eines Projekts holen | Geht: `GET /projects/{id}/workitems` mit `fields[workitems]=empty`, Seiten über `page[size]`/`page[number]`, Standard 100, Obergrenze pro Instanz einstellbar | Wie geplant |
| Felder auswählen | Geht: `fields[workitems]=title,status,…`, `@basic`, `@all`. Unbekannte Feldnamen ignoriert Polarion stillschweigend | Server prüft Feldnamen selbst gegen die Feldliste und meldet Fehler |
| Suche, Filter | Geht: Parameter `query` mit derselben Syntax wie in der Polarion-Oberfläche | Wie geplant; Syntax für «geändert seit» (Feld `updated`) im Prüfskript bestätigen |
| Pakete lesen | Geht über eine Liste mit `query` auf mehrere IDs | Wie geplant |
| Pakete schreiben (Phase 2) | Geht: `PATCH /projects/{id}/workitems` nimmt eine Liste; Antwort 409 bei Konflikt | Wie geplant |
| Links | Geht: Endpunkte für verlinkte Work Items und Relationships | Wie geplant |
| Erlaubte Werte eines Felds | Geht: `fields/{fieldId}/actions/getAvailableOptions` | Für `polarion_list_fields` |
| Stand zu einer Revision lesen | Geht: Parameter `revision` beim Lesen eines Work Items | Basis für Historie |
| **Historie eines Requirements auflisten** | **Fehlt.** Siemens führt «user-friendly way to work with an object's history» unter den noch fehlenden Funktionen (Polarion 2606). Es gibt nur `GET /revisions` mit einer nicht dokumentierten Suchsyntax | Zurückgestellt (Weg C, entschieden 8.12.2026) |

**Historie: drei Wege**

| Weg | Wie | Vorteil | Nachteil |
| --- | --- | --- | --- |
| A: REST, Revisionen vergleichen | Revisionen über `GET /revisions` finden, Requirement je Revision lesen, Unterschiede im Server berechnen | Nur REST, simulierbar | Viele Aufrufe pro Requirement; Suchsyntax von `/revisions` ungeprüft |
| B: Ältere Web-Services nur für die Historie | Historie über die SOAP-Schnittstelle, alles andere REST | Vermutlich vollständige Historie (nicht geprüft) | Zweite Schnittstelle, Simulator braucht SOAP-Teil |
| C: Historie zurückstellen | `polarion_get_history` kommt, sobald Siemens die Historie in der REST-API anbietet; bis dahin nur «zuletzt geändert» und Stand zu einer Revision | Einfach, sauber | Historie-Analyse in Phase 1 nur eingeschränkt |

**Entschieden: Weg C.** `polarion_get_history` und die Gruppe Read history kommen erst, wenn Siemens die Historie in der REST-API anbietet. Bis dahin liefert der Server pro Requirement «zuletzt geändert» (Feld `updated`) und den Filter «geändert seit». Das deckt Fragen wie «was hat sich seit dem letzten Release geändert» ab, aber nicht, was genau sich geändert hat. Die Fähigkeitserkennung schaltet das Tool später automatisch frei, sobald die Instanz es kann.

**Was nur in der Firma prüfbar ist:** Verhalten der Firmeninstanz bei Grenzen und Last, Eigenheiten eurer Projektkonfiguration, Syntax von «geändert seit» und von `/revisions`. Dafür gibt es das Prüfskript aus Stufe 4.

Quellen: [Basic Concepts](https://developer.siemens.com/polarion/latest/basic-concepts.html) · [Limitations and Known Issues](https://developer.siemens.com/polarion/latest/limitations-and-known-issues.html) · [Work Items API (OpenAPI)](https://apis.io/apis/siemens-plm/siemens-plm-work-items-api/) · [Revisions API](https://apis.io/apis/siemens-plm/siemens-plm-revisions-api/)

## Übergabe an Claude Code und Repo-Einrichtung

Du legst nur das leere, öffentliche Repo an; alles Weitere richtet Claude Code automatisch ein, äquivalent zu trosinde/AzDO-mcp. Die Werte unten sind dort ausgelesen (GitHub-API und Repo-Dateien, Stand 8.12.2026).

**Dein Teil:**

1. `gh repo create trosinde/polarion-mcp --public` (erledigt)
2. Claude Code unter Windows im Repo starten und dieses Dokument, den [UI-Entwurf](https://claude.ai/artifact/59BDwALXFur72FJQSSUV4X) und trosinde/AzDO-mcp als Vorlage übergeben. Sonst nichts.

**Change 0 `setup-repository`:** Skript `build/Setup-Repository.ps1` (PowerShell 7, `gh` mit deinem Login), läuft einmal und ist wiederholbar; am Ende liest es jede Einstellung per `gh api` zurück und meldet Abweichungen.

### Repo-Einstellungen (wie AzDO-mcp)

| Einstellung | Wert |
| --- | --- |
| Sichtbarkeit | public |
| Merge-Arten | nur Squash; Merge-Commit und Rebase aus; Auto-Merge aus |
| Branch nach Merge löschen | an |
| Issues / Wiki / Projects / Discussions | an / aus / aus / aus |
| Dependabot Security Updates | an |
| Secret Scanning | an, mit Push-Schutz; Validity Checks und Non-Provider-Patterns aus |
| Private Vulnerability Reporting | an |
| Sign-off für Web-Commits | aus |

### Regelsatz «main protection» (wie AzDO-mcp)

| Regel | Wert |
| --- | --- |
| Ziel | Default-Branch (`main`), Durchsetzung aktiv |
| Löschen | verboten |
| Force-Push | verboten |
| Pull Request | Pflicht; 1 Freigabe; veraltete Freigaben bei neuem Push verworfen; letzter Push muss von jemand anderem freigegeben werden; alle Review-Kommentare aufgelöst; nur Squash |
| Statuschecks | Pflicht und Branch aktuell: «Build and test (Windows)» und «OpenSpec validate» |
| Ausnahme | Rolle Admin darf nur über Pull Request umgehen (Bypass-Modus pull_request) |

### Workflows und Dateien (wie AzDO-mcp)

| Bereich | Wert |
| --- | --- |
| Workflows | `ci.yml` (Jobnamen exakt wie die Statuschecks oben), `integration.yml` (Polarion-Simulator), `release.yml`, `signing-test.yml`, `screenshots.yml` |
| Token-Rechte | in jedem Workflow `permissions: contents: read`; nur der Release-Job `contents: write` |
| Actions | `actions/checkout@v7`, `setup-dotnet@v6`, `setup-node@v7`, `cache@v6`, `upload-artifact@v7` (Major-Tags wie AzDO); Dependabot aktualisiert sie wöchentlich, gruppiert, Präfix «CI» |
| Releases | Tag `v*.*.*` oder manuell mit bestehendem Tag; reguläre Releases ohne Zertifikat schlagen fehl, Vorabversionen (`-rc`) dürfen unsigniert sein |
| Dateien | `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `dotnet-tools.json`, `CLAUDE.md` und `CONTRIBUTING.md` (angepasst), `SECURITY.md` (Meldung über GitHub Security Advisories), PR-Vorlage, `.github/dependabot.yml`, `.claude/skills` und `.claude/commands/opsx` für OpenSpec, `build/Build-Release.ps1`, `build/Test-ReleaseSignatures.ps1` |

### Neues Signier-Zertifikat

Das Skript legt für diesen Server ein eigenes, neues selbstsigniertes Zertifikat an, unabhängig vom AzDO-Zertifikat:

1. `New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=Polarion MCP Manager"` im Speicher `Cert:\CurrentUser\My`, RSA 3072, Gültigkeit 3 Jahre (Vorschlag).
2. Export als PFX mit einem zufällig erzeugten Passwort, nur im Speicher.
3. `gh secret set SIGNING_PFX_BASE64` und `gh secret set SIGNING_PFX_PASSWORD`; Werte nie auf der Kommandozeile, nie im Log, nie im Repo.
4. Öffentlicher Teil als `build/signing/PolarionMcp.cer` ins Repo, Fingerabdruck in `SECURITY.md` und Handbuch, damit die IT die Freigabe per Zertifikat statt per Pfad einrichten kann.
5. Temporäre PFX-Datei löschen; das Zertifikat bleibt in deinem Speicher für lokale signierte Builds.

Nur Actions-Einstellungen (z. B. Freigabe von Workflows aus Forks) konnten hier nicht gelesen werden; das Skript übernimmt sie beim Einrichten direkt aus AzDO-mcp und meldet sie im Bericht.

**Danach:** Changes 1 bis 5 wie unter «Dokumentation und OpenSpec», Phase 2 als eigener Change.

## Offene Punkte

| Punkt | Folge | Vorschlag |
| --- | --- | --- |
| Polarion-Version der Firmeninstanz | Bestimmt, welche Schnittstelle (REST oder SOAP) und welche Funktionen verfügbar sind | Server erkennt Version und Fähigkeiten selbst; vorab trotzdem nachsehen, weil sie bestimmt, welche Schnittstelle zuerst gebaut wird |
| Authentifizierung | K.-o.-Kriterium: ohne Personal Access Tokens kein MCP-Server | Als Erstes, vor Change 1, mit den Polarion-Admins klären: PATs freigeschaltet, maximale Laufzeit, welche Rechte ein Token bekommt |
| Test-Instanz für Integrationstests | Für die Entwicklung nicht nötig (Polarion-Simulator); nur für den Abnahmetest | Prüfskript einmal gegen die Firmeninstanz laufen lassen |
| Produktgrenze | Viertes Tray-Icon neben AzDO, Intranet und SonarQube | Getrennt lassen oder später ein gemeinsamer Manager |
| AppLocker/WDAC sperrt `%LOCALAPPDATA%` | Server startet nicht | Wie bei den anderen MCP-Servern früh mit der IT klären |
