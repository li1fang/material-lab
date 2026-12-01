using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        bool verifyWalker, handoffPassed;

        [Serializable]
        sealed class HandoffReport
        {
            public bool passed, walked, jumpedAndFired, hitAndSpalled, landed, blockedByWall;
            public bool mounted, foreignColliderRejected, rotatedHit, replacementHullsOnLayer, clearRayThroughOpening;
            public int actorTicksIn50PhysicsSteps, rotatedWallColliders, shotCount, hitPiece = -1, receiverContacts, clearSamples;
            public bool receiverPieceReleased;
            public float capsuleHeight, capsuleRadius, skin, stepOffset, walkDistance, maxJump, blockedZ, initialChipVolume, shotOriginY;
            public string playerRevision = "04de91c84a3b2e94";
            public string wallAsset = "material-lab/concrete-wall/strand-interlocked-v1";
        }

        IEnumerator VerifyHandoff(string path)
        {
            StartAgain();
            var cap = walker.Capsule;
            var report = new HandoffReport
            {
                capsuleHeight = cap.height, capsuleRadius = cap.radius, skin = cap.skinWidth, stepOffset = cap.stepOffset
            };
            var spawn = new Vector3(-.68f, .04f, -2.40f);
            walker.Warp(spawn);
            verifyWalker = true;
            walker.Input(Vector2.up, false);
            int start = walker.Tick;
            for (int i = 0; i < 50; i++) yield return new WaitForFixedUpdate();
            report.actorTicksIn50PhysicsSteps = walker.Tick - start;
            report.blockedZ = walker.Foot.z;
            report.blockedByWall = report.blockedZ is > -.49f and < -.32f;

            walker.Warp(spawn);
            walker.Input(new Vector2(.48f, 0), false);
            start = walker.Tick;
            while (walker.Tick - start < 8) yield return new WaitForFixedUpdate();
            report.walkDistance = walker.Foot.x - spawn.x;
            report.walked = report.walkDistance is > .38f and < .44f;

            walker.Warp(spawn);
            var worldAim = new Vector3(-.66f, .95f, -.11f);
            walker.Input(new Vector2(.48f, 0), true);
            walker.Queue(new Ray(worldAim - Vector3.forward * 3, Vector3.forward), 2, 0);
            start = walker.Tick;
            while (walker.Tick == start) yield return new WaitForFixedUpdate();
            report.shotCount = record.Count;
            Vector3 takeoff = walker.Foot;
            if (record.Count == 1) report.shotOriginY = record[0].origin.y;
            report.jumpedAndFired = takeoff.y > .15f && takeoff.x > spawn.x + .025f && report.shotCount == 1 &&
                report.shotOriginY > .92f && record[0].power == 2;
            walker.Input(Vector2.zero, false);
            for (int i = 0; i < 55; i++)
            {
                yield return new WaitForFixedUpdate();
                report.maxJump = Mathf.Max(report.maxJump, walker.Foot.y);
            }
            report.landed = walker.Grounded && Mathf.Abs(walker.Foot.y) < .03f && report.maxJump is > .83f and < .94f;
            var contact = contacts.Find(c => c.piece >= 0 && c.shot == 1);
            if (contact != null)
            {
                report.hitPiece = contact.piece;
                report.initialChipVolume = contact.chipVolume;
            }
            report.hitAndSpalled = report.hitPiece >= 0 && report.initialChipVolume > 0;
            verifyWalker = false;

            // Repeat a real Unity contact using only the same API available to the importing scene.
            const int receiverLayer = 26;
            var sample = new GameObject("Receiver wall").AddComponent<ConcreteWallRuntime>();
            var rotation = Quaternion.Euler(0, 63, 0);
            var foot = new Vector3(5, 0, 2);
            sample.Initialize(foot, rotation, receiverLayer, shader);
            var root = sample.RenderRoot;
            report.rotatedWallColliders = root.GetComponentsInChildren<MeshCollider>().Count(c => c.gameObject.layer == receiverLayer);
            report.mounted = report.rotatedWallColliders == 180 && root.position == foot && Quaternion.Angle(root.rotation, rotation) < .01f;
            var ray = new Ray(root.TransformPoint(new Vector3(-.66f, .95f, -2)), root.forward);
            if (Physics.Raycast(ray, out var hit, 3, 1 << receiverLayer, QueryTriggerInteraction.Ignore))
            {
                report.foreignColliderRejected = !wallRuntime.TryImpact(hit, ray.direction, 2);
                report.rotatedHit = sample.TryImpact(hit, ray.direction, 2) && sample.Wall.Pieces.Any(p => p.ChipVolume > 0);
                report.replacementHullsOnLayer = sample.Targets.Count > 180 &&
                    sample.Targets.Keys.All(c => c.gameObject.layer == receiverLayer);
                var probes = new System.Collections.Generic.List<Ray>();
                for (int col = 0; col < 11; col++)
                for (int row = 0; row < 14; row++)
                {
                    var origin = root.TransformPoint(new Vector3(-.265f + col * .028f, .68f + row * .025f, -1));
                    if (Physics.SphereCast(origin, .025f, root.forward, out _, 1.25f, 1 << receiverLayer, QueryTriggerInteraction.Ignore))
                        probes.Add(new Ray(origin, root.forward));
                }
                int elapsed = 0;
                foreach (var shot in LoadStrandProofShots())
                {
                    while (elapsed < shot.tick)
                    {
                        yield return new WaitForFixedUpdate();
                        elapsed++;
                    }
                    var origin = root.TransformPoint(shot.origin);
                    var direction = root.TransformDirection(shot.direction);
                    bool solid = Physics.SphereCast(origin, .042f, direction, out var struck, 3f, 1 << receiverLayer, QueryTriggerInteraction.Ignore);
                    if (sample.TryImpactStrand(origin, direction, .042f, solid ? struck.distance : 3f, shot.power, out _) ||
                        (solid && sample.TryImpact(struck, direction, shot.power))) report.receiverContacts++;
                }
                for (int frame = 0; frame < 135; frame++) yield return new WaitForFixedUpdate();
                report.receiverPieceReleased = sample.Wall.Pieces[9].Group;
                report.clearSamples = probes.Count(p => !Physics.SphereCast(p.origin, .025f, p.direction,
                    out _, 1.25f, 1 << receiverLayer, QueryTriggerInteraction.Ignore));
                report.clearRayThroughOpening = report.receiverPieceReleased && report.clearSamples > 0;
            }
            Destroy(sample.gameObject);
            handoffPassed = report.passed = report.actorTicksIn50PhysicsSteps == 25 && cap.height == 1.12f &&
                cap.radius == .32f && cap.center == Vector3.up * .56f && cap.skinWidth == .02f && cap.stepOffset == .22f &&
                report.walked && report.blockedByWall && report.jumpedAndFired && report.hitAndSpalled && report.landed &&
                report.mounted && report.foreignColliderRejected && report.rotatedHit && report.replacementHullsOnLayer &&
                report.clearRayThroughOpening;
            File.WriteAllText(Path.Combine(path, "p-mode-wall-handoff.json"), JsonUtility.ToJson(report, true));
        }
    }
}
