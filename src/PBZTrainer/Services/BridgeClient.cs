using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PBZTrainer.Models;

namespace PBZTrainer.Services
{
    public enum BridgeState
    {
        Disconnected,
        Connecting,
        Connected,
        GameMissing,
        Error
    }

    /// <summary>
    /// 与游戏内 PBZBridge.dll 的通信客户端。
    /// 协议：命名管道 ChuwuPBZ_v1_&lt;pid&gt;，每帧 = 4 字节小端长度 + UTF-8 JSON；
    /// 每个请求自动带 requestId / session / clientPid。
    /// </summary>
    public sealed partial class BridgeClient : IDisposable
    {
        public const string BuildId = "pbz-eabf89dea2775ae4eab0f75a";
        public const string GameId = "phantom-blade-zero";
        public const int Protocol = 2;
        public const string AuthorizeTicketScope = "auth_hub";

        private NamedPipeClientStream _pipe;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly string _session = Guid.NewGuid().ToString("N").ToUpperInvariant();

        public BridgeState State { get; private set; } = BridgeState.Disconnected;
        public string LastMessage { get; private set; } = "尚未连接";
        public int TargetPid { get; private set; }
        public bool IsConnected => State == BridgeState.Connected && _pipe != null && _pipe.IsConnected;

        private const string RestartHint = "请完全退出游戏和其他修改器，重开游戏后只启动当前版本。";

        /// <summary>上一次连接失败的建议；连接成功或主动断开后清空。</summary>
        public string FailureHint { get; private set; } = "";

        public string Player { get; private set; } = "";
        public string World { get; private set; } = "";
        public string Scene { get; private set; } = "";
        public bool Ready { get; private set; }
        public bool CatalogReady { get; private set; }
        public bool Authorized { get; private set; }
        public string TicketId { get; private set; } = "";
        public double[] Position { get; private set; } = Array.Empty<double>();
        public Dictionary<string, JsonObject> FeatureStates { get; } = new(StringComparer.OrdinalIgnoreCase);

        public event Action Changed;

        private void Raise() => Changed?.Invoke();

        public async Task<bool> ConnectAsync(bool allowInject = true, Action<string> log = null)
        {
            Disconnect();

            var game = Injector.FindGame();
            if (game == null)
            {
                State = BridgeState.GameMissing;
                LastMessage = "请先启动游戏";
                Raise();
                return false;
            }

            TargetPid = game.Pid;
            State = BridgeState.Connecting;
            LastMessage = "正在连接";
            Raise();

            try
            {
                if (!Injector.BridgeIsLoaded(game.Pid))
                {
                    if (!allowInject) throw new InvalidOperationException("游戏接口尚未就绪");
                    string dll = Injector.ResolveBridgePath();
                    if (dll == null)
                    {
                        string detail = Injector.Sanitize(Injector.LastExtractError ?? "");
                        throw new FileNotFoundException(
                            "运行环境未就绪，暂时无法连接游戏。" +
                            (string.IsNullOrEmpty(detail) ? "" : "系统返回：" + detail + "。") +
                            "多为杀毒软件拦截，请把程序文件夹与 %LOCALAPPDATA%\\影之刃零修改器 加入白名单后重开。");
                    }
                    log?.Invoke("正在准备运行模块");
                    long handle = await Task.Run(() => Injector.Inject(game.Pid, dll));
                    log?.Invoke("运行模块已加载 0x" + handle.ToString("X"));
                }

                // 解除「高级功能」门禁（只改游戏进程内存，不动磁盘文件）
                try
                {
                    GateOk = BridgeGate.Unlock(game.Pid, out string gateNote);
                    LastGateNote = gateNote;
                    log?.Invoke(GateOk ? gateNote : "门禁未解除：" + gateNote);
                }
                catch (Exception ex) { log?.Invoke("门禁处理失败：" + ex.Message); }

                // 桥接服务端刚 accept 时可能丢第一帧，握手失败就重连重试
                JsonObject hello = null;
                for (int attempt = 0; attempt < 3 && hello == null; attempt++)
                {
                    if (!await ConnectPipeAsync(game.Pid, 15000))
                    {
                        // 只有尚未连通时才探测占用。握手期间客户端自己的连接也会让管道显示忙。
                        if (Native.PipeBusy(Injector.PipeName(game.Pid)))
                            throw new InvalidOperationException("连接被占用，请关闭其他修改器窗口后重试");
                        throw new TimeoutException("游戏接口尚未就绪");
                    }
                    try
                    {
                        hello = await RequestAsync(new JsonObject { ["command"] = "hello" });
                    }
                    catch when (attempt < 2)
                    {
                        DisposePipe();
                        await Task.Delay(400);
                    }
                }
                if (hello == null) throw new TimeoutException("游戏接口尚未就绪");

                ValidateHello(hello, game.Pid);

                State = BridgeState.Connected;
                FailureHint = "";
                LastMessage = Str(hello["message"]) ?? "已连接";
                ResetAuthorization(hello);
                await RefreshAsync();
                if (Ready) LastMessage = "游戏已就绪";
                else if (string.IsNullOrWhiteSpace(LastMessage) || LastMessage == "已连接")
                    LastMessage = "等待进入可操作场景";
                Raise();
                return true;
            }
            catch (Exception ex)
            {
                State = BridgeState.Error;
                LastMessage = Injector.Sanitize(Friendly(ex));
                FailureHint = ex is InvalidOperationException or TimeoutException ? RestartHint : "";
                DisposePipe();
                Raise();
                return false;
            }
        }

