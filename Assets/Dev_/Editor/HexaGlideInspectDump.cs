using System.Text;
using UnityEditor;
using UnityEngine;

namespace HexaGlide.EditorTools
{
    /// <summary>
    /// Dumps prefab structure, mesh bounds and current camera values to a text file.
    /// Used to check how authored art is actually built before wiring it up.
    /// Menu: HexaGlide > Debug > Dump Asset Info
    /// </summary>
    public static class HexaGlideInspectDump
    {
        const string OutPath = "Assets/Dev_/asset-dump.txt";

        [MenuItem("HexaGlide/Debug/Dump Asset Info")]
        public static void Dump()
        {
            var sb = new StringBuilder();

            foreach (string guid in AssetDatabase.FindAssets("t:Prefab"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/Art")) continue;
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null) continue;

                sb.AppendLine($"=== PREFAB {path} ===");
                DumpTransform(go.transform, sb, 0);

                var rends = go.GetComponentsInChildren<MeshRenderer>(true);
                if (rends.Length > 0)
                {
                    Bounds b = rends[0].bounds;
                    for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
                    sb.AppendLine($"  BOUNDS size = {b.size:F4}   centre = {b.center:F4}");
                    sb.AppendLine($"  X/Z ratio = {(b.size.z > 0.0001f ? b.size.x / b.size.z : 0f):F4}" +
                                  "   [flat-top = 1.1547, pointy-top = 0.8660]");
                    float sFlat = b.size.x * 0.5f;
                    float sPointy = b.size.x / Mathf.Sqrt(3f);
                    sb.AppendLine($"  implied circumradius: flat-top {sFlat:F4}, pointy-top {sPointy:F4}");
                }

                var mf = go.GetComponentInChildren<MeshFilter>(true);
                if (mf != null && mf.sharedMesh != null)
                {
                    sb.AppendLine($"  MESH '{mf.sharedMesh.name}' verts={mf.sharedMesh.vertexCount} " +
                                  $"localBounds={mf.sharedMesh.bounds.size:F4}");
                    DumpTopRing(mf.sharedMesh, sb);
                }
                sb.AppendLine();
            }

            var cam = Object.FindFirstObjectByType<Camera>();
            if (cam != null)
            {
                sb.AppendLine("=== CAMERA (current scene) ===");
                sb.AppendLine($"  position   {cam.transform.position:F4}");
                sb.AppendLine($"  rotation   {cam.transform.eulerAngles:F4}");
                sb.AppendLine($"  ortho      {cam.orthographic}   size {cam.orthographicSize:F4}");
                sb.AppendLine($"  fov        {cam.fieldOfView:F3}");
                sb.AppendLine($"  clear      {cam.clearFlags}   bg {cam.backgroundColor}");
                var bc = cam.GetComponent<BoardCamera>();
                sb.AppendLine($"  BoardCamera present: {bc != null}" + (bc != null ? $"  tilt={bc.tilt} rect={bc.viewportRect}" : ""));
            }

            // --- every authored material and the shader it actually resolves to ---
            sb.AppendLine("=== MATERIAL SHADER RESOLUTION ===");
            foreach (string mg in AssetDatabase.FindAssets("t:Material"))
            {
                string mp = AssetDatabase.GUIDToAssetPath(mg);
                if (!mp.StartsWith("Assets/Art/Material")) continue;
                var mat = AssetDatabase.LoadAssetAtPath<Material>(mp);
                if (mat == null) continue;
                string sh = mat.shader != null ? mat.shader.name : "<null>";
                bool broken = sh.Contains("InternalErrorShader") || sh == "<null>";
                sb.AppendLine($"  {(broken ? "BROKEN " : "ok     ")}{System.IO.Path.GetFileName(mp),-16} -> {sh}");
            }
            sb.AppendLine();

            // --- scene sample: one cell and one belt hex ---
            sb.AppendLine("=== SCENE SAMPLE ===");
            var grid = Object.FindFirstObjectByType<HexGrid>();
            if (grid != null)
            {
                sb.AppendLine($"  HexGrid  hexSize={grid.hexSize:F4} spacing={grid.spacing} " +
                              $"cells={grid.Cells.Count} belt={grid.Belt.Count}");
                sb.AppendLine($"  cellPrefab={(grid.cellPrefab ? grid.cellPrefab.name : "<null>")} " +
                              $"hexPrefab={(grid.hexPrefab ? grid.hexPrefab.name : "<null>")}");
                sb.AppendLine($"  cellMaterial={(grid.colours && grid.colours.cellMaterial ? grid.colours.cellMaterial.name : "<null>")} " +
                              $"beltPrefab={(grid.BeltPrefab ? grid.BeltPrefab.name : "<null>")} (belt materials come from the prefab)");

                foreach (Transform root in grid.transform)
                {
                    sb.AppendLine($"  [{root.name}] children={root.childCount} activeSelf={root.gameObject.activeSelf}");
                    int shown = 0;
                    foreach (Transform child in root)
                    {
                        if (shown++ >= 2) break;
                        var r = child.GetComponent<MeshRenderer>();
                        sb.AppendLine($"     '{child.name}' active={child.gameObject.activeInHierarchy} " +
                                      $"worldPos={child.position:F3} scale={child.lossyScale:F3}");
                        if (r == null) { sb.AppendLine("        NO MeshRenderer"); continue; }
                        var m = r.sharedMaterial;
                        sb.AppendLine($"        renderer.enabled={r.enabled} bounds={r.bounds.size:F3}");
                        sb.AppendLine($"        material={(m ? m.name : "<null>")} shader={(m && m.shader ? m.shader.name : "<null>")} queue={(m ? m.renderQueue : -1)}");
                        if (m != null)
                        {
                            if (m.HasProperty("_BaseColor")) sb.AppendLine($"        _BaseColor={m.GetColor("_BaseColor")}");
                            if (m.HasProperty("_Color"))     sb.AppendLine($"        _Color={m.GetColor("_Color")}");
                        }
                    }
                }
            }
            else sb.AppendLine("  no HexGrid in scene");
            sb.AppendLine();

            System.IO.File.WriteAllText(OutPath, sb.ToString());
            AssetDatabase.Refresh();
            Debug.Log($"[HexaGlide] dumped to {OutPath}");
        }

