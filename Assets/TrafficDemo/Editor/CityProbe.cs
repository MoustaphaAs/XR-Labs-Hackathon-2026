using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace TrafficDemo.EditorTools
{
    // Measures the imported city FBX: axis conversion, scale, mesh bounds, materials and embedded textures.
    public static class CityProbe
    {
        public const string CityPath = "Assets/TrafficDemo/City/City_1_Map_FBX.fbx";

        [MenuItem("XR Labs/Traffic Demo/Diagnostics/Probe City FBX")]
        public static void Probe()
        {
            var sb = new StringBuilder();
            var imp = (ModelImporter)AssetImporter.GetAtPath(CityPath);
            sb.AppendLine($"importer globalScale={imp.globalScale} useFileUnits={imp.useFileUnits} fileScale={imp.fileScale} bakeAxis={imp.bakeAxisConversion} materialLocation={imp.materialLocation} materialImportMode={imp.materialImportMode}");
            var subs = AssetDatabase.LoadAllAssetsAtPath(CityPath);
            sb.AppendLine($"subassets: {subs.Length}  textures={subs.OfType<Texture2D>().Count()} materials={subs.OfType<Material>().Count()} meshes={subs.OfType<Mesh>().Count()}");
            foreach (var t in subs.OfType<Texture2D>().Take(200)) sb.AppendLine($"  tex {t.name} {t.width}x{t.height} {t.format}");
            foreach (var m in subs.OfType<Material>()) sb.AppendLine($"  mat {m.name} shader={m.shader.name} tex={(m.mainTexture ? m.mainTexture.name : "-")} color={(m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : (m.HasProperty("_Color") ? m.color : Color.clear))}");
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(CityPath);
            var go = (GameObject)Object.Instantiate(root);
            sb.AppendLine($"root rot={go.transform.rotation.eulerAngles} scale={go.transform.localScale}");
            var all = go.GetComponentsInChildren<Renderer>(true);
            var total = new Bounds(all[0].bounds.center, Vector3.zero); foreach (var r in all) total.Encapsulate(r.bounds);
            sb.AppendLine($"renderers={all.Length} total bounds center={total.center} size={total.size}");
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                var r = t.GetComponent<Renderer>(); var mf = t.GetComponent<MeshFilter>();
                string extra = r ? $" bounds c={r.bounds.center} s={r.bounds.size} verts={(mf && mf.sharedMesh ? mf.sharedMesh.vertexCount : 0)} subMeshes={(mf && mf.sharedMesh ? mf.sharedMesh.subMeshCount : 0)} mats=[{string.Join(",", r.sharedMaterials.Select(m => m ? m.name : "null"))}]" : "";
                sb.AppendLine($"{Path(t)} pos={t.position} rot={t.rotation.eulerAngles} scl={t.lossyScale}{extra}");
            }
            Object.DestroyImmediate(go);
            Directory.CreateDirectory("Logs/TrafficDemo");
            File.WriteAllText("Logs/TrafficDemo/city_probe.txt", sb.ToString());
            Debug.Log("[TrafficDemo] city probe written: Logs/TrafficDemo/city_probe.txt");
        }

        static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;
        public static void ProbeBatch() { Probe(); EditorApplication.Exit(0); }
    }
}
