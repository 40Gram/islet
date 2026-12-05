using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace NetBond;

/// <summary>
/// One encrypted TCP connection between client and server (a "link").
/// Handshake: both sides prove knowledge of a pre-shared key (HMAC), then every frame is
/// AES-256-GCM encrypted with per-direction keys derived from fresh random nonces.
/// Without the key nobody can use the server or read the traffic.
/// </summary>
public sealed class SecureLink : IDisposable
{
    const int Version = 1;
    static readonly byte[] Magic = "NBND"u8.ToArray();
    const int HelloLen = 4 + 1 + 32 + 16 + 32;
    const int ReplyLen = 32 + 1 + 32;

    public readonly Socket Socket;
    readonly NetworkStream _ns;
    readonly AesGcm _tx, _rx;
    ulong _txCtr, _rxCtr;
    readonly byte[] _wbuf = new byte[4 + Frame.MaxFrame + 16];
    readonly byte[] _rbuf = new byte[Frame.MaxFrame + 16];
    readonly byte[] _len = new byte[4];
    readonly byte[] _txNonce = new byte[12], _rxNonce = new byte[12];

    SecureLink(Socket s, byte[] txKey, byte[] rxKey)
    {
        Socket = s;
        _ns = new NetworkStream(s, ownsSocket: true);
        _tx = new AesGcm(txKey, 16);
        _rx = new AesGcm(rxKey, 16);
    }

