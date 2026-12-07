---
id: 0073
title: Sublevel-Fortschrittsanzeige mit Instrumenten-Sprites
type: Feature
priority: Medium
status: Done
area: UI
created: 2026-12-07
---

# 0073 - Sublevel-Fortschrittsanzeige mit Instrumenten-Sprites

## Beschreibung

Ich hätte gerne eine UI Anzeige für den Fortschritt im aktuellen Level. Für mein Demo Level habe ich zum Beispiel 6 Sublevels mit eigenen Instrumenten, die auch in der Planungsphase auf den TrackBlocks angezeigt werden. Ich würde gerne im Editor beim Sublevel ebenfalls ein Icon/Sprite definieren können und im Spiel dann den Gesamtfortschritt so anzeigen, dass alle 6 Instrumenten-Sprites angezeigt werden. Wenn das jeweilige Sublevel noch nicht gelöst wurde ist das entsprechende Sprite noch etwas transparenter dargestellt oder in Grautönen und erst wenn das Level gelöst wurde, ist es farblich dargestellt, sodass der Spieler versteht: "Ah ich habe schon 4 von 6 Sublevels gelöst und ich habe noch 2 Levels vor mir und das werden die Instrumente Bass und Xylofon sein".

## Details

- Betroffene Systeme:
  - `SubLevelDefinition` in `Assets/Scripts/Grid/LevelData.cs`: neues
    optionales Sprite-Feld (Icon) pro Sublevel.
  - `Assets/Scripts/Grid/Editor/LevelGridEditorWindow.cs`: Sprite beim
    Sublevel im Level Grid Editor setzbar machen.
  - Gelöst-Status pro Sublevel aus `PathGrid` (bestehende Solve-Logik,
    vgl. 0070) als Datenquelle.
  - Neue UI-Komponente analog zu den bestehenden UI-Scripts
    (z.B. `PlaybackHintUI`, Layout PC/Mobile via `GameViewLayout`, vgl. 0060).
- Akzeptanzkriterien:
  - Im Editor kann pro Sublevel ein Icon/Sprite hinterlegt werden.
  - Im Spiel werden alle Sublevel-Icons des aktuellen Levels nebeneinander
    angezeigt.
  - Ungelöste Sublevels: Icon transparenter bzw. in Grautönen.
  - Gelöste Sublevels: Icon in voller Farbe.
  - Anzeige aktualisiert sich, sobald ein Sublevel gelöst wird.

## Notizen


- 2026-12-07: Umgesetzt (noch nicht in Unity getestet, Build per dotnet fehlerfrei).
  - `SubLevelDefinition` hat ein neues optionales Feld `icon` (Sprite). Im Level Grid Editor steht es in der SubLevel-Zeile als Feld "Icon" rechts neben "Takt".
  - Neue Komponente `SubLevelProgressUI` (wird von `PlaybackHintUI` automatisch hinzugefügt, eigenes Canvas, kein Szenen-Setup). Die Icons aller SubLevels stehen in einer Reihe, zentriert unter dem SubLevel-Namen oben. Ungelöst: Graustufen-Kopie des Icons, halbtransparent (`unsolvedAlpha`). Gelöst (gültige Bahn, gleiche Quelle wie der Gewinn-Check aus 0070): volle Farbe mit kurzem Pop-in. Das SubLevel im Fokus wird etwas größer gezeigt (`focusedScale`).
  - Die Graustufen-Kopie wird zur Laufzeit einmal pro Sprite erzeugt (über eine RenderTexture, daher kein "Read/Write" im Import und kein eigener Shader nötig). Bei eng gepackten Atlas-Sprites gibt es als Fallback eine dunkle Tönung.
  - SubLevels ohne Icon erscheinen als Platzhalter-Kreis (grau bzw. grün). Hat kein SubLevel ein Icon, wird die Leiste nicht angezeigt.
  - `GameViewLayout`: neue Konstanten `ProgressIconSize`/`ProgressIconSpacing`/`ProgressGap`. Solange die Leiste sichtbar ist, vergrößert sich `TopReservedRef`, damit `CameraFitter` das Planungsgrid darunter einpasst.
