using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace DeskWidgets
{
    public class SizeOption
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public SizeOption(string key, string label) { Key = key; Label = label; }
    }

    public interface IWidgetView : IDisposable
    {
        FrameworkElement RootElement { get; }
        string StatusSummary { get; }
        void ApplyConfig(WidgetInstanceConfig cfg);
        void RefreshNow();
        void AddCustomMenuItems(ContextMenu menu, Window ownerWindow);
        void OnHostDoubleClick();
        void OnHostMouseWheel(int delta, bool shiftDown);
    }

    public interface IWidgetPlugin
    {
        string TypeId { get; }
        string DisplayName { get; }
        string Description { get; }
        string Category { get; }
        string AccentHex { get; }
        string DefaultSize { get; }
        IList<SizeOption> Sizes { get; }

        WidgetInstanceConfig CreateDefaultConfig(string id);
        IWidgetView CreateView(WidgetInstanceConfig cfg, Action onConfigChanged, Action onOpenManager, Action onOpenSettings);
        bool ShowSettingsDialog(WidgetInstanceConfig cfg, Window owner);
        FrameworkElement CreateGalleryPreview();
        string GetInstanceTitle(WidgetInstanceConfig cfg);
    }

    public static class WidgetRegistry
    {
        private static readonly List<IWidgetPlugin> _plugins = new List<IWidgetPlugin>();

        public static IReadOnlyList<IWidgetPlugin> All
        {
            get { return _plugins.AsReadOnly(); }
        }

        public static void Register(IWidgetPlugin plugin)
        {
            if (plugin == null) return;
            if (_plugins.Exists(p => string.Equals(p.TypeId, plugin.TypeId, StringComparison.OrdinalIgnoreCase))) return;
            _plugins.Add(plugin);
        }

        public static IWidgetPlugin Get(string typeId)
        {
            return _plugins.Find(p => string.Equals(p.TypeId, typeId, StringComparison.OrdinalIgnoreCase));
        }
    }
}
