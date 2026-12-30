using LmpClient.Base;
using LmpClient.Harmony;
using LmpClient.Systems.Lock;
using LmpClient.Systems.SettingsSys;
using LmpClient.Systems.ShareScienceSubject;
using LmpClient.Utilities;
using LmpClient.VesselUtilities;
using System;
using System.IO;
using System.Text;

namespace LmpClient.Systems.VesselProtoSys
{
    public class VesselProtoEvents : SubSystem<VesselProtoSystem>
    {
        /// <summary>
        /// When stop warping, spawn the missing vessels
        /// </summary>
        public void WarpStopped()
        {
            System.CheckVesselsToLoad();
        }

        /// <summary>
        /// Sends our vessel just when we start the flight
        /// </summary>
        public void FlightReady()
        {
            if (VesselCommon.IsSpectating || FlightGlobals.ActiveVessel == null || FlightGlobals.ActiveVessel.id == Guid.Empty)
                return;

            System.MessageSender.SendVesselMessage(FlightGlobals.ActiveVessel, true, BuildFlightReadyReason());
        }

        /// <summary>
        /// Produce a reason string for the initial flight-ready send. When possible we surface the
        /// editor facility (VAB/SPH) so the audit log reads "VAB Launch" / "SPH Launch"; otherwise
        /// we fall back to a generic phrase that still identifies the event.
        /// </summary>
        private static string BuildFlightReadyReason()
        {
            try
            {
                // EditorDriver.editorFacility is set when entering flight from the editor (launch).
                // It will be "None" for other paths (scene switches, load from tracking station, etc.).
                var facility = EditorDriver.editorFacility;
                if (facility == EditorFacility.VAB) return "VAB Launch";
                if (facility == EditorFacility.SPH) return "SPH Launch";
            }
            catch
            {
                // Defensive: EditorDriver is static KSP state and should never throw, but we don't
                // want a reason-string hiccup to break vessel replication.
            }

            return "Flight ready";
        }

        /// <summary>
        /// Event called when switching scene and before reaching the other scene
        /// </summary>
        internal void OnSceneRequested(GameScenes requestedScene)
        {
            if (HighLogic.LoadedSceneIsFlight && requestedScene != GameScenes.FLIGHT && !VesselCommon.IsSpectating)
            {
                //When quitting flight send the active vessel and flush snapshots already queued for split vessels.
                VesselProtoSystem.Singleton.MessageSender.SendVesselMessage(FlightGlobals.ActiveVessel, reason: "Leaving flight scene");
                VesselProtoSystem.Singleton.FlushQueuedVesselMessages("Leaving flight scene (queued snapshot)");
            }
        }

        /// <summary>
        /// Triggered when transmitting science. Science experiment is stored in the vessel so send the definition to the server
        /// </summary>
        public void TriggeredDataTransmission(ScienceData science, Vessel vessel, bool data)
        {
            if (FlightGlobals.ActiveVessel != null && !VesselCommon.IsSpectating)
            {
                //We must send the science subject aswell!
                var subject = ResearchAndDevelopment.GetSubjectByID(science.subjectID);
                if (subject != null)
                {
                    LunaLog.Log("Detected a experiment transmission. Sending vessel definition to the server");
                    System.MessageSender.SendVesselMessage(FlightGlobals.ActiveVessel, true, "Science transmitted");

                    ShareScienceSubjectSystem.Singleton.MessageSender.SendScienceSubjectMessage(subject);
                }
            }
        }

        /// <summary>
        /// Triggered when storing science. Science experiment is stored in the vessel so send the definition to the server
        /// </summary>
        public void ExperimentStored(ScienceData science)
        {
            if (FlightGlobals.ActiveVessel != null && !VesselCommon.IsSpectating)
            {
                //We must send the science subject aswell!
                var subject = ResearchAndDevelopment.GetSubjectByID(science.subjectID);
                if (subject != null)
                {
                    LunaLog.Log("Detected a experiment stored. Sending vessel definition to the server");
                    System.MessageSender.SendVesselMessage(FlightGlobals.ActiveVessel, true, "Science stored");

                    ShareScienceSubjectSystem.Singleton.MessageSender.SendScienceSubjectMessage(subject);
                }
            }
        }

        /// <summary>
        /// Triggered when resetting a experiment. Science experiment is stored in the vessel so send the definition to the server
        /// </summary>
        public void ExperimentReset(Vessel data)
        {
            if (FlightGlobals.ActiveVessel != null && !VesselCommon.IsSpectating)
            {
                LunaLog.Log("Detected a experiment reset. Sending vessel definition to the server");
                System.MessageSender.SendVesselMessage(FlightGlobals.ActiveVessel, true, "Experiment reset");
            }
        }

        public void PartUndocked(Part part, DockedVesselInfo dockedInfo, Vessel originalVessel)
        {
            if (VesselCommon.IsSpectating) return;

            //Quarantine both vessel ids to avoid applying stale proto updates during local rewrites.
            LocalTopologyTracker.RecordMutation(part?.vessel?.id ?? Guid.Empty);
            LocalTopologyTracker.RecordMutation(originalVessel?.id ?? Guid.Empty);

            if (!LockSystem.LockQuery.UpdateLockBelongsToPlayer(originalVessel.id, SettingsSystem.CurrentSettings.PlayerName)) return;

            System.DelayedSendVesselMessage(part.vessel.id, 0.5f, reason: "Part undocked (new vessel)");

            //As this method can be called several times in a short period (when staging) we delay the sending of the final vessel
            System.DelayedSendVesselMessage(originalVessel.id, 0.5f, reason: "Part undocked");
        }

