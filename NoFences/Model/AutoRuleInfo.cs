using System;

namespace NoFences.Model
{
    /// <summary>
    /// 围栏的自动归位规则：桌面目录新文件的扩展名命中 Pattern 时自动收进该围栏。
    /// </summary>
    public class AutoRuleInfo
    {
        /*
         * DO NOT RENAME PROPERTIES. Used for XML serialization.
         */

        /// <summary>规则是否启用。</summary>
        public bool Enabled { get; set; }

        /// <summary>分号分隔的小写扩展名列表，如 ".docx;.pdf;.txt"。</summary>
        public string Pattern { get; set; } = "";

        /// <summary>给定文件路径（含扩展名）是否命中本规则。</summary>
        public bool Matches(string path)
        {
            if (!Enabled || string.IsNullOrEmpty(Pattern) || string.IsNullOrEmpty(path))
                return false;
            int dot = path.LastIndexOf('.');
            if (dot < 0)
                return false;
            // 扩展名截到结尾或首个非扩展名字符（查询串等极端路径不常见，取整段即可）
            string ext = path.Substring(dot).ToLowerInvariant();
            foreach (var token in Pattern.Split(';'))
            {
                string rule = token.Trim().ToLowerInvariant();
                if (rule.Length == 0)
                    continue;
                if (!rule.StartsWith("."))
                    rule = "." + rule;
                if (ext == rule)
                    return true;
            }
            return false;
        }
    }
}
