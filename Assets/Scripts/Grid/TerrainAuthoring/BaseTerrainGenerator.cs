using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// What the track fixes on the terrain lattice (see
    /// BaseTerrainGenerator.ComputeRailFrame): which samples lie on a rail
    /// block and at what height its top sits there, and how far every
    /// sample is from the nearest rail cell. Derived from the TrackLayout
    /// each time - never stored, so a changed track only means recomputing.
    /// </summary>
    public sealed class TerrainRailFrame
    {
        public int SamplesX;
        public int SamplesY;
        public int Steps;
        public bool[] Pinned;       // in a track's rail corridor or on a preview card's block
        public float[] PinValue;    // the rail's shoulder height there (the lower one where two rails meet)
        public float[] RailDistance; // distance to the nearest corridor / preview block, in cells (0 inside)
        public float[] NearestRailHeight; // shoulder height at the nearest rail cell's center (start value for the fill)
        public bool AnyRail;
    }

    /// <summary>
    /// Stage A of the terrain-first workflow (ticket 0085): a simple,
    /// technically valid starting landscape for a track - meant to be
    /// refined by hand, not to be the final look.
    ///
    /// 1. Rail frame: every lattice sample in a track's rail corridor
    ///    (groove + railShoulderWidth, TrackLayout.TryGetRailPin) or on a
    ///    preview card is pinned to the rail block's top (shoulder height,
    ///    TrackConstraintSolver - the same numbers the spawner builds). The
    ///    rest of a track cell is landscape like any other cell.
    ///    Where two rails of different height share an edge (a trigger
    ///    fall), the lower one wins, like SeamlessTerrain: below a rail's top
    ///    its side wall closes the gap.
    /// 2. Harmonic fill: every other sample is the smooth (Laplace)
    ///    interpolation between the pinned rails - no steps, no ridges where
    ///    the nearest rail switches. Solved by SOR, like SeamlessTerrain's
    ///    correction field.
    /// 3. Landscape: away from the rails (beyond protectionMargin, blended
    ///    in over blendDistance) the terrain is shifted by landscapeOffset
    ///    and gets gentle seeded noise. Inside the margin it stays exactly
    ///    the fill, which meets the rails without a seam.
    ///
    /// Pure and deterministic (DeterministicNoise), so the same track and
    /// settings always give the same terrain.
    /// </summary>
    public static class BaseTerrainGenerator
    {
        private const float SorOmega = 1.9f;

        public static float[] Generate(TrackLayout layout, BaseTerrainSettings settings, float cellSize, float fallbackHeight)
        {
            TerrainRailFrame frame = ComputeRailFrame(layout, settings, cellSize);
            int count = frame.SamplesX * frame.SamplesY;
            float[] heights = new float[count];

            // 2. Harmonic fill between the pinned rails.
            for (int k = 0; k < count; k++)
                heights[k] = frame.Pinned[k] ? frame.PinValue[k] : frame.AnyRail ? frame.NearestRailHeight[k] : fallbackHeight;
            if (frame.AnyRail)
            {
                int iterations = Mathf.Min(4000, 6 * Mathf.Max(frame.SamplesX, frame.SamplesY));
                Relax(heights, frame.Pinned, frame.SamplesX, frame.SamplesY, iterations, SorOmega);
            }

            // 3. Landscape away from the rails.
            float seedOffsetX = DeterministicNoise.Hash(settings.seed, 17, 3) * 1000f;
            float seedOffsetY = DeterministicNoise.Hash(settings.seed, 29, 5) * 1000f;
            float frequency = Mathf.Max(settings.noiseFrequency, 0.01f);
            for (int vy = 0; vy < frame.SamplesY; vy++)
            {
                for (int vx = 0; vx < frame.SamplesX; vx++)
                {
                    int k = vy * frame.SamplesX + vx;
                    if (frame.Pinned[k]) continue;

                    float openness = Openness(frame.RailDistance[k], settings);
                    if (openness <= 0f) continue;

                    float px = vx / (float)frame.Steps, py = vy / (float)frame.Steps;
                    float noise = DeterministicNoise.Fbm(px * frequency + seedOffsetX, py * frequency + seedOffsetY, settings.seed) * 2f - 1f;
                    float h = heights[k] + openness * (settings.landscapeOffset + noise * settings.noiseAmplitude);
                    heights[k] = Mathf.Clamp(h, settings.minHeight, Mathf.Max(settings.minHeight, settings.maxHeight));
                }
            }

            return heights;
        }

        /// 0 inside the protected corridor, rising smoothly to 1 over
        /// blendDistance - how free a sample is from the track. The
        /// sculpting tools will use the same weight (1 - Openness =
        /// protection).
        public static float Openness(float railDistance, BaseTerrainSettings settings) =>
            DeterministicNoise.SmoothStep01((railDistance - settings.protectionMargin) / Mathf.Max(settings.blendDistance, 1e-3f));

        public static TerrainRailFrame ComputeRailFrame(TrackLayout layout, BaseTerrainSettings settings, float cellSize) =>
            ComputeRailFrame(layout, settings.Steps, settings.railShoulderWidth, cellSize);

        public static TerrainRailFrame ComputeRailFrame(TrackLayout layout, int steps, float shoulderWidth, float cellSize)
        {
            int width = layout.Width, height = layout.Height;
            TerrainRailFrame frame = new TerrainRailFrame
            {
                Steps = steps,
                SamplesX = width * steps + 1,
                SamplesY = height * steps + 1,
                AnyRail = layout.RailCellCount > 0
            };
            int count = frame.SamplesX * frame.SamplesY;
            frame.Pinned = new bool[count];
            frame.PinValue = new float[count];
            frame.RailDistance = new float[count];
            frame.NearestRailHeight = new float[count];

            List<TrackLayoutCell> rails = new List<TrackLayoutCell>(layout.Cells);
            float[] railCenterHeight = new float[rails.Count];
            for (int r = 0; r < rails.Count; r++) layout.TryGetShoulderHeight(rails[r].Cell, Vector2.zero, out railCenterHeight[r]);
            List<Vector2[]> centerlines = layout.CenterlinePolylines();
            float corridor = layout.Settings.GrooveRadius + shoulderWidth;

            for (int vy = 0; vy < frame.SamplesY; vy++)
            {
                for (int vx = 0; vx < frame.SamplesX; vx++)
                {
                    int k = vy * frame.SamplesX + vx;

                    // Pins: the rail corridor (track blocks) or the whole
                    // block top (preview cards) of every cell this sample
                    // lies in or on the edge of.
                    foreach (Vector2Int cell in TouchingCells(vx, vy, steps, width, height))
                    {
                        Vector2 offset = new Vector2((vx / (float)steps - 0.5f - cell.x) * cellSize, (vy / (float)steps - 0.5f - cell.y) * cellSize);
                        if (!layout.TryGetRailPin(cell, offset, shoulderWidth, out float shoulder)) continue;
                        frame.PinValue[k] = frame.Pinned[k] ? Mathf.Min(frame.PinValue[k], shoulder) : shoulder;
                        frame.Pinned[k] = true;
                    }

                    // Distance to the nearest fixed part (cells): a track's
                    // corridor, or a preview card's square.
                    float px = vx / (float)steps - 0.5f, py = vy / (float)steps - 0.5f;
                    float best = float.PositiveInfinity;
                    float bestHeight = 0f;
                    for (int r = 0; r < rails.Count; r++)
                    {
                        float dx = Mathf.Max(Mathf.Abs(px - rails[r].Cell.x) - 0.5f, 0f);
                        float dy = Mathf.Max(Mathf.Abs(py - rails[r].Cell.y) - 0.5f, 0f);
                        float d = dx * dx + dy * dy;
                        if (d >= best) continue;
                        best = d;
                        bestHeight = railCenterHeight[r];
                    }
                    float distance = float.PositiveInfinity;
                    foreach (TrackLayoutCell rail in rails)
                    {
                        if (!rail.IsPreview) continue;
                        float dx = Mathf.Max(Mathf.Abs(px - rail.Cell.x) - 0.5f, 0f);
                        float dy = Mathf.Max(Mathf.Abs(py - rail.Cell.y) - 0.5f, 0f);
                        distance = Mathf.Min(distance, Mathf.Sqrt(dx * dx + dy * dy));
                    }
                    if (centerlines.Count > 0)
                    {
                        float toCenterline = TrackLayout.DistanceToPolylines(new Vector2(px * cellSize, py * cellSize), centerlines);
                        distance = Mathf.Min(distance, Mathf.Max(toCenterline - corridor, 0f) / cellSize);
                    }
                    if (frame.Pinned[k]) distance = 0f;

                    frame.RailDistance[k] = frame.AnyRail ? distance : float.PositiveInfinity;
                    frame.NearestRailHeight[k] = bestHeight;
                }
            }
            return frame;
        }

        /// Every in-bounds cell a sample point lies in or on the edge of
        /// (same rule as SeamlessTerrain.TouchingCells).
        public static IEnumerable<Vector2Int> TouchingCells(int vx, int vy, int steps, int width, int height)
        {
            int xA = vx % steps == 0 ? vx / steps - 1 : vx / steps;
            int xB = vx / steps;
            int yA = vy % steps == 0 ? vy / steps - 1 : vy / steps;
            int yB = vy / steps;

            for (int y = yA; y <= yB; y++)
            {
                if (y < 0 || y >= height) continue;
                for (int x = xA; x <= xB; x++)
                {
                    if (x < 0 || x >= width) continue;
                    yield return new Vector2Int(x, y);
                }
            }
        }

        /// Gauss-Seidel / SOR towards the mean of the neighbours, pinned
        /// samples fixed, the grid border free (Neumann) - converges to the
        /// harmonic interpolation between the pins.
        private static void Relax(float[] field, bool[] pinned, int samplesX, int samplesY, int iterations, float omega)
        {
            for (int it = 0; it < iterations; it++)
            {
                float maxChange = 0f;
                for (int vy = 0; vy < samplesY; vy++)
                {
                    for (int vx = 0; vx < samplesX; vx++)
                    {
                        int k = vy * samplesX + vx;
                        if (pinned[k]) continue;

                        float sum = 0f;
                        int n = 0;
                        if (vx > 0) { sum += field[k - 1]; n++; }
                        if (vx < samplesX - 1) { sum += field[k + 1]; n++; }
                        if (vy > 0) { sum += field[k - samplesX]; n++; }
                        if (vy < samplesY - 1) { sum += field[k + samplesX]; n++; }

                        float change = omega * (sum / n - field[k]);
                        field[k] += change;
                        maxChange = Mathf.Max(maxChange, Mathf.Abs(change));
                    }
                }
                if (maxChange < 1e-6f) break;
            }
        }
    }
}
