using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>What a TerrainFeatureIssue is about (ticket 0090, Phase 5).</summary>
    public enum TerrainFeatureIssueKind
    {
        Identity,   // an id twice, two pieces of a river with the same order
        Position,   // a feature stored in the wrong block, or outside its cell
        Order,      // a river's pieces don't follow each other (wrong side / cell)
        Edge,       // a river is interrupted at a cell border (arrangement) or its pieces don't meet (cut)
        Step,       // the water level jumps at a cell border
        Incomplete  // a piece of a river is missing, or it starts/ends at an open border
    }

    /// <summary>One problem the TerrainFeatureValidator found.</summary>
    public readonly struct TerrainFeatureIssue
    {
        public readonly TerrainFeatureIssueKind Kind;
        public readonly int FeatureId;
        public readonly Vector2Int Cell;      // where it shows (cut: original cell, arrangement: current cell)
        public readonly Vector2Int Neighbour; // the other cell of an edge problem, else = Cell
        public readonly string Message;       // German, for the editor and the game's hint

        public TerrainFeatureIssue(TerrainFeatureIssueKind kind, int featureId, Vector2Int cell, Vector2Int neighbour, string message)
        {
            Kind = kind;
            FeatureId = featureId;
            Cell = cell;
            Neighbour = neighbour;
            Message = message;
        }

        public override string ToString() => Message;
    }

    /// <summary>The result of one TerrainFeatureValidator check.</summary>
    public sealed class TerrainFeatureReport
    {
        public readonly List<TerrainFeatureIssue> Issues = new List<TerrainFeatureIssue>();
        public int InstanceCount;
        public int RiverCount;
        public int PieceCount;
        public int Displaced; // arrangement: local features not on their original cell (information, not an issue)

        public bool IsValid => Issues.Count == 0;

        /// The first issue touching `area`, or null.
        public TerrainFeatureIssue? FirstIn(RectInt area)
        {
            foreach (TerrainFeatureIssue issue in Issues)
                if (area.Contains(issue.Cell) || area.Contains(issue.Neighbour)) return issue;
            return null;
        }

        internal void Add(TerrainFeatureIssueKind kind, int id, Vector2Int cell, Vector2Int neighbour, string message) =>
            Issues.Add(new TerrainFeatureIssue(kind, id, cell, neighbour, message));
    }

    /// <summary>
    /// Checks the features the terrain blocks carry (ticket 0090, Phase 5) -
    /// pure, on the stored data, by feature id and original cell, never by
    /// looking at meshes:
    ///
    /// ValidateCut - is the snapshot taken when cutting consistent? (Run
    /// after cutting.) Identity: every id once, every river order once per
    /// river. Position: every feature in the block of its OriginalCell,
    /// inside its cell. Order and edges: consecutive pieces of a river lie
    /// in neighbouring cells across the side one leaves and the next enters,
    /// meet in the same point at the same water level. Completeness: no
    /// piece missing between source and mouth (a river may leave and
    /// re-enter the grid), no river ending at an inner border.
    ///
    /// ValidateArrangement - does an arrangement keep the rivers whole? For
    /// each pair of consecutive pieces: do their blocks lie side by side
    /// across the right edge (Edge), is the water level the same there
    /// (Step)? A free slot's piece only counts while its cell is empty.
    /// Local features can't break - moved ones are only counted (Displaced).
    /// In the original arrangement a valid cut has no issues. The game uses
    /// the first issue as the hint when Star 3 is missing (PuzzleValidator).
    /// </summary>
    public static class TerrainFeatureValidator
    {
        public const float PointTolerance = 1e-3f;
        public const float StepTolerance = 0.01f; // world units of water level a border may jump without being seen as a step

        /// One river piece and where it belongs.
        private sealed class PieceRef
        {
            public TerrainBlockRiverPiece Piece;
            public Vector2Int Owner;      // original cell (block's or free slot's)
            public TerrainBlockData Block; // null = free slot
            public float CellSize;
        }

        public static TerrainFeatureReport ValidateCut(TerrainPuzzleData puzzle, int width, int height)
        {
            TerrainFeatureReport report = new TerrainFeatureReport();
            if (puzzle == null) return report;

            HashSet<int> instanceIds = new HashSet<int>();
            Dictionary<int, List<PieceRef>> rivers = new Dictionary<int, List<PieceRef>>();

            void Collect(TerrainBlockFeatures features, Vector2Int owner, TerrainBlockData block)
            {
                float half = 0.5f * (features.CellSize > 0f ? features.CellSize : 1f) + PointTolerance;
                foreach (TerrainFeatureInstance instance in features.Instances)
                {
                    report.InstanceCount++;
                    if (!instanceIds.Add(instance.Id))
                        report.Add(TerrainFeatureIssueKind.Identity, instance.Id, owner, owner, $"Feature #{instance.Id} ({instance.FeatureTypeId}) kommt doppelt vor.");
                    if (instance.OriginalCell != owner)
                        report.Add(TerrainFeatureIssueKind.Position, instance.Id, owner, instance.OriginalCell, $"Feature #{instance.Id} gehört zu Feld {instance.OriginalCell}, steckt aber im Block von {owner}.");
                    else if (Mathf.Abs(instance.LocalPosition.x) > half || Mathf.Abs(instance.LocalPosition.y) > half)
                        report.Add(TerrainFeatureIssueKind.Position, instance.Id, owner, owner, $"Feature #{instance.Id} liegt außerhalb seines Felds {owner}.");
                }
                foreach (TerrainBlockRiverPiece piece in features.Rivers)
                {
                    report.PieceCount++;
                    if (!rivers.TryGetValue(piece.FeatureId, out List<PieceRef> list)) rivers[piece.FeatureId] = list = new List<PieceRef>();
                    list.Add(new PieceRef { Piece = piece, Owner = owner, Block = block, CellSize = features.CellSize > 0f ? features.CellSize : 1f });
                }
            }

            foreach (TerrainBlockData block in puzzle.Blocks)
                if (block != null) Collect(block.FeatureSnapshot, block.OriginalCell, block);
            foreach (TerrainSlotFeatures slot in puzzle.SlotFeatures)
                Collect(slot.Features, slot.Cell, null);

            report.RiverCount = rivers.Count;
            bool Inside(Vector2Int c) => c.x >= 0 && c.y >= 0 && c.x < width && c.y < height;

            foreach (KeyValuePair<int, List<PieceRef>> river in rivers)
            {
                int id = river.Key;
                List<PieceRef> pieces = river.Value;
                pieces.Sort((a, b) => a.Piece.Order.CompareTo(b.Piece.Order));
                if (instanceIds.Contains(id))
                    report.Add(TerrainFeatureIssueKind.Identity, id, pieces[0].Owner, pieces[0].Owner, $"Fluss #{id} hat dieselbe ID wie ein Feature.");

                PieceRef first = pieces[0], last = pieces[pieces.Count - 1];
                if (first.Piece.EntrySide != Direction.None && Inside(first.Owner + Offset(first.Piece.EntrySide)))
                    report.Add(TerrainFeatureIssueKind.Incomplete, id, first.Owner, first.Owner + Offset(first.Piece.EntrySide), $"Fluss #{id}: der Anfang vor Feld {first.Owner} fehlt.");
                if (last.Piece.ExitSide != Direction.None && Inside(last.Owner + Offset(last.Piece.ExitSide)))
                    report.Add(TerrainFeatureIssueKind.Incomplete, id, last.Owner, last.Owner + Offset(last.Piece.ExitSide), $"Fluss #{id}: das Ende nach Feld {last.Owner} fehlt.");

                for (int i = 0; i + 1 < pieces.Count; i++)
                {
                    PieceRef a = pieces[i], b = pieces[i + 1];
                    if (a.Piece.Order == b.Piece.Order)
                    {
                        report.Add(TerrainFeatureIssueKind.Identity, id, a.Owner, b.Owner, $"Fluss #{id}: Abschnitt {a.Piece.Order} kommt doppelt vor ({a.Owner}, {b.Owner}).");
                        continue;
                    }
                    if (b.Piece.Order != a.Piece.Order + 1)
                    {
                        // A gap is fine only where the river left the grid and came back.
                        bool leftGrid = a.Piece.ExitSide != Direction.None && !Inside(a.Owner + Offset(a.Piece.ExitSide));
                        bool cameBack = b.Piece.EntrySide != Direction.None && !Inside(b.Owner + Offset(b.Piece.EntrySide));
                        if (!leftGrid || !cameBack)
                            report.Add(TerrainFeatureIssueKind.Incomplete, id, a.Owner, b.Owner, $"Fluss #{id}: zwischen {a.Owner} und {b.Owner} fehlt ein Abschnitt.");
                        continue;
                    }

                    if (a.Piece.ExitSide == Direction.None || b.Piece.EntrySide != a.Piece.ExitSide.Opposite() || a.Owner + Offset(a.Piece.ExitSide) != b.Owner)
                    {
                        report.Add(TerrainFeatureIssueKind.Order, id, a.Owner, b.Owner, $"Fluss #{id}: Abschnitt {b.Piece.Order} ({b.Owner}) schließt nicht an Abschnitt {a.Piece.Order} ({a.Owner}) an.");
                        continue;
                    }
                    if (a.Piece.PointCount == 0 || b.Piece.PointCount == 0) continue;

                    Vector2 exit = (Vector2)a.Owner * a.CellSize + a.Piece.Points[a.Piece.PointCount - 1];
                    Vector2 entry = (Vector2)b.Owner * b.CellSize + b.Piece.Points[0];
                    if (Vector2.Distance(exit, entry) > PointTolerance)
                        report.Add(TerrainFeatureIssueKind.Edge, id, a.Owner, b.Owner, $"Fluss #{id}: die Abschnitte in {a.Owner} und {b.Owner} treffen sich nicht an der Kante.");

                    float exitLevel = ReferenceOf(a) + a.Piece.Levels[a.Piece.PointCount - 1];
                    float entryLevel = ReferenceOf(b) + b.Piece.Levels[0];
                    if (Mathf.Abs(exitLevel - entryLevel) > PointTolerance)
                        report.Add(TerrainFeatureIssueKind.Step, id, a.Owner, b.Owner, $"Fluss #{id}: der Wasserspiegel springt zwischen {a.Owner} und {b.Owner}.");
                }
            }
            return report;
        }

        public static TerrainFeatureReport ValidateArrangement(TerrainPuzzleData puzzle, TerrainArrangementEvaluation evaluation, int width)
        {
            TerrainFeatureReport report = new TerrainFeatureReport();
            if (puzzle == null || evaluation == null || evaluation.Placement == null || width <= 0) return report;
            int[] placement = evaluation.Placement;
            int height = placement.Length / width;

            Dictionary<int, int> indexOfBlock = new Dictionary<int, int>();
            for (int i = 0; i < placement.Length; i++)
                if (placement[i] != TerrainPuzzleData.NoBlock) indexOfBlock[placement[i]] = i;
            Vector2Int CellOf(int index) => new Vector2Int(index % width, index / width);

            // Where each piece is drawn now (null = hidden: its free slot is covered) and its base level.
            Dictionary<int, SortedList<int, (TerrainBlockRiverPiece piece, Vector2Int? cell, float level)>> rivers =
                new Dictionary<int, SortedList<int, (TerrainBlockRiverPiece, Vector2Int?, float)>>();
            void AddPiece(TerrainBlockRiverPiece piece, Vector2Int? cell, float level)
            {
                report.PieceCount++;
                if (!rivers.TryGetValue(piece.FeatureId, out var list)) rivers[piece.FeatureId] = list = new SortedList<int, (TerrainBlockRiverPiece, Vector2Int?, float)>();
                list[piece.Order] = (piece, cell, level);
            }

            foreach (TerrainBlockData block in puzzle.Blocks)
            {
                if (block == null) continue;
                bool placed = indexOfBlock.TryGetValue(block.BlockId, out int index);
                Vector2Int? cell = placed ? CellOf(index) : (Vector2Int?)null;
                float reference = placed && index < evaluation.PlacedReference.Length ? evaluation.PlacedReference[index] : float.NaN;
                foreach (TerrainFeatureInstance instance in block.FeatureSnapshot.Instances)
                {
                    report.InstanceCount++;
                    if (cell != instance.OriginalCell) report.Displaced++;
                }
                foreach (TerrainBlockRiverPiece piece in block.FeatureSnapshot.Rivers) AddPiece(piece, cell, reference);
            }
            foreach (TerrainSlotFeatures slot in puzzle.SlotFeatures)
            {
                int index = slot.Cell.y * width + slot.Cell.x;
                bool empty = index >= 0 && index < placement.Length && placement[index] == TerrainPuzzleData.NoBlock;
                report.InstanceCount += slot.Features.Instances.Count;
                foreach (TerrainBlockRiverPiece piece in slot.Features.Rivers) AddPiece(piece, empty ? slot.Cell : (Vector2Int?)null, 0f);
            }
            report.RiverCount = rivers.Count;

            foreach (var river in rivers)
            {
                int id = river.Key;
                IList<int> orders = river.Value.Keys;
                for (int i = 0; i + 1 < orders.Count; i++)
                {
                    if (orders[i + 1] != orders[i] + 1) continue; // left the grid in between
                    var a = river.Value[orders[i]];
                    var b = river.Value[orders[i + 1]];
                    if (a.piece.ExitSide == Direction.None) continue;

                    if (a.cell == null || b.cell == null)
                    {
                        Vector2Int shown = a.cell ?? b.cell ?? default;
                        report.Add(TerrainFeatureIssueKind.Edge, id, shown, shown, $"Fluss #{id}: ein Abschnitt ist von einer Karte verdeckt.");
                        continue;
                    }

                    Vector2Int expected = a.cell.Value + Offset(a.piece.ExitSide);
                    if (b.cell.Value != expected)
                    {
                        string where = expected.x >= 0 && expected.y >= 0 && expected.x < width && expected.y < height ? $"zwischen {a.cell.Value} und {expected}" : $"am Rand bei {a.cell.Value}";
                        report.Add(TerrainFeatureIssueKind.Edge, id, a.cell.Value, expected, $"Der Fluss ist {where} unterbrochen.");
                        continue;
                    }
                    if (a.piece.PointCount == 0 || b.piece.PointCount == 0 || float.IsNaN(a.level) || float.IsNaN(b.level)) continue;
                    float step = (a.level + a.piece.Levels[a.piece.PointCount - 1]) - (b.level + b.piece.Levels[0]);
                    if (Mathf.Abs(step) > StepTolerance)
                        report.Add(TerrainFeatureIssueKind.Step, id, a.cell.Value, b.cell.Value, $"Der Fluss hat zwischen {a.cell.Value} und {b.cell.Value} eine Stufe ({Mathf.Abs(step):0.00}).");
                }
            }
            return report;
        }

        /// The game's hint when Star 3 is missing: the first broken river in
        /// `area`, or null.
        public static string FirstArrangementProblem(TerrainPuzzleData puzzle, TerrainArrangementEvaluation evaluation, int width, RectInt area)
        {
            TerrainFeatureIssue? issue = ValidateArrangement(puzzle, evaluation, width).FirstIn(area);
            return issue?.Message;
        }

        private static float ReferenceOf(PieceRef piece) => piece.Block != null ? piece.Block.ReferenceHeight : 0f;

        private static Vector2Int Offset(Direction side)
        {
            switch (side)
            {
                case Direction.Up: return Vector2Int.up;
                case Direction.Down: return Vector2Int.down;
                case Direction.Right: return Vector2Int.right;
                case Direction.Left: return Vector2Int.left;
                default: return Vector2Int.zero;
            }
        }
    }
}
