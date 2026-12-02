using LunaConfigNode.CfgNode;
using System.Text;

namespace Server.Utilities
{
    /// <summary>
    /// Serializes a <see cref="ConfigNode"/> into the same text that <c>ConfigNode.ToString()</c>
    /// produces, but into a single <see cref="StringBuilder"/>.
    /// </summary>
    /// <remarks>
    /// LunaConfigNode's <c>CfgNodeWriter</c> creates a new StringBuilder for every node and copies the
    /// finished child string into its parent. A node N levels deep is therefore copied N times, and a
    /// deeply nested scenario (e.g. KerbalConstructionTimeData with full craft ShipNodes, 9 levels deep)
    /// allocates roughly 35x its own size while serializing: a 16 MB scenario allocates ~600 MB.
    /// On memory-capped hosts that throws OutOfMemoryException when sending scenarios to clients and
    /// when backing them up to disk. This writer appends every node straight into one buffer.
    /// </remarks>
    public static class ConfigNodeSerializer
    {
        public static string Serialize(ConfigNode node)
        {
            if (node == null) return string.Empty;

            var builder = new StringBuilder();
            WriteNode(node, builder);

            // CfgNodeWriter trims the end of the final string. Child nodes always end in "}",
            // so its per-child trims are no-ops and trimming once here gives identical output.
            var length = builder.Length;
            while (length > 0 && char.IsWhiteSpace(builder[length - 1])) length--;
            builder.Length = length;

            return builder.ToString();
        }

        private static void WriteNode(ConfigNode node, StringBuilder builder)
        {
            var depth = node.Depth;
            if (depth > 0)
            {
                builder.Append('\t', depth - 1).AppendLine(node.Name);
                builder.Append('\t', depth - 1).AppendLine("{");
            }

            foreach (var value in node.Values.GetAll())
            {
                builder.Append('\t', depth).Append(value.Key).Append(" = ").AppendLine(value.Value);
            }

            foreach (var child in node.Nodes.GetAll())
            {
                if (child.Value == null)
                {
                    builder.AppendLine();
                    continue;
                }

                WriteNode(child.Value, builder);
                builder.AppendLine();
            }

            if (depth > 0)
            {
                builder.Append('\t', depth - 1).Append('}');
            }
        }
    }
}
