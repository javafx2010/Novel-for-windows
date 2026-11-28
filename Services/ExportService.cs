using System.IO.Compression;
using System.Text;
using Novel.Models;

namespace Novel.Services
{
    /// <summary>整本导出：TXT / DOCX / EPUB，按所选扩展名分派。</summary>
    public static class ExportService
    {
        public static async Task ExportAsync(string path, NovelProject project, IReadOnlyList<Volume> volumes)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".docx":
                    ExportDocx(path, project, volumes);
                    break;
                case ".epub":
                    ExportEpub(path, project, volumes);
                    break;
                default:
                    await ExportTxtAsync(path, project, volumes);
                    break;
            }
        }

        // ———— TXT ————

        private static async Task ExportTxtAsync(string path, NovelProject project, IReadOnlyList<Volume> volumes)
        {
            var sb = new StringBuilder();
            sb.AppendLine(project.Title);
            if (!string.IsNullOrWhiteSpace(project.Author)) sb.AppendLine($"作者：{project.Author}");
            if (!string.IsNullOrWhiteSpace(project.Synopsis)) sb.AppendLine($"简介：{project.Synopsis}");
            sb.AppendLine();
            foreach (var v in volumes)
            {
                sb.AppendLine(v.Title);
                foreach (var c in v.Chapters)
                {
                    c.EnsurePlainText();
                    sb.AppendLine(c.Title);
                    sb.AppendLine(c.PlainText.Replace("\r", "").Replace("\n", Environment.NewLine));
                    sb.AppendLine();
                }
            }
            await File.WriteAllTextAsync(path, sb.ToString(), Encoding.UTF8);
        }

        // ———— DOCX（最小 OOXML 包） ————

        private static void ExportDocx(string path, NovelProject project, IReadOnlyList<Volume> volumes)
        {
            var sb = new StringBuilder();
            sb.Append(
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>
                """);
            sb.Append(Para(project.Title, "Title"));
            if (!string.IsNullOrWhiteSpace(project.Author))
            {
                sb.Append(Para($"作者：{project.Author}"));
            }
            foreach (var v in volumes)
            {
                sb.Append(Para(v.Title, "Heading1"));
                foreach (var c in v.Chapters)
                {
                    c.EnsurePlainText();
                    sb.Append(Para(c.Title, "Heading2"));
                    foreach (var paragraph in SplitParagraphs(c.PlainText))
                    {
                        sb.Append(Para(paragraph));
                    }
                }
            }
            sb.Append("</w:body></w:document>");

            using var zip = ZipFile.Open(path, ZipArchiveMode.Create, Encoding.UTF8);
            WriteEntry(zip, "[Content_Types].xml",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                <Default Extension="xml" ContentType="application/xml"/>
                <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                </Types>
                """);
            WriteEntry(zip, "_rels/.rels",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
                </Relationships>
                """);
            WriteEntry(zip, "word/document.xml", sb.ToString(), escape: false);
        }

        private static string Para(string text, string? style = null)
        {
            var pPr = style is null ? "" : $"<w:pPr><w:pStyle w:val=\"{style}\"/></w:pPr>";
            return $"<w:p>{pPr}<w:r><w:t xml:space=\"preserve\">{Escape(text)}</w:t></w:r></w:p>";
        }

        // ———— EPUB（最小 EPUB 3 包） ————

        private static void ExportEpub(string path, NovelProject project, IReadOnlyList<Volume> volumes)
        {
            var bookId = Guid.NewGuid().ToString("N");
            var chapters = new List<(string File, string Title, string Html)>();
            foreach (var v in volumes)
            {
                foreach (var c in v.Chapters)
                {
                    c.EnsurePlainText();
                    var file = $"chap{chapters.Count + 1}.xhtml";
                    var body = new StringBuilder();
                    body.Append($"<h2>{Escape(v.Title)} · {Escape(c.Title)}</h2>");
                    foreach (var paragraph in SplitParagraphs(c.PlainText))
                    {
                        body.Append($"<p>{Escape(paragraph)}</p>");
                    }
                    chapters.Add((file, c.Title, body.ToString()));
                }
            }

            var manifest = new StringBuilder();
            var spine = new StringBuilder();
            for (var i = 0; i < chapters.Count; i++)
            {
                manifest.Append($"<item id=\"ch{i + 1}\" href=\"{chapters[i].File}\" media-type=\"application/xhtml+xml\"/>");
                spine.Append($"<itemref idref=\"ch{i + 1}\"/>");
            }

            using var zip = ZipFile.Open(path, ZipArchiveMode.Create, Encoding.UTF8);

            // EPUB 规范：mimetype 必须是第一个条目
            var mime = zip.CreateEntry("mimetype");
            using (var stream = mime.Open())
            {
                var bytes = Encoding.ASCII.GetBytes("application/epub+zip");
                stream.Write(bytes, 0, bytes.Length);
            }

            WriteEntry(zip, "META-INF/container.xml",
                """
                <?xml version="1.0" encoding="UTF-8"?>
                <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
                <rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles>
                </container>
                """);

            WriteEntry(zip, "OEBPS/content.opf",
                $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="bookid">
                <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="bookid">urn:uuid:{bookId}</dc:identifier>
                <dc:title>{Escape(project.Title)}</dc:title>
                <dc:creator>{Escape(project.Author)}</dc:creator>
                <dc:language>zh-CN</dc:language>
                <meta property="dcterms:modified">{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}</meta>
                </metadata>
                <manifest>{manifest}</manifest>
                <spine>{spine}</spine>
                </package>
                """, escape: false);

            WriteEntry(zip, "OEBPS/style.css",
                "body{font-family:serif;line-height:1.8;margin:1em}h2{font-size:1.2em}p{text-indent:2em;margin:.4em 0}");

            for (var i = 0; i < chapters.Count; i++)
            {
                WriteEntry(zip, $"OEBPS/{chapters[i].File}",
                    $"""
                    <?xml version="1.0" encoding="UTF-8"?>
                    <html xmlns="http://www.w3.org/1999/xhtml" xml:lang="zh-CN"><head>
                    <title>{Escape(chapters[i].Title)}</title>
                    <link rel="stylesheet" type="text/css" href="style.css"/>
                    </head><body>{chapters[i].Html}</body></html>
                    """, escape: false);
            }
        }

        // ———— 公共 ————

        private static IEnumerable<string> SplitParagraphs(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                yield return "";
                yield break;
            }
            foreach (var p in text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = p.Trim();
                if (trimmed.Length > 0) yield return trimmed;
            }
        }

        private static string Escape(string text) =>
            (text ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private static void WriteEntry(ZipArchive zip, string name, string content, bool escape = true)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var stream = entry.Open();
            var bytes = new UTF8Encoding(false).GetBytes(content);
            stream.Write(bytes, 0, bytes.Length);
        }
    }
}
