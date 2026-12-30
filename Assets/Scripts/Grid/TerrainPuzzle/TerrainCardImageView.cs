using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// A terrain top view (TerrainCardImage) drawn as a sprite on a card or
    /// a free slot of the 2D planning view (ticket 0084). Owns its texture
    /// and sprite and frees them with the GameObject.
    /// </summary>
    public sealed class TerrainCardImageView : MonoBehaviour
    {
        private Texture2D texture;
        private Sprite sprite;

        public SpriteRenderer Renderer { get; private set; }

        /// A child of `parent` showing `image` (ownership passes to the view)
        /// at `localPosition`, card-sized in parent units.
        public static TerrainCardImageView Create(Transform parent, string name, Texture2D image, Vector3 localPosition, int sortingOrder)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;

            TerrainCardImageView view = go.AddComponent<TerrainCardImageView>();
            view.texture = image;
            view.sprite = TerrainCardImage.CreateSprite(image);
            view.Renderer = go.AddComponent<SpriteRenderer>();
            view.Renderer.sprite = view.sprite;
            view.Renderer.sortingOrder = sortingOrder;
            return view;
        }

        private void OnDestroy()
        {
            if (sprite != null) Destroy(sprite);
            if (texture != null) Destroy(texture);
        }
    }
}
