using System;
using System.Collections.Generic;

namespace SetupCraft.Core.Model
{
    /// <summary>
    /// 组件/功能单元（对标 Inno Setup Components / WiX Feature，MANIFEST 侧）。
    /// 一个 Feature 把若干安装动作归组，用户可在"组件选择"页勾选，PlanCompiler 按选择裁剪动作。
    /// 零 UI 依赖、纯数据。
    /// </summary>
    public sealed class FeatureModel
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        /// <summary>是否默认选中（页面未覆写时的初始值）。</summary>
        public bool SelectedByDefault { get; set; }
        /// <summary>是否必选（不可取消；用于核心组件）。</summary>
        public bool Required { get; set; }
        /// <summary>
        /// 是否在 Studio 设计器的组件列表里隐藏（仅影响设计视图，不影响安装）。默认 false。
        /// </summary>
        public bool Hidden { get; set; }
        /// <summary>
        /// 是否在安装向导的「选择组件」页显示该组件。默认 true（零回归：现有组件都显示）。
        /// 设为 false 时该组件不出现在选择页，但仍按 SelectedByDefault/Required 静默安装——
        /// 适用于"强制随包安装、不打扰用户选择"的组件（如运行库、卸载支持）。
        /// </summary>
        public bool ShowDuringInstall { get; set; }
        /// <summary>归属本组件的动作 Id 列表（为空表示不属于任何组件=总是安装）。</summary>
        public List<string> ActionIds { get; set; }

        public FeatureModel()
        {
            Id = string.Empty;
            Name = string.Empty;
            Description = string.Empty;
            ShowDuringInstall = true;
            ActionIds = new List<string>();
        }
    }
}
