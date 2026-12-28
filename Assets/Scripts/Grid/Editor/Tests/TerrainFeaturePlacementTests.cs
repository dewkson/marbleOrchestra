using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor.Tests
{
    /// <summary>
    /// EditMode tests of the feature placement rules and brush (ticket
    /// 0090, Phase 2): slope, track corridor, spacing, density, erasing
    /// only the matching type, the spatial index and the terrain raycast.
    /// Terrain: 4 x 3 cells of 1.2, 4 steps per cell; flat at 0.5 except
    /// a steep ramp over cell column 3.
    /// </summary>
    public class TerrainFeaturePlacementTests
    {
        private const int W = 4, H = 3, Steps = 4;
        private const float Cell = 1.2f, Eps = 1e-3f;

        private readonly List<Object> created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        private TerrainAuthoringData CreateTerrain()
        {
            TerrainAuthoringData data = ScriptableObject.CreateInstance<TerrainAuthoringData>();
            created.Add(data);
            int sx = W * Steps + 1, sy = H * Steps + 1;
            float[] heights = new float[sx * sy];
            data.Assign(W, H, Steps, Cell, heights, "test");
            for (int vy = 0; vy < sy; vy++)
                for (int vx = 0; vx < sx; vx++)
                {
                    Vector2 p = data.SamplePosition(vx, vy);
                    // column 3 (x > 3 cells - 0.5) rises 1.5 per unit: ~56 degrees
                    heights[data.SampleIndex(vx, vy)] = 0.5f + Mathf.Max(0f, p.x - 2.5f * Cell) * 1.5f;
                }
            return data;
        }

        private TerrainFeatureDefinition Definition(string id, float spacing = 0.2f, float maxSlope = 35f)
        {
            TerrainFeatureDefinition d = ScriptableObject.CreateInstance<TerrainFeatureDefinition>();
            d.Configure(id, id, TerrainFeatureKind.Local, TerrainFeaturePlaceholderShape.Tree, Color.green);
            d.Placement.minSpacing = spacing;
            d.Placement.maxSlopeDegrees = maxSlope;
            created.Add(d);
            return d;
        }

        /// Corridor along the whole row y = 1 (samples with vy in [4, 8] -> |z - 1.2| <= 0.6 ... narrowed to the center line).
        private static TerrainFeatureCorridor RowCorridor(TerrainAuthoringData data)
        {
            bool[] blocked = new bool[data.SamplesX * data.SamplesY];
            for (int vx = 0; vx < data.SamplesX; vx++) blocked[data.SampleIndex(vx, 6)] = true; // z = 1.2 (row 1's center line)
            return new TerrainFeatureCorridor(blocked, data.SamplesX, data.SamplesY, Steps, Cell);
        }

        [Test]
        public void Check_RefusesSteepTrackAndOutside()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainFeatureDefinition tree = Definition("tree");
            TerrainFeatureCorridor corridor = RowCorridor(data);

            Assert.AreEqual(TerrainFeatureSpot.Ok, TerrainFeaturePlacement.Check(data, corridor, null, tree, new Vector2(0.6f, 0f)));
            Assert.AreEqual(TerrainFeatureSpot.TooSteep, TerrainFeaturePlacement.Check(data, corridor, null, tree, new Vector2(3.6f, 0f)));
            Assert.AreEqual(TerrainFeatureSpot.OnTrack, TerrainFeaturePlacement.Check(data, corridor, null, tree, new Vector2(0.6f, 1.2f)));
            Assert.AreEqual(TerrainFeatureSpot.OnTrack, TerrainFeaturePlacement.Check(data, corridor, null, tree, new Vector2(0.6f, 1.25f)), "the footprint reaches the corridor");
            Assert.AreEqual(TerrainFeatureSpot.Ok, TerrainFeaturePlacement.Check(data, corridor, null, tree, new Vector2(0.6f, 1.7f)));
            Assert.AreEqual(TerrainFeatureSpot.OutsideGrid, TerrainFeaturePlacement.Check(data, corridor, null, tree, new Vector2(-1f, 0f)));

            tree.Placement.avoidTrackCorridor = false;
            Assert.AreEqual(TerrainFeatureSpot.Ok, TerrainFeaturePlacement.Check(data, corridor, null, tree, new Vector2(0.6f, 1.2f)));
            tree.Placement.maxSlopeDegrees = 90f;
            Assert.AreEqual(TerrainFeatureSpot.Ok, TerrainFeaturePlacement.Check(data, corridor, null, tree, new Vector2(3.6f, 0f)));
        }

        [Test]
        public void Check_SpacingAgainstAllTypes_LargerSpacingWins()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainFeatureDefinition tree = Definition("tree", 0.1f);
            TerrainFeatureDefinition rock = Definition("rock", 0.4f);
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            TerrainFeatureInstance placed = TerrainFeaturePlacement.Place(data.Features, space, rock, new Vector2(0.5f, 0f), 0f, 1f);
            TerrainFeatureSpatialIndex index = TerrainFeatureSpatialIndex.Build(data.Features, space);

            Assert.AreEqual(TerrainFeatureSpot.TooClose, TerrainFeaturePlacement.Check(data, null, index, tree, new Vector2(0.8f, 0f)), "the rock's 0.4 counts");
            Assert.AreEqual(TerrainFeatureSpot.Ok, TerrainFeaturePlacement.Check(data, null, index, tree, new Vector2(0.95f, 0f)));
            Assert.AreEqual(TerrainFeatureSpot.Ok, TerrainFeaturePlacement.Check(data, null, index, rock, new Vector2(0.6f, 0f), placed.Id), "a moved feature ignores itself");
        }

        [Test]
        public void Paint_ReachesDensityKeepsSpacingAndDoesNotPileUp()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainFeatureDefinition tree = Definition("tree", 0.12f);
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            TerrainFeatureSpatialIndex index = TerrainFeatureSpatialIndex.Build(data.Features, space);
            TerrainFeatureBrush brush = new TerrainFeatureBrush { radius = 0.6f, density = 6f, minScale = 0.8f, maxScale = 1.2f };
            System.Random random = new System.Random(3);
            Vector2 center = new Vector2(1.2f, 0.6f); // flat, no corridor

            int first = TerrainFeaturePlacement.Paint(data.Features, index, data, null, tree, brush, center, random, null);
            int target = Mathf.RoundToInt(6f * Mathf.PI * 0.36f / (Cell * Cell)); // = 5
            Assert.AreEqual(target, first);

            int second = TerrainFeaturePlacement.Paint(data.Features, index, data, null, tree, brush, center, random, null);
            Assert.AreEqual(0, second, "painting the same spot again adds nothing");

            IReadOnlyList<TerrainFeatureInstance> all = data.Features.Instances;
            for (int i = 0; i < all.Count; i++)
            {
                Assert.GreaterOrEqual(all[i].Scale.x, 0.8f - Eps);
                Assert.LessOrEqual(all[i].Scale.x, 1.2f + Eps);
                for (int j = i + 1; j < all.Count; j++)
                    Assert.GreaterOrEqual((index.PositionOf(all[i]) - index.PositionOf(all[j])).magnitude, 0.12f - Eps, "no overlapping trees");
            }
        }

        [Test]
        public void Paint_SkipsSteepAndTrack()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainFeatureDefinition tree = Definition("tree", 0.05f);
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            TerrainFeatureSpatialIndex index = TerrainFeatureSpatialIndex.Build(data.Features, space);
            TerrainFeatureCorridor corridor = RowCorridor(data);
            TerrainFeatureBrush brush = new TerrainFeatureBrush { radius = 2f, density = 20f };

            TerrainFeaturePlacement.Paint(data.Features, index, data, corridor, tree, brush, new Vector2(2.4f, 1.2f), new System.Random(5), null);
            Assert.Greater(data.Features.Count, 0);
            foreach (TerrainFeatureInstance instance in data.Features.Instances)
            {
                Vector2 p = index.PositionOf(instance);
                Assert.AreEqual(TerrainFeatureSpot.Ok, TerrainFeaturePlacement.Check(data, corridor, null, tree, p), $"#{instance.Id} at {p}");
            }
        }

        [Test]
        public void Erase_RemovesOnlyTheMatchingType()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainFeatureDefinition tree = Definition("tree");
            TerrainFeatureDefinition rock = Definition("rock");
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            TerrainFeaturePlacement.Place(data.Features, space, tree, new Vector2(0.0f, 0f), 0f, 1f);
            TerrainFeaturePlacement.Place(data.Features, space, rock, new Vector2(0.2f, 0f), 0f, 1f);
            TerrainFeaturePlacement.Place(data.Features, space, tree, new Vector2(2.0f, 2f), 0f, 1f); // outside the brush
            TerrainFeatureSpatialIndex index = TerrainFeatureSpatialIndex.Build(data.Features, space);
            List<int> removed = new List<int>();

            Assert.AreEqual(1, TerrainFeaturePlacement.Erase(data.Features, index, Vector2.zero, 0.5f, tree, removed));
            Assert.AreEqual(2, data.Features.Count);
            Assert.AreEqual(1, removed.Count);

            Assert.AreEqual(1, TerrainFeaturePlacement.Erase(data.Features, index, Vector2.zero, 0.5f, null, removed), "null = all types");
            Assert.AreEqual(1, data.Features.Count);
            Assert.AreEqual(tree, data.Features.Instances[0].Definition);
        }

        [Test]
        public void SpatialIndex_MatchesBruteForce()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainFeatureDefinition tree = Definition("tree");
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            System.Random random = new System.Random(11);
            for (int i = 0; i < 300; i++)
                data.Features.Add(tree, space, new Vector2((float)random.NextDouble() * 4.8f - 0.6f, (float)random.NextDouble() * 3.6f - 0.6f));
            TerrainFeatureSpatialIndex index = TerrainFeatureSpatialIndex.Build(data.Features, space);

            List<TerrainFeatureInstance> found = new List<TerrainFeatureInstance>();
            for (int q = 0; q < 20; q++)
            {
                Vector2 c = new Vector2((float)random.NextDouble() * 4f, (float)random.NextDouble() * 3f);
                float r = 0.1f + (float)random.NextDouble();
                found.Clear();
                index.Query(c, r, found);
                int expected = 0;
                foreach (TerrainFeatureInstance instance in data.Features.Instances)
                    if ((index.PositionOf(instance) - c).sqrMagnitude <= r * r) expected++;
                Assert.AreEqual(expected, found.Count);
            }
        }

        [Test]
        public void Raycast_HitsTheSurface()
        {
            TerrainAuthoringData data = CreateTerrain();
            Assert.IsTrue(TerrainFeatureRaycast.TryHit(data, new Ray(new Vector3(1f, 5f, 0.5f), Vector3.down), out Vector3 hit));
            Assert.AreEqual(0.5f, hit.y, Eps);
            Assert.AreEqual(1f, hit.x, Eps);

            Vector3 origin = new Vector3(-2f, 3f, 0.4f);
            Vector3 target = new Vector3(1.5f, 0.5f, 0.4f);
            Assert.IsTrue(TerrainFeatureRaycast.TryHit(data, new Ray(origin, target - origin), out hit));
            Assert.Less(Vector3.Distance(target, hit), 0.01f);

            Assert.IsFalse(TerrainFeatureRaycast.TryHit(data, new Ray(new Vector3(20f, 5f, 0f), Vector3.down), out _), "beside the terrain");
        }
    }
}
