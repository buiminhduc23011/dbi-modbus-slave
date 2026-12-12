using DBI.ModbusSlave.Core;
using static DBI.ModbusSlave.Core.ModbusArea;

namespace DBI.ModbusSlave.Tests.Conformance;

public class ProtocolTests
{
    private static SlaveDevice Device(int unit = 1) => new(unit, $"Device {unit}",
        Enum.GetValues<ModbusArea>().SelectMany(area => new[] {
            new AreaBlock(area, 0, 2000, SlaveDevice.IsBit(area) ? (ushort)1 : (ushort)0x1234),
            new AreaBlock(area, 65535, 1) }));

    [Theory]
    [InlineData("0100000009","0102FF01")]
    [InlineData("0200000003","020107")]
    [InlineData("0300000002","030412341234")]
    [InlineData("0400000001","04021234")]
    [InlineData("050000FF00","050000FF00")]
    [InlineData("060001ABCD","060001ABCD")]
    [InlineData("0F00000009025501","0F00000009")]
    [InlineData("100001000204CDEF0123","1000010002")]
    [InlineData("0300000000","8303")]
    [InlineData("030000007E","8303")]
    [InlineData("01000007D1","8103")]
    [InlineData("02000007D1","8203")]
    [InlineData("040000007E","8403")]
    [InlineData("0F000000090100","8F03")]
    [InlineData("100000000101FF","9003")]
    [InlineData("0500001234","8503")]
    [InlineData("03FFFF0002","8302")]
    [InlineData("03FFFF0001","03020000")]
    [InlineData("07","0700")]
    [InlineData("0700","8703")]
    [InlineData("08FFFF1234","8801")]
    [InlineData("080000ABCD","080000ABCD")]
    [InlineData("0B","0B00000000")]
    [InlineData("0B00","8B03")]
    [InlineData("11","110201FF")]
    [InlineData("1100","9103")]
    [InlineData("160000FF0F00F0","160000FF0F00F0")]
    [InlineData("160900FF0F00F0","9602")]
    [InlineData("17000000020001000102CAFE","17041234CAFE")]
    [InlineData("17000000000001000102CAFE","9703")]
    [InlineData("17000000010001007A02CAFE","9703")]
    [InlineData("17000000010001000101FF","9703")]
    [InlineData("2B0E0400","2B0E04830000010003444249")]
    [InlineData("2B0E0380","2B0E03830000018000")]
    [InlineData("2BFF0100","AB01")]
    [InlineData("2B0E0208","AB02")]
    [InlineData("2B0E0000","AB03")]
    [InlineData("55","D501")]
    [InlineData("","8001")]
    [InlineData("03","8303")]
    public void Golden(string input, string expected) =>
        Assert.Equal(expected, Convert.ToHexString(PduDispatcher.Dispatch(Device(), Convert.FromHexString(input))));

    [Theory]
    [InlineData(1,2000)] [InlineData(2,2000)] [InlineData(3,125)]
    [InlineData(4,125)] [InlineData(15,1968)] [InlineData(16,123)]
    public void QuantityLimits(byte function, int max)
    {
        var device = Device();
        foreach (int count in new[] { 0, 1, max, max + 1 })
        {
            int bytes = function == 15 ? (count + 7) / 8 : count * 2;
            var request = new byte[function <= 4 ? 5 : 6 + bytes];
            request[0] = function;
            request[3] = (byte)(count >> 8);
            request[4] = (byte)count;
            if (function > 4) request[5] = (byte)bytes;
            var result = PduDispatcher.Dispatch(device, request);
            if (count == 0 || count > max) Assert.Equal(new byte[] { (byte)(function | 128), 3 }, result);
            else Assert.Equal(function, result[0]);
        }
    }

    [Fact]
    public void MaskWriteAndCounterRecordOnlySuccessfulOperations()
    {
        var device = Device();
        PduDispatcher.Dispatch(device, Convert.FromHexString("160000FF0F00F0"));
        Assert.Equal("030212F4", Convert.ToHexString(PduDispatcher.Dispatch(device, [3,0,0,0,1])));
        PduDispatcher.Dispatch(device, [3]);
        Assert.Equal("0B00000002", Convert.ToHexString(PduDispatcher.Dispatch(device, [11])));
    }

