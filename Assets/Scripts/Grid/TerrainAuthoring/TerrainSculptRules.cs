using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// What a sculpting stroke may change (terrain-first workflow, ticket
    /// 0085, Phase 3). Applied after every brush stroke on the editor's
    /// sculpt workbench, so the tool used doesn't matter (raise/lower,
    /// smooth, set height, stamp ...):
    ///
    /// - The rail corridor (TerrainRailFrame.Pinned) is always put back to
    ///   the rail's exact height - the track can't be sculpted away.
    /// - With protectMargin, a stroke's change fades in with the distance
    ///   from the track (BaseTerrainGenerator.Openness): nothing inside
    ///   protectionMargin, full strength beyond blendDistance - so the
    ///   terrain always meets the rails smoothly.
    /// - Everything stays within [minHeight, maxHeight].
    ///
    /// Pure and per sample, so it is the same in the editor and in tests.
    /// </summary>
    public static class TerrainSculptRules
    {
        /// One sample: `before` = height before the stroke, `sculpted` =
        /// what the stroke made of it. Returns the height to keep.
        public static float Apply(int sample, float before, float sculpted, TerrainRailFrame frame, BaseTerrainSettings settings, bool protectMargin)
        {
            if (frame.Pinned[sample]) return frame.PinValue[sample];

            float weight = protectMargin ? BaseTerrainGenerator.Openness(frame.RailDistance[sample], settings) : 1f;
            float height = before + (sculpted - before) * weight;
            if (Mathf.Approximately(sculpted, before)) height = before; // untouched: keep exactly (no clamp drift)
            else height = Mathf.Clamp(height, settings.minHeight, Mathf.Max(settings.minHeight, settings.maxHeight));
            return height;
        }

        /// Whole lattice at once (in place into `sculpted`): returns how many
        /// samples the rules changed back.
        public static int ApplyAll(float[] before, float[] sculpted, TerrainRailFrame frame, BaseTerrainSettings settings, bool protectMargin)
        {
            int corrected = 0;
            for (int k = 0; k < sculpted.Length; k++)
            {
                float kept = Apply(k, before[k], sculpted[k], frame, settings, protectMargin);
                if (Mathf.Abs(kept - sculpted[k]) > 1e-5f) corrected++;
                sculpted[k] = kept;
            }
            return corrected;
        }
    }
}
