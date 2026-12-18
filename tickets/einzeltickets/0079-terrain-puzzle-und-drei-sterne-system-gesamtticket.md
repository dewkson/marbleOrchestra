---
id: 0079
title: Terrain-Puzzle und Drei-Sterne-System (Gesamtticket)
type: Feature
priority: High
status: In Progress
area: Gameplay
created: 2026-12-18
---

# 0079 - Terrain-Puzzle und Drei-Sterne-System (Gesamtticket)

## Beschreibung

Aus der Original-Lösung eines Levels wird automatisch eine durchgehende 3D-Landschaft
generiert, in quadratische Terrainblöcke (eine pro Grid-Zelle) zerlegt und gemischt.
Der Spieler ordnet die Blöcke in der 2D-Planung neu an. Mehrere Anordnungen können
funktional sein, aber nur die Original-Anordnung reproduziert Landschaft und Musik
perfekt. Bewertung über drei unabhängige Sterne: 1 = funktionaler Pfad,
2 = musikalische Harmonie, 3 = perfekte Landschaft. Musik-Trigger bleiben an ihrer
Zelle. Umsetzung in Phasen (1 Analyse, 2 Terrain-Generierung, 3 Randomisierung &
Kompatibilität, 4 Drei-Sterne-Validierung, 5 UI & 3D-Integration, 6 visuelles Feedback).

## Details

- Phasen 1-3 sind umgesetzt (siehe Notizen). Offene Folgetickets:
  - 0080 Stern 1: Funktionaler Pfad im Spiel
  - 0081 Stern 2: Musiksequenz-Validierung
  - 0082 Stern 3 + PuzzleValidator + Anbindung an den Levelabschluss
  - 0083 Sterne-Anzeige und Feedback
  - 0084 2D-Planungskarten mit Terrain-Draufsicht
  - 0085 3D-Terrain-Rekonstruktion in der Simulation
  - 0086 Godmode und Lösungsfindung für Terrain-Levels
  - 0087 Musiksynchrone Terrain-Effekte (TerrainVisualEventController)
- Akzeptanzkriterien (Gesamt, aus der Spezifikation): Bahn im Editor definieren ->
  durchgehendes 3D-Terrain -> Blöcke -> mischen und neu anordnen; unterschiedliche
  Blöcke funktional kompatibel; mindestens zwei gültige Anordnungen; Trigger bleiben
  an ihrer Zelle; unterschiedliche Pfade ergeben unterschiedliche Trigger-Sequenzen;
  Original = eindeutige perfekte Lösung, nahtlos rekonstruierbar; die drei Sterne
  unterscheiden funktional / musikalisch / perfekt korrekt.

## Notizen

- 2026-12-18 Phasen 1-3 umgesetzt (Build fehlerfrei, Logik per Test-Harness und
  EditMode-Tests geprüft, noch nicht in Unity manuell getestet):
  - **Daten:** `LevelData.TerrainPuzzle` (`TerrainPuzzleData`): Settings, Blöcke,
    `Placement` (Block-ID pro Zelle). Die Referenzlösung bleibt über
    `TerrainBlockData.OriginalCell` immer erhalten.
  - **Generierung:** `TerrainGenerator` (deterministisch: Seed, eigenes Hash-Rauschen)
    -> `TerrainHeightfield` -> `TerrainBlockGenerator` schneidet pro Zelle einen Block
    (Kantensamples werden geteilt -> Original nahtlos). Blöcke haben relatives
    Höhenprofil, Features pro Sample (Ground/Track/River/Lake/Mountain), eine relative
    Rillenhöhe pro Öffnung und ein gewürfeltes Gefälle (ganze `heightStep`-Stufen).
  - **Kompatibilität:** `TerrainCompatibilityValidator` trennt funktional
    (Öffnungen + nie bergauf + nicht unter den Boden; absolute Höhe hängt an der
    Kette) und visuell (Kantenprofile: Höhe + Features). `Evaluate()` liefert pro
    Bahn funktional ja/nein, absolute Höhen und alle Nähte; `IsPerfect()` =
    Original-Platzierung + nahtlos + funktional.
  - **Pfad-Logik geteilt:** `GridPathTracer` (aus `PathValidator` herausgelöst) -
    Spiel und Terrain-Puzzle gehen exakt denselben Weg.
  - **Laufzeit:** `PathPipe.TerrainBlockId` wandert mit jedem Tausch/Schub;
    `PathGrid.LastTerrainEvaluation` wird bei jedem `Revalidate()` neu berechnet.
  - **Editor:** Abschnitt "Terrain-Puzzle" im Level Grid Editor (Generieren, Prüfen,
    Original wiederherstellen, Alternativen suchen, 3D-Vorschau, Block-ID-Overlay).
    Randomize (beide Modi) und Drag-Tausch bewegen die Blöcke mit.
- 2026-12-18 Phase 4 umgesetzt (0080-0082 Done), dazu Prototypen für Sterne-Anzeige (0083),
  Gefälle-Pfeile (0084) und Godmode (0086). Nächster großer Schritt: Phase 5 (0085, 3D).
