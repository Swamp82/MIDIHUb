using MidiHub.Core;
using Xunit;

namespace MidiHub.Core.Tests;

public class Flow8BluetoothTests
{
    private static byte[] Dump()
    {
        var data = new byte[3068];
        new byte[] { 0xF0, 0x00, 0x20, 0x32, 0x21, 0x00, 0x46, 0x4C, 0x4F, 0x57 }.CopyTo(data, 0);
        for (int i = 10; i < data.Length - 1; i++) data[i] = (byte)(i % 0x70);
        data[0x04CC] = 1; // Ch 1 muted
        data[^1] = 0xF7;
        return data;
    }

    /// <summary>Cuts a copy into packets the way a device might: header bytes + piece + optional checksum.</summary>
    private static List<byte[]> Cut(byte[] dump, int header, bool checksum, int piece = 120)
    {
        var packets = new List<byte[]>();
        for (int at = 0, part = 0; at < dump.Length; at += piece, part++)
        {
            var body = dump.AsSpan(at, Math.Min(piece, dump.Length - at)).ToArray();
            var p = new List<byte>();
            if (header > 0) p.Add(0x38);
            for (int h = 1; h < header; h++) p.Add((byte)(h == header - 1 ? part : 0x04));
            p.AddRange(body);
            if (checksum) p.Add((byte)p.Sum(b => b));
            packets.Add(p.ToArray());
        }
        return packets;
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(3, true)]
    public void Rebuilds_the_copy_from_packets(int header, bool checksum)
    {
        var dump = Dump();
        var assembler = new Flow8BluetoothDump();
        byte[]? result = null;
        foreach (var p in Cut(dump, header, checksum)) result ??= assembler.Add(p);
        Assert.NotNull(result);
        Assert.Equal(dump, result);
        Assert.Equal(127, Flow8Dump.Read(result!)["cc:0:5"]);
    }

    [Fact]
    public void Ignores_metering_and_echo_packets_in_between()
    {
        var dump = Dump();
        var assembler = new Flow8BluetoothDump();
        byte[]? result = null;
        foreach (var p in Cut(dump, 4, true))
        {
            assembler.Add(new byte[] { 0x22, 0x01, 0x90, 0x91, 0x92 });          // metering
            assembler.Add(Flow8BluetoothDump.ParameterPacket(1, 0x0F, 200));      // echo of a fader move
            result ??= assembler.Add(p);
        }
        Assert.Equal(dump, result);
    }

    [Fact]
    public void Incomplete_copy_gives_nothing()
    {
        var assembler = new Flow8BluetoothDump();
        var packets = Cut(Dump(), 4, true);
        foreach (var p in packets.Take(packets.Count - 1)) Assert.Null(assembler.Add(p));
    }

    [Fact]
    public void Parameter_packets_carry_the_sum_checksum()
    {
        // Seen in the FLOW app's traffic: Ch 1 fader to 0xC7 is "06 01 01 0f c7 de".
        Assert.Equal(new byte[] { 0x06, 0x01, 0x01, 0x0F, 0xC7, 0xDE }, Flow8BluetoothDump.ParameterPacket(1, 0x0F, 0xC7));
        Assert.Equal(new byte[] { 0x06, 0x01, 0x06, 0x0F, 0x00, 0x1C }, Flow8BluetoothDump.ParameterPacket(6, 0x0F, 0x00));
    }

    [Fact]
    public void Only_known_commands_are_offered()
    {
        Assert.Equal(((byte)1, (byte)0x0F), Flow8BluetoothDump.CommandFor("cc:0:7"));
        Assert.Equal(((byte)6, (byte)0x0F), Flow8BluetoothDump.CommandFor("cc:5:7"));
        Assert.Null(Flow8BluetoothDump.CommandFor("cc:6:7"));  // USB/BT strip: address not seen
        Assert.Null(Flow8BluetoothDump.CommandFor("cc:7:7"));  // Main: not seen
        Assert.Null(Flow8BluetoothDump.CommandFor("cc:0:5"));  // mute: not seen
        Assert.Null(Flow8BluetoothDump.CommandFor("pc:13"));
    }

    [Fact]
    public void Level_map_starts_straight_and_learns()
    {
        var map = new Flow8LevelMap();
        Assert.Equal(0, map.ToByte(0));
        Assert.Equal(255, map.ToByte(127));
        Assert.Equal(129, map.ToByte(64));

        map.Learn(200, 111); // byte 200 turned out to be panel value 111 (about 0 dB)
        Assert.Equal(200, map.ToByte(111));
        Assert.InRange(map.ToByte(64), 110, 120); // stretched towards the learned point

        map.Learn(100, 120); // contradicts the first point: the older one is dropped
        Assert.Equal(100, map.ToByte(120));
        Assert.True(map.ToByte(100) <= 100);
    }
}

public class Flow8BluetoothEdgeTests
{
    [Fact]
    public void A_stray_F7_in_a_checksum_does_not_end_the_copy_early()
    {
        var dump = new byte[3068];
        new byte[] { 0xF0, 0x00, 0x20, 0x32, 0x21 }.CopyTo(dump, 0);
        dump[^1] = 0xF7;
        var assembler = new Flow8BluetoothDump();
        byte[]? result = null;
        for (int at = 0, part = 0; at < dump.Length; at += 100, part++)
        {
            var body = dump.AsSpan(at, Math.Min(100, dump.Length - at)).ToArray();
            var packet = new byte[] { 0x38, 0x04, (byte)part }.Concat(body).Concat(new byte[] { part == 20 ? (byte)0xF7 : (byte)0x10 }).ToArray();
            result ??= assembler.Add(packet);
        }
        Assert.NotNull(result);
        Assert.Equal(3068, result!.Length);
    }
}
