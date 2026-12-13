using System.Text;

namespace Neptune;

/// <summary>Writes the small amount of NBT a servers.dat file needs.</summary>
public static class Nbt
{
    public static byte[] ServersDat(IEnumerable<ServerEntry> servers)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);

        writer.Write((byte)10); // TAG_Compound
        WriteString(writer, ""); // root name

        writer.Write((byte)9); // TAG_List
        WriteString(writer, "servers");
        writer.Write((byte)10); // list of compounds

        var list = servers.ToList();
        writer.Write(list.Count);

        foreach (var server in list)
        {
            writer.Write((byte)10); // compound
            WriteString(writer, "");

            writer.Write((byte)8); // TAG_String
            WriteString(writer, "name");
            WriteString(writer, server.Name);

            writer.Write((byte)8);
            WriteString(writer, "ip");
            WriteString(writer, server.Ip);

            writer.Write((byte)1); // TAG_Byte
            WriteString(writer, "acceptTextures");
            writer.Write((byte)1);

            writer.Write((byte)0); // end compound
        }

        writer.Write((byte)0); // end root
        writer.Flush();
        return stream.ToArray();
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }
}
