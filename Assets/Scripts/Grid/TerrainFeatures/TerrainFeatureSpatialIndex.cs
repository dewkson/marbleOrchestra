using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Fast "which features are near this point" for the placement tools
    /// (ticket 0090, Phase 2): a hash grid of square buckets over the
    /// features' X/Z positions, so a brush dab or a spacing check only
    /// looks at the few buckets it overlaps instead of every feature of the
    /// level. Built once from the layer (e.g. at the start of a stroke) and
    /// kept in step by Add/Remove; a cache, never saved.
    /// </summary>
    public sealed class TerrainFeatureSpatialIndex
    {
        private readonly Dictionary<Vector2Int, List<TerrainFeatureInstance>> buckets = new Dictionary<Vector2Int, List<TerrainFeatureInstance>>();
        private readonly TerrainFeatureSpace space;
        private readonly float bucketSize;

        public TerrainFeatureSpatialIndex(TerrainFeatureSpace space, float bucketSize = 0.3f)
        {
            this.space = space;
            this.bucketSize = Mathf.Max(0.01f, bucketSize);
        }

        public static TerrainFeatureSpatialIndex Build(TerrainFeatureLayer layer, TerrainFeatureSpace space, float bucketSize = 0.3f)
        {
            TerrainFeatureSpatialIndex index = new TerrainFeatureSpatialIndex(space, bucketSize);
            if (layer != null) foreach (TerrainFeatureInstance instance in layer.Instances) index.Add(instance);
            return index;
        }

        public Vector2 PositionOf(TerrainFeatureInstance instance) => space.ToPosition(instance.OriginalCell, instance.LocalPosition);

        public void Add(TerrainFeatureInstance instance)
        {
            Vector2Int key = Key(PositionOf(instance));
            if (!buckets.TryGetValue(key, out List<TerrainFeatureInstance> bucket)) buckets[key] = bucket = new List<TerrainFeatureInstance>();
            bucket.Add(instance);
        }

        /// Call BEFORE the instance's position changes (or after removing it from the layer).
        public void Remove(TerrainFeatureInstance instance)
        {
            if (buckets.TryGetValue(Key(PositionOf(instance)), out List<TerrainFeatureInstance> bucket)) bucket.Remove(instance);
        }

        /// Every feature within `radius` of `center` (X/Z), appended to `result`.
        public void Query(Vector2 center, float radius, List<TerrainFeatureInstance> result)
        {
            Vector2Int min = Key(center - Vector2.one * radius);
            Vector2Int max = Key(center + Vector2.one * radius);
            float r2 = radius * radius;
            for (int y = min.y; y <= max.y; y++)
            {
                for (int x = min.x; x <= max.x; x++)
                {
                    if (!buckets.TryGetValue(new Vector2Int(x, y), out List<TerrainFeatureInstance> bucket)) continue;
                    foreach (TerrainFeatureInstance instance in bucket)
                    {
                        if ((PositionOf(instance) - center).sqrMagnitude <= r2) result.Add(instance);
                    }
                }
            }
        }

        /// The feature closest to `center` within `radius`, or null.
        /// `ignoreId` is skipped (the feature being moved).
        public TerrainFeatureInstance Nearest(Vector2 center, float radius, int ignoreId = TerrainFeatureLayer.NoId)
        {
            TerrainFeatureInstance best = null;
            float bestDistance = radius * radius;
            Vector2Int min = Key(center - Vector2.one * radius);
            Vector2Int max = Key(center + Vector2.one * radius);
            for (int y = min.y; y <= max.y; y++)
            {
                for (int x = min.x; x <= max.x; x++)
                {
                    if (!buckets.TryGetValue(new Vector2Int(x, y), out List<TerrainFeatureInstance> bucket)) continue;
                    foreach (TerrainFeatureInstance instance in bucket)
                    {
                        if (instance.Id == ignoreId) continue;
                        float d = (PositionOf(instance) - center).sqrMagnitude;
                        if (d > bestDistance) continue;
                        bestDistance = d;
                        best = instance;
                    }
                }
            }
            return best;
        }

        private Vector2Int Key(Vector2 p) => new Vector2Int(Mathf.FloorToInt(p.x / bucketSize), Mathf.FloorToInt(p.y / bucketSize));
    }
}
