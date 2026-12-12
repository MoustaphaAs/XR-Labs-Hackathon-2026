using UnityEngine;

namespace TrafficDemo
{
    // Debug view of the tracked hands: a line per bone between joints the runtime reported this frame, a small cube per
    // wrist tracker with its forward axis, and the calibrated wrist point. Missing joints are not drawn (never invented).
    public sealed class HandSkeletonOverlay : MonoBehaviour
    {
        LineRenderer[] bonesL, bonesR; Transform trkL, trkR, wristL, wristR; Material lineMat;
        public int DrawnBonesLeft { get; private set; }
        public int DrawnBonesRight { get; private set; }

        public void Init(Material line, Material solid)
        {
            lineMat = line;
            bonesL = MakeBones("L"); bonesR = MakeBones("R");
            trkL = Marker("Tracker L", new Vector3(0.05f, 0.03f, 0.05f), solid); trkR = Marker("Tracker R", new Vector3(0.05f, 0.03f, 0.05f), solid);
            wristL = Marker("Wrist L", Vector3.one * 0.015f, solid, true); wristR = Marker("Wrist R", Vector3.one * 0.015f, solid, true);
        }

        LineRenderer[] MakeBones(string side)
        {
            var arr = new LineRenderer[HandPoseMath.Bones.Length / 2];
            for (int i = 0; i < arr.Length; i++)
            {
                var go = new GameObject($"Bone {side}{i}"); go.transform.SetParent(transform, false);
                var lr = go.AddComponent<LineRenderer>(); lr.material = lineMat; lr.positionCount = 2; lr.widthMultiplier = 0.004f; lr.useWorldSpace = true;
                lr.startColor = lr.endColor = Color.white; lr.enabled = false; arr[i] = lr;
            }
            return arr;
        }

        Transform Marker(string n, Vector3 size, Material m, bool sphere = false)
        {
            var go = GameObject.CreatePrimitive(sphere ? PrimitiveType.Sphere : PrimitiveType.Cube); Destroy(go.GetComponent<Collider>());
            go.name = n; go.transform.SetParent(transform, false); go.transform.localScale = size; go.GetComponent<Renderer>().sharedMaterial = m;
            var axis = GameObject.CreatePrimitive(PrimitiveType.Cube); Destroy(axis.GetComponent<Collider>());
            if (!sphere) { axis.transform.SetParent(go.transform, false); axis.transform.localPosition = new Vector3(0, 0, 0.9f); axis.transform.localScale = new Vector3(0.15f, 0.15f, 1.2f); axis.GetComponent<Renderer>().sharedMaterial = m; }
            else Destroy(axis);
            go.SetActive(false); return go.transform;
        }

        public void SetVisible(bool v)
        {
            enabled = v;
            foreach (Transform c in transform) c.gameObject.SetActive(false);
            if (v) foreach (var lr in GetComponentsInChildren<LineRenderer>(true)) lr.gameObject.SetActive(true);
        }

        public void Show(BodyFrame f, GestureRecognizer g)
        {
            DrawnBonesLeft = Draw(bonesL, f.LeftJoints); DrawnBonesRight = Draw(bonesR, f.RightJoints);
            Place(trkL, f.LeftTracker.Valid, f.LeftTracker.Position, f.LeftTracker.Rotation);
            Place(trkR, f.RightTracker.Valid, f.RightTracker.Position, f.RightTracker.Rotation);
            Place(wristL, f.LeftTracker.Valid, f.LeftTracker.Valid ? g.TrackerWrist(f, true) : default, Quaternion.identity);
            Place(wristR, f.RightTracker.Valid, f.RightTracker.Valid ? g.TrackerWrist(f, false) : default, Quaternion.identity);
        }

        static void Place(Transform t, bool valid, Vector3 p, Quaternion r) { t.gameObject.SetActive(valid); if (valid) t.SetPositionAndRotation(p, r); }

        static int Draw(LineRenderer[] lines, in HandJoints j)
        {
            int n = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                int a = HandPoseMath.Bones[i * 2], b = HandPoseMath.Bones[i * 2 + 1];
                bool ok = j.P != null && j.Has(a) && j.Has(b) && j.Age < 0.3f;
                lines[i].enabled = ok;
                if (ok) { lines[i].SetPosition(0, j.P[a]); lines[i].SetPosition(1, j.P[b]); n++; }
            }
            return n;
        }
    }
}
