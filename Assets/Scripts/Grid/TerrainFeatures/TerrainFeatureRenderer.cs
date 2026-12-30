using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Builds the GameObjects of a TerrainFeatureLayer (ticket 0090) - the
    /// rendering half of the data/rendering split. The objects are pure
    /// output: rebuilt from the data at any time, never saved, never read
    /// back. One child per instance (named "typeId#id", tagged with a
    /// TerrainFeatureView), placed by an ITerrainFeatureSurface:
    ///
    ///   rotation = surface alignment (definition's alignToSurface) * the instance's own rotation
    ///   scale    = the instance's own scale
    ///
    /// Used by the editor preview and the placement tools (Refresh/Remove per
    /// id) on the authored layer (Rebuild), and by the game's terrain and the
    /// puzzle's arrangement preview on the terrain blocks (RebuildPlaced,
    /// Phase 4). In the
    /// editor, `hideFlags` keeps preview objects out of the scene file.
    /// </summary>
    public sealed class TerrainFeatureRenderer : MonoBehaviour
    {
        public const string ObjectName = "TerrainFeatures";

        private readonly Dictionary<int, GameObject> views = new Dictionary<int, GameObject>();
        private readonly Dictionary<int, GameObject> pathViews = new Dictionary<int, GameObject>();
        private readonly List<GameObject> pieceViews = new List<GameObject>(); // river pieces of placed terrain blocks (RebuildPlaced)
        private readonly List<GameObject> bedViews = new List<GameObject>();   // their bed bands (Phase 5)
        private readonly List<GameObject> bridgeViews = new List<GameObject>(); // their bridges under the track (0084 follow-up)
        private static Material bedFallback;
        private static Material bridgeFallback;
        private static Material archMaterial;
        private static Material waterFallback;
        private ITerrainFeatureSurface surface;
        private HideFlags childFlags;

        public int ViewCount => views.Count;
        public int PathViewCount => pathViews.Count;
        public int PieceViewCount => pieceViews.Count;
        public int BedViewCount => bedViews.Count;
        public int BridgeViewCount => bridgeViews.Count;
        public IReadOnlyList<GameObject> BridgeViews => bridgeViews;

        public static TerrainFeatureRenderer Create(Transform parent, HideFlags hideFlags = HideFlags.None)
        {
            GameObject go = new GameObject(ObjectName) { hideFlags = hideFlags };
            go.transform.SetParent(parent, false);
            TerrainFeatureRenderer renderer = go.AddComponent<TerrainFeatureRenderer>();
            renderer.childFlags = hideFlags;
            return renderer;
        }

        /// Throws away every object and draws `layer` anew on `featureSurface`.
        public void Rebuild(TerrainFeatureLayer layer, ITerrainFeatureSurface featureSurface)
        {
            Clear();
            surface = featureSurface;
            if (layer == null || surface == null) return;
            foreach (TerrainFeatureInstance instance in layer.Instances) Refresh(instance);
            foreach (TerrainPathFeature path in layer.Paths) RefreshPath(path);
        }

        /// Throws away every object and draws the features the terrain blocks
        /// carry (TerrainBlockData.FeatureSnapshot), each on the cell its
        /// block lies on now (ticket 0090, Phase 4).
        public void RebuildPlaced(PlacedFeatureSurface placed)
        {
            Clear();
            surface = placed;
            if (placed == null) return;
            for (int index = 0; index < placed.CellCount; index++)
            {
                TerrainBlockData block = placed.BlockAt(index);
                if (block == null) continue;
                TerrainBlockFeatures snapshot = block.FeatureSnapshot;
                foreach (TerrainFeatureInstance instance in snapshot.Instances) Refresh(instance);
                foreach (TerrainBlockRiverPiece piece in snapshot.Rivers)
                    AddPiece(piece, placed.BuildPieceMesh(piece, index), placed.BuildBedMesh(piece, index), placed.BuildBridgeMesh(piece, index));
            }

            // Empty free slots (15-Puzzle): their own features, like their landscape.
            foreach (KeyValuePair<Vector2Int, TerrainBlockFeatures> slot in placed.VisibleFreeSlots)
            {
                foreach (TerrainFeatureInstance instance in slot.Value.Instances) Refresh(instance);
                foreach (TerrainBlockRiverPiece piece in slot.Value.Rivers)
                    AddPiece(piece, placed.BuildFreeSlotPieceMesh(piece, slot.Key), placed.BuildFreeSlotBedMesh(piece, slot.Key));
            }
        }

        private void AddPiece(TerrainBlockRiverPiece piece, Mesh water, Mesh bed, Mesh bridge = null)
        {
            string name = $"{piece.FeatureTypeId}#{piece.FeatureId}.{piece.Order}";
            if (water != null) pieceViews.Add(CreateWaterView(name, water, piece.Definition, piece.FeatureId));
            if (bed != null) bedViews.Add(CreateBedView(name + " Bett", bed, piece.Definition, piece.FeatureId));
            if (bridge != null) bridgeViews.Add(CreateBridgeView(name + " Brücke", bridge, piece.Definition, piece.FeatureId));
        }

        /// Stone walls (submesh 0: the definition's bridge material, or a
        /// plain lit one in its bridge color) and dark arch openings
        /// (submesh 1) - see TerrainRiverBridge.
        private GameObject CreateBridgeView(string name, Mesh mesh, TerrainFeatureDefinition definition, int id)
        {
            GameObject view = new GameObject(name);
            view.transform.SetParent(transform, false);
            view.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = view.AddComponent<MeshRenderer>();
            Material stone = definition != null && definition.BridgeMaterial != null ? definition.BridgeMaterial : BridgeFallback();
            renderer.sharedMaterials = new[] { stone, ArchMaterial() };
            if (definition == null || definition.BridgeMaterial == null)
            {
                MaterialPropertyBlock properties = new MaterialPropertyBlock();
                Color color = definition != null ? definition.BridgeColor : new Color(0.63f, 0.60f, 0.55f);
                properties.SetColor("_BaseColor", color);
                properties.SetColor("_Color", color);
                renderer.SetPropertyBlock(properties, 0); // the stone only, not the arch
            }
            TerrainFeatureView info = view.AddComponent<TerrainFeatureView>();
            info.Init(id, definition, TerrainFeaturePart.Bridge);
            AttachEffects(info);
            if (childFlags != HideFlags.None) SetFlags(view.transform, childFlags);
            return view;
        }

        private static Material BridgeFallback()
        {
            if (bridgeFallback != null) return bridgeFallback;
            bridgeFallback = new Material(RuntimeShaders.Lit) { hideFlags = HideFlags.DontSave, enableInstancing = true, name = "RiverBridge" };
            if (bridgeFallback.HasProperty("_Smoothness")) bridgeFallback.SetFloat("_Smoothness", 0.15f);
            if (bridgeFallback.HasProperty("_Metallic")) bridgeFallback.SetFloat("_Metallic", 0f);
            return bridgeFallback;
        }

        private static Material ArchMaterial()
        {
            if (archMaterial != null) return archMaterial;
            archMaterial = new Material(RuntimeShaders.Lit) { hideFlags = HideFlags.DontSave, name = "RiverBridgeArch" };
            Color dark = new Color(0.07f, 0.08f, 0.09f);
            if (archMaterial.HasProperty("_BaseColor")) archMaterial.SetColor("_BaseColor", dark);
            if (archMaterial.HasProperty("_Color")) archMaterial.SetColor("_Color", dark);
            if (archMaterial.HasProperty("_Smoothness")) archMaterial.SetFloat("_Smoothness", 0f);
            return archMaterial;
        }

        private GameObject CreateBedView(string name, Mesh mesh, TerrainFeatureDefinition definition, int id)
        {
            GameObject view = new GameObject(name);
            view.transform.SetParent(transform, false);
            view.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = view.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.sharedMaterial = definition != null && definition.BedMaterial != null ? definition.BedMaterial : BedFallback();
            if (definition == null || definition.BedMaterial == null)
            {
                MaterialPropertyBlock properties = new MaterialPropertyBlock();
                Color color = definition != null ? definition.BedColor : new Color(0.42f, 0.36f, 0.26f);
                properties.SetColor("_BaseColor", color);
                properties.SetColor("_Color", color);
                renderer.SetPropertyBlock(properties);
            }
            TerrainFeatureView info = view.AddComponent<TerrainFeatureView>();
            info.Init(id, definition, TerrainFeaturePart.Bed);
            AttachEffects(info);
            if (childFlags != HideFlags.None) SetFlags(view.transform, childFlags);
            return view;
        }

        private static Material BedFallback()
        {
            if (bedFallback != null) return bedFallback;
            bedFallback = new Material(RuntimeShaders.Lit) { hideFlags = HideFlags.DontSave, enableInstancing = true, name = "RiverBed" };
            if (bedFallback.HasProperty("_Smoothness")) bedFallback.SetFloat("_Smoothness", 0.1f);
            if (bedFallback.HasProperty("_Metallic")) bedFallback.SetFloat("_Metallic", 0f);
            return bedFallback;
        }

        /// The definition's effects for this part (TerrainFeatureEffect, Phase 5).
        private static void AttachEffects(TerrainFeatureView view)
        {
            TerrainFeatureDefinition definition = view.Definition;
            if (definition == null) return;
            foreach (TerrainFeatureEffect effect in definition.Effects)
            {
                if (effect != null && effect.AppliesTo(view.Part)) effect.Attach(view);
            }
        }

        /// (Re)draws one path feature's water - live while its points are dragged.
        public void RefreshPath(TerrainPathFeature path)
        {
            if (path == null) return;
            Mesh reuse = null;
            if (pathViews.TryGetValue(path.Id, out GameObject existing) && existing != null)
                reuse = existing.GetComponent<MeshFilter>().sharedMesh;

            Mesh mesh = surface?.BuildPathMesh(path, reuse);
            if (mesh == null) { RemovePath(path.Id); return; }
            if (existing != null) return; // mesh updated in place

            pathViews[path.Id] = CreateWaterView($"{path.FeatureTypeId}#{path.Id}", mesh, path.Definition, path.Id);
        }

        private GameObject CreateWaterView(string name, Mesh mesh, TerrainFeatureDefinition definition, int id)
        {
            GameObject view = new GameObject(name);
            view.transform.SetParent(transform, false);
            view.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = view.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = definition != null && definition.WaterMaterial != null ? definition.WaterMaterial : WaterFallback();
            if (definition == null || definition.WaterMaterial == null)
            {
                MaterialPropertyBlock properties = new MaterialPropertyBlock();
                Color color = definition != null ? definition.WaterColor : new Color(0.22f, 0.48f, 0.78f);
                properties.SetColor("_BaseColor", color);
                properties.SetColor("_Color", color);
                renderer.SetPropertyBlock(properties);
            }
            TerrainFeatureView info = view.AddComponent<TerrainFeatureView>();
            info.Init(id, definition, TerrainFeaturePart.Water);
            AttachEffects(info);
            if (childFlags != HideFlags.None) SetFlags(view.transform, childFlags);
            return view;
        }

        public void RemovePath(int id)
        {
            if (!pathViews.TryGetValue(id, out GameObject view)) return;
            pathViews.Remove(id);
            if (view != null)
            {
                Mesh mesh = view.GetComponent<MeshFilter>().sharedMesh;
                DestroyObject(view);
                if (mesh != null) DestroyAsset(mesh);
            }
        }

        private static Material WaterFallback()
        {
            if (waterFallback != null) return waterFallback;
            waterFallback = new Material(RuntimeShaders.Lit) { hideFlags = HideFlags.DontSave, enableInstancing = true };
            if (waterFallback.HasProperty("_Smoothness")) waterFallback.SetFloat("_Smoothness", 0.85f);
            if (waterFallback.HasProperty("_Metallic")) waterFallback.SetFloat("_Metallic", 0f);
            return waterFallback;
        }

        /// (Re)draws one instance - after it was added, moved or changed.
        public void Refresh(TerrainFeatureInstance instance)
        {
            if (instance == null) return;
            Remove(instance.Id);
            if (surface == null || !surface.TryResolve(instance, out Vector3 position, out Vector3 normal)) return;

            TerrainFeatureDefinition definition = instance.Definition;
            GameObject view;
            if (definition != null && definition.Prefab != null)
            {
                view = Instantiate(definition.Prefab, transform, false);
            }
            else
            {
                view = new GameObject();
                view.transform.SetParent(transform, false);
                TerrainFeaturePlaceholder.Build(view.transform, definition, instance.Seed);
            }
            view.name = $"{instance.FeatureTypeId}#{instance.Id}";
            TerrainFeatureView info = view.AddComponent<TerrainFeatureView>();
            info.Init(instance.Id, definition, TerrainFeaturePart.Instance);

            float align = definition != null ? definition.Placement.alignToSurface : 0f;
            Quaternion surfaceTilt = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, normal), align);
            view.transform.localPosition = position;
            view.transform.localRotation = surfaceTilt * instance.Rotation;
            view.transform.localScale = instance.Scale;
            AttachEffects(info); // after placing: effects may remember the rest pose

            if (childFlags != HideFlags.None) SetFlags(view.transform, childFlags);
            views[instance.Id] = view;
        }

        public void Remove(int id)
        {
            if (!views.TryGetValue(id, out GameObject view)) return;
            views.Remove(id);
            DestroyObject(view);
        }

        public void Clear()
        {
            foreach (GameObject view in views.Values) DestroyObject(view);
            views.Clear();
            foreach (int id in new List<int>(pathViews.Keys)) RemovePath(id);
            foreach (GameObject view in pieceViews) DestroyWaterView(view);
            pieceViews.Clear();
            foreach (GameObject view in bedViews) DestroyWaterView(view);
            bedViews.Clear();
            foreach (GameObject view in bridgeViews) DestroyWaterView(view);
            bridgeViews.Clear();
        }

        private static void DestroyWaterView(GameObject view)
        {
            if (view == null) return;
            Mesh mesh = view.GetComponent<MeshFilter>().sharedMesh;
            DestroyObject(view);
            if (mesh != null) DestroyAsset(mesh);
        }

        private void OnDestroy()
        {
            // Water meshes are generated - free them with the renderer.
            foreach (GameObject view in pathViews.Values)
            {
                if (view != null && view.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null) DestroyAsset(filter.sharedMesh);
            }
            pathViews.Clear();
            foreach (List<GameObject> list in new[] { pieceViews, bedViews, bridgeViews })
            {
                foreach (GameObject view in list)
                {
                    if (view != null && view.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null) DestroyAsset(filter.sharedMesh);
                }
                list.Clear();
            }
        }

        private static void DestroyAsset(Object o)
        {
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }

        public bool TryGetView(int id, out GameObject view) => views.TryGetValue(id, out view);

        private static void SetFlags(Transform t, HideFlags flags)
        {
            t.gameObject.hideFlags = flags;
            foreach (Transform child in t) SetFlags(child, flags);
        }

        private static void DestroyObject(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) Destroy(go);
            else DestroyImmediate(go);
        }
    }
}
