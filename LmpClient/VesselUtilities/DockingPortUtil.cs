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

        private static bool IsAcquireState(ModuleDockingNode node)
        {
            if (node?.fsm == null) return false;
            var state = node.fsm.currentStateName;
            return state == "Acquire" || state == "Acquire (dockee)";
        }

        private static bool TryRecoverAcquirePair(ModuleDockingNode node, Vessel vessel)
        {
            var partner = node?.otherNode;
            if (partner?.part == null || partner.fsm == null || partner.part == node.part ||
                partner.vessel != node.vessel || partner.otherNode != node ||
                !IsAcquireState(node) || !IsAcquireState(partner))
                return false;

            string nodeState;
            string partnerState;
            if (node.sameVesselDockJoint != null)
            {
                nodeState = "Docked (same vessel)";
                partnerState = "Docked (dockee)";
            }
            else if (partner.sameVesselDockJoint != null)
            {
                nodeState = "Docked (dockee)";
                partnerState = "Docked (same vessel)";
            }
            else if (node.fsm.currentStateName == "Acquire (dockee)" || node.state == "Acquire (dockee)")
            {
                nodeState = "Docked (dockee)";
                partnerState = "Docked (docker)";
            }
            else
            {
                nodeState = "Docked (docker)";
                partnerState = "Docked (dockee)";
            }

            return RecoverDockedPair(node, partner, nodeState, partnerState,
                "reciprocal Acquire pair", vessel);
        }

        private enum DockingRole
        {
            Unknown,
            Docker,
            Dockee
        }

        private static DockingRole GetDockingRole(string state)
        {
            if (state == "Docked (docker)" || state == "Docked (same vessel)") return DockingRole.Docker;
            if (state == "Docked (dockee)") return DockingRole.Dockee;
            return DockingRole.Unknown;
        }

        private static DockingRole GetDockingRole(ModuleDockingNode node)
        {
            var liveRole = GetDockingRole(node.fsm.currentStateName);
            return liveRole != DockingRole.Unknown ? liveRole : GetDockingRole(node.state);
        }

        /// <summary>
        /// Check if a docking port FSM is in a recoverable transient state
        /// (stuck mid-transition due to timing/proto reload issues).
        /// </summary>
        /// <remarks>Retained for plugin compatibility.</remarks>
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
            return candidate != null && FindPartnerFromPartTreeOneSided(candidate) == node &&
                     !HasConflictingPartnerMetadata(node, candidate) && !HasConflictingPartnerMetadata(candidate, node)
                ? candidate
                : null;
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
                    // Bottom and surface links normally attach a port to its own craft, not its docking partner.
                    if (IsStructuralAttachment(node.part, part, referencePart) ||
                        IsStructuralAttachment(part, node.part, reversePart))
                        continue;
                    if ((reversePart != null && reversePart != node.part) ||
                        (candidate.sameVesselDockJoint != null && candidate.otherNode != node))
                        continue;
                    // Require mutual reference nodes, or docking-side attachment backed by an ID or reciprocal live links.
                    if (AreReferenceNodesMutuallyAttached(node.part, part, referencePart, reversePart))
                        mutual.Add(candidate);
                    else if (HasDockSideConnection(node.part, part, referencePart, reversePart) &&
                             (UidPointsToModule(node, candidate) || UidPointsToModule(candidate, node) ||
                              HasReciprocalDockedLinks(node, candidate)))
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

        private static bool AreReferenceNodesMutuallyAttached(Part part, Part candidate,
            Part referencePart, Part reversePart)
        {
            return referencePart == candidate && reversePart == part;
        }

        private static bool IsStructuralAttachment(Part part, Part other, Part referencePart)
        {
            return referencePart != other && IsBottomOrSurfaceAttachedTo(part, other);
        }

        private static bool HasDockSideConnection(Part part, Part candidate, Part referencePart, Part reversePart)
        {
            return referencePart == candidate || reversePart == part ||
                   (candidate == part.parent && !IsBottomOrSurfaceAttachedTo(part, candidate)) ||
                   (candidate.parent == part && !IsBottomOrSurfaceAttachedTo(candidate, part));
        }

        private static bool HasReciprocalDockedLinks(ModuleDockingNode node, ModuleDockingNode candidate)
        {
            if (node?.fsm == null || candidate?.fsm == null || IsPreAttached(node) || IsPreAttached(candidate) ||
                node.otherNode != candidate || candidate.otherNode != node)
                return false;

            var state = node.fsm.currentStateName;
            var candidateState = candidate.fsm.currentStateName;
            return (state == "Docked (docker)" && candidateState == "Docked (dockee)") ||
                   (state == "Docked (dockee)" && candidateState == "Docked (docker)");
        }

        private static bool UidPointsToModule(ModuleDockingNode node, ModuleDockingNode candidate)
        {
            if (node?.part == null || candidate?.part == null || node.dockedPartUId == 0 ||
                node.dockedPartUId != candidate.part.flightID)
                return false;
            var candidates = candidate.part.FindModulesImplementing<ModuleDockingNode>();
            return candidates.Count == 1 || candidate.part.Modules.IndexOf(candidate) == node.dockingNodeModuleIndex;
        }

        private static bool HasConflictingPartnerMetadata(ModuleDockingNode node, ModuleDockingNode candidate)
        {
            if (node.dockedPartUId == 0) return false;
            if (node.dockedPartUId != candidate.part.flightID)
            {
                if (node.vessel?.parts == null) return true;
                return node.vessel.parts.Any(part => part != null && part.flightID == node.dockedPartUId);
            }

            var nodes = candidate.part.FindModulesImplementing<ModuleDockingNode>();
            var index = node.dockingNodeModuleIndex;
            if (nodes == null || nodes.Count <= 1 || index < 0 || index >= candidate.part.Modules.Count)
                return false;

            var recordedNode = candidate.part.Modules[index] as ModuleDockingNode;
            return recordedNode != null && recordedNode != candidate;
        }

        private static bool HasNoClearPartnerEvidence(ModuleDockingNode node)
        {
            if (node?.part == null || node.vessel == null) return false;
            if (node.otherNode?.part != null && node.otherNode.vessel == node.vessel)
                return false;
            if (node.sameVesselDockJoint != null)
                return false;

            if (node.dockedPartUId != 0)
            {
                foreach (var part in node.vessel.parts)
                {
                    if (part != null && part.flightID == node.dockedPartUId)
                        return false;
                }
            }

            var adjacentParts = new HashSet<Part>();
            var referencePart = GetReferenceAttachedPart(node);
            if (referencePart != null) adjacentParts.Add(referencePart);
            if (node.part.parent != null) adjacentParts.Add(node.part.parent);
            foreach (var child in node.part.children)
                if (child != null) adjacentParts.Add(child);

            foreach (var part in adjacentParts)
            {
                if (part?.vessel != node.vessel) continue;
                if (part.FindModulesImplementing<ModuleDockingNode>()?.Count > 0)
                    return false;
            }

            return true;
        }

        private static void ResetDockingNodeToReady(ModuleDockingNode node, Vessel vessel, string reason)
        {
            if (node?.fsm == null) return;

            node.otherNode = null;
            node.dockedPartUId = 0;
            var moduleIndex = node.part?.Modules?.IndexOf(node) ?? -1;
            node.dockingNodeModuleIndex = moduleIndex >= 0 ? moduleIndex : 0;
            node.state = "Ready";
            if (node.fsm.currentStateName != "Ready")
                node.fsm.StartFSM("Ready");

            LunaLog.LogWarning($"[LMP]: Resetting docking node to Ready on {vessel?.vesselName}" +
                $" part {node.part?.partName} (flightID: {node.part?.flightID}) — {reason}");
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
        /// <remarks>Retained for plugin compatibility.</remarks>
        public static ModuleDockingNode FindPartnerByUId(uint dockedPartUId, Vessel sameVesselOnly = null)
        {
            if (dockedPartUId == 0) return null;

            if (sameVesselOnly != null)
            {
                if (sameVesselOnly.parts == null) return null;
                foreach (var part in sameVesselOnly.parts)
                {
                    if (part.flightID == dockedPartUId)
                        return FindOnlyDockingNode(part);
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
                        return FindOnlyDockingNode(part);
                    }
                }
            }

            return null;
        }

        private static ModuleDockingNode FindOnlyDockingNode(Part part)
        {
            var nodes = part.FindModulesImplementing<ModuleDockingNode>();
            return nodes != null && nodes.Count == 1 ? nodes[0] : null;
        }

        /// <summary>
        /// Determine docker and dockee roles from live or serialized docking states.
        /// </summary>
        private static bool TryInferDockingRoles(ModuleDockingNode node, ModuleDockingNode partner,
            out string nodeState, out string partnerState)
        {
            var nodeLiveRole = GetDockingRole(node.fsm.currentStateName);
            var partnerLiveRole = GetDockingRole(partner.fsm.currentStateName);
            if (node.state == "Docked (same vessel)" && nodeLiveRole == DockingRole.Unknown &&
                partnerLiveRole != DockingRole.Docker)
                return TryGetPairStates(node.state, true, out nodeState, out partnerState);
            if (partner.state == "Docked (same vessel)" && partnerLiveRole == DockingRole.Unknown &&
                nodeLiveRole != DockingRole.Docker)
                return TryGetPairStates(partner.state, false, out nodeState, out partnerState);

            return TryGetPairStates(node.fsm.currentStateName, true, out nodeState, out partnerState) ||
                   TryGetPairStates(partner.fsm.currentStateName, false, out nodeState, out partnerState) ||
                   TryGetPairStates(node.state, true, out nodeState, out partnerState) ||
                   TryGetPairStates(partner.state, false, out nodeState, out partnerState);
        }

        private static bool TryGetPairStates(string state, bool belongsToNode,
            out string nodeState, out string partnerState)
        {
            string opposite;
            switch (state)
            {
                // Stock same-vessel capture uses dockee on the other endpoint.
                case "Docked (same vessel)":
                case "Docked (docker)":
                    opposite = "Docked (dockee)";
                    break;
                case "Docked (dockee)":
                    opposite = "Docked (docker)";
                    break;
                default:
                    nodeState = null;
                    partnerState = null;
                    return false;
            }

            nodeState = belongsToNode ? state : opposite;
            partnerState = belongsToNode ? opposite : state;
            return true;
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
            ModuleDockingNode dockerNode;
            ModuleDockingNode dockeeNode;
            string dockerState;
            string dockeeState;

            if (nodeState == "Docked (same vessel)" || partnerState == "Docked (same vessel)")
            {
                dockerNode = nodeState == "Docked (same vessel)" ? node : partner;
                dockeeNode = dockerNode == node ? partner : node;
                dockerState = "Docked (same vessel)";
                dockeeState = "Docked (dockee)";
            }
            else
            {
                dockerNode = nodeState == "Docked (docker)" ? node : partner;
                dockeeNode = nodeState == "Docked (docker)" ? partner : node;
                dockerState = nodeState == "Docked (docker)" ? nodeState : partnerState;
                dockeeState = nodeState == "Docked (docker)" ? partnerState : nodeState;
            }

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
                IsPreAttached(node) || IsPreAttached(partner) ||
                (node.otherNode != null && node.otherNode != partner) ||
                (partner.otherNode != null && partner.otherNode != node))
                return false;

            var nodeRole = GetDockingRole(node);
            var partnerRole = GetDockingRole(partner);
            if (nodeRole != DockingRole.Unknown && nodeRole == partnerRole)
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
        /// <remarks>Retained for plugin compatibility.</remarks>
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
        /// Permit stock preattached decoupling or recover a verified pair when
        /// at least one endpoint has a docked state.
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

            if (IsInDockedState(node) && node.otherNode?.part != null &&
                node.otherNode.vessel == node.vessel)
                return true;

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
                if (TryInferDockingRoles(node, partner, out nodeState, out partnerState) &&
                    RecoverDockedPair(node, partner, nodeState, partnerState,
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
        /// <remarks>Retained for plugin compatibility.</remarks>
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

                // Re-link verified pairs. A live reciprocal link is sufficient evidence
                // even when role metadata is stale or contradictory.
                if (IsInDockedState(node))
                {
                    var dockedPartner = FindPartnerFromPartTree(node);
                    if (dockedPartner != null)
                        LinkDockedPair(node, dockedPartner);
                    else if (HasNoClearPartnerEvidence(node))
                        ResetDockingNodeToReady(node, vessel, "docked state has no partner evidence");
                    else
                        LunaLog.LogWarning($"[LMP]: Leaving docked state unchanged without a safe verified partner on {vessel.vesselName}" +
                            $" part {node.part?.partName}" +
                            $" (flightID: {node.part?.flightID})" +
                            $" fsm='{node.fsm.currentStateName}'" +
                            $" serialized='{node.state}'" +
                            $" dockedUId={node.dockedPartUId}");

                    continue;
                }

                var fsmState = node.fsm.currentStateName;
                var serializedState = node.state;

                if (TryRecoverAcquirePair(node, vessel))
                    continue;

                if (HasNoClearPartnerEvidence(node))
                {
                    ResetDockingNodeToReady(node, vessel, $"transient state '{fsmState}' has no partner evidence");
                    continue;
                }

                var partner = FindPartnerFromPartTree(node);

                // If we found a partner, recover both sides together
                if (partner?.fsm != null && !IsPreAttached(partner) &&
                    (HasDockedPairState(node) || HasDockedPairState(partner)))
                {
                    string nodeState, partnerState;
                    if (TryInferDockingRoles(node, partner, out nodeState, out partnerState))
                        RecoverDockedPair(node, partner, nodeState, partnerState,
                            $"serialized='{serializedState}' fsm='{fsmState}' dockedUId={node.dockedPartUId}",
                            vessel);
                    continue;
                }
            }
        }
    }
}
