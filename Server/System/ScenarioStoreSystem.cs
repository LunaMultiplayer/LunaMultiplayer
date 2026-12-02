using LunaConfigNode;
using LunaConfigNode.CfgNode;
using Server.Settings.Structures;
using Server.System.Scenario;
using Server.Utilities;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;

// ReSharper disable InconsistentlySynchronizedField

namespace Server.System
{
    /// <summary>
    /// Here we keep a copy of all the scnarios modules in ConfigNode format and we also save them to files at a specified rate
    /// </summary>
    public static class ScenarioStoreSystem
    {
        public static ConcurrentDictionary<string, ConfigNode> CurrentScenarios = new ConcurrentDictionary<string, ConfigNode>();

        private static readonly object BackupLock = new object();

        /// <summary>
        /// Returns a scenario as text for sending to clients.
        /// Must NOT have outer { } braces — KSP's RecurseFormat treats bare lines as
        /// root-level key-value pairs, which is what ProtoScenarioModule expects.
        /// Wrapping in braces would nest everything in an unnamed child node,
        /// causing node.GetValue("name") to return null on the client.
        /// </summary>
        public static string GetScenarioInConfigNodeFormat(string scenarioName)
        {
            if (!CurrentScenarios.TryGetValue(scenarioName, out var scenario))
                return null;

            return ConfigNodeSerializer.Serialize(scenario);
        }

        /// <summary>
        /// Load the stored scenarios into the dictionary
        /// </summary>
        public static void LoadExistingScenarios(bool createdFromScratch)
        {
            ChangeExistingScenarioFormats();
            lock (BackupLock)
            {
                foreach (var file in Directory.GetFiles(ScenarioSystem.ScenariosPath).Where(f => Path.GetExtension(f) == ScenarioSystem.ScenarioFileFormat))
                {
                    var raw = File.ReadAllText(file).Trim();
                    if (raw.StartsWith("{") && raw.EndsWith("}"))
                        raw = raw.Substring(1, raw.Length - 2);

                    CurrentScenarios.TryAdd(Path.GetFileNameWithoutExtension(file), new ConfigNode(raw) { Name = Path.GetFileNameWithoutExtension(file) });
                }

                // Repair any ContractSystem scenario produced by older LMP builds so
                // that finished missions appear in Mission Control's Archived tab.
                if (CurrentScenarios.TryGetValue("ContractSystem", out var contractsScenario))
                {
                    ScenarioDataUpdater.MigrateContractsScenario(contractsScenario);
                }

                // Strip duplicate crew item entries that older builds (or pre-dedupe
                // sessions) accumulated under each Progress sub-node. Left in place these
                // cause client scene transitions to take 20-30+ seconds because KSP saves
                // the entire scenario on every transition (see issue #542).
                if (CurrentScenarios.TryGetValue("ProgressTracking", out var progressTrackingScenario))
                {
                    ScenarioDataUpdater.MigrateProgressTrackingScenario(progressTrackingScenario);
                }

                if (createdFromScratch)
                {
                    ScenarioDataUpdater.WriteScienceDataToFile(GameplaySettings.SettingsStore.StartingScience);
                    ScenarioDataUpdater.WriteReputationDataToFile(GameplaySettings.SettingsStore.StartingReputation);
                    ScenarioDataUpdater.WriteFundsDataToFile(GameplaySettings.SettingsStore.StartingFunds);
                }
            }
        }

        /// <summary>
        /// Transform OLD Xml scenarios into the new format
        /// TODO: Remove this for next version
        /// </summary>
        public static void ChangeExistingScenarioFormats()
        {
            lock (BackupLock)
            {
                foreach (var file in Directory.GetFiles(ScenarioSystem.ScenariosPath).Where(f => Path.GetExtension(f) == ".xml"))
                {
                    var vesselAsCfgNode = XmlConverter.ConvertToConfigNode(FileHandler.ReadFileText(file));
                    FileHandler.WriteToFile(file.Replace(".xml", ".txt"), vesselAsCfgNode);
                    FileHandler.FileDelete(file);
                }
            }
        }

        /// <summary>
        /// Actually performs the backup of the scenarios to file
        /// </summary>
        public static void BackupScenarios()
        {
            lock (BackupLock)
            {
                var scenariosInXml = CurrentScenarios.ToArray();
                foreach (var scenario in scenariosInXml)
                {
                    FileHandler.WriteToFile(Path.Combine(ScenarioSystem.ScenariosPath, $"{scenario.Key}{ScenarioSystem.ScenarioFileFormat}"), ConfigNodeSerializer.Serialize(scenario.Value));
                }
            }
        }
    }
}
