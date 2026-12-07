using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The Goal block's movement (see IMarbleTrace/0078): the marble rolls
    /// along the groove from the block's entry edge to the center of the
    /// golf hole (StartGoalDecoration.GoalHoleZ), then drops straight down
    /// through it - accelerating, like a real fall - until it is well below
    /// the surface, hidden under the hole's dark disc, where the lap ends
    /// and MarbleController removes it.
    /// Goal is silent (outside the loop's bar), so ImpactT is 0.
    /// </summary>
    public class GoalHoleMarbleTrace : IMarbleTrace
    {
        private readonly Vector3 from;
        private readonly Vector3 hole;
        private readonly float dropDepth;
        private readonly float rollFraction;

        /// rollFraction: share of the beat spent rolling to the hole; the
        /// rest is the drop.
        public GoalHoleMarbleTrace(TrackBlock block, float holeZ, float dropDepth, float rollFraction = 0.75f)
        {
            float halfLength = block.Size.y * 0.5f;
            from = StraightMarbleTrace.GrooveFloorAtZ(block, -halfLength);
            hole = StraightMarbleTrace.GrooveFloorAtZ(block, holeZ);
            this.dropDepth = dropDepth;
            this.rollFraction = Mathf.Clamp(rollFraction, 0.05f, 0.95f);
        }

        public float ImpactT => 0f;

        public Vector3 SampleLocal(float t)
        {
            t = Mathf.Clamp01(t);
            if (t <= rollFraction) return Vector3.Lerp(from, hole, t / rollFraction);

            float s = (t - rollFraction) / (1f - rollFraction);
            return hole + Vector3.down * (dropDepth * s * s);
        }
    }
}
