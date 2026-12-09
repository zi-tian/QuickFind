using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using QuickFind.Core;

namespace QuickFind.Controls;

/// <summary>带关键词高亮的文件名文本块：命中部分用强调色显示。</summary>
public sealed class HighlightTextBlock : TextBlock
{
    public HighlightTextBlock()
    {
        Loaded += (_, __) => ThemeService.Changed += Rebuild;
        Unloaded += (_, __) => ThemeService.Changed -= Rebuild;
    }
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(HighlightTextBlock),
        new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty QueryProperty = DependencyProperty.Register(
        nameof(Query), typeof(string), typeof(HighlightTextBlock),
        new PropertyMetadata(string.Empty, OnChanged));

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string Query
    {
        get => (string)GetValue(QueryProperty);
        set => SetValue(QueryProperty, value);
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((HighlightTextBlock)d).Rebuild();

    private void Rebuild()
    {
        Inlines.Clear();
        string text = Value ?? string.Empty;
        string query = Query ?? string.Empty;
        int idx = query.Length > 0 ? text.IndexOf(query, StringComparison.OrdinalIgnoreCase) : -1;
        if (idx < 0)
        {
            Inlines.Add(new Run(text));
            return;
        }

        var normal = BrushOf("TextBrush", Color.FromRgb(0xEC, 0xEF, 0xF3));
        var accent = BrushOf("AccentTextBrush", Color.FromRgb(0x7F, 0xB2, 0xFF));
        if (idx > 0) Inlines.Add(RunOf(text[..idx], normal, false));
        Inlines.Add(RunOf(text.Substring(idx, query.Length), accent, true));
        if (idx + query.Length < text.Length)
            Inlines.Add(RunOf(text[(idx + query.Length)..], normal, false));
    }

    private static Brush BrushOf(string key, Color fallback)
        => Application.Current?.Resources[key] is Brush brush ? brush : new SolidColorBrush(fallback);

    private static Run RunOf(string text, Brush brush, bool bold)
    {
        var run = new Run(text) { Foreground = brush };
        if (bold) run.FontWeight = FontWeights.SemiBold;
        return run;
    }
}
