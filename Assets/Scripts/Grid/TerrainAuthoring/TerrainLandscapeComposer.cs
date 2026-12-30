using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Composes a natural looking landscape for a track in one go (Terrain
    /// tab, „Landschaft gestalten“): replaces the heightmap and every
    /// feature of a TerrainAuthoringData. Deterministic per seed.
    ///
    /// 1. Base: the rails' harmonic fill (BaseTerrainGenerator without
    ///    offset and noise) - the rail corridor exactly at rail height.
    /// 2. River course: the cheapest way from one border to the opposite one
    ///    through low ground, crossing the track as briefly as possible
    ///    (a bridge is drawn there, see TerrainRiverBridge); it flows from
    ///    its higher end to its lower one.
    /// 3. Relief, faded in with the distance from the rails (the generator's
    ///    Openness, so the track never changes): the landscape offset, rolling
    ///    hills, ridged mountains away from the track, and a valley along the
    ///    river.
    /// 4. Features, each spot checked by TerrainFeaturePlacement (slope,
    ///    track, water) plus a natural spacing: pine groves where a forest
    ///    noise is high, bushes along the river banks and at forest edges,
    ///    rocks on steep or high ground, a few lone trees and bushes.
    /// The track itself is never touched; cut the blocks again afterwards.
    /// </summary>
    public static class TerrainLandscapeComposer
    {
        public sealed class Recipe
        {
            public TerrainFeatureDefinition Pine;
            public TerrainFeatureDefinition Bush;
            public TerrainFeatureDefinition Rock;
            public TerrainFeatureDefinition River; // null = no river
            public int Seed = 1;
            public float FallbackHeight = 1f; // terrain height without any rail
            public float HillAmplitude = 0.16f;
            public float MountainHeight = 0.55f;
            public float ValleyDepth = 0.16f;
        }

        public sealed class Result
        {
            public bool Success;
            public string Error;
            public int Pines;
            public int Bushes;
            public int Rocks;
            public bool HasRiver;
            public int RiverPoints;
        }

        private const float TreeSpacing = 0.2f;  // world units between two pines
        private const float BushSpacing = 0.16f;
        private const float RockSpacing = 0.24f;
        private const int CandidatesPerCell = 70;

        public static Result Compose(TerrainAuthoringData data, TrackLayout layout, Recipe recipe)
        {
            Result result = new Result();
            if (data == null || layout == null || recipe == null) { result.Error = "Kein Terrain oder keine Strecke."; return result; }
            if (!data.HasTerrain || !data.Matches(layout.Width, layout.Height)) { result.Error = "Erst das Basis-Terrain erzeugen."; return result; }

            BaseTerrainSettings settings = data.Settings;
            int steps = data.StepsPerCell;
            float cellSize = data.CellSize;
            int sx = data.SamplesX, sy = data.SamplesY;
            TerrainRailFrame frame = BaseTerrainGenerator.ComputeRailFrame(layout, steps, settings.railShoulderWidth, cellSize);

            // 1. Rails only.
            BaseTerrainSettings flat = new BaseTerrainSettings
            {
                stepsPerCell = steps,
                railShoulderWidth = settings.railShoulderWidth,
                protectionMargin = settings.protectionMargin,
                blendDistance = settings.blendDistance,
                landscapeOffset = 0f,
                noiseAmplitude = 0f,
                noiseFrequency = settings.noiseFrequency,
                seed = settings.seed,
                minHeight = settings.minHeight,
                maxHeight = settings.maxHeight
            };
            float[] baseHeights = BaseTerrainGenerator.Generate(layout, flat, cellSize, recipe.FallbackHeight);
            if (baseHeights == null || baseHeights.Length != sx * sy) { result.Error = "Das Gelände passt nicht zur Strecke."; return result; }

            // Relief without the valley - also what the river looks for.
            int seed = recipe.Seed;
            float[] open = new float[sx * sy];
            float[] relief = new float[sx * sy];
            for (int vy = 0; vy < sy; vy++)
            {
                for (int vx = 0; vx < sx; vx++)
                {
                    int k = vy * sx + vx;
                    open[k] = frame.Pinned[k] ? 0f : BaseTerrainGenerator.Openness(frame.RailDistance[k], settings);
                    float cx = vx / (float)steps, cy = vy / (float)steps; // in cells
                    float hills = (DeterministicNoise.Fbm(cx * 0.9f, cy * 0.9f, seed) - 0.5f) * 2f;
                    float ridge = 1f - Mathf.Abs(2f * DeterministicNoise.Fbm(cx * 0.55f + 7.3f, cy * 0.55f + 2.1f, seed + 3) - 1f);
                    float far = DeterministicNoise.SmoothStep01((frame.RailDistance[k] - 0.5f) / 1.3f);
                    relief[k] = settings.landscapeOffset + recipe.HillAmplitude * hills + recipe.MountainHeight * far * ridge * ridge;
                }
            }

            // 2. River course.
            List<Vector2> course = null;
            if (recipe.River != null)
            {
                course = FindRiverCourse(data, frame, baseHeights, relief, open);
                if (course != null && course.Count >= 2) result.HasRiver = true;
                else course = null;
            }

            // 3. Heights.
            float valleyWidth = 0.55f * cellSize;
            float[] heights = new float[sx * sy];
            for (int vy = 0; vy < sy; vy++)
            {
                for (int vx = 0; vx < sx; vx++)
                {
                    int k = vy * sx + vx;
                    if (frame.Pinned[k]) { heights[k] = frame.PinValue[k]; continue; }
                    float landscape = relief[k];
                    if (course != null)
                    {
                        float d = DistanceToPolyline(data.SamplePosition(vx, vy), course);
                        float valley = Mathf.Exp(-(d * d) / (valleyWidth * valleyWidth));
                        landscape = Mathf.Lerp(landscape, Mathf.Min(landscape, settings.landscapeOffset) - recipe.ValleyDepth, valley);
                    }
                    float h = baseHeights[k] + open[k] * landscape;
                    heights[k] = Mathf.Clamp(h, settings.minHeight, Mathf.Max(settings.minHeight, settings.maxHeight));
                }
            }
            data.SetHeights(heights);

            // The features: all new.
            data.Features.Clear();
            if (course != null)
            {
                TerrainPathFeature river = data.Features.AddPath(recipe.River);
                foreach (Vector2 point in Resample(course, 0.7f * cellSize)) river.AddPoint(point);
                result.RiverPoints = river.Points.Count;
            }

            // 4. Vegetation and rocks, on the surface as it is shown (with the river bed).
            TerrainFeatureCorridor corridor = TerrainFeatureCorridor.Build(layout, data);
            TerrainAuthoringData surface = data.Features.PathCount > 0 ? data.CreateSurfaceView(corridor) : data;
            try
            {
                Scatter(data, surface, corridor, relief, open, recipe, result);
            }
            finally
            {
                if (surface != data)
                {
                    if (Application.isPlaying) Object.Destroy(surface);
                    else Object.DestroyImmediate(surface);
                }
            }

            result.Success = true;
            return result;
        }

        // --- River -----------------------------------------------------------

        /// Cheapest border-to-border path over the lattice (Dijkstra), trying
        /// left-right and bottom-top: cost grows with height and near the
        /// rails, so the river runs through low ground and crosses the track
        /// briefly. Returned from its higher end to its lower one.
        private static List<Vector2> FindRiverCourse(TerrainAuthoringData data, TerrainRailFrame frame, float[] baseHeights, float[] relief, float[] open)
        {
            int sx = data.SamplesX, sy = data.SamplesY;
            float[] ground = new float[sx * sy];
            float low = float.PositiveInfinity, high = float.NegativeInfinity;
            for (int k = 0; k < ground.Length; k++)
            {
                ground[k] = baseHeights[k] + open[k] * relief[k];
                low = Mathf.Min(low, ground[k]);
                high = Mathf.Max(high, ground[k]);
            }
            float range = Mathf.Max(0.05f, high - low);

            float[] cost = new float[sx * sy];
            for (int k = 0; k < cost.Length; k++)
            {
                float nearRail = 1f - DeterministicNoise.SmoothStep01((frame.RailDistance[k] - 0.1f) / 0.35f);
                cost[k] = 1f + 4f * (ground[k] - low) / range + 6f * nearRail;
            }

            int margin = Mathf.Max(1, data.StepsPerCell / 2); // keep away from the corners
            List<int> left = new List<int>(), right = new List<int>(), bottom = new List<int>(), top = new List<int>();
            for (int vy = margin; vy < sy - margin; vy++) { left.Add(vy * sx); right.Add(vy * sx + sx - 1); }
            for (int vx = margin; vx < sx - margin; vx++) { bottom.Add(vx); top.Add((sy - 1) * sx + vx); }

            List<int> best = null;
            float bestCost = float.PositiveInfinity;
            foreach ((List<int> from, List<int> to) in new[] { (left, right), (bottom, top) })
            {
                List<int> path = Cheapest(cost, sx, sy, from, to, out float total);
                if (path != null && total < bestCost) { bestCost = total; best = path; }
            }
            if (best == null || best.Count < 2) return null;
            if (ground[best[0]] < ground[best[best.Count - 1]]) best.Reverse(); // flow downhill

            List<Vector2> points = new List<Vector2>(best.Count);
            foreach (int k in best) points.Add(data.SamplePosition(k % sx, k / sx));
            // Ends just inside the grid, so the course starts and ends on a cell.
            float inset = 0.08f * data.CellSize;
            points[0] += (points[1] - points[0]).normalized * inset;
            points[points.Count - 1] += (points[points.Count - 2] - points[points.Count - 1]).normalized * inset;
            return points;
        }

        private static List<int> Cheapest(float[] cost, int sx, int sy, List<int> from, List<int> to, out float total)
        {
            int n = cost.Length;
            float[] dist = new float[n];
            int[] previous = new int[n];
            bool[] done = new bool[n];
            for (int k = 0; k < n; k++) { dist[k] = float.PositiveInfinity; previous[k] = -1; }
            foreach (int k in from) dist[k] = 0f;
            HashSet<int> targets = new HashSet<int>(to);

            for (int round = 0; round < n; round++)
            {
                int current = -1;
                float smallest = float.PositiveInfinity;
                for (int k = 0; k < n; k++)
                    if (!done[k] && dist[k] < smallest) { smallest = dist[k]; current = k; }
                if (current < 0) break;
                done[current] = true;
                if (targets.Contains(current))
                {
                    total = dist[current];
                    List<int> path = new List<int>();
                    for (int k = current; k >= 0; k = previous[k]) path.Add(k);
                    path.Reverse();
                    return path;
                }

                int cx = current % sx, cy = current / sx;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = cx + dx, ny = cy + dy;
                        if (nx < 0 || ny < 0 || nx >= sx || ny >= sy) continue;
                        int next = ny * sx + nx;
                        if (done[next]) continue;
                        float step = (dx != 0 && dy != 0 ? 1.41421f : 1f) * 0.5f * (cost[current] + cost[next]);
                        if (dist[current] + step < dist[next]) { dist[next] = dist[current] + step; previous[next] = current; }
                    }
                }
            }
            total = float.PositiveInfinity;
            return null;
        }

        /// Control points every `spacing` along the polyline (ends kept) -
        /// the river's own curve (TerrainPathCourse) smooths between them.
        private static List<Vector2> Resample(List<Vector2> polyline, float spacing)
        {
            List<Vector2> result = new List<Vector2> { polyline[0] };
            float carried = 0f;
            for (int i = 1; i < polyline.Count; i++)
            {
                Vector2 a = polyline[i - 1], b = polyline[i];
                float length = Vector2.Distance(a, b);
                float t = spacing - carried;
                while (t <= length)
                {
                    result.Add(Vector2.Lerp(a, b, t / length));
                    t += spacing;
                }
                carried = length - (t - spacing);
            }
            Vector2 end = polyline[polyline.Count - 1];
            if (Vector2.Distance(result[result.Count - 1], end) < 0.4f * spacing) result[result.Count - 1] = end;
            else result.Add(end);
            return result;
        }

        private static float DistanceToPolyline(Vector2 p, List<Vector2> polyline)
        {
            float best = float.PositiveInfinity;
            for (int i = 1; i < polyline.Count; i++)
            {
                Vector2 a = polyline[i - 1], ab = polyline[i] - a;
                float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                best = Mathf.Min(best, Vector2.Distance(p, a + ab * t));
            }
            return best;
        }

        // --- Vegetation and rocks ---------------------------------------------

        private static void Scatter(TerrainAuthoringData data, TerrainAuthoringData surface, TerrainFeatureCorridor corridor,
            float[] relief, float[] open, Recipe recipe, Result result)
        {
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            TerrainFeatureSpatialIndex index = new TerrainFeatureSpatialIndex(space);
            List<TerrainFeatureInstance> near = new List<TerrainFeatureInstance>();
            System.Random random = new System.Random(recipe.Seed * 7919 + 17);

            float cellSize = data.CellSize;
            int sx = data.SamplesX, sy = data.SamplesY, steps = data.StepsPerCell;
            float minX = -0.5f * cellSize, minY = -0.5f * cellSize;
            float sizeX = data.CellsX * cellSize, sizeY = data.CellsY * cellSize;
            int candidates = CandidatesPerCell * data.CellsX * data.CellsY;
            float bank = 0.22f * cellSize;

            for (int c = 0; c < candidates; c++)
            {
                Vector2 p = new Vector2(minX + (float)random.NextDouble() * sizeX, minY + (float)random.NextDouble() * sizeY);
                if (surface.SampleWater(p) > TerrainRiverGeometry.WetThreshold) continue;

                bool riverbank = false;
                for (int d = 0; d < 8 && !riverbank; d++)
                {
                    float angle = d * Mathf.PI / 4f;
                    riverbank = surface.SampleWater(p + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * bank) > TerrainRiverGeometry.WetThreshold;
                }
                float slope = Vector3.Angle(Vector3.up, surface.SampleNormal(p));
                float openness = TerrainLattice.Sample(open, sx, sy, steps, cellSize, p);
                float elevation = openness * TerrainLattice.Sample(relief, sx, sy, steps, cellSize, p) - data.Settings.landscapeOffset;
                float forest = DeterministicNoise.Fbm(p.x / cellSize * 0.85f + 31.7f, p.y / cellSize * 0.85f + 5.3f, recipe.Seed + 11);
                double roll = random.NextDouble();

                TerrainFeatureDefinition chosen = null;
                float spacing = 0f;
                if (slope > 24f || elevation > 0.32f)
                {
                    if (roll < 0.3) { chosen = recipe.Rock; spacing = RockSpacing; }
                    else if (roll < 0.45 && slope < 30f) { chosen = recipe.Pine; spacing = TreeSpacing; }
                }
                else if (riverbank)
                {
                    if (roll < 0.5) { chosen = recipe.Bush; spacing = BushSpacing; }
                    else if (roll < 0.58) { chosen = recipe.Rock; spacing = RockSpacing; }
                }
                else if (forest > 0.56f)
                {
                    if (roll < 0.85) { chosen = recipe.Pine; spacing = TreeSpacing; }
                    else if (roll < 0.93) { chosen = recipe.Bush; spacing = BushSpacing; }
                }
                else if (forest > 0.48f)
                {
                    if (roll < 0.35) { chosen = recipe.Bush; spacing = BushSpacing; }
                    else if (roll < 0.5) { chosen = recipe.Pine; spacing = TreeSpacing; }
                }
                else
                {
                    if (roll < 0.03) { chosen = recipe.Pine; spacing = TreeSpacing; }
                    else if (roll < 0.06) { chosen = recipe.Bush; spacing = BushSpacing; }
                    else if (roll < 0.075) { chosen = recipe.Rock; spacing = RockSpacing; }
                }
                if (chosen == null) continue;

                near.Clear();
                index.Query(p, spacing, near);
                bool crowded = false;
                foreach (TerrainFeatureInstance other in near)
                    if ((index.PositionOf(other) - p).sqrMagnitude < spacing * spacing) { crowded = true; break; }
                if (crowded) continue;
                if (TerrainFeaturePlacement.Check(surface, corridor, index, chosen, p) != TerrainFeatureSpot.Ok) continue;

                float yaw = chosen.RandomYaw ? (float)random.NextDouble() * 360f : 0f;
                float scale = Mathf.Lerp(chosen.MinScale, chosen.MaxScale, (float)random.NextDouble());
                if (chosen == recipe.Pine && forest > 0.6f) scale *= 1.1f; // old trees inside the grove
                TerrainFeatureInstance instance = TerrainFeaturePlacement.Place(data.Features, space, chosen, p, yaw, scale);
                if (instance == null) continue;
                instance.Seed = random.Next();
                index.Add(instance);
                if (chosen == recipe.Pine) result.Pines++;
                else if (chosen == recipe.Bush) result.Bushes++;
                else result.Rocks++;
            }
        }
    }
}
