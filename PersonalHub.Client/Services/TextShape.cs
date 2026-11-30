namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 把一段原始文本压成"能当名字用"的短语。
    ///
    /// 为什么需要它：想法/计划里的原文常常是一整段（带着背景、情绪、自我解释），
    /// 直接被当成目标名或小项名，表格一行就能占半屏，行与行分不清。
    /// 名字是索引，不是内容 —— 原文永远留在想法库里，想看随时点回去。
    ///
    /// 这里的压缩只用于**转成目标 / 转成小项那一刻的预填**，不是悄悄截断：
    /// 结果会放进编辑框，用户看得见、改得动，确认了才落库。
    /// </summary>
    public static class TextShape
    {
        /// <summary>
        /// 先取第一句，再按字数截。截断**不加省略号**——
        /// 这段文字要放进输入框让人继续改，结尾挂个"…"会让人以为原文就断在这。
        ///
        /// max &lt;= 0 = 只取第一句、**不按字数截**。给"名字不限长"的入口用：
        /// 面板已经能滚了，长名字不会再把内容顶出屏幕，就没必要替用户砍句子。
        /// </summary>
        public static string Condense(string? text, int max)
        {
            text = (text ?? string.Empty).Replace("\r\n", "\n").Trim();
            if (text.Length == 0) return string.Empty;

            // 句读边界取最早出现的那一个：一句话里既有逗号又有句号时，句号更靠后，
            // 但逗号不该切 —— 逗号切出来往往缺主谓，读不成一句话。
            int cut = text.Length;
            foreach (char mark in new[] { '\n', '。', '！', '？', '；', '.', '!', '?' })
            {
                int i = text.IndexOf(mark);
                if (i > 0 && i < cut) cut = i;
            }

            string head = text[..cut].Trim();
            if (head.Length == 0) head = text.Trim();

            // 「第一句」短到只剩一两个字，说明切在了编号或口头语后面 ——
            // "1. 先把周报写了" 会在 "1" 后面的点断掉，预填出来就是一个孤零零的「1」
            // （用户真遇到了）。这种"句子"没有信息量，退回按字数截，让预填至少看得懂是什么事。
            if (head.Length < MinSentence) head = text;

            if (max <= 0) return head;
            return head.Length <= max ? head : head[..max];
        }

        /// <summary>「第一句」短于这个字数就不算句子，宁可退回按字数截。</summary>
        private const int MinSentence = 8;
    }
}
