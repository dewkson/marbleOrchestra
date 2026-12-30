using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Knobs of the base terrain (see BaseTerrainGenerator) and of the
    /// sculpting rules. Lengths in CELLS unless noted, heights in world
    /// units (spawner-local Y). Editor labels/tooltips are German (the
    /// Terrain tab shows them, see TerrainAuthoringPanel.Labels).
    /// </summary>
    [System.Serializable]
    public class BaseTerrainSettings
    {
        [Tooltip("Wie viele Höhenpunkte es pro Feldkante gibt. Mehr Punkte = feinere Details beim Modellieren, aber mehr Daten. 16 ist ein guter Wert. Eine Änderung wirkt erst nach „Basis-Terrain neu erzeugen“.")]
        [Range(4, 32)] public int stepsPerCell = 16;

        [Header("Schiene")]
        [Tooltip("Breite des flachen Streifens links und rechts der Rille (Welteinheiten, 1 Feld = 1,2). Rille + Schultern bilden den festen Schienenkorridor: Er liegt immer exakt auf Schienenhöhe und lässt sich nicht modellieren. Der Rest eines Schienenfelds ist normale Landschaft.")]
        [Range(0f, 0.5f)] public float railShoulderWidth = 0.08f;
        [Tooltip("Material, mit dem die Rille gefüllt wird (z. B. Stein). Leer = normales Rillenmaterial des Levels. Ein Rillenmaterial, das pro Feld in den Block Settings gesetzt ist, hat Vorrang.")]
        public Material grooveMaterial;

        [Header("Übergang zur Landschaft")]
        [Tooltip("Abstand neben dem Schienenkorridor (in Feldern, 0,15 = 15 % einer Feldbreite), in dem das Gelände noch genau auf Schienenhöhe bleibt. Erst danach beginnt der Übergang. Beim Modellieren wirken die Pinsel hier nicht (wenn „Übergang schützen“ an ist).")]
        [Range(0f, 1f)] public float protectionMargin = 0.15f;
        [Tooltip("Wie weit (in Feldern) das Gelände braucht, um von der Schienenhöhe in die freie Landschaft überzugehen. Klein = steile Böschung direkt neben der Bahn, groß = sanfter, weiter Übergang. Beim Modellieren werden die Pinsel in diesem Bereich zur Bahn hin allmählich schwächer.")]
        [Range(0.05f, 3f)] public float blendDistance = 1f;

        [Header("Landschaft")]
        [Tooltip("Wie viel höher (+) oder tiefer (−) die freie Landschaft gegenüber der Bahn liegt (Welteinheiten). Negativ: Die Bahn läuft auf einem Damm. Positiv: Die Bahn läuft in einer Senke.")]
        public float landscapeOffset = -0.1f;
        [Tooltip("Wie hoch zufällige Hügel und wie tief Mulden in der freien Landschaft werden (Welteinheiten). 0 = ganz glatt.")]
        [Min(0f)] public float noiseAmplitude = 0.15f;
        [Tooltip("Wie dicht die Hügel liegen (Hügelwellen pro Feld). Klein = wenige große Hügel, groß = viele kleine.")]
        [Min(0.01f)] public float noiseFrequency = 0.35f;
        [Tooltip("Startwert für die Hügelverteilung. Gleicher Wert = exakt dasselbe Gelände, anderer Wert = andere Hügel.")]
        public int seed = 1;

        [Header("Höhenbereich")]
        [Tooltip("Tiefster erlaubter Geländepunkt (Welteinheiten). Die Blöcke stehen auf einem gemeinsamen Boden bei 0. Gilt auch beim Modellieren.")]
        public float minHeight = 0.02f;
        [Tooltip("Höchster erlaubter Geländepunkt (Welteinheiten). Gilt auch beim Modellieren.")]
        public float maxHeight = 4f;

        public int Steps => Mathf.Clamp(stepsPerCell, 4, 32);
    }

    /// <summary>
    /// The authored landscape of one level (ticket 0085, terrain-first
    /// workflow): one continuous heightmap over the whole grid, generated
    /// from the track (BaseTerrainGenerator), refined by hand later, and
    /// only at the very end cut into terrain blocks. A separate asset,
    /// referenced from LevelData.TerrainAuthoring, so the level asset stays
    /// small and the terrain can be reset or swapped on its own.
    ///
    /// The lattice: StepsPerCell steps per cell, (cells * steps + 1) samples
    /// per axis, row by row from the bottom. Neighbouring cells SHARE their
    /// edge samples - one value per point, so there is nothing that could
    /// disagree at a seam. Sample (vx, vy) sits at spawner-local X/Z
    /// ((vx / steps - 0.5) * cellSize, (vy / steps - 0.5) * cellSize) - cell
    /// (x, y) is centered at (x, y) * cellSize like PathGrid.CellToLocalPosition,
    /// the same layout SeamlessTerrain uses. Heights are absolute
    /// spawner-local Y.
    ///
    /// The track is never stored here: it stays defined by the level's
    /// pipes and the track system (TrackLayout). TrackFingerprint only
    /// remembers which track the terrain was generated for, so the editor
    /// can warn when it changed.
    /// </summary>
    [CreateAssetMenu(menuName = "MarbleOrchestra/Terrain Authoring Data", fileName = "TerrainAuthoring")]
    public class TerrainAuthoringData : ScriptableObject
    {
        [SerializeField] private BaseTerrainSettings settings = new BaseTerrainSettings();
        [SerializeField, HideInInspector] private int cellsX;
        [SerializeField, HideInInspector] private int cellsY;
        [SerializeField, HideInInspector] private int stepsPerCell;
        [SerializeField, HideInInspector] private float cellSize;
        [SerializeField, HideInInspector] private string trackFingerprint;
        [SerializeField, HideInInspector] private float[] heights = new float[0];
        [SerializeField, HideInInspector] private TerrainFeatureLayer features = new TerrainFeatureLayer(); // ticket 0090: trees, rocks, ... - a separate layer, untouched by (re)generating or sculpting the heights

        public BaseTerrainSettings Settings => settings ?? (settings = new BaseTerrainSettings());
        public int CellsX => cellsX;
        public int CellsY => cellsY;
        public int StepsPerCell => stepsPerCell;
        public float CellSize => cellSize;
        public string TrackFingerprint => trackFingerprint;
        public int SamplesX => cellsX * stepsPerCell + 1;
        public int SamplesY => cellsY * stepsPerCell + 1;
        public float[] Heights => heights;

        /// The placed features of this landscape (ticket 0090). Kept when
        /// the base terrain is regenerated or sculpted - they follow the
        /// new surface when drawn.
        public TerrainFeatureLayer Features => features ?? (features = new TerrainFeatureLayer());

        public bool HasTerrain => stepsPerCell > 0 && heights != null && heights.Length == SamplesX * SamplesY && heights.Length > 1;

        /// Generated for a grid of this size.
        public bool Matches(int width, int height) => HasTerrain && cellsX == width && cellsY == height;

        public int SampleIndex(int vx, int vy) => vy * SamplesX + vx;
        public float GetHeight(int vx, int vy) => heights[SampleIndex(vx, vy)];

        /// Spawner-local X/Z of a sample point.
        public Vector2 SamplePosition(int vx, int vy) =>
            new Vector2((vx / (float)stepsPerCell - 0.5f) * cellSize, (vy / (float)stepsPerCell - 0.5f) * cellSize);

        /// Terrain height (spawner-local Y) at a spawner-local X/Z point -
        /// bilinear between the four surrounding samples, clamped to the
        /// terrain's border. Exact at the samples themselves.
        public float SampleHeight(Vector2 position) =>
            HasTerrain ? TerrainLattice.Sample(heights, SamplesX, SamplesY, stepsPerCell, cellSize, position) : 0f;

        /// Surface normal (spawner-local) at a spawner-local X/Z point, from
        /// the height differences one sample spacing around it.
        public Vector3 SampleNormal(Vector2 position)
        {
            if (!HasTerrain) return Vector3.up;
            float d = cellSize / stepsPerCell;
            float dx = SampleHeight(position + new Vector2(d, 0f)) - SampleHeight(position - new Vector2(d, 0f));
            float dy = SampleHeight(position + new Vector2(0f, d)) - SampleHeight(position - new Vector2(0f, d));
            return new Vector3(-dx, 2f * d, -dy).normalized;
        }

        // --- Surface view (ticket 0090, Phase 3) ------------------------------
        //
        // The terrain as it is SHOWN: the heightmap with the beds of all
        // path features (rivers) carved in (TerrainRiverGeometry.Carve) -
        // computed, never stored, so a river stays editable and the
        // heightmap stays what was sculpted. A view is a temporary copy of
        // this asset (never saved) whose Heights are that surface, so every
        // consumer of an authored terrain (preview, grid cut, later the
        // block cut) works on it unchanged. Edits always go to the asset
        // itself, never to a view.

        [System.NonSerialized] private float[] baseHeights; // view only: the uncarved heightmap
        [System.NonSerialized] private float[] waterMask;   // view only: 1 where a sample lies under water

        public bool IsSurfaceView => baseHeights != null;

        /// The heightmap without river beds (= Heights for the asset itself).
        public float[] BaseHeights => baseHeights ?? heights;

        /// Uncarved terrain height - what water levels are measured against.
        public float SampleBaseHeight(Vector2 position) =>
            HasTerrain ? TerrainLattice.Sample(BaseHeights, SamplesX, SamplesY, stepsPerCell, cellSize, position) : 0f;

        /// How much of `position` lies under water (0..1, bilinear) - 0 on
        /// the asset itself, which has no beds.
        public float SampleWater(Vector2 position) =>
            HasTerrain && waterMask != null ? TerrainLattice.Sample(waterMask, SamplesX, SamplesY, stepsPerCell, cellSize, position) : 0f;

        public float WaterAt(int k) => waterMask != null && k >= 0 && k < waterMask.Length ? waterMask[k] : 0f;

        /// A temporary copy (HideAndDontSave - destroy it when done) whose
        /// Heights are the shown surface. `corridor` = the track's rail
        /// corridor, which beds never touch (null = none known).
        public TerrainAuthoringData CreateSurfaceView(TerrainFeatureCorridor corridor)
        {
            TerrainAuthoringData view = CreateInstance<TerrainAuthoringData>();
            view.hideFlags = HideFlags.HideAndDontSave;
            view.name = name + " (Oberfläche)";
            view.settings = Settings;
            view.features = Features;
            view.cellsX = cellsX;
            view.cellsY = cellsY;
            view.stepsPerCell = stepsPerCell;
            view.cellSize = cellSize;
            view.trackFingerprint = trackFingerprint;
            view.baseHeights = heights ?? new float[0];
            view.heights = (float[])view.baseHeights.Clone();
            view.waterMask = new float[view.heights.Length];
            if (HasTerrain)
                TerrainRiverGeometry.Carve(view.heights, view.baseHeights, view.waterMask, SamplesX, SamplesY, stepsPerCell, cellSize,
                    Features.Paths, corridor, Settings.minHeight);
            return view;
        }

        public void Assign(int width, int height, int steps, float newCellSize, float[] newHeights, string fingerprint)
        {
            cellsX = width;
            cellsY = height;
            stepsPerCell = steps;
            cellSize = newCellSize;
            heights = newHeights;
            trackFingerprint = fingerprint;
        }

        /// A short hash of the heights and lattice - terrain blocks cut from
        /// this terrain remember it (TerrainPuzzleData.AuthoredSource), so the
        /// editor can tell when the terrain was changed since cutting.
        public string ComputeHeightsHash()
        {
            unchecked
            {
                uint hash = 2166136261;
                void Mix(int value) { for (int b = 0; b < 4; b++) { hash ^= (byte)(value >> (8 * b)); hash *= 16777619; } }
                Mix(cellsX); Mix(cellsY); Mix(stepsPerCell); Mix(System.BitConverter.SingleToInt32Bits(cellSize));
                if (heights != null) foreach (float h in heights) Mix(System.BitConverter.SingleToInt32Bits(h));
                return hash.ToString("x8");
            }
        }

        /// New heights on the same lattice (sculpting) - size and track
        /// fingerprint stay.
        public void SetHeights(float[] newHeights)
        {
            if (newHeights == null || newHeights.Length != SamplesX * SamplesY) throw new System.ArgumentException("Heights do not match the terrain's lattice.");
            heights = newHeights;
        }

        /// Removes the heights; the features stay (TerrainFeatureLayer.Clear
        /// removes those).
        // Keeps feature ids unique after manual edits of the asset (see TerrainFeatureLayer.Repair).
        private void OnValidate() => Features.Repair();

        public void Clear()
        {
            cellsX = cellsY = stepsPerCell = 0;
            heights = new float[0];
            trackFingerprint = null;
        }
    }
}
