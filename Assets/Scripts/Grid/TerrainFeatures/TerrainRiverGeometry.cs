using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The smooth course of a path feature, sampled densely: points along a
    /// centripetal Catmull-Rom spline through the control points (no loops
    /// or overshoots at sharp corners), their distance along the course,
    /// the unit direction there and which control segment each point
    /// belongs to.
    /// </summary>
    public sealed class TerrainPathCourse
    {
        public readonly List<Vector2> Points = new List<Vector2>();
        public readonly List<float> Distances = new List<float>();
        public readonly List<Vector2> Tangents = new List<Vector2>();
        public readonly List<int> ControlSegment = new List<int>(); // index i = between control points i and i+1

        public int Count => Points.Count;
        public float Length => Distances.Count > 0 ? Distances[Distances.Count - 1] : 0f;

        public static TerrainPathCourse Build(IReadOnlyList<Vector2> control, float spacing)
        {
            TerrainPathCourse course = new TerrainPathCourse();
            if (control == null || control.Count < 2) return course;
            spacing = Mathf.Max(0.005f, spacing);

            int n = control.Count;
            Vector2 P(int i)
            {
                if (i < 0) return 2f * control[0] - control[1];          // reflected ends: no zero-length spans
                if (i >= n) return 2f * control[n - 1] - control[n - 2];
                return control[i];
            }

            for (int s = 0; s < n - 1; s++)
            {
                Vector2 p0 = P(s - 1), p1 = P(s), p2 = P(s + 1), p3 = P(s + 2);
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(p1, p2) / spacing));
                for (int k = (s == 0 ? 0 : 1); k <= steps; k++)
                {
                    Vector2 p = CentripetalCatmullRom(p0, p1, p2, p3, k / (float)steps);
                    float d = course.Points.Count == 0 ? 0f : course.Distances[course.Distances.Count - 1] + Vector2.Distance(course.Points[course.Points.Count - 1], p);
                    course.Points.Add(p);
                    course.Distances.Add(d);
                    course.ControlSegment.Add(s);
                }
            }

            for (int i = 0; i < course.Points.Count; i++)
            {
                Vector2 a = course.Points[Mathf.Max(0, i - 1)], b = course.Points[Mathf.Min(course.Points.Count - 1, i + 1)];
                Vector2 t = b - a;
                course.Tangents.Add(t.sqrMagnitude > 1e-12f ? t.normalized : Vector2.right);
            }
            return course;
        }

        /// Barry-Goldman evaluation with alpha 0.5 (centripetal).
        private static Vector2 CentripetalCatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
        {
            float Knot(float ti, Vector2 a, Vector2 b) => ti + Mathf.Max(1e-4f, Mathf.Sqrt(Vector2.Distance(a, b)));
            float t0 = 0f, t1 = Knot(t0, p0, p1), t2 = Knot(t1, p1, p2), t3 = Knot(t2, p2, p3);
            float u = Mathf.Lerp(t1, t2, t);
            Vector2 a1 = (t1 - u) / (t1 - t0) * p0 + (u - t0) / (t1 - t0) * p1;
            Vector2 a2 = (t2 - u) / (t2 - t1) * p1 + (u - t1) / (t2 - t1) * p2;
            Vector2 a3 = (t3 - u) / (t3 - t2) * p2 + (u - t2) / (t3 - t2) * p3;
            Vector2 b1 = (t2 - u) / (t2 - t0) * a1 + (u - t0) / (t2 - t0) * a2;
            Vector2 b2 = (t3 - u) / (t3 - t1) * a2 + (u - t1) / (t3 - t1) * a3;
            return (t2 - u) / (t2 - t1) * b1 + (u - t1) / (t2 - t1) * b2;
        }
    }

    /// <summary>
    /// A river's geometry from its course and the terrain (ticket 0090,
    /// Phase 3) - pure functions, the data never changes:
    ///
    /// Water level: water runs from the source (first point) to the mouth,
    /// so the level never rises along the course - at every point it is
    /// the lowest ground seen so far (across the whole width, of the
    /// UNCARVED heightmap, the rail corridor included) minus the bank drop.
    /// Over a hill the river therefore cuts a gorge instead of climbing it;
    /// where the track crosses, the water stays below the rails.
    ///
    /// Bed: inside the water width a smooth trough (depth at the center,
    /// level at the shore), then a bank that eases back up to the original
    /// ground over bankWidth. The terrain is only ever LOWERED, never in the
    /// rail corridor (the river passes under the track there), never below
    /// the terrain's minimum height. Applied on the authored lattice, so
    /// neighbouring cells see the same bed - no steps at cell borders.
    ///
    /// Water surface: one flat ribbon over the width (plus a little overlap
    /// into the banks so no gap shows), along the course, dropped where it
    /// would lie in the rail corridor. UV: U across (0-1), V = distance
    /// along the course in world units, for flowing-water shaders later.
    /// </summary>
    public static class TerrainRiverGeometry
    {
        public const float ShoreOverlap = 0.03f; // water reaches this far under the banks

        /// Spacing of the course samples for a lattice: half a heightmap step.
        public static float CourseSpacing(float cellSize, int steps) => 0.5f * cellSize / Mathf.Max(1, steps);

        public static float BankWidth(TerrainPathFeature path) => BankWidth(path.Definition);
        public static float BankWidth(TerrainFeatureDefinition definition) => definition != null ? definition.BankWidth : 0.18f;

        /// How far the bed band (BuildBedRibbon) floats above the terrain - no z-fighting.
        public const float BedLift = 0.008f;
        public static float BankDrop(TerrainPathFeature path) => path.Definition != null ? path.Definition.BankDrop : 0.04f;

        /// The water level at every course point (see summary). `ground`
        /// samples the uncarved terrain at a spawner-local X/Z point.
        public static float[] WaterLevels(TerrainPathCourse course, float width, float bankDrop, System.Func<Vector2, float> ground, float minLevel)
        {
            float[] levels = new float[course.Count];
            float half = 0.5f * width;
            float level = float.PositiveInfinity;
            for (int i = 0; i < course.Count; i++)
            {
                Vector2 c = course.Points[i];
                Vector2 side = new Vector2(-course.Tangents[i].y, course.Tangents[i].x) * half;
                float lowest = Mathf.Min(ground(c), Mathf.Min(ground(c + side), ground(c - side)));
                level = Mathf.Min(level, lowest - bankDrop);
                levels[i] = Mathf.Max(level, minLevel);
            }
            return levels;
        }

        /// Lowers `heights` (a lattice, see TerrainAuthoringData) by every
        /// complete path's bed. `baseHeights` = the uncarved lattice (water
        /// levels and the bank's target come from it). `water` (optional,
        /// same size) gets 1 where a sample lies under water. Corridor
        /// samples stay untouched.
        public static void Carve(float[] heights, float[] baseHeights, float[] water, int samplesX, int samplesY, int steps, float cellSize,
            IReadOnlyList<TerrainPathFeature> paths, TerrainFeatureCorridor corridor, float minHeight)
        {
            if (paths == null) return;
            float Ground(Vector2 p) => TerrainLattice.Sample(baseHeights, samplesX, samplesY, steps, cellSize, p);

            float[] bestDistance = new float[heights.Length];
            float[] bestLevel = new float[heights.Length];
            bool[] marked = new bool[heights.Length];
            List<int> touched = new List<int>();

            foreach (TerrainPathFeature path in paths)
            {
                if (path == null || !path.IsComplete) continue;
                TerrainPathCourse course = TerrainPathCourse.Build(path.Points, CourseSpacing(cellSize, steps));
                if (course.Count < 2) continue;
                float[] levels = WaterLevels(course, path.Width, BankDrop(path), Ground, minHeight + 0.01f);
                float half = 0.5f * path.Width;
                float bank = BankWidth(path);
                float reach = half + bank;

                touched.Clear();
                for (int i = 0; i < course.Count - 1; i++)
                {
                    Vector2 a = course.Points[i], b = course.Points[i + 1];
                    Vector2 ab = b - a;
                    float abLength2 = Mathf.Max(ab.sqrMagnitude, 1e-12f);
                    int vx0 = Mathf.Max(0, Mathf.FloorToInt(((Mathf.Min(a.x, b.x) - reach) / cellSize + 0.5f) * steps));
                    int vx1 = Mathf.Min(samplesX - 1, Mathf.CeilToInt(((Mathf.Max(a.x, b.x) + reach) / cellSize + 0.5f) * steps));
                    int vy0 = Mathf.Max(0, Mathf.FloorToInt(((Mathf.Min(a.y, b.y) - reach) / cellSize + 0.5f) * steps));
                    int vy1 = Mathf.Min(samplesY - 1, Mathf.CeilToInt(((Mathf.Max(a.y, b.y) + reach) / cellSize + 0.5f) * steps));
                    for (int vy = vy0; vy <= vy1; vy++)
                    {
                        for (int vx = vx0; vx <= vx1; vx++)
                        {
                            int k = vy * samplesX + vx;
                            Vector2 p = new Vector2((vx / (float)steps - 0.5f) * cellSize, (vy / (float)steps - 0.5f) * cellSize);
                            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / abLength2);
                            float d = Vector2.Distance(p, a + ab * t);
                            if (d >= reach) continue;
                            if (!marked[k]) { marked[k] = true; bestDistance[k] = float.PositiveInfinity; touched.Add(k); }
                            if (d >= bestDistance[k]) continue;
                            bestDistance[k] = d;
                            bestLevel[k] = Mathf.Lerp(levels[i], levels[i + 1], t);
                        }
                    }
                }

                foreach (int k in touched)
                {
                    float d = bestDistance[k], level = bestLevel[k];
                    marked[k] = false;
                    if (corridor != null && corridor.IsBlockedSample(k)) continue;

                    float target;
                    if (d < half)
                    {
                        float r = d / half;
                        target = level - path.Depth * (1f - r * r);
                        if (water != null) water[k] = 1f;
                    }
                    else
                    {
                        float s = (d - half) / bank;
                        target = Mathf.Lerp(level, baseHeights[k], s * s * (3f - 2f * s));
                    }
                    heights[k] = Mathf.Max(minHeight, Mathf.Min(heights[k], target));
                }
            }
        }

        /// The water ribbon of one river (spawner-local), or null if it has
        /// fewer than two points.
        /// Samples of the water mask above this count as river (placement
        /// refuses them, the cut marks them TerrainFeature.River).
        public const float WetThreshold = 0.25f;

        /// The water level along a river's course - as drawn (BuildWaterMesh)
        /// and as cut into the blocks (TerrainBlockFeatureCutter).
        public static float[] RiverLevels(TerrainPathFeature path, TerrainPathCourse course, System.Func<Vector2, float> ground, float minHeight) =>
            WaterLevels(course, path.Width, BankDrop(path), ground, minHeight + 0.01f);

        public static Mesh BuildWaterMesh(TerrainPathFeature path, float cellSize, int steps, System.Func<Vector2, float> ground,
            TerrainFeatureCorridor corridor, float minHeight, Mesh reuse = null)
        {
            if (path == null || !path.IsComplete) return null;
            TerrainPathCourse course = TerrainPathCourse.Build(path.Points, CourseSpacing(cellSize, steps));
            if (course.Count < 2) return null;
            float[] levels = RiverLevels(path, course, ground, minHeight);

            bool[] dry = new bool[course.Count];
            for (int i = 0; i < course.Count; i++) dry[i] = corridor != null && corridor.Touches(course.Points[i], 0.5f * path.Width);
            return BuildRibbon(course.Points, course.Tangents, levels, course.Distances, dry, path.Width, Vector3.zero, 1f, reuse, $"River#{path.Id}");
        }

        /// The flat water ribbon along a (piece of a) course: one cross
        /// section per point at levels[i], `width` wide plus ShoreOverlap on
        /// each side; quads touching a dry point (under the track) are left
        /// out. Positions are scaled by `scale`, then moved by `offset` (X/Z,
        /// and Y on top of the levels). UV: U across, V = distances[i].
        public static Mesh BuildRibbon(IReadOnlyList<Vector2> points, IReadOnlyList<Vector2> tangents, IReadOnlyList<float> levels,
            IReadOnlyList<float> distances, IReadOnlyList<bool> dry, float width, Vector3 offset, float scale, Mesh reuse, string name)
        {
            int count = points != null ? points.Count : 0;
            if (count < 2) return null;
            const int across = 4; // quads across the width
            float half = (0.5f * width + ShoreOverlap) * scale;
            List<Vector3> vertices = new List<Vector3>(count * (across + 1));
            List<Vector2> uvs = new List<Vector2>(vertices.Capacity);
            List<int> triangles = new List<int>();

            for (int i = 0; i < count; i++)
            {
                Vector2 c = points[i] * scale;
                Vector2 side = new Vector2(-tangents[i].y, tangents[i].x);
                for (int j = 0; j <= across; j++)
                {
                    float u = j / (float)across;
                    Vector2 p = c + side * Mathf.Lerp(-half, half, u);
                    vertices.Add(new Vector3(p.x + offset.x, levels[i] + offset.y, p.y + offset.z));
                    uvs.Add(new Vector2(u, distances[i]));
                }
            }
            for (int i = 0; i < count - 1; i++)
            {
                if (dry != null && (dry[i] || dry[i + 1])) continue; // under the track
                for (int j = 0; j < across; j++)
                {
                    int a = i * (across + 1) + j, b = a + 1, c = a + across + 1, d = c + 1;
                    // side = left of the flow; facing up = clockwise seen from above.
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    triangles.Add(b); triangles.Add(d); triangles.Add(c);
                }
            }

            Mesh mesh = reuse != null ? reuse : new Mesh { name = name, hideFlags = HideFlags.DontSave };
            mesh.Clear();
            if (vertices.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>
    /// The river bed band (ticket 0090, Phase 5): a strip draped on the
    /// terrain along a river piece - the water width plus half the bank on
    /// each side - so the bed stays visible without water. Each vertex sits
    /// BedLift above `ground` at its own position; quads touching a dry point
    /// (under the track) or a point without ground are left out.
    /// </summary>
    public static class TerrainRiverBed
    {
        public static Mesh BuildRibbon(IReadOnlyList<Vector2> points, IReadOnlyList<Vector2> tangents, IReadOnlyList<float> distances,
            IReadOnlyList<bool> dry, float width, Vector2 center, float scale, System.Func<Vector2, float> ground, Mesh reuse, string name)
        {
            int count = points != null ? points.Count : 0;
            if (count < 2 || ground == null) return null;
            const int across = 6;
            float half = 0.5f * width * scale;
            List<Vector3> vertices = new List<Vector3>(count * (across + 1));
            List<Vector2> uvs = new List<Vector2>(vertices.Capacity);
            List<int> triangles = new List<int>();
            bool[] invalid = new bool[count * (across + 1)];

            for (int i = 0; i < count; i++)
            {
                Vector2 c = center + points[i] * scale;
                Vector2 side = new Vector2(-tangents[i].y, tangents[i].x);
                for (int j = 0; j <= across; j++)
                {
                    float u = j / (float)across;
                    Vector2 p = c + side * Mathf.Lerp(-half, half, u);
                    float y = ground(p);
                    if (float.IsNaN(y)) { invalid[i * (across + 1) + j] = true; y = 0f; }
                    vertices.Add(new Vector3(p.x, y + TerrainRiverGeometry.BedLift, p.y));
                    uvs.Add(new Vector2(u, distances[i]));
                }
            }
            for (int i = 0; i < count - 1; i++)
            {
                if (dry != null && (dry[i] || dry[i + 1])) continue;
                for (int j = 0; j < across; j++)
                {
                    int a = i * (across + 1) + j, b = a + 1, c = a + across + 1, d = c + 1;
                    if (invalid[a] || invalid[b] || invalid[c] || invalid[d]) continue;
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    triangles.Add(b); triangles.Add(d); triangles.Add(c);
                }
            }
            if (triangles.Count == 0) return null;

            Mesh mesh = reuse != null ? reuse : new Mesh { name = name, hideFlags = HideFlags.DontSave };
            mesh.Clear();
            if (vertices.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>Bilinear sampling of a heightmap lattice (see TerrainAuthoringData's layout).</summary>
    public static class TerrainLattice
    {
        public static float Sample(float[] heights, int samplesX, int samplesY, int steps, float cellSize, Vector2 position)
        {
            float fx = Mathf.Clamp((position.x / cellSize + 0.5f) * steps, 0f, samplesX - 1);
            float fy = Mathf.Clamp((position.y / cellSize + 0.5f) * steps, 0f, samplesY - 1);
            int x0 = Mathf.Min((int)fx, samplesX - 2);
            int y0 = Mathf.Min((int)fy, samplesY - 2);
            float tx = fx - x0, ty = fy - y0;
            int k = y0 * samplesX + x0;
            return Mathf.Lerp(Mathf.Lerp(heights[k], heights[k + 1], tx), Mathf.Lerp(heights[k + samplesX], heights[k + samplesX + 1], tx), ty);
        }
    }
}