        /// <summary>
        /// Reports how sharply the belt path turns, at several smoothing levels.
        /// Sharp corners are what make a follower snap round the board vertices.
        /// </summary>
        [MenuItem("HexaGlide/Debug/Report Belt Turn Rate")]
        public static void ReportTurnRate()
        {
            var grid = Object.FindFirstObjectByType<HexGrid>();
            if (grid == null) { Debug.LogWarning("[HexaGlide] No HexGrid in scene."); return; }

            var sb = new StringBuilder();
            sb.AppendLine("Belt corner sharpness. Worst heading change per 0.25 world units,");
            sb.AppendLine("and how long the arrow spends inside a corner at lap = 4.5s and 7s.");
            sb.AppendLine();
            sb.AppendLine("  smooth  look   length   worstTurn   deg/sec @4.5s   deg/sec @7s");

            foreach (int sm in new[] { 1, 8 })
            {
                foreach (float look in new[] { 0f, 0.5f, 1f, 2f, 3f })
                {
                    var path = BeltPath.FromGrid(grid, 0f, sm);
                    if (!path.IsValid) continue;

                    float worst = 0f;
                    const float stepD = 0.25f;
                    int steps = Mathf.Max(8, Mathf.RoundToInt(path.Length / stepD));

                    System.Func<float, Vector3> head = d =>
                    {
                        if (look <= 0f) { path.Sample(d, out _, out Vector3 tt); return tt; }
                        return path.SmoothTangent(d, look);
                    };

                    Vector3 prev = head(0f);
                    for (int i = 1; i <= steps; i++)
                    {
                        Vector3 cur = head(i * (path.Length / steps));
                        worst = Mathf.Max(worst, Vector3.Angle(prev, cur));
                        prev = cur;
                    }

                    // degrees per second the sprite must rotate at that worst point
                    float degPerUnit = worst / stepD;
                    float dps45 = degPerUnit * (path.Length / 4.5f);
                    float dps70 = degPerUnit * (path.Length / 7f);
                    sb.AppendLine($"  {sm,6}  {look,4:F1}  {path.Length,7:F2}   {worst,7:F1}     {dps45,11:F0}   {dps70,11:F0}");
                }
                sb.AppendLine();
            }

            System.IO.File.WriteAllText("Assets/Dev_/turn-report.txt", sb.ToString());
            AssetDatabase.Refresh();
            Debug.Log(sb.ToString());
        }

        static void DumpTransform(Transform t, StringBuilder sb, int depth)
        {
            string pad = new string(' ', 2 + depth * 2);
            var comps = t.GetComponents<Component>();
            var names = new System.Collections.Generic.List<string>();
            foreach (var c in comps) names.Add(c == null ? "MISSING" : c.GetType().Name);

            sb.AppendLine($"{pad}'{t.name}'  pos={t.localPosition:F3} rot={t.localEulerAngles:F1} scale={t.localScale:F3}");
            sb.AppendLine($"{pad}   components: {string.Join(", ", names)}");

            var mr = t.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                var mats = new System.Collections.Generic.List<string>();
                foreach (var m in mr.sharedMaterials) mats.Add(m == null ? "<none>" : m.name);
                sb.AppendLine($"{pad}   materials: {string.Join(", ", mats)}");
            }

            foreach (Transform child in t) DumpTransform(child, sb, depth + 1);
        }

        /// <summary>
        /// Report the angles of the mesh's top-face vertices, which tells us
        /// unambiguously whether it is flat-top or pointy-top.
        /// </summary>
        static void DumpTopRing(Mesh mesh, StringBuilder sb)
        {
            Vector3[] v = mesh.vertices;
            if (v.Length == 0) return;

            float maxY = float.MinValue;
            foreach (var p in v) maxY = Mathf.Max(maxY, p.y);

            var angles = new System.Collections.Generic.List<float>();
            foreach (var p in v)
            {
                if (Mathf.Abs(p.y - maxY) > 0.001f) continue;
                Vector2 flat = new Vector2(p.x, p.z);
                if (flat.magnitude < 0.001f) continue;
                float a = Mathf.Repeat(Mathf.Atan2(flat.y, flat.x) * Mathf.Rad2Deg, 60f);
                angles.Add(Mathf.Round(a * 10f) / 10f);
            }
            angles.Sort();
            var uniq = new System.Collections.Generic.List<float>();
            foreach (var a in angles)
                if (uniq.Count == 0 || Mathf.Abs(uniq[uniq.Count - 1] - a) > 1f) uniq.Add(a);

            sb.AppendLine($"  top-face vertex angles mod 60: {string.Join(", ", uniq)}");
            sb.AppendLine("     ~0 or ~60  => FLAT-TOP        ~30 => POINTY-TOP");
        }
    }
}
