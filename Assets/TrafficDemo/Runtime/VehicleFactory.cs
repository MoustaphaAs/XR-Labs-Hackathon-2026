using System;
using UnityEngine;

namespace TrafficDemo
{
    // Original monochrome box truck from primitives: cab, cargo box, windows, bumper, six wheels. Travel = +Z, pivot = ground centre.
    public static class VehicleFactory
    {
        public static GameObject BuildTruck(Func<float, Material> mono, float length = 9.6f, float width = 2.5f)
        {
            var root = new GameObject("BoxTruck");
            float cabLen = 2.3f, gap = 0.15f, boxLen = length - cabLen - gap - 0.1f, half = length * 0.5f;
            Part(root, "Chassis", new Vector3(0, 0.75f, 0), new Vector3(width * 0.92f, 0.3f, length - 0.2f), mono(0.12f));
            Part(root, "Cab", new Vector3(0, 1.75f, half - cabLen * 0.5f), new Vector3(width, 1.9f, cabLen), mono(0.86f));
            Part(root, "CabRoof", new Vector3(0, 2.78f, half - cabLen * 0.5f - 0.1f), new Vector3(width * 0.96f, 0.16f, cabLen * 0.8f), mono(0.7f));
            Part(root, "Windscreen", new Vector3(0, 2.15f, half + 0.005f), new Vector3(width * 0.86f, 0.85f, 0.04f), mono(0.08f));
            Part(root, "SideWindowL", new Vector3(-width * 0.5f - 0.005f, 2.15f, half - 0.7f), new Vector3(0.03f, 0.7f, 0.9f), mono(0.08f));
            Part(root, "SideWindowR", new Vector3(width * 0.5f + 0.005f, 2.15f, half - 0.7f), new Vector3(0.03f, 0.7f, 0.9f), mono(0.08f));
            Part(root, "Grille", new Vector3(0, 1.15f, half + 0.01f), new Vector3(width * 0.7f, 0.5f, 0.04f), mono(0.25f));
            Part(root, "Bumper", new Vector3(0, 0.7f, half + 0.06f), new Vector3(width, 0.25f, 0.15f), mono(0.35f));
            for (int k = -1; k <= 1; k += 2) Part(root, "Headlight", new Vector3(k * (width * 0.5f - 0.3f), 1.15f, half + 0.03f), new Vector3(0.35f, 0.2f, 0.03f), mono(1f));
            float boxZ = half - cabLen - gap - boxLen * 0.5f;
            Part(root, "Cargo", new Vector3(0, 2.1f, boxZ), new Vector3(width, 3.1f, boxLen), mono(0.62f));
            for (int i = 1; i < 6; i++) Part(root, "Rib", new Vector3(0, 2.1f, boxZ - boxLen * 0.5f + i * boxLen / 6f), new Vector3(width + 0.03f, 3.0f, 0.06f), mono(0.5f));
            Part(root, "RearDoor", new Vector3(0, 2.1f, boxZ - boxLen * 0.5f - 0.01f), new Vector3(width * 0.94f, 2.9f, 0.03f), mono(0.45f));
            float[] axles = { half - 1.2f, boxZ - boxLen * 0.5f + 2.2f, boxZ - boxLen * 0.5f + 1.0f };
            foreach (float z in axles)
                for (int k = -1; k <= 1; k += 2)
                {
                    var w = GameObject.CreatePrimitive(PrimitiveType.Cylinder); UnityEngine.Object.DestroyImmediate(w.GetComponent<Collider>());
                    w.name = "Wheel"; w.transform.SetParent(root.transform, false);
                    w.transform.localPosition = new Vector3(k * (width * 0.5f - 0.25f), 0.5f, z); w.transform.localRotation = Quaternion.Euler(0, 0, 90);
                    w.transform.localScale = new Vector3(1.0f, 0.2f, 1.0f); w.GetComponent<Renderer>().sharedMaterial = mono(0.05f);
                }
            return root;
        }

        static void Part(GameObject root, string name, Vector3 pos, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.name = name; go.transform.SetParent(root.transform, false); go.transform.localPosition = pos; go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = m;
        }
    }
}
