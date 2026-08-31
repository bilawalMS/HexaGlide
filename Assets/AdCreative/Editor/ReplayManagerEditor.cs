using UnityEditor;
using UnityEngine;

/// <summary>
/// Inspector buttons for <see cref="ReplayManager"/>. Replaces the Odin [Button] attributes so the
/// recording workflow needs no third-party inspector package.
/// </summary>
[CustomEditor(typeof(ReplayManager))]
public class ReplayManagerEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        var manager = (ReplayManager)target;

        EditorGUILayout.Space();

        if (!Application.isPlaying)
        {
            EditorGUILayout.HelpBox("Enter Play mode to record or play back.", MessageType.Info);
            return;
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Start Recording")) manager.StartRecording();
            if (GUILayout.Button("Stop Recording")) manager.StopRecording();
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Play Recording")) manager.StartPlayback();
            if (GUILayout.Button("Stop Playback")) manager.StopPlayback();
        }

        if (GUILayout.Button("Save Recording Now")) manager.SaveRecording();
    }
}
