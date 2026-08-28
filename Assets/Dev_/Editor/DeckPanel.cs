using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace HexaGlide.EditorTools
{
    /// <summary>
    /// The Grid Maker's Deck panel: add, reorder, delete, and see the loop point.
    ///
    /// Kept deliberately close to HexaSort's editor in naming and layout, so a designer
    /// who has used that tool recognises this one.
    /// </summary>
    [CustomEditor(typeof(BoardDeck))]
    public class DeckPanel : Editor
    {
        const float ChipHeight = 20f;
        const float ChipMinWidth = 26f;

        BoardDeck Deck => (BoardDeck)target;

        int _selected = -1;

        public override void OnInspectorGUI()
        {
            BoardDeck deck = Deck;
            HexColorConfig colours = deck.Grid != null ? deck.Grid.colours : null;

            EditorGUILayout.Space(4);
            DrawSummary(deck);

            EditorGUILayout.Space(6);
            DrawAddRow(deck);

            EditorGUILayout.Space(6);
            DrawEntries(deck, colours);

            EditorGUILayout.Space(6);
            DrawSelectedEditor(deck, colours);

            EditorGUILayout.Space(8);
            DrawValidation(deck);

            EditorGUILayout.Space(8);
            DrawDefaultInspector();
        }

        // ------------------------------------------------------------------

        static void DrawSummary(BoardDeck deck)
        {
            EditorGUILayout.LabelField("Deck",
                $"{deck.Count} entries, {deck.TotalHexes()} hexes per loop, hand of {deck.HandSize}");
        }

        void DrawAddRow(BoardDeck deck)
        {
            var adapter = deck.GetComponent<HexaGlideBoardAdapter>();

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(adapter == null))
                {
                    string label = adapter != null
                        ? $"Add brush  ({adapter.brushCount} x {ColourName(deck, adapter.brushColour)})"
                        : "Add brush  (no board adapter)";

                    if (GUILayout.Button(label, GUILayout.Height(24)))
                    {
                        Undo.RecordObject(deck, "Add Deck Entry");
                        deck.Add(new HexStack(adapter.brushColour, adapter.brushCount));
                        _selected = deck.Count - 1;
                        MarkDirty(deck);
                    }
                }

                using (new EditorGUI.DisabledScope(deck.Count == 0))
                {
                    if (GUILayout.Button("Clear", GUILayout.Width(60), GUILayout.Height(24)))
                    {
                        Undo.RecordObject(deck, "Clear Deck");
                        deck.entries.Clear();
                        _selected = -1;
                        MarkDirty(deck);
                    }
                }
            }

            if (adapter != null)
                EditorGUILayout.HelpBox(
                    "The brush is the one on Hexa Glide Board Adapter, so the colour you paint " +
                    "with is the colour you deal.", MessageType.None);
        }

        // ------------------------------------------------------------------

        void DrawEntries(BoardDeck deck, HexColorConfig colours)
        {
            if (deck.Count == 0)
            {
                EditorGUILayout.HelpBox("Deck is empty.", MessageType.Warning);
                return;
            }

            int move = 0, moveFrom = -1, deleteAt = -1;

            for (int i = 0; i < deck.entries.Count; i++)
            {
                HexStack entry = deck.entries[i];

                using (new EditorGUILayout.HorizontalScope(
                    i == _selected ? EditorStyles.helpBox : GUIStyle.none))
                {
                    // The first HandSize cards are the opening hand the player is dealt, so
                    // they are worth distinguishing from the rest of the authored list.
                    bool inOpeningHand = i < deck.HandSize;
                    var indexStyle = new GUIStyle(EditorStyles.label)
                    {
                        fontStyle = inOpeningHand ? FontStyle.Bold : FontStyle.Normal,
                    };

                    if (GUILayout.Button($"#{i}", indexStyle, GUILayout.Width(28)))
                        _selected = _selected == i ? -1 : i;

                    DrawChips(entry, colours);

                    GUILayout.FlexibleSpace();
                    GUILayout.Label($"{entry?.Height ?? 0}", EditorStyles.miniLabel, GUILayout.Width(22));

                    using (new EditorGUI.DisabledScope(i == 0))
                        if (GUILayout.Button("▲", EditorStyles.miniButtonLeft, GUILayout.Width(22)))
                        { moveFrom = i; move = -1; }

                    using (new EditorGUI.DisabledScope(i == deck.entries.Count - 1))
                        if (GUILayout.Button("▼", EditorStyles.miniButtonMid, GUILayout.Width(22)))
                        { moveFrom = i; move = 1; }

                    if (GUILayout.Button("✕", EditorStyles.miniButtonRight, GUILayout.Width(22)))
                        deleteAt = i;
                }

                if (i == deck.HandSize - 1 && deck.entries.Count > deck.HandSize)
                    EditorGUILayout.LabelField(
                        $"— opening hand ends ({deck.HandSize}) —", EditorStyles.miniLabel);
            }

            // Say what happens past the end, where the eye expects the list to stop.
            EditorGUILayout.LabelField(
                deck.afterAuthored == SupplyMode.LoopAuthored
                    ? "↺  loops back to #0"
                    : "✦  from here on, generated from the board",
                EditorStyles.miniLabel);

            if (move != 0)
            {
                Undo.RecordObject(deck, "Reorder Deck");
                if (deck.Move(moveFrom, move)) _selected = moveFrom + move;
                MarkDirty(deck);
            }
            else if (deleteAt >= 0)
            {
                Undo.RecordObject(deck, "Delete Deck Entry");
                deck.RemoveAt(deleteAt);
                if (_selected >= deck.Count) _selected = deck.Count - 1;
                MarkDirty(deck);
            }
        }

        /// <summary>One coloured chip per run, drawn bottom-of-stack first.</summary>
        static void DrawChips(HexStack entry, HexColorConfig colours)
        {
            if (entry == null || entry.SegmentCount == 0)
            {
                GUILayout.Label("(empty)", EditorStyles.miniLabel);
                return;
            }

            foreach (StackSegment seg in entry.segments)
            {
                var content = new GUIContent(seg.count.ToString());
                float w = Mathf.Max(ChipMinWidth, EditorStyles.miniLabel.CalcSize(content).x + 12f);

                Rect r = GUILayoutUtility.GetRect(w, ChipHeight, GUILayout.Width(w));
                Color tint = colours != null ? colours.TintFor(seg.colourId) : Color.magenta;

                EditorGUI.DrawRect(r, tint);

                // Dark text on light chips, light on dark - otherwise half the palette
                // renders an unreadable count.
                var style = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = Luminance(tint) > 0.5f ? Color.black : Color.white },
                };
                GUI.Label(r, content, style);
            }
        }

        static float Luminance(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

        // ------------------------------------------------------------------

        void DrawSelectedEditor(BoardDeck deck, HexColorConfig colours)
        {
            if (_selected < 0 || _selected >= deck.Count) return;

            HexStack entry = deck.entries[_selected];
            if (entry == null) return;

            EditorGUILayout.LabelField($"Entry #{_selected}", EditorStyles.boldLabel);

            int removeAt = -1;

            for (int s = 0; s < entry.SegmentCount; s++)
            {
                StackSegment seg = entry.segments[s];

                using (new EditorGUILayout.HorizontalScope())
                {
                    int colour = DrawColourPopup(seg.colourId, colours);
                    int count = EditorGUILayout.IntSlider(seg.count, 1, HexStack.MaxAuthored);

                    if (colour != seg.colourId || count != seg.count)
                    {
                        Undo.RecordObject(deck, "Edit Deck Entry");
                        entry.segments[s] = new StackSegment(colour, count);
                        MarkDirty(deck);
                    }

                    using (new EditorGUI.DisabledScope(entry.SegmentCount <= 1))
                        if (GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(22)))
                            removeAt = s;
                }
            }

            if (removeAt >= 0)
            {
                Undo.RecordObject(deck, "Remove Run");
                entry.segments.RemoveAt(removeAt);
                MarkDirty(deck);
            }

            var adapter = deck.GetComponent<HexaGlideBoardAdapter>();
            using (new EditorGUI.DisabledScope(adapter == null))
                if (GUILayout.Button("Append brush as another run"))
                {
                    Undo.RecordObject(deck, "Append Run");
                    entry.Append(new StackSegment(adapter.brushColour, adapter.brushCount));
                    MarkDirty(deck);
                }
        }

        static int DrawColourPopup(int current, HexColorConfig colours)
        {
            if (colours == null || colours.Count == 0)
                return EditorGUILayout.IntField(current, GUILayout.Width(60));

            var names = new string[colours.Count];
            for (int i = 0; i < colours.Count; i++)
            {
                HexColorConfig.Entry e = colours.Get(i);
                names[i] = e != null && !string.IsNullOrEmpty(e.name) ? e.name : $"#{i}";
            }

            int clamped = Mathf.Clamp(current, 0, colours.Count - 1);
            return EditorGUILayout.Popup(clamped, names, GUILayout.Width(90));
        }

        // ------------------------------------------------------------------

        static void DrawValidation(BoardDeck deck)
        {
            List<string> problems = deck.Validate();

            if (problems.Count == 0)
            {
                EditorGUILayout.HelpBox("Deck checks out against the board.", MessageType.Info);
                return;
            }

            foreach (string p in problems)
                EditorGUILayout.HelpBox(p, MessageType.Warning);
        }

        static string ColourName(BoardDeck deck, int id)
        {
            HexColorConfig colours = deck.Grid != null ? deck.Grid.colours : null;
            HexColorConfig.Entry e = colours != null ? colours.Get(id) : null;
            return e != null && !string.IsNullOrEmpty(e.name) ? e.name : $"#{id}";
        }

        static void MarkDirty(BoardDeck deck)
        {
            EditorUtility.SetDirty(deck);
            if (deck.gameObject.scene.IsValid())
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(deck.gameObject.scene);
        }
    }
}
