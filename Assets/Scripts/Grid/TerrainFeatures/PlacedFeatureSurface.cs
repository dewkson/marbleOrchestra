using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The terrain puzzle as a feature surface (ticket 0090, Phase 4): the
    /// features a block carries (TerrainBlockData.FeatureSnapshot) are drawn
    /// on the cell the block lies on NOW - so they travel with their block
    /// while their data (id, OriginalCell, position relative to the cell's
    /// center) never changes. In the original arrangement every feature is
    /// back where it was authored.
    ///
    /// - Position: the current cell's center + the instance's local position
    ///   (scaled if this space's cell size differs from the authored one).
    /// - Height: the surface there - `height` (the game's SeamlessTerrain),
    ///   or, without it or where it has no answer, the heightmap of the
    ///   block lying there (placed reference + relative height + lift).
    /// - Water: each river piece at the block's placed reference + lift -
    ///   it rises and falls with its block like the block's terrain.
    ///
    /// - Free slots (IncludeFreeSlots): the features of a cell cut without a
    ///   block (TerrainPuzzleData.SlotFeatures) on that cell while no block
    ///   lies there - like the authored landscape the game shows there. Only
    ///   with a real surface (`height`): water at 0 + lift.
    ///
    /// Cell centers: (cell + CenterShift) * CellSize - the spawner's space
    /// has its cell centers on whole multiples (shift 0), the editor's
    /// arrangement preview has its cell corners there (shift 0.5).
    /// </summary>
    public sealed class PlacedFeatureSurface : ITerrainFeatureSurface
    {
        private readonly TerrainPuzzleData puzzle;
        private readonly int[] placement;
        private readonly float[] reference;
        private readonly int width;
        private readonly int heightCells;
        private readonly Func<Vector2, float> height;
        private readonly Dictionary<Vector2Int, int> currentIndexOf = new Dictionary<Vector2Int, int>();
        private readonly Dictionary<Vector2Int, TerrainBlockFeatures> freeSlots = new Dictionary<Vector2Int, TerrainBlockFeatures>();

        public readonly float CellSize;
        public readonly float CenterShift;
        public readonly float Lift;

        /// `evaluation`: the arrangement (its Placement and PlacedReference,
        /// see TerrainCompatibilityValidator.Evaluate). `lift`: added to the
        /// blocks' groove-floor heights (SeamlessTerrain.Input.HeightmapLift
        /// in the game, 0 in the editor preview). `height`: the actual
        /// surface, NaN = unknown there. `includeFreeSlots`: also draw the
        /// features of free slots that are empty now (needs `height`).
        public PlacedFeatureSurface(TerrainPuzzleData puzzle, TerrainArrangementEvaluation evaluation, int width, float cellSize,
            float centerShift = 0f, float lift = 0f, Func<Vector2, float> height = null, bool includeFreeSlots = false)
        {
            this.puzzle = puzzle;
            placement = evaluation?.Placement ?? new int[0];
            reference = evaluation?.PlacedReference ?? new float[0];
            this.width = Mathf.Max(1, width);
            heightCells = placement.Length / this.width;
            this.height = height;
            CellSize = cellSize;
            CenterShift = centerShift;
            Lift = lift;

            for (int index = 0; index < placement.Length; index++)
            {
                TerrainBlockData block = BlockAt(index);
                if (block != null) currentIndexOf[block.OriginalCell] = index;
            }

            if (includeFreeSlots && height != null && puzzle != null)
            {
                foreach (TerrainSlotFeatures slot in puzzle.SlotFeatures)
                {
                    Vector2Int cell = slot.Cell;
                    int index = cell.y * this.width + cell.x;
                    if (cell.x < 0 || cell.y < 0 || cell.x >= this.width || index >= placement.Length || BlockAt(index) != null) continue;
                    freeSlots[cell] = slot.Features;
                }
            }
        }

        /// The free slots that are empty now, with their features (see
        /// includeFreeSlots).
        public IReadOnlyDictionary<Vector2Int, TerrainBlockFeatures> VisibleFreeSlots => freeSlots;

        public int CellCount => placement.Length;

        public TerrainBlockData BlockAt(int index) =>
            puzzle != null && index >= 0 && index < placement.Length ? puzzle.GetBlock(placement[index]) : null;

        public Vector2Int CellOf(int index) => new Vector2Int(index % width, index / width);

        public Vector2 CellCenter(Vector2Int cell) => new Vector2((cell.x + CenterShift) * CellSize, (cell.y + CenterShift) * CellSize);

        /// The cell the block cut from `originalCell` lies on now.
        public bool TryGetCurrentCell(Vector2Int originalCell, out Vector2Int cell)
        {
            bool found = currentIndexOf.TryGetValue(originalCell, out int index);
            cell = found ? CellOf(index) : default;
            return found;
        }

        /// This space's cell size over the authored one the block's feature
        /// positions are measured in.
        public float ScaleOf(TerrainBlockData block) => ScaleOf(block?.FeatureSnapshot);

        public float ScaleOf(TerrainBlockFeatures snapshot)
        {
            float authored = snapshot != null ? snapshot.CellSize : 0f;
            return authored > 0f ? CellSize / authored : 1f;
        }

        public bool TryResolve(TerrainFeatureInstance instance, out Vector3 position, out Vector3 normal)
        {
            position = default;
            normal = Vector3.up;
            if (instance == null) return false;
            Vector2 xz;
            if (currentIndexOf.TryGetValue(instance.OriginalCell, out int index))
                xz = CellCenter(CellOf(index)) + instance.LocalPosition * ScaleOf(BlockAt(index));
            else if (freeSlots.TryGetValue(instance.OriginalCell, out TerrainBlockFeatures slot))
                xz = CellCenter(instance.OriginalCell) + instance.LocalPosition * ScaleOf(slot);
            else return false;

            float y = HeightAt(xz);
            if (float.IsNaN(y)) return false;
            normal = NormalAt(xz, y);
            float offset = instance.HeightOffset + (instance.Definition != null ? instance.Definition.Placement.surfaceOffset : 0f);
            position = new Vector3(xz.x, y, xz.y) + normal * offset;
            return true;
        }

        /// Whole rivers are not drawn here - only the pieces the blocks carry
        /// (BuildPieceMesh).
        public Mesh BuildPathMesh(TerrainPathFeature path, Mesh reuse) => null;

        /// The water of one river piece of the block on cell `index`.
        public Mesh BuildPieceMesh(TerrainBlockRiverPiece piece, int index, Mesh reuse = null)
        {
            if (piece == null || piece.PointCount < 2 || index < 0 || index >= reference.Length || float.IsNaN(reference[index])) return null;
            Vector2 center = CellCenter(CellOf(index));
            Vector3 offset = new Vector3(center.x, reference[index] + Lift, center.y);
            return TerrainRiverGeometry.BuildRibbon(piece.Points, piece.Tangents, piece.Levels, piece.Distances, piece.Dry,
                piece.Width, offset, ScaleOf(BlockAt(index)), reuse, $"River#{piece.FeatureId}.{piece.Order}");
        }

        /// The water of one river piece of an empty free slot (levels relative to 0).
        public Mesh BuildFreeSlotPieceMesh(TerrainBlockRiverPiece piece, Vector2Int cell, Mesh reuse = null)
        {
            if (piece == null || piece.PointCount < 2 || !freeSlots.TryGetValue(cell, out TerrainBlockFeatures slot)) return null;
            Vector2 center = CellCenter(cell);
            return TerrainRiverGeometry.BuildRibbon(piece.Points, piece.Tangents, piece.Levels, piece.Distances, piece.Dry,
                piece.Width, new Vector3(center.x, Lift, center.y), ScaleOf(slot), reuse, $"River#{piece.FeatureId}.{piece.Order}");
        }

        /// The bed band of one river piece of the block on cell `index`
        /// (ticket 0090, Phase 5) - draped on this surface.
        public Mesh BuildBedMesh(TerrainBlockRiverPiece piece, int index, Mesh reuse = null)
        {
            if (piece == null || index < 0 || index >= placement.Length) return null;
            return BedOf(piece, CellCenter(CellOf(index)), ScaleOf(BlockAt(index)), reuse);
        }

        /// The bed band of one river piece of an empty free slot.
        public Mesh BuildFreeSlotBedMesh(TerrainBlockRiverPiece piece, Vector2Int cell, Mesh reuse = null)
        {
            if (piece == null || !freeSlots.TryGetValue(cell, out TerrainBlockFeatures slot)) return null;
            return BedOf(piece, CellCenter(cell), ScaleOf(slot), reuse);
        }

        private Mesh BedOf(TerrainBlockRiverPiece piece, Vector2 center, float scale, Mesh reuse)
        {
            TerrainFeatureDefinition definition = piece.Definition;
            if (definition != null && !definition.ShowBed) return null;
            float width = piece.Width + TerrainRiverGeometry.BankWidth(definition);
            return TerrainRiverBed.BuildRibbon(piece.Points, piece.Tangents, piece.Distances, piece.Dry, width, center, scale, HeightAt, reuse,
                $"RiverBed#{piece.FeatureId}.{piece.Order}");
        }

        /// The bridge of one river piece of the block on cell `index`, where
        /// the river passes under the track (TerrainRiverBridge) - null if
        /// it doesn't. Free slots carry no track, so no bridge either.
        public Mesh BuildBridgeMesh(TerrainBlockRiverPiece piece, int index, Mesh reuse = null)
        {
            if (piece == null || index < 0 || index >= reference.Length || float.IsNaN(reference[index])) return null;
            TerrainBlockData block = BlockAt(index);
            if (block == null) return null;
            float scale = ScaleOf(block);
            return TerrainRiverBridge.Build(piece, block.Connections, CellSize / scale, CellCenter(CellOf(index)), scale, reference[index] + Lift, HeightAt, reuse,
                $"RiverBridge#{piece.FeatureId}.{piece.Order}");
        }

        /// The surface height at a position in this space - NaN off every block.
        public float HeightAt(Vector2 xz)
        {
            if (height != null)
            {
                float y = height(xz);
                if (!float.IsNaN(y)) return y;
            }

            Vector2Int cell = new Vector2Int(Mathf.FloorToInt(xz.x / CellSize - CenterShift + 0.5f), Mathf.FloorToInt(xz.y / CellSize - CenterShift + 0.5f));
            if (cell.x < 0 || cell.y < 0 || cell.x >= width || cell.y >= heightCells) return float.NaN;
            int index = cell.y * width + cell.x;
            TerrainBlockData block = BlockAt(index);
            if (block == null || index >= reference.Length || float.IsNaN(reference[index])) return float.NaN;

            Vector2 center = CellCenter(cell);
            float u = (xz.x - center.x) / CellSize + 0.5f;
            float v = (xz.y - center.y) / CellSize + 0.5f;
            return reference[index] + SampleBlock(block, u, v) + Lift;
        }

        private Vector3 NormalAt(Vector2 xz, float y)
        {
            float e = 0.05f * CellSize;
            float Sample(Vector2 p)
            {
                float h = HeightAt(p);
                return float.IsNaN(h) ? y : h;
            }
            float dx = Sample(xz + new Vector2(e, 0f)) - Sample(xz - new Vector2(e, 0f));
            float dz = Sample(xz + new Vector2(0f, e)) - Sample(xz - new Vector2(0f, e));
            return new Vector3(-dx, 2f * e, -dz).normalized;
        }

        /// Bilinear sample of a block's own heightmap (samples edge to edge, u, v in 0..1).
        private static float SampleBlock(TerrainBlockData block, float u, float v)
        {
            int n = block.Resolution;
            if (n < 2) return n == 1 ? block.GetHeight(0, 0) : 0f;
            float fi = Mathf.Clamp01(u) * (n - 1);
            float fj = Mathf.Clamp01(v) * (n - 1);
            int i0 = Mathf.Min(Mathf.FloorToInt(fi), n - 2);
            int j0 = Mathf.Min(Mathf.FloorToInt(fj), n - 2);
            float ti = fi - i0, tj = fj - j0;
            float bottom = Mathf.Lerp(block.GetHeight(i0, j0), block.GetHeight(i0 + 1, j0), ti);
            float top = Mathf.Lerp(block.GetHeight(i0, j0 + 1), block.GetHeight(i0 + 1, j0 + 1), ti);
            return Mathf.Lerp(bottom, top, tj);
        }
    }
}
