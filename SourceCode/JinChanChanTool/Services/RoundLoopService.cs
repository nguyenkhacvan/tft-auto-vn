using JinChanChanTool.DataClass;
using JinChanChanTool.Services.DataServices.Interface;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JinChanChanTool.Services
{
    /// <summary>
    /// 自动回合循环：把读状态、问模型、执行 plan 串成一个 vòng。
    ///
    /// 每一轮（poll）读一次商店（CardService OCR 的结果），商店连续两次
    /// 看到一样、且和上次执行过的商店不一样，才算进了新回合，跑一个 cycle：
    ///   1. GameStateReader 读数字（金币/等级/经验/血量/回合）。
    ///   2. 以 PlanExecutor 的模型为底，拼上数字 + 商店新读到的牌 + 当前阵容，
    ///      组成完整 en_state，写进 WorkingFolder/loop_state.json。
    ///   3. 调 state_builder.py（--en --ask）：翻译已跳过，直接问 llama-server，
    ///      拿 plan + validator 的警告。
    ///   4. PlanExecutor 执行 plan（DryRun 开关在 executor 那边，默认开）。
    ///
    /// 触发条件特意保守：商店必须稳定出现两次才跑，避免 OCR 抖动、撕裂读取
    /// 误触发；两次 cycle 之间至少隔 MinCycleGapSeconds，避免 roll 后商店一变
    /// 就连着跑。数字没读全、llama-server 没开、state_builder 找不到时，
    /// 本轮跳过并记日志，下轮再试，不会卡死。
    ///
    /// 前置条件（缺一个就跑不起来，日志会明说）：
    ///   - WorkingFolder 里有 state_builder.py + set19_champion_name_map.json
    ///     + set19_item_name_map.json（默认是 exe 目录下的 TFT 文件夹）；
    ///   - llama-server 在跑（127.0.0.1:8080，模型 tft-qwen3-0.6b-q8_0.gguf）；
    ///   - 本机装了 Python（python 命令能在 PATH 里找到）。
    /// </summary>
    public class RoundLoopService
    {
        public sealed class Options
        {
            /// <summary>每隔几毫秒读一次商店。默认 5 秒。</summary>
            public int PollIntervalMs { get; set; } = 5000;

            /// <summary>两次 cycle 开始之间最少隔几秒，避免 roll 后连着跑。默认 15 秒。</summary>
            public int MinCycleGapSeconds { get; set; } = 15;

            /// <summary>每回合最多刷新几次商店（roll）。默认 3 次：model 再想 roll 也会被拦住，
            /// 改成省钱、买牌和上场照常。设 0 = 不限制。</summary>
            public int MaxRollsPerRound { get; set; } = 3;

            /// <summary>Python 命令。默认 "python"（走 PATH）。</summary>
            public string PythonExe { get; set; } = "python";

            /// <summary>state_builder.py 的路径。空 = WorkingFolder/state_builder.py。</summary>
            public string StateBuilderPath { get; set; } = "";

            /// <summary>工作目录：放 state_builder.py、两张 map 和每轮的 state/plan。
            /// 空 = exe 目录下的 TFT 文件夹（和 PlanExecutor 的数据目录同一个）。</summary>
            public string WorkingFolder { get; set; } = "";

            /// <summary>llama-server 地址。默认 127.0.0.1:8080。</summary>
            public string LlamaServerHost { get; set; } = "127.0.0.1";
            public int LlamaServerPort { get; set; } = 8080;

            /// <summary>等 model 回复最多几秒，超时就杀掉 python 进程。默认 180 秒
            /// （CPU 跑 0.6B 模型一轮 plan 约 10–30 秒，留足余量）。</summary>
            public int ModelTimeoutSeconds { get; set; } = 180;
        }

        private readonly CardService _cardService;
        private readonly GameStateReader _reader;
        private readonly PlanExecutor _executor;
        private readonly ILineUpService _lineupService;
        private readonly Options _options;
        private readonly Action<string> _onLog;

        private CancellationTokenSource? _cts;
        private Task? _loopTask;
        private bool _isRunning;
        private bool _startedHighlight;

        private string _lastSeenShopKey = "";
        private int _seenCount;
        private string _lastExecutedShopKey = "";
        private DateTime _lastCycleStart = DateTime.MinValue;
        private string _lastSkipReason = "";

        // 每回合的 roll 计数：回合 key 是 "stage-round"（如 "4-3"），一换回合就清零。
        private string _currentRoundKey = "";
        private int _rollsThisRound;

        // 本局已选过海克斯的回合（"2-1"/"3-2"/"4-2"），避免同一回合重复问模型；
        // 回到 1-1（新一局）时清零。
        private string _lastAugmentStage = "";

        public bool IsRunning => _isRunning;

        /// <summary>循环启动/停止时通知（MainForm 靠它同步开关状态）。</summary>
        public event Action<bool>? IsRunningChanged;

        public RoundLoopService(
            CardService cardService,
            GameStateReader reader,
            PlanExecutor executor,
            ILineUpService lineupService,
            Options? options = null,
            Action<string>? onLog = null)
        {
            _cardService = cardService;
            _reader = reader;
            _executor = executor;
            _lineupService = lineupService;
            _options = options ?? new Options();
            _onLog = onLog ?? LogTool.Log;
        }

        public string WorkingFolder => string.IsNullOrWhiteSpace(_options.WorkingFolder)
            ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TFT")
            : _options.WorkingFolder;

        private string StateBuilderPath => string.IsNullOrWhiteSpace(_options.StateBuilderPath)
            ? Path.Combine(WorkingFolder, "state_builder.py")
            : _options.StateBuilderPath;

        /// <summary>
        /// 启动循环。如果高亮和自动拿牌都没在跑，就先开高亮 OCR（不然没有商店
        /// 数据）；停止时再把它关掉（如果是本服务开的）。自动拿牌正在跑时不动它。
        /// </summary>
        public void Start()
        {
            if (_isRunning) return;
            _cts = new CancellationTokenSource();
            _isRunning = true;
            if (!_cardService.isHighLight && !_cardService.isGetCard)
            {
                _cardService.StartHighLight();
                _startedHighlight = true;
                Log("Đã bật OCR đánh dấu (để đọc cửa hàng).");
            }
            _loopTask = Task.Run(() => LoopAsync(_cts.Token));
            Log("Vòng lặp tự động chơi đã chạy.");
            try { IsRunningChanged?.Invoke(true); } catch { }
        }

        public void Stop()
        {
            if (!_isRunning) return;
            _cts?.Cancel();
            if (_startedHighlight)
            {
                _cardService.StopHighLight();
                _startedHighlight = false;
            }
            _isRunning = false;
            Log("Vòng lặp tự động chơi đã dừng.");
            try { IsRunningChanged?.Invoke(false); } catch { }
        }

        private async Task LoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(_options.PollIntervalMs, token);
                    await PollOnceAsync(token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Log($"Vòng lặp theo vòng bị lỗi (vòng sau tiếp tục): {ex.Message}");
                    Debug.WriteLine($"[RoundLoop] 回合循环出错: {ex}");
                }
            }
        }

        private async Task PollOnceAsync(CancellationToken token)
        {
            string[] shopZh = _cardService.GetCurrentShopNames();
            bool anyName = shopZh.Any(n => !string.IsNullOrWhiteSpace(n));
            if (!anyName)
            {
                // 商店还没读到（OCR 循环刚启动或游戏不在前台）：等，不记日志刷屏。
                // 但商店空着也可能是正在选海克斯（海克斯界面会盖住商店），顺手查一下。
                _lastSeenShopKey = "";
                _seenCount = 0;
                await TryAugmentAsync(token);
                return;
            }

            string key = string.Join("|", shopZh);
            if (key == _lastSeenShopKey) _seenCount++;
            else { _lastSeenShopKey = key; _seenCount = 1; }

            // 商店必须连续两次看到一样才算稳定（防 OCR 抖动和撕裂读取）。
            if (_seenCount < 2) return;
            // 这商店已经执行过了，等它变了再说。
            if (key == _lastExecutedShopKey) return;
            // 两次 cycle 之间留间隔，避免 roll 后商店一变就连着跑。
            if ((DateTime.UtcNow - _lastCycleStart).TotalSeconds < _options.MinCycleGapSeconds) return;

            _lastCycleStart = DateTime.UtcNow;
            bool executed = await RunCycleAsync(shopZh, token);
            if (executed) _lastExecutedShopKey = key;
        }

        /// <summary>跑一个完整 cycle。返回 true 表示 plan 已交给执行器执行。</summary>
        private async Task<bool> RunCycleAsync(string[] shopZh, CancellationToken token)
        {
            // 1. 读数字：缺金币/等级/血量/回合任何一个都组不出合法 state，跳过。
            GameStateReader.Numbers numbers = await _reader.ReadAsync(token);
            if (numbers.Gold is null || numbers.Level is null || numbers.Hp is null
                || numbers.Stage is null || numbers.Round is null)
            {
                LogSkip("Chưa đọc đủ số (thiếu vàng/cấp/máu/vòng), đợi vòng sau.");
                return false;
            }

            // 回合换了（stage-round 变了）就把 roll 计数清零；同一回合内一直累加。
            string roundKey = $"{numbers.Stage.Value}-{numbers.Round.Value}";
            if (roundKey != _currentRoundKey)
            {
                if (_rollsThisRound > 0)
                    Log($"Đã sang vòng {roundKey}, đếm roll đã reset (vòng trước đã roll {_rollsThisRound} lần).");
                _currentRoundKey = roundKey;
                _rollsThisRound = 0;
            }

            // 2. 组 en_state：执行器的模型打底，数字和商店用新读到的覆盖。
            JsonObject state = JsonNode.Parse(_executor.SerializeModel())!.AsObject();
            state["gold"] = numbers.Gold.Value;
            state["level"] = numbers.Level.Value;
            state["hp"] = numbers.Hp.Value;
            state["stage"] = $"{numbers.Stage.Value}-{numbers.Round.Value}";
            state["board_max"] = numbers.Level.Value;
            if (numbers.Xp.HasValue) state["xp"] = numbers.Xp.Value;
            if (numbers.XpMax.HasValue) state["xp_max"] = numbers.XpMax.Value;
            state["shop"] = BuildShopJson(shopZh);
            state["comp"] = BuildCompJson();

            Directory.CreateDirectory(WorkingFolder);
            string statePath = Path.Combine(WorkingFolder, "loop_state.json");
            string resultPath = Path.Combine(WorkingFolder, "loop_result.json");
            string planPath = Path.Combine(WorkingFolder, "loop_plan.json");
            await File.WriteAllTextAsync(statePath,
                state.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), token);

            // 3. 前置检查：state_builder.py 和 llama-server。
            if (!await CheckPrerequisitesAsync(token)) return false;

            // 4. 调 state_builder.py（--en：state 已是英文，跳过翻译，直接问模型）。
            token.ThrowIfCancellationRequested();
            (bool ok, string error) = await RunStateBuilderAsync(statePath, resultPath, token);
            if (!ok)
            {
                LogSkip($"Gọi state_builder thất bại: {error}");
                return false;
            }

            JsonObject result = JsonNode.Parse(await File.ReadAllTextAsync(resultPath, token))!.AsObject();
            if (result["error"] is JsonNode errorNode
                && errorNode.GetValue<string>() is string errorText
                && errorText.Length > 0)
            {
                LogSkip($"model lỗi: {errorText}");
                return false;
            }
            if (result["plan"] is not JsonObject plan)
            {
                LogSkip("model không trả về plan.");
                return false;
            }
            if (result["plan_warnings"] is JsonArray warnings)
            {
                foreach (JsonNode? w in warnings)
                {
                    if (w is not null) Log($"Kiểm tra plan: {w.GetValue<string>()}");
                }
            }
            // 每回合 roll 上限：model 说 roll 但本回合已到上限时，把 action 改成 save——
            // 买牌/卖牌/上场/装备/前排照常执行，只是不再刷新商店。
            if (plan["action"] is JsonNode actionNode
                && actionNode.GetValue<string>() == "roll"
                && _options.MaxRollsPerRound > 0
                && _rollsThisRound >= _options.MaxRollsPerRound)
            {
                plan["action"] = "save";
                Log($"model bảo làm mới nhưng vòng này đã roll {_rollsThisRound}/{_options.MaxRollsPerRound} lần, đổi thành tiết kiệm (mua bài/lên sân như thường).");
            }
            await File.WriteAllTextAsync(planPath,
                plan.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), token);

            // 5. 执行。用户点了停止就绝不再动鼠标。
            token.ThrowIfCancellationRequested();
            PlanExecutor.ExecuteResult execResult =
                await _executor.ExecuteFilesAsync(planPath, statePath, token);
            foreach (string line in execResult.Log) Log(line);
            // 只有真 roll 才计数：演练模式的刷新只是模拟（没动鼠标、没真花金币），不算；
            // 执行器因金币不够跳过 roll 时 Rolled 为 false，也不算。
            if (execResult.Rolled && !_executor.IsDryRun)
            {
                _rollsThisRound++;
                if (_options.MaxRollsPerRound > 0)
                    Log($"Vòng này đã làm mới {_rollsThisRound}/{_options.MaxRollsPerRound} lần.");
            }
            else if (execResult.Rolled)
            {
                Log("Chế độ diễn tập: lần làm mới này chỉ là mô phỏng, không tính vào số lần roll của vòng này.");
            }
            Log($"Thực thi xong vòng này: còn lại {execResult.GoldLeft} vàng, đã bỏ qua {execResult.Skipped.Count} bước.");
            return true;
        }

        /// <summary>前置检查：state_builder.py 存在 + llama-server 在跑。失败时记一次跳过日志。</summary>
        private async Task<bool> CheckPrerequisitesAsync(CancellationToken token)
        {
            if (!File.Exists(StateBuilderPath))
            {
                LogSkip($"Không tìm thấy {StateBuilderPath}, hãy đặt state_builder.py và các map " +
                    $"放进 {WorkingFolder}。");
                return false;
            }
            if (!await IsServerUpAsync(token))
            {
                LogSkip($"llama-server chưa chạy ({_options.LlamaServerHost}:{_options.LlamaServerPort})," +
                    "先启动它再开循环。");
                return false;
            }
            return true;
        }

        /// <summary>
        /// 商店空着时顺手查有没有在选海克斯：读回合数，是 2-1/3-2/4-2 且本回合
        /// 还没选过，就 OCR 3 张卡的名字。3 张都认出来（在 augment map 里）才
        /// 跑选 lõi cycle；认不全就等下一轮 poll（海克斯界面约 30 秒，有多次机会），
        /// 并把没认出来的名字记下来，方便对照 GameStateDebug/海克斯*.png 校准矩形。
        /// </summary>
        private async Task TryAugmentAsync(CancellationToken token)
        {
            GameStateReader.Numbers numbers;
            try { numbers = await _reader.ReadAsync(token); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { LogSkip($"Đọc số vòng thất bại (kiểm tra chọn lõi): {ex.Message}"); return; }
            if (numbers.Stage is null || numbers.Round is null) return;
            string stageKey = $"{numbers.Stage.Value}-{numbers.Round.Value}";
            if (numbers.Stage.Value == 1) _lastAugmentStage = ""; // 新一局，清零
            if (stageKey == _lastAugmentStage) return;
            if (stageKey is not ("2-1" or "3-2" or "4-2")) return;

            GameStateReader.AugmentReadResult aug = await _reader.ReadAugmentNamesAsync(token);
            foreach (string line in aug.Log) Log(line);
            int read = aug.Names.Count(n => n is not null);
            if (read < 3)
            {
                LogSkip($"Đang chọn lõi ({stageKey}) nhưng chỉ đọc được {read}/3 tên, đợi lượt quét sau.");
                return;
            }
            if (aug.MapLoaded && aug.KnownCount < 3)
            {
                LogSkip($"Đang chọn lõi ({stageKey}) nhưng chỉ nhận ra {aug.KnownCount}/3 tên," +
                    "请对照 GameStateDebug/海克斯*.png 校准矩形。");
                return;
            }
            await RunAugmentCycleAsync(stageKey, aug.Names!, numbers, token);
        }

        /// <summary>跑一个选海克斯 cycle：组 state → 问 model（--task augment）→ 点卡。</summary>
        private async Task RunAugmentCycleAsync(string stageKey, List<string?> namesZh,
            GameStateReader.Numbers numbers, CancellationToken token)
        {
            // 1. 组 en_state（和普通 cycle 一样打底，但商店空着，海克斯界面盖住了它）。
            // augment prompt 只用 stage + comp，金币/等级/血量有才填，没有就不填。
            JsonObject state = JsonNode.Parse(_executor.SerializeModel())!.AsObject();
            state["stage"] = stageKey;
            if (numbers.Gold.HasValue) state["gold"] = numbers.Gold.Value;
            if (numbers.Level.HasValue) { state["level"] = numbers.Level.Value; state["board_max"] = numbers.Level.Value; }
            if (numbers.Hp.HasValue) state["hp"] = numbers.Hp.Value;
            if (numbers.Xp.HasValue) state["xp"] = numbers.Xp.Value;
            if (numbers.XpMax.HasValue) state["xp_max"] = numbers.XpMax.Value;
            state["comp"] = BuildCompJson();

            Directory.CreateDirectory(WorkingFolder);
            string statePath = Path.Combine(WorkingFolder, "loop_state.json");
            string augmentsPath = Path.Combine(WorkingFolder, "loop_augments.json");
            string resultPath = Path.Combine(WorkingFolder, "loop_augment_result.json");
            await File.WriteAllTextAsync(statePath,
                state.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), token);
            await File.WriteAllTextAsync(augmentsPath,
                JsonSerializer.Serialize(namesZh, new JsonSerializerOptions { WriteIndented = true }), token);

            // 2. 前置检查 + 问 model。
            if (!await CheckPrerequisitesAsync(token)) return;
            token.ThrowIfCancellationRequested();
            (bool ok, string error) = await RunStateBuilderAsync(statePath, resultPath, token,
                $"--task augment --augments \"{augmentsPath}\"");
            if (!ok)
            {
                LogSkip($"Chọn lõi: gọi state_builder thất bại: {error}");
                return;
            }
            JsonObject result = JsonNode.Parse(await File.ReadAllTextAsync(resultPath, token))!.AsObject();
            if (result["error"] is JsonNode errorNode
                && errorNode.GetValue<string>() is string errorText
                && errorText.Length > 0)
            {
                LogSkip($"Chọn lõi: model lỗi: {errorText}");
                return;
            }
            int pick = 0;
            bool pickOk = result["pick"] is JsonValue pickValue
                && pickValue.TryGetValue<int>(out pick)
                && pick >= 1 && pick <= 3;
            if (!pickOk)
            {
                LogSkip("Chọn lõi: model không trả về pick 1..3.");
                return;
            }
            string pickedName = namesZh[pick - 1] ?? "?";

            // 3. 点卡。DryRun 只记日志；live 点真的。点了（或 DryRun 已“选”）就记
            // 本回合已选，避免同一回合重复问 model。
            token.ThrowIfCancellationRequested();
            bool clicked = await _executor.ClickAugmentAsync(pick, token);
            _lastAugmentStage = stageKey;
            Log(clicked
                ? $"已选海克斯 {stageKey}：第 {pick} 张“{pickedName}”。"
                : $"[DryRun] 海克斯 {stageKey}：model 选第 {pick} 张“{pickedName}”（不真的点）。");
        }

        /// <summary>商店中文名 → 英文名 + 费用。空名和翻不到的格子直接跳过并记日志。</summary>
        private JsonArray BuildShopJson(string[] shopZh)
        {
            var arr = new JsonArray();
            foreach (string zh in shopZh)
            {
                if (string.IsNullOrWhiteSpace(zh)) continue;
                string? en = _executor.ToEnglishName(zh);
                if (en is null)
                {
                    Log($"Có một lá bài trong cửa hàng không dịch được tên tiếng Anh: {zh}, bỏ qua ô này.");
                    continue;
                }
                arr.Add(new JsonObject
                {
                    ["name"] = en,
                    ["cost"] = _executor.GetChampionCost(en),
                });
            }
            return arr;
        }

        /// <summary>当前阵容 → comp（名字原样当标签，成员翻成英文）。阵容读不到就返回空 comp。</summary>
        private JsonObject BuildCompJson()
        {
            try
            {
                SubLineUp lineup = _lineupService.GetCurrentSubLineUp();
                var members = new JsonArray();
                foreach (LineUpUnit unit in lineup.LineUpUnits)
                {
                    string? en = _executor.ToEnglishName(unit.HeroName);
                    if (en is not null) members.Add(en);
                }
                return new JsonObject
                {
                    ["name_en"] = lineup.Name,
                    ["members_en"] = members,
                };
            }
            catch (Exception ex)
            {
                Log($"Đọc đội hình hiện tại thất bại (để comp trống): {ex.Message}");
                return new JsonObject
                {
                    ["name_en"] = "",
                    ["members_en"] = new JsonArray(),
                };
            }
        }

        private async Task<bool> IsServerUpAsync(CancellationToken token)
        {
            try
            {
                using var client = new TcpClient();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
                await client.ConnectAsync(_options.LlamaServerHost, _options.LlamaServerPort, linked.Token);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private async Task<(bool Ok, string Error)> RunStateBuilderAsync(
            string statePath, string resultPath, CancellationToken token, string extraArgs = "")
        {
            var psi = new ProcessStartInfo
            {
                FileName = _options.PythonExe,
                Arguments = $"\"{StateBuilderPath}\" \"{statePath}\" --en --ask --json --out \"{resultPath}\" {extraArgs}",
                WorkingDirectory = Path.GetDirectoryName(StateBuilderPath) ?? WorkingFolder,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            try
            {
                using Process proc = Process.Start(psi)!;
                // stdout 和 stderr 都要同时抽走：--json 会把整份结果打到 stdout，
                // 不抽的话管道满了 python 会堵死。
                Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync(token);
                Task<string> stderrTask = proc.StandardError.ReadToEndAsync(token);
                bool exited = proc.WaitForExit(_options.ModelTimeoutSeconds * 1000);
                if (!exited)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return (false, $"model {_options.ModelTimeoutSeconds} 秒没回，进程已杀。");
                }
                _ = await stdoutTask; // 结果以 --out 写的文件为准，stdout 只是顺手抽掉
                string stderr = await stderrTask;
                if (proc.ExitCode != 0)
                    return (false, $"state_builder 退出码 {proc.ExitCode}：{stderr.Trim()}");
                if (!File.Exists(resultPath))
                    return (false, "state_builder 没写出结果文件。");
                return (true, "");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        /// <summary>同一种跳过原因只记一次，避免数字没读全时每 5 秒刷一条日志。</summary>
        private void LogSkip(string reason)
        {
            if (reason == _lastSkipReason) return;
            _lastSkipReason = reason;
            Log($"Bỏ qua vòng này: {reason}");
        }

        private void Log(string message)
        {
            try { _onLog(message); } catch { }
            Debug.WriteLine($"[RoundLoop] {message}");
        }
    }
}
