---
id: 0089
title: Level-Editor-Tabs auf Deutsch übersetzen
type: Task
priority: Medium
status: Open
area: Level Editor
created: 2026-12-20
---

# 0089 - Level-Editor-Tabs auf Deutsch übersetzen

## Beschreibung

Übrige Editor-Tabs des Level Grid Editors (Pipe, Content, Visuals, Tab-Namen, Fenster-Kopfbereich) auf Deutsch übersetzen: Feldnamen, Buttons, Hinweise, Dialoge und erklärende Tooltips (was die Einstellung sichtbar bewirkt, was kleine/große Werte bedeuten). Der Terrain-Tab ist bereits deutsch (Ticket 0085, Phase 3). Außerdem noch englische Meldungen aus dem alten Terrain-Puzzle-System (Naht-Beschreibungen, Problem-Hinweise). Code, Kommentare und Bezeichner bleiben englisch.

## Details

- Betroffen: `Assets/Scripts/Grid/Editor/LevelGridEditorWindow.cs` (ca. 80 UI-Stellen: `GUIContent`, `LabelField`, `Button`, `HelpBox`), Meldungstexte in `Assets/Scripts/Grid/TerrainPuzzle/*` (z. B. Nähte, Track-Probleme, Hinweise).
- Vorbild: `TerrainAuthoringPanel` (deutsche Labels per Namens-Tabelle, Tooltips aus `[Tooltip]`-Attributen).
- Akzeptanz: Alle sichtbaren Texte des Level Grid Editors deutsch; jede Einstellung hat einen erklärenden Tooltip.

## Notizen
