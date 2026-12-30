using LmpClient.VesselUtilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LmpClientTest
{
    [TestClass]
    public class DockingPortUtilTests
    {
        [TestMethod]
        public void PreAttachedPortToNonDockingPartRemainsPreAttached()
        {
            var vessel = new Vessel();
            var portPart = new Part { flightID = 1, vessel = vessel };
            var attachedPart = new Part { flightID = 2, vessel = vessel };
            var port = new ModuleDockingNode
            {
                part = portPart,
                referenceAttachNode = "top",
                state = "PreAttached",
                fsm = new DockingFsm { currentStateName = "PreAttached" }
            };
            portPart.attachNodes["top"] = new AttachNode { attachedPart = attachedPart };
            portPart.Modules.Add(port);
            vessel.parts.Add(portPart);
            vessel.parts.Add(attachedPart);

            DockingPortUtil.FixDockingPortFsmStates(vessel);

            Assert.AreEqual("PreAttached", port.fsm.currentStateName);
            Assert.AreEqual("PreAttached", port.state);
            Assert.IsNull(port.otherNode);
        }

        [TestMethod]
        public void ShieldedPortUsesPhysicalAdjacencyAndUid()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, null);
            var second = CreatePort(vessel, 2, "top");
            first.part.children.Add(second.part);
            second.part.parent = first.part;
            first.dockedPartUId = second.part.flightID;

            Assert.AreSame(second, DockingPortUtil.FindPartnerFromPartTree(first));
            Assert.AreSame(first, DockingPortUtil.FindPartnerFromPartTree(second));
        }

        [TestMethod]
        public void ShieldedBottomAttachmentIsNotADockingPartner()
        {
            var vessel = new Vessel();
            var shielded = CreatePort(vessel, 1, null);
            var regular = CreatePort(vessel, 2, "top");
            shielded.part.parent = regular.part;
            regular.part.children.Add(shielded.part);
            shielded.part.attachNodes["bottom"] = new AttachNode { attachedPart = regular.part };
            regular.part.attachNodes["top"] = new AttachNode { attachedPart = shielded.part };
            regular.dockedPartUId = shielded.part.flightID;

            Assert.IsNull(DockingPortUtil.FindPartnerFromPartTree(shielded));
            Assert.IsNull(DockingPortUtil.FindPartnerFromPartTree(regular));
        }

        [TestMethod]
        public void ReciprocalStaleUidsDoNotLinkUnrelatedParts()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            first.dockedPartUId = second.part.flightID;
            second.dockedPartUId = first.part.flightID;

            Assert.IsNull(DockingPortUtil.FindPartnerFromPartTree(first));
        }

        [TestMethod]
        public void SameVesselJointDoesNotRequireTreeAdjacency()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            first.otherNode = second;
            second.otherNode = first;
            first.sameVesselDockJoint = new object();

            Assert.AreSame(second, DockingPortUtil.FindPartnerFromPartTree(first));
        }

        [TestMethod]
        public void PreattachedNonPortCanUndockWithoutAnotherDockingNode()
        {
            var vessel = new Vessel();
            var port = CreatePort(vessel, 1, "top");
            var tank = new Part { flightID = 2, vessel = vessel };
            port.part.attachNodes["top"] = new AttachNode { attachedPart = tank };
            port.fsm.currentStateName = port.state = "PreAttached";

            Assert.IsTrue(DockingPortUtil.EnsureRecoverableForUndock(port, "test", out var reason), reason);
            Assert.IsNull(port.otherNode);
        }

        [TestMethod]
        public void PreattachedWithoutAnAttachmentIsNotUndocked()
        {
            var port = CreatePort(new Vessel(), 1, "top");
            port.fsm.currentStateName = port.state = "PreAttached";

            Assert.IsFalse(DockingPortUtil.EnsureRecoverableForUndock(port, "test", out _));
            Assert.AreEqual("PreAttached", port.fsm.currentStateName);
        }

        [TestMethod]
        public void PreattachedPortPairDoesNotInventAnInFlightDocking()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            ConnectReferenceNodes(first, second);
            first.state = first.fsm.currentStateName = "PreAttached";

            DockingPortUtil.FixDockingPortFsmStates(vessel);

            Assert.AreEqual("PreAttached", first.fsm.currentStateName);
            Assert.AreEqual("Ready", second.fsm.currentStateName);
            Assert.IsFalse(DockingPortUtil.EnsureRecoverableForUndock(second, "test", out _));
        }

        [TestMethod]
        public void ShieldedPairSurvivesRepeatedUnpackInEitherOrder()
        {
            foreach (var reverseOrder in new[] { false, true })
            {
                var vessel = new Vessel();
                var shielded = CreatePort(vessel, 1, null);
                var regular = CreatePort(vessel, 2, "top");
                shielded.part.children.Add(regular.part);
                regular.part.parent = shielded.part;
                regular.dockedPartUId = shielded.part.flightID;
                shielded.state = shielded.fsm.currentStateName = "Docked (docker)";
                regular.state = regular.fsm.currentStateName = "Docked (dockee)";
                if (reverseOrder) vessel.parts.Reverse();

                DockingPortUtil.FixDockingPortFsmStates(vessel);
                DockingPortUtil.FixDockingPortFsmStates(vessel);

                Assert.AreSame(regular, shielded.otherNode);
                Assert.AreSame(shielded, regular.otherNode);
                Assert.AreEqual(regular.part.flightID, shielded.dockedPartUId);
                Assert.AreEqual("Docked (docker)", shielded.fsm.currentStateName);
                Assert.IsTrue(DockingPortUtil.EnsureRecoverableForUndock(shielded, "test", out _));
            }
        }

        [TestMethod]
        public void ConnectedReadyPortsAreNotInventedAsDocked()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            ConnectReferenceNodes(first, second);

            DockingPortUtil.FixDockingPortFsmStates(vessel);

            Assert.AreEqual("Ready", first.fsm.currentStateName);
            Assert.AreEqual("Ready", second.fsm.currentStateName);
            Assert.IsNull(first.otherNode);
            Assert.IsFalse(DockingPortUtil.EnsureRecoverableForUndock(first, "test", out _));
        }

        [TestMethod]
        public void UnknownSerializedDockedStateIsNotStarted()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            ConnectReferenceNodes(first, second);
            first.state = "Docked (unknown)";

            DockingPortUtil.FixDockingPortFsmStates(vessel);

            Assert.AreEqual("Ready", first.fsm.currentStateName);
            Assert.AreEqual("Ready", second.fsm.currentStateName);
            Assert.IsFalse(DockingPortUtil.EnsureRecoverableForUndock(first, "test", out _));
            Assert.AreEqual(0, first.fsm.startCount);
        }

        [TestMethod]
        public void UndockRecoversVerifiedPartnerBeforeAllowingAction()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            ConnectReferenceNodes(first, second);
            first.state = first.fsm.currentStateName = "Docked (docker)";
            second.state = "Docked (dockee)";

            Assert.IsTrue(DockingPortUtil.EnsureRecoverableForUndock(first, "test", out _));
            Assert.AreSame(second, first.otherNode);
            Assert.AreSame(first, second.otherNode);
            Assert.AreEqual("Docked (dockee)", second.fsm.currentStateName);
        }

        [TestMethod]
        public void CrossVesselStaleUidCannotRecoverAnUndock()
        {
            var first = CreatePort(new Vessel(), 1, "top");
            var second = CreatePort(new Vessel(), 2, "top");
            FlightGlobals.VesselsLoaded.Clear();
            FlightGlobals.VesselsLoaded.Add(first.vessel);
            FlightGlobals.VesselsLoaded.Add(second.vessel);
            first.dockedPartUId = second.part.flightID;
            first.state = "Docked (docker)";

            Assert.IsFalse(DockingPortUtil.EnsureRecoverableForUndock(first, "test", out _));
            Assert.AreEqual("Ready", first.fsm.currentStateName);
            Assert.IsNull(first.otherNode);
            Assert.IsNull(second.otherNode);
        }

        [TestMethod]
        public void LivePairWithEqualDockerRolesAllowsUndock()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            first.otherNode = second;
            second.otherNode = first;
            first.state = first.fsm.currentStateName = "Docked (docker)";
            second.state = second.fsm.currentStateName = "Docked (docker)";

            Assert.IsTrue(DockingPortUtil.EnsureRecoverableForUndock(first, "test", out _));
        }

        [TestMethod]
        public void SameVesselLiveLinkAllowsUndockWithoutJoint()
        {
            var vessel = new Vessel();
            var docker = CreatePort(vessel, 1, "top");
            var dockee = CreatePort(vessel, 2, "top");
            docker.otherNode = dockee;
            dockee.otherNode = docker;
            docker.state = docker.fsm.currentStateName = "Docked (same vessel)";
            dockee.state = dockee.fsm.currentStateName = "Docked (dockee)";

            Assert.IsTrue(DockingPortUtil.EnsureRecoverableForUndock(docker, "test", out _));
            Assert.IsTrue(DockingPortUtil.EnsureRecoverableForUndock(dockee, "test", out _));
        }

        [TestMethod]
        public void DisengageGhostPortClearsToReady()
        {
            var vessel = new Vessel();
            var port = CreatePort(vessel, 1, "top");
            port.fsm.currentStateName = "Disengage";
            port.state = "Disengage";

            DockingPortUtil.FixDockingPortFsmStates(vessel);

            Assert.AreEqual("Ready", port.fsm.currentStateName);
            Assert.AreEqual("Ready", port.state);
            Assert.AreEqual(1, port.fsm.startCount);
        }

        [TestMethod]
        public void ReciprocalAcquirePairRecoversToDockedStates()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            first.otherNode = second;
            second.otherNode = first;
            first.state = first.fsm.currentStateName = "Acquire (dockee)";
            second.state = second.fsm.currentStateName = "Acquire";

            DockingPortUtil.FixDockingPortFsmStates(vessel);

            Assert.AreEqual("Docked (dockee)", first.fsm.currentStateName);
            Assert.AreEqual("Docked (docker)", second.fsm.currentStateName);
            Assert.AreSame(second, first.otherNode);
            Assert.AreSame(first, second.otherNode);
        }

        [TestMethod]
        public void MissingPartnerClearsGhostDockedState()
        {
            var vessel = new Vessel();
            var port = CreatePort(vessel, 1, "top");
            port.fsm.currentStateName = port.state = "Docked (docker)";
            port.dockedPartUId = 42;

            DockingPortUtil.FixDockingPortFsmStates(vessel);

            Assert.AreEqual("Ready", port.fsm.currentStateName);
            Assert.AreEqual("Ready", port.state);
            Assert.AreEqual(0u, port.dockedPartUId);
            Assert.IsFalse(DockingPortUtil.EnsureRecoverableForUndock(port, "test", out _));
            Assert.IsFalse(DockingPortUtil.TryRecoverToDockedState(port, "Docked (docker)"));
            Assert.AreEqual(1, port.fsm.startCount);
        }

        [TestMethod]
        public void RecoveredPairPersistsCorrectPartModuleIndices()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            first.part.Modules.Insert(0, new object());
            second.part.Modules.Insert(0, new object());
            second.part.Modules.Insert(0, new object());
            ConnectReferenceNodes(first, second);
            first.state = first.fsm.currentStateName = "Docked (docker)";
            second.state = second.fsm.currentStateName = "Docked (dockee)";
            first.dockedPartUId = 999;

            DockingPortUtil.FixDockingPortFsmStates(vessel);

            Assert.AreSame(second, first.otherNode);
            Assert.AreSame(first, second.otherNode);
            Assert.AreEqual(2u, first.dockedPartUId);
            Assert.AreEqual(1u, second.dockedPartUId);
            Assert.AreEqual(2, first.dockingNodeModuleIndex);
            Assert.AreEqual(1, second.dockingNodeModuleIndex);
        }

        [TestMethod]
        public void UidSelectsCorrectModuleWhenPartHasMultipleDockingNodes()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, null);
            var second = CreatePort(vessel, 2, "top");
            var other = new ModuleDockingNode { part = second.part, fsm = new DockingFsm() };
            second.part.Modules.Insert(0, new object());
            second.part.Modules.Insert(1, other);
            first.part.children.Add(second.part);
            second.part.parent = first.part;
            first.dockedPartUId = second.part.flightID;
            first.dockingNodeModuleIndex = 2;

            Assert.AreSame(second, DockingPortUtil.FindPartnerFromPartTree(first));
        }

        [TestMethod]
        public void ConflictingCandidatesAreNotChosenByIterationOrder()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, null);
            var second = CreatePort(vessel, 2, null);
            var third = CreatePort(vessel, 3, null);
            first.part.children.Add(second.part);
            first.part.children.Add(third.part);
            second.part.parent = first.part;
            third.part.parent = first.part;
            second.dockedPartUId = first.part.flightID;
            third.dockedPartUId = first.part.flightID;

            Assert.IsNull(DockingPortUtil.FindPartnerFromPartTree(first));
            Assert.IsFalse(DockingPortUtil.EnsureRecoverableForUndock(first, "test", out _));
        }

        [TestMethod]
        public void UidCannotStealPortConnectedToAnotherPart()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, null);
            var second = CreatePort(vessel, 2, "top");
            var third = CreatePort(vessel, 3, "top");
            first.part.children.Add(second.part);
            second.part.parent = first.part;
            first.dockedPartUId = second.part.flightID;
            ConnectReferenceNodes(second, third);

            Assert.IsNull(DockingPortUtil.FindPartnerFromPartTree(first));
            Assert.AreSame(third, DockingPortUtil.FindPartnerFromPartTree(second));
        }

        [TestMethod]
        public void NeighborCannotOverridePortsExistingReferenceConnection()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, null);
            var third = CreatePort(vessel, 3, "top");
            first.part.children.Add(second.part);
            second.part.parent = first.part;
            second.dockedPartUId = first.part.flightID;
            ConnectReferenceNodes(first, third);

            Assert.AreSame(third, DockingPortUtil.FindPartnerFromPartTree(first));
        }

        [TestMethod]
        public void BottomAttachmentDoesNotTurnAdjacentPortsIntoADockingPair()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            second.part.parent = first.part;
            first.part.children.Add(second.part);
            second.part.attachNodes["bottom"] = new AttachNode { attachedPart = first.part };
            first.dockedPartUId = second.part.flightID;
            second.dockedPartUId = first.part.flightID;

            Assert.IsNull(DockingPortUtil.FindPartnerFromPartTree(first));
            Assert.IsNull(DockingPortUtil.FindPartnerFromPartTree(second));
        }

        [TestMethod]
        public void ExistingStationJointSurvivesUnpack()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            first.otherNode = second;
            second.otherNode = first;
            first.sameVesselDockJoint = new object();
            first.state = first.fsm.currentStateName = "Docked (same vessel)";
            second.state = second.fsm.currentStateName = "Docked (dockee)";

            DockingPortUtil.FixDockingPortFsmStates(vessel);

            Assert.AreSame(second, first.otherNode);
            Assert.AreEqual("Docked (same vessel)", first.fsm.currentStateName);
            Assert.IsTrue(DockingPortUtil.EnsureRecoverableForUndock(first, "test", out _));
        }

        [TestMethod]
        public void GrowingStationKeepsIndependentDockingPairsAcrossUnpacks()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            var third = CreatePort(vessel, 3, "top");
            var fourth = CreatePort(vessel, 4, "top");
            ConnectReferenceNodes(first, second);
            ConnectReferenceNodes(third, fourth);
            first.state = first.fsm.currentStateName = third.state = third.fsm.currentStateName = "Docked (docker)";
            second.state = second.fsm.currentStateName = fourth.state = fourth.fsm.currentStateName = "Docked (dockee)";

            DockingPortUtil.FixDockingPortFsmStates(vessel);
            vessel.parts.Reverse();
            DockingPortUtil.FixDockingPortFsmStates(vessel);

            Assert.AreSame(second, first.otherNode);
            Assert.AreSame(first, second.otherNode);
            Assert.AreSame(fourth, third.otherNode);
            Assert.AreSame(third, fourth.otherNode);
        }

        [TestMethod]
        public void VerifiedPairRecoversFromSerializedDockedState()
        {
            var vessel = new Vessel();
            var first = CreatePort(vessel, 1, "top");
            var second = CreatePort(vessel, 2, "top");
            ConnectReferenceNodes(first, second);
            first.state = "Docked (docker)";
            second.state = "Docked (dockee)";

            DockingPortUtil.FixDockingPortFsmStates(vessel);

            Assert.AreEqual("Docked (docker)", first.fsm.currentStateName);
            Assert.AreEqual("Docked (dockee)", second.fsm.currentStateName);
            Assert.AreSame(second, first.otherNode);
            Assert.AreSame(first, second.otherNode);
        }

        private static void ConnectReferenceNodes(ModuleDockingNode first, ModuleDockingNode second)
        {
            first.part.attachNodes[first.referenceAttachNode] = new AttachNode { attachedPart = second.part };
            second.part.attachNodes[second.referenceAttachNode] = new AttachNode { attachedPart = first.part };
        }

        private static ModuleDockingNode CreatePort(Vessel vessel, uint id, string referenceNode)
        {
            var part = new Part { flightID = id, vessel = vessel };
            var node = new ModuleDockingNode
            {
                part = part,
                referenceAttachNode = referenceNode,
                fsm = new DockingFsm { currentStateName = "Ready" }
            };
            part.Modules.Add(node);
            vessel.parts.Add(part);
            return node;
        }
    }
}