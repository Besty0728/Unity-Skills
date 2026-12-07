using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace UnitySkills.Tests.OptionalPackages
{
    /// <summary>
    /// Netcode for GameObjects (com.unity.netcode.gameobjects) live skill tests: NetworkManager
    /// create/configure, NetworkObject attachment, NetworkRigidbody/NetworkRigidbody2D/NetworkAnimator
    /// component wiring, and the round6 fix where an invalid networkTopology used to be rejected only
    /// after the other fields in the same netcode_configure_manager call had already been written.
    /// </summary>
    [TestFixture]
    public class NetcodeSkillsLiveTests : OptionalPackageTestBase
    {
        protected override string ProbeSkill => "netcode:check";

        [Test]
        public void CreateManager_AddsNetworkManagerWithUnityTransport()
        {
            var result = Ok(Run("netcode", new JObject { ["action"] = "setup", ["name"] = "R6NetManager" }));
            Assert.That(result["success"]?.Value<bool>(), Is.True, result.ToString());
            Assert.That(result["transportType"]?.ToString(), Is.EqualTo("UnityTransport"));

            var go = Find("R6NetManager");
            Assert.That(ComponentNamed(go, "NetworkManager"), Is.Not.Null);
            Assert.That(ComponentNamed(go, "UnityTransport"), Is.Not.Null);
        }

        [Test]
        public void AddNetworkObject_ThenGetNetworkObjectInfo_ReadsBackConfiguredFields()
        {
            Ok(Run("gameobject", new JObject { ["action"] = "create", ["name"] = "R6NetObj" }));
            var added = Ok(Run("netcode_object", new JObject
            { ["action"] = "add_component",
                ["name"] = "R6NetObj", ["synchronizeTransform"] = true, ["dontDestroyWithOwner"] = true,
            }));
            Assert.That(added["success"]?.Value<bool>(), Is.True, added.ToString());
            Assert.That(ComponentNamed(Find("R6NetObj"), "NetworkObject"), Is.Not.Null);

            var info = Ok(Run("netcode_object", new JObject { ["action"] = "get_info", ["name"] = "R6NetObj" }));
            Assert.That(info["found"]?.Value<bool>(), Is.True, info.ToString());
            Assert.That(info["synchronizeTransform"]?.Value<bool>(), Is.True);
            Assert.That(info["dontDestroyWithOwner"]?.Value<bool>(), Is.True);
        }

        [Test]
        public void ConfigureManager_InvalidTopology_RejectsAndLeavesTickRateUnwritten()
        {
            Ok(Run("netcode", new JObject { ["action"] = "setup", ["name"] = "R6NetManager" }));

            // Round6 fix: networkTopology used to be parsed last, so an invalid value still let
            // every other field in the same call (tickRate here) get written before the rejection.
            AssertSemanticInvalid(Run("netcode", new JObject
            { ["action"] = "configure",
                ["name"] = "R6NetManager", ["networkTopology"] = "Bogus", ["tickRate"] = 77,
            }), "networkTopology");

            var info = Ok(Run("netcode", new JObject { ["action"] = "get_info", ["name"] = "R6NetManager" }));
            Assert.That(info["config"]?["tickRate"]?.Value<uint>(), Is.EqualTo(30u), info.ToString());
            Assert.That(info["config"]?["networkTopology"]?.ToString(), Is.EqualTo("ClientServer"));
        }

        [Test]
        public void ConfigureManager_ValidTopology_AppliesAndReadsBackViaGetManagerInfo()
        {
            Ok(Run("netcode", new JObject { ["action"] = "setup", ["name"] = "R6NetManager" }));

            var configured = Ok(Run("netcode", new JObject
            { ["action"] = "configure",
                ["name"] = "R6NetManager", ["networkTopology"] = "DistributedAuthority", ["tickRate"] = 77,
            }));
            Assert.That(configured["applied"]?["networkTopology"]?.ToString(), Is.EqualTo("DistributedAuthority"), configured.ToString());
            Assert.That(configured["applied"]?["tickRate"]?.Value<uint>(), Is.EqualTo(77u));

            var info = Ok(Run("netcode", new JObject { ["action"] = "get_info", ["name"] = "R6NetManager" }));
            Assert.That(info["config"]?["networkTopology"]?.ToString(), Is.EqualTo("DistributedAuthority"), info.ToString());
            Assert.That(info["config"]?["tickRate"]?.Value<uint>(), Is.EqualTo(77u));
        }

        [Test]
        public void AddNetworkRigidbody_ThreeD_RequiresRigidbodyAndNetworkObject()
        {
            Ok(Run("gameobject", new JObject { ["action"] = "create", ["name"] = "R6NetRb3D" }));
            Ok(Run("component", new JObject { ["action"] = "add", ["name"] = "R6NetRb3D", ["componentType"] = "Rigidbody" }));
            Ok(Run("netcode_object", new JObject { ["action"] = "add_component", ["name"] = "R6NetRb3D" }));

            var result = Ok(Run("netcode_object", new JObject { ["action"] = "add_rigidbody", ["name"] = "R6NetRb3D" }));
            Assert.That(result["success"]?.Value<bool>(), Is.True, result.ToString());
            Assert.That(result["type"]?.ToString(), Is.EqualTo("NetworkRigidbody"));
            Assert.That(ComponentNamed(Find("R6NetRb3D"), "NetworkRigidbody"), Is.Not.Null);
        }

        [Test]
        public void AddNetworkRigidbody_TwoD_UsesRigidbody2DVariant()
        {
            Ok(Run("gameobject", new JObject { ["action"] = "create", ["name"] = "R6NetRb2D" }));
            Ok(Run("component", new JObject { ["action"] = "add", ["name"] = "R6NetRb2D", ["componentType"] = "Rigidbody2D" }));
            Ok(Run("netcode_object", new JObject { ["action"] = "add_component", ["name"] = "R6NetRb2D" }));

            var result = Ok(Run("netcode_object", new JObject
            { ["action"] = "add_rigidbody",
                ["name"] = "R6NetRb2D", ["useRigidbody2D"] = true,
            }));
            Assert.That(result["success"]?.Value<bool>(), Is.True, result.ToString());
            Assert.That(result["type"]?.ToString(), Is.EqualTo("NetworkRigidbody2D"));
            Assert.That(ComponentNamed(Find("R6NetRb2D"), "NetworkRigidbody2D"), Is.Not.Null);
        }

        [Test]
        public void AddNetworkAnimator_RequiresAnimatorAndNetworkObject()
        {
            Ok(Run("gameobject", new JObject { ["action"] = "create", ["name"] = "R6NetAnim" }));
            Ok(Run("component", new JObject { ["action"] = "add", ["name"] = "R6NetAnim", ["componentType"] = "Animator" }));
            Ok(Run("netcode_object", new JObject { ["action"] = "add_component", ["name"] = "R6NetAnim" }));

            var result = Ok(Run("netcode_object", new JObject { ["action"] = "add_animator", ["name"] = "R6NetAnim" }));
            Assert.That(result["success"]?.Value<bool>(), Is.True, result.ToString());
            Assert.That(ComponentNamed(Find("R6NetAnim"), "NetworkAnimator"), Is.Not.Null);
        }

        [Test]
        public void AddNetworkObject_EntityId_ReachesTheSecondOfTwoSameNameObjects()
        {
            var first = new GameObject("R6NetTwin");
            var second = new GameObject("R6NetTwin");
            GameObjectFinder.InvalidateCache();

            Ok(Run("netcode_object", new JObject { ["action"] = "add_component", ["entityId"] = UnityObjectIdUtility.GetEntityId(second) }));

            Assert.That(ComponentNamed(second, "NetworkObject"), Is.Not.Null);
            Assert.That(ComponentNamed(first, "NetworkObject"), Is.Null);
        }

        [Test]
        public void SetDebugSimulator_ReturnsStructuredErrorAndLeavesUnityTransportUntouched()
        {
            // UnityTransport.SetDebugSimulatorParameters is a silent no-op from NGO 2.2.0 (an Obsolete error in 3.x); the skill must say so instead of reporting success.
            Ok(Run("netcode", new JObject { ["action"] = "setup", ["name"] = "R6NetManager" }));
            var transport = ComponentNamed(Find("R6NetManager"), "UnityTransport");
            var fields = new[] { "PacketDelayMS", "PacketJitterMS", "PacketDropRate" };
            var before = Member(transport, "DebugSimulator");
            var valuesBefore = fields.Select(f => Member(before, f)).ToArray();

            var result = Run("netcode", new JObject
            { ["action"] = "simulator",
                ["name"] = "R6NetManager", ["packetDelay"] = 120, ["packetJitter"] = 15, ["dropRate"] = 7,
            });

            AssertError(result);
            var text = result.ToString(Formatting.None);
            Assert.That(result["errorCode"]?.ToString(), Is.EqualTo("SKILL_ERROR"), text);
            Assert.That(text, Does.Contain("com.unity.multiplayer.tools"), text);
            Assert.That(result["suggestedFixes"], Is.Not.Null, text);

            var after = Member(transport, "DebugSimulator");
            Assert.That(fields.Select(f => Member(after, f)).ToArray(), Is.EqualTo(valuesBefore), text);
        }
    }
}

// Producer:Betsy
