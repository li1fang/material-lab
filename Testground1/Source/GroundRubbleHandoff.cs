using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class RubbleGeometry
        {
            public string schema="ai-rts.building.rubble.geometry.v0.1";
            public string material="S", plateId="S-P01";
            public Vector3 origin,plateSize;
            public float secondsPerBeat;
            public int wallBrick;
            public RubbleFragment[] fragments;
            public List<RubblePose> states=new();

            readonly RubbleTrial trial;
            readonly Specimen.Piece[] pieces;
            internal RubbleGeometry(RubbleTrial trial)
            {
                this.trial=trial;
                wallBrick=trial.Unit.Id;
                pieces=new[]{trial.Unit.Left,trial.Unit.Right};
                origin=trial.Wall.Root.position;
                secondsPerBeat=Time.fixedDeltaTime;
                plateSize=PlateSize;
                fragments=pieces.Select(p=>new RubbleFragment(p)).ToArray();
            }

            internal void Record(string phase,int tick)
            {
                var root=trial.Wall.Root;
                var inverse=Quaternion.Inverse(root.rotation);
                var plate=trial.Plate;
                var bodies=pieces.GroupBy(p=>p.Group).Select(group=>new RubbleBody{
                    // The ordered member list is stable across runs. After a
                    // split each half becomes its own instance.
                    members=group.Select(p=>p.Id).ToArray(),
                    position=root.InverseTransformPoint(group.Key.position),
                    rotation=inverse*group.Key.rotation,
                    centreOfMass=root.InverseTransformPoint(group.Key.worldCenterOfMass),
                    massKg=group.Key.mass,
                    linearDamping=group.Key.linearDamping,angularDamping=group.Key.angularDamping
                }).ToArray();
                states.Add(new RubblePose{phase=phase,beat=tick,platePosition=root.InverseTransformPoint(plate.position),
                    plateRotation=inverse*plate.rotation,bodies=bodies,
                    fragments=pieces.Select(p=>new FragmentPose{partId=p.Id,position=root.InverseTransformPoint(p.T.position),
                        rotation=inverse*p.T.rotation,scale=p.T.localScale}).ToArray()});
            }

            internal void Write(string path)=>File.WriteAllText(Path.Combine(path,"rubble-geometry.json"),JsonUtility.ToJson(this,true));
        }

        [Serializable] sealed class RubbleFragment
        {
            public int partId;
            public Vector3[] vertices,normals;
            public Vector2[] uv;
            public RubbleSurface[] surfaces;
            public RubbleCollider[] colliders;
            internal RubbleFragment(Specimen.Piece p)
            {
                partId=p.Id;
                var mesh=p.T.GetComponent<MeshFilter>().sharedMesh;
                vertices=mesh.vertices;normals=mesh.normals;uv=mesh.uv;
                var materials=p.T.GetComponent<MeshRenderer>().sharedMaterials;
                surfaces=Enumerable.Range(0,mesh.subMeshCount).Select(i=>new RubbleSurface{
                    triangles=mesh.GetTriangles(i),rgba=materials[i].GetColor("_BaseColor"),shader=materials[i].shader.name
                }).ToArray();
                colliders=p.T.GetComponents<MeshCollider>().Select(hull=>new RubbleCollider{
                    convex=hull.convex,vertices=hull.sharedMesh.vertices,triangles=hull.sharedMesh.triangles,
                    cookingOptions=(int)hull.cookingOptions,contactOffset=hull.contactOffset,
                    staticFriction=hull.sharedMaterial.staticFriction,dynamicFriction=hull.sharedMaterial.dynamicFriction,
                    bounciness=hull.sharedMaterial.bounciness,frictionCombine=hull.sharedMaterial.frictionCombine.ToString(),
                    bounceCombine=hull.sharedMaterial.bounceCombine.ToString()
                }).ToArray();
            }
        }

        [Serializable] sealed class RubbleSurface
        {
            public int[] triangles;
            public Color rgba;
            public string shader;
        }
        [Serializable] sealed class RubbleCollider
        {
            public bool convex;
            public Vector3[] vertices;
            public int[] triangles;
            public int cookingOptions;
            public float contactOffset,staticFriction,dynamicFriction,bounciness;
            public string frictionCombine,bounceCombine;
        }
        [Serializable] sealed class RubblePose
        {
            public string phase;
            public int beat;
            public Vector3 platePosition;
            public Quaternion plateRotation;
            public RubbleBody[] bodies;
            public FragmentPose[] fragments;
        }
        [Serializable] sealed class RubbleBody
        {
            public int[] members;
            public Vector3 position,centreOfMass;
            public Quaternion rotation;
            public float massKg,linearDamping,angularDamping;
        }
        [Serializable] sealed class FragmentPose
        {
            public int partId;
            public Vector3 position,scale;
            public Quaternion rotation;
        }
    }
}
