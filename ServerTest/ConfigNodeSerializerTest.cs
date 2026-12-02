using LunaConfigNode.CfgNode;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Server.Utilities;

namespace ServerTest
{
    /// <summary>
    /// ConfigNodeSerializer must produce exactly the same text as LunaConfigNode's own
    /// ConfigNode.ToString(), since clients and the scenario files on disk depend on that format.
    /// If a LunaConfigNode update changes its writer, these tests should fail.
    /// </summary>
    [TestClass]
    public class ConfigNodeSerializerTest
    {
        private const string DeeplyNestedScenario = @"
name = KerbalConstructionTimeData
scene = 6, 7, 8
KSC
{
    KSCName = Stock
    SPHList
    {
        KCTVessel
        {
            shipName = Test Plane
            shipID = 7551ddc8-ff18-4a99-9459-fb3e22ff0ee5
            ShipNode
            {
                ship = Test Plane
                PART
                {
                    part = wing_1
                    MODULE
                    {
                        name = ModuleControlSurface
                        EVENTS
                        {
                            ToggleAction
                            {
                                active = True
                            }
                        }
                        ACTIONS
                        {
                        }
                    }
                }
                PART
                {
                    part = wing_2
                }
            }
        }
        KCTVessel
        {
            shipName = Same Name
        }
        KCTVessel
        {
            shipName = Same Name
        }
    }
    EmptyList
    {
    }
}
TechList
{
}";

        private static void AssertMatchesLibrary(ConfigNode node)
        {
            Assert.AreEqual(node.ToString(), ConfigNodeSerializer.Serialize(node));
        }

        [TestMethod]
        public void Serialize_DeeplyNestedScenario_MatchesLibraryWriter()
        {
            AssertMatchesLibrary(new ConfigNode(DeeplyNestedScenario) { Name = "KerbalConstructionTimeData" });
        }

        [TestMethod]
        public void Serialize_RootWithOnlyValues_MatchesLibraryWriter()
        {
            AssertMatchesLibrary(new ConfigNode("name = Funding\nfunds = 12345.6\n") { Name = "Funding" });
        }

        [TestMethod]
        public void Serialize_LastRootValueWithTrailingSpaces_IsTrimmedLikeLibraryWriter()
        {
            // The parser trims values, so build the node directly to get trailing whitespace.
            var node = new ConfigNode("Scenario", null);
            node.CreateValue(new CfgNodeValue<string, string>("name", "Scenario"));
            node.CreateValue(new CfgNodeValue<string, string>("note", "trailing   "));

            AssertMatchesLibrary(node);
            Assert.IsFalse(ConfigNodeSerializer.Serialize(node).EndsWith(" "));
        }

        [TestMethod]
        public void Serialize_TrailingSpacesInsideChildNode_AreKept()
        {
            var root = new ConfigNode("Scenario", null);
            var child = new ConfigNode("CHILD", root);
            child.CreateValue(new CfgNodeValue<string, string>("note", "trailing   "));
            root.AddNode(child);

            AssertMatchesLibrary(root);
            StringAssert.Contains(ConfigNodeSerializer.Serialize(root), "note = trailing   ");
        }

        [TestMethod]
        public void Serialize_NodesAddedProgrammatically_MatchesLibraryWriter()
        {
            // Scenario updaters build and replace nodes in code rather than parsing them.
            var scenario = new ConfigNode("name = ContractSystem\n") { Name = "ContractSystem" };
            var contracts = new ConfigNode("CONTRACTS", scenario);
            scenario.AddNode(contracts);

            var contract = new ConfigNode("CONTRACT", contracts);
            contract.CreateValue(new CfgNodeValue<string, string>("guid", "abc"));
            contracts.AddNode(contract);

            var replacement = new ConfigNode("CONTRACT_FINISHED", contracts);
            replacement.CreateValue(new CfgNodeValue<string, string>("guid", "abc"));
            replacement.CreateValue(new CfgNodeValue<string, string>("state", "Completed"));
            contracts.ReplaceNode(contract, replacement);

            AssertMatchesLibrary(scenario);
        }

        [TestMethod]
        public void Serialize_EmptyNode_MatchesLibraryWriter()
        {
            AssertMatchesLibrary(new ConfigNode(string.Empty) { Name = "Empty" });
        }

        [TestMethod]
        public void Serialize_Null_ReturnsEmptyString()
        {
            Assert.AreEqual(string.Empty, ConfigNodeSerializer.Serialize(null));
        }
    }
}