    /// <summary>Turns the access key text (what you give people) into a 32-byte secret.</summary>
    public static byte[] DeriveKey(string keyText)
    {
        var norm = keyText.Trim().Replace("-", "").Replace(" ", "").ToUpperInvariant();
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(norm), "NetBond-v1-key-salt"u8.ToArray(),
            100_000, HashAlgorithmName.SHA256, 32);
    }

    /// <summary>Random human-friendly key, e.g. K7QF-2MZD-9XHA-WP3T-R8NC.</summary>
    public static string NewKeyText()
    {
        const string alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        var sb = new StringBuilder();
        for (int i = 0; i < 25; i++)
        {
            if (i > 0 && i % 5 == 0) sb.Append('-');
            sb.Append(alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]);
        }
        return sb.ToString();
    }

    static byte[] Mac(byte[] psk, params byte[][] parts)
    {
        using var h = new HMACSHA256(psk);
        foreach (var p in parts) h.TransformBlock(p, 0, p.Length, null, 0);
        h.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return h.Hash!;
    }

    static (byte[] c2s, byte[] s2c) Keys(byte[] psk, byte[] cn, byte[] sn)
    {
        var salt = cn.Concat(sn).ToArray();
        return (HKDF.DeriveKey(HashAlgorithmName.SHA256, psk, 32, salt, "nb-c2s"u8.ToArray()),
                HKDF.DeriveKey(HashAlgorithmName.SHA256, psk, 32, salt, "nb-s2c"u8.ToArray()));
    }

    /// <returns>link and whether the server already knew this group (session).</returns>
    public static async Task<(SecureLink link, bool groupExisted)> ClientHandshakeAsync(
        Socket s, byte[] psk, Guid group, CancellationToken ct)
    {
        var cn = RandomNumberGenerator.GetBytes(32);
        var g = group.ToByteArray();
        var ver = new[] { (byte)Version };
        var hello = new byte[HelloLen];
        Magic.CopyTo(hello, 0);
        hello[4] = Version;
        cn.CopyTo(hello, 5);
        g.CopyTo(hello, 37);
        Mac(psk, "c"u8.ToArray(), ver, cn, g).CopyTo(hello, 53);
        await s.SendAsync(hello, SocketFlags.None, ct);

        var reply = new byte[ReplyLen];
        await ReadExactly(s, reply, ct);
        var sn = reply.AsSpan(0, 32).ToArray();
        var flags = new[] { reply[32] };
        var mac = Mac(psk, "s"u8.ToArray(), cn, sn, g, flags);
        if (!CryptographicOperations.FixedTimeEquals(mac, reply.AsSpan(33, 32)))
            throw new IOException("Сервер не подтвердил ключ (неверный ключ или это не сервер NetBond)");
        var (c2s, s2c) = Keys(psk, cn, sn);
        return (new SecureLink(s, c2s, s2c), (flags[0] & 1) != 0);
    }

    /// <summary>
    /// Server side. <paramref name="keys"/> are all valid access keys; <paramref name="onGroup"/>
    /// is called with (keyIndex, group) and returns whether that group already exists.
    /// </summary>
    public static async Task<(SecureLink link, Guid group, int keyIndex)> ServerHandshakeAsync(
        Socket s, IReadOnlyList<byte[]> keys, Func<int, Guid, bool> onGroup, CancellationToken ct)
    {
        var hello = new byte[HelloLen];
        await ReadExactly(s, hello, ct);
        if (!hello.AsSpan(0, 4).SequenceEqual(Magic) || hello[4] != Version)
            throw new IOException("not a NetBond client");
        var ver = new[] { hello[4] };
        var cn = hello.AsSpan(5, 32).ToArray();
        var g = hello.AsSpan(37, 16).ToArray();
        int keyIndex = -1;
        for (int i = 0; i < keys.Count; i++)
        {
            var mac = Mac(keys[i], "c"u8.ToArray(), ver, cn, g);
            if (CryptographicOperations.FixedTimeEquals(mac, hello.AsSpan(53, 32))) { keyIndex = i; break; }
        }
        if (keyIndex < 0) throw new IOException("wrong key");
        var psk = keys[keyIndex];
        var group = new Guid(g);
        bool existed = onGroup(keyIndex, group);

        var sn = RandomNumberGenerator.GetBytes(32);
        var flags = new[] { (byte)(existed ? 1 : 0) };
        var reply = new byte[ReplyLen];
        sn.CopyTo(reply, 0);
        reply[32] = flags[0];
        Mac(psk, "s"u8.ToArray(), cn, sn, g, flags).CopyTo(reply, 33);
        await s.SendAsync(reply, SocketFlags.None, ct);
        var (c2s, s2c) = Keys(psk, cn, sn);
        return (new SecureLink(s, s2c, c2s), group, keyIndex);
    }

    static async Task ReadExactly(Socket s, byte[] buf, CancellationToken ct)
    {
        int got = 0;
        while (got < buf.Length)
        {
            int n = await s.ReceiveAsync(buf.AsMemory(got), SocketFlags.None, ct);
            if (n == 0) throw new EndOfStreamException();
            got += n;
        }
    }

    static byte[] Nonce(byte[] n, ulong ctr)
    {
        BinaryPrimitives.WriteUInt64BigEndian(n.AsSpan(4), ctr);
        return n;
    }

    /// <summary>Not thread safe: call from one writer at a time.</summary>
    public async ValueTask WriteAsync(Frame f, CancellationToken ct)
    {
        int clen = f.Length + 16;
        BinaryPrimitives.WriteInt32BigEndian(_wbuf, clen);
        _tx.Encrypt(Nonce(_txNonce, _txCtr++), f.Buf.AsSpan(0, f.Length), _wbuf.AsSpan(4, f.Length),
            _wbuf.AsSpan(4 + f.Length, 16), _wbuf.AsSpan(0, 4));
        await _ns.WriteAsync(_wbuf.AsMemory(0, 4 + clen), ct);
    }

    /// <summary>Not thread safe: call from one reader at a time.</summary>
    public async ValueTask<Frame> ReadAsync(CancellationToken ct)
    {
        await _ns.ReadExactlyAsync(_len, ct);
        int clen = BinaryPrimitives.ReadInt32BigEndian(_len);
        if (clen < Frame.Header + 16 || clen > Frame.MaxFrame + 16) throw new InvalidDataException("bad frame length");
        await _ns.ReadExactlyAsync(_rbuf.AsMemory(0, clen), ct);
        int plen = clen - 16;
        var plain = new byte[plen];
        _rx.Decrypt(Nonce(_rxNonce, _rxCtr++), _rbuf.AsSpan(0, plen), _rbuf.AsSpan(plen, 16), plain, _len);
        return new Frame(plain, plen);
    }

    public void Dispose()
    {
        try { Socket.LingerState = new LingerOption(true, 0); } catch { }
        try { _ns.Dispose(); } catch { }
        _tx.Dispose();
        _rx.Dispose();
    }
}
