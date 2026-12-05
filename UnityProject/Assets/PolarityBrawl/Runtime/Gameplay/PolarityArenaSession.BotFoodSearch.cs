using System.Collections.Generic;
using System.Diagnostics;
using PolarityBrawl.Core;
using Unity.Profiling;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    // Shared by all bots, including empty searches and recovery. The clock is a
    // cooperative guard: a single geometry query cannot be interrupted halfway.
    internal sealed class BotFoodSearchBudget
    {
        internal const int ItemsPerFrame = 512;
        internal const int ItemsPerVisit = 64;
        private int frame = -1;
        private long deadline;
        public int Used { get; private set; }

        public bool BeginFrame(int currentFrame)
        {
            if (frame == currentFrame) return false;
            frame = currentFrame;
            Used = 0;
            deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 1000;
            return true;
        }

        public bool Available => Used < ItemsPerFrame && Stopwatch.GetTimestamp() < deadline;
        public bool TrySpend()
        {
            if (!Available) return false;
            Used++;
            return true;
        }
    }

    public sealed partial class PolarityArenaSession
    {
        private static readonly ProfilerMarker BotFoodSearchMarker = new("PB.Bots.FoodSearch");

        internal sealed class BotFoodQuery
        {
            internal Vector3 Position;
            internal float Opening;
            internal RuntimeCollectibleBody Excluded;
            internal RuntimeCollectibleBody Best;
            internal float BestDistance;
            internal int X, Z, MinZ, MaxX, MaxZ, BodyIndex, RosterIndex;
            internal List<RuntimeCollectibleBody> Cell;
            internal bool Fallback, Validate;
            public bool Pending { get; private set; }
            public RuntimeCollectibleBody Result { get; internal set; }

            public void Begin(Vector3 position, float diameter, RuntimeCollectibleBody excluded)
            {
                Position = position;
                Opening = diameter * ApertureVisualContract.OuterRadius * 2 / GrowthCurve.BaseDiameter;
                Excluded = excluded;
                Best = Result = null;
                BestDistance = 64f;
                X = Mathf.FloorToInt((position.x - 8f) / CollectibleSpatialCellSize);
                MaxX = Mathf.FloorToInt((position.x + 8f) / CollectibleSpatialCellSize);
                Z = MinZ = Mathf.FloorToInt((position.z - 8f) / CollectibleSpatialCellSize);
                MaxZ = Mathf.FloorToInt((position.z + 8f) / CollectibleSpatialCellSize);
                BodyIndex = RosterIndex = 0;
                Cell = null;
                Fallback = Validate = false;
                Pending = true;
            }

            public void Cancel()
            {
                Pending = false;
                Cell = null;
                Best = Result = Excluded = null;
            }

            internal void Complete(RuntimeCollectibleBody result)
            {
                Cancel();
                Result = result;
            }
        }

        internal static bool IsAvailableBotFood(RuntimeCollectibleBody body) => body != null &&
            body.gameObject.activeSelf && !body.IsTransportCarried && !body.IsRevealInProgress &&
            body.State == CaptureLifecycleState.Grounded;

        internal void AdvanceBotFoodQuery(BotFoodQuery query, BotFoodSearchBudget budget, float currentDiameter)
        {
            using var sample = BotFoodSearchMarker.Auto();
            for (var work = 0; work < BotFoodSearchBudget.ItemsPerVisit && query.Pending; work++)
            {
                if (!budget.TrySpend()) break;
                if (query.Validate)
                {
                    var opening = currentDiameter * ApertureVisualContract.OuterRadius * 2 / GrowthCurve.BaseDiameter;
                    query.Complete(IsAvailableBotFood(query.Best) && query.Best != query.Excluded &&
                        query.Best.IsCaptureEligible(opening) ? query.Best : null);
                }
                else if (query.Fallback)
                {
                    if (query.RosterIndex < collectibleBodies.Count)
                        ConsiderBotFood(query, collectibleBodies[query.RosterIndex++]);
                    if (query.RosterIndex >= collectibleBodies.Count) query.Validate = true;
                }
                else if (query.Cell != null && query.BodyIndex < query.Cell.Count)
                {
                    // Lists may change between frames; do not retain enumerators or
                    // restart the roster when a moving actor changes spatial cells.
                    ConsiderBotFood(query, query.Cell[query.BodyIndex++]);
                }
                else if (query.X <= query.MaxX)
                {
                    groundedBodiesByCell.TryGetValue(new SpatialCell(query.X, query.Z), out query.Cell);
                    query.BodyIndex = 0;
                    if (++query.Z > query.MaxZ) { query.Z = query.MinZ; query.X++; }
                }
                else if (query.Best != null)
                    query.Validate = true;
                else
                {
                    query.Fallback = true;
                    query.BestDistance = float.MaxValue;
                }
            }
        }

        private static void ConsiderBotFood(BotFoodQuery query, RuntimeCollectibleBody body)
        {
            if (body == query.Excluded || !IsAvailableBotFood(body)) return;
            var delta = body.Body.position - query.Position;
            delta.y = 0;
            var distance = delta.sqrMagnitude;
            if (distance >= query.BestDistance || !body.IsCaptureEligible(query.Opening)) return;
            query.Best = body;
            query.BestDistance = distance;
        }
    }
}
