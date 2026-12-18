using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The track facts of one cell in the ORIGINAL solution, worked out by
    /// TerrainGenerator and baked into that cell's block by
    /// TerrainBlockGenerator.
    /// </summary>
    public sealed class TerrainTrackCell
    {
        public bool HasTrack;          // the card has openings (on the path or not)
        public bool OnPath;            // part of an original Start->Goal path
        public Direction EntrySide = Direction.None;
        public Direction ExitSide = Direction.None;
        public float Reference;        // absolute groove floor at the entry (or the flat groove level off the path)
        public int DropSteps;
        public readonly float[] SideHeights = { float.NaN, float.NaN, float.NaN, float.NaN }; // relative to Reference, see TerrainBlockData.TrackSideHeight
    }

    public sealed class TerrainGenerationResult
    {
        public bool Success;
        public string Error;
        public readonly List<string> Warnings = new List<string>();
        public TerrainHeightfield Field;
        public TerrainTrackCell[] TrackCells;     // per cell index, null = no track facts (no card / no openings)
        public readonly List<IReadOnlyList<Vector2Int>> OriginalPaths = new List<IReadOnlyList<Vector2Int>>();
        public float LowestTrackLevel = float.PositiveInfinity;
    }

    /// <summary>
    /// Step 1-2 of the terrain puzzle pipeline: turns the level's ORIGINAL,
    /// solved card layout into one continuous landscape (see
    /// TerrainHeightfield), before anything is cut apart or shuffled.
    ///
    /// 1. Original paths - the same Start->Goal walk the game uses
    ///    (GridPathTracer), per Start, inside its own SubLevel.
    /// 2. Track heights - chained along each path exactly like
    ///    TrackBlockSpawner chains them: start at the cell's Start height,
    ///    music triggers (bound to their cell) drop the marble by their
    ///    FallHeight. On top of that, normal blocks get a seeded drop of a
    ///    whole number of heightSteps - the block's own slope, which later
    ///    makes it a one-way block (a marble can't roll uphill). A drop is
    ///    never given if it would take the rest of the track below
    ///    minTrackHeight.
    /// 3. Landscape - every sample takes the height of the nearest point
    ///    on a track centerline, flat inside a corridor around the groove,
    ///    then blends (over blendDistance) into seeded value noise:
    ///    mountains where it rises above mountainThreshold, lakes where it
    ///    falls below -lakeThreshold, plus an optional meandering river.
    ///
    /// Pure and deterministic - System.Random and an integer hash noise,
    /// never UnityEngine.Random or Mathf.PerlinNoise - so the same level and
    /// settings always rebuild the exact same terrain, and the logic runs
    /// outside the Unity player too (tests).
    /// </summary>
    public static class TerrainGenerator
    {
        private struct Segment
        {
            public Vector2 A, B;
            public float HeightA, HeightB;
        }

        public static TerrainGenerationResult Generate(TerrainPuzzleContext context, TerrainCellPipe[] pipes, TerrainGenerationSettings settings)
        {
            TerrainGenerationResult result = new TerrainGenerationResult();
            if (pipes == null || pipes.Length != context.CellCount)
            {
                result.Error = "Pipe layer does not match the grid size.";
                return result;
            }

            int resolution = settings.Resolution;
            result.TrackCells = new TerrainTrackCell[context.CellCount];

            // --- 1 + 2: original paths and their heights. ---
            List<Segment> pathSegments = new List<Segment>();
            System.Random dropRandom = new System.Random(settings.seed);

            foreach (Vector2Int start in FindStarts(context, pipes))
            {
                PathValidationResult trace = TracePath(context, pipes, start);
                if (!trace.GoalReached)
                {
                    result.Warnings.Add($"Start {start} reaches no goal - its cards count as unused. Build the solution in the editor first, then generate.");
                    continue;
                }

                if (!ChainPathHeights(context, pipes, trace.OrderedPath, settings, dropRandom, result)) continue;
                result.OriginalPaths.Add(trace.OrderedPath);
                AddPathSegments(context, trace.OrderedPath, result.TrackCells, resolution, pathSegments);
            }

            if (pathSegments.Count == 0)
            {
                result.Error = "No complete start->goal track found. The terrain is generated from the original solution - build a working track in the editor first.";
                return result;
            }

            // Cards with openings that no original path uses get a flat
            // groove at the height of the nearest real track, so they still
            // sit in a corridor of their own.
            List<Segment> allSegments = new List<Segment>(pathSegments);
            for (int index = 0; index < context.CellCount; index++)
            {
                if (result.TrackCells[index] != null || context.Blocked[index]) continue;
                TerrainCellPipe pipe = pipes[index];
                if (!pipe.HasCard || pipe.Connections == Direction.None) continue;

                Vector2Int cell = context.Cell(index);
                Vector2 center = new Vector2(cell.x + 0.5f, cell.y + 0.5f);
                Nearest(center, pathSegments, out _, out float level);

                TerrainTrackCell track = new TerrainTrackCell { HasTrack = true, Reference = level };
                foreach (Direction side in DirectionExtensions.All)
                {
                    if ((pipe.Connections & side) == 0) continue;
                    track.SideHeights[TerrainBlockData.SideIndex(side)] = 0f;
                    allSegments.Add(new Segment { A = center, B = center + 0.5f * Offset(side), HeightA = level, HeightB = level });
                }
                result.TrackCells[index] = track;
            }

            // --- 3: the landscape. ---
            result.Field = BuildField(context, settings, resolution, allSegments);
            result.Success = true;
            return result;
        }

        /// Every Start cell, bottom row first - the order paths (and their
        /// seeded drops) are generated in, so it must never change.
        public static List<Vector2Int> FindStarts(TerrainPuzzleContext context, TerrainCellPipe[] pipes)
        {
            List<Vector2Int> starts = new List<Vector2Int>();
            for (int index = 0; index < context.CellCount; index++)
            {
                if (!context.Blocked[index] && pipes[index].HasCard && pipes[index].Role == PipeRole.Start) starts.Add(context.Cell(index));
            }
            return starts;
        }

        /// The game's own path walk (GridPathTracer) over a plain pipe layer.
        /// Goals are offered column by column like PathGrid.FindPipesByRole
        /// iterates its [x, y] array, so the preferred Goal matches the game.
        public static PathValidationResult TracePath(TerrainPuzzleContext context, TerrainCellPipe[] pipes, Vector2Int start)
        {
            List<Vector2Int> goals = new List<Vector2Int>();
            for (int x = 0; x < context.Width; x++)
            {
                for (int y = 0; y < context.Height; y++)
                {
                    int index = y * context.Width + x;
                    if (!context.Blocked[index] && pipes[index].HasCard && pipes[index].Role == PipeRole.Goal) goals.Add(new Vector2Int(x, y));
                }
            }

            return GridPathTracer.Trace(start, context.GetOwnArea(start), cell =>
            {
                if (!context.InBounds(cell)) return Direction.None;
                int index = context.Index(cell);
                return context.Blocked[index] || !pipes[index].HasCard ? Direction.None : pipes[index].Connections;
            }, goals);
        }

        /// Fall of the music trigger on this cell for path step i - like
        /// TrackBlockSpawner, Start and Goal never fall.
        public static float FallAt(TerrainPuzzleContext context, Vector2Int cell, int pathIndex, int pathCount)
        {
            if (pathIndex <= 0 || pathIndex >= pathCount - 1) return 0f;
            return Mathf.Max(0f, context.TriggerFall[context.Index(cell)]);
        }

        private static bool ChainPathHeights(TerrainPuzzleContext context, TerrainCellPipe[] pipes, IReadOnlyList<Vector2Int> path,
            TerrainGenerationSettings settings, System.Random dropRandom, TerrainGenerationResult result)
        {
            int count = path.Count;
            foreach (Vector2Int cell in path)
            {
                if (result.TrackCells[context.Index(cell)] == null) continue;
                result.Warnings.Add($"Cell {cell} belongs to two tracks - the second track is ignored for the terrain.");
                return false;
            }

            // Falls still to come after step i - a drop must leave room for them.
            float[] fallsAfter = new float[count];
            for (int i = count - 2; i >= 0; i--) fallsAfter[i] = fallsAfter[i + 1] + FallAt(context, path[i + 1], i + 1, count);

            float previousExit = context.StartHeight[context.Index(path[0])];

            for (int i = 0; i < count; i++)
            {
                Vector2Int cell = path[i];
                int index = context.Index(cell);
                Direction entrySide = i > 0 ? GridPathTracer.DirectionBetween(path[i - 1], cell).Opposite() : Direction.None;
                Direction exitSide = i < count - 1 ? GridPathTracer.DirectionBetween(cell, path[i + 1]) : Direction.None;

                float reference = previousExit - FallAt(context, cell, i, count);

                int dropSteps = 0;
                bool mayDrop = i > 0 && i < count - 1 && !context.HasTrigger[index];
                // Always draw both numbers, so one block's floor clamp never
                // shifts the random sequence of every block after it.
                double roll = dropRandom.NextDouble();
                int wanted = dropRandom.Next(1, Mathf.Max(1, settings.maxDropSteps) + 1);
                if (mayDrop && roll < settings.dropChance)
                {
                    dropSteps = wanted;
                    while (dropSteps > 0 && reference - dropSteps * settings.heightStep - fallsAfter[i] < settings.minTrackHeight - 1e-4f) dropSteps--;
                }

                float drop = dropSteps * settings.heightStep;

                TerrainTrackCell track = new TerrainTrackCell
                {
                    HasTrack = true,
                    OnPath = true,
                    EntrySide = entrySide,
                    ExitSide = exitSide,
                    Reference = reference,
                    DropSteps = dropSteps
                };
                foreach (Direction side in DirectionExtensions.All)
                {
                    if ((pipes[index].Connections & side) == 0) continue;
                    track.SideHeights[TerrainBlockData.SideIndex(side)] = side == exitSide ? -drop : 0f;
                }
                result.TrackCells[index] = track;

                result.LowestTrackLevel = Mathf.Min(result.LowestTrackLevel, reference - drop);
                if (reference < settings.minTrackHeight - 1e-4f)
                    result.Warnings.Add($"Cell {cell}: trigger falls put the groove at {reference:0.###} - below minTrackHeight {settings.minTrackHeight:0.###}.");

                previousExit = reference - drop;
            }
            return true;
        }

        /// Centerline of every block of a path: entry edge -> center -> exit
        /// edge. A trigger's fall is a short, steep segment right inside the
        /// entry edge, so the shared edge point keeps the upstream block's
        /// exit height and both blocks agree on it.
        private static void AddPathSegments(TerrainPuzzleContext context, IReadOnlyList<Vector2Int> path, TerrainTrackCell[] trackCells,
            int resolution, List<Segment> segments)
        {
            float innerStep = Mathf.Min(0.5f, 1f / (resolution - 1));
            float previousExit = 0f;

            for (int i = 0; i < path.Count; i++)
            {
                TerrainTrackCell track = trackCells[context.Index(path[i])];
                Vector2 center = new Vector2(path[i].x + 0.5f, path[i].y + 0.5f);
                List<(Vector2 point, float height)> points = new List<(Vector2, float)>();

                float entryLevel = 0f, exitLevel = 0f;
                int levels = 0;
                if (track.EntrySide != Direction.None)
                {
                    Vector2 edge = center + 0.5f * Offset(track.EntrySide);
                    points.Add((edge, previousExit));
                    points.Add((edge - innerStep * Offset(track.EntrySide), track.Reference));
                    entryLevel = track.SideHeights[TerrainBlockData.SideIndex(track.EntrySide)];
                    levels++;
                }
                if (track.ExitSide != Direction.None)
                {
                    exitLevel = track.SideHeights[TerrainBlockData.SideIndex(track.ExitSide)];
                    levels++;
                }

                float centerLevel = levels == 2 ? (entryLevel + exitLevel) * 0.5f : track.EntrySide != Direction.None ? entryLevel : exitLevel;
                points.Add((center, track.Reference + centerLevel));

                if (track.ExitSide != Direction.None)
                {
                    points.Add((center + 0.5f * Offset(track.ExitSide), track.Reference + exitLevel));
                    previousExit = track.Reference + exitLevel;
                }

                for (int p = 0; p < points.Count - 1; p++)
                {
                    segments.Add(new Segment { A = points[p].point, B = points[p + 1].point, HeightA = points[p].height, HeightB = points[p + 1].height });
                }
            }
        }

        private static TerrainHeightfield BuildField(TerrainPuzzleContext context, TerrainGenerationSettings settings, int resolution, List<Segment> segments)
        {
            TerrainHeightfield field = new TerrainHeightfield(context.Width, context.Height, resolution);
            River river = new River(context, settings);
            float seedOffsetX = Hash(settings.seed, 17, 3) * 1000f;
            float seedOffsetY = Hash(settings.seed, 29, 5) * 1000f;

            for (int sy = 0; sy < field.SamplesY; sy++)
            {
                for (int sx = 0; sx < field.SamplesX; sx++)
                {
                    Vector2 p = field.SampleToCellSpace(sx, sy);
                    Nearest(p, segments, out float distance, out float trackHeight);

                    // 0 inside the flat track corridor, 1 in open landscape.
                    float openness = SmoothStep01((distance - settings.trackCorridorHalfWidth) / Mathf.Max(settings.blendDistance, 1e-3f));

                    float noise = Fbm(p.x * settings.noiseFrequency + seedOffsetX, p.y * settings.noiseFrequency + seedOffsetY, settings.seed) * 2f - 1f;
                    TerrainFeature feature = TerrainFeature.Ground;
                    float relief = noise;

                    if (noise > settings.mountainThreshold)
                    {
                        relief = noise + (noise - settings.mountainThreshold) * 1.5f; // sharper peaks
                        if (openness > 0.5f) feature = TerrainFeature.Mountain;
                    }
                    else if (noise < -settings.lakeThreshold)
                    {
                        relief = -settings.lakeThreshold; // flat lake surface
                        if (openness > 0.5f) feature = TerrainFeature.Lake;
                    }

                    float riverCarve = 0f;
                    if (river.Enabled)
                    {
                        float riverDistance = river.Distance(p);
                        float bed = 1f - SmoothStep01(riverDistance / settings.riverWidth);
                        riverCarve = settings.riverDepth * bed;
                        if (openness > 0.5f && riverDistance < settings.riverWidth * 0.6f) feature = TerrainFeature.River;
                    }

                    if (openness < 0.05f) feature = TerrainFeature.Track;

                    float height = trackHeight + openness * (relief * settings.noiseAmplitude - riverCarve);
                    int index = field.SampleIndex(sx, sy);
                    field.Heights[index] = Mathf.Max(height, settings.minTerrainHeight);
                    field.Features[index] = feature;
                }
            }
            return field;
        }

        /// A sine meander across the long side of the grid, placed by seed.
        private readonly struct River
        {
            public readonly bool Enabled;
            private readonly bool horizontal;
            private readonly float baseLine, amplitude, period, phase;

            public River(TerrainPuzzleContext context, TerrainGenerationSettings settings)
            {
                Enabled = settings.river && settings.riverWidth > 0f;
                horizontal = context.Width >= context.Height;
                System.Random random = new System.Random(unchecked(settings.seed * 7919 + 13));
                float across = horizontal ? context.Height : context.Width;
                float along = horizontal ? context.Width : context.Height;
                baseLine = across * (0.3f + 0.4f * (float)random.NextDouble());
                amplitude = settings.riverMeander;
                period = Mathf.Max(3f, along * (0.5f + 0.5f * (float)random.NextDouble()));
                phase = (float)random.NextDouble() * Mathf.PI * 2f;
            }

            public float Distance(Vector2 p)
            {
                float t = horizontal ? p.x : p.y;
                float c = horizontal ? p.y : p.x;
                float line = baseLine + amplitude * Mathf.Sin(t / period * Mathf.PI * 2f + phase);
                return Mathf.Abs(c - line);
            }
        }

        private static void Nearest(Vector2 p, List<Segment> segments, out float distance, out float height)
        {
            distance = float.PositiveInfinity;
            height = 0f;
            foreach (Segment segment in segments)
            {
                Vector2 ab = segment.B - segment.A;
                float lengthSq = ab.sqrMagnitude;
                float t = lengthSq > 1e-9f ? Mathf.Clamp01(Vector2.Dot(p - segment.A, ab) / lengthSq) : 0f;
                float d = (p - (segment.A + ab * t)).magnitude;
                if (d >= distance) continue;
                distance = d;
                height = Mathf.Lerp(segment.HeightA, segment.HeightB, t);
            }
        }

        private static Vector2 Offset(Direction side)
        {
            Vector2Int offset = side.ToGridOffset();
            return new Vector2(offset.x, offset.y);
        }

        private static float SmoothStep01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        // --- Deterministic value noise (integer hash, no Unity noise). ---

        private static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 2246822519u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        private static float ValueNoise(float x, float y, int seed)
        {
            int ix = Mathf.FloorToInt(x);
            int iy = Mathf.FloorToInt(y);
            float fx = SmoothStep01(x - ix);
            float fy = SmoothStep01(y - iy);
            float a = Mathf.Lerp(Hash(ix, iy, seed), Hash(ix + 1, iy, seed), fx);
            float b = Mathf.Lerp(Hash(ix, iy + 1, seed), Hash(ix + 1, iy + 1, seed), fx);
            return Mathf.Lerp(a, b, fy);
        }

        /// Three octaves of value noise, normalized to [0, 1].
        private static float Fbm(float x, float y, int seed)
        {
            float sum = 0f, amplitude = 1f, total = 0f, frequency = 1f;
            for (int octave = 0; octave < 3; octave++)
            {
                sum += ValueNoise(x * frequency, y * frequency, seed + octave * 101) * amplitude;
                total += amplitude;
                amplitude *= 0.5f;
                frequency *= 2f;
            }
            return sum / total;
        }
    }
}
