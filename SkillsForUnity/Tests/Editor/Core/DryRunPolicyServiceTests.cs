using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// DryRunPolicyService on its own: wire values, the per-project pref key, which skills each policy gates (a truth table on
    /// constructed skills plus invariants over the live registry, with no counts hardcoded), the canonical argument hashes and
    /// the one-time token store. The policy and RequireConfirmation go through their test seams only.
    /// </summary>
    [TestFixture]
    public class DryRunPolicyServiceTests
    {
        [SetUp]
        public void SetUp()
        {
            DryRunPolicyService.OverrideForTests = DryRunPolicy.Off;
            DryRunPolicyService.UtcNowOverrideForTests = null;
            DryRunPolicyService.ResetTokensForTests();
            ConfirmationTokenService.RequireConfirmationOverrideForTests = false;
        }

        [TearDown]
        public void TearDown()
        {
            DryRunPolicyService.OverrideForTests = null;
            DryRunPolicyService.UtcNowOverrideForTests = null;
            DryRunPolicyService.ResetTokensForTests();
            ConfirmationTokenService.RequireConfirmationOverrideForTests = null;
        }

        // ---------- wire values and persistence ----------

        [Test]
        public void WireValues_RoundTrip()
        {
            foreach (DryRunPolicy policy in Enum.GetValues(typeof(DryRunPolicy)))
            {
                Assert.That(DryRunPolicyService.TryParseWire(DryRunPolicyService.ToWire(policy), out var parsed), Is.True, policy.ToString());
                Assert.That(parsed, Is.EqualTo(policy));
            }
            Assert.That(DryRunPolicyService.ToWire(DryRunPolicy.Off), Is.EqualTo("off"));
            Assert.That(DryRunPolicyService.ToWire(DryRunPolicy.HighRisk), Is.EqualTo("highRisk"));
            Assert.That(DryRunPolicyService.ToWire(DryRunPolicy.AllWrites), Is.EqualTo("allWrites"));
        }

        [Test]
        public void TryParseWire_IsCaseInsensitive_AndReadsAnythingElseAsOff()
        {
            Assert.That(DryRunPolicyService.TryParseWire(" HIGHRISK ", out var upper), Is.True);
            Assert.That(upper, Is.EqualTo(DryRunPolicy.HighRisk));

            foreach (var junk in new[] { null, "", "  ", "strict", "all_writes", "2" })
            {
                Assert.That(DryRunPolicyService.TryParseWire(junk, out var parsed), Is.False, junk ?? "<null>");
                Assert.That(parsed, Is.EqualTo(DryRunPolicy.Off), "An unreadable pref never becomes a stricter or looser guess.");
            }
        }

        [Test]
        public void PrefKey_IsScopedToThisProject()
        {
            Assert.That(DryRunPolicyService.PrefKey, Is.EqualTo($"UnitySkills_{RegistryService.InstanceId}_DryRunPolicy"));
        }

        [Test]
        public void CurrentSetter_AuditsAndRaisesOnChangedOnce_WithoutTouchingEditorPrefsUnderTheSeam()
        {
            bool hadKey = EditorPrefs.HasKey(DryRunPolicyService.PrefKey);
            string stored = EditorPrefs.GetString(DryRunPolicyService.PrefKey, "<absent>");
            int raised = 0;
            Action onChanged = () => raised++;
            SkillsAuditLog.ResetForTests();
            DryRunPolicyService.OnChanged += onChanged;
            try
            {
                DryRunPolicyService.Current = DryRunPolicy.HighRisk;
                DryRunPolicyService.Current = DryRunPolicy.HighRisk;

                Assert.That(raised, Is.EqualTo(1), "Setting the value it already has is not a change.");
                Assert.That(DryRunPolicyService.Current, Is.EqualTo(DryRunPolicy.HighRisk));
                Assert.That(DryRunPolicyService.CurrentWire, Is.EqualTo("highRisk"));
                var entry = SkillsAuditLog.ReadRecent(20).OfType<JObject>().LastOrDefault(e => e["type"]?.ToString() == "dryrun_policy_changed");
                Assert.That(entry, Is.Not.Null);
                Assert.That(entry["from"]?.ToString(), Is.EqualTo("off"));
                Assert.That(entry["to"]?.ToString(), Is.EqualTo("highRisk"));
                Assert.That(entry["source"]?.ToString(), Is.EqualTo("panel"));
                Assert.That(EditorPrefs.HasKey(DryRunPolicyService.PrefKey), Is.EqualTo(hadKey));
                Assert.That(EditorPrefs.GetString(DryRunPolicyService.PrefKey, "<absent>"), Is.EqualTo(stored));
            }
            finally
            {
                DryRunPolicyService.OnChanged -= onChanged;
                SkillsAuditLog.ResetForTests();
            }
        }

        [Test]
        public void ErrorCode_HasItsWireString()
        {
            Assert.That(SkillErrorCode.DryRunRequired.ToWireString(), Is.EqualTo("DRYRUN_REQUIRED"));
            Assert.That(SkillErrorCodeExtensions.TryParseWire("DRYRUN_REQUIRED", out var code), Is.True);
            Assert.That(code, Is.EqualTo(SkillErrorCode.DryRunRequired));
        }

        // ---------- which skills are gated ----------

        private static SkillRouter.SkillInfo Skill(SkillOperation op = SkillOperation.Modify, string risk = "low", bool readOnly = false,
            bool reload = false, bool play = false, bool supportsDryRun = true, params string[] parameters) => new SkillRouter.SkillInfo
        {
            Name = "probe_skill",
            Operation = op,
            RiskLevel = risk,
            ReadOnly = readOnly,
            MayTriggerReload = reload,
            MayEnterPlayMode = play,
            SupportsDryRun = supportsDryRun,
            ParameterNames = parameters,
        };

        private static void AssertGated(SkillRouter.SkillInfo skill, bool highRisk, bool allWrites, string label)
        {
            Assert.That(DryRunPolicyService.IsGated(skill, DryRunPolicy.Off), Is.False, label + " / off");
            Assert.That(DryRunPolicyService.IsGated(skill, DryRunPolicy.HighRisk), Is.EqualTo(highRisk), label + " / highRisk");
            Assert.That(DryRunPolicyService.IsGated(skill, DryRunPolicy.AllWrites), Is.EqualTo(allWrites), label + " / allWrites");
        }

        [Test]
        public void IsGated_TruthTable()
        {
            AssertGated(Skill(), false, true, "plain write");
            AssertGated(Skill(SkillOperation.Delete), true, true, "delete");
            AssertGated(Skill(reload: true), true, true, "mayTriggerReload");
            AssertGated(Skill(play: true), true, true, "mayEnterPlayMode");
            AssertGated(Skill(risk: "high"), true, true, "riskLevel high");
            AssertGated(Skill(SkillOperation.Query, readOnly: true), false, false, "read-only");
            AssertGated(Skill(SkillOperation.Delete, parameters: new[] { "confirmToken" }), false, false, "own confirmToken protocol");
            AssertGated(Skill(play: true, supportsDryRun: false), false, false, "supportsDryRun false");
            Assert.That(DryRunPolicyService.IsGated(null, DryRunPolicy.AllWrites), Is.False);
        }

        [Test]
        public void IsGated_RequireConfirmation_ExemptsExactlyWhatTheConfirmationGateChallenges()
        {
            ConfirmationTokenService.RequireConfirmationOverrideForTests = true;

            AssertGated(Skill(SkillOperation.Delete), false, false, "delete (confirmation challenges it)");
            AssertGated(Skill(risk: "high"), false, false, "riskLevel high (confirmation challenges it)");
            AssertGated(Skill(reload: true, risk: "medium"), true, true, "mayTriggerReload (not challenged)");
            AssertGated(Skill(), false, true, "plain write (not challenged)");
        }

        private static IEnumerable<(SkillRouter.SkillInfo Skill, EffectiveSkillPolicy Policy)> RegisteredPolicies()
        {
            foreach (var skill in SkillRouter.GetAllSkillsSnapshotUnfiltered())
            {
                if (!skill.HasActions)
                    yield return (skill, skill.ResolvePolicy());
                else
                    foreach (var action in skill.ActionList)
                        yield return (skill, skill.ResolvePolicy(action));
            }
        }

        private static bool ConsumesPreviewToken(SkillRouter.SkillInfo skill, EffectiveSkillPolicy policy) =>
            policy.ActionInfo?.AllowedParameterSet.Contains("confirmToken") ??
            skill.ParameterNames.Contains("confirmToken", StringComparer.OrdinalIgnoreCase);

        [Test]
        public void Registry_HighRiskIsASubsetOfAllWrites_AndCoversEveryConfirmationHighRiskWrite()
        {
            int highRisk = 0, allWrites = 0;
            foreach (var (skill, policy) in RegisteredPolicies())
            {
                bool gatedHigh = DryRunPolicyService.IsGated(skill, policy, DryRunPolicy.HighRisk);
                bool gatedAll = DryRunPolicyService.IsGated(skill, policy, DryRunPolicy.AllWrites);
                if (gatedHigh) highRisk++;
                if (gatedAll) allWrites++;
                if (gatedHigh)
                    Assert.That(gatedAll, Is.True, policy.PermissionKey + ": highRisk must be a subset of allWrites");
                if (policy.ReadOnly)
                    Assert.That(gatedAll, Is.False, policy.PermissionKey + ": read-only actions are never gated");
                if (!policy.ReadOnly && policy.SupportsDryRun && !ConsumesPreviewToken(skill, policy) &&
                    ConfirmationTokenService.IsHighRisk(policy))
                    Assert.That(gatedHigh, Is.True, policy.PermissionKey + ": every confirmation-high-risk write is in highRisk");
            }
            Assert.That(highRisk, Is.GreaterThan(0));
            Assert.That(allWrites, Is.GreaterThan(highRisk));
        }

        [Test]
        public void Registry_ActionsThatCannotDryRun_AreNeverGated()
        {
            Assert.That(SkillRouter.TryResolvePermissionKey("editor:play", out var editor, out var play), Is.True);
            var playPolicy = editor.ResolvePolicy(play);
            Assert.That(playPolicy.SupportsDryRun, Is.False);
            Assert.That(playPolicy.MayEnterPlayMode, Is.True);
            Assert.That(playPolicy.ReadOnly, Is.False);

            foreach (var (skill, policy) in RegisteredPolicies().Where(entry => !entry.Policy.SupportsDryRun))
            {
                Assert.That(DryRunPolicyService.IsGated(skill, policy, DryRunPolicy.HighRisk), Is.False, policy.PermissionKey);
                Assert.That(DryRunPolicyService.IsGated(skill, policy, DryRunPolicy.AllWrites), Is.False, policy.PermissionKey);
            }
        }

        [Test]
        public void Registry_ActionsWithTheirOwnConfirmToken_AreNeverGated()
        {
            var own = RegisteredPolicies().Where(entry => ConsumesPreviewToken(entry.Skill, entry.Policy)).ToArray();
            Assert.That(own.Select(entry => entry.Policy.PermissionKey),
                Is.SupersetOf(new[] { "batch_job:execute", "project_validate:delete_assets" }));
            foreach (var (skill, policy) in own)
                Assert.That(DryRunPolicyService.IsGated(skill, policy, DryRunPolicy.AllWrites), Is.False, policy.PermissionKey);

            Assert.That(SkillRouter.TryResolvePermissionKey("project_validate:check_empty_folders", out var validation, out var delete), Is.True);
            Assert.That(DryRunPolicyService.IsGated(validation, validation.ResolvePolicy(delete), DryRunPolicy.AllWrites),
                Is.True, "A sibling write must not inherit delete_assets' confirmToken exemption.");
        }

        // ---------- canonical hashes ----------

        private static SkillRouter.SkillInfo Registered(string name)
        {
            Assert.That(SkillRouter.TryGetSkill(name, out var skill), Is.True, name + " is not registered.");
            return skill;
        }

        [Test]
        public void HashSkillArgs_IgnoresKeyOrderWhitespaceAndUndeclaredEnvelopeKeys()
        {
            var skill = Registered("gameobject");
            var reference = DryRunPolicyService.HashSkillArgs(skill, "{\"action\":\"create\",\"name\":\"A\",\"x\":1,\"nested\":{\"b\":1,\"a\":[2,{\"d\":1,\"c\":0}]}}");

            Assert.That(DryRunPolicyService.HashSkillArgs(skill, " {\n \"nested\" : {\"a\":[2,{\"c\":0,\"d\":1}],\"b\":1}, \"x\":1,\"action\":\"create\",\"name\":\"A\" } "),
                Is.EqualTo(reference));
            Assert.That(DryRunPolicyService.HashSkillArgs(skill,
                "{\"action\":\"create\",\"name\":\"A\",\"x\":1,\"nested\":{\"b\":1,\"a\":[2,{\"d\":1,\"c\":0}]},\"Verbose\":false,\"limit\":5,\"offset\":1,\"pageOffset\":2,\"pageLimit\":3,\"_confirm\":\"c\",\"dryRunToken\":\"t\"}"),
                Is.EqualTo(reference), "Envelope keys the skill does not declare never change what runs.");
        }

        [Test]
        public void HashSkillArgs_UsesOnlyTheSelectedActionsEnvelopeParameters()
        {
            var skill = Registered("gameobject");
            const string create = "{\"action\":\"create\",\"name\":\"A\"}";
            Assert.That(DryRunPolicyService.HashSkillArgs(skill, create),
                Is.EqualTo(DryRunPolicyService.HashSkillArgs(skill, "{\"action\":\"create\",\"name\":\"A\",\"limit\":1}")));
            Assert.That(DryRunPolicyService.HashSkillArgs(skill, "{\"action\":\"find\",\"limit\":1}"),
                Is.Not.EqualTo(DryRunPolicyService.HashSkillArgs(skill, "{\"action\":\"find\",\"limit\":2}")),
                "The find action declares limit and must bind it to the token.");
        }

        [Test]
        public void HashSkillArgs_KeepsAReservedNameTheSkillDeclaresItself()
        {
            var skill = Registered("asset_import");
            Assert.That(skill.ParameterNames, Does.Contain("limit"), "Probe precondition: asset_import:reimport declares its own limit.");

            Assert.That(DryRunPolicyService.HashSkillArgs(skill, "{\"action\":\"reimport\",\"searchFilter\":\"x\",\"limit\":1}"),
                Is.Not.EqualTo(DryRunPolicyService.HashSkillArgs(skill, "{\"action\":\"reimport\",\"searchFilter\":\"x\",\"limit\":2}")),
                "limit changes how many assets this skill reimports, so it must be part of the binding.");
        }

        [Test]
        public void HashSkillArgs_DistinguishesValues()
        {
            var skill = Registered("gameobject");
            string Hash(string json) => DryRunPolicyService.HashSkillArgs(skill, json);

            Assert.That(Hash("{\"name\":\"A\"}"), Is.Not.EqualTo(Hash("{\"name\":\"B\"}")));
            Assert.That(Hash("{\"name\":\"A\",\"x\":1}"), Is.Not.EqualTo(Hash("{\"name\":\"A\",\"x\":1.0}")));
            Assert.That(Hash("{\"name\":\"A\",\"parentName\":null}"), Is.Not.EqualTo(Hash("{\"name\":\"A\"}")));
            Assert.That(Hash("{\"name\":\"A\",\"p\":[1,2]}"), Is.Not.EqualTo(Hash("{\"name\":\"A\",\"p\":[2,1]}")));
        }

        [Test]
        public void HashBatch_IgnoresKeyOrder_ButNotStepsParamsOrContinueOnError()
        {
            var steps = JArray.Parse("[{\"skill\":\"gameobject\",\"args\":{\"action\":\"delete\",\"name\":\"A\",\"path\":\"B\"}},{\"skill\":\"scene_get_info\",\"args\":{}}]");
            var reordered = JArray.Parse("[{\"args\":{\"path\":\"B\",\"name\":\"A\",\"action\":\"delete\"},\"skill\":\"gameobject\"},{\"args\":{},\"skill\":\"scene_get_info\"}]");
            var swapped = new JArray(steps[1].DeepClone(), steps[0].DeepClone());
            var reference = DryRunPolicyService.HashBatch(steps, null, false);

            Assert.That(DryRunPolicyService.HashBatch(reordered, null, false), Is.EqualTo(reference));
            Assert.That(DryRunPolicyService.HashBatch(swapped, null, false), Is.Not.EqualTo(reference));
            Assert.That(DryRunPolicyService.HashBatch(steps, null, true), Is.Not.EqualTo(reference));
            Assert.That(DryRunPolicyService.HashBatch(steps, JObject.Parse("{\"h\":1}"), false), Is.Not.EqualTo(reference));
        }

        // ---------- tokens ----------

        [Test]
        public void TokenStore_IsSingleUse_ValidatesBeforeConsuming_AndExpires()
        {
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var store = new OneTimeTokenStore(300, 16, () => now);

            var token = store.Issue("gameobject:delete", "h1");
            Assert.That(token, Does.Match("^[A-Za-z0-9_-]{22}$"));
            Assert.That(store.TryConsume(token, "gameobject:create", "h1", out _), Is.EqualTo(OneTimeTokenStore.Check.Mismatch));
            Assert.That(store.TryConsume(token, "gameobject:delete", "h2", out _), Is.EqualTo(OneTimeTokenStore.Check.Mismatch));

            now = now.AddSeconds(42);
            Assert.That(store.TryConsume(token, "GameObject:Delete", "h1", out var age), Is.EqualTo(OneTimeTokenStore.Check.Ok),
                "A mismatch must not burn the token for the arguments it was issued for.");
            Assert.That(age, Is.EqualTo(42));
            Assert.That(store.TryConsume(token, "gameobject:delete", "h1", out _), Is.EqualTo(OneTimeTokenStore.Check.Unknown));

            var stale = store.Issue("gameobject:delete", "h1");
            now = now.AddSeconds(301);
            Assert.That(store.TryConsume(stale, "gameobject:delete", "h1", out _), Is.EqualTo(OneTimeTokenStore.Check.Expired));
            Assert.That(store.TryConsume(null, "gameobject:delete", "h1", out _), Is.EqualTo(OneTimeTokenStore.Check.Unknown));
        }

        [Test]
        public void ConfirmationTokens_AndDryRunTokens_NeverCrossOver()
        {
            var skill = Registered("gameobject");
            const string args = "{\"action\":\"delete\",\"name\":\"CrossOverProbe\"}";
            var hash = DryRunPolicyService.HashSkillArgs(skill, args);

            var (confirmToken, _) = ConfirmationTokenService.IssueToken("gameobject:delete", args);
            Assert.That(DryRunPolicyService.TryConsume(confirmToken, "gameobject:delete", hash, out _), Is.EqualTo(OneTimeTokenStore.Check.Unknown));

            var dryRunToken = DryRunPolicyService.IssueToken("gameobject:delete", hash);
            Assert.That(ConfirmationTokenService.TryConsume(dryRunToken, "gameobject:delete", args), Is.False);

            Assert.That(ConfirmationTokenService.TryConsume(confirmToken, "gameobject:delete", args), Is.True, "Each store still honors its own token.");
            Assert.That(DryRunPolicyService.TryConsume(dryRunToken, "gameobject:delete", hash, out _), Is.EqualTo(OneTimeTokenStore.Check.Ok));
        }

        [Test]
        public void ReasonFor_NamesWhatWasWrongWithThePresentedToken()
        {
            Assert.That(DryRunPolicyService.ReasonFor(OneTimeTokenStore.Check.Unknown, null), Is.EqualTo("missingToken"));
            Assert.That(DryRunPolicyService.ReasonFor(OneTimeTokenStore.Check.Unknown, " "), Is.EqualTo("missingToken"));
            Assert.That(DryRunPolicyService.ReasonFor(OneTimeTokenStore.Check.Unknown, "t"), Is.EqualTo("tokenUnknownOrUsed"));
            Assert.That(DryRunPolicyService.ReasonFor(OneTimeTokenStore.Check.Expired, "t"), Is.EqualTo("tokenExpired"));
            Assert.That(DryRunPolicyService.ReasonFor(OneTimeTokenStore.Check.Mismatch, "t"), Is.EqualTo("argsChanged"));
        }
    }
}

// Producer:Betsy
