using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TrafficDemo.EditorTools
{
    // One-off inspection: thin long triangles per renderer and tall islands near the junction (junction-centred coordinates).
    public static class CityDiag
    {
        public static void RunBatch()
        {
            var sb = new StringBuilder();
            var prev = EditorSceneManager.NewPreviewScene();
            var city = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(CityEnvironmentBuilder.FbxPath), prev);
            var toLocal = Matrix4x4.Translate(-CityEnvironmentBuilder.JunctionFbx);
            foreach (var r in city.GetComponentsInChildren<MeshRenderer>())
            {
                var mesh = r.GetComponent<MeshFilter>().sharedMesh; var m = toLocal * r.transform.localToWorldMatrix;
                var v = mesh.vertices.Select(x => m.MultiplyPoint3x4(x)).ToArray();
                int thin = 0; var ex = new List<string>();
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var t = mesh.GetTriangles(s);
                    for (int i = 0; i < t.Length; i += 3)
                    {
                        Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                        float L = Mathf.Max((b - a).magnitude, Mathf.Max((c - b).magnitude, (a - c).magnitude));
                        float h = Vector3.Cross(b - a, c - a).magnitude / Mathf.Max(L, 1e-5f);
                        if (L > 10 && h < 0.5f) { thin++; if (ex.Count < 3) ex.Add($"[{r.sharedMaterials[s].name} L={L:0.0} h={h:0.00} a={a:F1} b={b:F1} c={c:F1}]"); }
                    }
                }
                if (thin > 0) sb.AppendLine($"{r.name}: thin-long tris {thin} {string.Join(" ", ex)}");
            }
            // tall thin triangles (vertical streak candidates) within 60 m
            foreach (var r in city.GetComponentsInChildren<MeshRenderer>())
            {
                var mesh = r.GetComponent<MeshFilter>().sharedMesh; var m = toLocal * r.transform.localToWorldMatrix;
                var v = mesh.vertices.Select(x => m.MultiplyPoint3x4(x)).ToArray(); int n = 0; string ex = "";
                for (int s = 0; s < mesh.subMeshCount; s++) { var t = mesh.GetTriangles(s);
                    for (int i = 0; i < t.Length; i += 3) { var b = new Bounds(v[t[i]], Vector3.zero); b.Encapsulate(v[t[i+1]]); b.Encapsulate(v[t[i+2]]);
                        Vector3 A=v[t[i]],B=v[t[i+1]],C=v[t[i+2]]; float L=Mathf.Max((B-A).magnitude,Mathf.Max((C-B).magnitude,(A-C).magnitude)); float h=Vector3.Cross(B-A,C-A).magnitude/Mathf.Max(L,1e-5f);
                        if (b.size.y > 10 && h < 1.0f && L > 15 && new Vector2(b.center.x, b.center.z).magnitude < 50) { n++; if (ex.Length < 300) ex += $"[{r.sharedMaterials[s].name} c={b.center:F1} s={b.size:F2} h={h:F2}]"; } } }
                if (n > 0) sb.AppendLine($"TALL {r.name}: {n} {ex}");
            }
            // thin vertical pieces per material (poles/rails), any length, within 45 m
            var perMat = new Dictionary<string, int>();
            foreach (var r in city.GetComponentsInChildren<MeshRenderer>())
            {
                var mesh = r.GetComponent<MeshFilter>().sharedMesh; var m = toLocal * r.transform.localToWorldMatrix;
                var v = mesh.vertices.Select(x => m.MultiplyPoint3x4(x)).ToArray();
                for (int s = 0; s < mesh.subMeshCount; s++) { var t = mesh.GetTriangles(s);
                    for (int i = 0; i < t.Length; i += 3) { var b = new Bounds(v[t[i]], Vector3.zero); b.Encapsulate(v[t[i+1]]); b.Encapsulate(v[t[i+2]]);
                        if (b.size.y > 4 && Mathf.Max(b.size.x, b.size.z) < 0.35f && b.max.y > 12 && new Vector2(b.center.x, b.center.z).magnitude < 45) { var k = r.name + " | " + r.sharedMaterials[s].name; perMat[k] = perMat.TryGetValue(k, out var c) ? c + 1 : 1; } } }
            }
            foreach (var kv in perMat.OrderByDescending(x => x.Value)) sb.AppendLine($"POLE {kv.Key}: {kv.Value}");
            // islands near junction in street details and blocks
            foreach (var r in city.GetComponentsInChildren<MeshRenderer>().Where(x => x.name.StartsWith("Block")))
            {
                var mesh = r.GetComponent<MeshFilter>().sharedMesh; var m = toLocal * r.transform.localToWorldMatrix;
                var v = mesh.vertices.Select(x => m.MultiplyPoint3x4(x)).ToArray();
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var t = mesh.GetTriangles(s);
                    var b = new Bounds(); bool init = false; int nearTall = 0;
                    for (int i = 0; i < t.Length; i++) { var p = v[t[i]]; if (new Vector2(p.x, p.z).magnitude < 20 && p.y > 2.5f) nearTall++; }
                    if (nearTall > 0) sb.AppendLine($"  {r.name} sub{s} mat={r.sharedMaterials[s].name} tex? verts above 2.5m within 20m: {nearTall}");
                }
            }
            EditorSceneManager.ClosePreviewScene(prev);
            File.WriteAllText("Logs/TrafficDemo/city_diag.txt", sb.ToString());
            EditorApplication.Exit(0);
        }
    }
}
