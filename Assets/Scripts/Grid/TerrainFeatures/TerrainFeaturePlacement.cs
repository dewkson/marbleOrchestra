using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>Why a spot was refused (see TerrainFeaturePlacement.Check).</summary>
    public enum TerrainFeatureSpot
    {
        Ok = 0,
        OutsideGrid,
        NoTerrain,
        TooSteep,
        OnTrack,
        TooClose,
        InWater
    }

    /// <summary>The paint brush's settings (ticket 0090, Phase 2).</summary>
    [System.Serializable]
    public class TerrainFeatureBrush
    {
        public float radius = 0.6f;         // world units
        public float density = 8f;          // target features per cell area (cellSize x cellSize) inside the brush
        public float minScale = 0.85f;
        public float maxScale = 1.15f;
        public float rotationVariation = 360f; // degrees of random yaw (0 = all face the same way)
        public bool keepSpacing = true;     // respect the definitions' minSpacing
    }

    /// <summary>
    /// The placement rules of the feature tools (ticket 0090, Phase 2) -
    /// pure functions over the data, so the editor tools stay thin and the
    /// rules are testable:
    /// - on the terrain: inside the grid, on an existing heightmap; the
    ///   height itself is never stored, it always follows the surface;
    /// - not steeper than the definition's maxSlopeDegrees;
    /// - not in the rail corridor (definition's avoidTrackCorridor), with
    ///   half the feature's spacing as its footprint;
    /// - not closer than minSpacing to any other feature (painting; each
    ///   feature's own spacing counts, the larger one wins);
    /// - not in a river (Phase 3) - pass a surface view
    ///   (TerrainAuthoringData.CreateSurfaceView) as `data`, which also
    ///   puts features on the carved banks instead of the old ground.
    /// </summary>
    public static class TerrainFeaturePlacement
    {
        /// Is `position` (spawner-local X/Z) a valid spot for `definition`?
        /// index/ignoreId: the spacing check (null = no spacing check).
        public static TerrainFeatureSpot Check(TerrainAuthoringData data, TerrainFeatureCorridor corridor, TerrainFeatureSpatialIndex index,
            TerrainFeatureDefinition definition, Vector2 position, int ignoreId = TerrainFeatureLayer.NoId)
        {
            if (data == null || !data.HasTerrain) return TerrainFeatureSpot.NoTerrain;
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            if (!space.TryLocate(position, out _, out _)) return TerrainFeatureSpot.OutsideGrid;

            TerrainFeaturePlacementRules rules = definition != null ? definition.Placement : new TerrainFeaturePlacementRules();
            if (Vector3.Angle(Vector3.up, data.SampleNormal(position)) > rules.maxSlopeDegrees + 0.01f) return TerrainFeatureSpot.TooSteep;
            if (rules.avoidTrackCorridor && corridor != null && corridor.Touches(position, 0.5f * rules.minSpacing)) return TerrainFeatureSpot.OnTrack;
            if (data.SampleWater(position) > TerrainRiverGeometry.WetThreshold) return TerrainFeatureSpot.InWater; // only a surface view (CreateSurfaceView) knows rivers

            if (index != null && rules.minSpacing > 0f)
            {
                // Larger spacing of the two wins: look as far as the largest any feature may need.
                List<TerrainFeatureInstance> near = Scratch;
                near.Clear();
                index.Query(position, Mathf.Max(rules.minSpacing, MaxSpacingHint), near);
                foreach (TerrainFeatureInstance other in near)
                {
                    if (other.Id == ignoreId) continue;
                    float spacing = Mathf.Max(rules.minSpacing, other.Definition != null ? other.Definition.Placement.minSpacing : 0f);
                    if ((index.PositionOf(other) - position).sqrMagnitude < spacing * spacing) return TerrainFeatureSpot.TooClose;
                }
            }
            return TerrainFeatureSpot.Ok;
        }

        /// How far the spacing check looks for other features: enough for
        /// any of their spacings up to this (larger ones are rare).
        public const float MaxSpacingHint = 0.6f;

        private static readonly List<TerrainFeatureInstance> Scratch = new List<TerrainFeatureInstance>();

        /// German reason for the editor.
        public static string Describe(TerrainFeatureSpot spot)
        {
            switch (spot)
            {
                case TerrainFeatureSpot.OutsideGrid: return "außerhalb des Rasters";
                case TerrainFeatureSpot.NoTerrain: return "kein Terrain";
                case TerrainFeatureSpot.TooSteep: return "Hang zu steil";
                case TerrainFeatureSpot.OnTrack: return "auf der Schiene";
                case TerrainFeatureSpot.TooClose: return "zu nah an einem anderen Feature";
                case TerrainFeatureSpot.InWater: return "im Wasser";
                default: return "ok";
            }
        }

        /// Creates one feature at `position` with the given yaw and size.
        /// No rule check - call Check first. Null outside the grid.
        public static TerrainFeatureInstance Place(TerrainFeatureLayer layer, TerrainFeatureSpace space, TerrainFeatureDefinition definition,
            Vector2 position, float yawDegrees, float scale)
        {
            TerrainFeatureInstance instance = layer.Add(definition, space, position);
            if (instance == null) return null;
            instance.Rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            instance.Scale = Vector3.one * Mathf.Max(0.01f, scale);
            return instance;
        }

        /// A random yaw/size for a new feature from the brush's variation.
        public static void RollVariation(TerrainFeatureBrush brush, System.Random random, out float yaw, out float scale)
        {
            yaw = (float)random.NextDouble() * Mathf.Clamp(brush.rotationVariation, 0f, 360f);
            float min = Mathf.Max(0.01f, Mathf.Min(brush.minScale, brush.maxScale));
            float max = Mathf.Max(0.01f, Mathf.Max(brush.minScale, brush.maxScale));
            scale = Mathf.Lerp(min, max, (float)random.NextDouble());
        }

        /// One brush dab: fills the brush circle up to `brush.density`
        /// features of `definition` per cell area - existing ones of the
        /// same type count, so painting over the same spot never piles up.
        /// Random spots, each checked against the rules; gives up on a spot
        /// after a few tries (a full or steep area just gets fewer). New
        /// instances go into the layer, the index and `added`. Returns how
        /// many were added.
        public static int Paint(TerrainFeatureLayer layer, TerrainFeatureSpatialIndex index, TerrainAuthoringData data, TerrainFeatureCorridor corridor,
            TerrainFeatureDefinition definition, TerrainFeatureBrush brush, Vector2 center, System.Random random, List<TerrainFeatureInstance> added)
        {
            if (definition == null || data == null || !data.HasTerrain || brush.radius <= 0f) return 0;
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);

            float area = Mathf.PI * brush.radius * brush.radius;
            int target = Mathf.RoundToInt(Mathf.Max(0f, brush.density) * area / (space.CellSize * space.CellSize));
            List<TerrainFeatureInstance> near = new List<TerrainFeatureInstance>();
            index.Query(center, brush.radius, near);
            int existing = 0;
            foreach (TerrainFeatureInstance other in near) if (other.Definition == definition) existing++;

            int missing = target - existing;
            int count = 0;
            for (int attempt = 0; attempt < missing * 6 && count < missing; attempt++)
            {
                float angle = (float)random.NextDouble() * Mathf.PI * 2f;
                float distance = brush.radius * Mathf.Sqrt((float)random.NextDouble()); // uniform over the disc
                Vector2 p = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
                if (Check(data, corridor, brush.keepSpacing ? index : null, definition, p) != TerrainFeatureSpot.Ok) continue;

                RollVariation(brush, random, out float yaw, out float scale);
                TerrainFeatureInstance instance = Place(layer, space, definition, p, yaw, scale);
                if (instance == null) continue;
                index.Add(instance);
                added?.Add(instance);
                count++;
            }
            return count;
        }

        /// Removes every feature within `radius` of `center` - only those of
        /// `definition`, or all when it is null. Ids of the removed ones go
        /// into `removed`. Returns how many.
        public static int Erase(TerrainFeatureLayer layer, TerrainFeatureSpatialIndex index, Vector2 center, float radius,
            TerrainFeatureDefinition definition, List<int> removed)
        {
            List<TerrainFeatureInstance> near = new List<TerrainFeatureInstance>();
            index.Query(center, radius, near);
            int count = 0;
            foreach (TerrainFeatureInstance instance in near)
            {
                if (definition != null && instance.Definition != definition) continue;
                index.Remove(instance);
                if (!layer.Remove(instance.Id)) continue;
                removed?.Add(instance.Id);
                count++;
            }
            return count;
        }

        /// Features that break their rules on the terrain as it is now -
        /// e.g. after sculpting made a slope too steep or the track moved.
        /// Spacing isn't checked (that's only a painting aid).
        public static void FindViolations(TerrainFeatureLayer layer, TerrainAuthoringData data, TerrainFeatureCorridor corridor,
            List<KeyValuePair<TerrainFeatureInstance, TerrainFeatureSpot>> result)
        {
            result.Clear();
            if (layer == null || data == null) return;
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            foreach (TerrainFeatureInstance instance in layer.Instances)
            {
                if (instance.Definition != null && instance.Definition.Kind != TerrainFeatureKind.Local) continue;
                TerrainFeatureSpot spot = space.InBounds(instance.OriginalCell)
                    ? Check(data, corridor, null, instance.Definition, space.ToPosition(instance.OriginalCell, instance.LocalPosition))
                    : TerrainFeatureSpot.OutsideGrid;
                if (spot != TerrainFeatureSpot.Ok) result.Add(new KeyValuePair<TerrainFeatureInstance, TerrainFeatureSpot>(instance, spot));
            }
        }
    }

    /// <summary>
    /// Ray against the authored heightfield (ticket 0090, Phase 2) - the
    /// tools find the clicked spot on the data itself, no collider needed.
    /// Marches the ray in half-sample steps through the terrain's box and
    /// refines the crossing by bisection. Ray in spawner-local space.
    /// </summary>
    public static class TerrainFeatureRaycast
    {
        public static bool TryHit(TerrainAuthoringData data, Ray ray, out Vector3 hit)
        {
            hit = default;
            if (data == null || !data.HasTerrain || ray.direction.sqrMagnitude < 1e-12f) return false;

            float min = float.MaxValue, max = float.MinValue;
            foreach (float h in data.Heights) { min = Mathf.Min(min, h); max = Mathf.Max(max, h); }
            float half = 0.5f * data.CellSize;
            Bounds box = new Bounds();
            box.SetMinMax(new Vector3(-half, min - 0.01f, -half), new Vector3((data.CellsX - 0.5f) * data.CellSize, max + 0.01f, (data.CellsY - 0.5f) * data.CellSize));

            Vector3 dir = ray.direction.normalized;
            float start = 0f;
            if (!box.Contains(ray.origin))
            {
                if (!box.IntersectRay(new Ray(ray.origin, dir), out start)) return false;
            }
            float step = 0.5f * data.CellSize / data.StepsPerCell;
            float end = start + box.size.magnitude + step;

            float Above(float t)
            {
                Vector3 p = ray.origin + dir * t;
                return p.y - data.SampleHeight(new Vector2(p.x, p.z));
            }

            float prevT = start;
            float prev = Above(prevT);
            if (prev <= 0f) return false; // starts below the surface (camera under the terrain)
            for (float t = start + step; t <= end; t += step)
            {
                float current = Above(t);
                if (current <= 0f)
                {
                    float a = prevT, b = t;
                    for (int i = 0; i < 12; i++)
                    {
                        float m = 0.5f * (a + b);
                        if (Above(m) > 0f) a = m; else b = m;
                    }
                    Vector3 p = ray.origin + dir * b;
                    hit = new Vector3(p.x, data.SampleHeight(new Vector2(p.x, p.z)), p.z);
                    return true;
                }
                prevT = t;
                prev = current;
            }
            return false;
        }
    }
}
