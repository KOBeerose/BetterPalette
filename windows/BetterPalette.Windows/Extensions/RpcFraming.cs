// The extension manager's wire format, both directions: a 4-byte big-endian length, then that many bytes of UTF-8
// JSON-RPC 2.0 (.examples/vicinae/src/typescript/extension-manager/src/index.ts:287-326; ExtensionHost.swift's send
// and received). Kept apart from the host so the self-test can round-trip it without a process.

using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;

namespace BetterPalette.Extensions;

internal static class RpcFraming
{
    /// <summary>A frame larger than this is a broken stream, not a message (svgl's biggest render is about 6 MB).</summary>
    public const int MaxFrame = 256 * 1024 * 1024;

    public static byte[] Encode(JsonNode message) => Encode(Encoding.UTF8.GetBytes(message.ToJsonString()));

    public static byte[] Encode(byte[] body)
    {
        var frame = new byte[body.Length + 4];
        BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)body.Length);
        body.CopyTo(frame, 4);
        return frame;
    }

    /// <summary>Splits a byte stream into frames: feed it whatever a read returned, take whole message bodies out.
    /// Not thread-safe (one reader thread owns it).</summary>
    public sealed class Reader
    {
        private byte[] buffer = new byte[64 * 1024];
        private int start, end;

        public void Append(ReadOnlySpan<byte> data)
        {
            if (end + data.Length > buffer.Length)
            {
                int live = end - start;
                if (live + data.Length > buffer.Length)
                {
                    var bigger = new byte[Math.Max(buffer.Length * 2, live + data.Length)];
                    Buffer.BlockCopy(buffer, start, bigger, 0, live);
                    buffer = bigger;
                }
                else
                {
                    Buffer.BlockCopy(buffer, start, buffer, 0, live);
                }
                start = 0;
                end = live;
            }
            data.CopyTo(buffer.AsSpan(end));
            end += data.Length;
        }

        /// <summary>The next complete message body, or null until more bytes arrive.</summary>
        public byte[]? Next()
        {
            if (end - start < 4) return null;
            uint length = BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(start, 4));
            if (length > MaxFrame) throw new InvalidDataException($"frame of {length} bytes");
            if (end - start - 4 < length) return null;
            var body = buffer.AsSpan(start + 4, (int)length).ToArray();
            start += 4 + (int)length;
            if (start == end) start = end = 0;
            return body;
        }
    }
}
