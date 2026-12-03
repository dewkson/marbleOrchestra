---
id: 0072
title: Godmode - Level per Hidden Button automatisch lösen
type: Feature
priority: Medium
status: Open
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

