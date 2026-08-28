using UnityEditor;
using UnityEngine;
using HexKit;
using HexKit.Authoring;

namespace HexaGlide.EditorTools
{
    /// <summary>
    /// The scene-view driver for HexKit's painter: turns mouse input into strokes and
    /// draws the hover highlight.
    ///
    /// Deliberately thin. Every decision about what a stroke *does* lives in
    /// <see cref="HexPainter{TPayload}"/>, so the runtime canvas that lands later drives
    /// the same core and the two cannot drift apart.
    /// </summary>
    [CustomEditor(typeof(HexaGlideBoardAdapter))]
    public class BoardPaintTool : Editor
    {
        const string PaintingPref = "HexaGlide.BoardPaintTool.Painting";
        const string UndoLabel = "Paint Board";

        static bool Painting
        {
            get => EditorPrefs.GetBool(PaintingPref, false);
            set => EditorPrefs.SetBool(PaintingPref, value);
        }

        HexaGlideBoardAdapter Adapter => (HexaGlideBoardAdapter)target;

        bool _dragging;
        bool _imageFoldout;

        void OnEnable() => Undo.undoRedoPerformed += OnUndoRedo;
        void OnDisable() => Undo.undoRedoPerformed -= OnUndoRedo;

        void OnUndoRedo()
        {
            // Undo restores the serialized lists but not the GameObjects built from them.
            if (Adapter == null) return;
            Adapter.InvalidateShape();
            Adapter.Rebuild();
        }

        // ------------------------------------------------------------------
        // Inspector
        // ------------------------------------------------------------------

