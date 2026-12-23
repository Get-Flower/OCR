using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using OcrCad.Core.Json;

namespace OcrCad.Core.Sidecar
{
    /// <summary>
    /// Length-prefixed pipe framing:
    ///   [int32 LE totalLength][int32 LE headerLength][UTF-8 JSON header][payload bytes]
    /// totalLength counts header + payload; both length fields are excluded from the count.
    /// </summary>
    public static class Frames
    {
        public const int MaxFrameBytes = 64 * 1024 * 1024;

        public static void Write(Stream stream, string headerJson, byte[] payload = null)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            byte[] header = Encoding.UTF8.GetBytes(headerJson ?? "{}");
            byte[] body = payload ?? Array.Empty<byte>();
            int total = header.Length + body.Length;

            WriteInt32(stream, total);
            WriteInt32(stream, header.Length);
            stream.Write(header, 0, header.Length);
            if (body.Length > 0) stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        /// <summary>Reads one frame. Returns false on a clean end of stream before any byte of the next frame.</summary>
        public static bool TryRead(Stream stream, out string headerJson, out byte[] payload)
        {
            headerJson = null;
            payload = null;

            byte[] prefix = new byte[8];
            int got = ReadAvailable(stream, prefix, 0, 8);
            if (got == 0) return false;
            if (got < 8) throw new EndOfStreamException("Truncated frame prefix.");

            int total = BitConverter.ToInt32(prefix, 0);
            int headerLength = BitConverter.ToInt32(prefix, 4);
            if (total < 0 || total > MaxFrameBytes || headerLength < 0 || headerLength > total)
            {
                throw new InvalidDataException("Invalid frame lengths: total=" + total + ", header=" + headerLength + ".");
            }

            byte[] header = new byte[headerLength];
            if (headerLength > 0 && ReadAvailable(stream, header, 0, headerLength) != headerLength)
            {
                throw new EndOfStreamException("Truncated frame header.");
            }

            int payloadLength = total - headerLength;
            payload = payloadLength > 0 ? new byte[payloadLength] : Array.Empty<byte>();
            if (payloadLength > 0 && ReadAvailable(stream, payload, 0, payloadLength) != payloadLength)
            {
                throw new EndOfStreamException("Truncated frame payload.");
            }

            headerJson = Encoding.UTF8.GetString(header);
            return true;
        }

        private static void WriteInt32(Stream stream, int value)
        {
            byte[] b = BitConverter.GetBytes(value);
            stream.Write(b, 0, 4);
        }

        private static int ReadAvailable(Stream stream, byte[] buffer, int offset, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(buffer, offset + read, count - read);
                if (n <= 0) break;
                read += n;
            }

            return read;
        }
    }

    /// <summary>Typed view over one sidecar response frame.</summary>
    public sealed class WorkerResponse
    {
        public bool Ok { get; private set; }
        public string Error { get; private set; }
        public string Message { get; private set; }
        public Dictionary<string, object> Result { get; private set; }
        public string RawHeader { get; private set; }
        public byte[] Payload { get; private set; }

        public static WorkerResponse FromFrame(string headerJson, byte[] payload)
        {
            var response = new WorkerResponse { RawHeader = headerJson, Payload = payload ?? Array.Empty<byte>() };
            try
            {
                Dictionary<string, object> map = OcrCad.Core.Json.MiniJson.Parse(headerJson) as Dictionary<string, object>;
                if (map == null)
                {
                    response.Error = "invalid_response";
                    response.Message = "响应头不是有效的 JSON 对象。";
                    return response;
                }

                response.Ok = map.GetBool("ok");
                response.Error = map.GetString("error");
                response.Message = map.GetString("message");
                response.Result = map.GetMap("result");
            }
            catch (Exception ex)
            {
                response.Ok = false;
                response.Error = "invalid_response";
                response.Message = ex.Message;
            }

            return response;
        }

        public static WorkerResponse TransportError(string error, string message)
        {
            return new WorkerResponse { Ok = false, Error = error, Message = message, Payload = Array.Empty<byte>() };
        }
    }

    /// <summary>Worker identity returned by ping/info.</summary>
    public sealed class WorkerStatus
    {
        public bool Ok { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string Runtime { get; set; }
        public int ProcessId { get; set; }
        public string Error { get; set; }
        public string Message { get; set; }
        public string Endpoint { get; set; }

        public string Describe()
        {
            if (!Ok) return "不可用（" + (Error ?? "未知错误") + "）";
            return Name + " " + Version + " · " + Runtime + "（进程 " + ProcessId + "）";
        }
    }
}
