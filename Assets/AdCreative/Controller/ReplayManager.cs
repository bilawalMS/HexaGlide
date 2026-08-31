using System;
using System.IO;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Records and replays mouse input (position + clicks) for ad video capture.
///
/// RECORD  — Set Mode = Record, enter Play mode, play the level, exit Play mode.
///           A .json file is saved to Assets/Replays/ and auto-imported as a TextAsset.
///
/// PLAYBACK — Set Mode = Playback, drag the saved .json TextAsset into PlaybackSource,
///            enter Play mode. The cursor and all clicks are driven from the recording;
///            the game simulation runs live from that input.
///
/// The cursor and the game are fed two different ways, and both are needed. MouseCreative
/// reads the static accessors below for the hand sprite. The game itself reads
/// HexaGlide.TapInput, which knows nothing about this class - so playback installs a tap
/// source on it (see InstallTapSource). Without that the hand moves over a game that never
/// receives a click, which looks like the recorder working and the replay doing nothing.
/// </summary>
[DefaultExecutionOrder(-500)]
public class ReplayManager : MonoBehaviour
{
    public enum ReplayMode { Off, Record, Playback }

    // ── Singleton ─────────────────────────────────────────────────────────────
    public static ReplayManager Instance { get; private set; }

    // ── Static input override (read by MouseCreative and SpriteClickColor) ────
    public static bool HasOverrideInput     { get; private set; }
    public static Vector3 OverrideMousePosition { get; private set; }
    public static bool OverrideMouseDown    { get; private set; }
    public static bool OverrideMousePressed { get; private set; }

    // ── Inspector ──────────────────────────────────────────────────────────────
    [Header("Mode")]
    public ReplayMode Mode = ReplayMode.Off;

    [Header("Record")]
    public string RecordFileName = "replay";
    [Tooltip("Frame-rate cap during recording and playback (keep both sides identical).")]
    public int TargetFrameRate = 60;

    [Header("Playback")]
    [Tooltip("Drag the saved replay .json TextAsset here.")]
    public TextAsset PlaybackSource;
    [Tooltip("Enable only when using Unity Recorder for frame-locked capture.")]
    public bool NonRealtimeCapture = false;

    // ── Private ────────────────────────────────────────────────────────────────
    private ReplayData _data;
    private int _frameIndex;
    private string _savePath;

    private static string ReplayFolder
    {
#if UNITY_EDITOR
        get => Path.Combine(Application.dataPath, "Replays");
#else
        get => Path.Combine(Application.persistentDataPath, "Replays");
#endif
    }

    // ══════════════════════════════════════════════════════════════════════════
    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void Start()
    {
        Application.targetFrameRate = TargetFrameRate;

        if (Mode == ReplayMode.Playback && NonRealtimeCapture)
            Time.captureFramerate = TargetFrameRate;

        if (Mode == ReplayMode.Record)
        {
            _data = new ReplayData { targetFrameRate = TargetFrameRate };
            try
            {
                Directory.CreateDirectory(ReplayFolder);
                _savePath = GetNonCollidingPath(Path.Combine(ReplayFolder, EnsureJson(RecordFileName)));
                Debug.Log($"[ReplayManager] Recording started. Will save to: {_savePath}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[ReplayManager] Could not prepare save path: {e}");
                _savePath = null;
            }
        }
        else if (Mode == ReplayMode.Playback)
        {
            LoadPlayback();
            HasOverrideInput = true;
            InstallTapSource();
        }
    }

    private void Update()
    {
        if (Mode == ReplayMode.Record)
            RecordFrame();
        else if (Mode == ReplayMode.Playback)
            PlaybackFrame();
    }

    private void OnApplicationQuit()
    {
        if (Mode == ReplayMode.Record)
            SaveRecording();
    }

    // ── Input accessors (use these instead of Input.* in gameplay) ─────────────
    /// <summary>Left-button-down for this frame — recording when playing back, live otherwise.</summary>
    private static Vector3 LiveMousePosition
    {
#if ENABLE_INPUT_SYSTEM
        get => Mouse.current != null ? (Vector3)Mouse.current.position.ReadValue() : Vector3.zero;
#else
        get => Input.mousePosition;
#endif
    }

