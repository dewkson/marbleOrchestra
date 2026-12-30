---
id: 0087
title: Musiksynchrone Terrain-Effekte (TerrainVisualEventController)
type: Feature
priority: Medium
status: Open
area: Gameplay
created: 2026-12-18
---

# 0087 - Musiksynchrone Terrain-Effekte (TerrainVisualEventController)

## Beschreibung

Phase 6: Das Musik-Trigger-System um synchronisierte Umwelt-Effekte erweitern - eine
lebendige Miniatur-Diorama, die auf die Musik reagiert (Wasser pulsiert bei Kick/Bass,
Flüsse senden Lichtwellen, Bergrücken leuchten bei bestimmten Instrumenten,
Terrain-Abschnitte blitzen auf). Modular: Effekte an bestehende Trigger-Events
hängen, ohne sie im Musiksystem hart zu verdrahten. Prototyp: eine
Wasser-/Fluss-Animation, die auf einen gewählten Trigger reagiert.

## Details

- Andocken an `BlockTrigger.Fire()` bzw. `BlockVisualEffectSystem` (0068) - der
  Controller abonniert Trigger-Events, das Musiksystem kennt ihn nicht.
- Wasser-Samples kennt jeder Block (`TerrainFeature.River`/`Lake`,
  `TerrainBlockData.FeatureFlags`) - geeignet für Shader-/Material-Puls.
- Abhängig von 0085 (echte 3D-Terrainblöcke).

## Notizen
- 2026-12-30 Erster Baustein (aus 0090-Effekten): Der Fluss fließt nur mit dem Bass. `TerrainFeatureEvents.NoteStarted`
  liefert pro Trigger Position, Audio-Clip und Länge (`TerrainNote`); `TerrainWaterFlowEffect` „Nur mit Musik“ +
  Filter „Bass“ (Clip-Name): beim Ton sofort schnell, dann quadratisch langsamer bis zum Verklingen, danach Stillstand
  bis zum nächsten Bass-Ton.
