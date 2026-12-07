---
id: 0072
title: Godmode - Level per Hidden Button automatisch lösen
type: Feature
priority: Medium
status: Done
area: Tooling
created: 2026-12-03
---

# 0072 - Godmode - Level per Hidden Button automatisch lösen

## Beschreibung

ich brauche einen godmode, mit dem ich ein Level durch einen hidden Button automatisch fertigstellen kann. Das soll auch am Handy funktionieren.

## Details

Möglicherweise betroffene Systeme (Fundstellen für Lösung/Freischaltung von Sublevels, siehe 0046 und 0070): `PathGrid`, `PathValidator`, `MarbleController`, `TrackBlockSpawner` unter `Assets/Scripts/Grid/`.

Akzeptanzkriterien:
- Ein versteckter Button (für normale Spieler nicht als Button erkennbar) löst das aktuelle Level automatisch.
- Funktioniert mit Maus am PC und per Touch auf dem Handy.

## Notizen


- 2026-12-03: Umgesetzt (noch nicht in Unity getestet, Build per dotnet fehlerfrei).
  - Hidden Button: neues `GodModeButtonUI` (wird von `PlaybackHintUI` automatisch hinzugefügt, eigenes Canvas, kein Szenen-Setup). Unsichtbarer Hotspot (150x150 Referenz-Einheiten) oben links unter der Notch. **3x schnell hintereinander tippen/klicken** (max. 0,5 s Abstand) löst das Level - einzelne Fehl-Taps tun nichts. Normaler uGUI-Button, daher Maus und Touch. Danach kurz ein ausblendender Text "Godmode: Level gelöst" (bzw. Hinweis, falls keine vollständige Lösung gefunden). Inspector: `godModeEnabled`, `tapsRequired`, `tapInterval`, `hotspotSize`.
  - Lösung: Levels speichern keine Lösung (Randomize überschreibt sie), daher neuer Solver `LevelAutoSolver`: Tiefensuche je Start über alle beweglichen Karten (nicht gesperrte Karten, im 15-Puzzle inkl. freier Zellen) innerhalb des SubLevel-Bereichs; gesperrte Karten müssen passen, wie sie liegen. Richtung zum nächsten festen Ziel zuerst, danach (Node-Budget) Suche nach einer Bahn, die möglichst viele Instrumentenfelder mitnimmt. Karten abseits der Bahn bleiben möglichst liegen. Godmode teleportiert die Karten (keine legalen Swaps/Slides nötig), sichtbare Karten gleiten dabei an ihren Platz.
  - `PathGrid.SolveAllSubLevels` löst alle SubLevels und schaltet sie frei (`highestReachedSubLevelIndex`), das bearbeitete SubLevel bleibt gleich. `MarbleController.GodModeSolveLevel` beendet vorher ggf. das Abspielen.
  - 2026-12-03 Nachtrag: Solver nahm teils Abkürzungen. Jetzt gilt eine Lösung nur, wenn **alle Karten mit Pipe** im SubLevel (bewegliche und gesperrte) auf einer Bahn liegen. Bei mehreren Starts werden die Bahnen gemeinsam gesucht. Auf der letzten Bahn bricht ein Flood-Fill aussichtslose Äste ab (übrige Karten nicht mehr erreichbar). Die Bevorzugung von Instrumentenfeldern entfällt. Nur wenn keine solche Lösung existiert (oder das Budget ausgeht), greift ein Fallback, der die Bahn mit den meisten Karten nimmt; dann erscheint der Hinweis "keine vollständige Lösung".
  - 2026-12-03 Nachtrag 2: Zusätzlich müssen **alle Instrumentenfelder** (Zellen mit Trigger-Content) unter einer normalen Bahnkarte liegen, damit sie klingen. Start/Ziel zählen nicht, weil sie stumm sind. Ausnahme: Ein Instrumentenfeld unter einem gesperrten Start/Ziel ist ohnehin fest und wird nicht gefordert. Der Flood-Fill prüft auch, ob noch fehlende Instrumentenfelder erreichbar sind. Der Fallback bewertet Karten + Instrumentenfelder.
