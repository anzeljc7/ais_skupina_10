using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Insurance.Documents;

/// <summary>A customer document of Zavarovalnica AIS: A4, the insurer's header, a title, the content and page numbers.</summary>
public static class CustomerDocument
{
    public const string Insurer = "Zavarovalnica AIS";

    private static readonly string Accent = "#1f4e79";

    static CustomerDocument() => QuestPDF.Settings.License = LicenseType.Community;

    /// <summary>Renders the document; <paramref name="content"/> fills the page body.</summary>
    public static byte[] Render(string title, string subtitle, Action<ColumnDescriptor> content) =>
        Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(10).LineHeight(1.3f));

            page.Header().PaddingBottom(12).BorderBottom(1).BorderColor(Accent).Row(row =>
            {
                row.RelativeItem().Column(column =>
                {
                    column.Item().Text(Insurer).FontSize(9).FontColor(Colors.Grey.Darken2);
                    column.Item().Text(title).FontSize(18).SemiBold().FontColor(Accent);
                    column.Item().Text(subtitle).FontSize(10).FontColor(Colors.Grey.Darken2);
                });
            });

            page.Content().PaddingVertical(14).Column(column =>
            {
                column.Spacing(10);
                content(column);
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.DefaultTextStyle(style => style.FontSize(8).FontColor(Colors.Grey.Darken1));
                text.Span($"{Insurer} · stran ");
                text.CurrentPageNumber();
                text.Span(" od ");
                text.TotalPages();
            });
        })).GeneratePdf();

    /// <summary>A heading inside the content.</summary>
    public static void Heading(this ColumnDescriptor column, string text) =>
        column.Item().PaddingTop(6).Text(text).FontSize(12).SemiBold().FontColor(Accent);

    /// <summary>Label and value rows (e.g. vehicle, cover, amounts).</summary>
    public static void Facts(this ColumnDescriptor column, IEnumerable<(string Label, string Value)> rows, bool lastIsTotal = false)
    {
        var list = rows.ToList();
        column.Item().Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn(2);
                columns.RelativeColumn(3);
            });
            for (var i = 0; i < list.Count; i++)
            {
                var total = lastIsTotal && i == list.Count - 1;
                var label = table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(4).Text(list[i].Label);
                var value = table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(4).Text(list[i].Value);
                if (total)
                {
                    label.SemiBold();
                    value.SemiBold();
                }
            }
        });
    }

    /// <summary>A bulleted list.</summary>
    public static void Bullets(this ColumnDescriptor column, IEnumerable<string> items)
    {
        foreach (var item in items)
        {
            column.Item().Row(row =>
            {
                row.ConstantItem(12).Text("•");
                row.RelativeItem().Text(item);
            });
        }
    }

    public static void Paragraph(this ColumnDescriptor column, string text) => column.Item().Text(text);

    public static void Note(this ColumnDescriptor column, string text) =>
        column.Item().PaddingTop(6).Text(text).FontSize(8).FontColor(Colors.Grey.Darken2);
}
