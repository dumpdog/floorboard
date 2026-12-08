using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Floorboard.Core
{
    /// <summary>The text-message socket the client talks through. The real one is <see cref="RawWebSocket"/>; tests can substitute their own.</summary>
    public interface IWebSocket : IDisposable
    {
        Task ConnectAsync(string host, int port, bool tls, bool allowSelfSigned, string path, CancellationToken ct);
        Task SendAsync(string text, CancellationToken ct);
        /// <summary>The next complete text message, or null when the socket was closed.</summary>
        Task<string> ReceiveAsync(CancellationToken ct);
        void Close();
    }

    /// <summary>
    /// A minimal RFC 6455 client over TcpClient (and SslStream for wss). It is dependency free and lets the caller accept a self-signed
    /// certificate (wss to a controller or Home Assistant behind TLS); it handles text frames, fragmentation, ping/pong and close, and no extensions (no compression).
    /// </summary>
    public sealed class RawWebSocket : IWebSocket
    {
        private const string Guid13 = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
        public const int MaxMessageBytes = 64 * 1024 * 1024;   // full state dumps can be large

        private TcpClient _tcp;
        private Stream _stream;
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        private volatile bool _closed;
        private static readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();

        public async Task ConnectAsync(string host, int port, bool tls, bool allowSelfSigned, string path, CancellationToken ct)
        {
            _tcp = new TcpClient { NoDelay = true }; try { _tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true); } catch (Exception) { }
            var connect = _tcp.ConnectAsync(host, port);
            if (await Task.WhenAny(connect, Task.Delay(8000, ct)).ConfigureAwait(false) != connect)
            {
                Close();
                ct.ThrowIfCancellationRequested();
                throw new IOException("Timed out connecting to " + host + ":" + port);
            }
            await connect.ConfigureAwait(false);   // surfaces a refusal

            Stream s = _tcp.GetStream();
            if (tls)
            {
                RemoteCertificateValidationCallback cb = allowSelfSigned ? (RemoteCertificateValidationCallback)((a, b, c, d) => true) : null;
                var ssl = new SslStream(s, false, cb);
                await ssl.AuthenticateAsClientAsync(host).ConfigureAwait(false);
                s = ssl;
            }
            _stream = s;

            var keyBytes = new byte[16]; Rng.GetBytes(keyBytes);
            string key = Convert.ToBase64String(keyBytes);
            string hostHeader = (port == 80 && !tls) || (port == 443 && tls) ? host : host + ":" + port;
            string req = "GET " + path + " HTTP/1.1\r\nHost: " + hostHeader + "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: " + key + "\r\nSec-WebSocket-Version: 13\r\nUser-Agent: Floorboard\r\n\r\n";
            var rb = Encoding.ASCII.GetBytes(req);
            await _stream.WriteAsync(rb, 0, rb.Length, ct).ConfigureAwait(false);
            await _stream.FlushAsync(ct).ConfigureAwait(false);

            string head = await ReadHeadersAsync(ct).ConfigureAwait(false);
            string first = head.Split('\n')[0].Trim();
            if (!first.StartsWith("HTTP/1.1 101", StringComparison.Ordinal) && !first.StartsWith("HTTP/1.0 101", StringComparison.Ordinal))
                throw new IOException("WebSocket upgrade refused: " + first);
            string expect;
            using (var sha = SHA1.Create()) expect = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key + Guid13)));
            bool ok = false;
            foreach (var line in head.Split('\n'))
            {
                int c = line.IndexOf(':'); if (c < 0) continue;
                if (line.Substring(0, c).Trim().Equals("Sec-WebSocket-Accept", StringComparison.OrdinalIgnoreCase) && line.Substring(c + 1).Trim() == expect) ok = true;
            }
            if (!ok) throw new IOException("WebSocket upgrade answer had a wrong Sec-WebSocket-Accept");
        }

        private async Task<string> ReadHeadersAsync(CancellationToken ct)
        {
            var sb = new StringBuilder(); var one = new byte[1];
            while (sb.Length < 16384)
            {
                int n = await _stream.ReadAsync(one, 0, 1, ct).ConfigureAwait(false);
                if (n <= 0) throw new IOException("Connection closed during the WebSocket upgrade");
                sb.Append((char)one[0]);
                if (sb.Length >= 4 && sb[sb.Length - 1] == '\n' && sb[sb.Length - 2] == '\r' && sb[sb.Length - 3] == '\n' && sb[sb.Length - 4] == '\r') return sb.ToString();
            }
            throw new IOException("WebSocket upgrade answer too long");
        }

        public Task SendAsync(string text, CancellationToken ct) { return SendFrameAsync(0x1, Encoding.UTF8.GetBytes(text), ct); }

        private async Task SendFrameAsync(int opcode, byte[] payload, CancellationToken ct)
        {
            if (_closed || _stream == null) throw new IOException("The socket is closed");
            var frame = BuildClientFrame(opcode, payload);
            await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            try { await _stream.WriteAsync(frame, 0, frame.Length, ct).ConfigureAwait(false); await _stream.FlushAsync(ct).ConfigureAwait(false); }
            finally { _sendLock.Release(); }
        }

        /// <summary>Builds one final, masked client frame. Public for tests.</summary>
        public static byte[] BuildClientFrame(int opcode, byte[] payload)
        {
            int len = payload.Length;
            int hdr = 2 + (len < 126 ? 0 : len <= 65535 ? 2 : 8) + 4;
            var f = new byte[hdr + len];
            f[0] = (byte)(0x80 | opcode);
            int p = 1;
            if (len < 126) f[p++] = (byte)(0x80 | len);
            else if (len <= 65535) { f[p++] = 0x80 | 126; f[p++] = (byte)(len >> 8); f[p++] = (byte)len; }
            else { f[p++] = 0x80 | 127; ulong l = (ulong)len; for (int i = 7; i >= 0; i--) f[p++] = (byte)(l >> (8 * i)); }
            var mask = new byte[4]; Rng.GetBytes(mask);
            Buffer.BlockCopy(mask, 0, f, p, 4); p += 4;
            for (int i = 0; i < len; i++) f[p + i] = (byte)(payload[i] ^ mask[i & 3]);
            return f;
        }

        public async Task<string> ReceiveAsync(CancellationToken ct)
        {
            MemoryStream msg = null; int msgOp = 0;
            while (true)
            {
                var h = new byte[2];
                if (!await ReadExactAsync(h, 2, ct).ConfigureAwait(false)) return null;
                bool fin = (h[0] & 0x80) != 0; int op = h[0] & 0x0F; bool masked = (h[1] & 0x80) != 0; long len = h[1] & 0x7F;
                if (len == 126) { var b = new byte[2]; if (!await ReadExactAsync(b, 2, ct).ConfigureAwait(false)) return null; len = (b[0] << 8) | b[1]; }
                else if (len == 127) { var b = new byte[8]; if (!await ReadExactAsync(b, 8, ct).ConfigureAwait(false)) return null; len = 0; for (int i = 0; i < 8; i++) len = (len << 8) | b[i]; }
                if (len < 0 || len > MaxMessageBytes) throw new IOException("WebSocket message too large");
                byte[] mask = null;
                if (masked) { mask = new byte[4]; if (!await ReadExactAsync(mask, 4, ct).ConfigureAwait(false)) return null; }
                var data = new byte[len];
                if (len > 0 && !await ReadExactAsync(data, (int)len, ct).ConfigureAwait(false)) return null;
                if (mask != null) for (int i = 0; i < data.Length; i++) data[i] ^= mask[i & 3];

                if (op == 0x8) { try { await SendFrameAsync(0x8, new byte[0], ct).ConfigureAwait(false); } catch (Exception) { } Close(); return null; }
                if (op == 0x9) { await SendFrameAsync(0xA, data, ct).ConfigureAwait(false); continue; }
                if (op == 0xA) continue;
                if (op == 0x1 || op == 0x2) { msg = new MemoryStream(); msgOp = op; }
                else if (op != 0x0 || msg == null) throw new IOException("Unexpected WebSocket frame " + op);
                msg.Write(data, 0, data.Length);
                if (msg.Length > MaxMessageBytes) throw new IOException("WebSocket message too large");
                if (fin)
                {
                    if (msgOp == 0x2) { msg = null; continue; }   // binary frames are not used
                    return Encoding.UTF8.GetString(msg.GetBuffer(), 0, (int)msg.Length);
                }
            }
        }

        private async Task<bool> ReadExactAsync(byte[] buf, int count, CancellationToken ct)
        {
            int got = 0;
            while (got < count)
            {
                int n;
                try { n = await _stream.ReadAsync(buf, got, count - got, ct).ConfigureAwait(false); }
                catch (ObjectDisposedException) { return false; }
                catch (IOException) when (_closed) { return false; }
                if (n <= 0) return false;
                got += n;
            }
            return true;
        }

        public void Close()
        {
            _closed = true;
            try { if (_stream != null) _stream.Dispose(); } catch (Exception) { }
            try { if (_tcp != null) _tcp.Close(); } catch (Exception) { }
        }

        public void Dispose() { Close(); }
    }
}
