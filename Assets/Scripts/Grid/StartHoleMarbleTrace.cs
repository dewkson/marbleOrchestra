using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The Start block's movement (see IMarbleTrace/0078): the marble comes
    /// up out of the block through the Start hole - along a straight tube
    /// inside the block, tilted back against the travel direction - easing
    /// out as it reaches the groove floor at the hole's center, then rolls
    /// along the groove to the block's exit edge.
    /// Before its lap starts the marble waits at t = 0, deep in the tube,
    /// i.e. hidden inside the block; the hole's disc covers it until it
    /// comes up through it (see StartGoalDecoration).
    /// Start is silent (outside the loop's bar), so ImpactT is 0.
    /// </summary>
    public class StartHoleMarbleTrace : IMarbleTrace
    {
        private readonly Vector3 tubeBottom;
        private readonly Vector3 hole;
        private readonly Vector3 exit;
        private readonly float riseFraction;

        /// depth: how far below the groove floor the tube starts.
        /// tiltDegrees: the tube's angle from the vertical, leaning back
        /// against the travel direction (0 = straight up).
        /// riseFraction: share of the beat spent coming up the tube.
        public StartHoleMarbleTrace(TrackBlock block, float holeZ, float depth, float tiltDegrees = 35f, float riseFraction = 0.35f)
        {
            float halfLength = block.Size.y * 0.5f;
            hole = StraightMarbleTrace.GrooveFloorAtZ(block, holeZ);
            exit = StraightMarbleTrace.GrooveFloorAtZ(block, halfLength);
            tubeBottom = hole + new Vector3(0f, -depth, -depth * Mathf.Tan(Mathf.Clamp(tiltDegrees, 0f, 80f) * Mathf.Deg2Rad));
            this.riseFraction = Mathf.Clamp(riseFraction, 0.05f, 0.95f);
        }

        public float ImpactT => 0f;

        public Vector3 SampleLocal(float t)
        {
            t = Mathf.Clamp01(t);
            if (t < riseFraction)
            {
                float s = t / riseFraction;
                return Vector3.Lerp(tubeBottom, hole, 1f - (1f - s) * (1f - s)); // eases out at the top, where it turns into the groove
            }

            return Vector3.Lerp(hole, exit, (t - riseFraction) / (1f - riseFraction));
        }
    }
}