- 2026-12-07 Nachtrag: Darstellung überarbeitet (noch nicht in Unity getestet, Build fehlerfrei).
  - Jedes Icon liegt jetzt auf einer kleineren, quadratischen Kachel (52 statt 72 Referenz-Einheiten) mit dunklem Hintergrund und Rahmen.
  - Rahmen: ungelöst schwach weiß, gelöst grün. Das SubLevel im Fokus (beim Planen das bearbeitete, im 3D-Playmodus das verfolgte) hat einen dicken gelben Rahmen. In der freien Kamera gibt es keine Fokus-Markierung, gelöste SubLevels bleiben aber an farbigem Icon und grünem Rahmen erkennbar.
  - Platzierung oben rechts, in der Zeile des SubLevel-Namens. Passt der längste SubLevel-Name nicht daneben (z.B. Hochformat/Mobile), rücken die Kacheln rechtsbündig in eine eigene Zeile darunter (`GameViewLayout.SubLevelProgressBelowTitle`), und `CameraFitter` hält das Grid davon frei.
  - Farben, Rahmenstärken und Icon-Größe sind im Inspector an `SubLevelProgressUI` einstellbar.
- 2026-12-07 Nachtrag 2: Kacheln wieder größer (64 Referenz-Einheiten, Abstand 12). Platzierung jetzt unten rechts, rechtsbündig, knapp über den Player-Controls (Play/Zurück/Weiter), also auch über dem Track-Wechsel-Panel im Playmodus (`GameViewLayout.ProgressBottomY`). Solange die Leiste sichtbar ist, wächst `BottomReservedRef` um ihre Zeile, damit `CameraFitter` das Grid frei hält. Die Platzierung neben dem SubLevel-Namen samt Namens-Vermessung ist entfallen.
- 2026-12-07 Nachtrag 3: Neue Info-Zeile knapp über den Player-Controls (`GameViewLayout.InfoRowBottomY`, Höhe `InfoRowHeight` = 72). Der SubLevel-Name ist von oben dorthin gewandert und steht zentriert in der linken Bildschirmhälfte. Lange Namen werden automatisch kleiner. Die Instrumenten-Kacheln (jetzt 72 statt 64) stehen rechtsbündig in der rechten Hälfte, auf gleicher Höhe und gleich hoch wie der Name. Passen sie nicht in die rechte Hälfte (z.B. 6 Kacheln im Hochformat), wird die ganze Reihe leicht verkleinert. Oben bleibt nur noch das Statusfeld, `TopReservedRef`/`BottomReservedRef` sind entsprechend angepasst.
- 2026-12-07 Nachtrag 4: Die Kacheln sind jetzt 88 groß und stehen zentriert oben unter dem Statusfeld (`GameViewLayout.ProgressTopY`). Der SubLevel-Name steht wieder oben, direkt unter den Kacheln (ohne Kacheln direkt unter dem Statusfeld, `LevelTitleTopY`). Die Info-Zeile unten über den Player-Controls ist entfallen. Ist die Reihe breiter als der Bildschirm, wird sie verkleinert.
  - Kacheln sind Buttons: Ein Klick springt direkt zum SubLevel, sofern es freigeschaltet ist. Neu dafür sind `MarbleController.CanJumpToSubLevel` und `PressSubLevelTile`. Freigeschaltet heißt dasselbe wie bei Zurück/Weiter: schon erreicht oder das nächste nach einem gelösten. Im Playmodus kommt zusätzlich jedes SubLevel mit gültiger Bahn in Frage. Gesperrte Kacheln und die Kachel im Fokus sind nicht klickbar. Beim Hovern oder Drücken wird die Kachel heller.
- 2026-12-07 Nachtrag 5: Der SubLevel-Name (Levelüberschrift) wird nicht mehr angezeigt. Er ist komplett aus `FreeCameraReturnButtonUI` entfernt, samt `LevelTitle*` in `GameViewLayout`. Der Abstand zwischen Statusfeld und Instrumenten-Kacheln ist größer geworden (`ProgressGap` 14 → 36). Oben reserviert `TopReservedRef` jetzt Platz bis unter die Kacheln.