    [Fact]
    public void IdentificationPagesResumeAtNextObject()
    {
        var device = new SlaveDevice(1, new string('A', 244), []);
        var basic = PduDispatcher.Dispatch(device, [43,14,1,0]);
        Assert.Equal(3, basic[6]);
        var page = PduDispatcher.Dispatch(device, [43,14,2,0]);
        Assert.Equal(255, page[4]);
        Assert.Equal(5, page[5]);
        var next = PduDispatcher.Dispatch(device, [43,14,2,page[5]]);
        Assert.Equal(253, next.Length);
        Assert.Equal(6, next[5]);
        var final = PduDispatcher.Dispatch(device, [43,14,2,next[5]]);
        Assert.Equal(0, final[4]);
        Assert.Equal(0, final[5]);
    }

    [Fact]
    public void ChecksumAndHeaderVectors()
    {
        byte[] body = Convert.FromHexString("01030000000A");
        Assert.Equal(0xcdc5, SerialFrame.Crc16(body));
        Assert.Equal(0xf2, SerialFrame.Lrc(body));
        byte[] frame = Mbap.Encode(0x1234, body[0], body.AsSpan(1));
        Assert.Equal("12340000000601030000000A", Convert.ToHexString(frame));
        Assert.True(Mbap.TryParse(frame.AsSpan(0,7), out var h));
        Assert.Equal(new Mbap(0x1234, 1, 5), h);
        foreach (string invalid in new[] {"1234", "12340001000601","12340000000101","1234000000FF01"})
            Assert.False(Mbap.TryParse(Convert.FromHexString(invalid), out _));
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void BadChecksumsAndBroadcast(bool ascii)
    {
        var router = new DeviceRouter([Device(), Device(2)]);
        byte[] pdu = Convert.FromHexString("0600008000");
        var bad = SerialFrame.Encode(1, pdu, ascii);
        if (ascii) bad[^3] = bad[^3] == '0' ? (byte)'1' : (byte)'0';
        else bad[^1] ^= 1;
        Assert.Null(SerialFrame.Process(router, bad, ascii));
        Assert.Equal(1, router.Counters[Counter.CommunicationErrors]);
        Assert.Null(SerialFrame.Process(router, SerialFrame.Encode(0,pdu,ascii),ascii));
        foreach (byte id in new byte[]{1,2})
            Assert.Equal("03028000", Convert.ToHexString(router.Route(id,[3,0,0,0,1])!));
        Assert.Null(router.Route(0,[3,0,0,0,1],serial:true));
        Assert.Null(router.Route(3,pdu,serial:true));
        Assert.Equal("860B", Convert.ToHexString(router.Route(0,pdu)!));
    }

    [Fact]
    public void IsolationAndRouting()
    {
        var devices = Enumerable.Range(1,100).Select(Device).ToArray();
        var router = new DeviceRouter(devices);
        router.Route(1,[6,0,0,0,9]);
        Assert.Equal("03020009",Convert.ToHexString(router.Route(1,[3,0,0,0,1])!));
        foreach (var device in devices.Skip(1))
            Assert.Equal("03021234",Convert.ToHexString(router.Route(device.UnitId,[3,0,0,0,1])!));
        var mapped = new DeviceRouter(devices, UnitPolicy.Map, map:new Dictionary<byte,byte>{{42,1}},exceptionOnMiss:true);
        Assert.Equal("03020009",Convert.ToHexString(mapped.Route(42,[3,0,0,0,1])!));
        Assert.Equal("830B",Convert.ToHexString(mapped.Route(41,[3,0,0,0,1])!));
        Assert.Throws<ArgumentException>(() => router.ReplaceDevices([devices[0],devices[0]]));
    }

    [Fact]
    public async Task ReadsAreAtomicDuringConcurrentWrites()
    {
        var device = Device();
        var writer = Task.Run(() =>
        {
            for (ushort i = 0; i < 10000; i++) Assert.True(device.TryWrite(HoldingRegisters,0,[i,i]));
        });
        for (int i = 0; i < 10000; i++)
        {
            Assert.True(device.TryRead(HoldingRegisters,0,2,out var pair));
            Assert.Equal(pair[0],pair[1]);
        }
        await writer;
        Assert.False(device.TryWrite(HoldingRegisters,1999,[7,8]));
        Assert.True(device.TryRead(HoldingRegisters,1999,1,out var untouched));
        Assert.Equal(0x1234,untouched[0]);
    }

    [Fact]
    public void InternalFailureAndRandomPdus()
    {
        var device = Device();
        device.Changed += _ => throw new InvalidOperationException();
        Assert.Equal("8604",Convert.ToHexString(PduDispatcher.Dispatch(device,[6,0,0,0,1])));
        var random = new Random(4102);
        for (int i = 0; i < 10000; i++)
        {
            var pdu = new byte[random.Next(0,300)];
            random.NextBytes(pdu);
            Assert.InRange(PduDispatcher.Dispatch(device,pdu).Length,2,253);
        }
    }
}
