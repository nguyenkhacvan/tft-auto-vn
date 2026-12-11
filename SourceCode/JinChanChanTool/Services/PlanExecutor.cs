using System.Diagnostics;
using System.Text.Json;
using JinChanChanTool.DataClass;
using JinChanChanTool.DataClass.StaticData;
using JinChanChanTool.Services.AutoSetCoordinates;
using JinChanChanTool.Services.DataServices.Interface;
using JinChanChanTool.Tools.KeyboardMouseTools;
using JinChanChanTool.Tools.MouseTools;

namespace JinChanChanTool.Services;

/// <summary>
/// PlanExecutor：把 state_builder.py 产出的已校验 round-plan JSON，用鼠标/键盘在
/// 云顶之弈 PC 客户端里执行出来（买、卖、上场、下场、合装备、站位、升级/刷新）。
///
/// 调用契约（调用方负责，执行器只做最后一道防线）：
///   1. plan 必须先经过 state_builder.py 的 validate_plan，且调用方已处理
///      plan_warnings —— 特别是有警告的 items 条目要先去掉，执行器不会
///      执行任何它自己模型里判定为不合法的步骤（见各步骤内的前置检查）。
///   2. state 用 state_builder.py 输出的英文 state（en_state）JSON：
///      board/bench 是 [{name, stars, items}]，waiting_items 是英文名列表，
///      shop 是 [{name, cost}]，另有 gold、board_max、level。
///   3. 执行器只认 PC 客户端（AutomationService.CurrentGameMode == TFT）。
///      金铲铲（模拟器）界面不同，不执行。
///
/// 执行顺序（有讲究，不能换）：卖 → 买 → 下场 → 上场 → 装备 → 前排站位 → 升级/刷新。
///   卖在先是腾备战席、回金币；买要在上场之前（刚买的可以马上上场）；
///   下场要在上场之前（腾出棋盘格）；装备在上场之后（棋子可能刚被放上去）；
///   前排站位最后调（只挪已经在场上的棋子）；升级/刷新收尾（刷新会换掉商店，
///   所以必须在买完之后；升级影响棋盘上限，也放最后）。
///
/// 位置模型：执行器自己维护一张“棋子在哪”的表（备战席 9 格、棋盘 28 格、
/// 装备栏、商店、金币），每做一步就更新。棋盘上棋子的初始位置按这个顺序找：
///   1. 上次执行存下的 executor_positions.json；
///   2. 当前阵容（LineUp）里给该棋子设好的预定站位 Position；
///   3. 找不到 = 位置未知，该棋子相关的下场/装备/站位步骤跳过并记日志。
/// 所以第一局最好从头就让执行器自己摆（它摆过的棋子位置全都知道），
/// 中途手摆过的棋子它不认——这是 v1 已知的最大限制，不是 bug。
///
/// 安全：
///   - DryRun 默认开：只记日志、只更新模型，不动鼠标。先看日志对了再开真执行。
///   - 每一步执行前都在模型里复核一次（棋子在不在该在的位置、金币够不够、
///     格子空不空），不合法就跳过该步并记日志，不会把错的点下去。
///   - 取消令牌随时可停；异常不会让鼠标卡在按下状态（finally 里一定抬起）。
///   - 点击取矩形中间三分之一内的随机点、拖拽分步移动，和 CardService 同款做法。
/// </summary>
public sealed class PlanExecutor
{
    #region 配置与结果

    /// <summary>执行选项。</summary>
    public sealed class Options
    {
        /// <summary>演练模式：只记日志、只更新模型，不动鼠标。默认 true。</summary>
        public bool DryRun { get; set; } = true;

        /// <summary>
        /// 阵容预定站位的行号含义。工具的站位编辑器把第 1 行画在面板最上方，
        /// 而游戏里最上方是后排，所以默认第 1 行 = 后排（第 4 行是前排），
        /// 即 gameRow = 5 - editorRow。实测反了就把这里改成 true。
        /// </summary>
        public bool LineupRow1IsFront { get; set; } = false;

        /// <summary>每步操作后的等待（毫秒）。不填则用设置里的 DelayAfterOperation。</summary>
        public int? DelayAfterOperationMs { get; set; }

        /// <summary>点击时左键保持时间（毫秒）。不填则用设置里的拿牌保持时间。</summary>
        public int? ClickHoldMs { get; set; }

        /// <summary>一次拖拽分几步移动鼠标。</summary>
        public int DragSteps { get; set; } = 12;

        /// <summary>拖拽每步之间的等待（毫秒）。</summary>
        public int DragStepDelayMs { get; set; } = 15;

        /// <summary>拖到目标后、松开前的停顿（毫秒），等游戏把棋子吸住。</summary>
        public int DragSettleMs { get; set; } = 80;
    }

    /// <summary>一次执行的结果：日志、跳过的步骤、执行后的 state（英文 JSON）。</summary>
    public sealed class ExecuteResult
    {
        /// <summary>是否真正开始执行（解析失败或未检测到游戏时为 false）。</summary>
        public bool Started { get; init; }

        /// <summary>按顺序的日志行（同时也写进了 LogTool）。</summary>
        public List<string> Log { get; init; } = new();

        /// <summary>被跳过的步骤及原因。</summary>
        public List<string> Skipped { get; init; } = new();

        /// <summary>执行后的英文 state JSON（可直接喂给下一轮 state_builder）。</summary>
        public string? ResultingStateJson { get; init; }

        /// <summary>执行后模型里的剩余金币。</summary>
        public int GoldLeft { get; init; }

        /// <summary>这次执行是否真的刷新了一次商店（roll）。金币不够或拿不到刷新按钮
        /// 坐标时为 false。循环靠它给每回合的 roll 次数计数：只有真 roll 才算数。</summary>
        public bool Rolled { get; init; }
    }

    #endregion

    #region 常量

    private const int BenchSlotCount = 9;
    private const int BoardRows = 4;
    private const int BoardCols = 7;
    private const int ItemSlotCount = 10;
    private const int MaxItemsPerUnit = 3;
    private const int LevelCost = 4;
    private const int RollCost = 2;

    private const string ChampionMapFile = "set19_champion_name_map.json";
    private const string ItemMapFile = "set19_item_name_map.json";
    private const string PositionsFile = "executor_positions.json";

    #endregion

    #region 依赖与状态

    private readonly IManualSettingsService _manualSettings;
    private readonly AutomationService _automation;
    private readonly IKeyboardMouseDevice _device;
    private readonly ILineUpService _lineupService;
    private readonly Options _options;
    private readonly string _dataFolder;

