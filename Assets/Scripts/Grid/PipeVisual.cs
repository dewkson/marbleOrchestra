using MarbleOrchestra.Localization;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Draws a pipe purely from its Direction flags (a "+" of arms towards
    /// each connected side). No hand-authored art needed per pipe type.
    /// Every card sits in a frame (see 0030) whose color carries all the
    /// state feedback - level default, locked, correctly connected, path
    /// complete (start reaches goal), and the click/drag selection
    /// highlight (see 0004) - using the colors and width configured once
    /// on the LevelData, instead of tinting the card face.
    /// Since 0077 the card face itself is usually a flat 3D block below
    /// the card (see PlanningCardBlocks/SetBlockFace): the face and the
    /// pipe arms are hidden then, and only what lies on top of the block
    /// is drawn here - the frame (a ring, so it leaves the block visible),
    /// the Start/Ziel label and a card picture. All sprites sit on an
    /// "Overlay" child lifted towards the camera (overlayLift), above
    /// every block decoration such as the Start/Goal tunnel; the top-down
    /// camera is orthographic, so the lift doesn't show.
    /// </summary>
    public class PipeVisual : MonoBehaviour
    {
        [SerializeField] private float armThickness = 0.15f;
        [SerializeField] private float hubSize = 0.2f;
        [SerializeField] private Color highlightColor = new Color(1f, 0.85f, 0.1f); // frame color while selected/dragged/hovered
        [SerializeField] private Color roleLabelColor = Color.white;
        // Rasterized at a high font size and scaled down via characterSize
        // (same on-card size as the former 32 / 0.05): a 32px glyph texture
        // got magnified on high-DPI phone screens and looked blurry.
        [SerializeField] private float roleLabelCharacterSize = 0.05f * 32f / 128f;
        [SerializeField] private int roleLabelFontSize = 128;
        [SerializeField] private float roleLabelTopOffset = 0.38f; // distance from card center to the label, so it sits above the pipe arms instead of on top of them
        [SerializeField] private int dragSortingBoost = 100; // added to every renderer's sortingOrder while dragged, so the card draws over every other pipe regardless of layout
        [SerializeField] private Color freeSlotColor = new Color(0f, 0f, 0f, 0.35f); // face of an empty 15-Puzzle slot (see 0067)
        [SerializeField] private Color freeSlotBorderColor = new Color(1f, 1f, 1f, 0.18f); // its faint outline
        [SerializeField] private int freeSlotSortingOffset = -20; // below every card renderer (min -1, see EnsureBuilt), so a card lying on the slot hides it

        /// How far the sprites float above the grid plane, towards the
        /// camera (see 0077) - above every card block decoration (the
        /// Start/Goal tunnel reaches at most half a cell up).
        public const float OverlayLift = 0.6f;

        /// How far a dragged card - block and sprites - is lifted on top of
        /// that (see SetDragElevated), so it covers every other card's
        /// block and sprites.
        public const float DragLift = 1.5f;

        /// How far an empty 15-Puzzle slot sits BELOW the grid plane: under
        /// the card blocks' top surface (a card lying on it hides it) but
        /// above the island's top face (see GroundIsland).
        public const float SlotDepth = 0.06f;

        /// Sorting order of an empty 15-Puzzle slot's face - its frame sits
        /// one below, everything drawn on the slot (its terrain view, see
        /// PathGrid.SetSlotTerrainImage) goes above.
        public int FreeSlotSortingOrder => freeSlotSortingOffset;

        private static Sprite pixelSprite;

        private Transform overlay;
        private readonly SpriteRenderer[] frameRenderers = new SpriteRenderer[4];
        private SpriteRenderer backgroundRenderer;
        private SpriteRenderer imageRenderer;
        private SpriteRenderer hubRenderer;
        private readonly SpriteRenderer[] armRenderers = new SpriteRenderer[4];
        private TextMesh roleLabel;
        private MeshRenderer roleLabelRenderer;
        private Color baseColor = Color.white;
        private LevelData style;
        private bool locked;
        private bool highlighted;
        private CellConnectivity connectivity = CellConnectivity.Disconnected;
        private bool dragElevated;
        private bool isBlockedVisual;
        private bool isFreeSlotVisual;
        private bool hasBlockFace;
        private bool showPipes;
        private Direction connections;
        private PipeRole role = PipeRole.Normal;
        private float frameAlpha = 1f; // pipe cards only (see 0071), so an instrument outline under the frame stays visible

        /// Opacity of this card's frame (see 0071) - set by PathGrid for
        /// pipe cards; blocked cells and free slots ignore it. The
        /// selection highlight always stays opaque.
        public void SetFrameAlpha(float alpha)
        {
            frameAlpha = Mathf.Clamp01(alpha);
            UpdateFrameColor();
        }

        /// True once a flat 3D card block lies below this card (see
        /// PlanningCardBlocks/0077): the block is the face and its groove
        /// the pipe, so the drawn face and arms are hidden. Without a block
        /// (e.g. a scene without TrackBlockSpawner) the card keeps its
        /// fully drawn look.
        public void SetBlockFace(bool blockFace)
        {
            EnsureBuilt();
            hasBlockFace = blockFace;
            ApplyFaceVisibility();
        }

        public void Refresh(PipeDefinition definition, LevelData levelStyle)
        {
            EnsureBuilt();
            style = levelStyle;
            isBlockedVisual = false;

            connections = definition != null ? definition.Connections : Direction.None;
            baseColor = definition != null ? definition.Color : Color.white;
            locked = definition != null && definition.Locked;
            backgroundRenderer.color = definition != null ? definition.BackgroundColor : Color.gray;

            Sprite image = definition != null ? definition.CardImage : null;
            ApplyFrameAndImage(image);

            showPipes = image == null || style.ShowPipesOnImageCards;

            hubRenderer.color = baseColor;
            for (int i = 0; i < DirectionExtensions.All.Length; i++) armRenderers[i].color = baseColor;
            ApplyFaceVisibility();

            role = definition != null ? definition.Role : PipeRole.Normal;
            roleLabel.text = RoleText(role);
            PositionRoleLabel((connections & Direction.Up) != 0);

            UpdateFrameColor();
        }

        /// Static, non-interactive card for a blocked cell (see 0030): no
        /// hub/arms, just the dark face inside the level's own frame, with
        /// the assigned picture on top if there is one.
        /// A null look - or one whose Image was never assigned - is
        /// explicitly fine and still draws the plain framed card: every
        /// blocked cell occupies its place in the 2D planning view, picture
        /// or not, so the grid reads as the same complete surface the 3D
        /// view builds out of it (0054). Non-interactive comes from the
        /// GameObject PathGrid.CreateBlockedVisual builds around this -
        /// it carries no collider, so GridInputHandler's raycasts pass
        /// straight through.
        public void RefreshBlocked(CardLook look, LevelData levelStyle)
        {
            EnsureBuilt();
            style = levelStyle;
            locked = false;
            isBlockedVisual = true;
            connections = Direction.None;
            showPipes = false;

            backgroundRenderer.color = new Color(0.18f, 0.18f, 0.18f);
            role = PipeRole.Normal;
            roleLabel.text = string.Empty;

            ApplyFrameAndImage(look != null ? look.Image : null);
            ApplyFaceVisibility();
            UpdateFrameColor();
        }

        /// The empty slot of a 15-Puzzle cell (see 0067): a dim, faintly
        /// outlined hole instead of a card, so a free cell reads as "a card
        /// can slide in here". Drawn below every card (freeSlotSortingOffset)
        /// since PathGrid builds one under every buildable cell and lets
        /// the cards cover the occupied ones. Sunk below the grid plane
        /// (SlotDepth) instead of lifted, so a card block lying on it
        /// covers it too (see 0077).
        public void RefreshFreeSlot(LevelData levelStyle)
        {
            EnsureBuilt();
            style = levelStyle;
            locked = false;
            isFreeSlotVisual = true;
            connections = Direction.None;
            showPipes = false;

            overlay.localPosition = new Vector3(0f, 0f, SlotDepth);
            backgroundRenderer.color = freeSlotColor;
            role = PipeRole.Normal;
            roleLabel.text = string.Empty;

            ApplyFrameAndImage(null);
            ApplyFaceVisibility();
            UpdateFrameColor();

            foreach (SpriteRenderer frame in frameRenderers) frame.sortingOrder = freeSlotSortingOffset - 1;
            backgroundRenderer.sortingOrder = freeSlotSortingOffset;
        }

        /// Face and arms only without a card block below (see
        /// SetBlockFace) - a free slot has no block and always keeps its
        /// drawn face.
        private void ApplyFaceVisibility()
        {
            bool drawFace = !hasBlockFace || isFreeSlotVisual;
            backgroundRenderer.enabled = drawFace;

            // The Start/Ziel label too: a card block shows Start (dark
            // hole) and Goal (checkered hole) on its own - see 0078.
            roleLabelRenderer.enabled = drawFace;

            bool drawPipes = drawFace && showPipes;
            hubRenderer.enabled = drawPipes && connections != Direction.None;
            for (int i = 0; i < DirectionExtensions.All.Length; i++)
            {
                armRenderers[i].enabled = drawPipes && (connections & DirectionExtensions.All[i]) != 0;
            }
        }

        /// The frame always exists (its width is the level's card border
        /// width) as a ring around the card's edge; the background - and
        /// the picture on top of it, if any - is inset by that width.
        private void ApplyFrameAndImage(Sprite image)
        {
            float inset = 1f - 2f * style.CardBorderThickness;
            backgroundRenderer.transform.localScale = Vector3.one * inset;
            LayoutRing(frameRenderers, 1f, inset);

            imageRenderer.enabled = image != null;
            if (image == null) return;

            imageRenderer.sprite = image;
            Vector2 size = image.bounds.size;
            imageRenderer.transform.localScale = new Vector3(
                size.x > 0f ? inset / size.x : 1f,
                size.y > 0f ? inset / size.y : 1f,
                1f);
        }

        public void SetHighlighted(bool isHighlighted)
        {
            highlighted = isHighlighted;
            UpdateFrameColor();
        }

        public void SetConnectivity(CellConnectivity newConnectivity)
        {
            connectivity = newConnectivity;
            UpdateFrameColor();
        }

        /// Highlight beats blocked beats path-complete beats locked beats
        /// the default frame color - a locked Start/Goal is usually
        /// connected too, and that live state is the more useful thing to
        /// show.
        private void UpdateFrameColor()
        {
            if (frameRenderers[0] == null || style == null) return;

            Color color;
            if (isFreeSlotVisual) color = freeSlotBorderColor;
            else if (highlighted) color = highlightColor;
            else if (isBlockedVisual) color = style.BlockedBorderColor;
            else if (connectivity == CellConnectivity.PathComplete) color = style.PathCompleteBorderColor;
            else if (locked) color = style.LockedBorderColor;
            else color = style.CardBorderColor;

            if (!isFreeSlotVisual && !highlighted && !isBlockedVisual) color.a *= frameAlpha;

            foreach (SpriteRenderer frame in frameRenderers) frame.color = color;
        }

        /// The Start/Ziel label normally sits above the pipe arms - but an
        /// arm pointing Up would draw right through it, so it flips to
        /// sitting below the card instead whenever the pipe opens upward.
        private void PositionRoleLabel(bool opensUpward)
        {
            float offset = opensUpward ? -roleLabelTopOffset : roleLabelTopOffset;
            roleLabel.transform.localPosition = new Vector3(0f, offset, 0f);
            roleLabel.anchor = opensUpward ? TextAnchor.LowerCenter : TextAnchor.UpperCenter;
        }

        /// While dragged (see 0004's GridInputHandler), the card should
        /// visually cover every other pipe it passes over, regardless of
        /// draw order - bump every one of this pipe's renderers well above
        /// the sortingOrder range any other pipe uses (max 5, see
        /// EnsureBuilt), then restore exactly on release.
        /// Since 0077 sorting alone isn't enough: the card block below is
        /// opaque 3D and depth-tested, so every child of the card (its
        /// block and the sprite overlay) is also lifted by DragLift towards
        /// the camera, above every other card's block and sprites.
        public void SetDragElevated(bool elevated)
        {
            if (backgroundRenderer == null || dragElevated == elevated) return;
            dragElevated = elevated;

            int delta = elevated ? dragSortingBoost : -dragSortingBoost;
            foreach (SpriteRenderer frame in frameRenderers) frame.sortingOrder += delta;
            backgroundRenderer.sortingOrder += delta;
            imageRenderer.sortingOrder += delta;
            hubRenderer.sortingOrder += delta;
            roleLabelRenderer.sortingOrder += delta;
            foreach (SpriteRenderer arm in armRenderers) arm.sortingOrder += delta;

            Vector3 lift = new Vector3(0f, 0f, elevated ? -DragLift : DragLift); // grid-local -Z points towards the camera
            foreach (Transform child in transform) child.localPosition += lift;
        }

        private static string RoleText(PipeRole role) => role switch
        {
            PipeRole.Start => Loc.Get(LocKey.RoleStart),
            PipeRole.Goal => Loc.Get(LocKey.RoleGoal),
            _ => string.Empty
        };

        private void OnEnable() => Loc.LanguageChanged += OnLanguageChanged;
        private void OnDisable() => Loc.LanguageChanged -= OnLanguageChanged;

        private void OnLanguageChanged()
        {
            if (roleLabel != null) roleLabel.text = RoleText(role);
        }

        private void EnsureBuilt()
        {
            if (hubRenderer != null) return;

            Sprite sprite = GetPixelSprite();

            GameObject overlayObject = new GameObject("Overlay");
            overlay = overlayObject.transform;
            overlay.SetParent(transform, false);
            overlay.localPosition = new Vector3(0f, 0f, -OverlayLift); // grid-local -Z points towards the camera

            // The frame as a ring of four strips (see LayoutRing) - it must
            // leave the card block below visible (see 0077), so it can't
            // be a full square behind the face any more.
            BuildRing(overlay, "CardFrame", sprite, -1, frameRenderers);

            GameObject background = new GameObject("Background");
            background.transform.SetParent(overlay, false);
            backgroundRenderer = background.AddComponent<SpriteRenderer>();
            backgroundRenderer.sprite = sprite;
            backgroundRenderer.sortingOrder = 0;

            GameObject image = new GameObject("CardImage");
            image.transform.SetParent(overlay, false);
            imageRenderer = image.AddComponent<SpriteRenderer>();
            imageRenderer.sortingOrder = 1;
            imageRenderer.enabled = false;

            GameObject hub = new GameObject("Hub");
            hub.transform.SetParent(overlay, false);
            hubRenderer = hub.AddComponent<SpriteRenderer>();
            hubRenderer.sprite = sprite;
            hubRenderer.sortingOrder = 3;
            hub.transform.localScale = new Vector3(hubSize, hubSize, 1f);

            for (int i = 0; i < DirectionExtensions.All.Length; i++)
            {
                Direction dir = DirectionExtensions.All[i];
                GameObject arm = new GameObject($"Arm_{dir}");
                arm.transform.SetParent(overlay, false);

                SpriteRenderer renderer = arm.AddComponent<SpriteRenderer>();
                renderer.sprite = sprite;
                renderer.sortingOrder = 2;

                Vector2 offset = (Vector2)dir.ToGridOffset() * 0.25f;
                arm.transform.localPosition = offset;

                bool horizontal = dir == Direction.Left || dir == Direction.Right;
                arm.transform.localScale = horizontal
                    ? new Vector3(0.5f, armThickness, 1f)
                    : new Vector3(armThickness, 0.5f, 1f);

                armRenderers[i] = renderer;
            }

            GameObject label = new GameObject("RoleLabel");
            label.transform.SetParent(overlay, false);
            label.transform.localPosition = new Vector3(0f, roleLabelTopOffset, 0f);

            roleLabel = label.AddComponent<TextMesh>();
            roleLabel.text = string.Empty;
            roleLabel.anchor = TextAnchor.UpperCenter;
            roleLabel.alignment = TextAlignment.Center;
            roleLabel.characterSize = roleLabelCharacterSize;
            roleLabel.fontSize = roleLabelFontSize;
            roleLabel.color = roleLabelColor;

            roleLabelRenderer = label.GetComponent<MeshRenderer>();
            roleLabelRenderer.sortingOrder = 5;
        }

        /// Four strip sprites forming a square ring - see LayoutRing.
        public static void BuildRing(Transform parent, string name, Sprite sprite, int sortingOrder, SpriteRenderer[] into)
        {
            for (int i = 0; i < 4; i++)
            {
                GameObject strip = new GameObject($"{name}_{i}");
                strip.transform.SetParent(parent, false);
                SpriteRenderer renderer = strip.AddComponent<SpriteRenderer>();
                renderer.sprite = sprite;
                renderer.sortingOrder = sortingOrder;
                into[i] = renderer;
            }
        }

        /// Places four strips (see BuildRing) as a square ring between an
        /// outer and an inner edge length, centered on their parent -
        /// top/bottom span the full outer width, left/right only the inner
        /// height, so the corners never overlap (no doubled alpha there).
        public static void LayoutRing(SpriteRenderer[] strips, float outer, float inner)
        {
            inner = Mathf.Clamp(inner, 0f, outer);
            float thickness = (outer - inner) * 0.5f;
            float offset = (inner + thickness) * 0.5f;

            SetStrip(strips[0], new Vector2(0f, offset), new Vector2(outer, thickness));
            SetStrip(strips[1], new Vector2(0f, -offset), new Vector2(outer, thickness));
            SetStrip(strips[2], new Vector2(-offset, 0f), new Vector2(thickness, inner));
            SetStrip(strips[3], new Vector2(offset, 0f), new Vector2(thickness, inner));
        }

        private static void SetStrip(SpriteRenderer strip, Vector2 position, Vector2 size)
        {
            strip.transform.localPosition = position;
            strip.transform.localScale = new Vector3(size.x, size.y, 1f);
            strip.enabled = size.x > 0f && size.y > 0f;
        }

        /// Shared 1x1 white sprite every procedural card part is drawn with.
        public static Sprite GetPixelSprite()
        {
            if (pixelSprite != null) return pixelSprite;

            Texture2D texture = new Texture2D(1, 1) { filterMode = FilterMode.Point };
            texture.SetPixel(0, 0, Color.white);
            texture.Apply();

            pixelSprite = Sprite.Create(texture, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);
            return pixelSprite;
        }
    }
}
