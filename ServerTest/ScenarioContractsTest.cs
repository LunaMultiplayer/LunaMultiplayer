using LmpCommon.Message.Data.ShareProgress;
using LunaConfigNode.CfgNode;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Server.System.Scenario;
using System.Linq;
using System.Text;

namespace ServerTest
{
    [TestClass]
    public class ScenarioContractsTest
    {
        private const string GuidA = "11111111-1111-1111-1111-111111111111";
        private const string GuidB = "22222222-2222-2222-2222-222222222222";

        private static string Contract(string nodeName, string guid, string state) =>
            $"{nodeName}\n{{\nguid = {guid}\ntype = PartTest\nstate = {state}\n}}\n";

        private static ConfigNode Scenario(string contracts, string extraRootNodes = "") =>
            new ConfigNode($"name = ContractSystem\nCONTRACTS\n{{\n{contracts}}}\n{extraRootNodes}") { Name = "ContractSystem" };

        private static ContractInfo Update(string guid, string state)
        {
            //KSP sends each contract as an unnamed node wrapped in braces
            var data = Encoding.UTF8.GetBytes($"{{\nguid = {guid}\ntype = PartTest\nstate = {state}\n}}");
            return new ContractInfo { Data = data, NumBytes = data.Length };
        }

        /// <summary>
        /// Describes every child of CONTRACTS as "node name|guid|state". The scenario is serialized and
        /// parsed again first, so the tests check what would be written to disk.
        /// </summary>
        private static string[] SavedContracts(ConfigNode scenario)
        {
            return new ConfigNode(scenario.ToString()).GetNode("CONTRACTS").Value.GetAllNodes()
                .Select(n => $"{n.Name}|{n.GetValue("guid").Value}|{n.GetValue("state").Value}")
                .ToArray();
        }

        [DataTestMethod]
        [DataRow("Completed")]
        [DataRow("Cancelled")]
        [DataRow("DeadlineExpired")]
        [DataRow("Failed")]
        [DataRow("Withdrawn")]
        public void ApplyContractUpdates_FinishedContractReplacesActiveOne(string state)
        {
            var scenario = Scenario(Contract("CONTRACT", GuidA, "Active") + Contract("CONTRACT", GuidB, "Active"));

            ScenarioDataUpdater.ApplyContractUpdates(scenario, new[] { Update(GuidA, state) });

            CollectionAssert.AreEquivalent(
                new[] { $"CONTRACT_FINISHED|{GuidA}|{state}", $"CONTRACT|{GuidB}|Active" },
                SavedContracts(scenario));
        }

        [TestMethod]
        public void ApplyContractUpdates_CreatesMissingContractsNode()
        {
            var scenario = new ConfigNode("name = ContractSystem\n") { Name = "ContractSystem" };

            ScenarioDataUpdater.ApplyContractUpdates(scenario, new[] { Update(GuidA, "Active") });

            CollectionAssert.AreEqual(new[] { $"CONTRACT|{GuidA}|Active" }, SavedContracts(scenario));
        }

        [TestMethod]
        public void MigrateContractsScenario_LeavesCorrectSaveUnchanged()
        {
            var scenario = Scenario(Contract("CONTRACT", GuidA, "Active") + Contract("CONTRACT_FINISHED", GuidB, "Completed"));
            var before = scenario.ToString();

            ScenarioDataUpdater.MigrateContractsScenario(scenario);

            Assert.AreEqual(before, scenario.ToString());
        }

        [TestMethod]
        public void MigrateContractsScenario_PrefersFinishedCopyOfDuplicateContract()
        {
            var scenario = Scenario(Contract("CONTRACT", GuidA, "Active") + Contract("CONTRACT_FINISHED", GuidA, "Completed"));

            ScenarioDataUpdater.MigrateContractsScenario(scenario);

            CollectionAssert.AreEqual(new[] { $"CONTRACT_FINISHED|{GuidA}|Completed" }, SavedContracts(scenario));
        }

        [TestMethod]
        public void MigrateContractsScenario_FlattensLegacyFinishedParent()
        {
            var legacyParent = $"CONTRACTS_FINISHED\n{{\n{Contract("CONTRACT", GuidB, "Completed")}}}\n";
            var scenario = Scenario(Contract("CONTRACT", GuidA, "Active"), legacyParent);

            ScenarioDataUpdater.MigrateContractsScenario(scenario);

            CollectionAssert.AreEquivalent(
                new[] { $"CONTRACT|{GuidA}|Active", $"CONTRACT_FINISHED|{GuidB}|Completed" },
                SavedContracts(scenario));
            Assert.IsNull(new ConfigNode(scenario.ToString()).GetNode("CONTRACTS_FINISHED"));
        }
    }
}
