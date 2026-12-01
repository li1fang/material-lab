using System;
using System.Collections.Generic;
using UnityEngine;

namespace MaterialBench
{
    internal static class BenchGeometry
    {
        // A single cut profile is shared by both faces of the same fracture.
        internal static Mesh Split(Vector3 size, bool right, float[] seam)
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            var uv = new List<Vector2>();
            float Side(int index) => seam[index] * size.x;
            float End(int index) => (right ? .5f : -.5f) * size.x;
            float Z(int index) => size.z * (index / (float)(seam.Length - 1) - .5f);
            Vector3 P(float x, float sign, int i) => new(x, size.y * .5f * sign, Z(i));
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int start = vertices.Count;
                vertices.AddRange(new[] { a, b, c, d });
                uv.AddRange(new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up });
                indices.AddRange(new[] { start, start+1, start+2, start, start+2, start+3 });
            }
            for (int i = 0; i < seam.Length - 1; i++)
            {
                float l0 = right ? Side(i) : End(i), l1 = right ? Side(i+1) : End(i+1);
                float r0 = right ? End(i) : Side(i), r1 = right ? End(i+1) : Side(i+1);
                Quad(P(l0,1,i), P(l1,1,i+1), P(r1,1,i+1), P(r0,1,i));
                Quad(P(l0,-1,i), P(r0,-1,i), P(r1,-1,i+1), P(l1,-1,i+1));
                Quad(P(l0,-1,i), P(l1,-1,i+1), P(l1,1,i+1), P(l0,1,i));
                Quad(P(r0,-1,i), P(r0,1,i), P(r1,1,i+1), P(r1,-1,i+1));
                if (i == 0) Quad(P(l0,-1,i), P(l0,1,i), P(r0,1,i), P(r0,-1,i));
                if (i == seam.Length - 2) Quad(P(l1,-1,i+1), P(r1,-1,i+1), P(r1,1,i+1), P(l1,1,i+1));
            }
            var mesh = new Mesh { name = "Shared jagged fracture" };
            mesh.SetVertices(vertices); mesh.SetUVs(0, uv); mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }

        internal static void Line(Transform item, Vector3 from, Vector3 to, float diameter)
        {
            var difference = to - from;
            item.position = (from + to) * .5f;
            item.rotation = Quaternion.FromToRotation(Vector3.up, difference);
            item.localScale = new Vector3(diameter, difference.magnitude * .5f, diameter);
        }
    }

    internal static class ContactRules
    {
        internal const float BrickCrack = .67f;
        internal const float BrickRelease = 1.55f;
        internal const float ColumnCrack = .69f;
        internal static float Energy(float speed, float height) =>
            Mathf.Clamp(speed*speed/(2*9.81f*height),.60f,1.25f);
        internal static float Brick(float energy, bool backed) => energy/(backed?3.15f:1f);
        internal static float Concrete(float energy, bool fallen) => energy*(fallen?.84f:.26f);
    }

    internal sealed class BenchImpactBall : MonoBehaviour
    {
        internal Action<Collision> onHit;
        void OnCollisionEnter(Collision collision) => onHit?.Invoke(collision);
    }
}
