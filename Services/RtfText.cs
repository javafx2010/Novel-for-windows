using System.Globalization;

namespace Novel.Services
{
    /// <summary>RTF 与纯文本之间的轻量转换（供字数统计、全文检索与示例数据使用）。</summary>
    public static class RtfText
    {
        /// <summary>由若干段落生成简单 RTF（每段一个 \par）。</summary>
        public static string FromParagraphs(params string[] paragraphs)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(@"{\rtf1\ansi\deff0{\fonttbl{\f0\fnil\fcharset134 Microsoft YaHei UI;}}");
            sb.Append(@"\fs33\pard\sa60 ");
            foreach (var p in paragraphs)
            {
                foreach (var ch in p)
                {
                    switch (ch)
                    {
                        case '\\': sb.Append(@"\\"); break;
                        case '{': sb.Append(@"\{"); break;
                        case '}': sb.Append(@"\}"); break;
                        case '\r': break;
                        case '\n': sb.Append(@"\par "); break;
                        default:
                            if (ch > 127) sb.Append(@"\u").Append((short)ch).Append('?');
                            else sb.Append(ch);
                            break;
                    }
                }
                sb.Append(@"\par ");
            }
            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>从 RTF 提取可读文本（丢弃控制字与格式组）。</summary>
        public static string ToPlainText(string? rtf)
        {
            if (string.IsNullOrEmpty(rtf)) return "";

            var sb = new System.Text.StringBuilder();
            var destinationDepth = -1; // 正在丢弃的目的组（\fonttbl 等）所在嵌套深度，-1 表示无

            for (var i = 0; i < rtf.Length; i++)
            {
                var ch = rtf[i];
                switch (ch)
                {
                    case '{':
                        // 判断该组是否为需要整组丢弃的目的组
                        var rest = rtf.AsSpan(i + 1);
                        if (rest.StartsWith(@"\fonttbl") || rest.StartsWith(@"\colortbl")
                            || rest.StartsWith(@"\stylesheet") || rest.StartsWith(@"\generator")
                            || rest.StartsWith(@"\pict") || rest.StartsWith(@"\info")
                            || rest.StartsWith(@"\*\"))
                        {
                            if (destinationDepth < 0) destinationDepth = 1;
                        }
                        break;

                    case '}':
                        if (destinationDepth >= 0)
                        {
                            destinationDepth--;
                            if (destinationDepth == 0) destinationDepth = -1;
                        }
                        break;

                    case '\\':
                        i = ReadControlWord(rtf, i, sb, destinationDepth >= 0);
                        break;

                    default:
                        if (destinationDepth < 0 && ch != '\r' && ch != '\n') sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }

        /// <summary>解析以 rtf[index]=='\\' 开始的控制字 / 转义，返回新的下标。</summary>
        private static int ReadControlWord(string rtf, int index, System.Text.StringBuilder sb, bool inSkippedGroup)
        {
            var j = index + 1;
            if (j >= rtf.Length) return j;

            var c = rtf[j];
            switch (c)
            {
                case '\\':
                case '{':
                case '}':
                    if (!inSkippedGroup) sb.Append(c);
                    return j + 1;

                case '~':
                    if (!inSkippedGroup) sb.Append(' ');
                    return j + 1;

                case '\'': // \'hh 十六进制字节（按 GB2312/UTF-8 近似处理为 Unicode 失败时忽略）
                    if (j + 2 < rtf.Length
                        && byte.TryParse(rtf.AsSpan(j + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b)
                        && b < 0x80)
                    {
                        if (!inSkippedGroup) sb.Append((char)b);
                    }
                    return j + 3;

                case '\r':
                case '\n': // \ 后直接换行（\line 的源码写法）可忽略
                    return j + 1;
            }

            // 常规控制字：读取字母序列
            var k = j;
            while (k < rtf.Length && char.IsLetter(rtf[k])) k++;
            var word = rtf[(index + 1)..k];

            // 可选数字参数（可为负）
            var numEnd = k;
            if (numEnd < rtf.Length && (rtf[numEnd] == '-' || char.IsAsciiDigit(rtf[numEnd])))
            {
                var s = numEnd;
                if (rtf[s] == '-') s++;
                while (s < rtf.Length && char.IsAsciiDigit(rtf[s])) s++;
                numEnd = s;
                if (int.TryParse(rtf[k..s], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n))
                {
                    if (word == "u" && !inSkippedGroup)
                    {
                        // \uNNNN? Unicode 字符
                        var ch = (char)(n < 0 ? n + 65536 : n);
                        sb.Append(ch);
                        if (numEnd < rtf.Length && rtf[numEnd] == '?') numEnd++; // 跳过替换符 ?
                    }
                }
            }

            // 跳过控制字后的单个空格
            if (numEnd < rtf.Length && rtf[numEnd] == ' ') numEnd++;

            if (!inSkippedGroup)
            {
                switch (word)
                {
                    case "par":
                    case "line":
                        sb.Append('\n');
                        break;
                    case "tab":
                        sb.Append('\t');
                        break;
                    case "emspace":
                    case "enspace":
                    case "qmspace":
                        sb.Append(' ');
                        break;
                }
            }

            return numEnd;
        }
    }
}
