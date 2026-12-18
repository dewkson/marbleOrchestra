---
id: 0082
title: Stern 3 und PuzzleValidator mit Anbindung an den Levelabschluss
type: Feature
priority: High
status: Done
area: Gameplay
created: 2026-12-18
---

# 0082 - Stern 3 und PuzzleValidator mit Anbindung an den Levelabschluss

## Beschreibung

Phase 4, Stern 3: Der dritte Stern gibt es, wenn die Original-Anordnung
rekonstruiert wurde: alle Blöcke auf ihren Original-Positionen, Terrain nahtlos,
Flüsse/Seen/Bergrücken verbunden. Primär über Block-IDs und Original-Positionen,
zusätzlich geometrische und Feature-Konsistenzprüfung. Danach die drei Sterne in
einem modularen `PuzzleValidator` (IsPlayable / IsMusicSequenceCorrect /
IsPerfectLandscape) bündeln und an das bestehende Levelabschluss-System anbinden.

## Details

- Grundlage existiert: `TerrainArrangementEvaluation.IsPerfect(area)`
  (= `IsOriginalPlacement` + `IsSeamless` + `IsFunctional`, siehe 0079).
- Zu tun:
  - `PuzzleValidator` mit drei unabhängigen Prüfungen pro SubLevel/Level, erweiterbar.
  - Ergebnis pro SubLevel speichern (bester erreichter Stand) und an
    `MarbleController.IsLevelComplete`, den Winning Screen (0070) und die
    SubLevel-Fortschrittsanzeige (0073) anbinden.
  - Klären: Zählt ein SubLevel als "gelöst" (weiter freigeschaltet) schon ab Stern 1?
- Akzeptanz: Nur die Original-Anordnung ergibt Stern 3; jede andere funktionale
  Anordnung nicht.

## Notizen

- 2026-12-18 umgesetzt (Build fehlerfrei, Logik per EditMode-Tests geprüft, noch nicht in Unity getestet):
  - `PuzzleValidator` (`IsPlayable` / `IsMusicSequenceCorrect` / `IsPerfectLandscape`, `Rate` ->
    `PuzzleRating` mit Hinweis), `PuzzleReference` (Original einmal ausgewertet).
  - `PathGrid.GetPuzzleRating(area)` / `GetBestPuzzleRating(area)` - bei jedem `Revalidate`
    neu, Bestwert pro Sitzung.
  - Levelabschluss: SubLevel-Freischaltung und `IsLevelComplete` hängen über Stern 1 (0080)
    am bestehenden System. Sterne im Winning Screen / in der Fortschrittsanzeige -> 0083.
