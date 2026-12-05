#!/usr/bin/env python3
"""Run scoped, real Unity mutants serially; preserve exact source bytes on exit.

Requires Unity Editor only. Never builds a Player or changes build target.
Use --only ID for a retest. Results distinguish assertion kills from invalid runs.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "UnityProject/Assets/PolarityBrawl"
SUITE = "PolarityBrawl.Tests.PlayMode.HolePhysicsRecoveryPlayModeTests."
FALL = "CrateKeepsFallingAfterHoleLeavesAndResetRestoresCollisions"
PERSON = "PersonFallsWithoutTurboAndVehicleStillRequiresTurbo"
MUTANTS = [
    ("M01-suction", "Runtime/Gameplay/PolarityArenaSession.cs",
     "// No force is applied to a supported neighbour.",
     "collectibleBody.Body.AddForce(new Vector3(aperturePosition.x - bodyPosition.x, 0f, aperturePosition.z - bodyPosition.z) * 12f, ForceMode.Acceleration);\n                // No force is applied to a supported neighbour.", "AdjacentAndPartlySupportedCrateIsNotPulled"),
    ("M02-restored-floor", "Runtime/Gameplay/ApertureContactModifier.cs",
     "if (Array.BinarySearch(releasedCaptureSnapshot, collectibleColliderId) >= 0)",
     "if (false && Array.BinarySearch(releasedCaptureSnapshot, collectibleColliderId) >= 0)", FALL),
    ("M03-committed-collisions", "Runtime/Gameplay/RuntimeCollectibleBody.cs",
     "body.detectCollisions = false;", "body.detectCollisions = true;", FALL),
    ("M04-reset-collisions", "Runtime/Gameplay/RuntimeCollectibleBody.cs",
     "body.detectCollisions = authoredDetectCollisions;", "body.detectCollisions = false;", FALL),
    ("M05-person-turbo", "Runtime/LivingTraffic/LivingTrafficAgent.cs",
     "return (role == LivingTrafficRole.Person || turboActive) &&", "return turboActive &&", PERSON),
    ("M06-vehicle-no-turbo", "Runtime/LivingTraffic/LivingTrafficAgent.cs",
     "return (role == LivingTrafficRole.Person || turboActive) &&", "return true &&", PERSON),
    ("M07-size-gate", "Runtime/Gameplay/RuntimeCollectibleBody.cs",
     "RequiredCaptureDiameter <= captureDiameter * CaptureFitClearanceRatio;", "true;", "OversizedPersonKeepsSupport"),
    ("M08-no-retreat", "Runtime/LivingTraffic/LivingTrafficCoordinator.cs",
     "TryBeginPersonRetreat(agent, index, now, boundary)) continue;",
     "false && TryBeginPersonRetreat(agent, index, now, boundary)) continue;", "PersonExitsNarrowBoxPocket"),
    ("M09-no-district-return", "Runtime/LivingTraffic/LivingTrafficCoordinator.cs",
     "if (personReturningToDistrict[index])", "if (false && personReturningToDistrict[index])", "DistantCruisingPersonReturnsToTheirDistrict"),
    ("M10-hidden-bottom", "Art/Project/DowntownExpansion/Materials/CitySurround.mat",
     "m_Shader: {fileID: 4800000, guid: 1487e3aae1d8248309a4eb508536595c, type: 3}",
     "m_Shader: {fileID: 4800000, guid: 933532a4fcc9baf4fa0491de14d08ed7, type: 3}", "CavityGameCameraEvidence"),
    ("M11-black-wall", "Shaders/PB_ApertureCavityWall.shader",
     "half depthShade = height * height;", "half depthShade = 0;", "CavityGameCameraEvidence"),
    ("M12-no-waypoint-progress", "Runtime/LivingTraffic/LivingTrafficCoordinator.cs",
     "retreat.NextWaypoint++;", "retreat.NextWaypoint = 0;", "PersonClearsRightAngleCorridorWithoutCuttingCorner"),
    ("M13-unreachable-arrival", "Runtime/LivingTraffic/LivingTrafficCoordinator.cs",
     "var arrived = remaining <= 0.06f;", "var arrived = remaining <= 0.001f;", "PersonExitsNarrowBoxPocket"),
    ("M16-no-arrival-transition", "Runtime/LivingTraffic/LivingTrafficCoordinator.cs",
     "var arrived = remaining <= 0.06f;", "var arrived = false;", "PersonExitsNarrowBoxPocket"),
    ("M17-cut-recovery-corner", "Runtime/LivingTraffic/LivingTrafficCoordinator.cs",
     "if (nextEdge.sqrMagnitude > .0001f &&", "if (false && nextEdge.sqrMagnitude > .0001f &&", "PersonClearsRightAngleCorridorWithoutCuttingCorner"),
    ("M14-corner-false-block", "Runtime/LivingTraffic/LivingTrafficCoordinator.cs",
     "PersonYawHasRefinedSeparation(current, currentPadded, obstacle, pivot, step,\n                        box != null, 10)",
     "PersonYawHasSeparation(current, currentPadded, obstacle, pivot, step, box != null)", "ASeparatingCornerTurnRemainsAvailable"),
    ("M15-neighbor-full-turn", "Runtime/LivingTraffic/LivingTrafficCoordinator.cs",
     "var peerYaw = other.PersonProbeYaw(other.MotorForward, peerHeading);",
     "var peerYaw = 360f;", "ASeparateNeighborPivotLeavesARealExitAvailable"),
    ("M18-no-down-clearance", "Runtime/LivingTraffic/LivingTrafficPersonReaction.cs",
     "if (!HasStableDownSupport || HasVehicleSupport || support == null || support.attachedRigidbody != null) return;",
     "if (true || !HasStableDownSupport || HasVehicleSupport || support == null || support.attachedRigidbody != null) return;",
     "DownPersonMovesOutFromBesideWallAndGetsUp"),
    ("M19-pause-keeps-clearance", "Runtime/LivingTraffic/LivingTrafficAgent.cs",
     "personReaction?.RevokeDownClearance();", "// Mutant retains the paused clearance target.",
     "PausingDownClearanceRevokesTheOldTarget"),
    ("M20-no-getup-settling-room", "Runtime/LivingTraffic/LivingTrafficPersonReaction.cs",
     "var planarReserve = .25f;", "var planarReserve = 0f;",
     "DownPersonReservesRoomForPhysicalGetUpBesideACorner"),
    ("M21-coarse-down-directions", "Runtime/LivingTraffic/LivingTrafficPersonReaction.cs",
     "const int directionCount = 32;", "const int directionCount = 8;",
     "DownPersonFindsTheObliqueExitBetweenTwoSolids"),
]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--unity", required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--only", action="append")
    args = parser.parse_args()
    args.output = args.output.resolve()
    args.output.mkdir(parents=True, exist_ok=True)
    selected = [m for m in MUTANTS if not args.only or m[0] in args.only]
    if not selected:
        parser.error("No selected mutant")
    results = []
    for mid, relative, before, after, test in selected:
        path = ASSETS / relative
        original = path.read_bytes()
        text = original.decode()
        if text.count(before) != 1:
            raise RuntimeError(f"{mid}: expected exactly one mutation anchor")
        xml = args.output / f"{mid}.xml"
        log = args.output / f"{mid}.log"
        if xml.exists() or log.exists():
            raise RuntimeError(f"{mid}: output already exists; choose a new run directory")
        row = {"id": mid, "file": relative, "test": SUITE + test,
               "source_sha256": hashlib.sha256(original).hexdigest(),
               "test_sha256": hashlib.sha256((ASSETS / "Tests/PlayMode/HolePhysicsRecoveryPlayModeTests.cs").read_bytes()).hexdigest()}
        try:
            changed = text.replace(before, after).encode()
            path.write_bytes(changed)
            row["mutant_sha256"] = hashlib.sha256(changed).hexdigest()
            command = [args.unity, "-batchmode", "--burst-force-sync-compilation", "-projectPath", str(ROOT / "UnityProject"),
                       "-runTests", "-testPlatform", "PlayMode", "-testFilter", SUITE + test,
                       "-testResults", str(xml), "-logFile", str(log)]
            evidence_env = dict(os.environ, PB_HOLE_TEST_EVIDENCE=str(args.output / mid))
            run = subprocess.run(command, cwd=ROOT, timeout=240, capture_output=True, text=True, env=evidence_env)
            row["exit_code"] = run.returncode
            cases = list(ET.parse(xml).iter("test-case")) if xml.exists() else []
            matching = [c for c in cases if c.get("fullname") == SUITE + test]
            row["cases"] = [{"name": c.get("fullname"), "result": c.get("result"),
                             "failure": c.findtext("failure/message")} for c in cases]
            if len(matching) != 1:
                row["status"] = "INVALID"
            elif matching[0].get("result") == "Passed":
                row["status"] = "SURVIVED"
            elif matching[0].get("result") == "Failed" and matching[0].get("label") not in ("Error", "Invalid"):
                row["status"] = "KILLED"
            else:
                row["status"] = "INVALID"
        except subprocess.TimeoutExpired:
            row["status"] = "INVALID"
            row["reason"] = "Unity timeout"
        finally:
            # Do not overwrite an unexpected concurrent edit, even during cleanup.
            allowed = (original, changed)
            if mid == "M10-hidden-bottom":
                # URP serializes its motion-vector pass when the stock Lit shader imports.
                allowed += (changed.replace(b"disabledShaderPasses: []", b"disabledShaderPasses:\n  - MOTIONVECTORS"),)
            if path.read_bytes() not in allowed:
                backup = args.output / f"{mid}.original"
                backup.write_bytes(original)
                raise RuntimeError(f"Concurrent edit in {path}; original preserved at {backup}")
            path.write_bytes(original)
            row["restored_sha256"] = hashlib.sha256(path.read_bytes()).hexdigest()
            assert row["restored_sha256"] == row["source_sha256"]
        results.append(row)
        (args.output / "results.json").write_text(json.dumps(results, indent=2) + "\n")
        print(mid, row["status"], flush=True)


if __name__ == "__main__":
    main()
