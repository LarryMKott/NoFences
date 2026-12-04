using System;
using System.Collections.Generic;

namespace NoFences.Model
{
    public class FenceInfo
    {
        /* 
         * DO NOT RENAME PROPERTIES. Used for XML serialization.
         */

        public Guid Id { get; set; }

        public string Name { get; set; }

        public int PosX { get; set; }

        public int PosY { get; set; }

        /// <summary>
        /// Gets or sets the DPI scaled window width.
        /// </summary>
        public int Width { get; set; }

        /// <summary>
        /// Gets or sets the DPI scaled window height.
        /// </summary>
        public int Height { get; set; }

        public bool Locked { get; set; }

        public bool CanMinify { get; set; }

        /// <summary>
        /// Gets or sets the logical window title height.
        /// </summary>
        public int TitleHeight { get; set; } = 35;

        /// <summary>条目排序方式："custom"（添加顺序）、"name"、"type" 或 "date"。</summary>
        public string SortBy { get; set; } = "custom";

        /// <summary>排序是否为升序。</summary>
        public bool SortAscending { get; set; } = true;

        /// <summary>标题颜色（ARGB 整数），0 表示默认白色。</summary>
        public int TitleColorArgb { get; set; }

        /// <summary>背景黑色不透明度（0-255，默认 100）。</summary>
        public int BackgroundOpacity { get; set; } = 100;

        /// <summary>文件夹门户路径；为空表示普通围栏。</summary>
        public string PortalPath { get; set; }

        /// <summary>图标逻辑尺寸（DPI 缩放前像素，默认 32）。</summary>
        public int IconSizeLogical { get; set; } = 32;

        /// <summary>条目横向间距（DPI 缩放前像素，默认 6）。</summary>
        public int ItemSpacingX { get; set; } = 6;

        /// <summary>条目纵向间距（DPI 缩放前像素，默认 6）。</summary>
        public int ItemSpacingY { get; set; } = 6;

        /// <summary>标签页分组；至少含一个标签页（EnsureTabs 保证）。</summary>
        public List<FenceTabInfo> Tabs { get; set; } = new List<FenceTabInfo>();

        /// <summary>当前激活的标签页索引。</summary>
        public int ActiveTabIndex { get; set; }

        /// <summary>所属桌面分页索引（0 = 默认页）。</summary>
        public int Page { get; set; }

        /// <summary>自动归位规则；null 表示未配置（不参与桌面新文件自动收纳）。</summary>
        public AutoRuleInfo AutoRule { get; set; }

        // 兼容旧配置：无标签页时把既有条目迁移为第一个标签页（与 Files 同引用，保持互相镜像）
        public void EnsureTabs()
        {
            if (Tabs.Count == 0)
                Tabs.Add(new FenceTabInfo { Files = Files });
            if (ActiveTabIndex < 0 || ActiveTabIndex >= Tabs.Count)
                ActiveTabIndex = 0;
        }

        public List<string> Files { get; set; } = new List<string>();

        public FenceInfo()
        {

        }

        public FenceInfo(Guid id)
        {
            Id = id;
        }
    }
}
