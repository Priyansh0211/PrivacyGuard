using PrivacyGuard.DTOs;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PrivacyGuard.Helpers
{
    /// <summary>Step 10: lays out an erasure certificate as a one-page (or more) A4 PDF. Same colours as PdfReportRenderer.</summary>
    public static class ErasureCertificatePdf
    {
        private static readonly Color Navy = Color.FromHex("123B5D");
        private static readonly Color Teal = Color.FromHex("2DB7A3");
        private static readonly Color LightBlue = Color.FromHex("EAF3F7");
        private static readonly Color Red = Color.FromHex("B3261E");
        private static readonly Color Text = Color.FromHex("243746");

        public static byte[] Render(ErasureCertificateData c)
        {
            QuestPDF.Settings.License = LicenseType.Community;

            return Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(34);
                    page.DefaultTextStyle(s => s.FontFamily("Arial").FontSize(9).FontColor(Text));

                    page.Header().Column(h =>
                    {
                        h.Item().Row(r =>
                        {
                            r.RelativeItem().Column(col =>
                            {
                                col.Item().Text("KAVACH").FontSize(10).Bold().FontColor(Teal);
                                col.Item().Text(c.JobType == "RetentionSweep" ? "Certificate of Retention Erasure" : "Certificate of Erasure")
                                    .FontSize(18).Bold().FontColor(Navy);
                                col.Item().Text("Digital Personal Data Protection Act, 2023").FontSize(8).FontColor(Colors.Grey.Darken1);
                            });
                            r.ConstantItem(170).AlignRight().Column(col =>
                            {
                                col.Item().AlignRight().Text($"No. {c.CertificateNumber}").Bold().FontColor(Navy);
                                col.Item().AlignRight().Text($"Issued {c.GeneratedAtUtc:yyyy-MM-dd HH:mm} UTC").FontSize(8);
                            });
                        });
                        h.Item().PaddingTop(6).LineHorizontal(2).LineColor(Teal);
                    });

                    page.Content().PaddingTop(14).Column(col =>
                    {
                        col.Spacing(12);

                        // Overall statement
                        col.Item().Background(c.IsComplete ? LightBlue : Color.FromHex("FDECEA")).Padding(10).Column(s =>
                        {
                            s.Item().Text(c.IsComplete ? "ERASURE COMPLETE" : "ERASURE PARTIAL")
                                .FontSize(11).Bold().FontColor(c.IsComplete ? Navy : Red);
                            s.Item().PaddingTop(3).Text(c.OverallStatement);
                        });

                        // Job facts
                        col.Item().Element(e => Section(e, "JOB DETAILS"));
                        col.Item().Table(t =>
                        {
                            t.ColumnsDefinition(cd => { cd.ConstantColumn(150); cd.RelativeColumn(); });
                            Fact(t, "Organization", c.OrganizationName);
                            Fact(t, "Job type", c.JobType);
                            Fact(t, "Job ID", c.JobId.ToString());
                            Fact(t, "Data principal (Kavach ID)", c.DataPrincipalId?.ToString() ?? "-");
                            Fact(t, "Privacy request ID", c.SourceRequestId?.ToString() ?? "-");
                            Fact(t, "Requested (UTC)", Time(c.CreatedAtUtc));
                            Fact(t, "Approved (UTC)", Time(c.ApprovedAtUtc));
                            Fact(t, "Approved by", c.ApprovedBy);
                            Fact(t, "Finished (UTC)", Time(c.CompletedAtUtc));
                        });

                        // Sources
                        col.Item().Element(e => Section(e, "SOURCES"));
                        col.Item().Table(t =>
                        {
                            t.ColumnsDefinition(cd =>
                            {
                                cd.RelativeColumn(3);   // source
                                cd.RelativeColumn(1.4f); // mapping
                                cd.RelativeColumn(1.2f); // found
                                cd.RelativeColumn(1.2f); // changed
                                cd.RelativeColumn(1.2f); // verified
                                cd.RelativeColumn(2.6f); // outcome
                            });

                            t.Header(h =>
                            {
                                foreach (var title in new[] { "Source", "Mapping", "Rows found", "Rows changed", "Re-count 0", "Outcome" })
                                    h.Cell().Background(Navy).Padding(4).Text(title).FontSize(8).Bold().FontColor(Colors.White);
                            });

                            var odd = false;
                            foreach (var s in c.Sources)
                            {
                                var bg = odd ? LightBlue : Colors.White;
                                odd = !odd;
                                var bad = s.Outcome.StartsWith("Not", StringComparison.Ordinal);

                                t.Cell().Background(bg).Padding(4).Column(x =>
                                {
                                    x.Item().Text(s.SourceName).Bold();
                                    x.Item().Text($"{s.DbType} · {Time(s.CompletedAtUtc)}").FontSize(7).FontColor(Colors.Grey.Darken1);
                                    if (!string.IsNullOrWhiteSpace(s.Note))
                                        x.Item().Text(s.Note).FontSize(7).FontColor(bad ? Red : Colors.Grey.Darken2);
                                });
                                t.Cell().Background(bg).Padding(4).Text(s.MappingVersion.HasValue ? $"v{s.MappingVersion}" : "live");
                                t.Cell().Background(bg).Padding(4).Text(s.MatchedRows.ToString());
                                t.Cell().Background(bg).Padding(4).Text(s.AffectedRows.ToString());
                                t.Cell().Background(bg).Padding(4).Text(s.MatchedRows == 0 ? "-" : s.Verified ? "Yes" : "No");
                                t.Cell().Background(bg).Padding(4).Text(s.Outcome).Bold().FontColor(bad ? Red : Navy);
                            }
                        });

                        // Integrity
                        col.Item().Element(e => Section(e, "INTEGRITY"));
                        col.Item().Text(t =>
                        {
                            t.Span("SHA-256 of the job record: ").FontSize(8);
                            t.Span(c.ContentHash).FontSize(8).FontFamily("Courier New");
                        });
                        col.Item().Text("The hash is computed from the stored job and step results only. Downloading this certificate again " +
                                        "from Kavach gives the same hash; a different hash means the record or the document was changed.")
                            .FontSize(7).FontColor(Colors.Grey.Darken1);

                        if (c.Sources.Any(s => s.Outcome == "No linked record"))
                        {
                            col.Item().PaddingTop(8).Text("'No linked record': the person had no identity key in that source, so nothing could be " +
                                                          "looked up there. Link the key (Identity linking) and run a new erasure if the person has records in it.")
                                .FontSize(7).FontColor(Colors.Grey.Darken1);
                        }

                        col.Item().PaddingTop(8).Text("Rows changed are masked or deleted as the DPO-approved mapping version specifies. " +
                                                      "Columns exempt from erasure for a statutory reason are kept and are not counted here. " +
                                                      "This certificate contains no personal data of the data principal.")
                            .FontSize(7).FontColor(Colors.Grey.Darken1);
                    });

                    page.Footer().AlignCenter().Text(t =>
                    {
                        t.Span("Generated by Kavach · page ").FontSize(7).FontColor(Colors.Grey.Darken1);
                        t.CurrentPageNumber().FontSize(7);
                        t.Span(" of ").FontSize(7).FontColor(Colors.Grey.Darken1);
                        t.TotalPages().FontSize(7);
                    });
                });
            }).GeneratePdf();
        }

        private static void Section(IContainer container, string title) =>
            container.BorderBottom(1).BorderColor(Teal).PaddingBottom(2).Text(title).FontSize(9).Bold().FontColor(Navy);

        private static void Fact(TableDescriptor table, string label, string value)
        {
            table.Cell().PaddingVertical(2).Text(label).FontColor(Colors.Grey.Darken2);
            table.Cell().PaddingVertical(2).Text(value).Bold();
        }

        private static string Time(DateTime? value) => value.HasValue ? value.Value.ToString("yyyy-MM-dd HH:mm") : "-";
    }
}
