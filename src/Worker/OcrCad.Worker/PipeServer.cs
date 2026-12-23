using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace OcrCad.Worker
{
    /// <summary>Single-connection-at-a-time named pipe server; exits after the idle timeout with no client.</summary>
    internal sealed class PipeServer
    {
        private readonly string _pipeName;
        private readonly string _token;
        private readonly int _idleSeconds;

        public PipeServer(string pipeName, string token, int idleSeconds)
        {
            _pipeName = pipeName;
            _token = token;
            _idleSeconds = idleSeconds;
        }

        public int Run()
        {
            while (true)
            {
                NamedPipeServerStream server;
                try
                {
                    server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("pipe create failed: " + ex.Message);
                    return 1;
                }

                using (server)
                {
                    Task wait = server.WaitForConnectionAsync();
                    if (_idleSeconds > 0)
                    {
                        Task completed = Task.WhenAny(wait, Task.Delay(TimeSpan.FromSeconds(_idleSeconds))).GetAwaiter().GetResult();
                        if (completed != wait)
                        {
                            return 0;
                        }
                    }
                    else
                    {
                        wait.GetAwaiter().GetResult();
                    }

                    bool shutdown;
                    try
                    {
                        shutdown = ServeConnection(server);
                    }
                    catch (IOException)
                    {
                        shutdown = false;
                    }
                    catch (ObjectDisposedException)
                    {
                        shutdown = false;
                    }

                    if (shutdown) return 0;
                }
            }
        }

        /// <summary>Serves requests on one connection until the peer disconnects. Returns true on shutdown.</summary>
        private bool ServeConnection(Stream stream)
        {
            while (true)
            {
                string header;
                byte[] payload;
                if (!Frames.TryRead(stream, out header, out payload)) return false;

                JsonDocument doc;
                try
                {
                    doc = JsonDocument.Parse(header);
                }
                catch (JsonException)
                {
                    WriteResponse(stream, -1, false, null, null, "invalid_json", "Request header is not valid JSON.");
                    continue;
                }

                using (doc)
                {
                    JsonElement root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        WriteResponse(stream, -1, false, null, null, "invalid_request", "Request header must be a JSON object.");
                        continue;
                    }

                    int id = GetInt(root, "id", 0);
                    string cmd = GetString(root, "cmd", "");
                    string token = GetString(root, "token", "");

                    if (!string.IsNullOrEmpty(_token) && !string.Equals(token, _token, StringComparison.Ordinal))
                    {
                        WriteResponse(stream, id, false, null, null, "unauthorized", "Token mismatch.");
                        return true;
                    }

                    try
                    {
                        switch (cmd)
                        {
                            case "ping":
                                WriteResponse(stream, id, true, BuildStatus(), null, null, null);
                                break;
                            case "info":
                                WriteResponse(stream, id, true, BuildInfo(), null, null, null);
                                break;
                            case "shutdown":
                                WriteResponse(stream, id, true, new Dictionary<string, object> { { "bye", true } }, null, null, null);
                                return true;
                            case "render_ocr":
                            {
                                byte[] png;
                                Dictionary<string, object> result = Session.HandleRenderOcr(root, out png);
                                WriteResponse(stream, id, true, result, png, null, null);
                                break;
                            }
                            case "cancel":
                                WorkerCancellation.Set();
                                WriteResponse(stream, id, true, new Dictionary<string, object> { { "cancelled", true } }, null, null, null);
                                break;
                            case "preview":
                            {
                                Dictionary<string, object> previewResult = Session.HandlePreview(root, payload);
                                WriteResponse(stream, id, true, previewResult, null, null, null);
                                break;
                            }
                            default:
                                WriteResponse(stream, id, false, null, null, "unknown_command", "Unknown command: " + cmd);
                                break;
                        }
                    }
                    catch (ArgumentException ex)
                    {
                        WriteResponse(stream, id, false, null, null, "invalid_request", ex.Message);
                    }
                    catch (OperationCanceledException)
                    {
                        WriteResponse(stream, id, false, null, null, "cancelled", "Request cancelled by client.");
                    }
                    catch (Exception ex)
                    {
                        WriteResponse(stream, id, false, null, null, "internal_error", ex.GetType().Name + ": " + ex.Message);
                    }
                }
            }
        }

        public static Dictionary<string, object> BuildStatus()
        {
            return new Dictionary<string, object>
            {
                { "name", Program.WorkerName },
                { "version", Program.WorkerVersion },
                { "runtime", RuntimeInformation.FrameworkDescription },
                { "pid", Environment.ProcessId }
            };
        }

        private static Dictionary<string, object> BuildInfo()
        {
            Dictionary<string, object> info = BuildStatus();
            info["architecture"] = RuntimeInformation.ProcessArchitecture.ToString();
            info["os"] = RuntimeInformation.OSDescription;
            info["capabilities"] = new Dictionary<string, object>
            {
                { "render", true },
                { "ocr", true },
                { "correction", true },
                { "preview", true }
            };
            info["commands"] = new List<object> { "ping", "info", "shutdown", "render_ocr", "preview", "cancel" };
            return info;
        }

        internal static int GetInt(JsonElement root, string name, int fallback)
        {
            JsonElement value;
            if (root.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int parsed))
            {
                return parsed;
            }

            return fallback;
        }

        internal static string GetString(JsonElement root, string name, string fallback)
        {
            JsonElement value;
            if (root.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }

            return fallback;
        }

        internal static void WriteResponse(
            Stream stream,
            int id,
            bool ok,
            Dictionary<string, object> result,
            byte[] payload,
            string error,
            string message)
        {
            var map = new Dictionary<string, object> { { "id", id }, { "ok", ok } };
            if (result != null) map["result"] = result;
            if (error != null) map["error"] = error;
            if (message != null) map["message"] = message;
            string json = JsonSerializer.Serialize(map);

            byte[] header = Encoding.UTF8.GetBytes(json);
            byte[] body = payload ?? Array.Empty<byte>();
            int total = header.Length + body.Length;

            byte[] prefix = new byte[8];
            Buffer.BlockCopy(BitConverter.GetBytes(total), 0, prefix, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(header.Length), 0, prefix, 4, 4);
            stream.Write(prefix, 0, 8);
            stream.Write(header, 0, header.Length);
            if (body.Length > 0) stream.Write(body, 0, body.Length);
            stream.Flush();
        }
    }

    /// <summary>
    /// Length-prefixed frame codec matching OcrCad.Core.Sidecar.Frames:
    /// [int32 LE totalLength][int32 LE headerLength][UTF-8 JSON header][payload bytes].
    /// The worker owns its own copy so it never references Core or host assemblies.
    /// </summary>
    internal static class Frames
    {
        public const int MaxFrameBytes = 64 * 1024 * 1024;

        public static bool TryRead(Stream stream, out string headerJson, out byte[] payload)
        {
            headerJson = null;
            payload = Array.Empty<byte>();

            byte[] prefix = new byte[8];
            int got = ReadFully(stream, prefix, 0, 8);
            if (got == 0) return false;
            if (got < 8) throw new EndOfStreamException("Truncated frame prefix.");

            int total = BitConverter.ToInt32(prefix, 0);
            int headerLength = BitConverter.ToInt32(prefix, 4);
            if (total < 0 || total > MaxFrameBytes || headerLength < 0 || headerLength > total)
            {
                throw new IOException("Invalid frame lengths.");
            }

            byte[] header = new byte[headerLength];
            if (headerLength > 0 && ReadFully(stream, header, 0, headerLength) != headerLength)
            {
                throw new EndOfStreamException("Truncated frame header.");
            }

            int payloadLength = total - headerLength;
            if (payloadLength > 0)
            {
                payload = new byte[payloadLength];
                if (ReadFully(stream, payload, 0, payloadLength) != payloadLength)
                {
                    throw new EndOfStreamException("Truncated frame payload.");
                }
            }

            headerJson = Encoding.UTF8.GetString(header);
            return true;
        }

        private static int ReadFully(Stream stream, byte[] buffer, int offset, int count)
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
}
