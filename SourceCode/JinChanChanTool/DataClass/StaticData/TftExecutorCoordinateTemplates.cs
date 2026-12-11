using static JinChanChanTool.Services.AutoSetCoordinates.CoordinateCalculationService;

namespace JinChanChanTool.DataClass.StaticData
{
    /// <summary>
    /// PlanExecutor 专用的基准坐标模板：备战席、棋盘六边形、装备栏、出售目标。
    /// 与 <see cref="TftCoordinateTemplates"/> 用同一套锚点模型：
    /// 所有坐标均以“底部居中”为锚点，基于 1920x1080 的客户区分辨率，
    /// 由 <c>CoordinateCalculationService</c> 按实际窗口高度等比缩放。
    ///
    /// 重要：以下数值是按 1920x1080 下云顶之弈 PC 客户端的标准布局估算的
    /// 默认值，未在真机上逐格量过。棋盘带透视、行距不均匀，装备栏位置
    /// 随客户端版本可能移动。首次使用前必须用 PlanExecutor 的高亮/演练
    /// 模式在屏幕上核对每一格，位置不对就改这里的数值（或走手动坐标覆盖）。
    /// </summary>
    public static class TftExecutorCoordinateTemplates
    {
        /// <summary>备战席格子边长（像素，基准分辨率下）。</summary>
        public const int BenchSlotSize = 70;

        /// <summary>备战席 9 格中心点的 Y 偏移（相对底部锚点）。</summary>
        public const double BenchSlotCenterOffsetY = -195;

        /// <summary>备战席相邻格中心点的 X 间距。</summary>
        public const double BenchSlotPitchX = 80;

        /// <summary>棋盘格子基准尺寸（宽 x 高）。</summary>
        public static readonly Size BoardHexSize = new(120, 100);

        /// <summary>
        /// 棋盘 4 行中心点的 Y 偏移（相对底部锚点）。第 1 行是最靠近玩家的前排。
        /// 行距取约 95：棋盘带透视，上行看起来比下行挤，数值是估算值。
        /// </summary>
        public static readonly double[] BoardRowCenterOffsetY = { -400, -495, -590, -685 };

        /// <summary>棋盘 7 列中心点的 X 偏移（相对底部锚点，第 1 列最左）。</summary>
        public static readonly double[] BoardColumnCenterOffsetX = { -390, -260, -130, 0, 130, 260, 390 };

        /// <summary>
        /// 棋盘奇数行（第 2、4 行）的 X 半格错位。六边形网格行与行之间错开半格，
        /// 方向（左/右）以实测为准，错了就把符号反过来。
        /// </summary>
        public const double BoardStaggerOffsetX = 65;

        /// <summary>装备栏格子边长（像素，基准分辨率下）。</summary>
        public const int ItemSlotSize = 36;

        /// <summary>装备栏 10 格中心点的 Y 偏移（相对底部锚点）。</summary>
        public const double ItemSlotCenterOffsetY = -210;

        /// <summary>装备栏相邻格中心点的 X 间距。</summary>
        public const double ItemSlotPitchX = 40;

        /// <summary>装备栏第 1 格中心点的 X 偏移（相对底部锚点，最左一格）。</summary>
        public const double ItemSlotFirstCenterOffsetX = -930;

        /// <summary>
        /// 出售目标：把棋子拖到商店区任意位置即出售。取中间商店卡槽的中心附近。
        /// </summary>
        public static readonly AnchorProfile SellTarget = new(93.5, -80.5, 120, 120);

        /// <summary>
        /// 海克斯卡中心点的 X 偏移（相对底部锚点）。三张卡横向居中排列，
        /// 1920×1080 下中心 X 约 610/960/1310。估计值，未在真机上量过。
        /// </summary>
        public static readonly double[] AugmentCardCenterOffsetX = { -350, 0, 350 };

        /// <summary>海克斯卡中心点的 Y 偏移（相对底部锚点，卡面中心约在 y 540）。</summary>
        public const double AugmentCardCenterOffsetY = -540;

        /// <summary>海克斯卡基准尺寸（宽 x 高，估计值）。</summary>
        public static readonly Size AugmentCardSize = new(300, 420);

        /// <summary>第 index 张海克斯卡（1-3）的模板。</summary>
        public static AnchorProfile AugmentCard(int index)
        {
            if (index < 1 || index > 3)
                throw new ArgumentOutOfRangeException(nameof(index), index, "海克斯卡号应为 1-3。");
            return new AnchorProfile(AugmentCardCenterOffsetX[index - 1], AugmentCardCenterOffsetY,
                AugmentCardSize.Width, AugmentCardSize.Height);
        }

        /// <summary>备战席第 slot 格（1-9）的模板。</summary>
        public static AnchorProfile BenchSlot(int slot)
        {
            if (slot < 1 || slot > 9)
                throw new ArgumentOutOfRangeException(nameof(slot), slot, "备战席格号应为 1-9。");
            double offsetX = (slot - 5) * BenchSlotPitchX;
            return new AnchorProfile(offsetX, BenchSlotCenterOffsetY, BenchSlotSize, BenchSlotSize);
        }

        /// <summary>棋盘第 row 行第 col 列（均为 1 起）的模板。第 1 行是最靠近玩家的前排。</summary>
        public static AnchorProfile BoardHex(int row, int col)
        {
            if (row < 1 || row > 4)
                throw new ArgumentOutOfRangeException(nameof(row), row, "棋盘行号应为 1-4。");
            if (col < 1 || col > 7)
                throw new ArgumentOutOfRangeException(nameof(col), col, "棋盘列号应为 1-7。");
            double offsetX = BoardColumnCenterOffsetX[col - 1];
            if (row % 2 == 0)
                offsetX += BoardStaggerOffsetX;
            return new AnchorProfile(offsetX, BoardRowCenterOffsetY[row - 1],
                BoardHexSize.Width, BoardHexSize.Height);
        }

        /// <summary>装备栏第 slot 格（1-10）的模板。</summary>
        public static AnchorProfile ItemSlot(int slot)
        {
            if (slot < 1 || slot > 10)
                throw new ArgumentOutOfRangeException(nameof(slot), slot, "装备栏格号应为 1-10。");
            double offsetX = ItemSlotFirstCenterOffsetX + (slot - 1) * ItemSlotPitchX;
            return new AnchorProfile(offsetX, ItemSlotCenterOffsetY, ItemSlotSize, ItemSlotSize);
        }
    }
}
