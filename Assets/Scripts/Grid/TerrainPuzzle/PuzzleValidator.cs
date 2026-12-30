using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The three stars of one puzzle area (a SubLevel, or the whole grid).
    /// </summary>
    public readonly struct PuzzleRating
    {
        public readonly bool Playable;          // Star 1
        public readonly bool MusicCorrect;      // Star 2
        public readonly bool PerfectLandscape;  // Star 3
        public readonly string Hint;            // first reason a star is missing, null if all three are earned

        public PuzzleRating(bool playable, bool musicCorrect, bool perfectLandscape, string hint)
        {
            Playable = playable;
            MusicCorrect = musicCorrect;
            PerfectLandscape = perfectLandscape;
            Hint = hint;
        }

        public int Stars => (Playable ? 1 : 0) + (MusicCorrect ? 1 : 0) + (PerfectLandscape ? 1 : 0);

        /// The better of two ratings, star by star - for a session best.
        public PuzzleRating Best(PuzzleRating other) =>
            new PuzzleRating(Playable || other.Playable, MusicCorrect || other.MusicCorrect, PerfectLandscape || other.PerfectLandscape,
                other.Stars >= Stars ? other.Hint : Hint);
    }

    /// <summary>
    /// Phase 4 of the terrain puzzle: three independent checks on an
    /// arrangement, per puzzle area.
    /// - Star 1, IsPlayable: every Start reaches a Goal on a track the
    ///   marble can actually roll (TerrainCompatibilityValidator) - not
    ///   every block has to be used, any functional solution counts.
    /// - Star 2, IsMusicCorrect: every music trigger the original solution
    ///   plays is fired by a functional track - timing doesn't matter
    ///   (MusicSequenceValidator.AllTriggersFired). Without any trigger in
    ///   the area it follows Star 1. The exact timing is part of Star 3.
    /// - Star 3, IsPerfectLandscape: the original arrangement - every block
    ///   back on its own cell, every edge seamless.
    /// Kept apart on purpose, so a new star rule can be added without
    /// touching the others. The reference (original arrangement) is
    /// evaluated once and passed in - see PuzzleReference.
    /// </summary>
    public static class PuzzleValidator
    {
        public static bool IsPlayable(TerrainArrangementEvaluation evaluation, RectInt area) => evaluation.IsFunctional(area);

        public static bool IsMusicCorrect(PuzzleReference reference, TerrainArrangementEvaluation evaluation, RectInt area, out string difference)
        {
            HashSet<Vector2Int> expected = reference.ExpectedTriggers(area);
            if (expected.Count == 0)
            {
                difference = null;
                return IsPlayable(evaluation, area);
            }
            return MusicSequenceValidator.AllTriggersFired(expected,
                MusicSequenceValidator.TriggeredCells(reference.Context, evaluation, area), out difference);
        }

        public static bool IsPerfectLandscape(TerrainArrangementEvaluation evaluation, RectInt area) => evaluation.IsPerfect(area);

        public static PuzzleRating Rate(PuzzleReference reference, TerrainArrangementEvaluation evaluation, RectInt area)
        {
            bool playable = IsPlayable(evaluation, area);
            bool music = IsMusicCorrect(reference, evaluation, area, out string musicDifference);
            bool perfect = IsPerfectLandscape(evaluation, area);

            string hint = null;
            if (!playable) hint = FirstTrackProblem(evaluation, area) ?? "Keine funktionierende Strecke von Start bis Ziel.";
            else if (!music) hint = musicDifference;
            else if (!perfect)
            {
                if (evaluation.IsOriginalPlacement(area)) hint = "Die Landschaft hat noch Nähte.";
                else hint = TerrainFeatureValidator.FirstArrangementProblem(reference.Data, evaluation, reference.Context.Width, area) // a broken river (ticket 0090, Phase 5)
                    ?? "Die Landschaft ist noch nicht die Original-Landschaft.";
            }
            return new PuzzleRating(playable, music, perfect, hint);
        }

        private static string FirstTrackProblem(TerrainArrangementEvaluation evaluation, RectInt area)
        {
            foreach (TerrainTrackEvaluation track in evaluation.Tracks)
                if (area.Contains(track.Start) && track.Problem != null) return track.Problem;
            return null;
        }
    }

    /// <summary>
    /// The reference solution of a terrain puzzle, evaluated once: the
    /// original arrangement and the music each area should play.
    /// </summary>
    public sealed class PuzzleReference
    {
        public readonly TerrainPuzzleData Data;
        public readonly TerrainPuzzleContext Context;
        public readonly TerrainArrangementEvaluation Original;
        private readonly Dictionary<RectInt, List<MusicSequence>> expectedMusic = new Dictionary<RectInt, List<MusicSequence>>();
        private readonly Dictionary<RectInt, HashSet<Vector2Int>> expectedTriggers = new Dictionary<RectInt, HashSet<Vector2Int>>();

        public PuzzleReference(TerrainPuzzleData data, TerrainPuzzleContext context)
        {
            Data = data;
            Context = context;
            Original = TerrainCompatibilityValidator.Evaluate(data, context, data.GetOriginalPlacement());
        }

        public List<MusicSequence> ExpectedMusic(RectInt area)
        {
            if (!expectedMusic.TryGetValue(area, out List<MusicSequence> sequences))
            {
                sequences = MusicSequenceValidator.SequencesIn(Context, Original, area);
                expectedMusic[area] = sequences;
            }
            return sequences;
        }

        /// Star 2: the trigger cells the original solution fires in `area`.
        public HashSet<Vector2Int> ExpectedTriggers(RectInt area)
        {
            if (!expectedTriggers.TryGetValue(area, out HashSet<Vector2Int> cells))
            {
                cells = MusicSequenceValidator.TriggeredCells(Context, Original, area);
                expectedTriggers[area] = cells;
            }
            return cells;
        }

        public PuzzleRating Rate(TerrainArrangementEvaluation evaluation, RectInt area) => PuzzleValidator.Rate(this, evaluation, area);
    }
}
