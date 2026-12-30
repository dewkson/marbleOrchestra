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
        Erase = 3,
        Path = 4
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
    /// - Path (Phase 3, rivers): click on the terrain = start a river /
    ///   append a point at its mouth end; drag a point to move it; Shift +
    ///   click on the line = insert a point there; Ctrl + click or Delete =
    ///   remove a point; Esc / Enter = river done (the next click starts a
    ///   new one); click on another river = select it. The water follows
    ///   live while dragging, the bed (terrain) is rebuilt on release.
    ///
    /// Heights come from the preview's surface view (heightmap + river
    /// beds, TerrainAuthoringData.CreateSurfaceView) - what is shown.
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
            if (mode != TerrainFeatureToolMode.Path) FinishPath();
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

        // --- Path (rivers) -------------------------------------------------

        private const float PointPickPixels = 12f;
        private const float LinePickPixels = 8f;
        private static readonly Color PathColor = new Color(0.35f, 0.7f, 1f, 0.9f);
        private static readonly Color CrossingColor = new Color(1f, 1f, 1f, 0.95f);
        private int selectedPathId;
        private int selectedPoint = -1;
        private GUIStyle orderStyle;

        public TerrainPathFeature SelectedPath => data != null && selectedPathId != TerrainFeatureLayer.NoId ? data.Features.FindPath(selectedPathId) : null;
        public int SelectedPoint => selectedPoint;

        public void SelectPath(int id)
        {
            selectedPathId = id;
            selectedPoint = -1;
            SceneView.RepaintAll();
        }

        /// The current river is done - the next click starts a new one.
        public void FinishPath()
        {
            selectedPathId = TerrainFeatureLayer.NoId;
            selectedPoint = -1;
            SceneView.RepaintAll();
        }

        /// The cells a river crosses, in order (see TerrainPathSegmentation),
        /// on the shown terrain.
        public List<TerrainFeatureSegment> ComputeSegments(TerrainPathFeature path, out TerrainPathCourse course)
        {
            course = null;
            if (data == null || path == null || !path.IsComplete) return new List<TerrainFeatureSegment>();
            TerrainAuthoringData surface = Surface;
            course = TerrainPathCourse.Build(path.Points, TerrainRiverGeometry.CourseSpacing(surface.CellSize, surface.StepsPerCell));
            float[] levels = TerrainRiverGeometry.WaterLevels(course, path.Width, TerrainRiverGeometry.BankDrop(path), surface.SampleBaseHeight, surface.Settings.minHeight + 0.01f);
            return TerrainPathSegmentation.Compute(path, TerrainFeatureSpace.From(surface), course, levels);
        }

        private Vector3 AboveGround(Vector2 p, float lift = 0.03f)
        {
            TerrainAuthoringData surface = Surface;
            return new Vector3(p.x, Mathf.Max(surface.SampleHeight(p), surface.SampleBaseHeight(p)) + lift, p.y);
        }

        private void HandlePath(Event e, int control)
        {
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            Vector2 at = new Vector2(hover.x, hover.z);
            TerrainPathFeature selected = SelectedPath;

            switch (e.type)
            {
                case EventType.Repaint:
                    DrawPaths(selected);
                    if (hasHover && GUIUtility.hotControl == 0)
                    {
                        Handles.color = PathColor;
                        Handles.DrawWireDisc(hover, Vector3.up, 0.05f);
                    }
                    break;

                case EventType.MouseDown:
                {
                    if (e.button != 0 || e.alt || HandleUtility.nearestControl != control) break;
                    if (PickPoint(e.mousePosition, out TerrainPathFeature pointPath, out int pointIndex))
                    {
                        if (e.control || e.command)
                        {
                            BeginStroke("Flusspunkt entfernen");
                            RemovePathPoint(pointPath, pointIndex);
                            EndStroke();
                            preview.Rebuild();
                        }
                        else
                        {
                            selectedPathId = pointPath.Id;
                            selectedPoint = pointIndex;
                            BeginStroke("Flusspunkt verschieben");
                            GUIUtility.hotControl = control;
                        }
                        e.Use();
                        break;
                    }
                    if (!hasHover) break;
                    if (!space.TryLocate(at, out _, out _)) { SetStatus("Außerhalb des Rasters."); e.Use(); break; }

                    if (PickLine(e.mousePosition, out TerrainPathFeature linePath, out int controlSegment))
                    {
                        if (e.shift)
                        {
                            BeginStroke("Flusspunkt einfügen");
                            linePath.InsertPoint(controlSegment + 1, at);
                            selectedPathId = linePath.Id;
                            selectedPoint = controlSegment + 1;
                            preview.RefreshPath(linePath);
                            GUIUtility.hotControl = control;
                            e.Use();
                            break;
                        }
                        if (linePath.Id != selectedPathId)
                        {
                            SelectPath(linePath.Id);
                            SetStatus($"Fluss #{linePath.Id} ausgewählt.");
                            e.Use();
                            break;
                        }
                    }

                    if (selected == null)
                    {
                        if (Definition == null || Definition.Kind != TerrainFeatureKind.Path)
                        {
                            SetStatus("Für einen Fluss oben einen Feature-Typ der Art „Verlauf“ wählen (z. B. „Fluss“ aus „Beispiele anlegen“).");
                            e.Use();
                            break;
                        }
                        BeginStroke("Fluss anlegen");
                        selected = data.Features.AddPath(Definition);
                        selectedPathId = selected.Id;
                        SetStatus($"Fluss #{selected.Id} begonnen – weitere Punkte flussabwärts klicken, Esc = fertig.");
                    }
                    else BeginStroke("Flusspunkt anhängen");
                    selected.AddPoint(at);
                    selectedPoint = selected.PointCount - 1;
                    preview.RefreshPath(selected);
                    GUIUtility.hotControl = control;
                    e.Use();
                    break;
                }

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != control || selected == null || selectedPoint < 0 || !hasHover) break;
                    if (space.TryLocate(at, out _, out _))
                    {
                        Undo.RecordObject(data, "Flusspunkt verschieben");
                        selected.SetPoint(selectedPoint, at);
                        EditorUtility.SetDirty(data);
                        preview.RefreshPath(selected);
                    }
                    e.Use();
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl != control) break;
                    GUIUtility.hotControl = 0;
                    if (stroke)
                    {
                        EndStroke();
                        preview.Rebuild(); // the bed follows the new course
                    }
                    e.Use();
                    break;

                case EventType.KeyDown:
                    if (e.keyCode == KeyCode.Escape || e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                    {
                        if (selected != null) SetStatus($"Fluss #{selected.Id} fertig. Der nächste Klick beginnt einen neuen Fluss.");
                        FinishPath();
                        e.Use();
                    }
                    else if ((e.keyCode == KeyCode.Delete || e.keyCode == KeyCode.Backspace) && selected != null && selectedPoint >= 0)
                    {
                        BeginStroke("Flusspunkt entfernen");
                        RemovePathPoint(selected, selectedPoint);
                        EndStroke();
                        preview.Rebuild();
                        e.Use();
                    }
                    break;
            }
        }

        private void RemovePathPoint(TerrainPathFeature path, int index)
        {
            Undo.RecordObject(data, "Flusspunkt entfernen");
            path.RemovePoint(index);
            if (path.PointCount == 0)
            {
                data.Features.RemovePath(path.Id);
                preview.RemovePathView(path.Id);
                if (selectedPathId == path.Id) FinishPath();
                SetStatus($"Fluss #{path.Id} entfernt.");
            }
            else
            {
                selectedPathId = path.Id;
                selectedPoint = Mathf.Min(index, path.PointCount - 1);
            }
            EditorUtility.SetDirty(data);
        }

        /// Removes a whole river (panel button).
        public void RemovePath(TerrainPathFeature path)
        {
            if (path == null) return;
            Undo.RecordObject(data, "Fluss entfernen");
            data.Features.RemovePath(path.Id);
            if (selectedPathId == path.Id) FinishPath();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            preview.Rebuild();
        }

        /// After a panel change of the selected river (width, depth, reverse).
        public void ApplyPathChange(TerrainPathFeature path, bool rebuildTerrain)
        {
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            if (rebuildTerrain) preview.Rebuild();
            else preview.RefreshPath(path);
            SceneView.RepaintAll();
        }

        private bool PickPoint(Vector2 mouse, out TerrainPathFeature path, out int index)
        {
            path = null;
            index = -1;
            float best = PointPickPixels;
            foreach (TerrainPathFeature candidate in data.Features.Paths)
            {
                for (int i = 0; i < candidate.PointCount; i++)
                {
                    float d = Vector2.Distance(HandleUtility.WorldToGUIPoint(AboveGround(candidate.Points[i])), mouse);
                    if (candidate.Id == selectedPathId) d -= 2f; // the selected river wins a close call
                    if (d >= best) continue;
                    best = d;
                    path = candidate;
                    index = i;
                }
            }
            return path != null;
        }

        private bool PickLine(Vector2 mouse, out TerrainPathFeature path, out int controlSegment)
        {
            path = null;
            controlSegment = -1;
            float best = LinePickPixels;
            foreach (TerrainPathFeature candidate in data.Features.Paths)
            {
                if (!candidate.IsComplete) continue;
                TerrainPathCourse course = TerrainPathCourse.Build(candidate.Points, 4f * TerrainRiverGeometry.CourseSpacing(data.CellSize, data.StepsPerCell));
                Vector2 previous = HandleUtility.WorldToGUIPoint(AboveGround(course.Points[0]));
                for (int i = 1; i < course.Count; i++)
                {
                    Vector2 current = HandleUtility.WorldToGUIPoint(AboveGround(course.Points[i]));
                    float d = HandleUtility.DistancePointToLineSegment(mouse, previous, current);
                    if (d < best)
                    {
                        best = d;
                        path = candidate;
                        controlSegment = course.ControlSegment[i];
                    }
                    previous = current;
                }
            }
            return path != null;
        }

        private void DrawPaths(TerrainPathFeature selected)
        {
            foreach (TerrainPathFeature path in data.Features.Paths)
            {
                bool isSelected = selected != null && path.Id == selected.Id;
                if (path.IsComplete)
                {
                    TerrainPathCourse course = TerrainPathCourse.Build(path.Points, 2f * TerrainRiverGeometry.CourseSpacing(data.CellSize, data.StepsPerCell));
                    Vector3[] line = new Vector3[course.Count];
                    for (int i = 0; i < course.Count; i++) line[i] = AboveGround(course.Points[i]);
                    Handles.color = isSelected ? SelectColor : PathColor;
                    Handles.DrawAAPolyLine(isSelected ? 4f : 2.5f, line);
                }

                for (int i = 0; i < path.PointCount; i++)
                {
                    Vector3 p = AboveGround(path.Points[i]);
                    float size = HandleUtility.GetHandleSize(p) * (isSelected ? 0.07f : 0.05f);
                    Handles.color = isSelected && i == selectedPoint ? SelectColor : (i == 0 ? new Color(0.2f, 0.9f, 1f) : PathColor);
                    Handles.DotHandleCap(0, p, Quaternion.identity, size, EventType.Repaint);
                }
            }

            if (selected == null || !selected.IsComplete) return;
            // Segmentation preview: the crossing points and the order of the segments.
            List<TerrainFeatureSegment> segments = ComputeSegments(selected, out TerrainPathCourse segmentCourse);
            if (orderStyle == null)
            {
                orderStyle = new GUIStyle(EditorStyles.whiteMiniLabel) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                orderStyle.normal.textColor = Color.white;
            }
            TerrainFeatureSpace space = TerrainFeatureSpace.From(data);
            foreach (TerrainFeatureSegment segment in segments)
            {
                if (segment.entrySide != Direction.None)
                {
                    Vector3 crossing = AboveGround(space.ToPosition(segment.originalCell, segment.entryLocal), 0.04f);
                    Handles.color = CrossingColor;
                    Handles.DrawSolidDisc(crossing, Vector3.up, HandleUtility.GetHandleSize(crossing) * 0.03f);
                }
                Vector2 middle = PointAtDistance(segmentCourse, 0.5f * (segment.startDistance + segment.endDistance));
                Handles.Label(AboveGround(middle, 0.12f), (segment.order + 1).ToString(), orderStyle);
            }
        }

        private static Vector2 PointAtDistance(TerrainPathCourse course, float distance)
        {
            for (int i = 1; i < course.Count; i++)
            {
                if (course.Distances[i] < distance) continue;
                float span = course.Distances[i] - course.Distances[i - 1];
                return Vector2.Lerp(course.Points[i - 1], course.Points[i], span > 1e-6f ? (distance - course.Distances[i - 1]) / span : 0f);
            }
            return course.Points[course.Count - 1];
        }

        public void Select(int id)
        {
            SelectedId = id;
            SceneView.RepaintAll();
        }

        /// What is shown: heightmap + river beds (falls back to the asset).
        private TerrainAuthoringData Surface => preview != null && preview.ShownSurface != null ? preview.ShownSurface : data;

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
                hasHover = TerrainFeatureRaycast.TryHit(Surface, localRay, out hover);
                if (e.type == EventType.MouseMove) view.Repaint();
            }

            Matrix4x4 previousMatrix = Handles.matrix;
            Handles.matrix = toWorld;

            HandleBrushKeys(e);
            switch (Mode)
            {
                case TerrainFeatureToolMode.Single: HandleSingle(e, control); break;
                case TerrainFeatureToolMode.Path: HandlePath(e, control); break;
                default: HandleBrush(e, control); break;
            }

            Handles.matrix = previousMatrix;
        }

        private void HandleBrushKeys(Event e)
        {
            if (e.type != EventType.KeyDown || (Mode != TerrainFeatureToolMode.Paint && Mode != TerrainFeatureToolMode.Erase)) return;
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
            TerrainFeatureSpot spot = TerrainFeaturePlacement.Check(Surface, corridor, null, Definition, at);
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
            TerrainFeatureSpot spot = TerrainFeaturePlacement.Check(Surface, corridor, null, instance.Definition, to, instance.Id);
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
            return new Vector3(xz.x, Surface.SampleHeight(xz), xz.y);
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
                strokeAdded += TerrainFeaturePlacement.Paint(data.Features, Index, Surface, corridor, Definition, Brush, at, random, added);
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
                points[i] = new Vector3(p.x, Surface.SampleHeight(p) + 0.01f, p.y);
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
