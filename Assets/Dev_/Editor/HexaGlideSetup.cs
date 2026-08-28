using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using HexKit;

namespace HexaGlide.EditorTools
{
    /// <summary>
    /// Bootstraps the gameplay scene so it can be rebuilt from nothing at any time.
    /// Menu: HexaGlide > Setup Gameplay Scene
    /// </summary>
    public static class HexaGlideSetup
    {
        const string ScenePath = "Assets/Scenes/Gameplay.unity";
        const string CellPrefabPath = "Assets/Art/Prefab/Cell.prefab";
        const string HexPrefabPath = "Assets/Art/Prefab/Hexes.prefab";

        struct CamSetup
        {
            public Vector3 pos, euler;
            public bool ortho;
            public float orthoSize, fov;
            public Color background;
        }

        /// <summary>
        /// Authored camera framing. Only used on a fresh project: if Gameplay.unity
        /// already exists its camera wins, so hand-tuning survives a rebuild.
        /// </summary>
        static readonly CamSetup DefaultCam = new CamSetup
        {
            pos = new Vector3(0f, 16.09f, -11.2f),
            euler = new Vector3(65f, 0f, 0f),
            ortho = true,
            orthoSize = 8.03f,
            fov = 42f,
            background = new Color(0.188f, 0.220f, 0.314f, 1f),
        };

        [MenuItem("HexaGlide/Setup Gameplay Scene")]
        public static void SetupScene() => SetupScene(HexOrientation.FlatTop);

        [MenuItem("HexaGlide/Debug/Setup Scene (Pointy Top)")]
        public static void SetupScenePointy() => SetupScene(HexOrientation.PointyTop);

        public static void SetupScene(HexOrientation orientation)
        {
            CamSetup cam = ReadExistingCameraOr(DefaultCam);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // --- camera ---
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var camera = camGo.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = cam.background;
            camera.orthographic = cam.ortho;
            camera.orthographicSize = cam.orthoSize;
            camera.fieldOfView = cam.fov;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            camGo.transform.position = cam.pos;
            camGo.transform.rotation = Quaternion.Euler(cam.euler);
            camGo.AddComponent<AudioListener>();

            // --- light ---
            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.color = Color.white;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(52f, -30f, 0f);

            // --- board ---
            var boardGo = new GameObject("Board");
            var grid = boardGo.AddComponent<HexGrid>();
            grid.orientation = orientation;
            grid.shape = HexGrid.Shape.Hexagon;
            grid.radius = 4;
            grid.spacing = 1f;
            grid.showBelt = true;

            grid.colours = LoadFirst<HexColorConfig>("t:HexColorConfig");
            grid.cellPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CellPrefabPath);
            grid.hexPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HexPrefabPath);

            if (grid.cellPrefab == null) Debug.LogError($"[HexaGlide] Cell prefab not found at {CellPrefabPath}");
            if (grid.hexPrefab == null) Debug.LogWarning($"[HexaGlide] Hex prefab not found at {HexPrefabPath}");
            if (grid.colours == null) Debug.LogError("[HexaGlide] No HexColorConfig found in the project.");

            grid.Rebuild();

            // --- belt chevrons ---
            var arrows = boardGo.AddComponent<BeltArrows>();
            arrows.grid = grid;
            arrows.lapSeconds = 6.5f;      // 4.5s is the rider lap; chevrons read better slower
            arrows.counterClockwise = true;
            arrows.arrowCount = 12;
            // Arrow.png points left in its own image, so spin it a quarter turn to face
            // along the belt.
            arrows.extraRotation = new Vector3(0f, 0f, -90f);
            arrows.Rebuild();

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.57f, 0.66f);

            System.IO.Directory.CreateDirectory("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);

            Debug.Log($"[HexaGlide] Scene rebuilt. {grid.Cells.Count} cells, {grid.Belt.Count} belt positions. " +
                      $"hexSize={grid.hexSize:F4}, hexThickness={grid.hexThickness:F3}.");
        }

        /// <summary>
        /// Pull camera values out of the saved scene so hand-tuning is not lost when the
        /// board is rebuilt. Falls back to the authored defaults on a fresh project.
        /// </summary>
        static CamSetup ReadExistingCameraOr(CamSetup fallback)
        {
            if (!System.IO.File.Exists(ScenePath)) return fallback;

            Scene current = EditorSceneManager.GetActiveScene();
            bool needsOpen = current.path != ScenePath;
            Scene scene = needsOpen
                ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive)
                : current;

            CamSetup result = fallback;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                var cam = root.GetComponentInChildren<Camera>();
                if (cam == null) continue;
                result = new CamSetup
                {
                    pos = cam.transform.position,
                    euler = cam.transform.eulerAngles,
                    ortho = cam.orthographic,
                    orthoSize = cam.orthographicSize,
                    fov = cam.fieldOfView,
                    background = cam.backgroundColor,
                };
                break;
            }

            if (needsOpen) EditorSceneManager.CloseScene(scene, true);
            return result;
        }

        static T LoadFirst<T>(string filter) where T : Object
        {
            string[] guids = AssetDatabase.FindAssets(filter);
            if (guids.Length == 0) return null;
            return AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guids[0]));
        }

        [MenuItem("HexaGlide/Create Colour Config")]
        public static void CreateColourConfig()
        {
            var existing = LoadFirst<HexColorConfig>("t:HexColorConfig");
            if (existing != null)
            {
                Debug.LogWarning("[HexaGlide] A colour config already exists at " +
                                 AssetDatabase.GetAssetPath(existing) + ". Not overwriting it.");
                Selection.activeObject = existing;
                return;
            }

            System.IO.Directory.CreateDirectory("Assets/Configs");
            var cfg = ScriptableObject.CreateInstance<HexColorConfig>();
            cfg.colours = new HexColorConfig.Entry[8];
            for (int i = 0; i < cfg.colours.Length; i++)
                cfg.colours[i] = new HexColorConfig.Entry { name = "Colour " + i };

            AssetDatabase.CreateAsset(cfg, "Assets/Configs/HexColorConfig.asset");
            AssetDatabase.SaveAssets();
            Selection.activeObject = cfg;
        }

        /// <summary>
        /// Optional helper: solve the camera framing once and leave the values behind.
        /// Not part of normal setup, because the camera is hand-tuned.
        /// </summary>
        [MenuItem("HexaGlide/Debug/Auto-Frame Camera (one shot)")]
        public static void AutoFrameOnce()
        {
            var cam = Object.FindFirstObjectByType<Camera>();
            var grid = Object.FindFirstObjectByType<HexGrid>();
            if (cam == null || grid == null)
            {
                Debug.LogWarning("[HexaGlide] Need both a camera and a HexGrid in the scene.");
                return;
            }

            var bc = cam.GetComponent<BoardCamera>();
            bool temporary = bc == null;
            if (temporary) bc = cam.gameObject.AddComponent<BoardCamera>();

            bc.grid = grid;
            bc.continuous = false;
            bc.Frame();

            if (temporary) Object.DestroyImmediate(bc);
            Debug.Log($"[HexaGlide] Framed. pos={cam.transform.position:F3} " +
                      $"rot={cam.transform.eulerAngles:F1} orthoSize={cam.orthographicSize:F3}");
        }
    }
}
