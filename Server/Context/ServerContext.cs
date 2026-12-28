using Lidgren.Network;
using LmpCommon.Message;
using Server.Client;
using Server.Server;
using Server.Settings.Structures;
using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;

namespace Server.Context
{
    public static class ServerContext
    {
        public static int PlayerCount => ClientRetriever.GetActiveClientCount();
        public static readonly ConcurrentDictionary<IPEndPoint, ClientStructure> Clients = new ConcurrentDictionary<IPEndPoint, ClientStructure>();

        public static volatile bool ServerRunning;
        public static volatile bool ServerStarting;
        public static volatile int Day;

        public static string Players => ClientRetriever.GetActivePlayerNames();
        public static bool UsePassword => !string.IsNullOrEmpty(GeneralSettings.SettingsStore.Password);

        public static Stopwatch ServerClock = new Stopwatch();
        // These must stay public static fields (not properties). Plugins such as LunaCompat are compiled against
        // them, and changing a field to a property is a binary break that throws MissingFieldException at load.
        // Use SetDataDirectory to change the data directory so the derived paths stay in sync.
        public static string DataDirectory = AppDomain.CurrentDomain.BaseDirectory;
        public static string UniverseDirectory = Path.Combine(DataDirectory, "Universe");
        public static string ConfigDirectory = Path.Combine(DataDirectory, "Config");
        public static string ModFilePath = Path.Combine(ConfigDirectory, "LMPModControl.xml");
        public static string OldModFilePath = Path.Combine(DataDirectory, "LMPModControl.xml");

        // Binary compatibility with plugins built against 0.29.3/0.30.0, where the paths above were get-only
        // properties: those plugins call get_X() instead of reading the field. Keeping both the fields and these
        // accessor-named methods lets plugins compiled against either shape load. Don't call these from new code.
        [EditorBrowsable(EditorBrowsableState.Never)] public static string get_UniverseDirectory() => UniverseDirectory;
        [EditorBrowsable(EditorBrowsableState.Never)] public static string get_ConfigDirectory() => ConfigDirectory;
        [EditorBrowsable(EditorBrowsableState.Never)] public static string get_ModFilePath() => ModFilePath;
        [EditorBrowsable(EditorBrowsableState.Never)] public static string get_OldModFilePath() => OldModFilePath;

        public static void SetDataDirectory(string dataDirectory)
        {
            DataDirectory = dataDirectory;
            UniverseDirectory = Path.Combine(DataDirectory, "Universe");
            ConfigDirectory = Path.Combine(DataDirectory, "Config");
            ModFilePath = Path.Combine(ConfigDirectory, "LMPModControl.xml");
            OldModFilePath = Path.Combine(DataDirectory, "LMPModControl.xml");
        }

        // Configuration object
        public static NetPeerConfiguration Config { get; } = new NetPeerConfiguration("LMP")
        {
            SendBufferSize = 4194304, //4 MB
            ReceiveBufferSize = 4194304, //4 MB
            DefaultOutgoingMessageCapacity = 512000, //~500 KB
            SuppressUnreliableUnorderedAcks = true,
        };

        public static MasterServerMessageFactory MasterServerMessageFactory { get; } = new MasterServerMessageFactory();
        public static ServerMessageFactory ServerMessageFactory { get; } = new ServerMessageFactory();
        public static ClientMessageFactory ClientMessageFactory { get; } = new ClientMessageFactory();

        public static void Shutdown(string reason)
        {
            MessageQueuer.SendConnectionEndToAll(reason);
            Thread.Sleep(250);
            ServerStarting = false;
            ServerRunning = false;
        }
    }
}
