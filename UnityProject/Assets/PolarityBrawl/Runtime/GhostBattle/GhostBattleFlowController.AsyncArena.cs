using Unity.Profiling;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PolarityBrawl.Core;
using PolarityBrawl.Core.GhostBattle;
using PolarityBrawl.Core.Match;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PolarityBrawl.Runtime.GhostBattle
{
    public sealed partial class GhostBattleFlowController
    {
        public const int ArenaParticipantLimit = 30;
        private readonly List<ArenaOpponent> arenaOpponents = new List<ArenaOpponent>(29);
        private bool asyncArenaActive;
        private bool asyncUploadSucceeded;
        private Task<GhostSessionOperationResult> arenaInit;
        private int arenaLifeSequence;
        private int nextFoodSearchSlot;
        private readonly BotFoodSearchBudget foodSearchBudget = new();
        public int BotFoodSearchWorkLastFrame => foodSearchBudget.Used;
        public bool AsyncArenaActive => asyncArenaActive;
        public bool RecordingUploaded => asyncUploadSucceeded;
        public int RecordedOpponentCount { get; private set; }
        public int BotOpponentCount => arenaOpponents.Count - RecordedOpponentCount;

        private sealed class ArenaOpponent
        {
            public GhostReplayActor Actor;
            public GhostReplayTrack Track;
            public Vector3 Position;
            public RuntimeCollectibleBody Target;
            public float Diameter;
            public float BornAt;
            public float DeadAt = -1;
            public float NextTargetAt;
            public bool Turbo;
            public int Score;
            public int Kills;
            public readonly ArenaBotBrain Brain = new ArenaBotBrain();
            public RuntimeCollectibleBody AvoidTarget;
            public readonly PolarityArenaSession.BotFoodQuery FoodQuery = new();
            public bool Alive => DeadAt < 0;
        }

        private void ClearAsyncArena()
        {
            asyncArenaActive = false;
            arenaOpponents.Clear();
            nextFoodSearchSlot = 0;
            RecordedOpponentCount = 0;
            arenaInit = null;
            bridge?.CancelSession();
        }

        private void StartAsyncArena()
        {
            if (loading || matchRunning || finishing) return;
            if (arenaBotTuning == null) arenaBotTuning = Resources.Load<ArenaBotTuning>("ArenaBotTuning");
            if (arenaBotTuning == null) throw new InvalidOperationException("Saved arena bot tuning is missing.");
            AbandonActiveRun();
            var generation = ++flowGeneration;
            ClearAsyncArena();
            ClearGhostActors();
            ResetArenaAwareness();
            asyncArenaActive = true;
            asyncUploadSucceeded = false;
            lastBridgeMessage = string.Empty;
            initUsedFallback = true;
            loading = false;
            finishing = false;
            resultSaving = false;
            mode = GhostBattleMode.GhostBattle;
            pendingCommits.Clear();
            localSampler = new GhostRecordingSampler(samplesPerSecond,
                Mathf.CeilToInt(matchDurationSeconds * samplesPerSecond) + 4);
            InvalidateMatchUi();
            ghostResultPanel.SetActive(false);
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            timerPanel.SetActive(false);
            session.enabled = true;
            hud.SetGameplayHudSuppressed(false);
            session.RestartSession();
            // The stronger-start reward applies to Solo runs only; a ghost run never consumes it.
            if (!TryResolveCompletionTarget(out var targetHalfUnits))
            {
                asyncArenaActive = false;
                session.enabled = false;
                return;
            }
            // The arena envelope is owner-locked at exactly 90 s: the serialized field only sizes
            // buffers and must match the domain constant, otherwise the run fails closed.
            if (matchDurationSeconds != MatchRules.AsyncArenaDurationSeconds)
            {
                Debug.LogError($"PB async arena duration must be exactly {MatchRules.AsyncArenaDurationSeconds}s; found {matchDurationSeconds}.", this);
                asyncArenaActive = false;
                session.enabled = false;
                return;
            }
            matchClockFrozenForValidation = false;
            matchRun = new MatchRun(MatchRules.ForAsyncArena(targetHalfUnits),
                new MatchRunId(generation));
            matchRun.TryStart();
            matchRunning = true;
            for (var i = 0; i < ArenaParticipantLimit - 1; i++) AddBot(i);
            DrainMatchEvents();
            CaptureLocalState();
            UpdateMatchUi();
            try
            {
                arenaInit = bridge.Init(new GhostSessionInitOptions
                {
                    OpponentCount = GhostSessionBridge.MaximumOpponentCount,
                    EventBased = false,
                    MaxOpponentTurnTimeMs = 0,
                    MetaJson = ArenaReplayPayload.SelectionMeta(ArenaReplayPayload.MapKey(gameObject.scene.path))
                });
            }
            catch (Exception exception) { lastBridgeMessage = exception.Message; return; }
            LoadArenaRecordings(generation, arenaInit);
        }

        private async void LoadArenaRecordings(int generation, Task<GhostSessionOperationResult> request)
        {
            try
            {
                var result = await request;
                if (this == null || generation != flowGeneration || !matchRunning) return;
                if (!result.Success || result.IsFallback || result.Provider != "yandex") return;
                InstallArenaRecordings(result.Opponents);
                initUsedFallback = RecordedOpponentCount == 0;
                InvalidateMatchUi();
            }
            catch (Exception exception)
            { if (this != null && generation == flowGeneration) lastBridgeMessage = exception.Message; }
        }

        private void InstallArenaRecordings(GhostSessionOpponent[] opponents)
        {
            if (opponents == null) return;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var destination = 0;
            foreach (var opponent in opponents)
            {
                if (RecordedOpponentCount >= GhostSessionBridge.MaximumOpponentCount || opponent == null ||
                    string.IsNullOrWhiteSpace(opponent.Id) || !ids.Add(opponent.Id)) continue;
                GhostRecording recording = null;
                foreach (var entry in opponent.Timeline)
                    if (entry != null && ArenaReplayPayload.TryDecode(entry.PayloadJson,
                        ArenaReplayPayload.MapKey(gameObject.scene.path), matchDurationSeconds, out recording)) break;
                if (recording == null || !RecordingFitsArena(recording)) continue;
                while (destination < arenaOpponents.Count &&
                       session.HasOpponentCaptures(arenaOpponents[destination].Actor.Id)) destination++;
                if (destination >= arenaOpponents.Count) break;
                var old = arenaOpponents[destination];
                hudOpponentNames.Remove(old.Actor.Id);
                matchRun?.MarkParticipantLifeEnded(destination + 1);
                var id = "recording-" + opponent.Id + "-" + ++arenaLifeSequence;
                var item = CreateOpponent(destination, id, new GhostReplayTrack(id, recording), old.Actor);
                old.Actor.Dispose();
                arenaOpponents[destination] = item;
                actors[destination] = item.Actor;
                var name = string.IsNullOrWhiteSpace(opponent.Player.Name) ? "PLAYER" : opponent.Player.Name;
                hudOpponentNames[id] = name;
                matchRun?.RegisterParticipantLife(destination + 1, id);
                RecordedOpponentCount++;
                destination++;
            }
        }

        private bool RecordingFitsArena(GhostRecording recording)
        {
            foreach (var sample in recording.Samples)
                if (!session.IsArenaPosition(new Vector2(sample.X, sample.Z))) return false;
            return true;
        }

        private static readonly ProfilerMarker PerformanceMarker = new("PB.Bots.CreateOpponent");
        private static readonly ProfilerMarker RespawnMarker = new("PB.Bots.Respawn");

        private ArenaOpponent CreateOpponent(int slot, string id, GhostReplayTrack track,
            GhostReplayActor reusable = null)
        {
            using var sample = PerformanceMarker.Auto();
            var baseDiameter = GrowthCurve.DiameterForLevel(1, session.GrowthProfile);
            var position = track == null ? session.BotSpawn(slot, baseDiameter) :
                new Vector3(track.Recording.Samples[0].X, session.AperturePosition.y, track.Recording.Samples[0].Z);
            // The visual carrier retains its existing presentation contract; the old replay AI is never ticked.
            var carrierTrack = track ?? new GhostReplayTrack(id, new GhostRecording(new[]
            { new GhostSample(0, position.x, position.z, baseDiameter, 0, false) }));
            var item = new ArenaOpponent
            {
                Actor = new GhostReplayActor(id, slot + 1, 0, carrierTrack, ghostActorContainer,
                    session.ApertureVisualRoot, GhostColor(slot), session.AperturePosition.y, session.GrowthProfile,
                    reusable),
                Track = track, Position = position, Diameter = baseDiameter, BornAt = matchElapsedSeconds
            };
            item.Actor.ApplyArenaFrame(position, baseDiameter, 0, false, true, true, 0);
            return item;
        }

        private void AddBot(int slot, GhostReplayActor reusable = null)
        {
            var id = "bot-" + slot + "-" + ++arenaLifeSequence;
            var bot = CreateOpponent(slot, id, null, reusable);
            reusable?.Dispose();
            hudOpponentNames[id] = "BOT-" + (slot + 1).ToString("00");
            matchRun?.RegisterParticipantLife(slot + 1, id);
            if (slot == arenaOpponents.Count) { arenaOpponents.Add(bot); actors.Add(bot.Actor); }
            else { arenaOpponents[slot] = bot; actors[slot] = bot.Actor; }
        }

        private void TickAsyncArena(float deltaTime)
        {
            ServiceBotFoodSearches();
            CopyArenaParticipants(botParticipants);
            for (var i = 0; i < arenaOpponents.Count; i++)
            {
                var item = arenaOpponents[i];
                if (!item.Alive)
                {
                    if (matchElapsedSeconds >= item.DeadAt + respawnDelaySeconds && !session.HasOpponentCaptures(item.Actor.Id))
                    {
                        using var respawnSample = RespawnMarker.Auto();
                        if (item.Track != null) RecordedOpponentCount--;
                        hudOpponentNames.Remove(item.Actor.Id);
                        AddBot(i, item.Actor);
                    }
                    continue;
                }
                if (item.Track != null)
                {
                    var time = matchElapsedSeconds - item.BornAt;
                    var frame = item.Track.Evaluate(time);
                    if (frame.IsFinished) { RetireOpponent(item); continue; }
                    item.Position = session.ClampOpponentPosition(new Vector3(frame.X, item.Position.y, frame.Z), item.Diameter);
                    item.Turbo = frame.Turbo;
                }
                else
                {
                    var capturing = session.HasOpponentCaptures(item.Actor.Id);
                    var hasFood = item.Target != null && item.Target.State != CaptureLifecycleState.Pooled &&
                        item.Target.State != CaptureLifecycleState.CaptureCommitted;
                    var target = hasFood ? item.Target.Body.position : item.Position;
                    if (arenaBotTuning != null)
                    {
                        target = item.Brain.Tick(matchElapsedSeconds, deltaTime, botParticipants[i+1],
                            botParticipants, arenaBotTuning, requiredDiameterAdvantage, target, hasFood, capturing);
                        item.Turbo = item.Brain.Boosting;
                        if (item.Brain.ResetFoodTarget)
                        { item.AvoidTarget=item.Target; item.Target=null; item.NextTargetAt=0; item.FoodQuery.Cancel(); }
                    }
                    else item.Turbo=false;
                    target.y=item.Position.y;
                    item.Position=session.ClampOpponentPosition(Vector3.MoveTowards(item.Position,target,
                        session.BaseSpeedMetresPerSecond*(item.Turbo?TurboReserve.SpeedMultiplier:1)*deltaTime),item.Diameter);
                }
                var desired = GrowthCurve.DiameterForLevel(GrowthCurve.LevelFor(item.Score, session.GrowthProfile), session.GrowthProfile);
                item.Diameter = Mathf.MoveTowards(item.Diameter, desired,
                    Mathf.Max(.01f, Mathf.Abs(desired - item.Diameter)) / GrowthCurve.TweenDuration * deltaTime);
                PresentOpponent(item, deltaTime);
            }
            ResolveArenaContacts();
        }

        private void ServiceBotFoodSearches()
        {
            if (!foodSearchBudget.BeginFrame(Time.frameCount)) return;
            for (var visited = 0; visited < arenaOpponents.Count && foodSearchBudget.Available; visited++)
            {
                var slot = nextFoodSearchSlot;
                nextFoodSearchSlot = (slot + 1) % arenaOpponents.Count;
                var item = arenaOpponents[slot];
                if (!item.Alive || item.Track != null || session.HasOpponentCaptures(item.Actor.Id)) continue;
                if (item.Target != null && !PolarityArenaSession.IsAvailableBotFood(item.Target))
                {
                    item.Target = null;
                    item.NextTargetAt = 0;
                }
                if (!item.FoodQuery.Pending)
                {
                    if (matchElapsedSeconds < item.NextTargetAt) continue;
                    item.FoodQuery.Begin(item.Position, item.Diameter, item.AvoidTarget);
                }
                session.AdvanceBotFoodQuery(item.FoodQuery, foodSearchBudget, item.Diameter);
                if (item.FoodQuery.Pending) continue;
                item.Target = item.FoodQuery.Result;
                item.NextTargetAt = matchElapsedSeconds + .75f + slot * .013f;
            }
        }

        private void PresentOpponent(ArenaOpponent item, float deltaTime) => item.Actor.ApplyArenaFrame(
            item.Position, item.Diameter, item.Score, item.Turbo, item.Alive,
            matchElapsedSeconds < item.BornAt + respawnProtectionSeconds, deltaTime);

        private void RetireOpponent(ArenaOpponent item)
        {
            item.DeadAt = matchElapsedSeconds;
            matchRun?.MarkParticipantLifeEnded(arenaOpponents.IndexOf(item) + 1);
            PresentOpponent(item, 0);
        }

        private void ResolveArenaContacts()
        {
            for (var i=0;i<arenaOpponents.Count;i++)
            {
                var item=arenaOpponents[i];
                if (matchRun==null || !matchRun.IsLocalContactEligible || !item.Alive ||
                    matchElapsedSeconds < item.BornAt + respawnProtectionSeconds) continue;
                var outcome = GhostBattleRules.ResolveContact(CentreDistance(session.AperturePosition,item.Position),
                    session.VisualDiameter,item.Diameter,requiredDiameterAdvantage);
                if(outcome==GhostContactOutcome.PlayerDefeatsGhost) CommitArenaDefeat(0,i+1);
                else if(outcome==GhostContactOutcome.GhostDefeatsPlayer) CommitArenaDefeat(i+1,0);
            }
            for(var i=0;i<arenaOpponents.Count;i++)
            for(var j=i+1;j<arenaOpponents.Count;j++)
            {
                var a=arenaOpponents[i];var b=arenaOpponents[j];
                if(!a.Alive||!b.Alive||matchElapsedSeconds<a.BornAt+respawnProtectionSeconds||
                    matchElapsedSeconds<b.BornAt+respawnProtectionSeconds)continue;
                var outcome=GhostBattleRules.ResolveContact(CentreDistance(a.Position,b.Position),a.Diameter,b.Diameter,requiredDiameterAdvantage);
                if(outcome==GhostContactOutcome.PlayerDefeatsGhost)CommitArenaDefeat(i+1,j+1);
                else if(outcome==GhostContactOutcome.GhostDefeatsPlayer)CommitArenaDefeat(j+1,i+1);
            }
        }

        public void CopyArenaApertures(List<ArenaCaptureSource> destination)
        {
            if (!asyncArenaActive || !matchRunning) return;
            var runValue = matchRun != null ? matchRun.RunId.Value : 0L;
            for (var i = 0; i < arenaOpponents.Count; i++)
            {
                var item = arenaOpponents[i];
                // Opponent life id == actor id (registered under it in the life registry).
                if (item.Alive) destination.Add(new ArenaCaptureSource(item.Actor.Id, i + 1,
                    item.Actor.Id, runValue, item.Position, item.Diameter, item.Turbo, true));
            }
        }

        public bool TryCreditArenaCapture(string id, int value)
        {
            foreach (var item in arenaOpponents)
            {
                if (item.Actor.Id != id) continue;
                // A pending physical capture may finish after its owner has been defeated.
                if (!item.Alive) return false;
                item.Score = checked(item.Score + value);
                item.Actor.SetArenaScore(item.Score);
                return true;
            }
            return false;
        }

        private async Task SaveCompletedAsyncArena(int generation, MatchRun run)
        {
            var recording = localSampler.Complete();
            var map = ArenaReplayPayload.MapKey(gameObject.scene.path);
            var score = session.ScoreHalfUnits;
            var initialized = arenaInit == null ? null : await arenaInit;
            if (this == null || generation != flowGeneration || run == null || run != matchRun ||
                !run.IsCompletionEligible || initialized == null ||
                !initialized.Success || initialized.IsFallback || initialized.Provider != "yandex") return;
            var commit = await bridge.Commit(ArenaReplayPayload.Encode(map, recording));
            if (this == null || generation != flowGeneration || run != matchRun ||
                !run.IsCompletionEligible || !commit.Success || commit.IsFallback || commit.Provider != "yandex") return;
            var push = await bridge.Push(ArenaReplayPayload.SaveMeta(map, score));
            if (this != null && generation == flowGeneration && run == matchRun && run.IsCompletionEligible)
                asyncUploadSucceeded = push.Success && !push.IsFallback && push.Provider == "yandex";
        }
    }
}
