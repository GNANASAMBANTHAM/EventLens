using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace EventLens.App.Controls;

public sealed partial class XmlSyntaxViewer : RichTextBox
{
    public static readonly DependencyProperty XmlTextProperty =
        DependencyProperty.Register(
            nameof(XmlText),
            typeof(string),
            typeof(XmlSyntaxViewer),
            new PropertyMetadata(string.Empty, OnXmlTextChanged));

    public string XmlText
    {
        get => (string)GetValue(XmlTextProperty);
        set => SetValue(XmlTextProperty, value);
    }

    [GeneratedRegex(@"(<\/?[\w:\.\-]+)|(\s+[\w:\.\-]+)(=)(""[^""]*""|'[^']*')|(\/?>)|([^<]+)", RegexOptions.Compiled)]
    private static partial Regex XmlTokenRegex();

    public XmlSyntaxViewer()
    {
        IsReadOnly = true;
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        FontFamily = new FontFamily("Cascadia Code, Cascadia Mono, Consolas, Courier New");
        FontSize = 12.5;
        IsDocumentEnabled = false;
    }

    private static void OnXmlTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is XmlSyntaxViewer viewer)
        {
            viewer.RenderXml(e.NewValue as string ?? string.Empty);
        }
    }

    public void RefreshTheme() => RenderXml(XmlText);

    private void RenderXml(string xml)
    {
        var doc = new FlowDocument
        {
            PageWidth = 2400
        };

        var paragraph = new Paragraph
        {
            Margin = new Thickness(0),
            LineHeight = 19
        };

        if (string.IsNullOrEmpty(xml))
        {
            doc.Blocks.Add(paragraph);
            Document = doc;
            return;
        }

        var punctBrush = TryFindBrush("XmlPunctuationBrush", Brushes.Gray);
        var tagBrush = TryFindBrush("XmlTagBrush", Brushes.CornflowerBlue);
        var attrNameBrush = TryFindBrush("XmlAttrNameBrush", Brushes.Goldenrod);
        var attrValBrush = TryFindBrush("XmlAttrValueBrush", Brushes.MediumSeaGreen);
        var textBrush = TryFindBrush("XmlTextBrush", Brushes.WhiteSmoke);

        // Guard against massive payloads freezing RichTextBox layout
        if (xml.Length > 65536)
        {
            paragraph.Inlines.Add(new Run(xml) { Foreground = textBrush });
            doc.Blocks.Add(paragraph);
            Document = doc;
            return;
        }

        foreach (Match m in XmlTokenRegex().Matches(xml))
        {
            if (m.Groups[1].Success)
            {
                string token = m.Groups[1].Value;
                int bracketLen = token.StartsWith("</", StringComparison.Ordinal) ? 2 : 1;
                paragraph.Inlines.Add(new Run(token[..bracketLen]) { Foreground = punctBrush });
                paragraph.Inlines.Add(new Run(token[bracketLen..]) { Foreground = tagBrush, FontWeight = FontWeights.SemiBold });
            }
            else if (m.Groups[2].Success)
            {
                paragraph.Inlines.Add(new Run(m.Groups[2].Value) { Foreground = attrNameBrush });
                paragraph.Inlines.Add(new Run(m.Groups[3].Value) { Foreground = punctBrush });
                paragraph.Inlines.Add(new Run(m.Groups[4].Value) { Foreground = attrValBrush });
            }
            else if (m.Groups[5].Success)
            {
                paragraph.Inlines.Add(new Run(m.Groups[5].Value) { Foreground = punctBrush });
            }
            else if (m.Groups[6].Success)
            {
                paragraph.Inlines.Add(new Run(m.Groups[6].Value) { Foreground = textBrush });
            }
        }

        doc.Blocks.Add(paragraph);
        Document = doc;
    }

    private Brush TryFindBrush(string key, Brush fallback) =>
        TryFindResource(key) as Brush ?? fallback;
}
