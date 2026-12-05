using System.Buffers.Binary;
using System.Text;

namespace NetBond;

/// <summary>Frame types of the tunnel protocol.</summary>
public enum FT : byte
{
    Open = 1,     // client -> server: open a TCP connection to host:port (sequenced, seq 0)
    Opened = 2,   // server -> client: result of Open (sequenced, seq 0)
    Data = 3,     // stream bytes (sequenced)
    Fin = 4,      // no more data in this direction (sequenced)
    Rst = 5,      // abort the stream (reliable, unsequenced)
    Credit = 6,   // flow control: total bytes consumed so far (reliable, unsequenced, cumulative)
    LinkAck = 7,  // link level: number of reliable frames received on this link
    Ping = 8,
    Pong = 9,
    Confirm = 10, // first frame of a client link: proves the client derived the keys
}

/// <summary>
/// One plaintext frame: [type:1][sid:4][seq:4][payload]. Immutable once built, so the same
/// frame can be re-sent on another link if the link it went out on dies.
/// </summary>
public sealed class Frame
{
    public const int Header = 9;
    public const int MaxPayload = 16 * 1024;
    public const int MaxFrame = Header + MaxPayload + 512;

    public readonly byte[] Buf;
    public readonly int Length;

    public Frame(byte[] buf, int length) { Buf = buf; Length = length; }

    public FT Type => (FT)Buf[0];
    public uint Sid => BinaryPrimitives.ReadUInt32BigEndian(Buf.AsSpan(1));
    public uint Seq => BinaryPrimitives.ReadUInt32BigEndian(Buf.AsSpan(5));
    public ReadOnlyMemory<byte> Payload => Buf.AsMemory(Header, Length - Header);
    public ulong U64 => Length >= Header + 8 ? BinaryPrimitives.ReadUInt64BigEndian(Buf.AsSpan(Header)) : 0;

    /// <summary>Must be delivered exactly once even if a link dies (re-sent on another link).</summary>
    public bool Reliable => Type is FT.Open or FT.Opened or FT.Data or FT.Fin or FT.Rst or FT.Credit;
    /// <summary>Ordered inside its stream by seq.</summary>
    public bool Sequenced => Type is FT.Open or FT.Opened or FT.Data or FT.Fin;

    public static Frame Create(FT type, uint sid, uint seq, ReadOnlySpan<byte> payload)
    {
        var buf = new byte[Header + payload.Length];
        buf[0] = (byte)type;
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(1), sid);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(5), seq);
        payload.CopyTo(buf.AsSpan(Header));
        return new Frame(buf, buf.Length);
    }

    public static Frame CreateU64(FT type, uint sid, ulong value)
    {
        Span<byte> p = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(p, value);
        return Create(type, sid, 0, p);
    }

    public static byte[] EncodeTarget(string host, int port)
    {
        var h = Encoding.UTF8.GetBytes(host);
        if (h.Length > 255) throw new ArgumentException("host too long");
        var b = new byte[1 + h.Length + 2];
        b[0] = (byte)h.Length;
        h.CopyTo(b, 1);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(1 + h.Length), (ushort)port);
        return b;
    }

    public static (string host, int port) DecodeTarget(ReadOnlySpan<byte> p)
    {
        int n = p[0];
        if (p.Length < 1 + n + 2) throw new InvalidDataException("bad target");
        var host = Encoding.UTF8.GetString(p.Slice(1, n));
        int port = BinaryPrimitives.ReadUInt16BigEndian(p.Slice(1 + n));
        return (host, port);
    }
}
