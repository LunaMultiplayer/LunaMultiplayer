using System.Collections.Generic;
using System.Linq;

namespace LmpClient.VesselUtilities
{
    /// <summary>
    /// Utility for validating and recovering docking port FSM states.
    /// Inspired by DockRotate's DockingStateChecker and KML's KmlPartDock_Repair.
    /// </summary>
    public static class DockingPortUtil
    {
        /// <summary>
        /// FSM states that indicate the port is in a stable docked configuration.
        /// </summary>
        private static readonly string[] DockedStates =
        {
            "Docked (docker)",
            "Docked (dockee)",
            "Docked (same vessel)",
            "PreAttached"
        };

        /// <summary>
        /// Transient FSM states that may occur due to partial operations or proto reloads.
        /// These can potentially be recovered by resetting the FSM.
        /// </summary>
        private static readonly string[] RecoverableTransientStates =
        {
            "Disengage",
            "Acquire",
            "Acquire (dockee)"
        };

        /// <summary>
        /// Check if a docking port FSM is in a valid docked state.
        /// </summary>
        public static bool IsInDockedState(ModuleDockingNode node)
        {
            if (node?.fsm == null) return false;
            var state = node.fsm.currentStateName;
            return !string.IsNullOrEmpty(state) && DockedStates.Contains(state);
        }

        private static bool HasDockedPairState(ModuleDockingNode node)
        {
            return node?.fsm != null &&
                   ((node.state != "PreAttached" && DockedStates.Contains(node.state)) ||
                    (node.fsm.currentStateName != "PreAttached" && DockedStates.Contains(node.fsm.currentStateName)));
        }

        private static bool IsPreAttached(ModuleDockingNode node)
        {
            return node?.state == "PreAttached" || node?.fsm?.currentStateName == "PreAttached";
        }

        /// <summary>
        /// Check if a docking port FSM is in a recoverable transient state
        /// (stuck mid-transition due to timing/proto reload issues).
        /// </summary>
        public static bool IsInRecoverableTransientState(ModuleDockingNode node)
        {
            if (node?.fsm == null) return false;
            var state = node.fsm.currentStateName;
            return !string.IsNullOrEmpty(state) && RecoverableTransientStates.Contains(state);
        }

        /// <summary>
        /// Find an unambiguous partner using attachment evidence or a live same-vessel joint.
        /// </summary>
        public static ModuleDockingNode FindPartnerFromPartTree(ModuleDockingNode node)
        {
            var candidate = FindPartnerFromPartTreeOneSided(node);
            return candidate != null && FindPartnerFromPartTreeOneSided(candidate) == node ? candidate : null;
        }

        private static ModuleDockingNode FindPartnerFromPartTreeOneSided(ModuleDockingNode node)
        {
            if (node?.part == null || node.vessel == null) return null;

            var linkedNode = node.otherNode;
            if (linkedNode?.part != null && linkedNode != node && linkedNode.part != node.part && linkedNode.vessel == node.vessel &&
                linkedNode.otherNode == node &&
                (node.sameVesselDockJoint != null || linkedNode.sameVesselDockJoint != null))
                return linkedNode;

            var adjacentParts = new HashSet<Part>();
            var referencePart = GetReferenceAttachedPart(node);
            if (referencePart != null) adjacentParts.Add(referencePart);
            if (node.part.parent != null)
                adjacentParts.Add(node.part.parent);
            if (node.part.children != null)
                foreach (var child in node.part.children)
                    if (child != null)
                        adjacentParts.Add(child);

            var mutual = new List<ModuleDockingNode>();
            var identified = new List<ModuleDockingNode>();
            foreach (var part in adjacentParts)
            {
                if (part == node.part || part.vessel != node.vessel) continue;
                if (referencePart != null && referencePart != part) continue;
                foreach (var candidate in part.FindModulesImplementing<ModuleDockingNode>())
                {
                    var reversePart = GetReferenceAttachedPart(candidate);
                    if ((referencePart != part && IsBottomOrSurfaceAttachedTo(node.part, part)) ||
                        (reversePart != node.part && IsBottomOrSurfaceAttachedTo(part, node.part)))
                        continue;
                    if ((reversePart != null && reversePart != node.part) ||
                        (candidate.sameVesselDockJoint != null && candidate.otherNode != node))
                        continue;
                    if (referencePart == part && reversePart == node.part)
                        mutual.Add(candidate);
                    else if ((referencePart == part || reversePart == node.part ||
                              (part == node.part.parent && !IsBottomOrSurfaceAttachedTo(node.part, part)) ||
                              (part.parent == node.part && !IsBottomOrSurfaceAttachedTo(part, node.part))) &&
                             (PointsTo(node, candidate) || PointsTo(candidate, node)))
                        identified.Add(candidate);
                }
            }

            if (mutual.Count == 1) return mutual[0];
            if (mutual.Count > 1) return null;
            return identified.Count == 1 ? identified[0] : null;
        }

