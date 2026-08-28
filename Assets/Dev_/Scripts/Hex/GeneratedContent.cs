using UnityEngine;

namespace HexaGlide
{
    /// <summary>
    /// Marks a GameObject as generated - built by a Rebuild, owned by no one, safe to
    /// destroy and recreate at will.
    ///
    /// The alternative, matching generated roots by name, has a failure that already bit:
    /// rename the root and every previously generated root is orphaned instead of swept,
    /// so the scene quietly accumulates a duplicate set of objects per rename. A marker
    /// component survives renames because it does not depend on the name at all.
    ///
    /// Anything without this marker is treated as hand-placed and never touched, which is
    /// what lets a designer park their own objects under a rebuilt root.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public class GeneratedContent : MonoBehaviour
    {
    }
}
