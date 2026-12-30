using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Phase 5 of the terrain-first workflow (ticket 0085): cuts the
    /// authored terrain (TerrainAuthoringData) into the terrain puzzle's
    /// blocks - one TerrainBlockData per cell, through the same
    /// TerrainBlockGenerator.Slice the old random generator used,
    /// so everything downstream (placement, swapping, stars, compatibility,
    /// card markers) works unchanged.
    ///
    /// Each block keeps: its geometry (the authored samples of its cell -
    /// neighbours share their edge samples, so the original arrangement
    /// rebuilds the terrain exactly), its grid position (OriginalCell), the
    /// track block it carries (pipe, openings, entry/exit side, on the
    /// original path), its four edge profiles (GetEdgeProfile) and its
    /// features per sample (Track inside the rail corridor, else Ground).
    ///
    /// Heights follow the puzzle's convention: relative to the block's
    /// reference - the groove floor where the marble enters in the original
    /// solution (TrackConstraintSolver's EntryY), at the cell center for a
    /// Start, the groove level of a preview card, or the terrain at the
    /// center for a block without a track - and the game adds the groove
    /// radius back (SeamlessTerrain.Input.HeightmapLift). So: absolute =
    /// reference + relative + grooveRadius = the authored height.
    ///
    /// Functional and visual compatibility stay separate: the blocks carry
    /// no drops of their own (every opening at relative 0) - the track
    /// system alone decides the track's heights, including the slope of
    /// straight blocks, which the validator's chain adds by travel
    /// direction (TerrainPuzzleData.StraightTrackDrop). The terrain only
    /// decides whether neighbours LOOK right (seams).
    /// </summary>
    public static class AuthoredTerrainSlicer
    {
        public sealed class Result
        {
            public bool Success;
            public string Error;
            public List<TerrainBlockData> Blocks;
            public int[] Placement;
            public float LowestTrackLevel = float.PositiveInfinity;
            public int TrackCount;
            public int FeatureCount;    // local features copied into the blocks (ticket 0090, Phase 4)
            public int RiverPieceCount; // river pieces copied into the blocks
            public List<TerrainSlotFeatures> SlotFeatures = new List<TerrainSlotFeatures>(); // features of cells without a block (15-Puzzle free slots)
        }

        public static Result Slice(TerrainAuthoringData data, TrackLayout layout, TerrainPuzzleContext context, TerrainCellPipe[] pipes)
        {
            Result result = new Result();
            if (data == null || !data.HasTerrain) { result.Error = "Es gibt noch kein Terrain."; return result; }
            if (!data.Matches(context.Width, context.Height) || layout.Width != context.Width || layout.Height != context.Height)
            { result.Error = "Terrain, Strecke und Grid haben unterschiedliche Größen – Basis-Terrain neu erzeugen."; return result; }
            if (pipes == null || pipes.Length != context.CellCount) { result.Error = "Die Karten passen nicht zur Grid-Größe."; return result; }
            if (layout.Tracks.Count == 0) { result.Error = "Keine vollständige Strecke von Start bis Ziel – die Blöcke werden aus der gelösten Strecke geschnitten."; return result; }

            int steps = data.StepsPerCell;
            // The lattice the terrain WAS generated on (data.StepsPerCell) -
            // the settings' stepsPerCell may have changed since.
            TerrainRailFrame frame = BaseTerrainGenerator.ComputeRailFrame(layout, steps, data.Settings.railShoulderWidth, data.CellSize);

            // Rivers (ticket 0090, Phase 4): the blocks are cut from the
            // surface WITH the river beds (the heightmap itself stays as
            // authored), never under the track.
            TerrainFeatureCorridor corridor = data.Features.PathCount > 0 ? TerrainFeatureCorridor.Build(layout, data) : null;
            TerrainAuthoringData surface = corridor != null ? data.CreateSurfaceView(corridor) : data;
            try
            {
                return Slice(data, surface, corridor, layout, context, pipes, frame, result);
            }
            finally
            {
                if (surface != data)
                {
                    if (Application.isPlaying) Object.Destroy(surface);
                    else Object.DestroyImmediate(surface);
                }
            }
        }

        private static Result Slice(TerrainAuthoringData data, TerrainAuthoringData surface, TerrainFeatureCorridor corridor, TrackLayout layout,
            TerrainPuzzleContext context, TerrainCellPipe[] pipes, TerrainRailFrame frame, Result result)
        {
            float radius = layout.Settings.GrooveRadius;
            int steps = data.StepsPerCell;

            // The landscape: the authored samples themselves, in the
            // groove-floor convention (see summary); river samples marked
            // (TerrainFeature.River), so the edge profiles show rivers too.
            TerrainHeightfield field = new TerrainHeightfield(context.Width, context.Height, steps + 1);
            for (int k = 0; k < field.Heights.Length; k++)
            {
                field.Heights[k] = surface.Heights[k] - radius;
                field.Features[k] = frame.Pinned[k] ? TerrainFeature.Track
                    : surface.WaterAt(k) > TerrainRiverGeometry.WetThreshold ? TerrainFeature.River
                    : TerrainFeature.Ground;
            }

            // The track facts of the original solution.
            TerrainGenerationResult generation = new TerrainGenerationResult
            {
                Field = field,
                TrackCells = new TerrainTrackCell[context.CellCount],
                Success = true
            };
            foreach (IReadOnlyList<TrackBlockSolution> track in layout.Tracks)
            {
                List<Vector2Int> path = new List<Vector2Int>();
                for (int i = 0; i < track.Count; i++)
                {
                    TrackBlockSolution block = track[i];
                    path.Add(block.Cell);
                    int index = context.Index(block.Cell);
                    Direction entrySide = i > 0 ? block.InputDirection.Opposite() : Direction.None;
                    Direction exitSide = i < track.Count - 1 ? block.OutputDirection : Direction.None;

                    Vector2 referencePoint = entrySide != Direction.None ? 0.5f * data.CellSize * Offset(entrySide) : Vector2.zero;
                    layout.TryGetShoulderHeight(block.Cell, referencePoint, out float shoulder);
                    TerrainTrackCell cell = new TerrainTrackCell
                    {
                        HasTrack = true,
                        OnPath = true,
                        EntrySide = entrySide,
                        ExitSide = exitSide,
                        Reference = shoulder - radius
                    };
                    SetFlatSides(cell, pipes[index].Connections);
                    generation.TrackCells[index] = cell;
                    result.LowestTrackLevel = Mathf.Min(result.LowestTrackLevel, Mathf.Min(block.EntryY, block.ExitY));
                }
                generation.OriginalPaths.Add(path);
            }

            // Cards no complete track uses: a flat groove at their own level.
            foreach (TrackLayoutCell rail in layout.Cells)
            {
                if (!rail.IsPreview) continue;
                int index = context.Index(rail.Cell);
                TerrainTrackCell cell = new TerrainTrackCell { HasTrack = true, Reference = rail.PreviewHeight - radius };
                SetFlatSides(cell, pipes[index].Connections);
                generation.TrackCells[index] = cell;
            }

            result.Blocks = TerrainBlockGenerator.Slice(context, pipes, generation, out result.Placement);
            result.TrackCount = layout.Tracks.Count;

            // The features travel with their blocks (ticket 0090, Phase 4).
            TerrainBlockFeatureCutter.Attach(result.Blocks, data, surface, corridor, radius, result.SlotFeatures);
            foreach (TerrainBlockData block in result.Blocks)
            {
                result.FeatureCount += block.FeatureSnapshot.Instances.Count;
                result.RiverPieceCount += block.FeatureSnapshot.Rivers.Count;
            }
            foreach (TerrainSlotFeatures slot in result.SlotFeatures)
            {
                result.FeatureCount += slot.Features.Instances.Count;
                result.RiverPieceCount += slot.Features.Rivers.Count;
            }
            result.Success = true;
            return result;
        }

        /// Every opening at relative 0: the terrain block adds no drop.
        private static void SetFlatSides(TerrainTrackCell cell, Direction connections)
        {
            foreach (Direction side in DirectionExtensions.All)
            {
                if ((connections & side) != 0) cell.SideHeights[TerrainBlockData.SideIndex(side)] = 0f;
            }
        }

        private static Vector2 Offset(Direction side)
        {
            Vector3 v = side.ToLocalVector3();
            return new Vector2(v.x, v.z);
        }
    }
}