        private static Part GetReferenceAttachedPart(ModuleDockingNode node)
        {
            return node?.part != null && !string.IsNullOrEmpty(node.referenceAttachNode)
                ? node.part.FindAttachNode(node.referenceAttachNode)?.attachedPart
                : null;
        }

        private static bool PointsTo(ModuleDockingNode node, ModuleDockingNode candidate)
        {
            if (node?.part == null || candidate?.part == null || node.dockedPartUId == 0 ||
                node.dockedPartUId != candidate.part.flightID)
                return false;
            var candidates = candidate.part.FindModulesImplementing<ModuleDockingNode>();
            return candidates.Count == 1 || candidate.part.Modules.IndexOf(candidate) == node.dockingNodeModuleIndex;
        }

        private static bool IsBottomOrSurfaceAttachedTo(Part part, Part other)
        {
            if (part.srfAttachNode != null && part.srfAttachNode.attachedPart == other)
                return true;
            var bottomNode = part.FindAttachNode("bottom");
            if (bottomNode != null && bottomNode.attachedPart == other)
                return true;
            return false;
        }

        /// <summary>
        /// Find the partner ModuleDockingNode by searching for a part matching
        /// the given dockedPartUId.  When <paramref name="sameVesselOnly"/> is
        /// provided, only that vessel's parts are searched — this prevents
        /// stale cross-vessel references (left over after undock) from causing
        /// false-positive recovery.
        /// </summary>
        public static ModuleDockingNode FindPartnerByUId(uint dockedPartUId, Vessel sameVesselOnly = null)
        {
            if (dockedPartUId == 0) return null;

            if (sameVesselOnly != null)
            {
                if (sameVesselOnly.parts == null) return null;
                foreach (var part in sameVesselOnly.parts)
                {
                    if (part.flightID == dockedPartUId)
                        return part.FindModulesImplementing<ModuleDockingNode>()?.FirstOrDefault();
                }
                return null;
            }

            foreach (var vessel in FlightGlobals.VesselsLoaded)
            {
                if (vessel?.parts == null) continue;
                foreach (var part in vessel.parts)
                {
                    if (part.flightID == dockedPartUId)
                    {
                        return part.FindModulesImplementing<ModuleDockingNode>()?.FirstOrDefault();
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Determine docker vs dockee roles for a pair. The child in the part tree
        /// is typically the dockee.
        /// </summary>
        private static void InferDockerDockeeRoles(ModuleDockingNode node, ModuleDockingNode partner,
            out string nodeState, out string partnerState)
        {
            if (node.state == "Docked (same vessel)" || node.fsm.currentStateName == "Docked (same vessel)")
            {
                nodeState = "Docked (same vessel)";
                partnerState = "Docked (dockee)";
                return;
            }
            if (partner.state == "Docked (same vessel)" || partner.fsm.currentStateName == "Docked (same vessel)")
            {
                nodeState = "Docked (dockee)";
                partnerState = "Docked (same vessel)";
                return;
            }

            // Check serialized state first — it's often still correct even when FSM is wrong
            if (node.state == "Docked (docker)" || node.state == "Docked (dockee)")
            {
                nodeState = node.state;
                partnerState = (nodeState == "Docked (docker)") ? "Docked (dockee)" : "Docked (docker)";
                return;
            }
            if (partner.state == "Docked (docker)" || partner.state == "Docked (dockee)")
            {
                partnerState = partner.state;
                nodeState = (partnerState == "Docked (docker)") ? "Docked (dockee)" : "Docked (docker)";
                return;
            }
            if (node.fsm.currentStateName == "Docked (docker)" || partner.fsm.currentStateName == "Docked (dockee)")
            {
                nodeState = "Docked (docker)";
                partnerState = "Docked (dockee)";
                return;
            }
            if (node.fsm.currentStateName == "Docked (dockee)" || partner.fsm.currentStateName == "Docked (docker)")
            {
                nodeState = "Docked (dockee)";
                partnerState = "Docked (docker)";
                return;
            }

            // Fall back to part tree hierarchy: parent = docker, child = dockee
            if (node.part?.parent == partner.part)
            {
                nodeState = "Docked (dockee)";
                partnerState = "Docked (docker)";
            }
            else
            {
                nodeState = "Docked (docker)";
                partnerState = "Docked (dockee)";
            }
        }

        /// <summary>
        /// Set up the cross-references between two docking nodes and force their FSMs
        /// to the correct docked states. This must be done BEFORE calling StartFSM
        /// because the "Docked (docker)" OnEnter callback accesses otherNode.
        /// </summary>
        private static bool RecoverDockedPair(ModuleDockingNode node, ModuleDockingNode partner,
            string nodeState, string partnerState, string reason, Vessel vessel)
        {
            if (!LinkDockedPair(node, partner)) return false;

            LunaLog.Log($"[LMP]: Recovering docked pair on {vessel.vesselName}: " +
                $"{node.part?.partName}({node.part?.flightID}) → '{nodeState}', " +
                $"{partner.part?.partName}({partner.part?.flightID}) → '{partnerState}' " +
                $"[{reason}]");

            // Force the FSM states — the docker side first since dockee's OnEnter
            // may reference the docker
            var dockerNode = (nodeState == "Docked (docker)") ? node : partner;
            var dockeeNode = (nodeState == "Docked (docker)") ? partner : node;
            var dockerState = (nodeState == "Docked (docker)") ? nodeState : partnerState;
            var dockeeState = (nodeState == "Docked (docker)") ? partnerState : nodeState;

            if (!IsInDockedState(dockerNode))
            {
                dockerNode.fsm.StartFSM(dockerState);
                LunaLog.Log($"[LMP]: Docker {dockerNode.part?.partName}({dockerNode.part?.flightID}) " +
                    $"FSM → '{dockerNode.fsm.currentStateName}'");
            }

            if (!IsInDockedState(dockeeNode))
            {
                dockeeNode.fsm.StartFSM(dockeeState);
                LunaLog.Log($"[LMP]: Dockee {dockeeNode.part?.partName}({dockeeNode.part?.flightID}) " +
                    $"FSM → '{dockeeNode.fsm.currentStateName}'");
            }

            return true;
        }

        private static bool LinkDockedPair(ModuleDockingNode node, ModuleDockingNode partner)
        {
            if (node?.part == null || node.fsm == null || partner?.part == null || partner.fsm == null ||
                IsPreAttached(node) || IsPreAttached(partner))
                return false;

            node.otherNode = partner;
            partner.otherNode = node;
            node.dockedPartUId = partner.part.flightID;
            partner.dockedPartUId = node.part.flightID;
            node.dockingNodeModuleIndex = partner.part.Modules.IndexOf(partner);
            partner.dockingNodeModuleIndex = node.part.Modules.IndexOf(node);
            return true;
        }

        /// <summary>
        /// Determine the most likely docked state for a port that needs recovery before undocking.
        /// </summary>
        public static string InferDockedStateForUndock(ModuleDockingNode node)
        {
            if (!string.IsNullOrEmpty(node.state) && node.state.StartsWith("Docked"))
                return node.state;

            if (node.otherNode?.fsm != null)
            {
                var otherState = node.otherNode.fsm.currentStateName;
                if (otherState == "Docked (dockee)" || otherState == "Docked (same vessel)")
                    return "Docked (docker)";
                if (otherState == "Docked (docker)")
                    return "Docked (dockee)";
            }

            return "Docked (docker)";
        }

        /// <summary>
        /// Ensure the docking node is in a state where an undock call is valid.
        /// If the node is stuck in a recoverable transient state, this method
        /// attempts to recover it to a docked state before undock proceeds.
        /// </summary>
        public static bool EnsureRecoverableForUndock(ModuleDockingNode node, string context, out string failureReason)
        {
            failureReason = null;

            if (node?.fsm == null)
            {
                failureReason = "docking node or FSM is null";
                return false;
            }

            if (node.fsm.currentStateName == "PreAttached")
            {
                if (GetReferenceAttachedPart(node) != null) return true;
                failureReason = $"preattached port has no attached part in {context}";
                return false;
            }

            var partner = FindPartnerFromPartTree(node);
            if (partner?.fsm == null)
            {
                failureReason = $"no unambiguous docking partner in {context}";
                return false;
            }

            if ((HasDockedPairState(node) || HasDockedPairState(partner)) && node.vessel != null &&
                !IsPreAttached(node) && !IsPreAttached(partner))
            {
                string nodeState, partnerState;
                InferDockerDockeeRoles(node, partner, out nodeState, out partnerState);
                if (RecoverDockedPair(node, partner, nodeState, partnerState,
                        $"pre-undock recovery from fsm='{node.fsm.currentStateName}'", node.vessel) &&
                    IsInDockedState(node))
                    return true;
            }

            failureReason =
                $"unsupported undock state in {context}: '{node.fsm.currentStateName}'";
            return false;
        }

        /// <summary>
        /// Attempt to recover a docking port when its partner is verified.
        /// </summary>
        public static bool TryRecoverToDockedState(ModuleDockingNode node, string targetState)
        {
            if (node?.fsm == null) return false;

            var partner = FindPartnerFromPartTree(node);
            if (partner?.fsm == null || string.IsNullOrEmpty(targetState) ||
                !DockedStates.Contains(targetState) || targetState == "PreAttached")
                return false;

            var currentState = node.fsm.currentStateName;
            LunaLog.Log($"[LMP]: Attempting docking port FSM recovery: '{currentState}' → '{targetState}' " +
                $"on part {node.part?.partName} (flightID: {node.part?.flightID})");

            if (!LinkDockedPair(node, partner)) return false;

            node.fsm.StartFSM(targetState);

            var newState = node.fsm.currentStateName;
            if (newState == targetState)
            {
                LunaLog.Log($"[LMP]: Docking port FSM recovered to '{targetState}'");
                return true;
            }

            LunaLog.LogWarning($"[LMP]: Docking port FSM recovery failed — state is '{newState}' " +
                $"after StartFSM('{targetState}')");
            return false;
        }

        /// <summary>
        /// Check all docking ports on a vessel and fix any whose FSM state doesn't match
        /// their actual docked configuration. Called when a vessel goes off rails (unpacks).
        /// Preserve preattached and ambiguous states; recover verified pairs together.
        /// </summary>
        public static void FixDockingPortFsmStates(Vessel vessel)
        {
            if (vessel == null || !vessel.loaded) return;

            List<ModuleDockingNode> dockingNodes;
            try
            {
                dockingNodes = vessel.FindPartModulesImplementing<ModuleDockingNode>();
            }
            catch
            {
                return;
            }

            if (dockingNodes == null || dockingNodes.Count == 0) return;

            foreach (var node in dockingNodes)
            {
                if (node?.fsm == null) continue;

                if (IsPreAttached(node))
                    continue;

                // Some broken ports are stuck in a docked FSM state even though
                // they have no physical partner (ghost "Undock" button).
                // Validate docked states before skipping.
                if (IsInDockedState(node))
                {
                    var dockedPartner = FindPartnerFromPartTree(node);

                    if (dockedPartner == null || !LinkDockedPair(node, dockedPartner))
                    {
                        LunaLog.LogWarning($"[LMP]: Leaving docked state unchanged without a safe verified partner on {vessel.vesselName}" +
                            $" part {node.part?.partName}" +
                            $" (flightID {node.part?.flightID})" +
                            $" fsm='{node.fsm.currentStateName}'" +
                            $" serialized='{node.state}'" +
                            $" dockedUId={node.dockedPartUId}");
                    }

                    continue;
                }

                var fsmState = node.fsm.currentStateName;
                var serializedState = node.state;

                var partner = FindPartnerFromPartTree(node);

                // If we found a partner, recover both sides together
                if (partner?.fsm != null && !IsPreAttached(partner) &&
                    (HasDockedPairState(node) || HasDockedPairState(partner)))
                {
                    string nodeState, partnerState;
                    InferDockerDockeeRoles(node, partner, out nodeState, out partnerState);
                    RecoverDockedPair(node, partner, nodeState, partnerState,
                        $"serialized='{serializedState}' fsm='{fsmState}' dockedUId={node.dockedPartUId}",
                        vessel);
                    continue;
                }
            }
        }
    }
}
