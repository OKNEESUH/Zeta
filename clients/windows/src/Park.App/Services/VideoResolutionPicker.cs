using Microsoft.UI.Xaml.Controls;
using Park.Core.Localization;
using Park.Native.Bindings;

namespace Park.App.Services;

internal static class VideoResolutionPicker
{
    public static int RecommendedIndex(IReadOnlyList<VideoLine> options)
    {
        for (var i = 0; i < options.Count; i++)
            if (options[i].Preferred) return i;
        return 0;
    }

    public static ComboBox CreateCombo(VideoLine[] options, double width = 360)
    {
        var recommended = RecommendedIndex(options);
        var labels = options.Select((option, index) =>
        {
            var label = string.IsNullOrWhiteSpace(option.Label) ? $"{L.Tr("选择下载线路")} {index + 1}" : option.Label;
            return index == recommended ? $"{label} · {L.Tr("推荐")}" : label;
        }).ToArray();
        return new ComboBox { ItemsSource = labels, SelectedIndex = recommended, Width = width };
    }
}
