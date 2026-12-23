using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using OcrCad.Core.Json;

namespace OcrCad.Core.Sidecar
{
    /// <summary>Client surface used by the pipeline to talk to OcrCad.Worker.exe.</summary>
    public interface ISidecarClient : IDisposable
    {
        string WorkerPath { get; }
        WorkerStatus EnsureReady(int timeoutMs);
        WorkerStatus Ping(int timeoutMs);
        WorkerResponse Call(Dictionary<string, object> request, int timeoutMs, byte[] payload = null);
    }

    /// <summary>
    /// Launches and talks to the out-of-process sidecar over a named pipe.
    /// One worker instance per host process; a broken pipe triggers a kill + relaunch on the next EnsureReady.
    /// </summary>
    public sealed class WorkerClient : ISidecarClient
    {
        private readonly string _workerPath;
        private readonly int _idleSeconds;
        private readonly string _pipeName;
        private readonly string _token;
        private readonly object _sync = new object();

        private Process _process;
        private System.IO.Pipes.NamedPipeClientStream _pipe;
        private int _nextId;
        private string _lastStartError;

        public WorkerClient(string workerPath, int idleSeconds = 300, string pipeNameOverride = null)
        {
            _workerPath = workerPath;
            _idleSeconds = idleSeconds <= 0 ? 300 : idleSeconds;
            _token = Guid.NewGuid().ToString("N").Substring(0, 16);
            _pipeName = !string.IsNullOrEmpty(pipeNameOverride)
                ? pipeNameOverride
                : "OcrCad.Worker." + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture) + "." + _token.Substring(0, 8);
        }

        /// <summary>Signals the running worker's cancellation event (checked between OCR tiles/stages).</summary>
        public void CancelCurrent()
        {
            try
            {
                using (var handle = new EventWaitHandle(false, EventResetMode.ManualReset, "OcrCad.Cancel." + _token))
                {
                    handle.Set();
                }
            }
            catch
            {
                // cancellation is best effort
            }
        }

        public string WorkerPath { get { return _workerPath; } }
        public string PipeName { get { return _pipeName; } }

