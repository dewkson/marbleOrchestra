using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Spawns one TrackBlock instance per cell of every currently completed
    /// Start-to-Goal track, instead of the old single continuous ribbon
    /// mesh (see 0013/0017) - each block is a separate, self-contained
    /// GameObject (Instantiate from trackBlockPrefab, a new, deliberate
    /// departure from this codebase's otherwise 100% procedural convention
    /// - see PipeDefinition.cs's comment on staying prefab-free for DATA;
    /// this is about the visual/mesh shell instead). Diffs per track (by
    /// its Start cell) against the previous frame's paths so an unrelated
    /// pipe swap on one track doesn't tear down and rebuild every other
    /// track's blocks.
    /// Each straight-through block's Yaw faces the direction of its own
    /// outgoing path segment (incoming for the very last/Goal block, which
    /// has no outgoing one) - always an exact grid step, so always a
    /// multiple of 90° (see 0019). A Normal block whose path actually turns
    /// 90° instead gets Yaw 0 and a curved groove built directly in
    /// grid-axis-aligned local coordinates (see TrackBlock.SetCurve/0040) -
    /// Start/Goal/Trigger blocks never turn (see the isTurn check in
    /// BuildTrack).
    /// Height chaining (see 0039): each block gets a BlockType (Start/Goal/
    /// Normal/Trigger - see ComputeBlockType) derived from its position in
    /// the path and its CellContentDefinition. Start/Goal/Normal blocks
    /// ALWAYS connect at the exact same height as the previous block's own
    /// exit (no jump) - only a Trigger block (an ITriggerCellContent, e.g.
    /// SoundTriggerContent or XylophonePadContent) is allowed a deliberate
    /// FallHeight, read straight from that content, so the marble visibly
    /// falls from the previous block onto the trigger element before
    /// continuing in its OutputDirection. A straight Normal block's own
    /// Tilt is always a small constant downhill slope
    /// (normalInclinationDegrees); a turning Normal block, a Trigger block
    /// and Start/Goal stay flat (0) - a Trigger's FallHeight is a real
    /// fall in the marble's own trace (see below), so its surface no
    /// longer ramps any part of it away.
    /// Every block shares the exact same floor plane (local Y 0, seen from
    /// below) - per an earlier ticket's explicit requirement - by solving
    /// each block's own Height (body thickness) from its required top
    /// height and using that SAME value as both TrackBlock.Height and the
    /// block's own transform.position.y (see BuildTrack); only the body
    /// thickness varies from block to block, never the shared floor.
    /// Kinematic marble movement (see 0038/0041) is NOT reconstructed from
    /// this geometry any more: every block carries its own IMarbleTrace
    /// instead (see CreateTrace), covering exactly its own extent, and
    /// MarbleController just plays those back end to end, one beat each.
    /// That's what lets each block variant move the marble its own way
    /// within an otherwise strictly even musical grid - a curve hugs its
    /// real arc, a Trigger block drops the marble onto its pad, bounces it
    /// into the groove and rolls it out, Start/Goal appear/vanish at their
    /// own tunnel wall. The earlier approach (X/Z lerped between grid cell
    /// centers, Y lerped from the current block's own entry to its exit)
    /// mixed two parametrizations half a cell apart, which turned every
    /// fall into a diagonal glide across the block - see 0041.
    /// Lives on its own GameObject; grid, marbleController and
    /// trackBlockPrefab are wired in the Inspector or auto-found at Awake.
    /// Surrounding, non-rollable filler terrain (see 0047,
    /// SyncFillerBlocks) covers every OTHER grid cell - non-buildable
    /// ones (0045), simply unused ones, and anything outside every
    /// SubLevel's own Area (0046) - so the track reads as carved into a
    /// continuous landscape instead of floating over an empty plane.
    /// </summary>
    public class TrackBlockSpawner : MonoBehaviour
    {
        [SerializeField] private PathGrid grid;
        [SerializeField] private MarbleController marbleController;
        [SerializeField] private TrackBlock trackBlockPrefab;
        [SerializeField] private float grooveRadius = 0f; // <= 0: derive from the 3D marble radius; always clamped to at most half the cell size (see Awake)
        [SerializeField] private int grooveArcSegments = 8; // resolution of the semicircular U profile
        [SerializeField] private float startHeight = 1f; // world/spawner-local Y of the groove floor at Start's own entry point - the baseline the whole height chain hangs from (see 0039); only used as a fallback for a cell that belongs to no SubLevel at all - each SubLevel has its own configurable StartHeight instead (see ResolveStartHeight/0047 follow-up)
        [SerializeField] private float minBlockHeight = 0.05f; // safety floor for TrackBlock.Height, so a long chain of Trigger falls can never shrink a block to a degenerate/near-zero or negative thickness
        [SerializeField] private float flatStartHeight = 0.1f; // world/spawner-local Y every block's own top surface starts at for the 2D->3D grow transition (see 0048, simplified scope) - should roughly match the 2D PathGrid's own scene height so the 3D track visually rises from about where the flat 2D view left off
        [Tooltip("Körperdicke der flachen Kartenblöcke in der 2D-Planung (see 0077) - von oben sieht man nur die Oberseite, sie muss nur tiefer als die Rille sein.")]
        [SerializeField] private float cardBlockHeight = 0.3f;
        [SerializeField] private float growDuration = 1.1f; // seconds the grow-to-gameplay lerp takes - matches CameraModeTransition's own transitionDuration default so the height animation and the camera's 2D->isometric swing read as one synchronized moment, even though the two aren't code-coupled
        [SerializeField, Range(0f, 15f)] private float normalInclinationDegrees = 3f; // continuous downhill slope every straight Normal block's own surface has, in its travel direction - see 0039 follow-up. Curved Normal blocks stay flat (0) - a sloped curve is out of scope for now, see TrackBlock.SetCurve/0040
        [SerializeField, Range(0.05f, 0.9f)] private float triggerFallBeatFraction = 0.5f; // how much of a Trigger block's own beat the marble's fall onto its pad takes - the SAME for every Trigger block regardless of FallHeight, so all notes sound at the same phase and the music stays on the grid (see TriggerFallMarbleTrace/0038)
        [Tooltip("An: Trigger-Blöcke bekommen das abstrakte Instrument-Pad (Xylofon-Leiste, Trommel, Hi-Hat), auf das die Murmel fällt. Aus: kein Pad, die Murmel fällt direkt in die Rille - der Ton kommt im selben Beat-Moment.")]
        [SerializeField] private bool showInstrumentPads = false;
        [Tooltip("Ohne Pads: Anteil des Beats, den der Fall in die Rille dauert (= Moment des Tons). Größer = flacherer, weiterer Wurf; kleiner = steilerer Plumps. Gleich für alle Trigger-Blöcke, damit die Töne im Raster bleiben. (triggerFallBeatFraction gilt nur mit Pads.)")]
        [SerializeField, Range(0.05f, 0.9f)] private float triggerDropBeatFraction = 0.35f;
        [Tooltip("Ohne Pads: Höhe jedes Nachhüpfers relativ zum vorherigen Fall/Hüpfer (0 = kein Hüpfen). Gleiche Schwerkraft wie der Fall, die Hüpferlänge ergibt sich daraus.")]
        [SerializeField, Range(0f, 0.6f)] private float triggerBounceRestitution = 0.2f;
        [Tooltip("Ohne Pads: maximale Anzahl Nachhüpfer nach dem Aufprall in der Rille.")]
        [SerializeField, Range(0, 8)] private int triggerMaxBounces = 2;
        [SerializeField] private float triggerBounceHeight = 0.06f; // pads only (showInstrumentPads): how high the marble hops off a Trigger block's pad before dropping into the groove; 0 = no bounce, it just drops on
        [SerializeField] private Color terrainColor = new Color(0.30f, 0.45f, 0.20f); // grass/moss green - the "Default" biome's first look (see 0032)
        [SerializeField] private Color grooveColor = new Color(0.40f, 0.27f, 0.15f); // earthy brown for the rollable groove itself, distinct from the grass shoulders (see 0032)
        [SerializeField] private Color tunnelColor = new Color(0.05f, 0.05f, 0.06f); // near-black inside of the Start hole (see StartGoalDecoration)
        [Tooltip("Farbe des Rands um Start- und Zielloch (see 0078) - hell, damit er sich von oben deutlich von den Blöcken abhebt.")]
        [SerializeField] private Color startGoalAccentColor = new Color(0.95f, 0.93f, 0.88f);
        [SerializeField] private TerrainDecorationSettings terrainDecorationSettings; // moss-clump count/size/color/clustering - see TerrainDecoration.Scatter; null falls back to TerrainDecorationSettings.Default
        [SerializeField, Range(0, 20)] private int fillerSmoothingIterations = 8; // see 0047 follow-up/SmoothFillerHeights - softens sharp local steps (e.g. right beside a Trigger's own big FallHeight drop) left over from SolveFillerHeights' per-axis rules; 0 disables smoothing entirely
        [SerializeField, Range(0f, 1f)] private float fillerSmoothingStrength = 0.5f; // how far each smoothing iteration nudges a filler cell toward its neighbours' average - 0 disables smoothing, 1 snaps straight to it (can oscillate); actual track cell heights are never touched by this

        [Tooltip("Seamless Terrain (see 0088): vertices per cell edge of the continuous terrain mesh. Higher = smoother hills, more vertices.")]
        [SerializeField, Range(4, 32)] private int seamlessTerrainResolution = 16;

        public float GrooveRadius => grooveRadius;

        /// The level's 3D view is one continuous terrain instead of
        /// separate blocks (SurfaceStyle.SeamlessTerrain, see 0088).
        /// Everything this adds is gated by it - with Blocks the spawner
        /// behaves exactly as it always did.
        private bool Seamless => grid != null && grid.Level != null && grid.Level.SurfaceStyle == SurfaceStyle.SeamlessTerrain;

        private SeamlessTerrain seamlessTerrain; // child of fillerRoot, see SyncFillerBlocks

        private class TrackInstance
        {
            public IReadOnlyList<Vector2Int> Path;
            public Transform Root;
            public List<TrackBlock> Blocks;
        }

        private readonly List<TrackInstance> tracks = new List<TrackInstance>();
        private Material sharedMaterial;
        private Material sharedGrooveMaterial;
        private Material sharedTunnelMaterial;
        private Material sharedAccentMaterial; // lip around the Start/Goal hole - see 0078
        private Material sharedCheckerMaterial; // checkered Goal hole - see 0078
        private float marbleRadius;
        private readonly Dictionary<Color, Material> overrideMaterialCache = new Dictionary<Color, Material>(); // one shared Material per distinct override color (see 0050/ResolveBlockMaterial), so cells sharing the same override still batch together instead of getting one Material instance each
        private readonly Dictionary<(Material, Color), Material> tintedMaterialCache = new Dictionary<(Material, Color), Material>(); // one tinted copy per (Visuals-tab material, color) pair - see ResolveBlockMaterial/0074

        // See 0047/SyncFillerBlocks: the surrounding, non-rollable terrain
        // that fills every grid cell NOT covered by a track block.
        private readonly Dictionary<Vector2Int, float> lastTrackHeights = new Dictionary<Vector2Int, float>();
        private GameObject fillerRoot;
        private static readonly Vector2Int[] FillerAxisOffsets = { Direction.Right.ToGridOffset(), Direction.Up.ToGridOffset() };

        // See 0053/SyncPreviewBlocks: decorative (no marble, no trigger)
        // groove blocks for every pipe cell PathValidator can already
        // reach from a Start but that isn't part of a real, currently
        // playable track - either a dead-end spur off a real path or a
        // chain that hasn't reached any Goal yet. Rebuilt from scratch
        // every RebuildNow() call (no diffing, unlike SyncTracks/
        // SyncFillerBlocks - RebuildNow only ever runs once per 2D->3D
        // transition, see its own remarks, so there's no per-frame cost
        // to avoid). previewHeights is read back by SyncFillerBlocks so
        // the surrounding filler terrain still anchors to/blends with
        // these cells instead of cutting a flat notch into them.
        private GameObject previewRoot;
        private readonly Dictionary<Vector2Int, float> previewHeights = new Dictionary<Vector2Int, float>();

        private void Awake()
        {
            if (grid == null) grid = FindAnyObjectByType<PathGrid>();
            if (marbleController == null) marbleController = FindAnyObjectByType<MarbleController>();

            marbleRadius = marbleController != null ? marbleController.MarbleRadius3D : 0.1f;
            if (grooveRadius <= 0f) grooveRadius = marbleRadius * 1.15f;
            grooveRadius = Mathf.Min(grooveRadius, grid.CellSize * 0.5f); // leaves room for a non-negative shoulder, see SideWidth

            sharedMaterial = CreateMaterial(terrainColor);
            sharedGrooveMaterial = CreateMaterial(grooveColor);
            sharedTunnelMaterial = CreateMaterial(tunnelColor);
            sharedAccentMaterial = CreateMaterial(startGoalAccentColor);
            sharedCheckerMaterial = CreateMaterial(Color.white);
            sharedCheckerMaterial.mainTexture = CreateCheckerTexture();

            // Visuals-tab effects (see 0068) need a central player that
            // knows the spawned blocks - lives next to this spawner, so no
            // scene has to be set up for it.
            if (!TryGetComponent(out BlockVisualEffectSystem visualEffects)) visualEffects = gameObject.AddComponent<BlockVisualEffectSystem>();
            visualEffects.Init(this, grid);

            // The planning view's card blocks (see 0077) are built by this
            // spawner too, so they come out exactly like the 3D blocks.
            if (!TryGetComponent(out planningCards)) planningCards = gameObject.AddComponent<PlanningCardBlocks>();
            planningCards.Init(this, grid);
        }

        private PlanningCardBlocks planningCards;

        /// Shows or hides every card block of the 2D planning view (see
        /// 0077) - hidden the moment Play swaps them for the real blocks.
        public void SetPlanningCardsVisible(bool visible)
        {
            if (planningCards != null) planningCards.SetVisible(visible);
        }

        /// Builds (or refreshes) the whole 3D visualization - every
        /// currently completed track's blocks plus the surrounding filler
        /// terrain (see 0047) - in one synchronous call, rather than
        /// continuously in Update() as it used to: the 3D representation
        /// should only ever exist from the moment the player actually
        /// switches into the 3D view, not throughout 2D planning too (see
        /// 0047 follow-up - filler terrain made the old always-on
        /// building far more visible than the odd track block ever was).
        /// MarbleController.Play() calls this synchronously right before
        /// starting any track coroutines, so both the marble's own
        /// HasTrackFor wait (see RunAlongPath3D) and CameraModeTransition's
        /// bounds-based framing always find the blocks already built -
        /// no per-frame Update() ordering to race against any more.
        public void RebuildNow()
        {
            SyncTracks(FindCompletedPaths());
            SyncPreviewBlocks();
            SyncFillerBlocks();
        }

        /// The 2D-to-3D "grow" transition (see 0048, simplified scope):
        /// every currently spawned block - track blocks AND filler terrain
        /// alike - is first snapped to the SAME flat surface height
        /// (flatStartHeight), then their Y position is lerped from there up
        /// to each block's own real, already-solved height (TrackBlock.Height -
        /// always exactly equal to the Y position BuildTrack/BuildFillerBlock
        /// gave it, see their own comments on the shared-floor invariant, so
        /// no separate bookkeeping of "final height" is needed here). Pure
        /// Transform.position changes - no Rebuild()/re-meshing at any point
        /// during the animation, since TrackBlock.Rebuild() allocates a new
        /// Mesh and re-cooks a MeshCollider every call and is not meant to
        /// run every frame. Call this right after RebuildNow() has built
        /// the final track (see MarbleController.Play) - the blocks it
        /// finds already reflect their true target shape/height, this only
        /// re-animates their starting position.
        /// Since 0077 the blocks also start out looking exactly like the
        /// planning view's card blocks - same lit materials, all tops in one
        /// plane, no moss - so the swap from the cards to these blocks
        /// can't be seen; the moss then grows while the blocks rise. The
        /// synchronous part up to the first yield (snap flat) runs inside
        /// StartCoroutine itself, i.e. in the same frame MarbleController
        /// hides the card blocks.
        public IEnumerator GrowToGameplay()
        {
            List<TrackBlock> blocks = CollectAllBlocks();
            List<KeyValuePair<Transform, Vector3>> moss = CollectMoss(blocks);

            foreach (TrackBlock block in blocks)
            {
                Vector3 p = block.transform.localPosition;
                p.y = flatStartHeight;
                block.transform.localPosition = p;
            }
            ScaleMoss(moss, 0f);
            if (seamlessTerrain != null) seamlessTerrain.SetGrowth(0f, flatStartHeight); // rises with the blocks (see 0088)

            float elapsed = 0f;
            while (elapsed < growDuration)
            {
                elapsed += Time.deltaTime;
                float f = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / growDuration));

                foreach (TrackBlock block in blocks)
                {
                    Vector3 p = block.transform.localPosition;
                    p.y = Mathf.Lerp(flatStartHeight, block.Height, f);
                    block.transform.localPosition = p;
                }
                ScaleMoss(moss, f);
                if (seamlessTerrain != null) seamlessTerrain.SetGrowth(f, flatStartHeight);

                yield return null;
            }

            foreach (TrackBlock block in blocks)
            {
                Vector3 p = block.transform.localPosition;
                p.y = block.Height;
                block.transform.localPosition = p;
            }
            ScaleMoss(moss, 1f);
            if (seamlessTerrain != null) seamlessTerrain.SetGrowth(1f, flatStartHeight);
        }

        /// Reverse of GrowToGameplay: every block sinks from its current
        /// height back to the flat starting surface, so leaving 3D reads as
        /// the track folding back into the 2D plan while the camera swings
        /// to top-down, instead of the blocks vanishing in one frame. The
        /// moss shrinks away on the way down (see 0077), so the blocks end
        /// up looking exactly like the planning view's card blocks that
        /// replace them.
        public IEnumerator ShrinkToFlat()
        {
            List<TrackBlock> blocks = CollectAllBlocks();
            List<KeyValuePair<Transform, Vector3>> moss = CollectMoss(blocks);

            foreach (TrackBlock block in blocks)
            {
                // A running Visuals-tab flash (see 0068) overrides the base
                // color via a property block - the blocks must end in their
                // own color, like the card blocks replacing them.
                if (block.TryGetComponent(out MeshRenderer renderer))
                {
                    if (emptyProperties == null) emptyProperties = new MaterialPropertyBlock();
                    renderer.SetPropertyBlock(emptyProperties, 0);
                }
            }

            float elapsed = 0f;
            while (elapsed < growDuration)
            {
                elapsed += Time.deltaTime;
                float f = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / growDuration));

                foreach (TrackBlock block in blocks)
                {
                    if (block == null) continue;
                    Vector3 p = block.transform.localPosition;
                    p.y = Mathf.Lerp(block.Height, flatStartHeight, f);
                    block.transform.localPosition = p;
                }
                ScaleMoss(moss, 1f - f);
                if (seamlessTerrain != null) seamlessTerrain.SetGrowth(1f - f, flatStartHeight);

                yield return null;
            }
        }

        private MaterialPropertyBlock emptyProperties;

        /// Every moss clump on these blocks with its current scale.
        private static List<KeyValuePair<Transform, Vector3>> CollectMoss(List<TrackBlock> blocks)
        {
            List<KeyValuePair<Transform, Vector3>> result = new List<KeyValuePair<Transform, Vector3>>();
            foreach (TrackBlock block in blocks)
            {
                foreach (Transform child in block.transform)
                {
                    if (child.name == TerrainDecoration.ClumpName) result.Add(new KeyValuePair<Transform, Vector3>(child, child.localScale));
                }
            }
            return result;
        }

        private static void ScaleMoss(List<KeyValuePair<Transform, Vector3>> moss, float factor)
        {
            foreach (KeyValuePair<Transform, Vector3> clump in moss)
            {
                if (clump.Key != null) clump.Key.localScale = clump.Value * factor;
            }
        }

        private List<TrackBlock> CollectAllBlocks()
        {
            List<TrackBlock> result = new List<TrackBlock>();

            foreach (TrackInstance track in tracks)
            {
                foreach (TrackBlock block in track.Blocks)
                {
                    if (block != null) result.Add(block);
                }
            }

            if (fillerRoot != null)
            {
                foreach (Transform child in fillerRoot.transform)
                {
                    TrackBlock block = child.GetComponent<TrackBlock>();
                    if (block != null) result.Add(block);
                }
            }

            if (previewRoot != null)
            {
                foreach (Transform child in previewRoot.transform)
                {
                    TrackBlock block = child.GetComponent<TrackBlock>();
                    if (block != null) result.Add(block);
                }
            }

            return result;
        }

        /// Tears down every currently spawned 3D block - real track
        /// blocks and filler terrain alike - so nothing of the 3D
        /// visualization lingers once back in 2D planning (see 0047
        /// follow-up). MarbleController.Stop() calls this whenever
        /// IsPlaying flips back to false. Safe to call repeatedly/when
        /// already empty.
        public void ClearAll()
        {
            foreach (TrackInstance track in tracks)
            {
                if (track.Root != null) Destroy(track.Root.gameObject);
            }
            tracks.Clear();

            if (fillerRoot != null) Destroy(fillerRoot);
            fillerRoot = null;
            seamlessTerrain = null; // destroyed with fillerRoot
            lastTrackHeights.Clear();

            if (previewRoot != null) Destroy(previewRoot);
            previewRoot = null;
            previewHeights.Clear();
        }

        /// True once this exact path's blocks actually exist - false in
        /// the frame a track just completed but SyncTracks hasn't run yet
        /// (MarbleController's and this component's Update order is
        /// undefined), and false again once the path changed underneath a
        /// marble that's still running on it.
        public bool HasTrackFor(IReadOnlyList<Vector2Int> path)
        {
            if (path == null || path.Count == 0) return false;
            TrackInstance track = FindTrackByStart(path[0]);
            return track != null && PathEquals(track.Path, path);
        }

        /// The marble's own movement across ONE block of this path (see
        /// IMarbleTrace/0038): its trace, resolved against that block's
        /// transform and the given tempo. False if this track isn't
        /// spawned (any more) - the caller should then stop rather than
        /// keep a marble running on blocks that no longer exist.
        public bool TryGetTraceSegment(IReadOnlyList<Vector2Int> path, int index, float cellsPerSecond, out TrackTraceSegment segment)
        {
            segment = default;
            if (!HasTrackFor(path)) return false;

            TrackInstance track = FindTrackByStart(path[0]);
            if (index < 0 || index >= track.Blocks.Count) return false;

            TrackBlock block = track.Blocks[index];
            if (block == null) return false;

            segment = new TrackTraceSegment(block, block.Trace, cellsPerSecond);
            return true;
        }

        /// World-space point on the marble's own path at a fractional
        /// position along it - e.g. 2.3 means 30% of the way through
        /// path[2]'s own beat (see IMarbleTrace), and path.Count means the
        /// very end of the last block's. At the groove floor itself,
        /// no marble-radius offset: used to place a physics marble right
        /// above Start (MarbleController adds its own marbleRadius3D +
        /// physicsDropHeight clearance on top), and as the Goal reference
        /// point for arrival detection. Kinematic movement doesn't go
        /// through here - it plays whole trace segments back instead (see
        /// TryGetTraceSegment).
        public Vector3 GetShoulderWorldPosition(IReadOnlyList<Vector2Int> path, float pathPosition)
        {
            return SampleTrackPosition(path, pathPosition, 0f);
        }

        private Vector3 SampleTrackPosition(IReadOnlyList<Vector2Int> path, float pathPosition, float verticalOffset)
        {
            TrackInstance track = FindTrackByStart(path[0]);

            float clamped = Mathf.Clamp(pathPosition, 0f, path.Count);
            int index = Mathf.Clamp(Mathf.FloorToInt(clamped), 0, path.Count - 1);
            float f = Mathf.Clamp01(clamped - index);

            TrackBlock block = track != null && index < track.Blocks.Count ? track.Blocks[index] : null;

            if (block == null)
            {
                // That block isn't spawned yet this frame (e.g. the very
                // first frame after a path just completed) - the plain
                // cell center at the baseline height is close enough, and
                // self-corrects the very next frame once BuildTrack has
                // actually run.
                Vector3 cell = grid.CellToLocalPosition(path[index]);
                return transform.TransformPoint(new Vector3(cell.x, startHeight, cell.y)) + Vector3.up * verticalOffset;
            }

            return block.transform.TransformPoint(block.Trace.SampleLocal(f)) + Vector3.up * verticalOffset;
        }

        /// Smallest FallHeight a Trigger block can actually be built with:
        /// its entry half is sealed off and carries the pad bar on top
        /// (see BuildTrack's profile choice and XylophoneBlockDecoration),
        /// so the previous block's groove must end at least at that bar's
        /// own top for the marble to land ON the pad instead of starting
        /// inside solid geometry. Anything smaller (e.g. a content asset
        /// left at 0) is raised to this, with a warning.
        /// Without pads (showInstrumentPads off) there's nothing to clear -
        /// the marble falls straight into the open groove - so any
        /// FallHeight >= 0 is buildable.
        private float MinTriggerFallHeight(InstrumentType instrument) =>
            showInstrumentPads ? grooveRadius + InstrumentBlockDecoration.PadTopY(instrument, grooveRadius) : 0f;

        /// Flat shoulder width to each side of the groove, derived so the
        /// block's total width (2*grooveRadius + 2*SideWidth) exactly
        /// equals the cell size - i.e. a square footprint (see BuildTrack).
        /// Non-negative because grooveRadius is clamped to at most half the
        /// cell size in Awake.
        private float SideWidth => grid.CellSize * 0.5f - grooveRadius;

        /// Yaw faces this block's own outgoing path segment (incoming for
        /// the last/Goal block, which has none) - always an exact grid
        /// step, so always a multiple of 90°. Only used for blocks that
        /// DON'T turn (see BuildTrack's isTurn check) - a turning Normal
        /// block gets Yaw 0 instead, its curve built directly from the real
        /// Input/Output directions (see TrackBlock.SetCurve/0040) rather
        /// than a diagonal bisector through the corner.
        private static float ComputeYawDegrees(IReadOnlyList<Vector2Int> path, int index)
        {
            Vector2Int from = index < path.Count - 1 ? path[index] : path[index - 1];
            Vector2Int to = index < path.Count - 1 ? path[index + 1] : path[index];
            Vector3 forward = new Vector3(to.x - from.x, 0f, to.y - from.y);
            return Quaternion.LookRotation(forward, Vector3.up).eulerAngles.y;
        }

        /// What this block IS (see BlockType/0039): Start/Goal by position
        /// in the path, Trigger for any cell whose content opts in via
        /// ITriggerCellContent (SoundTriggerContent, XylophonePadContent,
        /// and any future trigger content - no per-type special-casing
        /// needed here), Normal otherwise.
        private static BlockType ComputeBlockType(bool isStart, bool isGoal, ITriggerCellContent triggerContent)
        {
            if (isStart) return BlockType.Start;
            if (isGoal) return BlockType.Goal;
            if (triggerContent != null) return BlockType.Trigger;
            return BlockType.Normal;
        }

        /// Direction the marble arrives from - the travel direction of the
        /// incoming segment (path[index-1] -> path[index]). None at Start,
        /// which has no incoming segment.
        private static Direction ComputeInputDirection(IReadOnlyList<Vector2Int> path, int index)
        {
            if (index == 0) return Direction.None;
            return DirectionFromDelta(path[index] - path[index - 1]);
        }

        /// Direction the marble leaves in - the travel direction of the
        /// outgoing segment (path[index] -> path[index+1]). None at Goal,
        /// which has no outgoing segment.
        private static Direction ComputeOutputDirection(IReadOnlyList<Vector2Int> path, int index)
        {
            if (index == path.Count - 1) return Direction.None;
            return DirectionFromDelta(path[index + 1] - path[index]);
        }

        private static Direction DirectionFromDelta(Vector2Int delta)
        {
            foreach (Direction dir in DirectionExtensions.All)
                if (dir.ToGridOffset() == delta) return dir;
            return Direction.None;
        }

        /// This block's own Tilt, in degrees. A straight Normal block
        /// always gets a small constant downhill slope
        /// (normalInclinationDegrees) so the marble keeps a gentle,
        /// continuous pace even across a long flat-looking stretch - see
        /// 0039 follow-up. Everything else stays flat: a turning Normal
        /// block (a sloped curve is out of scope for now, see
        /// TrackBlock.SetCurve/0040), Start/Goal, and a Trigger block -
        /// the latter because its FallHeight is a REAL fall in the
        /// marble's own trace now (see TriggerFallMarbleTrace/0041), so
        /// its pad no longer ramps part of that height away.
        private float ComputeSurfaceInclination(BlockType type, bool isTurn)
        {
            if (type == BlockType.Normal && !isTurn) return normalInclinationDegrees;
            return 0f;
        }

        /// The path the marble itself takes through this block (see
        /// IMarbleTrace/0038) - the one place each block variant's own
        /// movement is defined, as opposed to its shape (IBlockProfile).
        /// Start/Goal are shortened to their own sealed groove end
        /// (IClosedEndBlockProfile.WallZ), so the marble rolls out of /
        /// into the tunnel portal's mouth rather than appearing at the
        /// block's outer edge; a Trigger block ALWAYS falls onto its pad,
        /// bounces into the groove and rolls out - regardless of isTurn,
        /// since TriggerFallMarbleTrace's own roll phase already follows
        /// the block's real (possibly curved) groove centerline (see
        /// 0052 follow-up), so it must be checked before the isTurn/
        /// CurvedMarbleTrace case below, which only ever applies to a
        /// plain through-rolling Normal block turn. Called once per block
        /// at spawn time, after Size/Profile/Yaw/Tilt are final (the
        /// traces read those).
        private IMarbleTrace CreateTrace(TrackBlock block, BlockType type, bool isTurn, float fallHeight, Vector3 fallSideLocal, float railExtension, InstrumentType instrument)
        {
            float halfLength = block.Size.y * 0.5f;

            if (type == BlockType.Trigger)
            {
                float grooveLandingT = Mathf.InverseLerp(-halfLength, halfLength, -railExtension + grooveRadius);
                // No pad: a real throw straight into the groove, at the
                // marble's own rolling pace (see GrooveDropMarbleTrace).
                if (!showInstrumentPads)
                    return new GrooveDropMarbleTrace(block, fallHeight, triggerDropBeatFraction,triggerBounceRestitution, triggerMaxBounces);

                return new TriggerFallMarbleTrace(block, fallSideLocal, fallHeight,
                    InstrumentBlockDecoration.PadLandingLocal(instrument, fallSideLocal, grooveRadius, SideWidth),
                    grooveLandingT, triggerFallBeatFraction, triggerBounceHeight);
            }

            if (isTurn) return new CurvedMarbleTrace(block);

            switch (type)
            {
                case BlockType.Start:
                    // Up out of the block through the Start hole (see 0078).
                    return new StartHoleMarbleTrace(block, StartGoalDecoration.StartHoleZ(railExtension, HoleRadius), marbleRadius * 3f);
                case BlockType.Goal:
                    // Into the Goal hole (see 0078), deep enough to vanish under its disc.
                    return new GoalHoleMarbleTrace(block, StartGoalDecoration.GoalHoleZ(railExtension, HoleRadius), marbleRadius * 3f);
                default:
                    return StraightMarbleTrace.BetweenZ(block, -halfLength, halfLength);
            }
        }

        private List<IReadOnlyList<Vector2Int>> FindCompletedPaths()
        {
            List<IReadOnlyList<Vector2Int>> paths = new List<IReadOnlyList<Vector2Int>>();
            foreach (PathValidationResult result in grid.LastValidations)
            {
                if (result.GoalReached && result.OrderedPath.Count >= 2) paths.Add(result.OrderedPath);
            }
            return paths;
        }

        /// Keeps each track's blocks alive across frames where its path
        /// hasn't changed. Only tracks whose path actually changed (or
        /// disappeared, or newly completed) are torn down/rebuilt - an
        /// unrelated pipe swap elsewhere in the grid leaves other tracks'
        /// blocks (and any marble currently running on them) untouched.
        /// Every SubLevel reached so far keeps validating and appearing in
        /// `paths` for as long as it's unlocked (see 0046 follow-up,
        /// PathGrid.IsInUnlockedSubLevel) - once reached, its pipes are
        /// also hidden/non-interactive (PathGrid's own visibility toggle),
        /// so its path can't actually change any more either. That's what
        /// keeps several SubLevels' tracks spawning marbles side by side
        /// without any special-casing here: an earlier SubLevel's track
        /// just keeps matching every frame like any other stable track.
        private void SyncTracks(List<IReadOnlyList<Vector2Int>> paths)
        {
            for (int i = tracks.Count - 1; i >= 0; i--)
            {
                TrackInstance track = tracks[i];
                IReadOnlyList<Vector2Int> match = FindPathByStart(paths, track.Path[0]);
                if (match != null && PathEquals(match, track.Path)) continue;

                Destroy(track.Root.gameObject);
                tracks.RemoveAt(i);
            }

            foreach (IReadOnlyList<Vector2Int> path in paths)
            {
                if (FindTrackByStart(path[0]) != null) continue;
                tracks.Add(BuildTrack(path));
            }
        }

        /// Surrounds the actual marble track with flat, non-rollable
        /// filler blocks (see 0047) for every grid cell NOT covered by a
        /// track block right now - permanently non-buildable cells (see
        /// 0045), simply unused ones, and any area outside every
        /// SubLevel's own Area if SubLevels don't tile the whole grid (see
        /// 0046). Each filler's own height comes from its neighbours (see
        /// SolveFillerHeights) rather than a track's own height chain, so
        /// the terrain reads as one continuous landscape the track is
        /// carved into rather than an island floating in a flat plane.
        /// Rebuilt in one shot whenever the set of track cells (or any of
        /// their heights) actually changes - cheap enough at
        /// grid-prototype scale, and simpler than diffing individual
        /// filler blocks the way SyncTracks diffs individual tracks
        /// (fillers carry no marble/running state to preserve across a
        /// rebuild).
        private void SyncFillerBlocks()
        {
            // Real track cells AND preview cells (see SyncPreviewBlocks/
            // 0053) both already have their own block - filler only ever
            // fills what's left. Preview heights are merged in here
            // purely as ANCHORS for SolveFillerHeights' interpolation
            // (so ordinary flat terrain still blends smoothly up/down to
            // a preview groove exactly like it already does to a real
            // one) - SolveFillerHeights excludes every key of its input
            // dictionary from its own result, so merging never causes a
            // filler block to also appear on a preview cell.
            Dictionary<Vector2Int, float> trackHeights = CollectTrackHeights();
            foreach (KeyValuePair<Vector2Int, float> entry in previewHeights) trackHeights[entry.Key] = entry.Value;

            // Seamless Terrain also depends on the rail blocks' shapes, not
            // just their heights - always rebuilt (once per Play anyway).
            bool seamless = Seamless;
            if (!seamless && FillerInputUnchanged(trackHeights)) return;

            lastTrackHeights.Clear();
            foreach (KeyValuePair<Vector2Int, float> entry in trackHeights) lastTrackHeights[entry.Key] = entry.Value;

            if (fillerRoot != null) Destroy(fillerRoot);
            fillerRoot = new GameObject("FillerBlocks");
            fillerRoot.transform.SetParent(transform, false);
            seamlessTerrain = null;

            Vector2 blockSize = new Vector2(grid.CellSize, grid.CellSize);
            Dictionary<Vector2Int, float> fillerHeights = SolveFillerHeights(trackHeights);
            foreach (KeyValuePair<Vector2Int, float> entry in fillerHeights)
            {
                BuildFillerBlock(entry.Key, entry.Value, blockSize);
            }

            if (seamless) BuildSeamlessTerrain(trackHeights, fillerHeights);
        }

        /// Seamless Terrain (see 0088): one continuous terrain mesh over
        /// every filler cell, pinned to the rail blocks' shoulders. The
        /// filler blocks themselves stay - their solved heights are the
        /// terrain's base, they still count for the camera framing
        /// (TryGetSubLevelTopSurface) and the Visuals-tab effects find them -
        /// but they are no longer drawn (forceRenderingOff keeps the
        /// renderer enabled and its bounds valid) and carry no moss (see
        /// BuildFillerBlock). On a terrain puzzle the base comes from the
        /// heightmaps of the terrain blocks lying on the cells, lifted by
        /// the groove depth (the generator's track height is the groove
        /// floor, the rail blocks' shoulders sit grooveRadius above it).
        private void BuildSeamlessTerrain(Dictionary<Vector2Int, float> trackHeights, Dictionary<Vector2Int, float> fillerHeights)
        {
            Dictionary<Vector2Int, TrackBlock> railBlocks = new Dictionary<Vector2Int, TrackBlock>();
            foreach (TrackInstance track in tracks)
            {
                for (int i = 0; i < track.Path.Count && i < track.Blocks.Count; i++)
                {
                    if (track.Blocks[i] != null) railBlocks[track.Path[i]] = track.Blocks[i];
                }
            }
            if (previewRoot != null)
            {
                foreach (TrackBlock block in previewRoot.GetComponentsInChildren<TrackBlock>())
                {
                    if (!railBlocks.ContainsKey(block.Definition.Coord)) railBlocks[block.Definition.Coord] = block;
                }
            }

            HashSet<Vector2Int> terrainCells = new HashSet<Vector2Int>();
            foreach (Vector2Int cell in fillerHeights.Keys)
            {
                if (!railBlocks.ContainsKey(cell)) terrainCells.Add(cell);
            }

            Dictionary<Vector2Int, float> cellHeights = new Dictionary<Vector2Int, float>(fillerHeights);
            foreach (KeyValuePair<Vector2Int, float> entry in trackHeights) cellHeights[entry.Key] = entry.Value;

            foreach (Transform child in fillerRoot.transform)
            {
                if (child.TryGetComponent(out MeshRenderer renderer)) renderer.forceRenderingOff = true;
            }

            if (terrainCells.Count == 0) return;

            seamlessTerrain = SeamlessTerrain.Build(fillerRoot.transform, new SeamlessTerrain.Input
            {
                Width = grid.Width,
                Height = grid.Height,
                CellSize = grid.CellSize,
                Resolution = seamlessTerrainResolution,
                TerrainCells = terrainCells,
                RailBlocks = railBlocks,
                CellHeights = cellHeights,
                Heightmap = grid.IsTerrainPuzzle ? grid.TryGetPlacedTerrainBlock : (SeamlessTerrain.HeightmapLookup)null,
                HeightmapLift = grooveRadius,
                MaterialFor = ResolveBlockMaterial,
                FallbackHeight = startHeight
            });
        }

        private Dictionary<Vector2Int, float> CollectTrackHeights()
        {
            Dictionary<Vector2Int, float> result = new Dictionary<Vector2Int, float>();
            foreach (TrackInstance track in tracks)
            {
                for (int i = 0; i < track.Path.Count && i < track.Blocks.Count; i++)
                {
                    TrackBlock block = track.Blocks[i];
                    if (block != null) result[track.Path[i]] = block.transform.localPosition.y;
                }
            }
            return result;
        }

        /// Builds one decorative, non-interactive groove block (see 0053)
        /// for EVERY cell that holds a pipe card but isn't part of a real,
        /// currently playable track (i.e. wasn't already built by
        /// SyncTracks) - whether or not that cell connects to a Start, and
        /// whether or not any Goal is reachable from it. A card lying on
        /// the grid shows its rail in 3D, full stop; before this, every
        /// such cell fell through to flat filler terrain and the rail only
        /// appeared once a whole Start->Goal path validated.
        ///
        /// These blocks never carry a marble: they live outside `tracks`
        /// entirely, so MarbleController.GetBlockAt/RunTrack never sees
        /// them, and no SetTrace/trigger wiring is ever attached.
        ///
        /// Height comes in two tiers (see ResolvePreviewHeights):
        /// 1. A cell PathValidator can reach from a Start chains its
        ///    height along that Start's own BFS exactly like a real track
        ///    would - so a configured Start/SubLevel height (or a per-cell
        ///    override, see 0050) is honoured immediately, long before the
        ///    path reaches any Goal.
        /// 2. Every other pipe cell settles at its OWN ResolveStartHeight
        ///    - its override if it has one, else its SubLevel's own
        ///    StartHeight, else the global one. Same convention
        ///    SolveFillerHeights already uses for a terrain region no
        ///    interpolation pass can reach.
        private void SyncPreviewBlocks()
        {
            if (previewRoot != null) Destroy(previewRoot);
            previewRoot = new GameObject("PreviewBlocks");
            previewRoot.transform.SetParent(transform, false);
            previewHeights.Clear();

            HashSet<Vector2Int> coveredCells = new HashSet<Vector2Int>();
            foreach (TrackInstance track in tracks)
            {
                foreach (Vector2Int coord in track.Path) coveredCells.Add(coord);
            }

            // Seeded with every real track cell's own already-solved
            // height, so a chain branching off one continues from where
            // that block actually sits rather than from the Start baseline
            // all over again.
            Dictionary<Vector2Int, float> chainedHeights = CollectTrackHeights();
            foreach (PathValidationResult result in grid.LastValidations)
            {
                ResolvePreviewHeights(result, chainedHeights);
            }

            Vector2 blockSize = new Vector2(grid.CellSize, grid.CellSize);

            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    Vector2Int cell = new Vector2Int(x, y);
                    if (coveredCells.Contains(cell)) continue;
                    if (!grid.IsInUnlockedSubLevel(cell)) continue; // a SubLevel not reached yet stays hidden, same as its filler terrain (0046)

                    PathPipe pipe = grid.GetPipe(cell);
                    if (pipe == null || pipe.Definition == null) continue;

                    if (pipe.Definition.Connections == Direction.None) continue; // a card with no openings at all - nothing to draw, leave it to filler

                    float height = chainedHeights.TryGetValue(cell, out float chained) ? chained : ResolveStartHeight(cell);
                    previewHeights[cell] = height;
                    BuildPreviewBlock(cell, pipe.Definition, height, blockSize);
                }
            }
        }

        /// Chains a height onto every cell one Start can reach, walking
        /// PathValidator's own BFS order (parent always before child, see
        /// PathValidationResult.ConnectedOrder) and subtracting a Trigger
        /// content cell's FallHeight on the way down, exactly like
        /// BuildTrack does for a real path - so the preview already sits at
        /// the height the finished track will have. Heights only; the
        /// blocks themselves are built by SyncPreviewBlocks, which covers
        /// unconnected pipe cells too.
        ///
        /// A cell already in `chainedHeights` is left alone: that is either
        /// a real track block (seeded from CollectTrackHeights, its solved
        /// height wins) or a cell an earlier Start's chain already reached
        /// (two Starts sharing a backbone - first one wins, deterministic
        /// via grid.LastValidations' own order).
        private void ResolvePreviewHeights(PathValidationResult result, Dictionary<Vector2Int, float> chainedHeights)
        {
            if (result.ConnectedOrder.Count == 0) return;
            Vector2Int startCoord = result.ConnectedOrder[0];

            foreach (Vector2Int coord in result.ConnectedOrder)
            {
                if (chainedHeights.ContainsKey(coord)) continue;

                if (coord == startCoord)
                {
                    chainedHeights[coord] = ResolveStartHeight(startCoord);
                    continue;
                }

                Vector2Int parent = result.CameFrom[coord];
                if (!chainedHeights.TryGetValue(parent, out float parentHeight)) continue; // parent outside this pass (shouldn't happen - BFS order guarantees it came first)

                ITriggerCellContent triggerContent = grid.GetContent(coord) as ITriggerCellContent;
                float fallHeight = triggerContent != null ? Mathf.Max(triggerContent.FallHeight, MinTriggerFallHeight(triggerContent.Instrument)) : 0f;
                chainedHeights[coord] = parentHeight - fallHeight;
            }
        }

        /// One preview block's geometry, shaped straight from the card's
        /// OWN pipe openings and role - not from any path through it. That
        /// is the whole point: what shows up in 3D is the card that is
        /// lying there in 2D, whether or not anything connects to it.
        ///
        /// PipeDefinition.Connections lists the SIDES a pipe opens onto,
        /// while a TrackBlock is built from the marble's TRAVEL directions
        /// (see BuildTrack) - entering through a side means travelling in
        /// the direction OPPOSITE that side, hence the Opposite() calls
        /// below. Two openings on one axis therefore collapse to a single
        /// travel direction (a straight rail), two on different axes to a
        /// 90-degree turn, and a Normal card's lone opening (a dead end)
        /// runs straight through its own axis - never a 180-degree
        /// SetCurve, which has no valid geometry (see TrackBlock.SetCurve).
        ///
        /// Start and Goal are the two roles where a single opening means
        /// something specific rather than a dead end, so they get the same
        /// capped profile and tunnel portal a real track gives them (see
        /// BuildTrack): a Start's opening is where the marble LEAVES, so
        /// the rail runs from the middle out through it and the far half
        /// is sealed; a Goal's is where it ARRIVES, so the sealed half is
        /// the other one. Getting this from the generic rule instead would
        /// point every Start's rail the wrong way down its own axis.
        ///
        /// A card with three or four openings can still only show a rail
        /// with two ends: the first two openings in Up/Right/Down/Left
        /// order win. Same limitation a real, completed track already has
        /// for any pipe whose extra openings its own path doesn't use.
        private void BuildPreviewBlock(Vector2Int cell, PipeDefinition definition, float height, Vector2 blockSize)
        {
            float clampedHeight = Mathf.Max(height, minBlockHeight);

            TrackBlock block = Instantiate(trackBlockPrefab, previewRoot.transform);
            block.name = $"Preview_{cell.x}_{cell.y}";

            Vector3 cellPos = grid.CellToLocalPosition(cell);
            block.transform.localPosition = new Vector3(cellPos.x, clampedHeight, cellPos.y);

            if (!ConfigureCardShape(block, cell, definition, clampedHeight, blockSize, out bool isStartOrGoal))
            {
                Destroy(block.gameObject);
                return;
            }

            // Deliberately plain terrain decoration even on a Trigger
            // content cell - the Xylophone pad/fall-trace wiring belongs to
            // a real, playable block (see BuildTrack); showing it here would
            // suggest this cell already reacts to the marble, which it
            // doesn't yet.
            if (!isStartOrGoal) TerrainDecoration.Scatter(block, cell, BlockDefinition.DefaultBiome, grooveRadius, SideWidth, blockSize, terrainDecorationSettings);
            if (Seamless) block.EdgeRadius = 0f; // see RailEdgeRadius
        }

        /// The card block of the 2D planning view (see 0077): a flat
        /// TrackBlock below a card (or a blocked cell's stand-in), parented
        /// to `host` so it moves, hides and animates with it. Built exactly
        /// like the 3D block that replaces it at Play - the preview shape
        /// of the card's own openings (see BuildPreviewBlock) with its
        /// Start/Goal tunnel, or a plain filler block for an empty card or
        /// a blocked cell - only without moss, flat shaded (FlatShading)
        /// and without a collider (GridInputHandler raycasts the card's own
        /// BoxCollider). Its top sits at the same height as the 3D blocks'
        /// own flat starting surface (flatStartHeight), in this spawner's
        /// orientation, so top-down the swap between the two can't be seen.
        /// definition: null = filler block.
        /// pipeShapeOnly (see 0077 follow-up): only the card's groove and
        /// Start/Goal hole, no body - a card has no color of its own, it
        /// lies on its cell's base block (a filler block in the cell's
        /// color, built with definition null). Lifted by the groove depth so
        /// the groove floor stays above that base block; top-down
        /// (orthographic) the lift doesn't show. Null for a card without
        /// openings - there is nothing to draw.
        public TrackBlock BuildCardBlock(Transform host, Vector2Int cell, PipeDefinition definition, bool pipeShapeOnly = false)
        {
            if (trackBlockPrefab == null || grid == null || host == null) return null;

            bool hasShape = definition != null && definition.Connections != Direction.None;
            if (pipeShapeOnly && !hasShape) return null;

            GameObject root = new GameObject(pipeShapeOnly ? "CardPipe" : "CardBlock");
            root.transform.SetParent(host, false);
            root.transform.rotation = transform.rotation;
            float hostScale = host.lossyScale.x;
            root.transform.localScale = Vector3.one * (Mathf.Abs(hostScale) > 1e-4f ? transform.lossyScale.x / hostScale : 1f);
            float hostY = transform.InverseTransformPoint(host.position).y;
            float topY = flatStartHeight + (pipeShapeOnly ? grooveRadius + CardPipeClearance : 0f);
            root.transform.position = host.position + transform.TransformVector(new Vector3(0f, topY - hostY, 0f));

            Vector2 blockSize = new Vector2(grid.CellSize, grid.CellSize);
            float height = Mathf.Max(cardBlockHeight, grooveRadius + minBlockHeight); // deeper than the groove, or the mesh breaks

            TrackBlock block = Instantiate(trackBlockPrefab, root.transform);
            block.name = $"{root.name}_{cell.x}_{cell.y}";
            block.transform.localPosition = Vector3.zero; // top surface at the root
            if (pipeShapeOnly) block.GrooveOnly = true;

            bool shaped = hasShape && ConfigureCardShape(block, cell, definition, height, blockSize, out _);
            if (!shaped && pipeShapeOnly)
            {
                Destroy(root);
                return null;
            }
            if (!shaped) ConfigureFlatBlock(block, cell, height, blockSize);

            if (block.TryGetComponent(out MeshCollider meshCollider)) meshCollider.enabled = false;
            // Lit with the very same materials as in 3D (no flat copy, see
            // 0077 follow-up): seen straight from above every top surface
            // faces the same way, so it gets exactly the light - and color -
            // the 3D blocks' tops get. Only shadows are off, so the plan
            // stays clean and throws nothing onto the island.
            root.GetComponentsInChildren(true, cardRendererBuffer);
            foreach (Renderer renderer in cardRendererBuffer)
            {
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            return block;
        }

        /// Shape, materials and Start/Goal tunnel of a block built from a
        /// card's own openings - shared by the 3D preview blocks and the
        /// planning view's card blocks (see BuildCardBlock). False (block
        /// left untouched) if the card has no opening at all.
        /// isStartOrGoal: true for Start/Goal, which carry their own decoration (see 0078) instead of
        /// moss.
        private bool ConfigureCardShape(TrackBlock block, Vector2Int cell, PipeDefinition definition, float height, Vector2 blockSize, out bool isStartOrGoal)
        {
            isStartOrGoal = false;
            Direction firstSide = Direction.None;
            Direction secondSide = Direction.None;
            foreach (Direction dir in DirectionExtensions.All)
            {
                if ((definition.Connections & dir) == 0) continue;
                if (firstSide == Direction.None) firstSide = dir;
                else if (secondSide == Direction.None) secondSide = dir;
            }

            if (firstSide == Direction.None) return false;

            bool isStart = definition.Role == PipeRole.Start;
            bool isGoal = definition.Role == PipeRole.Goal;

            Direction inputDir;
            Direction outputDir;
            if (isStart)
            {
                // The (usually only) opening is the mouth the marble rolls
                // OUT of, so travel runs towards it.
                outputDir = secondSide != Direction.None ? secondSide : firstSide;
                inputDir = outputDir;
            }
            else if (isGoal)
            {
                // Mirror image: the opening is where the marble arrives,
                // so travel runs away from it, into the block.
                inputDir = (secondSide != Direction.None ? secondSide : firstSide).Opposite();
                outputDir = inputDir;
            }
            else
            {
                inputDir = firstSide.Opposite();
                outputDir = secondSide != Direction.None ? secondSide : inputDir;
            }

            bool isTurn = inputDir != outputDir; // Start/Goal never turn - their two directions are equal by construction above

            // Same reach past the block centre BuildTrack gives a real
            // Start/Goal, so a previewed portal's rail ends exactly where
            // the finished one's does.
            float railExtension = Mathf.Min(grooveRadius * 1.5f, blockSize.y * 0.5f * 0.6f);

            Material blockMaterial = ResolveBlockMaterial(cell);

            block.Profile = isStart || isGoal
                ? new ClosedEndGrooveBlockProfile(grooveRadius, SideWidth, grooveArcSegments, closedAtEntry: isStart, railExtension)
                : (IBlockProfile)new GrooveBlockProfile(grooveRadius, SideWidth, grooveArcSegments);
            block.EdgeRadius = BlockEdgeRadius;
            block.Size = blockSize;
            block.Height = height;
            block.Material = blockMaterial;
            block.GrooveMaterial = ResolveGrooveMaterial(cell);

            if (isTurn)
            {
                block.YawDegrees = 0f; // curved geometry is built directly in grid-axis-aligned local coordinates
                block.SetCurve(inputDir.ToLocalVector3(), outputDir.ToLocalVector3());
            }
            else
            {
                block.ClearCurve();
                block.YawDegrees = Quaternion.LookRotation(outputDir.ToLocalVector3(), Vector3.up).eulerAngles.y;
            }

            block.TiltDegrees = 0f; // no marble ever rolls here - a sloped preview would read as a real playable surface it isn't

            BlockType type = isStart ? BlockType.Start : isGoal ? BlockType.Goal : BlockType.Normal;
            block.SetDefinition(new BlockDefinition(cell, inputDir, outputDir, height, type, 0f, 0f,
                TriggerBehavior.None, null, BlockDefinition.DefaultBiome));

            if (isStart || isGoal)
            {
                BuildStartGoalDecoration(block, isStart, railExtension);
                isStartOrGoal = true;
            }
            return true;
        }

        private bool FillerInputUnchanged(Dictionary<Vector2Int, float> current)
        {
            if (fillerRoot == null) return false;
            if (current.Count != lastTrackHeights.Count) return false;

            foreach (KeyValuePair<Vector2Int, float> entry in current)
            {
                if (!lastTrackHeights.TryGetValue(entry.Key, out float previous) || !Mathf.Approximately(previous, entry.Value))
                    return false;
            }
            return true;
        }

        /// Fills in a height for every grid cell not already covered by a
        /// track (see SyncFillerBlocks), so the surrounding terrain reads
        /// as one continuous landscape rather than a flat plane the track
        /// floats over. Two opposite direct neighbours (known, or already
        /// solved in an earlier pass) average straight to the height
        /// between them. A single direct neighbour plus the next one
        /// further out in the SAME direction instead extrapolates that
        /// pair's own slope onward (2*near - far), so a continuous incline
        /// keeps rising/falling into the surrounding terrain instead of
        /// flattening out the moment the track ends. Solved outward from
        /// the known track cells in repeated passes - a cell resolved in
        /// pass N becomes a usable neighbour in pass N+1, which is what
        /// lets a slope keep propagating more than one cell deep.
        /// Every genuine two-point read (average or slope extrapolation)
        /// is exhausted across the WHOLE grid first, in its own priority
        /// tier, before a cell with only ever a single lone neighbour
        /// falls back to flatly copying it - so a real incline always
        /// wins over an arbitrary flat guess wherever one is available,
        /// regardless of which cell happens to be processed first. A cell
        /// no pass in either tier ever reaches (an isolated blocked/unused
        /// region with no path back to any track cell) settles at that
        /// cell's own resolved start height (see ResolveStartHeight) - the
        /// same baseline its own SubLevel's track chain hangs from.
        /// Only cells in an UNLOCKED SubLevel (see PathGrid.
        /// IsInUnlockedSubLevel/0046) are considered at all - a SubLevel
        /// not reached yet gets no filler (or track) blocks whatsoever,
        /// so the 3D terrain reveals itself progressively alongside the
        /// player's own progress instead of the whole grid's worth of
        /// surrounding terrain existing from the very first SubLevel on.
        private Dictionary<Vector2Int, float> SolveFillerHeights(Dictionary<Vector2Int, float> trackHeights)
        {
            Dictionary<Vector2Int, float> resolved = new Dictionary<Vector2Int, float>(trackHeights);
            List<Vector2Int> pending = new List<Vector2Int>();

            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    Vector2Int coord = new Vector2Int(x, y);
                    if (resolved.ContainsKey(coord)) continue;
                    if (!grid.IsInUnlockedSubLevel(coord)) continue;
                    pending.Add(coord);
                }
            }

            // Width+Height passes are always enough for a slope to cross
            // the whole grid from any edge.
            int maxPasses = grid.Width + grid.Height;
            ResolveFillerPasses(resolved, pending, maxPasses, allowFlatFallback: false);
            ResolveFillerPasses(resolved, pending, maxPasses, allowFlatFallback: true);

            foreach (Vector2Int coord in pending) resolved[coord] = ResolveStartHeight(coord);

            resolved = SmoothFillerHeights(resolved, trackHeights);

            Dictionary<Vector2Int, float> fillerHeights = new Dictionary<Vector2Int, float>();
            foreach (KeyValuePair<Vector2Int, float> entry in resolved)
            {
                if (!trackHeights.ContainsKey(entry.Key)) fillerHeights[entry.Key] = entry.Value;
            }
            return fillerHeights;
        }

        /// Softens any locally sharp step SolveFillerHeights' per-axis
        /// rules can leave behind - most visibly right beside a track
        /// cell whose own height jumps a lot from its neighbour (e.g. a
        /// Trigger's own FallHeight drop): the slope-extrapolation rule
        /// would otherwise mirror that SAME jump at full strength into
        /// the very next filler cell, reading as an artificial cliff
        /// rather than the gentle surrounding terrain the ticket asked
        /// for. Standard Laplacian relaxation - each filler cell is
        /// repeatedly nudged (by fillerSmoothingStrength per iteration,
        /// so it converges gradually instead of overshooting) toward the
        /// average of whichever of its four grid neighbours are already
        /// resolved. Actual track cells are never part of `fillerCells`
        /// and so never move - they stay the fixed anchors every filler
        /// height still has to reach, just via a gentler curve now.
        private Dictionary<Vector2Int, float> SmoothFillerHeights(Dictionary<Vector2Int, float> resolved, Dictionary<Vector2Int, float> trackHeights)
        {
            if (fillerSmoothingIterations <= 0 || fillerSmoothingStrength <= 0f) return resolved;

            List<Vector2Int> fillerCells = new List<Vector2Int>();
            foreach (Vector2Int coord in resolved.Keys)
            {
                if (!trackHeights.ContainsKey(coord)) fillerCells.Add(coord);
            }

            for (int iteration = 0; iteration < fillerSmoothingIterations; iteration++)
            {
                Dictionary<Vector2Int, float> next = new Dictionary<Vector2Int, float>(resolved);

                foreach (Vector2Int coord in fillerCells)
                {
                    float sum = 0f;
                    int count = 0;

                    foreach (Vector2Int axis in FillerAxisOffsets)
                    {
                        if (resolved.TryGetValue(coord - axis, out float negative)) { sum += negative; count++; }
                        if (resolved.TryGetValue(coord + axis, out float positive)) { sum += positive; count++; }
                    }

                    if (count == 0) continue;
                    next[coord] = Mathf.Lerp(resolved[coord], sum / count, fillerSmoothingStrength);
                }

                resolved = next;
            }

            return resolved;
        }

        private static void ResolveFillerPasses(Dictionary<Vector2Int, float> resolved, List<Vector2Int> pending, int maxPasses, bool allowFlatFallback)
        {
            for (int pass = 0; pass < maxPasses && pending.Count > 0; pass++)
            {
                bool anyResolved = false;

                for (int i = pending.Count - 1; i >= 0; i--)
                {
                    if (!TryDeriveFillerHeight(pending[i], resolved, allowFlatFallback, out float height)) continue;

                    resolved[pending[i]] = height;
                    pending.RemoveAt(i);
                    anyResolved = true;
                }

                if (!anyResolved) break;
            }
        }

        /// One cell's candidate height per axis (Left/Right, Down/Up),
        /// averaged across however many axes actually produced one - see
        /// SolveFillerHeights for the per-axis rules themselves.
        /// allowFlatFallback gates the lone-neighbour case specifically -
        /// see SolveFillerHeights' two-tier call.
        private static bool TryDeriveFillerHeight(Vector2Int coord, Dictionary<Vector2Int, float> resolved, bool allowFlatFallback, out float height)
        {
            float sum = 0f;
            int count = 0;

            foreach (Vector2Int axis in FillerAxisOffsets)
            {
                bool hasNegative = resolved.TryGetValue(coord - axis, out float negative);
                bool hasPositive = resolved.TryGetValue(coord + axis, out float positive);

                if (hasNegative && hasPositive)
                {
                    sum += (negative + positive) * 0.5f;
                }
                else if (hasNegative && resolved.TryGetValue(coord - axis * 2, out float negativeFar))
                {
                    sum += 2f * negative - negativeFar; // continue the negative-side slope onward
                }
                else if (hasPositive && resolved.TryGetValue(coord + axis * 2, out float positiveFar))
                {
                    sum += 2f * positive - positiveFar; // continue the positive-side slope onward
                }
                else if (allowFlatFallback && hasNegative)
                {
                    sum += negative; // no second point to derive a slope from - continue flat instead
                }
                else if (allowFlatFallback && hasPositive)
                {
                    sum += positive;
                }
                else
                {
                    continue;
                }

                count++;
            }

            if (count == 0)
            {
                height = 0f;
                return false;
            }

            height = sum / count;
            return true;
        }

        private void BuildFillerBlock(Vector2Int cell, float height, Vector2 blockSize)
        {
            float clampedHeight = Mathf.Max(height, minBlockHeight);

            TrackBlock block = Instantiate(trackBlockPrefab, fillerRoot.transform);
            block.name = $"Filler_{cell.x}_{cell.y}";

            Vector3 cellPos = grid.CellToLocalPosition(cell);
            block.transform.localPosition = new Vector3(cellPos.x, clampedHeight, cellPos.y);

            ConfigureFlatBlock(block, cell, clampedHeight, blockSize);

            // grooveRadius 0 here (unlike a real track block): a flat
            // filler has no groove to keep decorations clear of, so they
            // may as well scatter across its entire top surface.
            // Seamless Terrain (see 0088): the block isn't drawn, the terrain
            // mesh covers its cell - moss on it would float or sink.
            if (Seamless) return;
            TerrainDecoration.Scatter(block, cell, BlockDefinition.DefaultBiome, 0f, blockSize.x * 0.5f, blockSize, terrainDecorationSettings);
        }

        /// Shape and material of a flat, groove-less filler block - shared
        /// by the 3D filler terrain and the planning view's card blocks of
        /// empty cards and blocked cells (see BuildCardBlock).
        private void ConfigureFlatBlock(TrackBlock block, Vector2Int cell, float height, Vector2 blockSize)
        {
            Material blockMaterial = ResolveBlockMaterial(cell);

            block.ClearCurve();
            block.Profile = FlatBoxProfile.Instance;
            block.EdgeRadius = BlockEdgeRadius;
            block.Size = blockSize;
            block.Height = height;
            block.Material = blockMaterial;
            block.GrooveMaterial = blockMaterial; // FlatBoxProfile has no groove segments, so this is never actually sampled
            block.YawDegrees = 0f;
            block.TiltDegrees = 0f;

            block.SetDefinition(new BlockDefinition(cell, Direction.None, Direction.None, height,
                BlockType.Filler, 0f, 0f, TriggerBehavior.None, null, BlockDefinition.DefaultBiome));
        }

        /// Start: dark hole the marble comes up through; Goal: checkered
        /// hole it drops into (see StartGoalDecoration/0078) - same for real
        /// track blocks, preview blocks and the planning view's card blocks.
        private void BuildStartGoalDecoration(TrackBlock block, bool isStart, float railExtension)
        {
            if (isStart) StartGoalDecoration.BuildStart(block, railExtension, grooveRadius, marbleRadius, sharedTunnelMaterial, sharedAccentMaterial);
            else StartGoalDecoration.BuildGoal(block, railExtension, grooveRadius, marbleRadius, sharedCheckerMaterial, sharedAccentMaterial);
        }

        private float HoleRadius => StartGoalDecoration.HoleRadius(grooveRadius, marbleRadius);

        /// 2 x 2 black/white squares, repeated across the Goal hole (see
        /// StartGoalDecoration's UVs) - point filtered so the squares stay
        /// crisp.
        private static Texture2D CreateCheckerTexture()
        {
            Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                name = "GoalFlagChecker",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat
            };
            Color dark = new Color(0.08f, 0.08f, 0.08f);
            texture.SetPixels(new[] { Color.white, dark, dark, Color.white });
            texture.Apply();
            return texture;
        }

        /// The baseline height a track/filler chain should hang from at
        /// this cell, highest-priority source first (see 0050):
        /// 1. This cell's own manually-set height override - set directly
        ///    on a Start pipe or a blocked cell in the Level Grid Editor's
        ///    Selected Cell panel (LevelData.SetHeightOverrideAt).
        /// 2. The SubLevel that owns this cell, via its own configurable
        ///    StartHeight (see SubLevelDefinition/0047 follow-up).
        /// 3. This spawner's own global startHeight field, when the cell
        ///    belongs to no SubLevel at all (a level that doesn't use
        ///    SubLevels is a single implicit one - same convention as
        ///    PathGrid.ActiveSubLevelArea).
        /// Called both for an actual track's Start block and, via
        /// SolveFillerHeights, as the settling height for an isolated
        /// blocked/unused region no interpolation pass ever reaches - that
        /// second case is exactly what the per-cell override on a blocked
        /// cell is for.
        private float ResolveStartHeight(Vector2Int coord)
        {
            float? cellOverride = grid.GetHeightOverride(coord);
            if (cellOverride.HasValue) return cellOverride.Value;

            if (grid.Level != null && grid.TryGetSubLevelIndexAt(coord, out int index))
            {
                return grid.Level.SubLevels[index].StartHeight;
            }
            return startHeight;
        }

        /// Seamless Terrain on a terrain puzzle (see 0085/0088): the start
        /// height the terrain was generated and evaluated with
        /// (TerrainPuzzleContext.StartHeight), so the 3D chain matches the
        /// evaluation and the terrain. Null otherwise - Blocks keeps the
        /// regular start height.
        private float? TerrainStartHeight(Vector2Int start)
        {
            if (!Seamless) return null;
            TerrainPuzzleContext context = grid.TerrainContext;
            if (context == null || !context.InBounds(start)) return null;
            return context.StartHeight[context.Index(start)];
        }

        /// Seamless Terrain on a terrain puzzle (see 0085/0088): the slope
        /// of the terrain block lying on `cell` along the marble's way
        /// through it - its groove drop from the entry side to the exit side
        /// (TerrainBlockData.TrackSideHeight) as a Tilt, replacing the
        /// constant normalInclinationDegrees. A block without a drop stays
        /// flat; curves tilt too (TrackBlock ramps a curve's Drop along its
        /// arc). Only Normal blocks: the generator never gives Start/Goal/
        /// Trigger blocks a drop. Null otherwise (Blocks, no terrain
        /// puzzle, no terrain block on the cell) - the caller falls back to
        /// the regular inclination.
        private float? TerrainInclination(Vector2Int cell, BlockType type, Direction inputDir, Direction outputDir, float blockLength)
        {
            if (!Seamless || !grid.IsTerrainPuzzle || !grid.TryGetPlacedTerrainBlock(cell, out TerrainBlockData terrainBlock, out _)) return null;
            if (type != BlockType.Normal || inputDir == Direction.None || outputDir == Direction.None) return 0f;
            if (!terrainBlock.TryGetTrackDelta(inputDir.Opposite(), outputDir, out float rise)) return 0f;

            // Uphill never reaches here: PathGrid drops such a track
            // (ApplyTerrainPuzzle), so a built track only ever runs downhill.
            float drop = Mathf.Max(0f, -rise);
            return Mathf.Atan2(drop, blockLength) * Mathf.Rad2Deg;
        }

        private TrackInstance BuildTrack(IReadOnlyList<Vector2Int> path)
        {
            Vector2Int start = path[0];
            GameObject root = new GameObject($"Track_{start.x}_{start.y}");
            root.transform.SetParent(transform, false);

            List<TrackBlock> blocks = new List<TrackBlock>(path.Count);
            Vector2 blockSize = new Vector2(grid.CellSize, grid.CellSize); // square footprint - see SideWidth

            // How far the Start/Goal groove reaches past the block's
            // center into its closed half, so it visibly runs into a
            // StartGoalDecoration's hole instead of dead-ending right
            // at the frame - clamped well inside the closed half so it
            // never collides with the block's own true edge. Also reused
            // (unrelated to any wall now, see 0052) as the Trigger block's
            // bounce-landing distance past its own center in CreateTrace.
            float railExtension = Mathf.Min(grooveRadius * 1.5f, blockSize.y * 0.5f * 0.6f);

            float runningExitY = TerrainStartHeight(start) ?? ResolveStartHeight(start); // world/spawner-local Y of the groove floor the next block's entry must match, unless it's a Trigger block

            for (int i = 0; i < path.Count; i++)
            {
                Vector2Int cell = path[i];
                TrackBlock block = Instantiate(trackBlockPrefab, root.transform);
                block.name = $"Block_{i:00}_{cell.x}_{cell.y}";

                bool isStart = i == 0;
                bool isGoal = i == path.Count - 1;
                CellContentDefinition content = grid.GetContent(cell);
                ITriggerCellContent triggerContent = content as ITriggerCellContent;

                BlockType type = ComputeBlockType(isStart, isGoal, triggerContent);
                Direction inputDir = ComputeInputDirection(path, i);
                Direction outputDir = ComputeOutputDirection(path, i);

                // A curved groove (see 0040) only ever makes sense for a
                // block with a plain, uncapped, through-rolling groove -
                // Normal and, since 0052's follow-up, Trigger (its rail
                // now runs the full block under the
                // XylophoneBlockDecoration pad, so a Trigger cell where
                // the path actually turns must show that turn too,
                // instead of a straight pipe facing the wrong way).
                // Start/Goal are excluded: their entry/exit half is always
                // capped (IClosedEndBlockProfile), which never turns (see
                // TrackBlock.SetCurve's remarks). Straight-through means
                // InputDirection == OutputDirection (the marble keeps
                // travelling the same way, e.g. Up->Up) - NOT Opposite()
                // (that would be a 180° reversal, which doesn't occur on a
                // valid grid path in the first place).
                bool isTurn = (type == BlockType.Normal || type == BlockType.Trigger)
                    && inputDir != Direction.None && outputDir != Direction.None
                    && inputDir != outputDir;

                // Trigger uses the same plain, uncapped groove as Normal
                // (see 0052): its rail runs the full block length, under
                // the XylophoneBlockDecoration pad, rather than being
                // capped like Start/Goal - the marble never rolls through
                // its entry half anyway (see TriggerFallMarbleTrace), so
                // there's nothing physical the cap ever protected.
                IBlockProfile profile = type == BlockType.Start ? new ClosedEndGrooveBlockProfile(grooveRadius, SideWidth, grooveArcSegments, closedAtEntry: true, railExtension)
                    : type == BlockType.Goal ? new ClosedEndGrooveBlockProfile(grooveRadius, SideWidth, grooveArcSegments, closedAtEntry: false, railExtension)
                    : new GrooveBlockProfile(grooveRadius, SideWidth, grooveArcSegments);

                float requestedFallHeight = type == BlockType.Trigger ? triggerContent.FallHeight : 0f;
                InstrumentType instrument = type == BlockType.Trigger ? triggerContent.Instrument : InstrumentType.Xylophone;
                float minFallHeight = MinTriggerFallHeight(instrument);
                float fallHeight = type == BlockType.Trigger ? Mathf.Max(requestedFallHeight, minFallHeight) : 0f;

                if (fallHeight > requestedFallHeight + 1e-4f)
                {
                    Debug.LogWarning($"TrackBlockSpawner: Trigger-Inhalt an {cell} hat FallHeight {requestedFallHeight:0.###}, das Minimum ist {minFallHeight:0.###} (sonst endet die Rille des Vorgaengers unterhalb der Pad-Leiste, auf die die Kugel fallen soll) - es wird mit dem Minimum gebaut.");
                }

                float entryY = runningExitY - fallHeight; // Start/Goal/Normal: fallHeight is always 0 -> perfectly height-matched to the previous block's exit
                float inclinationDegrees = TerrainInclination(cell, type, inputDir, outputDir, blockSize.y) ?? ComputeSurfaceInclination(type, isTurn);
                float drop = blockSize.y * Mathf.Tan(inclinationDegrees * Mathf.Deg2Rad);
                float halfDrop = drop * 0.5f;

                // Solve this block's own Height (body thickness) so that its
                // EntryPointLocal (== profile.EntryPoint + halfDrop, see
                // TrackBlock) lands exactly at entryY WHILE its bottom stays
                // at the shared floor (local Y 0, same for every block, per
                // an earlier ticket's explicit requirement) - i.e. position
                // and Height are set to the SAME value on purpose: since
                // TrackBlock.BottomY is -height in the block's own local
                // space, a transform.localPosition.y of exactly `height`
                // always puts the world-space bottom at 0, regardless of
                // how tall/short this particular block ends up being.
                float localEntryY = profile.EntryPoint(blockSize).y + halfDrop;
                float height = Mathf.Max(entryY - localEntryY, minBlockHeight);

                // Where this block's entry REALLY ended up: identical to
                // entryY, unless minBlockHeight had to clamp the body
                // thickness (a long chain of falls, or one deeper than the
                // track's own startHeight, can ask for a negative one).
                // Everything downstream - the next block's entry, and this
                // block's own marble trace - chains off the height that
                // actually got built rather than the one that was asked
                // for, so a clamp can't tear the marble's path open.
                float actualEntryY = height + localEntryY;
                float effectiveFallHeight = Mathf.Max(runningExitY - actualEntryY, 0f);

                if (actualEntryY > entryY + 1e-4f)
                {
                    Debug.LogWarning($"TrackBlockSpawner: Block {i} bei {cell} muesste auf Hoehe {entryY:0.###} liegen, kann aber wegen minBlockHeight nur auf {actualEntryY:0.###} - die Summe der FallHeights hat die Bodenebene erreicht. startHeight erhoehen oder FallHeight der Trigger-Inhalte senken.");
                }

                Vector3 cellPos = grid.CellToLocalPosition(cell);
                block.transform.localPosition = new Vector3(cellPos.x, height, cellPos.y);

                Material blockMaterial = ResolveBlockMaterial(cell);

                block.Profile = profile;
                block.EdgeRadius = RailEdgeRadius;
                block.Size = blockSize;
                block.Height = height;
                block.Material = blockMaterial;
                block.GrooveMaterial = ResolveGrooveMaterial(cell);

                if (isTurn)
                {
                    block.YawDegrees = 0f; // curved geometry is built directly in grid-axis-aligned local coordinates
                    block.SetCurve(inputDir.ToLocalVector3(), outputDir.ToLocalVector3());
                }
                else
                {
                    block.ClearCurve();
                    block.YawDegrees = ComputeYawDegrees(path, i);
                }

                block.TiltDegrees = inclinationDegrees;

                // The marble travels IN InputDirection to arrive here, so
                // it arrives FROM the opposite side - undo this block's own
                // Yaw to get that side in local space, regardless of which
                // way the block itself faces. Both the fall (see
                // TriggerFallMarbleTrace) and the pad the marble falls onto
                // (XylophoneBlockDecoration) hang off this one vector, so
                // they always agree on where "from" is.
                Vector3 fallSideLocal = Quaternion.Euler(0f, -block.YawDegrees, 0f) * (-inputDir.ToLocalVector3());

                block.SetTrace(CreateTrace(block, type, isTurn, effectiveFallHeight, fallSideLocal, railExtension, instrument));

                // Start/Goal stay silent even with sound content: they sit
                // outside the loop's bar, overlapping the neighbouring laps
                // (see MarbleController.RunTrack/0043).
                SoundTriggerContent soundContent = type == BlockType.Trigger ? content as SoundTriggerContent : null;
                // A Visuals-tab effect (see 0068) also needs the block to
                // trigger - even on a plain Normal cell without any
                // content, so visuals can run on their own beat too.
                bool hasVisualEffect = (type == BlockType.Normal || type == BlockType.Trigger) && grid.GetVisualEffect(cell) != null;
                TriggerBehavior trigger = soundContent != null || hasVisualEffect ? TriggerBehavior.OnEnter : TriggerBehavior.None; // XylophonePadContent alone is visual-only, no trigger
                block.SetDefinition(new BlockDefinition(cell, inputDir, outputDir, actualEntryY, type, fallHeight,
                    inclinationDegrees, trigger, soundContent?.Clip, BlockDefinition.DefaultBiome));

                if (isStart || isGoal)
                {
                    BuildStartGoalDecoration(block, isStart, railExtension);
                }
                else if (type == BlockType.Trigger && showInstrumentPads)
                {
                    // The instrument element is built here, but how it
                    // LOOKS and how it reacts to being hit belongs to the
                    // block's own feedback component (see 0023's rule that
                    // a block decides its own reactions) - this just hands
                    // the two to each other. A block without that
                    // component simply keeps the element's plain material.
                    InstrumentElement element = InstrumentBlockDecoration.Build(instrument, block, fallSideLocal, grooveRadius, SideWidth, blockMaterial);
                    InstrumentPadFeedback feedback = block.GetComponent<InstrumentPadFeedback>();
                    if (feedback != null)
                    {
                        feedback.Attach(element);
                        feedback.HitAnimationEnabled = grid.Level == null || grid.Level.InstrumentHitAnimation; // see 0068 - Visuals tab can switch the pad's own flash/scale-up off
                    }
                }
                else
                {
                    TerrainDecoration.Scatter(block, cell, block.Definition.Biome, grooveRadius, SideWidth, blockSize, terrainDecorationSettings);
                }

                blocks.Add(block);
                runningExitY = actualEntryY - drop; // baseline the next block's entry must match, unless it's a Trigger block
            }

            return new TrackInstance { Path = path, Root = root.transform, Blocks = blocks };
        }

        /// Every currently spawned block (track, preview and filler) whose
        /// cell lies inside `area` - what a SubLevel-wide visual effect
        /// (see 0068/BlockVisualEffectSystem) recolors. Clears `result`
        /// first.
        /// includeFiller: false leaves out the filler terrain (see 0047) of
        /// card-less cells - free and blocked ones - so only blocks
        /// carrying a rail (real tracks + preview grooves) are collected.
        public void CollectBlocksInArea(RectInt area, List<TrackBlock> result, bool includeFiller = true)
        {
            result.Clear();
            foreach (TrackInstance track in tracks)
            {
                foreach (TrackBlock block in track.Blocks)
                {
                    if (block != null && area.Contains(block.Definition.Coord)) result.Add(block);
                }
            }
            if (includeFiller) CollectChildBlocksInArea(fillerRoot, area, result);
            CollectChildBlocksInArea(previewRoot, area, result);
        }

        private readonly List<TrackBlock> childBlockBuffer = new List<TrackBlock>();

        private void CollectChildBlocksInArea(GameObject root, RectInt area, List<TrackBlock> result)
        {
            if (root == null) return;
            root.GetComponentsInChildren(childBlockBuffer);
            foreach (TrackBlock block in childBlockBuffer)
            {
                if (area.Contains(block.Definition.Coord)) result.Add(block);
            }
        }

        /// The TrackBlock spawned at this grid cell, if any track
        /// currently covers it (linear scan - tracks change rarely, this
        /// is only called from MarbleController's per-cell trigger, not
        /// per-frame).
        public TrackBlock GetBlockAt(Vector2Int coord)
        {
            foreach (TrackInstance track in tracks)
            {
                for (int i = 0; i < track.Path.Count; i++)
                {
                    if (track.Path[i] == coord) return i < track.Blocks.Count ? track.Blocks[i] : null;
                }
            }
            return null;
        }

        /// World-space bounds encapsulating every currently spawned block
        /// of tracks belonging to the SubLevel being edited right now (see
        /// 0046) - other SubLevels may well be unlocked and looping
        /// alongside it (see PathGrid.IsInUnlockedSubLevel), but the
        /// guided isometric camera (see CameraModeTransition) should only
        /// ever frame the one the player is actually working on, not
        /// every track ever built. From each block's MeshRenderer.bounds
        /// (already reflecting its real position, yaw and staircase
        /// height). False (bounds left at default) if the active
        /// SubLevel's track isn't currently spawned.
        /// subLevelIndex picks another SubLevel than the edited one (e.g.
        /// the one watched while playing, see 0076); -1 = the active one.
        public bool TryGetTracksWorldBounds(out Bounds bounds, int subLevelIndex = -1)
        {
            bounds = default;
            bool any = false;

            foreach (TrackInstance track in tracks)
            {
                if (!IsInSubLevel(track.Path[0], subLevelIndex)) continue;

                foreach (TrackBlock block in track.Blocks)
                {
                    if (block == null) continue;
                    Renderer renderer = block.GetComponent<Renderer>();
                    if (renderer == null) continue;

                    if (!any) { bounds = renderer.bounds; any = true; }
                    else bounds.Encapsulate(renderer.bounds);
                }
            }

            return any;
        }

        /// Like TryGetTracksWorldBounds, but independent of where the
        /// grow/shrink animation (see GrowToGameplay/ShrinkToFlat) currently
        /// has the blocks: finalBounds is where the active SubLevel's
        /// blocks end up at their real gameplay heights, flatTopY the world
        /// Y of their top surface while sunk to flatStartHeight.
        /// CameraModeTransition pivots its 2D<->3D swing on exactly that
        /// top surface, so the swing and the block growth stay in step.
        public bool TryGetTracksTopHeights(out Bounds finalBounds, out float flatTopY, int subLevelIndex = -1)
        {
            finalBounds = default;
            flatTopY = 0f;
            bool any = false;

            foreach (TrackInstance track in tracks)
            {
                if (!IsInSubLevel(track.Path[0], subLevelIndex)) continue;

                foreach (TrackBlock block in track.Blocks)
                {
                    if (block == null) continue;
                    Renderer renderer = block.GetComponent<Renderer>();
                    if (renderer == null) continue;

                    float localY = block.transform.localPosition.y;
                    Bounds final = renderer.bounds;
                    final.center += LocalYToWorld(block.transform, block.Height - localY);
                    float flatTop = renderer.bounds.max.y + LocalYToWorld(block.transform, flatStartHeight - localY).y;

                    if (!any) { finalBounds = final; flatTopY = flatTop; any = true; }
                    else { finalBounds.Encapsulate(final); flatTopY = Mathf.Max(flatTopY, flatTop); }
                }
            }

            return any;
        }

        private readonly List<TrackBlock> topSurfaceBuffer = new List<TrackBlock>();

        /// The top surface of a whole SubLevel at its final gameplay
        /// heights: every spawned block inside the SubLevel's area - track,
        /// preview AND filler terrain (free and blocked cells) - contributes
        /// only its top face (full X/Z footprint, Y = its own top), so the
        /// result spans from the leftmost to the rightmost block but
        /// vertically only from the lowest to the highest top. The block
        /// columns below that surface are deliberately left out: the guided
        /// overview (see CameraModeTransition) frames what the player looks
        /// at - the tops - not how deep the staircase reaches.
        /// subLevelIndex -1 = the active SubLevel.
        public bool TryGetSubLevelTopSurface(out Bounds topSurface, int subLevelIndex = -1)
        {
            topSurface = default;
            bool any = false;

            RectInt area = grid == null ? new RectInt(int.MinValue / 2, int.MinValue / 2, int.MaxValue, int.MaxValue)
                : subLevelIndex < 0 ? grid.ActiveSubLevelArea
                : grid.GetSubLevelArea(subLevelIndex);

            CollectBlocksInArea(area, topSurfaceBuffer);
            foreach (TrackBlock block in topSurfaceBuffer)
            {
                if (block == null || !block.gameObject.activeInHierarchy) continue;
                Renderer renderer = block.GetComponent<Renderer>();
                if (renderer == null || !renderer.enabled) continue;

                Bounds b = renderer.bounds;
                float topY = b.max.y + LocalYToWorld(block.transform, block.Height - block.transform.localPosition.y).y;
                Bounds top = new Bounds(new Vector3(b.center.x, topY, b.center.z), new Vector3(b.size.x, 0f, b.size.z));

                if (!any) { topSurface = top; any = true; }
                else topSurface.Encapsulate(top);
            }
            topSurfaceBuffer.Clear();

            // Seamless Terrain (see 0088): hills of a terrain puzzle can rise
            // above the (hidden) filler blocks' tops - final heights.
            if (seamlessTerrain != null && any && seamlessTerrain.TryGetHeightRange(area, out float terrainMin, out float terrainMax))
            {
                float scale = transform.lossyScale.y;
                float baseY = transform.position.y;
                Vector3 center = topSurface.center;
                topSurface.Encapsulate(new Vector3(center.x, baseY + terrainMin * scale, center.z));
                topSurface.Encapsulate(new Vector3(center.x, baseY + terrainMax * scale, center.z));
            }

            return any;
        }

        /// Whether a track starting at this cell belongs to the given
        /// SubLevel - -1 (or a level without SubLevels) means the one
        /// being edited (PathGrid.IsInActiveSubLevel).
        private bool IsInSubLevel(Vector2Int start, int subLevelIndex)
        {
            if (grid == null) return true;
            if (subLevelIndex < 0 || grid.SubLevelCount == 0) return grid.IsInActiveSubLevel(start);
            return grid.TryGetSubLevelIndexAt(start, out int index) && index == subLevelIndex;
        }

        private static Vector3 LocalYToWorld(Transform block, float localDeltaY)
        {
            Vector3 local = new Vector3(0f, localDeltaY, 0f);
            return block.parent != null ? block.parent.TransformVector(local) : local;
        }

        private TrackInstance FindTrackByStart(Vector2Int start)
        {
            foreach (TrackInstance track in tracks)
            {
                if (track.Path[0] == start) return track;
            }
            return null;
        }

        private static IReadOnlyList<Vector2Int> FindPathByStart(List<IReadOnlyList<Vector2Int>> paths, Vector2Int start)
        {
            foreach (IReadOnlyList<Vector2Int> path in paths)
            {
                if (path[0] == start) return path;
            }
            return null;
        }

        private static bool PathEquals(IReadOnlyList<Vector2Int> a, IReadOnlyList<Vector2Int> b)
        {
            if (a == null || b == null) return a == b;
            if (a.Count != b.Count) return false;

            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        private static Material CreateMaterial(Color color)
        {
            Shader shader = RuntimeShaders.Lit; // not Shader.Find - see RuntimeShaders (shader stripping in builds)

            Material material = new Material(shader);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            else material.color = color;
            return material;
        }

        private readonly List<Renderer> cardRendererBuffer = new List<Renderer>();
        private const float CardPipeClearance = 0.01f; // gap between a card's groove floor and its cell's base block - see BuildCardBlock

        /// This cell's own block material (see 0050): sharedMaterial,
        /// unless the cell resolves to a color of its own (see
        /// PathGrid.GetBlockColorOverride - Custom Block Color, instrument
        /// color or SubLevel default color; never the card's), in which
        /// case a Material for that exact color is lazily created and
        /// cached - reused by every other cell with the SAME color rather
        /// than allocating one Material instance per cell.
        /// Used for the block's own body (BuildTrack/BuildFillerBlock and
        /// the planning view's card blocks) and a Trigger block's pad base
        /// (XylophoneBlockDecoration) - the groove and tunnel-interior
        /// colors stay global.
        ///
        /// A body material set in the Visuals tab (BlockColorSettings,
        /// see 0074) is used as-is, or - when the cell resolves to a color -
        /// as a cached copy tinted with that color.
        private Material ResolveBlockMaterial(Vector2Int cell)
        {
            Material customMaterial = grid.GetBlockSettings(cell)?.Material;
            if (customMaterial != null)
            {
                Color? tint = grid.GetBlockColorOverride(cell);
                if (!tint.HasValue) return customMaterial;

                var key = (customMaterial, tint.Value);
                if (!tintedMaterialCache.TryGetValue(key, out Material tinted) || tinted == null)
                {
                    tinted = new Material(customMaterial) { name = $"{customMaterial.name} (tinted)" };
                    if (tinted.HasProperty("_BaseColor")) tinted.SetColor("_BaseColor", tint.Value);
                    else if (tinted.HasProperty("_Color")) tinted.color = tint.Value;
                    tintedMaterialCache[key] = tinted;
                }
                return tinted;
            }

            Color? overrideColor = grid.GetBlockColorOverride(cell);
            if (!overrideColor.HasValue) return sharedMaterial;

            Color color = overrideColor.Value;
            if (!overrideMaterialCache.TryGetValue(color, out Material material))
            {
                material = CreateMaterial(color);
                overrideMaterialCache[color] = material;
            }
            return material;
        }

        /// Groove material of this cell's block: the Visuals tab's groove
        /// material of its SubLevel/level (see 0074), else the global
        /// groove color.
        private Material ResolveGrooveMaterial(Vector2Int cell)
        {
            Material custom = grid.GetBlockSettings(cell)?.GrooveMaterial;
            return custom != null ? custom : sharedGrooveMaterial;
        }

        /// Rounded top edges of every block (Visuals tab, see 0074) - 0
        /// without a level.
        private float BlockEdgeRadius => grid.Level != null ? grid.Level.BlockEdgeRadius : 0f;

        /// Seamless Terrain (see 0088): rail blocks keep sharp top edges -
        /// a rounded rim would dip below the terrain pinned to their
        /// shoulders and notch the groove at every block joint.
        private float RailEdgeRadius => Seamless ? 0f : BlockEdgeRadius;
    }
}