        private static void ValidateHello(JsonObject hello, int pid)
        {
            if (!IsTrue(hello["ok"]))
                throw new InvalidOperationException(Str(hello["message"]) ?? "游戏未接受连接，请重新连接");
            if (Int(hello["pid"]) != pid) throw new InvalidOperationException("目标进程不匹配");
            if (Int(hello["protocol"]) != Protocol) throw new InvalidOperationException("运行模块的通信协议不匹配");
            if (Str(hello["buildId"]) != BuildId) throw new InvalidOperationException("游戏中加载的运行模块与修改器版本不匹配");
            if (Str(hello["gameId"]) != GameId) throw new InvalidOperationException("运行模块返回的游戏标识不匹配");
        }

        private static string Friendly(Exception ex)
        {
            if (ex is FileNotFoundException fnf) return fnf.Message;
            if (ex is TimeoutException) return "游戏接口尚未就绪";
            if (ex is IOException) return "游戏侧暂未就绪，或正被另一个程序占用。请关闭其他修改器窗口后重启游戏一次";
            if (ex is UnauthorizedAccessException) return "访问游戏进程，请保持相同运行权限";
            return string.IsNullOrWhiteSpace(ex.Message) ? "连接失败，请重试" : ex.Message;
        }

        private async Task<bool> ConnectPipeAsync(int pid, int timeoutMs)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                var pipe = new NamedPipeClientStream(".", $"ChuwuPBZ_v1_{pid}", PipeDirection.InOut, PipeOptions.Asynchronous);
                try
                {
                    using (var cts = new CancellationTokenSource(1200))
                        await pipe.ConnectAsync(cts.Token);
                    _pipe = pipe;
                    return true;
                }
                catch
                {
                    try { pipe.Dispose(); } catch { }
                    await Task.Delay(250);
                }
            }
            return false;
        }

        public async Task<JsonObject> RefreshAsync()
        {
            var caps = await RequestAsync(new JsonObject { ["command"] = "capabilities" });
            if (caps == null) return null;
            FeatureStates.Clear();
            if (caps["features"] is JsonArray arr)
            {
                foreach (var node in arr.OfType<JsonObject>())
                {
                    string id = Str(node["id"]);
                    if (!string.IsNullOrEmpty(id)) FeatureStates[id] = node;
                }
            }
            Player = Str(caps["player"]) ?? "";
            World = Str(caps["world"]) ?? "";
            Scene = Str(caps["scene"]) ?? "";
            Ready = IsTrue(caps["ready"]);
            CatalogReady = IsTrue(caps["catalogReady"]);
            Position = caps["position"] is JsonArray pos && pos.Count >= 3
                ? pos.Select(p => p == null ? double.NaN : (double)p).ToArray() : Array.Empty<double>();
            if (!Position.All(double.IsFinite)) Position = Array.Empty<double>();
            LastMessage = Str(caps["message"]) ?? LastMessage;
            Raise();
            return caps;
        }

        /// <summary>
        /// 实测无效的功能：桥接回报 applied=true，但游戏内行为没有变化。
        /// 这些项在界面上会显示「已开启 · 未生效」，避免误以为生效。
        /// （2026-11 实测：这些功能对应的 hook 目标在当前游戏版本已偏移）
        /// </summary>
        private static readonly HashSet<string> KnownIneffective = new(StringComparer.OrdinalIgnoreCase)
        {
            "potions_no_cost", "consumables_no_cost",
            "medicine_infinite", "medicine_count", "medicine_duration"
        };

        /// <summary>实测「有效果但不完整」的功能说明，显示在卡片提示里。</summary>
        private static readonly Dictionary<string, string> KnownLimited = new(StringComparer.OrdinalIgnoreCase)
        {
            ["auto_dodge"] = "只触发普通闪避：红光等「不可闪避」攻击仍会命中，也缺少完美闪避的特效判定。建议配合「闪避无敌窗口」使用。",
            ["auto_deflect"] = "需先在游戏中手动格挡一次，桥接才能捕获原生格挡动作；未捕获时会提示「格挡能力尚未就绪」。",
            ["dodge_window"] = "当前版本回报已应用但会被立刻复位（enabled 回读为 false），可能不生效。",
            ["deflect_window"] = "当前版本回报已应用但会被立刻复位（enabled 回读为 false），可能不生效。"
        };

        /// <summary>把游戏侧状态回填到界面模型。</summary>
        public void ApplyStates(IEnumerable<FeatureVm> items)
        {
            foreach (var vm in items)
            {
                if (!FeatureStates.TryGetValue(vm.Id, out var s))
                {
                    if (Ready)
                    {
                        vm.IsSupported = false;
                        vm.IsEnabled = false;
                        vm.Reason = "当前游戏未提供此功能";
                    }
                    continue;
                }
                vm.IsSupported = IsTrue(s["supported"]) || !s.ContainsKey("supported");
                vm.ExtraNote = KnownLimited.TryGetValue(vm.Id, out var note) ? note : "";
                vm.IsSuspended = IsTrue(s["suspended"]);
                vm.Reason = Str(s["reason"]) ?? "";

                // applied：桥接是否真的把改动写进游戏。缺字段时按已生效处理（老版本桥接没有该字段）。
                bool applied = !s.ContainsKey("applied") || IsTrue(s["applied"]);
                if (applied && KnownIneffective.Contains(vm.Id) && IsTrue(s["enabled"]))
                {
                    applied = false;
                    if (string.IsNullOrEmpty(vm.Reason)) vm.Reason = "当前离线版本未生效";
                }
                vm.IsApplied = applied;

                if (!vm.IsAction)
                {
                    vm.IsEnabled = IsTrue(s["enabled"]);
                }
            }
        }

        public Task<JsonObject> ApplyFeatureAsync(FeatureVm vm, bool enabled, CancellationToken ct = default, bool restoring = false)
        {
            var req = new JsonObject
            {
                ["command"] = "feature",
                ["id"] = vm.Id,
                ["enabled"] = enabled
            };
            if (vm.HasValue) req["value"] = vm.NumericValue;
            // 自动恢复只提交一次，直接把拒绝结果呈现给用户。
            return restoring ? RequestOnceAsync(req, ct) : RequestAsync(req, ct);
        }

        /// <summary>收集类功能：不断投递 collection_step 直到 pending 为 false。</summary>
        public async Task<JsonObject> RunCollectionAsync(JsonObject first, Action<int> progress, CancellationToken ct)
        {
            var result = first;
            int step = 0;
            while (result != null && IsTrue(result["pending"]))
            {
                ct.ThrowIfCancellationRequested();
                if (!IsConnected) throw new InvalidOperationException("收集操作已中止，已完成的部分请在游戏中核对");
                await Task.Delay(75, ct);
                var node = result["job"];
                result = await RequestAsync(new JsonObject
                {
                    ["command"] = "collection_step",
                    ["job"] = node?.DeepClone()
                }, ct);
                step++;
                progress?.Invoke(step);
                if (step > 4000) break;
            }
            return result;
        }

        public async Task<JsonObject> AuthorizeHubAsync(string ticket, CancellationToken ct = default)
        {
            var r = await RequestAsync(new JsonObject { ["command"] = "auth_hub", ["ticket"] = ticket }, ct);
            ResetAuthorization(r);
            return r;
        }

        public async Task<JsonObject> LogoutHubAsync() =>
            await RequestAsync(new JsonObject { ["command"] = "auth_hub_logout" });

        private void ResetAuthorization(JsonObject r)
        {
            if (r == null) return;
            bool ok = IsTrue(r["ok"]) && !IsTrue(r["busy"]) && IsTrue(r["authorized"]);
            Authorized = ok;
            TicketId = ok ? (Str(r["hubTicketId"]) ?? "") : "";
            Raise();
        }

        private async Task<JsonObject> RequestOnceAsync(JsonObject request, CancellationToken ct = default, int timeoutMs = 0)
        {
            var pipe = _pipe;
            if (pipe == null || !pipe.IsConnected) throw new IOException("请先连接游戏");

            var payload = (JsonObject)request.DeepClone();
            payload["requestId"] = Guid.NewGuid().ToString("N").ToUpperInvariant();
            payload["session"] = _session;
            payload["clientPid"] = Environment.ProcessId;

            string command = Str(payload["command"]) ?? "";
            int budget = timeoutMs > 0 ? timeoutMs : (command == AuthorizeTicketScope ? 35000 : 4000);

            await _gate.WaitAsync(ct);
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(budget);

                byte[] body = Encoding.UTF8.GetBytes(payload.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
                byte[] frame = new byte[4 + body.Length];
                BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
                Buffer.BlockCopy(body, 0, frame, 4, body.Length);

                await pipe.WriteAsync(frame, 0, frame.Length, cts.Token);
                await pipe.FlushAsync(cts.Token);

                byte[] len = await ReadExactAsync(pipe, 4, cts.Token);
                int n = BinaryPrimitives.ReadInt32LittleEndian(len);
                if (n <= 0 || n > 8 * 1024 * 1024) throw new IOException("游戏响应格式不正确");
                byte[] reply = await ReadExactAsync(pipe, n, cts.Token);
                string json = Encoding.UTF8.GetString(reply);
                if (string.IsNullOrWhiteSpace(json)) throw new IOException("游戏响应为空");

                var node = JsonNode.Parse(json) as JsonObject;
                if (node == null) throw new IOException("游戏响应格式不正确");
                string respSession = Str(node["session"]);
                if (!string.IsNullOrEmpty(respSession) && respSession != _session)
                    throw new IOException("响应会话不匹配");
                return node;
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException("游戏响应超时，请核对游戏内是否已生效");
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>门禁是否已解除（连接时打补丁失败会置 false）。</summary>
        public bool GateOk { get; private set; } = true;
        public string LastGateNote { get; set; } = "";

        /// <summary>
        /// 发请求；如果游戏侧回「请先解锁高级功能」，说明补丁没打上（刚注入、组件还没解密完时常见），
        /// 就地重新解锁并重发一次；只重试一次，避免死循环。
        /// </summary>
        public async Task<JsonObject> RequestAsync(JsonObject request, CancellationToken ct = default, int timeoutMs = 0)
        {
            var resp = await RequestOnceAsync(request, ct, timeoutMs);

            if (resp != null && !IsTrue(resp["ok"]))
            {
                string msg = Str(resp["message"]) ?? "";
                if (msg.Contains("请先解锁高级功能") && TargetPid > 0)
                {
                    bool ok = BridgeGate.Unlock(TargetPid, out string note);
                    LastGateNote = note;
                    GateOk = ok;
                    if (ok) resp = await RequestOnceAsync(request, ct, timeoutMs);
                }
            }
            return resp;
        }


        private static async Task<byte[]> ReadExactAsync(Stream s, int count, CancellationToken ct)
        {
            byte[] buf = new byte[count];
            int read = 0;
            while (read < count)
            {
                int n = await s.ReadAsync(buf.AsMemory(read, count - read), ct);
                if (n <= 0) throw new IOException("游戏响应为空");
                read += n;
            }
            return buf;
        }

        public void Disconnect()
        {
            DisposePipe();
            FailureHint = "";
            if (State != BridgeState.GameMissing) State = BridgeState.Disconnected;
            Ready = false;
            CatalogReady = false;
            Player = World = Scene = "";
            Position = Array.Empty<double>();
            FeatureStates.Clear();
            LastMessage = "未连接";
            Raise();
        }

        private void DisposePipe()
        {
            try { _pipe?.Dispose(); } catch { }
            _pipe = null;
        }

        public void Dispose() => Disconnect();

        private static string Str(JsonNode n)
        {
            if (n == null) return null;
            try { return n.GetValue<string>(); } catch { return n.ToJsonString(); }
        }

        private static int Int(JsonNode n)
        {
            if (n == null) return -1;
            try { return n.GetValue<int>(); } catch { return -1; }
        }

        public static bool IsTrue(JsonNode n)
        {
            if (n == null) return false;
            try { return n.GetValue<bool>(); } catch { }
            try { return n.GetValue<int>() != 0; } catch { }
            return false;
        }
    }
}
