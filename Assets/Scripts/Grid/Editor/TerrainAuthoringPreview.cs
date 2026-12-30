using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace MarbleOrchestra.Grid.Editor
{
    /// <summary>
    /// Edit-time 3D view of an authored terrain (see TerrainAuthoringData)
    /// for the Level Grid Editor's Terrain tab: the whole heightmap as one
    /// mesh in the spawner's space - exactly where the game's
    /// SeamlessTerrain will be - built like the game: track cells are
    /// landscape with the groove set in (stone or the groove material),
    /// preview cards stay flat blocks. Colored by role (rail corridor and
    /// preview cards sand, the protected margin orange, the free landscape
    /// green to brown by
    /// height), plus the track's groove centerlines drawn in the Scene view.
    /// Never saved with the scene (HideFlags.DontSave) and removed before
    /// entering Play mode, where the real terrain takes over.
    /// </summary>
    public sealed class TerrainAuthoringPreview
    {
        private const string ObjectName = "TerrainAuthoringPreview";
        private static readonly Color RailColor = new Color(0.86f, 0.76f, 0.52f);
        private static readonly Color ProtectedColor = new Color(0.93f, 0.55f, 0.25f);
        private static readonly Color LowColor = new Color(0.28f, 0.48f, 0.20f);
        private static readonly Color HighColor = new Color(0.58f, 0.48f, 0.32f);
        private static readonly Color GrooveColor = new Color(0.45f, 0.45f, 0.47f); // stone grey when the terrain has no groove material
        private static readonly Color CenterlineColor = new Color(0.15f, 0.35f, 1f);
        private static readonly Color BedColor = new Color(0.45f, 0.40f, 0.30f); // river bed (under the water)

        private GameObject root;
        private Mesh mesh;
        private Texture2D texture;
        private Material material;
        private Material railMaterial;
        private Material grooveFallback;
        private readonly List<Vector3[]> centerlines = new List<Vector3[]>();
        private Transform space;

        // Grid cut view (Phase 4).
        private static readonly Color CutColor = new Color(1f, 1f, 1f, 0.9f);
        private static readonly Color StepColor = new Color(1f, 0.15f, 0.1f, 1f);
        private const float CutLift = 0.004f; // lines float this far above the surface
        private readonly List<Vector3[]> cutLines = new List<Vector3[]>();
        private readonly List<Vector3[]> stepLines = new List<Vector3[]>();
        private readonly List<KeyValuePair<Vector3, string>> cellLabels = new List<KeyValuePair<Vector3, string>>();
        private GUIStyle labelStyle;
        private TerrainAuthoringData shownData;
        private TrackLayout shownLayout;
        private TerrainAuthoringContext shownContext;

        // Terrain features (ticket 0090), drawn from the data on the preview.
        private TerrainFeatureRenderer features;
        private bool showFeatures = true;
        private TerrainAuthoringData shownSurface;   // heightmap + river beds - what the preview shows (destroyed in Hide)
        private TerrainFeatureCorridor shownCorridor;

        public bool ShowCutLines;
        public bool ShowCellInfo;
        public float CutGap { get; private set; }
        public string CutSummary { get; private set; }

        public bool IsVisible => root != null;

        /// Grid cut view: lines along every cell edge (red where the two
        /// sides don't meet), cell infos, and pulling the blocks apart by
        /// `gap` (world units) - rebuilds the preview when the gap changes.
        public void SetCutView(bool lines, bool info, float gap)
        {
            gap = Mathf.Max(0f, gap);
            bool changed = lines != ShowCutLines || info != ShowCellInfo;
            ShowCutLines = lines;
            ShowCellInfo = info;
            if (!Mathf.Approximately(gap, CutGap))
            {
                CutGap = gap;
                if (IsVisible && shownData != null) Show(shownData, shownLayout, shownContext);
            }
            else if (changed) SceneView.RepaintAll();
        }

        public void Show(TerrainAuthoringData data, TrackLayout layout, TerrainAuthoringContext context)
        {
            Hide();
            if (data == null || !data.HasTerrain) return;

            space = context.Space;
            shownData = data;
            shownLayout = layout;
            shownContext = context;
            root = new GameObject(ObjectName) { hideFlags = HideFlags.DontSave };
            if (space != null) root.transform.SetParent(space, false);

            // The shown surface: heightmap + river beds (ticket 0090, Phase 3).
            shownCorridor = TerrainFeatureCorridor.Build(layout, data);
            shownSurface = data.CreateSurfaceView(shownCorridor);
            data = shownSurface;

            BuildMesh(data, layout, CutGap);
            BuildCut(data, layout);
            BuildTexture(data, layout);

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            material = new Material(shader) { hideFlags = HideFlags.DontSave, mainTexture = texture };
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0f);

            railMaterial = new Material(shader) { hideFlags = HideFlags.DontSave, color = RailColor };
            if (railMaterial.HasProperty("_BaseColor")) railMaterial.SetColor("_BaseColor", RailColor);
            if (railMaterial.HasProperty("_Smoothness")) railMaterial.SetFloat("_Smoothness", 0.2f);

            Material groove = data.Settings.grooveMaterial;
            if (groove == null)
            {
                grooveFallback = new Material(shader) { hideFlags = HideFlags.DontSave, color = GrooveColor };
                if (grooveFallback.HasProperty("_BaseColor")) grooveFallback.SetColor("_BaseColor", GrooveColor);
                groove = grooveFallback;
            }

            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            root.AddComponent<MeshRenderer>().sharedMaterials = new[] { material, railMaterial, groove };

            BuildCenterlines(layout);
            BuildFeatures();

            SceneView.duringSceneGui -= OnSceneGUI;
            SceneView.duringSceneGui += OnSceneGUI;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            SceneView.RepaintAll();
        }

        public void Hide()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            if (root != null) Object.DestroyImmediate(root);
            if (mesh != null) Object.DestroyImmediate(mesh);
            if (texture != null) Object.DestroyImmediate(texture);
            if (material != null) Object.DestroyImmediate(material);
            if (railMaterial != null) Object.DestroyImmediate(railMaterial);
            if (grooveFallback != null) Object.DestroyImmediate(grooveFallback);
            if (shownSurface != null) Object.DestroyImmediate(shownSurface);
            shownSurface = null;
            root = null;
            features = null; // a child of root
            mesh = null;
            texture = null;
            material = null;
            railMaterial = null;
            grooveFallback = null;
            centerlines.Clear();
            cutLines.Clear();
            stepLines.Clear();
            cellLabels.Clear();
            SceneView.RepaintAll();
        }

        /// Features on/off in the preview (ticket 0090).
        public bool ShowFeatures
        {
            get => showFeatures;
            set
            {
                if (showFeatures == value) return;
                showFeatures = value;
                RefreshFeatures();
            }
        }

        public int FeatureViewCount => features != null ? features.ViewCount : 0;

        /// Redraws the features from the shown terrain's data - after they
        /// were added or removed, without rebuilding the terrain mesh.
        public void RefreshFeatures()
        {
            if (!IsVisible) return;
            BuildFeatures();
            SceneView.RepaintAll();
        }

        /// Redraws one feature (added, moved, rotated) - cheap, for the tools.
        public void RefreshFeature(TerrainFeatureInstance instance)
        {
            if (features == null) return;
            features.Refresh(instance);
        }

        /// Removes one feature's object (the feature was erased).
        public void RemoveFeatureView(int id)
        {
            if (features != null) features.Remove(id);
        }

        /// The terrain asset shown right now (null when hidden).
        public TerrainAuthoringData ShownData => IsVisible ? shownData : null;

        /// The surface shown right now - heightmap + river beds - for the
        /// tools' height queries (never edit it; edits go to ShownData).
        public TerrainAuthoringData ShownSurface => IsVisible ? shownSurface : null;
        public TerrainFeatureCorridor ShownCorridor => IsVisible ? shownCorridor : null;

        /// Builds everything again from the data - after a river changed
        /// its bed (the terrain itself changes).
        public void Rebuild()
        {
            if (IsVisible && shownData != null) Show(shownData, shownLayout, shownContext);
        }

        /// Redraws one river's water only - live while dragging its points.
        public void RefreshPath(TerrainPathFeature path)
        {
            if (features != null) features.RefreshPath(path);
        }

        public void RemovePathView(int id)
        {
            if (features != null) features.RemovePath(id);
        }

        private void BuildFeatures()
        {
            if (!showFeatures || shownData == null)
            {
                if (features != null) Object.DestroyImmediate(features.gameObject);
                features = null;
                return;
            }
            if (features == null) features = TerrainFeatureRenderer.Create(root.transform, HideFlags.DontSave);
            features.Rebuild(shownData.Features, new AuthoredFeatureSurface(shownSurface != null ? shownSurface : shownData, shownCorridor) { CellGap = CutGap });
        }

        /// Points the Scene view at the preview.
        public void Frame()
        {
            if (root == null || SceneView.lastActiveSceneView == null) return;
            SceneView.lastActiveSceneView.Frame(root.GetComponent<MeshRenderer>().bounds, false);
        }

        private void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode) Hide();
        }

        private const int RailResolution = 32; // quads per preview-card edge
        private const int TrackCellDetail = 3; // fine grid of a track cell: this many steps per heightmap step (as SeamlessTerrain)

        /// Like the game (SeamlessTerrain + TrackBlock.GrooveInsert), built
        /// cell by cell exactly as the grid cut will extract it (Phase 4/5,
        /// AuthoredCellSurface): submesh 0 = the landscape - the heightmap,
        /// and on track cells a fine grid with the groove cut out exactly
        /// (RailCellSurface), the rail corridor at the block's shoulder;
        /// submesh 1 = preview cards, which stay whole flat blocks; submesh
        /// 2 = the groove, carved in, with the groove material. Walls between
        /// track cells go down to the floor (y 0), so trigger drops show as
        /// steps. With a cut gap every cell moves apart by `gap` per cell
        /// and gets side walls all round - the blocks as they will be cut.
        /// Landscape normals come from the shared heightmap, so the cells
        /// shade seamlessly despite having their own vertices.
        private void BuildMesh(TerrainAuthoringData data, TrackLayout layout, float gap)
        {
            bool railsKnown = layout != null && layout.Width == data.CellsX && layout.Height == data.CellsY;

            List<Vector3> vertices = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> terrainTriangles = new List<int>();
            List<int> railTriangles = new List<int>();
            List<int> grooveTriangles = new List<int>();
            Dictionary<int, Vector3> fixedNormals = new Dictionary<int, Vector3>();

            for (int y = 0; y < data.CellsY; y++)
            {
                for (int x = 0; x < data.CellsX; x++)
                {
                    Vector2Int cell = new Vector2Int(x, y);
                    int first = vertices.Count;
                    TerrainCellKind kind = railsKnown ? AuthoredCellSurface.KindOf(layout, cell) : TerrainCellKind.Landscape;
                    if (kind == TerrainCellKind.PreviewCard) AppendRailBlock(layout, cell, data.CellSize, vertices, uvs, railTriangles);
                    else if (kind == TerrainCellKind.Track) AppendTrackCell(data, layout, cell, gap > 0f, vertices, uvs, terrainTriangles, grooveTriangles);
                    else AppendLandscapeCell(data, cell, gap > 0f, vertices, uvs, terrainTriangles, fixedNormals);

                    Vector3 shift = new Vector3(x * gap, 0f, y * gap);
                    if (gap > 0f)
                        for (int v = first; v < vertices.Count; v++) vertices[v] += shift;
                }
            }

            mesh = new Mesh { name = ObjectName, hideFlags = HideFlags.DontSave };
            if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 3;
            mesh.SetTriangles(terrainTriangles, 0);
            mesh.SetTriangles(railTriangles, 1);
            mesh.SetTriangles(grooveTriangles, 2);
            mesh.RecalculateNormals();
            Vector3[] normals = mesh.normals;
            foreach (KeyValuePair<int, Vector3> entry in fixedNormals) normals[entry.Key] = entry.Value;
            mesh.normals = normals;
            mesh.RecalculateBounds();
        }

        private static void AppendLandscapeCell(TerrainAuthoringData data, Vector2Int cell, bool walls,
            List<Vector3> vertices, List<Vector2> uvs, List<int> triangles, Dictionary<int, Vector3> fixedNormals)
        {
            int sx = data.SamplesX, sy = data.SamplesY, n = data.StepsPerCell;
            float spacing = data.CellSize / n;
            float[] h = data.Heights;
            int topStart = vertices.Count;
            for (int j = 0; j <= n; j++)
            {
                for (int i = 0; i <= n; i++)
                {
                    int vx = cell.x * n + i, vy = cell.y * n + j;
                    int k = vy * sx + vx;
                    Vector2 p = data.SamplePosition(vx, vy);
                    fixedNormals[vertices.Count] = new Vector3(
                        -(h[vy * sx + Mathf.Min(vx + 1, sx - 1)] - h[vy * sx + Mathf.Max(vx - 1, 0)]) / (2f * spacing), 1f,
                        -(h[Mathf.Min(vy + 1, sy - 1) * sx + vx] - h[Mathf.Max(vy - 1, 0) * sx + vx]) / (2f * spacing)).normalized;
                    vertices.Add(new Vector3(p.x, h[k], p.y));
                    uvs.Add(new Vector2((vx + 0.5f) / sx, (vy + 0.5f) / sy)); // texel centers: one texel per sample
                }
            }
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++)
                {
                    int a = topStart + j * (n + 1) + i, b = a + 1, c = a + n + 1, d = c + 1;
                    // Clockwise seen from above = facing up (same as SeamlessTerrain).
                    triangles.Add(a); triangles.Add(c); triangles.Add(b);
                    triangles.Add(b); triangles.Add(c); triangles.Add(d);
                }
            }
            if (!walls) return;
            AppendWall(vertices, uvs, triangles, topStart, n, i => i, Vector3.back);
            AppendWall(vertices, uvs, triangles, topStart, n, i => n * (n + 1) + i, Vector3.forward);
            AppendWall(vertices, uvs, triangles, topStart, n, i => i * (n + 1), Vector3.left);
            AppendWall(vertices, uvs, triangles, topStart, n, i => i * (n + 1) + n, Vector3.right);
        }

        private static void AppendTrackCell(TerrainAuthoringData data, TrackLayout layout, Vector2Int cell, bool wallsAllRound,
            List<Vector3> vertices, List<Vector2> uvs, List<int> terrainTriangles, List<int> grooveTriangles)
        {
            AuthoredCellSurface surface = new AuthoredCellSurface(data, layout, cell);
            float cellSize = data.CellSize;
            Vector2 min = surface.Min;

            int sx = data.SamplesX, sy = data.SamplesY, steps = data.StepsPerCell;
            Vector2 Uv(Vector2 p) => new Vector2(((p.x / cellSize + 0.5f) * steps + 0.5f) / sx, ((p.y / cellSize + 0.5f) * steps + 0.5f) / sy);

            int n = steps * TrackCellDetail;
            RailCellSurface.Append(min, cellSize, n, surface.Hole, surface.Outside, surface.Inside, vertices, uvs, Uv, terrainTriangles, grooveTriangles);

            // Walls towards neighbouring track cells (a trigger drop's step),
            // or all round when the cut pulls the blocks apart.
            int[] sides = { TerrainCut.Down, TerrainCut.Up, TerrainCut.Left, TerrainCut.Right };
            Vector2Int[] directions = { Vector2Int.down, Vector2Int.up, Vector2Int.left, Vector2Int.right };
            for (int d = 0; d < 4; d++)
            {
                if (!wallsAllRound && !surface.IsTrack(cell + directions[d])) continue;
                Vector3 outward = new Vector3(directions[d].x, 0f, directions[d].y);
                for (int s = 0; s < n; s++)
                {
                    Vector2 p0 = TerrainCut.EdgePoint(surface, sides[d], s, n + 1);
                    Vector2 p1 = TerrainCut.EdgePoint(surface, sides[d], s + 1, n + 1);
                    List<int> target = surface.Hole(p0) < 0f || surface.Hole(p1) < 0f ? grooveTriangles : terrainTriangles;
                    Vector3 top0 = new Vector3(p0.x, surface.Top(p0), p0.y), top1 = new Vector3(p1.x, surface.Top(p1), p1.y);
                    int start = vertices.Count;
                    vertices.Add(top0); vertices.Add(top1);
                    vertices.Add(new Vector3(top0.x, 0f, top0.z)); vertices.Add(new Vector3(top1.x, 0f, top1.z));
                    uvs.Add(Uv(p0)); uvs.Add(Uv(p1)); uvs.Add(Uv(p0)); uvs.Add(Uv(p1));
                    Vector3 normal = Vector3.Cross(vertices[start + 1] - vertices[start], vertices[start + 2] - vertices[start]);
                    bool facing = Vector3.Dot(normal, outward) >= 0f;
                    target.Add(start); target.Add(facing ? start + 1 : start + 2); target.Add(facing ? start + 2 : start + 1);
                    target.Add(start + 1); target.Add(facing ? start + 3 : start + 2); target.Add(facing ? start + 2 : start + 3);
                }
            }
        }

        private static void AppendRailBlock(TrackLayout layout, Vector2Int cell, float cellSize,
            List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            int n = RailResolution;
            Vector3 center = new Vector3(cell.x * cellSize, 0f, cell.y * cellSize);

            // Top: (n+1)^2 grid at the card's flat block top.
            int topStart = vertices.Count;
            for (int iy = 0; iy <= n; iy++)
            {
                for (int ix = 0; ix <= n; ix++)
                {
                    Vector2 offset = new Vector2((ix / (float)n - 0.5f) * cellSize, (iy / (float)n - 0.5f) * cellSize);
                    layout.TryGetShoulderHeight(cell, offset, out float h);
                    vertices.Add(center + new Vector3(offset.x, h, offset.y));
                    uvs.Add(Vector2.zero);
                }
            }
            for (int iy = 0; iy < n; iy++)
            {
                for (int ix = 0; ix < n; ix++)
                {
                    int a = topStart + iy * (n + 1) + ix, b = a + 1, c = a + n + 1, d = c + 1;
                    triangles.Add(a); triangles.Add(c); triangles.Add(b);
                    triangles.Add(b); triangles.Add(c); triangles.Add(d);
                }
            }

            // Side walls: the top's border down to y 0, own vertices for hard edges.
            AppendWall(vertices, uvs, triangles, topStart, n, i => i, Vector3.back);                       // iy = 0
            AppendWall(vertices, uvs, triangles, topStart, n, i => n * (n + 1) + i, Vector3.forward);      // iy = n
            AppendWall(vertices, uvs, triangles, topStart, n, i => i * (n + 1), Vector3.left);             // ix = 0
            AppendWall(vertices, uvs, triangles, topStart, n, i => i * (n + 1) + n, Vector3.right);        // ix = n
        }

        private static void AppendWall(List<Vector3> vertices, List<Vector2> uvs, List<int> triangles,
            int topStart, int n, System.Func<int, int> borderIndex, Vector3 outward)
        {
            int start = vertices.Count;
            for (int i = 0; i <= n; i++)
            {
                Vector3 top = vertices[topStart + borderIndex(i)];
                Vector2 uv = uvs[topStart + borderIndex(i)];
                vertices.Add(top);
                vertices.Add(new Vector3(top.x, 0f, top.z));
                uvs.Add(uv);
                uvs.Add(uv);
            }
            for (int i = 0; i < n; i++)
            {
                int t0 = start + 2 * i, b0 = t0 + 1, t1 = t0 + 2, b1 = t0 + 3;
                // Wind so the face points outward, whichever way the border runs.
                Vector3 normal = Vector3.Cross(vertices[b0] - vertices[t0], vertices[t1] - vertices[t0]);
                if (Vector3.Dot(normal, outward) >= 0f)
                {
                    triangles.Add(t0); triangles.Add(b0); triangles.Add(t1);
                    triangles.Add(t1); triangles.Add(b0); triangles.Add(b1);
                }
                else
                {
                    triangles.Add(t0); triangles.Add(t1); triangles.Add(b0);
                    triangles.Add(t1); triangles.Add(b1); triangles.Add(b0);
                }
            }
        }

        private void BuildTexture(TerrainAuthoringData data, TrackLayout layout)
        {
            int sx = data.SamplesX, sy = data.SamplesY;
            TerrainRailFrame frame = layout != null && layout.Width == data.CellsX && layout.Height == data.CellsY
                ? BaseTerrainGenerator.ComputeRailFrame(layout, data.StepsPerCell, data.Settings.railShoulderWidth, data.CellSize)
                : null;

            float min = float.MaxValue, max = float.MinValue;
            foreach (float h in data.Heights) { min = Mathf.Min(min, h); max = Mathf.Max(max, h); }

            Color[] pixels = new Color[sx * sy];
            for (int k = 0; k < pixels.Length; k++)
            {
                Color landscape = Color.Lerp(LowColor, HighColor, Mathf.InverseLerp(min, max, data.Heights[k]));
                landscape = Color.Lerp(landscape, BedColor, data.WaterAt(k));
                if (frame == null) { pixels[k] = landscape; continue; }
                if (frame.Pinned[k]) { pixels[k] = RailColor; continue; }
                float openness = BaseTerrainGenerator.Openness(frame.RailDistance[k], data.Settings);
                pixels[k] = Color.Lerp(ProtectedColor, landscape, openness);
            }

            texture = new Texture2D(sx, sy, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels(pixels);
            texture.Apply();
        }

        /// Groove floor along every complete track: entry edge -> center ->
        /// exit edge of each block, in spawner space.
        private void BuildCenterlines(TrackLayout layout)
        {
            centerlines.Clear();
            if (layout == null) return;
            float cellSize = layout.Settings.CellSize;

            foreach (IReadOnlyList<TrackBlockSolution> track in layout.Tracks)
            {
                List<Vector3> points = new List<Vector3>();
                foreach (TrackBlockSolution block in track)
                {
                    Vector3 center = new Vector3(block.Cell.x * cellSize, 0f, block.Cell.y * cellSize);
                    if (block.InputDirection != Direction.None)
                        points.Add(center - 0.5f * cellSize * block.InputDirection.ToLocalVector3() + Vector3.up * block.EntryY);
                    points.Add(center + Vector3.up * (block.EntryY - block.Drop * 0.5f));
                    if (block.OutputDirection != Direction.None)
                        points.Add(center + 0.5f * cellSize * block.OutputDirection.ToLocalVector3() + Vector3.up * block.ExitY);
                }
                centerlines.Add(points.ToArray());
            }
        }

        /// The cut as TerrainCut describes it: per cell its outline along
        /// the surface (edge profiles), red where neighbours don't meet, and
        /// a label with what the block will be.
        private void BuildCut(TerrainAuthoringData data, TrackLayout layout)
        {
            cutLines.Clear();
            stepLines.Clear();
            cellLabels.Clear();
            CutSummary = null;
            if (layout == null || layout.Width != data.CellsX || layout.Height != data.CellsY) return;

            int samples = data.StepsPerCell * TrackCellDetail + 1;
            TerrainCellInfo[] cells = TerrainCut.DescribeAll(data, layout, samples);
            List<TerrainCutStep> steps = TerrainCut.FindSteps(cells, data.CellsX, data.CellsY);
            HashSet<(Vector2Int, int)> stepSides = new HashSet<(Vector2Int, int)>();
            foreach (TerrainCutStep step in steps)
            {
                bool horizontal = step.B.x != step.A.x;
                stepSides.Add((step.A, horizontal ? TerrainCut.Right : TerrainCut.Up));
                stepSides.Add((step.B, horizontal ? TerrainCut.Left : TerrainCut.Down));
            }

            int track = 0, landscape = 0, preview = 0;
            foreach (TerrainCellInfo info in cells)
            {
                AuthoredCellSurface surface = new AuthoredCellSurface(data, layout, info.Cell);
                Vector3 shift = new Vector3(info.Cell.x * CutGap, CutLift, info.Cell.y * CutGap);
                for (int side = 0; side < 4; side++)
                {
                    float[] profile = info.EdgeProfiles[side];
                    Vector3[] line = new Vector3[profile.Length];
                    for (int i = 0; i < profile.Length; i++)
                    {
                        Vector2 p = TerrainCut.EdgePoint(surface, side, i, profile.Length);
                        line[i] = new Vector3(p.x, profile[i], p.y) + shift;
                    }
                    (stepSides.Contains((info.Cell, side)) ? stepLines : cutLines).Add(line);
                }

                Vector3 center = new Vector3(info.Cell.x * (data.CellSize + CutGap), info.MaxHeight + 0.05f, info.Cell.y * (data.CellSize + CutGap));
                cellLabels.Add(new KeyValuePair<Vector3, string>(center, Describe(info)));
                if (info.Kind == TerrainCellKind.Track) track++;
                else if (info.Kind == TerrainCellKind.PreviewCard) preview++;
                else landscape++;
            }

            CutSummary = $"{cells.Length} Blöcke: {track} mit Schiene, {landscape} Landschaft, {preview} Vorschaukarte(n). "
                + (steps.Count == 0 ? "Alle Kanten passen nahtlos." : $"{steps.Count} Kante(n) mit Stufe (rot) – an Trigger-Fällen gewollt.");
        }

        private static string Describe(TerrainCellInfo info)
        {
            string kind;
            switch (info.Kind)
            {
                case TerrainCellKind.Track:
                    TrackBlockSolution block = info.Block;
                    string type = block == null ? "" :
                        block.Type == BlockType.Start ? "Start" :
                        block.Type == BlockType.Goal ? "Ziel" :
                        block.Type == BlockType.Trigger ? $"Trigger, Fall {block.EffectiveFallHeight:0.00}" :
                        block.IsTurn ? "Kurve" : "Gerade";
                    kind = $"Schiene {info.TrackBlockId} ({type})";
                    break;
                case TerrainCellKind.PreviewCard:
                    kind = "Vorschaukarte";
                    break;
                default:
                    kind = "Landschaft";
                    break;
            }
            return $"{info.Cell.x},{info.Cell.y}  {kind}\nHöhe {info.MinHeight:0.00} – {info.MaxHeight:0.00}";
        }

        private void OnSceneGUI(SceneView view)
        {
            if (root == null) return;
            Matrix4x4 previous = Handles.matrix;
            Handles.matrix = space != null ? space.localToWorldMatrix : Matrix4x4.identity;
            Handles.color = CenterlineColor;
            foreach (Vector3[] line in centerlines) Handles.DrawAAPolyLine(4f, Shifted(line));

            if (ShowCutLines)
            {
                Handles.color = CutColor;
                foreach (Vector3[] line in cutLines) Handles.DrawAAPolyLine(2f, line);
                Handles.color = StepColor;
                foreach (Vector3[] line in stepLines) Handles.DrawAAPolyLine(4f, line);
            }

            if (ShowCellInfo)
            {
                if (labelStyle == null)
                {
                    labelStyle = new GUIStyle(EditorStyles.whiteMiniLabel) { alignment = TextAnchor.MiddleCenter, richText = false };
                    labelStyle.normal.textColor = Color.white;
                }
                foreach (KeyValuePair<Vector3, string> label in cellLabels) Handles.Label(label.Key, label.Value, labelStyle);
            }
            Handles.matrix = previous;
        }

        /// Centerlines follow their cells when the cut pulls them apart.
        private Vector3[] Shifted(Vector3[] line)
        {
            if (CutGap <= 0f || shownLayout == null) return line;
            float cellSize = shownLayout.Settings.CellSize;
            Vector3[] result = new Vector3[line.Length];
            for (int i = 0; i < line.Length; i++)
            {
                // A point on a cell edge belongs to both cells: nudge it a
                // hair towards the polyline's own neighbours' side.
                Vector3 p = line[i];
                Vector3 inside = i + 1 < line.Length ? Vector3.Lerp(p, line[i + 1], 0.01f) : Vector3.Lerp(p, line[i - 1], 0.01f);
                int cx = Mathf.RoundToInt(inside.x / cellSize), cy = Mathf.RoundToInt(inside.z / cellSize);
                result[i] = p + new Vector3(cx * CutGap, 0f, cy * CutGap);
            }
            return result;
        }
    }
}
