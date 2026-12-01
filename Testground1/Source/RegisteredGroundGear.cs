using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace DormPlay
{
    internal sealed partial class GroundVehicle
    {
        readonly Dictionary<Mesh,Vector3[]> fleetGearVertices=new();
        float PlanarGearGap(MeshRenderer[] gear,Vector3 face,Vector3 normal)
        {
            float slopeX = normal.x / normal.y;
            float slopeZ = normal.z / normal.y;
            float gap = float.PositiveInfinity;
            foreach (var renderer in gear)
            {
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                if (!fleetGearVertices.TryGetValue(mesh, out var vertices))
                    fleetGearVertices.Add(mesh, vertices = mesh.vertices);

                var matrix = renderer.localToWorldMatrix;
                float x = matrix.m10 + slopeX * matrix.m00 + slopeZ * matrix.m20;
                float y = matrix.m11 + slopeX * matrix.m01 + slopeZ * matrix.m21;
                float z = matrix.m12 + slopeX * matrix.m02 + slopeZ * matrix.m22;
                float offset = (matrix.m13 - face.y) + slopeX * (matrix.m03 - face.x) + slopeZ * (matrix.m23 - face.z);
                foreach (var vertex in vertices)
                {
                    float projected = x * vertex.x + y * vertex.y + z * vertex.z + offset;
                    if (projected < gap) gap = projected;
                }
            }

            return gap;
        }

        sealed class RegisteredBelt
        {
            public Transform Root;
            public MeshRenderer[] Clones;
            public Vector3[] Starts, Flats, Scales;
            public Quaternion[] Rotations;
            public Quaternion FlatRotation;
        }
        RegisteredBelt CreateRegisteredBelt(MeshRenderer[] shoes, string item, Vector3 heading, Vector3 landing)
        {
            var link = shoes.OrderBy(r => r.bounds.center.y).First();
            var flat = link.transform.rotation;
            var scale = link.transform.lossyScale;
            var source = link.GetComponent<MeshFilter>().sharedMesh;
            var projected = source.vertices.Select(p => Vector3.Dot(flat * Vector3.Scale(p, scale), heading)).ToArray();
            float pitch = projected.Max() - projected.Min();
            if(pitch<=.01f)throw new InvalidOperationException("Registered shoe has no projected length");
            var loose = new GameObject(item).transform;

            var clones = new MeshRenderer[shoes.Length];
            var finish = new Vector3[shoes.Length];
            for (int i = 0; i < shoes.Length; ++i)
            {
                var node = new GameObject(shoes[i].name, typeof(MeshFilter), typeof(MeshRenderer));
                node.transform.SetParent(loose, false);
                var mesh = shoes[i].GetComponent<MeshFilter>().sharedMesh;
                node.GetComponent<MeshFilter>().sharedMesh = mesh;
                clones[i] = node.GetComponent<MeshRenderer>();
                clones[i].sharedMaterials = shoes[i].sharedMaterials;
                clones[i].sortingOrder = shoes[i].sortingOrder;
                clones[i].shadowCastingMode = ShadowCastingMode.Off;
                float bottom = mesh.vertices.Min(v => (flat * Vector3.Scale(v, shoes[i].transform.lossyScale)).y);
                finish[i] = landing + heading * (pitch * (i - (shoes.Length - 1) / 2f)) - Vector3.up * bottom;
                clones[i].enabled = false;
            }
            return new RegisteredBelt { Root=loose, FlatRotation = flat, Flats = finish,
                Clones = clones, Starts = shoes.Select(s => s.transform.position).ToArray(),
                Rotations = shoes.Select(s => s.transform.rotation).ToArray(), Scales = shoes.Select(s => s.transform.lossyScale).ToArray() };
        }


    }
}