    private readonly int _delayAfterOperationMs;
    private readonly int _clickHoldMs;

    /// <summary>英文名 → 费用（金币）。读不到 map 文件时为空，卖棋按 0 金算（保守）。</summary>
    private readonly Dictionary<string, int> _costByEn = new(StringComparer.Ordinal);

    /// <summary>英文名 → 中文名（用来找阵容预定站位，阵容里存的是中文名）。</summary>
    private readonly Dictionary<string, string> _enToZh = new(StringComparer.Ordinal);

    /// <summary>英文装备名 → 两个散件英文名（只有能合成的才有）。</summary>
    private readonly Dictionary<string, string[]> _recipes = new(StringComparer.Ordinal);

    /// <summary>散件英文名集合（装备栏里的东西直接往棋子身上拖）。</summary>
    private readonly HashSet<string> _components = new(StringComparer.Ordinal);

    private sealed class UnitState
    {
        public required string Name { get; set; }
        public int Stars { get; set; } = 1;
        public List<string> Items { get; set; } = new();
    }

    private readonly UnitState?[] _bench = new UnitState?[BenchSlotCount];
    private readonly UnitState?[,] _board = new UnitState?[BoardRows, BoardCols];
    private readonly Dictionary<string, (int Row, int Col)> _boardIndex = new(StringComparer.Ordinal);
    private readonly List<string> _itemBench = new();
    private readonly List<(string Name, int? Cost)> _shop = new();
    private int _gold;
    private int _boardMax;
    private int _level;
    private string _stage = "";

    private readonly List<string> _log = new();
    private readonly List<string> _skipped = new();
    private bool _rolled;

    #endregion

    /// <summary>是否处于演练模式（只记日志不点鼠标）。循环用它判断 roll 是否真花了金币：
    /// 演练里的刷新只是模拟，不计入每回合的 roll 次数。</summary>
    public bool IsDryRun => _options.DryRun;

    public PlanExecutor(
        IManualSettingsService manualSettings,
        AutomationService automation,
        IKeyboardMouseDevice device,
        ILineUpService lineupService,
        Options? options = null,
        string? dataFolder = null)
    {
        _manualSettings = manualSettings ?? throw new ArgumentNullException(nameof(manualSettings));
        _automation = automation ?? throw new ArgumentNullException(nameof(automation));
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _lineupService = lineupService ?? throw new ArgumentNullException(nameof(lineupService));
        _options = options ?? new Options();
        _dataFolder = string.IsNullOrWhiteSpace(dataFolder)
            ? AppDomain.CurrentDomain.BaseDirectory
            : dataFolder;

        int configuredDelay = 120;
        int configuredHold = MouseControlTool.DefaultClickHoldMilliseconds;
        try
        {
            configuredDelay = _manualSettings.CurrentConfig.DelayAfterOperation;
            configuredHold = _manualSettings.CurrentConfig.HeroPurchaseClickHoldMilliseconds;
        }
        catch (Exception ex)
        {
            LogTool.Log($"[PlanExecutor] Đọc cài đặt thất bại, dùng giá trị mặc định: {ex.Message}");
        }
        _delayAfterOperationMs = _options.DelayAfterOperationMs ?? configuredDelay;
        _clickHoldMs = Math.Clamp(
            _options.ClickHoldMs ?? configuredHold,
            MouseControlTool.MinimumClickHoldMilliseconds,
            MouseControlTool.MaximumClickHoldMilliseconds);

        LoadDataFiles();
    }

    #region 数据文件

