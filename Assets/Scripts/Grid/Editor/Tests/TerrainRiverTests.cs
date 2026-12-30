using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor.Tests
{
    /// <summary>
    /// EditMode tests of path features / rivers (ticket 0090, Phase 3):
    /// course, water level, bed (computed, heightmap untouched, never in
    /// the rail corridor), segmentation at cell borders, ids and saving.
    /// Terrain: 5 x 3 cells of 1.2, 8 steps per cell, a gentle slope
    /// falling towards +x (1.0 at x = -0.6 down to 0.52 at the far edge).
    /// </summary>
    public class TerrainRiverTests
    {
        private const int W = 5, H = 3, Steps = 8;
        private const float Cell = 1.2f, Eps = 1e-3f;

        private readonly List<Object> created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        private static float Slope(Vector2 p) => 1f - 0.08f * (p.x + 0.6f);

        private TerrainAuthoringData CreateTerrain()
        {
            TerrainAuthoringData data = ScriptableObject.CreateInstance<TerrainAuthoringData>();
            created.Add(data);
            int sx = W * Steps + 1, sy = H * Steps + 1;
            float[] heights = new float[sx * sy];
            data.Assign(W, H, Steps, Cell, heights, "test");
            for (int vy = 0; vy < sy; vy++)
                for (int vx = 0; vx < sx; vx++)
                    heights[data.SampleIndex(vx, vy)] = Slope(data.SamplePosition(vx, vy));
            return data;
        }

        private TerrainFeatureDefinition RiverDefinition()
        {
            TerrainFeatureDefinition d = ScriptableObject.CreateInstance<TerrainFeatureDefinition>();
            d.Configure("river", "Fluss", TerrainFeatureKind.Path, TerrainFeaturePlaceholderShape.Tree, Color.blue);
            created.Add(d);
            return d;
        }

        /// Straight river along row y = 1 from cell 0 to cell 4.
        private TerrainPathFeature StraightRiver(TerrainAuthoringData data)
        {
            TerrainPathFeature river = data.Features.AddPath(RiverDefinition());
            river.AddPoint(new Vector2(0f, 1.2f));
            river.AddPoint(new Vector2(2.4f, 1.3f));
            river.AddPoint(new Vector2(4.8f, 1.2f));
            river.Width = 0.3f;
            river.Depth = 0.1f;
            return river;
        }

        private TerrainAuthoringData View(TerrainAuthoringData data, TerrainFeatureCorridor corridor = null)
        {
            TerrainAuthoringData view = data.CreateSurfaceView(corridor);
            created.Add(view);
            return view;
        }

        [Test]
        public void Course_PassesThroughTheControlPoints()
        {
            List<Vector2> control = new List<Vector2> { new Vector2(0f, 0f), new Vector2(1f, 0.5f), new Vector2(2f, -0.3f), new Vector2(3f, 0.2f) };
            TerrainPathCourse course = TerrainPathCourse.Build(control, 0.05f);
            Assert.Less(Vector2.Distance(course.Points[0], control[0]), Eps);
            Assert.Less(Vector2.Distance(course.Points[course.Count - 1], control[3]), Eps);
            foreach (Vector2 p in control)
            {
                float best = float.MaxValue;
                foreach (Vector2 q in course.Points) best = Mathf.Min(best, Vector2.Distance(p, q));
                Assert.Less(best, Eps, $"course misses control point {p}");
            }
            for (int i = 1; i < course.Count; i++)
            {
                Assert.Less(Vector2.Distance(course.Points[i - 1], course.Points[i]), 0.1f, "dense, no jumps");
                Assert.Greater(course.Distances[i], course.Distances[i - 1]);
            }
        }

        [Test]
        public void WaterLevel_NeverRisesDownstream()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainPathFeature river = data.Features.AddPath(RiverDefinition());
            // Upstream (x = 4.5) is LOWER than downstream (x = 0): the water must not climb.
            river.AddPoint(new Vector2(4.5f, 1.2f));
            river.AddPoint(new Vector2(0f, 1.2f));
            TerrainPathCourse course = TerrainPathCourse.Build(river.Points, 0.05f);
            float[] levels = TerrainRiverGeometry.WaterLevels(course, river.Width, 0.04f, data.SampleHeight, 0.01f);
            for (int i = 1; i < levels.Length; i++) Assert.LessOrEqual(levels[i], levels[i - 1] + 1e-6f);
            Assert.AreEqual(Slope(new Vector2(4.5f, 0f)) - 0.04f, levels[levels.Length - 1], 0.01f, "stays at the source's level");
        }

        [Test]
        public void SurfaceView_CarvesTheBed_HeightmapStaysUntouched()
        {
            TerrainAuthoringData data = CreateTerrain();
            float[] before = (float[])data.Heights.Clone();
            StraightRiver(data);
            TerrainAuthoringData view = View(data);

            CollectionAssert.AreEqual(before, data.Heights, "the asset's heightmap is never changed");
            Assert.IsTrue(view.IsSurfaceView);
            CollectionAssert.AreEqual(before, view.BaseHeights);

            int lowered = 0;
            for (int k = 0; k < before.Length; k++)
            {
                Assert.LessOrEqual(view.Heights[k], before[k] + 1e-6f, "a bed only lowers");
                if (view.Heights[k] < before[k] - 1e-4f) lowered++;
            }
            Assert.Greater(lowered, 0);

            // At the center of the course: water level minus depth.
            Vector2 mid = new Vector2(2.4f, 1.3f);
            float bed = view.SampleHeight(mid);
            Assert.Less(bed, Slope(mid) - 0.04f - 0.02f, "bed lies below the water");
            Assert.Greater(view.SampleWater(mid), 0.5f);

            // Far away: untouched.
            Vector2 far = new Vector2(2.4f, -0.4f);
            Assert.AreEqual(Slope(far), view.SampleHeight(far), Eps);
            Assert.AreEqual(0f, view.SampleWater(far), Eps);
        }

        [Test]
        public void SurfaceView_LeavesTheRailCorridor()
        {
            TerrainAuthoringData data = CreateTerrain();
            StraightRiver(data);
            // A track column across the river at cell column 2 (x = 2.4).
            bool[] blocked = new bool[data.SamplesX * data.SamplesY];
            int column = 2 * Steps + Steps / 2;
            for (int vy = 0; vy < data.SamplesY; vy++) blocked[data.SampleIndex(column, vy)] = true;
            TerrainFeatureCorridor corridor = new TerrainFeatureCorridor(blocked, data.SamplesX, data.SamplesY, Steps, Cell);

            TerrainAuthoringData view = View(data, corridor);
            for (int vy = 0; vy < data.SamplesY; vy++)
            {
                int k = data.SampleIndex(column, vy);
                Assert.AreEqual(data.Heights[k], view.Heights[k], 1e-6f, "the river passes UNDER the track - the corridor keeps its height");
            }

            Mesh water = TerrainRiverGeometry.BuildWaterMesh(data.Features.Paths[0], Cell, Steps, data.SampleHeight, corridor, 0.02f);
            created.Add(water);
            int[] triangles = water.triangles;
            Vector3[] vertices = water.vertices;
            for (int t = 0; t < triangles.Length; t++)
                Assert.Greater(Mathf.Abs(vertices[triangles[t]].x - 2.4f), 0.05f, "no water drawn over the track");
            Assert.Greater(triangles.Length, 0);
        }

        [Test]
        public void Segmentation_FollowsTheCellsInOrder()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainPathFeature river = StraightRiver(data);
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            TerrainPathCourse course = TerrainPathCourse.Build(river.Points, 0.02f);
            float[] levels = TerrainRiverGeometry.WaterLevels(course, river.Width, 0.04f, data.SampleHeight, 0.01f);
            List<TerrainFeatureSegment> segments = TerrainPathSegmentation.Compute(river, space, course, levels);

            Assert.AreEqual(5, segments.Count, "cells (0..4, 1)");
            for (int i = 0; i < segments.Count; i++)
            {
                TerrainFeatureSegment s = segments[i];
                Assert.AreEqual(river.Id, s.featureId, "one shared identity");
                Assert.AreEqual(i, s.order);
                Assert.AreEqual(new Vector2Int(i, 1), s.originalCell);
                Assert.AreEqual(i == 0 ? Direction.None : Direction.Left, s.entrySide);
                Assert.AreEqual(i == segments.Count - 1 ? Direction.None : Direction.Right, s.exitSide);
                Assert.LessOrEqual(s.exitLevel, s.entryLevel + 1e-6f, "downhill inside the segment");
                if (i == 0) continue;
                TerrainFeatureSegment previous = segments[i - 1];
                Vector2 exit = space.ToPosition(previous.originalCell, previous.exitLocal);
                Vector2 entry = space.ToPosition(s.originalCell, s.entryLocal);
                Assert.Less(Vector2.Distance(exit, entry), 1e-4f, "segments meet in one point");
                Assert.AreEqual(previous.endDistance, s.startDistance, 1e-5f, "no gap along the course");
                Assert.AreEqual(previous.exitLevel, s.entryLevel, 1e-5f, "water level continues");
                Assert.AreEqual(0.6f, s.entryLocal.x * -1f, 1e-4f, "entry on the left edge");
            }
            Assert.AreEqual(course.Length, segments[segments.Count - 1].endDistance, 1e-4f);
        }

        [Test]
        public void Segmentation_SameCellTwice_TwoSegments_OutsideSkipped()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainPathFeature river = data.Features.AddPath(RiverDefinition());
            river.AddPoint(new Vector2(0f, 0f));      // cell (0,0)
            river.AddPoint(new Vector2(1.2f, 0f));    // cell (1,0)
            river.AddPoint(new Vector2(1.2f, 1.2f));  // cell (1,1)
            river.AddPoint(new Vector2(0.1f, 1.2f));  // cell (0,1)
            river.AddPoint(new Vector2(0.1f, 0.1f));  // back into (0,0)
            river.AddPoint(new Vector2(0.1f, -2f));   // leaves the grid downwards
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            TerrainPathCourse course = TerrainPathCourse.Build(river.Points, 0.02f);
            float[] levels = TerrainRiverGeometry.WaterLevels(course, river.Width, 0.04f, data.SampleHeight, 0.01f);
            List<TerrainFeatureSegment> segments = TerrainPathSegmentation.Compute(river, space, course, levels);

            int inFirstCell = 0;
            HashSet<int> orders = new HashSet<int>();
            foreach (TerrainFeatureSegment s in segments)
            {
                Assert.IsTrue(space.InBounds(s.originalCell), "parts outside the grid are skipped");
                Assert.IsTrue(orders.Add(s.order), "order is unique");
                if (s.originalCell == Vector2Int.zero) inFirstCell++;
            }
            Assert.GreaterOrEqual(inFirstCell, 2, "entering a cell again gives a new segment");
            Assert.AreEqual(Direction.Down, segments[segments.Count - 1].exitSide, "leaves through the grid's lower edge");
        }

        [Test]
        public void PathIds_ShareTheCounter_AndSurviveSaving()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainFeatureDefinition tree = ScriptableObject.CreateInstance<TerrainFeatureDefinition>();
            created.Add(tree);
            int treeId = data.Features.AddAt(tree, Vector2Int.zero, Vector2.zero).Id;
            TerrainPathFeature river = StraightRiver(data);
            Assert.AreNotEqual(treeId, river.Id);

            TerrainAuthoringData loaded = ScriptableObject.CreateInstance<TerrainAuthoringData>();
            created.Add(loaded);
            EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(data), loaded);
            Assert.AreEqual(1, loaded.Features.PathCount);
            TerrainPathFeature back = loaded.Features.Paths[0];
            Assert.AreEqual(river.Id, back.Id);
            Assert.AreEqual(3, back.PointCount);
            Assert.AreEqual(river.Points[1], back.Points[1]);
            Assert.AreEqual(0.3f, back.Width, Eps);
            Assert.AreEqual(0.1f, back.Depth, Eps);
            Assert.AreEqual(data.Features.ComputePathsHash(), loaded.Features.ComputePathsHash());
            Assert.AreEqual(0, loaded.Features.Repair());
        }

        [Test]
        public void Placement_RefusesTreesInTheRiver()
        {
            TerrainAuthoringData data = CreateTerrain();
            StraightRiver(data);
            TerrainAuthoringData view = View(data);
            TerrainFeatureDefinition tree = ScriptableObject.CreateInstance<TerrainFeatureDefinition>();
            tree.Placement.maxSlopeDegrees = 90f;
            created.Add(tree);
            Assert.AreEqual(TerrainFeatureSpot.InWater, TerrainFeaturePlacement.Check(view, null, null, tree, new Vector2(2.4f, 1.3f)));
            Assert.AreEqual(TerrainFeatureSpot.Ok, TerrainFeaturePlacement.Check(view, null, null, tree, new Vector2(2.4f, 0.3f)));
        }
    }
}