    private static bool LiveMouseDown
    {
#if ENABLE_INPUT_SYSTEM
        get => Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
        get => Input.GetMouseButtonDown(0);
#endif
    }

    private static bool LiveMousePressed
    {
#if ENABLE_INPUT_SYSTEM
        get => Mouse.current != null && Mouse.current.leftButton.isPressed;
#else
        get => Input.GetMouseButton(0);
#endif
    }

    private static bool LiveRightMouseDown
    {
#if ENABLE_INPUT_SYSTEM
        get => Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
#else
        get => Input.GetMouseButtonDown(1);
#endif
    }

    public static bool GetMouseButtonDown() =>
        HasOverrideInput ? OverrideMouseDown : LiveMouseDown;

    /// <summary>Cursor position for this frame — recording when playing back, live otherwise.</summary>
    public static Vector3 GetMousePosition() =>
        HasOverrideInput ? OverrideMousePosition : LiveMousePosition;

    /// <summary>Left button held this frame - recording when playing back, live otherwise.</summary>
    public static bool GetMousePressed() =>
        HasOverrideInput ? OverrideMousePressed : LiveMousePressed;

    /// <summary>Right-button-down, live only - recordings carry no right button.</summary>
    public static bool GetRightMouseButtonDown() =>
        !HasOverrideInput && LiveRightMouseDown;

    // ── Public API ─────────────────────────────────────────────────────────────

    public void StartRecording()
    {
        if (Mode == ReplayMode.Record)
        {
            Debug.LogWarning("[ReplayManager] Already recording.");
            return;
        }

        // Stop any active playback first
        HasOverrideInput     = false;
        OverrideMouseDown    = false;
        OverrideMousePressed = false;
        Time.captureFramerate = 0;
        ClearTapSource();

        _data        = new ReplayData { targetFrameRate = TargetFrameRate };
        _frameIndex  = 0;
        Mode         = ReplayMode.Record;
        Application.targetFrameRate = TargetFrameRate;

        try
        {
            Directory.CreateDirectory(ReplayFolder);
            _savePath = GetNonCollidingPath(Path.Combine(ReplayFolder, EnsureJson(RecordFileName)));
            Debug.Log($"[ReplayManager] Recording started. Will save to: {_savePath}");
        }
        catch (Exception e)
        {
            Debug.LogError($"[ReplayManager] Could not prepare save path: {e}");
            _savePath = null;
        }
    }

    public void StopRecording()
    {
        if (Mode != ReplayMode.Record)
        {
            Debug.LogWarning("[ReplayManager] Not currently recording.");
            return;
        }

        Mode = ReplayMode.Off;
        SaveRecording();
    }

    public void StartPlayback()
    {
        if (PlaybackSource == null)
        {
            Debug.LogError("[ReplayManager] Assign a PlaybackSource before pressing Play.");
            return;
        }

        // Load (or reload) the data and reset to frame 0
        LoadPlayback();
        if (_data == null) return;

        _frameIndex   = 0;
        Mode          = ReplayMode.Playback;
        HasOverrideInput = true;
        InstallTapSource();

        if (NonRealtimeCapture)
            Time.captureFramerate = TargetFrameRate;

        Debug.Log("[ReplayManager] Playback started via button.");
    }

    public void StopPlayback()
    {
        Mode             = ReplayMode.Off;
        HasOverrideInput = false;
        OverrideMouseDown    = false;
        OverrideMousePressed = false;
        Time.captureFramerate = 0;
        ClearTapSource();
        Debug.Log("[ReplayManager] Playback stopped.");
    }

    /// <summary>
    /// Point the game's tap input at the recording.
    ///
    /// A tap is reported on exactly the frames the recording marked as a press. This class
    /// runs at execution order -500, so the frame's override values are already in place by
    /// the time TapInput asks for them.
    /// </summary>
    static void InstallTapSource()
    {
        HexaGlide.TapInput.TapSource = () =>
            HasOverrideInput && OverrideMouseDown
                ? (Vector2?)new Vector2(OverrideMousePosition.x, OverrideMousePosition.y)
                : null;
    }

