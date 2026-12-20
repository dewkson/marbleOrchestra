using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// One note of a track: which sound plays on which beat of the lap.
    /// </summary>
    public readonly struct MusicEvent
    {
        public readonly int Beat;      // 0 = the first block after Start (the loop's downbeat)
        public readonly int SoundKey;  // TerrainPuzzleContext.SoundKey
        public readonly Vector2Int Cell;

        public MusicEvent(int beat, int soundKey, Vector2Int cell)
        {
            Beat = beat;
            SoundKey = soundKey;
            Cell = cell;
        }
    }

    /// <summary>
    /// What one track plays: its notes on the beat grid and how long its lap
    /// is - together they are the music the loop repeats.
    /// </summary>
    public sealed class MusicSequence
    {
        public Vector2Int Start;
        public int LapBeats;
        public readonly List<MusicEvent> Events = new List<MusicEvent>();

        /// Comparable form: lap length + every (beat, sound) - deliberately
        /// without cells, so a different path playing the same notes on the
        /// same beats counts as the same music.
        public string Signature
        {
            get
            {
                StringBuilder text = new StringBuilder();
                text.Append(LapBeats).Append(':');
                foreach (MusicEvent e in Events) text.Append(e.Beat).Append('@').Append(e.SoundKey).Append(',');
                return text.ToString();
            }
        }

        public string Describe(TerrainPuzzleContext context)
        {
            List<string> notes = new List<string>();
            foreach (MusicEvent e in Events) notes.Add($"{e.Beat}:{context.SoundNames[e.SoundKey]}");
            return $"Takt {LapBeats} [{string.Join(" ", notes)}]";
        }
    }

    /// <summary>
    /// Music of the terrain puzzle. Music triggers are bound to their
    /// cells, so the notes follow from WHICH cells the marble crosses and
    /// WHEN.
    ///
    /// Star 2 only asks WHICH: every music trigger the original solution
    /// plays has to be fired by a functional track (AllTriggersFired) -
    /// the timing doesn't matter yet. The exact timing comes with Star 3,
    /// whose original arrangement plays the original sequence by
    /// construction. The beat-exact sequence (BuildSequence / Matches) is
    /// kept for the editor's display and a possible stricter rule later.
    ///
    /// Timing is already quantized by the game itself: every block takes
    /// exactly one beat and fires its trigger at the same phase (see
    /// MarbleController.RunAlongPath3D), so path step i is beat i - 1 of the
    /// lap (Start/Goal are silent and sit outside the bar). The lap length
    /// is the path's steps rounded up to whole loops, like
    /// MarbleController.LapLengthInSteps - a longer detour that spills into
    /// a second bar changes the music too.
    ///
    /// The reference is the ORIGINAL arrangement's tracks; a track counts
    /// only if it is functional (the marble actually rolls it).
    /// </summary>
    public static class MusicSequenceValidator
    {
        public static MusicSequence BuildSequence(TerrainPuzzleContext context, IReadOnlyList<Vector2Int> path)
        {
            MusicSequence sequence = new MusicSequence
            {
                Start = path[0],
                LapBeats = LapLengthInSteps(path.Count, context.ResolveLoopSteps(path[0]))
            };

            for (int i = 1; i < path.Count - 1; i++)
            {
                int key = context.SoundKey[context.Index(path[i])];
                if (key > 0) sequence.Events.Add(new MusicEvent(i - 1, key, path[i]));
            }
            return sequence;
        }

        /// Same rounding as MarbleController.LapLengthInSteps.
        public static int LapLengthInSteps(int pathLength, int stepsPerLoop)
        {
            int steps = Mathf.Max(pathLength - 2, 1);
            if (stepsPerLoop <= 0) return steps;
            return (steps + stepsPerLoop - 1) / stepsPerLoop * stepsPerLoop;
        }

        /// Star 2: the music-trigger cells (SoundTriggerContent) that the
        /// functional tracks starting in `area` cross - Start and Goal are
        /// silent, like in BuildSequence.
        public static HashSet<Vector2Int> TriggeredCells(TerrainPuzzleContext context, TerrainArrangementEvaluation evaluation, RectInt area)
        {
            HashSet<Vector2Int> cells = new HashSet<Vector2Int>();
            foreach (TerrainTrackEvaluation track in evaluation.Tracks)
            {
                if (!track.IsFunctional || !area.Contains(track.Start)) continue;
                for (int i = 1; i < track.Path.Count - 1; i++)
                    if (context.SoundKey[context.Index(track.Path[i])] > 0) cells.Add(track.Path[i]);
            }
            return cells;
        }

        /// Star 2: true if every expected trigger cell is fired (extra ones
        /// don't hurt). `missing` says how many are still silent - without
        /// naming them, so the hint doesn't give the solution away.
        public static bool AllTriggersFired(HashSet<Vector2Int> expected, HashSet<Vector2Int> fired, out string missing)
        {
            int silent = 0;
            foreach (Vector2Int cell in expected)
                if (!fired.Contains(cell)) silent++;
            missing = silent == 0 ? null : $"{silent} von {expected.Count} Musik-Triggern noch nicht ausgelöst.";
            return silent == 0;
        }

        /// Music of every functional track starting in `area`.
        public static List<MusicSequence> SequencesIn(TerrainPuzzleContext context, TerrainArrangementEvaluation evaluation, RectInt area)
        {
            List<MusicSequence> sequences = new List<MusicSequence>();
            foreach (TerrainTrackEvaluation track in evaluation.Tracks)
            {
                if (track.IsFunctional && area.Contains(track.Start)) sequences.Add(BuildSequence(context, track.Path));
            }
            return sequences;
        }

        /// True if `actual` plays exactly the music of `expected`: as many
        /// tracks, each with the same lap length and the same notes on the
        /// same beats (tracks matched regardless of order). `difference`
        /// says what's off.
        public static bool Matches(TerrainPuzzleContext context, List<MusicSequence> expected, List<MusicSequence> actual, out string difference)
        {
            difference = null;
            if (expected.Count == 0)
            {
                difference = "Die Original-Lösung hat hier keine Strecke.";
                return false;
            }

            List<string> remaining = new List<string>();
            foreach (MusicSequence sequence in actual) remaining.Add(sequence.Signature);

            foreach (MusicSequence sequence in expected)
            {
                if (remaining.Remove(sequence.Signature)) continue;
                MusicSequence closest = actual.Find(a => a.Start == sequence.Start) ?? (actual.Count > 0 ? actual[0] : null);
                difference = closest == null
                    ? $"Keine funktionierende Strecke – erwartet: {sequence.Describe(context)}."
                    : $"Erwartet: {sequence.Describe(context)}, gespielt: {closest.Describe(context)}.";
                return false;
            }

            if (remaining.Count > 0)
            {
                difference = "Mehr Strecken als in der Original-Lösung.";
                return false;
            }
            return true;
        }
    }
}
