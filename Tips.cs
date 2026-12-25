namespace PinOCR
{
    /// <summary>
    /// 新手模式下的“教你怎么用”的提示。关掉新手模式后这些提示一律不弹，
    /// 但**报错类**提示（剪贴板没图、识别失败、保存失败）仍然走 <see cref="Toast"/>，不会静默。
    /// </summary>
    internal static class Tips
    {
        /// <summary>由 App 启动时/切换开关时写入，和 settings.ini 的 newbie 保持一致。</summary>
        public static bool Enabled { get; set; } = true;

        public static void Show(string text, double physicalX = double.NaN, double physicalY = double.NaN)
        {
            if (!Enabled || string.IsNullOrEmpty(text))
                return;

            Toast.Show(text, physicalX, physicalY);
        }
    }
}
