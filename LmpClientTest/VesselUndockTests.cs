using System;
using System.Reflection;
using LmpClient.Events;
using LmpClient.Systems.Lock;
using LmpClient.Systems.VesselPositionSys;
using LmpClient.Systems.VesselUndockSys;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LmpClientTest
{
    [TestClass]
    public class VesselUndockTests
    {
        [TestMethod]
        public void RemoteUndockUsesResultingVesselEvenWithAnUnrelatedReadyPort()
        {
            var original = PrepareVessel(out var part, out var update);
            var result = new Vessel();
            part.Modules.Add(new ModuleDockingNode { part = part, fsm = new DockingFsm { currentStateName = "Ready" } });
            part.UndockAction = _ => part.vessel = result;

            update.ProcessUndock();

            Assert.AreEqual(update.VesselId, original.id);
            Assert.AreEqual(update.NewVesselId, result.id);
            Assert.AreEqual(update.NewVesselId, LockSystem.Singleton.lastVessel);
            Assert.AreEqual(update.NewVesselId, VesselPositionSystem.Singleton.lastVessel);
            Assert.IsTrue(result.immortal);
            Assert.IsFalse(VesselUndockSystem.Singleton.IgnoreEvents);
            Assert.AreEqual(Guid.Empty, VesselUndockSystem.Singleton.ManuallyUndockingVesselId);
        }

        [TestMethod]
        public void FailedSplitDoesNotOverwriteOriginalVesselId()
        {
            var original = PrepareVessel(out _, out var update);

            update.ProcessUndock();

            Assert.AreEqual(update.VesselId, original.id);
            Assert.AreEqual(Guid.Empty, LockSystem.Singleton.lastVessel);
            Assert.AreEqual(Guid.Empty, VesselPositionSystem.Singleton.lastVessel);
            Assert.IsFalse(VesselUndockSystem.Singleton.IgnoreEvents);
            Assert.AreEqual(Guid.Empty, VesselUndockSystem.Singleton.ManuallyUndockingVesselId);
        }

        [TestMethod]
        public void ExceptionDuringSplitRestoresReplayFlags()
        {
            PrepareVessel(out var part, out var update);
            part.UndockAction = _ => throw new InvalidOperationException();

            Assert.ThrowsException<InvalidOperationException>(() => update.ProcessUndock());

            Assert.IsFalse(VesselUndockSystem.Singleton.IgnoreEvents);
            Assert.AreEqual(Guid.Empty, VesselUndockSystem.Singleton.ManuallyUndockingVesselId);
        }

        [TestMethod]
        public void GenericPartUndockFiresEventsEvenWhenItsFirstPortIsReady()
        {
            var original = PrepareVessel(out var part, out _);
            part.Modules.Add(new ModuleDockingNode { part = part, fsm = new DockingFsm { currentStateName = "Ready" } });
            PartEvent.onPartUndocking = new UndockingEvent();
            PartEvent.onPartUndocked = new UndockedEvent();
            var prefix = typeof(LmpClient.Harmony.Part_Undock).GetMethod("PrefixUndock", BindingFlags.NonPublic | BindingFlags.Static);
            var postfix = typeof(LmpClient.Harmony.Part_Undock).GetMethod("PostfixUndock", BindingFlags.NonPublic | BindingFlags.Static);
            var arguments = new object[] { part, new DockedVesselInfo(), null };

            Assert.AreEqual(true, prefix.Invoke(null, arguments));
            Assert.AreSame(original, arguments[2]);
            part.vessel = new Vessel { id = Guid.NewGuid() };
            postfix.Invoke(null, arguments);

            Assert.AreEqual(1, PartEvent.onPartUndocking.count);
            Assert.AreEqual(1, PartEvent.onPartUndocked.count);
        }

        private static Vessel PrepareVessel(out Part part, out VesselUndock update)
        {
            var vessel = new Vessel { id = Guid.NewGuid() };
            part = new Part { flightID = 1, vessel = vessel };
            vessel.protoVessel.parts[part.flightID] = new ProtoPart { partRef = part };
            FlightGlobals.VesselsLoaded.Clear();
            FlightGlobals.VesselsLoaded.Add(vessel);
            LockSystem.Singleton = new LockSystem();
            VesselPositionSystem.Singleton = new VesselPositionSystem();
            VesselUndockSystem.Singleton = new VesselUndockSystem();
            update = new VesselUndock { VesselId = vessel.id, PartFlightId = part.flightID, NewVesselId = Guid.NewGuid() };
            return vessel;
        }
    }
}