    private void LoadDataFiles()
    {
        try
        {
            string path = Path.Combine(_dataFolder, ChampionMapFile);
            if (!File.Exists(path))
            {
                LogTool.Log($"[PlanExecutor] Không tìm thấy {ChampionMapFile} ({_dataFolder}), bán tướng hoàn 0 vàng, không thể khớp vị trí đội hình theo tên tiếng Anh.");
                return;
            }
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("map", out JsonElement map))
            {
                foreach (JsonProperty p in map.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.String)
                        _enToZh[p.Value.GetString()!] = p.Name;
                }
            }
            if (doc.RootElement.TryGetProperty("champions", out JsonElement champs))
            {
                foreach (JsonElement c in champs.EnumerateArray())
                {
                    string? en = c.TryGetProperty("en", out JsonElement n) ? n.GetString() : null;
                    int cost = c.TryGetProperty("cost", out JsonElement co) ? co.GetInt32() : 0;
                    if (!string.IsNullOrEmpty(en) && cost > 0)
                        _costByEn[en] = cost;
                }
            }
        }
        catch (Exception ex)
        {
            LogTool.Log($"[PlanExecutor] Đọc {ChampionMapFile} thất bại: {ex.Message}");
        }

        try
        {
            string path = Path.Combine(_dataFolder, ItemMapFile);
            if (!File.Exists(path))
            {
                LogTool.Log($"[PlanExecutor] Không tìm thấy {ItemMapFile} ({_dataFolder}), sẽ bỏ qua mọi bước ghép trang bị.");
                return;
            }
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("map", out JsonElement map))
            {
                foreach (JsonProperty p in map.EnumerateObject())
                {
                    if (p.Value.TryGetProperty("en", out JsonElement en)
                        && p.Value.TryGetProperty("type", out JsonElement type)
                        && en.ValueKind == JsonValueKind.String
                        && type.GetString() == "散件")
                    {
                        _components.Add(en.GetString()!);
                    }
                }
            }
            if (doc.RootElement.TryGetProperty("recipes", out JsonElement recipes))
            {
                foreach (JsonProperty p in recipes.EnumerateObject())
                {
                    string[] comps = p.Value.EnumerateArray()
                        .Select(e => e.GetString()!)
                        .Where(s => !string.IsNullOrEmpty(s))
                        .ToArray();
                    if (comps.Length == 2)
                        _recipes[p.Name] = comps;
                }
            }
        }
        catch (Exception ex)
        {
            LogTool.Log($"[PlanExecutor] Đọc {ItemMapFile} thất bại: {ex.Message}");
        }
    }

    #endregion

    #region 入口

    /// <summary>用 JSON 字符串执行一次 plan。plan/state 的格式见类注释。</summary>
    public async Task<ExecuteResult> ExecuteAsync(string planJson, string stateJson, CancellationToken token)
    {
        _log.Clear();
        _skipped.Clear();

        JsonDocument planDoc;
        JsonDocument stateDoc;
        try
        {
            planDoc = JsonDocument.Parse(planJson);
            stateDoc = JsonDocument.Parse(stateJson);
        }
        catch (Exception ex)
        {
            Log($"Phân tích plan/state JSON thất bại: {ex.Message}");
            return new ExecuteResult { Started = false, Log = new List<string>(_log), Skipped = new List<string>(_skipped) };
        }

        using (planDoc)
        using (stateDoc)
        {
            return await ExecuteParsedAsync(planDoc.RootElement, stateDoc.RootElement, token);
        }
    }

    /// <summary>用两个 JSON 文件执行一次 plan（plan.json + state_en.json 的标准搭配）。</summary>
    public Task<ExecuteResult> ExecuteFilesAsync(string planPath, string statePath, CancellationToken token)
        => ExecuteAsync(File.ReadAllText(planPath), File.ReadAllText(statePath), token);

    private async Task<ExecuteResult> ExecuteParsedAsync(JsonElement plan, JsonElement state, CancellationToken token)
    {
        if (!_options.DryRun && (!_automation.IsGameDetected || _automation.CurrentGameMode != GameMode.TFT))
        {
            Log("Không phát hiện client Đấu Trường Chân Lý trên PC, từ chối chạy thật (chế độ diễn tập không bị ảnh hưởng).");
            return new ExecuteResult { Started = false, Log = new List<string>(_log), Skipped = new List<string>(_skipped) };
        }

        _rolled = false;
        LoadModel(state);
        Log(_options.DryRun
            ? $"演练模式：金币 {_gold}，棋盘 {CountBoard()}/{_boardMax}，备战席 {CountBench()}/9，装备栏 {string.Join("、", _itemBench)}。"
            : $"开始执行：金币 {_gold}，棋盘 {CountBoard()}/{_boardMax}，备战席 {CountBench()}/9。");

        string action = plan.TryGetProperty("action", out JsonElement a) ? a.GetString() ?? "save" : "save";
        string[] buy = ReadStringArray(plan, "buy");
        string[] sell = ReadStringArray(plan, "sell");
        string[] outNames = ReadStringArray(plan, "out");
        string[] inNames = ReadStringArray(plan, "in");
        string carry = plan.TryGetProperty("carry", out JsonElement c) ? c.GetString() ?? "" : "";
        string[] front = ReadStringArray(plan, "front");
        Dictionary<string, string[]> items = ReadItems(plan);

        // 顺序不能换：卖 → 买 → 下场 → 上场 → 装备 → 前排 → 升级/刷新。
        await ExecuteSellAsync(sell, token);
        await ExecuteBuyAsync(buy, token);
        await ExecuteOutAsync(outNames, token);
        await ExecuteInAsync(inNames, front, carry, token);
        await ExecuteItemsAsync(items, token);
        await ExecuteFrontAsync(front, token);
        await ExecuteActionAsync(action, token);

        if (!_options.DryRun)
            SavePositions();

        Log($"Thực thi xong: còn lại {_gold} vàng, bàn cờ {CountBoard()}/{_boardMax}, hàng chờ {CountBench()}/9. Đã bỏ qua {_skipped.Count} bước.");
        return new ExecuteResult
        {
            Started = true,
            Log = new List<string>(_log),
            Skipped = new List<string>(_skipped),
            ResultingStateJson = SerializeModel(),
            GoldLeft = _gold,
            Rolled = _rolled,
        };
    }

    #endregion

    #region 模型：读 state、找位置、存位置

    private void LoadModel(JsonElement state)
    {
        Array.Clear(_bench);
        Array.Clear(_board);
        _boardIndex.Clear();
        _itemBench.Clear();
        _shop.Clear();

        _gold = state.TryGetProperty("gold", out JsonElement g) ? g.GetInt32() : 0;
        _level = state.TryGetProperty("level", out JsonElement l) ? l.GetInt32() : 1;
        _boardMax = state.TryGetProperty("board_max", out JsonElement b) ? b.GetInt32() : _level;
        _stage = state.TryGetProperty("stage", out JsonElement s) ? s.GetString() ?? "" : "";

        // 备战席：state 里 bench 列表的顺序就是格子顺序（1-9 从左到右）。
        if (state.TryGetProperty("bench", out JsonElement bench))
        {
            int i = 0;
            foreach (JsonElement u in bench.EnumerateArray())
            {
                if (i >= BenchSlotCount) break;
                _bench[i++] = ParseUnit(u);
            }
        }

        if (state.TryGetProperty("waiting_items", out JsonElement waiting))
        {
            foreach (JsonElement it in waiting.EnumerateArray())
            {
                if (it.ValueKind == JsonValueKind.String)
                    _itemBench.Add(it.GetString()!);
            }
        }

        if (state.TryGetProperty("shop", out JsonElement shop))
        {
            foreach (JsonElement sh in shop.EnumerateArray())
            {
                string name = sh.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "";
                int? cost = sh.TryGetProperty("cost", out JsonElement co) && co.ValueKind == JsonValueKind.Number
                    ? co.GetInt32()
                    : null;
                _shop.Add((name, cost));
            }
        }
        while (_shop.Count < 5) _shop.Add(("", null));

        // 棋盘：state 不带位置，按“上次存档 → 阵容预定站位 → 未知”找。
        Dictionary<string, (int Row, int Col)> saved = LoadPositions();
        Dictionary<string, (int Row, int Col)> lineup = LoadLineupPositions();
        if (state.TryGetProperty("board", out JsonElement board))
        {
            foreach (JsonElement u in board.EnumerateArray())
            {
                UnitState unit = ParseUnit(u);
                (int Row, int Col)? pos = null;
                if (saved.TryGetValue(unit.Name, out (int Row, int Col) sp))
                    pos = sp;
                else if (lineup.TryGetValue(unit.Name, out (int Row, int Col) lp))
                    pos = lp;
                if (pos is { Row: >= 1 and <= BoardRows, Col: >= 1 and <= BoardCols }
                    && _board[pos.Value.Row - 1, pos.Value.Col - 1] is null)
                {
                    _board[pos.Value.Row - 1, pos.Value.Col - 1] = unit;
                }
                else
                {
                    // 位置未知：先记在“未定位”清单里（用行列 0,0 表示），
                    // 相关步骤会跳过并记日志，等下一轮 state 再说。
                    Log($"Không rõ vị trí trên bàn cờ: {unit.Name} ({unit.Stars}★), các bước xuống sân/ghép đồ/xếp vị trí sẽ bỏ qua nó.");
                }
            }
        }
        RebuildBoardIndex();
    }

    private static UnitState ParseUnit(JsonElement u)
    {
        var unit = new UnitState
        {
            Name = u.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "",
            Stars = u.TryGetProperty("stars", out JsonElement s) ? s.GetInt32() : 1,
        };
        if (u.TryGetProperty("items", out JsonElement items))
        {
            foreach (JsonElement it in items.EnumerateArray())
            {
                if (it.ValueKind == JsonValueKind.String)
                    unit.Items.Add(it.GetString()!);
            }
        }
        return unit;
    }

    private Dictionary<string, (int Row, int Col)> LoadPositions()
    {
        var result = new Dictionary<string, (int Row, int Col)>(StringComparer.Ordinal);
        try
        {
            string path = Path.Combine(_dataFolder, PositionsFile);
            if (!File.Exists(path)) return result;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (JsonProperty p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() == 2)
                {
                    result[p.Name] = (p.Value[0].GetInt32(), p.Value[1].GetInt32());
                }
            }
        }
        catch (Exception ex)
        {
            LogTool.Log($"[PlanExecutor] Đọc {PositionsFile} thất bại: {ex.Message}");
        }
        return result;
    }

    private void SavePositions()
    {
        try
        {
            var dict = new Dictionary<string, int[]>();
            foreach ((string name, (int row, int col)) in _boardIndex)
                dict[name] = new[] { row, col };
            string json = JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(_dataFolder, PositionsFile), json);
        }
        catch (Exception ex)
        {
            Log($"Lưu vị trí bàn cờ thất bại: {ex.Message}");
        }
    }

    /// <summary>阵容预定站位：英文名 →（行，列）。阵容里存的是中文名，用 map 转。</summary>
    private Dictionary<string, (int Row, int Col)> LoadLineupPositions()
    {
        var result = new Dictionary<string, (int Row, int Col)>(StringComparer.Ordinal);
        try
        {
            foreach (LineUpUnit unit in _lineupService.GetCurrentSubLineUp().LineUpUnits)
            {
                if (unit.Position.Item1 == 0 && unit.Position.Item2 == 0) continue;
                // 阵容 HeroName 是中文名：用 map 反查英文名。
                string? en = null;
                foreach ((string e, string z) in _enToZh)
                {
                    if (z == unit.HeroName) { en = e; break; }
                }
                if (en is null) continue;
                int row = _options.LineupRow1IsFront ? unit.Position.Item1 : BoardRows + 1 - unit.Position.Item1;
                int col = unit.Position.Item2;
                if (row is >= 1 and <= BoardRows && col is >= 1 and <= BoardCols)
                    result[en] = (row, col);
            }
        }
        catch (Exception ex)
        {
            LogTool.Log($"[PlanExecutor] Đọc vị trí đội hình thất bại: {ex.Message}");
        }
        return result;
    }

    private void RebuildBoardIndex()
    {
        _boardIndex.Clear();
        for (int r = 0; r < BoardRows; r++)
        {
            for (int c = 0; c < BoardCols; c++)
            {
                UnitState? u = _board[r, c];
                if (u is not null && !_boardIndex.ContainsKey(u.Name))
                    _boardIndex[u.Name] = (r + 1, c + 1);
            }
        }
    }

    private int CountBoard()
    {
        int n = 0;
        foreach (UnitState? u in _board)
            if (u is not null) n++;
        return n;
    }

    private int CountBench()
    {
        int n = 0;
        foreach (UnitState? u in _bench)
            if (u is not null) n++;
        return n;
    }

    private int FirstFreeBenchSlot()
    {
        for (int i = 0; i < BenchSlotCount; i++)
            if (_bench[i] is null) return i;
        return -1;
    }

    private int FindBenchSlot(string name)
    {
        for (int i = 0; i < BenchSlotCount; i++)
            if (_bench[i] is not null && _bench[i]!.Name == name) return i;
        return -1;
    }

    /// <summary>卖棋退款：1 星按费用，2 星按 3 倍费用 -1，3 星按 9 倍费用 -1（合出来的多扣 1 金是游戏规则）。</summary>
    private int SellRefund(string name, int stars)
    {
        if (!_costByEn.TryGetValue(name, out int cost) || cost <= 0) return 0;
        return stars switch
        {
            1 => cost,
            2 => 3 * cost - 1,
            3 => 9 * cost - 1,
            _ => cost,
        };
    }

    #endregion

    #region 执行步骤（顺序：卖 → 买 → 下场 → 上场 → 装备 → 前排 → 升级/刷新）

    private async Task ExecuteSellAsync(string[] sell, CancellationToken token)
    {
        Rectangle? sellRect = RectForDryRun(_automation.GetSellTargetRectangle());
        foreach (string name in sell)
        {
            token.ThrowIfCancellationRequested();
            int slot = FindBenchSlot(name);
            if (slot < 0)
            {
                Skip($"卖 {name}：备战席上没有它。");
                continue;
            }
            UnitState unit = _bench[slot]!;
            Rectangle? from = RectForDryRun(_automation.GetBenchSlotRectangle(slot + 1));
            if (from is null || sellRect is null)
            {
                Skip($"卖 {name}：拿不到备战席/商店坐标（游戏窗口可能丢了）。");
                continue;
            }
            await DragAsync(from.Value, sellRect.Value, token);
            _bench[slot] = null;
            int refund = SellRefund(name, unit.Stars);
            _gold += refund;
            Log($"Bán {name} ({unit.Stars}★, hàng chờ ô {slot + 1}): +{refund} vàng, còn lại {_gold} vàng.");
        }
    }

    private async Task ExecuteBuyAsync(string[] buy, CancellationToken token)
    {
        foreach (string name in buy)
        {
            token.ThrowIfCancellationRequested();
            int shopIndex = -1;
            for (int i = 0; i < _shop.Count; i++)
            {
                if (_shop[i].Name == name) { shopIndex = i; break; }
            }
            if (shopIndex < 0)
            {
                Skip($"买 {name}：商店里没有它（可能已被买走或商店已变）。");
                continue;
            }
            int cost = _shop[shopIndex].Cost ?? _costByEn.GetValueOrDefault(name, 0);
            if (cost <= 0)
            {
                Skip($"买 {name}：不知道它多少钱，不敢买。");
                continue;
            }
            if (_gold < cost)
            {
                Skip($"买 {name}：要 {cost} 金，只有 {_gold} 金。");
                continue;
            }
            int freeSlot = FirstFreeBenchSlot();
            if (freeSlot < 0)
            {
                Skip($"买 {name}：备战席满了。");
                continue;
            }
            UiElement slotElement = shopIndex switch
            {
                0 => UiElement.CardSlot1_Click,
                1 => UiElement.CardSlot2_Click,
                2 => UiElement.CardSlot3_Click,
                3 => UiElement.CardSlot4_Click,
                _ => UiElement.CardSlot5_Click,
            };
            Rectangle? rect = RectForDryRun(_automation.GetTargetRectangle(slotElement));
            if (rect is null)
            {
                Skip($"买 {name}：拿不到商店 {shopIndex + 1} 号卡槽坐标。");
                continue;
            }
            await ClickAsync(rect.Value, token);
            _shop[shopIndex] = ("", null);
            _bench[freeSlot] = new UnitState { Name = name, Stars = 1 };
            _gold -= cost;
            Log($"Mua {name} ({cost} vàng, cửa hàng ô {shopIndex + 1} → hàng chờ ô {freeSlot + 1}), còn lại {_gold} vàng.");
            CombineBenchCopies(name);
        }
    }

    /// <summary>
    /// 备战席自动合成：3 个同名 1 星变 1 个 2 星，3 个同名 2 星变 1 个 3 星，
    /// 合出来的留在最左边的那格。棋盘上的合成 v1 不处理（下一轮读 state 会纠正）。
    /// </summary>
    private void CombineBenchCopies(string name)
    {
        for (int targetStars = 1; targetStars <= 2; targetStars++)
        {
            List<int> slots = new();
            for (int i = 0; i < BenchSlotCount; i++)
            {
                if (_bench[i] is not null && _bench[i]!.Name == name && _bench[i]!.Stars == targetStars)
                    slots.Add(i);
            }
            if (slots.Count < 3) continue;
            List<string> items = new();
            foreach (int s in slots) items.AddRange(_bench[s]!.Items);
            _bench[slots[0]] = new UnitState { Name = name, Stars = targetStars + 1, Items = items.Take(MaxItemsPerUnit).ToList() };
            _bench[slots[1]] = null;
            _bench[slots[2]] = null;
            Log($"{name}: 3 tướng {targetStars}★ ở hàng chờ tự hợp thành {targetStars + 1}★.");
        }
    }

    private async Task ExecuteOutAsync(string[] outNames, CancellationToken token)
    {
        foreach (string name in outNames)
        {
            token.ThrowIfCancellationRequested();
            if (!_boardIndex.TryGetValue(name, out (int Row, int Col) pos))
            {
                Skip($"下场 {name}：不知道它在棋盘哪格（位置未知）。");
                continue;
            }
            int freeSlot = FirstFreeBenchSlot();
            if (freeSlot < 0)
            {
                Skip($"下场 {name}：备战席满了。");
                continue;
            }
            Rectangle? from = RectForDryRun(_automation.GetBoardHexRectangle(pos.Row, pos.Col));
            Rectangle? to = RectForDryRun(_automation.GetBenchSlotRectangle(freeSlot + 1));
            if (from is null || to is null)
            {
                Skip($"下场 {name}：拿不到棋盘/备战席坐标。");
                continue;
            }
            await DragAsync(from.Value, to.Value, token);
            _bench[freeSlot] = _board[pos.Row - 1, pos.Col - 1];
            _board[pos.Row - 1, pos.Col - 1] = null;
            RebuildBoardIndex();
            Log($"Cho {name} xuống sân (bàn cờ hàng {pos.Row} cột {pos.Col} → hàng chờ ô {freeSlot + 1}).");
        }
    }

    private async Task ExecuteInAsync(string[] inNames, string[] front, string carry, CancellationToken token)
    {
        var frontSet = new HashSet<string>(front, StringComparer.Ordinal);
        int nextFrontCol = 1;
        int nextMidCol = 1;
        foreach (string name in inNames)
        {
            token.ThrowIfCancellationRequested();
            int slot = FindBenchSlot(name);
            if (slot < 0)
            {
                Skip($"上场 {name}：备战席上没有它（可能买失败了）。");
                continue;
            }
            if (CountBoard() >= _boardMax)
            {
                Skip($"上场 {name}：棋盘已满 {_boardMax}/{_boardMax}。");
                continue;
            }
            (int Row, int Col) target = PickInTarget(name, frontSet, carry, ref nextFrontCol, ref nextMidCol);
            if (target.Row < 0)
            {
                Skip($"上场 {name}：棋盘没有空位。");
                continue;
            }
            Rectangle? from = RectForDryRun(_automation.GetBenchSlotRectangle(slot + 1));
            Rectangle? to = RectForDryRun(_automation.GetBoardHexRectangle(target.Row, target.Col));
            if (from is null || to is null)
            {
                Skip($"上场 {name}：拿不到备战席/棋盘坐标。");
                continue;
            }
            await DragAsync(from.Value, to.Value, token);
            UnitState moving = _bench[slot]!;
            UnitState? occupant = _board[target.Row - 1, target.Col - 1];
            _board[target.Row - 1, target.Col - 1] = moving;
            _bench[slot] = occupant; // 拖到有人占的格子会换位：被换下来的回备战席
            RebuildBoardIndex();
            Log(occupant is null
                ? $"上场 {name}（备战席 {slot + 1} 号 → 棋盘 {target.Row} 行 {target.Col} 列）。"
                : $"上场 {name}（备战席 {slot + 1} 号 → 棋盘 {target.Row} 行 {target.Col} 列），与 {occupant.Name} 换位。");
        }
    }

    /// <summary>
    /// 给上场棋子挑格子：front 里的站第 1 行（左到右），carry 站第 4 行中间，
    /// 其余站第 2 行。目标行满了就顺延到任意空格。
    /// </summary>
    private (int Row, int Col) PickInTarget(string name, HashSet<string> frontSet, string carry,
        ref int nextFrontCol, ref int nextMidCol)
    {
        if (frontSet.Contains(name))
        {
            for (int c = nextFrontCol; c <= BoardCols; c++)
            {
                if (_board[0, c - 1] is null) { nextFrontCol = c + 1; return (1, c); }
            }
        }
        else if (name == carry && !string.IsNullOrEmpty(carry))
        {
            foreach (int c in new[] { 4, 3, 5, 2, 6, 1, 7 })
            {
                if (_board[BoardRows - 1, c - 1] is null) return (BoardRows, c);
            }
        }
        else
        {
            for (int c = nextMidCol; c <= BoardCols; c++)
            {
                if (_board[1, c - 1] is null) { nextMidCol = c + 1; return (2, c); }
            }
        }
        for (int r = 0; r < BoardRows; r++)
        {
            for (int c = 0; c < BoardCols; c++)
            {
                if (_board[r, c] is null) return (r + 1, c + 1);
            }
        }
        return (-1, -1);
    }

    private async Task ExecuteItemsAsync(Dictionary<string, string[]> items, CancellationToken token)
    {
        foreach ((string unitName, string[] itemList) in items)
        {
            token.ThrowIfCancellationRequested();
            foreach (string item in itemList)
            {
                token.ThrowIfCancellationRequested();
                await GiveOneItemAsync(unitName, item, token);
            }
        }
    }

    private async Task GiveOneItemAsync(string unitName, string item, CancellationToken token)
    {
        // 先找棋子在哪：棋盘优先，备战席其次。
        Rectangle? unitRect = null;
        UnitState? unit = null;
        bool onBoard = false;
        if (_boardIndex.TryGetValue(unitName, out (int Row, int Col) pos))
        {
            unit = _board[pos.Row - 1, pos.Col - 1];
            unitRect = RectForDryRun(_automation.GetBoardHexRectangle(pos.Row, pos.Col));
            onBoard = true;
        }
        if (unit is null)
        {
            int slot = FindBenchSlot(unitName);
            if (slot >= 0)
            {
                unit = _bench[slot];
                unitRect = RectForDryRun(_automation.GetBenchSlotRectangle(slot + 1));
            }
        }
        if (unit is null || unitRect is null)
        {
            Skip($"给 {unitName} 装 {item}：找不到这棋子（位置未知或不在场上/备战席）。");
            return;
        }
        if (unit.Items.Count >= MaxItemsPerUnit)
        {
            Skip($"给 {unitName} 装 {item}：它已经有 {MaxItemsPerUnit} 件装备了。");
            return;
        }
        if (unit.Items.Contains(item))
        {
            Skip($"给 {unitName} 装 {item}：它已经有这件装备了。");
            return;
        }

        if (_recipes.TryGetValue(item, out string[]? comps))
        {
            // 能合成的：先确认两个散件都在装备栏，再动手拖（避免拖了一半发现缺一件）。
            // 注意两个散件可能是同一个（比如 Blue Buff 要 2 个眼泪）：这时必须有 2 个才行。
            int slot1 = _itemBench.IndexOf(comps[0]);
            int slot2 = comps[0] == comps[1]
                ? (slot1 < 0 ? -1 : _itemBench.IndexOf(comps[0], slot1 + 1))
                : _itemBench.IndexOf(comps[1]);
            if (slot1 < 0 || slot2 < 0)
            {
                Skip($"给 {unitName} 合 {item}：装备栏缺散件（要 {comps[0]} + {comps[1]}，现有 {string.Join("、", _itemBench)}）。");
                return;
            }
            if (!await DragItemToUnitAsync(comps[0], slot1, unitRect.Value, token)) return;
            _itemBench.RemoveAt(slot1);
            int slot2After = _itemBench.IndexOf(comps[1]);
            if (slot2After < 0)
            {
                Skip($"给 {unitName} 合 {item}：{comps[0]} 已装上，但 {comps[1]} 找不到了。");
                return;
            }
            if (!await DragItemToUnitAsync(comps[1], slot2After, unitRect.Value, token)) return;
            _itemBench.RemoveAt(slot2After);
            unit.Items.Remove(comps[0]);
            unit.Items.Add(item);
            Log($"Ghép {item} cho {unitName} ({comps[0]} + {comps[1]}){(onBoard ? "" : " (hàng chờ)")}.");
        }
        else if (_components.Contains(item))
        {
            // plan 的 items 格是放成装的，散件单独出现说明 model 搞错了
            // （validator 也会报）。不直接往棋子身上挂散件，留着以后合成。
            Skip($"给 {unitName} 装 {item}：这是散件不是成装，不直接挂上身（等凑够一对再合）。");
        }
        else
        {
            Skip($"给 {unitName} 装 {item}：这件装备合不出来（纹章/光明装来自海克斯或法球，不是装备栏能合的）。");
        }
    }

    /// <summary>把装备栏第 slot 格的散件拖到棋子身上。返回 false 表示坐标拿不到。</summary>
    private async Task<bool> DragItemToUnitAsync(string component, int slot, Rectangle unitRect, CancellationToken token)
    {
        Rectangle? from = RectForDryRun(_automation.GetItemSlotRectangle(slot + 1));
        if (from is null)
        {
            Skip($"拖 {component}：拿不到装备栏 {slot + 1} 号格坐标。");
            return false;
        }
        await DragAsync(from.Value, unitRect, token);
        return true;
    }

    private async Task ExecuteFrontAsync(string[] front, CancellationToken token)
    {
        foreach (string name in front)
        {
            token.ThrowIfCancellationRequested();
            if (!_boardIndex.TryGetValue(name, out (int Row, int Col) pos))
            {
                Skip($"前排 {name}：不知道它在棋盘哪格。");
                continue;
            }
            if (pos.Row == 1)
                continue; // 已经在前排了，不用动
            int targetCol = -1;
            for (int c = 0; c < BoardCols; c++)
            {
                if (_board[0, c] is null) { targetCol = c + 1; break; }
            }
            if (targetCol < 0)
            {
                Skip($"前排 {name}：第 1 行没有空位。");
                continue;
            }
            Rectangle? from = RectForDryRun(_automation.GetBoardHexRectangle(pos.Row, pos.Col));
            Rectangle? to = RectForDryRun(_automation.GetBoardHexRectangle(1, targetCol));
            if (from is null || to is null)
            {
                Skip($"前排 {name}：拿不到棋盘坐标。");
                continue;
            }
            await DragAsync(from.Value, to.Value, token);
            _board[0, targetCol - 1] = _board[pos.Row - 1, pos.Col - 1];
            _board[pos.Row - 1, pos.Col - 1] = null;
            RebuildBoardIndex();
            Log($"Đưa {name} lên hàng đầu (bàn cờ hàng {pos.Row} cột {pos.Col} → hàng 1 cột {targetCol}).");
        }
    }

    private async Task ExecuteActionAsync(string action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        switch (action)
        {
            case "save":
                Log("Vòng này tiết kiệm: không lên cấp, không làm mới.");
                break;
            case "level":
                if (_gold < LevelCost)
                {
                    Skip($"升级：要 {LevelCost} 金，只有 {_gold} 金。");
                    break;
                }
                Rectangle? exp = RectForDryRun(_automation.GetTargetRectangle(UiElement.ExpButton));
                if (exp is null)
                {
                    Skip("升级：拿不到经验按钮坐标。");
                    break;
                }
                await ClickAsync(exp.Value, token);
                _gold -= LevelCost;
                _level++;
                _boardMax++;
                Log($"Lên cấp {_level} (-{LevelCost} vàng, còn lại {_gold} vàng, tối đa trên bàn {_boardMax}).");
                break;
            case "roll":
                if (_gold < RollCost)
                {
                    Skip($"刷新：要 {RollCost} 金，只有 {_gold} 金。");
                    break;
                }
                Rectangle? refresh = RectForDryRun(_automation.GetTargetRectangle(UiElement.RefreshButton));
                if (refresh is null)
                {
                    Skip("刷新：拿不到刷新按钮坐标。");
                    break;
                }
                await ClickAsync(refresh.Value, token);
                _gold -= RollCost;
                _rolled = true;
                for (int i = 0; i < _shop.Count; i++) _shop[i] = ("", null);
                Log($"Làm mới cửa hàng (-{RollCost} vàng, còn lại {_gold} vàng). Lưu ý: sau khi làm mới cửa hàng đã đổi, vòng này không mua theo cửa hàng cũ nữa.");
                break;
            default:
                Skip($"action 不认识：{action}（只要 save/level/roll）。");
                break;
        }
    }

    #endregion

    #region 鼠标：点击、拖拽（与 CardService 同款做法）

    /// <summary>
    /// 演练模式下坐标拿不到（没检测到游戏）时给一个 1x1 的假矩形，让模型照常模拟、
    /// 日志照常记，只是不动鼠标；真执行时原样返回 null，调用方会跳过该步。
    /// </summary>
    private Rectangle? RectForDryRun(Rectangle? rect)
        => _options.DryRun ? rect ?? new Rectangle(0, 0, 1, 1) : rect;

    private static bool IsDummyRect(Rectangle rect) => rect.Width <= 1 && rect.Height <= 1;

    /// <summary>在矩形中间三分之一内取一个随机点（和 CardService 拿牌同款，避免总点同一个像素）。</summary>
    private static Point RandomPointInMiddleThird(Rectangle rect)
    {
        int x = Random.Shared.Next(rect.Left + rect.Width / 3, rect.Left + rect.Width * 2 / 3);
        int y = Random.Shared.Next(rect.Top + rect.Height / 3, rect.Top + rect.Height * 2 / 3);
        return new Point(x, y);
    }

    private async Task ClickAsync(Rectangle rect, CancellationToken token)
    {
        if (_options.DryRun)
        {
            Log(IsDummyRect(rect)
                ? "[DRY-RUN] 点击（未检测到游戏，无坐标，仅模拟模型）。"
                : $"[DRY-RUN] 点击 ({rect.X + rect.Width / 2}, {rect.Y + rect.Height / 2})。");
            return;
        }
        Point p = RandomPointInMiddleThird(rect);
        MouseHookTool.IncrementProgramClickCount();
        bool down = false;
        try
        {
            _device.SetMousePosition(p.X, p.Y);
            await Task.Delay(_delayAfterOperationMs, token);
            _device.MouseLeftButtonDown();
            down = true;
            if (_device.DeviceType == KeyboardMouseDeviceType.Makcu)
                await Task.Delay(2, token);
            else
                await Task.Delay(_clickHoldMs, token);
            _device.MouseLeftButtonUp();
            down = false;
            await Task.Delay(1, token);
        }
        finally
        {
            if (down)
            {
                try { _device.MouseLeftButtonUp(); }
                catch (Exception ex) { LogTool.Log($"[PlanExecutor] Nhả chuột trái ở nhánh ngoại lệ thất bại: {ex.Message}"); }
            }
            MouseHookTool.DecrementProgramClickCount();
        }
        await Task.Delay(_delayAfterOperationMs, token);
    }

    /// <summary>
    /// 拖拽：移到起点 → 按下左键 → 分步移到终点 → 停一下 → 抬起。
    /// 分步移动是关键：直接跳过去游戏可能认不出是拖拽。
    /// </summary>
    private async Task DragAsync(Rectangle from, Rectangle to, CancellationToken token)
    {
        if (_options.DryRun)
        {
            Log(IsDummyRect(from) || IsDummyRect(to)
                ? "[DRY-RUN] 拖拽（未检测到游戏，无坐标，仅模拟模型）。"
                : $"[DRY-RUN] 拖拽 ({from.X + from.Width / 2}, {from.Y + from.Height / 2}) → ({to.X + to.Width / 2}, {to.Y + to.Height / 2})。");
            return;
        }
        Point p1 = RandomPointInMiddleThird(from);
        Point p2 = RandomPointInMiddleThird(to);
        MouseHookTool.IncrementProgramClickCount();
        bool down = false;
        try
        {
            _device.SetMousePosition(p1.X, p1.Y);
            await Task.Delay(_delayAfterOperationMs, token);
            _device.MouseLeftButtonDown();
            down = true;
            int steps = Math.Max(1, _options.DragSteps);
            for (int i = 1; i <= steps; i++)
            {
                int x = p1.X + (p2.X - p1.X) * i / steps;
                int y = p1.Y + (p2.Y - p1.Y) * i / steps;
                _device.SetMousePosition(x, y);
                await Task.Delay(_options.DragStepDelayMs, token);
            }
            await Task.Delay(_options.DragSettleMs, token);
            _device.MouseLeftButtonUp();
            down = false;
            await Task.Delay(1, token);
        }
        finally
        {
            if (down)
            {
                try { _device.MouseLeftButtonUp(); }
                catch (Exception ex) { LogTool.Log($"[PlanExecutor] Nhả chuột trái ở nhánh ngoại lệ thất bại: {ex.Message}"); }
            }
            MouseHookTool.DecrementProgramClickCount();
        }
        await Task.Delay(_delayAfterOperationMs, token);
    }

    #endregion

    #region 杂项：取 plan 字段、序列化模型、校对用矩形

    private static string[] ReadStringArray(JsonElement plan, string field)
    {
        if (!plan.TryGetProperty(field, out JsonElement el) || el.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();
        return el.EnumerateArray()
            .Where(e => e.ValueKind == JsonValueKind.String)
            .Select(e => e.GetString()!)
            .Where(s => !string.IsNullOrEmpty(s))
            .ToArray();
    }

    private static Dictionary<string, string[]> ReadItems(JsonElement plan)
    {
        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (!plan.TryGetProperty("items", out JsonElement el) || el.ValueKind != JsonValueKind.Object)
            return result;
        foreach (JsonProperty p in el.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Array) continue;
            result[p.Name] = p.Value.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!)
                .Where(s => !string.IsNullOrEmpty(s))
                .ToArray();
        }
        return result;
    }

    /// <summary>把执行后的模型写回英文 state JSON（board/bench/waiting_items/shop/gold/level）。</summary>
    /// <summary>
    /// 中文名 → 英文名（查冠军 map 反向）。商店 OCR 出来的是中文名，
    /// state_builder 的 --en 模式要英文名，靠这个翻。翻不到返回 null。
    /// </summary>
    public string? ToEnglishName(string chineseName)
    {
        foreach ((string en, string zh) in _enToZh)
        {
            if (zh == chineseName) return en;
        }
        return null;
    }

    /// <summary>英文名 → 费用（查冠军 map）。不知道返回 0。</summary>
    public int GetChampionCost(string englishName)
        => _costByEn.GetValueOrDefault(englishName, 0);

    /// <summary>
    /// <summary>
    /// 点第 pick 张海克斯卡（1-3）。选海克斯是不可撤销的操作，调用方（RoundLoopService）
    /// 必须先确认 model 的 pick 合法且本回合还没选过。DryRun 只记日志不点。
    /// 返回 true 表示真的点过（live）；DryRun 或失败返回 false。
    /// </summary>
    public async Task<bool> ClickAugmentAsync(int pick, CancellationToken token = default)
    {
        if (pick < 1 || pick > 3)
        {
            Log($"Chọn lõi không hợp lệ: {pick} (phải là 1-3), bỏ qua.");
            return false;
        }
        Rectangle? rect = _automation.GetAugmentCardRectangle(pick);
        if (rect is null)
        {
            Log("Hình chữ nhật lá lõi không khả dụng (không phát hiện game hoặc không phải chế độ TFT), bỏ qua.");
            return false;
        }
        if (_options.DryRun)
        {
            Log($"[DryRun] Sẽ bấm lá lõi thứ {pick} (không bấm thật).");
            return false;
        }
        await ClickAsync(rect.Value, token);
        Log($"Đã bấm lá lõi thứ {pick}.");
        return true;
    }

    /// <summary>
    /// 把执行器当前的模型（棋盘/备战席/装备栏/商店/金币/等级）序列化成 en_state JSON。
    /// RoundLoopService 用它当底，再把 GameStateReader 的数字和 CardService 的
    /// 新商店拼进去，组成完整 state 发给 state_builder.py（--en 模式）。
    /// </summary>
    public string SerializeModel()
    {
        var board = new List<Dictionary<string, object>>();
        for (int r = 0; r < BoardRows; r++)
        {
            for (int c = 0; c < BoardCols; c++)
            {
                UnitState? u = _board[r, c];
                if (u is null) continue;
                board.Add(new Dictionary<string, object>
                {
                    ["name"] = u.Name, ["stars"] = u.Stars, ["items"] = u.Items,
                    ["row"] = r + 1, ["col"] = c + 1,
                });
            }
        }
        var bench = new List<Dictionary<string, object>>();
        foreach (UnitState? u in _bench)
        {
            if (u is null) continue;
            bench.Add(new Dictionary<string, object>
            {
                ["name"] = u.Name, ["stars"] = u.Stars, ["items"] = u.Items,
            });
        }
        var shop = _shop.Select(s => new Dictionary<string, object?>
        {
            ["name"] = s.Name, ["cost"] = s.Cost,
        }).ToList();
        var state = new Dictionary<string, object>
        {
            ["stage"] = _stage,
            ["level"] = _level,
            ["gold"] = _gold,
            ["board_max"] = _boardMax,
            ["board"] = board,
            ["bench"] = bench,
            ["waiting_items"] = _itemBench,
            ["shop"] = shop,
        };
        return JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// 校对用：返回执行器会用到的全部矩形（备战席、棋盘、装备栏、商店、经验、刷新、出售）。
    /// 调用方（主窗体）可以用它在屏幕上画出来，让用户先核对坐标再开真执行。
    /// 没有检测到游戏时返回空列表。
    /// </summary>
    public List<(string Name, Rectangle Rect)> GetAllRectangles()
    {
        var result = new List<(string, Rectangle)>();
        if (!_automation.IsGameDetected || _automation.CurrentGameMode != GameMode.TFT)
            return result;
        for (int i = 1; i <= BenchSlotCount; i++)
        {
            if (_automation.GetBenchSlotRectangle(i) is { } r) result.Add(($"备战席{i}", r));
        }
        for (int row = 1; row <= BoardRows; row++)
        {
            for (int col = 1; col <= BoardCols; col++)
            {
                if (_automation.GetBoardHexRectangle(row, col) is { } r) result.Add(($"棋盘{row}行{col}列", r));
            }
        }
        for (int i = 1; i <= ItemSlotCount; i++)
        {
            if (_automation.GetItemSlotRectangle(i) is { } r) result.Add(($"装备栏{i}", r));
        }
        for (int i = 0; i < 5; i++)
        {
            UiElement el = i switch
            {
                0 => UiElement.CardSlot1_Click,
                1 => UiElement.CardSlot2_Click,
                2 => UiElement.CardSlot3_Click,
                3 => UiElement.CardSlot4_Click,
                _ => UiElement.CardSlot5_Click,
            };
            if (_automation.GetTargetRectangle(el) is { } r) result.Add(($"商店{i + 1}", r));
        }
        if (_automation.GetTargetRectangle(UiElement.ExpButton) is { } exp) result.Add(("经验", exp));
        if (_automation.GetTargetRectangle(UiElement.RefreshButton) is { } rf) result.Add(("刷新", rf));
        if (_automation.GetSellTargetRectangle() is { } sell) result.Add(("出售目标", sell));
        return result;
    }

    private void Log(string message)
    {
        _log.Add(message);
        LogTool.Log($"[PlanExecutor] {message}");
        Debug.WriteLine($"[PlanExecutor] {message}");
    }

    private void Skip(string reason)
    {
        _skipped.Add(reason);
        Log($"Bỏ qua: {reason}");
    }

    #endregion
}
