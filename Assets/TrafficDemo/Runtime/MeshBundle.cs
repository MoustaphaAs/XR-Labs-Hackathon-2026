using UnityEngine;

namespace TrafficDemo
{
    // Binary container for the generated city meshes (keeps the multi-megabyte vertex data out of text YAML).
    [PreferBinarySerialization]
    public sealed class MeshBundle : ScriptableObject
    {
        public int vertexCount, triangleCount, sourceRenderers;
        public string notes;
    }
}
