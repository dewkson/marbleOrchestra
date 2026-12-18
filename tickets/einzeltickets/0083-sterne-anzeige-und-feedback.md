---
id: 0083
title: Sterne-Anzeige und Feedback für das Terrain-Puzzle
type: Feature
priority: Medium
status: In Progress
area: UI
created: 2026-12-18
---

# 0083 - Sterne-Anzeige und Feedback für das Terrain-Puzzle

## Beschreibung

Phase 6: Visuelles Feedback für die Ergebnisse der drei Sterne.

## Details

- Anzeige der erreichten Sterne pro SubLevel (z.B. in `SubLevelProgressUI`) und im
  Winning Screen (0070).
- Optional Hinweise in der Planung, z.B. sichtbare Nähte zwischen Nachbarblöcken
  (Daten liegen in `TerrainArrangementEvaluation.Seams`) - nur so viel, dass die
  Lösung nicht verraten wird.
- Abhängig von 0080-0082.

## Notizen

- 2026-12-18 Prototyp: `TerrainStarsUI` (oben rechts, drei Sterne Pfad/Musik/Landschaft für das
  SubLevel im Fokus, Pop beim Erreichen, optionale Hinweiszeile `showHint`). PathGrid fügt sie
  bei Terrain-Levels automatisch hinzu. Offen: Winning Screen, SubLevel-Kacheln, Lokalisierung
  (Texte noch fest deutsch), Abgleich mit dem Mobile-Layout.
- 2026-12-18 Position geändert: Die Sterne lagen oben rechts im Bereich des Status-/Hinweis-Banners.
  Jetzt zentriert direkt über den Player-Controls (`GameViewLayout.PuzzleStarsBottomY`); die Zeile
  wird in `BottomReservedRef` reserviert (`PuzzleStarsHeight`), CameraFitter hält das Grid frei.
  Hinweistext steht über den Sternen.
- 2026-12-18 Position erneut geändert (Wunsch Nutzer): zentriert direkt unter dem Status-Banner
  (`GameViewLayout.PuzzleStarsTopY`), die SubLevel-Kacheln rücken darunter; Teil von `TopReservedRef`.
  Hinweistext im Spiel entfernt (Hinweis nur noch im Editor bei "Check"), Beschriftung größer (28).
  Beschriftungen über `Loc` (`StarPath`/`StarMusic`/`StarLandscape`, en/de). Alle Texte des
  Terrain-Puzzles (Hinweise, Editor-Panel, Tooltips, Warnungen) auf Englisch umgestellt.
- 2026-12-18 Sterne nur noch im 3D-Playmodus (`MarbleController.IsPlaying`), nicht im Planungsmodus.
  Position: unter dem Status-Banner bzw. unter den SubLevel-Kacheln, falls diese sichtbar sind
  (`GameViewLayout.PuzzleStarsTopYCurrent`, gleitet mit wie die Kacheln). Reserviert nur während
  des Spielens Platz im oberen Band (3D-Framing); die 2D-Planungsansicht bleibt unverändert.
- 2026-12-18 Bugfix: Sterne verschwanden nach dem 2D->3D-Übergang, weil `TerrainStarsUI` am Grid-GameObject
  hing und `MarbleController.HidePlanningGrid` dieses im 3D-Modus deaktiviert. Jetzt eigenes Root-GameObject
  (`TerrainStarsUI.EnsureFor`). Position wieder oben rechts (Mobile mit SubLevel-Kacheln: unter den Kacheln).
  Das Status-Banner wird bei Terrain-Puzzles im Playmodus ausgeblendet (auch "Level complete").
- 2026-12-18 Position final: zentriert am oberen Rand an der Stelle des (im Playmodus ausgeblendeten) Status-Banners (`GameViewLayout.PuzzleStarsTopY`); SubLevel-Kacheln gleiten darunter (`ProgressTopYCurrent`). Reserviertes oberes Band unverändert.
- 2026-12-18 Dunkelgrauer, abgerundeter Hintergrund hinter Sternen + Beschriftung wie das Panel der Player-Controls (`UISprites.RoundedRect`, gemeinsame Farbe `GameViewLayout.ControlsPanelFill`, Innenabstand `ControlsPanelPadding`, Eckradius `ControlsPanelCornerRadius`, auf halbe Panelhöhe begrenzt). Was das Panel höher ist als das Status-Banner, wird im Playmodus zusätzlich oben reserviert (`PuzzleStarsExtra`).
