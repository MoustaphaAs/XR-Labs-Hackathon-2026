using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace TrafficDemo.EditorTools
{
    // Writes Logs/TrafficDemo/vehicle_models.txt: renderers, material slots, sub-mesh sizes and bounds, UV ranges, embedded textures.
    public static class VehicleProbe
    {
        public static void ReportBatch()
        {
            var sb = new StringBuilder();
            foreach (var path in TrafficSceneBuilder.ModelPaths)
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                sb.AppendLine("== " + path);
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path)) if (o is Texture) sb.AppendLine("  embedded texture: " + o.name);
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    var mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                    sb.AppendLine($"  renderer '{r.name}' mesh '{mesh?.name}' verts {mesh?.vertexCount} subs {mesh?.subMeshCount} uv0 {(mesh != null && mesh.uv.Length > 0)}");
                    if (mesh == null) continue;
                    var uv = mesh.uv; var v = mesh.vertices;
                    for (int i = 0; i < mesh.subMeshCount; i++)
                    {
                        var tri = mesh.GetTriangles(i); var idx = tri.Distinct().ToArray();
                        var b = new Bounds(v[idx[0]], Vector3.zero); foreach (var k in idx) b.Encapsulate(v[k]);
                        Vector2 lo = Vector2.one * 1e9f, hi = -lo; if (uv.Length > 0) foreach (var k in idx) { lo = Vector2.Min(lo, uv[k]); hi = Vector2.Max(hi, uv[k]); }
                        var m = i < r.sharedMaterials.Length ? r.sharedMaterials[i] : null;
                        sb.AppendLine($"    sub {i} mat '{m?.name}' shader {m?.shader?.name} col {(m != null && m.HasProperty("_Color") ? m.color.ToString() : "-")} tex {(m != null ? m.mainTexture?.name : "-")} tris {tri.Length / 3} centre {b.center:F2} size {b.size:F2} uv {lo:F2}-{hi:F2}");
                    }
                }
            }
            Directory.CreateDirectory("Logs/TrafficDemo"); File.WriteAllText("Logs/TrafficDemo/vehicle_models.txt", sb.ToString());
            EditorApplication.Exit(0);
        }
    }
}
