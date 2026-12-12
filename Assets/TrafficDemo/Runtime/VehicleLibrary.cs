using System;
using System.Collections.Generic;
using UnityEngine;

namespace TrafficDemo
{
    public enum VehiclePart { Paint, Glass, Tyre, Rim, Chrome, Trim, Grille, Headlight, Taillight, Indicator, Interior, Under, Plate }

    // Persistent vehicle look (built by XR Labs > Road Police > Build Vehicle Looks): the supplied Golf, Van and Land Cruiser meshes
    // split into real parts (sub-meshes per part, saved as mesh assets) plus one saved material per part and eight paint finishes.
    // The supplied FBX files carry no textures (the Golf only a UV-checker placeholder), so every part is a separate lit material.
    public sealed class VehicleLibrary : ScriptableObject
    {
        [Serializable] public class Entry { public int model; public string renderer; public Mesh mesh; public VehiclePart[] parts; }
        public string[] paintNames = new string[0];
        public Material[] paints = new Material[0];
        public Material glass, tyre, rim, chrome, trim, grille, headlight, taillight, indicator, interior, under, plate;
        public List<Entry> entries = new List<Entry>();

        public Material Part(VehiclePart p, Material paint) => p switch
        {
            VehiclePart.Paint => paint, VehiclePart.Glass => glass, VehiclePart.Tyre => tyre, VehiclePart.Rim => rim, VehiclePart.Chrome => chrome,
            VehiclePart.Trim => trim, VehiclePart.Grille => grille, VehiclePart.Headlight => headlight, VehiclePart.Taillight => taillight,
            VehiclePart.Indicator => indicator, VehiclePart.Interior => interior, VehiclePart.Under => under, _ => plate
        };

        // Swaps in the split meshes and assigns one material per part. Returns the number of renderers dressed.
        public int Apply(GameObject body, int model, Material paint, Func<VehiclePart, Material, Material> resolve = null)
        {
            int n = 0;
            foreach (var mf in body.GetComponentsInChildren<MeshFilter>(true))
            {
                var e = entries.Find(x => x.model == model && x.renderer == mf.name);
                var r = mf.GetComponent<MeshRenderer>(); if (e == null || r == null || e.mesh == null) continue;
                mf.sharedMesh = e.mesh;
                var mats = new Material[e.parts.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = resolve != null ? resolve(e.parts[i], paint) : Part(e.parts[i], paint);
                r.sharedMaterials = mats; n++;
            }
            return n;
        }
    }
}
