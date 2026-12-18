---
id: 0081
title: Stern 2: Musiksequenz-Validierung (MusicSequenceValidator)
type: Feature
priority: High
status: Done
area: Audio
created: 2026-12-18
---

# 0081 - Stern 2: Musiksequenz-Validierung (MusicSequenceValidator)

## Beschreibung

Phase 4, Stern 2: Der zweite Stern gibt es, wenn der Murmelpfad die beabsichtigte
Trigger-Sequenz reproduziert. Trigger bleiben an ihren Zellen und wandern nicht mit
den Blöcken. Vergleich der tatsächlichen Trigger-Ereignisse mit der Sequenz der
Original-Lösung: Trigger-Identität/Instrument, Reihenfolge und musikalisches Timing
(quantisierte Beats statt Float-Zeit). Alle definierten Trigger müssen an der
richtigen musikalischen Position ausgelöst werden.

## Details

- Timing ist bereits quantisiert: jede Zelle ist genau ein Beat
  (`MarbleController.RunAlongPath3D`, `TrackTraceSegment`), der Trigger feuert bei
  konstanter Phase (`ImpactTime`). Erwartete Sequenz pro Bahn = Liste
  (Beat-Index im Pfad, Zelle/Content-Id/Instrument) über alle Trigger-Zellen des
  Original-Pfads (`TerrainPuzzleData.GetOriginalPlacement()` ->
  `TerrainGenerator.TracePath`). Start/Ziel sind stumm.
- Rein logisch aus der Anordnung berechenbar (kein Abspielen nötig); optional
  zusätzlich Laufzeit-Ereignisse mitschreiben und gegen die Vorhersage prüfen.
- Zu beachten: Loop-Länge (`LapLengthInSteps`, SubLevel-Takt) - eine kürzere Bahn
  verschiebt den Loop; mehrere Bahnen/SubLevels; Trigger-Zellen, die vom Pfad gar
  nicht berührt werden.
- Akzeptanz: Original = Stern 2; ein funktionaler Umweg, der Trigger in anderer
  Reihenfolge/auf anderem Beat trifft oder einen Trigger auslässt = kein Stern 2.

## Notizen

- 2026-12-18 umgesetzt (Build fehlerfrei, Logik per EditMode-Tests geprüft, noch nicht in Unity getestet):
  - `MusicSequenceValidator`: Sequenz pro Bahn = Takt-Länge (wie `LapLengthInSteps`) + (Beat, Sound)
    für jede `SoundTriggerContent`-Zelle; Beat = Pfadschritt - 1. Gleicher Sound-Asset = gleicher
    Ton (`TerrainPuzzleContext.SoundKey`), ein anderer Weg mit denselben Tönen auf denselben Beats
    zählt also. Xylofon-Pads ohne Sound zählen nicht.
  - Referenz = Bahnen der Original-Anordnung (`PuzzleReference.ExpectedMusic`), nur funktionale
    Bahnen zählen. Rein aus der Anordnung berechnet - Laufzeit-Mitschnitt nicht umgesetzt.
- 2026-12-18 Regel vereinfacht (Entscheidung Nutzer): Für Stern 2 reicht es, wenn **alle
  Musik-Trigger der Original-Lösung ausgelöst** werden - Reihenfolge und Timing sind egal,
  zusätzliche Trigger schaden nicht. Das korrekte Timing kommt mit Stern 3 (Original-Anordnung).
  `MusicSequenceValidator.TriggeredCells` / `AllTriggersFired`, `PuzzleReference.ExpectedTriggers`,
  `PuzzleValidator.IsMusicCorrect`. Ohne Trigger im Bereich folgt Stern 2 Stern 1. Hinweis nennt
  nur die Anzahl stummer Trigger. Die beat-genaue Sequenz (`BuildSequence`/`Matches`) bleibt für
  die Editor-Anzeige und eine evtl. strengere Regel später erhalten.
