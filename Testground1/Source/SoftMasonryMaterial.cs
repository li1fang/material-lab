using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        internal string BrickRuleSignature(){
            using var stream=new MemoryStream();
            using var writer=new BinaryWriter(stream);
            void Value(float f)=>writer.Write(Mathf.RoundToInt(f*100000));
            void Point(Vector3 v){Value(v.x);Value(v.y);Value(v.z);}
            Value(mortarScale);Value(brickScale);
            foreach(var p in Pieces){
                writer.Write(p.Id);Point(p.Rest);Point(p.Size);Value(p.Mass);Value(p.Foot);
                Point(p.BrickLocalBounds.center);Point(p.BrickLocalBounds.size);
                Value(p.Hull.contactOffset);Value(p.Hull.sharedMaterial.dynamicFriction);
                Value(p.Hull.sharedMaterial.staticFriction);Value(p.Hull.sharedMaterial.bounciness);
            }
            foreach(var j in joints){writer.Write(j.A.Id);writer.Write(j.B.Id);Point(j.At);Point(j.MortarNormal);Value(j.Concrete);}
            writer.Flush();using var hash=SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(stream.ToArray())).Replace("-","");
        }
    }

    // Captured from the manually accepted 20261129-063132-055 single S module.
    internal static class SoftMasonryMaterial
    {
        internal const string Id="material-lab/s-wall/seed27-r1";
        internal const int Seed=27;
        internal const string Geometry="0BB26511563EF3BC78F05C41B5E287E5E5519D0BBE00A79D857E3F6345F216DB";
        internal const string Rules="9508F38E2FA5392A922C96B39F7033865F9A9E7CF5F90138D5ED01B04FA37E09";
        internal const string HistoricalGeometry="5D9584424D3D7A996777210A49553D6EFA996AF5519DC2B484DE3B514282BDBA";
        internal static readonly bool HistoricalComparison=IsHistoricalComparison(Environment.GetCommandLineArgs());
        internal static string ExpectedGeometry=>HistoricalComparison?HistoricalGeometry:Geometry;
        static bool IsHistoricalComparison(string[] args)=>Array.IndexOf(args,"--original-s-cut")>=0&&
            Array.IndexOf(args,"--observation-ci")>=0&&Array.IndexOf(args,"--layer-contact")>=0&&
            Array.IndexOf(args,"--measure-brick-cuts")>=0;

        internal static void CheckSingleModule(ConcreteWallRuntime runtime)
        {
            string geometry=runtime.Wall.MasonrySignature();
            string rules=runtime.Wall.BrickRuleSignature();
            if(geometry!=ExpectedGeometry||rules!=Rules)
                throw new InvalidDataException($"{runtime.name}: expected S wall {ExpectedGeometry}/{Rules}, mounted {geometry}/{rules}");
            string id=HistoricalComparison?"historical-s-diagonal":Id;
            Debug.Log($"S_MATERIAL_MOUNT id={id} instance=[{runtime.name}] geometry={geometry} rules={rules} halves={runtime.Wall.Pieces.Count} shapes={runtime.Targets.Count}");
        }
    }
}
