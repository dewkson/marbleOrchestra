using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor.Tests
{
    /// <summary>
    /// EditMode tests of the terrain feature layer (ticket 0090, Phase 1):
    /// ids, cell assignment, exact restore from cell + local position,
    /// serialization, surface sampling, and that features survive the
    /// heights being regenerated. Terrain: 4 x 3 cells of 1.2, 4 steps per
    /// cell, heights = a plane (0.5 + 0.1 * x + 0.05 * z) so every
    /// interpolated height is known exactly.
    /// </summary>
    public class TerrainFeatureTests
    {
        private const int W = 4, H = 3, Steps = 4;
        private const float Cell = 1.2f, Eps = 1e-4f;

        private const string TempAssetPath = "Assets/__TerrainFeatureTestDefinition.asset";

        private readonly List<Object> created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in created) if (o != null && !AssetDatabase.Contains(o)) Object.DestroyImmediate(o);
            created.Clear();
            if (AssetDatabase.LoadAssetAtPath<Object>(TempAssetPath) != null) AssetDatabase.DeleteAsset(TempAssetPath);
        }

        private static float Plane(Vector2 p) => 0.5f + 0.1f * p.x + 0.05f * p.y;

        private TerrainAuthoringData CreateTerrain()
        {
            TerrainAuthoringData data = ScriptableObject.CreateInstance<TerrainAuthoringData>();
            created.Add(data);
            int sx = W * Steps + 1, sy = H * Steps + 1;
            float[] heights = new float[sx * sy];
            data.Assign(W, H, Steps, Cell, heights, "test");
            for (int vy = 0; vy < sy; vy++)
                for (int vx = 0; vx < sx; vx++)
                    heights[data.SampleIndex(vx, vy)] = Plane(data.SamplePosition(vx, vy));
            return data;
        }

        private TerrainFeatureDefinition CreateDefinition(string typeId = "pine_tree")
        {
            TerrainFeatureDefinition definition = ScriptableObject.CreateInstance<TerrainFeatureDefinition>();
            definition.Configure(typeId, "Kiefer", TerrainFeatureKind.Local, TerrainFeaturePlaceholderShape.Tree, Color.green);
            definition.Placement.surfaceOffset = 0f;
            created.Add(definition);
            return definition;
        }

        private static TerrainFeatureSpace Space => new TerrainFeatureSpace(W, H, Cell);

        [Test]
        public void Ids_AreUniqueAndNeverReused()
        {
            TerrainFeatureLayer layer = new TerrainFeatureLayer();
            TerrainFeatureDefinition definition = CreateDefinition();
            int a = layer.AddAt(definition, new Vector2Int(0, 0), Vector2.zero).Id;
            int b = layer.AddAt(definition, new Vector2Int(1, 0), Vector2.zero).Id;
            Assert.AreNotEqual(a, b);

            Assert.IsTrue(layer.Remove(b));
            int c = layer.AddAt(definition, new Vector2Int(1, 0), Vector2.zero).Id;
            Assert.AreNotEqual(b, c, "a removed id must not come back");

            layer.Clear();
            Assert.Greater(layer.AddAt(definition, Vector2Int.zero, Vector2.zero).Id, c, "ids keep growing after Clear");
        }

        [Test]
        public void Repair_FixesDuplicateIds()
        {
            TerrainFeatureLayer layer = new TerrainFeatureLayer();
            TerrainFeatureDefinition definition = CreateDefinition();
            TerrainFeatureInstance first = layer.AddAt(definition, Vector2Int.zero, Vector2.zero);
            TerrainFeatureInstance second = layer.AddAt(definition, Vector2Int.one, Vector2.zero);
            // Simulate a hand-edited asset: a copied entry with the same id.
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(first), second);

            Assert.AreEqual(1, layer.Repair());
            Assert.AreNotEqual(layer.Instances[0].Id, layer.Instances[1].Id);
            Assert.Greater(layer.NextId, Mathf.Max(layer.Instances[0].Id, layer.Instances[1].Id));
            Assert.AreEqual(0, layer.Repair(), "a consistent layer stays unchanged");
        }

        [Test]
        public void TryLocate_AssignsCellsAtBordersAndRejectsOutside()
        {
            TerrainFeatureSpace space = Space;

            Assert.IsTrue(space.TryLocate(new Vector2(0f, 0f), out Vector2Int cell, out Vector2 local));
            Assert.AreEqual(new Vector2Int(0, 0), cell);
            Assert.AreEqual(Vector2.zero, local);

            // Exactly on the border between cell 0 and 1 -> the right one.
            Assert.IsTrue(space.TryLocate(new Vector2(0.6f, 0f), out cell, out local));
            Assert.AreEqual(new Vector2Int(1, 0), cell);
            Assert.AreEqual(-0.6f, local.x, Eps);

            // Outer border of the grid still belongs to the last cell.
            Assert.IsTrue(space.TryLocate(new Vector2((W - 0.5f) * Cell, (H - 0.5f) * Cell), out cell, out local));
            Assert.AreEqual(new Vector2Int(W - 1, H - 1), cell);
            Assert.IsTrue(space.TryLocate(new Vector2(-0.6f, -0.6f), out cell, out _));
            Assert.AreEqual(new Vector2Int(0, 0), cell);

            Assert.IsFalse(space.TryLocate(new Vector2(-0.7f, 0f), out _, out _));
            Assert.IsFalse(space.TryLocate(new Vector2(0f, H * Cell), out _, out _));
        }

        [Test]
        public void CellAndLocal_RestoreTheExactPosition()
        {
            TerrainFeatureSpace space = Space;
            System.Random random = new System.Random(7);
            for (int i = 0; i < 200; i++)
            {
                Vector2 p = new Vector2((float)random.NextDouble() * W * Cell - 0.6f, (float)random.NextDouble() * H * Cell - 0.6f);
                Assert.IsTrue(space.TryLocate(p, out Vector2Int cell, out Vector2 local));
                Assert.IsTrue(space.InBounds(cell));
                Assert.LessOrEqual(Mathf.Abs(local.x), space.HalfCell + Eps);
                Assert.LessOrEqual(Mathf.Abs(local.y), space.HalfCell + Eps);
                Vector2 back = space.ToPosition(cell, local);
                Assert.AreEqual(p.x, back.x, Eps);
                Assert.AreEqual(p.y, back.y, Eps);
            }
        }

        [Test]
        public void Move_AcrossBorder_ReassignsCellAndKeepsId()
        {
            TerrainFeatureLayer layer = new TerrainFeatureLayer();
            TerrainFeatureInstance tree = layer.Add(CreateDefinition(), Space, new Vector2(0.5f, 0.1f));
            Assert.AreEqual(new Vector2Int(0, 0), tree.OriginalCell);
            int id = tree.Id;

            Assert.IsTrue(layer.Move(id, Space, new Vector2(0.7f, 0.1f)));
            Assert.AreEqual(new Vector2Int(1, 0), tree.OriginalCell);
            Assert.AreEqual(-0.5f, tree.LocalPosition.x, Eps);
            Assert.AreEqual(id, tree.Id);

            Assert.IsFalse(layer.Move(id, Space, new Vector2(-5f, 0f)), "outside the grid");
            Assert.AreEqual(new Vector2Int(1, 0), tree.OriginalCell, "a refused move changes nothing");

            List<TerrainFeatureInstance> inCell = new List<TerrainFeatureInstance>();
            layer.GetInCell(new Vector2Int(1, 0), inCell);
            Assert.AreEqual(1, inCell.Count);
            layer.GetInCell(new Vector2Int(0, 0), inCell);
            Assert.AreEqual(0, inCell.Count);
        }

        [Test]
        public void SampleHeight_IsExactAtSamplesAndBetween()
        {
            TerrainAuthoringData data = CreateTerrain();
            Assert.AreEqual(data.GetHeight(3, 5), data.SampleHeight(data.SamplePosition(3, 5)), Eps);
            Vector2 p = new Vector2(1.37f, 0.83f);
            Assert.AreEqual(Plane(p), data.SampleHeight(p), Eps, "bilinear on a plane is exact");
            Vector3 n = data.SampleNormal(p);
            Vector3 expected = new Vector3(-0.1f, 1f, -0.05f).normalized;
            Assert.Less(Vector3.Angle(expected, n), 0.1f);
        }

        [Test]
        public void SingleFeature_SavedAndLoaded_RestoresExactly()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainFeatureDefinition definition = CreateDefinition();
            // A real asset, like every definition in the editor: Unity
            // stores asset references by GUID + fileID, which an in-memory
            // object doesn't have. Deleted again in TearDown.
            AssetDatabase.CreateAsset(definition, TempAssetPath);
            TerrainFeatureInstance tree = data.Features.AddAt(definition, new Vector2Int(2, 1), new Vector2(0.25f, -0.4f));
            tree.Rotation = Quaternion.Euler(0f, 123f, 0f);
            tree.Scale = new Vector3(1.1f, 1.1f, 1.1f);
            tree.HeightOffset = -0.02f;
            tree.SetParameter("sway", 0.3f);

            // Through Unity's own serializer, like saving and reopening the asset.
            string json = EditorJsonUtility.ToJson(data);
            TerrainAuthoringData loaded = ScriptableObject.CreateInstance<TerrainAuthoringData>();
            created.Add(loaded);
            EditorJsonUtility.FromJsonOverwrite(json, loaded);

            Assert.AreEqual(1, loaded.Features.Count);
            TerrainFeatureInstance back = loaded.Features.Instances[0];
            Assert.AreEqual(tree.Id, back.Id);
            Assert.AreSame(definition, back.Definition, "the definition stays a direct asset reference");
            Assert.AreEqual("pine_tree", back.FeatureTypeId);
            Assert.AreEqual(new Vector2Int(2, 1), back.OriginalCell);
            Assert.AreEqual(new Vector2(0.25f, -0.4f), back.LocalPosition);
            Assert.AreEqual(123f, back.Rotation.eulerAngles.y, 0.01f);
            Assert.AreEqual(tree.Scale, back.Scale);
            Assert.AreEqual(-0.02f, back.HeightOffset, Eps);
            Assert.AreEqual(0.3f, back.GetParameter("sway"), Eps);
            Assert.AreEqual(tree.Seed, back.Seed);
            Assert.AreEqual(data.Features.NextId, loaded.Features.NextId);

            // And it lands at the same spot on the surface.
            AuthoredFeatureSurface surface = new AuthoredFeatureSurface(loaded);
            Assert.IsTrue(surface.TryResolve(back, out Vector3 position, out Vector3 normal));
            Vector2 xz = new Vector2(2 * Cell + 0.25f, 1 * Cell - 0.4f);
            Vector3 expected = new Vector3(xz.x, Plane(xz), xz.y) + normal * -0.02f; // offset along the surface normal
            Assert.Less(Vector3.Distance(expected, position), Eps);
        }

        [Test]
        public void Features_SurviveRegeneratingAndFollowTheNewSurface()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainFeatureInstance tree = data.Features.AddAt(CreateDefinition(), new Vector2Int(1, 1), Vector2.zero);
            AuthoredFeatureSurface surface = new AuthoredFeatureSurface(data);
            Assert.IsTrue(surface.TryResolve(tree, out Vector3 before, out _));

            // Regenerate (Assign) with everything 1 higher.
            float[] higher = (float[])data.Heights.Clone();
            for (int i = 0; i < higher.Length; i++) higher[i] += 1f;
            data.Assign(W, H, Steps, Cell, higher, "test");

            Assert.AreEqual(1, data.Features.Count);
            Assert.IsTrue(surface.TryResolve(tree, out Vector3 after, out _));
            Assert.AreEqual(before.x, after.x, Eps);
            Assert.AreEqual(before.z, after.z, Eps);
            Assert.AreEqual(before.y + 1f, after.y, Eps);

            data.Clear();
            Assert.AreEqual(1, data.Features.Count, "removing the heights keeps the features");
            Assert.IsFalse(surface.TryResolve(tree, out _, out _), "but without terrain nothing is drawn");
        }

        [Test]
        public void Renderer_DrawsOneTaggedObjectPerInstance()
        {
            TerrainAuthoringData data = CreateTerrain();
            TerrainFeatureDefinition definition = CreateDefinition();
            data.Features.AddAt(definition, new Vector2Int(0, 0), Vector2.zero);
            TerrainFeatureInstance second = data.Features.AddAt(definition, new Vector2Int(3, 2), new Vector2(0.1f, 0.1f));
            data.Features.AddAt(definition, new Vector2Int(9, 9), Vector2.zero); // outside the grid: skipped

            GameObject root = new GameObject("FeatureTestRoot");
            created.Add(root);
            TerrainFeatureRenderer renderer = TerrainFeatureRenderer.Create(root.transform);
            renderer.Rebuild(data.Features, new AuthoredFeatureSurface(data));

            Assert.AreEqual(2, renderer.ViewCount);
            Assert.IsTrue(renderer.TryGetView(second.Id, out GameObject view));
            Assert.AreEqual(second.Id, view.GetComponent<TerrainFeatureView>().FeatureId);
            Assert.AreEqual($"pine_tree#{second.Id}", view.name);

            renderer.Remove(second.Id);
            Assert.AreEqual(1, renderer.ViewCount);
            Assert.AreEqual(3, data.Features.Count, "rendering never changes the data");
        }
    }
}