    /// <summary>
    /// Hand the game back to the device. Must happen on every exit from playback, or the
    /// installed source keeps reporting "no tap" and live input appears dead.
    /// </summary>
    static void ClearTapSource() => HexaGlide.TapInput.TapSource = null;

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        HasOverrideInput     = false;
        OverrideMouseDown    = false;
        OverrideMousePressed = false;
        Time.captureFramerate = 0;
        ClearTapSource();
    }

    // ── Record ─────────────────────────────────────────────────────────────────
    private void RecordFrame()
    {
        if (_data == null)
        {
            _data       = new ReplayData { targetFrameRate = TargetFrameRate };
            _frameIndex = 0;
            try
            {
                Directory.CreateDirectory(ReplayFolder);
                _savePath = GetNonCollidingPath(Path.Combine(ReplayFolder, EnsureJson(RecordFileName)));
                Debug.Log($"[ReplayManager] Recording started. Will save to: {_savePath}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[ReplayManager] Could not prepare save path: {e}");
                _savePath = null;
            }
        }

        bool curDown    = LiveMouseDown;
        bool curPressed = LiveMousePressed;
        var pos = LiveMousePosition;

        _data.frames.Add(new MouseFrame
        {
            x       = pos.x,
            y       = pos.y,
            pressed = curPressed,
            down    = curDown,
        });

        _frameIndex++;
    }

    public void SaveRecording()
    {
        if (_data == null)
        {
            Debug.LogError("[ReplayManager] SaveRecording: _data is null — nothing recorded yet.");
            return;
        }

        _data.totalFrames = _frameIndex;

        if (string.IsNullOrEmpty(_savePath))
        {
            Debug.LogError("[ReplayManager] No save path — was StartRecording() called successfully?");
            return;
        }

        try
        {
            File.WriteAllText(_savePath, JsonUtility.ToJson(_data, false));
            Debug.Log($"[ReplayManager] Saved: {_savePath}  ({_data.frames.Count} frames)");

#if UNITY_EDITOR
            AssetDatabase.Refresh();
#endif
        }
        catch (Exception e)
        {
            Debug.LogError($"[ReplayManager] Failed to save recording: {e}");
        }
    }

    // ── Playback ───────────────────────────────────────────────────────────────
    private void LoadPlayback()
    {
        if (PlaybackSource == null)
        {
            Debug.LogError("[ReplayManager] No PlaybackSource assigned.");
            Mode = ReplayMode.Off;
            return;
        }
        _data = JsonUtility.FromJson<ReplayData>(PlaybackSource.text);
        if (_data == null)
        {
            Debug.LogError("[ReplayManager] Failed to parse replay JSON.");
            Mode = ReplayMode.Off;
            return;
        }
        Application.targetFrameRate = _data.targetFrameRate;
        Debug.Log($"[ReplayManager] Loaded {_data.frames.Count} frames.");
    }

    private void PlaybackFrame()
    {
        if (_data == null || _data.frames.Count == 0) return;

        // Loop
        if (_frameIndex >= _data.frames.Count)
            _frameIndex = 0;

        var f = _data.frames[_frameIndex];

        OverrideMousePosition = new Vector3(f.x, f.y, 0f);
        OverrideMousePressed  = f.pressed;
        OverrideMouseDown     = f.down;

        _frameIndex++;
    }

    // ── Helpers ────────────────────────────────────────────────────────────────
    private static string EnsureJson(string name) =>
        name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? name : name + ".json";

    private static string GetNonCollidingPath(string path)
    {
        if (!File.Exists(path)) return path;
        var dir  = Path.GetDirectoryName(path);
        var ext  = Path.GetExtension(path);
        var name = Path.GetFileNameWithoutExtension(path);
        int i = 1;
        string c;
        do { c = Path.Combine(dir, $"{name}_{i++}{ext}"); } while (File.Exists(c));
        return c;
    }
}
