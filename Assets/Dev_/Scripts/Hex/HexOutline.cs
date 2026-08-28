using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Gives a renderer an outline, without duplicating the object.
    ///
    /// Shader Graph cannot author a second pass, so an outline is always a second
    /// material. Rather than making every prefab carry a duplicated child mesh, this
    /// appends the outline material to the renderer's material list: when a renderer has
    /// more materials than the mesh has submeshes, Unity draws the last submesh once more
    /// for each spare material. That extra draw, with the outline material culling front
    /// faces and pushing vertices outward, is the hull.
    ///
    /// Colour and width go through a <see cref="MaterialPropertyBlock"/> on that slot
    /// alone, so every outlined object can look different without any of them instancing
    /// the material - nothing here leaks a material into the scene.
    ///
    /// The object's own material is never touched, so this composes with whatever is
    /// already on the renderer.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class HexOutline : MonoBehaviour
    {
        [Header("Material")]
        [Tooltip("A material whose shader expands along the normal and renders back faces " +
                 "- HexaGlide/HexBelt with Cull set to Front. BeltOutline.mat is one.")]
        public Material outlineMaterial;

        [Header("Look")]
        [Tooltip("Outline colour. Driven onto Emission rather than Base Color so the " +
                 "stroke reads flat instead of being shaded by scene lights.")]
        [ColorUsage(false, true)]
        public Color color = new Color(0.824f, 0.816f, 0.871f, 1f);

        [Tooltip("How far the hull is pushed out, in the model's local units. This is " +
                 "object space, so a scaled object gets a proportionally scaled outline.")]
        [Min(0f)] public float width = 0.01f;

        [Header("Scope")]
        [Tooltip("Outline every renderer beneath this object as well as this one. Off " +
                 "means just the renderer on this GameObject.")]
        public bool includeChildren;

        static readonly int WidthId = Shader.PropertyToID("_OutlineWidth");
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        // Only the renderers this component actually appended to, so disabling it can put
        // them back exactly as they were and never strips a material someone else added.
        readonly List<Renderer> _applied = new List<Renderer>();

        // What was actually appended, which is not necessarily outlineMaterial any more:
        // swapping the field in the inspector has to remove the OLD material, or the
        // renderer quietly accumulates one spare slot per swap.
        Material _appliedMaterial;

        MaterialPropertyBlock _block;

        void OnEnable() => Apply();

        void OnDisable() => Clear();

        void OnValidate()
        {
            if (!isActiveAndEnabled) return;
#if UNITY_EDITOR
            // Structural changes to a material array during OnValidate upset the editor,
            // so bounce off a delayed call the way BeltArrows does.
            UnityEditor.EditorApplication.delayCall += DeferredApply;
#endif
        }

#if UNITY_EDITOR
        void DeferredApply()
        {
            UnityEditor.EditorApplication.delayCall -= DeferredApply;
            if (this == null || !isActiveAndEnabled) return;
            if (!gameObject.scene.IsValid()) return;
            Apply();
        }
#endif

        /// <summary>Add the outline material where it is missing and push the current look.</summary>
        [ContextMenu("Apply")]
        public void Apply()
        {
            // The material changed (or was cleared) since the last Apply - take the old
            // one off before adding anything, so slots cannot pile up.
            if (_appliedMaterial != null && _appliedMaterial != outlineMaterial)
                Clear();

            if (outlineMaterial == null)
            {
                // Not an error - a freshly added component has nothing assigned yet.
                Clear();
                return;
            }

            foreach (Renderer rend in Targets())
            {
                Material[] mats = rend.sharedMaterials;
                int slot = IndexOf(mats, outlineMaterial);

                if (slot < 0)
                {
                    var grown = new Material[mats.Length + 1];
                    mats.CopyTo(grown, 0);
                    slot = mats.Length;
                    grown[slot] = outlineMaterial;
                    rend.sharedMaterials = grown;

                    if (!_applied.Contains(rend)) _applied.Add(rend);
                }

                PushLook(rend, slot);
            }

            _appliedMaterial = outlineMaterial;
        }

        /// <summary>Take the outline material back off everything this component added it to.</summary>
        [ContextMenu("Clear")]
        public void Clear()
        {
            Material target = _appliedMaterial != null ? _appliedMaterial : outlineMaterial;
            if (target == null) { _applied.Clear(); return; }

            for (int i = _applied.Count - 1; i >= 0; i--)
            {
                Renderer rend = _applied[i];
                if (rend == null) continue;

                Material[] mats = rend.sharedMaterials;
                int slot = IndexOf(mats, target);
                if (slot >= 0)
                {
                    rend.SetPropertyBlock(null, slot);

                    var shrunk = new Material[mats.Length - 1];
                    for (int r = 0, w = 0; r < mats.Length; r++)
                        if (r != slot) shrunk[w++] = mats[r];
                    rend.sharedMaterials = shrunk;
                }
            }
            _applied.Clear();
            _appliedMaterial = null;
        }

        void PushLook(Renderer rend, int slot)
        {
            _block ??= new MaterialPropertyBlock();
            rend.GetPropertyBlock(_block, slot);
            _block.SetFloat(WidthId, width);
            // HexOutlineHull is unlit, so the stroke colour is the base colour. Emission
            // is set too, harmlessly, so the same component still drives a lit outline
            // material - a property block simply ignores names the shader does not have.
            _block.SetColor(BaseColorId, color);
            _block.SetColor(EmissionId, color);
            rend.SetPropertyBlock(_block, slot);
        }

        IEnumerable<Renderer> Targets()
        {
            if (includeChildren)
            {
                foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                    if (IsOutlineable(r)) yield return r;
                yield break;
            }

            var self = GetComponent<Renderer>();
            if (IsOutlineable(self)) yield return self;
        }

        /// <summary>
        /// TMP draws its text through an ordinary MeshRenderer, so a blind sweep of
        /// renderers would append the outline material to a label and replace its font
        /// atlas material - the glyphs vanish, with no error. Same trap that bit
        /// BoardStacks.SpawnDisc when it recoloured a prefab.
        /// </summary>
        static bool IsOutlineable(Renderer r)
        {
            if (r == null) return false;
            if (r is not (MeshRenderer or SkinnedMeshRenderer)) return false;
            return r.GetComponent<TMP_Text>() == null;
        }

        static int IndexOf(Material[] mats, Material target)
        {
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] == target) return i;
            return -1;
        }
    }
}
