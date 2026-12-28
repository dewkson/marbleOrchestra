using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace MarbleOrchestra.Grid.Editor
{
    public enum TerrainFeatureToolMode
    {
        Off = 0,
        Single = 1,
        Paint = 2,
        Erase = 3
    }

    /// <summary>
    /// The Scene-view half of the feature tools (ticket 0090, Phase 2), on
    /// top of the Terrain tab's 3D preview (TerrainAuthoringPreview):
    ///
    /// - Single: click on the terrain = place one feature; click on a
    ///   feature = select it, drag = move it over the terrain (into another
    ///   cell too); Ctrl + click or Delete = remove; the selected feature
    ///   has a rotation ring and a size handle.
    /// - Paint: hold the mouse and paint - each dab fills the brush up to
    ///   the brush's density (TerrainFeaturePlacement.Paint); Shift erases.
    /// - Erase: removes features under the brush - only the chosen type,
    ///   unless "all types" is on.
    /// [ / ] change the brush size.
    ///
    /// Clicks hit the terrain DATA (TerrainFeatureRaycast), not a collider.
    /// All changes are Undo-able - one Undo step per click or stroke - and
    /// the asset is saved when the mouse is released. The rules live in
    /// TerrainFeaturePlacement; this class only turns mouse input into
    /// calls and keeps the preview's objects in step (one object at a time,
    /// never a full rebuild during a stroke).
    /// </summary>
    public sealed class TerrainFeatureTool
    {
        private const float PickRadius = 0.15f;  // how close a click must be to select a feature (world units)
        private const float DabSpacing = 0.25f;  // a new dab after the brush moved this fraction of its radius
        private static readonly Color PaintColor = new Color(0.35f, 0.9f, 0.4f, 0.9f);
        private static readonly Color EraseColor = new Color(1f, 0.35f, 0.25f, 0.9f);
        private static readonly Color SelectColor = new Color(1f, 0.85f, 0.2f, 1f);

        private readonly int controlHint = "TerrainFeatureTool".GetHashCode();
        private readonly System.Random random = new System.Random();
        private readonly List<TerrainFeatureInstance> added = new List<TerrainFeatureInstance>();
        private readonly List<int> removed = new List<int>();

        private TerrainAuthoringData data;
        private TerrainAuthoringPreview preview;
        private TerrainFeatureCorridor corridor;
        private Transform space;
        private TerrainFeatureSpatialIndex index;
        private bool hasHover;
        private Vector3 hover;     // spawner-local
        private bool stroke;       // mouse held (paint/erase/drag)
        private int undoGroup;
        private Vector2 lastDab;
        private bool hiddenTools;

        public TerrainFeatureToolMode Mode { get; private set; }
        public TerrainFeatureDefinition Definition;
        public readonly TerrainFeatureBrush Brush = new TerrainFeatureBrush();
        public bool EraseAllTypes;
        public int SelectedId { get; private set; }
        public string Status { get; private set; }
        public bool Blocked; // the panel says the tools can't work right now (cut gap, sculpting, ...)

        public TerrainFeatureInstance Selected => data != null && SelectedId != TerrainFeatureLayer.NoId ? data.Features.Find(SelectedId) : null;

        /// The terrain, preview, corridor and spawner space to work on - set
        /// by the panel on every draw.
        public void SetContext(TerrainAuthoringData terrain, TerrainAuthoringPreview terrainPreview, TerrainFeatureCorridor trackCorridor, Transform spawnerSpace)
        {
            if (terrain != data)
            {
                SelectedId = TerrainFeatureLayer.NoId;
                index = null;
            }
            data = terrain;
            preview = terrainPreview;
            corridor = trackCorridor;
            space = spawnerSpace;
        }

        public void SetMode(TerrainFeatureToolMode mode)
        {
            if (mode == Mode) return;
            if (stroke) EndStroke();
            Mode = mode;
            SceneView.duringSceneGui -= OnSceneGUI;
            if (mode != TerrainFeatureToolMode.Off)
            {
                SceneView.duringSceneGui += OnSceneGUI;
                if (!hiddenTools) { hiddenTools = true; Tools.hidden = true; } // no move gizmo of the selected object in the way
            }
            else
            {
                if (hiddenTools) { hiddenTools = false; Tools.hidden = false; }
                SelectedId = TerrainFeatureLayer.NoId;
            }
            Status = null;
            SceneView.RepaintAll();
        }

        /// The layer changed outside the tool (Undo, a panel button): the
        /// index is rebuilt on next use.
        public void Invalidate()
        {
            index = null;
            if (Selected == null) SelectedId = TerrainFeatureLayer.NoId;
            SceneView.RepaintAll();
        }

        public void Select(int id)
        {
            SelectedId = id;
            SceneView.RepaintAll();
        }

        private TerrainFeatureSpatialIndex Index => index ?? (index = TerrainFeatureSpatialIndex.Build(data.Features, TerrainFeatureSpace.From(data)));

        // ------------------------------------------------------------------

        private void OnSceneGUI(SceneView view)
        {
            if (Mode == TerrainFeatureToolMode.Off || Blocked || data == null || preview == null || preview.ShownData != data) return;

            Event e = Event.current;
            int control = GUIUtility.GetControlID(controlHint, FocusType.Passive);
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(control);

            Matrix4x4 toWorld = space != null ? space.localToWorldMatrix : Matrix4x4.identity;
            if (e.type == EventType.MouseMove || e.type == EventType.MouseDown || e.type == EventType.MouseDrag)
            {
                Ray worldRay = HandleUtility.GUIPointToWorldRay(e.mousePosition);
                Matrix4x4 toLocal = toWorld.inverse;
                Ray localRay = new Ray(toLocal.MultiplyPoint3x4(worldRay.origin), toLocal.MultiplyVector(worldRay.direction));
                hasHover = TerrainFeatureRaycast.TryHit(data, localRay, out hover);
                if (e.type == EventType.MouseMove) view.Repaint();
            }

            Matrix4x4 previousMatrix = Handles.matrix;
            Handles.matrix = toWorld;

            HandleBrushKeys(e);
            switch (Mode)
            {
                case TerrainFeatureToolMode.Single: HandleSingle(e, control); break;
                default: HandleBrush(e, control); break;
            }

            Handles.matrix = previousMatrix;
        }

        private void HandleBrushKeys(Event e)
        {
            if (e.type != EventType.KeyDown || Mode == TerrainFeatureToolMode.Single) return;
            if (e.keyCode == KeyCode.LeftBracket) { Brush.radius = Mathf.Max(0.05f, Brush.radius / 1.15f); e.Use(); RepaintPanel(); }
            else if (e.keyCode == KeyCode.RightBracket) { Brush.radius = Mathf.Min(5f, Brush.radius * 1.15f); e.Use(); RepaintPanel(); }
        }

        // --- Single ---------------------------------------------------------

        private void HandleSingle(Event e, int control)
        {
            TerrainFeatureInstance selected = Selected;
            DrawSelectedHandles(selected);

            Vector2 at = new Vector2(hover.x, hover.z);
            switch (e.type)
            {
                case EventType.MouseDown:
                    if (e.button != 0 || e.alt || HandleUtility.nearestControl != control || !hasHover) break;
                    TerrainFeatureInstance picked = Index.Nearest(at, PickRadius);
                    if (picked != null && (e.control || e.command))
                    {
                        BeginStroke("Feature entfernen");
                        RemoveFeature(picked);
                        EndStroke();
                    }
                    else if (picked != null)
                    {
                        Select(picked.Id);
                        BeginStroke("Feature verschieben");
                        GUIUtility.hotControl = control;
                    }
                    else if (TryPlaceSingle(at))
                    {
                        GUIUtility.hotControl = control; // the new feature can be dragged straight away
                    }
                    e.Use();
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != control || selected == null || !hasHover) break;
                    MoveFeature(selected, at);
                    e.Use();
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl != control) break;
                    GUIUtility.hotControl = 0;
                    if (stroke) EndStroke();
                    e.Use();
                    break;

                case EventType.KeyDown:
                    if (selected == null || (e.keyCode != KeyCode.Delete && e.keyCode != KeyCode.Backspace)) break;
                    BeginStroke("Feature entfernen");
                    RemoveFeature(selected);
                    EndStroke();
                    e.Use();
                    break;

                case EventType.Repaint:
                    if (hasHover && GUIUtility.hotControl == 0)
                    {
                        TerrainFeatureInstance near = Index.Nearest(at, PickRadius);
                        Handles.color = near != null ? SelectColor : PaintColor;
                        Handles.DrawWireDisc(near != null ? FeaturePosition(near) : hover, Vector3.up, near != null ? PickRadius : 0.05f);
                    }
                    break;
            }
        }

        private bool TryPlaceSingle(Vector2 at)
        {
            if (Definition == null) { SetStatus("Erst oben einen Feature-Typ wählen."); return false; }
            if (Definition.Kind != TerrainFeatureKind.Local) { SetStatus("Dieser Feature-Typ ist ein Verlauf (Fluss, Straße) – kommt in Phase 3."); return false; }
            TerrainFeatureSpot spot = TerrainFeaturePlacement.Check(data, corridor, null, Definition, at);
            if (spot != TerrainFeatureSpot.Ok) { SetStatus($"Hier nicht möglich: {TerrainFeaturePlacement.Describe(spot)}."); return false; }

            BeginStroke("Feature setzen");
            TerrainFeaturePlacement.RollVariation(Brush, random, out float yaw, out float scale);
            TerrainFeatureInstance instance = TerrainFeaturePlacement.Place(data.Features, TerrainFeatureSpace.From(data), Definition, at, yaw, scale);
            if (instance == null) { EndStroke(); return false; }
            Index.Add(instance);
            preview.RefreshFeature(instance);
            Select(instance.Id);
            SetStatus($"Feature #{instance.Id} ({Definition.DisplayName}) gesetzt in Feld ({instance.OriginalCell.x}, {instance.OriginalCell.y}).");
            return true;
        }

        private void MoveFeature(TerrainFeatureInstance instance, Vector2 to)
        {
            TerrainFeatureSpot spot = TerrainFeaturePlacement.Check(data, corridor, null, instance.Definition, to, instance.Id);
            if (spot != TerrainFeatureSpot.Ok) { SetStatus($"Dorthin nicht: {TerrainFeaturePlacement.Describe(spot)}."); return; }
            Undo.RecordObject(data, "Feature verschieben");
            Index.Remove(instance);
            data.Features.Move(instance.Id, TerrainFeatureSpace.From(data), to);
            Index.Add(instance);
            preview.RefreshFeature(instance);
            EditorUtility.SetDirty(data);
            Status = ($"Feature #{instance.Id}: Feld ({instance.OriginalCell.x}, {instance.OriginalCell.y}), Lage ({instance.LocalPosition.x:0.00}, {instance.LocalPosition.y:0.00}).");
        }

        private void RemoveFeature(TerrainFeatureInstance instance)
        {
            Undo.RecordObject(data, "Feature entfernen");
            Index.Remove(instance);
            data.Features.Remove(instance.Id);
            preview.RemoveFeatureView(instance.Id);
            if (SelectedId == instance.Id) SelectedId = TerrainFeatureLayer.NoId;
            EditorUtility.SetDirty(data);
            SetStatus($"Feature #{instance.Id} entfernt.");
        }

        private void DrawSelectedHandles(TerrainFeatureInstance selected)
        {
            if (selected == null) return;
            Vector3 position = FeaturePosition(selected);
            float size = HandleUtility.GetHandleSize(position) * 0.6f;

            Handles.color = SelectColor;
            if (Event.current.type == EventType.Repaint) Handles.DrawWireDisc(position, Vector3.up, PickRadius);

            EditorGUI.BeginChangeCheck();
            Quaternion rotation = Handles.Disc(selected.Rotation, position, Vector3.up, size, false, 15f);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(data, "Feature drehen");
                selected.Rotation = Quaternion.Euler(0f, rotation.eulerAngles.y, 0f);
                ApplyChange(selected);
            }

            EditorGUI.BeginChangeCheck();
            float scale = Handles.ScaleValueHandle(selected.Scale.x, position + Vector3.up * size * 0.9f, Quaternion.identity, size * 1.2f, Handles.CubeHandleCap, 0.05f);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(data, "Feature skalieren");
                selected.Scale = Vector3.one * Mathf.Clamp(scale, 0.05f, 10f);
                ApplyChange(selected);
            }
        }

        /// After a change of one instance (panel fields, handles).
        public void ApplyChange(TerrainFeatureInstance instance)
        {
            if (data == null) return;
            preview?.RefreshFeature(instance);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            SceneView.RepaintAll();
        }

        private Vector3 FeaturePosition(TerrainFeatureInstance instance)
        {
            TerrainFeatureSpace s = TerrainFeatureSpace.From(data);
            Vector2 xz = s.ToPosition(instance.OriginalCell, instance.LocalPosition);
            return new Vector3(xz.x, data.SampleHeight(xz), xz.y);
        }

        // --- Paint / Erase --------------------------------------------------

        private void HandleBrush(Event e, int control)
        {
            bool erase = Mode == TerrainFeatureToolMode.Erase || e.shift;
            Vector2 at = new Vector2(hover.x, hover.z);
            switch (e.type)
            {
                case EventType.MouseDown:
                    if (e.button != 0 || e.alt || HandleUtility.nearestControl != control || !hasHover) break;
                    if (!erase && (Definition == null || Definition.Kind != TerrainFeatureKind.Local))
                    {
                        SetStatus(Definition == null ? "Erst oben einen Feature-Typ wählen." : "Dieser Feature-Typ ist ein Verlauf – kommt in Phase 3.");
                        e.Use();
                        break;
                    }
                    GUIUtility.hotControl = control;
                    BeginStroke(erase ? "Features radieren" : "Features malen");
                    Dab(at, erase);
                    e.Use();
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != control) break;
                    if (hasHover && (at - lastDab).magnitude >= Brush.radius * DabSpacing) Dab(at, erase);
                    e.Use();
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl != control) break;
                    GUIUtility.hotControl = 0;
                    EndStroke();
                    e.Use();
                    break;

                case EventType.Repaint:
                    if (hasHover) DrawBrush(hover, Brush.radius, erase ? EraseColor : PaintColor);
                    break;
            }
        }

        private int strokeAdded;
        private int strokeRemoved;

        private void Dab(Vector2 at, bool erase)
        {
            lastDab = at;
            Undo.RecordObject(data, erase ? "Features radieren" : "Features malen");
            if (erase)
            {
                removed.Clear();
                bool allTypes = Mode == TerrainFeatureToolMode.Erase && EraseAllTypes;
                TerrainFeatureDefinition filter = allTypes ? null : Definition;
                if (filter == null && !allTypes) { Status = "Zum Radieren einen Feature-Typ wählen oder „Alle Typen“ einschalten."; return; }
                strokeRemoved += TerrainFeaturePlacement.Erase(data.Features, Index, at, Brush.radius, filter, removed);
                foreach (int id in removed)
                {
                    preview.RemoveFeatureView(id);
                    if (id == SelectedId) SelectedId = TerrainFeatureLayer.NoId;
                }
            }
            else
            {
                added.Clear();
                strokeAdded += TerrainFeaturePlacement.Paint(data.Features, Index, data, corridor, Definition, Brush, at, random, added);
                foreach (TerrainFeatureInstance instance in added) preview.RefreshFeature(instance);
            }
            EditorUtility.SetDirty(data);
        }

        private void DrawBrush(Vector3 center, float radius, Color color)
        {
            const int segments = 48;
            Vector3[] points = new Vector3[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                Vector2 p = new Vector2(center.x + Mathf.Cos(a) * radius, center.z + Mathf.Sin(a) * radius);
                points[i] = new Vector3(p.x, data.SampleHeight(p) + 0.01f, p.y);
            }
            Handles.color = color;
            Handles.DrawAAPolyLine(3f, points);
            Handles.DrawWireDisc(center, Vector3.up, 0.03f);
        }

        // --- Undo / saving ----------------------------------------------------

        private void BeginStroke(string name)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(name);
            undoGroup = Undo.GetCurrentGroup();
            Undo.RecordObject(data, name);
            stroke = true;
            strokeAdded = strokeRemoved = 0;
        }

        private void EndStroke()
        {
            stroke = false;
            Undo.CollapseUndoOperations(undoGroup);
            if (data != null)
            {
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssetIfDirty(data);
            }
            if ((Mode == TerrainFeatureToolMode.Paint || Mode == TerrainFeatureToolMode.Erase) && (strokeAdded > 0 || strokeRemoved > 0))
                Status = ($"Strich: {strokeAdded} gesetzt, {strokeRemoved} entfernt · insgesamt {data?.Features.Count ?? 0} Features.");
            RepaintPanel();
        }

        private void SetStatus(string text)
        {
            Status = text;
            RepaintPanel();
        }

        private static void RepaintPanel() => UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
    }
}
