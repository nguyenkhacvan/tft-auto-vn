using JinChanChanTool.DataClass;
using JinChanChanTool.Services.AutoSetCoordinates;
using JinChanChanTool.Services.DataServices.Interface;
using JinChanChanTool.Tools;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JinChanChanTool.Services
{
    /// <summary>
    /// 读游戏里的数字：金币、等级、经验、血量、回合（阶段-小回合，如 4-3）。
    ///
    /// 做法和 CardService 读商店名一样：按设置里的截图矩形截屏 → 放大 3 倍 →
    /// 用同一个 QueuedOCRService 识别 → 只取数字部分解析。数字矩形存在
    /// AutomaticSettings 里（GameState*Rectangle），和商店名矩形一样由用户
    /// 在设置里校准；默认值是 1920×1080 下的估计值（金币那个是从工具自带的
    /// GoldAmount 模板算出来的，其余 4 个是按 TFT 界面布局估计的，
    /// 没在真机上量过，第一次用必须对照调试截图核对）。
    ///
    /// 注意：PaddleOCR 3.0.1（Sdcb.PaddleOCR）没有公开的“只认数字”白名单
    /// API（查过官方文档，只有 AllowRotateDetection / Enable180Classification），
    /// 所以这里不用白名单，靠“放大 + 只取数字 + 范围校验”来保证准确。
    /// 每个字段读不到都返回 null 并记日志，绝不猜一个数填进去。
    ///
    /// 棋盘/备战席/装备不归这里管：游戏里那些位置没有文字，OCR 读不出来，
    /// 由 PlanExecutor 自己的模型记录（见 RESEARCH_LOOP.md）。
    ///
    /// 海克斯也归这里管：选海克斯时 3 张卡的名字是文字，可以 OCR。
    /// ReadAugmentNamesAsync 读 3 个名字（中文），用 augment_name_map.json
    /// 校验（名字必须在 map 里才算“认出来”）；没 map 时不校验，只返回原文。
    /// </summary>
    public class GameStateReader
    {
        /// <summary>一次海克斯读取的结果。</summary>
        public sealed class AugmentReadResult
        {
            /// <summary>3 张卡的名字（中文）；读不到原文的那张是 null。</summary>
            public List<string?> Names { get; } = new() { null, null, null };

            /// <summary>3 个名字里有多少个在 augment map 里（map 没加载时为 0）。</summary>
            public int KnownCount { get; set; }

            /// <summary>map 是否已加载。</summary>
            public bool MapLoaded { get; set; }

            public List<string> Log { get; } = new();
        }
        public sealed class Options
        {
            /// <summary>把每次截到的区域（放大后）存成 PNG，方便对照校准矩形。默认开。</summary>
            public bool DumpDebugImages { get; set; } = true;

            /// <summary>截图放大倍数：数字太小 OCR 容易错，放大 3 倍再认。</summary>
            public int UpscaleFactor { get; set; } = 3;
        }

        /// <summary>
        /// 一次读取的结果。每个字段都可能为 null（没配矩形 / 没检测到游戏 /
        /// OCR 读不到 / 超出合理范围），调用方只用有值的字段，不要拿 null 当 0。
        /// </summary>
        public sealed class Numbers
        {
            public int? Gold { get; set; }
            public int? Level { get; set; }
            public int? Xp { get; set; }
            public int? XpMax { get; set; }
            public int? Hp { get; set; }
            public int? Stage { get; set; }
            public int? Round { get; set; }

            /// <summary>5 个关键数都读到了（经验可以只有当前值没有上限，照样算完整）。</summary>
            public bool IsComplete => Gold.HasValue && Level.HasValue && Hp.HasValue
                && Stage.HasValue && Round.HasValue;

            public List<string> Log { get; } = new();
        }

        private readonly IAutomaticSettingsService _autoSettings;
        private readonly QueuedOCRService? _ocr;
        private readonly AutomationService? _automation;
        private readonly Options _options;
        private readonly string? _augmentMapPath;
        private HashSet<string>? _augmentNamesZh;

        /// <param name="autoSettings">自动设置服务（读 GameState*Rectangle）。</param>
        /// <param name="ocr">和 CardService 共用的 OCR 服务（不要另外 new 一个，模型很重）。</param>
        /// <param name="automation">可空：传了就先确认游戏窗口在，不传就不检查。</param>
        /// <param name="augmentMapPath">可空：augment_name_map.json 的路径；传了就按 map
        /// 校验海克斯名字，不传就不校验。</param>
        public GameStateReader(
            IAutomaticSettingsService autoSettings,
            QueuedOCRService? ocr,
            AutomationService? automation = null,
            Options? options = null,
            string? augmentMapPath = null)
        {
            _autoSettings = autoSettings;
            _ocr = ocr;
            _automation = automation;
            _options = options ?? new Options();
            _augmentMapPath = augmentMapPath;
        }

        /// <summary>读一轮数字。任何一步失败都只影响对应字段，不抛异常。</summary>
        public async Task<Numbers> ReadAsync(CancellationToken token = default)
        {
            var result = new Numbers();

            if (_automation is not null && !_automation.IsGameDetected)
            {
                result.Log.Add("Không phát hiện cửa sổ game, không đọc số.");
                return result;
            }
            if (_ocr is null)
            {
                result.Log.Add("Dịch vụ OCR không khả dụng (khởi tạo CardService thất bại), không đọc số.");
                return result;
            }

            AutomaticSettings cfg = _autoSettings.CurrentConfig;

            result.Gold = await ReadSingleAsync("金币", cfg.GameStateGoldRectangle, 0, 999, result, token);
            result.Level = await ReadSingleAsync("等级", cfg.GameStateLevelRectangle, 1, 11, result, token);
            (int? xp, int? xpMax) = await ReadPairAsync("经验", cfg.GameStateXpRectangle, 0, 200, 1, 200, result, token);
            result.Xp = xp;
            result.XpMax = xpMax;
            result.Hp = await ReadSingleAsync("血量", cfg.GameStateHpRectangle, 0, 100, result, token);
            (int? stage, int? round) = await ReadPairAsync("回合", cfg.GameStateStageRectangle, 1, 9, 1, 9, result, token);
            result.Stage = stage;
            result.Round = round;

            return result;
        }

        /// <summary>
        /// 读选海克斯时 3 张卡的名字（中文）。每张卡只取 GameStateAugmentRectangle_n
        /// 里的文字，放大 3 倍后 OCR，再按 augment map 校验：
        /// 在 map 里的名字才算“认出来”（KnownCount +1），不在 map 里的只留原文并
        /// 记日志（矩形没对准或 OCR 读错时常见，对照 GameStateDebug/海克斯*.png 校准）。
        /// 名字矩形是估计值，未在真机上量过。任何一步失败只影响对应位置，不抛异常。
        /// </summary>
        public async Task<AugmentReadResult> ReadAugmentNamesAsync(CancellationToken token = default)
        {
            var result = new AugmentReadResult();
            if (_automation is not null && !_automation.IsGameDetected)
            {
                result.Log.Add("Không phát hiện cửa sổ game, không đọc lõi.");
                return result;
            }
            if (_ocr is null)
            {
                result.Log.Add("Dịch vụ OCR không khả dụng (khởi tạo CardService thất bại), không đọc lõi.");
                return result;
            }

            HashSet<string>? known = LoadAugmentNames(result.Log);
            result.MapLoaded = known is not null;
            AutomaticSettings cfg = _autoSettings.CurrentConfig;
            Rectangle[] rects =
            {
                cfg.GameStateAugmentRectangle_1,
                cfg.GameStateAugmentRectangle_2,
                cfg.GameStateAugmentRectangle_3,
            };
            for (int i = 0; i < 3; i++)
            {
                var scratch = new Numbers();
                string? raw = await OcrRectAsync($"海克斯{i + 1}", rects[i], scratch, token);
                result.Log.AddRange(scratch.Log);
                string cleaned = CleanAugmentName(raw ?? "");
                if (cleaned.Length == 0)
                {
                    result.Log.Add($"Lõi {i + 1}: không đọc được chữ.");
                    continue;
                }
                result.Names[i] = cleaned;
                if (known is not null)
                {
                    if (known.Contains(cleaned)) result.KnownCount++;
                    else result.Log.Add($"Lõi {i + 1} “{cleaned}” không có trong augment map (hình chữ nhật chưa khớp hoặc OCR đọc sai).");
                }
            }
            return result;
        }

        /// <summary>
        /// 只留中文、ASCII 字母数字和名字里常见的标点（：+·-/!），去掉空格和 OCR
        /// 杂字；半角标点统一成 map 里的全角（: → ：, ! → ！），罗马数字统一成
        /// ASCII（Ⅱ → II）。map 的 key 就是按这个规则写的，如“棱彩巡演：K/DA”、
        /// “D个痛快！”。
        /// </summary>
        private static string CleanAugmentName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var sb = new System.Text.StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                if (c is ':' or '：') { sb.Append('：'); continue; }
                if (c is '!' or '！') { sb.Append('！'); continue; }
                if (c is 'Ⅱ') { sb.Append("II"); continue; }
                if (c is 'Ⅲ') { sb.Append("III"); continue; }
                if (c is 'Ⅰ') { sb.Append("I"); continue; }
                if ((c >= '\u4e00' && c <= '\u9fff') || char.IsLetterOrDigit(c)
                    || c is '+' or '·' or '-' or '/')
                    sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        /// <summary>读 augment_name_map.json 的 key（中文名集合），只读一次。
        /// 文件不存在或解析失败时返回 null 并记日志（调用方降级为不校验）。</summary>
        private HashSet<string>? LoadAugmentNames(List<string> log)
        {
            if (_augmentNamesZh is not null) return _augmentNamesZh;
            if (string.IsNullOrEmpty(_augmentMapPath) || !File.Exists(_augmentMapPath))
            {
                log.Add("没传 augment map 路径或文件不存在，海克斯名字不校验。");
                return null;
            }
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(_augmentMapPath));
                var names = new HashSet<string>();
                foreach (JsonProperty p in doc.RootElement.GetProperty("map").EnumerateObject())
                    names.Add(p.Name);
                _augmentNamesZh = names;
                return names;
            }
            catch (Exception ex)
            {
                log.Add($"读 augment map 失败：{ex.Message}，海克斯名字不校验。");
                return null;
            }
        }

        /// <summary>
        /// 把读到的数字转成 state_builder 的 en_state 里对应的字段
        /// （gold / level / xp / xp_max / hp / stage "4-3"）。
        /// 只有有值的字段才会出现，调用方再和其他部分（商店、棋盘、备战席）
        /// 合并成完整 state。
        /// </summary>
        public static string ToStateJson(Numbers numbers)
        {
            var fields = new Dictionary<string, object?>();
            if (numbers.Gold.HasValue) fields["gold"] = numbers.Gold.Value;
            if (numbers.Level.HasValue) fields["level"] = numbers.Level.Value;
            if (numbers.Xp.HasValue) fields["xp"] = numbers.Xp.Value;
            if (numbers.XpMax.HasValue) fields["xp_max"] = numbers.XpMax.Value;
            if (numbers.Hp.HasValue) fields["hp"] = numbers.Hp.Value;
            if (numbers.Stage.HasValue && numbers.Round.HasValue)
                fields["stage"] = $"{numbers.Stage.Value}-{numbers.Round.Value}";
            return JsonSerializer.Serialize(fields);
        }

        // ------------------------------------------------------------------
        // 字段读取
        // ------------------------------------------------------------------

        private async Task<int?> ReadSingleAsync(
            string name, Rectangle rect, int min, int max,
            Numbers result, CancellationToken token)
        {
            string raw = await OcrRectAsync(name, rect, result, token);
            if (raw is null) return null;
            int? value = ParseSingleInt(raw, min, max);
            if (value is null)
                result.Log.Add($"{name}: OCR đọc được “{raw}”, không phân tích ra số trong khoảng {min}~{max}," +
                    $"请看 GameStateDebug/{name}*.png 对照矩形。");
            return value;
        }

        private async Task<(int?, int?)> ReadPairAsync(
            string name, Rectangle rect, int min1, int max1, int min2, int max2,
            Numbers result, CancellationToken token)
        {
            string raw = await OcrRectAsync(name, rect, result, token);
            if (raw is null) return (null, null);
            (int? first, int? second) = ParsePair(raw, min1, max1, min2, max2);
            if (first is null || second is null)
                result.Log.Add($"{name}: OCR đọc được “{raw}”, không phân tích ra hai số" +
                    $"({min1}~{max1} / {min2}~{max2})，请看 GameStateDebug/{name}*.png 对照矩形。");
            return (first, second);
        }

        /// <summary>
        /// 截屏 → 放大 → OCR，返回原始文本。矩形没配置（10×10 默认值）返回 null。
        /// </summary>
        private async Task<string?> OcrRectAsync(
            string name, Rectangle rect, Numbers result, CancellationToken token)
        {
            if (!IsConfigured(rect))
            {
                result.Log.Add($"{name}: hình chữ nhật chụp màn hình chưa cấu hình (vẫn là mặc định 10×10)," +
                    $"请在设置里校准 GameState{name}Rectangle。");
                return null;
            }

            token.ThrowIfCancellationRequested();
            using Bitmap shot = ImageProcessingTool.AreaScreenshots(rect);
            using Bitmap big = Upscale(shot, _options.UpscaleFactor);
            if (_options.DumpDebugImages) SaveDebugImage(name, big);
            string text = await _ocr!.RecognizeTextAsync(big, 0, null);
            return text ?? "";
        }

        private static bool IsConfigured(Rectangle rect) => rect.Width > 10 || rect.Height > 10;

        private static Bitmap Upscale(Bitmap src, int factor)
        {
            if (factor <= 1) return new Bitmap(src);
            Bitmap big = new Bitmap(src.Width * factor, src.Height * factor, PixelFormat.Format24bppRgb);
            using Graphics g = Graphics.FromImage(big);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, 0, 0, big.Width, big.Height);
            return big;
        }

        private void SaveDebugImage(string name, Bitmap bitmap)
        {
            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "GameStateDebug");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, $"{name}_{DateTime.Now:yyyyMMdd-HHmmss}.png");
                bitmap.Save(file, ImageFormat.Png);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"保存 {name} 调试截图失败: {ex.Message}");
            }
        }

        // ------------------------------------------------------------------
        // 解析（纯函数，和 test_gamestate.py 里的镜像逻辑一一对应）
        // ------------------------------------------------------------------

        /// <summary>只留数字，其他字符（货币符号、"Lv"、空格）全去掉。</summary>
        public static string ParseDigits(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return new string(text.Where(char.IsDigit).ToArray());
        }

        /// <summary>单个整数：取数字部分，超出范围算读错，返回 null。</summary>
        public static int? ParseSingleInt(string text, int min, int max)
        {
            string digits = ParseDigits(text);
            if (digits.Length == 0) return null;
            if (!int.TryParse(digits, out int value)) return null;
            if (value < min || value > max) return null;
            return value;
        }

        /// <summary>
        /// 两个整数（如经验 "24/32"、回合 "4-3"）：按非数字切分，
        /// 必须正好切出两个数且都在范围内，否则返回 (null, null)。
        /// </summary>
        public static (int?, int?) ParsePair(string text, int min1, int max1, int min2, int max2)
        {
            if (string.IsNullOrEmpty(text)) return (null, null);
            string[] parts = Regex.Split(text, @"\D+")
                .Where(p => p.Length > 0)
                .ToArray();
            if (parts.Length != 2) return (null, null);
            if (!int.TryParse(parts[0], out int first)) return (null, null);
            if (!int.TryParse(parts[1], out int second)) return (null, null);
            if (first < min1 || first > max1) return (null, null);
            if (second < min2 || second > max2) return (null, null);
            return (first, second);
        }
    }
}
