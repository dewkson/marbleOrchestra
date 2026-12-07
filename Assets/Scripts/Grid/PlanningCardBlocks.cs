using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The 2D planning view's cards as flat 3D blocks (see 0077): every
    /// card - and every blocked cell's stand-in - gets a flat TrackBlock
    /// below it, built by TrackBlockSpawner exactly like the 3D block that
    /// replaces it at Play, so the plan is the top view of the track and
    /// the switch to 3D only has to let the blocks grow.
    /// Each card block is a child of its card's (or blocked cell's)
    /// GameObject, so dragging, swapping, 15-Puzzle slides, SubLevel
    /// switches and hiding the whole grid all take it along for free. The
    /// card's own PipeVisual then only draws what lies on top (frame,
    /// Start/Ziel label, picture) - see PipeVisual.SetBlockFace.
    /// A card keeps its block for good: its shape comes from the card's
    /// own openings, and its color from the card or from its SubLevel,
    /// which a card never leaves.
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

                    PathPipe pipe = grid.GetPipe(cell);
                    if (pipe != null)
                    {
                        Add(spawner.BuildCardBlock(pipe.transform, cell, pipe.Definition), pipe.Visual);
                        continue;
                    }

                    PipeVisual blocked = grid.GetBlockedVisual(cell);
                    if (blocked != null) Add(spawner.BuildCardBlock(blocked.transform, cell, null), blocked);
                }
            }

            SetVisible(visible);
        }

        private void Add(TrackBlock block, PipeVisual visual)
        {
            if (block == null) return;
            block.GetComponentsInChildren(true, rendererBuffer);
            renderers.AddRange(rendererBuffer);
            if (visual != null) visual.SetBlockFace(true);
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