        public override void OnInspectorGUI()
        {
            var adapter = Adapter;

            EditorGUILayout.Space(4);
            DrawPaintToggle();

            using (new EditorGUI.DisabledScope(!Painting))
            {
                EditorGUILayout.Space(6);
                DrawToolbar(adapter);

                EditorGUILayout.Space(6);
                DrawPalette(adapter);
            }

            EditorGUILayout.Space(8);
            DrawStats(adapter);

            EditorGUILayout.Space(8);
            DrawImageImport(adapter);

            EditorGUILayout.Space(8);

            // Everything except the import settings, which the section above already
            // draws next to the buttons that use them.
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "imageImport");
            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>
        /// Paint the whole board from an image, then fix it by hand with the brush above.
        /// The import only has to be a good first pass, which is why it lives here rather
        /// than in a window of its own.
        /// </summary>
        void DrawImageImport(HexaGlideBoardAdapter adapter)
        {
            _imageFoldout = EditorGUILayout.Foldout(_imageFoldout, "Paint From Image", true);
            if (!_imageFoldout) return;

            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("imageImport"), true);
            serializedObject.ApplyModifiedProperties();

            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Preview")) RunImport(adapter, false);
                if (GUILayout.Button("Apply")) RunImport(adapter, true);
            }
        }

        /// <summary>
        /// Preview reports what an import would do; Apply writes it.
        ///
        /// Nothing is written unless the import fully succeeded. A partial board would
        /// overwrite authored stacks that cannot be recovered from the image.
        /// </summary>
        void RunImport(HexaGlideBoardAdapter adapter, bool apply)
        {
            HexGrid grid = adapter != null ? adapter.Grid : null;
            BoardStacks stacks = adapter != null ? adapter.Stacks : null;

            if (grid == null || stacks == null)
            {
                Debug.LogWarning("[ImageImport] No grid or board stacks on this adapter.", adapter);
                return;
            }

            if (!HexImageImporter.TryImport(grid, adapter.imageImport,
                                            out var built, out var problems))
            {
                Debug.LogWarning("[ImageImport] " + string.Join(System.Environment.NewLine, problems), adapter);
                return;
            }

            Debug.Log("[ImageImport] " + string.Join(System.Environment.NewLine, problems), adapter);
            if (!apply) return;

            Undo.RecordObject(stacks, "Paint Board From Image");
            stacks.starts = built;
            stacks.InvalidateIndex();
            EditorUtility.SetDirty(stacks);
            stacks.Rebuild();
        }

        void DrawPaintToggle()
        {
            Color was = GUI.backgroundColor;
            GUI.backgroundColor = Painting ? new Color(0.5f, 0.9f, 0.5f) : was;

            string label = Painting ? "Painting: ON  (click the board)" : "Painting: OFF";
            if (GUILayout.Button(label, GUILayout.Height(28)))
            {
                Painting = !Painting;
                SceneView.RepaintAll();
            }

            GUI.backgroundColor = was;

            EditorGUILayout.HelpBox(
                "Shape: click empty space to add a cell, click a cell to remove it. Drag to " +
                "keep going - the first cell decides whether the whole stroke adds or removes.\n" +
                "Paint: adds the brush on top of the stack, so 2 red then 3 green then 1 yellow " +
                "builds a layered stack. Switch Paint Mode to Replace to overwrite instead.\n" +
                "Eyedropper: picks up the top run. Erase: takes off the top run, or the whole " +
                "stack - see Erase Mode.",
                MessageType.None);
        }

        void DrawToolbar(HexaGlideBoardAdapter adapter)
        {
            HexPainter<StackSegment> painter = adapter.Painter;

            EditorGUILayout.LabelField("Tool", EditorStyles.boldLabel);
            var tool = (HexTool)GUILayout.Toolbar((int)painter.Tool,
                new[] { "Shape", "Paint", "Eyedropper", "Erase" }, GUILayout.Height(24));

            if (tool != painter.Tool)
            {
                painter.Tool = tool;
                SceneView.RepaintAll();
            }
        }

        void DrawPalette(HexaGlideBoardAdapter adapter)
        {
            HexColorConfig colours = adapter.Grid != null ? adapter.Grid.colours : null;

            EditorGUILayout.LabelField("Brush", EditorStyles.boldLabel);

            if (colours == null || colours.Count == 0)
            {
                EditorGUILayout.HelpBox("No HexColorConfig on the HexGrid, so there is no palette to paint from.",
                    MessageType.Warning);
            }
            else
            {
                EditorGUILayout.BeginHorizontal();
                for (int i = 0; i < colours.Count; i++)
                {
                    bool selected = adapter.brushColour == i;
                    Color was = GUI.backgroundColor;
                    GUI.backgroundColor = colours.TintFor(i);

                    var style = selected ? EditorStyles.miniButtonMid : EditorStyles.miniButton;
                    if (GUILayout.Button(selected ? "*" : " ", style, GUILayout.Height(26)))
                    {
                        Undo.RecordObject(adapter, "Pick Colour");
                        adapter.brushColour = i;
                    }

                    GUI.backgroundColor = was;
                }
                EditorGUILayout.EndHorizontal();

                HexColorConfig.Entry entry = colours.Get(adapter.brushColour);
                EditorGUILayout.LabelField("Colour", entry != null ? entry.name : "(none)");
            }

            int count = EditorGUILayout.IntSlider("Count", adapter.brushCount, 1, StackData.MaxAuthored);
            if (count != adapter.brushCount)
            {
                Undo.RecordObject(adapter, "Set Brush Count");
                adapter.brushCount = count;
            }

            EditorGUILayout.Space(4);

            var paint = (HexaGlideBoardAdapter.PaintMode)EditorGUILayout.EnumPopup(
                "Paint Mode", adapter.paintMode);
            if (paint != adapter.paintMode)
            {
                Undo.RecordObject(adapter, "Set Paint Mode");
                adapter.paintMode = paint;
            }

            var erase = (HexaGlideBoardAdapter.EraseMode)EditorGUILayout.EnumPopup(
                "Erase Mode", adapter.eraseMode);
            if (erase != adapter.eraseMode)
            {
                Undo.RecordObject(adapter, "Set Erase Mode");
                adapter.eraseMode = erase;
            }
        }

        void DrawStats(HexaGlideBoardAdapter adapter)
        {
            HexGrid grid = adapter.Grid;
            BoardStacks stacks = adapter.Stacks;
            if (grid == null || stacks == null) return;

            EditorGUILayout.LabelField("Board",
                $"{grid.CellSet.Count} cells, {grid.Belt.Count} belt, " +
                $"{stacks.starts.Count} stacks, {stacks.TotalHexes()} hexes");

            // What is actually under the cursor's last target is less useful than what
            // the selected cell holds, so show the tallest stack as a sanity read.
            StackData tallest = null;
            foreach (StackData s in stacks.starts)
                if (s != null && (tallest == null || s.Height > tallest.Height)) tallest = s;

            if (tallest != null)
                EditorGUILayout.LabelField("Tallest", tallest.ToString());

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Rebuild"))
                {
                    adapter.InvalidateShape();
                    adapter.Rebuild();
                }

                if (GUILayout.Button("Clear Stacks"))
                {
                    Undo.RecordObject(stacks, "Clear Stacks");
                    stacks.starts.Clear();
                    stacks.InvalidateIndex();
                    adapter.Rebuild();
                }
            }
        }

        // ------------------------------------------------------------------
        // Scene view
        // ------------------------------------------------------------------

        void OnSceneGUI()
        {
            if (!Painting) return;

            var adapter = Adapter;
            if (adapter == null || adapter.Grid == null) return;

            Event e = Event.current;

            // Take the scene view's default control so a click paints instead of
            // re-selecting whatever is under the cursor.
            int id = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout)
                HandleUtility.AddDefaultControl(id);

            HexPainter<StackSegment> painter = adapter.Painter;
            if (!painter.TryPick(HandleUtility.GUIPointToWorldRay(e.mousePosition), out HexCoord hover))
                return;

            DrawHover(adapter, hover, painter.Tool);

            switch (e.type)
            {
                case EventType.MouseDown when e.button == 0 && !e.alt:
                    Undo.RecordObjects(new Object[] { adapter.Grid, adapter.Stacks, adapter }, UndoLabel);
                    painter.BeginStroke(hover);
                    _dragging = true;
                    e.Use();
                    break;

                case EventType.MouseDrag when _dragging && e.button == 0:
                    painter.ContinueStroke(hover);
                    e.Use();
                    break;

                case EventType.MouseUp when _dragging && e.button == 0:
                    painter.EndStroke();
                    _dragging = false;
                    Repaint();
                    e.Use();
                    break;

                case EventType.MouseMove:
                    SceneView.RepaintAll();
                    break;
            }

            // Losing focus mid-drag would otherwise leave the stroke open forever.
            if (_dragging && (e.type == EventType.MouseLeaveWindow || e.rawType == EventType.MouseUp))
            {
                painter.EndStroke();
                _dragging = false;
            }
        }

        static void DrawHover(HexaGlideBoardAdapter adapter, HexCoord coord, HexTool tool)
        {
            HexGrid grid = adapter.Grid;
            HexLayout layout = grid.Layout;
            Transform board = grid.transform;

            var pts = new Vector3[7];
            for (int i = 0; i < 6; i++)
                pts[i] = board.TransformPoint(layout.Corner(coord, i));
            pts[6] = pts[0];

            bool occupied = adapter.HasCell(coord);
            Handles.color = HighlightFor(tool, occupied);
            Handles.DrawAAPolyLine(4f, pts);

            Handles.color = new Color(Handles.color.r, Handles.color.g, Handles.color.b, 0.15f);
            Handles.DrawAAConvexPolygon(pts);

            Handles.color = Color.white;
        }

        /// <summary>
        /// The highlight says what the click will do, so removing a cell never comes as
        /// a surprise.
        /// </summary>
        static Color HighlightFor(HexTool tool, bool occupied)
        {
            switch (tool)
            {
                case HexTool.Shape:      return occupied ? new Color(1f, 0.4f, 0.35f) : new Color(0.45f, 1f, 0.5f);
                case HexTool.Paint:      return occupied ? new Color(0.4f, 0.8f, 1f) : new Color(0.4f, 0.4f, 0.4f);
                case HexTool.Eraser:     return occupied ? new Color(1f, 0.75f, 0.3f) : new Color(0.4f, 0.4f, 0.4f);
                case HexTool.Eyedropper: return occupied ? new Color(0.9f, 0.6f, 1f) : new Color(0.4f, 0.4f, 0.4f);
                default:                 return Color.white;
            }
        }
    }
}
