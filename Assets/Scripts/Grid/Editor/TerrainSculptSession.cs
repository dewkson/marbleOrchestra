using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor
{
    /// <summary>
    /// Phase 3 of the terrain-first workflow (ticket 0085): sculpting the
    /// authored heightmap with Unity's own terrain brushes. A temporary
    /// Unity Terrain - the workbench, never saved - is laid exactly over the
    /// level with one heightmap sample per TerrainAuthoringData sample (same
    /// spacing, sample (0, 0) at the same spot), so nothing is resampled.
    /// The terrain asset stays the source of truth: Apply writes the
    /// workbench back into it, Discard drops it.
    ///
    /// After every stroke (TerrainCallbacks.heightmapChanged, once the
    /// brush has synced its result) TerrainSculptRules puts the rail
    /// corridor back to the rails' exact height and fades the stroke out
    /// towards the track - whatever brush was used.
    ///
    /// Unity's heightmap is square with 2^n + 1 samples; the part beyond
    /// the level is padding, cut away as terrain holes. Colors (terrain
    /// layers): sand = rail corridor, orange = protected margin, green =
    /// free landscape. Unity terrains ignore rotation and scale, so the
    /// spawner must be unrotated and unscaled.
    /// </summary>
    public sealed class TerrainSculptSession
    {
        public const string ObjectName = "TerrainSculptWorkbench";

        private static readonly Color CorridorColor = new Color(0.86f, 0.76f, 0.52f);
        private static readonly Color MarginColor = new Color(0.93f, 0.55f, 0.25f);
        private static readonly Color LandscapeColor = new Color(0.36f, 0.55f, 0.26f);

        private TerrainAuthoringData data;
        private LevelData level;
        private TerrainRailFrame frame;
        private Terrain terrain;
        private TerrainData terrainData;
        private Material terrainMaterial;
        private readonly List<Object> owned = new List<Object>();
        private float[] current;   // the lattice as of the last accepted stroke
        private int resolution;    // Unity heightmap resolution (2^n + 1)
        private float sizeY;
        private bool applying;     // our own SetHeights must not re-enter
        private double unsyncedSince = -1; // brush painted on the GPU, not yet read back
        private const double SyncDelay = 0.25; // seconds without painting = stroke over

        public bool ProtectMargin = true;
        public bool IsActive => terrain != null;
        public GameObject Workbench => terrain != null ? terrain.gameObject : null;
        public bool HasChanges { get; private set; }
        public LevelData Level => level;
        public TerrainAuthoringData Data => data;
        public int LastCorrected { get; private set; }

        /// Starts sculpting `data`. Returns an error message, or null.
        public string Begin(LevelData forLevel, TerrainAuthoringData terrainAsset, TrackLayout layout, TerrainAuthoringContext context)
        {
            End();
            if (terrainAsset == null || !terrainAsset.HasTerrain) return "Es gibt noch kein Terrain zum Modellieren.";
            Transform space = context.Space;
            if (space != null && (Quaternion.Angle(space.rotation, Quaternion.identity) > 0.01f || (space.lossyScale - Vector3.one).sqrMagnitude > 1e-6f))
                return "Der TrackBlockSpawner ist gedreht oder skaliert – Unity-Terrains können das nicht. Bitte Rotation 0 und Skalierung 1 verwenden.";

            data = terrainAsset;
            level = forLevel;
            frame = BaseTerrainGenerator.ComputeRailFrame(layout, data.StepsPerCell, data.Settings.railShoulderWidth, data.CellSize);
            current = (float[])data.Heights.Clone();

            int samples = Mathf.Max(data.SamplesX, data.SamplesY);
            resolution = 33;
            while (resolution < samples && resolution < 4097) resolution = (resolution - 1) * 2 + 1;
            if (resolution < samples) { End(); return "Das Terrain ist zu groß für ein Unity-Terrain (max. 4097 Punkte pro Seite)."; }

            float spacing = data.CellSize / data.StepsPerCell;
            float highest = 0f;
            foreach (float h in current) highest = Mathf.Max(highest, h);
            sizeY = Mathf.Max(data.Settings.maxHeight, highest) + 0.5f;

            terrainData = new TerrainData { hideFlags = HideFlags.DontSave, name = ObjectName };
            terrainData.heightmapResolution = resolution;
            terrainData.size = new Vector3((resolution - 1) * spacing, sizeY, (resolution - 1) * spacing);
            owned.Add(terrainData);

            GameObject go = Terrain.CreateTerrainGameObject(terrainData);
            go.name = ObjectName;
            go.hideFlags = HideFlags.DontSave;
            Vector3 originLocal = new Vector3(-0.5f * data.CellSize, 0f, -0.5f * data.CellSize); // sample (0, 0)
            go.transform.position = space != null ? space.TransformPoint(originLocal) : originLocal;
            terrain = go.GetComponent<Terrain>();
            terrain.heightmapPixelError = 1f; // close to exact while sculpting
            terrain.drawInstanced = true;

            Shader shader = Shader.Find("Universal Render Pipeline/Terrain/Lit");
            if (shader != null)
            {
                terrainMaterial = new Material(shader) { hideFlags = HideFlags.DontSave };
                terrain.materialTemplate = terrainMaterial;
                owned.Add(terrainMaterial);
            }

            WriteWorkbench(current);
            PaintRoles();
            CutPadding();

            TerrainCallbacks.heightmapChanged -= OnHeightmapChanged;
            TerrainCallbacks.heightmapChanged += OnHeightmapChanged;
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
            HasChanges = false;
            LastCorrected = 0;

            Selection.activeGameObject = go; // shows the Terrain inspector with its brushes
            SceneView.lastActiveSceneView?.Frame(new Bounds(go.transform.position + new Vector3(data.SamplesX, 0f, data.SamplesY) * spacing * 0.5f,
                new Vector3(data.SamplesX * spacing, 1f, data.SamplesY * spacing)), false);
            return null;
        }

        /// Writes the sculpted terrain into the asset (Undo-able) and ends.
        public void Apply()
        {
            if (!IsActive) return;
            terrainData.SyncHeightmap();
            float[] result = ReadWorkbench();
            TerrainSculptRules.ApplyAll(current, result, frame, data.Settings, ProtectMargin); // in case a stroke never synced
            Undo.RecordObject(data, "Terrain modellieren");
            data.SetHeights(result);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            End();
        }

        /// After Undo/Redo of a stroke: take the workbench as it is now as
        /// the reference for the next stroke.
        public void OnUndoRedo()
        {
            if (IsActive) current = ReadWorkbench();
        }

        /// Drops the workbench without touching the asset.
        public void End()
        {
            TerrainCallbacks.heightmapChanged -= OnHeightmapChanged;
            EditorApplication.update -= OnEditorUpdate;
            unsyncedSince = -1;
            if (terrain != null) Object.DestroyImmediate(terrain.gameObject);
            foreach (Object o in owned)
            {
                if (o != null) Object.DestroyImmediate(o);
            }
            owned.Clear();
            terrain = null;
            terrainData = null;
            terrainMaterial = null;
            HasChanges = false;
        }

        /// Workbenches left over from a session that didn't end cleanly
        /// (e.g. the editor window was closed during a domain reload).
        public static void RemoveLeftovers()
        {
            foreach (Terrain t in Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include))
            {
                if (t != null && t.gameObject.name == ObjectName && (t.gameObject.hideFlags & HideFlags.DontSave) != 0)
                    Object.DestroyImmediate(t.gameObject);
            }
        }

        /// Unity's brushes paint on the GPU and read the result back
        /// lazily; once painting pauses, read it back so the rules apply
        /// right after each stroke.
        private void OnEditorUpdate()
        {
            if (unsyncedSince < 0 || terrainData == null) return;
            if (EditorApplication.timeSinceStartup - unsyncedSince < SyncDelay) return;
            unsyncedSince = -1;
            terrainData.SyncHeightmap(); // raises heightmapChanged with synched = true
        }

        private void OnHeightmapChanged(Terrain changed, RectInt region, bool synched)
        {
            if (applying || changed != terrain) return;
            if (!synched)
            {
                unsyncedSince = EditorApplication.timeSinceStartup;
                return;
            }

            int sx = data.SamplesX, sy = data.SamplesY;
            int xMin = Mathf.Max(region.xMin, 0), yMin = Mathf.Max(region.yMin, 0);
            int xMax = Mathf.Min(region.xMax, sx), yMax = Mathf.Min(region.yMax, sy);
            if (xMax <= xMin || yMax <= yMin) return;

            float[,] block = terrainData.GetHeights(xMin, yMin, xMax - xMin, yMax - yMin);
            int corrected = 0;
            bool changedAny = false;
            for (int y = yMin; y < yMax; y++)
            {
                for (int x = xMin; x < xMax; x++)
                {
                    int k = y * sx + x;
                    float sculpted = block[y - yMin, x - xMin] * sizeY;
                    float kept = TerrainSculptRules.Apply(k, current[k], sculpted, frame, data.Settings, ProtectMargin);
                    if (Mathf.Abs(kept - sculpted) > 1e-4f) corrected++;
                    if (Mathf.Abs(kept - current[k]) > 1e-6f) changedAny = true;
                    current[k] = kept;
                    block[y - yMin, x - xMin] = Mathf.Clamp01(kept / sizeY);
                }
            }

            if (corrected > 0)
            {
                applying = true;
                try { terrainData.SetHeights(xMin, yMin, block); }
                finally { applying = false; }
            }
            LastCorrected = corrected;
            if (changedAny) HasChanges = true;
        }

        private void WriteWorkbench(float[] heights)
        {
            int sx = data.SamplesX, sy = data.SamplesY;
            float[,] all = new float[resolution, resolution];
            for (int y = 0; y < resolution; y++)
            {
                for (int x = 0; x < resolution; x++)
                {
                    // Padding repeats the border, so it has no cliff.
                    int k = Mathf.Min(y, sy - 1) * sx + Mathf.Min(x, sx - 1);
                    all[y, x] = Mathf.Clamp01(heights[k] / sizeY);
                }
            }
            applying = true;
            try { terrainData.SetHeights(0, 0, all); }
            finally { applying = false; }
        }

        private float[] ReadWorkbench()
        {
            int sx = data.SamplesX, sy = data.SamplesY;
            float[,] block = terrainData.GetHeights(0, 0, sx, sy);
            float[] result = new float[sx * sy];
            for (int y = 0; y < sy; y++)
            {
                for (int x = 0; x < sx; x++) result[y * sx + x] = block[y, x] * sizeY;
            }
            return result;
        }

        /// Terrain layers as role colors: rail corridor, protected margin,
        /// free landscape (the same weight the sculpt rules use).
        private void PaintRoles()
        {
            TerrainLayer[] layers =
            {
                CreateLayer(CorridorColor, "Schienenkorridor"),
                CreateLayer(MarginColor, "Schutzbereich"),
                CreateLayer(LandscapeColor, "Landschaft")
            };
            terrainData.terrainLayers = layers;
            int res = Mathf.Clamp(resolution - 1, 16, 4096);
            terrainData.alphamapResolution = res;

            int sx = data.SamplesX, sy = data.SamplesY;
            float[,,] alpha = new float[res, res, 3];
            float scale = (resolution - 1f) / (res - 1f);
            for (int y = 0; y < res; y++)
            {
                for (int x = 0; x < res; x++)
                {
                    int vx = Mathf.RoundToInt(x * scale), vy = Mathf.RoundToInt(y * scale);
                    if (vx >= sx || vy >= sy) { alpha[y, x, 2] = 1f; continue; }
                    int k = vy * sx + vx;
                    if (frame.Pinned[k]) { alpha[y, x, 0] = 1f; continue; }
                    float open = BaseTerrainGenerator.Openness(frame.RailDistance[k], data.Settings);
                    alpha[y, x, 1] = 1f - open;
                    alpha[y, x, 2] = open;
                }
            }
            terrainData.SetAlphamaps(0, 0, alpha);
        }

        private TerrainLayer CreateLayer(Color color, string name)
        {
            Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave, name = name };
            texture.SetPixel(0, 0, color);
            texture.Apply();
            TerrainLayer layer = new TerrainLayer { hideFlags = HideFlags.DontSave, name = name, diffuseTexture = texture, tileSize = Vector2.one };
            owned.Add(texture);
            owned.Add(layer);
            return layer;
        }

        /// Everything beyond the level is padding of the square heightmap:
        /// a hole, so only the level itself shows.
        private void CutPadding()
        {
            int quads = resolution - 1;
            int sx = data.SamplesX, sy = data.SamplesY;
            bool[,] solid = new bool[quads, quads];
            for (int y = 0; y < quads; y++)
            {
                for (int x = 0; x < quads; x++) solid[y, x] = x < sx - 1 && y < sy - 1;
            }
            terrainData.SetHoles(0, 0, solid);
        }
    }
}
