using System;
using System.Collections.Generic;
using System.Linq;

public class AttachNode
{
    public Part attachedPart;
}

public class Part
{
    public uint flightID;
    public string partName;
    public Part parent;
    public List<Part> children = new List<Part>();
    public AttachNode srfAttachNode;
    public Vessel vessel;
    public Dictionary<string, AttachNode> attachNodes = new Dictionary<string, AttachNode>();
    public List<object> Modules = new List<object>();
    public Action<DockedVesselInfo> UndockAction;

    public AttachNode FindAttachNode(string name) => attachNodes.TryGetValue(name, out var node) ? node : null;
    public List<T> FindModulesImplementing<T>() => Modules.OfType<T>().ToList();
    public void Undock(DockedVesselInfo info) => UndockAction?.Invoke(info);
    public static implicit operator bool(Part part) => part != null;
}

public class Vessel
{
    public bool loaded = true;
    public Guid id;
    public string vesselName = "Test vessel";
    public List<Part> parts = new List<Part>();
    public ProtoVessel protoVessel = new ProtoVessel();
    public bool immortal;
    public List<T> FindPartModulesImplementing<T>() => parts.SelectMany(part => part.FindModulesImplementing<T>()).ToList();
    public void SetImmortal(bool value) => immortal = value;
}

public class DockedVesselInfo { }

public class ProtoVessel
{
    public Dictionary<uint, ProtoPart> parts = new Dictionary<uint, ProtoPart>();
    public ProtoPart GetProtoPart(uint id) => parts.TryGetValue(id, out var part) ? part : null;
}

public class ProtoPart
{
    public Part partRef;
}

public class ModuleDockingNode
{
    public Part part;
    public Vessel vessel => part?.vessel;
    public string referenceAttachNode;
    public string state;
    public uint dockedPartUId;
    public int dockingNodeModuleIndex;
    public ModuleDockingNode otherNode;
    public object sameVesselDockJoint;
    public DockingFsm fsm;
    public Action UndockEventAction;
    public void OnOtherNodeUndock() => UndockEventAction?.Invoke();
}

public class DockingFsm
{
    public string currentStateName;
    public int startCount;
    public void StartFSM(string state)
    {
        currentStateName = state;
        startCount++;
    }
}

public static class FlightGlobals
{
    public static List<Vessel> VesselsLoaded = new List<Vessel>();
    public static Vessel FindVessel(Guid id) => VesselsLoaded.FirstOrDefault(vessel => vessel.id == id);
}

public static class LunaLog
{
    public static void Log(string message) { }
    public static void LogWarning(string message) { }
    public static void LogError(string message) { }
}

namespace LmpClient.Extensions
{
    public static class Placeholder { }
}

namespace LmpClient.VesselUtilities
{
    public static class VesselCommon
    {
        public static bool DoVesselChecks(Guid vesselId) => true;
    }
}

namespace LmpClient.Systems.Lock
{
    public class LockSystem
    {
        public static LockSystem Singleton = new LockSystem();
        public Guid lastVessel;
        public void FireVesselLocksEvents(Guid vesselId) => lastVessel = vesselId;
    }
}

namespace LmpClient.Systems.VesselPositionSys
{
    public class VesselPositionSystem
    {
        public static VesselPositionSystem Singleton = new VesselPositionSystem();
        public Guid lastVessel;
        public void ForceUpdateVesselPosition(Guid vesselId) => lastVessel = vesselId;
    }
}

namespace LmpClient.Systems.VesselProtoSys
{
    public static class LocalTopologyTracker
    {
        public static void RecordMutation(Guid vesselId) { }
    }
}

namespace LmpClient.Systems.VesselUndockSys
{
    public class VesselUndockSystem
    {
        public static VesselUndockSystem Singleton = new VesselUndockSystem();
        public bool IgnoreEvents;
        public Guid ManuallyUndockingVesselId;
    }
}

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type) { }
        public HarmonyPatch(string name) { }
    }

    public class HarmonyPrefix : Attribute { }
    public class HarmonyPostfix : Attribute { }
}

namespace LmpClient.Events
{
    public static class PartEvent
    {
        public static UndockingEvent onPartUndocking = new UndockingEvent();
        public static UndockedEvent onPartUndocked = new UndockedEvent();
    }

    public class UndockingEvent
    {
        public int count;
        public void Fire(Part part, DockedVesselInfo info) => count++;
    }

    public class UndockedEvent
    {
        public int count;
        public void Fire(Part part, DockedVesselInfo info, Vessel vessel) => count++;
    }
}