using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The continuous landscape of SurfaceStyle.SeamlessTerrain (see 0088):
    /// one heightfield mesh over every cell that has no rail block, instead
    /// of one flat filler block per cell - no edges, no steps between cells.
    ///
    /// The rail blocks (track and preview) stay real TrackBlocks - the
    /// marble's traces, triggers and Start/Goal holes live on them - and
    /// the terrain is pinned to their shoulder height along every edge it
    /// shares with them (TrackBlock.ShoulderSurfaceY), so terrain and rail
    /// top meet exactly. Where two rail blocks of different height share a
    /// terrain corner, the lower one wins: below a rail block's top edge
    /// its own side wall closes the gap, above it nothing would.
    ///
    /// Heights in between: a base field - the cell heights the spawner
    /// solved for its filler terrain, interpolated between cell centers, or
    /// on a terrain puzzle the heightmaps of the terrain blocks lying there -
    /// lightly smoothed, plus a smooth correction field (Laplace, solved by
    /// SOR) that bends it onto the pinned rail edges. So the base keeps its
    /// shape (hills, valleys) and still meets every rail without a seam.
    ///
    /// The outer border of the terrain (grid edge, a SubLevel not reached
    /// yet) gets a wall down to the shared floor (y 0), like the blocks.
    /// One submesh per block material (TrackBlockSpawner.
    /// ResolveBlockMaterial), so per-cell and per-SubLevel colors still work.
    /// Lives in the spawner's local space, as a child of its filler root.
    ///
    /// With an authored terrain (ticket 0085) the track blocks become
    /// landscape too (Input.GrooveInserts): their cells are terrain cells,
    /// pinned only along the rail corridor (groove + shoulder width), with
    /// the groove cut out exactly (RailCellSurface) - the TrackBlock, now a
    /// TrackBlock.GrooveInsert, shows just its groove in that hole.
    /// </summary>
    public sealed class SeamlessTerrain : MonoBehaviour
    {
        public const string ObjectName = "SeamlessTerrain";
        private const float MinHeight = 0.01f; // never below the shared floor
        private const float SorOmega = 1.85f;
        private const float AuthoredTolerance = 0.005f;

        public delegate bool HeightmapLookup(Vector2Int cell, out TerrainBlockData block, out float absoluteReference);

        public sealed class Input
        {
            public int Width;
            public int Height;
            public float CellSize = 1f;
            public int Resolution = 16; // vertices per cell edge
            public HashSet<Vector2Int> TerrainCells; // cells the terrain covers
            public Dictionary<Vector2Int, TrackBlock> RailBlocks; // cells with a rail block (track or preview)
            public Dictionary<Vector2Int, float> CellHeights; // solved top height per cell (rail and filler)
            public HeightmapLookup Heightmap; // terrain puzzle only, else null
            public float HeightmapLift; // the heightmap's track height is the groove floor - lifted to shoulder level
            public System.Func<Vector2Int, Material> MaterialFor;
            public float FallbackHeight;
            public TerrainAuthoringData Authored; // authored landscape (ticket 0085) - replaces the base field when it matches the grid
            public Dictionary<Vector2Int, TrackBlock> GrooveInserts; // track blocks shown as groove inserts (TrackBlock.GrooveInsert): their cells are terrain, only the groove is cut out - authored terrain only
            public float GrooveRadius;
            public float RailShoulderWidth; // corridor = GrooveRadius + this, pinned to the block's shoulder (BaseTerrainSettings.railShoulderWidth)
            public bool AuthoredBlocks;     // terrain puzzle cut from the authored terrain (ticket 0085, Phase 5): the base comes from the PLACED blocks (Heightmap) on the authored lattice
            public HashSet<Vector2Int> AuthoredGapCells; // AuthoredBlocks: the cells without a block that show their authored landscape (no block even in the solution); every other empty cell gets neutral ground - null = all show it
        }

        private const int InsertCellDetail = 3;     // fine grid of a groove-insert cell: this many steps per heightmap step
        private const float InsertOverlap = 0.003f; // the terrain reaches this far over the groove's rim - no hairline gaps

        private Mesh mesh;
        private int width;
        private int height;
        private int resolution;
        private int samplesX;
        private float[] heights;
        private float sampleCellSize;
        private HashSet<Vector2Int> terrainCells;
        private Dictionary<Vector2Int, TrackBlock> inserts = new Dictionary<Vector2Int, TrackBlock>();
        private float corridor;

        public static SeamlessTerrain Build(Transform parent, Input input)
        {
            GameObject go = new GameObject(ObjectName);
            go.transform.SetParent(parent, false);
            SeamlessTerrain terrain = go.AddComponent<SeamlessTerrain>();
            terrain.Generate(input);
            return terrain;
        }

        /// Grow/shrink transition (see TrackBlockSpawner.GrowToGameplay):
        /// 0 = every point flat at flatY (where the blocks start out),
        /// 1 = final heights. Scaling instead of re-meshing - a point at
        /// height h sits at flatY + (h - flatY) * f, exactly where a rail
        /// block's top edge at h is at that moment.
        public void SetGrowth(float f, float flatY)
        {
            f = Mathf.Clamp01(f);
            transform.localPosition = new Vector3(0f, flatY * (1f - f), 0f);
            transform.localScale = new Vector3(1f, Mathf.Max(f, 0.001f), 1f);
        }

        /// Lowest and highest final terrain height over the terrain cells
        /// inside `area` - for the camera framing (see
        /// TrackBlockSpawner.TryGetSubLevelTopSurface). False if none.
        public bool TryGetHeightRange(RectInt area, out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            if (heights == null) return false;

            bool any = false;
            foreach (Vector2Int cell in terrainCells)
            {
                if (!area.Contains(cell)) continue;
                for (int j = 0; j <= resolution; j++)
                {
                    for (int i = 0; i <= resolution; i++)
                    {
                        float h = heights[(cell.y * resolution + j) * samplesX + cell.x * resolution + i];
                        min = Mathf.Min(min, h);
                        max = Mathf.Max(max, h);
                        any = true;
                    }
                }
            }
            return any;
        }

        /// The final terrain height at a spawner-local X/Z position (bilinear
        /// between the lattice samples) - what features stand on (ticket 0090,
        /// Phase 4). False before the terrain was built.
        public bool TrySampleHeight(Vector2 position, out float y)
        {
            y = 0f;
            if (heights == null || samplesX < 2 || sampleCellSize <= 0f) return false;
            int samplesY = heights.Length / samplesX;
            if (samplesY < 2) return false;
            y = TerrainLattice.Sample(heights, samplesX, samplesY, resolution, sampleCellSize, position);
            return true;
        }

        private void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
        }

        private void Generate(Input input)
        {
            width = input.Width;
            height = input.Height;

            // An authored terrain (see TerrainAuthoringData) IS the base:
            // used sample for sample on its own lattice, not resampled or
            // smoothed - what was authored is what is shown.
            TerrainAuthoringData authored = input.Authored != null && input.Authored.Matches(width, height) ? input.Authored : null;
            resolution = authored != null ? authored.StepsPerCell : Mathf.Max(2, input.Resolution);
            terrainCells = input.TerrainCells;
            float cellSize = input.CellSize;
            sampleCellSize = cellSize;
            inserts = authored != null && input.GrooveInserts != null ? input.GrooveInserts : new Dictionary<Vector2Int, TrackBlock>();
            corridor = input.GrooveRadius + input.RailShoulderWidth;

            samplesX = width * resolution + 1;
            int samplesY = height * resolution + 1;
            int count = samplesX * samplesY;

            bool[] active = new bool[count];
            bool[] pinned = new bool[count];
            float[] pinValue = new float[count];
            // A terrain puzzle cut from the authored terrain: the blocks lying
            // on the cells now, on the same lattice - in the original
            // arrangement exactly the authored terrain again.
            bool fromBlocks = authored != null && input.AuthoredBlocks && input.Heightmap != null;
            // A cell without a block (a 15-Puzzle's free slot) keeps the
            // authored landscape of that cell.
            float[] baseHeight = authored != null && !fromBlocks ? (float[])authored.Heights.Clone()
                : BuildBaseField(input, samplesY, fromBlocks ? authored.Heights : null);

            for (int vy = 0; vy < samplesY; vy++)
            {
                for (int vx = 0; vx < samplesX; vx++)
                {
                    int k = vy * samplesX + vx;
                    foreach (Vector2Int cell in TouchingCells(vx, vy))
                    {
                        if (input.TerrainCells.Contains(cell)) active[k] = true;
                        if (!input.RailBlocks.TryGetValue(cell, out TrackBlock block) || block == null) continue;

                        active[k] = true;
                        Vector2 point = SamplePosition(vx, vy, cellSize);
                        // A groove insert fixes only its corridor; the rest
                        // of its cell is landscape.
                        if (inserts.ContainsKey(cell) && CenterlineDistance(block, point) > corridor) continue;
                        float shoulder = ShoulderHeight(block, point);
                        pinValue[k] = pinned[k] ? Mathf.Min(pinValue[k], shoulder) : shoulder;
                        pinned[k] = true;
                    }
                }
            }

            // Seams between the base field's cells (on a terrain puzzle:
            // between heightmaps that don't fit each other) softened a bit.
            if (authored == null) Relax(baseHeight, active, pinned, samplesY, resolution * 2, 0.5f);

            // Correction: exact at the pinned rail edges, harmonic (smooth)
            // in between.
            float[] correction = new float[count];
            bool anyPinned = false;
            float largestCorrection = 0f;
            for (int k = 0; k < count; k++)
            {
                if (!pinned[k]) continue;
                correction[k] = pinValue[k] - baseHeight[k];
                largestCorrection = Mathf.Max(largestCorrection, Mathf.Abs(correction[k]));
                anyPinned = true;
            }

            // The authored terrain was generated on these very rails, so
            // the correction should be ~0. More means the rails moved since
            // (track edited, or a puzzle arrangement other than the
            // original) - still seamless, but bent away from what was
            // authored.
            if (authored != null && !fromBlocks && largestCorrection > AuthoredTolerance)
                Debug.Log($"SeamlessTerrain: authored terrain '{authored.name}' is off the rails by up to {largestCorrection:0.###} - bent onto them. If the track itself changed, regenerate it in the Level Grid Editor's Terrain tab.");
            if (anyPinned)
            {
                int iterations = Mathf.Min(1200, 3 * Mathf.Max(samplesX, samplesY));
                Relax(correction, active, pinned, samplesY, iterations, SorOmega);
            }

            heights = new float[count];
            for (int k = 0; k < count; k++)
                heights[k] = pinned[k] ? pinValue[k] : Mathf.Max(MinHeight, baseHeight[k] + correction[k]);

            BuildMesh(input, samplesY, cellSize);
        }

        /// Cell heights interpolated between cell centers - or, on a terrain
        /// puzzle, the heightmaps of the terrain blocks around each point.
        /// `withoutBlock`: the authored landscape for cells without a block.
        /// Only the AuthoredGapCells show it: a cell that is just empty for
        /// now (its card was slid away) would otherwise show the terrain of
        /// exactly the card that belongs there - it gets neutral ground
        /// instead, smooth between its neighbours (see 0084).
        private float[] BuildBaseField(Input input, int samplesY, float[] withoutBlock = null)
        {
            bool[] neutral = withoutBlock != null ? new bool[samplesX * samplesY] : null;
            bool anyNeutral = false;
            float[] cellHeight = new float[width * height];
            for (int i = 0; i < cellHeight.Length; i++) cellHeight[i] = float.NaN;
            foreach (KeyValuePair<Vector2Int, float> entry in input.CellHeights)
            {
                Vector2Int c = entry.Key;
                if (c.x >= 0 && c.y >= 0 && c.x < width && c.y < height) cellHeight[c.y * width + c.x] = entry.Value;
            }
            FillMissingCells(cellHeight, input.FallbackHeight);

            float[] result = new float[samplesX * samplesY];
            for (int vy = 0; vy < samplesY; vy++)
            {
                for (int vx = 0; vx < samplesX; vx++)
                {
                    float value = Bilinear(cellHeight, vx / (float)resolution - 0.5f, vy / (float)resolution - 0.5f);

                    if (input.Heightmap != null)
                    {
                        float sum = 0f;
                        int n = 0;
                        int touching = 0, empty = 0;
                        foreach (Vector2Int cell in TouchingCells(vx, vy))
                        {
                            touching++;
                            if (!input.Heightmap(cell, out TerrainBlockData block, out float reference) || block == null)
                            {
                                if (withoutBlock == null) continue;
                                if (input.AuthoredGapCells != null && !input.AuthoredGapCells.Contains(cell)) { empty++; continue; }
                                sum += withoutBlock[vy * samplesX + vx];
                                n++;
                                continue;
                            }
                            float u = (vx - cell.x * resolution) / (float)resolution;
                            float v = (vy - cell.y * resolution) / (float)resolution;
                            sum += reference + SampleHeightmap(block, u, v) + input.HeightmapLift;
                            n++;
                        }
                        if (n > 0) value = sum / n;
                        if (neutral != null && touching > 0 && empty == touching)
                        {
                            neutral[vy * samplesX + vx] = true;
                            anyNeutral = true;
                        }
                    }

                    result[vy * samplesX + vx] = value;
                }
            }

            // Neutral ground: harmonic between the fixed samples around it
            // (the neighbours' borders), starting from the cell heights.
            if (anyNeutral)
            {
                bool[] all = new bool[neutral.Length];
                bool[] fixedSample = new bool[neutral.Length];
                for (int k = 0; k < neutral.Length; k++)
                {
                    all[k] = true;
                    fixedSample[k] = !neutral[k];
                }
                Relax(result, all, fixedSample, samplesY, Mathf.Min(600, 4 * resolution * 4), SorOmega);
            }
            return result;
        }

        private void FillMissingCells(float[] cellHeight, float fallback)
        {
            for (int pass = 0; pass < width + height; pass++)
            {
                bool changed = false;
                float[] next = (float[])cellHeight.Clone();
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        if (!float.IsNaN(cellHeight[y * width + x])) continue;
                        float sum = 0f;
                        int n = 0;
                        if (x > 0 && !float.IsNaN(cellHeight[y * width + x - 1])) { sum += cellHeight[y * width + x - 1]; n++; }
                        if (x < width - 1 && !float.IsNaN(cellHeight[y * width + x + 1])) { sum += cellHeight[y * width + x + 1]; n++; }
                        if (y > 0 && !float.IsNaN(cellHeight[(y - 1) * width + x])) { sum += cellHeight[(y - 1) * width + x]; n++; }
                        if (y < height - 1 && !float.IsNaN(cellHeight[(y + 1) * width + x])) { sum += cellHeight[(y + 1) * width + x]; n++; }
                        if (n == 0) continue;
                        next[y * width + x] = sum / n;
                        changed = true;
                    }
                }
                System.Array.Copy(next, cellHeight, cellHeight.Length);
                if (!changed) break;
            }
            for (int i = 0; i < cellHeight.Length; i++)
            {
                if (float.IsNaN(cellHeight[i])) cellHeight[i] = fallback;
            }
        }

        private float Bilinear(float[] cellHeight, float fx, float fy)
        {
            fx = Mathf.Clamp(fx, 0f, width - 1);
            fy = Mathf.Clamp(fy, 0f, height - 1);
            int x0 = Mathf.Min(Mathf.FloorToInt(fx), width - 1);
            int y0 = Mathf.Min(Mathf.FloorToInt(fy), height - 1);
            int x1 = Mathf.Min(x0 + 1, width - 1);
            int y1 = Mathf.Min(y0 + 1, height - 1);
            float tx = fx - x0;
            float ty = fy - y0;
            float bottom = Mathf.Lerp(cellHeight[y0 * width + x0], cellHeight[y0 * width + x1], tx);
            float top = Mathf.Lerp(cellHeight[y1 * width + x0], cellHeight[y1 * width + x1], tx);
            return Mathf.Lerp(bottom, top, ty);
        }

        /// Bilinear sample of a terrain block's own n x n heightmap - its
        /// samples span the cell from edge to edge (u, v in 0..1).
        private static float SampleHeightmap(TerrainBlockData block, float u, float v)
        {
            int n = block.Resolution;
            if (n < 2) return n == 1 ? block.GetHeight(0, 0) : 0f;
            float fi = Mathf.Clamp01(u) * (n - 1);
            float fj = Mathf.Clamp01(v) * (n - 1);
            int i0 = Mathf.Min(Mathf.FloorToInt(fi), n - 2);
            int j0 = Mathf.Min(Mathf.FloorToInt(fj), n - 2);
            float ti = fi - i0;
            float tj = fj - j0;
            float bottom = Mathf.Lerp(block.GetHeight(i0, j0), block.GetHeight(i0 + 1, j0), ti);
            float top = Mathf.Lerp(block.GetHeight(i0, j0 + 1), block.GetHeight(i0 + 1, j0 + 1), ti);
            return Mathf.Lerp(bottom, top, tj);
        }

        /// Gauss-Seidel relaxation over the active, unpinned points towards
        /// the mean of their active neighbours. omega 0.5 = gentle smoothing
        /// (Jacobi-like damping), > 1 = SOR, converging to the harmonic
        /// solution between the pinned points.
        private void Relax(float[] field, bool[] active, bool[] pinned, int samplesY, int iterations, float omega)
        {
            for (int it = 0; it < iterations; it++)
            {
                for (int vy = 0; vy < samplesY; vy++)
                {
                    for (int vx = 0; vx < samplesX; vx++)
                    {
                        int k = vy * samplesX + vx;
                        if (!active[k] || pinned[k]) continue;

                        float sum = 0f;
                        int n = 0;
                        if (vx > 0 && active[k - 1]) { sum += field[k - 1]; n++; }
                        if (vx < samplesX - 1 && active[k + 1]) { sum += field[k + 1]; n++; }
                        if (vy > 0 && active[k - samplesX]) { sum += field[k - samplesX]; n++; }
                        if (vy < samplesY - 1 && active[k + samplesX]) { sum += field[k + samplesX]; n++; }
                        if (n == 0) continue;

                        field[k] += omega * (sum / n - field[k]);
                    }
                }
            }
        }

        private void BuildMesh(Input input, int samplesY, float cellSize)
        {
            float step = cellSize / resolution;
            List<Vector3> vertices = new List<Vector3>(samplesX * samplesY);
            List<Vector2> uvs = new List<Vector2>(samplesX * samplesY);
            for (int vy = 0; vy < samplesY; vy++)
            {
                for (int vx = 0; vx < samplesX; vx++)
                {
                    Vector2 p = SamplePosition(vx, vy, cellSize);
                    vertices.Add(new Vector3(p.x, heights[vy * samplesX + vx], p.y));
                    uvs.Add(p / cellSize);
                }
            }

            Dictionary<Material, List<int>> byMaterial = new Dictionary<Material, List<int>>();
            List<int> TrianglesFor(Vector2Int cell)
            {
                Material material = input.MaterialFor(cell);
                if (!byMaterial.TryGetValue(material, out List<int> list))
                {
                    list = new List<int>();
                    byMaterial[material] = list;
                }
                return list;
            }

            foreach (Vector2Int cell in input.TerrainCells)
            {
                List<int> triangles = TrianglesFor(cell);
                if (inserts.TryGetValue(cell, out TrackBlock insert))
                {
                    AppendInsertCell(input, cell, insert, vertices, uvs, triangles, cellSize);
                    continue;
                }
                for (int j = 0; j < resolution; j++)
                {
                    for (int i = 0; i < resolution; i++)
                    {
                        int vx = cell.x * resolution + i;
                        int vy = cell.y * resolution + j;
                        int a = vy * samplesX + vx;
                        int b = a + 1;
                        int c = a + samplesX;
                        int d = c + 1;
                        // Clockwise seen from above = facing up (Unity).
                        triangles.Add(a); triangles.Add(c); triangles.Add(b);
                        triangles.Add(b); triangles.Add(c); triangles.Add(d);
                    }
                }

                // Outer border: a wall down to the floor wherever the
                // neighbour is neither terrain nor a rail block.
                AddBorderWall(input, cell, Vector2Int.down, vertices, uvs, triangles, cellSize);
                AddBorderWall(input, cell, Vector2Int.up, vertices, uvs, triangles, cellSize);
                AddBorderWall(input, cell, Vector2Int.left, vertices, uvs, triangles, cellSize);
                AddBorderWall(input, cell, Vector2Int.right, vertices, uvs, triangles, cellSize);
            }

            mesh = new Mesh { name = ObjectName };
            if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);

            List<Material> materials = new List<Material>(byMaterial.Keys);
            mesh.subMeshCount = Mathf.Max(1, materials.Count);
            for (int s = 0; s < materials.Count; s++) mesh.SetTriangles(byMaterial[materials[s]], s);
            TerrainBlockMeshBuilder.FinishMesh(mesh);

            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            gameObject.AddComponent<MeshRenderer>().sharedMaterials = materials.ToArray();
        }

        /// A groove-insert cell: landscape on a fine grid with the groove cut
        /// out exactly (RailCellSurface) - the TrackBlock's groove insert
        /// sits in the hole. Corridor points take the block's exact
        /// shoulder; the rest follows the heightmap. Cell edges towards
        /// anything but another insert use the heightmap only, so they match
        /// the neighbour's coarse edge without cracks. Towards another
        /// insert a wall goes down to the floor: hidden where both are level,
        /// the step where a trigger drop makes them differ.
        private void AppendInsertCell(Input input, Vector2Int cell, TrackBlock block, List<Vector3> vertices, List<Vector2> uvs, List<int> triangles, float cellSize)
        {
            float half = cellSize * 0.5f;
            Vector2 center = new Vector2(cell.x * cellSize, cell.y * cellSize);
            Vector2 min = center - new Vector2(half, half);
            float eps = cellSize * 1e-4f;
            float radius = input.GrooveRadius;
            bool closed = block.TryGetClosedEnd(out bool closedAtEntry, out float wallZ);

            float Hole(Vector2 p)
            {
                Vector3 local = ToBlockLocal(block, p);
                float s = block.CenterlineDistance(local) - (radius - InsertOverlap);
                if (closed)
                    s = Mathf.Max(s, closedAtEntry ? (wallZ + InsertOverlap) - local.z : local.z - (wallZ - InsertOverlap));
                return s;
            }

            float Height(Vector2 p)
            {
                bool onLeft = p.x - min.x < eps, onRight = min.x + cellSize - p.x < eps;
                bool onBottom = p.y - min.y < eps, onTop = min.y + cellSize - p.y < eps;
                bool towardsOther = (onLeft && !inserts.ContainsKey(cell + Vector2Int.left)) || (onRight && !inserts.ContainsKey(cell + Vector2Int.right))
                    || (onBottom && !inserts.ContainsKey(cell + Vector2Int.down)) || (onTop && !inserts.ContainsKey(cell + Vector2Int.up));
                if (!towardsOther && CenterlineDistance(block, p) <= corridor) return ShoulderHeight(block, p);
                return SampleHeights(p, cellSize);
            }

            RailCellSurface.Append(min, cellSize, resolution * InsertCellDetail, Hole, Height, null,
                vertices, uvs, p => p / cellSize, triangles, null);

            int n = resolution * InsertCellDetail;
            foreach (Vector2Int side in new[] { Vector2Int.down, Vector2Int.up, Vector2Int.left, Vector2Int.right })
            {
                Vector2Int neighbour = cell + side;
                if (!inserts.ContainsKey(neighbour))
                {
                    AddBorderWall(input, cell, side, vertices, uvs, triangles, cellSize);
                    continue;
                }

                Vector3 outward = new Vector3(side.x, 0f, side.y);
                for (int s = 0; s < n; s++)
                {
                    Vector2 p0, p1;
                    if (side.y != 0)
                    {
                        float y = side.y < 0 ? min.y : min.y + cellSize;
                        p0 = new Vector2(min.x + s * cellSize / n, y);
                        p1 = new Vector2(min.x + (s + 1) * cellSize / n, y);
                    }
                    else
                    {
                        float x = side.x < 0 ? min.x : min.x + cellSize;
                        p0 = new Vector2(x, min.y + s * cellSize / n);
                        p1 = new Vector2(x, min.y + (s + 1) * cellSize / n);
                    }
                    if (Hole(p0) < 0f || Hole(p1) < 0f) continue; // the groove insert has its own end wall

                    Vector3 top0 = new Vector3(p0.x, Height(p0), p0.y);
                    Vector3 top1 = new Vector3(p1.x, Height(p1), p1.y);
                    int start = vertices.Count;
                    vertices.Add(top0); vertices.Add(top1);
                    vertices.Add(new Vector3(top0.x, 0f, top0.z)); vertices.Add(new Vector3(top1.x, 0f, top1.z));
                    float along0 = (top0.x + top0.z) / cellSize, along1 = (top1.x + top1.z) / cellSize;
                    uvs.Add(new Vector2(along0, top0.y / cellSize)); uvs.Add(new Vector2(along1, top1.y / cellSize));
                    uvs.Add(new Vector2(along0, 0f)); uvs.Add(new Vector2(along1, 0f));
                    AddFacing(vertices, triangles, start, start + 1, start + 2, outward);
                    AddFacing(vertices, triangles, start + 1, start + 3, start + 2, outward);
                }
            }
        }

        /// The final heightmap, bilinear between its samples, at a
        /// spawner-local X/Z point.
        private float SampleHeights(Vector2 p, float cellSize)
        {
            float fx = Mathf.Clamp((p.x / cellSize + 0.5f) * resolution, 0f, samplesX - 1);
            int samplesY = heights.Length / samplesX;
            float fy = Mathf.Clamp((p.y / cellSize + 0.5f) * resolution, 0f, samplesY - 1);
            int x0 = Mathf.Min(Mathf.FloorToInt(fx), samplesX - 2), y0 = Mathf.Min(Mathf.FloorToInt(fy), samplesY - 2);
            float tx = fx - x0, ty = fy - y0;
            int k = y0 * samplesX + x0;
            float bottom = Mathf.Lerp(heights[k], heights[k + 1], tx);
            float top = Mathf.Lerp(heights[k + samplesX], heights[k + samplesX + 1], tx);
            return Mathf.Lerp(bottom, top, ty);
        }

        private static Vector3 ToBlockLocal(TrackBlock block, Vector2 point)
        {
            Transform t = block.transform;
            return Quaternion.Inverse(t.localRotation) * new Vector3(point.x - t.localPosition.x, 0f, point.y - t.localPosition.z);
        }

        private static float CenterlineDistance(TrackBlock block, Vector2 point) => block.CenterlineDistance(ToBlockLocal(block, point));

        private void AddBorderWall(Input input, Vector2Int cell, Vector2Int side, List<Vector3> vertices, List<Vector2> uvs, List<int> triangles, float cellSize)
        {
            Vector2Int neighbour = cell + side;
            if (input.TerrainCells.Contains(neighbour) || input.RailBlocks.ContainsKey(neighbour)) return;

            // The edge's sample points, in order along it.
            int baseX = cell.x * resolution;
            int baseY = cell.y * resolution;
            Vector3 outward = new Vector3(side.x, 0f, side.y);

            for (int s = 0; s < resolution; s++)
            {
                Vector2Int p0;
                Vector2Int p1;
                if (side.y != 0)
                {
                    int vy = side.y < 0 ? baseY : baseY + resolution;
                    p0 = new Vector2Int(baseX + s, vy);
                    p1 = new Vector2Int(baseX + s + 1, vy);
                }
                else
                {
                    int vx = side.x < 0 ? baseX : baseX + resolution;
                    p0 = new Vector2Int(vx, baseY + s);
                    p1 = new Vector2Int(vx, baseY + s + 1);
                }

                Vector3 top0 = SamplePoint(p0, cellSize);
                Vector3 top1 = SamplePoint(p1, cellSize);
                Vector3 bottom0 = new Vector3(top0.x, 0f, top0.z);
                Vector3 bottom1 = new Vector3(top1.x, 0f, top1.z);

                int start = vertices.Count;
                vertices.Add(top0); vertices.Add(top1); vertices.Add(bottom0); vertices.Add(bottom1);
                float along0 = (top0.x + top0.z) / cellSize;
                float along1 = (top1.x + top1.z) / cellSize;
                uvs.Add(new Vector2(along0, top0.y / cellSize));
                uvs.Add(new Vector2(along1, top1.y / cellSize));
                uvs.Add(new Vector2(along0, 0f));
                uvs.Add(new Vector2(along1, 0f));

                AddFacing(vertices, triangles, start, start + 1, start + 2, outward);
                AddFacing(vertices, triangles, start + 1, start + 3, start + 2, outward);
            }
        }

        /// Unity's front face is the one for which Cross(b - a, c - a)
        /// points towards the viewer - swapped if it doesn't face `outward`.
        private static void AddFacing(List<Vector3> vertices, List<int> triangles, int a, int b, int c, Vector3 outward)
        {
            Vector3 normal = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
            triangles.Add(a);
            if (Vector3.Dot(normal, outward) >= 0f) { triangles.Add(b); triangles.Add(c); }
            else { triangles.Add(c); triangles.Add(b); }
        }

        private Vector3 SamplePoint(Vector2Int sample, float cellSize)
        {
            Vector2 p = SamplePosition(sample.x, sample.y, cellSize);
            return new Vector3(p.x, heights[sample.y * samplesX + sample.x], p.y);
        }

        /// Spawner-local X/Z of a sample point - cell (x, y) is centered at
        /// (x, y) * cellSize (PathGrid.CellToLocalPosition).
        private Vector2 SamplePosition(int vx, int vy, float cellSize) =>
            new Vector2((vx / (float)resolution - 0.5f) * cellSize, (vy / (float)resolution - 0.5f) * cellSize);

        /// Every in-bounds cell this sample point lies in or on the edge of.
        private IEnumerable<Vector2Int> TouchingCells(int vx, int vy)
        {
            int xA = vx % resolution == 0 ? vx / resolution - 1 : vx / resolution;
            int xB = vx / resolution;
            int yA = vy % resolution == 0 ? vy / resolution - 1 : vy / resolution;
            int yB = vy / resolution;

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

        /// The rail block's top (shoulder level, with its tilt) above a
        /// spawner-local X/Z point. Its final height (TrackBlock.Height is
        /// the block's gameplay Y, see TrackBlockSpawner.BuildTrack), not
        /// wherever a grow transition currently has it.
        private static float ShoulderHeight(TrackBlock block, Vector2 point)
        {
            Transform t = block.transform;
            Vector3 offset = new Vector3(point.x - t.localPosition.x, 0f, point.y - t.localPosition.z);
            Vector3 local = Quaternion.Inverse(t.localRotation) * offset;
            return block.Height + block.ShoulderSurfaceY(local, out _);
        }
    }
}
