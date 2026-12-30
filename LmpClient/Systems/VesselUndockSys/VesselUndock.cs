using LmpClient.Extensions;
using LmpClient.Systems.Lock;
using LmpClient.Systems.VesselPositionSys;
using LmpClient.Systems.VesselProtoSys;
using LmpClient.VesselUtilities;
using System;

namespace LmpClient.Systems.VesselUndockSys
{
    /// <summary>
    /// Class that maps a message class to a system class. This way we avoid the message caching issues
    /// </summary>
    public class VesselUndock
    {
        #region Fields and Properties

        public double GameTime;
        public Guid VesselId;

        public uint PartFlightId;
        public Guid NewVesselId;

        public DockedVesselInfo DockedInfo;

        #endregion

        public void ProcessUndock()
        {
            if (NewVesselId == Guid.Empty || NewVesselId == VesselId)
            {
                LunaLog.LogWarning($"[LMP]: Skipping remote undock with invalid new vessel ID {NewVesselId} for {VesselId}");
                return;
            }

            if (!VesselCommon.DoVesselChecks(VesselId))
                return;

            if (FlightGlobals.FindVessel(NewVesselId) != null)
            {
                LunaLog.LogWarning($"[LMP]: Skipping remote undock: new vessel {NewVesselId} already exists");
                return;
            }

            var vessel = FlightGlobals.FindVessel(VesselId);
            if (vessel == null)
            {
                LunaLog.LogWarning($"[LMP]: Skipping remote undock: vessel {VesselId} is unavailable");
                return;
            }

            var protoPart = vessel.protoVessel.GetProtoPart(PartFlightId);
            if (protoPart != null)
            {
                if (protoPart.partRef)
                {
                    if (protoPart.partRef.vessel != vessel)
                    {
                        LunaLog.LogWarning($"[LMP]: Skipping remote undock: part {PartFlightId} is not on vessel {VesselId}");
                        return;
                    }

                    var dockingNode = FindDockingNodeForSplit(protoPart.partRef, out var dockingPartner);
                    var originalNodeLink = dockingNode?.otherNode;
                    var originalPartnerLink = dockingPartner?.otherNode;
                    var previousIgnoreEvents = VesselUndockSystem.Singleton.IgnoreEvents;
                    var previousManuallyUndockingVesselId = VesselUndockSystem.Singleton.ManuallyUndockingVesselId;
                    VesselUndockSystem.Singleton.ManuallyUndockingVesselId = protoPart.partRef.vessel.id;
                    VesselUndockSystem.Singleton.IgnoreEvents = true;
                    try
                    {
                        protoPart.partRef.Undock(DockedInfo);
                        if (protoPart.partRef.vessel == null || protoPart.partRef.vessel == vessel)
                        {
                            LunaLog.LogWarning($"[LMP]: Remote undock did not split vessel {VesselId}, part {PartFlightId}");
                            return;
                        }

                        protoPart.partRef.vessel.id = NewVesselId;
                        LocalTopologyTracker.RecordMutation(VesselId);
                        LocalTopologyTracker.RecordMutation(NewVesselId);
                        if (dockingNode != null && dockingNode.part == protoPart.partRef &&
                            dockingPartner != null && dockingPartner.part != null &&
                            dockingNode.otherNode == originalNodeLink &&
                            dockingPartner.otherNode == originalPartnerLink &&
                            dockingPartner.part.vessel == vessel &&
                            HasReplayDockingState(dockingNode) && HasReplayDockingState(dockingPartner))
                        {
                            dockingNode.otherNode = dockingPartner;
                            dockingPartner.otherNode = dockingNode;
                            try
                            {
                                dockingNode.OnOtherNodeUndock();
                                dockingPartner.OnOtherNodeUndock();
                            }
                            catch (Exception exception)
                            {
                                LunaLog.LogError($"[LMP]: Could not update docking FSMs after remote undock: {exception}");
                            }
                        }
                        else
                        {
                            foreach (var node in protoPart.partRef.FindModulesImplementing<ModuleDockingNode>())
                            {
                                if (!HasReplayDockingState(node)) continue;
                                LunaLog.LogWarning($"[LMP]: Remote undock part {PartFlightId} on vessel {VesselId} has no verified docking-node pair; FSM replay skipped");
                                break;
                            }
                        }
                        LockSystem.Singleton.FireVesselLocksEvents(NewVesselId);
                        protoPart.partRef.vessel.SetImmortal(true);
                        VesselPositionSystem.Singleton.ForceUpdateVesselPosition(NewVesselId);
                    }
                    finally
                    {
                        VesselUndockSystem.Singleton.IgnoreEvents = previousIgnoreEvents;
                        VesselUndockSystem.Singleton.ManuallyUndockingVesselId = previousManuallyUndockingVesselId;
                    }
                }
                else
                {
                    LunaLog.LogWarning($"[LMP]: Skipping remote undock: part {PartFlightId} on vessel {VesselId} is not loaded");
                }
            }
            else
            {
                LunaLog.LogWarning($"[LMP]: Skipping remote undock: part {PartFlightId} was not found on vessel {VesselId}");
            }
        }

        private static ModuleDockingNode FindDockingNodeForSplit(Part part, out ModuleDockingNode partner)
        {
            partner = null;
            if (part?.parent == null) return null;

            ModuleDockingNode match = null;
            foreach (var node in part.FindModulesImplementing<ModuleDockingNode>())
            {
                var candidate = DockingPortUtil.FindPartnerFromPartTree(node);
                if (!HasReplayDockingState(node) || !HasReplayDockingState(candidate) ||
                    candidate.part != part.parent ||
                    (node.otherNode != null && node.otherNode != candidate) ||
                    (candidate.otherNode != null && candidate.otherNode != node))
                    continue;

                if (match != null)
                {
                    partner = null;
                    return null;
                }
                match = node;
                partner = candidate;
            }

            return match;
        }

        private static bool HasReplayDockingState(ModuleDockingNode node)
        {
            if (node?.fsm == null || node.state == "PreAttached" || node.sameVesselDockJoint != null) return false;
            var state = node.fsm.currentStateName;
            return state == "Docked (docker)" || state == "Docked (dockee)";
        }
    }
}