        public void PartDecoupled(Part part, float breakForce, Vessel originalVessel)
        {
            if (VesselCommon.IsSpectating || originalVessel == null) return;

            //Quarantine both vessel ids; local topology changes can arrive in bursts.
            LocalTopologyTracker.RecordMutation(part?.vessel?.id ?? Guid.Empty);
            LocalTopologyTracker.RecordMutation(originalVessel.id);

            if (!LockSystem.LockQuery.UpdateLockBelongsToPlayer(originalVessel.id, SettingsSystem.CurrentSettings.PlayerName)) return;

            if (AttachmentDecoupleScope.IsActive)
                System.DelayedSendVesselMessage(part.vessel.id, 0.5f, reason: "Part decoupled (new vessel)");
            else
                System.MessageSender.SendVesselMessage(part.vessel, reason: "Part decoupled (new vessel)");

            //As this method can be called several times in a short period (when staging) we delay the sending of the final vessel
            System.DelayedSendVesselMessage(originalVessel.id, 0.5f, reason: "Part decoupled");
        }

        public void PartCoupled(Part partFrom, Part partTo, Guid removedVesselId)
        {
            if (VesselCommon.IsSpectating) return;

            //Quarantine both surviving and removed ids to block stale resurrection updates.
            LocalTopologyTracker.RecordMutation(partFrom?.vessel?.id ?? Guid.Empty);
            LocalTopologyTracker.RecordMutation(removedVesselId);

            //If neither the vessel 1 or vessel2 locks belong to us, ignore the coupling
            if (!LockSystem.LockQuery.UpdateLockBelongsToPlayer(partFrom.vessel.id, SettingsSystem.CurrentSettings.PlayerName) &&
                !LockSystem.LockQuery.UpdateLockBelongsToPlayer(removedVesselId, SettingsSystem.CurrentSettings.PlayerName)) return;

            System.MessageSender.SendVesselMessage(partFrom.vessel, reason: "Parts coupled");
        }

        /// <summary>
        /// Re-sends vessel proto when a maneuver node is added.
        /// </summary>
        public void ManeuverNodeAdded(Vessel vessel, PatchedConicSolver solver)
        {
            if (VesselCommon.IsSpectating) return;
            if (!LockSystem.LockQuery.UpdateLockBelongsToPlayer(vessel.id, SettingsSystem.CurrentSettings.PlayerName)) return;

            System.MessageSender.SendVesselMessage(vessel);
            WriteManeuverLog("ADDED", vessel, solver);
        }

        /// <summary>
        /// Re-sends vessel proto when a maneuver node is removed.
        /// </summary>
        public void ManeuverNodeRemoved(Vessel vessel, PatchedConicSolver solver)
        {
            if (VesselCommon.IsSpectating) return;
            if (!LockSystem.LockQuery.UpdateLockBelongsToPlayer(vessel.id, SettingsSystem.CurrentSettings.PlayerName)) return;

            System.MessageSender.SendVesselMessage(vessel);
            WriteManeuverLog("REMOVED", vessel, solver);
        }

        /// <summary>
        /// Appends maneuver-node diagnostics to LMP_ManeuverNodes.log.
        /// </summary>
        private static void WriteManeuverLog(string action, Vessel vessel, PatchedConicSolver solver)
        {
            try
            {
                var logPath = KSPUtil.ApplicationRootPath + "LMP_ManeuverNodes.log";
                var now = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss UTC");
                var currentUT = Planetarium.GetUniversalTime();
                var nodes = solver.maneuverNodes;
                var sb = new StringBuilder();

                if (nodes.Count == 0)
                {
                    sb.AppendLine($"[{now}] {action} | Vessel: {vessel.vesselName} | Flight plan now empty");
                }
                else
                {
                    for (int i = 0; i < nodes.Count; i++)
                    {
                        var node = nodes[i];
                        var timeUntil = node.UT - currentUT;
                        var ts = TimeSpan.FromSeconds(Math.Max(0, timeUntil));
                        var dv = node.DeltaV;
                        var dvMag = dv.magnitude;
                        sb.AppendLine(
                            $"[{now}] {action} | Vessel: {vessel.vesselName} | " +
                            $"Node {i + 1}/{nodes.Count} | Burn UT: {node.UT:F1} | " +
                            $"T-: {(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2} ({timeUntil:F1}s) | " +
                            $"ΔV: {dvMag:F2} m/s | Pro: {dv.z:F2} | Nor: {dv.y:F2} | Rad: {dv.x:F2}");
                    }
                }

                File.AppendAllText(logPath, sb.ToString());
            }
            catch (Exception e)
            {
                LunaLog.LogError($"[LMP]: Error writing maneuver log: {e}");
            }
        }
    }
}
