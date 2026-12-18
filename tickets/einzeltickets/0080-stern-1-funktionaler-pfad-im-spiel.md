---
id: 0080
title: Stern 1: Funktionaler Pfad im Spiel
type: Feature
priority: High
status: Done
area: Gameplay
created: 2026-12-18
---

# 0080 - Stern 1: Funktionaler Pfad im Spiel

## Beschreibung

Phase 4, Stern 1: Der Spieler bekommt den ersten Stern, wenn ein gültiger Murmelpfad
Start und Ziel verbindet - Verbindungen gültig, Höhenübergänge physikalisch möglich,
die Murmel erreicht das Ziel. Nicht jeder Block muss benutzt werden; alternative
funktionale Lösungen sind erlaubt.

## Details

- Grundlage existiert: `TerrainArrangementEvaluation.IsFunctional(area)` /
  `TerrainTrackEvaluation.IsFunctional` (siehe 0079), live in
  `PathGrid.LastTerrainEvaluation`.
- Zu tun:
  - `PuzzleValidator.IsPlayable(area)` als schlanke Fassade darüber.
  - Entscheiden, was im Spiel passiert, wenn die Pipes verbunden sind, die Höhen
    aber nicht passen (Block bergauf): Play sperren (`MarbleController.CanPlay`),
    Pfad in der 2D-Planung anders einfärben (`CellConnectivity`) oder die Murmel
    sichtbar scheitern lassen. Heute spielt die Bahn wie bisher.
  - `PathGrid`/`MarbleController`: Terrain-Levels nutzen für "Bahn gültig" die
    Terrain-Bewertung statt nur `GoalReached`.
- Akzeptanz: Zwei verschiedene funktionale Anordnungen erhalten beide Stern 1; eine
  Anordnung mit Bergauf-Block nicht.

## Notizen

- 2026-12-18 umgesetzt (Build fehlerfrei, Logik per EditMode-Tests geprüft, noch nicht in Unity getestet):
  - `PuzzleValidator.IsPlayable(evaluation, area)` = `TerrainArrangementEvaluation.IsFunctional`.
  - **Entscheidung:** Eine Bahn, deren Pipes das Ziel erreichen, die die Murmel aber bergauf
    (oder unter den Boden) rollen müsste, gilt im Spiel als NICHT fertig: `PathGrid.Revalidate`
    (`ApplyTerrainPuzzle`) setzt ihr `GoalReached` auf false -> kein grüner Rahmen, kein Play,
    kein SubLevel-Fortschritt. Die Karten bleiben "verbunden", der Pfeil des schuldigen Blocks
    wird rot (`TerrainCardMarker`).
