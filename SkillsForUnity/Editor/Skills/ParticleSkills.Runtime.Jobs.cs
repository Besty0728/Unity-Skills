#if COM_UNITY_MODULES_PARTICLESYSTEM
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    public static partial class ParticleSkills
    {
        // ===================== Batches =====================

        /// <summary>Validates one playback batch item through the same path as the single skill.</summary>
        private static void PreparePlaybackItem(IPlaybackItem source, BatchPrep prep, PlaybackOp op, bool runAsync, Dictionary<int, PlaybackItem> plans)
        {
            BindItem(source.Locator, prep, out var binding);
            if (binding == null)
                return;
            var request = new PlaybackRequest { Op = op, RunAsync = runAsync };
            source.Fill(request);
            var item = PreparePlayback(request, binding, Codec.Index("items", prep.Index), prep.Problems, prep.Warnings);
            plans[prep.Index] = item;
        }

        /// <summary>
        /// Validation shared by every playback batch: the items, then the checks across them. Returns a ready error when
        /// the list itself or a call-level budget is invalid; otherwise null, with the per-item verdicts in <paramref name="preps"/>.
        /// </summary>
        private static object ValidatePlaybackBatch<TItem>(string itemsJson, string skill, PlaybackOp op, bool runAsync,
            out List<BatchPrep> preps, out Dictionary<int, PlaybackItem> plans) where TItem : class, IPlaybackItem
        {
            var prepared = new Dictionary<int, PlaybackItem>();
            plans = prepared;
            var rejected = ValidateBatch<TItem>(itemsJson, skill, PlaybackItemKeys.For(op), (item, prep) => PreparePlaybackItem(item, prep, op, runAsync, prepared), out preps);
            if (rejected != null)
                return rejected;

            var valid = preps.Where(prep => prep.Ok && prepared.ContainsKey(prep.Index))
                .Select(prep => new KeyValuePair<Problems, PlaybackItem>(prep.Problems, prepared[prep.Index]))
                .ToList();
            var callProblems = new Problems();
            CheckPlaybackTotals(valid, true, callProblems);
            return callProblems.Any ? ProblemsError(skill, callProblems) : null;
        }

        /// <summary>
        /// The batch flow of play / pause / stop / emit: every item validated first, nothing runs when any item is
        /// invalid, then the items run in order through <see cref="BatchExecutor"/> without atomic (playback cannot be
        /// rolled back): an item that fails at run time is reported failed and the items that ran stay as they are.
        /// </summary>
        internal static object PlaybackBatchCore<TItem>(string items, string skill, PlaybackOp op) where TItem : class, IPlaybackItem
        {
            var rejected = ValidatePlaybackBatch<TItem>(items, skill, op, false, out var preps, out var plans);
            if (rejected != null)
                return rejected;

            bool anyInvalid = preps.Any(prep => !prep.Ok);
            int index = 0;
            return ParticleSkills.PlaybackEnvelope(skill, anyInvalid, null, BatchExecutor.Execute<TItem>(items, item =>
            {
                var prep = preps[index++];
                var refused = RefusedItem(prep, anyInvalid);
                return refused ?? Stamp(RunPlayback(plans[prep.Index]), prep.Target, null);
            }, item => item.Locator.Describe(), atomic: false));
        }

        /// <summary>particle_control (action='simulate', items batch): validated like the others; inline item by item, or one sliced job for all items.</summary>
        internal static object SimulateBatchCore(string items, bool runAsync)
        {
            const string skill = "particle_control:simulate";
            var rejected = ValidatePlaybackBatch<BatchParticleSimulateItem>(items, skill, PlaybackOp.Simulate, runAsync, out var preps, out var plans);
            if (rejected != null)
                return rejected;

            bool anyInvalid = preps.Any(prep => !prep.Ok);
            if (runAsync && !anyInvalid)
                return ParticleSkills.StartSimulateJob(skill, preps.Select(prep => plans[prep.Index]).ToList(), items);

            int index = 0;
            return ParticleSkills.PlaybackEnvelope(skill, anyInvalid, "completed", BatchExecutor.Execute<BatchParticleSimulateItem>(items, item =>
            {
                var prep = preps[index++];
                var refused = RefusedItem(prep, anyInvalid);
                if (refused != null)
                    return refused;
                var progress = new SimulateProgress { Item = plans[prep.Index] };
                AdvanceSimulation(progress, progress.Item.Steps);
                return Stamp(SimulateResult(progress), prep.Target, null);
            }, item => item.Locator.Describe(), atomic: false));
        }

        /// <summary>The result of an item that does not run: its own error, or "not run" when another item is invalid.</summary>
        private static Dictionary<string, object> RefusedItem(BatchPrep prep, bool anyInvalid)
        {
            if (prep.Failure != null)
                return Stamp(AsDictionary(prep.Failure), prep.Target, false);
            if (prep.Problems.Any)
                return Stamp(ProblemsError(prep.Target, prep.Problems), prep.Target, false);
            if (!anyInvalid)
                return null;
            return new Dictionary<string, object>
            {
                ["target"] = prep.Target,
                ["success"] = false,
                ["validated"] = true,
                ["executed"] = false,
                ["error"] = "Not run: a playback batch runs only when every item is valid, and another item is not.",
                ["errorCode"] = CodeSemantic
            };
        }

        /// <summary>
        /// BatchExecutor's envelope, completed for a batch nothing can roll back: atomic and undoable are false, and the
        /// error and fixes say which items took effect, so a failed batch is never resent whole (that would play or
        /// emit the successful items again).
        /// </summary>
        internal static object PlaybackEnvelope(string skill, bool anyInvalid, string status, object executed)
        {
            if (!(executed is Dictionary<string, object> envelope))
                return executed;
            envelope["atomic"] = false;
            envelope["undoable"] = false;
            int ran = anyInvalid ? 0 : Convert.ToInt32(envelope["successCount"]);
            envelope["executedCount"] = ran;
            if (status != null && !anyInvalid)
                envelope["status"] = status;
            if (envelope["error"] == null)
                return envelope;

            int failed = Convert.ToInt32(envelope["failCount"]);
            if (anyInvalid)
            {
                envelope["error"] = $"{skill} ran nothing: a playback batch runs only when every item is valid; fix the items that report problems and send the batch again.";
                envelope["suggestedFixes"] = new object[] { Fix("fix_param", null, "Fix every item whose result lists problems or an error, then resend the whole batch; nothing ran.") };
            }
            else
            {
                envelope["error"] = $"{skill}: {failed} item(s) failed while running; the {ran} item(s) that succeeded took effect and are not rolled back.";
                envelope["suggestedFixes"] = new object[] { Fix("fix_param", null, "Resend only the failed items: the others already ran, and resending them would run them again.") };
                envelope["retryStrategy"] = SkillErrorResponse.RetryFixAndRetry;
            }
            return envelope;
        }

        // ===================== Simulation jobs =====================

        /// <summary>
        /// The live simulation jobs. In memory only: a domain reload or an Editor restart ends them (the job then fails
        /// as interrupted; nothing is replayed). A nested class, so the registry's initializer is not a field of the
        /// partial class.
        /// </summary>
        internal static class SimulateJobRegistry
        {
            internal sealed class Run
            {
                public string JobId;
                public string Skill;
                public bool Batch;
                public bool PlayMode;
                public string ItemsJson;
                public readonly List<SimulateProgress> Items = new List<SimulateProgress>();
                public int Current;
                public int TotalSteps;
                public int DoneSteps => Items.Sum(progress => progress.Done);
            }

            internal static readonly Dictionary<string, Run> Runs = new Dictionary<string, Run>(StringComparer.Ordinal);

            /// <summary>Test seam: at most this many steps per editor tick, so a test can watch a job advance slice by slice.</summary>
            internal static int? StepsPerSliceForTests;
        }

        /// <summary>The job that will still simulate <paramref name="system"/>, or null.</summary>
        internal static string SimulateJobOf(ParticleSystem system)
        {
            foreach (var run in SimulateJobRegistry.Runs.Values)
            {
                for (int i = run.Current; i < run.Items.Count; i++)
                {
                    if (run.Items[i].Item.Systems.Contains(system))
                        return run.JobId;
                }
            }
            return null;
        }

        /// <summary>Registers a sliced simulation job for validated items and answers with its handle at once.</summary>
        internal static Dictionary<string, object> StartSimulateJob(string skill, List<PlaybackItem> items, string itemsJson)
        {
            int totalSteps = items.Sum(item => item.Steps);
            var job = AsyncJobService.CreateJob(SimulateJobKind, "queued",
                $"{skill}: {items.Count} simulation(s), {totalSteps} step(s) accepted; they advance on the main thread between requests.", canCancel: true,
                metadata: new Dictionary<string, object>
                {
                    ["skill"] = skill,
                    ["totalSteps"] = totalSteps,
                    ["doneSteps"] = 0,
                    ["targets"] = items.Select(item => GameObjectFinder.GetPath(item.Target.GameObject)).ToArray()
                });
            job.totalItems = items.Count;
            BatchPersistence.UpsertJob(job);

            var run = new SimulateJobRegistry.Run
            {
                JobId = job.jobId,
                Skill = skill,
                Batch = itemsJson != null,
                PlayMode = EditorApplication.isPlaying,
                ItemsJson = itemsJson,
                TotalSteps = totalSteps
            };
            foreach (var item in items)
                run.Items.Add(new SimulateProgress { Item = item, Path = GameObjectFinder.GetPath(item.Target.GameObject), InBatch = run.Batch });
            SimulateJobRegistry.Runs[job.jobId] = run;

            var target = items[0].Target.GameObject;
            var accepted = new Dictionary<string, object>
            {
                ["success"] = true,
                ["status"] = "accepted",
                ["jobId"] = job.jobId,
                ["kind"] = SimulateJobKind,
                ["waitUrl"] = AsyncJobService.BuildWaitUrl(job.jobId),
                ["steps"] = totalSteps,
                ["undoable"] = false,
                ["warnings"] = items.SelectMany(item => item.Warnings).Distinct().ToArray(),
                ["note"] = "Poll GET /jobs/" + job.jobId + " (or job:status); when status is completed its resultData holds the result an inline call returns. job:cancel stops it where it is."
            };
            if (run.Batch)
            {
                accepted["totalItems"] = items.Count;
            }
            else
            {
                accepted["name"] = target.name;
                accepted["entityId"] = UnityObjectIdUtility.GetEntityId(target);
                accepted["instanceId"] = UnityObjectIdUtility.GetObjectId(target);
                accepted["path"] = GameObjectFinder.GetPath(target);
                accepted["systems"] = SystemIdentities(items[0].Systems);
            }
            return accepted;
        }

        /// <summary>
        /// One editor tick of a simulation job: as many steps as fit in <see cref="SimulateSliceMilliseconds"/> (at least one
        /// slice), checking before each slice that nobody changed the target since the last one.
        /// </summary>
        internal static void ProcessSimulateSlice(BatchJobRecord job)
        {
            if (!SimulateJobRegistry.Runs.TryGetValue(job.jobId, out var run))
            {
                var done = job.metadata != null && job.metadata.TryGetValue("doneSteps", out var value) ? value : 0;
                var total = job.metadata != null && job.metadata.TryGetValue("totalSteps", out var all) ? all : "?";
                AsyncJobService.FailJob(job.jobId, $"The simulation was interrupted after {done} of {total} step(s) (a domain reload or an Editor restart ends a simulation job) and is not resumed. " +
                    "Its systems keep the state they had then; read them with particle (action='get_info').", "interrupted");
                return;
            }

            if (EditorApplication.isPlaying != run.PlayMode || EditorApplication.isPlayingOrWillChangePlaymode != EditorApplication.isPlaying)
            {
                FailSimulateRun(run, job, $"The Editor entered or left Play Mode while the simulation ran; it stopped after {run.DoneSteps} of {run.TotalSteps} step(s).");
                return;
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool sliced = false;
            try
            {
                while (run.Current < run.Items.Count)
                {
                    var progress = run.Items[run.Current];
                    var changed = ChangedSinceLastSlice(progress);
                    if (changed != null)
                    {
                        if (!run.Batch)
                        {
                            FailSimulateRun(run, job, changed);
                            return;
                        }
                        progress.Result = Stamp(Error(CodeSemantic, changed), progress.Path, false);
                        run.Current++;
                        continue;
                    }

                    if (!progress.Finished)
                    {
                        if (sliced && (SimulateJobRegistry.StepsPerSliceForTests.HasValue || watch.Elapsed.TotalMilliseconds >= SimulateSliceMilliseconds))
                            break;
                        AdvanceSimulation(progress, SimulateJobRegistry.StepsPerSliceForTests ?? StepsPerSlice(progress.Item));
                        sliced = true;
                        continue;
                    }

                    progress.Result = progress.InBatch ? Stamp(SimulateResult(progress), progress.Path, null) : SimulateResult(progress);
                    run.Current++;
                }
            }
            catch (Exception ex)
            {
                FailSimulateRun(run, job, $"Unity threw while simulating ({ex.GetType().Name}: {ex.Message}); the simulation stopped after {run.DoneSteps} of {run.TotalSteps} step(s).");
                return;
            }

            if (run.Current >= run.Items.Count)
            {
                CompleteSimulateRun(run, job);
                return;
            }

            job.status = "running";
            job.currentStage = "simulating";
            job.progressStage = "simulating";
            job.processedItems = run.Current;
            job.progress = run.TotalSteps <= 0 ? 0 : (int)Math.Min(99, run.DoneSteps * 100L / run.TotalSteps);
            job.metadata["doneSteps"] = run.DoneSteps;
            job.resultSummary = $"{run.DoneSteps}/{run.TotalSteps} steps simulated.";
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            BatchPersistence.UpsertJob(job);
        }

        /// <summary>
        /// Steps of one Simulate call inside a job slice: enough to amortize the call, few enough that a heavy system
        /// returns to the time check soon (about 50k particle-steps per call).
        /// </summary>
        private static int StepsPerSlice(PlaybackItem item) =>
            (int)Math.Max(1, Math.Min(item.Steps, 50000 / Math.Max(1, item.ParticleBudget)));

        /// <summary>Why a job cannot continue an item: the target is gone, or someone played, stopped or moved it since the last slice.</summary>
        private static string ChangedSinceLastSlice(SimulateProgress progress)
        {
            var system = progress.Item.Target.System;
            if (system == null)
                return $"'{progress.Path}' no longer has its ParticleSystem (destroyed or removed); the simulation stopped after {progress.Done} of {progress.Item.Steps} step(s).";
            if (!progress.Started)
                return null;
            if (!system.isPaused || Math.Abs(system.time - progress.LeftAtTime) > 1e-4f)
            {
                return $"'{GameObjectFinder.GetPath(system.gameObject)}' was changed while the simulation job ran (now {(system.isPlaying ? "playing" : system.isPaused ? "paused" : "stopped")} at time {F(system.time)}; " +
                    $"the job had left it paused at {F(progress.LeftAtTime)}), for example by the Editor's Particle Effect preview or another call; the simulation stopped after {progress.Done} of {progress.Item.Steps} step(s).";
            }
            return null;
        }

        private static void CompleteSimulateRun(SimulateJobRegistry.Run run, BatchJobRecord job)
        {
            SimulateJobRegistry.Runs.Remove(run.JobId);
            Dictionary<string, object> result;
            if (run.Batch)
            {
                int index = 0;
                result = PlaybackEnvelope(run.Skill, false, "completed", BatchExecutor.Execute<BatchParticleSimulateItem>(run.ItemsJson,
                    item => run.Items[index++].Result, item => item.Locator.Describe(), atomic: false)) as Dictionary<string, object>
                    ?? new Dictionary<string, object> { ["error"] = "The batch envelope could not be built." };
            }
            else
            {
                result = run.Items[0].Result;
            }
            result["jobId"] = run.JobId;
            job.processedItems = run.Items.Count;
            job.metadata["doneSteps"] = run.DoneSteps;
            int failed = run.Items.Count(progress => progress.Result != null && progress.Result.TryGetValue("error", out var error) && error != null);
            AsyncJobService.CompleteJob(run.JobId, failed == 0
                ? $"{run.DoneSteps}/{run.TotalSteps} steps simulated; the systems are paused."
                : $"{run.DoneSteps}/{run.TotalSteps} steps simulated; {failed} of {run.Items.Count} item(s) failed (see resultData.results).", result);
        }

        private static void FailSimulateRun(SimulateJobRegistry.Run run, BatchJobRecord job, string message)
        {
            SimulateJobRegistry.Runs.Remove(run.JobId);
            job.metadata["doneSteps"] = run.DoneSteps;
            var resultData = new Dictionary<string, object>
            {
                ["error"] = message,
                ["doneSteps"] = run.DoneSteps,
                ["totalSteps"] = run.TotalSteps,
                ["completedItems"] = run.Items.Take(run.Current).Select(progress => (object)progress.Result).ToArray(),
                ["systems"] = run.Items.Skip(run.Current).Take(1).SelectMany(progress => progress.Item.Systems).Where(system => system != null).Select(system => (object)new Dictionary<string, object>
                {
                    ["path"] = GameObjectFinder.GetPath(system.gameObject),
                    ["playback"] = LivePlayback(system)
                }).ToArray(),
                ["undoable"] = false
            };
            AsyncJobService.FailJob(run.JobId, message, "failed", resultData);
        }

        /// <summary>Drops a cancelled job's run and records where it stopped; its systems stay paused there.</summary>
        internal static void ForgetSimulateRun(BatchJobRecord job, string why)
        {
            if (job == null || !SimulateJobRegistry.Runs.TryGetValue(job.jobId, out var run))
                return;
            SimulateJobRegistry.Runs.Remove(job.jobId);
            job.resultData["doneSteps"] = run.DoneSteps;
            job.resultData["totalSteps"] = run.TotalSteps;
            job.resultData["note"] = $"Simulation {why} after {run.DoneSteps} of {run.TotalSteps} step(s); its systems stay paused where it stopped (particle_control action='stop' clears them).";
            job.metadata["doneSteps"] = run.DoneSteps;
        }

        /// <summary>Test cleanup: forgets every run and resets the slice seam.</summary>
        internal static void ResetSimulateJobsForTests()
        {
            SimulateJobRegistry.Runs.Clear();
            SimulateJobRegistry.StepsPerSliceForTests = null;
        }

        // ===================== dryRun =====================

        /// <summary>
        /// The dryRun of the playback skills: the same validation as execution, plus what each reached system would do.
        /// Nothing is played, simulated or emitted.
        /// </summary>
        internal static void PlanPlayback(string actionOrKey, JObject args, Func<JObject, string, PlanTarget> resolve, PlanOutcome outcome)
        {
            outcome.Semantic = true;
            var op = OpOfAction(actionOrKey);
            bool batch = HasBatchItems(args);
            var serializer = JsonSerializer.Create(SkillsCommon.JsonSettings);
            bool runAsync = ReadBool(args, "runAsync", false);

            if (!batch)
            {
                PlaybackRequest request;
                try
                {
                    request = PlanRequest(op, args, serializer);
                }
                catch (Exception)
                {
                    return; // A parameter of the wrong type: the router's own type check reports it.
                }
                request.RunAsync = runAsync;
                var plan = PlanPlaybackItem(op, request, args, "", resolve, outcome);
                if (plan != null)
                {
                    var totals = new Problems();
                    var mine = new Problems();
                    CheckPlaybackTotals(new[] { new KeyValuePair<Problems, PlaybackItem>(mine, plan) }, false, totals);
                    totals.AddRange(mine);
                    Report(totals, new List<string>(), outcome);
                    outcome.Extra["playback"] = PlaybackPreview(plan);
                }
                outcome.Steps.Add(new Dictionary<string, object>
                {
                    ["index"] = 1,
                    ["action"] = PlaybackStepText(op, plan),
                    ["target"] = plan != null ? GameObjectFinder.GetPath(plan.Target.GameObject) : "(target)"
                });
                return;
            }

            var problems = new Problems();
            var token = Codec.Normalize(args["items"], "items", problems);
            if (problems.Any)
            {
                foreach (var problem in problems.Items)
                    outcome.Error(problem.Path, problem.Message);
                return;
            }
            if (!(token is JArray items) || items.Count == 0)
                return; // MISSING_PARAM / the router's own items check owns an absent or empty list.
            if (items.Count > MaxBatchItems)
            {
                outcome.Error("items", $"items holds {items.Count} items; one call takes at most {MaxBatchItems}.");
                return;
            }

            var entries = new List<KeyValuePair<Problems, PlaybackItem>>();
            var entryIndexes = new List<int>();
            var itemErrors = new Dictionary<int, List<string>>();
            var previews = new List<Dictionary<string, object>>();
            for (int i = 0; i < items.Count; i++)
            {
                var prefix = Codec.Index("items", i);
                int errorsBefore = outcome.Errors.Count;
                var preview = new Dictionary<string, object> { ["index"] = i, ["target"] = prefix };
                previews.Add(preview);
                if (!(items[i] is JObject item))
                {
                    outcome.Error(prefix, $"{prefix} must be an object, got {Codec.Describe(items[i])}.");
                    itemErrors[i] = new List<string> { $"{prefix} must be an object, got {Codec.Describe(items[i])}." };
                    continue;
                }
                var keyProblems = new Problems();
                Codec.CheckKeys(item, prefix, keyProblems, PlaybackItemKeys.For(op), null);
                Report(keyProblems, new List<string>(), outcome);
                if (!keyProblems.Any)
                {
                    PlaybackRequest request;
                    try
                    {
                        request = PlanRequest(op, item, serializer);
                    }
                    catch (Exception ex)
                    {
                        outcome.Error(prefix, $"{prefix} does not match the item shape: {ex.Message}");
                        request = null;
                    }
                    if (request != null)
                    {
                        request.RunAsync = runAsync;
                        var plan = PlanPlaybackItem(op, request, item, prefix, resolve, outcome);
                        if (plan != null)
                        {
                            var mine = new Problems();
                            entries.Add(new KeyValuePair<Problems, PlaybackItem>(mine, plan));
                            entryIndexes.Add(i);
                            preview["target"] = GameObjectFinder.GetPath(plan.Target.GameObject);
                            preview["systems"] = plan.Systems.Select(system => GameObjectFinder.GetPath(system.gameObject)).ToArray();
                        }
                    }
                }
                itemErrors[i] = outcome.Errors.Skip(errorsBefore).Select(error => error.Value).ToList();
            }

            var callProblems = new Problems();
            CheckPlaybackTotals(entries, true, callProblems);
            for (int k = 0; k < entries.Count; k++)
            {
                foreach (var problem in entries[k].Key.Items)
                {
                    outcome.Error(problem.Path, problem.Message);
                    itemErrors[entryIndexes[k]].Add(problem.Message);
                }
            }
            Report(callProblems, new List<string>(), outcome);

            for (int i = 0; i < previews.Count; i++)
            {
                var errors = itemErrors.TryGetValue(i, out var list) ? list : new List<string>();
                previews[i]["valid"] = errors.Count == 0;
                previews[i]["errors"] = errors.ToArray();
            }
            outcome.Steps.Add(new Dictionary<string, object>
            {
                ["index"] = 1,
                ["action"] = PlaybackStepText(op, null) + " (batch: runs only when every item is valid, then item by item; not undoable)",
                ["target"] = $"{items.Count} items"
            });
            outcome.Extra["batchPreview"] = new Dictionary<string, object>
            {
                ["totalItems"] = items.Count,
                ["atomic"] = false,
                ["runsOnlyWhenAllValid"] = true,
                ["undoable"] = false,
                ["items"] = previews.Cast<object>().ToArray()
            };
            if (op == PlaybackOp.Simulate)
            {
                long work = entries.Sum(entry => entry.Value.Work);
                outcome.Extra["playback"] = new Dictionary<string, object>
                {
                    ["steps"] = entries.Sum(entry => entry.Value.Steps),
                    ["particleBudget"] = entries.Sum(entry => entry.Value.ParticleBudget),
                    ["estimatedWork"] = work,
                    ["maxInlineWork"] = MaxInlineSimulateWork,
                    ["runsAs"] = runAsync ? "job" : "inline"
                };
            }
        }

        /// <summary>A single call's or a batch item's parameters, through the batch item class the execution deserializes.</summary>
        private static PlaybackRequest PlanRequest(PlaybackOp op, JObject args, JsonSerializer serializer)
        {
            var request = new PlaybackRequest { Op = op };
            IPlaybackItem source;
            switch (op)
            {
                case PlaybackOp.Stop: source = args.ToObject<BatchParticleStopItem>(serializer); break;
                case PlaybackOp.Simulate: source = args.ToObject<BatchParticleSimulateItem>(serializer); break;
                case PlaybackOp.Emit: source = args.ToObject<BatchParticleEmitItem>(serializer); break;
                default: source = args.ToObject<BatchParticlePlaybackItem>(serializer); break;
            }
            source.Fill(request);
            return request;
        }

        private static bool ReadBool(JObject args, string key, bool fallback)
        {
            var token = args?[key];
            return token != null && token.Type == JTokenType.Boolean ? token.Value<bool>() : fallback;
        }

        /// <summary>Plans one call or item: resolves the target, validates it as execution would, and previews every reached system.</summary>
        private static PlaybackItem PlanPlaybackItem(PlaybackOp op, PlaybackRequest request, JObject args, string prefix,
            Func<JObject, string, PlanTarget> resolve, PlanOutcome outcome)
        {
            string Field(string name) => string.IsNullOrEmpty(prefix) ? name : prefix + "." + name;
            var target = resolve(args, "");
            if (target.Kind == PlanTargetKind.None)
            {
                if (!string.IsNullOrEmpty(prefix))
                    outcome.Error(Field("target"), $"{prefix} needs a target: one of entityId, name, path or instanceId.");
                return null;
            }
            if (target.Kind == PlanTargetKind.Failed)
            {
                outcome.Error(string.IsNullOrEmpty(prefix) ? "gameObject" : Field("target"), ErrorText(target.Error));
                return null;
            }
            if (target.Kind == PlanTargetKind.Pending)
            {
                outcome.Warn($"{Field("target")} '{target.PendingPath}' will be created by an earlier step; the playback checks that need the live system were skipped.");
                return null;
            }

            var bindError = BindExisting(target.Live, out var binding);
            if (bindError != null)
            {
                outcome.Error(string.IsNullOrEmpty(prefix) ? "gameObject" : Field("target"), ErrorText(bindError));
                return null;
            }

            var problems = new Problems();
            var warnings = new List<string>();
            var item = PreparePlayback(request, binding, prefix, problems, warnings);
            Report(problems, warnings, outcome);
            if (problems.Any)
                return null;

            foreach (var system in item.Systems)
            {
                outcome.Modify.Add(new Dictionary<string, object>
                {
                    ["target"] = GameObjectFinder.GetPath(system.gameObject),
                    ["component"] = "ParticleSystem",
                    ["field"] = "playback",
                    ["before"] = LivePlayback(system),
                    ["after"] = ExpectedPlayback(item, system == item.Target.System),
                    ["undoable"] = false
                });
            }
            return item;
        }

        /// <summary>What a reached system will do, in words (a dryRun never runs it to find out).</summary>
        private static string ExpectedPlayback(PlaybackItem item, bool isTarget)
        {
            var request = item.Request;
            switch (request.Op)
            {
                case PlaybackOp.Play: return "playing";
                case PlaybackOp.Pause: return "paused at its current time";
                case PlaybackOp.Stop:
                    return item.StopBehavior == ParticleSystemStopBehavior.StopEmittingAndClear
                        ? "stopped, every particle removed"
                        : "stopped emitting; live particles finish their lifetime";
                case PlaybackOp.Simulate:
                    return $"{(request.Restart ? "restarted, then " : "")}simulated {item.Steps} step(s) of {F(item.StepSeconds)} s, then paused";
                default:
                    return isTarget ? $"+{request.Count} particle(s), at most main.maxParticles alive" : "unchanged";
            }
        }

        private static Dictionary<string, object> PlaybackPreview(PlaybackItem item)
        {
            var preview = new Dictionary<string, object>
            {
                ["action"] = OpName(item.Request.Op),
                ["withChildren"] = item.Request.Op != PlaybackOp.Emit && item.Request.WithChildren,
                ["systems"] = item.Systems.Select(system => GameObjectFinder.GetPath(system.gameObject)).ToArray(),
                ["undoable"] = false,
                ["tracksWorkflow"] = false
            };
            if (item.Request.Op == PlaybackOp.Simulate)
            {
                preview["steps"] = item.Steps;
                preview["stepSeconds"] = item.StepSeconds;
                preview["particleBudget"] = item.ParticleBudget;
                preview["estimatedWork"] = item.Work;
                preview["maxInlineWork"] = MaxInlineSimulateWork;
                preview["runsAs"] = item.Request.RunAsync ? "job" : "inline";
            }
            return preview;
        }

        private static string PlaybackStepText(PlaybackOp op, PlaybackItem item)
        {
            switch (op)
            {
                case PlaybackOp.Play: return "Play ParticleSystem" + (item != null && item.Request.WithChildren ? " with children" : "");
                case PlaybackOp.Pause: return "Pause ParticleSystem" + (item != null && item.Request.WithChildren ? " with children" : "");
                case PlaybackOp.Stop: return "Stop ParticleSystem" + (item != null ? $" ({item.StopBehavior})" : "");
                case PlaybackOp.Simulate: return "Simulate ParticleSystem" + (item != null ? $" for {item.Steps} step(s)" : "");
                default: return "Emit particles" + (item != null ? $" ({item.Request.Count})" : "");
            }
        }
    }
}
#endif

// Producer:Betsy
