---
id: 0086
title: Godmode und Lösungsfindung für Terrain-Levels
type: Task
priority: Medium
status: In Progress
area: Tooling
created: 2026-12-18
---

# 0086 - Godmode und Lösungsfindung für Terrain-Levels

## Beschreibung

Godmode und Editor-Werkzeuge an das Terrain-Puzzle anpassen: Godmode soll bei
Terrain-Levels die Original-Anordnung herstellen (die gespeicherte Lösung), statt
irgendeine Lösung zu suchen. Bestehende Level-Assets speichern nur das gemischte
Layout - zum Generieren muss die Lösung erst wiederhergestellt werden.

## Details

- `PathGrid.SolveAllSubLevels`/`LevelAutoSolver`: bei `PathGrid.IsTerrainPuzzle` die
  Karten anhand ihrer `TerrainBlockId` auf `TerrainBlockData.OriginalCell` legen.
- Editor: Für Alt-Level ohne gespeicherte Lösung einen "Lösung suchen"-Knopf im
  Level Grid Editor (LevelAutoSolver arbeitet heute nur auf dem Laufzeit-`PathGrid`),
  damit man vor dem Generieren nicht von Hand lösen muss.
- 15-Puzzle: Randomize per Schieben hält die Original-Lösung erreichbar; ein
  Tausch-basierter Solver tut das nicht.

## Notizen

- 2026-12-18 Godmode legt bei Terrain-Levels alle Karten auf die Original-Zelle ihres Blocks
  (`PathGrid.BuildOriginalTerrainArrangement`) -> drei Sterne. Offen: "Lösung suchen" im Editor
  für Alt-Level.
