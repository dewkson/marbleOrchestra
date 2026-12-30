using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// What a terrain block carries along when it is moved (see
    /// TerrainBlockData.Kind).
    /// </summary>
    public enum TerrainBlockKind
    {
        Card,      // holds a pipe card - movable unless the pipe is locked
        EmptyCard, // Card Swap's empty card: no pipe, only terrain - movable
        Fixed      // a blocked cell's terrain - never moves
    }

    /// <summary>
    /// The terrain along one side of a block (see TerrainBlockData.
    /// GetEdgeProfile): its height samples and features in a canonical
    /// order - left to right for the Up/Down sides, bottom to top for
    /// Left/Right - so sample k of one block's Right edge lies exactly
    /// against sample k of its right neighbour's Left edge. Heights are
    /// RELATIVE to the block's own reference height; the absolute height
    /// depends on where the block is placed (see
    /// TerrainCompatibilityValidator). TrackHeight is the groove floor at
    /// this side, relative too - NaN if the block has no opening here.
    /// </summary>
    public readonly struct TerrainEdgeProfile
    {
        public readonly Direction Side;
        public readonly float[] Heights;
        public readonly TerrainFeature[] Features;
        public readonly float TrackHeight;

        public TerrainEdgeProfile(Direction side, float[] heights, TerrainFeature[] features, float trackHeight)
        {
            Side = side;
            Heights = heights;
            Features = features;
            TrackHeight = trackHeight;
        }

        public bool HasTrack => !float.IsNaN(TrackHeight);
    }

    /// <summary>
    /// One square piece of the terrain puzzle's continuous landscape (see
    /// TerrainBlockGenerator): its unique id, the cell it was cut from
    /// (the reference solution), the pipe card it carries and its own,
    /// fixed terrain - a (Resolution x Resolution) heightmap plus one
    /// feature per sample. Neighbouring blocks share their edge samples in
    /// the original arrangement, so placed back there they join without
    /// a seam.
    ///
    /// Heights are stored RELATIVE to ReferenceHeight - the groove floor
    /// where the marble enters this block in the original solution (or
    /// the terrain at the block's center for a block without a track). The
    /// block's absolute height is not part of the block: it follows from
    /// the track chain wherever the block is placed (see
    /// TerrainCompatibilityValidator.Evaluate), which is what lets two
    /// blocks with the same relative drop fill the same functional role.
    ///
    /// The track part is one relative groove height per opening side
    /// (TrackSideHeight) - entering through side A and leaving through
    /// side B drops the marble by TrackSideHeight(A) - TrackSideHeight(B).
    /// A marble can't roll uphill, so a block with a drop only works in
    /// one direction.
    ///
    /// Pipe connections/role/lock are copied from the PipeDefinition at
    /// generation time, so validation never depends on the asset (the
    /// reference is kept to stay in sync with LevelData's pipe layer).
    /// </summary>
    [System.Serializable]
    public class TerrainBlockData
    {
        [SerializeField] private int blockId;
        [SerializeField] private Vector2Int originalCell;
        [SerializeField] private TerrainBlockKind kind;
        [SerializeField] private PipeDefinition pipe;
        [SerializeField] private Direction connections;
        [SerializeField] private PipeRole role;
        [SerializeField] private bool locked;
        [SerializeField] private int resolution;
        [SerializeField] private float referenceHeight;
        [SerializeField] private float[] heights;
        [SerializeField] private TerrainFeature[] features;
        [SerializeField] private float[] trackSideHeights = { float.NaN, float.NaN, float.NaN, float.NaN }; // indexed like DirectionExtensions.All (Up, Right, Down, Left)
        [SerializeField] private bool onOriginalPath;
        [SerializeField] private Direction originalEntrySide; // side the marble entered through in the original solution - None at Start / off the path
        [SerializeField] private Direction originalExitSide;  // side it left through - None at Goal / off the path
        [SerializeField] private int dropSteps;               // generated drop in TerrainGenerationSettings.heightStep units (0 = flat)
        [SerializeField] private TerrainFeatureFlags featureFlags;
        [SerializeField] private TerrainBlockFeatures featureSnapshot = new TerrainBlockFeatures();

        public int BlockId => blockId;
        public Vector2Int OriginalCell => originalCell;
        public TerrainBlockKind Kind => kind;
        public PipeDefinition Pipe => pipe;
        public Direction Connections => connections;
        public PipeRole Role => role;
        /// Never moves: a blocked cell's terrain or a locked pipe card.
        public bool IsFixed => kind == TerrainBlockKind.Fixed || locked;
        public int Resolution => resolution;
        public float ReferenceHeight => referenceHeight;
        public bool OnOriginalPath => onOriginalPath;
        public Direction OriginalEntrySide => originalEntrySide;
        public Direction OriginalExitSide => originalExitSide;
        public int DropSteps => dropSteps;
        public TerrainFeatureFlags FeatureFlags => featureFlags;
        public bool HasTrack => connections != Direction.None;

        /// The trees, rocks and river pieces this block carries (ticket 0090,
        /// Phase 4) - copied from the authored terrain's feature layer when it
        /// was cut, drawn wherever the block lies. Empty for blocks cut before
        /// Phase 4 or from the old random generator.
        public TerrainBlockFeatures FeatureSnapshot => featureSnapshot ?? (featureSnapshot = new TerrainBlockFeatures());

        public TerrainBlockData(int blockId, Vector2Int originalCell, TerrainBlockKind kind, PipeDefinition pipe,
            Direction connections, PipeRole role, bool locked, int resolution)
        {
            this.blockId = blockId;
            this.originalCell = originalCell;
            this.kind = kind;
            this.pipe = pipe;
            this.connections = connections;
            this.role = role;
            this.locked = locked;
            this.resolution = resolution;
            heights = new float[resolution * resolution];
            features = new TerrainFeature[resolution * resolution];
        }

        public static int SideIndex(Direction side)
        {
            switch (side)
            {
                case Direction.Up: return 0;
                case Direction.Right: return 1;
                case Direction.Down: return 2;
                case Direction.Left: return 3;
                default: return -1;
            }
        }

        /// Relative height at sample (i, j): i runs along +x (left to
        /// right), j along +y (bottom to top, i.e. grid Up).
        public float GetHeight(int i, int j) => heights[j * resolution + i];
        public TerrainFeature GetFeature(int i, int j) => features[j * resolution + i];

        /// Groove floor at this opening side, relative to ReferenceHeight -
        /// NaN if the block has no opening there.
        public float TrackSideHeight(Direction side)
        {
            int index = SideIndex(side);
            if (index < 0 || (connections & side) == 0 || trackSideHeights == null || index >= trackSideHeights.Length) return float.NaN;
            return trackSideHeights[index];
        }

        /// How much the groove rises from entrySide to exitSide - negative
        /// means downhill. False if the block has no opening on either side.
        public bool TryGetTrackDelta(Direction entrySide, Direction exitSide, out float delta)
        {
            float entry = TrackSideHeight(entrySide);
            float exit = TrackSideHeight(exitSide);
            delta = exit - entry;
            return !float.IsNaN(entry) && !float.IsNaN(exit);
        }

        public TerrainEdgeProfile GetEdgeProfile(Direction side)
        {
            int n = resolution;
            float[] edgeHeights = new float[n];
            TerrainFeature[] edgeFeatures = new TerrainFeature[n];

            for (int k = 0; k < n; k++)
            {
                int i, j;
                switch (side)
                {
                    case Direction.Up: i = k; j = n - 1; break;
                    case Direction.Down: i = k; j = 0; break;
                    case Direction.Right: i = n - 1; j = k; break;
                    default: i = 0; j = k; break; // Left
                }
                edgeHeights[k] = GetHeight(i, j);
                edgeFeatures[k] = GetFeature(i, j);
            }

            return new TerrainEdgeProfile(side, edgeHeights, edgeFeatures, TrackSideHeight(side));
        }

        // --- Written only by TerrainBlockGenerator while cutting the block. ---

        internal void SetTerrain(float reference, float[] relativeHeights, TerrainFeature[] sampleFeatures)
        {
            referenceHeight = reference;
            heights = relativeHeights;
            features = sampleFeatures;
            featureFlags = TerrainFeatureFlags.None;
            foreach (TerrainFeature feature in sampleFeatures) featureFlags |= feature.ToFlag();
        }

        internal void SetFeatureSnapshot(TerrainBlockFeatures snapshot) => featureSnapshot = snapshot;

        internal void SetTrack(float[] sideHeights, bool onPath, Direction entrySide, Direction exitSide, int drop)
        {
            trackSideHeights = sideHeights;
            onOriginalPath = onPath;
            originalEntrySide = entrySide;
            originalExitSide = exitSide;
            dropSteps = drop;
        }
    }
}
