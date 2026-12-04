using System.Collections.Generic;

namespace NoFences.Model
{
    public class FenceTabInfo
    {
        /*
         * 请勿重命名属性：XML 序列化依赖属性名。
         */

        /// <summary>标签页名称；空字符串表示随围栏名显示。</summary>
        public string Name { get; set; }

        /// <summary>该标签页收纳的条目路径。</summary>
        public List<string> Files { get; set; } = new List<string>();
    }
}
