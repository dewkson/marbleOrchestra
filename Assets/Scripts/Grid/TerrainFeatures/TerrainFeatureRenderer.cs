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
    /// Used by the editor preview now; the game's terrain (Phase 4) and the
    /// placement tools (Phase 2, Refresh/Remove per id) build on it. In the
    /// editor, `hideFlags` keeps preview objects out of the scene file.
    /// </summary>
    public sealed class TerrainFeatureRenderer : MonoBehaviour
    {
        public const string ObjectName = "TerrainFeatures";

        private readonly Dictionary<int, GameObject> views = new Dictionary<int, GameObject>();
        private ITerrainFeatureSurface surface;
        private HideFlags childFlags;

        public int ViewCount => views.Count;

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
            view.AddComponent<TerrainFeatureView>().Init(instance.Id, definition);

            float align = definition != null ? definition.Placement.alignToSurface : 0f;
            Quaternion surfaceTilt = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, normal), align);
            view.transform.localPosition = position;
            view.transform.localRotation = surfaceTilt * instance.Rotation;
            view.transform.localScale = instance.Scale;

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
