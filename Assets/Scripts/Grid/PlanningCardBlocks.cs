using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The 2D planning view as flat 3D blocks (see 0077), built by
    /// TrackBlockSpawner exactly like the 3D blocks that replace them at
    /// Play, so the plan is the top view of the track and the switch to 3D
    /// only has to let the blocks grow.
    /// Two layers, so a block's color belongs to its CELL, never to a card:
    /// - Every cell - free, blocked, instrument or covered by a card - gets
    ///   a flat base block in its own color (see PathGrid.GetCellBase and
    ///   GetBlockColorOverride). It never moves, so a card sliding off a
    ///   cell leaves the cell's color behind, and a card sliding onto an
    ///   instrument cell doesn't mix with it.
    /// - Every card only carries its pipe shape: the groove (plus the
    ///   Start/Goal hole) without any body, as a child of the card, so
    ///   dragging, swapping, 15-Puzzle slides take it along. The card's own
    ///   PipeVisual draws the frame on top - see PipeVisual.SetBlockFace.
    /// In a terrain puzzle cut from an authored terrain, a 15-Puzzle's
    /// true gaps - cells without a block even in the solution - also get
    /// the terrain view of their cell while empty (see 0084 and
    /// PathGrid.SetSlotTerrainImage); the cards carry their own (see
    /// TerrainCardMarker). Any other cell stays a dark slot when empty: its
    /// terrain would show which card belongs there.
    /// Both are children of grid objects that SubLevel switches and hiding
    /// the whole grid already handle.
    /// Lives next to TrackBlockSpawner, which adds it in Awake; builds in
    /// Start, once PathGrid (Awake) has built the level.
    /// </summary>
    public class PlanningCardBlocks : MonoBehaviour
    {
        private TrackBlockSpawner spawner;
        private PathGrid grid;
        private readonly List<Renderer> renderers = new List<Renderer>();
        private readonly List<Renderer> rendererBuffer = new List<Renderer>();
        private bool visible = true;

        public void Init(TrackBlockSpawner owner, PathGrid pathGrid)
        {
            spawner = owner;
            grid = pathGrid;
        }

        private void Start()
        {
            BuildAll();
        }

        private void BuildAll()
        {
            if (spawner == null || grid == null || grid.Level == null) return;

            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    Vector2Int cell = new Vector2Int(x, y);

                    Transform cellBase = grid.GetCellBase(cell);
                    if (cellBase != null) Add(spawner.BuildCardBlock(cellBase, cell, null));

                    PathPipe pipe = grid.GetPipe(cell);
                    if (pipe != null)
                    {
                        Add(spawner.BuildCardBlock(pipe.transform, cell, pipe.Definition, pipeShapeOnly: true));
                        if (pipe.Visual != null) pipe.Visual.SetBlockFace(true); // even without a pipe shape: the card stays transparent
                    }

                    PipeVisual blocked = grid.GetBlockedVisual(cell);
                    if (blocked != null) blocked.SetBlockFace(true);
                }
            }

            BuildSlotTerrain();
            SetVisible(visible);
        }

        /// The authored landscape of the 15-Puzzle's true gaps, for their
        /// empty slot - as the game shows it there (with the river beds
        /// carved in, see TrackBlockSpawner.BuildSeamlessTerrain).
        private void BuildSlotTerrain()
        {
            if (!grid.IsTerrainPuzzle || grid.Level.TerrainPuzzle == null || !grid.Level.TerrainPuzzle.FromAuthoredTerrain) return;
            TerrainAuthoringData authored = grid.Level.TerrainAuthoring;
            if (authored == null || !authored.Matches(grid.Width, grid.Height)) return;

            HashSet<Vector2Int> gaps = grid.Level.TerrainPuzzle.GetCellsWithoutOriginalBlock();
            TerrainAuthoringData surface = null;
            try
            {
                for (int y = 0; y < grid.Height; y++)
                {
                    for (int x = 0; x < grid.Width; x++)
                    {
                        Vector2Int cell = new Vector2Int(x, y);
                        if (!grid.HasSlotVisual(cell) || !gaps.Contains(cell)) continue;
                        if (surface == null) surface = authored.Features.PathCount > 0 ? authored.CreateSurfaceView(null) : authored;
                        grid.SetSlotTerrainImage(cell, TerrainCardImage.FromTerrain(surface, cell, spawner.GrooveRadius));
                    }
                }
            }
            finally
            {
                if (surface != null && surface != authored) Destroy(surface);
            }
        }

        private void Add(TrackBlock block)
        {
            if (block == null) return;
            block.GetComponentsInChildren(true, rendererBuffer);
            renderers.AddRange(rendererBuffer);
        }

        /// Toggles the renderers only, not the GameObjects: a TrackBlock
        /// rebuilds its whole mesh in OnEnable, which every Play/Stop would
        /// otherwise trigger for every card.
        public void SetVisible(bool show)
        {
            visible = show;
            foreach (Renderer renderer in renderers)
            {
                if (renderer != null) renderer.enabled = show;
            }
        }
    }
}
