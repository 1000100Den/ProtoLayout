using UnityEngine;

namespace ProtoLayout
{
    /// <summary>
    /// Marker attached to every object created by the ProtoLayout generator.
    /// The generator owns (and may delete on regeneration) only objects that
    /// carry this marker under its generated root. Removing the marker via
    /// "Bake / Detach" graduates the object out of generator ownership.
    /// </summary>
    public class ProtoLayoutMarker : MonoBehaviour
    {
        public string specId;
        public string sourceFile;
    }
}
