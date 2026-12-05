using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;

namespace PolarityBrawl.Tests.Absorption
{
    /// <summary>One fixed-step observation row. Evidence only; never feeds gameplay decisions.</summary>
    public struct AbsorptionTrajectorySample
    {
        public float Time;
        public int FixedStep;
        public int Frame;
        public string StableId;
        public int Generation;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 LinearVelocity;
        public Vector3 AngularVelocity;
        public Vector3 CentreOfMassWorld;
        public string SupportState;
        public CaptureLifecycleState CaptureState;
        public float VisibleMinY;
        public float VisibleMaxY;
        public Vector3 AperturePosition;
        public float SolidRadius;
        public float CaptureRadius;
        public int ScoreHalfUnits;
        public int ScoreEventCount;
        public bool Pooled;
        public bool Active;

        public const string CsvHeader =
            "time,fixedStep,frame,stableId,generation,posX,posY,posZ,rotX,rotY,rotZ,rotW," +
            "velX,velY,velZ,angVelX,angVelY,angVelZ,comX,comY,comZ,supportState,captureState," +
            "visibleMinY,visibleMaxY,apertureX,apertureY,apertureZ,solidRadius,captureRadius," +
            "scoreHalfUnits,scoreEvents,pooled,active";

        public string ToCsvRow()
        {
            var c = CultureInfo.InvariantCulture;
            var b = new StringBuilder(320);
            void N(float v) { b.Append(v.ToString("R", c)); b.Append(','); }
            void I(int v) { b.Append(v.ToString(c)); b.Append(','); }
            N(Time); I(FixedStep); I(Frame);
            b.Append(StableId ?? string.Empty); b.Append(','); I(Generation);
            N(Position.x); N(Position.y); N(Position.z);
            N(Rotation.x); N(Rotation.y); N(Rotation.z); N(Rotation.w);
            N(LinearVelocity.x); N(LinearVelocity.y); N(LinearVelocity.z);
            N(AngularVelocity.x); N(AngularVelocity.y); N(AngularVelocity.z);
            N(CentreOfMassWorld.x); N(CentreOfMassWorld.y); N(CentreOfMassWorld.z);
            b.Append(SupportState ?? string.Empty); b.Append(',');
            b.Append(CaptureState.ToString()); b.Append(',');
            N(VisibleMinY); N(VisibleMaxY);
            N(AperturePosition.x); N(AperturePosition.y); N(AperturePosition.z);
            N(SolidRadius); N(CaptureRadius);
            I(ScoreHalfUnits); I(ScoreEventCount);
            b.Append(Pooled ? '1' : '0'); b.Append(',');
            b.Append(Active ? '1' : '0');
            return b.ToString();
        }
    }

    /// <summary>Records fixed-step trajectory rows for one observed body.</summary>
    public sealed class AbsorptionTrajectoryRecorder
    {
        private readonly List<AbsorptionTrajectorySample> samples = new List<AbsorptionTrajectorySample>(512);
        private int fixedStep;

        public IReadOnlyList<AbsorptionTrajectorySample> Samples => samples;
        public int Count => samples.Count;

        /// <summary>Sample the body/session at the current fixed step. Call once per WaitForFixedUpdate.</summary>
        public void Observe(RuntimeCollectibleBody body, PolarityArenaSession session,
            Bounds visibleBounds, float solidRadius, string supportState)
        {
            var active = body.gameObject.activeInHierarchy;
            var velocity = active ? body.Body.linearVelocity : Vector3.zero;
            var sample = new AbsorptionTrajectorySample
            {
                Time = Time.fixedTime,
                FixedStep = fixedStep++,
                Frame = Time.frameCount,
                StableId = body.StableInstanceId,
                Generation = body.Generation,
                Position = body.Body.position,
                Rotation = body.Body.rotation,
                LinearVelocity = velocity,
                AngularVelocity = active ? body.Body.angularVelocity : Vector3.zero,
                CentreOfMassWorld = active ? body.Body.worldCenterOfMass : body.Body.position,
                SupportState = supportState ?? string.Empty,
                CaptureState = body.State,
                VisibleMinY = active ? visibleBounds.min.y : float.NaN,
                VisibleMaxY = active ? visibleBounds.max.y : float.NaN,
                AperturePosition = session.AperturePosition,
                SolidRadius = solidRadius,
                CaptureRadius = session.VisibleOpeningDiameter * 0.5f,
                ScoreHalfUnits = session.ScoreHalfUnits,
                ScoreEventCount = session.ScoreEventCount,
                Pooled = body.State == CaptureLifecycleState.Pooled,
                Active = active
            };
            samples.Add(sample);
        }

        public List<string> ToCsvLines()
        {
            var rows = new List<string>(samples.Count + 1) { AbsorptionTrajectorySample.CsvHeader };
            foreach (var sample in samples) rows.Add(sample.ToCsvRow());
            return rows;
        }
    }
}
