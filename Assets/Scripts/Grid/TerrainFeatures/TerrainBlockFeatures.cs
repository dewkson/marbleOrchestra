using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The part of one river inside one terrain block (ticket 0090, Phase
    /// 4) - the block's own copy of a TerrainFeatureSegment plus the water
    /// geometry it needs to be drawn wherever the block lies:
    /// - Identity: FeatureId (the river), Order (0 at the source), the
    ///   entry and exit side (None = source/mouth inside the cell).
    /// - Course: points and flow directions RELATIVE to the cell's center,
    ///   the distance along the whole river (UV, flowing shaders), dry
    ///   points (under the track - no water drawn there).
    /// - Levels: the water level at each point RELATIVE to the block's
    ///   ReferenceHeight, in the same convention as the block's heights
    ///   (groove floor) - so the water rises and falls with the block just
    ///   like its terrain does.
    /// Consecutive pieces of a river share their crossing point exactly, so
    /// in the original arrangement the water is one continuous ribbon.
    /// </summary>
    [Serializable]
    public sealed class TerrainBlockRiverPiece
    {
        [SerializeField] private int featureId;
        [SerializeField] private TerrainFeatureDefinition definition;
        [SerializeField] private string featureTypeId;
        [SerializeField] private int order;
        [SerializeField] private Direction entrySide;
        [SerializeField] private Direction exitSide;
        [SerializeField] private float width;
        [SerializeField] private List<Vector2> points = new List<Vector2>();
        [SerializeField] private List<Vector2> tangents = new List<Vector2>();
        [SerializeField] private List<float> levels = new List<float>();
        [SerializeField] private List<float> distances = new List<float>();
        [SerializeField] private List<bool> dry = new List<bool>();

        public int FeatureId => featureId;
        public TerrainFeatureDefinition Definition => definition;
        public string FeatureTypeId => definition != null ? definition.FeatureTypeId : featureTypeId;
        public int Order => order;
        public Direction EntrySide => entrySide;
        public Direction ExitSide => exitSide;
        public float Width => width;
        public IReadOnlyList<Vector2> Points => points;
        public IReadOnlyList<Vector2> Tangents => tangents;
        public IReadOnlyList<float> Levels => levels;
        public IReadOnlyList<float> Distances => distances;
        public IReadOnlyList<bool> Dry => dry;
        public int PointCount => points.Count;

        public TerrainBlockRiverPiece() { } // serialization

        internal TerrainBlockRiverPiece(TerrainPathFeature path, TerrainFeatureSegment segment)
        {
            featureId = path.Id;
            definition = path.Definition;
            featureTypeId = path.FeatureTypeId;
            order = segment.order;
            entrySide = segment.entrySide;
            exitSide = segment.exitSide;
            width = path.Width;
        }

        internal void Add(Vector2 local, Vector2 tangent, float level, float distance, bool isDry)
        {
            points.Add(local);
            tangents.Add(tangent);
            levels.Add(level);
            distances.Add(distance);
            dry.Add(isDry);
        }
    }

    /// <summary>
    /// Everything of the feature layer one terrain block carries (ticket
    /// 0090, Phase 4): a snapshot taken when the authored terrain is cut
    /// (TerrainBlockFeatureCutter), stored in the block, so it travels with
    /// the block's card and needs neither the authored terrain nor its
    /// feature layer any more. Changing the features afterwards changes
    /// nothing here until the terrain is cut again (TerrainPuzzleData.
    /// FeaturesMatch tells the editor).
    ///
    /// The local instances are copies with their id, OriginalCell and
    /// position relative to the cell's center untouched - where they are
    /// drawn follows from where their block lies (PlacedFeatureSurface).
    /// CellSize is the authored cell size the positions are measured in.
    /// </summary>
    [Serializable]
    public sealed class TerrainBlockFeatures
    {
        [SerializeField] private float cellSize;
        [SerializeField] private List<TerrainFeatureInstance> instances = new List<TerrainFeatureInstance>();
        [SerializeField] private List<TerrainBlockRiverPiece> rivers = new List<TerrainBlockRiverPiece>();

        public float CellSize => cellSize;
        public IReadOnlyList<TerrainFeatureInstance> Instances => instances ?? (instances = new List<TerrainFeatureInstance>());
        public IReadOnlyList<TerrainBlockRiverPiece> Rivers => rivers ?? (rivers = new List<TerrainBlockRiverPiece>());
        public bool IsEmpty => Instances.Count == 0 && Rivers.Count == 0;

        public TerrainBlockFeatures() { } // serialization

        public TerrainBlockFeatures(float cellSize)
        {
            this.cellSize = cellSize;
        }

        internal void AddInstance(TerrainFeatureInstance instance) => (instances ?? (instances = new List<TerrainFeatureInstance>())).Add(instance);
        internal void AddRiver(TerrainBlockRiverPiece piece) => (rivers ?? (rivers = new List<TerrainBlockRiverPiece>())).Add(piece);
    }

    /// <summary>
    /// The features of a cell that got no terrain block when the authored
    /// terrain was cut - a 15-Puzzle's free slot (ticket 0090, Phase 4).
    /// They behave like the terrain there: while the cell is empty the game
    /// shows the authored landscape of that cell and these features on it;
    /// once a card slides in, the cell shows that card's block and its
    /// features. Water levels are relative to 0 (no block reference), in the
    /// blocks' groove-floor convention.
    /// </summary>
    [Serializable]
    public sealed class TerrainSlotFeatures
    {
        [SerializeField] private Vector2Int cell;
        [SerializeField] private TerrainBlockFeatures features = new TerrainBlockFeatures();

        public Vector2Int Cell => cell;
        public TerrainBlockFeatures Features => features ?? (features = new TerrainBlockFeatures());

        public TerrainSlotFeatures() { } // serialization

        public TerrainSlotFeatures(Vector2Int cell, TerrainBlockFeatures features)
        {
            this.cell = cell;
            this.features = features;
        }
    }

    /// <summary>
    /// Takes the feature snapshot of every block while the authored terrain
    /// is cut (AuthoredTerrainSlicer, ticket 0090 Phase 4): each local
    /// instance is copied into the block of its OriginalCell; each river is
    /// segmented at the cell borders (TerrainPathSegmentation) and every
    /// segment becomes a TerrainBlockRiverPiece of its cell's block, with
    /// the water levels converted into the block's relative heights.
    /// Features of cells without a block (15-Puzzle free slots) go to
    /// `slots` instead. Instances and river parts outside the grid are left
    /// out.
    /// </summary>
    public static class TerrainBlockFeatureCutter
    {
        /// `data`: the authored terrain (its feature layer). `surface`: the
        /// surface the blocks were cut from (with rivers: data.
        /// CreateSurfaceView) - the water levels follow its uncarved ground,
        /// exactly as the editor draws them. `corridor`: no water under the
        /// track. `grooveRadius`: the blocks' heights are groove-floor
        /// heights (see AuthoredTerrainSlicer).
        public static void Attach(IReadOnlyList<TerrainBlockData> blocks, TerrainAuthoringData data, TerrainAuthoringData surface,
            TerrainFeatureCorridor corridor, float grooveRadius, List<TerrainSlotFeatures> slots = null)
        {
            if (blocks == null || data == null) return;
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            Dictionary<Vector2Int, TerrainBlockData> byCell = new Dictionary<Vector2Int, TerrainBlockData>();
            Dictionary<Vector2Int, TerrainBlockFeatures> snapshots = new Dictionary<Vector2Int, TerrainBlockFeatures>();
            foreach (TerrainBlockData block in blocks)
            {
                if (block == null) continue;
                byCell[block.OriginalCell] = block;
                TerrainBlockFeatures snapshot = new TerrainBlockFeatures(data.CellSize);
                snapshots[block.OriginalCell] = snapshot;
                block.SetFeatureSnapshot(snapshot);
            }

            // A cell without a block: its own snapshot, kept as a free slot's.
            Dictionary<Vector2Int, TerrainBlockFeatures> slotSnapshots = new Dictionary<Vector2Int, TerrainBlockFeatures>();
            TerrainBlockFeatures SnapshotOf(Vector2Int cell)
            {
                if (snapshots.TryGetValue(cell, out TerrainBlockFeatures found)) return found;
                if (slots == null || !space.InBounds(cell)) return null;
                if (!slotSnapshots.TryGetValue(cell, out found))
                {
                    found = new TerrainBlockFeatures(data.CellSize);
                    slotSnapshots[cell] = found;
                    slots.Add(new TerrainSlotFeatures(cell, found));
                }
                return found;
            }

            foreach (TerrainFeatureInstance instance in data.Features.Instances)
            {
                TerrainBlockFeatures snapshot = instance != null ? SnapshotOf(instance.OriginalCell) : null;
                snapshot?.AddInstance(instance.Clone());
            }

            if (surface == null) surface = data;
            float spacing = TerrainRiverGeometry.CourseSpacing(data.CellSize, data.StepsPerCell);
            foreach (TerrainPathFeature path in data.Features.Paths)
            {
                if (path == null || !path.IsComplete) continue;
                TerrainPathCourse course = TerrainPathCourse.Build(path.Points, spacing);
                if (course.Count < 2) continue;
                float[] levels = TerrainRiverGeometry.RiverLevels(path, course, surface.SampleBaseHeight, data.Settings.minHeight);

                foreach (TerrainFeatureSegment segment in TerrainPathSegmentation.Compute(path, space, course, levels))
                {
                    TerrainBlockFeatures snapshot = SnapshotOf(segment.originalCell);
                    if (snapshot == null) continue;
                    float reference = byCell.TryGetValue(segment.originalCell, out TerrainBlockData block) ? block.ReferenceHeight : 0f;
                    TerrainBlockRiverPiece piece = Cut(path, segment, course, levels, space, corridor, reference + grooveRadius);
                    if (piece.PointCount >= 2) snapshot.AddRiver(piece);
                }
            }
        }

        /// The course between the segment's start and end distance: its exact
        /// entry point, every course point strictly inside, its exact exit
        /// point - relative to the cell's center and to `levelBase`.
        private static TerrainBlockRiverPiece Cut(TerrainPathFeature path, TerrainFeatureSegment segment, TerrainPathCourse course, float[] levels,
            TerrainFeatureSpace space, TerrainFeatureCorridor corridor, float levelBase)
        {
            TerrainBlockRiverPiece piece = new TerrainBlockRiverPiece(path, segment);
            Vector2 center = space.CellCenter(segment.originalCell);
            float halfWidth = 0.5f * path.Width;
            const float Eps = 1e-5f;

            void Add(Vector2 point, Vector2 tangent, float level, float distance) =>
                piece.Add(point - center, tangent, level - levelBase, distance, corridor != null && corridor.Touches(point, halfWidth));

            Sample(course, levels, segment.startDistance, out Vector2 p, out Vector2 t, out float l);
            Add(p, t, l, segment.startDistance);
            for (int i = 0; i < course.Count; i++)
            {
                float d = course.Distances[i];
                if (d <= segment.startDistance + Eps || d >= segment.endDistance - Eps) continue;
                Add(course.Points[i], course.Tangents[i], levels[i], d);
            }
            Sample(course, levels, segment.endDistance, out p, out t, out l);
            Add(p, t, l, segment.endDistance);
            return piece;
        }

        /// Point, direction and level at a distance along the course.
        private static void Sample(TerrainPathCourse course, float[] levels, float distance, out Vector2 point, out Vector2 tangent, out float level)
        {
            int last = course.Count - 1;
            int i = 0;
            while (i < last - 1 && course.Distances[i + 1] < distance) i++;
            float span = course.Distances[i + 1] - course.Distances[i];
            float t = span > 1e-9f ? Mathf.Clamp01((distance - course.Distances[i]) / span) : 0f;
            point = Vector2.Lerp(course.Points[i], course.Points[i + 1], t);
            Vector2 direction = Vector2.Lerp(course.Tangents[i], course.Tangents[i + 1], t);
            tangent = direction.sqrMagnitude > 1e-12f ? direction.normalized : course.Tangents[i];
            level = Mathf.Lerp(levels[i], levels[i + 1], t);
        }
    }
}
