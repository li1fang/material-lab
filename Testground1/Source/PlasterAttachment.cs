using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        sealed class SkinTile
        {
            public Transform mesh;
            public Specimen.Piece[] supports;
            public Vector3[] reference;
            public Vector3 initial, fallVelocity, outward = Vector3.back;
            public int release = -1;
            public bool externalAttachment;
            public void Step(int tick)
            {
                if (!mesh.gameObject.activeSelf) return;
                if (release < 0 && externalAttachment) return;
                if (release < 0) {
                    Vector3 sum = Vector3.zero;
                    for (int i = 0; i < supports.Length; i++) {
                        var p = supports[i];
                        Vector3 delta = p.T.position - reference[i];
                        if (!p.T.gameObject.activeInHierarchy || p.Hits > 0 || p.ChipVolume > 0 || delta.sqrMagnitude > .025f * .025f) {
                            release = tick;
                            fallVelocity = outward * .4f;
                            return;
                        }
                        sum += delta;
                    }
                    var target = initial + sum / supports.Length;
                    if ((target-mesh.position).sqrMagnitude>1e-12f) mesh.position=target;
                } else {
                    fallVelocity += Physics.gravity * Time.fixedDeltaTime;
                    mesh.position += fallVelocity * Time.fixedDeltaTime;
                    if (mesh.position.y < .025f) mesh.gameObject.SetActive(false);
                }
            }
        }
    }
}