        public WorkerStatus EnsureReady(int timeoutMs)
        {
            lock (_sync)
            {
                WorkerStatus existing = PingLocked(Math.Min(timeoutMs, 400));
                if (existing.Ok) return existing;

                if (string.IsNullOrEmpty(_workerPath) || !File.Exists(_workerPath))
                {
                    return Failed("worker_not_found", "未找到 OcrCad.Worker.exe: " + (_workerPath ?? "（未配置）"));
                }

                KillWorkerLocked();
                if (!StartWorkerLocked())
                {
                    return Failed("worker_start_failed", _lastStartError ?? "识别进程启动失败");
                }

                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < timeoutMs)
                {
                    if (TryConnectLocked(150))
                    {
                        int remaining = (int)Math.Max(200, timeoutMs - sw.ElapsedMilliseconds);
                        WorkerStatus status = PingLocked(remaining);
                        if (status.Ok) return status;
                        if (status.Error == "not_running" || status.Error == "disconnected" || status.Error == "io_error")
                        {
                            // Pipe came up but the worker died during warm-up; report and let the next call retry.
                            if (_process != null && _process.HasExited)
                            {
                                return Failed("worker_exited", "识别进程在启动阶段退出，退出码 " + _process.ExitCode.ToString(CultureInfo.InvariantCulture));
                            }
                        }
                    }
                }

                return Failed("worker_timeout", "识别进程在 " + timeoutMs.ToString(CultureInfo.InvariantCulture) + " 毫秒内未响应");
            }
        }

        public WorkerStatus Ping(int timeoutMs)
        {
            lock (_sync)
            {
                return PingLocked(timeoutMs);
            }
        }

        public WorkerResponse Call(Dictionary<string, object> request, int timeoutMs, byte[] payload = null)
        {
            lock (_sync)
            {
                if (request == null) request = new Dictionary<string, object>();
                if (!TryConnectLocked(300))
                {
                    return WorkerResponse.TransportError("not_running", "识别进程未运行");
                }

                request["token"] = _token;
                if (!request.ContainsKey("id")) request["id"] = ++_nextId;

                try
                {
                    Frames.Write(_pipe, MiniJson.Serialize(request), payload);
                    NamedPipeClientStream pipe = _pipe;
                    string header = null;
                    byte[] responsePayload = null;
                    bool got = false;
                    Exception readError = null;
                    Task readTask = Task.Run(delegate
                    {
                        try
                        {
                            got = Frames.TryRead(pipe, out header, out responsePayload);
                        }
                        catch (Exception ex)
                        {
                            readError = ex;
                        }
                    });

                    int waitMs = timeoutMs <= 0 ? 30000 : timeoutMs;
                    if (!readTask.Wait(waitMs))
                    {
                        KillWorkerLocked();
                        return WorkerResponse.TransportError("timeout", "识别进程在 " + waitMs.ToString(CultureInfo.InvariantCulture) + " 毫秒内未响应");
                    }

                    if (readError != null)
                    {
                        DisposePipeLocked();
                        return WorkerResponse.TransportError("io_error", readError.Message);
                    }

                    if (!got)
                    {
                        DisposePipeLocked();
                        return WorkerResponse.TransportError("disconnected", "识别进程已关闭通信管道");
                    }

                    return WorkerResponse.FromFrame(header, responsePayload);
                }
                catch (Exception ex)
                {
                    DisposePipeLocked();
                    return WorkerResponse.TransportError("io_error", ex.Message);
                }
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                KillWorkerLocked();
            }
        }

        private WorkerStatus PingLocked(int timeoutMs)
        {
            if (!TryConnectLocked(Math.Min(Math.Max(timeoutMs, 100), 400)))
            {
                return Failed("not_running", "识别进程未运行");
            }

            WorkerResponse response = Call(new Dictionary<string, object> { { "cmd", "ping" } }, Math.Max(timeoutMs, 500));
            if (!response.Ok)
            {
                return Failed(response.Error ?? "ping_failed", response.Message);
            }

            Dictionary<string, object> result = response.Result ?? new Dictionary<string, object>();
            return new WorkerStatus
            {
                Ok = true,
                Name = result.GetString("name", "OcrCad.Worker"),
                Version = result.GetString("version", "?"),
                Runtime = result.GetString("runtime", "?"),
                ProcessId = result.GetInt("pid"),
                Endpoint = _pipeName
            };
        }

        private bool StartWorkerLocked()
        {
            try
            {
                string dir = Path.GetDirectoryName(_workerPath);
                var psi = new ProcessStartInfo
                {
                    FileName = _workerPath,
                    Arguments = "--pipe " + _pipeName + " --token " + _token + " --idle " + _idleSeconds.ToString(CultureInfo.InvariantCulture),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = string.IsNullOrEmpty(dir) ? Environment.CurrentDirectory : dir
                };

                _process = Process.Start(psi);
                _lastStartError = _process == null ? "Process.Start returned null" : null;
                return _process != null;
            }
            catch (Exception ex)
            {
                _lastStartError = ex.Message;
                return false;
            }
        }

        private bool TryConnectLocked(int timeoutMs)
        {
            if (_pipe != null && _pipe.IsConnected) return true;
            DisposePipeLocked();

            var pipe = new System.IO.Pipes.NamedPipeClientStream(".", _pipeName, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.None);
            try
            {
                pipe.Connect(timeoutMs);
                _pipe = pipe;
                return true;
            }
            catch
            {
                pipe.Dispose();
                return false;
            }
        }

        private void DisposePipeLocked()
        {
            if (_pipe == null) return;
            try { _pipe.Dispose(); }
            catch { }
            _pipe = null;
        }

        private void KillWorkerLocked()
        {
            DisposePipeLocked();
            if (_process == null) return;
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill();
                    _process.WaitForExit(1500);
                }
            }
            catch
            {
                // best effort
            }

            try { _process.Dispose(); }
            catch { }
            _process = null;
        }

        private static WorkerStatus Failed(string error, string message)
        {
            return new WorkerStatus { Ok = false, Error = error, Message = message };
        }
    }
}
